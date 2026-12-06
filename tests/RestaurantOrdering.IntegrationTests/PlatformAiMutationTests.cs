using System.Net;
using System.Net.Http.Json;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    [BudgetSqlFact]
    public async Task PlatformAiBudgetWritersRejectStaleChangesAndRecordAuthenticatedActor()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true);
        await BootstrapPlatformAsync(fixture);
        var job = await fixture.CreateJobAsync();
        var (budgetUser, actor) = await SignInPlatformAiAsync(fixture, PlatformAccess.AiBudgetOperator);
        var (observer, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.AiObserver);
        var (settler, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.AiSettlementOperator);
        using var writer = budgetUser;
        using var readOnly = observer;
        using var settlementUser = settler;
        var query = $"restaurantId={job.RestaurantId}&period={fixture.Period:yyyy-MM-dd}";
        var readUrl = $"{PlatformBudgets}/policies/Restaurant?{query}";
        var writeUrl = $"{PlatformBudgets}/policies/restaurant?{query}";
        var before = await writer.GetFromJsonAsync<AiBudgetView>(readUrl);
        Assert.NotNull(before?.Version);
        var change = new { Mode = AiBudgetPolicyMode.Limited, SpendingLimit = 1m,
            Reason = "Test restaurant spending limit.", ExpectedVersion = before!.Version };

        writer.DefaultRequestHeaders.Remove("X-Platform-Request");
        using var noHeader = await writer.PostAsJsonAsync(writeUrl, change);
        Assert.Equal(HttpStatusCode.Forbidden, noHeader.StatusCode);
        writer.DefaultRequestHeaders.Add("X-Platform-Request", "1");
        writer.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://untrusted.test");
        using (var badOrigin = await writer.PostAsJsonAsync(writeUrl, change))
            Assert.Equal(HttpStatusCode.Forbidden, badOrigin.StatusCode);
        writer.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.PostAsJsonAsync(writeUrl, change)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await settlementUser.PostAsJsonAsync(writeUrl, change)).StatusCode);

        var responses = await Task.WhenAll(writer.PostAsJsonAsync(writeUrl, change),
            writer.PostAsJsonAsync(writeUrl, change with { SpendingLimit = 2m }));
        foreach (var response in responses)
        {
            using (response)
                Assert.Contains(response.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        }
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        var after = await writer.GetFromJsonAsync<AiBudgetView>(readUrl);
        Assert.NotEqual(before.Version, after?.Version);
        var events = await fixture.Management.EventsAsync(job.RestaurantId, fixture.Period, 0, 10, Ct);
        var audit = Assert.Single(events, entry => entry.Kind == AiBudgetEventKind.PolicyChanged);
        Assert.Equal(actor, audit.ActorId);
        Assert.Contains("PlatformBearer", audit.Details);
    }

    [BudgetSqlFact]
    public async Task PlatformAiSettlementRequiresSeparatePermissionAndCurrentFinancialVersion()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true);
        await BootstrapPlatformAsync(fixture);
        var job = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var uncertain = await fixture.ReserveAsync(job);
        Assert.Equal(RestaurantOrdering.Infrastructure.Translation.AiBudgetDispatchDecision.Authorized, uncertain.Decision);
        await fixture.SettleAsync(uncertain, AiOperationOutcome.NetworkError, UsageUnknown());
        var (budgetUser, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.AiBudgetOperator);
        var (settler, actor) = await SignInPlatformAiAsync(fixture, PlatformAccess.AiSettlementOperator);
        using var writer = budgetUser;
        using var settlementUser = settler;
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(3);
        var response = await settlementUser.GetFromJsonAsync<RestaurantOrdering.Application.Common.Models.PaginatedList<AiOperationReport>>(
            $"{PlatformReports}/operations?{ReportRange(fixture)}&view=Reconciliation");
        var item = Assert.Single(response!.Items);
        Assert.NotNull(item.ReconciliationVersion);
        var url = $"{PlatformBudgets}/operations/{uncertain.Row.OperationId}/reconcile";
        var change = new { Action = AiBudgetReconciliation.ConfirmNotCharged, Reason = "Verified no charge.",
            ExpectedVersion = item.ReconciliationVersion };
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.PostAsJsonAsync(url, change)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await settlementUser.PostAsJsonAsync(url,
            change with { ExpectedVersion = new string('0', 64) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await settlementUser.PostAsJsonAsync(url, change)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await settlementUser.PostAsJsonAsync(url, change)).StatusCode);
        var events = await fixture.Management.EventsAsync(job.RestaurantId, fixture.Period, 0, 10, Ct);
        var audit = Assert.Single(events, entry => entry.Kind == AiBudgetEventKind.Reconciled);
        Assert.Equal(actor, audit.ActorId);
        Assert.Contains("PlatformBearer", audit.Details);
    }
}
