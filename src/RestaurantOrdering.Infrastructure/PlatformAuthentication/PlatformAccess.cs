namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public static class PlatformAccess
{
    public const string Scheme = "PlatformBearer";
    public const string Owner = "PlatformOwner";
    public const string Administrator = "PlatformAdministrator";
    public const string Support = "PlatformSupport";
    public const string Billing = "PlatformBilling";
    public const string Auditor = "PlatformAuditor";
    public const string ReadOwnProfile = "platform.profile.read";
    public const string ViewDashboard = "platform.dashboard.view";

    private static readonly IReadOnlyDictionary<string, string[]> Grants =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [Owner] = [ReadOwnProfile, ViewDashboard],
            [Administrator] = [ReadOwnProfile, ViewDashboard],
            [Support] = [ReadOwnProfile],
            [Billing] = [ReadOwnProfile],
            [Auditor] = [ReadOwnProfile]
        };

    public static IEnumerable<string> Roles => Grants.Keys;
    public static IEnumerable<string> DefinedPermissions => Grants.Values.SelectMany(permissions => permissions).Distinct(StringComparer.Ordinal);

    public static string[] Permissions(IEnumerable<string> roles) =>
        roles.Where(Grants.ContainsKey)
            .SelectMany(role => Grants[role])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
}

public sealed class PlatformJwtOptions
{
    public bool Enabled { get; set; }
    public string? PublicOrigin { get; set; }
    public string[] AllowedOrigins { get; set; } = [];
    public string Issuer { get; set; } = "RestaurantOrdering.Platform";
    public string Audience { get; set; } = "RestaurantOrdering.PlatformAdmin";
    public string SigningKey { get; set; } = "";
}
