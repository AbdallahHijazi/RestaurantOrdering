using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Models;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.Translation;

internal sealed class AiOperationsReporting(ApplicationDbContext db, AiBudgetAccounting accounting,
    IAiBudgetManagement budgets, IDateTimeService clock) : IAiOperationsReporting
{
    private string? Currency => accounting.Options.Currency;

    public async Task<AiDashboardReport> DashboardAsync(GetAiDashboard request, CancellationToken ct)
    {
        var range = request.Range;
        var rows = Filter(range);
        var totals = await Aggregate(rows.GroupBy(_ => 1)).SingleOrDefaultAsync(ct);
        var daily = await Aggregate(rows.GroupBy(row => row.Date.Date)).OrderBy(row => row.Key).ToListAsync(ct);
        var monthly = await Aggregate(rows.GroupBy(row => new { row.Date.Year, row.Date.Month }))
            .OrderBy(row => row.Key.Year).ThenBy(row => row.Key.Month).ToListAsync(ct);
        var models = await Aggregate(rows.GroupBy(row => new
            { row.Operation.Provider, row.Model, row.Operation.Category }))
            .OrderByDescending(row => row.Operations).ThenBy(row => row.Key.Provider).ThenBy(row => row.Key.Model)
            .ThenBy(row => row.Key.Category).Take(24).ToListAsync(ct);
        var categories = await Aggregate(rows.GroupBy(row => row.Operation.Category)).OrderBy(row => row.Key).ToListAsync(ct);
        var restaurants = await Aggregate(rows.GroupBy(row => new { row.Restaurant.Id, row.Restaurant.NameAr, row.Restaurant.NameEn }))
            .OrderByDescending(row => row.Cost).ThenByDescending(row => row.Operations).ThenBy(row => row.Key.Id)
            .Take(12).ToListAsync(ct);

        var restaurant = range.RestaurantId is { } id
            ? await db.Restaurants.IgnoreQueryFilters().Where(row => row.Id == id)
                .Select(row => new AiRestaurantLabel(row.Id, row.NameAr, row.NameEn)).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Restaurant", id)
            : null;
        var period = BudgetPeriod(range);
        var budget = await budgets.ReadAsync(new(restaurant is null ? AiBudgetScope.Platform : AiBudgetScope.Restaurant,
            restaurant?.Id, period), ct);
        var remaining = budget.PolicyCurrency == Currency && budget.Policy?.SpendingLimit is { } limit &&
            budget.Balance is { UnknownExposure: 0 } balance
            ? Math.Max(0, limit - balance.Consumed - balance.Reserved - balance.Carried) : (decimal?)null;
        return new(Currency, totals?.Totals() ?? new(0, 0, 0, 0, 0, null, null, null, null, null, null),
            daily.Select(row => new AiReportPoint(row.Key.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), row.Totals())).ToArray(),
            monthly.Select(row => new AiReportPoint(FormattableString.Invariant($"{row.Key.Year:0000}-{row.Key.Month:00}-01"), row.Totals())).ToArray(),
            models.Select(row => new AiReportModel(row.Key.Provider, row.Key.Model, row.Key.Category, row.Totals())).ToArray(),
            categories.Select(row => new AiReportPoint(row.Key.ToString(), row.Totals())).ToArray(),
            restaurants.Select(row => new AiReportPoint(row.Key.NameEn ?? row.Key.NameAr, row.Totals(), row.Key.NameAr)).ToArray(),
            restaurant, new(budget, remaining), accounting.Options.WarningThresholds);
    }

    public async Task<PaginatedList<AiRestaurantReport>> RestaurantsAsync(GetAiRestaurantDirectory request, CancellationToken ct)
    {
        var range = request.Range;
        var period = BudgetPeriod(range);
        var currency = Currency ?? string.Empty;
        var threshold = accounting.Options.WarningThresholds.DefaultIfEmpty(100).Min() / 100m;
        var fallback = await AiBudgetAccounting.PolicyAsync(db, new(AiBudgetScope.RestaurantDefault, null, period), ct);
        var defaultMode = fallback?.Mode;
        var defaultLimit = fallback?.SpendingLimit;
        var defaultTokens = fallback?.TokenLimit;
        var defaultOperations = fallback?.OperationLimit;
        var defaultCurrency = fallback?.Currency;
        var reservations = AiBudgetAccounting.ReservationBalances(db, period, range.RestaurantId, currency, clock.UtcNow, true);
        var legacy = AiBudgetAccounting.LegacyBalances(db, period, range.RestaurantId, currency, true);
        var activity = Filter(range).GroupBy(row => row.Operation.RestaurantId).Select(group => new
        {
            RestaurantId = group.Key,
            LastActivity = (DateTime?)group.Max(row => row.Date),
            Cost = group.Sum(row => row.Cost ?? 0m),
            Known = group.Sum(row => row.Cost != null ? 1L : 0L),
        });
        var restaurants = db.Restaurants.AsNoTracking().Where(row => range.RestaurantId == null || row.Id == range.RestaurantId);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            restaurants = restaurants.Where(row => row.NameAr.Contains(search) || row.NameEn!.Contains(search));
        }

        var rows = from restaurant in restaurants
                   from policy in db.AiBudgetPolicies.AsNoTracking()
                       .Where(row => row.Scope == AiBudgetScope.Restaurant && row.RestaurantId == restaurant.Id && row.Period <= period)
                       .OrderByDescending(row => row.Period).Take(1).DefaultIfEmpty()
                   join reservation in reservations on restaurant.Id equals reservation.RestaurantId into measured
                   from reservation in measured.DefaultIfEmpty()
                   join old in legacy on restaurant.Id equals old.RestaurantId into older
                   from old in older.DefaultIfEmpty()
                   join usage in activity on restaurant.Id equals usage.RestaurantId into activities
                   from usage in activities.DefaultIfEmpty()
                   let inherited = policy == null || policy.Mode == AiBudgetPolicyMode.Inherit
                   let mode = inherited ? defaultMode : policy!.Mode
                   let limit = inherited ? defaultLimit : policy!.SpendingLimit
                   let tokenLimit = inherited ? defaultTokens : policy!.TokenLimit
                   let operationLimit = inherited ? defaultOperations : policy!.OperationLimit
                   let policyCurrency = inherited ? defaultCurrency : policy!.Currency
                   let exposure = ((decimal?)reservation!.Reserved ?? 0m) + ((decimal?)reservation.Carried ?? 0m)
                   let consumed = ((decimal?)reservation!.Consumed ?? 0m) + ((decimal?)old!.Consumed ?? 0m)
                   let uncertain = ((long?)reservation!.Uncertain ?? 0L) + ((long?)old!.Unknown ?? 0L)
                   let unknown = ((long?)reservation!.Unknown ?? 0L) + ((long?)old!.Unknown ?? 0L)
                   let tokens = ((long?)reservation!.Tokens ?? 0L) + ((long?)old!.Tokens ?? 0L)
                   let operations = ((long?)reservation!.Operations ?? 0L) + ((long?)old!.Operations ?? 0L)
                   let utilized = consumed + exposure
                   let capacity = limit - utilized
                   let status = mode == null || policyCurrency != currency ? AiRestaurantBudgetStatus.Missing :
                       mode == AiBudgetPolicyMode.Suspended ? AiRestaurantBudgetStatus.Suspended :
                       unknown > 0 ? AiRestaurantBudgetStatus.Unresolved :
                       capacity <= 0 || tokens >= tokenLimit || operations >= operationLimit ? AiRestaurantBudgetStatus.Exhausted :
                       utilized >= limit * threshold ? AiRestaurantBudgetStatus.Warning : AiRestaurantBudgetStatus.Available
                   select new
                   {
                       restaurant.Id, restaurant.NameAr, restaurant.NameEn, mode, limit, tokenLimit, operationLimit,
                       inherited, status, exposure, capacity, utilized, unknown, policyCurrency,
                       spending = usage!.Known > 0 ? (decimal?)usage.Cost : null, usage!.LastActivity, uncertain
                   };
        if (request.Status == AiRestaurantBudgetStatus.AtRisk)
            rows = rows.Where(row => row.status == AiRestaurantBudgetStatus.Warning || row.status == AiRestaurantBudgetStatus.Exhausted ||
                row.status == AiRestaurantBudgetStatus.Unresolved);
        else if (request.Status is { } selectedStatus)
            rows = rows.Where(row => row.status == selectedStatus);
        if (request.MinimumSpend is { } floor)
            rows = rows.Where(row => row.spending >= floor);
        var sorted = request.Sort switch
        {
            AiRestaurantSort.Spending => rows.OrderByDescending(row => row.spending),
            AiRestaurantSort.Exposure => rows.OrderByDescending(row => row.exposure),
            AiRestaurantSort.LastActivity => rows.OrderByDescending(row => row.LastActivity),
            _ => rows.OrderBy(row => row.NameEn ?? row.NameAr)
        };
        var total = await rows.CountAsync(ct);
        var page = await Page(sorted.ThenBy(row => row.Id), request.Page).ToListAsync(ct);
        return new(page.Select(row => new AiRestaurantReport(new(row.Id, row.NameAr, row.NameEn),
            row.mode is { } mode ? new(mode, row.limit, row.tokenLimit, row.operationLimit) : null,
            row.mode is null ? null : row.inherited ? AiBudgetScope.RestaurantDefault : AiBudgetScope.Restaurant,
            row.spending, Currency is null || row.exposure == 0 && row.unknown > 0 ? null : row.exposure,
            row.unknown == 0 && row.policyCurrency == Currency && row.capacity is { } capacity ? Math.Max(0, capacity) : null,
            row.unknown == 0 && row.policyCurrency == Currency && row.limit > 0 ? row.utilized / row.limit * 100 : null,
            row.status, row.LastActivity, row.uncertain, Currency)).ToArray(), request.Page.Page, request.Page.PageSize, total);
    }

    public async Task<PaginatedList<AiOperationReport>> OperationsAsync(GetAiOperationReport request, CancellationToken ct)
    {
        var rows = Filter(request.Range);
        if (request.View == AiOperationReportView.Reconciliation)
            rows = rows.Where(row => row.State == AiFinancialState.Unpriced || row.State == AiFinancialState.MissingConversion ||
                row.State == AiFinancialState.UnknownUsage || row.State == AiFinancialState.Held ||
                row.State == AiFinancialState.Uncertain || row.State == AiFinancialState.Overrun);
        var total = await rows.CountAsync(ct);
        var page = await Page(rows.OrderByDescending(row => row.Date).ThenBy(row => row.Operation.Id), request.Page).ToArrayAsync(ct);
        return new(page.Select(row =>
        {
            var operation = row.Operation;
            var reserve = row.Reservation;
            return new AiOperationReport(operation.Id, new(row.Restaurant.Id, row.Restaurant.NameAr, row.Restaurant.NameEn),
                operation.TranslationJobId, operation.Category, operation.Provider, row.Model, operation.AttemptNumber,
                operation.RequestedAt, reserve?.AuthorizedAt, operation.DispatchedAt, operation.ProviderRequestId,
                operation.Outcome, operation.UsageStatus, operation.TotalTokens, operation.InputTokens, operation.OutputTokens,
                row.State, reserve?.DecisionCode, row.Cost, reserve?.SettledSourceCost ?? operation.EstimatedCost,
                reserve?.SettledSourceCurrency ?? operation.Currency, reserve?.ReservedAmount, reserve?.OverrunAmount,
                reserve?.AccountingCurrency ?? Currency, row.Unresolved && !row.Active
                    ? AiBudgetReconciliationVersion.Create(operation, reserve) : null);
        }).ToArray(), request.Page.Page, request.Page.PageSize, total);
    }

    public async Task<PaginatedList<AiAuditReport>> EventsAsync(GetAiAuditReport request, CancellationToken ct)
    {
        var range = request.Range;
        var start = AiBudgetMath.Start(range.From);
        var end = AiBudgetMath.Start(range.To);
        var rows = db.AiBudgetEvents.AsNoTracking().Where(row => row.OccurredAt >= start && row.OccurredAt < end &&
            (range.RestaurantId == null || row.RestaurantId == range.RestaurantId) &&
            (request.Kind == null || row.Kind == request.Kind) && (request.Scope == null || row.Scope == request.Scope));
        if (range.Provider != null || range.Model != null || range.Category != null || range.Outcome != null || range.FinancialState != null)
        {
            var operationIds = Filter(range).Select(row => row.Operation.Id);
            rows = rows.Where(row => row.OperationId != null && operationIds.Contains(row.OperationId.Value));
        }
        var query = from row in rows
                    join restaurant in db.Restaurants.IgnoreQueryFilters().AsNoTracking() on row.RestaurantId equals restaurant.Id into names
                    from restaurant in names.DefaultIfEmpty()
                    orderby row.OccurredAt descending, row.Id
                    select new AiAuditReport(new(row.Id, row.Kind, row.Scope, row.RestaurantId, row.OperationId,
                        row.ActorId, row.Period, row.OccurredAt, row.Threshold, row.Reason, row.Details),
                        restaurant == null ? null : new(restaurant.Id, restaurant.NameAr, restaurant.NameEn));
        return new(await Page(query, request.Page).ToArrayAsync(ct), request.Page.Page, request.Page.PageSize, await rows.CountAsync(ct));
    }

    public async Task<PaginatedList<AiDeferredReport>> DeferredAsync(GetAiDeferredReport request, CancellationToken ct)
    {
        var range = request.Range;
        var start = AiBudgetMath.Start(range.From);
        var end = AiBudgetMath.Start(range.To);
        // Select the actual latest denied operation before applying the report filters.
        var query = from job in db.TranslationJobs.AsNoTracking()
                    where job.BudgetDeferred && job.Status == TranslationJobStatus.Queued &&
                        (range.RestaurantId == null || job.RestaurantId == range.RestaurantId)
                    from operation in db.AiUsageOperations.AsNoTracking()
                        .Where(row => row.TranslationJobId == job.Id && row.RestaurantId == job.RestaurantId &&
                            row.BudgetReservation!.State == AiBudgetReservationState.Blocked)
                        .OrderByDescending(row => row.RequestedAt).ThenByDescending(row => row.Id).Take(1)
                    where operation.RequestedAt >= start && operation.RequestedAt < end &&
                        (range.Provider == null || operation.Provider == range.Provider) &&
                        (range.Model == null || (operation.ReportedModel ?? operation.RequestedModel) == range.Model) &&
                        (range.Category == null || operation.Category == range.Category) &&
                        (range.Outcome == null || operation.Outcome == range.Outcome) &&
                        (range.FinancialState == null || range.FinancialState == AiFinancialState.Blocked)
                    join restaurant in db.Restaurants.AsNoTracking() on job.RestaurantId equals restaurant.Id
                    join e in db.AiBudgetEvents.AsNoTracking().Where(row => row.Kind == AiBudgetEventKind.Blocked)
                        on operation.Id equals e.OperationId into blockedEvents
                    from e in blockedEvents.DefaultIfEmpty()
                    orderby job.NextAttemptAt, job.Id
                    select new AiDeferredReport(job.Id, new(restaurant.Id, restaurant.NameAr, restaurant.NameEn),
                        job.TargetLocaleCode, e == null ? null : e.Scope, operation.BudgetReservation!.DecisionCode,
                        operation.RequestedAt, job.NextAttemptAt, job.Status);
        return new(await Page(query, request.Page).ToArrayAsync(ct), request.Page.Page, request.Page.PageSize, await query.CountAsync(ct));
    }

    private IQueryable<ReportRow> Filter(AiReportRange range)
    {
        var start = AiBudgetMath.Start(range.From);
        var end = AiBudgetMath.Start(range.To);
        var currency = Currency;
        var now = clock.UtcNow;
        var query = from operation in db.AiUsageOperations.AsNoTracking()
                    where (operation.DispatchedAt >= start && operation.DispatchedAt < end ||
                           operation.DispatchedAt == null && operation.RequestedAt >= start && operation.RequestedAt < end) &&
                        (range.RestaurantId == null || operation.RestaurantId == range.RestaurantId) &&
                        (range.Provider == null || operation.Provider == range.Provider) &&
                        (range.Category == null || operation.Category == range.Category) &&
                        (range.Outcome == null || operation.Outcome == range.Outcome)
                    join restaurant in db.Restaurants.IgnoreQueryFilters().AsNoTracking() on operation.RestaurantId equals restaurant.Id
                    join job in db.TranslationJobs.AsNoTracking() on operation.TranslationJobId equals job.Id
                    let reservation = operation.BudgetReservation
                    let model = operation.ReportedModel ?? operation.RequestedModel
                    let blocked = reservation != null && reservation.State == AiBudgetReservationState.Blocked
                    let settled = reservation != null && reservation.State == AiBudgetReservationState.Settled
                    let held = reservation != null && (reservation.State == AiBudgetReservationState.Held ||
                        reservation.State == AiBudgetReservationState.Uncertain)
                    let dispatched = operation.DispatchedAt != null && operation.Outcome != AiOperationOutcome.NotDispatched
                    let cost = currency == null ? null : settled && reservation!.AccountingCurrency == currency
                        ? reservation.ConsumedAmount : reservation == null && dispatched && operation.Currency == currency
                            ? operation.EstimatedCost : null
                    let unresolved = dispatched && (held || reservation == null && cost == null)
                    let active = job.Status == TranslationJobStatus.Running && job.ClaimedAt != null &&
                        job.ClaimedAt <= operation.DispatchedAt && job.LeaseExpiresAt != null && job.LeaseExpiresAt > now
                    let uncertain = unresolved && (reservation == null || reservation.State == AiBudgetReservationState.Uncertain ||
                        operation.CompletedAt != null || !active)
                    let state = blocked ? AiFinancialState.Blocked :
                        reservation != null && reservation.State == AiBudgetReservationState.Released ? AiFinancialState.Released :
                        settled ? (reservation!.OverrunAmount > 0 || reservation.OverrunTokens > 0
                            ? AiFinancialState.Overrun : cost == null ? AiFinancialState.MissingConversion : AiFinancialState.Settled) :
                        cost != null ? AiFinancialState.Settled :
                        uncertain && operation.UsageStatus == AiUsageStatus.Unknown ? AiFinancialState.UnknownUsage :
                        uncertain && operation.EstimatedCost == null ? AiFinancialState.Unpriced :
                        uncertain && (operation.Currency != currency || currency == null ||
                            operation.EstimatedCost != null && reservation != null && reservation.AccountingCurrency != currency)
                            ? AiFinancialState.MissingConversion :
                        uncertain ? AiFinancialState.Uncertain : held || dispatched ? AiFinancialState.Held : AiFinancialState.Released
                    where (range.Model == null || model == range.Model) &&
                        (range.FinancialState == null || state == range.FinancialState)
                    select new ReportRow
                    {
                        Operation = operation, Reservation = reservation, Restaurant = restaurant, Model = model,
                        Date = operation.DispatchedAt ?? operation.RequestedAt, State = state, Cost = cost,
                        Reserved = held && reservation!.AccountingCurrency == currency ? reservation.ReservedAmount : null,
                        Overrun = settled && reservation!.AccountingCurrency == currency ? reservation.OverrunAmount : null,
                        Blocked = blocked, Unresolved = unresolved, Uncertain = uncertain, Dispatched = dispatched, Active = active
                    };
        return query;
    }

    private static IQueryable<ReportAggregate<TKey>> Aggregate<TKey>(IQueryable<IGrouping<TKey, ReportRow>> groups) =>
        groups.Select(group => new ReportAggregate<TKey>
        {
            Key = group.Key,
            Operations = group.LongCount(),
            Blocked = group.LongCount(row => row.Blocked),
            Unknown = group.LongCount(row => row.Dispatched && row.Cost == null && row.State != AiFinancialState.Released),
            Uncertain = group.LongCount(row => row.Uncertain),
            Incomplete = group.LongCount(row => row.Dispatched && row.Operation.UsageStatus != AiUsageStatus.ProviderReported),
            TokenCount = group.LongCount(row => row.Dispatched && row.Operation.TotalTokens != null),
            Tokens = group.Sum(row => row.Dispatched ? (long?)row.Operation.TotalTokens : null),
            // Missing currency can fold a monetary projection to an untyped SQL NULL.
            // Aggregate typed operands and use the known-value counts to preserve null totals.
            Known = group.Sum(row => row.Cost != null ? 1L : 0L),
            Cost = group.Sum(row => row.Cost ?? 0m),
            RetryKnown = group.Sum(row => row.Operation.AttemptNumber > 1 && row.Cost != null ? 1L : 0L),
            RetryCost = group.Sum(row => row.Operation.AttemptNumber > 1 ? row.Cost ?? 0m : 0m),
            ReservedKnown = group.Sum(row => row.Reserved != null ? 1L : 0L),
            Reserved = group.Sum(row => row.Reserved ?? 0m),
            UncertainKnown = group.Sum(row => row.Uncertain && row.Reserved != null ? 1L : 0L),
            UncertainReserved = group.Sum(row => row.Uncertain ? row.Reserved ?? 0m : 0m),
            OverrunKnown = group.Sum(row => row.Overrun != null ? 1L : 0L),
            Overrun = group.Sum(row => row.Overrun ?? 0m)
        });

    private static IQueryable<T> Page<T>(IQueryable<T> query, AiReportPage page) =>
        query.Skip((page.Page - 1) * page.PageSize).Take(page.PageSize);

    private static DateOnly BudgetPeriod(AiReportRange range) =>
        new(range.To.AddDays(-1).Year, range.To.AddDays(-1).Month, 1);

    private sealed class ReportRow
    {
        public AiUsageOperation Operation { get; init; } = null!;
        public AiBudgetReservation? Reservation { get; init; }
        public Restaurant Restaurant { get; init; } = null!;
        public string Model { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public AiFinancialState State { get; init; }
        public decimal? Cost { get; init; }
        public decimal? Reserved { get; init; }
        public decimal? Overrun { get; init; }
        public bool Blocked { get; init; }
        public bool Unresolved { get; init; }
        public bool Uncertain { get; init; }
        public bool Dispatched { get; init; }
        public bool Active { get; init; }
    }

    private sealed class ReportAggregate<TKey>
    {
        public TKey Key { get; init; } = default!;
        public long Operations { get; init; }
        public long Blocked { get; init; }
        public long Unknown { get; init; }
        public long Uncertain { get; init; }
        public long Incomplete { get; init; }
        public long TokenCount { get; init; }
        public long? Tokens { get; init; }
        public long Known { get; init; }
        public decimal? Cost { get; init; }
        public long RetryKnown { get; init; }
        public decimal? RetryCost { get; init; }
        public long ReservedKnown { get; init; }
        public decimal? Reserved { get; init; }
        public long UncertainKnown { get; init; }
        public decimal? UncertainReserved { get; init; }
        public long OverrunKnown { get; init; }
        public decimal? Overrun { get; init; }
        public AiReportTotals Totals() => new(Operations, Blocked, Unknown, Uncertain, Incomplete,
            TokenCount > 0 ? Tokens : null, Known > 0 ? Cost : null, RetryKnown > 0 ? RetryCost : null,
            ReservedKnown > 0 ? Reserved : null, UncertainKnown > 0 ? UncertainReserved : null, OverrunKnown > 0 ? Overrun : null);
    }
}
