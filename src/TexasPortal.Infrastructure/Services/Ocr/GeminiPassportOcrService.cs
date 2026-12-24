using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TexasPortal.Application.Sales.Ocr;
using TexasPortal.Contracts.Sales.Ocr;

namespace TexasPortal.Infrastructure.Services.Ocr;

/// <summary>
/// Exception thrown when upstream OCR providers are temporarily overloaded or rate-limited.
/// Inherits from <see cref="InvalidOperationException"/> so existing callers remain compatible.
/// </summary>
public sealed class PassportOcrTransientException : InvalidOperationException
{
    public HttpStatusCode? UpstreamStatusCode { get; }

    public PassportOcrTransientException(string message, HttpStatusCode? upstreamStatusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        UpstreamStatusCode = upstreamStatusCode;
    }
}

/// <summary>
/// Extracts structured passport fields and verbatim ICAO MRZ lines using Google Gemini Vision
/// (with automatic transient retry and multi-model fallback), then verifies check digits &amp; validity deterministically in C#.
/// Never logs API keys, raw passport images, passport numbers, or dates of birth.
/// </summary>
public sealed class GeminiPassportOcrService : IPassportOcrService
{
    public const string HttpClientName = "GeminiPassportOcrClient";
    private const int MaxBytes = 15 * 1024 * 1024;
    private static readonly string[] DefaultFallbackModels =
    {
        "gemini-3.1-flash-lite",
        "gemini-3.5-flash",
        "gemini-3-flash-preview"
    };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<GeminiPassportOcrService> _logger;

    public GeminiPassportOcrService(
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<GeminiPassportOcrService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    private string BaseUrl =>
        (_config["PassportOcr:Gemini:BaseUrl"] ?? "https://generativelanguage.googleapis.com/v1beta").TrimEnd('/');

    private string Model =>
        string.IsNullOrWhiteSpace(_config["PassportOcr:Gemini:Model"])
            ? "gemini-3.5-flash-lite"
            : _config["PassportOcr:Gemini:Model"]!.Trim();

    private string ThinkingLevel =>
        string.IsNullOrWhiteSpace(_config["PassportOcr:Gemini:ThinkingLevel"])
            ? "LOW"
            : _config["PassportOcr:Gemini:ThinkingLevel"]!.Trim().ToUpperInvariant();

    private int TimeoutSeconds =>
        int.TryParse(_config["PassportOcr:Gemini:TimeoutSeconds"], out var sec) && sec > 0
            ? Math.Clamp(sec, 10, 120)
            : 45;

    private int RetryDelayMs =>
        int.TryParse(_config["PassportOcr:Gemini:RetryDelayMs"], out var ms) && ms >= 0
            ? Math.Clamp(ms, 0, 5000)
            : 300;

    private IReadOnlyList<string> BuildModelCandidates()
    {
        var list = new List<string> { Model };
        var section = _config.GetSection("PassportOcr:Gemini:FallbackModels");
        var children = section.GetChildren().ToList();

        if (children.Count > 0)
        {
            foreach (var child in children)
            {
                AddModelIfMissing(list, child.Value);
            }
        }
        else if (!string.IsNullOrWhiteSpace(section.Value))
        {
            foreach (var part in section.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                AddModelIfMissing(list, part);
            }
        }
        else if (!(bool.TryParse(_config["PassportOcr:Gemini:DisableDefaultFallbacks"], out var disabled) && disabled))
        {
            foreach (var fallback in DefaultFallbackModels)
            {
                AddModelIfMissing(list, fallback);
            }
        }

        return list;
    }

    private static void AddModelIfMissing(List<string> list, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return;
        var clean = candidate.Trim();
        if (!list.Any(m => m.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(clean);
        }
    }

    private string? ResolveApiKey()
    {
        return FirstNonEmpty(
            _config["PassportOcr:Gemini:ApiKey"],
            _config["GEMINI_API_KEY"],
            _config["Gemini:ApiKey"]);
    }

    public async Task<PassportOcrStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        var modelEndpoint = $"{BaseUrl}/models/{Model}";
        var apiKey = ResolveApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new PassportOcrStatusResponse(
                IsAvailable: false,
                Endpoint: modelEndpoint,
                RapidOcrReady: false,
                TesseractReady: false,
                Error: "Gemini OCR API key is not configured (set PassportOcr:Gemini:ApiKey or GEMINI_API_KEY)."
            );
        }

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            client.Timeout = TimeSpan.FromSeconds(6);

            using var req = new HttpRequestMessage(HttpMethod.Get, modelEndpoint);
            req.Headers.Add("x-goog-api-key", apiKey);

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new PassportOcrStatusResponse(
                    IsAvailable: false,
                    Endpoint: modelEndpoint,
                    RapidOcrReady: false,
                    TesseractReady: false,
                    Error: $"Gemini model check failed with HTTP {(int)resp.StatusCode}."
                );
            }

