using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class PlatformAuthenticationTests : IAsyncLifetime
{
    private const string Auth = "/api/v1/platform/auth";
    private const string Dashboard = "/api/v1/platform/dashboard";
    private const string OwnerEmail = "platform.owner@test.local";
    private const string Password = "Owner-test-password!123";
    private const string PlatformKey = "platform-integration-test-signing-key-only-456";
    private const string Issuer = "RestaurantOrdering.Platform";
    private const string Audience = "RestaurantOrdering.PlatformAdmin";

    private readonly TestWebApplicationFactory _baseFactory = new();
    private static string SqlServerInstance => Environment.GetEnvironmentVariable("PLATFORM_PHASE2_TEST_SQLSERVER_INSTANCE") switch
    {
        null or "lpc:localhost" => "lpc:localhost",
        @"(localdb)\MSSQLLocalDB" => @"(localdb)\MSSQLLocalDB",
        _ => throw new InvalidOperationException("Use an isolated local SQL Server test instance.")
    };

    private readonly string _database = $"RestaurantOrdering_PlatformPhase2_Test_{Guid.NewGuid():N}";
    private readonly bool _sqlServer = Environment.GetEnvironmentVariable("PLATFORM_PHASE2_TEST_SQLSERVER") == "1";
    private WebApplicationFactory<Program> _factory = null!;
    private bool _platformDatabaseInitialized;
    private SqliteConnection? _sqliteAnchor;
    private readonly RefreshWriteBarrier _refreshBarrier = new();

    public async Task InitializeAsync()
    {
        var sqliteConnection = $"Data Source={_database};Mode=Memory;Cache=Shared;Pooling=False";
        if (!_sqlServer)
        {
            _sqliteAnchor = new SqliteConnection(sqliteConnection);
            await _sqliteAnchor.OpenAsync();
        }

        _factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["PlatformJwt:Enabled"] = "true",
                    ["PlatformJwt:SigningKey"] = PlatformKey,
                    ["PlatformJwt:AllowedOrigins:0"] = "https://trusted-platform.test",
                    ["PlatformJwt:PublicOrigin"] = "https://localhost",
                    ["ConnectionStrings:PlatformConnection"] =
                        $"Server={SqlServerInstance};Database={_database};Integrated Security=True;TrustServerCertificate=True;Encrypt=False"
                }));

            builder.ConfigureServices(services => services.AddControllers()
                .AddApplicationPart(typeof(UnconfiguredPlatformTestController).Assembly));

            if (_sqlServer)
                builder.ConfigureServices(services => services.AddDbContext<PlatformIdentityDbContext>(
                    options => options.AddInterceptors(_refreshBarrier)));

            if (!_sqlServer)
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<PlatformIdentityDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<PlatformIdentityDbContext>>();
                    services.AddDbContext<PlatformIdentityDbContext>(options =>
                        options.UseSqlite(sqliteConnection));
                });
            }
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        if (_sqlServer)
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();
        _platformDatabaseInitialized = true;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_sqlServer && _platformDatabaseInitialized)
            {
                await using var scope = _factory.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>().Database.EnsureDeletedAsync();
            }
        }
        finally
        {
            if (_factory is not null) await _factory.DisposeAsync();
            await _baseFactory.DisposeAsync();
            if (_sqliteAnchor is not null) await _sqliteAnchor.DisposeAsync();
        }
    }

    [Fact]
    public async Task Bootstrap_CreatesExactlyOneOwnerAndCanNeverBeRepeated()
    {
        if (_sqlServer)
        {
            var results = await Task.WhenAll(BootstrapAsync(OwnerEmail), BootstrapAsync("second@test.local"));
            Assert.Single(results, result => result);
        }
        else
        {
            Assert.True(await BootstrapAsync(OwnerEmail));
        }

        Assert.False(await BootstrapAsync("third@test.local"));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        var user = Assert.Single(await db.Users.ToListAsync());
        var users = scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
        Assert.True(await users.IsInRoleAsync(user, PlatformAccess.Owner));
        Assert.Single(await db.Bootstrap.ToListAsync());
        Assert.Equal(PlatformAccess.Roles.Order(StringComparer.Ordinal),
            (await db.Roles.Select(role => role.Name!).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Login_ReturnsSameFailureForUnknownWrongPasswordAndDisabledAccounts()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        using var wrong = await LoginAsync(client, OwnerEmail, "wrong-password");
        using var unknown = await LoginAsync(client, "unknown@test.local", Password);
        await ChangeUserAsync(OwnerEmail, async (manager, user) =>
        {
            user.IsActive = false;
            Assert.True((await manager.UpdateAsync(user)).Succeeded);
        });
        using var disabled = await LoginAsync(client, OwnerEmail, Password);

        foreach (var response in new[] { wrong, unknown, disabled })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Unauthorized", body.GetProperty("title").GetString());
        }

        using var publicRegistration = await PostAsync(client, Auth + "/register");
        Assert.Equal(HttpStatusCode.NotFound, publicRegistration.StatusCode);
    }

    [Fact]
    public async Task Tokens_AreIsolatedFromRestaurantAndLegacyAiRoles()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        await TestDataSeeder.SeedAsync(_factory.Services);
        using var client = CreateClient();
        var platform = await SignInAsync(client, OwnerEmail);
        await using var scope = _factory.Services.CreateAsyncScope();
        var legacyUsers = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        const string aiEmail = "legacy-ai@test.local";
        var legacyAiUser = new ApplicationUser { Id = Guid.NewGuid(), Email = aiEmail, UserName = aiEmail };
        Assert.True((await legacyUsers.CreateAsync(legacyAiUser, Password)).Succeeded);
        Assert.True((await legacyUsers.AddToRoleAsync(legacyAiUser, ApplicationRoles.PlatformAiUsageReader)).Succeeded);
        using var legacyAiLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = aiEmail, Password });
        legacyAiLogin.EnsureSuccessStatusCode();
        var legacyToken = (await legacyAiLogin.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;
        using var legacyAiOnPlatform = await GetAsync(client, Auth + "/me", legacyToken);
        using var platformOnLegacyAi = await GetAsync(client, "/api/v1/admin/ai-operations/overview", platform.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, legacyAiOnPlatform.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, platformOnLegacyAi.StatusCode);
        using var restaurant = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { Email = TestDataSeeder.OwnerAEmail, Password = TestDataSeeder.CorrectPassword });
        restaurant.EnsureSuccessStatusCode();
        var restaurantToken = (await restaurant.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;
        using var platformOnRestaurant = await GetAsync(client,
            $"/api/v1/admin/restaurants/{TestDataSeeder.RestaurantAId}/customers", platform.AccessToken);
        using var restaurantOnPlatform = await GetAsync(client, Auth + "/me", restaurantToken);
        using var restaurantOnRestaurant = await GetAsync(client,
            $"/api/v1/admin/restaurants/{TestDataSeeder.RestaurantAId}/customers", restaurantToken);
        using var platformViaRestaurantLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { Email = OwnerEmail, Password });
        using var restaurantViaPlatformLogin = await LoginAsync(client, TestDataSeeder.OwnerAEmail, TestDataSeeder.CorrectPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, platformOnRestaurant.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, restaurantOnPlatform.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restaurantOnRestaurant.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, platformViaRestaurantLogin.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, restaurantViaPlatformLogin.StatusCode);
    }

    [Fact]
    public async Task NewPlatformEndpointWithoutAnExplicitPolicyIsDeniedByDefault()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        const string route = "/api/v1/platform/unconfigured-test";
        using var anonymous = await client.GetAsync(route);
        using var owner = await GetAsync(client, route, session.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, owner.StatusCode);
    }

    public static IEnumerable<object[]> DashboardRoleCases => PlatformAccess.Roles.Select(role => new object[] { role });

    [Theory]
    [MemberData(nameof(DashboardRoleCases))]
    public async Task RolePolicy_GrantsTheDashboardOnlyToItsAuthorizedRoles(string role)
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var email = role == PlatformAccess.Owner ? OwnerEmail : $"{role}@test.local";
        if (role != PlatformAccess.Owner) await CreateUserAsync(email, role);
        var session = await SignInAsync(client, email);
        using var me = await GetAsync(client, Auth + "/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var profile = await me.Content.ReadFromJsonAsync<PlatformProfile>();
        Assert.Equal(new[] { role }, profile!.Roles);
        var dashboardGranted = role is PlatformAccess.Owner or PlatformAccess.Administrator;
        var permissions = role switch
        {
            PlatformAccess.Owner => new[] { PlatformAccess.Restaurants, PlatformAccess.Customers, PlatformAccess.Plans,
                PlatformAccess.Subscriptions, PlatformAccess.Payments, PlatformAccess.OwnerAccess, PlatformAccess.ViewDashboard,
                PlatformAccess.ReadOwnProfile }.Order(StringComparer.Ordinal).ToArray(),
            PlatformAccess.Administrator => new[] { PlatformAccess.Customers, PlatformAccess.Restaurants,
                PlatformAccess.ViewDashboard, PlatformAccess.ReadOwnProfile },
            PlatformAccess.AiObserver => new[] { PlatformAccess.ReadAiOperations, PlatformAccess.ReadOwnProfile },
            PlatformAccess.AiBudgetOperator => new[] { PlatformAccess.WriteRestaurantAiBudget, PlatformAccess.ReadAiOperations, PlatformAccess.ReadOwnProfile },
            PlatformAccess.AiSettlementOperator => new[] { PlatformAccess.ReadAiOperations, PlatformAccess.ReconcileAiOperations, PlatformAccess.ReadOwnProfile },
            PlatformAccess.FinanceReader => new[] { PlatformAccess.FinanceRead, PlatformAccess.ReadOwnProfile },
            PlatformAccess.FinanceClerk => new[] { PlatformAccess.FinanceCreate, PlatformAccess.FinanceRead, PlatformAccess.ReadOwnProfile },
            PlatformAccess.FinanceIssuer => new[] { PlatformAccess.FinanceIssue, PlatformAccess.FinanceRead, PlatformAccess.ReadOwnProfile },
            PlatformAccess.FinanceCorrector => new[] { PlatformAccess.FinanceCorrect, PlatformAccess.FinanceRead, PlatformAccess.ReadOwnProfile },
            PlatformAccess.FinanceRefundOperator => new[] { PlatformAccess.FinanceRead, PlatformAccess.FinanceRefund, PlatformAccess.ReadOwnProfile },
            PlatformAccess.FinanceExporter => new[] { PlatformAccess.FinanceExport, PlatformAccess.FinanceRead, PlatformAccess.ReadOwnProfile },
            PlatformAccess.TeamReader => new[] { PlatformAccess.ReadOwnProfile, PlatformAccess.ReadRoles, PlatformAccess.ReadTeam }.Order(StringComparer.Ordinal).ToArray(),
            PlatformAccess.TeamOperator => new[] { PlatformAccess.ReadOwnProfile, PlatformAccess.ReadRoles, PlatformAccess.WriteRoles,
                PlatformAccess.ReadTeam, PlatformAccess.WriteTeam, PlatformAccess.ReadAccountAudit }.Order(StringComparer.Ordinal).ToArray(),
            PlatformAccess.NotificationReader => new[] { PlatformAccess.ReadNotifications, PlatformAccess.ReadOwnProfile },
            PlatformAccess.SupportAgent => new[] { PlatformAccess.ReadOwnProfile, PlatformAccess.ReadSupport, PlatformAccess.WriteSupport },
            PlatformAccess.SupportManager => new[] { PlatformAccess.ReadOwnProfile, PlatformAccess.AssignSupport,
                PlatformAccess.ConfigureSupport, PlatformAccess.ReadSupport, PlatformAccess.WriteSupport },
            PlatformAccess.DomainOperator => new[] { PlatformAccess.ReadDomains, PlatformAccess.VerifyDomains,
                PlatformAccess.WriteDomains, PlatformAccess.ReadOwnProfile },
            PlatformAccess.DomainPublisher => new[] { PlatformAccess.ConfigureDomains, PlatformAccess.PublishDomains,
                PlatformAccess.ReadDomains, PlatformAccess.ReadOwnProfile },
            _ => new[] { PlatformAccess.ReadOwnProfile }
        };
        Assert.Equal(permissions, profile.Permissions);
        using var dashboard = await GetAsync(client, Dashboard, session.AccessToken);
        Assert.Equal(dashboardGranted ? HttpStatusCode.NoContent : HttpStatusCode.Forbidden, dashboard.StatusCode);
    }

    [Fact]
    public async Task Refresh_RejectsConsumedTokenAndRevokesItsEntireFamilyOnly()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var original = await SignInAsync(client, OwnerEmail);
        var independent = await SignInAsync(client, OwnerEmail);
        using var rotation = await PostAsync(client, Auth + "/refresh", original.Cookie);
        var renewed = await ReadSessionAsync(rotation);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        var consumed = await db.ConsumedRefreshTokens.SingleAsync();
        var raw = original.Cookie.Split('=', 2)[1];
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))), consumed.Hash);
        var active = await db.Sessions.AsNoTracking().SingleAsync(row => row.Id == consumed.SessionId);
        Assert.NotEqual(consumed.Hash, active.RefreshHash);

        using var replay = await PostAsync(client, Auth + "/refresh", original.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.False(replay.Headers.Contains("Set-Cookie"));
        using var oldAccess = await GetAsync(client, Auth + "/me", original.AccessToken);
        using var newAccess = await GetAsync(client, Auth + "/me", renewed.AccessToken);
        using var newRefresh = await PostAsync(client, Auth + "/refresh", renewed.Cookie);
        using var independentAccess = await GetAsync(client, Auth + "/me", independent.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, oldAccess.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, newAccess.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, newRefresh.StatusCode);
        Assert.Equal(HttpStatusCode.OK, independentAccess.StatusCode);
        Assert.NotNull((await db.Sessions.AsNoTracking().SingleAsync(row => row.Id == consumed.SessionId)).RevokedAtUtc);
    }

    [PlatformSqlFact]
    public async Task ConcurrentRefresh_OneRequestWinsAndTheObservedInFlightRequestDoesNotRevoke()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var original = await SignInAsync(client, OwnerEmail);
        _refreshBarrier.Arm();
        var responses = await Task.WhenAll(
            PostAsync(client, Auth + "/refresh", original.Cookie),
            PostAsync(client, Auth + "/refresh", original.Cookie));
        using var success = Assert.Single(responses, response => response.IsSuccessStatusCode);
        using var conflict = Assert.Single(responses, response => !response.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.False(conflict.Headers.Contains("Set-Cookie"));
        var renewed = await ReadSessionAsync(success);
        using var me = await GetAsync(client, Auth + "/me", renewed.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using var next = await PostAsync(client, Auth + "/refresh", renewed.Cookie);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    [Fact]
    public async Task LogoutWithAnEarlierCookieRevokesTheRotatedFamily()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var original = await SignInAsync(client, OwnerEmail);
        using var response = await PostAsync(client, Auth + "/refresh", original.Cookie);
        var renewed = await ReadSessionAsync(response);
        using var logout = await PostAsync(client, Auth + "/logout", original.Cookie);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains("expires=", logout.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
        using var me = await GetAsync(client, Auth + "/me", renewed.AccessToken);
        using var refresh = await PostAsync(client, Auth + "/refresh", renewed.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActiveSession_IsRevokedForAccountDisableOrPermissionWithdrawal(bool disable)
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        const string auditor = "read-only@test.local";
        await CreateUserAsync(auditor, PlatformAccess.Auditor);
        using var client = CreateClient();
        var session = await SignInAsync(client, auditor);
        await ChangeUserAsync(auditor, async (manager, user) =>
        {
            if (disable) user.IsActive = false;
            else Assert.True((await manager.RemoveFromRoleAsync(user, PlatformAccess.Auditor)).Succeeded);
            if (disable) Assert.True((await manager.UpdateAsync(user)).Succeeded);
        });
        using var me = await GetAsync(client, Auth + "/me", session.AccessToken);
        using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.NotNull((await scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>().Sessions.SingleAsync()).RevokedAtUtc);
    }

    [Fact]
    public async Task ExpiredAccessMalformedTokenAndExpiredSessionAreRejected()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        var original = new JwtSecurityTokenHandler().ReadJwtToken(session.AccessToken);
        var expiredAt = DateTime.UtcNow.AddMinutes(-1);
        var expired = new JwtSecurityToken(Issuer, Audience, original.Claims.Where(claim => claim.Type is "sub" or "sid"),
            expiredAt.AddMinutes(-5), expiredAt,
            new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(PlatformKey)), SecurityAlgorithms.HmacSha256));
        using var badToken = await GetAsync(client, Auth + "/me", "invalid");
        using var expiredToken = await GetAsync(client, Auth + "/me", new JwtSecurityTokenHandler().WriteToken(expired));
        Assert.Equal(HttpStatusCode.Unauthorized, badToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredToken.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        var absoluteExpiration = DateTime.UtcNow.AddMinutes(2);
        await db.Sessions.ExecuteUpdateAsync(update => update.SetProperty(row => row.ExpiresAtUtc, absoluteExpiration));
        using var refreshed = await PostAsync(client, Auth + "/refresh", session.Cookie);
        var capped = await ReadSessionAsync(refreshed);
        var cappedJwt = new JwtSecurityTokenHandler().ReadJwtToken(capped.AccessToken);
        Assert.Equal(DateTimeKind.Utc, capped.ExpiresAtUtc.Kind);
        Assert.InRange(cappedJwt.ValidTo, absoluteExpiration.AddSeconds(-1), absoluteExpiration);

        await db.Sessions.ExecuteUpdateAsync(update => update.SetProperty(row => row.ExpiresAtUtc, expiredAt));
        using var refresh = await PostAsync(client, Auth + "/refresh", capped.Cookie);
        using var me = await GetAsync(client, Auth + "/me", capped.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Login_IsRateLimitedIndependentlyOfRestaurantLogin()
    {
        using var client = CreateClient();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            using var response = await LoginAsync(client, "unknown@test.local", Password);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var throttled = await LoginAsync(client, "another@test.local", Password);
        using var restaurant = await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = OwnerEmail, Password });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, restaurant.StatusCode);
    }

    [Fact]
    public async Task Bootstrap_RejectsMissingMarkerWhenOwnerAlreadyExists()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        Assert.Equal(1, await db.Bootstrap.ExecuteDeleteAsync());
        Assert.False(await BootstrapAsync("unexpected-owner@test.local"));
        Assert.Equal(1, await db.Users.CountAsync());
        Assert.Empty(await db.Bootstrap.ToListAsync());
    }

    [Fact]
    public async Task PasswordChangeInvalidatesAccessAndRefresh()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        const string replacement = "Test-only-replacement!987";
        await ChangeUserAsync(OwnerEmail, async (manager, user) =>
            Assert.True((await manager.ChangePasswordAsync(user, Password, replacement)).Succeeded));
        using var access = await GetAsync(client, Auth + "/me", session.AccessToken);
        using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using var newLogin = await LoginAsync(client, OwnerEmail, replacement);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task RoutineUpdateAndFailedLoginDoNotRevokeAnExistingSession()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        await ChangeUserAsync(OwnerEmail, async (manager, user) =>
        {
            user.PhoneNumber = "+10000000000";
            Assert.True((await manager.UpdateAsync(user)).Succeeded);
        });
        using var afterUpdate = await GetAsync(client, Auth + "/me", session.AccessToken);
        using var wrong = await LoginAsync(client, OwnerEmail, "wrong-password");
        using var afterFailure = await GetAsync(client, Auth + "/me", session.AccessToken);
        using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
        Assert.Equal(HttpStatusCode.OK, afterUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, afterFailure.StatusCode);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    [Fact]
    public async Task RemovingAndRestoringRoleDoesNotReactivateTheOldSession()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        await ChangeUserAsync(OwnerEmail, async (manager, user) =>
        {
            Assert.True((await manager.RemoveFromRoleAsync(user, PlatformAccess.Owner)).Succeeded);
            Assert.True((await manager.AddToRoleAsync(user, PlatformAccess.Owner)).Succeeded);
        });
        using var access = await GetAsync(client, Auth + "/me", session.AccessToken);
        using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task AdministrativeRevocationRevokesEveryExistingFamilyForTheUser()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var sessions = new[] { await SignInAsync(client, OwnerEmail), await SignInAsync(client, OwnerEmail) };
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync();
        await scope.ServiceProvider.GetRequiredService<PlatformSessions>()
            .RevokeAdministrativelyAsync(user.Id, Guid.NewGuid(), CancellationToken.None);

        foreach (var session in sessions)
        {
            using var access = await GetAsync(client, Auth + "/me", session.AccessToken);
            using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
            Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        }
    }

    [PlatformSqlFact]
    public async Task ConcurrentFailedLoginsCountAtomicallyAndLockoutPreservesExistingSessions()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        async Task FailInParallel(int count)
        {
            var responses = await Task.WhenAll(Enumerable.Range(0, count)
                .Select(_ => LoginAsync(client, OwnerEmail, "wrong-password")));
            foreach (var response in responses)
            {
                using (response) Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }

        await FailInParallel(4);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        var before = await db.Users.AsNoTracking().SingleAsync();
        Assert.Equal(4, before.AccessFailedCount);
        Assert.Null(before.LockoutEnd);
        await FailInParallel(2);
        var locked = await db.Users.AsNoTracking().SingleAsync();
        Assert.Equal(0, locked.AccessFailedCount);
        Assert.NotNull(locked.LockoutEnd);
        Assert.True(locked.LockoutEnd > DateTimeOffset.UtcNow);
        using var correct = await LoginAsync(client, OwnerEmail, Password);
        using var access = await GetAsync(client, Auth + "/me", session.AccessToken);
        using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
        Assert.Equal(HttpStatusCode.OK, access.StatusCode);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    [Fact]
    public async Task MutationsRequireCustomHeaderAndRejectUntrustedOrigins()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        foreach (var action in new[] { "login", "refresh", "logout" })
        {
            using var withoutHeader = await client.PostAsJsonAsync(Auth + "/" + action, new { Email = OwnerEmail, Password });
            Assert.Equal(HttpStatusCode.BadRequest, withoutHeader.StatusCode);
            using var post = new HttpRequestMessage(HttpMethod.Post, Auth + "/" + action)
            {
                Content = JsonContent.Create(new { Email = OwnerEmail, Password })
            };
            post.Headers.Add("Origin", "https://untrusted-platform.test");
            post.Headers.Add("X-Platform-Request", "1");
            using var rejected = await client.SendAsync(post);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.False(rejected.Headers.Contains("Set-Cookie"));
        }

        Assert.False((await PreflightAsync(Auth + "/login", "https://untrusted-platform.test")).Contains("Access-Control-Allow-Origin"));
        var allowedPreflight = await PreflightAsync(Auth + "/login", "https://trusted-platform.test");
        Assert.Equal("https://trusted-platform.test", Assert.Single(allowedPreflight.GetValues("Access-Control-Allow-Origin")));
        Assert.Equal("true", Assert.Single(allowedPreflight.GetValues("Access-Control-Allow-Credentials")));
        var restaurantCors = await PreflightAsync("/api/v1/auth/login", "https://untrusted-platform.test");
        Assert.Equal("*", Assert.Single(restaurantCors.GetValues("Access-Control-Allow-Origin")));

        using var sameOrigin = await LoginAsync(client, OwnerEmail, Password, "https://localhost");
        Assert.Equal(HttpStatusCode.OK, sameOrigin.StatusCode);
        using var trustedOrigin = await LoginAsync(client, OwnerEmail, Password, "https://trusted-platform.test");
        Assert.Equal(HttpStatusCode.OK, trustedOrigin.StatusCode);

        async Task<HttpResponseHeaders> PreflightAsync(string path, string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, path);
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "X-Platform-Request, Content-Type");
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return response.Headers;
        }
    }

    [Fact]
    public void ValidatorRejectsSharedOrMissingSigningConfiguration()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PlatformJwt:Enabled"] = "true",
            ["PlatformJwt:SigningKey"] = PlatformKey,
            ["Jwt:SigningKey"] = PlatformKey,
            ["ConnectionStrings:PlatformConnection"] = "Unused by options validation"
        }).Build();

        static void Validate(IConfiguration config)
        {
            var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(config);
            services.AddPlatformAuthentication(config);
            using var provider = services.BuildServiceProvider();
            _ = provider.GetRequiredService<IOptions<PlatformJwtOptions>>().Value;
        }

        Assert.Throws<OptionsValidationException>(() => Validate(config));
        config["Jwt:SigningKey"] = new string('B', 32);
        config["PlatformJwt:SigningKey"] = "";
        Assert.Throws<OptionsValidationException>(() => Validate(config));
        config["PlatformJwt:SigningKey"] = PlatformKey;
        Validate(config);
        config["PlatformJwt:AllowedOrigins:0"] = "https://*";
        Assert.Throws<OptionsValidationException>(() => Validate(config));
    }

    private async Task<bool> BootstrapAsync(string email)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PlatformOwnerBootstrapper>().CreateAsync(email, Password);
    }

    [Fact]
    public async Task TeamInvitationAndCustomRoleCannotEscalateAndRevokeActiveSessions()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var owner = await SignInAsync(client, OwnerEmail);
        using (var initiallyDenied = await GetAsync(client, "/api/v1/platform/team/users", owner.AccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, initiallyDenied.StatusCode);
        await ChangeUserAsync(OwnerEmail, async (manager, user) =>
            Assert.True((await manager.AddToRolesAsync(user, [PlatformAccess.TeamOperator, PlatformAccess.NotificationReader])).Succeeded));
        owner = await SignInAsync(client, OwnerEmail);
        const string team = "/api/v1/platform/team";
        const string email = "delegated-user@test.local";
        var account = await Read(await Send(team + "/users", new { Email = email, DisplayName = "Delegated account" }, owner.AccessToken));
        var accountPath = team + "/users/" + account.GetProperty("id").GetGuid();
        var created = await Read(await GetAsync(client, accountPath, owner.AccessToken));
        var version = created.GetProperty("version").GetString();
        var role = await Read(await Send(team + "/roles",
            new { Name = "Dashboard operator", Permissions = new[] { PlatformAccess.ViewDashboard, PlatformAccess.ReadOwnProfile } }, owner.AccessToken));
        var roleId = role.GetProperty("id").GetGuid();
        using (var escalation = await Send(team + "/roles",
            new { Name = "Privileged", Permissions = new[] { PlatformAccess.WriteTeam } }, owner.AccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, escalation.StatusCode);
        await Read(await Send(accountPath + "/membership", new { Version = version, RoleId = roleId, Assign = true }, owner.AccessToken));
        var assigned = await Read(await GetAsync(client, accountPath, owner.AccessToken));
        var issued = await Read(await Send(accountPath + "/password-link",
            new { Version = assigned.GetProperty("version").GetString() }, owner.AccessToken));
        var link = new Uri(issued.GetProperty("setupUrl").GetString()!);
        Assert.Equal("https://localhost/set-password", link.GetLeftPart(UriPartial.Path));
        var acceptance = new { Token = link.Fragment[1..], Password };
        using (var accepted = await Send(team + "/accept-password", acceptance))
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        using (var repeated = await Send(team + "/accept-password", acceptance))
            Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        var accountSession = await SignInAsync(client, email);
        using (var dashboard = await GetAsync(client, Dashboard, accountSession.AccessToken))
            Assert.Equal(HttpStatusCode.NoContent, dashboard.StatusCode);
        using (var denyTeam = await GetAsync(client, team + "/users", accountSession.AccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, denyTeam.StatusCode);

        var roleList = await Read(await GetAsync(client, team + "/roles", owner.AccessToken));
        var roleRow = Assert.Single(roleList.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("id").GetGuid() == roleId));
        await Read(await Send(team + "/roles/" + roleId, new { Name = "Dashboard operator", Disabled = true,
            Version = roleRow.GetProperty("version").GetString(), Permissions = new[] { PlatformAccess.ReadOwnProfile } }, owner.AccessToken));
        using (var revoked = await GetAsync(client, Auth + "/me", accountSession.AccessToken))
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using (var revokedRefresh = await PostAsync(client, Auth + "/refresh", accountSession.Cookie))
            Assert.Equal(HttpStatusCode.Unauthorized, revokedRefresh.StatusCode);

        var self = await Read(await GetAsync(client, Auth + "/me", owner.AccessToken));
        var ownerPath = team + "/users/" + self.GetProperty("id").GetGuid();
        var ownerDetails = await Read(await GetAsync(client, ownerPath, owner.AccessToken));
        using (var protection = await Send(ownerPath, new { Active = false, Version = ownerDetails.GetProperty("version").GetString() }, owner.AccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, protection.StatusCode);
        using (var selfGrant = await Send(ownerPath + "/membership", new { Version = ownerDetails.GetProperty("version").GetString(),
                   RoleId = roleId, Assign = true }, owner.AccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, selfGrant.StatusCode);
        await ChangeUserAsync(email, async (manager, user) =>
            Assert.True((await manager.AddToRoleAsync(user, PlatformAccess.TeamOperator)).Succeeded));
        var operatorSession = await SignInAsync(client, email);
        var ownerVersion = ownerDetails.GetProperty("version").GetString();
        var ownerRoleId = Assert.Single(roleList.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("name").GetString() == PlatformAccess.Owner).GetProperty("id").GetGuid();
        var concurrentChanges = await Task.WhenAll(
            Send(ownerPath, new { Active = false, Version = ownerVersion }, operatorSession.AccessToken),
            Send(ownerPath + "/membership", new { Version = ownerVersion, RoleId = ownerRoleId, Assign = false }, operatorSession.AccessToken));
        foreach (var denied in concurrentChanges)
        {
            using (denied) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using (var stillOwner = await GetAsync(client, Auth + "/me", owner.AccessToken))
            Assert.Equal(HttpStatusCode.OK, stillOwner.StatusCode);
        var visible = await Read(await GetAsync(client, "/api/v1/platform/notifications?category=security", owner.AccessToken));
        Assert.NotEmpty(visible.GetProperty("items").EnumerateArray());
        using (var marked = await Send("/api/v1/platform/notifications/read", new { Archive = false }, owner.AccessToken))
            Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);
        var unread = await Read(await GetAsync(client, "/api/v1/platform/notifications/unread", owner.AccessToken));
        Assert.Equal(0, unread.GetProperty("count").GetInt32());

        async Task<HttpResponseMessage> Send(string path, object input, string? bearer = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(input) };
            request.Headers.Add("X-Platform-Request", "1");
            if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            return await client.SendAsync(request);
        }

        static async Task<JsonElement> Read(HttpResponseMessage response)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return await response.Content.ReadFromJsonAsync<JsonElement>();
            }
        }
    }

    [Fact]
    public async Task MfaPolicyDeniesPasswordLoginAndPreviouslyIssuedAccessAndRefreshTokens()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var session = await SignInAsync(client, OwnerEmail);
        _factory.Services.GetRequiredService<IOptions<PlatformJwtOptions>>().Value.MfaRequiredRoles = [PlatformAccess.Owner];

        using var login = await LoginAsync(client, OwnerEmail, Password);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));
        using var access = await GetAsync(client, Auth + "/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);
        using var refresh = await PostAsync(client, Auth + "/refresh", session.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task TotpEnrolmentRevokesSessionsAndRecoveryCanBeConsumedOnlyOnce()
    {
        Assert.True(await BootstrapAsync(OwnerEmail));
        using var client = CreateClient();
        var previous = await SignInAsync(client, OwnerEmail);
        using var setup = await Send("/api/v1/platform/mfa/begin", new { Password }, previous.AccessToken);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("setupKey").GetString()!;
        var bytes = new List<byte>();
        var bits = 0;
        var shift = 0;
        foreach (var character in key)
        {
            shift = (shift << 5) | "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(character);
            bits += 5;
            if (bits >= 8) bytes.Add((byte)(shift >> (bits -= 8)));
        }
        var counter = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var mac = System.Security.Cryptography.HMACSHA1.HashData(bytes.ToArray(), counter);
        var number = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(mac.AsSpan(mac[^1] & 15, 4)) & int.MaxValue;
        var code = (number % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        using var confirmed = await Send("/api/v1/platform/mfa/confirm", new { Password, Code = code }, previous.AccessToken);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var recovery = (await confirmed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recoveryCodes")[0].GetString();
        using (var stale = await GetAsync(client, Auth + "/me", previous.AccessToken))
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        using (var consumedTotp = await Send(Auth + "/login", new { Email = OwnerEmail, Password, Code = code }))
            Assert.Equal(HttpStatusCode.Unauthorized, consumedTotp.StatusCode);
        using (var recovered = await Send(Auth + "/login", new { Email = OwnerEmail, Password, Code = recovery }))
            Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        using (var duplicate = await Send(Auth + "/login", new { Email = OwnerEmail, Password, Code = recovery }))
            Assert.Equal(HttpStatusCode.Unauthorized, duplicate.StatusCode);

        async Task<HttpResponseMessage> Send(string route, object value, string? token = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(value) };
            request.Headers.Add("X-Platform-Request", "1");
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.SendAsync(request);
        }
    }

    [PlatformSqlFact]
    public async Task TeamMigrationsPreservePreexistingOwnerRoleAndSessionWithoutNewGrants()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261202125422_HardenPlatformSessionRotation");
        var user = Guid.NewGuid();
        var role = Guid.NewGuid();
        var session = Guid.NewGuid();
        const string stamp = "existing-security-stamp";
        var permissions = PlatformAccess.Permissions([PlatformAccess.Owner]);
        var access = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('|', [stamp, PlatformAccess.Owner, .. permissions]))));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO platform.AspNetUsers
                (Id, IsActive, Email, UserName, EmailConfirmed, SecurityStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            VALUES ({user}, 1, {"migration-owner@test.local"}, {"migration-owner@test.local"}, 0, {stamp}, 0, 0, 1, 0);
            INSERT INTO platform.AspNetRoles (Id, Name, NormalizedName) VALUES ({role}, {"PlatformOwner"}, {"PLATFORMOWNER"});
            INSERT INTO platform.AspNetUserRoles (UserId, RoleId) VALUES ({user}, {role});
            INSERT INTO platform.Bootstrap (Id) VALUES (1);
            INSERT INTO platform.Sessions (Id, UserId, RefreshHash, AccessVersion, ExpiresAtUtc)
            VALUES ({session}, {user}, {new string('A', 64)}, {access}, {DateTime.UtcNow.AddHours(1)});
            """);
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var profile = await scope.ServiceProvider.GetRequiredService<PlatformSessions>().AuthenticateAsync(user, session, CancellationToken.None);
        Assert.NotNull(profile);
        Assert.Equal(permissions, profile.Permissions);
        Assert.DoesNotContain(PlatformAccess.ReadTeam, profile.Permissions);
        Assert.Single(await db.Bootstrap.ToListAsync());
    }

    private async Task CreateUserAsync(string email, string role)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
        var user = new PlatformUser { Id = Guid.NewGuid(), Email = email, UserName = email };
        Assert.True((await manager.CreateAsync(user, Password)).Succeeded);
        Assert.True((await manager.AddToRoleAsync(user, role)).Succeeded);
    }

    private async Task ChangeUserAsync(string email, Func<UserManager<PlatformUser>, PlatformUser, Task> change)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
        await change(manager, Assert.IsType<PlatformUser>(await manager.FindByNameAsync(email)));
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = false
    });

    private static async Task<TestSession> SignInAsync(HttpClient client, string email)
    {
        using var response = await LoginAsync(client, email, Password);
        return await ReadSessionAsync(response);
    }

    private static async Task<TestSession> ReadSessionAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.TryGetProperty("refreshToken", out _));
        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-platform-refresh=", cookie, StringComparison.Ordinal);
        Assert.Contains("path=/;", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        return new TestSession(json.GetProperty("accessToken").GetString()!, cookie.Split(';')[0],
            json.GetProperty("expiresAtUtc").GetDateTime());
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Auth + "/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password })
        };
        request.Headers.Add("X-Platform-Request", "1");
        if (origin is not null) request.Headers.Add("Origin", origin);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? cookie = null, string? bearer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-Platform-Request", "1");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string bearer)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return await client.SendAsync(request);
    }

    private sealed class RefreshWriteBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining;

        public void Arm() => Volatile.Write(ref _remaining, 2);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _remaining) > 0 && command.CommandText.Contains("[RefreshHash]", StringComparison.Ordinal) &&
                command.CommandText.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Decrement(ref _remaining) == 0) _ready.TrySetResult();
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }

    public sealed class PlatformSqlFactAttribute : FactAttribute
    {
        public PlatformSqlFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("PLATFORM_PHASE2_TEST_SQLSERVER") != "1")
                Skip = "Requires the isolated SQL Server test provider.";
        }
    }

    private sealed record TestSession(string AccessToken, string Cookie, DateTime ExpiresAtUtc);
}

[Route("api/v1/platform/unconfigured-test")]
public sealed class UnconfiguredPlatformTestController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok();
}
