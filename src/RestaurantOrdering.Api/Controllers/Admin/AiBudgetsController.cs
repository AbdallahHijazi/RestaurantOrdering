using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Api.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/ai-budgets")]
public sealed class AiBudgetsController(ISender sender) : ControllerBase
{
    [HttpGet("policies/{scope}")]
    [Authorize(Policy = ApplicationPolicies.PlatformAiBudgetRead)]
    public Task<AiBudgetView> GetPolicy(AiBudgetScope scope, [FromQuery] Guid? restaurantId,
        [FromQuery] DateOnly period, CancellationToken ct) => sender.Send(new GetAiBudget(new(scope, restaurantId, period)), ct);

    [HttpPut("policies/{scope}")]
    [Authorize(Policy = ApplicationPolicies.PlatformAiBudgetAdministration)]
    [RequestSizeLimit(8192)]
    public Task<AiBudgetView> SetPolicy(AiBudgetScope scope, [FromQuery] Guid? restaurantId,
        [FromQuery] DateOnly period, [FromBody] SetBudgetRequest request, CancellationToken ct) =>
        sender.Send(new SetAiBudget(new(scope, restaurantId, period),
            new(request.Mode, request.SpendingLimit, request.TokenLimit, request.OperationLimit), request.Reason), ct);

    [HttpGet("operations")]
    [Authorize(Policy = ApplicationPolicies.PlatformAiBudgetRead)]
    public Task<IReadOnlyList<AiBudgetOperationView>> Operations(CancellationToken ct, [FromQuery] Guid? restaurantId = null,
        [FromQuery] DateOnly? period = null, [FromQuery] string filter = "all", [FromQuery] int skip = 0, [FromQuery] int take = 50) =>
        sender.Send(new GetAiBudgetOperations(restaurantId, period, filter, skip, take), ct);

    [HttpGet("events")]
    [Authorize(Policy = ApplicationPolicies.PlatformAiBudgetRead)]
    public Task<IReadOnlyList<AiBudgetEventView>> Events(CancellationToken ct, [FromQuery] Guid? restaurantId = null,
        [FromQuery] DateOnly? period = null, [FromQuery] int skip = 0, [FromQuery] int take = 50) =>
        sender.Send(new GetAiBudgetEvents(restaurantId, period, skip, take), ct);

    [HttpPost("operations/{operationId:guid}/reconcile")]
    [Authorize(Policy = ApplicationPolicies.PlatformAiBudgetReconciliation)]
    [RequestSizeLimit(8192)]
    public Task<AiBudgetOperationView> Reconcile(Guid operationId, [FromBody] ReconcileBudgetRequest request, CancellationToken ct) =>
        sender.Send(new ReconcileAiBudget(operationId, request.Action, request.Reason, request.ExpectedVersion, request.Evidence), ct);

    public sealed record SetBudgetRequest(AiBudgetPolicyMode Mode, decimal? SpendingLimit, long? TokenLimit,
        long? OperationLimit, string Reason);
    public sealed record ReconcileBudgetRequest(AiBudgetReconciliation Action, string Reason, string? ExpectedVersion, string? Evidence);
}
