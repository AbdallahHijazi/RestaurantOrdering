using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

public sealed record TranslationContext(
    TranslatableEntityType EntityType,
    string? RestaurantName,
    string? ParentCategoryName = null,
    IReadOnlyList<string>? SizeLabels = null,
    string? ParentMenuItemName = null);

public enum TranslationAssessmentOutcome
{
    Verified,
    NeedsReview,
    FoodSafetyRisk,
    MeaningChanged,
    Unavailable
}

public sealed record TranslationAssessment(
    TranslationAssessmentOutcome Outcome,
    bool KeepSourceName = false);
