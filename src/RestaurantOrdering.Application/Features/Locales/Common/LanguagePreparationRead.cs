using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Features.Locales.DTOs;
using RestaurantOrdering.Application.Features.Translations.Common;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Locales.Common;

internal static class LanguagePreparationRead
{
    internal static IQueryable<CoverageRow> Coverage(IApplicationDbContext db, Guid tenant, string primary, string target)
    {
        var sources = TranslationManagementRead.Sources(db, tenant, primary);
        var targets = TranslationManagementRead.Targets(db, tenant).Where(row => row.Locale == target);
        var jobs = db.TranslationJobs.AsNoTracking().Where(row => row.RestaurantId == tenant && row.TargetLocaleCode == target);
        return from source in sources
            where source.Visible || source.Type == TranslatableEntityType.Restaurant
            join translation in targets on new { source.Type, EntityId = source.Id } equals
                new { translation.Type, translation.EntityId } into translations
            from translation in translations.DefaultIfEmpty()
            from job in jobs.Where(row => row.EntityType == source.Type && row.EntityId == source.Id &&
                    row.SourceVersion == source.Version)
                .OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).Take(1).DefaultIfEmpty()
            let original = source.SourceLocale == target
            let validSource = source.Name != null && source.Name.Trim() != ""
            let currentName = translation.Name != null && translation.Name.Trim() != "" && translation.PublishedVersion == source.Version
            let complete = currentName && (source.Description == null || source.Description.Trim() == "" ||
                    translation.Description != null && translation.Description.Trim() != "") &&
                (source.Address == null || source.Address.Trim() == "" || translation.Address != null && translation.Address.Trim() != "")
            let protectedDraft = translation.DraftSource == TranslationSource.Manual || translation.DraftSource == TranslationSource.ManualOverride
            let review = translation.DraftStatus == TranslationStatus.NeedsReview &&
                (translation.DraftVersion == source.Version || protectedDraft)
            let queued = job != null && job.Status == TranslationJobStatus.Queued
            let running = job != null && job.Status == TranslationJobStatus.Running
            select new CoverageRow
            {
                EntityId = source.Id,
                Type = source.Type,
                Version = source.Version,
                SourceLocale = source.SourceLocale ?? primary,
                JobId = job == null ? null : (Guid?)job.Id,
                JobSourceLocale = job == null ? null : job.SourceLocaleCode,
                JobStatus = job == null ? null : (TranslationJobStatus?)job.Status,
                JobCompletedAt = job == null ? null : job.CompletedAt,
                SafeFallback = validSource,
                Status = original && validSource ? CoverageStatus.Original :
                    complete && validSource ? CoverageStatus.Published :
                    queued ? CoverageStatus.Pending : running ? CoverageStatus.Running :
                    review || currentName ? CoverageStatus.Review :
                    job != null && job.Status == TranslationJobStatus.Failed ? CoverageStatus.Failed :
                    translation.PublishedVersion != null || translation.DraftVersion != null && translation.DraftVersion != source.Version
                        ? CoverageStatus.Outdated : CoverageStatus.Missing
            };
    }

    internal static async Task<Readiness> ReadAsync(
        IApplicationDbContext db, Guid tenant, string primary, string target, bool sizesScanned,
        bool automatic, DateTime? retryAt, CancellationToken cancellationToken)
    {
        var rows = await Coverage(db, tenant, primary, target)
            .GroupBy(row => new
            {
                row.Status, row.SafeFallback, IsProfile = row.Type == TranslatableEntityType.Restaurant,
                Unscheduled = row.SafeFallback &&
                    (row.Status == CoverageStatus.Missing || row.Status == CoverageStatus.Outdated || row.Status == CoverageStatus.Failed) &&
                    (row.JobId == null || row.JobSourceLocale != row.SourceLocale ||
                        retryAt != null && row.JobCompletedAt != null && row.JobCompletedAt < retryAt)
            })
            .Select(group => new { group.Key.Status, group.Key.SafeFallback, group.Key.IsProfile, group.Key.Unscheduled, Count = group.Count() })
            .ToListAsync(cancellationToken);
        int Count(CoverageStatus status) => rows.Where(row => row.Status == status).Sum(row => row.Count);
        var counts = new LanguagePreparationCounts(rows.Sum(row => row.Count), Count(CoverageStatus.Published),
            Count(CoverageStatus.Original), Count(CoverageStatus.Pending), Count(CoverageStatus.Running),
            Count(CoverageStatus.Review), Count(CoverageStatus.Failed), Count(CoverageStatus.Outdated),
            Count(CoverageStatus.Missing), rows.Where(row => row.SafeFallback &&
                row.Status != CoverageStatus.Published && row.Status != CoverageStatus.Original).Sum(row => row.Count));

        var localizedProfile = rows.Any(row => row.IsProfile && row.Status == CoverageStatus.Published);
        var unresolved = counts.Total - counts.Published - counts.Original;
        var ready = sizesScanned && localizedProfile && counts.Pending == 0 && counts.Running == 0;
        var unscheduled = rows.Any(row => row.Unscheduled);
        return new(counts, ready && unresolved == 0,
            ready && automatic && !unscheduled && unresolved > 0 && unresolved == counts.SafeFallback, unscheduled);
    }

    internal sealed record Readiness(
        LanguagePreparationCounts Counts, bool CanActivate, bool CanActivateWithFallback, bool HasUnscheduledWork);

    internal enum CoverageStatus { Published, Original, Pending, Running, Review, Failed, Outdated, Missing }

    internal sealed class CoverageRow
    {
        public Guid EntityId { get; init; }
        public TranslatableEntityType Type { get; init; }
        public int Version { get; init; }
        public string SourceLocale { get; init; } = string.Empty;
        public Guid? JobId { get; init; }
        public string? JobSourceLocale { get; init; }
        public TranslationJobStatus? JobStatus { get; init; }
        public DateTime? JobCompletedAt { get; init; }
        public bool SafeFallback { get; init; }
        public CoverageStatus Status { get; init; }
    }
}
