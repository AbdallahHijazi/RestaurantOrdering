using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RestaurantOrdering.Infrastructure.Authentication;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Extensions;

public static class PlatformAuthenticationExtensions
{
    private const string DeniedPolicy = "platform.deny";
    private const string PermissionClaim = "platform_permission";
    internal const string CorsPolicy = "PlatformFrontend";
    internal const string LoginRateLimit = "platform-login";
    internal const string RefreshRateLimit = "platform-refresh";

    public static void AddPlatformAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<PlatformIdentityDbContext>(options => options.UseSqlServer(
            configuration.GetConnectionString("PlatformConnection"),
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformIdentityDbContext.Schema)));
        services.AddIdentityCore<PlatformUser>().AddRoles<PlatformRole>()
            .AddEntityFrameworkStores<PlatformIdentityDbContext>();
        // Register the original restaurant RoleManager and store independently of the platform store.
        services.AddScoped<PlatformSessions>();
        services.AddScoped<PlatformTeam>();
        services.AddScoped<PlatformMfa>();
        services.AddSingleton<IPlatformMfaSecretProtection, PlatformMfaSecretProtection>();
        services.AddSingleton<IPlatformInvitationProtection, PlatformInvitationProtection>();
        services.AddScoped<PlatformNotifications>();
        services.AddScoped<PlatformNotificationDelivery>();
        services.AddOptions<PlatformNotificationOptions>().BindConfiguration("PlatformNotifications");
        services.AddHostedService<PlatformNotificationWorker>();
        services.AddDataProtection();
        services.AddScoped<PlatformOwnerBootstrapper>();

        services.AddOptions<PlatformJwtOptions>().BindConfiguration("PlatformJwt")
            .Validate(options => !options.Enabled || IsValid(options, configuration),
                "Platform authentication requires a separate issuer, audience, key of at least 32 bytes and PlatformConnection.")
            .Validate(options => !options.Enabled || ((options.PublicOrigin is null || IsHttpsOrigin(options.PublicOrigin)) &&
                options.AllowedOrigins.All(IsHttpsOrigin)), "Platform origins must be explicit HTTPS origins.")
            .ValidateOnStart();

        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<PlatformJwtOptions>>((cors, settings) =>
            cors.AddPolicy(CorsPolicy, policy =>
            {
                var origins = settings.Value.AllowedOrigins;
                if (settings.Value.Enabled && origins.Length > 0)
                    policy.WithOrigins(origins).WithMethods("GET", "POST")
                        .WithHeaders("Authorization", "Content-Type", "X-Platform-Request", "Idempotency-Key").AllowCredentials();
            }));

        services.AddAuthentication().AddJwtBearer(PlatformAccess.Scheme);
        services.AddOptions<JwtBearerOptions>(PlatformAccess.Scheme)
            .Configure<IOptions<PlatformJwtOptions>>((options, settings) =>
            {
                var platform = settings.Value;
                JwtSigningKeyHelper.TryGetSigningKeyBytes(platform.SigningKey, out var key);
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = platform.Issuer,
                    ValidAudience = platform.Audience,
                    IssuerSigningKey = platform.Enabled ? new SymmetricSecurityKey(key) : null,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateIssuerSigningKey = true,
                    ValidateAudience = true,
                    ValidateIssuer = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (!platform.Enabled) context.NoResult();
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal!;
                        var services = context.HttpContext.RequestServices;
                        if (!Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId) ||
                            !Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sid), out var sessionId) ||
                            await services.GetRequiredService<PlatformSessions>().AuthenticateAsync(
                                userId, sessionId, context.HttpContext.RequestAborted) is not { } user)
                        {
                            context.Fail("Platform session is invalid.");
                            return;
                        }

                        context.HttpContext.Items[typeof(PlatformProfile)] = user;
                        var identity = (ClaimsIdentity)principal.Identity!;
                        foreach (var claim in identity.FindAll(PermissionClaim).ToArray())
                            identity.RemoveClaim(claim);
                        identity.AddClaims(user.Permissions.Select(permission => new Claim(PermissionClaim, permission)));
                    },
                    OnChallenge = context => AuditDenialAsync(context.HttpContext),
                    OnForbidden = context => AuditDenialAsync(context.HttpContext)
                };
            });

        var authorization = services.AddAuthorizationBuilder()
            .AddPolicy(DeniedPolicy, policy => policy.AddAuthenticationSchemes(PlatformAccess.Scheme)
                .RequireAssertion(_ => false));
        foreach (var permission in PlatformAccess.DefinedPermissions)
        {
            authorization.AddPolicy(permission, policy => policy.AddAuthenticationSchemes(PlatformAccess.Scheme)
                .RequireAuthenticatedUser().RequireClaim(PermissionClaim, permission));
        }

        services.AddRateLimiter(options =>
        {
            options.AddPolicy(LoginRateLimit, context => Limit(context, 8));
            options.AddPolicy(RefreshRateLimit, context => Limit(context, 30));
            options.AddPolicy("platform-domain-verification", context => Limit(context, 6));
        });
    }

    public static void AddPlatformAuthorizationBoundary(this ControllerActionEndpointConventionBuilder controllers) =>
        controllers.Add(endpoint =>
        {
            if (endpoint is not RouteEndpointBuilder route ||
                !IsPlatformPath(new PathString("/" + route.RoutePattern.RawText?.TrimStart('/'))) ||
                endpoint.Metadata.OfType<IAllowAnonymous>().Any() ||
                endpoint.Metadata.OfType<IAuthorizeData>().Any(data => PlatformAccess.DefinedPermissions.Contains(data.Policy, StringComparer.Ordinal)))
            {
                return;
            }

            endpoint.Metadata.Add(new AuthorizeAttribute(DeniedPolicy));
        });

    internal static bool IsPlatformPath(PathString path) => path.StartsWithSegments("/api/v1/platform");

    internal static bool IsAllowedMutationOrigin(HttpRequest request, PlatformJwtOptions settings)
    {
        if (!request.Headers.TryGetValue("Origin", out var value))
            return true; // Non-browser clients still require the custom request header.

        if (value.Count != 1 || value[0] is not { } origin || !IsHttpsOrigin(origin))
            return false;

        var localOrigin = settings.PublicOrigin ?? $"{request.Scheme}://{request.Host}";
        return string.Equals(origin, localOrigin, StringComparison.OrdinalIgnoreCase) ||
            settings.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsHttpsOrigin(string origin) =>
        !origin.Contains('*') && Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) &&
        string.IsNullOrEmpty(uri.UserInfo);

    private static RateLimitPartition<string> Limit(HttpContext context, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) });

    private static Task AuditDenialAsync(HttpContext context)
    {
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PlatformSecurity")
            .LogWarning("Platform access denied. Trace {TraceId}.", context.TraceIdentifier);
        return Task.CompletedTask;
    }

    private static bool IsValid(PlatformJwtOptions options, IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration.GetConnectionString("PlatformConnection")) &&
        !string.IsNullOrWhiteSpace(options.Issuer) && options.Issuer != configuration["Jwt:Issuer"] &&
        !string.IsNullOrWhiteSpace(options.Audience) && options.Audience != configuration["Jwt:Audience"] &&
        JwtSigningKeyHelper.TryGetSigningKeyBytes(options.SigningKey, out var platformKey) &&
        JwtSigningKeyHelper.TryGetSigningKeyBytes(configuration["Jwt:SigningKey"], out var restaurantKey) &&
        !CryptographicOperations.FixedTimeEquals(platformKey, restaurantKey);
}

internal sealed class PlatformMfaSecretProtection(IDataProtectionProvider provider) : IPlatformMfaSecretProtection
{
    public byte[] Protect(Guid user, byte[] key) => Protector(user).Protect(key);
    public byte[] Unprotect(Guid user, byte[] key) => Protector(user).Unprotect(key);
    private IDataProtector Protector(Guid user) => provider.CreateProtector("RestaurantOrdering.Platform.Totp.v1", user.ToString("N"));
}

internal sealed class PlatformInvitationProtection(IDataProtectionProvider provider) : IPlatformInvitationProtection
{
    public byte[] Protect(Guid user, byte[] key) => Protector(user).Protect(key);
    public byte[] Unprotect(Guid user, byte[] key) => Protector(user).Unprotect(key);
    private IDataProtector Protector(Guid user) => provider.CreateProtector("RestaurantOrdering.Platform.PasswordInvitation.v1", user.ToString("N"));
}
