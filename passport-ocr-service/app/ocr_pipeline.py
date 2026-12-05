from __future__ import annotations

from functools import lru_cache
import io
import re
import shutil
from typing import Iterator

import cv2
import numpy as np
from PIL import Image, ImageOps
import pypdfium2 as pdfium
from rapidocr_onnxruntime import RapidOCR

from .icao_countries import resolve_country
from .mrz_parser import PassportParseResult, find_best_td3_from_lines, score_result

try:
    import pytesseract
except ImportError:  # pragma: no cover
    pytesseract = None


@lru_cache(maxsize=1)
def get_rapidocr() -> RapidOCR:
    return RapidOCR()


def has_tesseract() -> bool:
    if pytesseract is None:
        return False
    return shutil.which("tesseract") is not None


def _get_tesseract_lang() -> str:
    try:
        langs = pytesseract.get_languages(config="") if pytesseract else []
        if "ocrb" in langs:
            return "ocrb"
    except Exception:
        pass
    return "eng"


def _pil_to_bgr(pil_img: Image.Image) -> np.ndarray:
    if pil_img.mode in ("RGBA", "LA") or (pil_img.mode == "P" and "transparency" in pil_img.info):
        rgba = pil_img.convert("RGBA")
        bg = Image.new("RGB", rgba.size, (255, 255, 255))
        bg.paste(rgba, mask=rgba.split()[3])
        rgb = bg
    else:
        rgb = pil_img.convert("RGB")
    return cv2.cvtColor(np.array(rgb), cv2.COLOR_RGB2BGR)


def _crop_white_margins(bgr_img: np.ndarray) -> np.ndarray:
    """Trim large white scanner/A4 margins so the passport keeps full resolution during resizing."""
    h, w = bgr_img.shape[:2]
    gray = cv2.cvtColor(bgr_img, cv2.COLOR_BGR2GRAY)
    mask = gray < 242
    coords = np.argwhere(mask)
    if coords.size == 0:
        return bgr_img
    y0, x0 = coords.min(axis=0)
    y1, x1 = coords.max(axis=0) + 1
    bw = x1 - x0
    bh = y1 - y0
    # Only crop if margins removed a meaningful border and content box is still substantial
    if bw < 200 or bh < 150:
        return bgr_img
    pad_x = max(16, int(bw * 0.03))
    pad_y = max(16, int(bh * 0.03))
    return bgr_img[max(0, y0 - pad_y) : min(h, y1 + pad_y), max(0, x0 - pad_x) : min(w, x1 + pad_x)]


def iter_pages_bgr(file_bytes: bytes, filename: str = "", max_pdf_pages: int = 4) -> Iterator[np.ndarray]:
    is_pdf = filename.lower().endswith(".pdf") or file_bytes[:4] == b"%PDF"
    if is_pdf:
        pdf = pdfium.PdfDocument(file_bytes)
        total = len(pdf)
        if total == 0:
            raise ValueError("Uploaded PDF has no pages.")
        for page_idx in range(min(total, max_pdf_pages)):
            page = pdf[page_idx]
            bitmap = page.render(scale=4.0)
            bgr = _pil_to_bgr(bitmap.to_pil())
            yield _crop_white_margins(bgr)
        return

    pil_img = Image.open(io.BytesIO(file_bytes))
    pil_img = ImageOps.exif_transpose(pil_img)
    yield _crop_white_margins(_pil_to_bgr(pil_img))


def _resize_for_ocr(img: np.ndarray, max_dim: int = 2200) -> np.ndarray:
    h, w = img.shape[:2]
    longest = max(h, w)
    if 900 <= longest <= max_dim:
        return img
    scale = (1400.0 / longest) if longest < 900 else (float(max_dim) / longest)
    interp = cv2.INTER_CUBIC if scale > 1.0 else cv2.INTER_AREA
    return cv2.resize(img, (int(w * scale), int(h * scale)), interpolation=interp)


def _normalize_illumination(gray: np.ndarray) -> np.ndarray:
    """Suppress uneven lighting, phone flash glare, and laminated shadows."""
    blur = cv2.GaussianBlur(gray, (51, 51), 0)
    blur = np.maximum(blur, 1)
    divided = cv2.divide(gray, blur, scale=255)
    return np.clip(divided, 0, 255).astype(np.uint8)


