using System.Buffers.Binary;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed class PlatformMfaCredential
{
    public Guid UserId { get; set; }
    public byte[] Secret { get; set; } = [];
    public Guid Version { get; set; } = Guid.NewGuid();
    public DateTime PendingUntilUtc { get; set; }
    public long LastStep { get; set; } = -1;
}

public sealed class PlatformRecoveryCode
{
    public Guid UserId { get; set; }
    public string Hash { get; set; } = "";
}

public interface IPlatformMfaSecretProtection
{
    byte[] Protect(Guid user, byte[] key);
    byte[] Unprotect(Guid user, byte[] key);
}

public interface IPlatformInvitationProtection
{
    byte[] Protect(Guid user, byte[] key);
    byte[] Unprotect(Guid user, byte[] key);
}

public sealed class PlatformMfa(PlatformIdentityDbContext db, UserManager<PlatformUser> users, IPlatformMfaSecretProtection dataProtection,
    IDateTimeService clock, IOptions<PlatformJwtOptions> options, PlatformTeam team)
{
    public bool Required(PlatformProfile profile) => profile.Roles.Any(role =>
        options.Value.MfaRequiredRoles.Contains(role, StringComparer.OrdinalIgnoreCase));

    public async Task<bool> Enabled(Guid user, CancellationToken ct) =>
        await db.Users.AsNoTracking().AnyAsync(x => x.Id == user && x.TwoFactorEnabled, ct);

    public async Task<string> Begin(Guid id, string password, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await Reauthenticate(id, password);
        if (user.TwoFactorEnabled) throw new ConflictException("MFA is already active.");
        var bytes = RandomNumberGenerator.GetBytes(20);
        var credential = await db.Set<PlatformMfaCredential>().FindAsync([id], ct);
        if (credential is null) db.Add(credential = new() { UserId = id });
        credential.Secret = dataProtection.Protect(id, bytes);
        credential.Version = Guid.NewGuid();
        credential.LastStep = -1;
        credential.PendingUntilUtc = clock.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var encoded = Base32(bytes);
        CryptographicOperations.ZeroMemory(bytes);
        return encoded;
    }

    public async Task<string[]> Change(Guid id, string action, string password, string code, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await Reauthenticate(id, password);
        var credential = await db.Set<PlatformMfaCredential>().FindAsync([id], ct);
        if (credential is null || (action == "confirm" ? user.TwoFactorEnabled || credential.PendingUntilUtc <= clock.UtcNow : !user.TwoFactorEnabled))
            throw new ConflictException("The MFA operation is unavailable.");
        // Security settings require the authenticator itself, rather than a recovery code.
        var step = MatchingStep(credential, code);
        if (step is null) throw new ForbiddenException("MFA verification failed.");
        var disabling = action == "disable";
        if (disabling && await team.Profile(user, ct) is { } current && Required(current))
            throw new ForbiddenException("MFA is required for this account.");
        credential.LastStep = step.Value;
        user.TwoFactorEnabled = !disabling;
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            throw new ConflictException("The account changed.");
        await db.Set<PlatformRecoveryCode>().Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        string[] recovery = disabling ? [] : Enumerable.Range(0, 8).Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(16))).ToArray();
        db.AddRange(recovery.Select(value => new PlatformRecoveryCode { UserId = id, Hash = Hash(value) }));
        if (disabling) db.Remove(credential);
        await db.Sessions.Where(x => x.UserId == id && x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAtUtc, clock.UtcNow), ct);
        db.Add(new PlatformTeamAudit { ActorId = id, SubjectId = id, OccurredUtc = clock.UtcNow,
            Action = "mfa." + action, CorrelationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"),
            Changes = """{"Authentication":"PlatformBearer","Result":"success"}""" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return recovery;
    }

    public async Task<bool> Verify(Guid id, string? code, CancellationToken ct)
    {
        if (code is null) return false;
        var credential = await db.Set<PlatformMfaCredential>().AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id, ct);
        if (credential is null) return false;
        if (code is { Length: 32 } && code.All(Uri.IsHexDigit))
        {
            var hash = Hash(code.ToUpperInvariant());
            return await db.Set<PlatformRecoveryCode>().Where(x => x.UserId == id && x.Hash == hash).ExecuteDeleteAsync(ct) == 1;
        }
        var step = MatchingStep(credential, code);
        return step.HasValue && await db.Set<PlatformMfaCredential>()
            .Where(x => x.UserId == id && x.Version == credential.Version && x.LastStep < step.Value)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.LastStep, step.Value), ct) == 1;
    }

    private long? MatchingStep(PlatformMfaCredential credential, string code)
    {
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return null;
        var secret = dataProtection.Unprotect(credential.UserId, credential.Secret);
        try
        {
            var current = new DateTimeOffset(clock.UtcNow).ToUnixTimeSeconds() / 30;
            var input = Encoding.ASCII.GetBytes(code);
            for (var step = current; step >= current - 1 && step > credential.LastStep; step--)
                if (CryptographicOperations.FixedTimeEquals(input, Encoding.ASCII.GetBytes(Code(secret, step)))) return step;
            return null;
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    internal static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(key, counter);
        var truncated = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15, 4)) & int.MaxValue;
        return (truncated % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private async Task<PlatformUser> Reauthenticate(Guid id, string password)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is not { IsActive: true } || await users.IsLockedOutAsync(user) ||
            !await users.CheckPasswordAsync(user, password))
            throw new ForbiddenException("Reauthentication failed.");
        return user;
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(value)));

    private static string Base32(byte[] bytes)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var value = 0;
        var bits = 0;
        var encoded = new StringBuilder();
        foreach (var item in bytes)
        {
            value = (value << 8) | item;
            bits += 8;
            while (bits >= 5) encoded.Append(alphabet[(value >> (bits -= 5)) & 31]);
        }
        if (bits > 0) encoded.Append(alphabet[(value << (5 - bits)) & 31]);
        return encoded.ToString();
    }
}
