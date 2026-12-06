using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RestaurantOrdering.Application.Common.Models;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/ai-operations")]
[Authorize(Policy = PlatformAccess.ReadAiOperations)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformAiReadController(ISender sender) : ControllerBase
{
    [HttpGet("overview")]
    public Task<AiDashboardReport> Overview([FromQuery] AiReportRange range, CancellationToken ct) =>
        sender.Send(new GetAiDashboard(range), ct);

    [HttpGet("restaurants")]
    public Task<PaginatedList<AiRestaurantReport>> Restaurants([FromQuery] AiReportRange range, [FromQuery] AiReportPage page,
        [FromQuery] string? search, [FromQuery] AiRestaurantBudgetStatus? status, [FromQuery] AiRestaurantSort sort,
        [FromQuery] decimal? minimumSpend, CancellationToken ct) =>
        sender.Send(new GetAiRestaurantDirectory(range, page, search, status, sort, minimumSpend), ct);

    [HttpGet("operations")]
    public Task<PaginatedList<AiOperationReport>> Operations([FromQuery] AiReportRange range, [FromQuery] AiReportPage page,
        [FromQuery] AiOperationReportView view, CancellationToken ct) =>
        sender.Send(new GetAiOperationReport(range, page, view), ct);

    [HttpGet("events")]
    public Task<PaginatedList<AiAuditReport>> Events([FromQuery] AiReportRange range, [FromQuery] AiReportPage page,
        [FromQuery] AiBudgetEventKind? kind, [FromQuery] AiBudgetScope? scope, CancellationToken ct) =>
        sender.Send(new GetAiAuditReport(range, page, kind, scope), ct);

    [HttpGet("deferred")]
    public Task<PaginatedList<AiDeferredReport>> Deferred([FromQuery] AiReportRange range, [FromQuery] AiReportPage page,
        CancellationToken ct) =>
        sender.Send(new GetAiDeferredReport(range, page), ct);

    [HttpGet("/api/v1/platform/ai-budgets/policies/{scope}")]
    public Task<AiBudgetView> Policy(AiBudgetScope scope, [FromQuery] Guid? restaurantId,
        [FromQuery] DateOnly period, CancellationToken ct) =>
        sender.Send(new GetAiBudget(new(scope, restaurantId, period)), ct);
}
