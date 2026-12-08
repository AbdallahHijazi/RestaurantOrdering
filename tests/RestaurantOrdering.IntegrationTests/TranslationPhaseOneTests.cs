using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Restaurants.DTOs;
using RestaurantOrdering.Application.Features.Categories.DTOs;
using RestaurantOrdering.Application.Features.PublicMenu.DTOs;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class TranslationPhaseOneTests
{
    private static string RestaurantUrl => $"/api/v1/admin/restaurants/{TestDataSeeder.RestaurantAId}";

    [Theory]
    [InlineData("ar", "مطعم حديث")]
    [InlineData("en", "Modern restaurant")]
    [InlineData("de", "Modernes Restaurant")]
    public async Task ProfileSavesCanonicalContentAndContactAtomically(string locale, string name)
    {
        using var factory = new TestWebApplicationFactory();
        await TestDataSeeder.SeedAsync(factory.Services);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var settings = await db.RestaurantSettings.SingleAsync(row => row.RestaurantId == TestDataSeeder.RestaurantAId);
        settings.DefaultLocale = locale;
        await db.SaveChangesAsync();

        using var client = await SignInAsync(factory);
        var request = new
        {
            Name = name, Description = "Description", Address = "Address",
            Profile = new { Slug = "restaurant-a", AccentColor = "#b46533", PhoneNumber = "+15550101010",
                CountryCode = "DE", PhoneCountryCode = "+49", Email = "phase1@example.test", City = "Berlin" }
        };
        var invalid = await client.PutAsJsonAsync(RestaurantUrl + "/catalog/profile-content",
            new { request.Name, Profile = new { request.Profile.Slug, request.Profile.AccentColor, request.Profile.PhoneNumber, Email = "invalid" } });
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        db.ChangeTracker.Clear();
        var initial = await db.Restaurants.SingleAsync(row => row.Id == TestDataSeeder.RestaurantAId);
        var initialVersion = initial.ContentVersion;
        (await db.RestaurantTranslations.AnyAsync(row => row.RestaurantId == initial.Id && row.Name == name)).Should().BeFalse();

        using var response = await client.PutAsJsonAsync(RestaurantUrl + "/catalog/profile-content", request);
        response.EnsureSuccessStatusCode();
        var saved = await response.Content.ReadFromJsonAsync<RestaurantDto>();
        saved!.PrimaryLocale.Should().Be(locale);
        saved.PrimaryName.Should().Be(name);
        saved.Email.Should().Be(request.Profile.Email);
        saved.City.Should().Be("Berlin");
        var reloaded = await client.GetFromJsonAsync<RestaurantDto>(RestaurantUrl);
        reloaded!.PrimaryName.Should().Be(name);

        db.ChangeTracker.Clear();
        var publication = await db.RestaurantTranslations.SingleAsync(row => row.RestaurantId == initial.Id && row.LocaleCode == locale);
        publication.PublishedSourceVersion.Should().Be(initialVersion + 1);
        publication.Name.Should().Be(name);
    }

    [Fact]
    public async Task LegacyEchoKeepsManualPublicationAndDisabledEnglishIsNotPublicFallback()
    {
        using var factory = new TestWebApplicationFactory();
        await TestDataSeeder.SeedAsync(factory.Services);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = await db.Categories.SingleAsync(row => row.Id == TestDataSeeder.CategoryAId);
        var legacyArabic = category.NameAr;
        category.DescriptionAr = null;
        db.CategoryTranslations.AddRange(
            new CategoryTranslation
            {
                CategoryId = category.Id, LocaleCode = "ar", Name = "اسم معتمد",
                PublishedSource = TranslationSource.Manual, PublishedSourceVersion = category.ContentVersion
            },
            new CategoryTranslation
            {
                CategoryId = category.Id, LocaleCode = "en", Name = "Approved English",
                Description = "Do not use disabled English", PublishedSourceVersion = category.ContentVersion
            });
        db.RestaurantSupportedLocales.AddRange(
            new RestaurantSupportedLocale { RestaurantId = category.RestaurantId, LocaleCode = "ar", IsEnabled = true },
            new RestaurantSupportedLocale { RestaurantId = category.RestaurantId, LocaleCode = "en", IsEnabled = false });
        await db.SaveChangesAsync();

        using var client = await SignInAsync(factory);
        using var response = await client.PutAsJsonAsync(RestaurantUrl + $"/categories/{category.Id}",
            new { NameAr = legacyArabic, category.NameEn, category.DescriptionAr, category.DescriptionEn,
                DisplayOrder = category.DisplayOrder + 1, category.IsActive });
        response.EnsureSuccessStatusCode();
        (await response.Content.ReadFromJsonAsync<CategoryDto>())!.NameAr.Should().Be("اسم معتمد");

        var menu = await client.GetFromJsonAsync<PublicMenuDto>("/api/v1/public/restaurants/restaurant-a/menu?lang=en");
        var displayed = menu!.Categories.Single(row => row.Id == category.Id);
        displayed.Name.Should().Be("اسم معتمد");
        displayed.Description.Should().BeNull();
        displayed.ResolvedLocale.Should().Be("ar");
        (await db.TranslationJobs.AsNoTracking().AnyAsync(job => job.EntityId == category.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task FirstFailureWithoutDraftIsVisibleAndRetryable()
    {
        using var factory = new TestWebApplicationFactory();
        await TestDataSeeder.SeedAsync(factory.Services);
        var jobId = await AddJobAsync(factory.Services, maxAttempts: 1);
        var fake = (FakeTranslationProvider)factory.Services.GetRequiredService<ITranslationProvider>();
        fake.ShouldFail = true;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var result = await scope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>()
                .ProcessJobAsync(jobId, CancellationToken.None);
            result.Outcome.Should().Be("Failed");
        }

        using var client = await SignInAsync(factory);
        var listing = await client.GetFromJsonAsync<PagedTranslationReviewResultDto>(RestaurantUrl + "/translations?status=Failed");
        var failed = listing!.Items.Single(item => item.TranslationId == jobId);
        failed.IsJobOnly.Should().BeTrue();
        failed.CanRetry.Should().BeTrue();
        failed.CanApprove.Should().BeFalse();
        (await client.GetFromJsonAsync<TranslationReviewDto>(RestaurantUrl + $"/translations/{jobId}"))!
            .DraftStatus.Should().Be("Failed");

        using var retry = await client.PostAsJsonAsync(RestaurantUrl + $"/translations/{jobId}/retry", new { });
        retry.EnsureSuccessStatusCode();
        (await retry.Content.ReadFromJsonAsync<TranslationReviewDto>())!.DraftStatus.Should().Be("Pending");
    }

    [Fact]
    public async Task OversizedOutputAndPermanentFailureDoNotLoop()
    {
        using var factory = new TestWebApplicationFactory();
        await TestDataSeeder.SeedAsync(factory.Services);
        var jobId = await AddJobAsync(factory.Services);
        var fake = (FakeTranslationProvider)factory.Services.GetRequiredService<ITranslationProvider>();
        fake.TranslateOverride = (_, _) => Task.FromResult(new TranslationProviderResult(
            true, new TranslationFields(new string('x', 151)), [], null, null));
        await using var scope = factory.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>();
        (await processor.ProcessJobAsync(jobId, CancellationToken.None)).Outcome.Should().Be("Failed");
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var job = await db.TranslationJobs.SingleAsync(row => row.Id == jobId);
        job.Status.Should().Be(TranslationJobStatus.Failed);
        job.AttemptCount.Should().Be(1);
        job.NextAttemptAt.Should().BeNull();
        fake.TranslateCallCount.Should().Be(1);
    }

    [Fact]
    public async Task LateWorkerPreservesManualDraftAndCannotWriteAfterReclaim()
    {
        using var factory = TestWebApplicationFactory.CreateTranslationVerification();
        var categoryId = Guid.NewGuid();
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var owner = new ApplicationUser { Id = Guid.NewGuid() };
            var restaurant = new Restaurant
            {
                Id = Guid.NewGuid(), OwnerId = owner.Id, Slug = $"lease-{categoryId:N}", NameAr = "مطعم الاختبار"
            };
            db.Users.Add(owner);
            db.Restaurants.Add(restaurant);
            db.Categories.Add(new Category { Id = categoryId, RestaurantId = restaurant.Id, NameAr = "فئة الاختبار" });
            await db.SaveChangesAsync();
        }

        var id = await AddJobAsync(factory.Services, lease: true, categoryId: categoryId);
        var fake = (FakeTranslationProvider)factory.Services.GetRequiredService<ITranslationProvider>();
        TranslationJobClaimResult? replacement = null;
        fake.TranslateOverride = async (_, _) =>
        {
            await using var competing = factory.Services.CreateAsyncScope();
            var db = competing.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.CategoryTranslations.Add(new CategoryTranslation
            {
                CategoryId = categoryId, LocaleCode = "fr",
                DraftName = "Manual work", DraftStatus = TranslationStatus.NeedsReview,
                DraftSource = TranslationSource.Manual, DraftSourceVersion = 1
            });
            var current = await db.TranslationJobs.SingleAsync(row => row.Id == id);
            current.LeaseExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();

            await using var reclaim = factory.Services.CreateAsyncScope();
            var claims = await reclaim.ServiceProvider.GetRequiredService<ITranslationJobClaimService>()
                .ClaimReadyJobsAsync(1, DateTime.UtcNow, CancellationToken.None);
            replacement = claims.Should().ContainSingle().Subject;
            replacement.JobId.Should().Be(id);
            replacement.WorkerId.Should().NotBe("original-worker");
            return new TranslationProviderResult(true, new TranslationFields("Machine output"), [], null, null);
        };

        await using (var stale = factory.Services.CreateAsyncScope())
        {
            var result = await stale.ServiceProvider.GetRequiredService<ITranslationJobProcessor>()
                .ProcessClaimedJobAsync(id, "original-worker", CancellationToken.None);
            result.Outcome.Should().Be("StaleClaim");
        }

        fake.TranslateOverride = (_, _) => Task.FromResult(new TranslationProviderResult(
            true, new TranslationFields("Machine output"), [], null, null));

        await using var active = factory.Services.CreateAsyncScope();
        var processor = active.ServiceProvider.GetRequiredService<ITranslationJobProcessor>();
        (await processor.ProcessClaimedJobAsync(id, replacement!.WorkerId, CancellationToken.None, replacement.ClaimedAt))
            .Outcome.Should().Be("Succeeded");
        var context = active.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var draft = await context.CategoryTranslations.SingleAsync(row =>
            row.CategoryId == categoryId && row.LocaleCode == "fr");
        draft.DraftName.Should().Be("Manual work");
        draft.DraftSource.Should().Be(TranslationSource.Manual);
    }

    private static async Task<Guid> AddJobAsync(
        IServiceProvider services, int maxAttempts = 3, bool lease = false, Guid? categoryId = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = await db.Categories.SingleAsync(item => item.Id == (categoryId ?? TestDataSeeder.CategoryAId));
        category.DescriptionAr = null;
        category.ContentVersion = lease ? 2 : 1;
        var job = new TranslationJob
        {
            RestaurantId = category.RestaurantId, EntityId = category.Id,
            EntityType = TranslatableEntityType.Category, SourceLocaleCode = "ar", TargetLocaleCode = "fr",
            SourceVersion = category.ContentVersion,
            IdempotencyKey = $"Category:{category.Id:N}:fr:{category.ContentVersion}",
            MaxAttempts = maxAttempts
        };
        if (lease) TranslationJobLease.ApplyClaim(job, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(3), "original-worker");
        db.TranslationJobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private static async Task<HttpClient> SignInAsync(TestWebApplicationFactory factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var auth = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            Email = TestDataSeeder.OwnerAEmail, Password = TestDataSeeder.CorrectPassword
        });
        auth.EnsureSuccessStatusCode();
        var body = await auth.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        return client;
    }
}
