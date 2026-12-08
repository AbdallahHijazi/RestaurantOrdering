namespace RestaurantOrdering.Domain.Entities;

public enum InvoiceLifecycle { Draft, Issued, Void }
public enum FinancialEntryKind { Allocation, AllocationReversal, Refund, CreditNote }

public sealed class CommercialInvoice : CommercialRecord
{
    public Guid CustomerId { get; set; }
    public Guid SubscriptionId { get; set; }
    public Guid RestaurantId { get; set; }
    public string Number { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string CustomerEmail { get; set; } = "";
    public string PlanName { get; set; } = "";
    public string Currency { get; set; } = "";
    public InvoiceLifecycle Lifecycle { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? IssuedUtc { get; set; }
    public DateOnly DueOn { get; set; }
    public decimal Total { get; set; }
    public List<CommercialInvoiceLine> Lines { get; set; } = [];
}

public sealed class CommercialInvoiceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvoiceId { get; set; }
    public int Position { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
}

public sealed class CommercialFinancialEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? InvoiceId { get; set; }
    public Guid? PaymentId { get; set; }
    public Guid? ReversesEntryId { get; set; }
    public Guid ActorId { get; set; }
    public FinancialEntryKind Kind { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime OccurredUtc { get; set; }
}

public sealed class CommercialFinancialRequest
{
    public Guid Id { get; set; }
    public Guid ActorId { get; set; }
    public Guid SubjectId { get; set; }
    public string Fingerprint { get; set; } = "";
    public DateTime OccurredUtc { get; set; }
}

public sealed class CommercialOpeningCredit
{
    public Guid PaymentId { get; set; }
    public decimal ApprovedAmount { get; set; }
    public Guid ActorId { get; set; }
    public DateTime ReviewedUtc { get; set; }
    public string EvidenceReference { get; set; } = "";
    public string Reason { get; set; } = "";
}
