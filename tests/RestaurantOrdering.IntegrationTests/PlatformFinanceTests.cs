using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    [BudgetSqlFact]
    public async Task FinancialMigrationsPreserveExistingSubscriptionAndKeepReceiptPendingReview()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(DatabaseVariable, Guid.NewGuid());
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(host.TranslationVerificationConnection).Options);
        Assert.False(await db.Database.CanConnectAsync(Ct));
        var actor = new ApplicationUser { Id = Guid.NewGuid(), UserName = "finance-migration" };
        var restaurant = new Restaurant { Id = Guid.NewGuid(), OwnerId = actor.Id, Slug = "opening-fixture", NameAr = "مطعم" };
        var customer = new CommercialCustomer { Name = "Existing customer", Email = "opening@example.test" };
        var subscription = new CommercialSubscription
        {
            RestaurantId = restaurant.Id, CustomerId = customer.Id, PlanId = new Guid(1, 0, 0, new byte[8]),
            PlanName = "Basic", Price = 29m, Currency = "USD", Cycle = BillingCycle.Monthly,
            StartsOn = new DateOnly(2026, 11, 1), EndsBefore = new DateOnly(2026, 12, 1)
        };
        var paymentId = Guid.NewGuid();
        try
        {
            await db.GetService<IMigrator>().MigrateAsync("20261206185502_AddCommercialMvp", Ct);
            db.AddRange(actor, restaurant, customer);
            await db.SaveChangesAsync(Ct);
            db.Add(new CommercialRestaurant { RestaurantId = restaurant.Id, CustomerId = customer.Id });
            await db.SaveChangesAsync(Ct);
            db.Add(subscription);
            await db.SaveChangesAsync(Ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO CommercialPayments (Id, SubscriptionId, Reference, Amount, Currency, PaidOn, ActorId)
                VALUES ({paymentId}, {subscription.Id}, {"existing-receipt"}, {29m}, {"USD"}, {subscription.StartsOn}, {actor.Id})
                """, Ct);
            await db.Database.MigrateAsync(Ct);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
            var receipt = await db.Set<CommercialPayment>().SingleAsync(Ct);
            Assert.Equal(paymentId, receipt.Id);
            Assert.Equal(subscription.Id, receipt.SubscriptionId);
            Assert.Equal(29m, receipt.Amount);
            Assert.Equal("existing-receipt", receipt.Reference);
            Assert.Equal(Guid.Empty, receipt.Version);
            Assert.Null(receipt.Method);
            Assert.Empty(await db.Set<CommercialInvoice>().ToListAsync(Ct));
            Assert.Empty(await db.Set<CommercialFinancialEntry>().ToListAsync(Ct));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    [BudgetSqlFact]
    public async Task FinancialLedgerTracksPartialSettlementRefundAndCreditAndRejectsDuplicateAndStaleRequests()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true, enableCommercial: true);
        await BootstrapPlatformAsync(fixture);
        var (owner, _) = await SignInPlatformAiAsync(fixture, "PlatformOwner");
        var (clerk, actor) = await SignInPlatformAiAsync(fixture, "PlatformFinanceClerk");
        var (corrector, _) = await SignInPlatformAiAsync(fixture, "PlatformFinanceCorrector");
        var (refundOperator, _) = await SignInPlatformAiAsync(fixture, "PlatformFinanceRefundOperator");
        using var guest = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var onboard = owner;
        using var payments = clerk;
        using var corrections = corrector;
        using var refunds = refundOperator;
        const string commercial = "/api/v1/platform/commercial";
        const string finance = "/api/v1/platform/finance";
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(finance + "/invoices")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onboard.GetAsync(finance + "/invoices")).StatusCode);

        var customer = await PostJson(onboard, commercial + "/customers",
            new { Name = "Ledger customer", Email = "ledger-customer@example.test", Active = true });
        var customerId = customer.GetProperty("id").GetGuid();
        var restaurant = await PostJson(onboard, commercial + "/restaurants", new
        {
            CustomerId = customerId, Slug = "ledger-restaurant", NameAr = "مطعم مالي", NameEn = "Ledger restaurant",
            Phone = "+962790000001", OwnerEmail = "ledger-owner@example.test", OwnerName = "Ledger owner", Enabled = true
        });
        var plans = await onboard.GetFromJsonAsync<JsonElement>(commercial + "/plans?search=Basic");
        var plan = Assert.Single(plans.GetProperty("items").EnumerateArray());
        var today = DateOnly.FromDateTime(fixture.Clock.UtcNow);
        var subscription = await PostJson(onboard, commercial + "/subscriptions", new
        {
            RestaurantId = restaurant.GetProperty("id").GetGuid(), CustomerId = customerId,
            PlanId = plan.GetProperty("id").GetGuid(), StartsOn = today, EndsBefore = today.AddDays(30)
        });
        var subscriptionId = subscription.GetProperty("id").GetGuid();
        var invoices = await clerk.GetFromJsonAsync<JsonElement>(finance + "/invoices");
        var invoiceId = Assert.Single(invoices.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        var invoicePath = finance + $"/invoices/{invoiceId}";
        using (var deniedPdf = await clerk.GetAsync(invoicePath + "/pdf"))
            Assert.Equal(HttpStatusCode.Forbidden, deniedPdf.StatusCode);
        var paymentPath = finance + $"/subscriptions/{subscriptionId}/payments";
        var payment = new { Reference = "ledger-receipt", Amount = 40m, Currency = "USD", PaidOn = today };
        var paymentKey = Guid.NewGuid();
        using var recorded = await FinancePost(clerk, paymentPath, paymentKey, payment);
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        var paymentId = (await recorded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var replay = await FinancePost(clerk, paymentPath, paymentKey, payment);
        Assert.Equal(paymentId, (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        using var mismatch = await FinancePost(clerk, paymentPath, paymentKey, payment with { Amount = 41 });
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);

        var paymentDetailPath = finance + $"/payments/{paymentId}";
        async Task<Guid> Version(string route, string property) =>
            (await clerk.GetFromJsonAsync<JsonElement>(route)).GetProperty(property).GetProperty("version").GetGuid();
        var allocation = new
        {
            InvoiceId = invoiceId, InvoiceVersion = await Version(invoicePath, "invoice"),
            PaymentId = paymentId, PaymentVersion = await Version(paymentDetailPath, "payment"), Amount = 10m, Reason = "Partial settlement"
        };
        var concurrent = await Task.WhenAll(
            FinancePost(clerk, finance + "/allocations", Guid.NewGuid(), allocation),
            FinancePost(clerk, finance + "/allocations", Guid.NewGuid(), allocation));
        using var first = concurrent[0];
        using var second = concurrent[1];
        Assert.Single(concurrent, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(concurrent, x => x.StatusCode == HttpStatusCode.Conflict);
        using var stale = await FinancePost(clerk, finance + "/allocations", Guid.NewGuid(), allocation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var partial = await clerk.GetFromJsonAsync<JsonElement>(invoicePath);
        Assert.Equal("partiallyPaid", partial.GetProperty("status").GetString());
        Assert.Equal(19m, partial.GetProperty("outstanding").GetDecimal());
        Assert.Contains(partial.GetProperty("history").EnumerateArray(), x => x.GetProperty("actorId").GetGuid() == actor);
        var refund = new { PaymentId = paymentId, PaymentVersion = await Version(paymentDetailPath, "payment"),
            Amount = 30m, Reason = "Customer requested return of unused balance" };
        using var denied = await FinancePost(clerk, finance + "/refunds", Guid.NewGuid(), refund);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var excessive = await FinancePost(refundOperator, finance + "/refunds", Guid.NewGuid(), refund with { Amount = 31m });
        Assert.Equal(HttpStatusCode.Conflict, excessive.StatusCode);
        using var returned = await FinancePost(refundOperator, finance + "/refunds", Guid.NewGuid(), refund);
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);

        using var credit = await FinancePost(corrector, finance + "/credit-notes", Guid.NewGuid(), new
        {
            InvoiceId = invoiceId, InvoiceVersion = await Version(invoicePath, "invoice"), Amount = 19m, Reason = "Invoice correction"
        });
        Assert.Equal(HttpStatusCode.OK, credit.StatusCode);
        var settled = await clerk.GetFromJsonAsync<JsonElement>(invoicePath);
        Assert.Equal(0m, settled.GetProperty("outstanding").GetDecimal());
        Assert.Equal(19m, settled.GetProperty("credited").GetDecimal());
        var totals = await clerk.GetFromJsonAsync<JsonElement>(finance + $"/totals?customerId={customerId}");
        var usd = Assert.Single(totals.EnumerateArray());
        Assert.Equal("USD", usd.GetProperty("currency").GetString());
        Assert.Equal(10m, usd.GetProperty("netReceipts").GetDecimal());
        Assert.Equal(0m, usd.GetProperty("customerCredit").GetDecimal());
        var report = await clerk.GetFromJsonAsync<JsonElement>(finance + $"/report?from={today:yyyy-MM-dd}&through={today:yyyy-MM-dd}");
        Assert.Contains(report.EnumerateArray(), x => x.GetProperty("metric").GetString() == "netAllocatedByPlan" &&
            x.GetProperty("amount").GetDecimal() == 10m);

        var secondRestaurant = await PostJson(onboard, commercial + "/restaurants", new
        {
            CustomerId = customerId, Slug = "ledger-restaurant-jp", NameAr = "مطعم ثان", NameEn = "Second ledger restaurant",
            Phone = "+962790000002", OwnerEmail = "ledger-owner-jp@example.test", OwnerName = "Second owner", Enabled = true
        });
        var secondPlan = await PostJson(onboard, commercial + "/plans",
            new { Name = "Japan", Price = 3000m, Currency = "JPY", Cycle = 1, Available = true });
        var secondSubscription = await PostJson(onboard, commercial + "/subscriptions", new
        {
            RestaurantId = secondRestaurant.GetProperty("id").GetGuid(), CustomerId = customerId,
            PlanId = secondPlan.GetProperty("id").GetGuid(), StartsOn = today, EndsBefore = today.AddDays(30)
        });
        var yen = await clerk.GetFromJsonAsync<JsonElement>(finance + "/invoices?currency=JPY");
        var yenInvoice = Assert.Single(yen.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        using var wrongCurrency = await FinancePost(clerk, finance + "/allocations", Guid.NewGuid(), allocation with
        {
            InvoiceId = yenInvoice, InvoiceVersion = await Version(finance + $"/invoices/{yenInvoice}", "invoice"),
            PaymentVersion = await Version(paymentDetailPath, "payment"), Amount = 1m
        });
        Assert.Equal(HttpStatusCode.Conflict, wrongCurrency.StatusCode);
        using var yenFractions = await FinancePost(clerk,
            finance + $"/subscriptions/{secondSubscription.GetProperty("id").GetGuid()}/payments",
            Guid.NewGuid(), payment with { Currency = "JPY", Amount = 1.5m });
        Assert.Equal(HttpStatusCode.Conflict, yenFractions.StatusCode);

        // Represent a pre-migration receipt without changing the original payment row used above.
        var legacyId = Guid.NewGuid();
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Add(new CommercialPayment { Id = legacyId, Version = Guid.Empty, SubscriptionId = subscriptionId,
                Reference = "legacy-opening-receipt", Amount = 50m, Currency = "USD", PaidOn = today, ActorId = actor });
            await db.SaveChangesAsync(Ct);
        }
        var legacyDetail = finance + $"/payments/{legacyId}";
        var reviewPath = legacyDetail + "/verify-opening-credit";
        var pending = await clerk.GetFromJsonAsync<JsonElement>(legacyDetail);
        Assert.True(pending.GetProperty("requiresReview").GetBoolean());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("available").ValueKind);
        var review = new { Version = Guid.Empty, ApprovedAmount = 12m,
            EvidenceReference = "Prior statement 57", Reason = "Only 12 remains unallocated" };
        using var deniedReview = await FinancePost(clerk, reviewPath, Guid.NewGuid(), review);
        Assert.Equal(HttpStatusCode.Forbidden, deniedReview.StatusCode);
        using var overReview = await FinancePost(corrector, reviewPath, Guid.NewGuid(), review with { ApprovedAmount = 51m });
        Assert.Equal(HttpStatusCode.Conflict, overReview.StatusCode);
        var firstKey = Guid.NewGuid();
        var secondKey = Guid.NewGuid();
        var approvals = await Task.WhenAll(FinancePost(corrector, reviewPath, firstKey, review),
            FinancePost(corrector, reviewPath, secondKey, review));
        using var approvalFirst = approvals[0];
        using var approvalSecond = approvals[1];
        Assert.Single(approvals, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(approvals, x => x.StatusCode == HttpStatusCode.Conflict);
        var repeatKey = approvalFirst.IsSuccessStatusCode ? firstKey : secondKey;
        using var repeated = await FinancePost(corrector, reviewPath, repeatKey, review);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var approved = await clerk.GetFromJsonAsync<JsonElement>(legacyDetail);
        Assert.Equal(12m, approved.GetProperty("available").GetDecimal());
        Assert.Equal("Prior statement 57", approved.GetProperty("openingCredit").GetProperty("evidenceReference").GetString());
        Assert.Single(approved.GetProperty("history").EnumerateArray());
        var legacyRefund = new { PaymentId = legacyId, PaymentVersion = await Version(legacyDetail, "payment"),
            Amount = 13m, Reason = "Opening credit refund" };
        using var legacyExcess = await FinancePost(refundOperator, finance + "/refunds", Guid.NewGuid(), legacyRefund);
        Assert.Equal(HttpStatusCode.Conflict, legacyExcess.StatusCode);
        using var legacyReturn = await FinancePost(refundOperator, finance + "/refunds", Guid.NewGuid(), legacyRefund with { Amount = 5m });
        Assert.Equal(HttpStatusCode.OK, legacyReturn.StatusCode);
        var finalTotals = await clerk.GetFromJsonAsync<JsonElement>(finance + $"/totals?customerId={customerId}");
        Assert.Equal(7m, Assert.Single(finalTotals.EnumerateArray(), x => x.GetProperty("currency").GetString() == "USD")
            .GetProperty("customerCredit").GetDecimal());
    }

    private static async Task<HttpResponseMessage> FinancePost(HttpClient client, string path, Guid key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key.ToString());
        return await client.SendAsync(request);
    }
}
