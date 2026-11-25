using RestaurantOrdering.Application.Common.Localization;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal enum TranslationReviewKind
{
    Restaurant,
    Category,
    MenuItem
}

internal sealed class ResolvedTranslation
{
    public TranslationReviewKind Kind { get; init; }
    public Guid TranslationId { get; init; }
    public Guid RestaurantId { get; init; }
    public Guid EntityId { get; init; }
    public string LocaleCode { get; init; } = string.Empty;
    public int ContentVersion { get; init; }
    public string EntityDisplayName { get; init; } = string.Empty;
    public TranslationJob? Job { get; init; }
    public RestaurantTranslation? RestaurantTranslation { get; init; }
    public CategoryTranslation? CategoryTranslation { get; init; }
    public MenuItemTranslation? MenuItemTranslation { get; init; }

    public TranslationReviewSnapshot ToSnapshot(bool hasFailedJobForCurrentVersion) =>
        Job is not null ? new TranslationReviewSnapshot
        {
            TranslationId = Job.Id,
            EntityType = Job.EntityType,
            EntityId = EntityId,
            RestaurantId = RestaurantId,
            LocaleCode = LocaleCode,
            EntityDisplayName = EntityDisplayName,
            ContentVersion = ContentVersion,
            DraftStatus = Job.Status == TranslationJobStatus.Failed ? TranslationStatus.Failed : TranslationStatus.Pending,
            UpdatedAt = Job.CompletedAt ?? Job.CreatedAt,
            HasFailedJobForCurrentVersion = Job.Status == TranslationJobStatus.Failed,
            IsJobOnly = true
        } :
        Kind switch
        {
            TranslationReviewKind.Restaurant => CreateSnapshot(
                TranslationReviewKind.Restaurant,
                RestaurantTranslation!,
                EntityId,
                RestaurantId,
                ContentVersion,
                EntityDisplayName,
                hasFailedJobForCurrentVersion),
            TranslationReviewKind.Category => CreateSnapshot(
                TranslationReviewKind.Category,
                CategoryTranslation!,
                EntityId,
                RestaurantId,
                ContentVersion,
                EntityDisplayName,
                hasFailedJobForCurrentVersion),
            TranslationReviewKind.MenuItem => CreateSnapshot(
                TranslationReviewKind.MenuItem,
                MenuItemTranslation!,
                EntityId,
                RestaurantId,
                ContentVersion,
                EntityDisplayName,
                hasFailedJobForCurrentVersion),
            _ => throw new InvalidOperationException("Unknown translation review kind.")
        };

    private static TranslationReviewSnapshot CreateSnapshot(
        TranslationReviewKind kind,
        RestaurantTranslation translation,
        Guid entityId,
        Guid restaurantId,
        int contentVersion,
        string displayName,
        bool hasFailedJob) =>
        new()
        {
            TranslationId = translation.Id,
            EntityType = TranslatableEntityType.Restaurant,
            EntityId = entityId,
            RestaurantId = restaurantId,
            LocaleCode = translation.LocaleCode,
            EntityDisplayName = displayName,
            ContentVersion = contentVersion,
            DraftStatus = translation.DraftStatus,
            DraftSource = translation.DraftSource,
            DraftName = translation.DraftName,
            DraftDescription = translation.DraftDescription,
            DraftAddress = translation.DraftAddress,
            PublishedName = translation.Name,
            PublishedDescription = translation.Description,
            PublishedAddress = translation.Address,
            DraftSourceVersion = translation.DraftSourceVersion,
            UpdatedAt = translation.UpdatedAt ?? translation.CreatedAt,
            HasFailedJobForCurrentVersion = hasFailedJob
        };

