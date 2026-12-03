using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Identity;

namespace RestaurantOrdering.Infrastructure.Persistence.Configurations;

public sealed class MenuItemSizeLabelConfiguration : IEntityTypeConfiguration<MenuItemSizeLabel>
{
    public void Configure(EntityTypeBuilder<MenuItemSizeLabel> builder)
    {
        builder.Property(t => t.Name).HasMaxLength(150).IsRequired();
        builder.Property(t => t.SourceLocaleCode).HasMaxLength(20).IsRequired();
        builder.HasIndex(t => new { t.MenuItemId, t.SizeId }).IsUnique();
        builder.HasOne(t => t.MenuItem).WithMany().HasForeignKey(t => t.MenuItemId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(t => t.SourceLocale).WithMany().HasForeignKey(t => t.SourceLocaleCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(t => !t.MenuItem.IsDeleted);
        builder.ToTable(t => t.HasCheckConstraint("CK_MenuItemSizeLabels_ContentVersion", "[ContentVersion] >= 1"));
    }
}

public sealed class MenuItemSizeTranslationConfiguration : IEntityTypeConfiguration<MenuItemSizeTranslation>
{
    public void Configure(EntityTypeBuilder<MenuItemSizeTranslation> builder)
    {
        builder.Property(t => t.LocaleCode).HasMaxLength(20).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(150);
        builder.Property(t => t.DraftName).HasMaxLength(150);
        builder.Property(t => t.PublishedSource).HasConversion<byte>();
        builder.Property(t => t.DraftStatus).HasConversion<byte>();
        builder.Property(t => t.DraftSource).HasConversion<byte>();
        builder.Property(t => t.DraftLastError).HasMaxLength(500);
        builder.HasIndex(t => new { t.MenuItemSizeLabelId, t.LocaleCode }).IsUnique();
        builder.HasOne(t => t.SizeLabel).WithMany().HasForeignKey(t => t.MenuItemSizeLabelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(t => t.Locale).WithMany().HasForeignKey(t => t.LocaleCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(t => !t.SizeLabel.MenuItem.IsDeleted);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MenuItemSizeTranslations_LocaleCode", TranslationCheckConstraints.LocaleCodeNotEmpty);
            t.HasCheckConstraint("CK_MenuItemSizeTranslations_Name", TranslationCheckConstraints.PublishedNameNotBlank);
            t.HasCheckConstraint("CK_MenuItemSizeTranslations_PublishedSourceVersion", TranslationCheckConstraints.PublishedSourceVersionValid);
            t.HasCheckConstraint("CK_MenuItemSizeTranslations_DraftSourceVersion", TranslationCheckConstraints.DraftSourceVersionValid);
            t.HasCheckConstraint("CK_MenuItemSizeTranslations_DraftStatus", TranslationCheckConstraints.DraftStatusNotApproved);
            t.HasCheckConstraint("CK_MenuItemSizeTranslations_DraftContent", "[DraftStatus] IS NULL OR ([DraftName] IS NOT NULL AND [DraftName] <> '')");
        });
    }
}
