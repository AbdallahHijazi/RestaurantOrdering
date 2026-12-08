using System.Data.Common;
using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Translations.Budgets;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.Infrastructure.Translation;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    private const string DatabaseVariable = "RESTAURANT_PHASE4B_TEST_SQLSERVER";
    private const string Model = "synthetic-budget-model";
    private const decimal GenerationHold = .001512m;
    private const decimal EvaluationHold = .002024m;
    private const decimal NormalCost = .00003m;
    private static readonly CancellationToken Ct = CancellationToken.None;

    [BudgetSqlFact]
    public async Task BudgetBlockAppearsOnlyToAuthorizedNotificationRecipients()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true);
        await BootstrapPlatformAsync(fixture);
        var job = await fixture.CreateJobAsync();
        Assert.Equal("BudgetDeferred", (await fixture.ProcessAsync(job)).Outcome);
        Assert.Equal(0, fixture.HttpCalls);

        var (authorized, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.NotificationReader, PlatformAccess.AiObserver);
        using var aiInbox = authorized;
        var alerts = await aiInbox.GetFromJsonAsync<JsonElement>("/api/v1/platform/notifications?category=ai", Ct);
        Assert.Contains(alerts.GetProperty("items").EnumerateArray(),
            row => row.GetProperty("notice").GetProperty("event").GetString() == "ai.Blocked");

        var (restricted, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.NotificationReader);
        using var restrictedInbox = restricted;
        var withheld = await restrictedInbox.GetFromJsonAsync<JsonElement>("/api/v1/platform/notifications?category=ai", Ct);
        Assert.Empty(withheld.GetProperty("items").EnumerateArray());
    }

    [BudgetSqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyOneConcurrentReservationFitsBothBudgets(bool sameRestaurant)
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var first = await fixture.CreateJobAsync();
        var second = await fixture.CreateJobAsync(sameRestaurant ? first.RestaurantId : null);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(sameRestaurant ? 1m : GenerationHold));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(sameRestaurant ? GenerationHold : 1m));
        var attempts = await Task.WhenAll(fixture.ReserveAsync(first), fixture.ReserveAsync(second));
        var allowed = Assert.Single(attempts, row => row.Decision == AiBudgetDispatchDecision.Authorized);
        var denied = Assert.Single(attempts, row => row.Decision == AiBudgetDispatchDecision.Deferred);
        Assert.Equal(sameRestaurant ? "RESTAURANT_SPENDING" : "PLATFORM_SPENDING", denied.Row.DecisionCode);
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
        Assert.Equal(sameRestaurant ? GenerationHold : 0m,
            (await fixture.ReadAsync(AiBudgetScope.Restaurant, denied.Row.Operation.RestaurantId)).Balance!.Reserved);
        Assert.Equal(0, (await fixture.GetJobAsync(denied.Row.Operation.TranslationJobId)).AttemptCount);
        Assert.Null(denied.Row.Operation.DispatchedAt);
        Assert.NotNull(allowed.Row.Operation.DispatchedAt);
        Assert.True((await fixture.GetJobAsync(denied.Row.Operation.TranslationJobId)).BudgetDeferred);

        var duplicate = await fixture.Ledger.AuthorizeDispatchAsync(allowed.Row.OperationId, allowed.Attempt, new(256, "default", 1000), Ct);
        Assert.Equal(AiBudgetDispatchDecision.Unavailable, duplicate);
        await fixture.SettleAsync(allowed);
        await fixture.SettleAsync(allowed);
        var balance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal((NormalCost, 0m, 1L, 110L), (balance.Consumed, balance.Reserved, balance.Operations, balance.Tokens));
    }

    [BudgetSqlTheory]
    [InlineData(AiBudgetEnforcementMode.Disabled, 2, false)]
    [InlineData(AiBudgetEnforcementMode.ObserveOnly, 2, true)]
    [InlineData(AiBudgetEnforcementMode.Enforced, 0, true)]
    public async Task EnforcementModesHandleMissingPoliciesAtTheHttpBoundary(AiBudgetEnforcementMode mode, int requests, bool budgetTracked)
    {
        await using var fixture = await BudgetFixture.CreateAsync(mode);
        var job = await fixture.CreateJobAsync();
        var result = await fixture.ProcessAsync(job);
        Assert.Equal(requests, fixture.HttpCalls);
        Assert.Equal(requests == 0 ? "BudgetDeferred" : "Published", result.Outcome);
        Assert.Equal(budgetTracked ? Math.Max(requests, 1) : 0, await fixture.DbAsync(db => db.AiBudgetReservations.CountAsync()));
        if (budgetTracked)
        {
            var records = await fixture.Management.OperationsAsync(job.RestaurantId, fixture.Period, "blocked", 0, 20, Ct);
            Assert.NotEmpty(records);
            Assert.All(records, row => Assert.Equal("PLATFORM_MISSING_POLICY", row.DecisionCode));
            Assert.All(records, row => Assert.Equal(requests == 0, row.DispatchedAt is null));
        }
    }

    [BudgetSqlFact]
    public async Task SemanticEvaluationAndAnotherGenerationCompeteForTheSamePlatformCapacity()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var firstJob = await fixture.CreateJobAsync();
        var secondJob = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(EvaluationHold + NormalCost));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var generated = await fixture.ReserveAsync(firstJob);
        await fixture.SettleAsync(generated);

        var evaluation = fixture.ReserveAsync(firstJob, AiOperationCategory.SemanticEvaluation, generated.Attempt);
        var generation = fixture.ReserveAsync(secondJob);
        var decisions = await Task.WhenAll(evaluation, generation);
        var allowed = Assert.Single(decisions, row => row.Decision == AiBudgetDispatchDecision.Authorized);
        Assert.Single(decisions, row => row.Decision == AiBudgetDispatchDecision.Deferred);
        var evaluated = await evaluation;
        Assert.Equal(generated.Row.Operation.AttemptId, evaluated.Row.Operation.AttemptId);
        Assert.Equal(AiOperationCategory.SemanticEvaluation, evaluated.Row.Operation.Category);
        Assert.Equal(EvaluationHold, evaluated.Row.ReservedAmount);
        var balance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal(allowed.Row.ReservedAmount, balance.Reserved);
        Assert.True(balance.Consumed + balance.Reserved <= EvaluationHold + NormalCost);
    }

    [BudgetSqlFact]
    public async Task EvaluationHasItsOwnBoundAndDeferredJobResumesWithoutSpendingAnAttempt()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var job = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(.0016m));
        fixture.OnHttp = async (id, category) =>
        {
            var record = await fixture.GetReservationAsync(id);
            Assert.NotNull(record.Operation.DispatchedAt);
            Assert.Equal(category == AiOperationCategory.Translation ? GenerationHold : EvaluationHold, record.ReservedAmount);
        };
        Assert.Equal("BudgetDeferred", (await fixture.ProcessAsync(job)).Outcome);
        Assert.Equal(1, fixture.HttpCalls);
        var deferred = await fixture.GetJobAsync(job.Id);
        Assert.Equal((TranslationJobStatus.Queued, true, 0), (deferred.Status, deferred.BudgetDeferred, deferred.AttemptCount));
        Assert.Equal(AiBudgetMath.Start(fixture.Period.AddMonths(1)), deferred.NextAttemptAt);
        Assert.Empty(await fixture.ClaimAsync());
        var blocked = Assert.Single(await fixture.Management.OperationsAsync(job.RestaurantId, null, "blocked", 0, 10, Ct));
        Assert.Equal(AiOperationCategory.SemanticEvaluation, blocked.Category);
        Assert.Equal(EvaluationHold, blocked.Reserved);
        Assert.Equal(NormalCost, (await fixture.ReadAsync(AiBudgetScope.Restaurant, job.RestaurantId)).Balance!.Consumed);

        await fixture.PolicyAsync(AiBudgetScope.Restaurant, Limit(.01m), job.RestaurantId);
        Assert.Single(await fixture.ClaimAsync());
        Assert.Equal("Published", (await fixture.ProcessAsync(await fixture.GetJobAsync(job.Id))).Outcome);
        Assert.Equal(3, fixture.HttpCalls);
        var priced = await fixture.DbAsync(db => db.AiBudgetReservations.Where(row => row.State == AiBudgetReservationState.Settled)
            .Include(row => row.Operation).ToListAsync());
        Assert.Equal(3, priced.Count);
        Assert.Equal(3 * NormalCost, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Consumed);
        Assert.Equal(2, priced.Select(row => row.Operation.AttemptId).Distinct().Count());
        Assert.All(priced, row => Assert.NotNull(row.Operation.TranslationDisposition));
    }

    [BudgetSqlTheory]
    [InlineData("TOKENS")]
    [InlineData("OPERATIONS")]
    public async Task EnforcesQuotasAndUnlimitedMeansUnlimitedMoneyOnly(string reason)
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var job = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, new(AiBudgetPolicyMode.Unlimited, null, null, null));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, new(AiBudgetPolicyMode.Suspended, null, null, null));
        await fixture.PolicyAsync(AiBudgetScope.Restaurant, reason == "TOKENS"
            ? new(AiBudgetPolicyMode.Unlimited, null, 10255, null)
            : new(AiBudgetPolicyMode.Unlimited, null, null, 0), job.RestaurantId);
        var denied = await fixture.ReserveAsync(job);
        Assert.Equal($"RESTAURANT_{reason}", denied.Row.DecisionCode);
        Assert.Equal(AiBudgetDispatchDecision.Deferred, denied.Decision);
        Assert.Equal(0m, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
    }

    [BudgetSqlFact]
    public async Task RecordsThresholdsOnceAndAccountsForAnOverrun()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var first = await fixture.CreateJobAsync();
        var next = await fixture.CreateJobAsync(first.RestaurantId);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(GenerationHold));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(GenerationHold));
        var hold = await fixture.ReserveAsync(first);
        Assert.Equal(AiBudgetDispatchDecision.Authorized, hold.Decision);
        await fixture.SettleAsync(hold, usage: Usage(20000, 500));
        var row = await fixture.GetReservationAsync(hold.Row.OperationId);
        Assert.Equal(.003m, row.ConsumedAmount);
        Assert.Equal(.003m - GenerationHold, row.OverrunAmount);
        Assert.Equal(20500 - 10256, row.OverrunTokens);
        Assert.Equal(AiBudgetDispatchDecision.Deferred, (await fixture.ReserveAsync(next)).Decision);
        var events = await fixture.Management.EventsAsync(null, fixture.Period, 0, 100, Ct);
        foreach (var scope in new[] { AiBudgetScope.Platform, AiBudgetScope.Restaurant })
        {
            Assert.Equal(new int?[] { 70, 85, 100 }, events.Where(e => e.Scope == scope && e.Kind == AiBudgetEventKind.Threshold)
                .Select(e => e.Threshold).Order().ToArray());
            Assert.Single(events, e => e.Scope == scope && e.Kind == AiBudgetEventKind.Exhausted);
        }
        Assert.Single(events, e => e.Kind == AiBudgetEventKind.Overrun);
        Assert.Equal(events.Count, (await fixture.Management.EventsAsync(null, fixture.Period, 0, 100, Ct)).Count);
    }

    [BudgetSqlFact]
    public async Task CarriesExposureAcrossMonthsAndReconciliationWakesDeferredJobs()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        fixture.Clock.UtcNow = new DateTime(2090, 1, 31, 23, 59, 30, DateTimeKind.Utc);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(GenerationHold));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var previous = fixture.Period;
        var old = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        fixture.Clock.UtcNow = AiBudgetMath.Start(previous.AddMonths(1)).AddMinutes(3);
        var next = await fixture.CreateJobAsync();
        var blocked = await fixture.ReserveAsync(next);
        Assert.Equal("PLATFORM_SPENDING", blocked.Row.DecisionCode);
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Carried);

        await fixture.ConcreteManagement.FlagAbandonedAsync(Ct);
        var uncertain = Assert.Single(await fixture.Management.OperationsAsync(null, previous, "uncertain", 0, 10, Ct));
        Assert.Equal(AiBudgetReservationState.Uncertain, uncertain.State);
        var actor = Guid.NewGuid();
        var result = await fixture.Management.ReconcileAsync(uncertain.OperationId, AiBudgetReconciliation.ConfirmNotCharged,
            actor, "No request in provider reconciliation record.", Ct);
        Assert.Equal(AiBudgetReservationState.Released, result.State);
        Assert.Equal(previous, result.Period);
        Assert.Null(result.ProviderEstimatedCost);
        Assert.Equal(0m, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Carried);
        Assert.Contains(await fixture.ClaimAsync(), claim => claim.JobId == next.Id);
        var eventRows = await fixture.Management.EventsAsync(null, previous, 0, 100, Ct);
        Assert.Equal(actor, Assert.Single(eventRows, e => e.Kind == AiBudgetEventKind.Reconciled).ActorId);
        Assert.Single(eventRows, e => e.Kind == AiBudgetEventKind.Uncertain);

        // A late provider response with measured usage still charges the original month after reconciliation.
        await fixture.SettleAsync(old);
        Assert.Equal(NormalCost, (await fixture.ReadAsync(AiBudgetScope.Platform, period: previous)).Balance!.Consumed);
        Assert.Equal(0m, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Consumed);
    }

    [BudgetSqlFact]
    public async Task RolloverUsesUpcomingPolicyAndPreservesBudgetHistory()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        fixture.Clock.UtcNow = new DateTime(2090, 5, 31, 23, 59, 30, DateTimeKind.Utc);
        var first = fixture.Period;
        var upcoming = first.AddMonths(1);
        var job = await fixture.CreateJobAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(0m));
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m), period: upcoming);
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        Assert.Equal(AiBudgetDispatchDecision.Deferred, (await fixture.ReserveAsync(job)).Decision);
        Assert.Empty(await fixture.ClaimAsync());
        fixture.Clock.UtcNow = AiBudgetMath.Start(upcoming);
        Assert.Single(await fixture.ClaimAsync());
        Assert.Equal(1m, (await fixture.ReadAsync(AiBudgetScope.Platform)).Policy!.SpendingLimit);
        Assert.Equal(0m, (await fixture.ReadAsync(AiBudgetScope.Platform, period: first)).Policy!.SpendingLimit);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.PolicyAsync(AiBudgetScope.Platform, Limit(2m), period: first));
    }

    [BudgetSqlFact]
    public async Task MissingConversionFailsClosedAndExistingConversionSnapshotSurvivesPriceChanges()
    {
        await using var fixture = await BudgetFixture.CreateAsync(priceCurrency: "EUR");
        var first = await fixture.CreateJobAsync();
        var second = await fixture.CreateJobAsync(first.RestaurantId);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var blocked = await fixture.ReserveAsync(first);
        Assert.Equal("UNPRICEABLE", blocked.Row.DecisionCode);
        fixture.Options.ExchangeRates = [Rate(2m, "eur-v1")];
        var hold = await fixture.ReserveAsync(second);
        Assert.Equal(2 * GenerationHold, hold.Row.ReservedAmount);
        fixture.Options.ExchangeRates = [Rate(3m, "eur-v2")];
        await fixture.SettleAsync(hold);
        var settled = await fixture.GetReservationAsync(hold.Row.OperationId);
        Assert.Equal("EUR", settled.Operation.Currency);
        Assert.Equal(NormalCost, settled.Operation.EstimatedCost);
        Assert.Equal("USD", settled.AccountingCurrency);
        Assert.Equal("eur-v1", settled.SettledFxVersion);
        Assert.Equal(2 * NormalCost, settled.ConsumedAmount);
    }

    [BudgetSqlFact]
    public async Task ProtectsHoldsAfterFailedSettlementAndReleasesKnownPreDispatchAbort()
    {
        var fault = new SettlementFailure();
        await using var fixture = await BudgetFixture.CreateAsync(interceptor: fault);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(GenerationHold + NormalCost));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var hold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        fault.Enabled = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.SettleAsync(hold));
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
        var retained = await fixture.GetReservationAsync(hold.Row.OperationId);
        Assert.Equal(AiBudgetReservationState.Held, retained.State);
        Assert.NotNull(retained.Operation.CompletedAt);
        Assert.Equal(NormalCost, retained.Operation.EstimatedCost);
        Assert.Equal(110, retained.Operation.TotalTokens);
        fault.Enabled = false;
        await fixture.ConcreteManagement.FlagAbandonedAsync(Ct);
        var settled = await fixture.GetReservationAsync(hold.Row.OperationId);
        Assert.Equal(NormalCost, settled.ConsumedAmount);
        Assert.Equal("synthetic-v1", settled.SettledPricingVersion);
        await fixture.SettleAsync(hold, usage: Usage(20000, 500));
        Assert.Equal(NormalCost, (await fixture.GetReservationAsync(hold.Row.OperationId)).ConsumedAmount);
        var preDispatch = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        await fixture.SettleAsync(preDispatch, AiOperationOutcome.NotDispatched, UsageUnknown());
        var released = await fixture.GetReservationAsync(preDispatch.Row.OperationId);
        Assert.Equal(AiBudgetReservationState.Released, released.State);
        Assert.Null(released.Operation.TotalTokens);
        var balance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal((NormalCost, 0m, 1L), (balance.Consumed, balance.Reserved, balance.Operations));
        Assert.Equal(AiBudgetDispatchDecision.Authorized, (await fixture.ReserveAsync(await fixture.CreateJobAsync())).Decision);
    }

    [BudgetSqlFact]
    public async Task AdminRoleChangesPoliciesAndOnlyReconcilerMayCloseExposure()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        var job = await fixture.CreateJobAsync();
        using var owner = await fixture.SignInAsync(ApplicationRoles.RestaurantOwner, job.RestaurantId);
        using var reader = await fixture.SignInAsync(ApplicationRoles.PlatformAiUsageReader);
        using var admin = await fixture.SignInAsync(ApplicationRoles.PlatformAiBudgetAdministrator);
        using var reconciler = await fixture.SignInAsync(ApplicationRoles.PlatformAiBudgetReconciler);
        using var anonymous = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        const string path = "/api/v1/admin/ai-budgets";
        var url = $"{path}/policies/platform?period={fixture.Period:yyyy-MM-dd}";
        var payload = new { Mode = AiBudgetPolicyMode.Limited, SpendingLimit = 1m, Reason = "Authorized pilot policy." };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync(url, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"{path}/operations?restaurantId={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"{path}/events")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync(url, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reconciler.PutAsJsonAsync(url, payload)).StatusCode);
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var uncertain = await fixture.ReserveAsync(job);
        await fixture.SettleAsync(uncertain, AiOperationOutcome.NetworkError, UsageUnknown());
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(3);
        var reconcile = $"{path}/operations/{uncertain.Row.OperationId}/reconcile";
        var body = new { Action = AiBudgetReconciliation.ConfirmNotCharged, Reason = "Verified provider records." };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(reconcile, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(reconcile, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(reconcile, body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reconciler.PostAsJsonAsync(reconcile, body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reconciler.PostAsJsonAsync(reconcile, body)).StatusCode);
        var audits = await fixture.Management.EventsAsync(null, fixture.Period, 0, 30, Ct);
        Assert.Single(audits, row => row.Kind == AiBudgetEventKind.Reconciled);
        Assert.Contains(audits, row => row.Kind == AiBudgetEventKind.PolicyChanged && row.Reason == payload.Reason && row.ActorId.HasValue);
    }

    [BudgetSqlFact]
    public async Task SettlementAndPlatformPolicyEditsSerializeWithReservations()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(GenerationHold + NormalCost));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var initial = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        var competing = await fixture.CreateJobAsync();
        var reserve = fixture.ReserveAsync(competing);
        await Task.WhenAll(reserve, fixture.SettleAsync(initial));
        var result = await reserve;
        var balance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal(NormalCost, balance.Consumed);
        Assert.Equal(result.Decision == AiBudgetDispatchDecision.Authorized ? GenerationHold : 0m, balance.Reserved);
        Assert.True(balance.Consumed + balance.Reserved <= GenerationHold + NormalCost);

        var pending = await fixture.CreateJobAsync();
        var secondReserve = fixture.ReserveAsync(pending);
        await Task.WhenAll(secondReserve, fixture.PolicyAsync(AiBudgetScope.Platform, Limit(0m)));
        var followUp = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        Assert.Equal(AiBudgetDispatchDecision.Deferred, followUp.Decision);
        var recorded = await fixture.GetReservationAsync((await secondReserve).Row.OperationId);
        Assert.Equal(recorded.State == AiBudgetReservationState.Held, recorded.Operation.DispatchedAt.HasValue);
    }

    [BudgetSqlFact]
    public async Task LegacyUnknownExposureFailsClosedAndRecordedForeignUsageCanBeReconciled()
    {
        await using var fixture = await BudgetFixture.CreateAsync(AiBudgetEnforcementMode.Disabled, priceCurrency: "EUR");
        var initial = await fixture.CreateJobAsync();
        Assert.Equal("Published", (await fixture.ProcessAsync(initial)).Outcome);
        fixture.Options.Mode = AiBudgetEnforcementMode.Enforced;
        fixture.Options.ExchangeRates = [Rate(2m, "eur-verified")];
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var blocked = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        Assert.Equal("PLATFORM_UNCERTAIN_EXPOSURE", blocked.Row.DecisionCode);
        var observations = await fixture.Management.OperationsAsync(initial.RestaurantId, fixture.Period, "uncertain", 0, 10, Ct);
        Assert.Equal(2, observations.Count);
        foreach (var item in observations)
        {
            await Assert.ThrowsAsync<ConflictException>(() => fixture.Management.ReconcileAsync(item.OperationId,
                AiBudgetReconciliation.ConfirmNotCharged, Guid.NewGuid(), "Recorded cost exists.", Ct));
            var accepted = await fixture.Management.ReconcileAsync(item.OperationId, AiBudgetReconciliation.UseRecordedUsage,
                Guid.NewGuid(), "Reconcile observed usage at the configured rate.", Ct);
            Assert.Equal(2 * NormalCost, accepted.Consumed);
            Assert.Equal(NormalCost, accepted.ProviderEstimatedCost);
        }
        var balance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal(0, balance.UnknownExposure);
        Assert.Equal(4 * NormalCost, balance.Consumed);
        Assert.Equal(2, balance.Operations);
    }

    [BudgetSqlFact]
    public async Task MissingBillableBoundAndIncompleteCachePricingFailBeforeHttp()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var tinyBound = await fixture.CreateJobAsync();
        fixture.Options.ModelBounds[0].MaximumBillableInputTokens = 5;
        Assert.Equal("BudgetDeferred", (await fixture.ProcessAsync(tinyBound)).Outcome);
        Assert.Equal(0, fixture.HttpCalls);
        var noCacheRate = await fixture.CreateJobAsync();
        fixture.Options.ModelBounds[0].MaximumBillableInputTokens = 10000;
        fixture.Options.ModelBounds[0].CacheWriteBilling = AiBudgetCacheWriteBilling.SeparatelyPriced;
        Assert.Equal("BudgetDeferred", (await fixture.ProcessAsync(noCacheRate)).Outcome);
        Assert.Equal(0, fixture.HttpCalls);
        var blocked = await fixture.Management.OperationsAsync(null, null, "blocked", 0, 10, Ct);
        Assert.Equal(2, blocked.Count);
        Assert.All(blocked, row => Assert.Equal("UNPRICEABLE", row.DecisionCode));
    }

    [BudgetSqlFact]
    public async Task PlatformIncreaseWakesAQueuedBudgetDeferral()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(0m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var job = await fixture.CreateJobAsync();
        Assert.Equal("BudgetDeferred", (await fixture.ProcessAsync(job)).Outcome);
        Assert.Empty(await fixture.ClaimAsync());
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        Assert.Equal(job.Id, Assert.Single(await fixture.ClaimAsync()).JobId);
        Assert.Equal("Published", (await fixture.ProcessAsync(await fixture.GetJobAsync(job.Id))).Outcome);
        Assert.Equal(2, fixture.HttpCalls);
    }

    [BudgetSqlFact]
    public async Task MigrationPreservesPhase4AUsageAndLeavesBudgetsExplicit()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(DatabaseVariable, Guid.NewGuid());
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(host.TranslationVerificationConnection).Options;
        var tenant = new Restaurant { NameAr = "Historical", Slug = "budget-upgrade" };
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "budget-upgrade-owner" };
        tenant.OwnerId = owner.Id;
        var jobId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var stamp = DateTime.UtcNow;
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.False(await db.Database.CanConnectAsync());
            await db.GetService<IMigrator>().MigrateAsync("20261127194110_AddAiTranslationUsageLedger");
            db.Users.Add(owner);
            db.Restaurants.Add(tenant);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [TranslationJobs] ([Id], [RestaurantId], [EntityType], [EntityId], [SourceLocaleCode],
                  [TargetLocaleCode], [IdempotencyKey], [CreatedAt])
                VALUES ({jobId}, {tenant.Id}, {1}, {tenant.Id}, {"ar"}, {"en"}, {"budget-upgrade"}, {stamp})
                """);
            var estimatedAmount = new SqlParameter("@historicalEstimatedCost", SqlDbType.Decimal)
            {
                Precision = 24, Scale = 12, Value = NormalCost
            };
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [AiUsageOperations] ([Id], [RestaurantId], [TranslationJobId], [AttemptId], [AttemptNumber], [Category],
                  [Provider], [RequestedModel], [RequestedAt], [DispatchedAt], [CompletedAt], [Outcome], [UsageStatus],
                  [PricingVersion], [Currency], [EstimatedCost], [InputTokens], [OutputTokens], [TotalTokens])
                VALUES ({operationId}, {tenant.Id}, {jobId}, {Guid.NewGuid()}, {1}, {1}, {"OpenAI"}, {Model},
                  {stamp}, {stamp}, {stamp}, {2}, {3}, {"historical-v1"}, {"USD"}, {estimatedAmount}, {100}, {10}, {110})
                """);
            Assert.Equal(NormalCost, await db.AiUsageOperations.Where(row => row.Id == operationId).Select(row => row.EstimatedCost).SingleAsync());
            await db.GetService<IMigrator>().MigrateAsync("20261130132739_AddAiBudgetEnforcement");
            Assert.Equal(0, await db.AiBudgetReservations.CountAsync());
            var settledAmount = new SqlParameter("@historicalSettledAmount", SqlDbType.Decimal)
            {
                Precision = 24, Scale = 12, Value = NormalCost
            };
            var fxRate = new SqlParameter("@historicalFxRate", SqlDbType.Decimal)
            {
                Precision = 20, Scale = 10, Value = 1.2345678901m
            };
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [AiBudgetReservations] ([OperationId], [Period], [State], [AccountingCurrency],
                    [AuthorizedAt], [ConsumedAmount], [ConsumedTokens], [SettledFxVersion], [SettledFxRate])
                VALUES ({operationId}, {AiBudgetMath.Month(stamp)}, {(byte)AiBudgetReservationState.Settled}, {"USD"},
                    {stamp}, {settledAmount}, {110}, {"original-fx"}, {fxRate})
                """);
            await db.Database.MigrateAsync();
        }
        await using (var db = new ApplicationDbContext(options))
        {
            var operation = await db.AiUsageOperations.SingleAsync(row => row.Id == operationId);
            Assert.Equal((tenant.Id, jobId, "historical-v1", NormalCost, 110),
                (operation.RestaurantId, operation.TranslationJobId, operation.PricingVersion, operation.EstimatedCost!.Value, operation.TotalTokens!.Value));
            Assert.False((await db.TranslationJobs.SingleAsync(row => row.Id == jobId)).BudgetDeferred);
            var settlement = await db.AiBudgetReservations.SingleAsync(row => row.OperationId == operationId);
            Assert.Equal("original-fx", settlement.SettledFxVersion);
            Assert.Equal(1.2345678901m, settlement.SettledFxRate);
            Assert.Equal(NormalCost, settlement.ConsumedAmount);
            Assert.Null(settlement.SettledSourceCost);
            Assert.Null(settlement.SettledPricingVersion);
            Assert.Empty(await db.AiBudgetPolicies.ToListAsync());
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }
    }

    [BudgetSqlFact]
    public async Task RetainsActualTokensAtMissingPriceAndReconcilesFromApprovedServerPricing()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var hold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        const string actualModel = "synthetic-alternate-model";
        await fixture.SettleAsync(hold, usage: Usage() with { Model = actualModel });
        var actual = await fixture.GetReservationAsync(hold.Row.OperationId);
        Assert.Equal(AiBudgetReservationState.Uncertain, actual.State);
        Assert.Equal(110, actual.ConsumedTokens);
        Assert.Null(actual.ConsumedAmount);
        Assert.Null(actual.Operation.EstimatedCost);
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
        Assert.Equal("PLATFORM_UNCERTAIN_EXPOSURE", (await fixture.ReserveAsync(await fixture.CreateJobAsync())).Row.DecisionCode);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(3);
        var actor = Guid.NewGuid();
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Management.ReconcileAsync(hold.Row.OperationId,
            AiBudgetReconciliation.UseRecordedUsage, actor, "No applicable server price yet.", Ct));
        fixture.Pricing.Prices = [.. fixture.Pricing.Prices, AlternatePrice(actualModel, "USD", "alt-usd")];
        var result = await fixture.Management.ReconcileAsync(hold.Row.OperationId, AiBudgetReconciliation.UseRecordedUsage,
            actor, "Verified historical model price.", Ct);
        Assert.Equal(AiBudgetReservationState.Settled, result.State);
        Assert.Equal(NormalCost, result.Consumed);
        Assert.Equal(NormalCost, result.SettledSourceCost);
        Assert.Equal("alt-usd", result.SettledPricingVersion);
        Assert.Null(result.ProviderEstimatedCost);
        Assert.Equal(0, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.UnknownExposure);
    }

    [BudgetSqlFact]
    public async Task ActualForeignCostRemainsIntactUntilValidConversionIsReconciled()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        const string foreignModel = "synthetic-foreign-model";
        fixture.Pricing.Prices = [.. fixture.Pricing.Prices, AlternatePrice(foreignModel, "EUR", "alt-eur")];
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(1m));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var hold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        await fixture.SettleAsync(hold, usage: Usage() with { Model = foreignModel });
        var uncertain = await fixture.GetReservationAsync(hold.Row.OperationId);
        Assert.Equal(AiBudgetReservationState.Uncertain, uncertain.State);
        Assert.Equal((NormalCost, "EUR", "alt-eur"), (uncertain.Operation.EstimatedCost!.Value,
            uncertain.Operation.Currency, uncertain.Operation.PricingVersion));
        Assert.Null(uncertain.ConsumedAmount);
        Assert.Null(uncertain.SettledFxRate);
        Assert.Null(uncertain.SettledFxVersion);

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(3);
        var actor = Guid.NewGuid();
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Management.ReconcileAsync(hold.Row.OperationId,
            AiBudgetReconciliation.UseRecordedUsage, actor, "Missing rate.", Ct));
        fixture.Options.ExchangeRates = [Rate(2m, "verified-fx")];
        var settled = await fixture.Management.ReconcileAsync(hold.Row.OperationId, AiBudgetReconciliation.UseRecordedUsage,
            actor, "Provider currency and historical rate verified.", Ct);
        Assert.Equal(2 * NormalCost, settled.Consumed);
        Assert.Equal(NormalCost, settled.ProviderEstimatedCost);
        Assert.Equal("EUR", settled.SettledSourceCurrency);
        Assert.Equal("verified-fx", settled.ConversionVersion);
        Assert.Equal(2m, settled.ConversionRate);
        Assert.Equal(0m, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
    }

    [BudgetSqlFact]
    public async Task MultipleUncertainOrLateReservationsCarryAcrossConsecutiveMonths()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        fixture.Clock.UtcNow = new DateTime(2090, 1, 31, 23, 59, 30, DateTimeKind.Utc);
        var january = fixture.Period;
        var february = january.AddMonths(1);
        var march = february.AddMonths(1);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(2 * GenerationHold));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var januaryHold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        await fixture.SettleAsync(januaryHold, AiOperationOutcome.TimedOut, UsageUnknown());
        fixture.Clock.UtcNow = new DateTime(2090, 2, 28, 23, 59, 30, DateTimeKind.Utc);
        var februaryHold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        Assert.Equal(AiBudgetDispatchDecision.Authorized, februaryHold.Decision);
        var februaryBalance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal((GenerationHold, GenerationHold, 0m), (februaryBalance.Reserved, februaryBalance.Carried, februaryBalance.Consumed));
        fixture.Clock.UtcNow = AiBudgetMath.Start(march).AddHours(1);
        await fixture.ConcreteManagement.FlagAbandonedAsync(Ct);
        var marchBalance = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal((0m, 2 * GenerationHold, 0m, 0L), (marchBalance.Reserved, marchBalance.Carried, marchBalance.Consumed, marchBalance.Operations));
        Assert.Equal(AiBudgetDispatchDecision.Deferred, (await fixture.ReserveAsync(await fixture.CreateJobAsync())).Decision);
        await fixture.SettleAsync(februaryHold);
        Assert.Equal(NormalCost, (await fixture.ReadAsync(AiBudgetScope.Platform, period: february)).Balance!.Consumed);
        Assert.Equal(0m, (await fixture.ReadAsync(AiBudgetScope.Platform, period: january)).Balance!.Consumed);
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Carried);
        await fixture.Management.ReconcileAsync(januaryHold.Row.OperationId, AiBudgetReconciliation.ConfirmNotCharged,
            Guid.NewGuid(), "Validated January provider records.", Ct);
        var final = (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!;
        Assert.Equal((0m, 0m, 0m), (final.Reserved, final.Carried, final.Consumed));
    }

    [BudgetSqlFact]
    public async Task TransientCommitAcknowledgementCannotDuplicateOrRedispatchTheHold()
    {
        var fault = new BudgetCommitAcknowledgementFault();
        await using var fixture = await BudgetFixture.CreateAsync(interceptor: fault);
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(GenerationHold));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        fault.FailState = AiBudgetReservationState.Held;
        var hold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        Assert.Equal(AiBudgetDispatchDecision.Unavailable, hold.Decision);
        Assert.Equal(1, fault.Failures);
        Assert.Equal(0, fixture.HttpCalls);
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
        Assert.Equal(1, await fixture.DbAsync(db => db.AiBudgetReservations.CountAsync()));
        Assert.Equal(AiBudgetDispatchDecision.Unavailable,
            await fixture.Ledger.AuthorizeDispatchAsync(hold.Row.OperationId, hold.Attempt, new(256, "default", 1000), Ct));
        fault.FailState = AiBudgetReservationState.Settled;
        await fixture.SettleAsync(hold);
        Assert.Equal(2, fault.Failures);
        Assert.Equal(NormalCost, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Consumed);
        Assert.Equal(1, await fixture.DbAsync(db => db.AiBudgetReservations.CountAsync()));
    }

    [BudgetSqlFact]
    public async Task UnknownUsageCarriesItsHoldAndResolvesOnlyWithAnAuditedDecision()
    {
        await using var fixture = await BudgetFixture.CreateAsync();
        await fixture.PolicyAsync(AiBudgetScope.Platform, Limit(GenerationHold));
        await fixture.PolicyAsync(AiBudgetScope.RestaurantDefault, Limit(1m));
        var hold = await fixture.ReserveAsync(await fixture.CreateJobAsync());
        await fixture.SettleAsync(hold, AiOperationOutcome.TimedOut, UsageUnknown());
        Assert.Equal(AiBudgetReservationState.Uncertain, (await fixture.GetReservationAsync(hold.Row.OperationId)).State);
        Assert.Equal(GenerationHold, (await fixture.ReadAsync(AiBudgetScope.Platform)).Balance!.Reserved);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Management.ReconcileAsync(hold.Row.OperationId,
            AiBudgetReconciliation.ConfirmNotCharged, Guid.NewGuid(), "The attempt is still active.", Ct));
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(3);
        await Assert.ThrowsAsync<ConflictException>(() => fixture.Management.ReconcileAsync(hold.Row.OperationId,
            AiBudgetReconciliation.UseRecordedUsage, Guid.NewGuid(), "There is no observed usage.", Ct));
        var operations = await fixture.Management.OperationsAsync(null, null, "uncertain", 0, 10, Ct);
        Assert.Equal(hold.Row.OperationId, Assert.Single(operations).OperationId);
    }

    private static AiBudgetLimits Limit(decimal amount) => new(AiBudgetPolicyMode.Limited, amount, null, null);
    private static AiBudgetExchangeRate Rate(decimal rate, string version) => new()
    {
        FromCurrency = "EUR", ToCurrency = "USD", Rate = rate, Version = version, EffectiveFrom = DateTimeOffset.UnixEpoch
    };
    private static AiTranslationPrice AlternatePrice(string model, string currency, string version) => new()
    {
        Provider = "OpenAI", Model = model, Version = version, ServiceTier = "default", Currency = currency,
        InputPerMillion = .1m, CachedInputPerMillion = .05m, OutputPerMillion = 2, EffectiveFrom = DateTimeOffset.UnixEpoch
    };
    private static OpenAiUsageMetadata Usage(int input = 100, int output = 10) =>
        new("req_synthetic", null, Model, "default", input, output, input + output, 0, 0, null, null, 0);
    private static OpenAiUsageMetadata UsageUnknown() => new(null, null, null, null, null, null, null, null, null, null, null, null);

    private sealed class BudgetClock : IDateTimeService
    {
        public DateTime UtcNow { get; set; } = DateTime.UtcNow;
    }

    private sealed record ReservationResult(AiBudgetDispatchDecision Decision, TranslationProviderAttempt Attempt, AiBudgetReservation Row);

    private sealed class SettlementFailure : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context!.ChangeTracker.Entries<AiBudgetReservation>()
                .Any(entry => entry.Property(row => row.ConsumedAmount).IsModified))
            {
                throw new InvalidOperationException("Synthetic settlement database failure.");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class BudgetCommitAcknowledgementFault : DbTransactionInterceptor
    {
        public AiBudgetReservationState? FailState { get; set; }
        public int Failures { get; private set; }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (FailState is { } fail && eventData.Context!.ChangeTracker.Entries<AiBudgetReservation>().Any(row => row.Entity.State == fail))
            {
                FailState = null;
                Failures++;
                throw new TimeoutException("Synthetic loss of the budget transaction's commit acknowledgement.");
            }
            return Task.CompletedTask;
        }
    }

    private sealed class BudgetFixture(TestWebApplicationFactory host, WebApplicationFactory<Program> factory,
        BudgetClock clock, AiBudgetOptions options, AiTranslationPricingOptions pricing, BudgetHttp handler) : IAsyncDisposable
    {
        private readonly IServiceScope _scope = factory.Services.CreateScope();
        public BudgetClock Clock => clock;
        public AiBudgetOptions Options => options;
        public AiTranslationPricingOptions Pricing => pricing;
        public int HttpCalls => handler.Calls;
        public Func<Guid, AiOperationCategory, Task>? OnHttp { get => handler.OnHttp; set => handler.OnHttp = value; }
        public DateOnly Period => AiBudgetMath.Month(clock.UtcNow);
        public IAiTranslationUsageLedger Ledger => _scope.ServiceProvider.GetRequiredService<IAiTranslationUsageLedger>();
        public IAiBudgetManagement Management => _scope.ServiceProvider.GetRequiredService<IAiBudgetManagement>();
        public AiBudgetManagement ConcreteManagement => _scope.ServiceProvider.GetRequiredService<AiBudgetManagement>();
        public WebApplicationFactory<Program> Factory => factory;

        public static async Task<BudgetFixture> CreateAsync(AiBudgetEnforcementMode mode = AiBudgetEnforcementMode.Enforced,
            string priceCurrency = "USD", IInterceptor? interceptor = null, string? accountingCurrency = "USD",
            bool enablePlatform = false, bool enableCommercial = false)
        {
            var host = TestWebApplicationFactory.CreateTranslationVerification(DatabaseVariable, Guid.NewGuid());
            var databaseOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(host.TranslationVerificationConnection).Options;
            await using (var db = new ApplicationDbContext(databaseOptions))
            {
                Assert.False(await db.Database.CanConnectAsync());
                await db.Database.MigrateAsync();
            }
            if (enablePlatform)
            {
                var platformOptions = new DbContextOptionsBuilder<PlatformIdentityDbContext>()
                    .UseSqlServer(host.TranslationVerificationConnection,
                        sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformIdentityDbContext.Schema))
                    .Options;
                await using var platformDb = new PlatformIdentityDbContext(platformOptions);
                await platformDb.Database.MigrateAsync();
            }
            var clock = new BudgetClock();
            var options = new AiBudgetOptions { Mode = mode, Currency = accountingCurrency,
                ModelBounds = [new AiBudgetModelBound
                {
                    Model = Model, MaximumBillableInputTokens = 10000, CacheWriteBilling = AiBudgetCacheWriteBilling.IncludedInInput
                }] };
            var pricing = new AiTranslationPricingOptions
            {
                Prices = [new AiTranslationPrice { Provider = "OpenAI", Model = Model, Version = "synthetic-v1", ServiceTier = "default",
                    Currency = priceCurrency, InputPerMillion = .1m, CachedInputPerMillion = .05m, OutputPerMillion = 2,
                    EffectiveFrom = DateTimeOffset.UnixEpoch }]
            };
            var handler = new BudgetHttp();
            var factory = host.WithWebHostBuilder(builder =>
            {
                if (enablePlatform)
                    builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["Commercial:Enabled"] = enableCommercial.ToString(),
                            ["PlatformJwt:Enabled"] = "true",
                            ["PlatformJwt:SigningKey"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)),
                            ["ConnectionStrings:PlatformConnection"] = host.TranslationVerificationConnection
                        }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<ITranslationProvider>();
                    services.AddScoped<ITranslationProvider>(provider => provider.GetRequiredService<OpenAiTranslationProvider>());
                    services.PostConfigure<OpenAiTranslationOptions>(value =>
                    {
                        value.ApiKey = "fake-key-not-a-secret";
                        value.Model = Model;
                        value.MaxOutputTokens = 256;
                        value.AssessmentMaxOutputTokens = 512;
                });
                services.AddSingleton<IOptions<AiBudgetOptions>>(Microsoft.Extensions.Options.Options.Create(options));
                services.AddSingleton<IOptions<AiTranslationPricingOptions>>(Microsoft.Extensions.Options.Options.Create(pricing));
                services.AddHttpClient(OpenAiTranslationProvider.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
                services.RemoveAll<IDateTimeService>();
                services.AddSingleton<IDateTimeService>(clock);
                services.RemoveAll<TranslationPublicationPolicy>();
                services.AddSingleton(new TranslationPublicationPolicy(true));
                if (interceptor is not null)
                {
                    services.ConfigureDbContext<ApplicationDbContext>(value => value.AddInterceptors(interceptor));
                }
                });
            });
            return new(host, factory, clock, options, pricing, handler);
        }

        public Task<AiBudgetView> PolicyAsync(AiBudgetScope scope, AiBudgetLimits limit, Guid? restaurantId = null, DateOnly? period = null) =>
            Management.SetAsync(new(scope, restaurantId, period ?? Period), limit, Guid.NewGuid(), "Synthetic budget policy.", Ct);

        public Task<AiBudgetView> ReadAsync(AiBudgetScope scope, Guid? restaurantId = null, DateOnly? period = null) =>
            Management.ReadAsync(new(scope, restaurantId, period ?? Period), Ct);

        public async Task<ReservationResult> ReserveAsync(TranslationJob job, AiOperationCategory category = AiOperationCategory.Translation,
            TranslationProviderAttempt? existingAttempt = null)
        {
            var attempt = existingAttempt ?? new TranslationProviderAttempt(
                Guid.NewGuid(), job.RestaurantId, job.Id, job.WorkerId!, job.ClaimedAt!.Value);
            var id = Guid.NewGuid();
            Assert.True(await Ledger.BeginAsync(id, attempt, category, Model, Ct));
            var cap = category == AiOperationCategory.SemanticEvaluation ? 512 : 256;
            var decision = await Ledger.AuthorizeDispatchAsync(id, attempt, new(cap, "default", 1000), Ct);
            return new(decision, attempt, await GetReservationAsync(id));
        }

        public Task SettleAsync(ReservationResult reservation, AiOperationOutcome outcome = AiOperationOutcome.Succeeded,
            OpenAiUsageMetadata? usage = null) =>
            Ledger.FinishAsync(reservation.Row.OperationId, reservation.Attempt, outcome, usage ?? Usage(), Ct);

        public Task<AiBudgetReservation> GetReservationAsync(Guid id) =>
            DbAsync(db => db.AiBudgetReservations.AsNoTracking().Include(row => row.Operation).SingleAsync(row => row.OperationId == id));

        public Task<TranslationJob> GetJobAsync(Guid id) => DbAsync(db => db.TranslationJobs.AsNoTracking().SingleAsync(row => row.Id == id));

        public async Task<HttpClient> SignInAsync(string role, Guid? restaurantId = null)
        {
            using var scope = factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"{Guid.NewGuid():N}@test.local";
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, RestaurantId = restaurantId };
            Assert.True((await users.CreateAsync(user, TestDataSeeder.CorrectPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = email, Password = TestDataSeeder.CorrectPassword });
            login.EnsureSuccessStatusCode();
            var result = await login.Content.ReadFromJsonAsync<JsonElement>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.GetProperty("accessToken").GetString());
            return client;
        }

        public async Task<IReadOnlyList<TranslationJobClaimResult>> ClaimAsync()
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ITranslationJobClaimService>().ClaimReadyJobsAsync(5, clock.UtcNow, Ct);
        }

        public async Task<TranslationJobProcessResult> ProcessAsync(TranslationJob job)
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>()
                .ProcessClaimedJobAsync(job.Id, job.WorkerId!, Ct, job.ClaimedAt);
        }

        public Task<TranslationJob> CreateJobAsync(Guid? scope = null) => DbAsync(async db =>
        {
            var restaurantId = scope ?? Guid.NewGuid();
            if (scope is null)
            {
                var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = Guid.NewGuid().ToString("N") };
                db.Users.Add(owner);
                db.Restaurants.Add(new Restaurant { Id = restaurantId, OwnerId = owner.Id, Slug = $"budget-{restaurantId:N}", NameAr = "مطعم" });
                db.RestaurantSettings.Add(new RestaurantSettings { RestaurantId = restaurantId, DefaultLocale = "ar",
                    TranslationMode = TranslationMode.ValidatedAutoPublish });
                foreach (var code in new[] { "ar", "en" })
                {
                    db.RestaurantSupportedLocales.Add(new RestaurantSupportedLocale { RestaurantId = restaurantId, LocaleCode = code });
                }
            }
            var category = new Category { RestaurantId = restaurantId, NameAr = "المقبلات" };
            db.Categories.Add(category);
            db.CategoryTranslations.Add(new CategoryTranslation { CategoryId = category.Id, LocaleCode = "ar", Name = category.NameAr,
                PublishedSourceVersion = 1, PublishedSource = TranslationSource.Original });
            var job = new TranslationJob { RestaurantId = restaurantId, EntityId = category.Id, EntityType = TranslatableEntityType.Category,
                SourceLocaleCode = "ar", TargetLocaleCode = "en", IdempotencyKey = category.Id.ToString("N") };
            TranslationJobLease.ApplyClaim(job, clock.UtcNow, clock.UtcNow.AddMinutes(2), $"worker-{job.Id:N}");
            db.TranslationJobs.Add(job);
            await db.SaveChangesAsync();
            return job;
        });

        public async Task<T> DbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
        {
            using var scope = factory.Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
        }

        public async ValueTask DisposeAsync()
        {
            _scope.Dispose();
            await factory.DisposeAsync();
            await host.DisposeAsync();
        }
    }

    private sealed class BudgetHttp : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;
        public Func<Guid, AiOperationCategory, Task>? OnHttp { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            var input = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var name = input.GetProperty("text").GetProperty("format").GetProperty("name").GetString();
            var category = name == "menu_translation" ? AiOperationCategory.Translation : AiOperationCategory.SemanticEvaluation;
            var id = Guid.ParseExact(request.Headers.GetValues("X-Client-Request-Id").Single(), "N");
            if (OnHttp is not null)
            {
                await OnHttp(id, category);
            }
            Assert.Equal(category == AiOperationCategory.Translation ? 256 : 512, input.GetProperty("max_output_tokens").GetInt32());
            var text = category == AiOperationCategory.Translation
                ? """{"targetLocale":"en","name":"Starters","description":null,"address":null}"""
                : """{"targetLocale":"en","decision":"verified","keepSourceName":false}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    model = Model, service_tier = "default", status = "completed",
                    usage = new { input_tokens = 100, output_tokens = 10, total_tokens = 110,
                        input_tokens_details = new { cached_tokens = 0, cache_write_tokens = 0 } },
                    output = new[] { new { type = "message", role = "assistant", content = new[] { new { type = "output_text", text } } } }
                })
            };
        }
    }

    public sealed class BudgetSqlFactAttribute : FactAttribute
    {
        public BudgetSqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DatabaseVariable)))
            {
                Skip = "A dedicated Phase 4B SQL Server database prefix is required.";
            }
        }
    }

    public sealed class BudgetSqlTheoryAttribute : TheoryAttribute
    {
        public BudgetSqlTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DatabaseVariable)))
            {
                Skip = "A dedicated Phase 4B SQL Server database prefix is required.";
            }
        }
    }
}
