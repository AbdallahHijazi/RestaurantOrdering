using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

public sealed class TranslationJobProcessor : ITranslationJobProcessor
{
    private readonly IApplicationDbContext _context;
    private readonly ITranslationProvider _translationProvider;
    private readonly IDateTimeService _dateTimeService;
    private readonly IPublishedTranslationWriter _writer;
    private readonly TranslationPublicationPolicy _publicationPolicy;

    public TranslationJobProcessor(
        IApplicationDbContext context,
        ITranslationProvider translationProvider,
        IDateTimeService dateTimeService,
        IPublishedTranslationWriter writer,
        TranslationPublicationPolicy publicationPolicy)
    {
        _context = context;
        _translationProvider = translationProvider;
        _dateTimeService = dateTimeService;
        _writer = writer;
        _publicationPolicy = publicationPolicy;
    }

    public async Task<TranslationJobProcessResult?> ProcessNextQueuedJobAsync(
        CancellationToken cancellationToken)
    {
        var now = _dateTimeService.UtcNow;

        var jobId = await _context.TranslationJobs
            .Where(item =>
                item.Status == TranslationJobStatus.Queued
                && (item.NextAttemptAt == null || item.NextAttemptAt <= now))
            .OrderBy(item => item.CreatedAt)
            .Select(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (jobId == Guid.Empty)
        {
            return null;
        }

        return await ProcessJobAsync(jobId, cancellationToken);
    }

    public async Task<TranslationJobProcessResult> ProcessJobAsync(
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var job = await _context.TranslationJobs
            .SingleOrDefaultAsync(item => item.Id == jobId, cancellationToken)
            ?? throw new InvalidOperationException($"Translation job '{jobId}' was not found.");

        if (job.Status != TranslationJobStatus.Queued)
        {
            return new TranslationJobProcessResult(job.Id, "NotQueued");
        }

        return await ProcessCoreAsync(job, cancellationToken);
    }

    public async Task<TranslationJobProcessResult> ProcessClaimedJobAsync(
        Guid jobId,
        string workerId,
        CancellationToken cancellationToken,
        DateTime? expectedClaimedAt = null)
    {
        var job = await _context.TranslationJobs
            .SingleOrDefaultAsync(item => item.Id == jobId, cancellationToken)
            ?? throw new InvalidOperationException($"Translation job '{jobId}' was not found.");

        var now = _dateTimeService.UtcNow;
        if (!TranslationJobLease.IsActiveClaim(job, workerId, now) ||
            (expectedClaimedAt.HasValue && job.ClaimedAt != expectedClaimedAt))
        {
            return new TranslationJobProcessResult(job.Id, "StaleClaim");
        }

        return await ProcessCoreAsync(job, cancellationToken);
    }

    private async Task<TranslationJobProcessResult> ProcessCoreAsync(
        TranslationJob job, CancellationToken cancellationToken)
    {
        var generative = _translationProvider.UsesGenerativeValidation;
        var attempt = _translationProvider.TracksUsage && job.WorkerId is { } worker && job.ClaimedAt is { } claimedAt
            ? new TranslationProviderAttempt(Guid.NewGuid(), job.RestaurantId, job.Id, worker, claimedAt)
            : null;
        var source = await MayProcessPreparingLocaleAsync(job, generative, cancellationToken) &&
            await IsCurrentSourceAsync(job, cancellationToken)
            ? await LoadSourceFieldsAsync(job, cancellationToken)
            : null;
        var result = source is not null && !string.IsNullOrWhiteSpace(source.Name) &&
            (generative ? await MayRequestGenerationAsync(job, cancellationToken) :
                job.EntityType != TranslatableEntityType.MenuItemSize || await MayTranslateSizeAsync(job, cancellationToken))
            ? await TranslateAsync(job, source, generative, attempt, cancellationToken)
            : null;

        cancellationToken.ThrowIfCancellationRequested();
        if (result?.ErrorCode == TranslationReason.BudgetDeferred)
        {
            return new TranslationJobProcessResult(job.Id, "BudgetDeferred", TranslationReason.BudgetDeferred);
        }
        return await _context.ExecuteTranslationWriteAsync(async () =>
        {
            var now = _dateTimeService.UtcNow;
            if (!await _context.LockTranslationJobAsync(job, now, cancellationToken))
            {
                return new TranslationJobProcessResult(job.Id, "StaleClaim");
            }

            if (result is null || !await MayProcessPreparingLocaleAsync(job, generative, cancellationToken) ||
                !await IsCurrentSourceAsync(job, cancellationToken) ||
                (generative && job.EntityType != TranslatableEntityType.MenuItemSize &&
                    !await IsEnabledTargetAsync(job, cancellationToken)))
            {
                Complete(job, TranslationJobStatus.Skipped, now);
                await SetUsageDispositionAsync(attempt, AiTranslationDisposition.Skipped, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);
                return new TranslationJobProcessResult(job.Id, "Skipped");
            }

            var blocked = result.IsSuccess
                ? TranslationQuality.BlockingReason(job.EntityType, source!, result, generative)
                : TranslationReason.IsBlocked(result.ErrorCode) ? result.ErrorCode : null;
            if (!result.IsSuccess || blocked is not null)
            {
                TranslationJobFailure.Apply(job, now, blocked ?? SafeProviderError(result, generative),
                    blocked is null && result.IsRetryable, result.RetryAfter);
                await SetUsageDispositionAsync(attempt,
                    blocked is null ? AiTranslationDisposition.Failed : AiTranslationDisposition.Rejected, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);
                return new TranslationJobProcessResult(job.Id, "Failed", job.LastError);
            }

            var translation = await FindTargetAsync(job, track: true, cancellationToken) ?? CreateTarget(job, now);
            var reason = generative ? TranslationQuality.ReviewReason(source!, result.TranslatedFields!, result.Assessment) : null;
            var outcome = await SaveTranslationAsync(job, translation, result.TranslatedFields!, now, generative,
                reason, cancellationToken);
            if (outcome == "StaleClaim")
            {
                return new TranslationJobProcessResult(job.Id, outcome);
            }

            Complete(job, TranslationJobStatus.Succeeded, now);
            await SetUsageDispositionAsync(attempt, outcome == "Published" ? AiTranslationDisposition.Published :
                translation.DraftGeneratedAt == now && translation.DraftStatus == TranslationStatus.NeedsReview
                    ? AiTranslationDisposition.ReviewRequired : AiTranslationDisposition.Succeeded, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return new TranslationJobProcessResult(job.Id, outcome);
        }, cancellationToken);
    }

    private async Task SetUsageDispositionAsync(
        TranslationProviderAttempt? attempt, AiTranslationDisposition disposition, CancellationToken cancellationToken)
    {
        if (attempt is null)
        {
            return;
        }

        var operations = await _context.AiUsageOperations.Where(row =>
            row.RestaurantId == attempt.RestaurantId && row.TranslationJobId == attempt.JobId && row.AttemptId == attempt.Id)
            .ToListAsync(cancellationToken);
        foreach (var operation in operations)
        {
            operation.TranslationDisposition = disposition;
        }
    }

    private async Task<TranslationProviderResult> TranslateAsync(
        TranslationJob job, TranslationFields source, bool generative, TranslationProviderAttempt? attempt,
        CancellationToken cancellationToken)
    {
        var context = generative
            ? await TranslationContextLoader.LoadAsync(_context, job, cancellationToken)
            : null;
        if (generative && (!TranslationQuality.ValidLocale(job.SourceLocaleCode) ||
            !TranslationQuality.ValidLocale(job.TargetLocaleCode)))
        {
            return new TranslationProviderResult(false, null, [], TranslationReason.LocaleMismatch, null, IsRetryable: false);
        }

        // Keep the whole provider operation within the remaining claim lifetime.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (job.LeaseExpiresAt is { } expires)
        {
            var remaining = expires - _dateTimeService.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return new TranslationProviderResult(false, null, [], "PROVIDER_TIMEOUT", null);
            }

            deadline.CancelAfter(remaining);
        }

        try
        {
            return await _translationProvider.TranslateAsync(
                new TranslationProviderRequest(job.SourceLocaleCode, job.TargetLocaleCode, source, job.IdempotencyKey, context, attempt),
                deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return new TranslationProviderResult(false, null, [], "PROVIDER_TIMEOUT", null);
        }
    }

    private async Task<bool> MayRequestGenerationAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        if (job.WorkerId is null || !await IsEnabledTargetAsync(job, cancellationToken))
        {
            return false;
        }

        var target = await FindTargetAsync(job, track: false, cancellationToken);
        return target is null || (!TranslationPublicationPolicy.HasCurrentPublication(target, job.SourceVersion) &&
            !TranslationPublicationPolicy.HasProtectedDraft(target) &&
            (target.DraftSourceVersion != job.SourceVersion || target.DraftStatus == TranslationStatus.Failed));
    }

    private async Task<bool> MayTranslateSizeAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        var target = await FindTargetAsync(job, track: false, cancellationToken);
        return target is null || (!TranslationPublicationPolicy.HasCurrentPublication(target, job.SourceVersion) &&
            !TranslationPublicationPolicy.HasProtectedDraft(target) && target.DraftSourceVersion != job.SourceVersion);
    }