    private static TranslationReviewSnapshot CreateSnapshot(
        TranslationReviewKind kind,
        CategoryTranslation translation,
        Guid entityId,
        Guid restaurantId,
        int contentVersion,
        string displayName,
        bool hasFailedJob) =>
        new()
        {
            TranslationId = translation.Id,
            EntityType = TranslatableEntityType.Category,
            EntityId = entityId,
            RestaurantId = restaurantId,
            LocaleCode = translation.LocaleCode,
            EntityDisplayName = displayName,
            ContentVersion = contentVersion,
            DraftStatus = translation.DraftStatus,
            DraftSource = translation.DraftSource,
            DraftName = translation.DraftName,
            DraftDescription = translation.DraftDescription,
            PublishedName = translation.Name,
            PublishedDescription = translation.Description,
            DraftSourceVersion = translation.DraftSourceVersion,
            UpdatedAt = translation.UpdatedAt ?? translation.CreatedAt,
            HasFailedJobForCurrentVersion = hasFailedJob
        };

    private static TranslationReviewSnapshot CreateSnapshot(
        TranslationReviewKind kind,
        MenuItemTranslation translation,
        Guid entityId,
        Guid restaurantId,
        int contentVersion,
        string displayName,
        bool hasFailedJob) =>
        new()
        {
            TranslationId = translation.Id,
            EntityType = TranslatableEntityType.MenuItem,
            EntityId = entityId,
            RestaurantId = restaurantId,
            LocaleCode = translation.LocaleCode,
            EntityDisplayName = displayName,
            ContentVersion = contentVersion,
            DraftStatus = translation.DraftStatus,
            DraftSource = translation.DraftSource,
            DraftName = translation.DraftName,
            DraftDescription = translation.DraftDescription,
            PublishedName = translation.Name,
            PublishedDescription = translation.Description,
            DraftSourceVersion = translation.DraftSourceVersion,
            UpdatedAt = translation.UpdatedAt ?? translation.CreatedAt,
            HasFailedJobForCurrentVersion = hasFailedJob
        };
}

