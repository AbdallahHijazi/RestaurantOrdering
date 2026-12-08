using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.Translation;

namespace RestaurantOrdering.Infrastructure.Commercial;

public sealed class CommercialAccess(ApplicationDbContext db, IConfiguration configuration, IDateTimeService clock) : ICommercialAccess
{
    public async Task EnsureNewOrdersAsync(Guid restaurantId, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Commercial:Enabled")) return;
        var permission = await ReadAsync(db, restaurantId, DateOnly.FromDateTime(clock.UtcNow), ct);
        if (!permission.Orders)
            throw new ForbiddenException("New orders are unavailable for this restaurant.");
    }

    public async Task<bool> OwnerSessionIsCurrentAsync(Guid userId, Guid restaurantId, string? version, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Commercial:Enabled")) return true;
        if (!await db.Set<CommercialRestaurant>().AnyAsync(x => x.RestaurantId == restaurantId, ct)) return true;
        var owner = await db.Users.AsNoTracking()
            .Where(x => x.Id == userId && x.RestaurantId == restaurantId && x.IsActive && !x.IsDeleted)
            .Select(x => x.SecurityStamp).SingleOrDefaultAsync(ct);
        return owner is not null && string.Equals(version, CredentialVersion(owner), StringComparison.Ordinal);
    }

    public static string? CredentialVersion(string? stamp) => stamp is null ? null :
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stamp)));

    internal static async Task<bool> AllowsAiAsync(ApplicationDbContext db, Guid restaurantId, DateTime now, CancellationToken ct,
        bool requireCommercialEnrollment = false)
    {
        var access = await ReadAsync(db, restaurantId, DateOnly.FromDateTime(now), ct, allowLegacy: !requireCommercialEnrollment);
        if (!access.Ai) return false;
        if (access.MonthlyAiOperations is not int cap) return true;
        var month = AiBudgetMath.Month(now);
        var start = AiBudgetMath.Start(month);
        var end = AiBudgetMath.Start(month.AddMonths(1));
        var used = await db.AiUsageOperations.CountAsync(x => x.RestaurantId == restaurantId &&
            x.DispatchedAt >= start && x.DispatchedAt < end, ct);
        return used < cap;
    }

    private static async Task<Access> ReadAsync(ApplicationDbContext db, Guid restaurantId, DateOnly today, CancellationToken ct, bool allowLegacy = true)
    {
        var managed = await ManagedRestaurantEnabled(db, restaurantId, ct);
        if (managed is null) return new(allowLegacy, allowLegacy, null);
        if (!managed.Value) return new(false, false, null);
        var subscription = await db.Set<CommercialSubscription>().AsNoTracking().SingleOrDefaultAsync(x => x.RestaurantId == restaurantId, ct);
        return subscription is not null && subscription.Covers(today)
            ? new(subscription.OnlineOrders, subscription.AiTranslation, subscription.MonthlyAiOperations)
            : new(false, false, null);
    }

    internal static Task<bool?> ManagedRestaurantEnabled(ApplicationDbContext db, Guid restaurantId, CancellationToken ct) =>
        db.Set<CommercialRestaurant>().AsNoTracking().Where(x => x.RestaurantId == restaurantId)
            .Select(x => (bool?)(x.Enabled && x.Customer.Active && x.Restaurant.IsActive)).SingleOrDefaultAsync(ct);

    private sealed record Access(bool Orders, bool Ai, int? MonthlyAiOperations);
}

