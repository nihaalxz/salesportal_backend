using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TexasVisaChecker.Contracts;
using TexasVisaChecker.Security;
using TexasVisaChecker.Services;

namespace TexasVisaChecker.Controllers;

[ApiController]
[Produces("application/json")]
public sealed class VisaCheckController : ControllerBase
{
    private readonly IBahrainVisaChecker _checker;
    private readonly IOptionsMonitor<LiveVisaCheckerOptions> _options;

    public VisaCheckController(
        IBahrainVisaChecker checker,
        IOptionsMonitor<LiveVisaCheckerOptions> options)
    {
        _checker = checker;
        _options = options;
    }

    [HttpGet("/health")]
    [AllowAnonymous]
    public IActionResult Health()
    {
        var opts = _options.CurrentValue;
        return Ok(new
        {
            status = "Healthy",
            service = "texas-visa-checker",
            enabled = opts.Enabled,
            automatedSubmissionEnabled = opts.AutomatedSubmissionEnabled,
            interactiveModeEnabled = opts.InteractiveModeEnabled
        });
    }

    [HttpPost("/internal/visa-check")]
    [Authorize(AuthenticationSchemes = InternalAuthenticationHandler.SchemeName, Roles = "InternalCaller")]
    [ProducesResponseType(typeof(VisaCheckResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> CheckVisaStatus(
        [FromBody] VisaCheckRequest? request,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return BadRequest(new { message = "Request body is required." });
        }

        Response.Headers["Cache-Control"] = "no-store";
        var result = await _checker.CheckStatusAsync(request, ct);
        return Ok(result);
    }
}
