using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

internal static class MenuItemSizeLocalization
{
    public static IQueryable<MenuItemSizeLabel> ForRestaurant(IApplicationDbContext db, Guid restaurantId) =>
        db.MenuItemSizeLabels.Where(row => row.MenuItem.RestaurantId == restaurantId && !row.MenuItem.IsDeleted);

    public static IQueryable<MenuItemSizeLabel> Active(IApplicationDbContext db, Guid restaurantId) =>
        ForRestaurant(db, restaurantId).Where(row => !row.IsRetired && row.MenuItem.UsesSizes);

    public static async Task SynchronizeAsync(
        IApplicationDbContext db, ITranslationJobEnqueuer enqueuer, MenuItem item,
        IReadOnlyList<MenuItemSize>? previousSizes, string sourceLocale, DateTime now, CancellationToken cancellationToken)
    {
        if (!item.UsesSizes || item.Sizes is not { Count: > 0 } sizes || ReferenceEquals(sizes, previousSizes))
        {
            return;
        }

        var previous = (previousSizes ?? []).Where(size => size.Id.HasValue).ToDictionary(size => size.Id!.Value);
        var activeIds = sizes.Where(size => size.Id.HasValue).Select(size => size.Id!.Value).ToHashSet();
        var changed = sizes.Where(size => size.Id is { } id &&
            (!previous.TryGetValue(id, out var prior) || !string.Equals(prior.Name, size.Name, StringComparison.Ordinal)))
            .ToArray();
        var removed = previous.Keys.Where(id => !activeIds.Contains(id)).ToHashSet();
        var availabilityChanges = sizes.Where(size => size.Id is { } id &&
            previous.TryGetValue(id, out var prior) && prior.IsAvailable != size.IsAvailable).ToArray();
        if (changed.Length == 0 && removed.Count == 0 && availabilityChanges.Length == 0)
        {
            return;
        }

        var rows = await ForRestaurant(db, item.RestaurantId)
            .Where(row => row.MenuItemId == item.Id).ToDictionaryAsync(row => row.SizeId, cancellationToken);
        foreach (var id in removed)
        {
            if (rows.TryGetValue(id, out var row))
            {
                row.IsRetired = true;
                row.UpdatedAt = now;
            }
        }

        foreach (var size in availabilityChanges)
        {
            if (rows.TryGetValue(size.Id!.Value, out var row))
            {
                row.IsAvailable = size.IsAvailable;
            }
        }

        foreach (var size in changed)
        {
            if (!rows.TryGetValue(size.Id!.Value, out var row))
            {
                row = AddSource(db, item.Id, size, sourceLocale, now);
            }
            else
            {
                row.Name = size.Name;
                row.SourceLocaleCode = sourceLocale;
                row.ContentVersion++;
                row.IsRetired = false;
                row.UpdatedAt = now;
            }

            await EnqueueAsync(enqueuer, item.RestaurantId, row, cancellationToken);
        }
    }

    public static MenuItemSizeLabel AddSource(
        IApplicationDbContext db, Guid menuItemId, MenuItemSize size, string sourceLocale, DateTime now) =>
        db.MenuItemSizeLabels.Add(new MenuItemSizeLabel
        {
            MenuItemId = menuItemId,
            SizeId = size.Id!.Value,
            Name = size.Name,
            SourceLocaleCode = sourceLocale,
            IsAvailable = size.IsAvailable,
            CreatedAt = now
        }).Entity;

    public static Task EnqueueAsync(
        ITranslationJobEnqueuer enqueuer, Guid restaurantId, MenuItemSizeLabel source, CancellationToken cancellationToken) =>
        enqueuer.EnqueueForEntityAsync(
            restaurantId, TranslatableEntityType.MenuItemSize, source.Id, source.ContentVersion, cancellationToken);
}
