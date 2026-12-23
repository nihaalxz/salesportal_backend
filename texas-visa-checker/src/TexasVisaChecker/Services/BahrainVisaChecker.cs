using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using TexasVisaChecker.Contracts;

namespace TexasVisaChecker.Services;

public sealed class LiveVisaCheckerOptions
{
    public const string SectionName = "LiveVisaChecker";

    public bool Enabled { get; set; } = false;
    public bool AutomatedSubmissionEnabled { get; set; } = false;
    public bool InteractiveModeEnabled { get; set; } = false;
    public string AllowedOrigin { get; set; } = "https://www.evisa.gov.bh";
    public string EnquiryUrl { get; set; } = "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e";
    public int TimeoutSeconds { get; set; } = 60;
    public int InteractiveWaitSeconds { get; set; } = 120;
    public int MaxConcurrentChecks { get; set; } = 1;
    public string? BrowserExecutablePath { get; set; }
}

public interface IBahrainVisaChecker
{
    Task<VisaCheckResponse> CheckStatusAsync(VisaCheckRequest request, CancellationToken ct = default);
}

public sealed partial class BahrainVisaChecker : IBahrainVisaChecker
{
    [GeneratedRegex(@"^[A-Z0-9]{4,15}$")]
    private static partial Regex PassportRegex();

    [GeneratedRegex(@"^\d{1,10}$")]
    private static partial Regex ApplicationNoDigitsRegex();

    private readonly BrowserManager _browserManager;
    private readonly IOptionsMonitor<LiveVisaCheckerOptions> _options;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly ILogger<BahrainVisaChecker> _logger;

    public BahrainVisaChecker(
        BrowserManager browserManager,
        IOptionsMonitor<LiveVisaCheckerOptions> options,
        ILogger<BahrainVisaChecker> logger)
    {
        _browserManager = browserManager;
        _options = options;
        _logger = logger;
        var maxConc = Math.Clamp(options.CurrentValue.MaxConcurrentChecks, 1, 4);
        _concurrencyGate = new SemaphoreSlim(maxConc, maxConc);
    }

    public static VisaCheckResponse? PreValidateRequest(VisaCheckRequest request, string enquiryUrl)
    {
        var now = DateTime.UtcNow;
        var steps = new List<VisaCheckProgressEvent>
        {
            new("Retrieving applicant details", "Completed", now)
        };

        var cleanPassport = (request.PassportNumber ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(cleanPassport) || !PassportRegex().IsMatch(cleanPassport))
        {
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.MissingApplicantData, null, null, enquiryUrl, now, 0,
                false, false, "INVALID_PASSPORT",
                "Applicant passport number is missing or not alphanumeric (4–15 characters).",
                enquiryUrl, steps);
        }

