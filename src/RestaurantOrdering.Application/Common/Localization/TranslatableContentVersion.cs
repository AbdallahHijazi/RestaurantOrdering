using FluentValidation;
using FluentValidation.Results;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Localization;

internal static class TranslatableContentVersion
{
    internal static void RequireLegacySourceName(string locale, string? nameAr, string? nameEn)
    {
        if (string.IsNullOrWhiteSpace(locale == "en" ? nameEn : nameAr))
        {
            throw new ValidationException([new ValidationFailure(
                locale == "en" ? "NameEn" : "NameAr", "The primary-language name is required.")]);
        }
    }

    internal static async Task UpdateCategoryAsync(
        IApplicationDbContext context,
        IPublishedTranslationWriter writer,
        ITranslationJobEnqueuer enqueuer,
        Category category,
        TranslationFields arabic,
        TranslationFields english,
        CancellationToken cancellationToken)
    {
        var source = await writer.GetRestaurantDefaultLocaleAsync(category.RestaurantId, cancellationToken);
        var (currentName, currentDescription) = await PrimaryLocaleContentVersion.GetCategoryContentAsync(
            context, category, source, cancellationToken);
        var secondaryLocale = source == "ar" ? "en" : "ar";
        var (secondaryName, secondaryDescription) =
            await PrimaryLocaleContentVersion.GetCategoryContentAsync(context, category, secondaryLocale, cancellationToken);
        var sourceChanged = await ApplyLegacyEditAsync(
            source, arabic, english,
            new TranslationFields(category.NameAr ?? string.Empty, category.DescriptionAr),
            new TranslationFields(category.NameEn ?? string.Empty, category.DescriptionEn),
            (locale, value) => writer.UpsertCategoryPrimaryLocaleTranslationAsync(
                category, locale, value.Name, value.Description, isManualEdit: true, cancellationToken),
            value => PrimaryLocaleContentVersion.BumpCategoryIfPrimaryContentChanged(
                category, currentName, currentDescription, value.Name, value.Description),
            new TranslationFields(currentName ?? string.Empty, currentDescription),
            new TranslationFields(secondaryName ?? string.Empty, secondaryDescription));

        if (sourceChanged)
        {
            await enqueuer.EnqueueForEntityAsync(category.RestaurantId, TranslatableEntityType.Category,
                category.Id, category.ContentVersion, cancellationToken);
        }
    }

    internal static async Task UpdateMenuItemAsync(
        IApplicationDbContext context,
        IPublishedTranslationWriter writer,
        ITranslationJobEnqueuer enqueuer,
        MenuItem menuItem,
        TranslationFields arabic,
        TranslationFields english,
        CancellationToken cancellationToken)
    {
        var source = await writer.GetRestaurantDefaultLocaleAsync(menuItem.RestaurantId, cancellationToken);
        var (currentName, currentDescription) = await PrimaryLocaleContentVersion.GetMenuItemContentAsync(
            context, menuItem, source, cancellationToken);
        var secondaryLocale = source == "ar" ? "en" : "ar";
        var (secondaryName, secondaryDescription) =
            await PrimaryLocaleContentVersion.GetMenuItemContentAsync(context, menuItem, secondaryLocale, cancellationToken);
        var sourceChanged = await ApplyLegacyEditAsync(
            source, arabic, english,
            new TranslationFields(menuItem.NameAr ?? string.Empty, menuItem.DescriptionAr),
            new TranslationFields(menuItem.NameEn ?? string.Empty, menuItem.DescriptionEn),
            (locale, value) => writer.UpsertMenuItemPrimaryLocaleTranslationAsync(
                menuItem, locale, value.Name, value.Description, isManualEdit: true, cancellationToken),
            value => PrimaryLocaleContentVersion.BumpMenuItemIfPrimaryContentChanged(
                menuItem, currentName, currentDescription, value.Name, value.Description),
            new TranslationFields(currentName ?? string.Empty, currentDescription),
            new TranslationFields(secondaryName ?? string.Empty, secondaryDescription));

        if (sourceChanged)
        {
            await enqueuer.EnqueueForEntityAsync(menuItem.RestaurantId, TranslatableEntityType.MenuItem,
                menuItem.Id, menuItem.ContentVersion, cancellationToken);
        }
    }