def _build_crop_variants(roi_bgr: np.ndarray) -> list[np.ndarray]:
    gray = cv2.cvtColor(roi_bgr, cv2.COLOR_BGR2GRAY)
    clahe = cv2.createCLAHE(clipLimit=2.5, tileGridSize=(8, 8)).apply(gray)
    norm = _normalize_illumination(gray)
    _, otsu = cv2.threshold(norm, 0, 255, cv2.THRESH_BINARY + cv2.THRESH_OTSU)
    adapt = cv2.adaptiveThreshold(clahe, 255, cv2.ADAPTIVE_THRESH_GAUSSIAN_C, cv2.THRESH_BINARY, 31, 12)
    return [roi_bgr, norm, otsu, clahe, adapt]


def _enhance_mrz_crop(bgr_img: np.ndarray) -> list[np.ndarray]:
    h, _ = bgr_img.shape[:2]
    crop = bgr_img[int(h * 0.55) :, :]
    return _build_crop_variants(crop)


def _rotate_arbitrary(img: np.ndarray, angle_deg: float) -> np.ndarray:
    h, w = img.shape[:2]
    center = (w / 2.0, h / 2.0)
    mat = cv2.getRotationMatrix2D(center, angle_deg, 1.0)
    cos = abs(mat[0, 0])
    sin = abs(mat[0, 1])
    new_w = int((h * sin) + (w * cos))
    new_h = int((h * cos) + (w * sin))
    mat[0, 2] += (new_w / 2.0) - center[0]
    mat[1, 2] += (new_h / 2.0) - center[1]
    return cv2.warpAffine(img, mat, (new_w, new_h), flags=cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE)


