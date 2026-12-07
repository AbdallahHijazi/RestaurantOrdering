using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    [BudgetSqlFact]
    public async Task CommercialOnboardingProtectsTenantAccessAndKeepsExistingOrdersAfterSuspension()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true, enableCommercial: true);
        await BootstrapPlatformAsync(fixture);
        var (admin, actor) = await SignInPlatformAiAsync(fixture, PlatformAccess.Owner, PlatformAccess.FinanceClerk,
            PlatformAccess.NotificationReader);
        var (limited, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.Administrator);
        using var platform = admin;
        using var platformAdministrator = limited;
        using var guest = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        const string api = "/api/v1/platform/commercial";
        const string ownerEmail = "commercial-owner@example.test";
        const string slug = "commercial-mvp-test";
        var today = DateOnly.FromDateTime(fixture.Clock.UtcNow);

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(api + "/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await platformAdministrator.GetAsync(api + "/plans")).StatusCode);
        var customer = await PostJson(platform, api + "/customers", new { Name = "Example Commercial Ltd", Email = "test@example.test", Active = true });
        var customerId = customer.GetProperty("id").GetGuid();
        var restaurant = await PostJson(platform, api + "/restaurants", new
        {
            CustomerId = customerId, Slug = slug, NameAr = "مطعم تجاري", NameEn = "Commercial Restaurant",
            Phone = "+962790000001", OwnerEmail = ownerEmail, OwnerName = "Test owner", Enabled = true
        });
        var restaurantId = restaurant.GetProperty("id").GetGuid();
        var directory = await platform.GetFromJsonAsync<JsonElement>(api + "/restaurants?search=" + slug);
        Assert.Equal(1, directory.GetProperty("totalCount").GetInt32());

        var handoff = await PostJson(platform, $"{api}/restaurants/{restaurantId}/owner-access", new { });
        var code = new { UserId = handoff.GetProperty("userId").GetGuid(), Code = handoff.GetProperty("code").GetString(),
            Password = PlatformTestPassword };
        using (var response = await guest.PostAsJsonAsync("/api/v1/auth/restaurant-owner-access", code))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using (var response = await guest.PostAsJsonAsync("/api/v1/auth/restaurant-owner-access", code))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var signedIn = await PostJson(guest, "/api/v1/auth/login", new { Email = ownerEmail, code.Password });
        using var owner = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signedIn.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.GetAsync(api + "/restaurants")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.GetAsync("/api/v1/platform/finance/invoices")).StatusCode);

        var catalog = "/api/v1/admin/restaurants/" + restaurantId;
        var category = await PostJson(owner, catalog + "/categories", new { NameAr = "أصناف", NameEn = "Meals", IsActive = true });
        var item = await PostJson(owner, catalog + "/menu-items", new
        {
            CategoryId = category.GetProperty("id").GetGuid(), NameAr = "طبق", NameEn = "Meal", Price = 10, IsAvailable = true, IsActive = true
        });
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/api/v1/public/restaurants/{slug}/menu")).StatusCode);

        var planResponse = await platform.GetFromJsonAsync<JsonElement>(api + "/plans?search=Basic");
        var plan = Assert.Single(planResponse.GetProperty("items").EnumerateArray());
        await PostJson(platform, api + "/plans/" + plan.GetProperty("id").GetGuid(), new
        {
            Name = "Basic", Price = 29m, Currency = "USD", Cycle = 1, Available = true, OnlineOrders = true,
            AiTranslation = true, MonthlyAiOperations = 0, Version = plan.GetProperty("version").GetGuid()
        });
        var subscription = await PostJson(platform, api + "/subscriptions", new
        {
            RestaurantId = restaurantId, CustomerId = customerId, PlanId = plan.GetProperty("id").GetGuid(),
            StartsOn = today, EndsBefore = today.AddDays(30)
        });
        var subscriptionId = subscription.GetProperty("id").GetGuid();
        var order = new { GuestName = "Customer", GuestPhone = "+962790000002", OrderType = 1, Locale = "en",
            Items = new[] { new { MenuItemId = item.GetProperty("id").GetGuid(), Quantity = 1 } } };
        var orderPath = $"/api/v1/public/restaurants/{slug}/orders";
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsJsonAsync(orderPath, order)).StatusCode);
        var payment = new { Reference = "offline-test", Amount = 29, Currency = "USD", PaidOn = today };
        var paymentPath = $"{api}/subscriptions/{subscriptionId}/payments";
        var first = await PostJson(platform, paymentPath, payment);
        var repeat = await PostJson(platform, paymentPath, payment);
        Assert.Equal(first.GetProperty("id").GetGuid(), repeat.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await platform.PostAsJsonAsync(paymentPath, payment with { Amount = 30 })).StatusCode);
        var change = $"{api}/subscriptions/{subscriptionId}/change";
        var activated = await PostJson(platform, change, new { Action = "activate", Version = subscription.GetProperty("version").GetGuid() });
        var aiJob = await fixture.CreateJobAsync(restaurantId);
        var operationId = Guid.NewGuid();
        var attempt = new RestaurantOrdering.Application.Common.Translation.TranslationProviderAttempt(
            Guid.NewGuid(), restaurantId, aiJob.Id, aiJob.WorkerId!, aiJob.ClaimedAt!.Value);
        Assert.True(await fixture.Ledger.BeginAsync(operationId, attempt, AiOperationCategory.Translation, Model, Ct));
        var decision = await fixture.Ledger.AuthorizeDispatchAsync(operationId, attempt, new(256, "default", 1000), Ct);
        Assert.Equal(RestaurantOrdering.Infrastructure.Translation.AiBudgetDispatchDecision.Deferred, decision);
        var placed = await PostJson(guest, orderPath, order);
        var orderId = placed.GetProperty("orderId").GetGuid();
        var stale = await platform.PostAsJsonAsync(change, new { Action = "cancel", Version = subscription.GetProperty("version").GetGuid() });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var suspended = await PostJson(platform, change, new { Action = "suspend", Version = activated.GetProperty("version").GetGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsJsonAsync(orderPath, order)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PatchAsJsonAsync(catalog + $"/orders/{orderId}/status", new { NewStatus = 2 })).StatusCode);
        var renewed = await PostJson(platform, change, new { Action = "renew", Version = suspended.GetProperty("version").GetGuid(), EndsBefore = today.AddDays(60) });
        Assert.Equal(HttpStatusCode.Created, (await guest.PostAsJsonAsync(orderPath, order)).StatusCode);
        var dashboard = await platform.GetFromJsonAsync<JsonElement>("/api/v1/platform/dashboard");
        Assert.Equal(1, dashboard.GetProperty("activeSubscriptions").GetInt32());
        Assert.Equal(29m, Assert.Single(dashboard.GetProperty("collected").EnumerateArray()).GetProperty("amount").GetDecimal());
        var history = await platform.GetFromJsonAsync<JsonElement>($"{api}/subscriptions/{subscriptionId}");
        Assert.All(history.GetProperty("history").EnumerateArray(), entry =>
            Assert.Equal(actor, entry.GetProperty("actorId").GetGuid()));

        foreach (var (notificationCategory, expected) in new[]
        {
            ("commercial", new[] { "customer.created", "restaurant.created", "subscription.created", "subscription.suspend", "subscription.renew" }),
            ("finance", new[] { "invoice.issued", "payment.recorded" })
        })
        {
            var inbox = await platform.GetFromJsonAsync<JsonElement>($"/api/v1/platform/notifications?category={notificationCategory}");
            var events = inbox.GetProperty("items").EnumerateArray()
                .Select(entry => entry.GetProperty("notice").GetProperty("event").GetString()).ToArray();
            Assert.All(expected, action => Assert.Contains(action, events));
        }

        var beforeExpiry = fixture.Clock.UtcNow;
        var options = fixture.Factory.Services.GetRequiredService<IOptions<PlatformNotificationOptions>>().Value;
        options.SubscriptionReminderDays = 3;
        options.InvoiceReminderDays = 3;
        foreach (var day in new[] { 28, 31, 58, 60, 60 })
        {
            fixture.Clock.UtcNow = today.AddDays(day).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PlatformNotificationDelivery>().RunAsync(Ct);
        }
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<PlatformIdentityDbContext>();
            var reminders = await identity.Set<PlatformScheduledNotice>().AsNoTracking().ToListAsync(Ct);
            Assert.Single(reminders, row => row.EntityId == subscriptionId && row.Event == "subscription.expiring");
            Assert.Single(reminders, row => row.EntityId == subscriptionId && row.Event == "subscription.expired");
            Assert.Contains(reminders, row => row.Event == "invoice.due-soon");
            Assert.Contains(reminders, row => row.Event == "invoice.overdue");
            Assert.All(reminders.GroupBy(row => (row.EntityId, row.Event)), rows => Assert.Single(rows));
        }
        fixture.Clock.UtcNow = today.AddDays(60).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsJsonAsync(orderPath, order)).StatusCode);
        fixture.Clock.UtcNow = beforeExpiry;

        await PostJson(platform, $"{api}/restaurants/{restaurantId}/owner-access", new { });
        using var revokedOwnerSession = await owner.GetAsync(catalog + "/orders");
        Assert.Equal(HttpStatusCode.Unauthorized, revokedOwnerSession.StatusCode);

        var version = renewed.GetProperty("version").GetGuid();
        var concurrent = await Task.WhenAll(
            platform.PostAsJsonAsync(change, new { Action = "suspend", Version = version }),
            platform.PostAsJsonAsync(change, new { Action = "cancel", Version = version }));
        using var firstTransition = concurrent[0];
        using var secondTransition = concurrent[1];
        Assert.Single(concurrent, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(concurrent, response => response.StatusCode == HttpStatusCode.Conflict);
    }

    private static async Task<JsonElement> PostJson(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.True(response.IsSuccessStatusCode, $"Request to {path} returned {(int)response.StatusCode}: " +
            (response.IsSuccessStatusCode ? "" : await response.Content.ReadAsStringAsync()));
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}