    internal static async Task UpdateRestaurantAsync(
        IApplicationDbContext context,
        IPublishedTranslationWriter writer,
        ITranslationJobEnqueuer enqueuer,
        Restaurant restaurant,
        TranslationFields arabic,
        TranslationFields english,
        CancellationToken cancellationToken)
    {
        var source = await writer.GetRestaurantDefaultLocaleAsync(restaurant.Id, cancellationToken);
        var (currentName, currentDescription, currentAddress) = await PrimaryLocaleContentVersion.GetRestaurantContentAsync(
            context, restaurant, source, cancellationToken);
        var secondaryLocale = source == "ar" ? "en" : "ar";
        var (secondaryName, secondaryDescription, secondaryAddress) =
            await PrimaryLocaleContentVersion.GetRestaurantContentAsync(context, restaurant, secondaryLocale, cancellationToken);
        var sourceChanged = await ApplyLegacyEditAsync(
            source, arabic, english,
            new TranslationFields(restaurant.NameAr ?? string.Empty, restaurant.DescriptionAr, restaurant.AddressAr),
            new TranslationFields(restaurant.NameEn ?? string.Empty, restaurant.DescriptionEn, restaurant.AddressEn),
            (locale, value) => writer.UpsertRestaurantPrimaryLocaleTranslationAsync(
                restaurant, locale, value.Name, value.Description, value.Address, isManualEdit: true, cancellationToken),
            value => PrimaryLocaleContentVersion.BumpRestaurantIfPrimaryContentChanged(
                restaurant, currentName, currentDescription, currentAddress, value.Name, value.Description, value.Address),
            new TranslationFields(currentName ?? string.Empty, currentDescription, currentAddress),
            new TranslationFields(secondaryName ?? string.Empty, secondaryDescription, secondaryAddress));

        if (sourceChanged)
        {
            await enqueuer.EnqueueForEntityAsync(restaurant.Id, TranslatableEntityType.Restaurant,
                restaurant.Id, restaurant.ContentVersion, cancellationToken);
        }
    }

    private static async Task<bool> ApplyLegacyEditAsync(
        string source,
        TranslationFields arabic,
        TranslationFields english,
        TranslationFields legacyArabic,
        TranslationFields legacyEnglish,
        Func<string, TranslationFields, Task> publish,
        Func<TranslationFields, bool> bumpSource,
        TranslationFields currentSource,
        TranslationFields currentSecondary)
    {
        var fromArabic = source == "ar";
        var legacySource = fromArabic ? legacyArabic : legacyEnglish;
        var submittedSource = fromArabic ? arabic : english;
        var next = ResolveEdit(submittedSource, legacySource, currentSource);

        var secondary = fromArabic ? english : arabic;
        var legacySecondary = fromArabic ? legacyEnglish : legacyArabic;
        var changed = bumpSource(next);
        if (changed)
        {
            RequireLegacySourceName(source, fromArabic ? next.Name : null, fromArabic ? null : next.Name);
            await publish(source, next);
        }

        // A full legacy PUT often echoes existing bilingual fields. Only an explicit
        // change to that secondary payload can replace its published translation.
        var nextSecondary = ResolveEdit(secondary, legacySecondary, currentSecondary);
        if (!string.IsNullOrWhiteSpace(nextSecondary.Name) && nextSecondary != currentSecondary)
        {
            await publish(fromArabic ? "en" : "ar", nextSecondary);
        }

        return changed;
    }

    private static TranslationFields ResolveEdit(
        TranslationFields submitted, TranslationFields compatibility, TranslationFields current) => new(
            PickEdit(submitted.Name, compatibility.Name, current.Name) ?? string.Empty,
            PickEdit(submitted.Description, compatibility.Description, current.Description),
            PickEdit(submitted.Address, compatibility.Address, current.Address));

    private static string? PickEdit(string? submitted, string? legacy, string? canonical) =>
        string.Equals(Normalize(submitted), Normalize(legacy), StringComparison.Ordinal)
            ? Normalize(canonical)
            : Normalize(submitted);

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