def _detect_and_deskew_mrz_crops(bgr_img: np.ndarray) -> list[np.ndarray]:
    """Locate MRZ region morphologically and deskew tilted camera captures via minAreaRect."""
    h, w = bgr_img.shape[:2]
    gray = cv2.cvtColor(bgr_img, cv2.COLOR_BGR2GRAY)
    norm = _normalize_illumination(gray)

    rect_k = cv2.getStructuringElement(cv2.MORPH_RECT, (25, 7))
    sq_k = cv2.getStructuringElement(cv2.MORPH_RECT, (25, 19))

    blackhat = cv2.morphologyEx(norm, cv2.MORPH_BLACKHAT, rect_k)
    grad_x = cv2.Sobel(blackhat, ddepth=cv2.CV_32F, dx=1, dy=0, ksize=-1)
    grad_x = np.absolute(grad_x)
    min_val, max_val = np.min(grad_x), np.max(grad_x)
    if max_val - min_val < 1e-6:
        return []
    grad_x = ((grad_x - min_val) / (max_val - min_val) * 255).astype("uint8")

    closed = cv2.morphologyEx(grad_x, cv2.MORPH_CLOSE, rect_k)
    thresh = cv2.threshold(closed, 0, 255, cv2.THRESH_BINARY | cv2.THRESH_OTSU)[1]
    thresh = cv2.morphologyEx(thresh, cv2.MORPH_CLOSE, sq_k)
    thresh = cv2.erode(thresh, None, iterations=2)
    thresh = cv2.dilate(thresh, None, iterations=3)

    contours, _ = cv2.findContours(thresh, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return []

    crops: list[np.ndarray] = []
    # Sort largest area wide contours first
    candidates = sorted(contours, key=cv2.contourArea, reverse=True)[:8]

    for c in candidates:
        rect = cv2.minAreaRect(c)
        (_, _), (rw, rh), angle = rect
        if rw <= 0 or rh <= 0:
            continue

        # Ensure rw is the long horizontal edge
        if rw < rh:
            rw, rh = rh, rw
            angle += 90.0

        # Normalize angle within [-45, +45]
        while angle > 45.0:
            angle -= 90.0
        while angle < -45.0:
            angle += 90.0

        aspect = rw / max(rh, 1.0)
        if aspect < 3.5 or rw < w * 0.25 or rh < 16:
            continue

        # Deskew whole image by contour angle, then re-map contour points to tight horizontal crop
        if abs(angle) > 0.7:
            rotated = _rotate_arbitrary(bgr_img, angle)
            rot_h, rot_w = rotated.shape[:2]
            mat = cv2.getRotationMatrix2D((w / 2.0, h / 2.0), angle, 1.0)
            mat[0, 2] += (rot_w - w) / 2.0
            mat[1, 2] += (rot_h - h) / 2.0
            pts = cv2.transform(c.reshape(1, -1, 2).astype(np.float32), mat)[0]
            bx, by, bw, bh = cv2.boundingRect(pts.astype(np.int32))
            src = rotated
            sh, sw = rot_h, rot_w
        else:
            bx, by, bw, bh = cv2.boundingRect(c)
            src = bgr_img
            sh, sw = h, w

        # Pad generously vertically in case only one of the 2 MRZ lines formed the contour
        pad_x = max(12, int(bw * 0.04))
        pad_y = max(18, int(bh * 0.65))
        x1 = max(0, bx - pad_x)
        y1 = max(0, by - pad_y)
        x2 = min(sw, bx + bw + pad_x)
        y2 = min(sh, by + bh + pad_y)

        if x2 - x1 > 100 and y2 - y1 > 30:
            crops.append(src[y1:y2, x1:x2])

        if len(crops) >= 3:
            break

    return crops


def _run_rapidocr_lines(img: np.ndarray) -> list[str]:
    ocr = get_rapidocr()
    res, _ = ocr(img)
    if not res:
        return []
    ordered = sorted(res, key=lambda r: min(pt[1] for pt in r[0]))
    return [str(r[1]) for r in ordered if r and len(r) >= 2 and r[1]]


def _run_tesseract_mrz(img: np.ndarray, psm: int = 6) -> list[str]:
    if not has_tesseract() or pytesseract is None:
        return []
    lang = _get_tesseract_lang()
    cfg = f"--psm {psm} -c tessedit_char_whitelist=ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789<"
    try:
        txt = pytesseract.image_to_string(img, lang=lang, config=cfg)
        return [line for line in txt.splitlines() if line.strip()]
    except Exception:
        return []


def _run_tesseract_split_lines(binary_img: np.ndarray) -> list[str]:
    """Split a tight 2-line MRZ crop at its horizontal whitespace valley and OCR each line with --psm 7."""
    if not has_tesseract() or binary_img.ndim != 2:
        return []
    h, w = binary_img.shape
    if h < 28 or w < 100:
        return []
    # Ink density per row (dark pixels < 160)
    ink = (binary_img < 160).sum(axis=1)
    start_row = int(h * 0.35)
    end_row = int(h * 0.65)
    if end_row <= start_row:
        return []
    split_row = start_row + int(np.argmin(ink[start_row:end_row]))
    top = binary_img[: split_row + 2, :]
    bottom = binary_img[max(0, split_row - 1) :, :]
    l1 = _run_tesseract_mrz(top, psm=7)
    l2 = _run_tesseract_mrz(bottom, psm=7)
    return l1[:1] + l2[:1]


def _extract_viz_fallback(lines: list[str]) -> PassportParseResult:
    joined = "\n".join(lines)
    passport_match = re.search(r"\b([A-Z]{1,2}[0-9]{6,8})\b", joined.upper())
    dates = re.findall(r"\b(\d{2}[./-]\d{2}[./-]\d{4}|\d{4}[./-]\d{2}[./-]\d{2})\b", joined)

    nat_code = ""
    nationality = ""
    for token in re.findall(r"\b([A-Z]{3})\b", joined.upper()):
        _, nat = resolve_country(token)
        if nat and nat != token:
            nat_code = token
            nationality = nat
            break

    return PassportParseResult(
        passport_number=passport_match.group(1) if passport_match else "",
        date_of_birth=dates[0] if len(dates) >= 1 else "",
        expiry_date=dates[-1] if len(dates) >= 2 else "",
        nationality_code=nat_code,
        nationality=nationality,
        confidence="low",
        warnings=["MRZ strip could not be verified — extracted partial fields from visual zone. Please verify manually."],
        engine_used="rapidocr-viz-fallback",
    )


def _try_update_best(
    cand: PassportParseResult | None,
    label: str,
    best: PassportParseResult | None,
    best_score: int,
) -> tuple[PassportParseResult | None, int, bool]:
    if cand is None:
        return best, best_score, False
    cand.engine_used = label
    sc = score_result(cand)
    if sc > best_score:
        best = cand
        best_score = sc
    is_perfect = cand.mrz_verified and cand.composite_check_valid
    return best, best_score, is_perfect


def _process_single_page(base_bgr: np.ndarray, page_tag: str) -> tuple[PassportParseResult, int]:
    rotations = [
        ("0deg", base_bgr),
        ("90cw", cv2.rotate(base_bgr, cv2.ROTATE_90_CLOCKWISE)),
        ("270cw", cv2.rotate(base_bgr, cv2.ROTATE_90_COUNTERCLOCKWISE)),
        ("180deg", cv2.rotate(base_bgr, cv2.ROTATE_180)),
    ]

    best: PassportParseResult | None = None
    best_score = -1
    first_viz_lines: list[str] = []

    for rot_name, img in rotations:
        # 1. Fast path: RapidOCR on full oriented image
        lines = _run_rapidocr_lines(img)
        if rot_name == "0deg":
            first_viz_lines = lines

        best, best_score, done = _try_update_best(
            find_best_td3_from_lines(lines), f"rapidocr-mrz({page_tag},{rot_name})", best, best_score
        )
        if done and best:
            return best, best_score

        # 2. Morphological MRZ detector + minAreaRect deskew (solves tilted desk photos)
        mrz_rois = _detect_and_deskew_mrz_crops(img)
        for roi_idx, roi in enumerate(mrz_rois):
            for v_idx, variant in enumerate(_build_crop_variants(roi)):
                r_lines = _run_rapidocr_lines(variant)
                best, best_score, done = _try_update_best(
                    find_best_td3_from_lines(r_lines),
                    f"rapidocr-morph({page_tag},{rot_name},r{roi_idx},v{v_idx})",
                    best,
                    best_score,
                )
                if done and best:
                    return best, best_score

                t_lines = _run_tesseract_mrz(variant, psm=6)
                best, best_score, done = _try_update_best(
                    find_best_td3_from_lines(t_lines),
                    f"tesseract-morph({page_tag},{rot_name},r{roi_idx},v{v_idx})",
                    best,
                    best_score,
                )
                if done and best:
                    return best, best_score

                if variant.ndim == 2:
                    split_lines = _run_tesseract_split_lines(variant)
                    best, best_score, done = _try_update_best(
                        find_best_td3_from_lines(split_lines),
                        f"tesseract-line({page_tag},{rot_name},r{roi_idx},v{v_idx})",
                        best,
                        best_score,
                    )
                    if done and best:
                        return best, best_score

        # 3. Bottom-45% crop enhanced variants (glare normalization + Otsu + adaptive)
        for v_idx, variant in enumerate(_enhance_mrz_crop(img)):
            t_lines = _run_tesseract_mrz(variant, psm=6)
            best, best_score, done = _try_update_best(
                find_best_td3_from_lines(t_lines),
                f"tesseract-crop({page_tag},{rot_name},v{v_idx})",
                best,
                best_score,
            )
            if done and best:
                return best, best_score

            if v_idx > 0:
                r_lines = _run_rapidocr_lines(variant)
                best, best_score, done = _try_update_best(
                    find_best_td3_from_lines(r_lines),
                    f"rapidocr-crop({page_tag},{rot_name},v{v_idx})",
                    best,
                    best_score,
                )
                if done and best:
                    return best, best_score

        if best and best.mrz_verified:
            return best, best_score

    # 4. Subtle tilt sweep fallback (-10°, +10°) on 0deg image
    for tilt in (-10.0, 10.0):
        tilted = _rotate_arbitrary(base_bgr, tilt)
        r_lines = _run_rapidocr_lines(tilted)
        best, best_score, done = _try_update_best(
            find_best_td3_from_lines(r_lines), f"rapidocr-tilt({page_tag},{tilt:+.0f}deg)", best, best_score
        )
        if done and best:
            return best, best_score

    if best is not None:
        return best, best_score

    fallback = _extract_viz_fallback(first_viz_lines)
    return fallback, score_result(fallback)


def extract_passport_data(file_bytes: bytes, filename: str = "") -> PassportParseResult:
    best_overall: PassportParseResult | None = None
    best_overall_score = -1

    for idx, page_bgr in enumerate(iter_pages_bgr(file_bytes, filename, max_pdf_pages=4)):
        resized = _resize_for_ocr(page_bgr)
        page_res, page_score = _process_single_page(resized, page_tag=f"p{idx + 1}")
        if page_score > best_overall_score:
            best_overall = page_res
            best_overall_score = page_score
        if page_res.mrz_verified:
            return page_res

    assert best_overall is not None
    return best_overall
