using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.Infrastructure.Services;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/domains")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformDomainsController(RestaurantDomains domains, IOptions<PlatformJwtOptions> settings) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PlatformAccess.ReadDomains)]
    public Task<object> List(Guid? restaurant, int page = 1, CancellationToken ct = default) =>
        domains.List(Actor(), restaurant, page, ct);

    [HttpGet("{id:guid}/history")]
    [Authorize(Policy = PlatformAccess.ReadDomains)]
    public Task<object> History(Guid id, CancellationToken ct) => domains.History(Actor(), id, ct);

    [HttpGet("policy")]
    [Authorize(Policy = PlatformAccess.ConfigureDomains)]
    public object Policy() => domains.Policy(Actor());

    [HttpPost]
    [Authorize(Policy = PlatformAccess.WriteDomains)]
    public Task<object> Register(DomainInput input, CancellationToken ct) =>
        domains.Register(Actor(mutation: true), input.RestaurantId, input.Host, ct);

    [HttpPost("{id:guid}/challenge")]
    [Authorize(Policy = PlatformAccess.WriteDomains)]
    public Task<object> Reissue(Guid id, DomainVersion input, CancellationToken ct) =>
        domains.Reissue(Actor(mutation: true), id, input.Version, ct);

    [HttpPost("{id:guid}/verify")]
    [Authorize(Policy = PlatformAccess.VerifyDomains)]
    [EnableRateLimiting("platform-domain-verification")]
    public Task<object> Verify(Guid id, DomainVersion input, CancellationToken ct) =>
        domains.Verify(Actor(mutation: true), id, input.Version, ct);

    [HttpPost("{id:guid}/suspend")]
    [Authorize(Policy = PlatformAccess.PublishDomains)]
    public async Task<IActionResult> Suspend(Guid id, DomainVersion input, CancellationToken ct)
    {
        await domains.Suspend(Actor(mutation: true), id, input.Version, input.Remove, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/publish")]
    [Authorize(Policy = PlatformAccess.PublishDomains)]
    public async Task<IActionResult> Publish(Guid id, DomainVersion input, CancellationToken ct)
    {
        await domains.Publish(Actor(mutation: true), id, input.Version, input.Primary, ct);
        return NoContent();
    }

    private PlatformProfile Actor(bool mutation = false)
    {
        if (mutation && (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, settings.Value)))
            throw new ForbiddenException("Platform mutation origin was rejected.");
        return HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile ??
            throw new ForbiddenException("Platform identity is required.");
    }

    public sealed record DomainInput(Guid RestaurantId, string Host);
    public sealed record DomainVersion(Guid Version, bool Remove = false, bool Primary = false);
}
