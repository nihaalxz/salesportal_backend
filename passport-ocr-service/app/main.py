from __future__ import annotations

import os
from fastapi import FastAPI, File, Header, HTTPException, UploadFile
from fastapi.responses import JSONResponse

from .ocr_pipeline import extract_passport_data, has_tesseract

app = FastAPI(title="Texas Travels Passport OCR Service", version="1.0.0")

MAX_BYTES = 15 * 1024 * 1024


def _verify_api_key(x_ocr_api_key: str | None) -> None:
    expected = os.getenv("OCR_API_KEY", "").strip()
    if expected and x_ocr_api_key != expected:
        raise HTTPException(status_code=401, detail="Invalid OCR API key.")


@app.get("/health")
def health() -> dict:
    return {
        "status": "ok",
        "engines": {
            "rapidocr": True,
            "tesseract": has_tesseract(),
        },
    }


@app.post("/ocr/passport")
async def ocr_passport(
    file: UploadFile = File(...),
    x_ocr_api_key: str | None = Header(default=None),
) -> JSONResponse:
    _verify_api_key(x_ocr_api_key)

    filename = file.filename or "passport.jpg"
    content = await file.read()
    if not content:
        raise HTTPException(status_code=400, detail="Uploaded file is empty.")
    if len(content) > MAX_BYTES:
        raise HTTPException(status_code=413, detail="Passport file exceeds 15 MB limit.")

    try:
        res = extract_passport_data(content, filename=filename)
    except ValueError as exc:
        raise HTTPException(status_code=400, detail=str(exc)) from exc
    except Exception as exc:
        raise HTTPException(status_code=422, detail=f"Unable to process passport image: {exc}") from exc

    return JSONResponse({
        "prefix": res.prefix,
        "firstName": res.first_name,
        "lastName": res.last_name,
        "fullName": res.full_name,
        "passportNumber": res.passport_number,
        "dateOfBirth": res.date_of_birth,
        "expiryDate": res.expiry_date,
        "nationalityCode": res.nationality_code,
        "nationality": res.nationality,
        "issuingCountryCode": res.issuing_country_code,
        "gender": res.gender,
        "mrzLine1": res.mrz_line1,
        "mrzLine2": res.mrz_line2,
        "mrzVerified": res.mrz_verified,
        "passportCheckValid": res.passport_check_valid,
        "dobCheckValid": res.dob_check_valid,
        "expiryCheckValid": res.expiry_check_valid,
        "compositeCheckValid": res.composite_check_valid,
        "confidence": res.confidence,
        "isExpired": res.is_expired,
        "expiresWithinSixMonths": res.expires_within_six_months,
        "warnings": res.warnings,
        "engineUsed": res.engine_used,
    })
