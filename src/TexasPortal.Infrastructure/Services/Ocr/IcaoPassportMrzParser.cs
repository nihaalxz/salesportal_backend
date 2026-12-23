using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TexasPortal.Infrastructure.Services.Ocr;

public sealed record ParsedMrzOutcome(
    bool Found,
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
    bool CompositeCheckValid
);

/// <summary>
/// Deterministic ICAO 9303 TD3 MRZ check-digit verifier, field reconciler,
/// and 3-letter country-to-nationality mapper.
/// </summary>
public static partial class IcaoPassportMrzParser
{
    private static readonly int[] Weights = { 7, 3, 1 };

    private static readonly Dictionary<char, char> ToDigitMap = new()
    {
        ['O'] = '0',
        ['Q'] = '0',
        ['D'] = '0',
        ['I'] = '1',
        ['L'] = '1',
        ['Z'] = '2',
        ['S'] = '5',
        ['G'] = '6',
        ['B'] = '8'
    };

    private static readonly Dictionary<char, char> ToAlphaMap = new()
    {
        ['0'] = 'O',
        ['1'] = 'I',
        ['2'] = 'Z',
        ['5'] = 'S',
        ['6'] = 'G',
        ['8'] = 'B'
    };

    private static readonly Dictionary<char, char[]> AmbiguousPairs = new()
    {
        ['O'] = new[] { '0' },
        ['0'] = new[] { 'O', 'D', 'Q' },
        ['Q'] = new[] { '0' },
        ['D'] = new[] { '0' },
        ['I'] = new[] { '1' },
        ['1'] = new[] { 'I', 'L' },
        ['L'] = new[] { '1' },
        ['Z'] = new[] { '2' },
        ['2'] = new[] { 'Z' },
        ['S'] = new[] { '5' },
        ['5'] = new[] { 'S' },
        ['G'] = new[] { '6' },
        ['6'] = new[] { 'G' },
        ['B'] = new[] { '8' },
        ['8'] = new[] { 'B' }
    };

