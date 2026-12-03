namespace RestaurantOrdering.Domain.Entities;

public enum AiBudgetScope : byte { Platform = 1, RestaurantDefault, Restaurant }
public enum AiBudgetPolicyMode : byte { Limited = 1, Unlimited, Suspended, Inherit }
public enum AiBudgetReservationState : byte { Held = 1, Uncertain, Settled, Released, Blocked }
public enum AiBudgetEventKind : byte { PolicyChanged = 1, Threshold, Exhausted, Blocked, Overrun, Uncertain, Reconciled }

public sealed class AiBudgetPolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AiBudgetScope Scope { get; set; }
    public Guid? RestaurantId { get; set; }
    public DateOnly Period { get; set; }
    public AiBudgetPolicyMode Mode { get; set; }
    public string Currency { get; set; } = string.Empty;
    public decimal? SpendingLimit { get; set; }
    public long? TokenLimit { get; set; }
    public long? OperationLimit { get; set; }
}

public sealed class AiBudgetReservation
{
    public Guid OperationId { get; set; }
    public AiUsageOperation Operation { get; set; } = null!;
    public DateOnly Period { get; set; }
    public AiBudgetReservationState State { get; set; }
    public string AccountingCurrency { get; set; } = string.Empty;
    public DateTime AuthorizedAt { get; set; }
    public decimal? ReservedAmount { get; set; }
    public long? ReservedTokens { get; set; }
    public decimal? ConsumedAmount { get; set; }
    public long? ConsumedTokens { get; set; }
    public decimal? OverrunAmount { get; set; }
    public long? OverrunTokens { get; set; }
    public string? DecisionCode { get; set; }
    public string? PriceModel { get; set; }
    public string? PriceTier { get; set; }
    public string? PriceVersion { get; set; }
    public string? PriceCurrency { get; set; }
    public decimal? InputRate { get; set; }
    public decimal? CachedRate { get; set; }
    public decimal? OutputRate { get; set; }
    public decimal? Write30MinuteRate { get; set; }
    public decimal? Write12HourRate { get; set; }
    public string? ReservedFxVersion { get; set; }
    public decimal? ReservedFxRate { get; set; }
    public string? SettledFxVersion { get; set; }
    public decimal? SettledFxRate { get; set; }
    public decimal? SettledSourceCost { get; set; }
    public string? SettledSourceCurrency { get; set; }
    public string? SettledPricingVersion { get; set; }
}

public sealed class AiBudgetEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EventKey { get; set; } = string.Empty;
    public AiBudgetEventKind Kind { get; set; }
    public AiBudgetScope Scope { get; set; }
    public Guid? RestaurantId { get; set; }
    public Guid? OperationId { get; set; }
    public Guid? ActorId { get; set; }
    public DateOnly Period { get; set; }
    public DateTime OccurredAt { get; set; }
    public int? Threshold { get; set; }
    public string? Reason { get; set; }
    public string? Details { get; set; }
}
