namespace RestaurantOrdering.Application.Common.Translation;

public sealed record TranslationProviderResult(
    bool IsSuccess,
    TranslationFields? TranslatedFields,
    IReadOnlyList<string> FailedFieldKeys,
    string? ErrorCode,
    string? ErrorMessage,
    bool IsRetryable = true,
    TimeSpan? RetryAfter = null,
    TranslationAssessment? Assessment = null);
