using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Locales.Common;

internal static class LanguagePreparationLifecycle
{
    internal static void Start(RestaurantSupportedLocale locale, DateTime now)
    {
        locale.IsEnabled = true;
        locale.IsPubliclyActive = false;
        locale.PreparationStartedAt = now;
        locale.PreparationNextAt = now;
        locale.PreparationLastAt = null;
        locale.PreparationRetryAt = now;
        locale.PreparationSizesScanned = false;
        locale.PreparationMenuCursor = null;
        locale.PreparationSizeCursor = null;
    }

    internal static void Disable(RestaurantSupportedLocale locale)
    {
        locale.IsEnabled = false;
        locale.IsPubliclyActive = false;
        locale.PreparationNextAt = null;
    }
}
