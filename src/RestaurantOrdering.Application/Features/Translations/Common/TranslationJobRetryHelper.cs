using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Translations.Common;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal static class TranslationJobRetryHelper
{
    public static async Task RetryAsync(
        IApplicationDbContext context,
        IDateTimeService dateTimeService,
        ResolvedTranslation resolved,
        CancellationToken cancellationToken)
    {
        var settings = await context.RestaurantSettings
            .AsNoTracking()
            .SingleAsync(item => item.RestaurantId == resolved.RestaurantId, cancellationToken);

        var sourceLocale = resolved.SizeSourceLocale ?? settings.DefaultLocale;
        if (settings.DefaultLocale == resolved.LocaleCode || sourceLocale == resolved.LocaleCode ||
            (resolved.SizeSourceLocale is not null && (settings.TranslationMode == TranslationMode.ManualOnly ||
                !await context.RestaurantSupportedLocales.AnyAsync(locale => locale.RestaurantId == resolved.RestaurantId &&
                    locale.LocaleCode == resolved.LocaleCode && locale.IsEnabled && locale.Locale.IsEnabled, cancellationToken))) ||
            await context.RestaurantSupportedLocales.AnyAsync(locale => locale.RestaurantId == resolved.RestaurantId &&
                locale.LocaleCode == resolved.LocaleCode && !locale.IsEnabled, cancellationToken))
        {
            throw new ConflictException("The target language is no longer available for translation.");
        }

        var entityType = resolved.EntityType;

        var idempotencyKey = TranslationJobIdempotency.BuildKey(
            entityType,
            resolved.EntityId,
            resolved.LocaleCode,
            resolved.ContentVersion);

        var existingJob = resolved.Job ?? await context.TranslationJobs.FirstOrDefaultAsync(
            item => item.RestaurantId == resolved.RestaurantId && item.IdempotencyKey == idempotencyKey, cancellationToken);

        if (existingJob is not null)
        {
            if (existingJob.Status is TranslationJobStatus.Queued or TranslationJobStatus.Running)
            {
                return;
            }

            existingJob.SourceLocaleCode = sourceLocale;
            TranslationJobLease.Clear(existingJob);
            existingJob.Status = TranslationJobStatus.Queued;
            existingJob.AttemptCount = 0;
            existingJob.NextAttemptAt = null;
            existingJob.LastError = null;
            existingJob.CompletedAt = null;
            return;
        }

        context.TranslationJobs.Add(new TranslationJob
        {
            RestaurantId = resolved.RestaurantId,
            EntityType = entityType,
            EntityId = resolved.EntityId,
            TargetLocaleCode = resolved.LocaleCode,
            SourceLocaleCode = sourceLocale,
            SourceVersion = resolved.ContentVersion,
            Status = TranslationJobStatus.Queued,
            IdempotencyKey = idempotencyKey,
            CreatedAt = dateTimeService.UtcNow
        });
    }
}
