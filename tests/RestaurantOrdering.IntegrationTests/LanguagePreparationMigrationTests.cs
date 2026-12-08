using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Application.Features.PublicMenu.Queries.GetPublicMenuBySlug;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class LanguagePreparationMigrationTests
{
    private const string ConnectionVariable = "RESTAURANT_PHASE3C_MIGRATION_TEST_SQLSERVER";

    [LanguagePreparationSqlFact]
    public async Task UpgradeKeepsPreviouslyEnabledLocalesAndTheirTranslations()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable));
        Assert.Equal("lpc:localhost", connection.DataSource);
        Assert.StartsWith("RestaurantOrdering_TranslationPhase1_Verification_Phase3C_Migration_", connection.InitialCatalog);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
        Guid restaurantId;
        var reviewerId = Guid.NewGuid();
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.False(await db.Database.CanConnectAsync(), "Use a fresh dedicated migration database.");
            await db.GetService<IMigrator>().MigrateAsync("20261126195508_AddMenuItemSizeTranslations");
            var user = new ApplicationUser { Id = reviewerId, UserName = "old-language-owner" };
            var restaurant = new Restaurant { OwnerId = user.Id, NameAr = "مطعم", Slug = "old-language-test" };
            db.Users.Add(user);
            db.Restaurants.Add(restaurant);
            db.RestaurantSettings.Add(new RestaurantSettings { RestaurantId = restaurant.Id, DefaultLocale = "ar" });
            db.RestaurantTranslations.Add(new RestaurantTranslation
            {
                RestaurantId = restaurant.Id, LocaleCode = "en", Name = "Previously published",
                PublishedSourceVersion = 1, PublishedSource = TranslationSource.Manual, ApprovedByUserId = reviewerId,
                DraftName = "Pending owner revision", DraftSource = TranslationSource.Manual,
                DraftSourceVersion = 1, DraftStatus = TranslationStatus.NeedsReview
            });
            await db.SaveChangesAsync();
            restaurantId = restaurant.Id;

            foreach (var (locale, enabled) in new[] { ("ar", true), ("en", true), ("de", false) })
            {
                var id = Guid.NewGuid();
                var stamp = DateTime.UtcNow;
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [RestaurantSupportedLocales] ([Id], [RestaurantId], [LocaleCode], [IsEnabled], [SortOrder], [CreatedAt])
                    VALUES ({id}, {restaurantId}, {locale}, {enabled}, {0}, {stamp})
                    """);
            }
            await db.Database.MigrateAsync();
        }

        await using (var db = new ApplicationDbContext(options))
        {
            var locales = await db.RestaurantSupportedLocales.Where(row => row.RestaurantId == restaurantId).ToListAsync();
            Assert.Equal(new[] { "ar", "en" }, locales.Where(row => row.IsEnabled && row.IsPubliclyActive)
                .Select(row => row.LocaleCode).Order().ToArray());
            var disabled = Assert.Single(locales, row => row.LocaleCode == "de");
            Assert.False(disabled.IsEnabled);
            var menuHandler = new GetPublicMenuBySlugQueryHandler(db, new PublicLocaleResolver());
            var menu = await menuHandler.Handle(new("old-language-test", "de"), CancellationToken.None);
            Assert.Equal("ar", menu.ResolvedLocale);
            Assert.True(menu.FallbackApplied);
            Assert.Equal(new[] { "ar", "en" }, menu.SupportedLocales.Select(row => row.Code).Order().ToArray());
            Assert.All(locales, row => Assert.Null(row.PreparationStartedAt));
            Assert.All(locales, row => Assert.Null(row.PreparationNextAt));
            var publication = await db.RestaurantTranslations.SingleAsync(row =>
                row.RestaurantId == restaurantId && row.LocaleCode == "en");
            Assert.Equal("Previously published", publication.Name);
            Assert.Equal(1, publication.PublishedSourceVersion);
            Assert.Equal(TranslationSource.Manual, publication.PublishedSource);
            Assert.Equal(reviewerId, publication.ApprovedByUserId);
            Assert.Equal("Pending owner revision", publication.DraftName);
            Assert.Equal(1, publication.DraftSourceVersion);
            Assert.Equal(TranslationSource.Manual, publication.DraftSource);
            Assert.Equal(TranslationStatus.NeedsReview, publication.DraftStatus);
        }
    }

    public sealed class LanguagePreparationSqlFactAttribute : FactAttribute
    {
        public LanguagePreparationSqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
            {
                Skip = "A fresh and explicitly scoped Phase 3C SQL Server migration database is required.";
            }
        }
    }
}
