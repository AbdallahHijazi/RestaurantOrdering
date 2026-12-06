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
        payments.Property(x => x.Reference).HasMaxLength(150);
        payments.Property(x => x.Currency).HasMaxLength(3);
        payments.Property(x => x.Amount).HasPrecision(19, 4);
        payments.HasIndex(x => new { x.SubscriptionId, x.Reference }).IsUnique();
        payments.HasOne<CommercialSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);

        var audit = builder.Entity<CommercialAudit>();
        audit.ToTable("CommercialAudit");
        audit.Property(x => x.Action).HasMaxLength(60);
        audit.Property(x => x.Snapshot).HasMaxLength(4000);
        audit.HasIndex(x => new { x.SubjectId, x.OccurredUtc });
    }

    private static CommercialPlan InitialPlan(string name, decimal? price, int id) => new()
    {
        Id = new Guid(id, 0, 0, new byte[8]),
        Version = new Guid(id, 0, 1, new byte[8]),
        Name = name,
        Price = price
    };
}

