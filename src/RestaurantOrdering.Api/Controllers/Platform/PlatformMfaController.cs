using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/mfa")]
[Authorize(Policy = PlatformAccess.ReadOwnProfile)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformMfaController(PlatformMfa mfa, IOptions<PlatformJwtOptions> options) : ControllerBase
{
    [HttpGet]
    public async Task<object> Status(CancellationToken ct) =>
        new { Enabled = await mfa.Enabled(Actor.Id, ct), Required = mfa.Required(Actor) };

    [HttpPost("begin")]
    [EnableRateLimiting(PlatformAuthenticationExtensions.LoginRateLimit)]
    public async Task<object> Begin(PasswordConfirmation input, CancellationToken ct)
    {
        CheckOrigin();
        return new { SetupKey = await mfa.Begin(Actor.Id, input.Password, ct) };
    }

    [HttpPost("{operation:regex(^(confirm|regenerate|disable)$)}")]
    [EnableRateLimiting(PlatformAuthenticationExtensions.LoginRateLimit)]
    public async Task<object> Change(string operation, MfaConfirmation input, CancellationToken ct)
    {
        CheckOrigin();
        return new { RecoveryCodes = await mfa.Change(Actor.Id, operation.ToLowerInvariant(), input.Password, input.Code, ct) };
    }

    private PlatformProfile Actor => HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile ??
        throw new UnauthorizedAccessException();

    private void CheckOrigin()
    {
        if (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value))
            throw new ForbiddenException("Platform mutation origin was rejected.");
    }

    public sealed record PasswordConfirmation([Required, MaxLength(256)] string Password);
    public sealed record MfaConfirmation([Required, MaxLength(256)] string Password, [Required, StringLength(6)] string Code);
}
