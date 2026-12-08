using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Application.Features.Translations.DTOs;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal static class TranslationManagementRead
{
    internal static IQueryable<SourceRow> Sources(
        IApplicationDbContext db, Guid restaurantId, string primary, TranslatableEntityType? type = null)
    {
        var restaurant =
            from e in db.Restaurants.AsNoTracking()
            where e.Id == restaurantId && !e.IsDeleted
            join original in db.RestaurantTranslations.Where(t => t.LocaleCode == primary)
                on e.Id equals original.RestaurantId into originals
            from original in originals.DefaultIfEmpty()
            let current = original.PublishedSourceVersion == e.ContentVersion && original.Name != null && original.Name.Trim() != ""
            select new SourceRow
            {
                Id = e.Id,
                Type = TranslatableEntityType.Restaurant,
                Version = e.ContentVersion,
                Visible = e.IsActive,
                Name = current ? original.Name : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.NameAr : primary == "en" ? e.NameEn : null,
                Description = current ? original.Description : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.DescriptionAr : primary == "en" ? e.DescriptionEn : null,
                Address = current ? original.Address : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.AddressAr : primary == "en" ? e.AddressEn : null,
                LegacyNameAr = e.NameAr,
                LegacyNameEn = e.NameEn,
                SourceLocale = null,
                ParentName = null,
                UpdatedAt = e.UpdatedAt ?? e.CreatedAt
            };

        var category =
            from e in db.Categories.AsNoTracking()
            where e.RestaurantId == restaurantId && !e.IsDeleted
            join original in db.CategoryTranslations.Where(t => t.LocaleCode == primary)
                on e.Id equals original.CategoryId into originals
            from original in originals.DefaultIfEmpty()
            let current = original.PublishedSourceVersion == e.ContentVersion && original.Name != null && original.Name.Trim() != ""
            select new SourceRow
            {
                Id = e.Id,
                Type = TranslatableEntityType.Category,
                Version = e.ContentVersion,
                Visible = e.IsActive && e.Restaurant.IsActive,
                Name = current ? original.Name : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.NameAr : primary == "en" ? e.NameEn : null,
                Description = current ? original.Description : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.DescriptionAr : primary == "en" ? e.DescriptionEn : null,
                Address = null,
                LegacyNameAr = e.NameAr,
                LegacyNameEn = e.NameEn,
                SourceLocale = null,
                ParentName = null,
                UpdatedAt = e.UpdatedAt ?? e.CreatedAt
            };

        var menuItem =
            from e in db.MenuItems.AsNoTracking()
            where e.RestaurantId == restaurantId && !e.IsDeleted
            join original in db.MenuItemTranslations.Where(t => t.LocaleCode == primary)
                on e.Id equals original.MenuItemId into originals
            from original in originals.DefaultIfEmpty()
            let current = original.PublishedSourceVersion == e.ContentVersion && original.Name != null && original.Name.Trim() != ""
            select new SourceRow
            {
                Id = e.Id,
                Type = TranslatableEntityType.MenuItem,
                Version = e.ContentVersion,
                Visible = e.IsActive && e.IsAvailable && e.Category.IsActive && e.Restaurant.IsActive,
                Name = current ? original.Name : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.NameAr : primary == "en" ? e.NameEn : null,
                Description = current ? original.Description : original.PublishedSourceVersion != null ? null :
                    primary == "ar" ? e.DescriptionAr : primary == "en" ? e.DescriptionEn : null,
                Address = null,
                LegacyNameAr = e.NameAr,
                LegacyNameEn = e.NameEn,
                SourceLocale = null,
                ParentName = null,
                UpdatedAt = e.UpdatedAt ?? e.CreatedAt
            };

        var sizes =
            from label in MenuItemSizeLocalization.Active(db, restaurantId).AsNoTracking()
            join parent in menuItem on label.MenuItemId equals parent.Id
            select new SourceRow
            {
                Id = label.Id,
                Type = TranslatableEntityType.MenuItemSize,
                Version = label.ContentVersion,
                Visible = parent.Visible && label.IsAvailable,
                Name = label.Name,
                Description = null,
                Address = null,
                LegacyNameAr = null,
                LegacyNameEn = null,
                SourceLocale = label.SourceLocaleCode,
                ParentName = parent.Name,
                UpdatedAt = label.UpdatedAt ?? label.CreatedAt
            };

        return type switch
        {
            TranslatableEntityType.Restaurant => restaurant,
            TranslatableEntityType.Category => category,
            TranslatableEntityType.MenuItem => menuItem,
            TranslatableEntityType.MenuItemSize => sizes,
            _ => restaurant.Concat(category).Concat(menuItem).Concat(sizes)
        };
    }

    internal static IQueryable<TargetRow> Targets(IApplicationDbContext db, Guid restaurantId, TranslatableEntityType? type = null)
    {
        var restaurant = db.RestaurantTranslations.AsNoTracking()
            .Where(t => t.RestaurantId == restaurantId)
            .Select(t => new TargetRow
            {
                Id = t.Id,
                EntityId = t.RestaurantId,
                Type = TranslatableEntityType.Restaurant,
                Locale = t.LocaleCode,
                Name = t.Name,
                Description = t.Description,
                Address = t.Address,
                PublishedVersion = t.PublishedSourceVersion,
                DraftName = t.DraftName,
                DraftDescription = t.DraftDescription,
                DraftAddress = t.DraftAddress,
                DraftStatus = t.DraftStatus,
                DraftSource = t.DraftSource,
                DraftVersion = t.DraftSourceVersion,
                PublishedSource = t.PublishedSource,
                HumanApproved = t.ApprovedByUserId.HasValue,
                Reason = t.DraftLastError,
                UpdatedAt = t.UpdatedAt ?? t.CreatedAt
            });

        var category = db.CategoryTranslations.AsNoTracking()
            .Where(t => t.Category.RestaurantId == restaurantId)
            .Select(t => new TargetRow
            {
                Id = t.Id,
                EntityId = t.CategoryId,
                Type = TranslatableEntityType.Category,
                Locale = t.LocaleCode,
                Name = t.Name,
                Description = t.Description,
                Address = null,
                PublishedVersion = t.PublishedSourceVersion,
                DraftName = t.DraftName,
                DraftDescription = t.DraftDescription,
                DraftAddress = null,
                DraftStatus = t.DraftStatus,
                DraftSource = t.DraftSource,
                DraftVersion = t.DraftSourceVersion,
                PublishedSource = t.PublishedSource,
                HumanApproved = t.ApprovedByUserId.HasValue,
                Reason = t.DraftLastError,
                UpdatedAt = t.UpdatedAt ?? t.CreatedAt
            });

        var menuItem = db.MenuItemTranslations.AsNoTracking()
            .Where(t => t.MenuItem.RestaurantId == restaurantId)
            .Select(t => new TargetRow
            {
                Id = t.Id,
                EntityId = t.MenuItemId,
                Type = TranslatableEntityType.MenuItem,
                Locale = t.LocaleCode,
                Name = t.Name,
                Description = t.Description,
                Address = null,
                PublishedVersion = t.PublishedSourceVersion,
                DraftName = t.DraftName,
                DraftDescription = t.DraftDescription,
                DraftAddress = null,
                DraftStatus = t.DraftStatus,
                DraftSource = t.DraftSource,
                DraftVersion = t.DraftSourceVersion,
                PublishedSource = t.PublishedSource,
                HumanApproved = t.ApprovedByUserId.HasValue,
                Reason = t.DraftLastError,
                UpdatedAt = t.UpdatedAt ?? t.CreatedAt
            });

        var sizes = db.MenuItemSizeTranslations.AsNoTracking()
            .Where(t => t.SizeLabel.MenuItem.RestaurantId == restaurantId)
            .Select(t => new TargetRow
            {
                Id = t.Id,
                EntityId = t.MenuItemSizeLabelId,
                Type = TranslatableEntityType.MenuItemSize,
                Locale = t.LocaleCode,
                Name = t.Name,
                Description = null,
                Address = null,
                PublishedVersion = t.PublishedSourceVersion,
                DraftName = t.DraftName,
                DraftDescription = null,
                DraftAddress = null,
                DraftStatus = t.DraftStatus,
                DraftSource = t.DraftSource,
                DraftVersion = t.DraftSourceVersion,
                PublishedSource = t.PublishedSource,
                HumanApproved = t.ApprovedByUserId.HasValue,
                Reason = t.DraftLastError,
                UpdatedAt = t.UpdatedAt ?? t.CreatedAt
            });

        return type switch
        {
            TranslatableEntityType.Restaurant => restaurant,
            TranslatableEntityType.Category => category,
            TranslatableEntityType.MenuItem => menuItem,
            TranslatableEntityType.MenuItemSize => sizes,
            _ => restaurant.Concat(category).Concat(menuItem).Concat(sizes)
        };
    }

    internal static IQueryable<ManagementRow> Rows(
        IApplicationDbContext db, Guid restaurantId, string primary, bool includeInactiveTargets,
        TranslatableEntityType? type = null)
    {
        var sources = Sources(db, restaurantId, primary, type);
        var targets = Targets(db, restaurantId, type);
        var enabledLocales = db.RestaurantSupportedLocales.Where(l =>
            l.RestaurantId == restaurantId && l.IsEnabled && l.Locale.IsEnabled);
        var jobs = db.TranslationJobs.AsNoTracking().Where(j => j.RestaurantId == restaurantId);

        return
            from source in sources
            from locale in db.LocaleDefinitions.AsNoTracking()
            where locale.Code != primary && locale.Code != source.SourceLocale
            let enabled = enabledLocales.Any(l => l.LocaleCode == locale.Code)
            let isPublic = enabledLocales.Any(l => l.LocaleCode == locale.Code && l.IsPubliclyActive)
            let managesCoverage = enabledLocales.Any(l => l.LocaleCode == locale.Code && l.PreparationStartedAt != null)
            join target in targets on new { source.Type, EntityId = source.Id, Locale = locale.Code }
                equals new { target.Type, target.EntityId, target.Locale } into targetRecords
            from target in targetRecords.DefaultIfEmpty()
            // Select a single job per logical translation and source version, including legacy queues.
            from job in jobs.Where(j => j.EntityType == source.Type && j.EntityId == source.Id &&
                    j.TargetLocaleCode == locale.Code && j.SourceVersion == source.Version)
                .OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Id).Take(1).DefaultIfEmpty()
            where enabled || (includeInactiveTargets && ((Guid?)target.Id != null || job != null))
            let named = target.Name != null && target.Name.Trim() != ""
            let current = named && target.PublishedVersion == source.Version
            let incomplete = current && managesCoverage &&
                (source.Description != null && source.Description.Trim() != "" &&
                    (target.Description == null || target.Description.Trim() == "") ||
                 source.Address != null && source.Address.Trim() != "" &&
                    (target.Address == null || target.Address.Trim() == ""))
            let historical = named && target.PublishedVersion != null && target.PublishedVersion != source.Version
            let compatible = target.PublishedVersion == null &&
                (locale.Code == "ar" && source.LegacyNameAr != null && source.LegacyNameAr.Trim() != "" ||
                 locale.Code == "en" && source.LegacyNameEn != null && source.LegacyNameEn.Trim() != "")
            let processing = job != null && (job.Status == TranslationJobStatus.Running ||
                job.Status == TranslationJobStatus.Queued)
            let review = target.DraftStatus == TranslationStatus.NeedsReview
            let staleDraft = target.DraftStatus != null && target.DraftVersion != null && target.DraftVersion != source.Version
            let manualResolution = review && !staleDraft && target.DraftVersion == source.Version &&
                    (target.DraftSource == TranslationSource.Manual || target.DraftSource == TranslationSource.ManualOverride) ||
                current && (target.HumanApproved || target.PublishedSource == TranslationSource.Manual ||
                    target.PublishedSource == TranslationSource.Original)
            let failed = job != null && job.Status == TranslationJobStatus.Failed && !manualResolution ||
                target.DraftStatus == TranslationStatus.Failed && !staleDraft && !processing && !manualResolution
            select new ManagementRow
            {
                Source = source,
                Target = target,
                Locale = locale,
                TranslationId = (Guid?)target.Id ?? (job != null && (job.Status == TranslationJobStatus.Failed || processing)
                    ? (Guid?)job.Id : null),
                Reason = failed && job != null && job.Status == TranslationJobStatus.Failed ? job.LastError : target.Reason,
                Attention = failed ? TranslationAttention.Failed :
                    review && !staleDraft || incomplete ? TranslationAttention.Review :
                    staleDraft && !processing || historical && !processing ? TranslationAttention.Outdated :
                    processing || target.DraftStatus == TranslationStatus.Pending && !staleDraft ? TranslationAttention.Processing :
                    current && source.Visible && enabled ? TranslationAttention.Ready :
                    !current && !compatible && source.Visible && source.Name != null ? TranslationAttention.Missing :
                    TranslationAttention.Unpublished,
                Publication = historical ? "Outdated" :
                    !source.Visible ? "Hidden" :
                    !enabled ? "Unavailable" :
                    !isPublic ? "PreparingLanguage" :
                    current ? "Current" :
                    compatible ? "Compatibility" : "Unpublished",
                UpdatedAt = job != null && (job.CompletedAt ?? job.CreatedAt) > ((DateTime?)target.UpdatedAt ?? source.UpdatedAt)
                    ? job.CompletedAt ?? job.CreatedAt : (DateTime?)target.UpdatedAt ?? source.UpdatedAt
            };
    }

    internal sealed class SourceRow
    {
        public Guid Id { get; init; }
        public TranslatableEntityType Type { get; init; }
        public int Version { get; init; }
        public bool Visible { get; init; }
        public string? Name { get; init; }
        public string? Description { get; init; }
        public string? Address { get; init; }
        public string? LegacyNameAr { get; init; }
        public string? LegacyNameEn { get; init; }
        public string? SourceLocale { get; init; }
        public string? ParentName { get; init; }
        public DateTime UpdatedAt { get; init; }
    }

    internal sealed class ManagementRow
    {
        public SourceRow Source { get; init; } = null!;
        public TargetRow? Target { get; init; }
        public LocaleDefinition Locale { get; init; } = null!;
        public Guid? TranslationId { get; init; }
        public string? Reason { get; init; }
        public TranslationAttention Attention { get; init; }
        public string Publication { get; init; } = string.Empty;
        public DateTime UpdatedAt { get; init; }
    }

    internal sealed class TargetRow
    {
        public Guid? Id { get; init; }
        public Guid EntityId { get; init; }
        public TranslatableEntityType Type { get; init; }
        public string Locale { get; init; } = string.Empty;
        public string? Name { get; init; }
        public string? Description { get; init; }
        public string? Address { get; init; }
        public int? PublishedVersion { get; init; }
        public string? DraftName { get; init; }
        public string? DraftDescription { get; init; }
        public string? DraftAddress { get; init; }
        public TranslationStatus? DraftStatus { get; init; }
        public TranslationSource? DraftSource { get; init; }
        public int? DraftVersion { get; init; }
        public TranslationSource? PublishedSource { get; init; }
        public bool HumanApproved { get; init; }
        public string? Reason { get; init; }
        public DateTime? UpdatedAt { get; init; }
    }
}
