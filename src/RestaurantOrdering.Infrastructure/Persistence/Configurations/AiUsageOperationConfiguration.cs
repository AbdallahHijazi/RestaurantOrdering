using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Persistence.Configurations;

internal sealed class AiUsageOperationConfiguration : IEntityTypeConfiguration<AiUsageOperation>
{
    public void Configure(EntityTypeBuilder<AiUsageOperation> builder)
    {
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(row => row.RestaurantId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TranslationJob>().WithMany()
            .HasForeignKey(row => new { row.TranslationJobId, row.RestaurantId })
            .HasPrincipalKey(job => new { job.Id, job.RestaurantId })
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(row => new { row.RestaurantId, row.RequestedAt });
        builder.HasIndex(row => row.RequestedAt);
        builder.HasIndex(row => row.DispatchedAt).HasFilter("[DispatchedAt] IS NOT NULL");
        builder.HasIndex(row => new { row.TranslationJobId, row.AttemptNumber });
        builder.HasIndex(row => new { row.TranslationJobId, row.AttemptId });
        builder.Property(row => row.Provider).HasMaxLength(32);
        builder.Property(row => row.RequestedModel).HasMaxLength(128);
        builder.Property(row => row.ReportedModel).HasMaxLength(128);
        builder.Property(row => row.ServiceTier).HasMaxLength(24);
        builder.Property(row => row.ProviderRequestId).HasMaxLength(128);
        builder.Property(row => row.ProviderResponseId).HasMaxLength(128);
        builder.Property(row => row.PricingVersion).HasMaxLength(64);
        builder.Property(row => row.Currency).HasMaxLength(3).IsUnicode(false);
        builder.Property(row => row.EstimatedCost).HasPrecision(24, 12);
        builder.Property(row => row.InputPerMillion).HasPrecision(16, 8);
        builder.Property(row => row.CachedInputPerMillion).HasPrecision(16, 8);
        builder.Property(row => row.OutputPerMillion).HasPrecision(16, 8);
        builder.Property(row => row.CacheWrite30MinutePerMillion).HasPrecision(16, 8);
        builder.Property(row => row.CacheWrite12HourPerMillion).HasPrecision(16, 8);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_AiUsageOperations_AttemptNumber", "[AttemptNumber] >= 1");
            table.HasCheckConstraint("CK_AiUsageOperations_EstimatedCost",
                "[EstimatedCost] IS NULL OR ([EstimatedCost] >= 0 AND [PricingVersion] IS NOT NULL AND [Currency] IS NOT NULL)");
            table.HasCheckConstraint("CK_AiUsageOperations_Completion",
                "([Outcome] = 1 AND [CompletedAt] IS NULL) OR ([Outcome] <> 1 AND [CompletedAt] IS NOT NULL)");
            table.HasCheckConstraint("CK_AiUsageOperations_Dispatch",
                "([DispatchedAt] IS NULL OR [DispatchedAt] >= [RequestedAt]) AND " +
                "([CompletedAt] IS NULL OR ([DispatchedAt] IS NOT NULL AND [CompletedAt] >= [DispatchedAt]))");
        });
    }
}
