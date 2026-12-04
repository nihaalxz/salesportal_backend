from __future__ import annotations

from functools import lru_cache
import io
import os
import re
import shutil
from typing import Any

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


def load_image_bgr(file_bytes: bytes, filename: str = "") -> np.ndarray:
    is_pdf = filename.lower().endswith(".pdf") or file_bytes[:4] == b"%PDF"
    if is_pdf:
        pdf = pdfium.PdfDocument(file_bytes)
        if len(pdf) == 0:
            raise ValueError("Uploaded PDF has no pages.")
        page = pdf[0]
        bitmap = page.render(scale=3.0)
        pil_img = bitmap.to_pil().convert("RGB")
        return cv2.cvtColor(np.array(pil_img), cv2.COLOR_RGB2BGR)

    pil_img = Image.open(io.BytesIO(file_bytes))
    pil_img = ImageOps.exif_transpose(pil_img).convert("RGB")
    return cv2.cvtColor(np.array(pil_img), cv2.COLOR_RGB2BGR)


def _resize_for_ocr(img: np.ndarray, max_dim: int = 1800) -> np.ndarray:
    h, w = img.shape[:2]
    longest = max(h, w)
    if longest <= max_dim and longest >= 900:
        return img
    scale = (1400.0 / longest) if longest < 900 else (float(max_dim) / longest)
    interp = cv2.INTER_CUBIC if scale > 1.0 else cv2.INTER_AREA
    return cv2.resize(img, (int(w * scale), int(h * scale)), interpolation=interp)


def _enhance_mrz_crop(bgr_img: np.ndarray) -> list[np.ndarray]:
    h, w = bgr_img.shape[:2]
    # Bottom ~42% of passport usually holds the 2-line TD3 MRZ
    crop = bgr_img[int(h * 0.55) :, :]
    gray = cv2.cvtColor(crop, cv2.COLOR_BGR2GRAY)
    clahe = cv2.createCLAHE(clipLimit=2.5, tileGridSize=(8, 8)).apply(gray)
    _, otsu = cv2.threshold(clahe, 0, 255, cv2.THRESH_BINARY + cv2.THRESH_OTSU)
    adapt = cv2.adaptiveThreshold(clahe, 255, cv2.ADAPTIVE_THRESH_GAUSSIAN_C, cv2.THRESH_BINARY, 31, 12)
    return [crop, clahe, otsu, adapt]


def _run_rapidocr_lines(img: np.ndarray) -> list[str]:
    ocr = get_rapidocr()
    res, _ = ocr(img)
    if not res:
        return []
    # Sort top-to-bottom by top y-coordinate so MRZ lines stay adjacent
    ordered = sorted(res, key=lambda r: min(pt[1] for pt in r[0]))
    return [str(r[1]) for r in ordered if r and len(r) >= 2 and r[1]]


def _run_tesseract_mrz(img: np.ndarray) -> list[str]:
    if not has_tesseract() or pytesseract is None:
        return []
    lang = _get_tesseract_lang()
    cfg = "--psm 6 -c tessedit_char_whitelist=ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789<"
    try:
        txt = pytesseract.image_to_string(img, lang=lang, config=cfg)
        return [line for line in txt.splitlines() if line.strip()]
    except Exception:
        return []


def _extract_viz_fallback(lines: list[str]) -> PassportParseResult:
    """Fallback extraction from Visual Inspection Zone when MRZ is damaged/missing."""
    joined = "\n".join(lines)
    passport_match = re.search(r"\b([A-Z]{1,2}[0-9]{6,8})\b", joined.upper())
    dates = re.findall(r"\b(\d{2}[./-]\d{2}[./-]\d{4}|\d{4}[./-]\d{2}[./-]\d{2})\b", joined)

    # Heuristic country detection if 3-letter code appears standalone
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


def extract_passport_data(file_bytes: bytes, filename: str = "") -> PassportParseResult:
    base_bgr = _resize_for_ocr(load_image_bgr(file_bytes, filename))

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
        # 1. RapidOCR on full oriented image
        lines = _run_rapidocr_lines(img)
        if rot_name == "0deg":
            first_viz_lines = lines

        cand = find_best_td3_from_lines(lines)
        if cand:
            cand.engine_used = f"rapidocr-mrz({rot_name})"
            sc = score_result(cand)
            if sc > best_score:
                best = cand
                best_score = sc
            if cand.mrz_verified and cand.composite_check_valid:
                return cand

        # 2. Enhanced bottom MRZ strip passes (RapidOCR + Tesseract OCR-B)
        for variant_idx, variant in enumerate(_enhance_mrz_crop(img)):
            mrz_lines_tess = _run_tesseract_mrz(variant)
            if mrz_lines_tess:
                c_tess = find_best_td3_from_lines(mrz_lines_tess)
                if c_tess:
                    c_tess.engine_used = f"tesseract-mrz({rot_name},v{variant_idx})"
                    sc = score_result(c_tess)
                    if sc > best_score:
                        best = c_tess
                        best_score = sc
                    if c_tess.mrz_verified and c_tess.composite_check_valid:
                        return c_tess

            # Also test RapidOCR directly on contrast-enhanced bottom crop (skip raw duplicate 0)
            if variant_idx > 0:
                mrz_lines_rapid = _run_rapidocr_lines(variant)
                c_rapid = find_best_td3_from_lines(mrz_lines_rapid)
                if c_rapid:
                    c_rapid.engine_used = f"rapidocr-crop({rot_name},v{variant_idx})"
                    sc = score_result(c_rapid)
                    if sc > best_score:
                        best = c_rapid
                        best_score = sc
                    if c_rapid.mrz_verified and c_rapid.composite_check_valid:
                        return c_rapid

        # Stop early if we got a strong verified MRZ even without composite hash
        if best and best.mrz_verified:
            return best

    if best is not None:
        return best

    return _extract_viz_fallback(first_viz_lines)
