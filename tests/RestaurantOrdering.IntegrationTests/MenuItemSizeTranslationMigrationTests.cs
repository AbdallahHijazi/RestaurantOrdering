using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class MenuItemSizeTranslationMigrationTests
{
    private const string ConnectionVariable = "RESTAURANT_PHASE3B_MIGRATION_TEST_SQLSERVER";

    [FreshMenuSizeSqlServerFact]
    public async Task AdditiveMigrationPreservesExistingJsonSizesAndEnforcesUniqueLabels()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable));
        Assert.Equal("lpc:localhost", connection.DataSource);
        Assert.StartsWith("RestaurantOrdering_TranslationPhase1_Verification_Phase3B_Migration_", connection.InitialCatalog);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
        var original = new[] { new MenuItemSize(Guid.NewGuid(), "Original size", 6m, true, 1) };
        Guid itemId;
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.False(await db.Database.CanConnectAsync(), "the migration test requires a fresh database");
            var releases = db.Database.GetMigrations().ToArray();
            var target = Array.FindIndex(releases, name => name.EndsWith("_AddMenuItemSizeTranslations", StringComparison.Ordinal));
            Assert.True(target > 0);
            await db.GetService<IMigrator>().MigrateAsync(releases[target - 1]);

            var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "migration-size-owner" };
            var tenant = new Restaurant { OwnerId = owner.Id, Slug = "migration-size-test", NameAr = "Restaurant" };
            var category = new Category { RestaurantId = tenant.Id, NameAr = "Category" };
            var item = new MenuItem { RestaurantId = tenant.Id, CategoryId = category.Id, NameAr = "Item", UsesSizes = true, Sizes = original };
            db.Users.Add(owner);
            db.Restaurants.Add(tenant);
            db.Categories.Add(category);
            db.MenuItems.Add(item);
            await db.SaveChangesAsync();
            itemId = item.Id;
            await db.GetService<IMigrator>().MigrateAsync(releases[target]);
        }

        Guid sourceId;
        await using (var db = new ApplicationDbContext(options))
        {
            var item = await db.MenuItems.SingleAsync(row => row.Id == itemId);
            Assert.Equal(original, item.Sizes);
            Assert.Empty(await db.MenuItemSizeLabels.ToListAsync());
            foreach (var code in new[] { "ar", "en" })
            {
                if (!await db.LocaleDefinitions.AnyAsync(row => row.Code == code))
                {
                    db.LocaleDefinitions.Add(new LocaleDefinition { Code = code, DisplayName = code, NativeName = code });
                }
            }
            var source = new MenuItemSizeLabel { MenuItemId = itemId, SizeId = original[0].Id!.Value,
                SourceLocaleCode = "ar", Name = original[0].Name, IsAvailable = true };
            db.MenuItemSizeLabels.Add(source);
            db.MenuItemSizeTranslations.Add(new MenuItemSizeTranslation { MenuItemSizeLabelId = source.Id, LocaleCode = "en", Name = "Translated" });
            await db.SaveChangesAsync();
            sourceId = source.Id;
            db.MenuItemSizeLabels.Add(new MenuItemSizeLabel { MenuItemId = itemId, SizeId = source.SizeId,
                SourceLocaleCode = "ar", Name = "Duplicate" });
            await AssertUniqueConstraintAsync(db);
        }

        await using (var db = new ApplicationDbContext(options))
        {
            db.MenuItemSizeTranslations.Add(new MenuItemSizeTranslation { MenuItemSizeLabelId = sourceId, LocaleCode = "en", Name = "Duplicate" });
            await AssertUniqueConstraintAsync(db);
        }
    }

    private static async Task AssertUniqueConstraintAsync(ApplicationDbContext db)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains(Assert.IsType<SqlException>(error.InnerException).Number, new[] { 2601, 2627 });
    }

    public sealed class FreshMenuSizeSqlServerFactAttribute : FactAttribute
    {
        public FreshMenuSizeSqlServerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
            {
                Skip = "A fresh, dedicated SQL Server migration database must be provided explicitly.";
            }
        }
    }
}
