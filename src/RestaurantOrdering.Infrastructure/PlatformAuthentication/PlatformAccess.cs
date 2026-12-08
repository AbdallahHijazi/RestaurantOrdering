namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public static class PlatformAccess
{
    public const string Scheme = "PlatformBearer";
    public const string TeamReader = "PlatformTeamReader";
    public const string TeamOperator = "PlatformTeamOperator";
    public const string NotificationReader = "PlatformNotificationReader";
    public const string SupportAgent = "PlatformSupportAgent";
    public const string SupportManager = "PlatformSupportManager";
    public const string DomainOperator = "PlatformDomainOperator";
    public const string DomainPublisher = "PlatformDomainPublisher";
    public const string ReadSupport = "platform.support.read";
    public const string WriteSupport = "platform.support.write";
    public const string AssignSupport = "platform.support.assign";
    public const string ConfigureSupport = "platform.support.configure";
    public const string ReadDomains = "platform.domains.read";
    public const string WriteDomains = "platform.domains.write";
    public const string VerifyDomains = "platform.domains.verify";
    public const string PublishDomains = "platform.domains.publish";
    public const string ConfigureDomains = "platform.domains.configure";
    public const string ReadNotifications = "platform.notifications.read";
    public const string ReadTeam = "platform.team.read";
    public const string WriteTeam = "platform.team.write";
    public const string ReadRoles = "platform.roles.read";
    public const string WriteRoles = "platform.roles.write";
    public const string ReadAccountAudit = "platform.team.audit.read";
    public const string Owner = "PlatformOwner";
    public const string Administrator = "PlatformAdministrator";
    public const string Support = "PlatformSupport";
    public const string Billing = "PlatformBilling";
    public const string Auditor = "PlatformAuditor";
    public const string AiObserver = "PlatformAiObserver";
    public const string AiBudgetOperator = "PlatformAiBudgetOperator";
    public const string AiSettlementOperator = "PlatformAiSettlementOperator";
    public const string Restaurants = "platform.commercial.restaurants";
    public const string Customers = "platform.commercial.customers";
    public const string Plans = "platform.commercial.plans";
    public const string Subscriptions = "platform.commercial.subscriptions";
    public const string Payments = "platform.commercial.payments";
    public const string FinanceRead = "platform.finance.read";
    public const string FinanceCreate = "platform.finance.create";
    public const string FinanceIssue = "platform.finance.issue";
    public const string FinanceCorrect = "platform.finance.correct";
    public const string FinanceRefund = "platform.finance.refund";
    public const string FinanceExport = "platform.finance.export";
    public const string FinanceReader = "PlatformFinanceReader";
    public const string FinanceClerk = "PlatformFinanceClerk";
    public const string FinanceIssuer = "PlatformFinanceIssuer";
    public const string FinanceCorrector = "PlatformFinanceCorrector";
    public const string FinanceRefundOperator = "PlatformFinanceRefundOperator";
    public const string FinanceExporter = "PlatformFinanceExporter";
    public const string OwnerAccess = "platform.commercial.owner-access";
    public const string ReadOwnProfile = "platform.profile.read";
    public const string ViewDashboard = "platform.dashboard.view";
    public const string ReadAiOperations = "platform.ai.read";
    public const string WriteRestaurantAiBudget = "platform.ai.budgets.restaurant.write";
    public const string ReconcileAiOperations = "platform.ai.reconcile";

    private static readonly IReadOnlyDictionary<string, string[]> Grants =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [Owner] = [ReadOwnProfile, ViewDashboard, Restaurants, Customers, Plans, Subscriptions, Payments, OwnerAccess],
            [Administrator] = [ReadOwnProfile, ViewDashboard, Restaurants, Customers],
            [Support] = [ReadOwnProfile],
            [Billing] = [ReadOwnProfile],
            [Auditor] = [ReadOwnProfile],
            [AiObserver] = [ReadOwnProfile, ReadAiOperations],
            [AiBudgetOperator] = [ReadOwnProfile, ReadAiOperations, WriteRestaurantAiBudget],
            [AiSettlementOperator] = [ReadOwnProfile, ReadAiOperations, ReconcileAiOperations],
            [FinanceReader] = [ReadOwnProfile, FinanceRead],
            [FinanceClerk] = [ReadOwnProfile, FinanceRead, FinanceCreate],
            [FinanceIssuer] = [ReadOwnProfile, FinanceRead, FinanceIssue],
            [FinanceCorrector] = [ReadOwnProfile, FinanceRead, FinanceCorrect],
            [FinanceRefundOperator] = [ReadOwnProfile, FinanceRead, FinanceRefund],
            [FinanceExporter] = [ReadOwnProfile, FinanceRead, FinanceExport],
            [TeamReader] = [ReadOwnProfile, ReadTeam, ReadRoles],
            [TeamOperator] = [ReadOwnProfile, ReadTeam, WriteTeam, ReadRoles, WriteRoles, ReadAccountAudit],
            [NotificationReader] = [ReadOwnProfile, ReadNotifications],
            [SupportAgent] = [ReadOwnProfile, ReadSupport, WriteSupport],
            [SupportManager] = [ReadOwnProfile, ReadSupport, WriteSupport, AssignSupport, ConfigureSupport],
            [DomainOperator] = [ReadOwnProfile, ReadDomains, WriteDomains, VerifyDomains],
            [DomainPublisher] = [ReadOwnProfile, ReadDomains, PublishDomains, ConfigureDomains]
        };

    public static IEnumerable<string> Roles => Grants.Keys;
    public static bool IsReservedRole(string role) => Grants.Keys.Contains(role, StringComparer.OrdinalIgnoreCase);
    public static bool IsDelegable(string permission) =>
        DefinedPermissions.Contains(permission, StringComparer.Ordinal) &&
        !(permission.StartsWith("platform.team.", StringComparison.Ordinal) ||
          permission.StartsWith("platform.roles.", StringComparison.Ordinal));
    public static bool IsFinanceRole(string role) => role is FinanceReader or FinanceClerk or FinanceIssuer
        or FinanceCorrector or FinanceRefundOperator or FinanceExporter;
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
    public string[] MfaRequiredRoles { get; set; } = [];
    public bool Enabled { get; set; }
    public string? PublicOrigin { get; set; }
    public string[] AllowedOrigins { get; set; } = [];
    public string Issuer { get; set; } = "RestaurantOrdering.Platform";
    public string Audience { get; set; } = "RestaurantOrdering.PlatformAdmin";
    public string SigningKey { get; set; } = "";
}
