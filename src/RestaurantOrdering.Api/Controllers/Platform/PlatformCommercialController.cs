using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Infrastructure.Commercial;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/commercial")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformCommercialController(CommercialService commerce, IConfiguration config,
    IOptions<PlatformJwtOptions> options) : ControllerBase
{
    [HttpGet("customers")]
    [Authorize(Policy = PlatformAccess.Customers)]
    public Task<object> Customers(string? search, bool? active, int page = 1, CancellationToken ct = default) =>
        List("customers", search, active, page, ct);

    [HttpGet("restaurants")]
    [Authorize(Policy = PlatformAccess.Restaurants)]
    public Task<object> Restaurants(string? search, bool? active, int page = 1, CancellationToken ct = default) =>
        List("restaurants", search, active, page, ct);

    [HttpGet("plans")]
    [Authorize(Policy = PlatformAccess.Plans)]
    public Task<object> Plans(string? search, bool? active, int page = 1, CancellationToken ct = default) =>
        List("plans", search, active, page, ct);

    [HttpGet("subscriptions")]
    [Authorize(Policy = PlatformAccess.Subscriptions)]
    public Task<object> Subscriptions(string? search, bool? active, int page = 1, CancellationToken ct = default) =>
        List("subscriptions", search, active, page, ct);

    [HttpGet("customers/{id:guid}")]
    [Authorize(Policy = PlatformAccess.Customers)]
    public Task<object> Customer(Guid id, CancellationToken ct) { RequireEnabled(); return commerce.CustomerDetailsAsync(id, ct); }

    [HttpGet("restaurants/{id:guid}")]
    [Authorize(Policy = PlatformAccess.Restaurants)]
    public Task<object> Restaurant(Guid id, CancellationToken ct) { RequireEnabled(); return commerce.RestaurantDetailsAsync(id, ct); }

    [HttpGet("subscriptions/{id:guid}")]
    [Authorize(Policy = PlatformAccess.Subscriptions)]
    public Task<object> Subscription(Guid id, CancellationToken ct)
    {
        RequireEnabled();
        return commerce.SubscriptionDetailsAsync(id, Profile.Permissions.Contains(PlatformAccess.Payments), ct);
    }

    [HttpPost("customers")]
    [HttpPost("customers/{id:guid}")]
    [Authorize(Policy = PlatformAccess.Customers)]
    public async Task<IActionResult> SaveCustomer(Guid? id, CustomerInput input, CancellationToken ct) =>
        Ok(await commerce.SaveCustomerAsync(id, input, MutationActor(), ct));

    [HttpPost("restaurants")]
    [HttpPost("restaurants/{id:guid}")]
    [Authorize(Policy = PlatformAccess.Restaurants)]
    public async Task<IActionResult> SaveRestaurant(Guid? id, RestaurantInput input, CancellationToken ct)
    {
        var actor = MutationActor();
        if (input.EnrollLegacy && !Profile.Permissions.Contains(PlatformAccess.Subscriptions))
            return Forbid(PlatformAccess.Scheme);
        return Ok(new { Id = await commerce.SaveRestaurantAsync(id, input, actor, ct) });
    }

    [HttpPost("plans")]
    [HttpPost("plans/{id:guid}")]
    [Authorize(Policy = PlatformAccess.Plans)]
    public async Task<IActionResult> SavePlan(Guid? id, PlanInput input, CancellationToken ct) =>
        Ok(await commerce.SavePlanAsync(id, input, MutationActor(), ct));

    [HttpPost("subscriptions")]
    [Authorize(Policy = PlatformAccess.Subscriptions)]
    public async Task<IActionResult> CreateSubscription(SubscriptionInput input, CancellationToken ct) =>
        Ok(await commerce.CreateSubscriptionAsync(input, MutationActor(), ct));

    [HttpPost("subscriptions/{id:guid}/change")]
    [Authorize(Policy = PlatformAccess.Subscriptions)]
    public async Task<IActionResult> ChangeSubscription(Guid id, SubscriptionChange input, CancellationToken ct) =>
        Ok(await commerce.ChangeSubscriptionAsync(id, input, MutationActor(), ct));

    [HttpPost("subscriptions/{id:guid}/payments")]
    [Authorize(Policy = PlatformAccess.Payments)]
    [Authorize(Policy = PlatformAccess.FinanceCreate)]
    public async Task<IActionResult> Payment(Guid id, PaymentInput input, CancellationToken ct) =>
        Ok(await commerce.RecordPaymentAsync(id, input, MutationActor(), ct));

    [HttpPost("restaurants/{id:guid}/owner-access")]
    [Authorize(Policy = PlatformAccess.OwnerAccess)]
    public Task<object> OwnerAccess(Guid id, CancellationToken ct) =>
        commerce.IssueOwnerAccessAsync(id, MutationActor(), ct);

    private Task<object> List(string kind, string? search, bool? active, int page, CancellationToken ct)
    {
        RequireEnabled();
        if (search?.Length > 150) throw new ConflictException("Shorten the search term.");
        return commerce.ListAsync(kind, search, active, page, ct);
    }

    private PlatformProfile Profile => HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile
        ?? throw new UnauthorizedAccessException();

    private Guid MutationActor()
    {
        RequireEnabled();
        if (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value))
            throw new ForbiddenException("Platform mutation origin was rejected.");
        return Profile.Id;
    }

    private void RequireEnabled()
    {
        if (!config.GetValue<bool>("Commercial:Enabled"))
            throw new NotFoundException("Commercial module", "disabled");
    }
}

