using System;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TexasVisaChecker.Security;

public sealed class InternalAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "InternalKeyScheme";
    public const string HeaderName = "X-INTERNAL-KEY";

    private readonly IConfiguration _config;

    public InternalAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IConfiguration config) : base(options, logger, encoder)
    {
        _config = config;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var configuredKey = _config["InternalAuth:ApiKey"] ?? _config["VISA_CHECKER_API_KEY"];
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            // Fail closed when internal auth key is not provisioned
            return Task.FromResult(AuthenticateResult.Fail("Internal API key is not configured."));
        }

        if (!Request.Headers.TryGetValue(HeaderName, out var supplied) || string.IsNullOrWhiteSpace(supplied))
        {
            return Task.FromResult(AuthenticateResult.Fail("Missing internal authentication header."));
        }

        var suppliedBytes = Encoding.UTF8.GetBytes(supplied.ToString());
        var expectedBytes = Encoding.UTF8.GetBytes(configuredKey);
        if (suppliedBytes.Length != expectedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid internal credentials."));
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, "SalesPortalService"),
            new Claim(ClaimTypes.Role, "InternalCaller")
        };
        var identity = new ClaimsIdentity(claims, SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
