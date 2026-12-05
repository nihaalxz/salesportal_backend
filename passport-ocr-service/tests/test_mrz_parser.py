from datetime import date
import io

from PIL import Image, ImageDraw, ImageFont

from app.mrz_parser import compute_check_digit, find_best_td3_from_lines, parse_td3_pair
from app.ocr_pipeline import extract_passport_data


def _build_valid_td3(
    country: str = "IND",
    surname: str = "SHARMA",
    given: str = "RAHUL<KUMAR",
    doc_no: str = "Z4829103<",
    nat: str = "IND",
    dob: str = "920514",
    sex: str = "M",
    exp: str = "310820",
) -> tuple[str, str]:
    l1 = f"P<{country}{surname}<<{given}".ljust(44, "<")[:44]
    doc_cd = compute_check_digit(doc_no)
    dob_cd = compute_check_digit(dob)
    exp_cd = compute_check_digit(exp)
    personal = "<" * 14
    p_cd = compute_check_digit(personal)
    comp = compute_check_digit(f"{doc_no}{doc_cd}{dob}{dob_cd}{exp}{exp_cd}{personal}{p_cd}")
    l2 = f"{doc_no}{doc_cd}{nat}{dob}{dob_cd}{sex}{exp}{exp_cd}{personal}{p_cd}{comp}"
    return l1, l2


def test_parse_valid_td3_mrz():
    l1, l2 = _build_valid_td3()
    res = parse_td3_pair(l1, l2, today=date(2026, 12, 4))
    assert res is not None
    assert res.mrz_verified is True
    assert res.composite_check_valid is True
    assert res.first_name == "Rahul Kumar"
    assert res.last_name == "Sharma"
    assert res.passport_number == "Z4829103"
    assert res.date_of_birth == "1992-05-14"
    assert res.expiry_date == "2031-08-20"
    assert res.nationality == "Indian"
    assert res.prefix == "Mr."
    assert res.confidence == "high"
    assert res.is_expired is False
    assert res.expires_within_six_months is False


def test_auto_repairs_ocr_digit_confusion_via_check_digit():
    l1, l2 = _build_valid_td3(doc_no="A1289053<", dob="881025", sex="F", exp="270315")
    # Inject common OCR errors: 0->O, 8->B, 1->I, 5->S
    noisy_l2 = l2.replace("0", "O").replace("8", "B", 1)
    res = parse_td3_pair(l1, noisy_l2, today=date(2026, 12, 4))
    assert res is not None
    assert res.mrz_verified is True
    assert res.passport_number == "A1289053"
    assert res.date_of_birth == "1988-10-25"
    assert res.expiry_date == "2027-03-15"
    assert res.prefix == "Ms."
    assert res.expires_within_six_months is True


def test_find_td3_with_noisy_header_lines():
    l1, l2 = _build_valid_td3(country="BHR", surname="AL<MANSOOR", given="ALI", nat="BHR")
    lines = ["KINGDOM OF BAHRAIN", "PASSPORT", l1, l2]
    res = find_best_td3_from_lines(lines)
    assert res is not None
    assert res.mrz_verified is True
    assert res.nationality == "Bahraini"
    assert res.last_name == "Al Mansoor"


def test_end_to_end_rotated_synthetic_passport_image():
    l1, l2 = _build_valid_td3(country="IND", surname="PATEL", given="PRIYA", doc_no="K8492017<", nat="IND", dob="950712", sex="F", exp="301101")
    img = Image.new("RGB", (950, 620), "white")
    draw = ImageDraw.Draw(img)
    try:
        font = ImageFont.truetype("consola.ttf", 28)
    except Exception:
        font = ImageFont.load_default()
    draw.text((40, 80), "REPUBLIC OF INDIA", fill="black", font=font)
    draw.text((40, 470), l1, fill="black", font=font)
    draw.text((40, 520), l2, fill="black", font=font)

    # Rotate 90 degrees to prove multi-orientation recovery works cleanly
    rotated = img.rotate(90, expand=True)
    buf = io.BytesIO()
    rotated.save(buf, format="PNG")

    res = extract_passport_data(buf.getvalue(), "passport.png")
    assert res.passport_number == "K8492017"
    assert res.last_name == "Patel"
    assert res.first_name == "Priya"
    assert res.nationality == "Indian"
    assert res.mrz_verified is True


