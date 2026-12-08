using System.Security.Claims;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Services;

public sealed class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public Guid? UserId
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            var idClaim = user?.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? user?.FindFirstValue("sub");

            return Guid.TryParse(idClaim, out var userId) ? userId : null;
        }
    }

    private PlatformProfile? PlatformProfile =>
        _httpContextAccessor.HttpContext?.Items[typeof(PlatformProfile)] as PlatformProfile;

    public Guid? PlatformUserId => PlatformProfile?.Id;
    public bool CanReadAiOperationsFromPlatform => PlatformProfile?.Permissions.Contains(PlatformAccess.ReadAiOperations,
        StringComparer.Ordinal) == true;

    public bool CanWriteAiBudgetsFromPlatform =>
        PlatformProfile?.Permissions.Contains(PlatformAccess.WriteRestaurantAiBudget, StringComparer.Ordinal) == true;

    public bool CanSettleAiOperationsFromPlatform =>
        PlatformProfile?.Permissions.Contains(PlatformAccess.ReconcileAiOperations, StringComparer.Ordinal) == true;

    public bool CanReadPlatformAiUsage => HasRole(ApplicationRoles.PlatformAiUsageReader);

    public bool CanManagePlatformAiBudgets => HasRole(ApplicationRoles.PlatformAiBudgetAdministrator);
    public bool CanReconcilePlatformAiBudgets => HasRole(ApplicationRoles.PlatformAiBudgetReconciler);

    private bool HasRole(string role) => PlatformProfile is null &&
        _httpContextAccessor.HttpContext?.User is { Identity.IsAuthenticated: true } user &&
        user.IsInRole(role);
}

