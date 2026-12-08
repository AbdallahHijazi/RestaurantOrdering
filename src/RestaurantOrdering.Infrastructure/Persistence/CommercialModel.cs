using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Persistence;

internal static class CommercialModel
{
    internal static void Configure(ModelBuilder builder)
    {
        var customers = builder.Entity<CommercialCustomer>();
        customers.ToTable("CommercialCustomers");
        customers.Property(x => x.Version).IsConcurrencyToken();
        customers.Property(x => x.Name).HasMaxLength(150);
        customers.Property(x => x.Email).HasMaxLength(254);
        customers.Property(x => x.Phone).HasMaxLength(30);
        customers.HasIndex(x => x.Email).IsUnique();

        var restaurants = builder.Entity<CommercialRestaurant>();
        restaurants.ToTable("CommercialRestaurants");
        restaurants.Property(x => x.Version).IsConcurrencyToken();
        restaurants.HasIndex(x => x.RestaurantId).IsUnique();
        restaurants.HasOne(x => x.Restaurant).WithMany().HasForeignKey(x => x.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        restaurants.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);

        var plans = builder.Entity<CommercialPlan>();
        plans.ToTable("CommercialPlans");
        plans.Property(x => x.Version).IsConcurrencyToken();
        plans.HasIndex(x => x.Name).IsUnique();
        plans.Property(x => x.Name).HasMaxLength(100);
        plans.Property(x => x.DescriptionAr).HasMaxLength(1000);
        plans.Property(x => x.DescriptionEn).HasMaxLength(1000);
        plans.Property(x => x.Price).HasPrecision(19, 4);
        plans.Property(x => x.Currency).HasMaxLength(3);
        plans.HasData(InitialPlan("Basic", 29, 1), InitialPlan("Professional", 49, 2),
            InitialPlan("Premium", 79, 3), InitialPlan("Enterprise", null, 4));

        var subscriptions = builder.Entity<CommercialSubscription>();
        subscriptions.ToTable("CommercialSubscriptions");
        subscriptions.Property(x => x.Version).IsConcurrencyToken();
        subscriptions.Property(x => x.PlanName).HasMaxLength(100);
        subscriptions.Property(x => x.Price).HasPrecision(19, 4);
        subscriptions.Property(x => x.Currency).HasMaxLength(3);
        subscriptions.HasIndex(x => x.RestaurantId).IsUnique();
        subscriptions.HasOne<CommercialRestaurant>().WithMany().HasForeignKey(x => x.RestaurantId)
            .HasPrincipalKey(x => x.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        subscriptions.HasOne<CommercialCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        subscriptions.HasOne<CommercialPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);

        var payments = builder.Entity<CommercialPayment>();
        payments.ToTable("CommercialPayments");
        payments.Property(x => x.Version).IsConcurrencyToken();
        payments.Property(x => x.Reference).HasMaxLength(150);
        payments.Property(x => x.Method).HasMaxLength(40);
        payments.Property(x => x.InternalNote).HasMaxLength(300);
        payments.Property(x => x.Currency).HasMaxLength(3);
        payments.Property(x => x.Amount).HasPrecision(19, 4);
        payments.HasIndex(x => new { x.SubscriptionId, x.Reference }).IsUnique();
        payments.HasOne<CommercialSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);

        var audit = builder.Entity<CommercialAudit>();
        audit.ToTable("CommercialAudit");
        audit.Property(x => x.Action).HasMaxLength(60);
        audit.Property(x => x.Snapshot).HasMaxLength(4000);
        audit.HasIndex(x => new { x.SubjectId, x.OccurredUtc });
        ConfigureFinance(builder);
    }

    private static void ConfigureFinance(ModelBuilder builder)
    {
        var invoices = builder.Entity<CommercialInvoice>();
        invoices.ToTable("CommercialInvoices");
        invoices.Property(x => x.Version).IsConcurrencyToken();
        invoices.Property(x => x.Number).HasMaxLength(36);
        invoices.Property(x => x.Currency).HasMaxLength(3);
        invoices.Property(x => x.CustomerName).HasMaxLength(150);
        invoices.Property(x => x.CustomerEmail).HasMaxLength(254);
        invoices.Property(x => x.PlanName).HasMaxLength(100);
        invoices.Property(x => x.Total).HasPrecision(19, 4);
        invoices.HasIndex(x => x.Number).IsUnique();
        invoices.HasIndex(x => new { x.CustomerId, x.CreatedUtc });
        invoices.HasOne<CommercialCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        invoices.HasOne<CommercialSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        invoices.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);

        var lines = builder.Entity<CommercialInvoiceLine>();
        lines.ToTable("CommercialInvoiceLines");
        lines.Property(x => x.Description).HasMaxLength(250);
        lines.Property(x => x.Quantity).HasPrecision(19, 4);
        lines.Property(x => x.UnitPrice).HasPrecision(19, 4);
        lines.Property(x => x.Discount).HasPrecision(19, 4);
        lines.Property(x => x.TaxRate).HasPrecision(9, 4);
        lines.Property(x => x.Tax).HasPrecision(19, 4);
        lines.Property(x => x.Total).HasPrecision(19, 4);
        lines.HasIndex(x => new { x.InvoiceId, x.Position }).IsUnique();

        var entries = builder.Entity<CommercialFinancialEntry>();
        entries.ToTable("CommercialFinancialEntries", table =>
            table.HasCheckConstraint("CK_CommercialFinancialEntries_Amount", "Amount > 0"));
        entries.Property(x => x.Currency).HasMaxLength(3);
        entries.Property(x => x.Reason).HasMaxLength(300);
        entries.Property(x => x.Amount).HasPrecision(19, 4);
        entries.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        entries.HasOne<CommercialPayment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        entries.HasOne<CommercialFinancialEntry>().WithMany().HasForeignKey(x => x.ReversesEntryId).OnDelete(DeleteBehavior.Restrict);
        entries.HasIndex(x => x.ReversesEntryId).IsUnique();

        var requests = builder.Entity<CommercialFinancialRequest>();
        requests.ToTable("CommercialFinancialRequests");
        requests.Property(x => x.Id).ValueGeneratedNever();
        requests.Property(x => x.Fingerprint).HasMaxLength(64).IsFixedLength();

        var opening = builder.Entity<CommercialOpeningCredit>();
        opening.ToTable("CommercialOpeningCredits", table =>
            table.HasCheckConstraint("CK_CommercialOpeningCredits_Amount", "ApprovedAmount >= 0"));
        opening.HasKey(x => x.PaymentId);
        opening.HasOne<CommercialPayment>().WithOne().HasForeignKey<CommercialOpeningCredit>(x => x.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);
        opening.Property(x => x.ApprovedAmount).HasPrecision(19, 4);
        opening.Property(x => x.EvidenceReference).HasMaxLength(150);
        opening.Property(x => x.Reason).HasMaxLength(300);
    }

    private static CommercialPlan InitialPlan(string name, decimal? price, int id) => new()
    {
        Id = new Guid(id, 0, 0, new byte[8]),
        Version = new Guid(id, 0, 1, new byte[8]),
        Name = name,
        Price = price
    };
}

