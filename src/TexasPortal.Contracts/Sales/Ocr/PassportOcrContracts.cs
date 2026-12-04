using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Ocr;

public sealed record PassportOcrStatusResponse(
    bool IsAvailable,
    string Endpoint,
    bool RapidOcrReady,
    bool TesseractReady,
    string? Error = null
);

public sealed record PassportOcrResultDto(
    string Prefix,
    string FirstName,
    string LastName,
    string FullName,
    string PassportNumber,
    string DateOfBirth,
    string ExpiryDate,
    string NationalityCode,
    string Nationality,
    string IssuingCountryCode,
    string Gender,
    string MrzLine1,
    string MrzLine2,
    bool MrzVerified,
    bool PassportCheckValid,
    bool DobCheckValid,
    bool ExpiryCheckValid,
    bool CompositeCheckValid,
    string Confidence,
    bool IsExpired,
    bool ExpiresWithinSixMonths,
    IReadOnlyList<string> Warnings,
    string EngineUsed
);
