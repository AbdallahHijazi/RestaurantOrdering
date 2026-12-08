using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    private const string PlatformReports = "/api/v1/platform/ai-operations";
    private const string PlatformBudgets = "/api/v1/platform/ai-budgets";
    private const string PlatformTestPassword = TestDataSeeder.CorrectPassword + "-platform-test";

    [BudgetSqlFact]
    public async Task PlatformAiReadsUseTheirOwnRolesAndRevokeAccessWithTheSession()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true, accountingCurrency: null);
        await BootstrapPlatformAsync(fixture);
        var range = ReportRange(fixture);
        var routes = new[]
        {
            $"{PlatformReports}/overview?{range}", $"{PlatformReports}/restaurants?{range}",
            $"{PlatformReports}/operations?{range}&view=1", $"{PlatformReports}/events?{range}",
            $"{PlatformReports}/deferred?{range}", $"{PlatformBudgets}/policies/Platform?period={fixture.Period:yyyy-MM-dd}"
        };
        using var guest = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var legacy = await fixture.SignInAsync(ApplicationRoles.PlatformAiUsageReader);
        foreach (var route in routes)
        {
            using var unauthenticated = await guest.GetAsync(route);
            using var wrongScheme = await legacy.GetAsync(route);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, wrongScheme.StatusCode);
        }

        foreach (var role in new[] { PlatformAccess.Owner, PlatformAccess.Administrator, PlatformAccess.Support,
                     PlatformAccess.Billing, PlatformAccess.Auditor })
        {
            var (client, _) = await SignInPlatformAiAsync(fixture, role);
            using (client)
            using (var denied = await client.GetAsync(routes[0]))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        foreach (var role in new[] { PlatformAccess.AiObserver, PlatformAccess.AiBudgetOperator, PlatformAccess.AiSettlementOperator })
        {
            var (client, id) = await SignInPlatformAiAsync(fixture, role);
            using (client)
            {
                foreach (var route in routes)
                {
                    using var read = await client.GetAsync(route);
                    Assert.Equal(HttpStatusCode.OK, read.StatusCode);
                    Assert.True(read.Headers.CacheControl?.NoStore);
                    if (route == routes[0])
                    {
                        var emptyReport = await read.Content.ReadFromJsonAsync<AiDashboardReport>();
                        Assert.Equal(0, emptyReport!.Totals.Operations);
                        Assert.Null(emptyReport.Totals.EstimatedCost);
                    }
                }
                using var legacyReport = await client.GetAsync($"{Reports}/overview?{range}");
                using var restaurantApi = await client.GetAsync($"/api/v1/admin/restaurants/{Guid.NewGuid()}/customers");
                Assert.Equal(HttpStatusCode.Unauthorized, legacyReport.StatusCode);
                Assert.Equal(HttpStatusCode.Unauthorized, restaurantApi.StatusCode);
                using var put = await client.PutAsJsonAsync($"{PlatformBudgets}/policies/Restaurant", new { });
                Assert.Contains(put.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });

                using var scope = fixture.Factory.Services.CreateScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
                Assert.True((await users.RemoveFromRoleAsync((await users.FindByIdAsync(id.ToString()))!, role)).Succeeded);
                using var revoked = await client.GetAsync(routes[0]);
                Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
            }
        }
        var empty = await legacy.GetFromJsonAsync<AiDashboardReport>($"{Reports}/overview?{range}");
        Assert.Equal(0, empty!.Totals.Operations);
        Assert.Null(empty.Totals.EstimatedCost);
    }

    [BudgetSqlFact]
    public async Task PlatformAiReadsMatchLegacyNumbersAndOmitProviderAndAuditDetails()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true);
        await BootstrapPlatformAsync(fixture);
        var first = await fixture.CreateJobAsync();
        var second = await fixture.CreateJobAsync();
        var zeroCost = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1));
        var range = ReportRange(fixture);
        var at = fixture.Clock.UtcNow;
        AiUsageOperation Usage(TranslationJob job, DateTime time, decimal? cost) => new()
        {
            RestaurantId = job.RestaurantId, TranslationJobId = job.Id, AttemptId = Guid.NewGuid(), AttemptNumber = 1,
            Category = AiOperationCategory.Translation, Provider = "OpenAI", RequestedModel = Model,
            ProviderRequestId = "test-provider-request", RequestedAt = time, DispatchedAt = time, CompletedAt = time,
            Outcome = AiOperationOutcome.Succeeded, UsageStatus = AiUsageStatus.ProviderReported, TotalTokens = 10,
            EstimatedCost = cost, Currency = cost.HasValue ? "USD" : null, PricingVersion = cost.HasValue ? "test" : null
        };
        await fixture.DbAsync(async db =>
        {
            db.AiUsageOperations.AddRange(Usage(first, at, .05m), Usage(zeroCost, at.AddSeconds(1), 0m),
                Usage(second, at.AddSeconds(2), null));
            return await db.SaveChangesAsync(Ct);
        });

        using var legacy = await fixture.SignInAsync(ApplicationRoles.PlatformAiUsageReader);
        var (platform, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.AiObserver);
        using (platform)
        {
            foreach (var suffix in new[] { $"overview?{range}", $"overview?{range}&restaurantId={first.RestaurantId}",
                         $"overview?{range}&restaurantId={second.RestaurantId}", $"restaurants?{range}&sort=Spending&pageSize=1",
                         $"operations?{range}&pageSize=2", $"operations?{range}&view=1", $"events?{range}", $"deferred?{range}" })
            {
                var expected = JsonNode.Parse(await legacy.GetStringAsync($"{Reports}/{suffix}"))!;
                var actual = JsonNode.Parse(await platform.GetStringAsync($"{PlatformReports}/{suffix}"))!;
                if (suffix.StartsWith("operations?", StringComparison.Ordinal))
                    foreach (var item in expected["items"]!.AsArray())
                        item!["providerRequestId"] = null;
                if (suffix.StartsWith("events?", StringComparison.Ordinal))
                {
                    Assert.NotEmpty(expected["items"]!.AsArray());
                    foreach (var item in expected["items"]!.AsArray())
                    {
                        item!["event"]!["actorId"] = null;
                        item["event"]!["reason"] = null;
                        item["event"]!["details"] = null;
                    }
                }
                Assert.True(JsonNode.DeepEquals(expected, actual), suffix);
            }
            var overview = await platform.GetFromJsonAsync<AiDashboardReport>($"{PlatformReports}/overview?{range}");
            Assert.Equal(3, overview!.Totals.Operations);
            Assert.Equal(.05m, overview.Totals.EstimatedCost);
            Assert.Equal(1, overview.Totals.UnknownCost);
            Assert.Equal(30, overview.Totals.Tokens);
            Assert.Null((await platform.GetFromJsonAsync<AiDashboardReport>(
                $"{PlatformReports}/overview?{range}&restaurantId={second.RestaurantId}"))!.Totals.EstimatedCost);
            Assert.Equal(0m, (await platform.GetFromJsonAsync<AiDashboardReport>(
                $"{PlatformReports}/overview?{range}&restaurantId={zeroCost.RestaurantId}"))!.Totals.EstimatedCost);
            var policies = $"/policies/Platform?period={fixture.Period:yyyy-MM-dd}";
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(await legacy.GetStringAsync(BudgetApi + policies)),
                JsonNode.Parse(await platform.GetStringAsync(PlatformBudgets + policies))));
        }
    }

    [BudgetSqlFact]
    public async Task DirectAiHandlerRequestsRequireAnAuthenticatedIdentity()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        using var scope = fixture.Factory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var start = fixture.Period;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sender.Send(
            new GetAiDashboard(new(start, start.AddDays(1), null, null, null, null, null, null))));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sender.Send(new GetAiBudget(
            new(AiBudgetScope.Platform, null, start))));
    }

    private static async Task BootstrapPlatformAsync(BudgetFixture fixture)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<PlatformOwnerBootstrapper>()
            .CreateAsync("platform-owner@test.local", PlatformTestPassword));
    }

    private static async Task<(HttpClient Client, Guid Id)> SignInPlatformAiAsync(BudgetFixture fixture, string role,
        params string[] additionalRoles)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
        var email = $"{Guid.NewGuid():N}@test.local";
        var user = new PlatformUser { Id = Guid.NewGuid(), Email = email, UserName = email };
        Assert.True((await users.CreateAsync(user, PlatformTestPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        if (additionalRoles.Length > 0)
            Assert.True((await users.AddToRolesAsync(user, additionalRoles)).Succeeded);

        var client = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Platform-Request", "1");
        using var login = await client.PostAsJsonAsync("/api/v1/platform/auth/login",
            new { Email = email, Password = PlatformTestPassword });
        login.EnsureSuccessStatusCode();
        var session = await login.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return (client, user.Id);
    }
}
