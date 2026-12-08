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

    [Fact]
    public async Task PlatformIdentityWithoutReadPermissionCannotFallBackToLegacyRoles()
    {
        var id = Guid.NewGuid();
        var actor = new Actor(id, CanManagePlatformAiBudgets: true, PlatformUserId: id);
        var budget = new AiBudgetRequestHandler(new Recorder(), actor);
        var reporting = new AiOperationsReportHandler(null!, actor);
        await Assert.ThrowsAsync<ForbiddenException>(() => budget.Handle(new GetAiBudget(Platform), Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => reporting.Handle(new GetAiDashboard(
            new(Platform.Period, Platform.Period.AddDays(1), null, null, null, null, null, null)), Ct));
    }

    [Fact]
    public async Task PlatformMutationsRequirePlatformIdentityAndIndependentGrants()
    {
        var id = Guid.NewGuid();
        var update = new SetPlatformRestaurantBudget(id, Platform.Period, Limit, "Budget update", new string('A', 64));
        var settle = new SettlePlatformAiOperation(id, AiBudgetReconciliation.ConfirmNotCharged, "Settlement", new string('B', 64), null);
        var legacy = new PlatformAiMutationHandler(new Recorder(), new Actor(id, CanManagePlatformAiBudgets: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => legacy.Handle(update, Ct));

        var reader = new PlatformAiMutationHandler(new Recorder(),
            new Actor(id, PlatformUserId: id, CanReadAiOperationsFromPlatform: true));
        await Assert.ThrowsAsync<ForbiddenException>(() => reader.Handle(update, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => reader.Handle(settle, Ct));

        var writer = new PlatformAiMutationHandler(new Recorder(),
            new Actor(id, PlatformUserId: id, CanReadAiOperationsFromPlatform: true, CanWriteAiBudgetsFromPlatform: true));
        await Assert.ThrowsAsync<ForbiddenException>(() => writer.Handle(settle, Ct));
        var reconciler = new PlatformAiMutationHandler(new Recorder(),
            new Actor(id, PlatformUserId: id, CanReadAiOperationsFromPlatform: true, CanSettleAiOperationsFromPlatform: true));
        await Assert.ThrowsAsync<ForbiddenException>(() => reconciler.Handle(update, Ct));
    }

    private sealed record Actor(Guid? UserId, bool CanManagePlatformAiBudgets = false, bool CanReconcilePlatformAiBudgets = false,
        Guid? PlatformUserId = null, bool CanReadAiOperationsFromPlatform = false,
        bool CanWriteAiBudgetsFromPlatform = false, bool CanSettleAiOperationsFromPlatform = false)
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
