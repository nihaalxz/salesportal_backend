using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TexasVisaChecker.Contracts;
using TexasVisaChecker.Services;

namespace TexasVisaChecker.Tests;

public sealed class TexasVisaCheckerTests
{
    private sealed class StaticOptionsMonitor<T> : IOptionsMonitor<T>
    {
        public StaticOptionsMonitor(T value) => CurrentValue = value;
        public T CurrentValue { get; }
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        private readonly List<string> _logs;
        public CapturingLogger(List<string> logs) => _logs = logs;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _logs.Add($"{formatter(state, exception)} {exception?.GetType().Name}:{exception?.Message}");
    }

    [Fact]
    public void NationalityAndDateMappers_MapOfficialBahrainDropdownCodes()
    {
        Assert.Equal("IND", NationalityMapper.ResolveOptionValue("Indian"));
        Assert.Equal("PAK", NationalityMapper.ResolveOptionValue("Pakistani"));
        Assert.Equal("D", NationalityMapper.ResolveOptionValue("German")); // Bahrain uses "D" for Germany
        Assert.Equal("GBR", NationalityMapper.ResolveOptionValue("British"));
        Assert.Equal("PHL", NationalityMapper.ResolveOptionValue("Filipino"));
        Assert.Equal("BGD", NationalityMapper.ResolveOptionValue("Bangladesh"));
        Assert.Null(NationalityMapper.ResolveOptionValue("Bahraini")); // GCC not in foreign eVisa list
        Assert.Null(NationalityMapper.ResolveOptionValue("UnknownCountryXYZ"));

        var dob = new DateTime(1992, 3, 5);
        Assert.Equal("5", NationalityMapper.ResolveDayOptionValue(dob));   // no leading zero
        Assert.Equal("MAR", NationalityMapper.ResolveMonthOptionValue(dob)); // 3-letter uppercase
        Assert.Equal("1992", NationalityMapper.ResolveYearOptionValue(dob));
    }

    [Fact]
    public void ResultParserAndValidator_HandleFixturesCaptchaMismatchPaymentAndLayoutChanges()
    {
        var req = new VisaCheckRequest("TXSVISA-001", "Z1234567", "Indian", new DateTime(1990, 5, 14), "202612345", true);
        const string sourceUrl = "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e";

        // 1. Official Approved HTML fixture with matching application number
        var approvedHtml = "<html><body><table><tr><th>Application No:</th><td>202612345</td></tr><tr><th>Visa Status</th><td>Approved</td></tr></table></body></html>";
        var approvedRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(approvedHtml, 200), sourceUrl, 120, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(approvedRes.Success);
        Assert.Equal(LiveLookupOutcomes.Success, approvedRes.LookupOutcome);
        Assert.Equal("Approved", approvedRes.GovernmentStatus);
        Assert.True(approvedRes.IdentityMatched);

        // 2. Payment Pending fixture MUST NOT be reported as Approved
        var payHtml = "<html><body><div>Application Number: 202612345</div><div>Status: Payment Pending</div></body></html>";
        var payRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(payHtml, 200), sourceUrl, 80, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(payRes.Success);
        Assert.Equal("Awaiting Payment", payRes.GovernmentStatus);
        Assert.NotEqual("Approved", payRes.GovernmentStatus);

        // 3. Identity Mismatch fixture
        var mismatchHtml = "<html><body><div>Application No: 999999999</div><div>Status: Approved</div></body></html>";
        var mismatchRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(mismatchHtml, 200), sourceUrl, 90, Array.Empty<VisaCheckProgressEvent>());
        Assert.False(mismatchRes.Success);
        Assert.Equal(LiveLookupOutcomes.IdentityMismatch, mismatchRes.LookupOutcome);
        Assert.False(mismatchRes.IdentityMatched);
        Assert.Null(mismatchRes.GovernmentStatus);

