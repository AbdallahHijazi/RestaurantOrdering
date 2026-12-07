using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Infrastructure.Authentication;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed record PlatformProfile(Guid Id, string Email, string[] Roles, string[] Permissions);
public sealed record PlatformSessionResult(string AccessToken, DateTime ExpiresAtUtc, PlatformProfile User,
    string RefreshToken, DateTime RefreshExpiresAtUtc);

public sealed record PlatformRefreshResult(PlatformSessionResult? Session, bool Concurrent = false);

public sealed class PlatformSessions(
    PlatformIdentityDbContext db,
    UserManager<PlatformUser> users,
    IPasswordHasher<PlatformUser> passwordHasher,
    IDateTimeService clock,
    IOptions<PlatformJwtOptions> options,
    IOptions<IdentityOptions> identityOptions,
    ILogger<PlatformSessions> logger,
    PlatformTeam team,
    PlatformMfa mfa)
{
    private static readonly PlatformUser DummyUser = new();
    private static readonly string DummyHash = new PasswordHasher<PlatformUser>()
        .HashPassword(DummyUser, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    public async Task<PlatformSessionResult?> LoginAsync(string email, string password, CancellationToken ct, string? code = null)
    {
        using var audit = BeginAuditScope();
        var user = await users.FindByNameAsync(email.Trim());
        if (user is null || !user.IsActive || await users.IsLockedOutAsync(user))
        {
            passwordHasher.VerifyHashedPassword(DummyUser, DummyHash, password);
            logger.LogWarning("Platform login failed.");
            return null;
        }

        if (!await users.CheckPasswordAsync(user, password))
        {
            await RecordFailedLoginAsync(user, ct);
            logger.LogWarning("Platform login failed.");
            return null;
        }

        var profile = await GetProfileAsync(user);
        if (profile is not null && ((mfa.Required(profile) && !user.TwoFactorEnabled) ||
            (user.TwoFactorEnabled && !await mfa.Verify(user.Id, code, ct))))
        {
            await RecordFailedLoginAsync(user, ct);
            logger.LogWarning("Platform login failed.");
            return null;
        }
        if (profile is null)
        {
            logger.LogWarning("Platform login failed.");
            return null;
        }
        await using var login = await db.Database.BeginTransactionAsync(ct);
        if (!await CompleteLoginAsync(user, ct))
        {
            logger.LogWarning("Platform login failed.");
            return null;
        }

        var refresh = CreateRefreshToken();
        var session = new PlatformSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            RefreshHash = Hash(refresh),
            AccessVersion = AccessVersion(user, profile),
            ExpiresAtUtc = clock.UtcNow.AddHours(8)
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        await login.CommitAsync(ct);
        logger.LogInformation("Platform login succeeded for {PlatformUserId}.", user.Id);
        return Issue(session, profile, refresh);
    }

    // Atomic database writes use the same Identity lockout settings without a read/modify/write counter.
    private async Task RecordFailedLoginAsync(PlatformUser user, CancellationToken ct)
    {
        var now = new DateTimeOffset(clock.UtcNow);
        var settings = identityOptions.Value.Lockout;
        var threshold = settings.MaxFailedAccessAttempts;
        var lockoutEnd = now.Add(settings.DefaultLockoutTimeSpan);
        var nextConcurrencyStamp = Guid.NewGuid().ToString("N");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var affected = await EligibleLogin(user).Where(row => row.LockoutEnabled)
            .ExecuteUpdateAsync(update => update
                .SetProperty(row => row.LockoutEnd,
                    row => row.AccessFailedCount >= threshold - 1 ? lockoutEnd : row.LockoutEnd)
                .SetProperty(row => row.AccessFailedCount,
                    row => row.AccessFailedCount >= threshold - 1 ? 0 : row.AccessFailedCount + 1)
                .SetProperty(row => row.ConcurrencyStamp, nextConcurrencyStamp), ct);
        if (affected == 0)
            logger.LogInformation("Platform failed-attempt update skipped for {PlatformUserId} because the account is ineligible.", user.Id);
        else if (await db.Users.AnyAsync(row => row.Id == user.Id && row.LockoutEnd == lockoutEnd, ct))
            await AuditSecurityAsync(user.Id, "account.locked", ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<bool> CompleteLoginAsync(PlatformUser user, CancellationToken ct)
    {
        var nextConcurrencyStamp = Guid.NewGuid().ToString("N");
        var updated = await EligibleLogin(user)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.AccessFailedCount, 0)
                .SetProperty(row => row.LastLoginUtc, clock.UtcNow)
                .SetProperty(row => row.ConcurrencyStamp, nextConcurrencyStamp), ct);
        return updated == 1;
    }

    private IQueryable<PlatformUser> EligibleLogin(PlatformUser user) =>
        db.Users.Where(row => row.Id == user.Id && row.IsActive && row.SecurityStamp == user.SecurityStamp &&
            row.LockoutEnabled == user.LockoutEnabled && row.LockoutEnd == user.LockoutEnd);

    public async Task<PlatformRefreshResult> RefreshAsync(string refresh, CancellationToken ct)
    {
        using var audit = BeginAuditScope();
        var previousHash = Hash(refresh);
        var now = clock.UtcNow;
        var session = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(
            row => row.RefreshHash == previousHash && row.RevokedAtUtc == null && row.ExpiresAtUtc > now, ct);
        if (session is null)
        {
            var consumed = await db.ConsumedRefreshTokens.AsNoTracking().SingleOrDefaultAsync(row => row.Hash == previousHash, ct);
            if (consumed is not null)
            {
                logger.LogWarning("Platform refresh replay detected for family {FamilyId}. Correlation {PlatformCorrelationId}.",
                    consumed.SessionId, CorrelationId());
                await using var replay = await db.Database.BeginTransactionAsync(ct);
                var matching = db.Sessions.Where(row => row.Id == consumed.SessionId);
                var subject = await matching.Select(row => row.UserId).SingleOrDefaultAsync(ct);
                if (subject != Guid.Empty && await RevokeAsync(matching, "refresh replay", ct) > 0)
                    await AuditSecurityAsync(subject, "session.refresh-replay-revoked", ct);
                await replay.CommitAsync(ct);
            }
            else
            {
                logger.LogWarning("Platform session renewal rejected.");
            }

            return new(null);
        }

        var profile = await ValidateSessionAsync(session, ct);
        if (profile is null)
            return new(null);

        var next = CreateRefreshToken();
        var nextHash = Hash(next);
        now = clock.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var rotated = await db.Sessions.Where(row => row.Id == session.Id && row.RefreshHash == previousHash &&
                row.RevokedAtUtc == null && row.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RefreshHash, nextHash), ct);

        if (rotated == 0)
        {
            // This request observed the token as current. A competing write won; issue nothing.
            return new(null, Concurrent: true);
        }

        db.ConsumedRefreshTokens.Add(new PlatformConsumedRefresh { Hash = previousHash, SessionId = session.Id });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(Issue(session, profile, next));
    }

    public async Task<PlatformProfile?> AuthenticateAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var session = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(
            row => row.Id == sessionId && row.UserId == userId &&
                row.RevokedAtUtc == null && row.ExpiresAtUtc > now, ct);
        return session is null ? null : await ValidateSessionAsync(session, ct);
    }

    public async Task LogoutAsync(Guid? sessionId, string? refresh, CancellationToken ct, bool auditLogout = true)
    {
        using var audit = BeginAuditScope();
        if (sessionId is not null)
        {
            await RevokeAsync(db.Sessions.Where(row => row.Id == sessionId), "logout", ct);
        }
        if (refresh is not null)
        {
            var hash = Hash(refresh);
            await RevokeAsync(db.Sessions.Where(row => row.RefreshHash == hash ||
                db.ConsumedRefreshTokens.Any(token => token.Hash == hash && token.SessionId == row.Id)), "logout", ct);
        }

        if (auditLogout) logger.LogInformation("Platform logout requested.");
    }

    private async Task<PlatformProfile?> ValidateSessionAsync(PlatformSession session, CancellationToken ct)
    {
        using var audit = BeginAuditScope();
        var user = await users.FindByIdAsync(session.UserId.ToString());
        var profile = user is { IsActive: true } ? await GetProfileAsync(user) : null;
        if (profile is not null && user is not null && (!mfa.Required(profile) || user.TwoFactorEnabled) &&
            AccessVersion(user, profile) == session.AccessVersion)
            return profile;

        await RevokeAsync(db.Sessions.Where(row => row.Id == session.Id), "security state changed", ct);
        return null;
    }

    // Trusted application operation; this is deliberately not exposed as a public endpoint.
    public async Task RevokeAdministrativelyAsync(Guid userId, Guid actorId, CancellationToken ct)
    {
        using var audit = BeginAuditScope();
        using var actor = logger.BeginScope(new Dictionary<string, object> { ["PlatformActorId"] = actorId });
        var newSecurityStamp = Guid.NewGuid().ToString("N");
        var newConcurrencyStamp = Guid.NewGuid().ToString("N");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.Where(user => user.Id == userId).ExecuteUpdateAsync(update => update
            .SetProperty(user => user.SecurityStamp, newSecurityStamp)
            .SetProperty(user => user.ConcurrencyStamp, newConcurrencyStamp), ct);
        await RevokeAsync(db.Sessions.Where(row => row.UserId == userId), "administrative revocation", ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("Platform administrative revocation completed for {PlatformUserId} by {PlatformActorId}. Correlation {PlatformCorrelationId}.",
            userId, actorId, CorrelationId());
    }

    private IDisposable? BeginAuditScope() => logger.BeginScope(new Dictionary<string, object>
    {
        ["PlatformCorrelationId"] = CorrelationId()
    });

    private static string CorrelationId() => Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

    private async Task<int> RevokeAsync(IQueryable<PlatformSession> sessions, string reason, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var changed = await sessions.Where(row => row.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAtUtc, now), ct);
        if (changed > 0)
            logger.LogInformation("Revoked {SessionCount} platform session families. Reason {Reason}. Correlation {PlatformCorrelationId}.",
                changed, reason, CorrelationId());
        return changed;
    }

    private async Task AuditSecurityAsync(Guid subject, string action, CancellationToken ct)
    {
        db.Add(new PlatformTeamAudit { SubjectId = subject, Action = action, OccurredUtc = clock.UtcNow,
            CorrelationId = CorrelationId(), Changes = """{"Authentication":"PlatformBearer","Result":"success"}""" });
        await db.SaveChangesAsync(ct);
    }

    private Task<PlatformProfile?> GetProfileAsync(PlatformUser user) => team.Profile(user);

    private PlatformSessionResult Issue(PlatformSession session, PlatformProfile profile, string refresh)
    {
        var now = clock.UtcNow;
        var sessionExpiration = DateTime.SpecifyKind(session.ExpiresAtUtc, DateTimeKind.Utc);
        var expires = now.AddMinutes(5);
        if (expires > sessionExpiration)
            expires = sessionExpiration;

        var settings = options.Value;
        JwtSigningKeyHelper.TryGetSigningKeyBytes(settings.SigningKey, out var key);
        var token = new JwtSecurityToken(settings.Issuer, settings.Audience,
            [new(JwtRegisteredClaimNames.Sub, profile.Id.ToString()), new(JwtRegisteredClaimNames.Sid, session.Id.ToString())],
            now, expires, new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256));

        return new PlatformSessionResult(new JwtSecurityTokenHandler().WriteToken(token),
            expires, profile, refresh, sessionExpiration);
    }

    private static string AccessVersion(PlatformUser user, PlatformProfile profile) =>
        Hash(string.Join('|', [user.SecurityStamp, .. profile.Roles, .. profile.Permissions]));

    private static string CreateRefreshToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
