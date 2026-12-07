using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public static class PlatformAiRoleProvisioning
{
    public static async Task<bool> GrantAsync(IServiceProvider services, string targetId, string role)
        => await GrantAsync(services, targetId, role, finance: false);

    public static async Task<bool> GrantFinanceAsync(IServiceProvider services, string targetId, string role)
        => await GrantAsync(services, targetId, role, finance: true);

    private static async Task<bool> GrantAsync(IServiceProvider services, string targetId, string role, bool finance)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(PlatformAiRoleProvisioning));
        var validRole = finance ? PlatformAccess.IsFinanceRole(role) :
            role is PlatformAccess.AiObserver or PlatformAccess.AiBudgetOperator or PlatformAccess.AiSettlementOperator;
        if (!services.GetRequiredService<IOptions<PlatformJwtOptions>>().Value.Enabled ||
            !Guid.TryParse(targetId, out var id) || !validRole)
        {
            logger.LogWarning("Platform role grant rejected. Supply an existing account ID and a role valid for this command.");
            return false;
        }

        var db = services.GetRequiredService<PlatformIdentityDbContext>();
        var users = services.GetRequiredService<UserManager<PlatformUser>>();
        var roles = services.GetRequiredService<RoleManager<PlatformRole>>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await users.FindByIdAsync(id.ToString());
        if (user is not { IsActive: true } ||
            (role == PlatformAccess.AiBudgetOperator && await users.IsInRoleAsync(user, PlatformAccess.AiSettlementOperator)) ||
            (role == PlatformAccess.AiSettlementOperator && await users.IsInRoleAsync(user, PlatformAccess.AiBudgetOperator)))
        {
            logger.LogWarning("Platform role grant rejected for account {AccountId}.", id);
            return false;
        }

        if (!await roles.RoleExistsAsync(role) && !(await roles.CreateAsync(new PlatformRole { Name = role })).Succeeded)
            return false;
        if (!await users.IsInRoleAsync(user, role) && !(await users.AddToRoleAsync(user, role)).Succeeded)
            return false;

        await transaction.CommitAsync();
        logger.LogInformation("Platform role {Role} assigned to {AccountId} through the offline operator command.", role, id);
        return true;
    }
}
