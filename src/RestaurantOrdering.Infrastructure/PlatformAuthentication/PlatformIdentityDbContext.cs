using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed class PlatformUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
    public string? DisplayName { get; set; }
    public DateTime? LastLoginUtc { get; set; }
}

public sealed class PlatformRole : IdentityRole<Guid>
{
    public bool IsCustom { get; set; }
    public bool IsDisabled { get; set; }
    public string PermissionSet { get; set; } = "[]";
}

public sealed class PlatformTeamAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public Guid SubjectId { get; set; }
    public DateTime OccurredUtc { get; set; }
    public string Action { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public string Changes { get; set; } = "";
}

public sealed class PlatformPasswordInvitation
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
    public bool EnableOnAcceptance { get; set; }
    public bool ByEmail { get; set; }
    public byte[]? EncryptedMailToken { get; set; }
    public int MailAttempts { get; set; }
    public DateTime? NextMailUtc { get; set; }
    public DateTime? SmtpAcceptedUtc { get; set; }
    public string Language { get; set; } = "en";
}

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
        builder.Entity<PlatformUser>().Property(x => x.DisplayName).HasMaxLength(150);
        builder.Entity<PlatformRole>().Property(x => x.PermissionSet).HasMaxLength(4000);
        builder.Entity<PlatformNotificationState>(entity =>
        {
            entity.ToTable("NotificationStates");
            entity.HasKey(x => new { x.UserId, x.EventId });
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(x => x.UserId);
        });
        builder.Entity<PlatformNotificationPreference>(entity =>
        {
            entity.ToTable("NotificationPreferences");
            entity.HasKey(x => x.UserId);
            entity.Property(x => x.Language).HasMaxLength(2).IsUnicode(false);
            entity.Property(x => x.Support).HasDefaultValue(true).HasSentinel(true);
            entity.HasOne<PlatformUser>().WithOne().HasForeignKey<PlatformNotificationPreference>(x => x.UserId);
        });
        builder.Entity<PlatformScheduledNotice>(entity =>
        {
            entity.ToTable("ScheduledNotices");
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Event).HasMaxLength(60);
            entity.Property(x => x.Category).HasMaxLength(20);
            entity.HasIndex(x => x.OccurredUtc);
        });
        builder.Entity<PlatformMailDelivery>(entity =>
        {
            entity.ToTable("NotificationMailDelivery");
            entity.HasKey(x => new { x.UserId, x.EventId });
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(x => x.UserId);
        });
        builder.Entity<PlatformMfaCredential>(entity =>
        {
            entity.ToTable("MfaCredentials");
            entity.HasKey(x => x.UserId);
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.HasOne<PlatformUser>().WithOne().HasForeignKey<PlatformMfaCredential>(x => x.UserId);
        });
        builder.Entity<PlatformRecoveryCode>(entity =>
        {
            entity.ToTable("MfaRecoveryCodes");
            entity.HasKey(x => new { x.UserId, x.Hash });
            entity.Property(x => x.Hash).HasMaxLength(64).IsUnicode(false);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(x => x.UserId);
        });
        builder.Entity<PlatformTeamAudit>(entity =>
        {
            entity.ToTable("TeamAudit");
            entity.Property(x => x.Action).HasMaxLength(60);
            entity.Property(x => x.CorrelationId).HasMaxLength(64);
            entity.Property(x => x.Changes).HasMaxLength(4000);
            entity.HasIndex(x => new { x.SubjectId, x.OccurredUtc });
        });
        builder.Entity<PlatformPasswordInvitation>(entity =>
        {
            entity.ToTable("PasswordInvitations");
            entity.HasKey(x => x.UserId);
            entity.HasOne<PlatformUser>().WithOne().HasForeignKey<PlatformPasswordInvitation>(x => x.UserId);
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsUnicode(false);
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.Property(x => x.Language).HasMaxLength(2).IsUnicode(false);
            entity.HasIndex(x => x.NextMailUtc);
        });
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
