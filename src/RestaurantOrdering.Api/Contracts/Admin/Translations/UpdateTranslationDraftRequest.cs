namespace RestaurantOrdering.Api.Contracts.Admin.Translations;

public sealed class UpdateTranslationDraftRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? Address { get; init; }
    public int? ConfirmSourceVersion { get; init; }
    public DateTime? ExpectedUpdatedAt { get; init; }
    public bool StartFromPublication { get; init; }
    public bool ReviewCurrentSource { get; init; }
    public string? ExpectedSourceLocale { get; init; }
}
