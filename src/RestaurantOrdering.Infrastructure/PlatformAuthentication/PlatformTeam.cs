using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed record TeamAccountInput(string Email, string? DisplayName);
public sealed record TeamAccountUpdate(string Version, string? DisplayName, bool? Active);
public sealed record TeamRoleInput(string Name, string[] Permissions, string? Version, bool Disabled = false);
public sealed record TeamMembershipInput(string Version, Guid RoleId, bool? Assign);
public sealed record TeamPasswordInput(string Token, string Password);

public sealed class PlatformTeam(PlatformIdentityDbContext db, UserManager<PlatformUser> users,
    RoleManager<PlatformRole> roles, IDateTimeService clock, IPlatformInvitationProtection invitationProtection,
    IOptions<PlatformNotificationOptions> notifications)
{
    public static string[] RolePermissions(PlatformRole role) => role.IsDisabled ? [] :
        role.IsCustom ? (JsonSerializer.Deserialize<string[]>(role.PermissionSet) ?? [])
            .Where(PlatformAccess.IsDelegable).Distinct(StringComparer.Ordinal).ToArray() :
        PlatformAccess.Permissions([role.Name ?? ""]);

    public async Task<PlatformProfile?> Profile(PlatformUser user, CancellationToken ct = default)
    {
        var assigned = await (from member in db.UserRoles
            join role in db.Roles on member.RoleId equals role.Id
            where member.UserId == user.Id && !role.IsDisabled
            select role).AsNoTracking().ToListAsync(ct);
        var permissions = assigned.SelectMany(RolePermissions).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return permissions.Length == 0 ? null : new(user.Id, user.Email ?? "",
            assigned.Select(x => x.Name!).Order(StringComparer.Ordinal).ToArray(), permissions);
    }

    public async Task<object> List(PlatformProfile actor, string? search, bool? active, int page, CancellationToken ct)
    {
        Require(actor, PlatformAccess.ReadTeam);
        search = search?.Trim();
        if (search?.Length > 150) throw new ConflictException("Shorten the search term.");
        var query = db.Users.AsNoTracking().Where(x => active == null || x.IsActive == active)
            .Where(x => search == null || x.Email!.Contains(search) || x.DisplayName!.Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.NormalizedEmail).ThenBy(x => x.Id).Skip((Math.Clamp(page, 1, 100000) - 1) * 25)
            .Take(25).Select(x => new { x.Id, x.Email, x.DisplayName, x.IsActive, x.LastLoginUtc,
                x.TwoFactorEnabled, x.LockoutEnd }).ToListAsync(ct);
        return new { Items = items, TotalCount = total, PageSize = 25 };
    }

    public async Task<object> Detail(PlatformProfile actor, Guid id, CancellationToken ct)
    {
        Require(actor, PlatformAccess.ReadTeam);
        var user = await FindUser(id);
        var now = clock.UtcNow;
        var sessions = await db.Sessions.AsNoTracking().Where(x => x.UserId == id && x.RevokedAtUtc == null && x.ExpiresAtUtc > now)
            .OrderByDescending(x => x.ExpiresAtUtc).Select(x => new { x.Id, x.ExpiresAtUtc }).Take(100).ToListAsync(ct);
        var audit = actor.Permissions.Contains(PlatformAccess.ReadAccountAudit) ?
            await db.Set<PlatformTeamAudit>().AsNoTracking().Where(x => x.SubjectId == id)
                .OrderByDescending(x => x.OccurredUtc).ThenBy(x => x.Id).Take(100).ToListAsync(ct) : null;
        var assignedRoles = await (from membership in db.UserRoles
            join role in db.Roles on membership.RoleId equals role.Id
            where membership.UserId == id
            orderby role.Name
            select new { role.Id, role.Name, role.IsDisabled }).ToListAsync(ct);
        return new { user.Id, user.Email, user.DisplayName, user.IsActive, user.LastLoginUtc, user.TwoFactorEnabled,
            user.LockoutEnd, Version = user.ConcurrencyStamp, Profile = await Profile(user, ct), AssignedRoles = assignedRoles,
            Sessions = sessions, Audit = audit,
            MailEnabled = notifications.Value.WorkerEnabled && notifications.Value.MailConfigured };
    }

    public async Task<object> ListRoles(PlatformProfile actor, CancellationToken ct)
    {
        Require(actor, PlatformAccess.ReadRoles);
        var counts = await db.UserRoles.GroupBy(x => x.RoleId).Select(x => new { Id = x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var rows = await db.Roles.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
        return new { Items = rows.Select(x => new { x.Id, x.Name, x.IsCustom, x.IsDisabled,
            Version = x.ConcurrencyStamp, Permissions = RolePermissions(x), Members = counts.GetValueOrDefault(x.Id) }),
            Catalog = PlatformAccess.DefinedPermissions.Order(StringComparer.Ordinal) };
    }

    public async Task<object> RoleMembers(PlatformProfile actor, Guid id, int page, CancellationToken ct)
    {
        Require(actor, PlatformAccess.ReadRoles);
        Require(actor, PlatformAccess.ReadTeam);
        if (!await db.Roles.AnyAsync(x => x.Id == id, ct)) throw new NotFoundException("Platform role", id);
        var query = from member in db.UserRoles
            join user in db.Users on member.UserId equals user.Id
            where member.RoleId == id
            select user;
        return new { TotalCount = await query.CountAsync(ct), PageSize = 25,
            Items = await query.OrderBy(x => x.NormalizedEmail).ThenBy(x => x.Id)
                .Skip((Math.Clamp(page, 1, 100000) - 1) * 25).Take(25)
                .Select(x => new { x.Id, x.Email, x.DisplayName, x.IsActive }).ToListAsync(ct) };
    }

    public Task<Guid> Create(PlatformProfile actor, TeamAccountInput input, CancellationToken ct) => Write(async () =>
    {
        await RequireCurrent(actor, PlatformAccess.WriteTeam, ct);
        var email = input.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            throw new ConflictException("A valid email address is required.");
        var user = new PlatformUser { Id = Guid.NewGuid(), Email = email, UserName = email, IsActive = false,
            LockoutEnabled = true, DisplayName = Name(input.DisplayName) };
        Check(await users.CreateAsync(user));
        Audit(actor.Id, user.Id, "account.created", new { user.IsActive });
        return user.Id;
    }, ct);

    public Task<Guid> Update(PlatformProfile actor, Guid id, TeamAccountUpdate input, CancellationToken ct) => Write(async () =>
    {
        var user = await ManagedUser(actor, id, input.Version, ct);
        if (input.Active is not bool active) throw new ConflictException("The account state is required.");
        if (active && !await users.HasPasswordAsync(user))
            throw new ConflictException("The account has not accepted a password invitation.");
        var previous = user.IsActive;
        user.DisplayName = Name(input.DisplayName);
        user.IsActive = active;
        Check(await users.UpdateAsync(user));
        if (!active)
            await db.Set<PlatformPasswordInvitation>().Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        if (previous != active) await Revoke(id, null, ct);
        Audit(actor.Id, id, previous && !active ? "account.disabled" : "account.updated", new { BeforeActive = previous, AfterActive = active });
        return id;
    }, ct);

    public Task<Guid> SaveRole(PlatformProfile actor, Guid? id, TeamRoleInput input, CancellationToken ct) => Write(async () =>
    {
        var current = await RequireCurrent(actor, PlatformAccess.WriteRoles, ct);
        var name = Name(input.Name);
        var permissions = input.Permissions?.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray() ?? [];
        if (name is null || name.Length > 80 || PlatformAccess.IsReservedRole(name))
            throw new ConflictException("A distinct custom role name is required.");
        EnsureDelegable(current, permissions);
        var row = id is Guid roleId ? await db.Roles.FindAsync([roleId], ct) ?? throw new NotFoundException("Platform role", roleId)
            : new PlatformRole { Id = Guid.NewGuid(), IsCustom = true };
        if (!row.IsCustom || (id.HasValue && row.ConcurrencyStamp != input.Version))
            throw new ConflictException("The role is reserved or its version has changed.");
        var previous = RolePermissions(row);
        EnsureDelegable(current, previous);
        var members = db.UserRoles.Where(x => x.RoleId == row.Id).Select(x => x.UserId);
        if (await members.ContainsAsync(actor.Id, ct) ||
            await (from member in db.UserRoles join role in db.Roles on member.RoleId equals role.Id
                   where role.NormalizedName == "PLATFORMOWNER" && members.Contains(member.UserId) select member).AnyAsync(ct))
            throw new ForbiddenException("A role assigned to the acting user or a platform owner cannot be edited.");
        if (!input.Disabled && id.HasValue)
        {
            var coAssigned = await (from member in db.UserRoles
                join assigned in db.Roles on member.RoleId equals assigned.Id
                where members.Contains(member.UserId) && assigned.Id != row.Id && !assigned.IsDisabled
                select new { member.UserId, Role = assigned }).ToListAsync(ct);
            foreach (var member in coAssigned.GroupBy(x => x.UserId))
                EnsureCompatible(member.SelectMany(x => RolePermissions(x.Role)).Concat(permissions));
        }
        row.Name = name;
        row.PermissionSet = JsonSerializer.Serialize(permissions);
        row.IsDisabled = input.Disabled;
        Check(id.HasValue ? await roles.UpdateAsync(row) : await roles.CreateAsync(row));
        await db.Sessions.Where(x => members.Contains(x.UserId) && x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAtUtc, clock.UtcNow), ct);
        Audit(actor.Id, row.Id, "role.saved", new { Previous = previous, Current = permissions, row.IsDisabled });
        return row.Id;
    }, ct);

    public Task<Guid> Assign(PlatformProfile actor, Guid id, TeamMembershipInput input, CancellationToken ct) => Write(async () =>
    {
        var user = await ManagedUser(actor, id, input.Version, ct);
        var current = await RequireCurrent(actor, PlatformAccess.WriteRoles, ct);
        if (input.Assign is not bool assign) throw new ConflictException("An assignment action is required.");
        var role = await db.Roles.FindAsync([input.RoleId], ct) ?? throw new NotFoundException("Platform role", input.RoleId);
        if ((assign && role.IsDisabled) || role.Name is PlatformAccess.Owner or PlatformAccess.TeamOperator or PlatformAccess.TeamReader)
            throw new ForbiddenException("The role cannot be assigned through this operation.");
        EnsureDelegable(current, RolePermissions(role));
        if (await users.IsInRoleAsync(user, role.Name!) == assign) return id;
        if (assign)
            EnsureCompatible((await Profile(user, ct))?.Permissions.Concat(RolePermissions(role)) ?? RolePermissions(role));
        Check(assign ? await users.AddToRoleAsync(user, role.Name!) : await users.RemoveFromRoleAsync(user, role.Name!));
        await Revoke(id, null, ct);
        Audit(actor.Id, id, assign ? "role.assigned" : "role.removed", new { RoleId = role.Id });
        return id;
    }, ct);

    public Task<Guid> DeleteRole(PlatformProfile actor, Guid id, string version, CancellationToken ct) => Write(async () =>
    {
        var current = await RequireCurrent(actor, PlatformAccess.WriteRoles, ct);
        var role = await db.Roles.FindAsync([id], ct) ?? throw new NotFoundException("Platform role", id);
        if (!role.IsCustom || role.ConcurrencyStamp != version ||
            await db.UserRoles.AnyAsync(x => x.RoleId == id, ct))
            throw new ConflictException("Only an unassigned custom role with the current version can be deleted.");
        EnsureDelegable(current, RolePermissions(role));
        Check(await roles.DeleteAsync(role));
        Audit(actor.Id, id, "role.deleted", new { role.Name });
        return id;
    }, ct);

    public Task<Guid> RevokeSessions(PlatformProfile actor, Guid id, Guid? session, string version, CancellationToken ct) =>
        Write(async () =>
        {
            await ManagedUser(actor, id, version, ct);
            var count = await Revoke(id, session, ct);
            Audit(actor.Id, id, "sessions.revoked", new { Session = session, Count = count });
            return id;
        }, ct);

    public Task<string?> Invite(PlatformProfile actor, Guid id, string version, bool byEmail, string language, CancellationToken ct) => Write(async () =>
    {
        var user = await ManagedUser(actor, id, version, ct);
        if (language is not ("ar" or "en")) throw new ConflictException("Select a supported invitation language.");
        if (byEmail && (!notifications.Value.WorkerEnabled || !notifications.Value.MailConfigured || string.IsNullOrWhiteSpace(user.Email)))
            throw new ConflictException("Invitation email is not configured.");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var row = await db.Set<PlatformPasswordInvitation>().FindAsync([id], ct);
        if (row is null) db.Add(row = new PlatformPasswordInvitation { UserId = id });
        row.TokenHash = Hash(token);
        row.ExpiresUtc = clock.UtcNow.AddMinutes(30);
        row.EnableOnAcceptance = !await users.HasPasswordAsync(user);
        row.ByEmail = byEmail;
        row.Language = language;
        row.EncryptedMailToken = byEmail ? invitationProtection.Protect(id, Encoding.UTF8.GetBytes(token)) : null;
        row.NextMailUtc = byEmail ? clock.UtcNow : null;
        row.MailAttempts = 0;
        row.SmtpAcceptedUtc = null;
        Audit(actor.Id, id, "password.link-issued", new { row.ExpiresUtc, row.ByEmail });
        return byEmail ? null : token;
    }, ct);

    public Task<bool> Accept(TeamPasswordInput input, CancellationToken ct) => Write(async () =>
    {
        if (input.Token is not { Length: 64 } || input.Password is not { Length: >= 12 and <= 128 }) return false;
        var hash = Hash(input.Token);
        var row = await db.Set<PlatformPasswordInvitation>().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (row is null || row.ExpiresUtc <= clock.UtcNow) return false;
        var user = await FindUser(row.UserId);
        foreach (var validator in users.PasswordValidators)
            if (!(await validator.ValidateAsync(users, user, input.Password)).Succeeded) return false;
        if (!user.IsActive && !row.EnableOnAcceptance) return false;
        user.PasswordHash = users.PasswordHasher.HashPassword(user, input.Password);
        user.IsActive |= row.EnableOnAcceptance;
        user.EmailConfirmed |= row.ByEmail;
        Check(await users.UpdateSecurityStampAsync(user));
        await Revoke(user.Id, null, ct);
        db.Remove(row);
        Audit(user.Id, user.Id, "password.link-consumed", new { });
        return true;
    }, ct);

    private async Task<PlatformUser> ManagedUser(PlatformProfile actor, Guid id, string? version, CancellationToken ct)
    {
        var current = await RequireCurrent(actor, PlatformAccess.WriteTeam, ct);
        var user = await FindUser(id);
        var target = await Profile(user, ct);
        if (id == actor.Id || target?.Roles.Contains(PlatformAccess.Owner) == true ||
            target?.Permissions.Any(permission => !current.Permissions.Contains(permission)) == true ||
            target?.Roles.Any(role => role is PlatformAccess.TeamOperator or PlatformAccess.TeamReader) == true)
            throw new ForbiddenException("The account is protected from this operation.");
        if (string.IsNullOrEmpty(version) || user.ConcurrencyStamp != version)
            throw new ConflictException("The account version has changed.");
        return user;
    }

    private async Task<PlatformProfile> RequireCurrent(PlatformProfile actor, string permission, CancellationToken ct)
    {
        var current = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == actor.Id, ct);
        if (current is not { IsActive: true } || await Profile(current, ct) is not { } profile)
            throw new ForbiddenException("The account cannot perform this operation.");
        Require(profile, permission);
        return profile;
    }

    private Task<int> Revoke(Guid user, Guid? session, CancellationToken ct) =>
        db.Sessions.Where(x => x.UserId == user && x.RevokedAtUtc == null && (session == null || x.Id == session))
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAtUtc, clock.UtcNow), ct);

    private async Task<PlatformUser> FindUser(Guid id) => await users.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("Platform user", id);

    private void Audit(Guid actor, Guid subject, string action, object changes) =>
        db.Add(new PlatformTeamAudit { ActorId = actor, SubjectId = subject, Action = action, OccurredUtc = clock.UtcNow,
            CorrelationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"),
            Changes = JsonSerializer.Serialize(new { Authentication = PlatformAccess.Scheme, Result = "success", Values = changes }) });

    private async Task<T> Write<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception error) when (error is DbUpdateConcurrencyException ||
            error.GetBaseException() is SqlException { Number: 1205 or 2601 or 2627 })
        {
            throw new ConflictException("A concurrent change occurred. Reload and retry.");
        }
    }

    private static void Require(PlatformProfile actor, string permission)
    {
        if (!actor.Permissions.Contains(permission)) throw new ForbiddenException("Platform access was denied.");
    }

    private static void EnsureDelegable(PlatformProfile actor, string[] permissions)
    {
        if (permissions.Any(x => !PlatformAccess.IsDelegable(x) || !actor.Permissions.Contains(x)))
            throw new ForbiddenException("The requested permission is not delegable by this account.");
        EnsureCompatible(permissions);
    }

    private static void EnsureCompatible(IEnumerable<string> permissions)
    {
        var set = permissions.ToHashSet(StringComparer.Ordinal);
        if (set.Contains(PlatformAccess.WriteRestaurantAiBudget) && set.Contains(PlatformAccess.ReconcileAiOperations))
            throw new ForbiddenException("AI budget and settlement operations require separate operators.");
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw new ConflictException("The identity operation could not be completed.");
    }

    private static string? Name(string? value)
    {
        value = value?.Trim();
        if (value?.Length > 150) throw new ConflictException("Shorten the display name.");
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
