using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using Xunit;

namespace RestaurantOrdering.UnitTests;

public sealed class AiBudgetAuthorizationTests
{
    private static readonly AiBudgetAddress Platform = new(AiBudgetScope.Platform, null, new DateOnly(2026, 1, 1));
    private static readonly AiBudgetLimits Limit = new(AiBudgetPolicyMode.Limited, 100m, 10000, 20);
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task AnonymousRequestsNeverReachTheManagementStore()
    {
        var handler = new AiBudgetRequestHandler(new Recorder(), new Actor(null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.Handle(new GetAiBudget(Platform), Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.Handle(new SetAiBudget(Platform, Limit, "Budget setup"), Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.Handle(
            new ReconcileAiBudget(Guid.NewGuid(), AiBudgetReconciliation.ConfirmNotCharged, "Evidence"), Ct));
    }

    [Fact]
    public async Task OrdinaryTenantIdentityCannotReadOrModifyPlatformAccounting()
    {
        var handler = new AiBudgetRequestHandler(new Recorder(), new Actor(Guid.NewGuid()));
        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new GetAiBudget(Platform), Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new GetAiBudgetOperations(Guid.NewGuid(), null, "all", 0, 50), Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new GetAiBudgetEvents(null, null, 0, 50), Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new SetAiBudget(Platform, Limit, "Budget setup"), Ct));
    }

    [Fact]
    public async Task PoliciesAndReconciliationUseSeparatePermissionsAndServerIdentity()
    {
        var administrator = Guid.NewGuid();
        var reconciler = Guid.NewGuid();
        var recorder = new Recorder();
        var policyHandler = new AiBudgetRequestHandler(recorder, new Actor(administrator, CanManagePlatformAiBudgets: true));
        var reconcileHandler = new AiBudgetRequestHandler(recorder, new Actor(reconciler, CanReconcilePlatformAiBudgets: true));
        var reconcile = new ReconcileAiBudget(Guid.NewGuid(), AiBudgetReconciliation.ConfirmNotCharged, "Verified evidence.");
        await policyHandler.Handle(new SetAiBudget(Platform, Limit, "Budget setup"), Ct);
        Assert.Equal(administrator, recorder.PolicyActor);
        await Assert.ThrowsAsync<ForbiddenException>(() => policyHandler.Handle(reconcile, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => reconcileHandler.Handle(new SetAiBudget(Platform, Limit, "Budget setup"), Ct));
        await reconcileHandler.Handle(reconcile, Ct);
        Assert.Equal(reconciler, recorder.ReconciliationActor);
    }

    private sealed record Actor(Guid? UserId, bool CanManagePlatformAiBudgets = false, bool CanReconcilePlatformAiBudgets = false)
        : ICurrentUserService;

    private sealed class Recorder : IAiBudgetManagement
    {
        public Task<AiBudgetOperationView> ReconcileAsync(Guid operationId, AiBudgetReconciliation action, Guid actor,
            string reason, string expectedVersion, string? evidence, CancellationToken ct) =>
            ReconcileAsync(operationId, action, actor, reason, ct);

        public Guid? PolicyActor { get; private set; }
        public Guid? ReconciliationActor { get; private set; }

        public Task<AiBudgetView> ReadAsync(AiBudgetAddress address, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<AiBudgetOperationView>> OperationsAsync(Guid? restaurantId, DateOnly? period, string filter,
            int skip, int take, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<AiBudgetEventView>> EventsAsync(Guid? restaurantId, DateOnly? period, int skip,
            int take, CancellationToken ct) => throw new NotSupportedException();

        public Task<AiBudgetView> SetAsync(AiBudgetAddress address, AiBudgetLimits limits, Guid actor, string reason, CancellationToken ct)
        {
            PolicyActor = actor;
            return Task.FromResult(new AiBudgetView(address, "Enforced", "USD", limits, address.Period, address.Scope, null));
        }

        public Task<AiBudgetOperationView> ReconcileAsync(Guid operationId, AiBudgetReconciliation action, Guid actor,
            string reason, CancellationToken ct)
        {
            ReconciliationActor = actor;
            return Task.FromResult<AiBudgetOperationView>(null!);
        }
    }
}
