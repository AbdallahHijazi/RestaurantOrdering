using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.Infrastructure.Services;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed partial class AiBudgetEnforcementTests
{
    [Theory]
    [InlineData("EXAMPLE.NET.", "example.net")]
    [InlineData("Bücher.example.com", "xn--bcher-kva.example.com")]
    public void NormalizesCustomHost(string raw, string normalized) =>
        Assert.Equal(normalized, RestaurantDomains.Normalize(raw));

    [Theory]
    [InlineData("localhost")]
    [InlineData("corp.internal")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("example.net:443")]
    [InlineData("user@example.net")]
    [InlineData("example.net/admin")]
    [InlineData("other..example.net")]
    public void RejectsInvalidCustomHost(string raw) =>
        Assert.Throws<ConflictException>(() => RestaurantDomains.Normalize(raw));

    [BudgetSqlFact]
    public async Task VerifiedDomainRequiresEntitlementDnsAndTlsBeforePublication()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true);
        var job = await fixture.CreateJobAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var customer = new CommercialCustomer { Name = "Domain fixture", Email = "domain@example.test" };
        var restaurant = new CommercialRestaurant { CustomerId = customer.Id, RestaurantId = job.RestaurantId };
        var plan = await db.Set<CommercialPlan>().FirstAsync(x => x.Name == "Basic", Ct);
        var today = DateOnly.FromDateTime(fixture.Clock.UtcNow);
        var subscription = new CommercialSubscription { CustomerId = customer.Id, RestaurantId = job.RestaurantId,
            State = SubscriptionState.Active, PlanId = plan.Id, PlanName = plan.Name, Currency = "USD",
            StartsOn = today, EndsBefore = today.AddDays(10) };
        db.AddRange(customer, restaurant, subscription);
        await db.SaveChangesAsync(Ct);

        const string host = "menu-qa.example.test";
        var target = "edge.example.test";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Domains:Resolver"] = "https://resolver.example.test/dns-query",
            ["Domains:CnameTarget"] = target,
            ["Domains:AllowTestHosts"] = "true",
            [$"Domains:PlanLimits:{plan.Id:D}"] = "2"
        }).Build();
        using var resolver = new DomainResolver(host, target);
        var domains = new RestaurantDomains(db, fixture.Clock, config, resolver);
        var actor = new PlatformProfile(Guid.NewGuid(), "domain-admin@example.test", [],
            [PlatformAccess.WriteDomains, PlatformAccess.VerifyDomains, PlatformAccess.PublishDomains]);
        var generated = JsonSerializer.SerializeToElement(await domains.Register(actor, job.RestaurantId, host, Ct));
        var id = generated.GetProperty("Id").GetGuid();
        await Assert.ThrowsAsync<ConflictException>(() => domains.Register(actor, job.RestaurantId, host.ToUpperInvariant(), Ct));
        var rejected = JsonSerializer.SerializeToElement(await domains.Verify(actor, id, generated.GetProperty("Version").GetGuid(), Ct));
        Assert.Equal(JsonValueKind.Null, rejected.GetProperty("VerifiedUntilUtc").ValueKind);

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(2);
        resolver.Challenge = generated.GetProperty("TxtValue").GetString()!;
        var verified = JsonSerializer.SerializeToElement(await domains.Verify(actor, id, rejected.GetProperty("Version").GetGuid(), Ct));
        Assert.Equal(JsonValueKind.String, verified.GetProperty("VerifiedUntilUtc").ValueKind);
        var version = verified.GetProperty("Version").GetGuid();
        await Assert.ThrowsAsync<ConflictException>(() => domains.Publish(actor, id, version, true, Ct));
        Assert.Null(await domains.ResolvePublic(host, Ct));

        config["Domains:EdgeCertificates:0:Host"] = host;
        config["Domains:EdgeCertificates:0:ExpiresUtc"] = fixture.Clock.UtcNow.AddHours(12).ToString("O");
        await domains.Publish(actor, id, version, true, Ct);
        Assert.Equal(job.RestaurantId, (await domains.ResolvePublic(host, Ct))!.Value.Id);
        subscription.State = SubscriptionState.Suspended;
        await db.SaveChangesAsync(Ct);
        Assert.Null(await domains.ResolvePublic(host, Ct));
    }

    private sealed class DomainResolver(string host, string target) : HttpMessageHandler, IHttpClientFactory
    {
        public string Challenge { get; set; } = new string('0', 64);
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("resolver.example.test", request.RequestUri!.Host);
            var txt = request.RequestUri.Query.Contains("type=TXT", StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    Status = 0, Answer = new[] { new { name = txt ? "_restaurant-verification." + host : host,
                        type = txt ? 16 : 5, data = txt ? "\"" + Challenge + "\"" : target } }
                }, options: JsonSerializerOptions.Default)
            });
        }
    }

    [BudgetSqlFact]
    public async Task SupportTicketKeepsInternalNotesAndAttachmentsWithinTheRestaurant()
    {
        await using var fixture = await BudgetFixture.CreateAsync(enablePlatform: true, enableCommercial: true);
        await BootstrapPlatformAsync(fixture);
        var (platform, actorId) = await SignInPlatformAiAsync(fixture, PlatformAccess.Owner,
            PlatformAccess.SupportManager, PlatformAccess.NotificationReader);
        using var platformClient = platform;
        using var anonymous = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        const string support = "/api/v1/platform/support";
        using (var denied = await anonymous.GetAsync(support + "/tickets"))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        var (unqualified, _) = await SignInPlatformAiAsync(fixture, PlatformAccess.Administrator);
        using (unqualified)
        using (var denied = await unqualified.GetAsync(support + "/tickets"))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var customer = await PostJson(platform, "/api/v1/platform/commercial/customers",
            new { Name = "Support QA customer", Email = "support-customer@example.test", Active = true });
        var id = customer.GetProperty("id").GetGuid();
        var first = await CreateRestaurant(id, "support-qa-one");
        var second = await CreateRestaurant(id, "support-qa-two");
        using var firstClient = first.Client;
        using var secondClient = second.Client;
        string Path(Guid restaurant) => $"/api/v1/admin/restaurants/{restaurant}/support";
        var firstPath = Path(first.Id);
        var secondPath = Path(second.Id);

        var categories = await firstClient.GetFromJsonAsync<JsonElement>(firstPath + "/categories");
        var category = categories.EnumerateArray().First().GetProperty("id").GetGuid();
        var otherCustomer = await PostJson(platform, "/api/v1/platform/commercial/customers",
            new { Name = "Unrelated QA customer", Email = "unrelated-customer@example.test", Active = true });
        using (var mismatched = await platform.PostAsJsonAsync(support + "/tickets", new
               {
                   CustomerId = otherCustomer.GetProperty("id").GetGuid(), RestaurantId = first.Id,
                   CategoryId = category, Title = "Mismatched tenant", Description = "Must not be persisted"
               }))
            Assert.Equal(HttpStatusCode.Conflict, mismatched.StatusCode);
        var ticket = await PostJson(firstClient, firstPath + "/tickets", new
        {
            CategoryId = category, Title = "QA ticket", Description = "Restaurant-visible description"
        });
        var suffix = "/tickets/" + ticket.GetProperty("id").GetGuid();
        var detail = await platform.GetFromJsonAsync<JsonElement>(support + suffix);
        var version = detail.GetProperty("version").GetGuid();
        using (var note = await platform.PostAsJsonAsync(support + suffix + "/actions",
                   new { Version = version, Action = "note", Message = "Internal support text" }))
            Assert.Equal(HttpStatusCode.NoContent, note.StatusCode);
        using (var stale = await platform.PostAsJsonAsync(support + suffix + "/actions",
                   new { Version = version, Action = "reply", Message = "This should not be saved" }))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var restaurantCopy = await firstClient.GetFromJsonAsync<JsonElement>(firstPath + suffix);
        Assert.DoesNotContain("Internal support text", restaurantCopy.GetRawText(), StringComparison.Ordinal);
        Assert.Single(restaurantCopy.GetProperty("entries").EnumerateArray());

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("private QA attachment")), "file", "qa.txt");
        using var upload = await firstClient.PostAsync(firstPath + suffix + "/attachments", form);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var file = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var filePath = suffix + "/attachments/" + file;
        using (var downloaded = await firstClient.GetAsync(firstPath + filePath))
        {
            Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
            Assert.Equal("private QA attachment", await downloaded.Content.ReadAsStringAsync());
        }
        using (var crossRestaurant = await secondClient.GetAsync(secondPath + filePath))
            Assert.Equal(HttpStatusCode.NotFound, crossRestaurant.StatusCode);
        using (var forgedRestaurant = await secondClient.GetAsync(firstPath + filePath))
            Assert.Equal(HttpStatusCode.NotFound, forgedRestaurant.StatusCode);

        async Task<Guid> Version()
        {
            var value = await platform.GetFromJsonAsync<JsonElement>(support + suffix);
            return value.GetProperty("version").GetGuid();
        }
        async Task Act(string action, int? status = null, int? priority = null, Guid? assignee = null, string? message = null)
        {
            using var response = await platform.PostAsJsonAsync(support + suffix + "/actions",
                new { Version = await Version(), Action = action, Status = status, Priority = priority, AssigneeId = assignee, Message = message });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        await Act("assign", assignee: actorId);
        var (agent, agentId) = await SignInPlatformAiAsync(fixture, PlatformAccess.SupportAgent);
        using (agent)
        using (var forbidden = await agent.PostAsJsonAsync(support + suffix + "/actions",
                   new { Version = await Version(), Action = "assign", AssigneeId = agentId }))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await Act("assign", assignee: agentId);
        var filtered = await platform.GetFromJsonAsync<JsonElement>(support + $"/tickets?search=QA%20ticket&assignee={agentId}");
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());
        var unassigned = await platform.GetFromJsonAsync<JsonElement>(support + "/tickets?unassigned=true");
        Assert.Equal(0, unassigned.GetProperty("totalCount").GetInt32());
        await Act("priority", priority: 2);
        await Act("status", status: 1);
        await Act("reply", message: "Public support reply");
        using (var response = await firstClient.PostAsJsonAsync(firstPath + suffix + "/actions",
                   new { Version = await Version(), Action = "reply", Message = "Customer reply" }))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await Act("status", status: 4);
        await Act("status", status: 5);
        using (var response = await firstClient.PostAsJsonAsync(firstPath + suffix + "/actions",
                   new { Version = await Version(), Action = "reopen" }))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(1);
        var dashboard = await platform.GetFromJsonAsync<JsonElement>(support + "/dashboard");
        Assert.Equal(1, dashboard.GetProperty("total").GetInt32());
        var feed = await platform.GetFromJsonAsync<JsonElement>("/api/v1/platform/notifications?category=support");
        var events = feed.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("notice").GetProperty("event").GetString()).ToArray();
        Assert.Contains("support.reply", events);
        Assert.Contains("support.assign", events);
        Assert.Contains("support.reassigned", events);
        Assert.Contains("support.reopen", events);
        Assert.DoesNotContain("support.note", events);

        async Task<(Guid Id, HttpClient Client)> CreateRestaurant(Guid customerId, string slug)
        {
            var email = slug + "@example.test";
            const string commercial = "/api/v1/platform/commercial";
            var restaurant = await PostJson(platform, commercial + "/restaurants", new
            {
                CustomerId = customerId, Slug = slug, NameAr = "مطعم اختبار", NameEn = slug,
                Phone = "+962790000009", OwnerEmail = email, OwnerName = slug, Enabled = true
            });
            var restaurantId = restaurant.GetProperty("id").GetGuid();
            var handoff = await PostJson(platform, commercial + "/restaurants/" + restaurantId + "/owner-access", new { });
            using var accepted = await anonymous.PostAsJsonAsync("/api/v1/auth/restaurant-owner-access", new
            {
                UserId = handoff.GetProperty("userId").GetGuid(), Code = handoff.GetProperty("code").GetString(),
                Password = PlatformTestPassword
            });
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
            var session = await PostJson(anonymous, "/api/v1/auth/login", new { Email = email, Password = PlatformTestPassword });
            var client = fixture.Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
            return (restaurantId, client);
        }
    }
}
