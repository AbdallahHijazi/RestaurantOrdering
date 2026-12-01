namespace RestaurantOrdering.Application.Common.Security;

public static class ApplicationPolicies
{
    public const string RestaurantOwnerOnly = nameof(RestaurantOwnerOnly);
    public const string RestaurantDashboardAccess = nameof(RestaurantDashboardAccess);
    public const string KitchenDashboardAccess = nameof(KitchenDashboardAccess);
    public const string PlatformAiBudgetAdministration = nameof(PlatformAiBudgetAdministration);
    public const string PlatformAiBudgetRead = nameof(PlatformAiBudgetRead);
    public const string PlatformAiBudgetReconciliation = nameof(PlatformAiBudgetReconciliation);
}
