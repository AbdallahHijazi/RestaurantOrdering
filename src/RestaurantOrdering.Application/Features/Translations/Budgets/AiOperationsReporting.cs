using FluentValidation;
using MediatR;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Models;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Budgets;

public enum AiFinancialState { Unpriced = 1, MissingConversion, UnknownUsage, Held, Uncertain, Settled, Released, Blocked, Overrun }
public enum AiRestaurantBudgetStatus { Missing = 1, Available, Warning, Exhausted, Suspended, Unresolved, AtRisk }
public enum AiRestaurantSort { Name, Spending, Exposure, LastActivity }
public enum AiOperationReportView { All, Reconciliation }

public sealed record AiReportRange(DateOnly From, DateOnly To, Guid? RestaurantId, string? Provider, string? Model,
    AiOperationCategory? Category, AiOperationOutcome? Outcome, AiFinancialState? FinancialState);
public sealed record AiReportPage(int Page = 1, int PageSize = 25);
public sealed record AiReportTotals(long Operations, long Blocked, long UnknownCost, long Uncertain, long IncompleteUsage,
    long? Tokens, decimal? EstimatedCost, decimal? RetryCost, decimal? Reserved, decimal? UncertainReserved, decimal? Overrun);
public sealed record AiReportPoint(string Label, AiReportTotals Totals, string? LabelAr = null);
public sealed record AiReportModel(string Provider, string Model, AiOperationCategory Category, AiReportTotals Totals);
public sealed record AiRestaurantLabel(Guid Id, string NameAr, string? NameEn);
public sealed record AiDashboardReport(string? Currency, AiReportTotals Totals, IReadOnlyList<AiReportPoint> Daily,
    IReadOnlyList<AiReportPoint> Monthly, IReadOnlyList<AiReportModel> Models, IReadOnlyList<AiReportPoint> Categories,
    IReadOnlyList<AiReportPoint> Restaurants, AiRestaurantLabel? Restaurant, AiReportCapacity Capacity, int[] Thresholds);
public sealed record AiReportCapacity(AiBudgetView Budget, decimal? Remaining);
public sealed record AiRestaurantReport(AiRestaurantLabel Restaurant, AiBudgetLimits? Policy, AiBudgetScope? PolicyScope,
    decimal? EstimatedCost, decimal? Reserved, decimal? Remaining, decimal? Utilization, AiRestaurantBudgetStatus Status,
    DateTime? LastActivity, long ReconciliationCount, string? Currency);
public sealed record AiOperationReport(Guid Id, AiRestaurantLabel Restaurant, Guid JobId, AiOperationCategory Category,
    string Provider, string Model, int Attempt, DateTime RequestedAt, DateTime? AuthorizedAt, DateTime? DispatchedAt,
    string? ProviderRequestId, AiOperationOutcome Outcome, AiUsageStatus UsageStatus, long? Tokens, int? InputTokens,
    int? OutputTokens, AiFinancialState State, string? Decision, decimal? Cost, decimal? SourceCost,
    string? SourceCurrency, decimal? Reserved, decimal? Overrun, string? Currency, string? ReconciliationVersion);
public sealed record AiDeferredReport(Guid JobId, AiRestaurantLabel Restaurant, string Locale, AiBudgetScope? Scope,
    string? Reason, DateTime? DeferredAt, DateTime? NextAttemptAt, TranslationJobStatus Status);
public sealed record AiAuditReport(AiBudgetEventView Event, AiRestaurantLabel? Restaurant);

public sealed record GetAiDashboard(AiReportRange Range) : IRequest<AiDashboardReport>;
public sealed record GetAiRestaurantDirectory(AiReportRange Range, AiReportPage Page, string? Search,
    AiRestaurantBudgetStatus? Status, AiRestaurantSort Sort, decimal? MinimumSpend) : IRequest<PaginatedList<AiRestaurantReport>>;
public sealed record GetAiOperationReport(AiReportRange Range, AiReportPage Page, AiOperationReportView View)
    : IRequest<PaginatedList<AiOperationReport>>;
public sealed record GetAiAuditReport(AiReportRange Range, AiReportPage Page, AiBudgetEventKind? Kind, AiBudgetScope? Scope)
    : IRequest<PaginatedList<AiAuditReport>>;
public sealed record GetAiDeferredReport(AiReportRange Range, AiReportPage Page) : IRequest<PaginatedList<AiDeferredReport>>;

