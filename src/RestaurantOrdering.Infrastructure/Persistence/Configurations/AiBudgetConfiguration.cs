using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Persistence.Configurations;

internal sealed class AiBudgetConfiguration :
    IEntityTypeConfiguration<AiBudgetPolicy>, IEntityTypeConfiguration<AiBudgetReservation>, IEntityTypeConfiguration<AiBudgetEvent>
{
    private const string FirstDayOfMonth = "SUBSTRING(CAST([Period] AS char(10)), 9, 2) = '01'";

    public void Configure(EntityTypeBuilder<AiBudgetPolicy> builder)
    {
        builder.HasIndex(row => new { row.Scope, row.RestaurantId, row.Period }).IsUnique().HasFilter(null);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Currency).HasMaxLength(3).IsUnicode(false);
        builder.Property(row => row.SpendingLimit).HasPrecision(24, 12);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_AiBudgetPolicies_Scope", "([Scope] = 3 AND [RestaurantId] IS NOT NULL) OR ([Scope] IN (1, 2) AND [RestaurantId] IS NULL)");
            table.HasCheckConstraint("CK_AiBudgetPolicies_Period", FirstDayOfMonth);
            table.HasCheckConstraint("CK_AiBudgetPolicies_Limits",
                "([Mode] = 1 AND [SpendingLimit] IS NOT NULL AND [SpendingLimit] >= 0 OR [Mode] IN (2, 3, 4) AND [SpendingLimit] IS NULL) AND " +
                "([TokenLimit] IS NULL OR [TokenLimit] >= 0) AND ([OperationLimit] IS NULL OR [OperationLimit] >= 0)");
        });
    }

    public void Configure(EntityTypeBuilder<AiBudgetReservation> builder)
    {
        builder.HasKey(row => row.OperationId);
        builder.HasOne(row => row.Operation).WithOne(operation => operation.BudgetReservation)
            .HasForeignKey<AiBudgetReservation>(row => row.OperationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(row => new { row.Period, row.State });
        builder.HasIndex(row => new { row.State, row.Period });
        builder.Property(row => row.AccountingCurrency).HasMaxLength(3).IsUnicode(false);
        builder.Property(row => row.PriceCurrency).HasMaxLength(3).IsUnicode(false);
        builder.Property(row => row.PriceModel).HasMaxLength(128);
        builder.Property(row => row.PriceTier).HasMaxLength(24);
        builder.Property(row => row.PriceVersion).HasMaxLength(64);
        builder.Property(row => row.DecisionCode).HasMaxLength(60);
        builder.Property(row => row.ReservedFxVersion).HasMaxLength(64);
        builder.Property(row => row.SettledFxVersion).HasMaxLength(64);
        builder.Property(row => row.SettledPricingVersion).HasMaxLength(64);
        builder.Property(row => row.SettledSourceCurrency).HasMaxLength(3).IsUnicode(false);
        builder.Property(row => row.ReservedFxRate).HasPrecision(20, 10);
        builder.Property(row => row.SettledFxRate).HasPrecision(20, 10);
        builder.Property(row => row.SettledSourceCost).HasPrecision(24, 12);
        builder.Property(row => row.ReservedAmount).HasPrecision(24, 12);
        builder.Property(row => row.ConsumedAmount).HasPrecision(24, 12);
        builder.Property(row => row.OverrunAmount).HasPrecision(24, 12);
        builder.Property(row => row.InputRate).HasPrecision(16, 8);
        builder.Property(row => row.CachedRate).HasPrecision(16, 8);
        builder.Property(row => row.OutputRate).HasPrecision(16, 8);
        builder.Property(row => row.Write30MinuteRate).HasPrecision(16, 8);
        builder.Property(row => row.Write12HourRate).HasPrecision(16, 8);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_AiBudgetReservations_Period", FirstDayOfMonth);
            table.HasCheckConstraint("CK_AiBudgetReservations_State",
                "[State] IN (1, 2, 3, 4, 5) AND ([State] <> 3 OR [ConsumedAmount] IS NOT NULL)");
            table.HasCheckConstraint("CK_AiBudgetReservations_Amounts",
                "([ReservedAmount] IS NULL OR [ReservedAmount] >= 0) AND ([ConsumedAmount] IS NULL OR [ConsumedAmount] >= 0) AND " +
                "([ReservedTokens] IS NULL OR [ReservedTokens] >= 0) AND ([ConsumedTokens] IS NULL OR [ConsumedTokens] >= 0) AND " +
                "([OverrunAmount] IS NULL OR [OverrunAmount] >= 0) AND ([OverrunTokens] IS NULL OR [OverrunTokens] >= 0)");
            table.HasCheckConstraint("CK_AiBudgetReservations_SourceCost",
                "([SettledSourceCost] IS NULL AND [SettledSourceCurrency] IS NULL AND [SettledPricingVersion] IS NULL) OR " +
                "([SettledSourceCost] IS NOT NULL AND [SettledSourceCost] >= 0 AND [SettledSourceCurrency] IS NOT NULL AND [SettledPricingVersion] IS NOT NULL)");
        });
    }

    public void Configure(EntityTypeBuilder<AiBudgetEvent> builder)
    {
        builder.HasIndex(row => row.EventKey).IsUnique();
        builder.HasIndex(row => new { row.Period, row.OccurredAt });
        builder.HasIndex(row => new { row.OccurredAt, row.Id });
        builder.Property(row => row.EventKey).HasMaxLength(140).IsUnicode(false);
        builder.Property(row => row.Reason).HasMaxLength(500);
        builder.Property(row => row.Details).HasMaxLength(2000);
    }
}
