using MediatR;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Translations.Budgets;

public sealed record AiBudgetAddress(AiBudgetScope Scope, Guid? RestaurantId, DateOnly Period);
public sealed record AiBudgetLimits(AiBudgetPolicyMode Mode, decimal? SpendingLimit, long? TokenLimit, long? OperationLimit)
{
    public string? SpendingLimitExact => SpendingLimit?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string? TokenLimitExact => TokenLimit?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string? OperationLimitExact => OperationLimit?.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
public sealed record AiBudgetBalance(decimal Consumed, decimal Reserved, decimal Carried,
    long Tokens, long Operations, long UnknownExposure, long Uncertain);
public sealed record AiBudgetView(AiBudgetAddress Address, string EnforcementMode, string? Currency,
    AiBudgetLimits? Policy, DateOnly? PolicyPeriod, AiBudgetScope? PolicyScope, AiBudgetBalance? Balance,
    int[]? WarningThresholds = null, string? PolicyCurrency = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Version = null);
public sealed record AiBudgetOperationView(Guid OperationId, Guid RestaurantId, Guid JobId, DateOnly Period,
    AiOperationCategory Category, AiBudgetReservationState? State, string? DecisionCode, AiOperationOutcome Outcome,
    DateTime? DispatchedAt, string? AccountingCurrency, decimal? Reserved, decimal? Consumed, decimal? Overrun,
    long? ReservedTokens, long? ConsumedTokens, long? OverrunTokens, decimal? ProviderEstimatedCost, string? ProviderCurrency,
    string? PricingVersion, string? ConversionVersion, decimal? ConversionRate,
    decimal? SettledSourceCost, string? SettledSourceCurrency, string? SettledPricingVersion);
public sealed record AiBudgetEventView(Guid Id, AiBudgetEventKind Kind, AiBudgetScope Scope, Guid? RestaurantId,
    Guid? OperationId, Guid? ActorId, DateOnly Period, DateTime OccurredAt, int? Threshold, string? Reason, string? Details);
public enum AiBudgetReconciliation { UseRecordedUsage = 1, ConfirmNotCharged }

public interface IAiBudgetManagement
{
    Task<AiBudgetView> ReadVersionedAsync(AiBudgetAddress address, CancellationToken ct) => throw new NotSupportedException();
    Task<AiBudgetView> SetVersionedAsync(AiBudgetAddress address, AiBudgetLimits limits, Guid actor, string reason,
        string version, CancellationToken ct) => throw new NotSupportedException();
    Task<AiBudgetOperationView> SettleFromPlatformAsync(Guid id, AiBudgetReconciliation action, Guid actor, string reason,
        string version, string? evidence, CancellationToken ct) => throw new NotSupportedException();
    Task<AiBudgetView> ReadAsync(AiBudgetAddress address, CancellationToken cancellationToken);
    Task<AiBudgetView> SetAsync(AiBudgetAddress address, AiBudgetLimits limits, Guid actor, string reason, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiBudgetOperationView>> OperationsAsync(Guid? restaurantId, DateOnly? period, string filter, int skip, int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiBudgetEventView>> EventsAsync(Guid? restaurantId, DateOnly? period, int skip, int take, CancellationToken cancellationToken);
    Task<AiBudgetOperationView> ReconcileAsync(Guid operationId, AiBudgetReconciliation action, Guid actor, string reason, CancellationToken cancellationToken);
    Task<AiBudgetOperationView> ReconcileAsync(Guid operationId, AiBudgetReconciliation action, Guid actor, string reason,
        string expectedVersion, string? evidence, CancellationToken cancellationToken);
}

public sealed record GetAiBudget(AiBudgetAddress Address) : IRequest<AiBudgetView>;
public sealed record SetAiBudget(AiBudgetAddress Address, AiBudgetLimits Limits, string Reason) : IRequest<AiBudgetView>;
public sealed record GetAiBudgetOperations(Guid? RestaurantId, DateOnly? Period, string Filter, int Skip, int Take)
    : IRequest<IReadOnlyList<AiBudgetOperationView>>;
public sealed record GetAiBudgetEvents(Guid? RestaurantId, DateOnly? Period, int Skip, int Take)
    : IRequest<IReadOnlyList<AiBudgetEventView>>;
public sealed record ReconcileAiBudget(Guid OperationId, AiBudgetReconciliation Action, string Reason,
    string? ExpectedVersion = null, string? Evidence = null)
    : IRequest<AiBudgetOperationView>;

public sealed class AiBudgetRequestHandler(IAiBudgetManagement management, ICurrentUserService user)
    : IRequestHandler<GetAiBudget, AiBudgetView>, IRequestHandler<SetAiBudget, AiBudgetView>,
        IRequestHandler<GetAiBudgetOperations, IReadOnlyList<AiBudgetOperationView>>,
        IRequestHandler<GetAiBudgetEvents, IReadOnlyList<AiBudgetEventView>>,
        IRequestHandler<ReconcileAiBudget, AiBudgetOperationView>
{
    public Task<AiBudgetView> Handle(GetAiBudget request, CancellationToken ct)
    {
        AiReadAuthorization.Ensure(user);
        return user.PlatformUserId is not null && request.Address.Scope == AiBudgetScope.Restaurant
            ? management.ReadVersionedAsync(request.Address, ct)
            : management.ReadAsync(request.Address, ct);
    }

    public Task<AiBudgetView> Handle(SetAiBudget request, CancellationToken ct) =>
        management.SetAsync(request.Address, request.Limits, Authorize(user.CanManagePlatformAiBudgets), request.Reason, ct);

    public Task<IReadOnlyList<AiBudgetOperationView>> Handle(GetAiBudgetOperations request, CancellationToken ct)
    {
        Authorize(user.CanReadPlatformAiBudgets);
        return management.OperationsAsync(request.RestaurantId, request.Period, request.Filter, request.Skip, request.Take, ct);
    }

    public Task<IReadOnlyList<AiBudgetEventView>> Handle(GetAiBudgetEvents request, CancellationToken ct)
    {
        Authorize(user.CanReadPlatformAiBudgets);
        return management.EventsAsync(request.RestaurantId, request.Period, request.Skip, request.Take, ct);
    }

    public Task<AiBudgetOperationView> Handle(ReconcileAiBudget request, CancellationToken ct)
    {
        var actor = Authorize(user.CanReconcilePlatformAiBudgets);
        return request.ExpectedVersion is not null || request.Evidence is not null
            ? management.ReconcileAsync(request.OperationId, request.Action, actor, request.Reason,
                request.ExpectedVersion ?? string.Empty, request.Evidence, ct)
            : management.ReconcileAsync(request.OperationId, request.Action, actor, request.Reason, ct);
    }

    private Guid Authorize(bool permitted)
    {
        var actor = user.UserId ?? throw new UnauthorizedAccessException("Authentication is required.");
        if (!permitted)
        {
            throw new ForbiddenException("Platform AI budget permission is required.");
        }
        return actor;
    }
}

internal static class AiReadAuthorization
{
    internal static void Ensure(ICurrentUserService user)
    {
        if (user.PlatformUserId is not null)
        {
            if (user.CanReadAiOperationsFromPlatform)
                return;
        }
        else
        {
            if (user.UserId is null)
                throw new UnauthorizedAccessException("Authentication is required.");
            if (user.CanReadPlatformAiBudgets)
                return;
        }

        throw new ForbiddenException("AI accounting read permission is required.");
    }
}
