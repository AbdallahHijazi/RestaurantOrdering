using MediatR;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Translations.Budgets;

public sealed record SetPlatformRestaurantBudget(Guid RestaurantId, DateOnly Period, AiBudgetLimits Limits,
    string Reason, string ExpectedVersion) : IRequest<AiBudgetView>;

public sealed record SettlePlatformAiOperation(Guid OperationId, AiBudgetReconciliation Action, string Reason,
    string ExpectedVersion, string? Evidence) : IRequest<AiBudgetOperationView>;

public sealed class PlatformAiMutationHandler(IAiBudgetManagement management, ICurrentUserService user)
    : IRequestHandler<SetPlatformRestaurantBudget, AiBudgetView>,
      IRequestHandler<SettlePlatformAiOperation, AiBudgetOperationView>
{
    public Task<AiBudgetView> Handle(SetPlatformRestaurantBudget request, CancellationToken ct) =>
        management.SetVersionedAsync(new(AiBudgetScope.Restaurant, request.RestaurantId, request.Period),
            request.Limits, Authorize(user.CanWriteAiBudgetsFromPlatform), request.Reason, request.ExpectedVersion, ct);

    public Task<AiBudgetOperationView> Handle(SettlePlatformAiOperation request, CancellationToken ct) =>
        management.SettleFromPlatformAsync(request.OperationId, request.Action,
            Authorize(user.CanSettleAiOperationsFromPlatform), request.Reason, request.ExpectedVersion, request.Evidence, ct);

    private Guid Authorize(bool permitted)
    {
        var actor = user.PlatformUserId ?? throw new UnauthorizedAccessException("Platform authentication is required.");
        if (!user.CanReadAiOperationsFromPlatform || !permitted)
            throw new ForbiddenException("The required platform AI permission is missing.");
        return actor;
    }
}
