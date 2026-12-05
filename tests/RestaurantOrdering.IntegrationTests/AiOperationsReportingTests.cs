using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Models;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Translation;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    private const string Reports = "/api/v1/admin/ai-operations";
    private const string BudgetApi = "/api/v1/admin/ai-budgets";

    [BudgetSqlFact]
    public async Task ReportingKeepsUnknownAmountsWithoutAccountingCurrency()
    {
        await using var fixture = await BudgetFixture.CreateAsync(AiBudgetEnforcementMode.Disabled, accountingCurrency: null);
        using var reader = await fixture.SignInAsync(ApplicationRoles.PlatformAiUsageReader);
        var date = DateOnly.FromDateTime(fixture.Clock.UtcNow);
        var start = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var range = FormattableString.Invariant($"from={date:yyyy-MM-dd}&to={date.AddDays(1):yyyy-MM-dd}");

        var empty = await reader.GetFromJsonAsync<AiDashboardReport>($"{Reports}/overview?{range}");
        Assert.Null(empty!.Currency);
        Assert.Equal(0, empty.Totals.Operations);
        Assert.Null(empty.Totals.EstimatedCost);
        Assert.Empty(empty.Daily);

        var first = await fixture.CreateJobAsync();
        var second = await fixture.CreateJobAsync();
        AiUsageOperation Usage(TranslationJob job, DateTime at, AiOperationCategory category,
            int attempt, AiOperationOutcome outcome, int? tokens, decimal? cost) => new()
        {
            RestaurantId = job.RestaurantId, TranslationJobId = job.Id, AttemptId = Guid.NewGuid(), AttemptNumber = attempt,
            Category = category, Provider = "OpenAI", RequestedModel = Model, RequestedAt = at, DispatchedAt = at,
            CompletedAt = at, Outcome = outcome, UsageStatus = tokens.HasValue ? AiUsageStatus.ProviderReported : AiUsageStatus.Unknown,
            TotalTokens = tokens, Currency = cost.HasValue ? "USD" : null,
            PricingVersion = cost.HasValue ? "legacy-v1" : null, EstimatedCost = cost
        };
        await fixture.DbAsync(async db =>
        {
            db.AiUsageOperations.AddRange(
                Usage(first, start.AddTicks(-1), AiOperationCategory.Translation, 1, AiOperationOutcome.Succeeded, 90, .25m),
                Usage(first, start, AiOperationCategory.Translation, 1, AiOperationOutcome.Succeeded, 10, .03m),
                Usage(first, start.AddHours(1), AiOperationCategory.SemanticEvaluation, 2, AiOperationOutcome.ProviderError, 20, .02m),
                Usage(second, start.AddHours(2), AiOperationCategory.Translation, 1, AiOperationOutcome.TimedOut, null, null),
                Usage(second, start.AddDays(1), AiOperationCategory.Translation, 2, AiOperationOutcome.Succeeded, 200, .30m));
            return await db.SaveChangesAsync(Ct);
        });

        var dashboard = await reader.GetFromJsonAsync<AiDashboardReport>($"{Reports}/overview?{range}");
        var totals = dashboard!.Totals;
        Assert.Equal(3, totals.Operations);
        Assert.Equal(3, totals.UnknownCost);
        Assert.Equal(30L, totals.Tokens);
        Assert.Null(totals.EstimatedCost);
        Assert.Null(totals.RetryCost);
        Assert.Null(totals.Reserved);
        Assert.Null(totals.UncertainReserved);
        Assert.Null(totals.Overrun);
        Assert.Equal(totals, Assert.Single(dashboard.Daily).Totals);
        Assert.Equal(totals, Assert.Single(dashboard.Monthly).Totals);
        Assert.Equal(2, dashboard.Restaurants.Count);
        Assert.Equal(1, Assert.Single(dashboard.Models, item => item.Category == AiOperationCategory.SemanticEvaluation).Totals.Operations);

        var scoped = $"{range}&restaurantId={first.RestaurantId}";
        var tenant = await reader.GetFromJsonAsync<AiDashboardReport>($"{Reports}/overview?{scoped}");
        Assert.Equal(first.RestaurantId, tenant!.Restaurant!.Id);
        Assert.Equal(2, tenant.Totals.Operations);
        Assert.Equal(30L, tenant.Totals.Tokens);
        Assert.Null(tenant.Totals.EstimatedCost);
        var directory = await reader.GetFromJsonAsync<PaginatedList<AiRestaurantReport>>($"{Reports}/restaurants?{scoped}");
        Assert.Null(Assert.Single(directory!.Items).EstimatedCost);
        var operations = await reader.GetFromJsonAsync<PaginatedList<AiOperationReport>>($"{Reports}/operations?{scoped}&pageSize=1");
        Assert.Equal(2, operations!.TotalCount);
        Assert.Equal(2, Assert.Single(operations.Items).Attempt);
    }

    [BudgetSqlFact]
    public async Task Phase4CReportingAggregatesVerifiedAmountsAndScopesEveryBreakdown()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var first = await fixture.CreateJobAsync();
        var unknown = await fixture.CreateJobAsync(first.RestaurantId);
        var second = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(.01m));
        await fixture.PolicyAsync(AiBudgetScope.Restaurant, Limit(.02m), second.RestaurantId);

        var generation = await fixture.ReserveAsync(first);
        await fixture.SettleAsync(generation);
        var evaluation = await fixture.ReserveAsync(first, AiOperationCategory.SemanticEvaluation, generation.Attempt);
        await fixture.SettleAsync(evaluation);
        var retry = await fixture.ReserveAsync(second);
        await fixture.SettleAsync(retry);
        var unobserved = await fixture.ReserveAsync(unknown);
        await fixture.Ledger.FinishAsync(unobserved.Row.OperationId, unobserved.Attempt, AiOperationOutcome.TimedOut, UsageUnknown(), Ct);
        await fixture.DbAsync(async db =>
        {
            await db.AiUsageOperations.Where(row => row.Id == evaluation.Row.OperationId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.AttemptNumber, 2), Ct);
            var when = fixture.Clock.UtcNow.AddDays(-1);
            db.AiUsageOperations.Add(new AiUsageOperation
            {
                RestaurantId = second.RestaurantId, TranslationJobId = second.Id, AttemptId = Guid.NewGuid(), AttemptNumber = 1,
                Category = AiOperationCategory.Translation, Provider = "OpenAI", RequestedModel = Model, RequestedAt = when,
                DispatchedAt = when, CompletedAt = when, Outcome = AiOperationOutcome.Succeeded, UsageStatus = AiUsageStatus.ProviderReported,
                TotalTokens = 25, Currency = "EUR", PricingVersion = "legacy-v1", EstimatedCost = .1m
            });
            return await db.SaveChangesAsync(Ct);
        });

        using var reader = await fixture.SignInAsync(ApplicationRoles.PlatformAiUsageReader);
        var range = ReportRange(fixture);
        var dashboard = await reader.GetFromJsonAsync<AiDashboardReport>($"{Reports}/overview?{range}");
        Assert.Equal("USD", dashboard!.Currency);
        Assert.Equal(5, dashboard.Totals.Operations);
        Assert.Equal(NormalCost * 3, dashboard.Totals.EstimatedCost);
        Assert.Equal(NormalCost, dashboard.Totals.RetryCost);
        Assert.Equal(2, dashboard.Totals.UnknownCost);
        Assert.Equal(GenerationHold, dashboard.Totals.Reserved);
        Assert.Equal(GenerationHold, dashboard.Totals.UncertainReserved);
        Assert.Equal(2, dashboard.Daily.Count);
        Assert.Equal(dashboard.Totals.EstimatedCost, dashboard.Monthly.Sum(row => row.Totals.EstimatedCost));
        Assert.Equal(NormalCost, Assert.Single(dashboard.Models, row => row.Category == AiOperationCategory.SemanticEvaluation).Totals.EstimatedCost);
        Assert.Equal(2, dashboard.Restaurants.Count);

        var tenant = await reader.GetFromJsonAsync<AiDashboardReport>(
            $"{Reports}/overview?{range}&restaurantId={first.RestaurantId}&provider=OpenAI&model={Model}&category=2");
        Assert.Equal(first.RestaurantId, tenant!.Restaurant!.Id);
        Assert.Equal(NormalCost, tenant.Totals.EstimatedCost);
        Assert.Equal(AiBudgetScope.RestaurantDefault, tenant.Capacity.Budget.PolicyScope);

        var directory = await reader.GetFromJsonAsync<PaginatedList<AiRestaurantReport>>(
            $"{Reports}/restaurants?{range}&search=%D9%85%D8%B7%D8%B9%D9%85&minimumSpend=.00001&sort=Spending&pageSize=1");
        Assert.Equal(2, directory!.TotalCount);
        Assert.True(directory.HasNextPage);
        Assert.Equal(first.RestaurantId, Assert.Single(directory.Items).Restaurant.Id);
        var specific = await reader.GetFromJsonAsync<PaginatedList<AiRestaurantReport>>(
            $"{Reports}/restaurants?{range}&restaurantId={second.RestaurantId}");
        Assert.Equal(AiBudgetScope.Restaurant, Assert.Single(specific!.Items).PolicyScope);
        var unknowns = await reader.GetFromJsonAsync<PaginatedList<AiOperationReport>>(
            $"{Reports}/operations?{range}&financialState=MissingConversion");
        Assert.Equal("EUR", Assert.Single(unknowns!.Items).SourceCurrency);

        await fixture.DbAsync(db => db.AiBudgetPolicies.Where(row => row.Scope == AiBudgetScope.Platform)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Currency, "EUR"), Ct));
        var mismatchedPolicy = await reader.GetFromJsonAsync<AiDashboardReport>($"{Reports}/overview?{range}");
        Assert.Equal("EUR", mismatchedPolicy!.Capacity.Budget.PolicyCurrency);
        Assert.Equal("USD", mismatchedPolicy.Currency);
        Assert.Null(mismatchedPolicy.Capacity.Remaining);
        Assert.Equal(dashboard.Totals.EstimatedCost, mismatchedPolicy.Totals.EstimatedCost);
    }

    [BudgetSqlFact]
    public async Task Phase4CReportingProtectsApiAndListsBudgetDeferralsWithoutCreatingEvents()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var job = await fixture.CreateJobAsync();
        var range = ReportRange(fixture);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(0));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1));
        var denied = await fixture.ReserveAsync(job);
        Assert.Equal(AiBudgetDispatchDecision.Deferred, denied.Decision);

        using var guest = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var owner = await fixture.SignInAsync(ApplicationRoles.RestaurantOwner, job.RestaurantId);
        using var reader = await fixture.SignInAsync(ApplicationRoles.PlatformAiUsageReader);
        foreach (var route in new[] { "overview", "restaurants", "operations", "events", "deferred" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync($"{Reports}/{route}?{range}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"{Reports}/{route}?{range}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync($"{Reports}/overview?from=2000-01-01&to=2002-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync($"{Reports}/events?{range}&pageSize=101")).StatusCode);
        var deferred = await reader.GetFromJsonAsync<PaginatedList<AiDeferredReport>>($"{Reports}/deferred?{range}");
        var row = Assert.Single(deferred!.Items);
        Assert.Equal(job.Id, row.JobId);
        Assert.Equal(job.TargetLocaleCode, row.Locale);
        Assert.Equal(AiBudgetScope.Platform, row.Scope);
        Assert.Equal(TranslationJobStatus.Queued, row.Status);
        Assert.Equal("PLATFORM_SPENDING", row.Reason);
        var path = $"{Reports}/events?{range}&kind=Blocked";
        var events = await reader.GetFromJsonAsync<PaginatedList<AiAuditReport>>(path);
        Assert.Equal(denied.Row.OperationId, Assert.Single(events!.Items).Event.OperationId);
        Assert.Single((await reader.GetFromJsonAsync<PaginatedList<AiAuditReport>>(path))!.Items);
        var json = await reader.GetStringAsync($"{Reports}/operations?{range}");
        Assert.False(json.Contains("apiKey", StringComparison.OrdinalIgnoreCase));
        Assert.False(json.Contains("prompt", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync(
            $"{BudgetApi}/policies/Platform?period={fixture.Period:yyyy-MM-dd}", new { mode = 2, reason = "test" })).StatusCode);
    }

    [BudgetSqlFact]
    public async Task Phase4CReconciliationRequiresAnUnchangedObservationAndAuditsConcurrentDecisionsOnce()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var job = await fixture.CreateJobAsync();
        var range = ReportRange(fixture);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1));
        var held = await fixture.ReserveAsync(job);
        await fixture.Ledger.FinishAsync(held.Row.OperationId, held.Attempt, AiOperationOutcome.TimedOut, UsageUnknown(), Ct);
        using var reconciler = await fixture.SignInAsync(ApplicationRoles.PlatformAiBudgetReconciler);
        using var manager = await fixture.SignInAsync(ApplicationRoles.PlatformAiBudgetAdministrator);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(3);
        var queue = await reconciler.GetFromJsonAsync<PaginatedList<AiOperationReport>>($"{Reports}/operations?{range}&view=1");
        var item = Assert.Single(queue!.Items);
        Assert.Equal(held.Row.OperationId, item.Id);
        Assert.Equal(AiFinancialState.UnknownUsage, item.State);
        Assert.Null(item.Cost);
        var route = $"{BudgetApi}/operations/{item.Id}/reconcile";
        var request = new { action = 2, reason = "Verified against test provider evidence.", evidence = "reference-4c", expectedVersion = item.ReconciliationVersion };
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync(route, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await reconciler.PostAsJsonAsync(route, new
        {
            action = 2, reason = "Stale observation.", expectedVersion = new string('0', 64)
        })).StatusCode);
        var responses = await Task.WhenAll(reconciler.PostAsJsonAsync(route, request), reconciler.PostAsJsonAsync(route, request));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var events = await reconciler.GetFromJsonAsync<PaginatedList<AiAuditReport>>($"{Reports}/events?{range}&kind=Reconciled");
        var audit = Assert.Single(events!.Items).Event;
        Assert.NotNull(audit.ActorId);
        Assert.Contains("reference-4c", audit.Reason);
        var policy = await manager.PutAsJsonAsync($"{BudgetApi}/policies/Restaurant?period={fixture.Period:yyyy-MM-dd}&restaurantId={job.RestaurantId}",
            new { mode = 1, spendingLimit = "0.123456789012", tokenLimit = "30", operationLimit = "400", reason = "Verified test policy." });
        policy.EnsureSuccessStatusCode();
        var policyJson = await policy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(.123456789012m, policyJson.GetProperty("policy").GetProperty("spendingLimit").GetDecimal());
    }

    private static string ReportRange(BudgetFixture fixture) =>
        FormattableString.Invariant($"from={fixture.Clock.UtcNow.AddDays(-2):yyyy-MM-dd}&to={fixture.Clock.UtcNow.AddDays(1):yyyy-MM-dd}");
}
