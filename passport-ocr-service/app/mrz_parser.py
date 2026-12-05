from __future__ import annotations

from dataclasses import dataclass, field
from datetime import date, datetime
import itertools
import re
from typing import Iterable

from .icao_countries import resolve_country

_WEIGHTS = (7, 3, 1)

_TO_DIGIT_MAP = str.maketrans({
    "O": "0",
    "Q": "0",
    "D": "0",
    "I": "1",
    "L": "1",
    "Z": "2",
    "S": "5",
    "G": "6",
    "B": "8",
})

_TO_ALPHA_MAP = str.maketrans({
    "0": "O",
    "1": "I",
    "2": "Z",
    "5": "S",
    "6": "G",
    "8": "B",
})

_AMBIGUOUS_PAIRS: dict[str, tuple[str, ...]] = {
    "O": ("0",),
    "0": ("O", "D", "Q"),
    "Q": ("0",),
    "D": ("0",),
    "I": ("1",),
    "1": ("I", "L"),
    "L": ("1",),
    "Z": ("2",),
    "2": ("Z",),
    "S": ("5",),
    "5": ("S",),
    "G": ("6",),
    "6": ("G",),
    "B": ("8",),
    "8": ("B",),
}

# Anchors TD3 Line 2 starting at Nationality (index 10):
# [3 nat chars][6 DOB + 1 cd][sex M/F/X/<][6 exp + 1 cd]
_LINE2_ANCHOR_RE = re.compile(
    r"([A-Z0-9<]{3})([0-9OQDILZGSB]{7})([MFPHX<1])([0-9OQDILZGSB]{7})"
)


@dataclass
class PassportParseResult:
    prefix: str = "Mr."
    first_name: str = ""
    last_name: str = ""
    full_name: str = ""
    passport_number: str = ""
    date_of_birth: str = ""
    expiry_date: str = ""
    nationality_code: str = ""
    nationality: str = ""
    issuing_country_code: str = ""
    gender: str = ""
    mrz_line1: str = ""
    mrz_line2: str = ""
    mrz_verified: bool = False
    passport_check_valid: bool = False
    dob_check_valid: bool = False
    expiry_check_valid: bool = False
    composite_check_valid: bool = False
    confidence: str = "low"
    is_expired: bool = False
    expires_within_six_months: bool = False
    warnings: list[str] = field(default_factory=list)
    engine_used: str = ""


def _char_value(ch: str) -> int:
    if ch == "<":
        return 0
    if "0" <= ch <= "9":
        return ord(ch) - ord("0")
    if "A" <= ch <= "Z":
        return ord(ch) - ord("A") + 10
    return 0


def compute_check_digit(value: str) -> str:
    total = sum(_char_value(c) * _WEIGHTS[i % 3] for i, c in enumerate(value))
    return str(total % 10)


def _normalize_mrz_chars(line: str) -> str:
    cleaned = re.sub(r"\s+", "", line.strip().upper())
    cleaned = cleaned.replace("«", "<").replace("‹", "<").replace("(", "<")
    cleaned = re.sub(r"[^A-Z0-9<]", "<", cleaned)
    return cleaned


def _fix_digits(s: str) -> str:
    return s.translate(_TO_DIGIT_MAP)


def _fix_alpha(s: str) -> str:
    return s.translate(_TO_ALPHA_MAP)


def _align_line1(l1: str) -> str:
    # Strip stray border noise before "P<" or "P[A-Z0-9<]{3}"
    m = re.search(r"P[<A-Z][A-Z0-9<]{2,}", l1)
    if m and m.start() > 0 and m.start() <= 6:
        l1 = l1[m.start():]
    return (l1 + "<" * 44)[:44]


def _align_line2(l2: str) -> str:
    """Re-align TD3 Line 2 using the invariant Nat+DOB+Sex+Expiry anchor to strip leading border noise."""
    m = _LINE2_ANCHOR_RE.search(l2)
    if m:
        nat_start = m.start()
        if nat_start > 10:
            # Extra border character(s) prepended before index 0
            shift = nat_start - 10
            if shift <= 6:
                l2 = l2[shift:]
        elif nat_start in (8, 9):
            # Missing leading 1-2 chars — pad left carefully only when clearly shifted
            l2 = ("<" * (10 - nat_start)) + l2

    if len(l2) < 44:
        l2 = l2.ljust(44, "<")
    elif len(l2) > 44:
        l2 = l2[:44]
    return l2