public interface IAiOperationsReporting
{
    Task<AiDashboardReport> DashboardAsync(GetAiDashboard request, CancellationToken ct);
    Task<PaginatedList<AiRestaurantReport>> RestaurantsAsync(GetAiRestaurantDirectory request, CancellationToken ct);
    Task<PaginatedList<AiOperationReport>> OperationsAsync(GetAiOperationReport request, CancellationToken ct);
    Task<PaginatedList<AiAuditReport>> EventsAsync(GetAiAuditReport request, CancellationToken ct);
    Task<PaginatedList<AiDeferredReport>> DeferredAsync(GetAiDeferredReport request, CancellationToken ct);
}

public sealed class AiOperationsReportHandler(IAiOperationsReporting reports, ICurrentUserService user)
    : IRequestHandler<GetAiDashboard, AiDashboardReport>,
        IRequestHandler<GetAiRestaurantDirectory, PaginatedList<AiRestaurantReport>>,
        IRequestHandler<GetAiOperationReport, PaginatedList<AiOperationReport>>,
        IRequestHandler<GetAiAuditReport, PaginatedList<AiAuditReport>>,
        IRequestHandler<GetAiDeferredReport, PaginatedList<AiDeferredReport>>
{
    public Task<AiDashboardReport> Handle(GetAiDashboard request, CancellationToken ct)
    {
        Validate(request.Range);
        return reports.DashboardAsync(request, ct);
    }

    public Task<PaginatedList<AiRestaurantReport>> Handle(GetAiRestaurantDirectory request, CancellationToken ct)
    {
        Validate(request.Range, request.Page);
        if (!Known(request.Status) || !Enum.IsDefined(request.Sort) || request.Search?.Length > 120 || request.MinimumSpend < 0)
            throw Invalid("directory", "Use a valid search, spending floor, status and sort order.");
        return reports.RestaurantsAsync(request, ct);
    }

    public async Task<PaginatedList<AiOperationReport>> Handle(GetAiOperationReport request, CancellationToken ct)
    {
        Validate(request.Range, request.Page);
        if (!Enum.IsDefined(request.View))
            throw Invalid("view", "Select a valid operation view.");
        var page = await reports.OperationsAsync(request, ct);
        return user.PlatformUserId is null ? page : new(
            page.Items.Select(item => item with { ProviderRequestId = null }).ToArray(),
            page.PageNumber, request.Page.PageSize, page.TotalCount);
    }

    public async Task<PaginatedList<AiAuditReport>> Handle(GetAiAuditReport request, CancellationToken ct)
    {
        Validate(request.Range, request.Page);
        if (!Known(request.Kind) || !Known(request.Scope))
            throw Invalid("event", "Select a valid event type and scope.");
        var page = await reports.EventsAsync(request, ct);
        return user.PlatformUserId is null ? page : new(
            page.Items.Select(item => item with
            {
                Event = item.Event with { ActorId = null, Reason = null, Details = null }
            }).ToArray(), page.PageNumber, request.Page.PageSize, page.TotalCount);
    }

    public Task<PaginatedList<AiDeferredReport>> Handle(GetAiDeferredReport request, CancellationToken ct)
    {
        Validate(request.Range, request.Page);
        return reports.DeferredAsync(request, ct);
    }

    private void Validate(AiReportRange range, AiReportPage? page = null)
    {
        AiReadAuthorization.Ensure(user);
        if (range.From == default || range.To.DayNumber - range.From.DayNumber is < 1 or > 366 ||
            range.To >= new DateOnly(9999, 12, 1))
            throw Invalid("range", "Provide a UTC date range of 1–366 days with an exclusive end.");
        if (range.Provider?.Length > 32 || range.Model?.Length > 128 || range.RestaurantId == Guid.Empty ||
            !Known(range.Category) || !Known(range.Outcome) || !Known(range.FinancialState))
            throw Invalid("filters", "Provide valid operation filters.");
        if (page is not null && (page.Page is < 1 or > 100_000 || page.PageSize is < 1 or > 100))
            throw Invalid("page", "Use a page number starting at 1 and a page size of at most 100.");
    }

    private static bool Known<T>(T? value) where T : struct, Enum => value is null || Enum.IsDefined(value.Value);
    private static ValidationException Invalid(string field, string message) =>
        new([new FluentValidation.Results.ValidationFailure(field, message)]);
}
