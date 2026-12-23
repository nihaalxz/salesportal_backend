using System;

namespace TexasVisaChecker.Contracts;

public sealed record VisaCheckRequest(
    string ApplicationReference,
    string PassportNumber,
    string Nationality,
    DateTime DateOfBirth,
    string GovernmentApplicationNo,
    bool AllowAutomatedSubmission = false
);
