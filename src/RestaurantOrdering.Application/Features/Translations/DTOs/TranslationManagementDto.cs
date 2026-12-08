using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.DTOs;

public enum TranslationAttention
{
    Ready = 1,
    Review,
    Failed,
    Outdated,
    Missing,
    Processing,
    Unpublished
}

public enum TranslationJobFilter
{
    Processing = 1,
    Completed,
    Failed
}

public sealed record TranslationManagementSummary(int Ready, int Review, int Failed, int Outdated);

public sealed record TranslationManagementPermissions(bool CanEdit, bool CanApprove, bool CanRetry);

public sealed record TranslationManagementItem(
    Guid? TranslationId, Guid EntityId, string EntityType, string SourceLocale, string Locale,
    string? SourceName, string? SourceDescription, string? SourceAddress, int CurrentContentVersion,
    string? TranslatedName, string Attention, string PublicationStatus, string? ReasonCode, DateTime UpdatedAt,
    string? ParentName = null);

public sealed record TranslationManagementResult(
    IReadOnlyList<TranslationManagementItem> Items, int TotalCount, int Page, int PageSize,
    TranslationManagementSummary Summary, TranslationManagementPermissions Permissions);

public sealed record TranslationManagementJob(
    Guid Id, Guid EntityId, string EntityType, string? EntityName, string SourceLocale, string TargetLocale,
    string Status, DateTime CreatedAt, DateTime? ClaimedAt, DateTime? CompletedAt, DateTime? NextAttemptAt,
    int AttemptCount, string? ReasonCode, bool CanRetry, string? ParentName = null);

public sealed record TranslationManagementJobsResult(
    IReadOnlyList<TranslationManagementJob> Items, int TotalCount, int Page, int PageSize);
