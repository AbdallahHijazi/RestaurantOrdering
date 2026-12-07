using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RestaurantOrdering.Application.Common.Security;

namespace RestaurantOrdering.Infrastructure.Persistence.Seed;

public sealed class ApplicationRoleInitializer
{
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly ApplicationDbContext _db;
    private readonly ILogger<ApplicationRoleInitializer> _logger;

    public ApplicationRoleInitializer(
        RoleManager<IdentityRole<Guid>> roleManager,
        ApplicationDbContext db,
        ILogger<ApplicationRoleInitializer> logger)
    {
        _roleManager = roleManager;
        _db = db;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_db.Database.IsSqlServer())
        {
            await CreateMissingRolesAsync(cancellationToken);
            return;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        await _db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'RestaurantOrdering.ApplicationRoles',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @result < 0 THROW 51002, 'Application role initialization lock could not be acquired.', 1;
            """, cancellationToken);
        await CreateMissingRolesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task CreateMissingRolesAsync(CancellationToken cancellationToken)
    {
        foreach (var roleName in ApplicationRoles.All)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await _roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var createResult = await _roleManager.CreateAsync(new IdentityRole<Guid>
            {
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant()
            });

            if (!createResult.Succeeded)
            {
                var errors = string.Join("; ", createResult.Errors.Select(error => error.Description));
                throw new InvalidOperationException($"Failed to create application role '{roleName}': {errors}");
            }

            _logger.LogInformation("Created application role {RoleName}.", roleName);
        }
    }
}
