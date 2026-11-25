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

    public TranslationJobProcessor(
        IApplicationDbContext context,
        ITranslationProvider translationProvider,
        IDateTimeService dateTimeService)
    {
        _context = context;
        _translationProvider = translationProvider;
        _dateTimeService = dateTimeService;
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
        TranslationProviderResult? result = null;
        TranslationFields? source = null;
        if (await IsCurrentSourceAsync(job, cancellationToken))
        {
            source = await LoadSourceFieldsAsync(job, cancellationToken);
            if (!string.IsNullOrWhiteSpace(source.Name))
            {
                result = await _translationProvider.TranslateAsync(
                    new TranslationProviderRequest(job.SourceLocaleCode, job.TargetLocaleCode, source, job.IdempotencyKey),
                    cancellationToken);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await _context.ExecuteTranslationWriteAsync(async () =>
        {
            var now = _dateTimeService.UtcNow;
            if (!await _context.LockTranslationJobAsync(job, now, cancellationToken))
            {
                return new TranslationJobProcessResult(job.Id, "StaleClaim");
            }

            if (result is null || !await IsCurrentSourceAsync(job, cancellationToken))
            {
                MarkSkipped(job, now);
                await _context.SaveChangesAsync(cancellationToken);
                return new TranslationJobProcessResult(job.Id, "Skipped", "Source was changed, omitted, or unavailable.");
            }

            if (result.IsSuccess && HasValidOutput(job, source!, result))
            {
                await ApplyDraftTranslationAsync(job, result.TranslatedFields!, now, cancellationToken);
                job.Status = TranslationJobStatus.Succeeded;
                job.CompletedAt = now;
                job.LastError = null;
                job.NextAttemptAt = null;
                TranslationJobLease.Clear(job);
                await _context.SaveChangesAsync(cancellationToken);
                return new TranslationJobProcessResult(job.Id, "Succeeded");
            }

            var message = result.IsSuccess ? "Translation output is incomplete or exceeds field limits." :
                result.ErrorCode switch
                {
                    "PROVIDER_UNAUTHORIZED" => "Translation provider authentication failed. Check its configuration.",
                    "PROVIDER_NOT_CONFIGURED" => "No external translation provider is configured.",
                    "PROVIDER_THROTTLED" => "Translation provider rate limit exceeded.",
                    "PROVIDER_TIMEOUT" => "Translation provider request timed out.",
                    "PROVIDER_NETWORK_ERROR" => "Translation provider could not be reached.",
                    _ => result.IsRetryable ? "Translation provider failed temporarily." :
                        "Translation provider rejected the request or returned invalid content."
                };

            TranslationJobFailure.Apply(job, now, message, !result.IsSuccess && result.IsRetryable, result.RetryAfter);
            await _context.SaveChangesAsync(cancellationToken);
            return new TranslationJobProcessResult(job.Id, "Failed", job.LastError);
        }, cancellationToken);
    }

    private async Task<bool> IsCurrentSourceAsync(TranslationJob job, CancellationToken cancellationToken)
    {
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

    private static bool HasValidOutput(TranslationJob job, TranslationFields source, TranslationProviderResult result)
    {
        var output = result.TranslatedFields;
        return output is not null && result.FailedFieldKeys.Count == 0 &&
            IsValidField(output.Name, 150, required: true) &&
            IsValidField(output.Description, 500, required: !string.IsNullOrWhiteSpace(source.Description)) &&
            (job.EntityType == TranslatableEntityType.Restaurant
                ? IsValidField(output.Address, 300, required: !string.IsNullOrWhiteSpace(source.Address))
                : string.IsNullOrWhiteSpace(output.Address));
    }

    private static bool IsValidField(string? value, int maxLength, bool required) =>
        string.IsNullOrWhiteSpace(value) ? !required : value.Trim().Length <= maxLength;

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
            default:
                return new TranslationFields(string.Empty);
        }
    }

    private async Task ApplyDraftTranslationAsync(
        TranslationJob job,
        TranslationFields translatedFields,
        DateTime now,
        CancellationToken cancellationToken)
    {
        switch (job.EntityType)
        {
            case TranslatableEntityType.Restaurant:
                await ApplyRestaurantDraftAsync(job, translatedFields, now, cancellationToken);
                break;
            case TranslatableEntityType.Category:
                await ApplyCategoryDraftAsync(job, translatedFields, now, cancellationToken);
                break;
            case TranslatableEntityType.MenuItem:
                await ApplyMenuItemDraftAsync(job, translatedFields, now, cancellationToken);
                break;
        }
    }

    private async Task ApplyRestaurantDraftAsync(
        TranslationJob job,
        TranslationFields translatedFields,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var translation = await _context.RestaurantTranslations
            .FirstOrDefaultAsync(
                item => item.RestaurantId == job.RestaurantId && item.LocaleCode == job.TargetLocaleCode,
                cancellationToken);

        if (translation is null)
        {
            translation = new RestaurantTranslation
            {
                RestaurantId = job.EntityId,
                LocaleCode = job.TargetLocaleCode,
                CreatedAt = now
            };
            _context.RestaurantTranslations.Add(translation);
        }

        if (!ShouldUpdateDraft(translation.DraftSource, translation.DraftSourceVersion, job.SourceVersion))
        {
            return;
        }

        translation.DraftName = translatedFields.Name.Trim();
        translation.DraftDescription = NormalizeOptional(translatedFields.Description);
        translation.DraftAddress = NormalizeOptional(translatedFields.Address);
        translation.DraftSource = TranslationSource.Machine;
        translation.DraftSourceVersion = job.SourceVersion;
        translation.DraftStatus = TranslationStatus.NeedsReview;
        translation.DraftGeneratedAt = now;
        translation.UpdatedAt = now;
        translation.DraftLastError = null;
    }

    private async Task ApplyCategoryDraftAsync(
        TranslationJob job,
        TranslationFields translatedFields,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var translation = await _context.CategoryTranslations
            .FirstOrDefaultAsync(
                item => item.CategoryId == job.EntityId && item.Category.RestaurantId == job.RestaurantId && item.LocaleCode == job.TargetLocaleCode,
                cancellationToken);

        if (translation is null)
        {
            translation = new CategoryTranslation
            {
                CategoryId = job.EntityId,
                LocaleCode = job.TargetLocaleCode,
                CreatedAt = now
            };
            _context.CategoryTranslations.Add(translation);
        }

        if (!ShouldUpdateDraft(translation.DraftSource, translation.DraftSourceVersion, job.SourceVersion))
        {
            return;
        }

        translation.DraftName = translatedFields.Name.Trim();
        translation.DraftDescription = NormalizeOptional(translatedFields.Description);
        translation.DraftSource = TranslationSource.Machine;
        translation.DraftSourceVersion = job.SourceVersion;
        translation.DraftStatus = TranslationStatus.NeedsReview;
        translation.DraftGeneratedAt = now;
        translation.UpdatedAt = now;
        translation.DraftLastError = null;
    }

    private async Task ApplyMenuItemDraftAsync(
        TranslationJob job,
        TranslationFields translatedFields,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var translation = await _context.MenuItemTranslations
            .FirstOrDefaultAsync(
                item => item.MenuItemId == job.EntityId && item.MenuItem.RestaurantId == job.RestaurantId && item.LocaleCode == job.TargetLocaleCode,
                cancellationToken);

        if (translation is null)
        {
            translation = new MenuItemTranslation
            {
                MenuItemId = job.EntityId,
                LocaleCode = job.TargetLocaleCode,
                CreatedAt = now
            };
            _context.MenuItemTranslations.Add(translation);
        }

        if (!ShouldUpdateDraft(translation.DraftSource, translation.DraftSourceVersion, job.SourceVersion))
        {
            return;
        }

        translation.DraftName = translatedFields.Name.Trim();
        translation.DraftDescription = NormalizeOptional(translatedFields.Description);
        translation.DraftSource = TranslationSource.Machine;
        translation.DraftSourceVersion = job.SourceVersion;
        translation.DraftStatus = TranslationStatus.NeedsReview;
        translation.DraftGeneratedAt = now;
        translation.UpdatedAt = now;
        translation.DraftLastError = null;
    }

    private static bool ShouldUpdateDraft(TranslationSource? origin, int? existingVersion, int incomingVersion) =>
        origin != TranslationSource.Manual && (existingVersion is null || incomingVersion > existingVersion);

    private static void MarkSkipped(TranslationJob job, DateTime now)
    {
        job.Status = TranslationJobStatus.Skipped;
        job.CompletedAt = now;
        job.NextAttemptAt = null;
        TranslationJobLease.Clear(job);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
