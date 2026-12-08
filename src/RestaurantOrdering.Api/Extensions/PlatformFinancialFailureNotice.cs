using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Extensions;

public sealed class PlatformFinancialFailureNotice(IServiceScopeFactory scopes, IDateTimeService clock,
    ILogger<PlatformFinancialFailureNotice> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var result = await next();
        if (!HttpMethods.IsPost(context.HttpContext.Request.Method) ||
            context.HttpContext.Items[typeof(PlatformProfile)] is not PlatformProfile actor ||
            result.Exception is null or ConflictException or ForbiddenException or NotFoundException or
                UnauthorizedAccessException or OperationCanceledException)
            return;

        // The failed business transaction has ended. Record a deduplicated alert separately.
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
            var now = clock.UtcNow;
            var operation = context.ActionDescriptor.RouteValues["action"] ?? "unknown";
            var seed = FormattableString.Invariant($"{actor.Id:N}|{operation}|{now:yyyy-MM-dd}");
            var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(seed)).AsSpan(0, 16));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            if (await db.Set<PlatformTeamAudit>().AnyAsync(x => x.Id == id, timeout.Token)) return;
            db.Add(new PlatformTeamAudit { Id = id, ActorId = actor.Id, SubjectId = actor.Id, OccurredUtc = now,
                Action = "finance.failed", CorrelationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ??
                    Guid.NewGuid().ToString("N"), Changes = """{"Authentication":"PlatformBearer","Result":"failure"}""" });
            await db.SaveChangesAsync(timeout.Token);
        }
        catch (Exception error)
        {
            logger.LogWarning("A financial failure notice could not be persisted ({ErrorType}).", error.GetType().Name);
        }
    }
}
