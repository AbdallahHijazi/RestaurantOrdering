namespace RestaurantOrdering.Application.Common.Translation;

public sealed record TranslationProviderRequest(
    string SourceLocale,
    string TargetLocale,
    TranslationFields Fields,
    string IdempotencyKey,
    TranslationContext? Context = null,
    TranslationProviderAttempt? Attempt = null);

public sealed record TranslationProviderAttempt(
    Guid Id, Guid RestaurantId, Guid JobId, string WorkerId, DateTime ClaimedAt);
