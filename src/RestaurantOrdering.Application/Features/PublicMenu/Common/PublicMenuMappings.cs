using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Application.Features.PublicMenu.DTOs;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.PublicMenu.Common;

public static class PublicMenuMappings
{
    internal static string? ResolveCompatibilityField(
        string? published, int? publishedSourceVersion, int contentVersion, string? legacy)
    {
        var value = publishedSourceVersion switch
        {
            null => legacy,
            var version when version == contentVersion => published,
            _ => null
        };
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public static PublicMenuItemDto ToPublicMenuItemDto(
        this MenuItem menuItem,
        string? imageUrl = null,
        MenuItemTranslation? arTranslation = null,
        MenuItemTranslation? enTranslation = null,
        PublicLocalizedContent? localizedContent = null,
        IReadOnlyList<MenuItemSize>? localizedSizes = null,
        bool exposeArabic = true,
        bool exposeEnglish = true)
    {
        localizedContent ??= new PublicLocalizedContent(
            menuItem.NameAr,
            menuItem.DescriptionAr,
            Address: null,
            ResolvedLocale: "ar",
            FallbackApplied: false);

        var pricing = menuItem.UsesSizes ? null : MenuPricing.ForItem(menuItem);
        return new PublicMenuItemDto
        {
            Id = menuItem.Id,
            CategoryId = menuItem.CategoryId,
            ImageFileId = menuItem.ImageFileId,
            ImageUrl = imageUrl,
            NameAr = !exposeArabic ? localizedContent.Name : ResolveCompatibilityField(
                arTranslation?.Name,
                arTranslation?.PublishedSourceVersion,
                menuItem.ContentVersion,
                menuItem.NameAr) ?? PublicLocaleResolver.MissingName,
            NameEn = !exposeEnglish ? null : ResolveCompatibilityField(
                enTranslation?.Name,
                enTranslation?.PublishedSourceVersion,
                menuItem.ContentVersion,
                menuItem.NameEn),
            DescriptionAr = !exposeArabic ? null : ResolveCompatibilityField(
                arTranslation?.Description,
                arTranslation?.PublishedSourceVersion,
                menuItem.ContentVersion,
                menuItem.DescriptionAr),
            DescriptionEn = !exposeEnglish ? null : ResolveCompatibilityField(
                enTranslation?.Description,
                enTranslation?.PublishedSourceVersion,
                menuItem.ContentVersion,
                menuItem.DescriptionEn),
            UsesSizes = menuItem.UsesSizes,
            Sizes = menuItem.UsesSizes ? localizedSizes ?? menuItem.Sizes : null,
            Price = menuItem.Price,
            Pricing = pricing,
            SizePrices = MenuPricing.ForSizes(menuItem),
            DiscountPrice = pricing?.Discount is not null ? pricing.FinalPrice : menuItem.DiscountPrice,
            DisplayOrder = menuItem.DisplayOrder,
            Name = localizedContent.Name,
            Description = localizedContent.Description,
            ResolvedLocale = localizedContent.ResolvedLocale,
            FallbackApplied = localizedContent.FallbackApplied
        };
    }

    public static PublicMenuCategoryDto ToPublicMenuCategoryDto(
        this Category category,
        IReadOnlyList<PublicMenuItemDto> items,
        CategoryTranslation? arTranslation = null,
        CategoryTranslation? enTranslation = null,
        PublicLocalizedContent? localizedContent = null,
        bool exposeArabic = true,
        bool exposeEnglish = true)
    {
        localizedContent ??= new PublicLocalizedContent(
            category.NameAr,
            category.DescriptionAr,
            Address: null,
            ResolvedLocale: "ar",
            FallbackApplied: false);

        return new PublicMenuCategoryDto
        {
            Id = category.Id,
            NameAr = !exposeArabic ? localizedContent.Name : ResolveCompatibilityField(
                arTranslation?.Name,
                arTranslation?.PublishedSourceVersion,
                category.ContentVersion,
                category.NameAr) ?? PublicLocaleResolver.MissingName,
            NameEn = !exposeEnglish ? null : ResolveCompatibilityField(
                enTranslation?.Name,
                enTranslation?.PublishedSourceVersion,
                category.ContentVersion,
                category.NameEn),
            DescriptionAr = !exposeArabic ? null : ResolveCompatibilityField(
                arTranslation?.Description,
                arTranslation?.PublishedSourceVersion,
                category.ContentVersion,
                category.DescriptionAr),
            DescriptionEn = !exposeEnglish ? null : ResolveCompatibilityField(
                enTranslation?.Description,
                enTranslation?.PublishedSourceVersion,
                category.ContentVersion,
                category.DescriptionEn),
            DisplayOrder = category.DisplayOrder,
            Items = items,
            Name = localizedContent.Name,
            Description = localizedContent.Description,
            ResolvedLocale = localizedContent.ResolvedLocale,
            FallbackApplied = localizedContent.FallbackApplied
        };
    }
}
