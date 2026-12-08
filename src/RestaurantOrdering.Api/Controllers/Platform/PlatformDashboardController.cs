using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.Infrastructure.Commercial;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/dashboard")]
[Authorize(Policy = PlatformAccess.ViewDashboard)]
public sealed class PlatformDashboardController(CommercialService commerce, IConfiguration config) : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!config.GetValue<bool>("Commercial:Enabled")) return NoContent();
        var profile = HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile;
        return Ok(await commerce.DashboardAsync(profile?.Permissions.Contains(PlatformAccess.Payments) == true ||
            profile?.Permissions.Contains(PlatformAccess.FinanceRead) == true, ct,
            profile?.Permissions.Contains(PlatformAccess.FinanceRead) == true));
    }
}
