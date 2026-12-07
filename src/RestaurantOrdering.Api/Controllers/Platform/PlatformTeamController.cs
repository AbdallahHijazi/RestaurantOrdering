using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/team")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformTeamController(PlatformTeam team, IOptions<PlatformJwtOptions> options) : ControllerBase
{
    [HttpGet("users")]
    [Authorize(Policy = PlatformAccess.ReadTeam)]
    public Task<object> Users(string? search, bool? active, int page = 1, CancellationToken ct = default) =>
        team.List(Actor, search, active, page, ct);

    [HttpGet("users/{id:guid}")]
    [Authorize(Policy = PlatformAccess.ReadTeam)]
    public Task<object> UserDetails(Guid id, CancellationToken ct) => team.Detail(Actor, id, ct);

    [HttpPost("users")]
    [Authorize(Policy = PlatformAccess.WriteTeam)]
    public async Task<object> Create(TeamAccountInput input, CancellationToken ct) =>
        new { Id = await team.Create(MutationActor(), input, ct) };

    [HttpPost("users/{id:guid}")]
    [Authorize(Policy = PlatformAccess.WriteTeam)]
    public async Task<object> Update(Guid id, TeamAccountUpdate input, CancellationToken ct) =>
        new { Id = await team.Update(MutationActor(), id, input, ct) };

    [HttpGet("roles")]
    [Authorize(Policy = PlatformAccess.ReadRoles)]
    public Task<object> Roles(CancellationToken ct) => team.ListRoles(Actor, ct);

    [HttpGet("roles/{id:guid}/members")]
    [Authorize(Policy = PlatformAccess.ReadRoles)]
    public Task<object> Members(Guid id, int page = 1, CancellationToken ct = default) => team.RoleMembers(Actor, id, page, ct);

    [HttpPost("roles")]
    [HttpPost("roles/{id:guid}")]
    [Authorize(Policy = PlatformAccess.WriteRoles)]
    public async Task<object> SaveRole(Guid? id, TeamRoleInput input, CancellationToken ct) =>
        new { Id = await team.SaveRole(MutationActor(), id, input, ct) };

    [HttpPost("roles/{id:guid}/delete")]
    [Authorize(Policy = PlatformAccess.WriteRoles)]
    public async Task<object> DeleteRole(Guid id, AccountVersion input, CancellationToken ct) =>
        new { Id = await team.DeleteRole(MutationActor(), id, input.Version, ct) };

    [HttpPost("users/{id:guid}/membership")]
    [Authorize(Policy = PlatformAccess.WriteTeam)]
    [Authorize(Policy = PlatformAccess.WriteRoles)]
    public async Task<object> Assign(Guid id, TeamMembershipInput input, CancellationToken ct) =>
        new { Id = await team.Assign(MutationActor(), id, input, ct) };

    [HttpPost("users/{id:guid}/sessions/revoke")]
    [Authorize(Policy = PlatformAccess.WriteTeam)]
    public async Task<object> Revoke(Guid id, SessionRevocation input, CancellationToken ct) =>
        new { Id = await team.RevokeSessions(MutationActor(), id, input.SessionId, input.Version, ct) };

    [HttpPost("users/{id:guid}/password-link")]
    [Authorize(Policy = PlatformAccess.WriteTeam)]
    [EnableRateLimiting(PlatformAuthenticationExtensions.LoginRateLimit)]
    public async Task<IActionResult> Invite(Guid id, AccountVersion input, CancellationToken ct)
    {
        var actor = MutationActor();
        var origin = options.Value.PublicOrigin;
        if (string.IsNullOrEmpty(origin)) return Conflict();
        var token = await team.Invite(actor, id, input.Version, input.ByEmail, input.Language, ct);
        return Ok(new { SetupUrl = token is null ? null : origin.TrimEnd('/') + "/set-password#" + token,
            EmailQueued = token is null });
    }

    [HttpPost("accept-password")]
    [AllowAnonymous]
    [RequestSizeLimit(4096)]
    [EnableRateLimiting(PlatformAuthenticationExtensions.LoginRateLimit)]
    public async Task<IActionResult> Accept(TeamPasswordInput input, CancellationToken ct)
    {
        CheckOrigin();
        if (!options.Value.Enabled) return NotFound();
        return await team.Accept(input, ct) ? NoContent() : BadRequest();
    }

    private PlatformProfile Actor => HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile ??
        throw new UnauthorizedAccessException();

    private PlatformProfile MutationActor() { CheckOrigin(); return Actor; }

    private void CheckOrigin()
    {
        if (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value))
            throw new ForbiddenException("Platform mutation origin was rejected.");
    }

    public sealed record AccountVersion(string Version, bool ByEmail = false, string Language = "en");
    public sealed record SessionRevocation(string Version, Guid? SessionId);
}
