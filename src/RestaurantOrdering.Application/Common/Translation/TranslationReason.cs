namespace RestaurantOrdering.Application.Common.Translation;

public static class TranslationReason
{
    public const string OutputInvalid = "VALIDATION_OUTPUT_INVALID";
    public const string UnsafeText = "VALIDATION_UNSAFE_TEXT";
    public const string LocaleMismatch = "VALIDATION_LOCALE_MISMATCH";
    public const string NumericMismatch = "VALIDATION_NUMERIC_MISMATCH";
    public const string MeasurementMismatch = "VALIDATION_MEASUREMENT_MISMATCH";
    public const string SourceUnchanged = "REVIEW_SOURCE_UNCHANGED";
    public const string FoodSafety = "REVIEW_FOOD_SAFETY";
    public const string MeaningChanged = "REVIEW_MEANING_CHANGED";
    public const string Uncertain = "REVIEW_UNCERTAIN";
    public const string AssessmentUnavailable = "REVIEW_ASSESSMENT_UNAVAILABLE";
    public const string ProtectedManual = "REVIEW_PROTECTED_MANUAL";
    public const string ProviderFailure = "PROVIDER_FAILURE";
    public const string BudgetDeferred = "AI_BUDGET_DEFERRED";

    public static bool IsBlocked(string? value) =>
        value is OutputInvalid or UnsafeText or LocaleMismatch or NumericMismatch or MeasurementMismatch;

    public static string? ReviewCode(string? value) => value switch
    {
        SourceUnchanged or FoodSafety or MeaningChanged or Uncertain or
            AssessmentUnavailable or ProtectedManual => value,
        _ => null
    };
}
