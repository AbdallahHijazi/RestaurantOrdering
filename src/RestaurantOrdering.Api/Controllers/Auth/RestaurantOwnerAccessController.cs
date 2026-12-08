using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RestaurantOrdering.Infrastructure.Commercial;

namespace RestaurantOrdering.Api.Controllers.Auth;

[ApiController]
[AllowAnonymous]
[Route("api/v1/auth/restaurant-owner-access")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RestaurantOwnerAccessController(CommercialService commerce, IConfiguration config) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting("auth-login")]
    public async Task<IActionResult> Complete(Input input, CancellationToken ct)
    {
        if (!config.GetValue<bool>("Commercial:Enabled")) return NotFound();
        if (!await commerce.CompleteOwnerAccessAsync(input.UserId, input.Code, input.Password, ct))
            return BadRequest(new { Message = "The code is invalid, expired, already used, or the password does not meet the policy." });
        return NoContent();
    }

    public sealed record Input(Guid UserId, [Required, MaxLength(2048)] string Code,
        [Required, StringLength(128, MinimumLength = 12)] string Password);
}

