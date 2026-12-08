using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Infrastructure.Authentication;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Extensions;

internal static class ProductionDeployment
{
    internal static void Configure(WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        if (!builder.Environment.IsProduction())
            throw new InvalidOperationException("Deployment requires the Production environment.");
        if (!IPAddress.TryParse(config["Deployment:ProxyAddress"], out var proxy))
            throw new InvalidOperationException("Set Deployment__ProxyAddress to the trusted gateway address.");
        var platform = Origin(config, "PlatformJwt:PublicOrigin");
        var restaurant = Origin(config, "Deployment:RestaurantOrigin");
        var console = Origin(config, "Deployment:RestaurantAdminOrigin");
        if (new[] { platform.Host, restaurant.Host, console.Host }.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3)
            throw new InvalidOperationException("Production public, restaurant console and platform console hosts must be distinct.");
        if (!config.GetValue<bool>("PlatformJwt:Enabled") ||
            !JwtSigningKeyHelper.TryGetSigningKeyBytes(config["Jwt:SigningKey"], out _))
            throw new InvalidOperationException("Configure the restaurant JWT and enable the independent platform JWT.");

        var restaurantDb = DeploymentDatabase(config, "DefaultConnection");
        var platformDb = DeploymentDatabase(config, "PlatformConnection");
        if (restaurantDb.DataSource.Equals(platformDb.DataSource, StringComparison.OrdinalIgnoreCase) &&
            restaurantDb.InitialCatalog.Equals(platformDb.InitialCatalog, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use separate databases for restaurant data and Platform Identity.");

        var provider = config["TranslationProvider:Provider"] ?? "NoOp";
        if (!provider.Equals("NoOp", StringComparison.OrdinalIgnoreCase) &&
            (!provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) ||
             !config.GetValue<bool>("Commercial:Enabled") ||
             !string.Equals(config["TranslationProvider:Budgets:Mode"], "Enforced", StringComparison.OrdinalIgnoreCase) ||
             config["TranslationProvider:Budgets:Currency"] is not { Length: 3 } ||
             !config.GetSection("TranslationProvider:Budgets:ModelBounds").GetChildren().Any() ||
             !config.GetSection("TranslationProvider:UsagePricing:Prices").GetChildren().Any()))
            throw new InvalidOperationException("Paid translation requires metered OpenAI, commercial enforcement, currency and model bounds.");

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            options.KnownProxies.Add(proxy);
            options.ForwardLimit = 1;
        });
        builder.Services.AddDataProtection().SetApplicationName("RestaurantOrdering")
            .PersistKeysToFileSystem(new DirectoryInfo("/app/data/keys"));
        builder.Services.AddHealthChecks().AddCheck<DeploymentDatabaseHealth>("databases",
            tags: ["ready"]);
    }

    private static Microsoft.Data.SqlClient.SqlConnectionStringBuilder DeploymentDatabase(IConfiguration config, string key)
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(config.GetConnectionString(key));
        if (string.IsNullOrWhiteSpace(connection.DataSource) || string.IsNullOrWhiteSpace(connection.InitialCatalog) ||
            connection.DataSource.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) ||
            connection.InitialCatalog.Equals("master", StringComparison.OrdinalIgnoreCase) ||
            connection.Encrypt == Microsoft.Data.SqlClient.SqlConnectionEncryptOption.Optional)
            throw new InvalidOperationException($"Set a dedicated encrypted SQL Server connection for {key}.");
        return connection;
    }

    private static Uri Origin(IConfiguration config, string key)
    {
        var value = config[key];
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            value != uri.GetLeftPart(UriPartial.Authority) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException($"Configure an explicit HTTPS origin for {key}.");
        return uri;
    }

    internal static async Task CheckIngressAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path;
        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        if (path.StartsWithSegments("/api/v1/platform", StringComparison.OrdinalIgnoreCase) &&
            (!context.Request.IsHttps ||
             !context.Request.Host.Host.Equals(new Uri(config["PlatformJwt:PublicOrigin"]!).Host, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if ((path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWithSegments("/api/v1/admin", StringComparison.OrdinalIgnoreCase)) &&
            (!context.Request.IsHttps ||
             !context.Request.Host.Host.Equals(new Uri(config["Deployment:RestaurantAdminOrigin"]!).Host, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if ((HttpMethods.IsPost(context.Request.Method) &&
             path.Equals("/api/v1/auth/register-owner", StringComparison.OrdinalIgnoreCase)) ||
            (!HttpMethods.IsGet(context.Request.Method) &&
             path.StartsWithSegments("/api/v1/admin/ai-budgets", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
    }

    internal static async Task<bool> SetAiBaselineAsync(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DeploymentAiBaseline");
        var users = services.GetRequiredService<UserManager<PlatformUser>>();
        var email = Environment.GetEnvironmentVariable("AI_BASELINE_OWNER_EMAIL");
        var password = Environment.GetEnvironmentVariable("AI_BASELINE_OWNER_PASSWORD");
        var user = string.IsNullOrWhiteSpace(email) ? null : await users.FindByEmailAsync(email);
        if (user is not { IsActive: true } || string.IsNullOrWhiteSpace(password) ||
            !await users.IsInRoleAsync(user, PlatformAccess.Owner) ||
            await users.IsLockedOutAsync(user) || !await users.CheckPasswordAsync(user, password))
        {
            logger.LogWarning("Deployment AI baseline authorization failed.");
            return false;
        }

        BaselineRequest? change;
        try
        {
            change = System.Text.Json.JsonSerializer.Deserialize<BaselineRequest>(
                Environment.GetEnvironmentVariable("AI_BASELINE_POLICY") ?? "",
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        }
        catch (System.Text.Json.JsonException)
        {
            logger.LogWarning("Deployment AI baseline policy has an invalid format.");
            return false;
        }

        if (change is null || change.Scope is not (AiBudgetScope.Platform or AiBudgetScope.RestaurantDefault) ||
            change.Period == default || change.Limits is null || string.IsNullOrWhiteSpace(change.Reason))
        {
            logger.LogWarning("Deployment AI baseline requires the platform or default restaurant scope.");
            return false;
        }

        var management = services.GetRequiredService<IAiBudgetManagement>();
        await management.SetAsync(new(change.Scope, null, change.Period), change.Limits,
            user.Id, change.Reason, CancellationToken.None);
        logger.LogInformation("Deployment AI baseline scope {Scope} saved by Platform Owner {ActorId}.", change.Scope, user.Id);
        return true;
    }

    private sealed record BaselineRequest(AiBudgetScope Scope, DateOnly Period, AiBudgetLimits Limits, string Reason);

    internal static async Task MigrateAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>().Database.MigrateAsync();
    }
}

internal sealed class DeploymentDatabaseHealth(IServiceScopeFactory scopes) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var restaurant = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        return await restaurant.Database.CanConnectAsync(cancellationToken) && await platform.Database.CanConnectAsync(cancellationToken)
            ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy()
            : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy();
    }
}
