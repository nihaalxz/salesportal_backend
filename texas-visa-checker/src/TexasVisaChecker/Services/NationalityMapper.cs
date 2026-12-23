using System;
using System.Collections.Generic;
using System.Linq;

namespace TexasVisaChecker.Services;

public sealed record NationalityOption(string Value, string Label);

public static class NationalityMapper
{
    // Verified option codes & labels from https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e
    public static readonly IReadOnlyDictionary<string, string> OfficialCodeToLabel =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AIA"] = "Anguilla", ["ABW"] = "Aruba", ["AFG"] = "Afghanistan", ["ALB"] = "Albania",
            ["DZA"] = "Algeria", ["AND"] = "Andorra", ["AGO"] = "Angola", ["ATG"] = "Antigua and Barbuda",
            ["ARG"] = "Argentina", ["ARM"] = "Armenia", ["AUS"] = "Australia", ["AUT"] = "Austria",
            ["AZE"] = "Azerbaijan", ["BHS"] = "Bahamas", ["BGD"] = "Bangladesh", ["BRB"] = "Barbados",
            ["BLR"] = "Belarus", ["BEL"] = "Belgium", ["BLZ"] = "Belize", ["BEN"] = "Benin",
            ["BMU"] = "Bermuda", ["BTN"] = "Bhutan", ["BOL"] = "Bolivia", ["BIH"] = "Bosnia and Herzegovina",
            ["BWA"] = "Botswana", ["BRA"] = "Brazil", ["BRN"] = "Brunei", ["BGR"] = "Bulgaria",
            ["BFA"] = "Burkina Faso", ["BDI"] = "Burundi", ["KHM"] = "Cambodia", ["CMR"] = "Cameroon",
            ["CAN"] = "Canada", ["CPV"] = "Cape Verde", ["CBB"] = "Caribbean Netherlands", ["CYM"] = "Cayman Islands",
            ["CAF"] = "Central African Republic", ["TCD"] = "Chad", ["CHL"] = "Chile", ["CHN"] = "China",
            ["COL"] = "Colombia", ["COM"] = "Comoros", ["COG"] = "Congo", ["COD"] = "Congo - Democratic Republic of the",
            ["COK"] = "Cook Islands", ["CRI"] = "Costa Rica", ["CIV"] = "Cote d'Ivoire", ["HRV"] = "Croatia (local name: Hrvatska)",
            ["CUB"] = "Cuba", ["CYP"] = "Cyprus", ["CZE"] = "Czech Republic", ["CSK"] = "Czechoslovakia",
            ["CUW"] = "Curacao", ["DNK"] = "Denmark", ["DJI"] = "Djibouti", ["DMA"] = "Dominica",
            ["DOM"] = "Dominican Republic", ["ECU"] = "Ecuador", ["EGY"] = "Egypt", ["SLV"] = "El Salvador",
            ["GNQ"] = "Equatorial Guinea", ["ERI"] = "Eritrea", ["EST"] = "Estonia", ["ETH"] = "Ethiopia",
            ["FLK"] = "Falkland Islands (Malvinas)", ["FJI"] = "Fiji", ["FIN"] = "Finland", ["FRA"] = "France",
            ["GUF"] = "French Guiana", ["PYF"] = "French Polynesia", ["GAB"] = "Gabon", ["GMB"] = "Gambia",
            ["GEO"] = "Georgia", ["D"] = "Germany", ["GHA"] = "Ghana", ["GIB"] = "Gibraltar",
            ["GRC"] = "Greece", ["GRL"] = "Greenland", ["GRD"] = "Grenada", ["GUM"] = "Guam",
            ["GTM"] = "Guatemala", ["GIN"] = "Guinea", ["GNB"] = "Guinea-Bissau", ["GLP"] = "Guadeloupe",
            ["GUY"] = "Guyana", ["HTI"] = "Haiti", ["HND"] = "Honduras", ["HKG"] = "Hong Kong, China",
            ["HUN"] = "Hungary", ["IMN"] = "Isle of Man", ["IOW"] = "Isle of Wight", ["ISL"] = "Iceland",
            ["IND"] = "India", ["IDN"] = "Indonesia", ["IRN"] = "Iran (Islamic Republic of)", ["IRQ"] = "Iraq",
            ["IRL"] = "Ireland", ["ISR"] = "Israel", ["ITA"] = "Italy", ["JAM"] = "Jamaica",
            ["JPN"] = "Japan", ["JOR"] = "Jordan", ["KAZ"] = "Kazakhstan", ["KEN"] = "Kenya",
            ["KIR"] = "Kiribati", ["PRK"] = "Korea - Democratic Peoples Republic of", ["KOR"] = "Korea - Republic of",
            ["RKS"] = "Kosovo", ["KGZ"] = "Kyrgyzstan", ["LAO"] = "Lao People's Democratic Republic",
            ["LVA"] = "Latvia", ["LBN"] = "Lebanon", ["LSO"] = "Lesotho", ["LBR"] = "Liberia",
            ["LBY"] = "Libyan Arab Jamahiriya", ["LIE"] = "Liechtenstein", ["LTU"] = "Lithuania", ["LUX"] = "Luxembourg",
            ["MAC"] = "Macau, China", ["MKD"] = "Macedonia - Former Yugoslav Republic of", ["MDG"] = "Madagascar",
            ["MWI"] = "Malawi", ["MYS"] = "Malaysia", ["MDV"] = "Maldives", ["MLI"] = "Mali",
            ["MLT"] = "Malta", ["MHL"] = "Marshall Islands", ["MTQ"] = "Martinique", ["MRT"] = "Mauritania",
            ["MUS"] = "Mauritius", ["MEX"] = "Mexico", ["FSM"] = "Micronesia - Federated States Of",
            ["MDA"] = "Moldova - Republic of", ["MCO"] = "Monaco", ["MNG"] = "Mongolia", ["MNE"] = "Montenegro",
            ["MSR"] = "Montserrat", ["MAR"] = "Morocco", ["MOZ"] = "Mozambique", ["MMR"] = "Myanmar",
            ["NAM"] = "Namibia", ["NRU"] = "Nauru", ["NPL"] = "Nepal", ["NLD"] = "Netherlands",
            ["ANT"] = "Netherlands Antilles", ["NCL"] = "New Caledonia", ["NZL"] = "New Zealand", ["NIC"] = "Nicaragua",
            ["NER"] = "Niger", ["NGA"] = "Nigeria", ["NIU"] = "Niue", ["NOR"] = "Norway",
            ["PAK"] = "Pakistan", ["PLW"] = "Palau", ["PSE"] = "Palestine", ["PAN"] = "Panama",
            ["PNG"] = "Papua New Guinea", ["PRY"] = "Paraguay", ["PER"] = "Peru", ["PHL"] = "Philippines",
            ["PCN"] = "Pitcairn", ["POL"] = "Poland", ["PRT"] = "Portugal", ["PRI"] = "Puerto Rico",
            ["REU"] = "Reunion", ["ROU"] = "Romania", ["RUS"] = "Russian Federation", ["RWA"] = "Rwanda",
            ["BLM"] = "Saint Barthelemy", ["MAF"] = "Saint Martin", ["KNA"] = "Saint Kitts and Nevis",
            ["LCA"] = "Saint Lucia", ["VCT"] = "Saint Vincent and the Grenadines", ["WSM"] = "Samoa",
            ["SMR"] = "San Marino", ["STP"] = "Sao Tome and Principe", ["SEN"] = "Senegal", ["SRB"] = "Serbia",
            ["SYC"] = "Seychelles", ["SLE"] = "Sierra Leone", ["SGP"] = "Singapore", ["SXM"] = "Sint Maarten",
            ["SVK"] = "Slovakia (Slovak Republic)", ["SVN"] = "Slovenia", ["SLB"] = "Solomon Islands",
            ["SOM"] = "Somalia", ["ZAF"] = "South Africa", ["SSD"] = "South Sudan, Republic of", ["ESP"] = "Spain",
            ["LKA"] = "Sri Lanka", ["SHN"] = "St. Helena", ["SDN"] = "Sudan", ["SUR"] = "Suriname",
            ["SWZ"] = "Swaziland", ["SWE"] = "Sweden", ["CHE"] = "Switzerland", ["SYR"] = "Syrian Arab Republic",
            ["TWN"] = "Taiwan, China", ["TJK"] = "Tajikistan", ["TZA"] = "Tanzania - United Republic of",
            ["THA"] = "Thailand", ["TMP"] = "Timor-Leste - Democratic Republic of", ["TGO"] = "Togo",
            ["TON"] = "Tonga", ["TTO"] = "Trinidad and Tobago", ["TUN"] = "Tunisia", ["TUR"] = "Turkey",
            ["TKM"] = "Turkmenistan", ["TCA"] = "Turks and Caicos Islands", ["TUV"] = "Tuvalu", ["UGA"] = "Uganda",
            ["UKR"] = "Ukraine", ["GBR"] = "United Kingdom", ["UNO"] = "United Nations Organization",
            ["USA"] = "United States of America", ["URY"] = "Uruguay", ["UZB"] = "Uzbekistan",
            ["VUT"] = "Vanuatu", ["VAT"] = "Vatican City", ["VEN"] = "Venezuela", ["VNM"] = "Vietnam",
            ["VGB"] = "Virgin Islands (British)", ["VIR"] = "Virgin Islands (U.S.)", ["YEM"] = "Yemen",
            ["YUG"] = "Yugoslavia", ["ZAR"] = "Zaire", ["ZMB"] = "Zambia", ["ZWE"] = "Zimbabwe"
        };

    private static readonly Dictionary<string, string> AliasesToOfficialCode =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["INDIAN"] = "IND", ["IN"] = "IND", ["INDIA"] = "IND",
            ["PAKISTANI"] = "PAK", ["PK"] = "PAK", ["PAKISTAN"] = "PAK",
            ["BANGLADESHI"] = "BGD", ["BD"] = "BGD", ["BANGLADESH"] = "BGD",
            ["FILIPINO"] = "PHL", ["PHILIPPINE"] = "PHL", ["PH"] = "PHL", ["PHILIPPINES"] = "PHL",
            ["EGYPTIAN"] = "EGY", ["EG"] = "EGY", ["EGYPT"] = "EGY",
            ["NEPALI"] = "NPL", ["NEPALESE"] = "NPL", ["NP"] = "NPL", ["NEPAL"] = "NPL",
            ["SRI LANKAN"] = "LKA", ["LK"] = "LKA", ["SRI LANKA"] = "LKA",
            ["BRITISH"] = "GBR", ["UK"] = "GBR", ["GB"] = "GBR", ["UNITED KINGDOM"] = "GBR", ["ENGLISH"] = "GBR",
            ["AMERICAN"] = "USA", ["US"] = "USA", ["UNITED STATES"] = "USA",
            ["CANADIAN"] = "CAN", ["CA"] = "CAN",
            ["AUSTRALIAN"] = "AUS", ["AU"] = "AUS",
            ["GERMAN"] = "D", ["DE"] = "D", ["DEU"] = "D", ["GERMANY"] = "D",
            ["FRENCH"] = "FRA", ["FR"] = "FRA",
            ["ITALIAN"] = "ITA", ["IT"] = "ITA",
            ["SPANISH"] = "ESP", ["ES"] = "ESP",
            ["JORDANIAN"] = "JOR", ["JO"] = "JOR",
            ["LEBANESE"] = "LBN", ["LB"] = "LBN",
            ["SYRIAN"] = "SYR", ["SY"] = "SYR",
            ["YEMENI"] = "YEM", ["YE"] = "YEM",
            ["SUDANESE"] = "SDN", ["SD"] = "SDN",
            ["TUNISIAN"] = "TUN", ["TN"] = "TUN",
            ["MOROCCAN"] = "MAR", ["MA"] = "MAR",
            ["ALGERIAN"] = "DZA", ["DZ"] = "DZA",
            ["TURKISH"] = "TUR", ["TR"] = "TUR",
            ["INDONESIAN"] = "IDN", ["ID"] = "IDN",
            ["MALAYSIAN"] = "MYS", ["MY"] = "MYS",
            ["THAI"] = "THA", ["TH"] = "THA",
            ["CHINESE"] = "CHN", ["CN"] = "CHN",
            ["JAPANESE"] = "JPN", ["JP"] = "JPN",
            ["KOREAN"] = "KOR", ["SOUTH KOREAN"] = "KOR", ["KR"] = "KOR",
            ["RUSSIAN"] = "RUS", ["RU"] = "RUS",
            ["NIGERIAN"] = "NGA", ["NG"] = "NGA",
            ["KENYAN"] = "KEN", ["KE"] = "KEN",
            ["ETHIOPIAN"] = "ETH", ["ET"] = "ETH",
            ["SOUTH AFRICAN"] = "ZAF", ["ZA"] = "ZAF",
            ["PALESTINIAN"] = "PSE", ["PS"] = "PSE",
            ["IRAQI"] = "IRQ", ["IQ"] = "IRQ",
            ["IRANIAN"] = "IRN", ["IR"] = "IRN",
            ["AFGHAN"] = "AFG", ["AF"] = "AFG",
            ["VIETNAMESE"] = "VNM", ["VN"] = "VNM"
        };

    public static string? ResolveOptionValue(
        string? applicantNationality,
        IReadOnlyList<NationalityOption>? liveOptions = null)
    {
        if (string.IsNullOrWhiteSpace(applicantNationality)) return null;

        var trimmed = applicantNationality.Trim();
        var optionsPool = liveOptions is { Count: > 0 }
            ? liveOptions.Where(o => !string.IsNullOrWhiteSpace(o.Value) && o.Value != "---").ToList()
            : OfficialCodeToLabel.Select(kvp => new NationalityOption(kvp.Key, kvp.Value)).ToList();

        // 1. Direct code match (e.g., "IND", "D")
        var byCode = optionsPool.FirstOrDefault(o =>
            string.Equals(o.Value, trimmed, StringComparison.OrdinalIgnoreCase));
        if (byCode != null) return byCode.Value;

        // 2. Alias/demonym map (e.g., "Indian" -> "IND", "German" -> "D")
        if (AliasesToOfficialCode.TryGetValue(trimmed, out var mappedCode))
        {
            var matched = optionsPool.FirstOrDefault(o =>
                string.Equals(o.Value, mappedCode, StringComparison.OrdinalIgnoreCase));
            if (matched != null) return matched.Value;
        }

        // 3. Exact label match (e.g., "India", "United Kingdom")
        var byExactLabel = optionsPool.FirstOrDefault(o =>
            string.Equals(o.Label.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
        if (byExactLabel != null) return byExactLabel.Value;

        // 4. Safe prefix/suffix strip ("Republic of India", etc.) — exact whole word match only
        var normalized = trimmed.ToLowerInvariant();
        var byWordMatch = optionsPool.FirstOrDefault(o =>
        {
            var labelLower = o.Label.Trim().ToLowerInvariant();
            return labelLower == normalized ||
                   (labelLower.Length >= 4 && normalized.Contains(labelLower, StringComparison.Ordinal)) ||
                   (normalized.Length >= 4 && labelLower.StartsWith(normalized + " ", StringComparison.Ordinal));
        });

        return byWordMatch?.Value;
    }

    public static string ResolveMonthOptionValue(DateTime dob) => dob.Month switch
    {
        1 => "JAN",
        2 => "FEB",
        3 => "MAR",
        4 => "APR",
        5 => "MAY",
        6 => "JUN",
        7 => "JUL",
        8 => "AUG",
        9 => "SEP",
        10 => "OCT",
        11 => "NOV",
        12 => "DEC",
        _ => throw new ArgumentOutOfRangeException(nameof(dob))
    };

    public static string ResolveDayOptionValue(DateTime dob) => dob.Day.ToString();

    public static string ResolveYearOptionValue(DateTime dob) => dob.Year.ToString();
}
