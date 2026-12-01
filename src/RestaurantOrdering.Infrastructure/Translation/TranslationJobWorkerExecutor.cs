using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Infrastructure.Translation;

public sealed class TranslationJobWorkerExecutor : ITranslationJobWorkerExecutor
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IOptions<TranslationWorkerOptions> _options;
    private readonly ILogger<TranslationJobWorkerExecutor> _logger;

    public TranslationJobWorkerExecutor(
        IServiceScopeFactory serviceScopeFactory,
        IOptions<TranslationWorkerOptions> options,
        ILogger<TranslationJobWorkerExecutor> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<int> ProcessAvailableJobsAsync(CancellationToken cancellationToken)
    {
        if (!_options.Value.Enabled)
        {
            return 0;
        }

        using var scope = _serviceScopeFactory.CreateScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<ILanguagePreparationScheduler>().ScheduleNextAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning("Language preparation scheduling will be retried ({ExceptionType}).", exception.GetType().Name);
        }
        try
        {
            await scope.ServiceProvider.GetRequiredService<AiBudgetManagement>().FlagAbandonedAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning("AI budget reconciliation scan will be retried ({ExceptionType}).", exception.GetType().Name);
        }
        var dateTimeService = scope.ServiceProvider.GetRequiredService<IDateTimeService>();

        var processedCount = 0;
        for (var index = 0; index < _options.Value.BatchSize && !cancellationToken.IsCancellationRequested; index++)
        {
            // Claim just before processing so no job waits behind the rest of the batch on its lease.
            using var claimScope = _serviceScopeFactory.CreateScope();
            var claims = claimScope.ServiceProvider.GetRequiredService<ITranslationJobClaimService>();
            var claimedJobs = await claims.ClaimReadyJobsAsync(1, dateTimeService.UtcNow, cancellationToken);
            if (claimedJobs.Count == 0)
            {
                break;
            }

            processedCount += await ProcessClaimedJobAsync(claimedJobs[0], cancellationToken);
        }

        return processedCount;
    }

    private async Task<int> ProcessClaimedJobAsync(
        TranslationJobClaimResult claimedJob,
        CancellationToken cancellationToken)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>();
        var claimService = scope.ServiceProvider.GetRequiredService<ITranslationJobClaimService>();
        var context = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

        _logger.LogInformation("Translation job {JobId} started.", claimedJob.JobId);

        try
        {
            var result = await processor.ProcessClaimedJobAsync(
                claimedJob.JobId,
                claimedJob.WorkerId,
                cancellationToken,
                claimedJob.ClaimedAt);
            await LogOutcomeAsync(context, result, cancellationToken);
            return result.Outcome == "StaleClaim" ? 0 : 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            using var releaseScope = _serviceScopeFactory.CreateScope();
            var claims = releaseScope.ServiceProvider.GetRequiredService<ITranslationJobClaimService>();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await claims.ReleaseClaimAsync(claimedJob.JobId, claimedJob.WorkerId, cleanup.Token, claimedJob.ClaimedAt);
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError("Translation job {JobId} failed unexpectedly ({ExceptionType}).",
                claimedJob.JobId, exception.GetType().Name);

            // A failed SaveChanges can leave pending draft writes in the previous context.
            using var failureScope = _serviceScopeFactory.CreateScope();
            var claims = failureScope.ServiceProvider.GetRequiredService<ITranslationJobClaimService>();
            var clock = failureScope.ServiceProvider.GetRequiredService<IDateTimeService>();
            await claims.RecordFailureAsync(claimedJob, clock.UtcNow, cancellationToken);
            return 0;
        }
    }

    private async Task LogOutcomeAsync(
        IApplicationDbContext context,
        TranslationJobProcessResult result,
        CancellationToken cancellationToken)
    {
        var job = await context.TranslationJobs
            .AsNoTracking()
            .SingleAsync(item => item.Id == result.JobId, cancellationToken);

        switch (result.Outcome)
        {
            case "Succeeded":
                _logger.LogInformation("Translation job {JobId} succeeded.", result.JobId);
                break;
            case "Failed" when job.Status == TranslationJobStatus.Queued:
                _logger.LogWarning(
                    "Translation job {JobId} retry scheduled at {NextAttemptAt}.",
                    result.JobId,
                    job.NextAttemptAt);
                break;
            case "Failed":
                _logger.LogWarning("Translation job {JobId} failed.", result.JobId);
                break;
            case "Skipped":
                _logger.LogInformation("Translation job {JobId} skipped.", result.JobId);
                break;
            case "StaleClaim":
                _logger.LogWarning("Translation job {JobId} claim is no longer valid.", result.JobId);
                break;
            case "NotQueued":
                _logger.LogWarning("Translation job {JobId} was not queued for processing.", result.JobId);
                break;
            default:
                _logger.LogInformation(
                    "Translation job {JobId} completed with outcome {Outcome}.",
                    result.JobId,
                    result.Outcome);
                break;
        }
    }
}