    private Task<bool> IsEnabledTargetAsync(TranslationJob job, CancellationToken cancellationToken) =>
        _context.RestaurantSupportedLocales.AnyAsync(locale =>
            locale.RestaurantId == job.RestaurantId && locale.LocaleCode == job.TargetLocaleCode &&
            locale.LocaleCode != job.SourceLocaleCode && locale.IsEnabled && locale.Locale.IsEnabled &&
            _context.RestaurantSettings.Any(settings => settings.RestaurantId == job.RestaurantId &&
                settings.TranslationMode != TranslationMode.ManualOnly), cancellationToken);

    private async Task<bool> MayProcessPreparingLocaleAsync(
        TranslationJob job, bool generative, CancellationToken cancellationToken)
    {
        var startedAt = await _context.RestaurantSupportedLocales.Where(locale =>
            locale.RestaurantId == job.RestaurantId && locale.LocaleCode == job.TargetLocaleCode &&
            !locale.IsPubliclyActive && locale.PreparationStartedAt != null)
            .Select(locale => locale.PreparationStartedAt).SingleOrDefaultAsync(cancellationToken);
        return startedAt is null || generative && _publicationPolicy.Enabled && job.WorkerId is not null &&
            job.ClaimedAt >= startedAt &&
            await _context.RestaurantSettings.AnyAsync(settings => settings.RestaurantId == job.RestaurantId &&
                settings.TranslationMode == TranslationMode.ValidatedAutoPublish, cancellationToken);
    }