def _repair_field_with_check_digit(raw_field: str, expected_cd: str, max_edits: int = 2) -> tuple[str, bool]:
    if not expected_cd.isdigit():
        return raw_field, False

    if compute_check_digit(raw_field) == expected_cd:
        return raw_field, True

    candidate_positions = [i for i, ch in enumerate(raw_field) if ch in _AMBIGUOUS_PAIRS]
    for edits in range(1, min(max_edits, len(candidate_positions)) + 1):
        for positions in itertools.combinations(candidate_positions, edits):
            replacements_list = [_AMBIGUOUS_PAIRS[raw_field[p]] for p in positions]
            for combo in itertools.product(*replacements_list):
                chars = list(raw_field)
                for pos, rep in zip(positions, combo):
                    chars[pos] = rep
                cand = "".join(chars)
                if compute_check_digit(cand) == expected_cd:
                    return cand, True

    return raw_field, False


def _parse_yymmdd(raw_yymmdd: str, is_expiry: bool) -> str:
    digits = _fix_digits(raw_yymmdd)
    if len(digits) != 6 or not digits.isdigit():
        return ""
    yy = int(digits[0:2])
    mm = int(digits[2:4])
    dd = int(digits[4:6])
    today = date.today()
    cur_yy = today.year % 100

    if is_expiry:
        year = 2000 + yy if yy <= cur_yy + 25 else 1900 + yy
    else:
        year = 1900 + yy if yy > cur_yy else 2000 + yy

    try:
        parsed = date(year, mm, dd)
        return parsed.isoformat()
    except ValueError:
        return ""


def _title_words(s: str) -> str:
    words = [w for w in re.split(r"[\s<]+", s) if w]
    return " ".join(w.capitalize() for w in words)


