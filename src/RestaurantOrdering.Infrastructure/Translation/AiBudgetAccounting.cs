using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.Translation;

internal sealed class AiBudgetAccounting(IOptions<AiBudgetOptions> settings, IOptions<AiTranslationPricingOptions> pricing,
    IDateTimeService clock)
{
    internal AiBudgetOptions Options
    {
        get
        {
            try
            {
                return settings.Value;
            }
            catch (Exception exception) when (exception is OptionsValidationException or InvalidOperationException or ArgumentException)
            {
                // Invalid AI budget configuration blocks dispatch without stopping the restaurant application.
                return new() { Mode = AiBudgetEnforcementMode.Enforced };
            }
        }
    }

    internal static Task LockAsync(ApplicationDbContext db, CancellationToken ct) => db.Database.IsSqlServer()
        ? db.Database.ExecuteSqlRawAsync("""
            DECLARE @lockResult int;
            EXEC @lockResult = sys.sp_getapplock @Resource = N'RestaurantOrdering.AiBudget',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            IF @lockResult < 0 THROW 51001, 'AI budget lock could not be acquired.', 1;
            """, ct) : Task.CompletedTask;

    internal async Task<bool> ReserveAsync(ApplicationDbContext db, AiUsageOperation operation,
        AiBudgetDispatchRequest? request, DateTime now, CancellationToken ct)
    {
        if (Options.Mode == AiBudgetEnforcementMode.Disabled)
        {
            return true;
        }

        await RecoverRecordedSettlementsAsync(db, now, ct);
        var period = AiBudgetMath.Month(now);
        var currency = Options.Currency ?? string.Empty;
        var reservation = new AiBudgetReservation
        {
            OperationId = operation.Id, Operation = operation, Period = period, AuthorizedAt = now,
            AccountingCurrency = currency, State = AiBudgetReservationState.Held
        };
        var platform = new AiBudgetAddress(AiBudgetScope.Platform, null, period);
        var tenant = new AiBudgetAddress(AiBudgetScope.Restaurant, operation.RestaurantId, period);
        var platformPolicy = await PolicyAsync(db, platform, ct);
        var tenantPolicy = await PolicyAsync(db, tenant, ct);
        var platformBalance = await BalanceAsync(db, period, null, ct);
        var tenantBalance = await BalanceAsync(db, period, operation.RestaurantId, ct);

        var bound = Options.ModelBounds.SingleOrDefault(row => row.Model == operation.RequestedModel);
        var price = request is null ? null : pricing.Value.Find(operation.Provider, operation.RequestedModel, request.ServiceTier, now);
        if (price is not null && bound is not null && request!.MaximumOutputTokens is > 0 and <= 4096 &&
            request.PayloadBytes > 0 && request.PayloadBytes <= bound.MaximumBillableInputTokens &&
            (bound.CacheWriteBilling == AiBudgetCacheWriteBilling.IncludedInInput ||
                price.CacheWrite30MinutePerMillion.HasValue && price.CacheWrite12HourPerMillion.HasValue) &&
            Options.Exchange(price.Currency, currency, now) is { } fx)
        {
            AiBudgetMath.SetHold(reservation, price, bound.MaximumBillableInputTokens, request.MaximumOutputTokens, fx);
        }

        var failure = !db.Database.IsSqlServer() ? "STORE" :
            reservation.ReservedAmount is null || reservation.ReservedTokens is null ? "UNPRICEABLE" : null;
        var platformFailure = Evaluate(platformPolicy, platformBalance, reservation, currency);
        var tenantFailure = Evaluate(tenantPolicy, tenantBalance, reservation, currency);
        reservation.DecisionCode = failure ?? (platformFailure is null ? null : "PLATFORM_" + platformFailure) ??
            (tenantFailure is null ? null : "RESTAURANT_" + tenantFailure);
        var blocked = reservation.DecisionCode is not null && Options.Mode == AiBudgetEnforcementMode.Enforced;
        if (blocked)
        {
            reservation.State = AiBudgetReservationState.Blocked;
        }
        db.AiBudgetReservations.Add(reservation);

        if (reservation.DecisionCode is not null)
        {
            var scope = failure is null && platformFailure is null ? tenant : platform;
            await RecordAsync(db, $"blocked:{operation.Id:N}", AiBudgetEventKind.Blocked, scope, now, ct, operation.Id,
                reason: reservation.DecisionCode, details: Options.Mode.ToString());
            if (failure is null && (platformFailure ?? tenantFailure) is "SPENDING" or "TOKENS" or "OPERATIONS")
            {
                await RecordAsync(db, Key("exhausted", scope), AiBudgetEventKind.Exhausted, scope, now, ct,
                    operation.Id, reason: reservation.DecisionCode);
            }
        }
        var held = blocked ? 0m : reservation.ReservedAmount.GetValueOrDefault();
        await ThresholdsAsync(db, platform, platformPolicy, Total(platformBalance) + held, now, ct, operation.Id);
        await ThresholdsAsync(db, tenant, tenantPolicy, Total(tenantBalance) + held, now, ct, operation.Id);
        return !blocked;
    }

    internal static string? Evaluate(AiBudgetPolicy? policy, AiBudgetBalance balance, AiBudgetReservation reservation, string currency)
    {
        if (policy is null || policy.Currency != currency)
        {
            return "MISSING_POLICY";
        }
        if (policy.Mode == AiBudgetPolicyMode.Suspended)
        {
            return "SUSPENDED";
        }
        if (balance.UnknownExposure > 0)
        {
            return "UNCERTAIN_EXPOSURE";
        }
        if (Total(balance) + reservation.ReservedAmount > policy.SpendingLimit)
        {
            return "SPENDING";
        }
        if (balance.Tokens + reservation.ReservedTokens > policy.TokenLimit)
        {
            return "TOKENS";
        }
        return balance.Operations >= policy.OperationLimit ? "OPERATIONS" : null;
    }

    internal static async Task<AiBudgetPolicy?> PolicyAsync(ApplicationDbContext db, AiBudgetAddress address, CancellationToken ct)
    {
        var policy = await db.AiBudgetPolicies.AsNoTracking().Where(row =>
                row.Scope == address.Scope && row.RestaurantId == address.RestaurantId && row.Period <= address.Period)
            .OrderByDescending(row => row.Period).FirstOrDefaultAsync(ct);
        if (address.Scope != AiBudgetScope.Restaurant || policy is not (null or { Mode: AiBudgetPolicyMode.Inherit }))
        {
            return policy;
        }
        return await PolicyAsync(db, new(AiBudgetScope.RestaurantDefault, null, address.Period), ct);
    }

    internal async Task<AiBudgetBalance> BalanceAsync(ApplicationDbContext db, DateOnly period, Guid? restaurantId, CancellationToken ct)
    {
        var currency = Options.Currency ?? string.Empty;
        var measured = await ReservationBalances(db, period, restaurantId, currency, clock.UtcNow, false).SingleOrDefaultAsync(ct);
        var previous = await LegacyBalances(db, period, restaurantId, currency, false).SingleOrDefaultAsync(ct);
        return new((measured?.Consumed ?? 0) + (previous?.Consumed ?? 0), measured?.Reserved ?? 0, measured?.Carried ?? 0,
            (measured?.Tokens ?? 0) + (previous?.Tokens ?? 0), (measured?.Operations ?? 0) + (previous?.Operations ?? 0),
            (measured?.Unknown ?? 0) + (previous?.Unknown ?? 0), (measured?.Uncertain ?? 0) + (previous?.Unknown ?? 0));
    }

    internal static IQueryable<ReservationBalance> ReservationBalances(ApplicationDbContext db, DateOnly period,
        Guid? restaurantId, string currency, DateTime now, bool byRestaurant)
    {
        var expiredBefore = now.AddMinutes(-5);
        var reservations = db.AiBudgetReservations.AsNoTracking().Where(row =>
            (restaurantId == null || row.Operation.RestaurantId == restaurantId) && row.Period <= period &&
            (row.State == AiBudgetReservationState.Held || row.State == AiBudgetReservationState.Uncertain ||
                (row.Period == period && (row.State == AiBudgetReservationState.Settled ||
                    (row.State == AiBudgetReservationState.Released && row.Operation.Outcome != AiOperationOutcome.NotDispatched)))));
        return reservations.GroupBy(row => byRestaurant ? (Guid?)row.Operation.RestaurantId : null).Select(group => new ReservationBalance
        {
            RestaurantId = group.Key,
            Consumed = group.Sum(row => row.State == AiBudgetReservationState.Settled && row.AccountingCurrency == currency
                ? row.ConsumedAmount : 0m) ?? 0m,
            Reserved = group.Sum(row => row.Period == period &&
                (row.State == AiBudgetReservationState.Held || row.State == AiBudgetReservationState.Uncertain) &&
                row.AccountingCurrency == currency ? row.ReservedAmount : 0m) ?? 0m,
            Carried = group.Sum(row => row.Period < period && row.AccountingCurrency == currency ? row.ReservedAmount : 0m) ?? 0m,
            Tokens = group.Sum(row => row.Period == period ? row.ConsumedTokens ?? row.ReservedTokens ?? 0L : 0L),
            Operations = group.LongCount(row => row.Period == period),
            Unknown = group.LongCount(row => (row.State != AiBudgetReservationState.Released &&
                (row.AccountingCurrency != currency || (row.State != AiBudgetReservationState.Settled && row.ReservedAmount == null) ||
                 (row.State == AiBudgetReservationState.Held && row.Operation.CompletedAt != null) ||
                 (row.State == AiBudgetReservationState.Uncertain && row.Operation.UsageStatus == AiUsageStatus.ProviderReported))) ||
                (row.State == AiBudgetReservationState.Released && row.Operation.CompletedAt != null &&
                 (row.Operation.EstimatedCost > 0 || row.Operation.TotalTokens > 0))),
            Uncertain = group.LongCount(row => row.State == AiBudgetReservationState.Uncertain ||
                (row.State == AiBudgetReservationState.Held && row.AuthorizedAt <= expiredBefore))
        });
    }

    internal static IQueryable<LegacyBalance> LegacyBalances(ApplicationDbContext db, DateOnly period,
        Guid? restaurantId, string currency, bool byRestaurant)
    {
        var start = AiBudgetMath.Start(period);
        var end = AiBudgetMath.Start(period.AddMonths(1));
        // Usage before enforcement still consumes this month's budget. Earlier unresolved dispatches remain exposure.
        var legacy = db.AiUsageOperations.AsNoTracking().Where(row =>
            (restaurantId == null || row.RestaurantId == restaurantId) && row.DispatchedAt != null && row.DispatchedAt < end &&
            row.Outcome != AiOperationOutcome.NotDispatched &&
            (row.DispatchedAt >= start || row.EstimatedCost == null) &&
            !db.AiBudgetReservations.Any(reservation => reservation.OperationId == row.Id));
        return legacy.GroupBy(row => byRestaurant ? (Guid?)row.RestaurantId : null).Select(group => new LegacyBalance
        {
            RestaurantId = group.Key,
            Consumed = group.Sum(row => row.DispatchedAt >= start && row.Currency == currency ? row.EstimatedCost : 0m) ?? 0m,
            Tokens = group.Sum(row => row.DispatchedAt >= start ? (long?)row.TotalTokens ?? 0L : 0L),
            Operations = group.LongCount(row => row.DispatchedAt >= start),
            Unknown = group.LongCount(row => row.EstimatedCost == null || row.Currency != currency)
        });
    }

    internal sealed class ReservationBalance
    {
        public Guid? RestaurantId { get; init; }
        public decimal Consumed { get; init; }
        public decimal Reserved { get; init; }
        public decimal Carried { get; init; }
        public long Tokens { get; init; }
        public long Operations { get; init; }
        public long Unknown { get; init; }
        public long Uncertain { get; init; }
    }

    internal sealed class LegacyBalance
    {
        public Guid? RestaurantId { get; init; }
        public decimal Consumed { get; init; }
        public long Tokens { get; init; }
        public long Operations { get; init; }
        public long Unknown { get; init; }
    }

    internal async Task SettleAsync(ApplicationDbContext db, AiUsageOperation operation, AiBudgetReservation reservation,
        DateTime now, CancellationToken ct, bool reconcile = false)
    {
        var lateCharge = reservation.State == AiBudgetReservationState.Released &&
            operation.Outcome != AiOperationOutcome.NotDispatched && (operation.EstimatedCost > 0 || operation.TotalTokens > 0);
        if (!lateCharge && reservation.State is not (AiBudgetReservationState.Held or AiBudgetReservationState.Uncertain))
        {
            return;
        }
        var tenant = new AiBudgetAddress(AiBudgetScope.Restaurant, operation.RestaurantId, reservation.Period);
        if (operation.Outcome == AiOperationOutcome.NotDispatched)
        {
            reservation.State = AiBudgetReservationState.Released;
            return;
        }
        var source = SourceCharge(operation, reservation, reconcile);
        var fx = source?.Currency == reservation.PriceCurrency && reservation.ReservedFxRate is { } rate
            ? (reservation.ReservedFxVersion!, rate)
            : Options.Exchange(source?.Currency, reservation.AccountingCurrency, reservation.AuthorizedAt);
        if (operation.UsageStatus == AiUsageStatus.ProviderReported && operation.TotalTokens is { } observedTokens)
        {
            reservation.ConsumedTokens = observedTokens;
            reservation.OverrunTokens = reservation.ReservedTokens is { } tokenCeiling ? Math.Max(0, observedTokens - tokenCeiling) : null;
        }
        if (source is null || operation.TotalTokens is not { } tokens ||
            fx is null || AiBudgetMath.Convert(source.Cost, fx.Value.Item2) is not { } converted)
        {
            reservation.State = AiBudgetReservationState.Uncertain;
            await RecordAsync(db, $"uncertain:{operation.Id:N}", AiBudgetEventKind.Uncertain, tenant, now, ct, operation.Id,
                reason: operation.Outcome.ToString());
            if (reservation.OverrunTokens > 0)
            {
                await RecordAsync(db, $"overrun:{operation.Id:N}", AiBudgetEventKind.Overrun, tenant, now, ct, operation.Id);
            }
            return;
        }
        reservation.ConsumedAmount = converted;
        reservation.ConsumedTokens = tokens;
        reservation.SettledFxVersion = fx.Value.Item1;
        reservation.SettledFxRate = fx.Value.Item2;
        reservation.SettledSourceCost = source.Cost;
        reservation.SettledSourceCurrency = source.Currency;
        reservation.SettledPricingVersion = source.PriceVersion;
        reservation.State = AiBudgetReservationState.Settled;
        reservation.OverrunAmount = reservation.ReservedAmount is { } ceiling ? Math.Max(0, converted - ceiling) : null;
        if (reservation.OverrunAmount > 0 || reservation.OverrunTokens > 0)
        {
            await RecordAsync(db, $"overrun:{operation.Id:N}", AiBudgetEventKind.Overrun, tenant, now, ct, operation.Id);
        }
    }

    private BillableSource? SourceCharge(AiUsageOperation operation, AiBudgetReservation reservation, bool reconcile)
    {
        if (operation.EstimatedCost is { } cost && operation.Currency is { } currency && operation.PricingVersion is { } version)
        {
            return new(cost, currency, version);
        }
        if (!reconcile || operation.ReportedModel is not { } model || operation.ServiceTier is not { } tier)
        {
            return null;
        }

        // Reconciliation can supply a server-side estimate for immutable reported usage. It never changes the Phase 4A ledger.
        var applicable = pricing.Value.Find(operation.Provider, model, tier, reservation.AuthorizedAt);
        return applicable?.Estimate(operation) is { } estimate ? new(estimate, applicable.Currency, applicable.Version) : null;
    }

    private sealed record BillableSource(decimal Cost, string Currency, string PriceVersion);

    internal async Task PersistSettlementAsync(ApplicationDbContext db, AiBudgetReservation reservation,
        DateTime now, CancellationToken ct)
    {
        await SettleAsync(db, reservation.Operation, reservation, now, ct);
        await db.SaveChangesAsync(ct);
        await CheckThresholdsAsync(db, reservation.Operation, reservation, now, ct);
        await db.SaveChangesAsync(ct);
    }

    internal async Task RecoverRecordedSettlementsAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var recorded = await RecordedSettlements(db).OrderBy(row => row.AuthorizedAt).ThenBy(row => row.OperationId)
            .Take(32).Include(row => row.Operation).ToListAsync(ct);
        foreach (var reservation in recorded)
        {
            await PersistSettlementAsync(db, reservation, now, ct);
        }
    }

    internal static IQueryable<AiBudgetReservation> RecordedSettlements(ApplicationDbContext db) =>
        db.AiBudgetReservations.Where(row => row.Operation.CompletedAt != null &&
            (row.State == AiBudgetReservationState.Held || (row.State == AiBudgetReservationState.Released &&
                row.Operation.Outcome != AiOperationOutcome.NotDispatched &&
                (row.Operation.EstimatedCost > 0 || row.Operation.TotalTokens > 0))));

    internal void Price(AiUsageOperation operation, AiBudgetReservation? reservation)
    {
        if (reservation?.PriceVersion is not null && reservation.PriceModel == (operation.ReportedModel ?? operation.RequestedModel) &&
            (operation.ServiceTier is null || reservation.PriceTier == operation.ServiceTier))
        {
            new AiTranslationPrice
            {
                Version = reservation.PriceVersion, Currency = reservation.PriceCurrency!, InputPerMillion = reservation.InputRate,
                CachedInputPerMillion = reservation.CachedRate, OutputPerMillion = reservation.OutputRate,
                CacheWrite30MinutePerMillion = reservation.Write30MinuteRate, CacheWrite12HourPerMillion = reservation.Write12HourRate
            }.Apply(operation);
        }
        else
        {
            pricing.Value.Price(operation);
        }
    }

    internal async Task CheckThresholdsAsync(ApplicationDbContext db, AiUsageOperation operation,
        AiBudgetReservation reservation, DateTime now, CancellationToken ct)
    {
        if (reservation.State != AiBudgetReservationState.Settled)
        {
            return;
        }
        foreach (var scope in new[]
        {
            new AiBudgetAddress(AiBudgetScope.Platform, null, reservation.Period),
            new AiBudgetAddress(AiBudgetScope.Restaurant, operation.RestaurantId, reservation.Period)
        })
        {
            var used = await BalanceAsync(db, scope.Period, scope.RestaurantId, ct);
            await ThresholdsAsync(db, scope, await PolicyAsync(db, scope, ct), Total(used), now, ct, operation.Id);
        }
    }

    private async Task ThresholdsAsync(ApplicationDbContext db, AiBudgetAddress address, AiBudgetPolicy? policy,
        decimal consumedAndReserved, DateTime now, CancellationToken ct, Guid operationId)
    {
        if (policy?.SpendingLimit is not > 0)
        {
            return;
        }
        foreach (var threshold in Options.WarningThresholds.Order())
        {
            if (consumedAndReserved >= policy.SpendingLimit.Value * threshold / 100)
            {
                await RecordAsync(db, Key($"threshold-{threshold}", address), AiBudgetEventKind.Threshold, address,
                    now, ct, operationId, threshold: threshold);
            }
        }
        if (consumedAndReserved >= policy.SpendingLimit)
        {
            await RecordAsync(db, Key("exhausted", address), AiBudgetEventKind.Exhausted, address, now, ct, operationId);
        }
    }

    internal static async Task RecordAsync(ApplicationDbContext db, string key, AiBudgetEventKind kind, AiBudgetAddress address,
        DateTime now, CancellationToken ct, Guid? operationId = null, Guid? actor = null, int? threshold = null,
        string? reason = null, string? details = null)
    {
        if (db.AiBudgetEvents.Local.Any(row => row.EventKey == key) ||
            await db.AiBudgetEvents.AnyAsync(row => row.EventKey == key, ct))
        {
            return;
        }
        db.AiBudgetEvents.Add(new AiBudgetEvent
        {
            EventKey = key, Kind = kind, Scope = address.Scope, RestaurantId = address.RestaurantId, Period = address.Period,
            OperationId = operationId, ActorId = actor, Threshold = threshold, Reason = reason, Details = details, OccurredAt = now
        });
    }

    internal static decimal Total(AiBudgetBalance balance) => balance.Consumed + balance.Reserved + balance.Carried;
    private static string Key(string prefix, AiBudgetAddress scope) => $"{prefix}:{(byte)scope.Scope}:{scope.RestaurantId:N}:{scope.Period:yyyyMMdd}";
}
