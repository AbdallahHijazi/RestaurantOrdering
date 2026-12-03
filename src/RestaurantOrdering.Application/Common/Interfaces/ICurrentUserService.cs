namespace RestaurantOrdering.Application.Common.Interfaces;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    bool CanReadPlatformAiUsage => false;
    bool CanManagePlatformAiBudgets => false;
    bool CanReconcilePlatformAiBudgets => false;
    bool CanReadPlatformAiBudgets => CanReadPlatformAiUsage || CanManagePlatformAiBudgets || CanReconcilePlatformAiBudgets;
}

