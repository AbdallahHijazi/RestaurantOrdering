namespace RestaurantOrdering.Domain.Entities;

public enum SubscriptionState { Draft, Trial, Active, Suspended, Cancelled }
public enum BillingCycle { Monthly = 1, Annual }

public abstract class CommercialRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Version { get; set; } = Guid.NewGuid();
}

public sealed class CommercialCustomer : CommercialRecord
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class CommercialRestaurant : CommercialRecord
{
    public Guid RestaurantId { get; set; }
    public Guid CustomerId { get; set; }
    public bool Enabled { get; set; } = true;
    public Restaurant Restaurant { get; set; } = null!;
    public CommercialCustomer Customer { get; set; } = null!;
}

public sealed class CommercialPlan : CommercialRecord
{
    public string Name { get; set; } = "";
    public string DescriptionAr { get; set; } = "";
    public string DescriptionEn { get; set; } = "";
    public decimal? Price { get; set; }
    public string Currency { get; set; } = "USD";
    public BillingCycle Cycle { get; set; } = BillingCycle.Monthly;
    public bool Available { get; set; } = true;
    public bool OnlineOrders { get; set; } = true;
    public bool AiTranslation { get; set; } = true;
    public int? MonthlyAiOperations { get; set; }
}

public sealed class CommercialSubscription : CommercialRecord
{
    public Guid RestaurantId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid PlanId { get; set; }
    public string PlanName { get; set; } = "";
    public decimal Price { get; set; }
    public string Currency { get; set; } = "";
    public BillingCycle Cycle { get; set; }
    public bool OnlineOrders { get; set; }
    public bool AiTranslation { get; set; }
    public int? MonthlyAiOperations { get; set; }
    public SubscriptionState State { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsBefore { get; set; }
    public bool Covers(DateOnly day) => State is SubscriptionState.Active or SubscriptionState.Trial &&
        StartsOn <= day && day < EndsBefore;
}

public sealed class CommercialPayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Version { get; set; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public string Reference { get; set; } = "";
    public string? Method { get; set; }
    public string? InternalNote { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public DateOnly PaidOn { get; set; }
    public Guid ActorId { get; set; }
}

public sealed class CommercialAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubjectId { get; set; }
    public Guid ActorId { get; set; }
    public DateTime OccurredUtc { get; set; }
    public string Action { get; set; } = "";
    public string Snapshot { get; set; } = "";
}