    private static string SafeProviderError(TranslationProviderResult result, bool generative) =>
        generative ? result.ErrorCode switch
    {
        "PROVIDER_UNAUTHORIZED" => "PROVIDER_UNAUTHORIZED",
        "PROVIDER_NOT_CONFIGURED" => "PROVIDER_NOT_CONFIGURED",
        "PROVIDER_THROTTLED" => "PROVIDER_THROTTLED",
        "PROVIDER_TIMEOUT" => "PROVIDER_TIMEOUT",
        "PROVIDER_NETWORK_ERROR" => "PROVIDER_NETWORK_ERROR",
        "PROVIDER_QUOTA" => "PROVIDER_QUOTA",
        "PROVIDER_INPUT_LIMIT" => "PROVIDER_INPUT_LIMIT",
        _ => TranslationReason.ProviderFailure
    } : result.ErrorCode switch
    {
        "PROVIDER_UNAUTHORIZED" => "Translation provider authentication failed. Check its configuration.",
        "PROVIDER_NOT_CONFIGURED" => "No external translation provider is configured.",
        "PROVIDER_THROTTLED" => "Translation provider rate limit exceeded.",
        "PROVIDER_TIMEOUT" => "Translation provider request timed out.",
        "PROVIDER_NETWORK_ERROR" => "Translation provider could not be reached.",
        _ => result.IsRetryable ? "Translation provider failed temporarily."
            : "Translation provider rejected the request or returned invalid content."
    };

    private async Task<bool> IsCurrentSourceAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        if (job.EntityType == TranslatableEntityType.MenuItemSize)
        {
            return await MenuItemSizeLocalization.ForRestaurant(_context, job.RestaurantId).AnyAsync(row =>
                row.Id == job.EntityId && !row.IsRetired && row.ContentVersion == job.SourceVersion &&
                row.SourceLocaleCode == job.SourceLocaleCode, cancellationToken) &&
                await IsEnabledTargetAsync(job, cancellationToken);
        }

        if (await GetCurrentContentVersionAsync(job, cancellationToken) != job.SourceVersion)
        {
            return false;
        }

