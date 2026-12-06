namespace RestaurantOrdering.Application.Common.Interfaces;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    Guid? PlatformUserId => null;
    bool CanWriteAiBudgetsFromPlatform => false;
    bool CanSettleAiOperationsFromPlatform => false;
    bool CanReadAiOperationsFromPlatform => false;
    bool CanReadPlatformAiUsage => false;
    bool CanManagePlatformAiBudgets => false;
    bool CanReconcilePlatformAiBudgets => false;
    bool CanReadPlatformAiBudgets => CanReadPlatformAiUsage || CanManagePlatformAiBudgets || CanReconcilePlatformAiBudgets;
}