def test_anchor_aligns_lines_with_leading_border_noise():
    l1, l2 = _build_valid_td3(country="BHR", surname="HASSAN", given="ZAID", doc_no="B7723401<", nat="BHR", dob="900318", sex="M", exp="320410")
    noisy_l1 = "I|" + l1
    noisy_l2 = "|1" + l2
    res = parse_td3_pair(noisy_l1, noisy_l2, today=date(2026, 12, 6))
    assert res is not None
    assert res.mrz_verified is True
    assert res.passport_number == "B7723401"
    assert res.last_name == "Hassan"
    assert res.first_name == "Zaid"
    assert res.nationality == "Bahraini"


def test_end_to_end_14deg_tilted_passport_image():
    l1, l2 = _build_valid_td3(country="PAK", surname="KHAN", given="AMIR", doc_no="AB9182734", nat="PAK", dob="890105", sex="M", exp="301215")
    img = Image.new("RGB", (980, 640), (242, 242, 242))
    draw = ImageDraw.Draw(img)
    try:
        font = ImageFont.truetype("consola.ttf", 28)
    except Exception:
        font = ImageFont.load_default()
    draw.text((40, 80), "ISLAMIC REPUBLIC OF PAKISTAN", fill="black", font=font)
    draw.text((40, 470), l1, fill="black", font=font)
    draw.text((40, 520), l2, fill="black", font=font)

    tilted = img.rotate(14, expand=True, fillcolor=(235, 235, 235))
    buf = io.BytesIO()
    tilted.save(buf, format="PNG")

    res = extract_passport_data(buf.getvalue(), "tilted_passport.png")
    assert res.mrz_verified is True
    assert res.passport_number == "AB9182734"
    assert res.nationality == "Pakistani"


def test_multipage_pdf_extracts_mrz_from_second_page():
    l1, l2 = _build_valid_td3(country="IND", surname="NAIR", given="ANANYA", doc_no="T5519204<", nat="IND", dob="970822", sex="F", exp="330501")
    try:
        font = ImageFont.truetype("consola.ttf", 28)
    except Exception:
        font = ImageFont.load_default()

    cover = Image.new("RGB", (950, 620), "white")
    ImageDraw.Draw(cover).text((120, 220), "PASSPORT COVER PAGE", fill="black", font=font)

    bio = Image.new("RGB", (950, 620), "white")
    d = ImageDraw.Draw(bio)
    d.text((40, 80), "REPUBLIC OF INDIA", fill="black", font=font)
    d.text((40, 470), l1, fill="black", font=font)
    d.text((40, 520), l2, fill="black", font=font)

    pdf_buf = io.BytesIO()
    cover.save(pdf_buf, format="PDF", save_all=True, append_images=[bio])

    res = extract_passport_data(pdf_buf.getvalue(), "passport.pdf")
    assert res.mrz_verified is True
    assert res.passport_number == "T5519204"
    assert res.last_name == "Nair"
    assert res.first_name == "Ananya"


def test_a4_pdf_with_small_passport_and_large_white_margins():
    l1, l2 = _build_valid_td3(country="IND", surname="VERMA", given="ROHIT", doc_no="M3104928<", nat="IND", dob="910411", sex="M", exp="340115")
    try:
        font = ImageFont.truetype("consola.ttf", 26)
    except Exception:
        font = ImageFont.load_default()

    # Large white A4 canvas (~2480x3508) with passport sitting in top-left quarter
    a4 = Image.new("RGB", (2480, 3508), "white")
    d = ImageDraw.Draw(a4)
    d.rectangle([100, 100, 1050, 720], outline=(180, 180, 180), width=2)
    d.text((130, 140), "REPUBLIC OF INDIA", fill="black", font=font)
    d.text((130, 540), l1, fill="black", font=font)
    d.text((130, 590), l2, fill="black", font=font)

    pdf_buf = io.BytesIO()
    a4.save(pdf_buf, format="PDF")

    res = extract_passport_data(pdf_buf.getvalue(), "a4_scan.pdf")
    assert res.mrz_verified is True
    assert res.passport_number == "M3104928"
    assert res.last_name == "Verma"
    assert res.first_name == "Rohit"


