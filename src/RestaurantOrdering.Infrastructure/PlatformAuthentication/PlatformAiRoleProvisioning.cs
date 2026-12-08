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
        => await GrantAsync(services, targetId, role,
            role is PlatformAccess.AiObserver or PlatformAccess.AiBudgetOperator or PlatformAccess.AiSettlementOperator);

    public static async Task<bool> GrantFinanceAsync(IServiceProvider services, string targetId, string role)
        => await GrantAsync(services, targetId, role, PlatformAccess.IsFinanceRole(role));

    public static Task<bool> GrantTeamAsync(IServiceProvider services, string targetId, string role)
        => GrantAsync(services, targetId, role, role is PlatformAccess.TeamOperator or PlatformAccess.TeamReader or
            PlatformAccess.NotificationReader or PlatformAccess.SupportAgent or PlatformAccess.SupportManager or
            PlatformAccess.DomainOperator or PlatformAccess.DomainPublisher);

    private static async Task<bool> GrantAsync(IServiceProvider services, string targetId, string role, bool validRole)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(PlatformAiRoleProvisioning));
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
        var profile = user is null ? null : await services.GetRequiredService<PlatformTeam>().Profile(user);
        if (user is not { IsActive: true } ||
            (role == PlatformAccess.AiBudgetOperator && profile?.Permissions.Contains(PlatformAccess.ReconcileAiOperations) == true) ||
            (role == PlatformAccess.AiSettlementOperator && profile?.Permissions.Contains(PlatformAccess.WriteRestaurantAiBudget) == true))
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
