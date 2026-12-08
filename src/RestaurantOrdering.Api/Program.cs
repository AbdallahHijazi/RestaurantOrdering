using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using RestaurantOrdering.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Api.Services;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Infrastructure.Authentication;
using RestaurantOrdering.Infrastructure;
using RestaurantOrdering.Infrastructure.Persistence.Seed;
using Microsoft.IdentityModel.Tokens;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

var builder = WebApplication.CreateBuilder(args);
if (File.Exists("/run/config/production.json"))
{
    builder.Configuration.AddJsonFile("/run/config/production.json", optional: false, reloadOnChange: false);
    builder.Configuration.AddEnvironmentVariables();
}
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
var deployment = builder.Configuration.GetValue<bool>("Deployment:Enabled");
if (deployment)
{
    RestaurantOrdering.Api.Extensions.ProductionDeployment.Configure(builder);
}
builder.Services.AddHealthChecks();

builder.Services.AddControllers();
builder.Services.AddPlatformAuthentication(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddIdentityCore<ApplicationUser>().AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromMinutes(30));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<Microsoft.Extensions.Options.IOptions<JwtOptions>>((jwtBearerOptions, jwtOptionsAccessor) =>
    {
        var jwtOptions = jwtOptionsAccessor.Value;

        if (string.IsNullOrWhiteSpace(jwtOptions.Issuer))
        {
            throw new InvalidOperationException("Jwt:Issuer must be configured.");
        }

        if (string.IsNullOrWhiteSpace(jwtOptions.Audience))
        {
            throw new InvalidOperationException("Jwt:Audience must be configured.");
        }

        if (!JwtSigningKeyHelper.TryGetSigningKeyBytes(jwtOptions.SigningKey, out var signingKeyBytes))
        {
            throw new InvalidOperationException("Jwt:SigningKey must be configured with at least 32 bytes.");
        }

        jwtBearerOptions.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                if (context.Principal is not { } principal || !principal.IsInRole(ApplicationRoles.RestaurantOwner) ||
                    !Guid.TryParse(principal.FindFirst("restaurant_id")?.Value, out var restaurantId))
                    return;
                var access = context.HttpContext.RequestServices
                    .GetRequiredService<RestaurantOrdering.Infrastructure.Commercial.CommercialAccess>();
                if (!Guid.TryParse(principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId) ||
                    !await access.OwnerSessionIsCurrentAsync(userId, restaurantId,
                        principal.FindFirst("credential_version")?.Value, context.HttpContext.RequestAborted))
                    context.Fail("The restaurant owner session is no longer valid.");
            }
        };

        jwtBearerOptions.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(ApplicationPolicies.PlatformAiBudgetAdministration, policy =>
        policy.RequireRole(ApplicationRoles.PlatformAiBudgetAdministrator));
    options.AddPolicy(ApplicationPolicies.PlatformAiBudgetRead, policy =>
        policy.RequireRole(ApplicationRoles.PlatformAiUsageReader, ApplicationRoles.PlatformAiBudgetAdministrator,
            ApplicationRoles.PlatformAiBudgetReconciler));
    options.AddPolicy(ApplicationPolicies.PlatformAiBudgetReconciliation, policy =>
        policy.RequireRole(ApplicationRoles.PlatformAiBudgetReconciler));

    options.AddPolicy(ApplicationPolicies.RestaurantOwnerOnly, policy =>
        policy.RequireRole(ApplicationRoles.RestaurantOwner));

    options.AddPolicy(ApplicationPolicies.RestaurantDashboardAccess, policy =>
        policy.RequireRole(
            ApplicationRoles.RestaurantOwner,
            ApplicationRoles.RestaurantManager));

    options.AddPolicy(ApplicationPolicies.KitchenDashboardAccess, policy =>
        policy.RequireRole(
            ApplicationRoles.RestaurantOwner,
            ApplicationRoles.RestaurantManager,
            ApplicationRoles.KitchenManager));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.OnRejected = async (context, cancellationToken) =>
    {
        var httpContext = context.HttpContext;
        if (PlatformAuthenticationExtensions.IsPlatformPath(httpContext.Request.Path))
        {
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PlatformSecurity")
                .LogWarning("Platform request rate limited. Trace {TraceId}.", httpContext.TraceIdentifier);
        }


        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        httpContext.Response.ContentType = "application/problem+json";

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many requests.",
            Detail = "Too many requests. Please try again later.",
            Instance = httpContext.Request.Path
        };

        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;

        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
    };

    options.AddPolicy("public-read", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("public-order", httpContext =>
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var hostEnvironment = httpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        var useRelaxedTestingRateLimits =
            hostEnvironment.IsEnvironment("Testing") &&
            !configuration.GetValue<bool>("Testing:UseStrictRateLimits");

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = useRelaxedTestingRateLimits ? 1000 : 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    options.AddPolicy("admin-upload", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("auth-login", httpContext =>
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var hostEnvironment = httpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        var useRelaxedTestingRateLimits =
            hostEnvironment.IsEnvironment("Testing") &&
            !configuration.GetValue<bool>("Testing:UseStrictRateLimits");

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = useRelaxedTestingRateLimits ? 1000 : 8,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    options.AddPolicy("register-owner", httpContext =>
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var hostEnvironment = httpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        var useRelaxedTestingRateLimits =
            hostEnvironment.IsEnvironment("Testing") &&
            !configuration.GetValue<bool>("Testing:UseStrictRateLimits");

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = useRelaxedTestingRateLimits ? 1000 : 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    options.AddPolicy("restaurant-user-management", httpContext =>
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var hostEnvironment = httpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        var useRelaxedTestingRateLimits =
            hostEnvironment.IsEnvironment("Testing") &&
            !configuration.GetValue<bool>("Testing:UseStrictRateLimits");

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "anonymous",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = useRelaxedTestingRateLimits ? 1000 : 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy
            .AllowAnyHeader()
            .AllowAnyMethod();
        if (!deployment) policy.AllowAnyOrigin();
        else
        {
            var origin = builder.Configuration["Deployment:RestaurantOrigin"];
            if (!string.IsNullOrEmpty(origin)) policy.WithOrigins(origin);
        }
    });
});

var app = builder.Build();

if (args is ["--migrate-deployment-databases"])
{
    if (!deployment) throw new InvalidOperationException("The deployment migration command requires Deployment__Enabled.");
    await ProductionDeployment.MigrateAsync(app.Services);
    return;
}

if (args is ["--set-deployment-ai-baseline"])
{
    if (!deployment) throw new InvalidOperationException("The budget baseline command requires Deployment__Enabled.");
    await using var scope = app.Services.CreateAsyncScope();
    Environment.ExitCode = await ProductionDeployment.SetAiBaselineAsync(scope.ServiceProvider) ? 0 : 1;
    return;
}

if (args.FirstOrDefault() is "--grant-platform-ai-role" or "--grant-platform-finance-role" or "--grant-platform-team-role")
{
    if (args is not [_, var targetId, var role])
    {
        app.Logger.LogWarning("Use the offline role grant command with an account ID and role.");
        Environment.ExitCode = 1;
        return;
    }

    await using var scope = app.Services.CreateAsyncScope();
    var granted = args[0] switch
    {
        "--grant-platform-finance-role" => await PlatformAiRoleProvisioning.GrantFinanceAsync(scope.ServiceProvider, targetId, role),
        "--grant-platform-team-role" => await PlatformAiRoleProvisioning.GrantTeamAsync(scope.ServiceProvider, targetId, role),
        _ => await PlatformAiRoleProvisioning.GrantAsync(scope.ServiceProvider, targetId, role)
    };
    Environment.ExitCode = granted ? 0 : 1;
    return;
}

if (args is ["--bootstrap-platform-owner"])
{
    var bootstrapEmail = Environment.GetEnvironmentVariable("PLATFORM_BOOTSTRAP_EMAIL") ?? "";
    var bootstrapPassword = Environment.GetEnvironmentVariable("PLATFORM_BOOTSTRAP_PASSWORD") ?? "";
    await using var scope = app.Services.CreateAsyncScope();
    var bootstrap = scope.ServiceProvider.GetRequiredService<PlatformOwnerBootstrapper>();
    Environment.ExitCode = await bootstrap.CreateAsync(bootstrapEmail, bootstrapPassword) ? 0 : 1;
    return;
}


// Configure the HTTP request pipeline.

if (deployment)
{
    app.Use(CustomDomainIngress.CaptureProxyAsync);
    app.UseForwardedHeaders();
    app.Use(ProductionDeployment.CheckIngressAsync);
}
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}


app.UseWhen(context => PlatformAuthenticationExtensions.IsPlatformPath(context.Request.Path),
    platform => platform.UseCors(PlatformAuthenticationExtensions.CorsPolicy));
app.UseWhen(context => !PlatformAuthenticationExtensions.IsPlatformPath(context.Request.Path),
    restaurants => restaurants.UseCors("Frontend"));
app.UseApiExceptionHandling();
if (app.Environment.IsDevelopment())
{
    app.UseDevelopmentOnlyAdminAccessGuard();
}
if (!deployment) app.UseHttpsRedirection();

if (deployment) app.Use(CustomDomainIngress.CheckAsync);

app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }
});

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new() { Predicate = entry => entry.Tags.Contains("ready") }).AllowAnonymous();
app.MapControllers().AddPlatformAuthorizationBoundary();

await app.Services.InitializeApplicationRolesAsync();

if (app.Environment.IsDevelopment())
{
    await app.Services.SeedDevelopmentDataAsync();
}

app.Run();
public partial class Program;
