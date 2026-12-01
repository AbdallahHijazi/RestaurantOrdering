using System.Security.Claims;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;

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

    public bool CanReadPlatformAiUsage =>
        _httpContextAccessor.HttpContext?.User is { Identity.IsAuthenticated: true } user &&
        user.IsInRole(ApplicationRoles.PlatformAiUsageReader);

    public bool CanManagePlatformAiBudgets => HasRole(ApplicationRoles.PlatformAiBudgetAdministrator);
    public bool CanReconcilePlatformAiBudgets => HasRole(ApplicationRoles.PlatformAiBudgetReconciler);

    private bool HasRole(string role) => _httpContextAccessor.HttpContext?.User is { Identity.IsAuthenticated: true } user &&
        user.IsInRole(role);
}

