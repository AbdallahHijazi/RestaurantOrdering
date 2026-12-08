namespace RestaurantOrdering.Infrastructure.Translation;

public sealed class OpenAiTranslationOptions
{
    public const string SectionName = "TranslationProvider:OpenAI";

    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 45;
    public int MaxOutputTokens { get; set; } = 1600;
    public int? AssessmentMaxOutputTokens { get; set; }
}