        var sourceLocale = await _context.RestaurantSettings
            .Where(settings => settings.RestaurantId == job.RestaurantId)
            .Select(settings => settings.DefaultLocale)
            .SingleOrDefaultAsync(cancellationToken);

        return string.Equals(sourceLocale ?? "ar", job.SourceLocaleCode, StringComparison.Ordinal) &&
            !await _context.RestaurantSupportedLocales.AnyAsync(locale => locale.RestaurantId == job.RestaurantId &&
                locale.LocaleCode == job.TargetLocaleCode && !locale.IsEnabled, cancellationToken);
    }

    private async Task<int?> GetCurrentContentVersionAsync(
        TranslationJob job,
        CancellationToken cancellationToken) =>
        job.EntityType switch
        {
            TranslatableEntityType.Restaurant => await _context.Restaurants
                .Where(item => item.Id == job.EntityId && item.Id == job.RestaurantId && !item.IsDeleted)
                .Select(item => (int?)item.ContentVersion)
                .SingleOrDefaultAsync(cancellationToken),
            TranslatableEntityType.Category => await _context.Categories
                .Where(item => item.Id == job.EntityId && item.RestaurantId == job.RestaurantId && !item.IsDeleted)
                .Select(item => (int?)item.ContentVersion)
                .SingleOrDefaultAsync(cancellationToken),
            TranslatableEntityType.MenuItem => await _context.MenuItems
                .Where(item => item.Id == job.EntityId && item.RestaurantId == job.RestaurantId && !item.IsDeleted)
                .Select(item => (int?)item.ContentVersion)
                .SingleOrDefaultAsync(cancellationToken),
            _ => null
        };

    private async Task<TranslationFields> LoadSourceFieldsAsync(
        TranslationJob job,
        CancellationToken cancellationToken)
    {
        switch (job.EntityType)
        {
            case TranslatableEntityType.Restaurant:
            {
                var restaurant = await _context.Restaurants
                    .SingleAsync(item => item.Id == job.EntityId && item.Id == job.RestaurantId, cancellationToken);
                return await TranslationSourceContentLoader.LoadRestaurantAsync(
                    _context,
                    restaurant,
                    job.SourceLocaleCode,
                    cancellationToken);
            }
            case TranslatableEntityType.Category:
            {
                var category = await _context.Categories
                    .SingleAsync(item => item.Id == job.EntityId && item.RestaurantId == job.RestaurantId, cancellationToken);
                return await TranslationSourceContentLoader.LoadCategoryAsync(
                    _context,
                    category,
                    job.SourceLocaleCode,
                    cancellationToken);
            }
            case TranslatableEntityType.MenuItem:
            {
                var menuItem = await _context.MenuItems
                    .SingleAsync(item => item.Id == job.EntityId && item.RestaurantId == job.RestaurantId, cancellationToken);
                return await TranslationSourceContentLoader.LoadMenuItemAsync(
                    _context,
                    menuItem,
                    job.SourceLocaleCode,
                    cancellationToken);
            }
            case TranslatableEntityType.MenuItemSize:
            {
                var label = await MenuItemSizeLocalization.ForRestaurant(_context, job.RestaurantId)
                    .Where(row => row.Id == job.EntityId)
                    .Select(row => row.Name).SingleOrDefaultAsync(cancellationToken);
                return new TranslationFields(label ?? string.Empty);
            }
            default:
                return new TranslationFields(string.Empty);
        }
    }

    private async Task<ITranslationRecord?> FindTargetAsync(
        TranslationJob job, bool track, CancellationToken cancellationToken) => job.EntityType switch
    {
        TranslatableEntityType.Restaurant => await WithTracking(_context.RestaurantTranslations, track)
            .SingleOrDefaultAsync(row => row.RestaurantId == job.RestaurantId && row.RestaurantId == job.EntityId &&
                row.LocaleCode == job.TargetLocaleCode, cancellationToken),
        TranslatableEntityType.Category => await WithTracking(_context.CategoryTranslations, track)
            .SingleOrDefaultAsync(row => row.CategoryId == job.EntityId && row.Category.RestaurantId == job.RestaurantId &&
                row.LocaleCode == job.TargetLocaleCode, cancellationToken),
        TranslatableEntityType.MenuItem => await WithTracking(_context.MenuItemTranslations, track)
            .SingleOrDefaultAsync(row => row.MenuItemId == job.EntityId && row.MenuItem.RestaurantId == job.RestaurantId &&
                row.LocaleCode == job.TargetLocaleCode, cancellationToken),
        TranslatableEntityType.MenuItemSize => await WithTracking(_context.MenuItemSizeTranslations, track)
            .SingleOrDefaultAsync(row => row.MenuItemSizeLabelId == job.EntityId &&
                row.SizeLabel.MenuItem.RestaurantId == job.RestaurantId &&
                row.LocaleCode == job.TargetLocaleCode, cancellationToken),
        _ => throw new InvalidOperationException("Unknown translation entity type.")
    };

    private static IQueryable<T> WithTracking<T>(IQueryable<T> query, bool track) where T : class =>
        track ? query : query.AsNoTracking();

    private ITranslationRecord CreateTarget(TranslationJob job, DateTime now) => job.EntityType switch
    {
        TranslatableEntityType.Restaurant => _context.RestaurantTranslations.Add(new RestaurantTranslation
        {
            RestaurantId = job.RestaurantId, LocaleCode = job.TargetLocaleCode, CreatedAt = now
        }).Entity,
        TranslatableEntityType.Category => _context.CategoryTranslations.Add(new CategoryTranslation
        {
            CategoryId = job.EntityId, LocaleCode = job.TargetLocaleCode, CreatedAt = now
        }).Entity,
        TranslatableEntityType.MenuItem => _context.MenuItemTranslations.Add(new MenuItemTranslation
        {
            MenuItemId = job.EntityId, LocaleCode = job.TargetLocaleCode, CreatedAt = now
        }).Entity,
        TranslatableEntityType.MenuItemSize => _context.MenuItemSizeTranslations.Add(new MenuItemSizeTranslation
        {
            MenuItemSizeLabelId = job.EntityId, LocaleCode = job.TargetLocaleCode, CreatedAt = now
        }).Entity,
        _ => throw new InvalidOperationException("Unknown translation entity type.")
    };

    private async Task<string> SaveTranslationAsync(
        TranslationJob job, ITranslationRecord translation, TranslationFields fields, DateTime now,
        bool generative, string? reviewReason, CancellationToken cancellationToken)
    {
        if (TranslationPublicationPolicy.HasProtectedDraft(translation) ||
            translation.DraftSourceVersion > job.SourceVersion ||
            (translation.DraftSourceVersion == job.SourceVersion &&
                (!generative || translation.DraftStatus != TranslationStatus.Failed)) ||
            (generative && TranslationPublicationPolicy.HasCurrentPublication(translation, job.SourceVersion)))
        {
            return "Succeeded";
        }

        if (generative && reviewReason is null)
        {
            var mode = await _context.RestaurantSettings.Where(settings => settings.RestaurantId == job.RestaurantId)
                .Select(settings => (TranslationMode?)settings.TranslationMode)
                .SingleOrDefaultAsync(cancellationToken);
            if (_publicationPolicy.AllowsAutomaticPublication(job, mode))
            {
                if (!await _context.LockTranslationJobAsync(job, _dateTimeService.UtcNow, cancellationToken))
                {
                    return "StaleClaim";
                }

                if (_writer.TryPublishMachineTranslation(translation, fields, job.SourceVersion, now))
                {
                    return "Published";
                }
            }
        }

        translation.DraftName = fields.Name.Trim();
        translation.DraftDescription = NormalizeOptional(fields.Description);
        if (translation is RestaurantTranslation restaurant)
        {
            restaurant.DraftAddress = NormalizeOptional(fields.Address);
        }

        translation.DraftSource = TranslationSource.Machine;
        translation.DraftSourceVersion = job.SourceVersion;
        translation.DraftStatus = TranslationStatus.NeedsReview;
        translation.DraftGeneratedAt = now;
        translation.UpdatedAt = now;
        translation.DraftLastError = reviewReason ?? (generative &&
            TranslationPublicationPolicy.HasProtectedPublication(translation) ? TranslationReason.ProtectedManual : null);
        return "Succeeded";
    }

    private static void Complete(TranslationJob job, TranslationJobStatus status, DateTime now)
    {
        job.Status = status;
        job.CompletedAt = now;
        job.LastError = null;
        job.NextAttemptAt = null;
        TranslationJobLease.Clear(job);
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
