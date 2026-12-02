using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed class PlatformUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
}

public sealed class PlatformRole : IdentityRole<Guid>;

public sealed class PlatformSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string RefreshHash { get; set; } = null!;
    public string AccessVersion { get; set; } = null!;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}

public sealed class PlatformConsumedRefresh
{
    public string Hash { get; set; } = null!;
    public Guid SessionId { get; set; }
}

public sealed class PlatformBootstrap
{
    public int Id { get; set; }
}

public sealed class PlatformIdentityDbContext(DbContextOptions<PlatformIdentityDbContext> options)
    : IdentityDbContext<PlatformUser, PlatformRole, Guid>(options)
{
    public const string Schema = "platform";
    public DbSet<PlatformSession> Sessions => Set<PlatformSession>();
    public DbSet<PlatformConsumedRefresh> ConsumedRefreshTokens => Set<PlatformConsumedRefresh>();
    public DbSet<PlatformBootstrap> Bootstrap => Set<PlatformBootstrap>();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var changedMembers = ChangeTracker.Entries<IdentityUserRole<Guid>>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Deleted)
            .Select(entry => entry.Entity.UserId).Distinct().ToArray();
        foreach (var id in changedMembers)
        {
            var user = await Users.FindAsync([id], cancellationToken);
            if (user is not null)
                user.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        foreach (var entry in ChangeTracker.Entries<PlatformUser>().Where(entry => entry.State == EntityState.Modified))
        {
            var active = entry.Property(user => user.IsActive);
            if (active.OriginalValue != active.CurrentValue)
                entry.Entity.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);
        builder.Entity<PlatformSession>(entity =>
        {
            entity.ToTable("Sessions");
            entity.Property(session => session.RefreshHash).HasMaxLength(64).IsUnicode(false);
            entity.HasIndex(session => session.RefreshHash).IsUnique();
            entity.Property(session => session.AccessVersion).HasMaxLength(64).IsUnicode(false);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(session => session.UserId);
        });
        builder.Entity<PlatformConsumedRefresh>(entity =>
        {
            entity.ToTable("ConsumedRefreshTokens");
            entity.HasKey(token => token.Hash);
            entity.Property(token => token.Hash).HasMaxLength(64).IsUnicode(false);
            entity.HasOne<PlatformSession>().WithMany().HasForeignKey(token => token.SessionId);
        });
        builder.Entity<PlatformBootstrap>(entity =>
        {
            entity.ToTable("Bootstrap", table => table.HasCheckConstraint("CK_PlatformBootstrap_Singleton", "Id = 1"));
            entity.Property(marker => marker.Id).ValueGeneratedNever();
        });
    }
}
