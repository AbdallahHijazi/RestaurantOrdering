using MediatR;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Translations.Queries.AiTranslationUsage;

public enum AiUsagePeriod
{
    Day,
    Month
}

public sealed record GetRestaurantAiUsageQuery(
    Guid RestaurantId, DateOnly FromInclusive, DateOnly ToExclusive, AiUsagePeriod Period)
    : IRequest<IReadOnlyList<AiUsageSummary>>, IRestaurantScopedRequest;

public sealed record AiUsageSummary(
    DateOnly PeriodStart, string Provider, string Model, string? ServiceTier, AiOperationCategory Category, string? Currency,
    long OperationCount, long PendingCount, long ReconciliationRequiredCount, long IncompleteUsageCount, long UnknownCostCount,
    long? ReportedInputTokens, long? ReportedOutputTokens, long? ReportedTotalTokens, decimal? EstimatedCost,
    long RetryOperationCount, long? RetryReportedTotalTokens, decimal? RetryEstimatedCost);

public sealed class GetRestaurantAiUsageQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetRestaurantAiUsageQuery, IReadOnlyList<AiUsageSummary>>
{
    public Task<IReadOnlyList<AiUsageSummary>> Handle(GetRestaurantAiUsageQuery request, CancellationToken cancellationToken) =>
        AiUsageAggregation.ReadAsync(db.AiUsageOperations.Where(row => row.RestaurantId == request.RestaurantId),
            request.FromInclusive, request.ToExclusive, request.Period, cancellationToken);
}

public sealed record GetPlatformAiUsageQuery(DateOnly FromInclusive, DateOnly ToExclusive, AiUsagePeriod Period,
    Guid? RestaurantId = null)
    : IRequest<IReadOnlyList<AiUsageSummary>>;

public sealed class GetPlatformAiUsageQueryHandler(IApplicationDbContext db, ICurrentUserService user)
    : IRequestHandler<GetPlatformAiUsageQuery, IReadOnlyList<AiUsageSummary>>
{
    public Task<IReadOnlyList<AiUsageSummary>> Handle(GetPlatformAiUsageQuery request, CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            throw new UnauthorizedAccessException("Authentication is required.");
        }
        if (!user.CanReadPlatformAiUsage)
        {
            throw new ForbiddenException("Platform AI usage access is required.");
        }

        var operations = request.RestaurantId is { } restaurantId
            ? db.AiUsageOperations.Where(row => row.RestaurantId == restaurantId)
            : db.AiUsageOperations;
        return AiUsageAggregation.ReadAsync(operations,
            request.FromInclusive, request.ToExclusive, request.Period, cancellationToken);
    }
}

internal static class AiUsageAggregation
{
    internal static async Task<IReadOnlyList<AiUsageSummary>> ReadAsync(IQueryable<AiUsageOperation> operations,
        DateOnly fromInclusive, DateOnly toExclusive, AiUsagePeriod period, CancellationToken cancellationToken)
    {
        if (fromInclusive >= toExclusive || !Enum.IsDefined(period))
        {
            throw new ArgumentException("A valid usage period and a nonempty date range are required.");
        }

        var from = fromInclusive.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var to = toExclusive.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var daily = period == AiUsagePeriod.Day;
        var rows = await operations.AsNoTracking()
            .Where(row => row.RequestedAt >= from && row.RequestedAt < to && row.Outcome != AiOperationOutcome.NotDispatched &&
                (row.BudgetReservation == null || row.BudgetReservation.State != AiBudgetReservationState.Blocked))
            .GroupBy(row => new
            {
                row.RequestedAt.Year, row.RequestedAt.Month, Day = daily ? row.RequestedAt.Day : 1,
                row.Provider, Model = row.ReportedModel ?? row.RequestedModel, row.ServiceTier, row.Category, row.Currency
            })
            .Select(group => new
            {
                group.Key,
                Operations = group.LongCount(),
                Pending = group.LongCount(row => row.Outcome == AiOperationOutcome.Pending),
                Reconcile = group.LongCount(row => row.DispatchedAt != null &&
                    (row.Outcome == AiOperationOutcome.Pending || row.Outcome == AiOperationOutcome.TimedOut ||
                    row.Outcome == AiOperationOutcome.Cancelled || row.Outcome == AiOperationOutcome.NetworkError ||
                    row.Outcome == AiOperationOutcome.ProviderError) && row.UsageStatus != AiUsageStatus.ProviderReported),
                Incomplete = group.LongCount(row => row.UsageStatus != AiUsageStatus.ProviderReported),
                UnknownCost = group.LongCount(row => row.EstimatedCost == null),
                Input = group.Any(row => row.InputTokens != null) ? group.Sum(row => (long?)row.InputTokens) : null,
                Output = group.Any(row => row.OutputTokens != null) ? group.Sum(row => (long?)row.OutputTokens) : null,
                Total = group.Any(row => row.TotalTokens != null) ? group.Sum(row => (long?)row.TotalTokens) : null,
                Cost = group.Any(row => row.EstimatedCost != null) ? group.Sum(row => row.EstimatedCost) : null,
                Retries = group.LongCount(row => row.AttemptNumber > 1),
                RetryTotal = group.Any(row => row.AttemptNumber > 1 && row.TotalTokens != null)
                    ? group.Sum(row => row.AttemptNumber > 1 ? (long?)row.TotalTokens : null) : null,
                RetryCost = group.Any(row => row.AttemptNumber > 1 && row.EstimatedCost != null)
                    ? group.Sum(row => row.AttemptNumber > 1 ? row.EstimatedCost : null) : null
            })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new AiUsageSummary(
                new(row.Key.Year, row.Key.Month, row.Key.Day), row.Key.Provider, row.Key.Model, row.Key.ServiceTier,
                row.Key.Category, row.Key.Currency, row.Operations, row.Pending, row.Reconcile, row.Incomplete, row.UnknownCost,
                row.Input, row.Output, row.Total, row.Cost, row.Retries, row.RetryTotal, row.RetryCost))
            .OrderBy(row => row.PeriodStart).ThenBy(row => row.Provider).ThenBy(row => row.Model).ThenBy(row => row.ServiceTier)
            .ThenBy(row => row.Category).ThenBy(row => row.Currency).ToArray();
    }
}
