using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using static RestaurantOrdering.Application.Features.Locales.Common.LanguagePreparationRead;

namespace RestaurantOrdering.Application.Features.Locales.Common;

internal sealed class LanguagePreparationScheduler(
    IApplicationDbContext db, IDateTimeService clock, ITranslationProvider provider, TranslationPublicationPolicy policy)
    : ILanguagePreparationScheduler
{
    internal const int BatchSize = 24;
    internal const int QueueLimit = 48;

    public Task ScheduleNextAsync(CancellationToken cancellationToken) =>
        db.ExecuteTranslationWriteAsync(async () =>
        {
            var now = clock.UtcNow;
            var locale = await db.RestaurantSupportedLocales
                .Where(row => row.IsEnabled && !row.IsPubliclyActive && row.Locale.IsEnabled &&
                    row.PreparationNextAt != null && row.PreparationNextAt <= now)
                .OrderBy(row => row.PreparationNextAt).ThenBy(row => row.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (locale is null)
            {
                return false;
            }

            var settings = await db.RestaurantSettings.AsNoTracking()
                .SingleAsync(row => row.RestaurantId == locale.RestaurantId, cancellationToken);
            if (locale.LocaleCode == settings.DefaultLocale)
            {
                locale.PreparationNextAt = null;
                await db.SaveChangesAsync(cancellationToken);
                return false;
            }
            var sizeWork = !locale.PreparationSizesScanned &&
                await ScanSizesAsync(locale, settings.DefaultLocale, now, cancellationToken);
            if (policy.Enabled && provider.UsesGenerativeValidation && settings.TranslationMode == TranslationMode.ValidatedAutoPublish)
            {
                await QueueBatchAsync(locale, settings.DefaultLocale, now, cancellationToken);
            }

            locale.PreparationLastAt = now;
            locale.PreparationNextAt = now.AddSeconds(sizeWork ? 1 : 30);
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }, cancellationToken);

    private async Task<bool> ScanSizesAsync(
        RestaurantSupportedLocale locale, string primary, DateTime now, CancellationToken cancellationToken)
    {
        // An item can have more sizes than fit in a scheduling cycle. Persist both cursor positions.
        var items = db.MenuItems.AsNoTracking().Where(row =>
            row.RestaurantId == locale.RestaurantId && !row.IsDeleted && row.Sizes != null);
        var menuCursor = locale.PreparationMenuCursor;
        var current = locale.PreparationSizeCursor is not null && menuCursor is { } currentId
            ? await items.SingleOrDefaultAsync(item => item.Id == currentId, cancellationToken) : null;
        if (current is null)
        {
            if (menuCursor is { } after)
            {
                items = items.Where(item => item.Id.CompareTo(after) > 0);
            }
            current = await items.OrderBy(item => item.Id).FirstOrDefaultAsync(cancellationToken);
            locale.PreparationSizeCursor = null;
        }

        if (current is null)
        {
            locale.PreparationSizesScanned = true;
            return false;
        }

        var sizeCursor = locale.PreparationSizeCursor;
        var batch = (current.Sizes ?? []).Where(size => size.Id is { } id &&
                (!sizeCursor.HasValue || id.CompareTo(sizeCursor.Value) > 0))
            .OrderBy(size => size.Id).Take(BatchSize + 1).ToArray();
        var ids = batch.Take(BatchSize).Select(size => size.Id!.Value).ToArray();
        var existing = await MenuItemSizeLocalization.ForRestaurant(db, locale.RestaurantId)
            .Where(row => row.MenuItemId == current.Id && ids.Contains(row.SizeId))
            .Select(row => row.SizeId).ToListAsync(cancellationToken);
        var known = existing.ToHashSet();
        foreach (var size in batch.Take(BatchSize))
        {
            if (known.Add(size.Id!.Value))
            {
                MenuItemSizeLocalization.AddSource(db, current.Id, size, primary, now);
            }
        }

        locale.PreparationMenuCursor = current.Id;
        locale.PreparationSizeCursor = batch.Length > BatchSize ? ids[^1] : null;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task QueueBatchAsync(
        RestaurantSupportedLocale locale, string primary, DateTime now, CancellationToken cancellationToken)
    {
        var jobs = db.TranslationJobs.Where(job => job.RestaurantId == locale.RestaurantId && job.TargetLocaleCode == locale.LocaleCode);
        var outstanding = await jobs.CountAsync(job =>
            job.Status == TranslationJobStatus.Queued || job.Status == TranslationJobStatus.Running, cancellationToken);
        var limit = Math.Min(BatchSize, QueueLimit - outstanding);
        if (limit <= 0)
        {
            return;
        }

        var retryAt = locale.PreparationRetryAt;
        var work = await Coverage(db, locale.RestaurantId, primary, locale.LocaleCode)
            .Where(row => row.SafeFallback &&
                (row.Status == CoverageStatus.Missing || row.Status == CoverageStatus.Outdated || row.Status == CoverageStatus.Failed) &&
                (row.JobId == null ||
                 (row.JobStatus == TranslationJobStatus.Failed || row.JobStatus == TranslationJobStatus.Skipped ||
                  row.JobStatus == TranslationJobStatus.Succeeded) &&
                 (row.JobSourceLocale != row.SourceLocale ||
                  retryAt != null && row.JobCompletedAt != null && row.JobCompletedAt < retryAt)))
            .OrderBy(row => row.Type).ThenBy(row => row.EntityId).Take(limit)
            .ToListAsync(cancellationToken);
        if (work.Count == 0)
        {
            return;
        }

        var retryIds = work.Where(row => row.JobId.HasValue).Select(row => row.JobId!.Value).ToArray();
        var retryJobs = await jobs.Where(job => retryIds.Contains(job.Id)).ToDictionaryAsync(job => job.Id, cancellationToken);
        foreach (var row in work)
        {
            if (row.JobId is { } jobId)
            {
                var job = retryJobs[jobId];
                job.SourceLocaleCode = row.SourceLocale;
                job.Status = TranslationJobStatus.Queued;
                job.AttemptCount = 0;
                job.NextAttemptAt = null;
                job.LastError = null;
                job.CompletedAt = null;
                TranslationJobLease.Clear(job);
                continue;
            }

            db.TranslationJobs.Add(new TranslationJob
            {
                RestaurantId = locale.RestaurantId, EntityType = row.Type, EntityId = row.EntityId,
                SourceLocaleCode = row.SourceLocale, TargetLocaleCode = locale.LocaleCode, SourceVersion = row.Version,
                IdempotencyKey = TranslationJobIdempotency.BuildKey(row.Type, row.EntityId, locale.LocaleCode, row.Version),
                CreatedAt = now, Status = TranslationJobStatus.Queued
            });
        }
    }
}
