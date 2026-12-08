using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

internal static class TranslationContextLoader
{
    public static async Task<TranslationContext> LoadAsync(
        IApplicationDbContext context, TranslationJob job, CancellationToken cancellationToken)
    {
        var restaurant = await context.Restaurants.AsNoTracking().SingleAsync(
            item => item.Id == job.RestaurantId && !item.IsDeleted, cancellationToken);
        var restaurantName = (await PrimaryLocaleContentVersion.GetRestaurantContentAsync(
            context, restaurant, job.SourceLocaleCode, cancellationToken)).Name;

        if (job.EntityType != TranslatableEntityType.MenuItem && job.EntityType != TranslatableEntityType.MenuItemSize)
        {
            return new TranslationContext(job.EntityType, Limit(restaurantName, 150));
        }

        var itemId = job.EntityType == TranslatableEntityType.MenuItemSize
            ? await MenuItemSizeLocalization.ForRestaurant(context, job.RestaurantId)
                .Where(row => row.Id == job.EntityId && !row.IsRetired).Select(row => row.MenuItemId)
                .SingleOrDefaultAsync(cancellationToken)
            : job.EntityId;
        var item = await context.MenuItems.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == itemId && item.RestaurantId == job.RestaurantId && !item.IsDeleted, cancellationToken);
        if (item is null)
        {
            return new TranslationContext(job.EntityType, Limit(restaurantName, 150));
        }
        var category = await context.Categories.AsNoTracking().SingleOrDefaultAsync(
            category => category.Id == item.CategoryId && category.RestaurantId == job.RestaurantId && !category.IsDeleted,
            cancellationToken);
        var categoryName = category is null ? null : (await PrimaryLocaleContentVersion.GetCategoryContentAsync(
            context, category, job.SourceLocaleCode, cancellationToken)).Name;
        if (job.EntityType == TranslatableEntityType.MenuItemSize)
        {
            var (itemName, _) = await PrimaryLocaleContentVersion.GetMenuItemContentAsync(
                context, item, job.SourceLocaleCode, cancellationToken);
            return new TranslationContext(job.EntityType, Limit(restaurantName, 150), Limit(categoryName, 150),
                ParentMenuItemName: Limit(itemName, 150));
        }
        var sizes = item.UsesSizes
            ? item.Sizes?.Where(size => size.IsAvailable && !string.IsNullOrWhiteSpace(size.Name) && size.Name.Length <= 80)
                .OrderBy(size => size.DisplayOrder)
                .Take(8).Select(size => size.Name).ToArray()
            : null;
        return new TranslationContext(job.EntityType, Limit(restaurantName, 150), Limit(categoryName, 150), sizes);
    }

    private static string? Limit(string? value, int length) =>
        value is { Length: > 0 } && value.Length <= length ? value : null;
}
