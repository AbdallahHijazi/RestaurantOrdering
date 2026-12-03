using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Localization;

internal sealed record PublicLocaleContext(
    string DefaultLocale,
    IReadOnlyList<PublicRestaurantSupportedLocale> SupportedLocales,
    IReadOnlyDictionary<string, PublicLocaleDefinitionInfo> LocaleDefinitions,
    IReadOnlySet<string> DisabledLocales)
{
    public string PublicDefaultLocale => DisabledLocales.Contains(DefaultLocale)
        ? SupportedLocales.FirstOrDefault(locale => locale.IsEnabled && LocaleDefinitions.ContainsKey(locale.LocaleCode))?.LocaleCode ?? "und"
        : DefaultLocale;

    public bool CanExposeCompatibilityLocale(string code) => !DisabledLocales.Contains(code) &&
        (code == DefaultLocale || !SupportedLocales.Any(locale => locale.LocaleCode == code && !locale.IsEnabled));
}

internal static class PublicLocaleContextLoader
{
    public static async Task<PublicLocaleContext> LoadAsync(
        IApplicationDbContext context,
        Guid restaurantId,
        string? configuredDefaultLocale,
        CancellationToken cancellationToken)
    {
        var defaultLocale = string.IsNullOrWhiteSpace(configuredDefaultLocale)
            ? "ar"
            : configuredDefaultLocale.Trim().ToLowerInvariant();

        var supportedLocales = await context.RestaurantSupportedLocales
            .AsNoTracking()
            .Where(item => item.RestaurantId == restaurantId)
            .OrderBy(item => item.SortOrder)
            .Select(item => new PublicRestaurantSupportedLocale(
                item.LocaleCode, item.IsEnabled && item.IsPubliclyActive, item.SortOrder))
            .ToListAsync(cancellationToken);

        if (supportedLocales.Count == 0)
        {
            supportedLocales =
            [
                new PublicRestaurantSupportedLocale("ar", true, 1),
                new PublicRestaurantSupportedLocale("en", true, 2)
            ];
        }

        var definitions = await context.LocaleDefinitions
            .AsNoTracking()
            .Select(item => new { item.Code, item.Direction, item.IsEnabled })
            .ToListAsync(cancellationToken);
        var localeDefinitions = definitions.Where(item => item.IsEnabled)
            .ToDictionary(
                item => item.Code,
                item => new PublicLocaleDefinitionInfo(
                    item.Code,
                    item.Direction == TextDirection.Rtl ? "rtl" : "ltr"));
        var disabledLocales = definitions.Where(item => !item.IsEnabled).Select(item => item.Code).ToHashSet();

        return new PublicLocaleContext(defaultLocale, supportedLocales, localeDefinitions, disabledLocales);
    }
}