        if (NationalityMapper.ResolveOptionValue(request.Nationality) == null)
        {
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.MissingApplicantData, null, null, enquiryUrl, now, 0,
                false, false, "UNMAPPED_NATIONALITY",
                $"Nationality '{request.Nationality}' could not be mapped to an official Bahrain eVisa dropdown option.",
                enquiryUrl, steps);
        }

        var currentYear = DateTime.UtcNow.Year;
        if (request.DateOfBirth.Year < 1905 || request.DateOfBirth.Year > currentYear)
        {
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.MissingApplicantData, null, null, enquiryUrl, now, 0,
                false, false, "INVALID_DOB",
                "Applicant date of birth is missing or outside valid range (1905–present).",
                enquiryUrl, steps);
        }

        var cleanAppNo = (request.GovernmentApplicationNo ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanAppNo) || !ApplicationNoDigitsRegex().IsMatch(cleanAppNo))
        {
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.InvalidApplicationReference, null, null, enquiryUrl, now, 0,
                false, false, "INVALID_APP_NO",
                "Government application number must be numeric (up to 10 digits) as required by the Bahrain eVisa portal.",
                enquiryUrl, steps);
        }

        return null;
    }

    public async Task<VisaCheckResponse> CheckStatusAsync(VisaCheckRequest request, CancellationToken ct = default)
    {
        var opts = _options.CurrentValue;
        var enquiryUrl = ValidateOfficialUrl(opts.EnquiryUrl, opts.AllowedOrigin);
        var sw = Stopwatch.StartNew();
        var steps = new List<VisaCheckProgressEvent>
        {
            new("Retrieving applicant details", "Completed", DateTime.UtcNow)
        };

        var validationFailure = PreValidateRequest(request, enquiryUrl);
        if (validationFailure != null)
        {
            return validationFailure;
        }

        if (!opts.Enabled)
        {
            sw.Stop();
            steps.Add(new("Awaiting verification if required", "Completed", DateTime.UtcNow));
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.VerificationRequired, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                true, false, "CHECKER_DISABLED",
                "Automated live browser enquiry is currently disabled by configuration. Use the official Bahrain eVisa link to verify interactively.",
                enquiryUrl, steps);
        }

        var useInteractiveHeaded = opts.InteractiveModeEnabled && (!opts.AutomatedSubmissionEnabled || !request.AllowAutomatedSubmission);
        var effectiveTimeoutSec = useInteractiveHeaded
            ? Math.Clamp(Math.Max(opts.TimeoutSeconds, opts.InteractiveWaitSeconds + 30), 15, 300)
            : Math.Clamp(opts.TimeoutSeconds, 10, 120);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeoutSec));

        bool lockAcquired = false;
        IBrowserContext? context = null;

        try
        {
            await _concurrencyGate.WaitAsync(timeoutCts.Token);
            lockAcquired = true;

            steps.Add(new("Connecting to government portal", "Completed", DateTime.UtcNow));
            context = await _browserManager.CreateIsolatedContextAsync(
                opts.AllowedOrigin,
                useInteractiveHeaded,
                opts.BrowserExecutablePath,
                timeoutCts.Token);
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout(Math.Min(effectiveTimeoutSec * 1000, 30000));

            var navResponse = await page.GotoAsync(enquiryUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = Math.Min(effectiveTimeoutSec * 1000, 30000)
            });

            if (navResponse == null || navResponse.Status >= 500)
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.WebsiteUnavailable, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    false, false, $"HTTP_{navResponse?.Status ?? 0}",
                    "Official Bahrain eVisa portal is currently unreachable.", enquiryUrl, steps);
            }

            if (navResponse.Status == 429)
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.RateLimited, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    false, false, "HTTP_429",
                    "Official Bahrain eVisa portal is temporarily rate-limiting requests.", enquiryUrl, steps);
            }

            // Confirm exact origin and form structure before interacting
            if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var loadedUri) ||
                !string.Equals($"{loadedUri.Scheme}://{loadedUri.Authority}", opts.AllowedOrigin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.VerificationRequired, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    true, false, "UNEXPECTED_REDIRECT",
                    "Official portal redirected outside the verified eVisa origin.", enquiryUrl, steps);
            }

            var initialHtml = await page.ContentAsync();
            var preCheck = VisaResultParser.ParseHtml(initialHtml, navResponse.Status);
            if (preCheck.VerificationRequired)
            {
                sw.Stop();
                steps.Add(new("Awaiting verification if required", "Completed", DateTime.UtcNow));
                return VisaResultValidator.Validate(request, preCheck, enquiryUrl, sw.ElapsedMilliseconds, steps);
            }

            var formLocator = page.Locator("form[name='inputForm']");
            var passportInput = formLocator.Locator("input[name='passportNumber']");
            var natSelect = formLocator.Locator("select[name='nationality']");
            var daySelect = formLocator.Locator("select[name='dayOfBirth']");
            var monthSelect = formLocator.Locator("select[name='monthOfBirth']");
            var yearSelect = formLocator.Locator("select[name='yearOfBirth']");
            var appNoInput = formLocator.Locator("input[name='applicationNo']");
            var submitBtn = formLocator.Locator("input[name='E1P']");

            if (await formLocator.CountAsync() == 0 ||
                await passportInput.CountAsync() == 0 ||
                await natSelect.CountAsync() == 0 ||
                await daySelect.CountAsync() == 0 ||
                await monthSelect.CountAsync() == 0 ||
                await yearSelect.CountAsync() == 0 ||
                await appNoInput.CountAsync() == 0 ||
                await submitBtn.CountAsync() == 0)
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.WebsiteLayoutChanged, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    false, false, "FORM_CONTROLS_MISSING",
                    "Expected Bahrain eVisa enquiry form controls were not found on the page.", enquiryUrl, steps);
            }

            steps.Add(new("Preparing enquiry", "Completed", DateTime.UtcNow));

            // Read live options to validate nationality code accurately
            var natJson = await natSelect.Locator("option").EvaluateAllAsync<string>(
                "els => JSON.stringify(els.map(e => ({ value: e.value || '', label: (e.textContent || '').trim() })))");
            var natOptionsRaw = System.Text.Json.JsonSerializer.Deserialize<NationalityOption[]>(
                natJson,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var natCode = NationalityMapper.ResolveOptionValue(request.Nationality, natOptionsRaw);
            if (string.IsNullOrWhiteSpace(natCode))
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.MissingApplicantData, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    false, false, "NATIONALITY_NOT_IN_LIVE_LIST",
                    $"Nationality '{request.Nationality}' was not available in the Bahrain eVisa nationality dropdown.",
                    enquiryUrl, steps);
            }

            var cleanPassport = request.PassportNumber.Trim().ToUpperInvariant();
            var dayVal = NationalityMapper.ResolveDayOptionValue(request.DateOfBirth);
            var monthVal = NationalityMapper.ResolveMonthOptionValue(request.DateOfBirth);
            var yearVal = NationalityMapper.ResolveYearOptionValue(request.DateOfBirth);
            var cleanAppNo = request.GovernmentApplicationNo.Trim();

            await passportInput.FillAsync(cleanPassport);
            await natSelect.SelectOptionAsync(new SelectOptionValue { Value = natCode });
            await daySelect.SelectOptionAsync(new SelectOptionValue { Value = dayVal });
            await monthSelect.SelectOptionAsync(new SelectOptionValue { Value = monthVal });
            await yearSelect.SelectOptionAsync(new SelectOptionValue { Value = yearVal });
            await appNoInput.FillAsync(cleanAppNo);

            // Validate populated DOM values
            if (!string.Equals(await passportInput.InputValueAsync(), cleanPassport, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(await natSelect.InputValueAsync(), natCode, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(await daySelect.InputValueAsync(), dayVal, StringComparison.Ordinal) ||
                !string.Equals(await monthSelect.InputValueAsync(), monthVal, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(await yearSelect.InputValueAsync(), yearVal, StringComparison.Ordinal) ||
                !string.Equals(await appNoInput.InputValueAsync(), cleanAppNo, StringComparison.Ordinal))
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.WebsiteLayoutChanged, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    false, false, "FORM_POPULATION_MISMATCH",
                    "Populated form values did not match expected applicant inputs.", enquiryUrl, steps);
            }

            // If unattended automated submission is disabled:
            // - If InteractiveModeEnabled == true, keep the headed Chromium window open for staff to manually review/submit (never auto-clicking Submit).
            // - Otherwise (production headless mode), return structured VerificationRequired immediately.
            if (!opts.AutomatedSubmissionEnabled || !request.AllowAutomatedSubmission)
            {
                if (!opts.InteractiveModeEnabled)
                {
                    sw.Stop();
                    steps.Add(new("Awaiting verification if required", "Completed", DateTime.UtcNow));
                    return new VisaCheckResponse(
                        false, LiveLookupOutcomes.VerificationRequired, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                        true, false, "MANUAL_SUBMISSION_REQUIRED",
                        "Enquiry fields were validated against the live Bahrain eVisa form. Interactive user submission/verification is required.",
                        enquiryUrl, steps);
                }

                return await WaitForManualInteractiveSubmissionAsync(
                    page, request, enquiryUrl, opts.InteractiveWaitSeconds, steps, sw, timeoutCts.Token);
            }

            // Check dynamically rendered CAPTCHA elements before clicking
            var hasCaptchaElement = await page.Locator(
                "iframe[src*='recaptcha'], iframe[src*='turnstile'], iframe[src*='hcaptcha'], .g-recaptcha, .h-captcha, img[src*='captcha']").CountAsync() > 0;
            if (hasCaptchaElement)
            {
                sw.Stop();
                steps.Add(new("Awaiting verification if required", "Completed", DateTime.UtcNow));
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.VerificationRequired, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    true, false, "CAPTCHA_DETECTED",
                    "The Bahrain eVisa page requires human CAPTCHA verification. Please complete the check directly on the official portal.",
                    enquiryUrl, steps);
            }

            steps.Add(new("Retrieving government response", "Completed", DateTime.UtcNow));

            // Submit only input[name="E1P"] inside the enquiry form and wait for POST navigation
            string? alertMessage = null;
            void OnDialog(object? _, IDialog dialog)
            {
                alertMessage ??= dialog.Message;
                _ = dialog.DismissAsync();
            }

            int postHttpStatus = 200;
            void OnPostResponse(object? _, IResponse resp)
            {
                if (string.Equals(resp.Request.Method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    postHttpStatus = resp.Status;
                }
            }

            page.Dialog += OnDialog;
            page.Response += OnPostResponse;
            try
            {
                await page.RunAndWaitForNavigationAsync(
                    async () => await submitBtn.ClickAsync(),
                    new PageRunAndWaitForNavigationOptions
                    {
                        WaitUntil = WaitUntilState.DOMContentLoaded,
                        Timeout = 25000
                    });
            }
            catch (TimeoutException) when (!string.IsNullOrWhiteSpace(alertMessage))
            {
                // Client-side portal JS blocked submission with an alert dialog
            }
            finally
            {
                page.Dialog -= OnDialog;
                page.Response -= OnPostResponse;
            }

            if (!string.IsNullOrWhiteSpace(alertMessage))
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.MissingApplicantData, null, VisaResultParser.RedactText(alertMessage, 160),
                    enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    false, false, "PORTAL_VALIDATION_ALERT",
                    $"Bahrain eVisa portal rejected the enquiry inputs: {VisaResultParser.RedactText(alertMessage, 140)}",
                    enquiryUrl, steps);
            }

            steps.Add(new("Validating result", "Completed", DateTime.UtcNow));
            var resultHtml = await page.ContentAsync();
            var parsed = VisaResultParser.ParseHtml(resultHtml, postHttpStatus);
            sw.Stop();
            steps.Add(new("Completed", "Completed", DateTime.UtcNow));

            _logger.LogInformation("Completed live Bahrain visa enquiry for {AppRef} with outcome {Outcome} in {ElapsedMs}ms",
                request.ApplicationReference, parsed.LookupOutcome, sw.ElapsedMilliseconds);

            return VisaResultValidator.Validate(request, parsed, enquiryUrl, sw.ElapsedMilliseconds, steps);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.Timeout, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                false, false, "TIMEOUT",
                $"Live Bahrain eVisa lookup timed out after {effectiveTimeoutSec} seconds.", enquiryUrl, steps);
        }
        catch (TimeoutException)
        {
            sw.Stop();
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.Timeout, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                false, false, "TIMEOUT",
                $"Live Bahrain eVisa lookup timed out after {effectiveTimeoutSec} seconds.", enquiryUrl, steps);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var safeMsg = VisaResultParser.RedactText(ex.Message, 160);
            _logger.LogWarning("Live Bahrain visa check error for {AppRef}: {Reason}", request.ApplicationReference, safeMsg);
            return new VisaCheckResponse(
                false, LiveLookupOutcomes.WebsiteUnavailable, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                false, false, "PORTAL_ERROR",
                "Unable to complete live check against the Bahrain eVisa portal right now.", enquiryUrl, steps);
        }
        finally
        {
            if (context != null)
            {
                try { await context.CloseAsync(); } catch { /* ignore cleanup error */ }
            }
            if (lockAcquired)
            {
                _concurrencyGate.Release();
            }
        }
    }

    private async Task<VisaCheckResponse> WaitForManualInteractiveSubmissionAsync(
        IPage page,
        VisaCheckRequest request,
        string enquiryUrl,
        int waitSeconds,
        List<VisaCheckProgressEvent> steps,
        Stopwatch sw,
        CancellationToken ct)
    {
        steps.Add(new("Awaiting verification if required", "Completed", DateTime.UtcNow));

        int? postResponseStatus = null;
        void OnResponse(object? _, IResponse resp)
        {
            if (string.Equals(resp.Request.Method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                postResponseStatus = resp.Status;
            }
        }
        page.Response += OnResponse;

        try
        {
            // Plant in-memory form marker & inject a visual-only instruction banner for authorized staff
            await page.EvaluateAsync("""
                () => {
                    window.__txInteractiveFormActive = true;
                    if (!document.getElementById('__texas_interactive_notice') && document.body) {
                        const bar = document.createElement('div');
                        bar.id = '__texas_interactive_notice';
                        bar.style.cssText = 'position:sticky;top:0;z-index:99999;background:#0f172a;color:#f8fafc;padding:10px 16px;font-family:system-ui,sans-serif;font-size:13px;border-bottom:3px solid #22c55e;display:flex;justify-content:space-between;align-items:center;';
                        bar.textContent = 'Texas AI Interactive Mode: Review pre-filled applicant details, complete verification if shown, and click Submit manually.';
                        document.body.prepend(bar);
                    }
                }
            """);

            var deadline = DateTime.UtcNow.AddSeconds(Math.Clamp(waitSeconds, 15, 240));
            bool submittedOrNavigated = false;

            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                if (page.IsClosed)
                {
                    sw.Stop();
                    return new VisaCheckResponse(
                        false, LiveLookupOutcomes.VerificationRequired, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                        true, false, "INTERACTIVE_WINDOW_CLOSED",
                        "Interactive browser window was closed before a government response was captured.",
                        enquiryUrl, steps);
                }

                if (postResponseStatus.HasValue)
                {
                    submittedOrNavigated = true;
                    break;
                }

                try
                {
                    var stateChanged = await page.EvaluateAsync<bool>(
                        "() => window.__txInteractiveFormActive !== true || !document.querySelector(\"form[name='inputForm']\")");
                    if (stateChanged)
                    {
                        submittedOrNavigated = true;
                        break;
                    }
                }
                catch (PlaywrightException)
                {
                    // Mid-navigation execution context destroyed -> submission/navigation just happened!
                    submittedOrNavigated = true;
                    break;
                }

                await Task.Delay(400, ct);
            }

            if (!submittedOrNavigated)
            {
                sw.Stop();
                return new VisaCheckResponse(
                    false, LiveLookupOutcomes.Timeout, null, null, enquiryUrl, DateTime.UtcNow, sw.ElapsedMilliseconds,
                    true, false, "INTERACTIVE_TIMEOUT",
                    "Timed out waiting for manual submission inside the interactive Chromium browser.",
                    enquiryUrl, steps);
            }

            try
            {
                await page.WaitForLoadStateAsync(LoadState.Load, new PageWaitForLoadStateOptions { Timeout = 15000 });
            }
            catch
            {
                // Proceed to capture current rendered DOM even if additional assets are still loading
            }
            await Task.Delay(500, ct);

            steps.Add(new("Retrieving government response", "Completed", DateTime.UtcNow));
            steps.Add(new("Validating result", "Completed", DateTime.UtcNow));

            var resultHtml = await page.ContentAsync();
            var parsed = VisaResultParser.ParseHtml(resultHtml, postResponseStatus ?? 200);
            sw.Stop();
            steps.Add(new("Completed", "Completed", DateTime.UtcNow));

            _logger.LogInformation(
                "Completed interactive live Bahrain visa enquiry for {AppRef} with outcome {Outcome} in {ElapsedMs}ms",
                request.ApplicationReference, parsed.LookupOutcome, sw.ElapsedMilliseconds);

            return VisaResultValidator.Validate(request, parsed, enquiryUrl, sw.ElapsedMilliseconds, steps);
        }
        finally
        {
            page.Response -= OnResponse;
        }
    }

    private static string ValidateOfficialUrl(string? rawUrl, string allowedOrigin)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            !string.Equals($"{uri.Scheme}://{uri.Authority}", allowedOrigin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Configured EnquiryUrl does not match AllowedOrigin https://www.evisa.gov.bh.");
        }
        return uri.ToString();
    }
}
