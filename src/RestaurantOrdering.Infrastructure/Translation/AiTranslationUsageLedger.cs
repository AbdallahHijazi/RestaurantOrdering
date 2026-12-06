using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.Translation;

public interface IAiTranslationUsageLedger
{
    bool UsesBudgetAuthorization => false;
    Task<bool> BeginAsync(Guid operationId, TranslationProviderAttempt attempt,
        AiOperationCategory category, string model, CancellationToken cancellationToken);
    Task<bool> MarkDispatchAsync(Guid operationId, TranslationProviderAttempt attempt, CancellationToken cancellationToken);
    async Task<AiBudgetDispatchDecision> AuthorizeDispatchAsync(Guid operationId, TranslationProviderAttempt attempt,
        AiBudgetDispatchRequest? request, CancellationToken cancellationToken) =>
        await MarkDispatchAsync(operationId, attempt, cancellationToken)
            ? AiBudgetDispatchDecision.Authorized : AiBudgetDispatchDecision.Unavailable;
    Task FinishAsync(Guid operationId, TranslationProviderAttempt attempt, AiOperationOutcome outcome, OpenAiUsageMetadata usage,
        CancellationToken cancellationToken);
}

internal sealed class AiTranslationUsageLedger(
    IServiceScopeFactory scopes, IDateTimeService clock, AiBudgetAccounting budget,
    ILogger<AiTranslationUsageLedger> logger, Microsoft.Extensions.Configuration.IConfiguration configuration)
    : IAiTranslationUsageLedger
{
    public bool UsesBudgetAuthorization => budget.Options.Mode != AiBudgetEnforcementMode.Disabled;

    public Task<bool> BeginAsync(Guid operationId, TranslationProviderAttempt attempt,
        AiOperationCategory category, string model, CancellationToken cancellationToken)
    {
        var requestedAt = clock.UtcNow;
        return WithDatabaseRetryAsync(scopes, async (db, token) =>
        {
            await using var transaction = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token) : null;
            var saved = await db.AiUsageOperations.FindAsync([operationId], token);
            if (saved is not null)
            {
                if (saved.RestaurantId != attempt.RestaurantId || saved.TranslationJobId != attempt.JobId ||
                    saved.AttemptId != attempt.Id || saved.Category != category || saved.RequestedModel != model)
                {
                    throw new InvalidOperationException("AI operation identifier is assigned to a different operation.");
                }
                if (saved.Outcome != AiOperationOutcome.Pending)
                {
                    return false;
                }
            }

            var job = await db.TranslationJobs.SingleOrDefaultAsync(
                row => row.Id == attempt.JobId && row.RestaurantId == attempt.RestaurantId, token);
            if (job is null || job.ClaimedAt != attempt.ClaimedAt ||
                !TranslationJobLease.IsActiveClaim(job, attempt.WorkerId, clock.UtcNow) ||
                !await db.LockTranslationJobAsync(job, clock.UtcNow, token))
            {
                return false;
            }
            if (saved is not null)
            {
                return true;
            }

            var jobOperations = db.AiUsageOperations.Where(row => row.TranslationJobId == job.Id);
            var ordinal = await jobOperations.Where(row => row.AttemptId == attempt.Id)
                .MaxAsync(row => (int?)row.AttemptNumber, token);
            if (ordinal is null && category != AiOperationCategory.Translation)
            {
                throw new InvalidOperationException("An evaluation requires a recorded translation attempt.");
            }
            ordinal ??= (await jobOperations.MaxAsync(row => (int?)row.AttemptNumber, token) ?? 0) + 1;

            db.AiUsageOperations.Add(new AiUsageOperation
            {
                Id = operationId,
                RestaurantId = job.RestaurantId,
                TranslationJobId = job.Id,
                AttemptId = attempt.Id,
                AttemptNumber = ordinal.Value,
                Category = category,
                RequestedModel = model,
                Provider = TranslationProviderNames.OpenAi,
                RequestedAt = requestedAt
            });
            await db.SaveChangesAsync(token);
            if (transaction is not null)
            {
                await transaction.CommitAsync(token);
            }
            return true;
        }, cancellationToken);
    }

    public async Task<bool> MarkDispatchAsync(Guid operationId, TranslationProviderAttempt attempt, CancellationToken cancellationToken) =>
        await AuthorizeDispatchAsync(operationId, attempt, null, cancellationToken) == AiBudgetDispatchDecision.Authorized;

    public Task<AiBudgetDispatchDecision> AuthorizeDispatchAsync(Guid operationId, TranslationProviderAttempt attempt,
        AiBudgetDispatchRequest? request, CancellationToken cancellationToken) =>
        WithDatabaseRetryAsync(scopes, async (db, token) =>
        {
            var commercial = Microsoft.Extensions.Configuration.ConfigurationBinder.GetValue<bool>(configuration, "Commercial:Enabled");
            await using var transaction = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token) : null;
            if (commercial || budget.Options.Mode != AiBudgetEnforcementMode.Disabled)
            {
                await AiBudgetAccounting.LockAsync(db, token);
            }
            var operation = await Operation(db, operationId, attempt).SingleOrDefaultAsync(token);
            if (operation is null || operation.DispatchedAt.HasValue || operation.Outcome != AiOperationOutcome.Pending)
            {
                return AiBudgetDispatchDecision.Unavailable;
            }
            if (await db.AiBudgetReservations.AnyAsync(row => row.OperationId == operationId &&
                row.State == AiBudgetReservationState.Blocked, token))
            {
                return AiBudgetDispatchDecision.Deferred;
            }

            var job = await db.TranslationJobs.SingleOrDefaultAsync(
                row => row.Id == attempt.JobId && row.RestaurantId == attempt.RestaurantId, token);
            var now = clock.UtcNow;
            if (job is null || job.ClaimedAt != attempt.ClaimedAt ||
                !TranslationJobLease.IsActiveClaim(job, attempt.WorkerId, now) ||
                !await db.LockTranslationJobAsync(job, now, token))
            {
                return AiBudgetDispatchDecision.Unavailable;
            }
            var enrollmentRequired = Microsoft.Extensions.Configuration.ConfigurationBinder.GetValue<bool>(configuration, "Deployment:Enabled");
            var allowed = (!commercial || await Commercial.CommercialAccess.AllowsAiAsync(db, attempt.RestaurantId, now, token, enrollmentRequired))
                && await budget.ReserveAsync(db, operation, request, now, token);
            if (!allowed)
            {
                job.Status = TranslationJobStatus.Queued;
                job.BudgetDeferred = true;
                job.NextAttemptAt = AiBudgetMath.Start(AiBudgetMath.Month(now).AddMonths(1));
                job.LastError = TranslationReason.BudgetDeferred;
                TranslationJobLease.Clear(job);
                var attemptOperations = await db.AiUsageOperations.Where(row => row.RestaurantId == attempt.RestaurantId &&
                    row.TranslationJobId == attempt.JobId && row.AttemptId == attempt.Id).ToListAsync(token);
                foreach (var row in attemptOperations)
                {
                    row.TranslationDisposition = AiTranslationDisposition.BudgetDeferred;
                }
            }
            else
            {
                operation.DispatchedAt = now < operation.RequestedAt ? operation.RequestedAt : now;
            }
            await db.SaveChangesAsync(token);
            if (transaction is not null)
            {
                await transaction.CommitAsync(token);
            }
            return allowed ? AiBudgetDispatchDecision.Authorized : AiBudgetDispatchDecision.Deferred;
        }, cancellationToken);

    public async Task FinishAsync(Guid operationId, TranslationProviderAttempt attempt, AiOperationOutcome outcome, OpenAiUsageMetadata usage,
        CancellationToken cancellationToken)
    {
        var completedAt = clock.UtcNow;
        try
        {
            var hasReservation = await WithDatabaseRetryAsync(scopes, async (db, token) =>
            {
                await using var transaction = db.Database.IsRelational()
                    ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token) : null;
                await AiBudgetAccounting.LockAsync(db, token);
                var operation = await Operation(db, operationId, attempt)
                    .SingleOrDefaultAsync(row => row.DispatchedAt.HasValue, token)
                    ?? throw new InvalidOperationException("Completion requires a dispatched operation belonging to the same attempt.");
                var reservation = await db.AiBudgetReservations.FindAsync([operationId], token);
                if (operation.CompletedAt is not null)
                {
                    return reservation is not null;
                }

                operation.Outcome = outcome;
                operation.CompletedAt = completedAt < operation.DispatchedAt ? operation.DispatchedAt : completedAt;
                usage.Apply(operation);
                if (reservation?.State == AiBudgetReservationState.Uncertain)
                {
                    // A late response makes an abandoned hold eligible for settlement again.
                    reservation.State = AiBudgetReservationState.Held;
                }
                if (!usage.PricingIdentityInvalid)
                {
                    budget.Price(operation, reservation);
                }
                // Commit the provider response first. If financial settlement fails, recovery can replay from this ledger entry.
                await db.SaveChangesAsync(token);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(token);
                }
                return reservation is not null;
            }, cancellationToken);
            if (hasReservation)
            {
                await WithDatabaseRetryAsync(scopes, async (db, token) =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
                    await AiBudgetAccounting.LockAsync(db, token);
                    var reservation = await AiBudgetAccounting.RecordedSettlements(db).Include(row => row.Operation)
                        .SingleOrDefaultAsync(row => row.OperationId == operationId, token);
                    if (reservation is not null)
                    {
                        await budget.PersistSettlementAsync(db, reservation, completedAt, token);
                    }
                    await transaction.CommitAsync(token);
                    return true;
                }, cancellationToken);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning("AI usage operation {OperationId} could not be finalized ({ExceptionType}).",
                operationId, exception.GetType().Name);
            throw;
        }
    }

    private static IQueryable<AiUsageOperation> Operation(ApplicationDbContext db, Guid operationId, TranslationProviderAttempt attempt) =>
        db.AiUsageOperations.Where(row => row.Id == operationId && row.RestaurantId == attempt.RestaurantId &&
            row.TranslationJobId == attempt.JobId && row.AttemptId == attempt.Id);

    internal static async Task<T> WithDatabaseRetryAsync<T>(IServiceScopeFactory scopes,
        Func<ApplicationDbContext, CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        using var strategyScope = scopes.CreateScope();
        var database = strategyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var strategy = database.Database.IsSqlServer()
            ? new LedgerSqlRetryStrategy(database)
            : database.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async token =>
        {
            using var operationScope = scopes.CreateScope();
            var db = operationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await operation(db, token);
        }, cancellationToken);
    }

    private sealed class LedgerSqlRetryStrategy(ApplicationDbContext db)
        : SqlServerRetryingExecutionStrategy(db, 3, TimeSpan.FromSeconds(1), [1205, 51001])
    {
        protected override bool ShouldRetryOn(Exception exception)
        {
            // The regular context wraps SQL errors from ExecuteUpdate and SaveChanges differently.
            while (exception is (InvalidOperationException or DbUpdateException) && exception.InnerException is { } cause)
            {
                exception = cause;
            }
            return base.ShouldRetryOn(exception);
        }
    }
}