            return new PassportOcrStatusResponse(
                IsAvailable: true,
                Endpoint: modelEndpoint,
                RapidOcrReady: false,
                TesseractReady: false,
                Error: null
            );
        }
        catch (Exception ex)
        {
            return new PassportOcrStatusResponse(
                IsAvailable: false,
                Endpoint: modelEndpoint,
                RapidOcrReady: false,
                TesseractReady: false,
                Error: $"Gemini OCR service unreachable: {ex.Message}"
            );
        }
    }

    public async Task<PassportOcrResultDto> ExtractPassportAsync(
        byte[] fileBytes,
        string fileName,
        string? contentType,
        CancellationToken ct = default)
    {
        if (fileBytes == null || fileBytes.Length == 0)
            throw new ArgumentException("Uploaded passport file is empty.");

        if (fileBytes.Length > MaxBytes)
            throw new ArgumentException("Passport file exceeds 15 MB limit.");

        var apiKey = ResolveApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Gemini OCR API key is not configured.");

        var mimeType = ResolveMimeType(fileBytes, fileName, contentType);
        var models = BuildModelCandidates();
        var client = _httpClientFactory.CreateClient(HttpClientName);

        var attempts = new List<string>(models.Count + 1);
        attempts.AddRange(models);
        if (models.Count > 0)
        {
            // One final retry of the primary model in case all pools suffered a brief spike.
            attempts.Add(models[0]);
        }

        string? succeededModel = null;
        string rawBody = string.Empty;
        HttpStatusCode? lastStatus = null;
        string? lastUpstreamMsg = null;
        var sawRateLimit = false;
        var sawServiceUnavailable = false;
        var sawTimeoutOrNetwork = false;

        for (var i = 0; i < attempts.Count; i++)
        {
            if (i > 0 && RetryDelayMs > 0)
            {
                var delayMs = i == attempts.Count - 1
                    ? Math.Min(RetryDelayMs * 2, 1500)
                    : RetryDelayMs;
                await Task.Delay(delayMs, ct);
            }

            var candidateModel = attempts[i];
            var endpoint = $"{BaseUrl}/models/{candidateModel}:generateContent";
            var payload = BuildGeminiRequestPayload(fileBytes, mimeType, candidateModel, ThinkingLevel);

            var perAttemptSec = models.Count > 1 ? Math.Min(TimeoutSeconds, 20) : TimeoutSeconds;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(perAttemptSec));

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };
            req.Headers.Add("x-goog-api-key", apiKey);

            HttpResponseMessage resp;
            try
            {
                resp = await client.SendAsync(req, timeoutCts.Token);
                rawBody = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                sawTimeoutOrNetwork = true;
                _logger.LogWarning("Gemini passport OCR timed out after {TimeoutSeconds}s on model {Model} for extension {Extension}",
                    perAttemptSec, candidateModel, Path.GetExtension(fileName ?? string.Empty));
                continue;
            }
            catch (HttpRequestException ex)
            {
                sawTimeoutOrNetwork = true;
                lastUpstreamMsg = ex.Message;
                _logger.LogWarning(ex, "Gemini passport OCR network error on model {Model}", candidateModel);
                continue;
            }

            using (resp)
            {
                if (resp.IsSuccessStatusCode)
                {
                    succeededModel = candidateModel;
                    break;
                }

                lastStatus = resp.StatusCode;
                lastUpstreamMsg = ExtractGoogleErrorMessage(rawBody);
                _logger.LogWarning("Gemini passport OCR model {Model} returned HTTP {StatusCode}: {Message}",
                    candidateModel, (int)resp.StatusCode, lastUpstreamMsg);

                if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    throw new InvalidOperationException($"Gemini OCR authentication failed: {lastUpstreamMsg}");

                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    sawRateLimit = true;
                    continue;
                }

                if (resp.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError)
                {
                    sawServiceUnavailable = true;
                    continue;
                }

                if (resp.StatusCode == HttpStatusCode.NotFound && i < attempts.Count - 1)
                {
                    // Fallback model may have been deprecated or renamed; try next candidate.
                    continue;
                }

                throw new InvalidOperationException($"Passport OCR failed ({(int)resp.StatusCode}): {lastUpstreamMsg}");
            }
        }

        if (string.IsNullOrWhiteSpace(succeededModel))
        {
            if (sawServiceUnavailable)
                throw new PassportOcrTransientException(
                    "Passport scanner service is temporarily busy. Please try again in a few seconds.",
                    lastStatus ?? HttpStatusCode.ServiceUnavailable);

            if (sawRateLimit)
                throw new PassportOcrTransientException(
                    "Gemini OCR rate limit reached. Please retry in a few seconds.",
                    HttpStatusCode.TooManyRequests);

            if (sawTimeoutOrNetwork)
                throw new PassportOcrTransientException(
                    $"Passport OCR could not reach the scanning service{(string.IsNullOrWhiteSpace(lastUpstreamMsg) ? "." : $": {lastUpstreamMsg}")}",
                    HttpStatusCode.ServiceUnavailable);

            throw new InvalidOperationException($"Passport OCR failed ({(int?)lastStatus ?? 500}): {lastUpstreamMsg}");
        }

        var jsonText = ExtractCandidateText(rawBody);
        if (string.IsNullOrWhiteSpace(jsonText))
            throw new InvalidOperationException("Gemini OCR returned an empty extraction result.");

        GeminiPassportExtractionPayload? extracted;
        try
        {
            extracted = JsonSerializer.Deserialize<GeminiPassportExtractionPayload>(jsonText, JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to deserialize Gemini passport JSON output");
            throw new InvalidOperationException("Gemini OCR returned malformed JSON output.");
        }

        if (extracted == null)
            throw new InvalidOperationException("Gemini OCR returned null output.");

        if (!extracted.IsPassport)
        {
            var reason = string.IsNullOrWhiteSpace(extracted.FailureReason)
                ? "The uploaded document does not appear to be a valid passport bio-data page."
                : extracted.FailureReason.Trim();
            throw new InvalidOperationException(reason);
        }

        return ReconcileAndValidate(extracted, succeededModel);
    }

    internal static PassportOcrResultDto ReconcileAndValidate(
        GeminiPassportExtractionPayload extracted,
        string modelName,
        DateOnly? todayOverride = null)
    {
        var mrz = IcaoPassportMrzParser.TryParseTd3(extracted.MrzLine1, extracted.MrzLine2, todayOverride);

        var visualFirst = NormalizePersonName(extracted.FirstName);
        var visualLast = NormalizePersonName(extracted.LastName);
        var visualPassport = NormalizePassportNumber(extracted.PassportNumber);
        var visualDob = NormalizeIsoDate(extracted.DateOfBirth);
        var visualExp = NormalizeIsoDate(extracted.ExpiryDate);
        var visualGender = NormalizeGender(extracted.Gender);
        var visualNatCode = (extracted.NationalityCode ?? string.Empty).Replace("<", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        var visualIssCode = (extracted.IssuingCountryCode ?? string.Empty).Replace("<", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();

        string firstName;
        string lastName;
        string passportNumber;
        string dob;
        string expiryDate;
        string nationalityCode;
        string issuingCountryCode;
        string gender;
        string mrzLine1 = mrz?.MrzLine1 ?? (extracted.MrzLine1 ?? string.Empty).Trim().ToUpperInvariant();
        string mrzLine2 = mrz?.MrzLine2 ?? (extracted.MrzLine2 ?? string.Empty).Trim().ToUpperInvariant();
        bool mrzFound = mrz is { Found: true };
        bool mrzVerified = mrz is { MrzVerified: true };
        bool passportCheckValid = mrz is { PassportCheckValid: true };
        bool dobCheckValid = mrz is { DobCheckValid: true };
        bool expiryCheckValid = mrz is { ExpiryCheckValid: true };
        bool compositeCheckValid = mrz is { CompositeCheckValid: true };

        if (mrz != null)
        {
            // Keep visual name if non-empty because TD3 line 1 truncates long names at 39 chars
            firstName = !string.IsNullOrWhiteSpace(visualFirst) ? visualFirst : mrz.FirstName;
            lastName = !string.IsNullOrWhiteSpace(visualLast) ? visualLast : mrz.LastName;

            passportNumber = passportCheckValid && !string.IsNullOrWhiteSpace(mrz.PassportNumber)
                ? mrz.PassportNumber
                : FirstNonEmpty(visualPassport, mrz.PassportNumber) ?? string.Empty;

            dob = dobCheckValid && !string.IsNullOrWhiteSpace(mrz.DateOfBirth)
                ? mrz.DateOfBirth
                : FirstNonEmpty(visualDob, mrz.DateOfBirth) ?? string.Empty;

            expiryDate = expiryCheckValid && !string.IsNullOrWhiteSpace(mrz.ExpiryDate)
                ? mrz.ExpiryDate
                : FirstNonEmpty(visualExp, mrz.ExpiryDate) ?? string.Empty;

            nationalityCode = FirstNonEmpty(
                mrzVerified ? mrz.NationalityCode : null,
                visualNatCode,
                mrz.NationalityCode,
                mrz.IssuingCountryCode) ?? string.Empty;

            issuingCountryCode = FirstNonEmpty(mrz.IssuingCountryCode, visualIssCode, nationalityCode) ?? string.Empty;
            gender = FirstNonEmpty(mrz.Gender is "M" or "F" ? mrz.Gender : null, visualGender, mrz.Gender) ?? "X";
        }
        else
        {
            firstName = visualFirst;
            lastName = visualLast;
            passportNumber = visualPassport;
            dob = visualDob;
            expiryDate = visualExp;
            nationalityCode = FirstNonEmpty(visualNatCode, visualIssCode) ?? string.Empty;
            issuingCountryCode = FirstNonEmpty(visualIssCode, nationalityCode) ?? string.Empty;
            gender = visualGender;
        }

        if (string.IsNullOrWhiteSpace(passportNumber) &&
            string.IsNullOrWhiteSpace(firstName) &&
            string.IsNullOrWhiteSpace(lastName))
        {
            throw new InvalidOperationException("No readable passport bio-data fields could be extracted from the image.");
        }

        var fullName = string.Join(" ", new[] { firstName, lastName }.Where(p => !string.IsNullOrWhiteSpace(p)));
        var (_, nationality) = IcaoPassportMrzParser.ResolveNationality(nationalityCode);
        if (string.IsNullOrWhiteSpace(nationality) && !string.IsNullOrWhiteSpace(extracted.Nationality))
            nationality = extracted.Nationality.Trim();

        var prefix = gender == "F" ? "Ms." : "Mr.";

        var (isExpired, expiresWithinSixMonths, warnings) = IcaoPassportMrzParser.EvaluateValidity(
            expiryDate,
            mrzFound,
            mrzVerified,
            compositeCheckValid,
            passportCheckValid,
            dobCheckValid,
            expiryCheckValid,
            todayOverride);

        string confidence;
        if (mrzVerified && (compositeCheckValid || (passportCheckValid && dobCheckValid && expiryCheckValid)))
        {
            confidence = "high";
        }
        else if (!string.IsNullOrWhiteSpace(passportNumber) && (!string.IsNullOrWhiteSpace(dob) || !string.IsNullOrWhiteSpace(fullName)))
        {
            confidence = "medium";
        }
        else
        {
            confidence = "low";
        }

        var engineUsed = mrzFound
            ? $"{modelName}+icao-mrz"
            : $"{modelName}+visual";

        return new PassportOcrResultDto(
            Prefix: prefix,
            FirstName: firstName,
            LastName: lastName,
            FullName: fullName,
            PassportNumber: passportNumber,
            DateOfBirth: dob,
            ExpiryDate: expiryDate,
            NationalityCode: nationalityCode,
            Nationality: nationality,
            IssuingCountryCode: issuingCountryCode,
            Gender: gender,
            MrzLine1: mrzLine1,
            MrzLine2: mrzLine2,
            MrzVerified: mrzVerified,
            PassportCheckValid: passportCheckValid,
            DobCheckValid: dobCheckValid,
            ExpiryCheckValid: expiryCheckValid,
            CompositeCheckValid: compositeCheckValid,
            Confidence: confidence,
            IsExpired: isExpired,
            ExpiresWithinSixMonths: expiresWithinSixMonths,
            Warnings: warnings,
            EngineUsed: engineUsed);
    }

    private static object BuildGeminiRequestPayload(byte[] fileBytes, string mimeType, string modelName, string thinkingLevel)
    {
        const string prompt = """
You are a high-precision passport document reader for a travel agency ERP.
Read the uploaded passport bio-data image or PDF (handle any rotation, skewness, glare, or scan compression).
1. Determine whether the document contains a passport bio-data page (`isPassport`). If not (e.g., blank page, invoice, selfie, unrelated photo), set `isPassport: false` and explain in `failureReason`.
2. Extract both the visual bio-data fields AND the 2-line TD3 Machine Readable Zone (MRZ) verbatim from the bottom of the passport page:
   - `firstName`: Given name(s) in English Latin letters, Title Case. Do not include titles like Mr/Ms.
   - `lastName`: Surname/family name in English Latin letters, Title Case.
   - `passportNumber`: Uppercase alphanumeric passport number with no spaces or hyphens.
   - `dateOfBirth`: ISO `YYYY-MM-DD`.
   - `expiryDate`: ISO `YYYY-MM-DD`.
   - `nationalityCode`: ISO 3166-1 alpha-3 / ICAO 3-letter nationality code (e.g., `IND`, `BHR`, `PAK`, `GBR`, `USA`, `PHL`, `SAU`, `EGY`, `ARE`).
   - `nationality`: English demonym (e.g., `Indian`, `Bahraini`).
   - `issuingCountryCode`: ICAO 3-letter issuing state code.
   - `gender`: `M`, `F`, or `X`.
   - `mrzLine1`: Exact 44-character TD3 MRZ line 1 starting with `P` (using `<` filler characters), or empty string if no MRZ is visible.
   - `mrzLine2`: Exact 44-character TD3 MRZ line 2 (using `<` filler characters and check digits verbatim), or empty string if no MRZ is visible.
Never invent characters you cannot read; return empty string for unreadable fields.
""";

        var generationConfig = new Dictionary<string, object?>
        {
            ["responseMimeType"] = "application/json",
            ["responseSchema"] = new
            {
                type = "OBJECT",
                properties = new
                {
                    isPassport = new { type = "BOOLEAN" },
                    failureReason = new { type = "STRING" },
                    firstName = new { type = "STRING" },
                    lastName = new { type = "STRING" },
                    passportNumber = new { type = "STRING" },
                    dateOfBirth = new { type = "STRING" },
                    expiryDate = new { type = "STRING" },
                    nationalityCode = new { type = "STRING" },
                    nationality = new { type = "STRING" },
                    issuingCountryCode = new { type = "STRING" },
                    gender = new { type = "STRING" },
                    mrzLine1 = new { type = "STRING" },
                    mrzLine2 = new { type = "STRING" }
                },
                required = new[]
                {
                    "isPassport",
                    "firstName",
                    "lastName",
                    "passportNumber",
                    "dateOfBirth",
                    "expiryDate",
                    "nationalityCode",
                    "gender",
                    "mrzLine1",
                    "mrzLine2"
                }
            }
        };

        if (modelName.StartsWith("gemini-3", StringComparison.OrdinalIgnoreCase))
        {
            generationConfig["thinkingConfig"] = new { thinkingLevel };
        }
        else if (modelName.StartsWith("gemini-2.5", StringComparison.OrdinalIgnoreCase))
        {
            generationConfig["thinkingConfig"] = new { thinkingBudget = 0 };
        }

        return new
        {
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new { text = prompt },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = mimeType,
                                data = Convert.ToBase64String(fileBytes)
                            }
                        }
                    }
                }
            },
            generationConfig
        };
    }

    private static string ResolveMimeType(byte[] bytes, string? fileName, string? contentType)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46)
            return "application/pdf";
        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return "image/jpeg";
        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            return "image/webp";

        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => !string.IsNullOrWhiteSpace(contentType) ? contentType : "image/jpeg"
        };
    }

    private static string ExtractCandidateText(string rawBody)
    {
        using var doc = JsonDocument.Parse(rawBody);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            return string.Empty;
        }

        var first = candidates[0];
        if (!first.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                sb.Append(textEl.GetString());
        }

        return sb.ToString().Trim();
    }

    private static string ExtractGoogleErrorMessage(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
            return "Empty upstream error response.";

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("error", out var err) &&
                err.TryGetProperty("message", out var msg) &&
                msg.ValueKind == JsonValueKind.String)
            {
                return msg.GetString() ?? rawBody;
            }
        }
        catch (JsonException)
        {
        }

        return rawBody.Length > 300 ? rawBody[..300] : rawBody;
    }

    private static string NormalizePersonName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var parts = value.Trim()
            .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w =>
            {
                var letters = w.Trim();
                return char.ToUpperInvariant(letters[0]) + (letters.Length > 1 ? letters[1..].ToLowerInvariant() : string.Empty);
            });
        return string.Join(" ", parts);
    }

    private static string NormalizePassportNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string NormalizeIsoDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        var formats = new[] { "yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "yyyy/MM/dd", "dd MMM yyyy" };
        if (DateOnly.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        return string.Empty;
    }

    private static string NormalizeGender(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "X";

        var ch = char.ToUpperInvariant(value.Trim()[0]);
        return ch switch
        {
            'M' => "M",
            'F' => "F",
            _ => "X"
        };
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
                return candidate.Trim();
        }
        return null;
    }

    internal sealed class GeminiPassportExtractionPayload
    {
        [JsonPropertyName("isPassport")]
        public bool IsPassport { get; set; }

        [JsonPropertyName("failureReason")]
        public string? FailureReason { get; set; }

        [JsonPropertyName("firstName")]
        public string? FirstName { get; set; }

        [JsonPropertyName("lastName")]
        public string? LastName { get; set; }

        [JsonPropertyName("passportNumber")]
        public string? PassportNumber { get; set; }

        [JsonPropertyName("dateOfBirth")]
        public string? DateOfBirth { get; set; }

        [JsonPropertyName("expiryDate")]
        public string? ExpiryDate { get; set; }

        [JsonPropertyName("nationalityCode")]
        public string? NationalityCode { get; set; }

        [JsonPropertyName("nationality")]
        public string? Nationality { get; set; }

        [JsonPropertyName("issuingCountryCode")]
        public string? IssuingCountryCode { get; set; }

        [JsonPropertyName("gender")]
        public string? Gender { get; set; }

        [JsonPropertyName("mrzLine1")]
        public string? MrzLine1 { get; set; }

        [JsonPropertyName("mrzLine2")]
        public string? MrzLine2 { get; set; }
    }
}
