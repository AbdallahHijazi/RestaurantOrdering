namespace RestaurantOrdering.Domain.Entities;

public enum SupportTicketStatus { Open, InProgress, WaitingForCustomer, WaitingForSupport, Resolved, Closed }
public enum SupportPriority { Low, Normal, High, Urgent }

public sealed class SupportCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int? FirstResponseMinutes { get; set; }
    public int? ResolutionMinutes { get; set; }
}

public sealed class SupportTicket
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Version { get; set; } = Guid.NewGuid();
    public Guid CustomerId { get; set; }
    public Guid? RestaurantId { get; set; }
    public Guid CategoryId { get; set; }
    public Guid CreatedBy { get; set; }
    public bool CreatedByPlatform { get; set; }
    public Guid? AssigneeId { get; set; }
    public string Title { get; set; } = "";
    public SupportPriority Priority { get; set; } = SupportPriority.Normal;
    public SupportTicketStatus Status { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public DateTime? FirstResponseUtc { get; set; }
    public DateTime? ResolvedUtc { get; set; }
    public DateTime? ClosedUtc { get; set; }
    public DateTime? WaitingSinceUtc { get; set; }
    public long WaitingSeconds { get; set; }
}

public sealed class SupportTicketEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public Guid ActorId { get; set; }
    public bool PlatformActor { get; set; }
    public bool Internal { get; set; }
    public string Event { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime OccurredUtc { get; set; }
}

public sealed class SupportAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public Guid ActorId { get; set; }
    public string FileName { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public DateTime CreatedUtc { get; set; }
}
