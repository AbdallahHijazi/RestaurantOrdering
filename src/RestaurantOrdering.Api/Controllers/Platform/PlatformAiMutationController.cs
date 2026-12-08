using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/ai-budgets")]
[Authorize(Policy = PlatformAccess.ReadAiOperations)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformAiMutationController(ISender sender, IOptions<PlatformJwtOptions> options,
    ILogger<PlatformAiMutationController> logger) : ControllerBase
{
    [HttpPost("policies/restaurant")]
    [Authorize(Policy = PlatformAccess.WriteRestaurantAiBudget)]
    public Task<ActionResult<AiBudgetView>> UpdateRestaurantPolicy([FromQuery] Guid restaurantId, [FromQuery] DateOnly period,
        PolicyRequest request, CancellationToken ct) =>
        Execute(new SetPlatformRestaurantBudget(restaurantId, period,
            new(request.Mode, request.SpendingLimit, request.TokenLimit, request.OperationLimit),
            request.Reason, request.ExpectedVersion), ct);

    [HttpPost("operations/{id:guid}/reconcile")]
    [Authorize(Policy = PlatformAccess.ReconcileAiOperations)]
    public Task<ActionResult<AiBudgetOperationView>> Reconcile(Guid id, SettlementRequest request, CancellationToken ct) =>
        Execute(new SettlePlatformAiOperation(id, request.Action, request.Reason, request.ExpectedVersion, request.Evidence), ct);

    private async Task<ActionResult<T>> Execute<T>(IRequest<T> command, CancellationToken ct)
    {
        if (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value))
            return Forbid(PlatformAccess.Scheme);

        try
        {
            var result = await sender.Send(command, ct);
            logger.LogInformation("Platform AI operation {Command} accepted. Correlation {CorrelationId}.",
                command.GetType().Name, HttpContext.TraceIdentifier);
            return Ok(result);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Platform AI operation {Command} failed with {ErrorType}. Correlation {CorrelationId}.",
                command.GetType().Name, exception.GetType().Name, HttpContext.TraceIdentifier);
            throw;
        }
    }

    public sealed record PolicyRequest(AiBudgetPolicyMode Mode, decimal? SpendingLimit, long? TokenLimit, long? OperationLimit,
        [Required, MaxLength(500)] string Reason, [Required, StringLength(64, MinimumLength = 64)] string ExpectedVersion);

    public sealed record SettlementRequest(AiBudgetReconciliation Action, [Required, MaxLength(300)] string Reason,
        [Required, StringLength(64, MinimumLength = 64)] string ExpectedVersion, [MaxLength(180)] string? Evidence);
}
