using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Logging;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed class PlatformOwnerBootstrapper(
    PlatformIdentityDbContext db,
    UserManager<PlatformUser> users,
    RoleManager<PlatformRole> roles,
    ILogger<PlatformOwnerBootstrapper> logger)
{
    public async Task<bool> CreateAsync(string email, string password, CancellationToken ct = default)
    {
        using var audit = logger.BeginScope(new Dictionary<string, object> { ["PlatformCorrelationId"] = Guid.NewGuid() });
        if (string.IsNullOrWhiteSpace(email) || email.Length > 256 || !System.Net.Mail.MailAddress.TryCreate(email, out var address)
            || !address.Address.Equals(email, StringComparison.OrdinalIgnoreCase)
            || password.Length is < 16 or > 256)
        {
            logger.LogWarning("Platform owner bootstrap rejected invalid input.");
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Bootstrap.AnyAsync(ct) || await db.Users.AnyAsync(ct))
        {
            logger.LogWarning("Platform owner bootstrap rejected because initialization exists or platform accounts already exist.");
            return false;
        }

        try
        {
            db.Bootstrap.Add(new PlatformBootstrap { Id = 1 });
            await db.SaveChangesAsync(ct);

            foreach (var role in PlatformAccess.Roles)
            {
                if (!await roles.RoleExistsAsync(role) &&
                    !(await roles.CreateAsync(new PlatformRole { Name = role })).Succeeded)
                {
                    logger.LogWarning("Platform owner bootstrap could not initialize roles.");
                    return false;
                }
            }

            var owner = new PlatformUser
            {
                Id = Guid.NewGuid(), UserName = email, Email = email, LockoutEnabled = true
            };

            if (!(await users.CreateAsync(owner, password)).Succeeded ||
                !(await users.AddToRoleAsync(owner, PlatformAccess.Owner)).Succeeded)
            {
                logger.LogWarning("Platform owner bootstrap could not create the account.");
                return false;
            }

            await transaction.CommitAsync(ct);
            logger.LogInformation("Initial platform owner created with ID {PlatformUserId}.", owner.Id);
            return true;
        }
        catch (DbUpdateException)
        {
            logger.LogWarning("Platform owner bootstrap could not write initialization data.");
            return false;
        }
    }
}

public sealed class PlatformIdentityDesignTimeFactory : IDesignTimeDbContextFactory<PlatformIdentityDbContext>
{
    public PlatformIdentityDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__PlatformConnection")
            ?? throw new InvalidOperationException("Set ConnectionStrings__PlatformConnection for platform migration commands.");
        var options = new DbContextOptionsBuilder<PlatformIdentityDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformIdentityDbContext.Schema))
            .Options;
        return new PlatformIdentityDbContext(options);
    }
}