        // 4. CAPTCHA / Cloudflare / WAF rejection fixture -> VerificationRequired
        var wafHtml = "<html><body><h1>The requested URL was rejected.</h1><p>Support ID: 123</p></body></html>";
        var wafParsed = VisaResultParser.ParseHtml(wafHtml, 200);
        Assert.Equal(LiveLookupOutcomes.VerificationRequired, wafParsed.LookupOutcome);
        Assert.True(wafParsed.VerificationRequired);

        var captchaHtml = "<html><body><div class='g-recaptcha'></div></body></html>";
        Assert.Equal(LiveLookupOutcomes.VerificationRequired, VisaResultParser.ParseHtml(captchaHtml, 200).LookupOutcome);

        // 5. Website layout changed (empty inputForm still rendered)
        var formHtml = "<html><body><form name='inputForm'><input name='passportNumber'/></form></body></html>";
        Assert.Equal(LiveLookupOutcomes.WebsiteLayoutChanged, VisaResultParser.ParseHtml(formHtml, 200).LookupOutcome);

        // 6. Unrecognized response text -> UnrecognizedResponse (never infers approval from absence of errors)
        var weirdHtml = "<html><body><div>Application No: 202612345</div><div>Portal notice: Manual verification bureau</div></body></html>";
        Assert.Equal(LiveLookupOutcomes.UnrecognizedResponse, VisaResultParser.ParseHtml(weirdHtml, 200).LookupOutcome);

        // 7. No matching record -> never interpreted as visa rejection
        var noRecordHtml = "<html><body><div class='alert'>No matching record found for passport Z1234567.</div></body></html>";
        var noRecord = VisaResultParser.ParseHtml(noRecordHtml, 200);
        Assert.Equal(LiveLookupOutcomes.NoMatchingRecord, noRecord.LookupOutcome);
        Assert.Null(noRecord.ExtractedStatus);
        Assert.DoesNotContain("Z1234567", noRecord.RawStatusText ?? string.Empty);

        // 8. Rate limiting & Unavailable
        Assert.Equal(LiveLookupOutcomes.RateLimited, VisaResultParser.ParseHtml("", 429).LookupOutcome);
        Assert.Equal(LiveLookupOutcomes.WebsiteUnavailable, VisaResultParser.ParseHtml("", 503).LookupOutcome);

        // 9. Bahrain NPRA exact status notices: Under Review, Approved (payment), Rejected, and final Printed
        var reviewHtml = "<html><body><div>Application Number: 202612345</div><p>This visa has not yet been approved.</p></body></html>";
        Assert.Equal("Under Review", VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(reviewHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>()).GovernmentStatus);

        var payApprovedHtml = "<html><body><div>Application Number: 202612345</div><p>This application requires payment. Please use the Pay for Application functionality to complete the payment.</p></body></html>";
        Assert.Equal("Approved", VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(payApprovedHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>()).GovernmentStatus);

        var rejHtml = "<html><body><div>Application Number: 202612345</div><p>Your application cannot be completed at this time.</p></body></html>";
        Assert.Equal("Rejected", VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(rejHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>()).GovernmentStatus);

