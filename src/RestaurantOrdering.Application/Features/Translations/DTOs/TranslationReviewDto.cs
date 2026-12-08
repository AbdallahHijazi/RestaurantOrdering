namespace RestaurantOrdering.Application.Features.Translations.DTOs;

public sealed record TranslationReviewDto
{
    public string? SourceLocale { get; init; }
    public string? SourceName { get; init; }
    public string? SourceDescription { get; init; }
    public string? SourceAddress { get; init; }
    public string? ParentName { get; init; }
    public string? ManagementPublicationStatus { get; init; }
    public bool CanWriteDraft { get; init; }
    public bool IsJobOnly { get; init; }
    public string State { get; init; } = string.Empty;
    public string PublicationStatus { get; init; } = string.Empty;
    public int? PublishedSourceVersion { get; init; }
    public string? PublishedSource { get; init; }
    public bool HumanApproved { get; init; }
    public bool IsProtected { get; init; }
    public bool CanStartDraft { get; init; }
    public bool RequiresApprovalGuard { get; init; }
    public string? ReasonCode { get; init; }
    public Guid TranslationId { get; init; }
    public string EntityType { get; init; } = string.Empty;
    public Guid EntityId { get; init; }
    public string EntityDisplayName { get; init; } = string.Empty;
    public string Locale { get; init; } = string.Empty;
    public string? DraftStatus { get; init; }
    public string? DraftSource { get; init; }
    public string? DraftName { get; init; }
    public string? DraftDescription { get; init; }
    public string? DraftAddress { get; init; }
    public string? PublishedName { get; init; }
    public string? PublishedDescription { get; init; }
    public string? PublishedAddress { get; init; }
    public int? DraftSourceVersion { get; init; }
    public int CurrentContentVersion { get; init; }
    public bool IsStale { get; init; }
    public bool CanApprove { get; init; }
    public bool CanRetry { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
