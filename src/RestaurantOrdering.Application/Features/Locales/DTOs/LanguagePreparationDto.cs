namespace RestaurantOrdering.Application.Features.Locales.DTOs;

public sealed record LanguagePreparationCounts(
    int Total, int Published, int Original, int Pending, int Running, int Review,
    int Failed, int Outdated, int Missing, int SafeFallback);

public sealed record LanguagePreparationDto(
    string Code, string State, bool Enabled, bool PubliclyActive, bool SizesScanned,
    bool CanActivate, bool CanActivateWithFallback, bool CanResume, DateTime? LastScheduledAt,
    LanguagePreparationCounts? Counts);
