using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TexasPortal.Infrastructure.Services.Ocr;

namespace TexasPortal.UnitTests.Sales;

public sealed class GeminiPassportOcrTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        public List<(HttpRequestMessage Request, string? Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            Requests.Add((request, body));
            return _handler(request, body);
        }
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public StubHttpClientFactory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private static string BuildLine2(
        string passport9,
        string nat3,
        string dob6,
        char sex,
        string exp6,
        string personal14 = "<<<<<<<<<<<<<<")
    {
        var doc9 = passport9.PadRight(9, '<')[..9];
        var docCd = IcaoPassportMrzParser.ComputeCheckDigit(doc9);
        var dobCd = IcaoPassportMrzParser.ComputeCheckDigit(dob6);
        var expCd = IcaoPassportMrzParser.ComputeCheckDigit(exp6);
        var persCd = IcaoPassportMrzParser.ComputeCheckDigit(personal14);
        var compPayload = $"{doc9}{docCd}{dob6}{dobCd}{exp6}{expCd}{personal14}{persCd}";
        var compCd = IcaoPassportMrzParser.ComputeCheckDigit(compPayload);
        return $"{doc9}{docCd}{nat3}{dob6}{dobCd}{sex}{exp6}{expCd}{personal14}{persCd}{compCd}";
    }

    [Fact]
    public void IcaoMrzParser_VerifiesValidTd3_AndRepairsAmbiguousDigits()
    {
        const string line1 = "P<INDKUMAR<<RAHUL<<<<<<<<<<<<<<<<<<<<<<<<<<<";
        var validLine2 = BuildLine2("Z4829103", "IND", "920514", 'M', "310820");
        // Corrupt '0' -> 'O' in passport number position 6 to verify repair
        var noisyChars = validLine2.ToCharArray();
        noisyChars[6] = 'O';
        var noisyLine2 = new string(noisyChars);

        var parsed = IcaoPassportMrzParser.TryParseTd3(line1, noisyLine2, new DateOnly(2026, 12, 23));

        Assert.NotNull(parsed);
        Assert.True(parsed!.MrzVerified);
        Assert.True(parsed.PassportCheckValid);
        Assert.True(parsed.DobCheckValid);
        Assert.True(parsed.ExpiryCheckValid);
        Assert.True(parsed.CompositeCheckValid);
        Assert.Equal("Z4829103", parsed.PassportNumber);
        Assert.Equal("1992-05-14", parsed.DateOfBirth);
        Assert.Equal("2031-08-20", parsed.ExpiryDate);
        Assert.Equal("IND", parsed.NationalityCode);
        Assert.Equal("Indian", parsed.Nationality);
        Assert.Equal("M", parsed.Gender);
        Assert.Equal("Mr.", parsed.Prefix);
    }

    [Fact]
    public void IcaoMrzParser_EvaluatesExpiryWarningsAccurately()
    {
        var today = new DateOnly(2026, 12, 23);

        var expired = IcaoPassportMrzParser.EvaluateValidity("2026-12-01", true, true, true, true, true, true, today);
        Assert.True(expired.IsExpired);
        Assert.False(expired.ExpiresWithinSixMonths);
        Assert.Contains(expired.Warnings, w => w.Contains("expired", StringComparison.OrdinalIgnoreCase));

        var soon = IcaoPassportMrzParser.EvaluateValidity("2027-03-15", true, true, true, true, true, true, today);
        Assert.False(soon.IsExpired);
        Assert.True(soon.ExpiresWithinSixMonths);
        Assert.Contains(soon.Warnings, w => w.Contains("under 6 months", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GeminiPassportOcrService_ExtractsAndVerifiesPdfWithHeaderAuth()
    {
        var line1 = "P<BHRAHMED<<MOHAMMED<ALI<<<<<<<<<<<<<<<<<<<<";
        var line2 = BuildLine2("12345678", "BHR", "900115", 'M', "320501");

        var geminiJson = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new
                            {
                                text = JsonSerializer.Serialize(new
                                {
                                    isPassport = true,
                                    failureReason = "",
                                    firstName = "Mohammed Ali",
                                    lastName = "Ahmed",
                                    passportNumber = "12345678",
                                    dateOfBirth = "1990-01-15",
                                    expiryDate = "2032-05-01",
                                    nationalityCode = "BHR",
                                    nationality = "Bahraini",
                                    issuingCountryCode = "BHR",
                                    gender = "M",
                                    mrzLine1 = line1,
                                    mrzLine2 = line2
                                })
                            }
                        }
                    }
                }
            }
        });

        var handler = new StubHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(geminiJson, Encoding.UTF8, "application/json")
            });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PassportOcr:Gemini:ApiKey"] = "test-gemini-secret-key",
                ["PassportOcr:Gemini:Model"] = "gemini-3.5-flash-lite",
                ["PassportOcr:Gemini:ThinkingLevel"] = "LOW"
            })
            .Build();

        var service = new GeminiPassportOcrService(
            new StubHttpClientFactory(handler),
            config,
            NullLogger<GeminiPassportOcrService>.Instance);

        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%fake-pdf-payload");
        var res = await service.ExtractPassportAsync(pdfBytes, "passport.pdf", null);

        Assert.Single(handler.Requests);
        var sentReq = handler.Requests[0].Request;
        var sentBody = handler.Requests[0].Body ?? "";
        Assert.DoesNotContain("test-gemini-secret-key", sentReq.RequestUri!.ToString());
        Assert.True(sentReq.Headers.TryGetValues("x-goog-api-key", out var keyHeader));
        Assert.Contains("test-gemini-secret-key", keyHeader);
        Assert.Contains("application/pdf", sentBody);
        Assert.Contains("gemini-3.5-flash-lite:generateContent", sentReq.RequestUri.ToString());

        Assert.True(res.MrzVerified);
        Assert.Equal("high", res.Confidence);
        Assert.Equal("gemini-3.5-flash-lite+icao-mrz", res.EngineUsed);
        Assert.Equal("12345678", res.PassportNumber);
        Assert.Equal("Bahraini", res.Nationality);
        Assert.Equal("Mohammed Ali", res.FirstName);
        Assert.Equal("Ahmed", res.LastName);
    }

    [Fact]
    public async Task GeminiPassportOcrService_HandlesVisualOnlyWithoutMrzAndRejectsNonPassports()
    {
        var visualJson = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new
                            {
                                text = JsonSerializer.Serialize(new
                                {
                                    isPassport = true,
                                    firstName = "Fatima",
                                    lastName = "Hassan",
                                    passportNumber = "A9988776",
                                    dateOfBirth = "1995-03-10",
                                    expiryDate = "2030-11-20",
                                    nationalityCode = "SAU",
                                    gender = "F",
                                    mrzLine1 = "",
                                    mrzLine2 = ""
                                })
                            }
                        }
                    }
                }
            }
        });

        var nonPassportJson = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new
                            {
                                text = JsonSerializer.Serialize(new
                                {
                                    isPassport = false,
                                    failureReason = "Uploaded file is a flight ticket, not a passport.",
                                    firstName = "",
                                    lastName = "",
                                    passportNumber = "",
                                    dateOfBirth = "",
                                    expiryDate = "",
                                    nationalityCode = "",
                                    gender = "",
                                    mrzLine1 = "",
                                    mrzLine2 = ""
                                })
                            }
                        }
                    }
                }
            }
        });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PassportOcr:Gemini:ApiKey"] = "test-gemini-secret-key"
            })
            .Build();

        var visualHandler = new StubHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(visualJson, Encoding.UTF8, "application/json")
            });
        var visualSvc = new GeminiPassportOcrService(new StubHttpClientFactory(visualHandler), config, NullLogger<GeminiPassportOcrService>.Instance);

        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01 };
        var res = await visualSvc.ExtractPassportAsync(jpegBytes, "photo.bin", null);

        Assert.False(res.MrzVerified);
        Assert.Equal("medium", res.Confidence);
        Assert.Equal("Ms.", res.Prefix);
        Assert.Equal("Saudi Arabian", res.Nationality);
        Assert.Equal("gemini-3.5-flash-lite+visual", res.EngineUsed);
        Assert.Contains(res.Warnings, w => w.Contains("MRZ machine-readable", StringComparison.OrdinalIgnoreCase));

        var rejectHandler = new StubHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(nonPassportJson, Encoding.UTF8, "application/json")
            });
        var rejectSvc = new GeminiPassportOcrService(new StubHttpClientFactory(rejectHandler), config, NullLogger<GeminiPassportOcrService>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rejectSvc.ExtractPassportAsync(jpegBytes, "ticket.jpg", "image/jpeg"));
        Assert.Contains("flight ticket", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GeminiPassportOcrService_ReportsMissingKeyOnStatusAndFailsCleanlyOn429()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":{\"message\":\"Quota exceeded\"}}", Encoding.UTF8, "application/json")
            });

        var noKeyConfig = new ConfigurationBuilder().Build();
        var noKeySvc = new GeminiPassportOcrService(new StubHttpClientFactory(handler), noKeyConfig, NullLogger<GeminiPassportOcrService>.Instance);
        var status = await noKeySvc.GetStatusAsync();
        Assert.False(status.IsAvailable);
        Assert.Contains("not configured", status.Error!, StringComparison.OrdinalIgnoreCase);

        var withKeyConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PassportOcr:Gemini:ApiKey"] = "test-key",
                ["PassportOcr:Gemini:RetryDelayMs"] = "0"
            })
            .Build();
        var svc = new GeminiPassportOcrService(new StubHttpClientFactory(handler), withKeyConfig, NullLogger<GeminiPassportOcrService>.Instance);
        var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            svc.ExtractPassportAsync(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "pass.png", "image/png"));
        Assert.Contains("rate limit", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GeminiPassportOcrService_FallsBackToSecondaryModelOn503_AndRespectsThinkingConfigPerFamily()
    {
        var visualJson = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new
                            {
                                text = JsonSerializer.Serialize(new
                                {
                                    isPassport = true,
                                    firstName = "Amina",
                                    lastName = "Saleh",
                                    passportNumber = "B1122334",
                                    dateOfBirth = "1994-07-08",
                                    expiryDate = "2031-09-12",
                                    nationalityCode = "BHR",
                                    gender = "F",
                                    mrzLine1 = "",
                                    mrzLine2 = ""
                                })
                            }
                        }
                    }
                }
            }
        });

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("gemini-3.5-flash-lite", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("gemini-3.1-flash-lite", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"This model is currently experiencing high demand.\"}}", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(visualJson, Encoding.UTF8, "application/json")
            };
        });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PassportOcr:Gemini:ApiKey"] = "test-key",
                ["PassportOcr:Gemini:Model"] = "gemini-3.5-flash-lite",
                ["PassportOcr:Gemini:FallbackModels:0"] = "gemini-3.1-flash-lite",
                ["PassportOcr:Gemini:FallbackModels:1"] = "gemini-2.5-flash-lite",
                ["PassportOcr:Gemini:RetryDelayMs"] = "0"
            })
            .Build();

        var svc = new GeminiPassportOcrService(new StubHttpClientFactory(handler), config, NullLogger<GeminiPassportOcrService>.Instance);
        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01 };
        var res = await svc.ExtractPassportAsync(jpegBytes, "pass.jpg", "image/jpeg");

        Assert.Equal(3, handler.Requests.Count);
        Assert.Contains("thinkingLevel", handler.Requests[0].Body!);
        Assert.DoesNotContain("thinkingLevel", handler.Requests[2].Body!);
        Assert.Contains("thinkingBudget", handler.Requests[2].Body!);
        Assert.Equal("B1122334", res.PassportNumber);
        Assert.Equal("gemini-2.5-flash-lite+visual", res.EngineUsed);
    }

    [Fact]
    public async Task GeminiPassportOcrService_ThrowsTransientExceptionWhenAllModelsReturn503()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("{\"error\":{\"message\":\"Model overloaded\"}}", Encoding.UTF8, "application/json")
            });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PassportOcr:Gemini:ApiKey"] = "test-key",
                ["PassportOcr:Gemini:Model"] = "gemini-3.5-flash-lite",
                ["PassportOcr:Gemini:FallbackModels:0"] = "gemini-3.1-flash-lite",
                ["PassportOcr:Gemini:RetryDelayMs"] = "0"
            })
            .Build();

        var svc = new GeminiPassportOcrService(new StubHttpClientFactory(handler), config, NullLogger<GeminiPassportOcrService>.Instance);
        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01 };

        var ex = await Assert.ThrowsAsync<PassportOcrTransientException>(() =>
            svc.ExtractPassportAsync(jpegBytes, "pass.jpg", "image/jpeg"));

        Assert.Equal(3, handler.Requests.Count); // primary + fallback + final primary retry
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.UpstreamStatusCode);
        Assert.Contains("temporarily busy", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
