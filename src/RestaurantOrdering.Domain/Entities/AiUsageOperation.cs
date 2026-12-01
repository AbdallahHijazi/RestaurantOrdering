using RestaurantOrdering.Domain.Common;

namespace RestaurantOrdering.Domain.Entities;

public enum AiOperationCategory : byte
{
    Translation = 1,
    SemanticEvaluation
}

public enum AiOperationOutcome : byte
{
    Pending = 1,
    Succeeded,
    Rejected,
    ProviderError,
    RateLimited,
    TimedOut,
    Cancelled,
    NetworkError,
    NotDispatched
}

public enum AiUsageStatus : byte
{
    Unknown = 1,
    PartialProviderReport,
    ProviderReported
}

public enum AiTranslationDisposition : byte
{
    Published = 1,
    ReviewRequired,
    Rejected,
    Failed,
    Skipped,
    Succeeded,
    BudgetDeferred
}

public sealed class AiUsageOperation : BaseEntity
{
    public Guid RestaurantId { get; init; }
    public Guid TranslationJobId { get; init; }
    public Guid AttemptId { get; init; }
    public int AttemptNumber { get; init; }
    public AiOperationCategory Category { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string RequestedModel { get; init; } = string.Empty;
    public string? ReportedModel { get; set; }
    public string? ServiceTier { get; set; }
    public string? ProviderRequestId { get; set; }
    public string? ProviderResponseId { get; set; }
    public DateTime RequestedAt { get; init; }
    public DateTime? DispatchedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public AiOperationOutcome Outcome { get; set; } = AiOperationOutcome.Pending;
    public AiTranslationDisposition? TranslationDisposition { get; set; }
    public AiUsageStatus UsageStatus { get; set; } = AiUsageStatus.Unknown;
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? TotalTokens { get; set; }
    public int? CachedInputTokens { get; set; }
    public int? CacheWriteTokens { get; set; }
    public int? CacheWrite30MinuteTokens { get; set; }
    public int? CacheWrite12HourTokens { get; set; }
    public int? ReasoningOutputTokens { get; set; }
    public string? PricingVersion { get; set; }
    public string? Currency { get; set; }
    public decimal? InputPerMillion { get; set; }
    public decimal? CachedInputPerMillion { get; set; }
    public decimal? OutputPerMillion { get; set; }
    public decimal? CacheWrite30MinutePerMillion { get; set; }
    public decimal? CacheWrite12HourPerMillion { get; set; }
    public decimal? EstimatedCost { get; set; }
    public AiBudgetReservation? BudgetReservation { get; set; }
}
