using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformAuthController(PlatformSessions sessions, IOptions<PlatformJwtOptions> options, ILogger<PlatformAuthController> logger)
    : ControllerBase
{
    private const string RefreshCookie = "__Host-platform-refresh";

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(PlatformAuthenticationExtensions.LoginRateLimit)]
    [RequestSizeLimit(8192)]
    public async Task<IActionResult> Login(PlatformLoginRequest request, CancellationToken ct)
    {
        if (!options.Value.Enabled) return NotFound();
        if (!IsPlatformRequest()) return BadRequest();

        var result = await sessions.LoginAsync(request.Email, request.Password, ct, request.Code);
        if (result is null) return Unauthorized();

        // Replace the previous browser session only after authenticating the new login.
        await sessions.LogoutAsync(null, ReadRefreshCookie(), ct, auditLogout: false);
        return WriteSession(result);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(PlatformAuthenticationExtensions.RefreshRateLimit)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        if (!options.Value.Enabled) return NotFound();
        if (!IsPlatformRequest()) return BadRequest();

        var refresh = ReadRefreshCookie();
        if (refresh is null) return Unauthorized();

        var result = await sessions.RefreshAsync(refresh, ct);
        return result.Session is { } session ? WriteSession(session) : result.Concurrent ? Conflict() : Unauthorized();
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (!options.Value.Enabled) return NotFound();
        if (!IsPlatformRequest()) return BadRequest();

        var authentication = await HttpContext.AuthenticateAsync(PlatformAccess.Scheme);
        var sessionId = Guid.TryParse(authentication.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sid), out var id)
            ? id : (Guid?)null;
        await sessions.LogoutAsync(sessionId, ReadRefreshCookie(), ct);
        Response.Cookies.Delete(RefreshCookie, CreateCookieOptions());
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize(Policy = PlatformAccess.ReadOwnProfile)]
    public ActionResult<PlatformProfile> Me() => Ok(HttpContext.Items[typeof(PlatformProfile)]);

    private bool IsPlatformRequest()
    {
        var permitted = Request.Headers["X-Platform-Request"] == "1" &&
            PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value);
        if (!permitted)
            logger.LogWarning("Platform mutation rejected. Correlation {PlatformCorrelationId}.", HttpContext.TraceIdentifier);
        return permitted;
    }

    private string? ReadRefreshCookie() =>
        Request.Cookies.TryGetValue(RefreshCookie, out var value) && value.Length == 64 ? value : null;

    private IActionResult WriteSession(PlatformSessionResult session)
    {
        var cookie = CreateCookieOptions();
        cookie.Expires = new DateTimeOffset(session.RefreshExpiresAtUtc, TimeSpan.Zero);
        Response.Cookies.Append(RefreshCookie, session.RefreshToken, cookie);
        return Ok(new { session.AccessToken, session.ExpiresAtUtc, session.User });
    }

    private static CookieOptions CreateCookieOptions() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/"
    };
}

public sealed record PlatformLoginRequest([Required, MaxLength(256)] string Email, [Required, MaxLength(256)] string Password,
    [MaxLength(32)] string? Code = null);
