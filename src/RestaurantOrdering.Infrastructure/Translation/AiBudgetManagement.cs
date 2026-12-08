using System.Data;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.Translation;

internal sealed class AiBudgetManagement(ApplicationDbContext db, IServiceScopeFactory scopes,
    AiBudgetAccounting accounting, IDateTimeService clock) : IAiBudgetManagement
{
    internal async Task FlagAbandonedAsync(CancellationToken ct)
    {
        if (!db.Database.IsSqlServer() || (!await AiBudgetAccounting.RecordedSettlements(db).AnyAsync(ct) &&
            !await Abandoned(db, clock.UtcNow).AnyAsync(ct)))
        {
            return;
        }
        await InTransactionAsync(async (context, token) =>
        {
            var now = clock.UtcNow;
            await accounting.RecoverRecordedSettlementsAsync(context, now, token);
            var abandoned = await Abandoned(context, now).Include(row => row.Operation)
                .OrderBy(row => row.AuthorizedAt).Take(50).ToListAsync(token);
            foreach (var row in abandoned)
            {
                row.State = AiBudgetReservationState.Uncertain;
                await AiBudgetAccounting.RecordAsync(context, $"uncertain:{row.OperationId:N}", AiBudgetEventKind.Uncertain,
                    new(AiBudgetScope.Restaurant, row.Operation.RestaurantId, row.Period), now, token,
                    row.OperationId, reason: "LEASE_ENDED");
            }
            await context.SaveChangesAsync(token);
            return abandoned.Count;
        }, ct);
    }

    private static IQueryable<AiBudgetReservation> Abandoned(ApplicationDbContext context, DateTime now) =>
        context.AiBudgetReservations.Where(row => row.State == AiBudgetReservationState.Held && row.Operation.CompletedAt == null &&
            !context.TranslationJobs.Any(job => job.Id == row.Operation.TranslationJobId &&
                job.Status == TranslationJobStatus.Running && job.ClaimedAt <= row.Operation.DispatchedAt &&
                job.LeaseExpiresAt > now));

    public async Task<AiBudgetView> ReadAsync(AiBudgetAddress address, CancellationToken ct)
    {
        await ValidateAddressAsync(db, address, ct);
        return await DescribeAsync(db, address, ct);
    }

    public async Task<AiBudgetView> ReadVersionedAsync(AiBudgetAddress address, CancellationToken ct)
    {
        await ValidateAddressAsync(db, address, ct);
        return await DescribeVersionedAsync(db, address, ct);
    }

    public Task<AiBudgetView> SetVersionedAsync(AiBudgetAddress address, AiBudgetLimits limits, Guid actor,
        string reason, string version, CancellationToken ct)
    {
        ValidateVersion(version);
        if (address.Scope != AiBudgetScope.Restaurant)
            throw Invalid(nameof(address.Scope), "Only restaurant budgets can be updated.");
        return SetCoreAsync(address, limits, actor, reason, version, ct);
    }

    public Task<AiBudgetView> SetAsync(AiBudgetAddress address, AiBudgetLimits limits, Guid actor, string reason, CancellationToken ct) =>
        SetCoreAsync(address, limits, actor, reason, null, ct);

    private Task<AiBudgetView> SetCoreAsync(AiBudgetAddress address, AiBudgetLimits limits, Guid actor, string reason,
        string? version, CancellationToken ct)
    {
        ValidateReason(reason);
        ValidateLimits(address.Scope, limits);
        var eventKey = $"policy:{Guid.NewGuid():N}";
        return InTransactionAsync(async (context, token) =>
        {
            await ValidateAddressAsync(context, address, token);
            var now = clock.UtcNow;
            var current = AiBudgetMath.Month(now);
            if (address.Period < current)
            {
                throw new ConflictException("Past budget policies are retained as audit history.");
            }
            if (await context.AiBudgetEvents.AnyAsync(row => row.EventKey == eventKey, token))
            {
                return version is null ? await DescribeAsync(context, address, token)
                    : await DescribeVersionedAsync(context, address, token);
            }
            if (version is not null && version != await PolicyVersionAsync(context, address, token))
                throw new ConflictException("The budget policy changed. Reload it before updating.");

            var currency = accounting.Options.Currency;
            if (currency is null)
            {
                throw new ConflictException("Configure the platform accounting currency before setting budgets.");
            }

            var before = await AiBudgetAccounting.PolicyAsync(context, address, token);
            var row = await context.AiBudgetPolicies.SingleOrDefaultAsync(policy => policy.Scope == address.Scope &&
                policy.RestaurantId == address.RestaurantId && policy.Period == address.Period, token);
            if (row is null)
            {
                row = new AiBudgetPolicy { Scope = address.Scope, RestaurantId = address.RestaurantId, Period = address.Period };
                context.AiBudgetPolicies.Add(row);
            }
            else if (row.Currency == currency && ToLimits(row) == limits)
            {
                return version is null ? await DescribeAsync(context, address, token)
                    : await DescribeVersionedAsync(context, address, token);
            }
            row.Currency = currency;
            row.Mode = limits.Mode;
            row.SpendingLimit = limits.SpendingLimit;
            row.TokenLimit = limits.TokenLimit;
            row.OperationLimit = limits.OperationLimit;
            await AiBudgetAccounting.RecordAsync(context, eventKey, AiBudgetEventKind.PolicyChanged, address, now, token,
                actor: actor, reason: reason.Trim(), details: JsonSerializer.Serialize(new
                {
                    Previous = before is null ? null : ToLimits(before),
                    Current = limits,
                    Currency = currency,
                    PreviousCurrency = before?.Currency,
                    PreviousEffectivePeriod = before?.Period,
                    ActorIdentitySource = version is null ? null : "PlatformBearer"
                }));
            await context.SaveChangesAsync(token);
            var effective = await AiBudgetAccounting.PolicyAsync(context, address, token);
            if (address.Period == current && CanIncrease(before, effective))
            {
                await WakeAsync(context, address.RestaurantId, now, token);
            }
            return version is null ? await DescribeAsync(context, address, token)
                    : await DescribeVersionedAsync(context, address, token);
        }, ct);
    }

    public async Task<IReadOnlyList<AiBudgetOperationView>> OperationsAsync(Guid? restaurantId, DateOnly? period,
        string filter, int skip, int take, CancellationToken ct)
    {
        ValidatePage(period, skip, take);
        var now = clock.UtcNow;
        var query = Operations(db, restaurantId, period);
        query = filter.ToLowerInvariant() switch
        {
            "blocked" => query.Where(row => row.Reservation != null && row.Reservation.DecisionCode != null),
            "uncertain" => query.Where(row =>
                (row.Reservation != null && (row.Reservation.State == AiBudgetReservationState.Uncertain ||
                    (row.Reservation.State == AiBudgetReservationState.Held && (row.Operation.CompletedAt != null || !db.TranslationJobs.Any(job =>
                        job.Id == row.Operation.TranslationJobId && job.Status == TranslationJobStatus.Running &&
                        job.ClaimedAt <= row.Operation.DispatchedAt && job.LeaseExpiresAt > now))))) ||
                (row.Reservation == null && row.Operation.DispatchedAt != null &&
                    row.Operation.Outcome != AiOperationOutcome.NotDispatched &&
                    (row.Operation.EstimatedCost == null || row.Operation.Currency != accounting.Options.Currency))),
            "all" => query,
            _ => throw Invalid(nameof(filter), "Use all, blocked, or uncertain.")
        };
        var results = await query.OrderByDescending(row => row.Operation.RequestedAt).ThenBy(row => row.Operation.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return results.Select(row => Map(row.Operation, row.Reservation)).ToArray();
    }

    public async Task<IReadOnlyList<AiBudgetEventView>> EventsAsync(Guid? restaurantId, DateOnly? period, int skip, int take,
        CancellationToken ct)
    {
        ValidatePage(period, skip, take);
        return await db.AiBudgetEvents.AsNoTracking()
            .Where(row => (restaurantId == null || row.RestaurantId == restaurantId) && (period == null || row.Period == period))
            .OrderByDescending(row => row.OccurredAt).ThenBy(row => row.Id).Skip(skip).Take(take)
            .Select(row => new AiBudgetEventView(row.Id, row.Kind, row.Scope, row.RestaurantId, row.OperationId,
                row.ActorId, row.Period, row.OccurredAt, row.Threshold, row.Reason, row.Details)).ToListAsync(ct);
    }

    public Task<AiBudgetOperationView> ReconcileAsync(Guid operationId, AiBudgetReconciliation action, Guid actor,
        string reason, CancellationToken ct) => ReconcileCoreAsync(operationId, action, actor, reason, null, ct);

    public Task<AiBudgetOperationView> ReconcileAsync(Guid operationId, AiBudgetReconciliation action, Guid actor,
        string reason, string expectedVersion, string? evidence, CancellationToken ct)
    {
        if (expectedVersion.Length != 64 || !expectedVersion.All(Uri.IsHexDigit))
            throw Invalid(nameof(expectedVersion), "Refresh the operation to obtain a valid reconciliation version.");
        ValidateReason(reason);
        if (!string.IsNullOrWhiteSpace(evidence))
            reason = $"{reason.Trim()} | Evidence: {evidence.Trim()}";
        return ReconcileCoreAsync(operationId, action, actor, reason, expectedVersion, ct);
    }

    public Task<AiBudgetOperationView> SettleFromPlatformAsync(Guid id, AiBudgetReconciliation action, Guid actor,
        string reason, string version, string? evidence, CancellationToken ct)
    {
        ValidateVersion(version);
        ValidateReason(reason);
        if (!string.IsNullOrWhiteSpace(evidence))
            reason = $"{reason.Trim()} | Evidence: {evidence.Trim()}";
        return ReconcileCoreAsync(id, action, actor, reason, version, ct, fromPlatform: true);
    }

    private static void ValidateVersion(string? version)
    {
        if (version is not { Length: 64 } || !version.All(Uri.IsHexDigit))
            throw Invalid(nameof(version), "Reload the resource to obtain a valid concurrency version.");
    }

    private Task<AiBudgetOperationView> ReconcileCoreAsync(Guid operationId, AiBudgetReconciliation action, Guid actor,
        string reason, string? expectedVersion, CancellationToken ct, bool fromPlatform = false)
    {
        ValidateReason(reason);
        if (!Enum.IsDefined(action))
        {
            throw Invalid(nameof(action), "Select an explicit reconciliation action.");
        }
        var key = $"reconciled:{operationId:N}";
        return InTransactionAsync(async (context, token) =>
        {
            var operation = await context.AiUsageOperations.FindAsync([operationId], token)
                ?? throw new NotFoundException("AI usage operation", operationId);
            var now = clock.UtcNow;
            var reservation = await context.AiBudgetReservations.FindAsync([operationId], token);
            var audit = await context.AiBudgetEvents.SingleOrDefaultAsync(row => row.EventKey == key, token);
            if (!fromPlatform && audit is not null && (audit.Details == action.ToString() ||
                audit.Details == PlatformReconciliationDetail(action)))
            {
                return Map(operation, reservation);
            }
            if (expectedVersion is not null && !string.Equals(expectedVersion,
                AiBudgetReconciliationVersion.Create(operation, reservation), StringComparison.Ordinal))
                throw new ConflictException("Financial data changed. Refresh the operation before reconciling.");
            if (operation.DispatchedAt is not { } authorizedAt || operation.Outcome == AiOperationOutcome.NotDispatched ||
                reservation is { State: not (AiBudgetReservationState.Uncertain or AiBudgetReservationState.Held) } ||
                audit is not null || await context.TranslationJobs.AnyAsync(job => job.Id == operation.TranslationJobId &&
                    job.Status == TranslationJobStatus.Running && job.ClaimedAt <= authorizedAt && job.LeaseExpiresAt > now, token))
            {
                throw new ConflictException("Only dispatched, unresolved operations without an active attempt can be reconciled.");
            }

            var policyCurrency = accounting.Options.Currency ?? throw new ConflictException("Configure the platform accounting currency.");
            if (reservation is null)
            {
                reservation = new AiBudgetReservation
                {
                    Operation = operation, OperationId = operation.Id, AuthorizedAt = authorizedAt,
                    Period = AiBudgetMath.Month(authorizedAt), AccountingCurrency = policyCurrency,
                    State = AiBudgetReservationState.Uncertain
                };
                context.AiBudgetReservations.Add(reservation);
            }
            if (action == AiBudgetReconciliation.ConfirmNotCharged)
            {
                if (operation.EstimatedCost > 0 || operation.TotalTokens > 0 || operation.InputTokens > 0 || operation.OutputTokens > 0)
                {
                    throw new ConflictException("Recorded chargeable usage cannot be released as uncharged.");
                }
                reservation.State = AiBudgetReservationState.Released;
            }
            else
            {
                await accounting.SettleAsync(context, operation, reservation, now, token, reconcile: true);
                if (reservation.State != AiBudgetReservationState.Settled)
                {
                    throw new ConflictException("Settlement requires recorded provider usage, pricing and a valid conversion rate.");
                }
            }
            var scope = new AiBudgetAddress(AiBudgetScope.Restaurant, operation.RestaurantId, reservation.Period);
            await AiBudgetAccounting.RecordAsync(context, key, AiBudgetEventKind.Reconciled, scope, now, token,
                operationId, actor, reason: reason.Trim(), details: fromPlatform ? PlatformReconciliationDetail(action) : action.ToString());
            await context.SaveChangesAsync(token);
            await accounting.CheckThresholdsAsync(context, operation, reservation, now, token);
            await context.SaveChangesAsync(token);
            // A reconciled exposure may have blocked other restaurants through the shared platform limit.
            await WakeAsync(context, null, now, token);
            return Map(operation, reservation);
        }, ct);
    }

    private Task<T> InTransactionAsync<T>(Func<ApplicationDbContext, CancellationToken, Task<T>> run, CancellationToken ct) =>
        AiTranslationUsageLedger.WithDatabaseRetryAsync(scopes, async (context, token) =>
        {
            if (!context.Database.IsSqlServer())
            {
                throw new ConflictException("Budget changes require the SQL Server accounting store.");
            }
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            await AiBudgetAccounting.LockAsync(context, token);
            var value = await run(context, token);
            await transaction.CommitAsync(token);
            return value;
        }, ct);

    private static string PlatformReconciliationDetail(AiBudgetReconciliation action) =>
        $"{action}|PlatformBearer";

    private async Task<AiBudgetView> DescribeVersionedAsync(ApplicationDbContext context, AiBudgetAddress address, CancellationToken ct)
    {
        var version = await PolicyVersionAsync(context, address, ct);
        return (await DescribeAsync(context, address, ct)) with { Version = version };
    }

    private async Task<string> PolicyVersionAsync(ApplicationDbContext context, AiBudgetAddress address, CancellationToken ct)
    {
        // Policy updates leave an immutable audit event, even when limits return to a previous value.
        var changes = await context.AiBudgetEvents.LongCountAsync(row => row.Kind == AiBudgetEventKind.PolicyChanged &&
            row.Period <= address.Period && (row.RestaurantId == address.RestaurantId || row.RestaurantId == null), ct);
        var snapshot = FormattableString.Invariant(
            $"{address.RestaurantId:N}:{address.Period:yyyy-MM-dd}:{accounting.Options.Currency}:{accounting.Options.Mode}:{changes}");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(snapshot)));
    }

    private async Task<AiBudgetView> DescribeAsync(ApplicationDbContext context, AiBudgetAddress address, CancellationToken ct)
    {
        var policy = await AiBudgetAccounting.PolicyAsync(context, address, ct);
        var balance = address.Scope == AiBudgetScope.RestaurantDefault
            ? null : await accounting.BalanceAsync(context, address.Period, address.RestaurantId, ct);
        return new(address, accounting.Options.Mode.ToString(), accounting.Options.Currency,
            policy is null ? null : ToLimits(policy), policy?.Period, policy?.Scope, balance, accounting.Options.WarningThresholds,
            policy?.Currency);
    }

    private static IQueryable<OperationRecord> Operations(ApplicationDbContext context, Guid? restaurantId, DateOnly? period)
    {
        var start = period is null ? (DateTime?)null : AiBudgetMath.Start(period.Value);
        var end = period is null ? (DateTime?)null : AiBudgetMath.Start(period.Value.AddMonths(1));
        return from operation in context.AiUsageOperations.AsNoTracking()
            join reservation in context.AiBudgetReservations.AsNoTracking() on operation.Id equals reservation.OperationId into matched
            from reservation in matched.DefaultIfEmpty()
            where (restaurantId == null || operation.RestaurantId == restaurantId) &&
                (period == null || (reservation != null ? reservation.Period == period :
                    (operation.DispatchedAt ?? operation.RequestedAt) >= start && (operation.DispatchedAt ?? operation.RequestedAt) < end))
            select new OperationRecord { Operation = operation, Reservation = reservation };
    }

    private static AiBudgetOperationView Map(AiUsageOperation operation, AiBudgetReservation? reservation) =>
        new(operation.Id, operation.RestaurantId, operation.TranslationJobId,
            reservation?.Period ?? AiBudgetMath.Month(operation.DispatchedAt ?? operation.RequestedAt),
            operation.Category, reservation?.State, reservation?.DecisionCode, operation.Outcome, operation.DispatchedAt,
            reservation?.AccountingCurrency, reservation?.ReservedAmount, reservation?.ConsumedAmount, reservation?.OverrunAmount,
            reservation?.ReservedTokens, reservation?.ConsumedTokens, reservation?.OverrunTokens, operation.EstimatedCost,
            operation.Currency, operation.PricingVersion, reservation?.SettledFxVersion ?? reservation?.ReservedFxVersion,
            reservation?.SettledFxRate ?? reservation?.ReservedFxRate,
            reservation?.SettledSourceCost, reservation?.SettledSourceCurrency, reservation?.SettledPricingVersion);

    private static async Task ValidateAddressAsync(ApplicationDbContext context, AiBudgetAddress address, CancellationToken ct)
    {
        if (!Enum.IsDefined(address.Scope) || (address.Scope == AiBudgetScope.Restaurant) != address.RestaurantId.HasValue)
        {
            throw Invalid(nameof(address.Scope), "A restaurant ID is required only for restaurant-specific budgets.");
        }
        ValidatePage(address.Period, 0, 1);
        if (address.RestaurantId is { } id && !await context.Restaurants.AnyAsync(row => row.Id == id, ct))
        {
            throw new NotFoundException("Restaurant", id);
        }
    }

    private static void ValidatePage(DateOnly? period, int skip, int take)
    {
        if (period is { } month && (month == default || month.Day != 1 || month >= new DateOnly(9999, 12, 1)))
        {
            throw Invalid(nameof(period), "Use the first date of a UTC calendar month.");
        }
        if (skip < 0 || take is < 1 or > 100)
        {
            throw Invalid(nameof(take), "Use a nonnegative offset and request at most 100 records.");
        }
    }

    private static void ValidateLimits(AiBudgetScope scope, AiBudgetLimits limits)
    {
        var spending = limits.SpendingLimit;
        if (!Enum.IsDefined(limits.Mode) || (limits.Mode == AiBudgetPolicyMode.Limited) != spending.HasValue ||
            spending is < 0 or > AiBudgetMath.MaxAmount || (spending is { } value && decimal.Round(value, 12) != value) ||
            (limits.Mode == AiBudgetPolicyMode.Inherit && (scope != AiBudgetScope.Restaurant ||
                limits.TokenLimit.HasValue || limits.OperationLimit.HasValue)) || limits.TokenLimit < 0 || limits.OperationLimit < 0)
        {
            throw Invalid(nameof(limits), "Supply a nonnegative, precise budget and quotas for the chosen policy mode.");
        }
    }

    private static void ValidateReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || reason.Any(char.IsControl))
        {
            throw Invalid(nameof(reason), "An audit reason of 1–500 characters is required.");
        }
    }

    private static ValidationException Invalid(string field, string message) =>
        new(new[] { new ValidationFailure(field, message) });

    private static bool CanIncrease(AiBudgetPolicy? before, AiBudgetPolicy? after) => after is not null &&
        after.Mode != AiBudgetPolicyMode.Suspended && (before is null || before.Mode == AiBudgetPolicyMode.Suspended ||
        Increased(before.SpendingLimit, after.SpendingLimit) || Increased(before.TokenLimit, after.TokenLimit) ||
        Increased(before.OperationLimit, after.OperationLimit));

    private static bool Increased(decimal? previous, decimal? current) => previous.HasValue &&
        (!current.HasValue || current > previous);

    private static AiBudgetLimits ToLimits(AiBudgetPolicy row) => new(row.Mode, row.SpendingLimit, row.TokenLimit, row.OperationLimit);

    private static Task<int> WakeAsync(ApplicationDbContext context, Guid? restaurantId, DateTime now, CancellationToken ct) =>
        context.TranslationJobs.Where(job => job.Status == TranslationJobStatus.Queued && job.BudgetDeferred && job.NextAttemptAt > now &&
            (restaurantId == null || job.RestaurantId == restaurantId))
            .ExecuteUpdateAsync(update => update.SetProperty(job => job.NextAttemptAt, now), ct);

    private sealed class OperationRecord
    {
        public AiUsageOperation Operation { get; init; } = null!;
        public AiBudgetReservation? Reservation { get; init; }
    }
}
