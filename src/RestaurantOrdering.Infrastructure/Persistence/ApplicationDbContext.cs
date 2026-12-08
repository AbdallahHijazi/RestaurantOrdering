using System.Data;
using Microsoft.Data.SqlClient;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Identity;

namespace RestaurantOrdering.Infrastructure.Persistence;

public class ApplicationDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>, IApplicationDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Restaurant> Restaurants => Set<Restaurant>();
    public DbSet<RestaurantSettings> RestaurantSettings => Set<RestaurantSettings>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<MediaFile> MediaFiles => Set<MediaFile>();
    public DbSet<QrCode> QrCodes => Set<QrCode>();
    public DbSet<RestaurantTable> RestaurantTables => Set<RestaurantTable>();
    public DbSet<LocaleDefinition> LocaleDefinitions => Set<LocaleDefinition>();
    public DbSet<RestaurantSupportedLocale> RestaurantSupportedLocales => Set<RestaurantSupportedLocale>();
    public DbSet<RestaurantTranslation> RestaurantTranslations => Set<RestaurantTranslation>();
    public DbSet<CategoryTranslation> CategoryTranslations => Set<CategoryTranslation>();
    public DbSet<MenuItemTranslation> MenuItemTranslations => Set<MenuItemTranslation>();
    public DbSet<MenuItemSizeLabel> MenuItemSizeLabels => Set<MenuItemSizeLabel>();
    public DbSet<MenuItemSizeTranslation> MenuItemSizeTranslations => Set<MenuItemSizeTranslation>();
    public DbSet<TranslationJob> TranslationJobs => Set<TranslationJob>();
    public DbSet<AiUsageOperation> AiUsageOperations => Set<AiUsageOperation>();
    public DbSet<AiBudgetPolicy> AiBudgetPolicies => Set<AiBudgetPolicy>();
    public DbSet<AiBudgetReservation> AiBudgetReservations => Set<AiBudgetReservation>();
    public DbSet<AiBudgetEvent> AiBudgetEvents => Set<AiBudgetEvent>();
    public DbSet<TranslationAuditLog> TranslationAuditLogs => Set<TranslationAuditLog>();
    public DbSet<RestaurantUserPermissionGrant> RestaurantUserPermissionGrants => Set<RestaurantUserPermissionGrant>();

    public async Task<T> ExecuteTranslationWriteAsync<T>(Func<Task<T>> write, CancellationToken cancellationToken)
    {
        if (!Database.IsRelational() || Database.CurrentTransaction is not null)
        {
            return await write();
        }

        try
        {
            await using var transaction = await Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var result = await write();
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (Exception exception) when (IsTranslationWriteConflict(exception))
        {
            throw new ConflictException("Translation content changed concurrently. Reload and try again.");
        }
    }

    private static bool IsTranslationWriteConflict(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbUpdateConcurrencyException or SqlException { Number: 1205 })
            {
                return true;
            }
        }

        return false;
    }

    public async Task<bool> LockTranslationJobAsync(
        TranslationJob job, DateTime utcNow, CancellationToken cancellationToken)
    {
        var eligible = TranslationJobs.Where(current => current.Id == job.Id && current.Status == job.Status &&
            (job.WorkerId == null
                ? current.WorkerId == null
                : current.WorkerId == job.WorkerId && current.ClaimedAt == job.ClaimedAt &&
                  current.LeaseExpiresAt == job.LeaseExpiresAt && current.LeaseExpiresAt > utcNow));

        if (!Database.IsRelational())
        {
            return await eligible.AnyAsync(cancellationToken);
        }

        if (job.WorkerId is not null && Database.IsSqlServer())
        {
            eligible = eligible.Where(current => current.LeaseExpiresAt > DateTime.UtcNow);
        }

        // This guarded write keeps the job row locked until draft and job changes commit together.
        return (await eligible.ExecuteUpdateAsync(
            update => update.SetProperty(current => current.Status, current => current.Status),
            cancellationToken)) == 1;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        CommercialModel.Configure(modelBuilder);
        SupportDomainModel.Configure(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}
