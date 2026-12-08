using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Persistence;

internal static class SupportDomainModel
{
    internal static async Task SaveChanges(ApplicationDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (Exception error) when (error is DbUpdateConcurrencyException ||
            error.GetBaseException() is SqlException { Number: 1205 or 2601 or 2627 })
        {
            throw new ConflictException("The record changed concurrently or conflicts with an existing record. Reload and retry.");
        }
    }

    internal static void Configure(ModelBuilder model)
    {
        var categories = model.Entity<SupportCategory>();
        categories.ToTable("SupportCategories");
        categories.Property(x => x.NameAr).HasMaxLength(120);
        categories.Property(x => x.NameEn).HasMaxLength(120);
        categories.HasIndex(x => x.NameEn).IsUnique();
        var names = new (string En, string Ar)[]
        {
            ("Technical Issues", "المشكلات التقنية"), ("Billing", "الفوترة"),
            ("Subscriptions", "الاشتراكات"), ("Menu and Orders", "القائمة والطلبات"),
            ("Account and Access", "الحساب والوصول"), ("Domains", "الدومينات"),
            ("AI and Translation", "الذكاء الاصطناعي والترجمة"), ("General Requests", "الطلبات العامة")
        };
        for (var i = 0; i < names.Length; i++)
            categories.HasData(new SupportCategory
            {
                Id = new Guid(i + 1, 0, 0, new byte[8]), NameEn = names[i].En, NameAr = names[i].Ar
            });

        var tickets = model.Entity<SupportTicket>();
        tickets.ToTable("SupportTickets");
        tickets.Property(x => x.Version).IsConcurrencyToken();
        tickets.Property(x => x.Title).HasMaxLength(200);
        tickets.HasIndex(x => new { x.RestaurantId, x.CreatedUtc });
        tickets.HasIndex(x => new { x.AssigneeId, x.Status });
        tickets.HasIndex(x => new { x.CustomerId, x.CreatedUtc });
        tickets.HasOne<CommercialCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        tickets.HasOne<Restaurant>().WithMany().HasForeignKey(x => x.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        tickets.HasOne<SupportCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);

        var entries = model.Entity<SupportTicketEntry>();
        entries.ToTable("SupportTicketEntries");
        entries.Property(x => x.Event).HasMaxLength(64);
        entries.Property(x => x.Body).HasMaxLength(6000);
        entries.HasIndex(x => new { x.TicketId, x.OccurredUtc });
        entries.HasOne<SupportTicket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);

        var attachments = model.Entity<SupportAttachment>();
        attachments.ToTable("SupportAttachments");
        attachments.Property(x => x.FileName).HasMaxLength(120);
        attachments.HasIndex(x => x.TicketId);
        attachments.HasOne<SupportTicket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);

        var domains = model.Entity<RestaurantDomain>();
        domains.ToTable("RestaurantCustomDomains");
        domains.Property(x => x.Host).IsUnicode(false).HasMaxLength(253);
        domains.Property(x => x.Version).IsConcurrencyToken();
        domains.Property(x => x.ChallengeHash).HasMaxLength(32);
        domains.HasIndex(x => x.Host).IsUnique();
        domains.HasIndex(x => x.RestaurantId);
        domains.HasIndex(x => new { x.RestaurantId, x.IsPrimary }).IsUnique().HasFilter("[IsPrimary] = 1 AND [Removed] = 0");
        domains.HasOne<Restaurant>().WithMany().HasForeignKey(x => x.RestaurantId).OnDelete(DeleteBehavior.Restrict);
    }
}