internal static class TranslationReviewLoader
{
    public static async Task<ResolvedTranslation> ResolveAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        Guid translationId,
        CancellationToken cancellationToken)
    {
        var primaryLocale = await GetPrimaryLocaleAsync(context, restaurantId, cancellationToken);
        var restaurantTranslation = await context.RestaurantTranslations
            .Include(item => item.Restaurant)
            .FirstOrDefaultAsync(item => item.Id == translationId, cancellationToken);

        if (restaurantTranslation is not null)
        {
            if (restaurantTranslation.RestaurantId != restaurantId || restaurantTranslation.Restaurant.IsDeleted)
            {
                throw new TranslationReviewNotFoundException();
            }

            return new ResolvedTranslation
            {
                Kind = TranslationReviewKind.Restaurant,
                TranslationId = restaurantTranslation.Id,
                RestaurantId = restaurantTranslation.RestaurantId,
                EntityId = restaurantTranslation.RestaurantId,
                LocaleCode = restaurantTranslation.LocaleCode,
                ContentVersion = restaurantTranslation.Restaurant.ContentVersion,
                EntityDisplayName = (await PrimaryLocaleContentVersion.GetRestaurantContentAsync(
                    context, restaurantTranslation.Restaurant, primaryLocale, cancellationToken)).Name ?? restaurantTranslation.Restaurant.NameAr,
                RestaurantTranslation = restaurantTranslation
            };
        }

        var categoryTranslation = await context.CategoryTranslations
            .Include(item => item.Category)
            .FirstOrDefaultAsync(item => item.Id == translationId, cancellationToken);

        if (categoryTranslation is not null)
        {
            if (categoryTranslation.Category.RestaurantId != restaurantId || categoryTranslation.Category.IsDeleted)
            {
                throw new TranslationReviewNotFoundException();
            }

            return new ResolvedTranslation
            {
                Kind = TranslationReviewKind.Category,
                TranslationId = categoryTranslation.Id,
                RestaurantId = categoryTranslation.Category.RestaurantId,
                EntityId = categoryTranslation.CategoryId,
                LocaleCode = categoryTranslation.LocaleCode,
                ContentVersion = categoryTranslation.Category.ContentVersion,
                EntityDisplayName = (await PrimaryLocaleContentVersion.GetCategoryContentAsync(
                    context, categoryTranslation.Category, primaryLocale, cancellationToken)).Name ?? categoryTranslation.Category.NameAr,
                CategoryTranslation = categoryTranslation
            };
        }

        var menuItemTranslation = await context.MenuItemTranslations
            .Include(item => item.MenuItem)
            .FirstOrDefaultAsync(item => item.Id == translationId, cancellationToken);

        if (menuItemTranslation is not null)
        {
            if (menuItemTranslation.MenuItem.RestaurantId != restaurantId || menuItemTranslation.MenuItem.IsDeleted)
            {
                throw new TranslationReviewNotFoundException();
            }

            return new ResolvedTranslation
            {
                Kind = TranslationReviewKind.MenuItem,
                TranslationId = menuItemTranslation.Id,
                RestaurantId = menuItemTranslation.MenuItem.RestaurantId,
                EntityId = menuItemTranslation.MenuItemId,
                LocaleCode = menuItemTranslation.LocaleCode,
                ContentVersion = menuItemTranslation.MenuItem.ContentVersion,
                EntityDisplayName = (await PrimaryLocaleContentVersion.GetMenuItemContentAsync(
                    context, menuItemTranslation.MenuItem, primaryLocale, cancellationToken)).Name ?? menuItemTranslation.MenuItem.NameAr,
                MenuItemTranslation = menuItemTranslation
            };
        }

        var failedJob = await context.TranslationJobs
            .Where(job => job.RestaurantId == restaurantId && job.Id == translationId &&
                          job.Status == TranslationJobStatus.Failed)
            .SingleOrDefaultAsync(cancellationToken);
        if (failedJob is not null && await ResolveJobAsync(context, failedJob, primaryLocale, cancellationToken) is { } resolved)
        {
            return resolved;
        }

        throw new TranslationReviewNotFoundException();
    }

    private static async Task<ResolvedTranslation?> ResolveJobAsync(
        IApplicationDbContext context, TranslationJob job, string primaryLocale, CancellationToken cancellationToken)
    {
        string? name;
        switch (job.EntityType)
        {
            case TranslatableEntityType.Restaurant:
                var restaurant = await context.Restaurants.AsNoTracking().SingleOrDefaultAsync(item =>
                    item.Id == job.RestaurantId && item.Id == job.EntityId && !item.IsDeleted &&
                    item.ContentVersion == job.SourceVersion, cancellationToken);
                if (restaurant is null) return null;
                name = (await PrimaryLocaleContentVersion.GetRestaurantContentAsync(
                    context, restaurant, primaryLocale, cancellationToken)).Name;
                break;
            case TranslatableEntityType.Category:
                var category = await context.Categories.AsNoTracking().SingleOrDefaultAsync(item =>
                    item.RestaurantId == job.RestaurantId && item.Id == job.EntityId && !item.IsDeleted &&
                    item.ContentVersion == job.SourceVersion, cancellationToken);
                if (category is null) return null;
                name = (await PrimaryLocaleContentVersion.GetCategoryContentAsync(
                    context, category, primaryLocale, cancellationToken)).Name;
                break;
            case TranslatableEntityType.MenuItem:
                var menuItem = await context.MenuItems.AsNoTracking().SingleOrDefaultAsync(item =>
                    item.RestaurantId == job.RestaurantId && item.Id == job.EntityId && !item.IsDeleted &&
                    item.ContentVersion == job.SourceVersion, cancellationToken);
                if (menuItem is null) return null;
                name = (await PrimaryLocaleContentVersion.GetMenuItemContentAsync(
                    context, menuItem, primaryLocale, cancellationToken)).Name;
                break;
            default:
                return null;
        }

        return new ResolvedTranslation
        {
            TranslationId = job.Id,
            RestaurantId = job.RestaurantId,
            EntityId = job.EntityId,
            LocaleCode = job.TargetLocaleCode,
            ContentVersion = job.SourceVersion,
            EntityDisplayName = name ?? string.Empty,
            Job = job
        };
    }

    public static async Task<IReadOnlyList<TranslationReviewSnapshot>> ListAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        TranslatableEntityType? entityType,
        string? locale,
        TranslationStatus? status,
        CancellationToken cancellationToken)
    {
        var snapshots = new List<TranslationReviewSnapshot>();

        if (entityType is null or TranslatableEntityType.Restaurant)
        {
            snapshots.AddRange(await LoadRestaurantSnapshotsAsync(context, restaurantId, locale, status, cancellationToken));
        }

        if (entityType is null or TranslatableEntityType.Category)
        {
            snapshots.AddRange(await LoadCategorySnapshotsAsync(context, restaurantId, locale, status, cancellationToken));
        }

        if (entityType is null or TranslatableEntityType.MenuItem)
        {
            snapshots.AddRange(await LoadMenuItemSnapshotsAsync(context, restaurantId, locale, status, cancellationToken));
        }

        if (status is null or TranslationStatus.Failed)
        {
            var primaryLocale = await GetPrimaryLocaleAsync(context, restaurantId, cancellationToken);
            var visible = snapshots.Select(item => (item.EntityType, item.EntityId, item.LocaleCode)).ToHashSet();
            var failedJobs = await context.TranslationJobs.AsNoTracking()
                .Where(job => job.RestaurantId == restaurantId && job.Status == TranslationJobStatus.Failed &&
                    (entityType == null || job.EntityType == entityType) &&
                    (locale == null || job.TargetLocaleCode == locale))
                .ToListAsync(cancellationToken);

            foreach (var job in failedJobs)
            {
                if (!visible.Contains((job.EntityType, job.EntityId, job.TargetLocaleCode)) &&
                    await ResolveJobAsync(context, job, primaryLocale, cancellationToken) is { } resolved)
                {
                    snapshots.Add(resolved.ToSnapshot(hasFailedJobForCurrentVersion: true));
                }
            }
        }

        return snapshots
            .OrderByDescending(item => item.UpdatedAt ?? DateTime.MinValue)
            .ThenBy(item => item.EntityType)
            .ThenBy(item => item.EntityDisplayName)
            .ToList();
    }

    public static async Task<bool> HasFailedJobForCurrentVersionAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        TranslatableEntityType entityType,
        Guid entityId,
        string localeCode,
        int contentVersion,
        CancellationToken cancellationToken) =>
        await context.TranslationJobs.AnyAsync(
            item => item.RestaurantId == restaurantId && item.EntityType == entityType
                    && item.EntityId == entityId
                    && item.TargetLocaleCode == localeCode
                    && item.SourceVersion == contentVersion
                    && item.Status == TranslationJobStatus.Failed,
            cancellationToken);

    private static async Task<IReadOnlyList<TranslationReviewSnapshot>> LoadRestaurantSnapshotsAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        string? locale,
        TranslationStatus? status,
        CancellationToken cancellationToken)
    {
        var primaryLocale = await GetPrimaryLocaleAsync(context, restaurantId, cancellationToken);
        var query = context.RestaurantTranslations
            .AsNoTracking()
            .Include(item => item.Restaurant)
            .Where(item => item.RestaurantId == restaurantId && !item.Restaurant.IsDeleted)
            .Where(item => item.DraftStatus != null);

        query = ApplyReviewQueueFilter(query);
        query = ApplyLocaleFilter(query, locale);
        query = ApplyStatusFilter(query, status);

        var rows = await query.ToListAsync(cancellationToken);
        var snapshots = new List<TranslationReviewSnapshot>();

        foreach (var row in rows)
        {
            var hasFailedJob = await HasFailedJobForCurrentVersionAsync(
                context,
                restaurantId,
                TranslatableEntityType.Restaurant,
                row.RestaurantId,
                row.LocaleCode,
                row.Restaurant.ContentVersion,
                cancellationToken);

            snapshots.Add(new TranslationReviewSnapshot
            {
                TranslationId = row.Id,
                EntityType = TranslatableEntityType.Restaurant,
                EntityId = row.RestaurantId,
                RestaurantId = row.RestaurantId,
                LocaleCode = row.LocaleCode,
                EntityDisplayName = (await PrimaryLocaleContentVersion.GetRestaurantContentAsync(
                    context, row.Restaurant, primaryLocale, cancellationToken)).Name ?? row.Restaurant.NameAr,
                ContentVersion = row.Restaurant.ContentVersion,
                DraftStatus = row.DraftStatus,
                DraftSource = row.DraftSource,
                DraftName = row.DraftName,
                DraftDescription = row.DraftDescription,
                DraftAddress = row.DraftAddress,
                PublishedName = row.Name,
                PublishedDescription = row.Description,
                PublishedAddress = row.Address,
                DraftSourceVersion = row.DraftSourceVersion,
                UpdatedAt = row.UpdatedAt ?? row.CreatedAt,
                HasFailedJobForCurrentVersion = hasFailedJob
            });
        }

        return snapshots;
    }

    private static async Task<IReadOnlyList<TranslationReviewSnapshot>> LoadCategorySnapshotsAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        string? locale,
        TranslationStatus? status,
        CancellationToken cancellationToken)
    {
        var primaryLocale = await GetPrimaryLocaleAsync(context, restaurantId, cancellationToken);
        var query = context.CategoryTranslations
            .AsNoTracking()
            .Include(item => item.Category)
            .Where(item => item.Category.RestaurantId == restaurantId && !item.Category.IsDeleted)
            .Where(item => item.DraftStatus != null);

        query = ApplyReviewQueueFilter(query);
        query = ApplyLocaleFilter(query, locale);
        query = ApplyStatusFilter(query, status);

        var rows = await query.ToListAsync(cancellationToken);
        var snapshots = new List<TranslationReviewSnapshot>();

        foreach (var row in rows)
        {
            var hasFailedJob = await HasFailedJobForCurrentVersionAsync(
                context,
                restaurantId,
                TranslatableEntityType.Category,
                row.CategoryId,
                row.LocaleCode,
                row.Category.ContentVersion,
                cancellationToken);

            snapshots.Add(new TranslationReviewSnapshot
            {
                TranslationId = row.Id,
                EntityType = TranslatableEntityType.Category,
                EntityId = row.CategoryId,
                RestaurantId = row.Category.RestaurantId,
                LocaleCode = row.LocaleCode,
                EntityDisplayName = (await PrimaryLocaleContentVersion.GetCategoryContentAsync(
                    context, row.Category, primaryLocale, cancellationToken)).Name ?? row.Category.NameAr,
                ContentVersion = row.Category.ContentVersion,
                DraftStatus = row.DraftStatus,
                DraftSource = row.DraftSource,
                DraftName = row.DraftName,
                DraftDescription = row.DraftDescription,
                PublishedName = row.Name,
                PublishedDescription = row.Description,
                DraftSourceVersion = row.DraftSourceVersion,
                UpdatedAt = row.UpdatedAt ?? row.CreatedAt,
                HasFailedJobForCurrentVersion = hasFailedJob
            });
        }

        return snapshots;
    }

    private static async Task<IReadOnlyList<TranslationReviewSnapshot>> LoadMenuItemSnapshotsAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        string? locale,
        TranslationStatus? status,
        CancellationToken cancellationToken)
    {
        var primaryLocale = await GetPrimaryLocaleAsync(context, restaurantId, cancellationToken);
        var query = context.MenuItemTranslations
            .AsNoTracking()
            .Include(item => item.MenuItem)
            .Where(item => item.MenuItem.RestaurantId == restaurantId && !item.MenuItem.IsDeleted)
            .Where(item => item.DraftStatus != null);

        query = ApplyReviewQueueFilter(query);
        query = ApplyLocaleFilter(query, locale);
        query = ApplyStatusFilter(query, status);

        var rows = await query.ToListAsync(cancellationToken);
        var snapshots = new List<TranslationReviewSnapshot>();

        foreach (var row in rows)
        {
            var hasFailedJob = await HasFailedJobForCurrentVersionAsync(
                context,
                restaurantId,
                TranslatableEntityType.MenuItem,
                row.MenuItemId,
                row.LocaleCode,
                row.MenuItem.ContentVersion,
                cancellationToken);

            snapshots.Add(new TranslationReviewSnapshot
            {
                TranslationId = row.Id,
                EntityType = TranslatableEntityType.MenuItem,
                EntityId = row.MenuItemId,
                RestaurantId = row.MenuItem.RestaurantId,
                LocaleCode = row.LocaleCode,
                EntityDisplayName = (await PrimaryLocaleContentVersion.GetMenuItemContentAsync(
                    context, row.MenuItem, primaryLocale, cancellationToken)).Name ?? row.MenuItem.NameAr,
                ContentVersion = row.MenuItem.ContentVersion,
                DraftStatus = row.DraftStatus,
                DraftSource = row.DraftSource,
                DraftName = row.DraftName,
                DraftDescription = row.DraftDescription,
                PublishedName = row.Name,
                PublishedDescription = row.Description,
                DraftSourceVersion = row.DraftSourceVersion,
                UpdatedAt = row.UpdatedAt ?? row.CreatedAt,
                HasFailedJobForCurrentVersion = hasFailedJob
            });
        }

        return snapshots;
    }

    private static async Task<string> GetPrimaryLocaleAsync(
        IApplicationDbContext context, Guid restaurantId, CancellationToken cancellationToken) =>
        await context.RestaurantSettings.Where(settings => settings.RestaurantId == restaurantId)
            .Select(settings => settings.DefaultLocale).SingleOrDefaultAsync(cancellationToken) ?? "ar";

    private static IQueryable<RestaurantTranslation> ApplyReviewQueueFilter(IQueryable<RestaurantTranslation> query) =>
        query.Where(item =>
            item.DraftStatus == TranslationStatus.NeedsReview
            || item.DraftStatus == TranslationStatus.Failed);

    private static IQueryable<CategoryTranslation> ApplyReviewQueueFilter(IQueryable<CategoryTranslation> query) =>
        query.Where(item =>
            item.DraftStatus == TranslationStatus.NeedsReview
            || item.DraftStatus == TranslationStatus.Failed);

    private static IQueryable<MenuItemTranslation> ApplyReviewQueueFilter(IQueryable<MenuItemTranslation> query) =>
        query.Where(item =>
            item.DraftStatus == TranslationStatus.NeedsReview
            || item.DraftStatus == TranslationStatus.Failed);

    private static IQueryable<RestaurantTranslation> ApplyLocaleFilter(
        IQueryable<RestaurantTranslation> query,
        string? locale) =>
        string.IsNullOrWhiteSpace(locale)
            ? query
            : query.Where(item => item.LocaleCode == locale.Trim());

    private static IQueryable<CategoryTranslation> ApplyLocaleFilter(
        IQueryable<CategoryTranslation> query,
        string? locale) =>
        string.IsNullOrWhiteSpace(locale)
            ? query
            : query.Where(item => item.LocaleCode == locale.Trim());

    private static IQueryable<MenuItemTranslation> ApplyLocaleFilter(
        IQueryable<MenuItemTranslation> query,
        string? locale) =>
        string.IsNullOrWhiteSpace(locale)
            ? query
            : query.Where(item => item.LocaleCode == locale.Trim());

    private static IQueryable<RestaurantTranslation> ApplyStatusFilter(
        IQueryable<RestaurantTranslation> query,
        TranslationStatus? status) =>
        status is null ? query : query.Where(item => item.DraftStatus == status);

    private static IQueryable<CategoryTranslation> ApplyStatusFilter(
        IQueryable<CategoryTranslation> query,
        TranslationStatus? status) =>
        status is null ? query : query.Where(item => item.DraftStatus == status);

    private static IQueryable<MenuItemTranslation> ApplyStatusFilter(
        IQueryable<MenuItemTranslation> query,
        TranslationStatus? status) =>
        status is null ? query : query.Where(item => item.DraftStatus == status);
}

internal sealed class TranslationReviewNotFoundException : Exception;
