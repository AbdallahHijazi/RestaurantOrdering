using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Infrastructure.Services;

public sealed class RestaurantDomains(ApplicationDbContext db, IDateTimeService clock, IConfiguration settings,
    IHttpClientFactory http)
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 254 || input != input.Trim() ||
            input.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '/' or '\\' or ':' or '@' or '?' or '#'))
            throw new ConflictException("Supply a valid public hostname.");
        var candidate = input.EndsWith('.') ? input[..^1] : input;
        string host;
        try { host = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(candidate).ToLowerInvariant(); }
        catch (ArgumentException) { throw new ConflictException("Supply a valid public hostname."); }

        var labels = host.Split('.');
        if (host.Length > 253 || labels.Length < 2 || !labels[^1].Any(char.IsAsciiLetter) ||
            System.Net.IPAddress.TryParse(host, out _) ||
            labels.Any(label => label.Length is < 1 or > 63 || label.StartsWith('-') || label.EndsWith('-') ||
                label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) ||
            labels[^1] is "localhost" or "local" or "internal" or "invalid" or "onion" or "example")
            throw new ConflictException("Supply a valid public hostname.");
        return host;
    }

    public async Task<object> List(PlatformProfile actor, Guid? restaurant, int page, CancellationToken ct)
    {
        Require(actor, PlatformAccess.ReadDomains);
        var domains = db.Set<RestaurantDomain>().AsNoTracking().Where(x => !x.Removed && (restaurant == null || x.RestaurantId == restaurant));
        return new { PageSize = 25, TotalCount = await domains.CountAsync(ct),
            Items = await domains.OrderBy(x => x.Host).Skip((Math.Clamp(page, 1, 4000) - 1) * 25).Take(25)
                .Select(x => new { x.Id, x.Version, x.RestaurantId, x.Host, x.ChallengeExpiresUtc, x.LastCheckedUtc,
                    x.VerifiedUntilUtc, x.DnsReady, x.TlsReady, x.Enabled, x.IsPrimary }).ToListAsync(ct) };
    }

    public async Task<object> History(PlatformProfile actor, Guid id, CancellationToken ct)
    {
        Require(actor, PlatformAccess.ReadDomains);
        if (!await db.Set<RestaurantDomain>().AnyAsync(x => x.Id == id, ct))
            throw new NotFoundException("Restaurant domain", id);
        return await db.Set<CommercialAudit>().AsNoTracking().Where(x => x.SubjectId == id && x.Action.StartsWith("domain."))
            .OrderByDescending(x => x.OccurredUtc).Take(100).Select(x => new { x.Id, x.Action, x.ActorId, x.OccurredUtc }).ToListAsync(ct);
    }

    public object Policy(PlatformProfile actor)
    {
        Require(actor, PlatformAccess.ConfigureDomains);
        return new { CnameTarget = settings["Domains:CnameTarget"], ResolverConfigured = !string.IsNullOrEmpty(settings["Domains:Resolver"]),
            PlanLimits = settings.GetSection("Domains:PlanLimits").GetChildren().Select(x => new { PlanId = x.Key, Limit = x.Get<int>() }) };
    }

    public async Task<object> Register(PlatformProfile actor, Guid restaurant, string hostInput, CancellationToken ct)
    {
        Require(actor, PlatformAccess.WriteDomains);
        var host = Normalize(hostInput);
        if (host.EndsWith(".test", StringComparison.Ordinal) && !settings.GetValue<bool>("Domains:AllowTestHosts"))
            throw new ConflictException("Test hostnames are disabled.");
        if (new[] { settings["PlatformJwt:PublicOrigin"], settings["Deployment:RestaurantOrigin"],
                settings["Deployment:RestaurantAdminOrigin"] }.Any(origin => Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
                    string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase)) ||
            settings.GetSection("Domains:ReservedHosts").Get<string[]>()?.Contains(host, StringComparer.OrdinalIgnoreCase) == true ||
            string.Equals(settings["Deployment:ApiHost"], host, StringComparison.OrdinalIgnoreCase))
            throw new ConflictException("This hostname is reserved.");

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var limit = await Entitlement(restaurant, ct);
        if (limit <= 0 ||
            await db.Set<RestaurantDomain>().CountAsync(x => x.RestaurantId == restaurant && !x.Removed, ct) >= limit)
            throw new ConflictException("The subscription does not cover another domain.");
        if (await db.Set<RestaurantDomain>().AnyAsync(x => x.Host == host, ct))
            throw new ConflictException("This hostname is already registered.");

        var challenge = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var domain = new RestaurantDomain { Host = host, RestaurantId = restaurant, ChallengeHash = Hash(challenge),
            ChallengeExpiresUtc = clock.UtcNow.AddHours(24) };
        db.Add(domain);
        Audit(actor.Id, domain.Id, "domain.registered");
        await SupportDomainModel.SaveChanges(db, ct);
        await transaction.CommitAsync(ct);
        return new { domain.Id, domain.Version, domain.Host, TxtName = "_restaurant-verification." + host, TxtValue = challenge,
            domain.ChallengeExpiresUtc, CnameTarget = settings["Domains:CnameTarget"] };
    }

    public async Task<object> Reissue(PlatformProfile actor, Guid id, Guid version, CancellationToken ct)
    {
        Require(actor, PlatformAccess.WriteDomains);
        var domain = await Find(id, version, ct);
        var challenge = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        domain.ChallengeHash = Hash(challenge);
        domain.ChallengeExpiresUtc = clock.UtcNow.AddHours(24);
        domain.VerifiedUntilUtc = null;
        domain.Enabled = false;
        domain.Version = Guid.NewGuid();
        Audit(actor.Id, id, "domain.challenge-reissued");
        await SupportDomainModel.SaveChanges(db, ct);
        return new { domain.Id, domain.Version, TxtName = "_restaurant-verification." + domain.Host, TxtValue = challenge,
            domain.ChallengeExpiresUtc };
    }

    public async Task<object> Verify(PlatformProfile actor, Guid id, Guid version, CancellationToken ct)
    {
        Require(actor, PlatformAccess.VerifyDomains);
        var domain = await Find(id, version, ct);
        var now = clock.UtcNow;
        if ((domain.ChallengeExpiresUtc <= now && (domain.VerifiedUntilUtc is null || domain.VerifiedUntilUtc <= now)) ||
            domain.LastCheckedUtc > now.AddMinutes(-1))
            throw new ConflictException("The challenge expired or a verification attempt was made recently.");
        if (!Uri.TryCreate(settings["Domains:Resolver"], UriKind.Absolute, out var resolver) ||
            resolver.Scheme != Uri.UriSchemeHttps || resolver.UserInfo.Length != 0 ||
            resolver.Query.Length != 0 || resolver.Fragment.Length != 0)
            throw new ConflictException("A trusted DNS resolver is not configured.");
        var owner = "_restaurant-verification." + domain.Host;
        using var records = await Resolve(resolver, owner, "TXT", ct);
        var matched = Answer(records).Any(answer => Matches(answer, owner, domain.ChallengeHash));
        using var routing = await Resolve(resolver, domain.Host, "CNAME", ct);
        var expected = settings["Domains:CnameTarget"]?.TrimEnd('.');
        domain.DnsReady = !string.IsNullOrWhiteSpace(expected) && Answer(routing).Any(answer =>
            IsRecord(answer, domain.Host, 5) && answer.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.String && string.Equals(data.GetString()?.TrimEnd('.'), expected, StringComparison.OrdinalIgnoreCase));
        domain.TlsReady = CertificateReady(domain.Host);
        domain.LastCheckedUtc = now;
        domain.VerifiedUntilUtc = matched ? now.AddHours(24) : null;
        if (!matched || !domain.DnsReady || !domain.TlsReady) domain.Enabled = false;
        domain.Version = Guid.NewGuid();
        Audit(actor.Id, id, matched ? "domain.dns-verified" : "domain.dns-denied");
        await SupportDomainModel.SaveChanges(db, ct);
        return new { domain.Id, domain.Version, domain.LastCheckedUtc, domain.VerifiedUntilUtc,
            Failure = matched ? null : "verification-record-missing-or-incorrect" };
    }

    public async Task Publish(PlatformProfile actor, Guid id, Guid version, bool primary, CancellationToken ct)
    {
        Require(actor, PlatformAccess.PublishDomains);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var domain = await Find(id, version, ct);
        var limit = await Entitlement(domain.RestaurantId, ct);
        if (domain.VerifiedUntilUtc <= clock.UtcNow || domain.VerifiedUntilUtc is null || !domain.DnsReady ||
            !CertificateReady(domain.Host) || limit <= 0 ||
            await db.Set<RestaurantDomain>().CountAsync(x => x.RestaurantId == domain.RestaurantId && !x.Removed, ct) > limit)
            throw new ConflictException("The hostname requires current DNS, TLS and subscription eligibility.");
        if (primary)
            await db.Set<RestaurantDomain>().Where(x => x.RestaurantId == domain.RestaurantId && x.Id != id && x.IsPrimary && !x.Removed)
                .ExecuteUpdateAsync(change => change.SetProperty(x => x.IsPrimary, false).SetProperty(x => x.Version, Guid.NewGuid()), ct);
        domain.TlsReady = true;
        domain.Enabled = true;
        domain.IsPrimary |= primary;
        domain.Version = Guid.NewGuid();
        Audit(actor.Id, id, primary ? "domain.primary" : "domain.published");
        await SupportDomainModel.SaveChanges(db, ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<(Guid Id, string Slug)?> ResolvePublic(string host, CancellationToken ct)
    {
        if (!CertificateReady(host)) return null;
        var now = clock.UtcNow;
        var domain = await db.Set<RestaurantDomain>().AsNoTracking().SingleOrDefaultAsync(x => x.Host == host &&
            x.Enabled && !x.Removed && x.DnsReady && x.TlsReady && x.VerifiedUntilUtc > now, ct);
        if (domain is null) return null;
        var limit = await Entitlement(domain.RestaurantId, ct);
        if (limit <= 0 || await db.Set<RestaurantDomain>().CountAsync(x => x.RestaurantId == domain.RestaurantId && !x.Removed, ct) > limit)
            return null;
        var restaurant = await db.Restaurants.AsNoTracking().Where(x => x.Id == domain.RestaurantId && x.IsActive)
            .Select(x => new { x.Id, x.Slug }).SingleOrDefaultAsync(ct);
        return restaurant is null ? null : (restaurant.Id, restaurant.Slug);
    }

    public async Task Suspend(PlatformProfile actor, Guid id, Guid version, bool remove, CancellationToken ct)
    {
        Require(actor, PlatformAccess.PublishDomains);
        var domain = await Find(id, version, ct);
        domain.Enabled = false;
        domain.IsPrimary = false;
        if (remove) domain.Removed = true;
        domain.Version = Guid.NewGuid();
        Audit(actor.Id, id, remove ? "domain.removed" : "domain.suspended");
        await SupportDomainModel.SaveChanges(db, ct);
    }

    private bool CertificateReady(string host) => settings.GetSection("Domains:EdgeCertificates").GetChildren().Any(entry =>
        string.Equals(entry["Host"], host, StringComparison.OrdinalIgnoreCase) &&
        DateTimeOffset.TryParse(entry["ExpiresUtc"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiry) &&
        expiry.UtcDateTime > clock.UtcNow);

    private async Task<int> Entitlement(Guid restaurant, CancellationToken ct)
    {
        if (await Commercial.CommercialAccess.ManagedRestaurantEnabled(db, restaurant, ct) != true) return 0;
        var subscription = await db.Set<CommercialSubscription>().AsNoTracking().SingleOrDefaultAsync(x => x.RestaurantId == restaurant, ct);
        return subscription?.Covers(DateOnly.FromDateTime(clock.UtcNow)) == true
            ? Math.Clamp(settings.GetValue<int>($"Domains:PlanLimits:{subscription.PlanId:D}"), 0, 100) : 0;
    }

    private async Task<JsonDocument?> Resolve(Uri resolver, string name, string type, CancellationToken ct)
    {
        var request = new UriBuilder(resolver) { Query = "name=" + Uri.EscapeDataString(name) + "&type=" + type };
        using var result = await http.CreateClient("domain-resolver").GetAsync(request.Uri, ct);
        if (!result.IsSuccessStatusCode) return null;
        return await JsonDocument.ParseAsync(await result.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
    }

    private static IEnumerable<JsonElement> Answer(JsonDocument? document) =>
        document is not null && document.RootElement.ValueKind == JsonValueKind.Object &&
        document.RootElement.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.Number &&
        status.TryGetInt32(out var code) && code == 0 && document.RootElement.TryGetProperty("Answer", out var records) &&
        records.ValueKind == JsonValueKind.Array ? records.EnumerateArray().ToArray() : [];

    private static bool IsRecord(JsonElement record, string owner, int recordType) => record.ValueKind == JsonValueKind.Object &&
        record.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String &&
        string.Equals(name.GetString()?.TrimEnd('.'), owner, StringComparison.OrdinalIgnoreCase) &&
        record.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.Number &&
        type.TryGetInt32(out var number) && number == recordType;

    private static bool Matches(JsonElement record, string owner, byte[] hash) => IsRecord(record, owner, 16) &&
        record.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String &&
        data.GetString() is { Length: 66 } txt && txt[0] == '"' && txt[^1] == '"' &&
        CryptographicOperations.FixedTimeEquals(Hash(txt[1..^1]), hash);

    private async Task<RestaurantDomain> Find(Guid id, Guid version, CancellationToken ct)
    {
        var domain = await db.Set<RestaurantDomain>().SingleOrDefaultAsync(x => x.Id == id && !x.Removed, ct)
            ?? throw new NotFoundException("Restaurant domain", id);
        if (domain.Version != version) throw new ConflictException("Reload domain settings and retry.");
        return domain;
    }

    private void Audit(Guid actor, Guid id, string action) =>
        db.Add(new CommercialAudit { ActorId = actor, SubjectId = id, Action = action, OccurredUtc = clock.UtcNow });

    private static byte[] Hash(string challenge) => SHA256.HashData(Encoding.ASCII.GetBytes(challenge));
    private static void Require(PlatformProfile actor, string permission)
    {
        if (!actor.Permissions.Contains(permission)) throw new ForbiddenException("Domain access was denied.");
    }
}
