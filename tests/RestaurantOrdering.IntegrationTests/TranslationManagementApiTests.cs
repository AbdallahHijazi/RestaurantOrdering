using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class TranslationManagementApiTests
{
    [Fact]
    public async Task InboxAggregatesTenantExceptionsAndSearchFindsPublishedContent()
    {
        using var factory = TestWebApplicationFactory.CreateTranslationVerification();
        var tenant = await SeedAsync(factory.Services, addExceptions: true);
        var other = await SeedAsync(factory.Services, addExceptions: false);
        using var client = await CreateClientAsync(factory, tenant);
        var root = tenant.Root;

        var inbox = (await client.GetFromJsonAsync<TranslationManagementResult>(root + "/management"))!;
        Assert.Equal(new TranslationManagementSummary(1, 2, 1, 1), inbox.Summary);
        Assert.Equal(4, inbox.TotalCount);
        Assert.DoesNotContain(inbox.Items, row => row.Attention == "Ready");
        var failed = Assert.Single(inbox.Items, row => row.Attention == "Failed");
        Assert.Equal(tenant.FailedJob, failed.TranslationId);
        Assert.Equal("PROVIDER_FAILURE", failed.ReasonCode);
        Assert.Equal("de", failed.SourceLocale);
        Assert.Equal("Outdated", Assert.Single(inbox.Items, row => row.Attention == "Outdated").PublicationStatus);

        foreach (var query in new[] { "Linsensuppe", "Quellbeschreibung", "Published%20wording", "Translated%20description", "en" })
        {
            var search = (await client.GetFromJsonAsync<TranslationManagementResult>(root + "/management?search=" + query))!;
            Assert.Contains(search.Items, row => row.TranslationId == tenant.CategoryTranslation && row.Attention == "Ready");
        }

        var global = root + "/management?search=en&pageSize=2";
        var page1 = (await client.GetFromJsonAsync<TranslationManagementResult>(global))!;
        var page2 = (await client.GetFromJsonAsync<TranslationManagementResult>(global + "&page=2"))!;
        var repeat = (await client.GetFromJsonAsync<TranslationManagementResult>(global))!;
        Assert.Equal(6, page1.TotalCount);
        Assert.Equal(page1.Items, repeat.Items);
        Assert.Empty(page1.Items.Select(row => row.EntityId).Intersect(page2.Items.Select(row => row.EntityId)));

        var filtered = (await client.GetFromJsonAsync<TranslationManagementResult>(root + "/management?attention=Failed"))!;
        Assert.Equal(failed, Assert.Single(filtered.Items));
        var isolated = (await client.GetFromJsonAsync<TranslationManagementResult>(root + "/management?search=" + other.Marker))!;
        Assert.Empty(isolated.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(other.Root + "/management?search=en")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(root + "/" + other.CategoryTranslation + "?includeSource=true")).StatusCode);

        var detail = (await client.GetFromJsonAsync<TranslationReviewDto>(root + "/" + tenant.CategoryTranslation + "?includeSource=true"))!;
        Assert.Equal("de", detail.SourceLocale);
        Assert.Equal("Linsensuppe", detail.SourceName);
        Assert.Equal("Quellbeschreibung", detail.SourceDescription);
        Assert.Equal("Current", detail.ManagementPublicationStatus);
        Assert.True(detail.CanStartDraft);
    }

    [Fact]
    public async Task EmptyInboxAndJobsHaveIndependentLifecycles()
    {
        using var factory = TestWebApplicationFactory.CreateTranslationVerification();
        var empty = await SeedAsync(factory.Services, addExceptions: false);
        using var emptyClient = await CreateClientAsync(factory, empty);
        var inbox = (await emptyClient.GetFromJsonAsync<TranslationManagementResult>(empty.Root + "/management"))!;
        Assert.Empty(inbox.Items);
        Assert.Equal(new TranslationManagementSummary(1, 0, 0, 0), inbox.Summary);

        var tenant = await SeedAsync(factory.Services, addExceptions: true);
        using var client = await CreateClientAsync(factory, tenant);
        using var anonymous = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(tenant.Root + "/jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await emptyClient.GetAsync(tenant.Root + "/jobs")).StatusCode);
        var failed = (await client.GetFromJsonAsync<TranslationManagementJobsResult>(tenant.Root + "/jobs?status=Failed"))!;
        var job = Assert.Single(failed.Items);
        Assert.Equal(tenant.FailedJob, job.Id);
        Assert.True(job.CanRetry);
        Assert.Equal("PROVIDER_FAILURE", job.ReasonCode);
        Assert.NotNull(job.CompletedAt);

        try
        {
            using var retry = await client.PostAsync(tenant.Root + "/" + job.Id + "/retry", null);
            retry.EnsureSuccessStatusCode();
            var queued = (await client.GetFromJsonAsync<TranslationManagementJobsResult>(tenant.Root + "/jobs?status=Processing"))!;
            Assert.Contains(queued.Items, row => row.Id == job.Id && row.Status == "Queued" && !row.CanRetry);
            var completed = (await client.GetFromJsonAsync<TranslationManagementJobsResult>(tenant.Root + "/jobs?status=Completed"))!;
            Assert.Equal("Succeeded", Assert.Single(completed.Items).Status);
        }
        finally
        {
            // A shared SQL verification database must not leave a queued fixture for another test's worker to claim.
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var queuedFixture = await db.TranslationJobs.SingleAsync(row => row.Id == job.Id && row.RestaurantId == tenant.Id);
            queuedFixture.Status = TranslationJobStatus.Failed;
            queuedFixture.LastError = "PROVIDER_FAILURE";
            queuedFixture.CompletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task SearchIncludesMenuItemsAndInactiveTargetRecordsButRequiresViewPermission()
    {
        using var factory = TestWebApplicationFactory.CreateTranslationVerification();
        var tenant = await SeedAsync(factory.Services, addExceptions: false);
        var managerId = Guid.NewGuid();
        var managerEmail = $"management-{managerId:N}@test.local";
        var itemId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var manager = new ApplicationUser
            {
                Id = managerId, RestaurantId = tenant.Id, Email = managerEmail,
                UserName = managerEmail, EmailConfirmed = true
            };
            Assert.True((await users.CreateAsync(manager, TestDataSeeder.CorrectPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(manager, ApplicationRoles.RestaurantManager)).Succeeded);
            var category = await db.Categories.SingleAsync(row => row.RestaurantId == tenant.Id);
            db.MenuItems.Add(new MenuItem
            {
                Id = itemId, RestaurantId = tenant.Id, CategoryId = category.Id, NameAr = "اسم",
                IsAvailable = true, IsActive = true, Price = 5
            });
            if (!await db.LocaleDefinitions.AnyAsync(locale => locale.Code == "fr"))
            {
                db.LocaleDefinitions.Add(new LocaleDefinition { Code = "fr", DisplayName = "French", NativeName = "Français" });
            }
            db.MenuItemTranslations.AddRange(
                new MenuItemTranslation { MenuItemId = itemId, LocaleCode = "de", Name = "Sommergericht", PublishedSourceVersion = 1 },
                new MenuItemTranslation { MenuItemId = itemId, LocaleCode = "en", Name = "Summer dish", PublishedSourceVersion = 1 },
                new MenuItemTranslation
                {
                    MenuItemId = itemId, LocaleCode = "fr", Name = "Plat", Description = "Texte français",
                    PublishedSourceVersion = 1
                });
            await db.SaveChangesAsync();
        }

        using var client = await CreateClientAsync(factory, tenant);
        var path = tenant.Root + "/management?search=Sommergericht";
        var page = (await client.GetFromJsonAsync<TranslationManagementResult>(path))!;
        Assert.Equal(2, page.Items.Count);
        Assert.All(page.Items, item => Assert.Equal(itemId, item.EntityId));
        Assert.Equal("Current", Assert.Single(page.Items, row => row.Locale == "en").PublicationStatus);
        Assert.Equal("Unavailable", Assert.Single(page.Items, row => row.Locale == "fr").PublicationStatus);
        var textSearch = (await client.GetFromJsonAsync<TranslationManagementResult>(
            tenant.Root + "/management?search=" + Uri.EscapeDataString("Texte français")))!;
        Assert.Equal("fr", Assert.Single(textSearch.Items).Locale);

        using var managerClient = await CreateClientAsync(factory, tenant with { Email = managerEmail });
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.GetAsync(tenant.Root + "/jobs")).StatusCode);
        var create = tenant.Root + $"/draft?entityType=MenuItem&entityId={itemId}&locale=en";
        using var denied = await managerClient.PutAsJsonAsync(create, new { Name = "Denied", ConfirmSourceVersion = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task MissingAndHistoricalEntriesUseGuardedManualDrafts()
    {
        using var factory = TestWebApplicationFactory.CreateTranslationVerification();
        var tenant = await SeedAsync(factory.Services, addExceptions: true);
        using var client = await CreateClientAsync(factory, tenant);
        var inbox = (await client.GetFromJsonAsync<TranslationManagementResult>(tenant.Root + "/management"))!;
        var missing = Assert.Single(inbox.Items, row => row.Attention == "Missing");
        Assert.Null(missing.TranslationId);
        var targetUrl = tenant.Root + $"/management/{missing.EntityType}/{missing.EntityId}/{missing.Locale}";
        Assert.Equal(missing, await client.GetFromJsonAsync<TranslationManagementItem>(targetUrl));
        var createUrl = tenant.Root + $"/draft?entityType={missing.EntityType}&entityId={missing.EntityId}&locale={missing.Locale}";
        using var stale = await client.PutAsJsonAsync(createUrl, new { Name = "Manual", ConfirmSourceVersion = 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var wrongSourceLocale = await client.PutAsJsonAsync(createUrl,
            new { Name = "Manual", ConfirmSourceVersion = 2, ExpectedSourceLocale = "ar" });
        Assert.Equal(HttpStatusCode.Conflict, wrongSourceLocale.StatusCode);
        using var written = await client.PutAsJsonAsync(createUrl,
            new { Name = "Manual", ConfirmSourceVersion = 2, ExpectedSourceLocale = "de" });
        written.EnsureSuccessStatusCode();
        var draft = (await written.Content.ReadFromJsonAsync<TranslationReviewDto>())!;
        Assert.Null(draft.PublishedName);
        Assert.True(draft.IsProtected);
        Assert.Equal(draft.TranslationId, (await client.GetFromJsonAsync<TranslationManagementItem>(targetUrl))!.TranslationId);
        using var duplicate = await client.PutAsJsonAsync(createUrl, new { Name = "Duplicate", ConfirmSourceVersion = 2 });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var noGuard = await client.PostAsync(tenant.Root + $"/{draft.TranslationId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, noGuard.StatusCode);
        var timestamp = Uri.EscapeDataString(draft.UpdatedAt!.Value.ToString("O"));
        var approve = tenant.Root + $"/{draft.TranslationId}/approve?expectedSourceVersion=2&expectedUpdatedAt={timestamp}";
        using var mismatchedLocale = await client.PostAsync(approve + "&expectedSourceLocale=ar", null);
        Assert.Equal(HttpStatusCode.Conflict, mismatchedLocale.StatusCode);
        using var matchingLocale = await client.PostAsync(approve + "&expectedSourceLocale=de", null);
        matchingLocale.EnsureSuccessStatusCode();
        Assert.True((await matchingLocale.Content.ReadFromJsonAsync<TranslationReviewDto>())!.IsProtected);

        var historical = Assert.Single(inbox.Items, row => row.Attention == "Outdated");
        var path = tenant.Root + "/" + historical.TranslationId;
        var detail = (await client.GetFromJsonAsync<TranslationReviewDto>(path + "?includeSource=true"))!;
        Assert.True(detail.CanWriteDraft);
        using var accepted = await client.PutAsJsonAsync(path, new
        {
            Name = "Current owner wording", ReviewCurrentSource = true,
            ConfirmSourceVersion = detail.CurrentContentVersion, ExpectedUpdatedAt = detail.UpdatedAt
        });
        accepted.EnsureSuccessStatusCode();
        var rebased = (await accepted.Content.ReadFromJsonAsync<TranslationReviewDto>())!;
        Assert.Equal("Historical", rebased.PublishedName);
        Assert.Equal("Current owner wording", rebased.DraftName);
        Assert.True(rebased.RequiresApprovalGuard);
    }

    private static async Task<HttpClient> CreateClientAsync(TestWebApplicationFactory factory, Tenant tenant)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { tenant.Email, Password = TestDataSeeder.CorrectPassword });
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<Tenant> SeedAsync(IServiceProvider services, bool addExceptions)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ownerId = Guid.NewGuid();
        var restaurantId = Guid.NewGuid();
        var email = $"management-{ownerId:N}@test.local";
        var marker = $"management-{restaurantId:N}";
        var user = new ApplicationUser { Id = ownerId, Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, TestDataSeeder.CorrectPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, ApplicationRoles.RestaurantOwner)).Succeeded);
        foreach (var code in new[] { "de", "en" })
        {
            if (!await db.LocaleDefinitions.AnyAsync(locale => locale.Code == code))
            {
                db.LocaleDefinitions.Add(new LocaleDefinition { Code = code, DisplayName = code, NativeName = code, Direction = TextDirection.Ltr });
            }
        }

        db.Restaurants.Add(new Restaurant { Id = restaurantId, OwnerId = ownerId, Slug = marker, NameAr = marker, NameEn = marker });
        db.RestaurantSettings.Add(new RestaurantSettings { RestaurantId = restaurantId, DefaultLocale = "de" });
        db.RestaurantSupportedLocales.Add(new RestaurantSupportedLocale { RestaurantId = restaurantId, LocaleCode = "en" });
        db.RestaurantTranslations.Add(new RestaurantTranslation { RestaurantId = restaurantId, LocaleCode = "de", Name = marker, PublishedSourceVersion = 1 });
        db.RestaurantTranslations.Add(new RestaurantTranslation { RestaurantId = restaurantId, LocaleCode = "en", Name = marker });
        user.RestaurantId = restaurantId;

        var published = AddCategory(db, restaurantId, "Linsensuppe");
        var translation = new CategoryTranslation
        {
            CategoryId = published.Id, LocaleCode = "en", Name = "Published wording", Description = "Translated description",
            PublishedSourceVersion = 2, PublishedSource = TranslationSource.Machine
        };
        db.CategoryTranslations.Add(translation);
        Guid? failedId = null;
        if (addExceptions)
        {
            AddCategory(db, restaurantId, "Fehlt");
            var review = AddCategory(db, restaurantId, "Prüfung");
            var failed = AddCategory(db, restaurantId, "Fehler");
            var historical = AddCategory(db, restaurantId, "Veraltet");
            db.CategoryTranslations.AddRange(
                new CategoryTranslation
                {
                    CategoryId = review.Id, LocaleCode = "en", DraftStatus = TranslationStatus.NeedsReview,
                    DraftSourceVersion = 2, DraftName = "Review draft"
                },
                new CategoryTranslation { CategoryId = historical.Id, LocaleCode = "en", Name = "Historical", PublishedSourceVersion = 1 });
            var job = new TranslationJob
            {
                RestaurantId = restaurantId, EntityId = failed.Id, EntityType = TranslatableEntityType.Category,
                SourceLocaleCode = "de", TargetLocaleCode = "en", SourceVersion = 2, Status = TranslationJobStatus.Failed,
                IdempotencyKey = $"Category:{failed.Id:N}:en:2", LastError = "private provider detail", CompletedAt = DateTime.UtcNow
            };
            failedId = job.Id;
            db.TranslationJobs.Add(job);
            db.TranslationJobs.Add(new TranslationJob
            {
                RestaurantId = restaurantId, EntityId = published.Id, EntityType = TranslatableEntityType.Category,
                SourceLocaleCode = "de", TargetLocaleCode = "en", SourceVersion = 2, Status = TranslationJobStatus.Succeeded,
                IdempotencyKey = $"Category:{published.Id:N}:en:2", CompletedAt = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync();
        return new Tenant(restaurantId, email, marker, translation.Id, failedId);
    }

    private static Category AddCategory(ApplicationDbContext db, Guid tenant, string name)
    {
        var category = new Category { RestaurantId = tenant, NameAr = "اسم", ContentVersion = 2 };
        db.Categories.Add(category);
        db.CategoryTranslations.Add(new CategoryTranslation
        {
            CategoryId = category.Id, LocaleCode = "de", Name = name, Description = "Quellbeschreibung",
            PublishedSourceVersion = 2, PublishedSource = TranslationSource.Original
        });
        return category;
    }

    private sealed record Tenant(Guid Id, string Email, string Marker, Guid CategoryTranslation, Guid? FailedJob)
    {
        public string Root => $"/api/v1/admin/restaurants/{Id}/translations";
    }
}
