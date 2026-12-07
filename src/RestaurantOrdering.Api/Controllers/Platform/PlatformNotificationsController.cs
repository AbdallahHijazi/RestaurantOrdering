using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/notifications")]
[Authorize(Policy = PlatformAccess.ReadNotifications)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformNotificationsController(PlatformNotifications notices, IOptions<PlatformJwtOptions> options) : ControllerBase
{
    [HttpGet]
    public Task<object> List(string? category, string? severity, string? search, DateTimeOffset? since, DateTimeOffset? until,
        bool? unread, bool archived = false, int page = 1, CancellationToken ct = default) =>
        notices.List(Actor, category, severity, search, since, until, unread, archived, page, ct);

    [HttpGet("unread")]
    public async Task<object> Count(CancellationToken ct) => new { Count = await notices.CountUnread(Actor, ct) };

    [HttpGet("preferences")]
    public Task<NotificationPreferenceInput> Preferences(CancellationToken ct) => notices.Preferences(Actor.Id, ct);

    [HttpPost("preferences")]
    public async Task<IActionResult> SavePreferences(NotificationPreferenceInput input, CancellationToken ct)
    {
        CheckOrigin();
        await notices.SavePreferences(Actor.Id, input, ct);
        return NoContent();
    }

    [HttpPost("read")]
    public async Task<IActionResult> Mark(MarkNotification input, CancellationToken ct)
    {
        CheckOrigin();
        if (input.Archive && input.Id == null) return BadRequest();
        await notices.Mark(Actor, input.Id, input.Archive, ct);
        return NoContent();
    }

    private PlatformProfile Actor => HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile ??
        throw new UnauthorizedAccessException();

    private void CheckOrigin()
    {
        if (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value))
            throw new ForbiddenException("Platform mutation origin was rejected.");
    }

    public sealed record MarkNotification(Guid? Id, bool Archive);
}
