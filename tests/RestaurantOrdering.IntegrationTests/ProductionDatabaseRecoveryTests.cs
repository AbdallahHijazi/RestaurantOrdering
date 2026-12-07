using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    [LocalRecoverySqlFact]
    public async Task ProductionDatabasesUpgradeIndependentlyAndRestoreWithChecksum()
    {
        // This fixture explicitly uses Windows LocalDB. It cannot target an operating database.
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RESTAURANT_PHASE4B_TEST_SQLSERVER"));
        Assert.True(IsRecoveryLocalDb(builder.DataSource));
        const string prefix = "RestaurantOrdering_TranslationPhase1_Verification_";
        Assert.StartsWith(prefix, builder.InitialCatalog);
        var stamp = Guid.NewGuid().ToString("N")[..10];
        var restaurant = prefix + "DeployRestaurant_" + stamp;
        var platform = prefix + "DeployPlatform_" + stamp;
        var restaurantCopy = restaurant + "_Copy";
        var platformCopy = platform + "_Copy";
        var files = Directory.CreateTempSubdirectory("restaurant-deploy-test-");
        var actor = new ApplicationUser { Id = Guid.NewGuid(), UserName = "upgrade-fixture", FullName = "Isolated fixture" };
        var owner = new PlatformUser { Id = Guid.NewGuid(), UserName = "isolated-owner" };
        var restaurantId = Guid.NewGuid();

        string Connection(string database)
        {
            builder.InitialCatalog = database;
            return builder.ConnectionString;
        }

        ApplicationDbContext Restaurant(string database) => new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(Connection(database)).Options);
        PlatformIdentityDbContext Platform(string database) => new(new DbContextOptionsBuilder<PlatformIdentityDbContext>()
            .UseSqlServer(Connection(database), sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformIdentityDbContext.Schema))
            .Options);

        async Task Execute(string sql)
        {
            await using var connection = new SqlConnection(Connection("master"));
            await connection.OpenAsync(Ct);
            await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync(Ct);
        }

        async Task BackupAndRestore(string source, string target)
        {
            var escaped = files.FullName.Replace("'", "''");
            var backup = $"{escaped}/{source}.bak";
            await using var connection = new SqlConnection(Connection(source));
            await connection.OpenAsync(Ct);
            await using var command = new SqlCommand("SELECT name,type FROM sys.database_files ORDER BY file_id", connection);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            var moves = new List<string>();
            while (await reader.ReadAsync(Ct))
            {
                var logical = reader.GetString(0).Replace("'", "''");
                var extension = reader.GetByte(1) == 1 ? "ldf" : "mdf";
                moves.Add($"MOVE N'{logical}' TO N'{escaped}/{target}_{moves.Count}.{extension}'");
            }
            await reader.CloseAsync();
            Assert.Equal(2, moves.Count);
            await Execute($"BACKUP DATABASE [{source}] TO DISK=N'{backup}' WITH COPY_ONLY,CHECKSUM;");
            await Execute($"RESTORE VERIFYONLY FROM DISK=N'{backup}' WITH CHECKSUM;");
            await Execute($"RESTORE DATABASE [{target}] FROM DISK=N'{backup}' WITH CHECKSUM,{string.Join(",", moves)};");
            // Keep the full integrity check while avoiding parallel memory grants on the local test instance.
            await Execute($"DBCC CHECKDB (N'{target}') WITH NO_INFOMSGS, MAXDOP = 1;");
        }

        try
        {
            await using (var db = Restaurant(restaurant))
            {
                await db.GetService<IMigrator>().MigrateAsync("20261130191852_AddAiOperationsReportingIndex", Ct);
                db.Users.Add(actor);
                db.Restaurants.Add(new Restaurant { Id = restaurantId, OwnerId = actor.Id, Slug = "preserved-menu", NameAr = "مطعم سابق" });
                await db.SaveChangesAsync(Ct);
                await db.Database.MigrateAsync(Ct);
                Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                Assert.Equal(4, await db.Set<CommercialPlan>().CountAsync(Ct));
                Assert.Empty(await db.Set<CommercialRestaurant>().ToListAsync(Ct));
            }
            await using (var db = Platform(platform))
            {
                await db.Database.MigrateAsync(Ct);
                Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
                db.Users.Add(owner);
                await db.SaveChangesAsync(Ct);
            }

            await BackupAndRestore(restaurant, restaurantCopy);
            await BackupAndRestore(platform, platformCopy);

            await using var restoredRestaurant = Restaurant(restaurantCopy);
            await using var restoredPlatform = Platform(platformCopy);
            Assert.Equal("preserved-menu", (await restoredRestaurant.Restaurants.FindAsync([restaurantId], Ct))?.Slug);
            Assert.Equal(4, await restoredRestaurant.Set<CommercialPlan>().CountAsync(Ct));
            Assert.Equal("isolated-owner", (await restoredPlatform.Users.FindAsync([owner.Id], Ct))?.UserName);
            Assert.Empty(await restoredRestaurant.Database.GetPendingMigrationsAsync(Ct));
            Assert.Empty(await restoredPlatform.Database.GetPendingMigrationsAsync(Ct));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            foreach (var database in new[] { restaurantCopy, platformCopy, restaurant, platform })
            {
                await Execute($"IF DB_ID(N'{database}') IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END;");
            }
        }
    }

    public sealed class LocalRecoverySqlFactAttribute : FactAttribute
    {
        public LocalRecoverySqlFactAttribute()
        {
            var connection = Environment.GetEnvironmentVariable("RESTAURANT_PHASE4B_TEST_SQLSERVER");
            if (string.IsNullOrWhiteSpace(connection) ||
                !IsRecoveryLocalDb(new SqlConnectionStringBuilder(connection).DataSource))
                Skip = "Requires the isolated Windows LocalDB recovery fixture.";
        }
    }

    private static bool IsRecoveryLocalDb(string instance) =>
        instance is @"(localdb)\MSSQLLocalDB" or @"(localdb)\RestaurantOrderingRecoveryTest";
}