    private static readonly IReadOnlyDictionary<string, (string Country, string Nationality)> CountryMap =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["AFG"] = ("Afghanistan", "Afghan"),
            ["ALB"] = ("Albania", "Albanian"),
            ["DZA"] = ("Algeria", "Algerian"),
            ["AND"] = ("Andorra", "Andorran"),
            ["AGO"] = ("Angola", "Angolan"),
            ["ARG"] = ("Argentina", "Argentine"),
            ["ARM"] = ("Armenia", "Armenian"),
            ["AUS"] = ("Australia", "Australian"),
            ["AUT"] = ("Austria", "Austrian"),
            ["AZE"] = ("Azerbaijan", "Azerbaijani"),
            ["BHS"] = ("Bahamas", "Bahamian"),
            ["BHR"] = ("Bahrain", "Bahraini"),
            ["BGD"] = ("Bangladesh", "Bangladeshi"),
            ["BRB"] = ("Barbados", "Barbadian"),
            ["BLR"] = ("Belarus", "Belarusian"),
            ["BEL"] = ("Belgium", "Belgian"),
            ["BLZ"] = ("Belize", "Belizean"),
            ["BEN"] = ("Benin", "Beninese"),
            ["BTN"] = ("Bhutan", "Bhutanese"),
            ["BOL"] = ("Bolivia", "Bolivian"),
            ["BIH"] = ("Bosnia and Herzegovina", "Bosnian/Herzegovinian"),
            ["BWA"] = ("Botswana", "Motswana"),
            ["BRA"] = ("Brazil", "Brazilian"),
            ["BRN"] = ("Brunei", "Bruneian"),
            ["BGR"] = ("Bulgaria", "Bulgarian"),
            ["BFA"] = ("Burkina Faso", "Burkinabe"),
            ["BDI"] = ("Burundi", "Burundian"),
            ["KHM"] = ("Cambodia", "Cambodian"),
            ["CMR"] = ("Cameroon", "Cameroonian"),
            ["CAN"] = ("Canada", "Canadian"),
            ["CHL"] = ("Chile", "Chilean"),
            ["CHN"] = ("China", "Chinese"),
            ["COL"] = ("Colombia", "Colombian"),
            ["CRI"] = ("Costa Rica", "Costa Rican"),
            ["HRV"] = ("Croatia", "Croatian"),
            ["CUB"] = ("Cuba", "Cuban"),
            ["CYP"] = ("Cyprus", "Cypriot"),
            ["CZE"] = ("Czechia", "Czech"),
            ["DNK"] = ("Denmark", "Danish"),
            ["DOM"] = ("Dominican Republic", "Dominican"),
            ["ECU"] = ("Ecuador", "Ecuadorian"),
            ["EGY"] = ("Egypt", "Egyptian"),
            ["SLV"] = ("El Salvador", "Salvadoran"),
            ["EST"] = ("Estonia", "Estonian"),
            ["ETH"] = ("Ethiopia", "Ethiopian"),
            ["FIN"] = ("Finland", "Finnish"),
            ["FRA"] = ("France", "French"),
            ["GEO"] = ("Georgia", "Georgian"),
            ["DEU"] = ("Germany", "German"),
            ["D"] = ("Germany", "German"),
            ["GHA"] = ("Ghana", "Ghanaian"),
            ["GRC"] = ("Greece", "Greek"),
            ["GTM"] = ("Guatemala", "Guatemalan"),
            ["HND"] = ("Honduras", "Honduran"),
            ["HKG"] = ("Hong Kong", "Hong Konger"),
            ["HUN"] = ("Hungary", "Hungarian"),
            ["ISL"] = ("Iceland", "Icelandic"),
            ["IND"] = ("India", "Indian"),
            ["IDN"] = ("Indonesia", "Indonesian"),
            ["IRN"] = ("Iran", "Iranian"),
            ["IRQ"] = ("Iraq", "Iraqi"),
            ["IRL"] = ("Ireland", "Irish"),
            ["ISR"] = ("Israel", "Israeli"),
            ["ITA"] = ("Italy", "Italian"),
            ["JAM"] = ("Jamaica", "Jamaican"),
            ["JPN"] = ("Japan", "Japanese"),
            ["JOR"] = ("Jordan", "Jordanian"),
            ["KAZ"] = ("Kazakhstan", "Kazakhstani"),
            ["KEN"] = ("Kenya", "Kenyan"),
            ["KWT"] = ("Kuwait", "Kuwaiti"),
            ["KGZ"] = ("Kyrgyzstan", "Kyrgyzstani"),
            ["LBN"] = ("Lebanon", "Lebanese"),
            ["LBY"] = ("Libya", "Libyan"),
            ["LTU"] = ("Lithuania", "Lithuanian"),
            ["LUX"] = ("Luxembourg", "Luxembourgish"),
            ["MYS"] = ("Malaysia", "Malaysian"),
            ["MDV"] = ("Maldives", "Maldivian"),
            ["MLT"] = ("Malta", "Maltese"),
            ["MEX"] = ("Mexico", "Mexican"),
            ["MDA"] = ("Moldova", "Moldovan"),
            ["MNG"] = ("Mongolia", "Mongolian"),
            ["MAR"] = ("Morocco", "Moroccan"),
            ["MMR"] = ("Myanmar", "Burmese"),
            ["NPL"] = ("Nepal", "Nepalese"),
            ["NLD"] = ("Netherlands", "Dutch"),
            ["NZL"] = ("New Zealand", "New Zealander"),
            ["NGA"] = ("Nigeria", "Nigerian"),
            ["NOR"] = ("Norway", "Norwegian"),
            ["OMN"] = ("Oman", "Omani"),
            ["PAK"] = ("Pakistan", "Pakistani"),
            ["PSE"] = ("Palestine", "Palestinian"),
            ["PAN"] = ("Panama", "Panamanian"),
            ["PRY"] = ("Paraguay", "Paraguayan"),
            ["PER"] = ("Peru", "Peruvian"),
            ["PHL"] = ("Philippines", "Filipino"),
            ["POL"] = ("Poland", "Polish"),
            ["PRT"] = ("Portugal", "Portuguese"),
            ["QAT"] = ("Qatar", "Qatari"),
            ["ROU"] = ("Romania", "Romanian"),
            ["RUS"] = ("Russia", "Russian"),
            ["RWA"] = ("Rwanda", "Rwandan"),
            ["SAU"] = ("Saudi Arabia", "Saudi Arabian"),
            ["SEN"] = ("Senegal", "Senegalese"),
            ["SRB"] = ("Serbia", "Serbian"),
            ["SGP"] = ("Singapore", "Singaporean"),
            ["SVK"] = ("Slovakia", "Slovak"),
            ["SVN"] = ("Slovenia", "Slovenian"),
            ["ZAF"] = ("South Africa", "South African"),
            ["KOR"] = ("South Korea", "South Korean"),
            ["ESP"] = ("Spain", "Spanish"),
            ["LKA"] = ("Sri Lanka", "Sri Lankan"),
            ["SDN"] = ("Sudan", "Sudanese"),
            ["SWE"] = ("Sweden", "Swedish"),
            ["CHE"] = ("Switzerland", "Swiss"),
            ["SYR"] = ("Syria", "Syrian"),
            ["TWN"] = ("Taiwan", "Taiwanese"),
            ["TJK"] = ("Tajikistan", "Tajikistani"),
            ["TZA"] = ("Tanzania", "Tanzanian"),
            ["THA"] = ("Thailand", "Thai"),
            ["TUN"] = ("Tunisia", "Tunisian"),
            ["TUR"] = ("Turkey", "Turkish"),
            ["TKM"] = ("Turkmenistan", "Turkmenistani"),
            ["UGA"] = ("Uganda", "Ugandan"),
            ["UKR"] = ("Ukraine", "Ukrainian"),
            ["ARE"] = ("United Arab Emirates", "Emirati"),
            ["GBR"] = ("United Kingdom", "British"),
            ["USA"] = ("United States", "American"),
            ["URY"] = ("Uruguay", "Uruguayan"),
            ["UZB"] = ("Uzbekistan", "Uzbekistani"),
            ["VEN"] = ("Venezuela", "Venezuelan"),
            ["VNM"] = ("Vietnam", "Vietnamese"),
            ["YEM"] = ("Yemen", "Yemeni"),
            ["ZMB"] = ("Zambia", "Zambian"),
            ["ZWE"] = ("Zimbabwe", "Zimbabwean")
        };

    [GeneratedRegex(@"P[<A-Z][A-Z0-9<]{2,}")]
    private static partial Regex Line1StartRegex();

    [GeneratedRegex(@"([A-Z0-9<]{3})([0-9OQDILZGSB]{7})([MFPHX<1])([0-9OQDILZGSB]{7})")]
    private static partial Regex Line2AnchorRegex();

    [GeneratedRegex(@"[^A-Z0-9<]")]
    private static partial Regex NonMrzCharRegex();

    [GeneratedRegex(@"[\s<]+")]
    private static partial Regex NameSepRegex();

    public static (string Country, string Nationality) ResolveNationality(string? icaoCodeOrName)
    {
        if (string.IsNullOrWhiteSpace(icaoCodeOrName))
            return (string.Empty, string.Empty);

        var clean = icaoCodeOrName.Replace("<", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        if (CountryMap.TryGetValue(clean, out var match))
            return match;

        // Also allow matching by country name if code wasn't supplied
        foreach (var kv in CountryMap.Values)
        {
            if (string.Equals(kv.Country, icaoCodeOrName.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kv.Nationality, icaoCodeOrName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return kv;
            }
        }

        return (string.Empty, clean);
    }

    public static char ComputeCheckDigit(string value)
    {
        var total = 0;
        for (var i = 0; i < value.Length; i++)
        {
            total += CharValue(value[i]) * Weights[i % 3];
        }
        return (char)('0' + (total % 10));
    }

    public static ParsedMrzOutcome? TryParseTd3(string? rawLine1, string? rawLine2, DateOnly? today = null)
    {
        if (string.IsNullOrWhiteSpace(rawLine1) || string.IsNullOrWhiteSpace(rawLine2))
            return null;

        var l1Norm = NormalizeMrzChars(rawLine1);
        var l2Norm = NormalizeMrzChars(rawLine2);

        if (l1Norm.Length < 28 || l2Norm.Length < 34)
            return null;

        var l1 = AlignLine1(l1Norm);
        var l2 = AlignLine2(l2Norm);

        if (!l1.StartsWith('P'))
            return null;

        var issuingCode = FixAlpha(l1.Substring(2, 3)).Replace("<", string.Empty, StringComparison.Ordinal);
        var nameZone = FixAlpha(l1.Substring(5, 39));

        string surnameRaw;
        string givenRaw;
        var sepIdx = nameZone.IndexOf("<<", StringComparison.Ordinal);
        if (sepIdx >= 0)
        {
            surnameRaw = nameZone[..sepIdx];
            givenRaw = nameZone[(sepIdx + 2)..];
        }
        else
        {
            var parts = nameZone.Split('<', StringSplitOptions.RemoveEmptyEntries);
            surnameRaw = parts.Length > 0 ? parts[0] : string.Empty;
            givenRaw = parts.Length > 1 ? string.Join(" ", parts.Skip(1)) : string.Empty;
        }

        var lastName = TitleWords(surnameRaw);
        var firstName = TitleWords(givenRaw);
        var fullName = string.Join(" ", new[] { firstName, lastName }.Where(p => !string.IsNullOrWhiteSpace(p)));

        var rawDoc = l2.Substring(0, 9);
        var rawDocCd = FixDigits(l2.Substring(9, 1))[0];
        var natCode = FixAlpha(l2.Substring(10, 3)).Replace("<", string.Empty, StringComparison.Ordinal);
        var rawDob = FixDigits(l2.Substring(13, 6));
        var rawDobCd = FixDigits(l2.Substring(19, 1))[0];
        var sexRaw = l2[20];
        var rawExp = FixDigits(l2.Substring(21, 6));
        var rawExpCd = FixDigits(l2.Substring(27, 1))[0];
        var personalZone = l2.Substring(28, 14);
        var personalCd = FixDigits(l2.Substring(42, 1))[0];
        var compositeCd = FixDigits(l2.Substring(43, 1))[0];

        var (docFixed, docOk) = RepairFieldWithCheckDigit(rawDoc, rawDocCd, maxEdits: 2);
        var (dobFixed, dobOk) = RepairFieldWithCheckDigit(rawDob, rawDobCd, maxEdits: 1);
        var (expFixed, expOk) = RepairFieldWithCheckDigit(rawExp, rawExpCd, maxEdits: 1);

        var compositePayload = $"{docFixed}{rawDocCd}{dobFixed}{rawDobCd}{expFixed}{rawExpCd}{personalZone}{personalCd}";
        var compOk = char.IsDigit(compositeCd) && ComputeCheckDigit(compositePayload) == compositeCd;

        var (gender, prefix) = sexRaw switch
        {
            'F' or 'P' => ("F", "Ms."),
            'M' or 'H' => ("M", "Mr."),
            _ => ("X", "Mr.")
        };

        var passportNo = docFixed.Replace("<", string.Empty, StringComparison.Ordinal).Trim();
        var refToday = today ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var dobIso = ParseYyMmDd(dobFixed, isExpiry: false, refToday);
        var expIso = ParseYyMmDd(expFixed, isExpiry: true, refToday);

        var (_, nationality) = ResolveNationality(string.IsNullOrWhiteSpace(natCode) ? issuingCode : natCode);
        var mrzVerified = docOk && dobOk && expOk &&
                          !string.IsNullOrEmpty(passportNo) &&
                          !string.IsNullOrEmpty(dobIso) &&
                          !string.IsNullOrEmpty(expIso);

        var repairedL2 = $"{docFixed}{rawDocCd}{l2.Substring(10, 3)}{dobFixed}{rawDobCd}{sexRaw}{expFixed}{rawExpCd}{personalZone}{personalCd}{compositeCd}";

        return new ParsedMrzOutcome(
            Found: true,
            Prefix: prefix,
            FirstName: firstName,
            LastName: lastName,
            FullName: fullName,
            PassportNumber: passportNo,
            DateOfBirth: dobIso,
            ExpiryDate: expIso,
            NationalityCode: string.IsNullOrWhiteSpace(natCode) ? issuingCode : natCode,
            Nationality: nationality,
            IssuingCountryCode: issuingCode,
            Gender: gender,
            MrzLine1: l1,
            MrzLine2: repairedL2,
            MrzVerified: mrzVerified,
            PassportCheckValid: docOk,
            DobCheckValid: dobOk,
            ExpiryCheckValid: expOk,
            CompositeCheckValid: compOk
        );
    }

    public static (bool IsExpired, bool ExpiresWithinSixMonths, IReadOnlyList<string> Warnings) EvaluateValidity(
        string? expiryDateIso,
        bool mrzFound,
        bool mrzVerified,
        bool compositeCheckValid,
        bool passportCheckValid,
        bool dobCheckValid,
        bool expiryCheckValid,
        DateOnly? today = null)
    {
        var refToday = today ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var warnings = new List<string>();
        var isExpired = false;
        var expiresSoon = false;

        if (!string.IsNullOrWhiteSpace(expiryDateIso) &&
            DateOnly.TryParseExact(expiryDateIso.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expDate))
        {
            var daysLeft = expDate.DayNumber - refToday.DayNumber;
            if (daysLeft < 0)
            {
                isExpired = true;
                warnings.Add($"Passport expired on {expiryDateIso}.");
            }
            else if (daysLeft <= 183)
            {
                expiresSoon = true;
                warnings.Add($"Passport expires in {daysLeft} days ({expiryDateIso}) — under 6 months validity.");
            }
        }

        if (!mrzFound)
        {
            warnings.Add("MRZ machine-readable lines were not clearly visible — please review extracted fields.");
        }
        else if (!mrzVerified)
        {
            var failed = new List<string>();
            if (!passportCheckValid) failed.Add("passport number");
            if (!dobCheckValid) failed.Add("date of birth");
            if (!expiryCheckValid) failed.Add("expiry date");
            if (!compositeCheckValid && failed.Count == 0) failed.Add("composite check");
            warnings.Add(failed.Count > 0
                ? $"MRZ check digit mismatch on {string.Join(", ", failed)} — please verify manually."
                : "Some MRZ check digits could not be verified — please review extracted fields.");
        }

        return (isExpired, expiresSoon, warnings);
    }

    private static int CharValue(char ch)
    {
        if (ch == '<') return 0;
        if (ch is >= '0' and <= '9') return ch - '0';
        if (ch is >= 'A' and <= 'Z') return ch - 'A' + 10;
        return 0;
    }

    private static string NormalizeMrzChars(string line)
    {
        var noWs = Regex.Replace(line.Trim().ToUpperInvariant(), @"\s+", string.Empty);
        noWs = noWs.Replace('«', '<').Replace('‹', '<').Replace('(', '<');
        return NonMrzCharRegex().Replace(noWs, "<");
    }

    private static string FixDigits(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
            sb.Append(ToDigitMap.TryGetValue(ch, out var mapped) ? mapped : ch);
        return sb.ToString();
    }

    private static string FixAlpha(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
            sb.Append(ToAlphaMap.TryGetValue(ch, out var mapped) ? mapped : ch);
        return sb.ToString();
    }

    private static string AlignLine1(string l1)
    {
        var m = Line1StartRegex().Match(l1);
        if (m.Success && m.Index > 0 && m.Index <= 6)
            l1 = l1[m.Index..];

        return l1.Length >= 44 ? l1[..44] : l1.PadRight(44, '<');
    }

    private static string AlignLine2(string l2)
    {
        var m = Line2AnchorRegex().Match(l2);
        if (m.Success)
        {
            var natStart = m.Index;
            if (natStart > 10)
            {
                var shift = natStart - 10;
                if (shift <= 6)
                    l2 = l2[shift..];
            }
            else if (natStart is 8 or 9)
            {
                l2 = new string('<', 10 - natStart) + l2;
            }
        }

        return l2.Length >= 44 ? l2[..44] : l2.PadRight(44, '<');
    }

    private static (string Fixed, bool Valid) RepairFieldWithCheckDigit(string rawField, char expectedCd, int maxEdits)
    {
        if (!char.IsDigit(expectedCd))
            return (rawField, false);

        if (ComputeCheckDigit(rawField) == expectedCd)
            return (rawField, true);

        var candidatePositions = new List<int>();
        for (var i = 0; i < rawField.Length; i++)
        {
            if (AmbiguousPairs.ContainsKey(rawField[i]))
                candidatePositions.Add(i);
        }

        var maxK = Math.Min(maxEdits, candidatePositions.Count);
        for (var k = 1; k <= maxK; k++)
        {
            if (TryRepairCombinations(rawField.ToCharArray(), candidatePositions, 0, k, expectedCd, out var repaired))
                return (repaired, true);
        }

        return (rawField, false);
    }

    private static bool TryRepairCombinations(
        char[] buffer,
        List<int> positions,
        int startPosIdx,
        int remainingEdits,
        char expectedCd,
        out string repaired)
    {
        if (remainingEdits == 0)
        {
            var cand = new string(buffer);
            if (ComputeCheckDigit(cand) == expectedCd)
            {
                repaired = cand;
                return true;
            }
            repaired = string.Empty;
            return false;
        }

        for (var i = startPosIdx; i <= positions.Count - remainingEdits; i++)
        {
            var charIdx = positions[i];
            var orig = buffer[charIdx];
            foreach (var rep in AmbiguousPairs[orig])
            {
                buffer[charIdx] = rep;
                if (TryRepairCombinations(buffer, positions, i + 1, remainingEdits - 1, expectedCd, out repaired))
                    return true;
            }
            buffer[charIdx] = orig;
        }

        repaired = string.Empty;
        return false;
    }

    private static string ParseYyMmDd(string rawYyMmDd, bool isExpiry, DateOnly refToday)
    {
        var digits = FixDigits(rawYyMmDd);
        if (digits.Length != 6 || !digits.All(char.IsDigit))
            return string.Empty;

        var yy = int.Parse(digits[..2], CultureInfo.InvariantCulture);
        var mm = int.Parse(digits.Substring(2, 2), CultureInfo.InvariantCulture);
        var dd = int.Parse(digits.Substring(4, 2), CultureInfo.InvariantCulture);
        var curYy = refToday.Year % 100;

        var year = isExpiry
            ? (yy <= curYy + 25 ? 2000 + yy : 1900 + yy)
            : (yy > curYy ? 1900 + yy : 2000 + yy);

        try
        {
            return new DateOnly(year, mm, dd).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return string.Empty;
        }
    }

    private static string TitleWords(string raw)
    {
        var parts = NameSepRegex().Split(raw)
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w[1..].ToLowerInvariant() : string.Empty));
        return string.Join(" ", parts);
    }
}