        var correctionHtml = """
        <html><body>
          <form name='inputForm'><input name='passportNumber'/></form>
          <div class='alert alert-danger'>The application has been sent back by NPRA for correction. Please <a href='#'>click here</a> to correct the visa application.</div>
        </body></html>
        """;
        var correctionRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(correctionHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(correctionRes.Success);
        Assert.Equal(LiveLookupOutcomes.Success, correctionRes.LookupOutcome);
        Assert.Equal("Needs Correction", correctionRes.GovernmentStatus);
        Assert.True(correctionRes.IdentityMatched);

        var printedHtml = """
        <html><body>
          <nav>Pay for Application | Payment Info</nav>
          <p><strong>Please print your Visa.</strong></p>
          <p>Your application details are:</p>
          <table>
            <tr><td>Visa Number</td><td>3609485</td></tr>
            <tr><td>Application Number</td><td>202612345</td></tr>
            <tr><td>Payment Date</td><td>26 DEC 2026</td></tr>
          </table>
          <a>Print visa</a>
        </body></html>
        """;
        var printedRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(printedHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(printedRes.Success);
        Assert.Equal("Printed", printedRes.GovernmentStatus);
        Assert.True(printedRes.IdentityMatched);
    }

    [Fact]
    public async Task CheckerPreValidationAndDisabledGuard_WorkWithoutLaunchingBrowser()
    {
        await using var browserManager = new BrowserManager();
        var opts = new StaticOptionsMonitor<LiveVisaCheckerOptions>(new LiveVisaCheckerOptions { Enabled = false });
        var checker = new BahrainVisaChecker(browserManager, opts, NullLogger<BahrainVisaChecker>.Instance);

        var missingPassport = await checker.CheckStatusAsync(new VisaCheckRequest("R1", "", "Indian", new DateTime(1990, 1, 1), "2026123"));
        Assert.False(missingPassport.Success);
        Assert.Equal(LiveLookupOutcomes.MissingApplicantData, missingPassport.LookupOutcome);

        var nonNumericAppRef = await checker.CheckStatusAsync(new VisaCheckRequest("R2", "P123456", "Indian", new DateTime(1990, 1, 1), "BH-ABC-123"));
        Assert.False(nonNumericAppRef.Success);
        Assert.Equal(LiveLookupOutcomes.InvalidApplicationReference, nonNumericAppRef.LookupOutcome);

        var disabledRes = await checker.CheckStatusAsync(new VisaCheckRequest("R3", "P123456", "Indian", new DateTime(1990, 1, 1), "202612345"));
        Assert.False(disabledRes.Success);
        Assert.Equal(LiveLookupOutcomes.VerificationRequired, disabledRes.LookupOutcome);
        Assert.True(disabledRes.VerificationRequired);
    }

    [Fact]
    public async Task EndpointAuthentication_FailsClosedWhenUnconfiguredOrInvalidKey()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["InternalAuth:ApiKey"] = "checker-secret-test-key",
                ["LiveVisaChecker:Enabled"] = "false",
                ["LiveVisaChecker:InteractiveModeEnabled"] = "false"
            })));

        var client = factory.CreateClient();
        var body = new VisaCheckRequest("R1", "P123456", "Indian", new DateTime(1990, 1, 1), "202612345");

        // Missing key -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/internal/visa-check", body)).StatusCode);

        // Wrong key -> 401
        client.DefaultRequestHeaders.Add("X-INTERNAL-KEY", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/internal/visa-check", body)).StatusCode);

        // Valid key -> 200 (safe disabled response, Cache-Control: no-store)
        client.DefaultRequestHeaders.Remove("X-INTERNAL-KEY");
        client.DefaultRequestHeaders.Add("X-INTERNAL-KEY", "checker-secret-test-key");
        var okResp = await client.PostAsJsonAsync("/internal/visa-check", body);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        Assert.Equal(true, okResp.Headers.CacheControl?.NoStore);
        var payload = await okResp.Content.ReadFromJsonAsync<VisaCheckResponse>();
        Assert.True(payload!.VerificationRequired);
    }

    [Fact]
    public void IssuedVisaParserImprovements_HandleNestedHtmlCertificateMarkersAndNegativeValidity()
    {
        var req = new VisaCheckRequest("TXSVISA-002", "P7654321", "Indian", new DateTime(1992, 7, 10), "202655443", true);
        const string sourceUrl = "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e";

        // 1. Nested HTML inside table cells with "Issued"
        var nestedTableHtml = """
            <html><body><table>
              <tr><th>Application Number:</th><td><span class="val"><b>202655443</b></span></td></tr>
              <tr><th>Visa Status:</th><td><span class="badge bg-success"><strong>Visa Issued</strong></span></td></tr>
            </table></body></html>
            """;
        var issued1 = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(nestedTableHtml, 200), sourceUrl, 45, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(issued1.Success);
        Assert.Equal("Approved", issued1.GovernmentStatus);
        Assert.True(issued1.IdentityMatched);

        // 2. Bootstrap label/span result card showing standalone "Issued"
        var cardHtml = """
            <html><body>
              <div><label>Reference No</label><span>202655443</span></div>
              <div><label>Current Status</label><div class="text-success">Issued</div></div>
            </body></html>
            """;
        var issued2 = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(cardHtml, 200), sourceUrl, 45, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(issued2.Success);
        Assert.Equal("Approved", issued2.GovernmentStatus);

        // 3. Explicit Visa Number + Print Visa fallback -> Printed
        var printFallbackHtml = """
            <html><body>
              <p>Application Ref: 202655443</p>
              <p>Visa Number: 99881122 | <a href="/print">Print Visa</a></p>
            </body></html>
            """;
        var issued3 = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(printFallbackHtml, 200), sourceUrl, 45, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(issued3.Success);
        Assert.Equal("Printed", issued3.GovernmentStatus);

        // 4. Negative validity ("Not Valid" / "Invalid") & generic payment fee phrase MUST NOT map to Approved
        Assert.Null(VisaResultParser.NormalizeOfficialStatus("Invalid"));
        Assert.Null(VisaResultParser.NormalizeOfficialStatus("Not Valid for Travel"));
        Assert.Equal("Awaiting Payment", VisaResultParser.NormalizeOfficialStatus("Pay Fee to Issue Visa"));

        // 5. Bahrain eVisa "This application requires payment. Please use the Pay for Application functionality to complete the payment."
        var payToIssueHtml = """
            <html><body>
              <div class="alert alert-info">This application requires payment. Please use the Pay for Application functionality to complete the payment.</div>
              <form name="inputForm"><input name="passportNumber" /></form>
            </body></html>
            """;
        var payToIssueRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(payToIssueHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(payToIssueRes.Success);
        Assert.Equal(LiveLookupOutcomes.Success, payToIssueRes.LookupOutcome);
        Assert.Equal("Approved", payToIssueRes.GovernmentStatus);
        Assert.Contains("Pay for Application", payToIssueRes.UserFriendlyMessage);

        // 6. Bahrain eVisa "Your application cannot be completed at this time." -> Rejected
        var rejectedNoticeHtml = """
            <html><body>
              <div class="alert alert-danger">Your application cannot be completed at this time.</div>
              <form name="inputForm"><input name="passportNumber" /></form>
            </body></html>
            """;
        var rejectedNoticeRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(rejectedNoticeHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(rejectedNoticeRes.Success);
        Assert.Equal(LiveLookupOutcomes.Success, rejectedNoticeRes.LookupOutcome);
        Assert.Equal("Rejected", rejectedNoticeRes.GovernmentStatus);
        Assert.Contains("cannot be completed", rejectedNoticeRes.UserFriendlyMessage);

        // 7. Bahrain eVisa "This visa has not yet been approved." -> Under Review (never Approved)
        var underReviewNoticeHtml = """
            <html><body>
              <div class="alert alert-warning">This visa has not yet been approved.</div>
              <form name="inputForm"><input name="passportNumber" /></form>
            </body></html>
            """;
        var underReviewRes = VisaResultValidator.Validate(req, VisaResultParser.ParseHtml(underReviewNoticeHtml, 200), sourceUrl, 50, Array.Empty<VisaCheckProgressEvent>());
        Assert.True(underReviewRes.Success);
        Assert.Equal(LiveLookupOutcomes.Success, underReviewRes.LookupOutcome);
        Assert.Equal("Under Review", underReviewRes.GovernmentStatus);
        Assert.Equal("Under Review", VisaResultParser.NormalizeOfficialStatus("This visa has not yet been approved."));
    }

    [Fact]
    public async Task InteractivePlaywrightFlow_PreFillsOfficialFormWithoutAutoSubmit_AndCapturesResultOnManualSubmit()
    {
        if (string.IsNullOrWhiteSpace(BrowserManager.FindLocalChromiumOrChromeExecutable()))
        {
            return; // Browser binary unavailable in environment
        }

        // Local ephemeral HTTP fixture mimicking https://www.evisa.gov.bh/VISA/visaInput
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        string baseOrigin = $"http://127.0.0.1:{port}";
        string enquiryUrl = $"{baseOrigin}/VISA/visaInput?nav=E01&E01=e";

        using var httpServer = new HttpListener();
        httpServer.Prefixes.Add($"{baseOrigin}/");
        httpServer.Start();

        var serverCts = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            while (!serverCts.IsCancellationRequested)
            {
                try
                {
                    var ctx = await httpServer.GetContextAsync();
                    string responseHtml;
                    if (ctx.Request.HttpMethod == "POST")
                    {
                        using var reader = new System.IO.StreamReader(ctx.Request.InputStream);
                        var formBody = await reader.ReadToEndAsync();
                        responseHtml = formBody.Contains("passportNumber=A9988776") && formBody.Contains("applicationNo=202699112")
                            ? "<html><body><table><tr><th>Application No</th><td><span>202699112</span></td></tr><tr><th>Visa Status</th><td><b>Issued</b></td></tr></table></body></html>"
                            : $"<html><body><div>Status: No matching record ({WebUtility.HtmlEncode(formBody)})</div></body></html>";
                    }
                    else
                    {
                        responseHtml = """
                            <html><body>
                            <form name="inputForm" action="/VISA/visaInput" method="POST">
                              <input type="hidden" name="nav" value="E1P" />
                              <input name="passportNumber" type="text" />
                              <select name="nationality">
                                <option value="">Select...</option>
                                <option value="IND">India</option>
                                <option value="PAK">Pakistan</option>
                              </select>
                              <select name="dayOfBirth"><option value="">Day</option><option value="5">5</option></select>
                              <select name="monthOfBirth"><option value="">Month</option><option value="MAR">MAR</option></select>
                              <select name="yearOfBirth"><option value="Year">Year</option><option value="1992">1992</option></select>
                              <input name="applicationNo" type="text" />
                              <input type="submit" name="E1P" value="Submit" />
                            </form>
                            <script>
                              // Simulate human submitting once interactive notice banner & all fields are populated
                              const poll = setInterval(() => {
                                var banner = document.getElementById('__texas_interactive_notice');
                                var p = document.querySelector("input[name='passportNumber']").value;
                                var a = document.querySelector("input[name='applicationNo']").value;
                                if (banner && p === 'A9988776' && a === '202699112') {
                                  clearInterval(poll);
                                  setTimeout(() => document.querySelector("input[name='E1P']").click(), 300);
                                }
                              }, 200);
                            </script>
                            </body></html>
                            """;
                    }

                    var bytes = Encoding.UTF8.GetBytes(responseHtml);
                    ctx.Response.ContentType = "text/html";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    ctx.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        }, serverCts.Token);

        try
        {
            await using var browserManager = new BrowserManager();
            var opts = new StaticOptionsMonitor<LiveVisaCheckerOptions>(new LiveVisaCheckerOptions
            {
                Enabled = true,
                AutomatedSubmissionEnabled = false,
                InteractiveModeEnabled = true,
                AllowedOrigin = baseOrigin,
                EnquiryUrl = enquiryUrl,
                TimeoutSeconds = 45,
                InteractiveWaitSeconds = 20
            });
            var logMessages = new List<string>();
            var checker = new BahrainVisaChecker(browserManager, opts, new CapturingLogger<BahrainVisaChecker>(logMessages));

            var res = await checker.CheckStatusAsync(new VisaCheckRequest(
                "TXSVISA-FIXTURE",
                "a9988776",
                "Indian",
                new DateTime(1992, 3, 5),
                "202699112",
                AllowAutomatedSubmission: false));

            Assert.True(res.Success, $"Outcome={res.LookupOutcome}, Code={res.ErrorCode}, Msg={res.UserFriendlyMessage}, Logs={string.Join(" | ", logMessages)}");
            Assert.Equal(LiveLookupOutcomes.Success, res.LookupOutcome);
            Assert.Equal("Approved", res.GovernmentStatus);
            Assert.True(res.IdentityMatched);
            Assert.Contains(res.ExecutedSteps!, s => s.Step == "Completed");
        }
        finally
        {
            serverCts.Cancel();
            httpServer.Stop();
        }
    }

    [Fact]
    public async Task AutomatedHeadlessPlaywrightFlow_SubmitsFormAndParsesResult_WithoutPopup()
    {
        if (string.IsNullOrWhiteSpace(BrowserManager.FindLocalChromiumOrChromeExecutable()))
        {
            return; // Browser binary unavailable in environment
        }

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        string baseOrigin = $"http://127.0.0.1:{port}";
        string enquiryUrl = $"{baseOrigin}/VISA/visaInput?nav=E01&E01=e";

        using var httpServer = new HttpListener();
        httpServer.Prefixes.Add($"{baseOrigin}/");
        httpServer.Start();

        var serverCts = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            while (!serverCts.IsCancellationRequested)
            {
                try
                {
                    var ctx = await httpServer.GetContextAsync();
                    string responseHtml;
                    if (ctx.Request.HttpMethod == "POST")
                    {
                        using var reader = new System.IO.StreamReader(ctx.Request.InputStream);
                        var formBody = await reader.ReadToEndAsync();
                        responseHtml = formBody.Contains("passportNumber=B1122334") && formBody.Contains("applicationNo=9583466")
                            ? "<html><body><table><tr><th>Application No</th><td>9583466</td></tr><tr><th>Visa Status</th><td><b>Approved</b></td></tr></table></body></html>"
                            : "<html><body><div>No matching record found</div></body></html>";
                    }
                    else
                    {
                        responseHtml = """
                            <html><body>
                            <form name="inputForm" action="/VISA/visaInput" method="POST">
                              <input type="hidden" name="nav" value="E1P" />
                              <input name="passportNumber" type="text" />
                              <select name="nationality"><option value="">Select...</option><option value="IND">India</option></select>
                              <select name="dayOfBirth"><option value="">Day</option><option value="5">5</option></select>
                              <select name="monthOfBirth"><option value="">Month</option><option value="MAR">MAR</option></select>
                              <select name="yearOfBirth"><option value="Year">Year</option><option value="1992">1992</option></select>
                              <input name="applicationNo" type="text" />
                              <input type="submit" name="E1P" value="Submit" />
                            </form>
                            </body></html>
                            """;
                    }

                    var bytes = Encoding.UTF8.GetBytes(responseHtml);
                    ctx.Response.ContentType = "text/html";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    ctx.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        }, serverCts.Token);

        try
        {
            await using var browserManager = new BrowserManager();
            var opts = new StaticOptionsMonitor<LiveVisaCheckerOptions>(new LiveVisaCheckerOptions
            {
                Enabled = true,
                AutomatedSubmissionEnabled = true,
                InteractiveModeEnabled = false,
                AllowedOrigin = baseOrigin,
                EnquiryUrl = enquiryUrl,
                TimeoutSeconds = 45
            });
            var checker = new BahrainVisaChecker(browserManager, opts, new CapturingLogger<BahrainVisaChecker>(new List<string>()));

            var res = await checker.CheckStatusAsync(new VisaCheckRequest(
                "TXSVISA-HEADLESS",
                "b1122334",
                "Indian",
                new DateTime(1992, 3, 5),
                "9583466",
                AllowAutomatedSubmission: true));

            Assert.True(res.Success, $"Outcome={res.LookupOutcome}, Code={res.ErrorCode}, Msg={res.UserFriendlyMessage}");
            Assert.Equal(LiveLookupOutcomes.Success, res.LookupOutcome);
            Assert.Equal("Approved", res.GovernmentStatus);
            Assert.True(res.IdentityMatched);
            Assert.False(res.VerificationRequired);
        }
        finally
        {
            serverCts.Cancel();
            httpServer.Stop();
        }
    }
}