def parse_td3_pair(raw_line1: str, raw_line2: str, today: date | None = None) -> PassportParseResult | None:
    l1_norm = _normalize_mrz_chars(raw_line1)
    l2_norm = _normalize_mrz_chars(raw_line2)

    if len(l1_norm) < 28 or len(l2_norm) < 34:
        return None

    l1 = _align_line1(l1_norm)
    l2 = _align_line2(l2_norm)

    if not l1.startswith("P"):
        return None

    issuing_code = _fix_alpha(l1[2:5]).replace("<", "")
    name_zone = _fix_alpha(l1[5:44])

    if "<<" in name_zone:
        surname_raw, given_raw = name_zone.split("<<", 1)
    else:
        parts = [p for p in name_zone.split("<") if p]
        surname_raw = parts[0] if parts else ""
        given_raw = " ".join(parts[1:]) if len(parts) > 1 else ""

    last_name = _title_words(surname_raw)
    first_name = _title_words(given_raw)
    full_name = " ".join(p for p in (first_name, last_name) if p)

    # Line 2 TD3 specification (44 chars)
    raw_doc = l2[0:9]
    raw_doc_cd = _fix_digits(l2[9:10])
    nat_code = _fix_alpha(l2[10:13]).replace("<", "")
    raw_dob = _fix_digits(l2[13:19])
    raw_dob_cd = _fix_digits(l2[19:20])
    sex_raw = l2[20:21]
    raw_exp = _fix_digits(l2[21:27])
    raw_exp_cd = _fix_digits(l2[27:28])
    personal_zone = l2[28:42]
    personal_cd = _fix_digits(l2[42:43])
    composite_cd = _fix_digits(l2[43:44])

    doc_fixed, doc_ok = _repair_field_with_check_digit(raw_doc, raw_doc_cd, max_edits=2)
    dob_fixed, dob_ok = _repair_field_with_check_digit(raw_dob, raw_dob_cd, max_edits=1)
    exp_fixed, exp_ok = _repair_field_with_check_digit(raw_exp, raw_exp_cd, max_edits=1)

    composite_payload = f"{doc_fixed}{raw_doc_cd}{dob_fixed}{raw_dob_cd}{exp_fixed}{raw_exp_cd}{personal_zone}{personal_cd}"
    comp_ok = composite_cd.isdigit() and compute_check_digit(composite_payload) == composite_cd

    if sex_raw in ("F", "P"):
        gender = "F"
        prefix = "Ms."
    elif sex_raw in ("M", "H"):
        gender = "M"
        prefix = "Mr."
    else:
        gender = "X"
        prefix = "Mr."

    passport_no = doc_fixed.replace("<", "").strip()
    dob_iso = _parse_yymmdd(dob_fixed, is_expiry=False)
    exp_iso = _parse_yymmdd(exp_fixed, is_expiry=True)

    _, nationality = resolve_country(nat_code or issuing_code)

    ref_today = today or date.today()
    warnings: list[str] = []
    is_expired = False
    expires_soon = False
    if exp_iso:
        exp_date = datetime.strptime(exp_iso, "%Y-%m-%d").date()
        days_left = (exp_date - ref_today).days
        if days_left < 0:
            is_expired = True
            warnings.append(f"Passport expired on {exp_iso}.")
        elif days_left <= 183:
            expires_soon = True
            warnings.append(f"Passport expires in {days_left} days ({exp_iso}) — under 6 months validity.")

    mrz_verified = doc_ok and dob_ok and exp_ok and bool(passport_no) and bool(dob_iso) and bool(exp_iso)
    checks_passed = sum([doc_ok, dob_ok, exp_ok, comp_ok])

    if mrz_verified and comp_ok:
        confidence = "high"
    elif checks_passed >= 2 and passport_no:
        confidence = "medium"
        if not mrz_verified:
            warnings.append("Some MRZ check digits could not be fully verified — please review extracted fields.")
    else:
        confidence = "low"
        warnings.append("Low MRZ verification confidence — please double check all fields carefully.")

    repaired_l2 = (
        f"{doc_fixed}{raw_doc_cd}{l2[10:13]}{dob_fixed}{raw_dob_cd}"
        f"{sex_raw}{exp_fixed}{raw_exp_cd}{personal_zone}{personal_cd}{composite_cd}"
    )

    return PassportParseResult(
        prefix=prefix,
        first_name=first_name,
        last_name=last_name,
        full_name=full_name,
        passport_number=passport_no,
        date_of_birth=dob_iso,
        expiry_date=exp_iso,
        nationality_code=nat_code or issuing_code,
        nationality=nationality,
        issuing_country_code=issuing_code,
        gender=gender,
        mrz_line1=l1,
        mrz_line2=repaired_l2,
        mrz_verified=mrz_verified,
        passport_check_valid=doc_ok,
        dob_check_valid=dob_ok,
        expiry_check_valid=exp_ok,
        composite_check_valid=comp_ok,
        confidence=confidence,
        is_expired=is_expired,
        expires_within_six_months=expires_soon,
        warnings=warnings,
    )


def score_result(res: PassportParseResult) -> int:
    return (
        (100 if res.mrz_verified else 0)
        + (40 if res.composite_check_valid else 0)
        + (20 if res.passport_check_valid else 0)
        + (15 if res.dob_check_valid else 0)
        + (15 if res.expiry_check_valid else 0)
        + (10 if res.full_name else 0)
        + (5 if res.nationality else 0)
    )


def find_best_td3_from_lines(lines: Iterable[str]) -> PassportParseResult | None:
    normalized = [_normalize_mrz_chars(x) for x in lines if x and len(x.strip()) >= 12]
    if not normalized:
        return None

    best: PassportParseResult | None = None
    best_score = -1

    expanded = list(normalized)
    for i in range(len(normalized) - 1):
        combined = normalized[i] + normalized[i + 1]
        if 36 <= len(combined) <= 56:
            expanded.append(combined)

    p_indices = [
        i for i, l in enumerate(expanded)
        if ("P<" in l[:6] or (l.startswith("P") and ("<" in l or len(l) >= 34)))
    ]
    for idx in p_indices:
        for offset in range(1, min(4, len(expanded) - idx)):
            cand = parse_td3_pair(expanded[idx], expanded[idx + offset])
            if cand is None:
                continue
            sc = score_result(cand)
            if sc > best_score:
                best_score = sc
                best = cand

    return best
