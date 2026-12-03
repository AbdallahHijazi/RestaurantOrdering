using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Categories.DTOs;
using RestaurantOrdering.Application.Features.Locales.DTOs;
using RestaurantOrdering.Application.Features.MenuItems.DTOs;
using RestaurantOrdering.Application.Features.PublicMenu.DTOs;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class LanguagePreparationApiTests
{
    private const string SqlVariable = "RESTAURANT_PHASE3C_TEST_SQLSERVER";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task AuthoredCatalogRunsThroughPublicationReviewAndHistoricalLanguageActivation()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_FINAL_AUDIT_SQLSERVER");
        using var factory = Configure(host);
        var tenant = await SeedAsync(factory, "ar", seedCatalog: false);
        var provider = Fake(factory);
        provider.TranslateOverride = (request, _) => Task.FromResult(request.TargetLocale == "de"
            ? request.Fields.Name switch
            {
                "مطبخ البيت" => VerifiedFields("Hausküche", "Unser Restaurant", "Marktstraße"),
                "حساء موسمي" => VerifiedFields("Saisonale Linsensuppe", "Mit frischen Linsen"),
                "عادي" => VerifiedFields("Normal"),
                "كبير" => VerifiedFields("Groß"),
                "أطباق" => VerifiedFields("Hauptgerichte"),
                "حلويات" => VerifiedFields("Nachspeisen"),
                _ => VerifiedFields("Getränke")
            }
            : request.Fields.Name switch
            {
                "حلويات" => new(false, null, [], "PROVIDER_INPUT_LIMIT", "private", IsRetryable: false),
                "مشروبات" => VerifiedFields("Beverages") with { Assessment = new(TranslationAssessmentOutcome.NeedsReview) },
                "حساء العدس" or "حساء موسمي" => VerifiedFields("Lentil soup", "With fresh lentils"),
                "عادي" => VerifiedFields("Regular"),
                "كبير" => VerifiedFields("Large"),
                _ => Verified(request)
            });
        using var owner = await SignInAsync(factory, tenant.Email);
        using var guest = Client(factory);
        await ReadAsync<JsonElement>(await owner.PutAsJsonAsync(tenant.Catalog + "/profile-content", new
        {
            Name = "مطبخ البيت", Description = "مطعمنا", Address = "شارع السوق"
        }));
        var categories = tenant.Catalog + "/categories";
        var category = await ReadAsync<CategoryDto>(await owner.PostAsJsonAsync(categories, new { Name = "أطباق", IsActive = true }));
        var failed = await ReadAsync<CategoryDto>(await owner.PostAsJsonAsync(categories, new { Name = "حلويات", IsActive = true }));
        var ambiguous = await ReadAsync<CategoryDto>(await owner.PostAsJsonAsync(categories, new { Name = "مشروبات", IsActive = true }));
        var items = tenant.Catalog + "/menu-items";
        object Item(string name, IReadOnlyList<MenuItemSize> sizes) => new
        {
            CategoryId = category.Id, Name = name, Description = "مع عدس طازج", Price = 8m,
            IsActive = true, IsAvailable = true, UsesSizes = true, Sizes = sizes
        };
        var item = await ReadAsync<MenuItemDto>(await owner.PostAsJsonAsync(items, Item("حساء العدس",
            [new(null, "عادي", 8m, true, 1), new(null, "كبير", 12m, true, 2)])));
        var itemPath = items + "/" + item.Id;
        var originalSizes = item.Sizes!.ToArray();
        var initial = await JobsAsync(factory, tenant);
        Assert.Equal(7, initial.Count);
        Assert.All(initial, job => Assert.Equal(("ar", "en"), (job.SourceLocaleCode, job.TargetLocaleCode)));
        var outcomes = await ClaimAndProcessAsync(factory, initial);
        Assert.Equal(5, outcomes.Count(row => row.Outcome == "Published"));
        Assert.Equal("Failed", Assert.Single(outcomes, row => row.JobId == initial.Single(job => job.EntityId == failed.Id).Id).Outcome);
        var inbox = await ReadAsync<TranslationManagementResult>(await owner.GetAsync(tenant.Translations + "/management"));
        Assert.Equal(new TranslationManagementSummary(5, 1, 1, 0), inbox.Summary);
        Assert.Contains(inbox.Items, row => row.EntityId == failed.Id && row.Attention == "Failed");
        Assert.Contains(inbox.Items, row => row.EntityId == ambiguous.Id && row.Attention == "Review");
        Assert.DoesNotContain(inbox.Items, row => row.Attention == "Ready");
        var search = await ReadAsync<TranslationManagementResult>(await owner.GetAsync(tenant.Translations + "/management?search=Lentil%20soup"));
        var publication = Assert.Single(search.Items);
        Assert.Equal((item.Id, "Ready"), (publication.EntityId, publication.Attention));
        var editor = tenant.Translations + $"/{publication.TranslationId}";
        var current = await ReadAsync<TranslationReviewDto>(await owner.GetAsync(editor + "?includeSource=true"));
        var draft = await ReadAsync<TranslationReviewDto>(await owner.PutAsJsonAsync(editor, new
        {
            Name = "House lentil soup", Description = "Prepared with fresh lentils", StartFromPublication = true,
            ConfirmSourceVersion = current.CurrentContentVersion, ExpectedSourceLocale = "ar", ExpectedUpdatedAt = current.UpdatedAt
        }));
        async Task<PublicMenuItemDto> PublicItemAsync(string locale) =>
            (await LoadMenuAsync(guest, tenant, locale)).Categories.Single(row => row.Id == category.Id).Items.Single();
        Assert.Equal("Lentil soup", (await PublicItemAsync("en")).Name);
        var timestamp = Uri.EscapeDataString(draft.UpdatedAt!.Value.ToString("O"));
        var approved = await ReadAsync<TranslationReviewDto>(await owner.PostAsync(editor +
            $"/approve?expectedSourceVersion={draft.CurrentContentVersion}&expectedSourceLocale=ar&expectedUpdatedAt={timestamp}", null));
        Assert.True(approved.IsProtected);
        Assert.Equal("House lentil soup", (await PublicItemAsync("en")).Name);

        var previousJob = initial.Single(job => job.EntityType == TranslatableEntityType.MenuItem);
        await DbWriteAsync(factory, async db =>
        {
            var replay = await db.TranslationJobs.SingleAsync(job => job.Id == previousJob.Id);
            replay.Status = TranslationJobStatus.Queued;
            replay.CompletedAt = null;
        });
        Assert.Equal("Skipped", Assert.Single(await ClaimAndProcessAsync(factory, [previousJob])).Outcome);
        Assert.Equal("House lentil soup", (await PublicItemAsync("en")).Name);
        var repricedSizes = originalSizes.Select(size => size with { Price = size.Price + 1 }).ToArray();
        var repriced = await ReadAsync<MenuItemDto>(await owner.PutAsJsonAsync(itemPath, Item("حساء العدس", repricedSizes)));
        Assert.Equal(repricedSizes, repriced.Sizes!.ToArray());
        Assert.Equal(initial.Count, (await JobsAsync(factory, tenant)).Count);
        await ReadAsync<MenuItemDto>(await owner.PutAsJsonAsync(itemPath, Item("حساء موسمي", repricedSizes)));
        var fallback = await PublicItemAsync("en");
        Assert.Equal("حساء موسمي", fallback.Name);
        Assert.Null(fallback.NameEn);
        Assert.True(fallback.FallbackApplied);
        var changed = Assert.Single(await JobsAsync(factory, tenant), job => job.Status == TranslationJobStatus.Queued);
        Assert.Equal(previousJob.SourceVersion + 1, changed.SourceVersion);
        Assert.Equal("Succeeded", Assert.Single(await ClaimAndProcessAsync(factory, [changed])).Outcome);
        var protectedReview = await ReadAsync<TranslationReviewDto>(await owner.GetAsync(editor + "?includeSource=true"));
        Assert.Equal("House lentil soup", protectedReview.PublishedName);
        Assert.Equal("Lentil soup", protectedReview.DraftName);
        Assert.Equal("حساء موسمي", (await PublicItemAsync("en")).Name);

        var german = tenant.Locale + "/de";
        var started = await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(german + "/prepare", null));
        Assert.Equal("Preparing", started.State);
        using var premature = await owner.PostAsync(german + "/activate", null);
        Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);
        Assert.Equal("ar", (await LoadMenuAsync(guest, tenant, "de")).ResolvedLocale);
        await ScheduleAsync(factory, tenant, "de");
        await ScheduleAsync(factory, tenant, "de");
        var backfill = (await JobsAsync(factory, tenant)).Where(job => job.TargetLocaleCode == "de").ToArray();
        Assert.Equal(7, backfill.Length);
        Assert.Equal(4, backfill.Select(job => job.EntityType).Distinct().Count());
        Assert.Equal(new LanguagePreparationCounts(7, 0, 0, 7, 0, 0, 0, 0, 0, 7),
            Assert.Single(await PreparationsAsync(owner, tenant), row => row.Code == "de").Counts);
        Assert.All(await ClaimAndProcessAsync(factory, backfill), row => Assert.Equal("Published", row.Outcome));
        var ready = Assert.Single(await PreparationsAsync(owner, tenant), row => row.Code == "de");
        Assert.Equal("Ready", ready.State);
        Assert.True(ready.CanActivate);
        Assert.Equal(new LanguagePreparationCounts(7, 7, 0, 0, 0, 0, 0, 0, 0, 0), ready.Counts);
        Assert.DoesNotContain((await LoadMenuAsync(guest, tenant, "de")).SupportedLocales, row => row.Code == "de");
        Assert.True((await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(german + "/activate", null))).PubliclyActive);
        var germanMenu = await LoadMenuAsync(guest, tenant, "de");
        Assert.Equal(("de", "Hausküche", "Unser Restaurant", "Marktstraße"),
            (germanMenu.ResolvedLocale, germanMenu.Name, germanMenu.Description, germanMenu.Address));
        Assert.Equal("Hauptgerichte", germanMenu.Categories.Single(row => row.Id == category.Id).Name);
        var germanItem = await PublicItemAsync("de");
        Assert.Equal("Saisonale Linsensuppe", germanItem.Name);
        Assert.Equal(new[] { "Normal", "Groß" }, germanItem.Sizes!.Select(size => size.Name));
        Assert.Equal(repricedSizes.Select(size => (size.Id, size.Price)), germanItem.Sizes!.Select(size => (size.Id, size.Price)));

        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(german + "/deactivate", null));
        Assert.Equal("ar", (await LoadMenuAsync(guest, tenant, "de")).ResolvedLocale);
        var calls = provider.TranslateCallCount;
        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(german + "/prepare", null));
        await ScheduleAsync(factory, tenant, "de");
        await ScheduleAsync(factory, tenant, "de");
        Assert.Equal(backfill.Length, (await JobsAsync(factory, tenant)).Count(job => job.TargetLocaleCode == "de"));
        Assert.True((await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(german + "/activate", null))).PubliclyActive);
        Assert.Equal("Saisonale Linsensuppe", (await PublicItemAsync("de")).Name);
        Assert.Equal(calls, provider.TranslateCallCount);
    }

    private static TranslationProviderResult VerifiedFields(string name, string? description = null, string? address = null) =>
        new(true, new TranslationFields(name, description, address), [], null, null,
            Assessment: new(TranslationAssessmentOutcome.Verified));

    private static async Task<IReadOnlyList<TranslationJobProcessResult>> ClaimAndProcessAsync(
        WebApplicationFactory<Program> factory, IEnumerable<TranslationJob> expected)
    {
        using var claimScope = factory.Services.CreateScope();
        var claims = await claimScope.ServiceProvider.GetRequiredService<ITranslationJobClaimService>()
            .ClaimReadyJobsAsync(12, DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(expected.Select(job => job.Id).Order(), claims.Select(claim => claim.JobId).Order());
        var results = new List<TranslationJobProcessResult>();
        foreach (var claim in claims)
        {
            using var processScope = factory.Services.CreateScope();
            results.Add(await processScope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>()
                .ProcessClaimedJobAsync(claim.JobId, claim.WorkerId, CancellationToken.None, claim.ClaimedAt));
        }
        return results;
    }

    [Fact]
    public async Task HistoricalContentIsPreparedBeforeActivationAndReusedAfterDeactivation()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var factory = Configure(host);
        var tenant = await SeedAsync(factory, "de", reuseCategory: true);
        var provider = Fake(factory);
        var requests = new List<TranslationProviderRequest>();
        provider.TranslateOverride = (request, _) =>
        {
            requests.Add(request);
            return Task.FromResult(Verified(request));
        };
        using var owner = await SignInAsync(factory, tenant.Email);
        using var guest = Client(factory);
        var started = await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/prepare", null));
        Assert.Equal("Preparing", started.State);
        Assert.False(started.PubliclyActive);
        Assert.Equal(0, await DbReadAsync(factory, db => db.TranslationJobs.CountAsync(row => row.RestaurantId == tenant.Id)));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(tenant.Locale + "/en/activate", null)).StatusCode);
        var hidden = await LoadMenuAsync(guest, tenant, "en");
        Assert.Equal("de", hidden.ResolvedLocale);
        Assert.DoesNotContain(hidden.SupportedLocales, locale => locale.Code == "en");
        Assert.Contains(hidden.SupportedLocales, locale => locale.Code == "ar");
        Assert.Equal(0, provider.TranslateCallCount);

        await ScheduleAsync(factory, tenant);
        await ScheduleAsync(factory, tenant);
        var jobs = await JobsAsync(factory, tenant);
        Assert.Equal(4, jobs.Count);
        Assert.DoesNotContain(jobs, row => row.EntityType == TranslatableEntityType.Category);
        Assert.Contains(jobs, row => row.EntityType == TranslatableEntityType.MenuItemSize && row.SourceLocaleCode == "ar");
        Assert.Contains(jobs, row => row.EntityType == TranslatableEntityType.MenuItemSize && row.SourceLocaleCode == "de");
        var before = (await PreparationsAsync(owner, tenant)).Single(row => row.Code == "en");
        Assert.Equal(new LanguagePreparationCounts(5, 1, 0, 4, 0, 0, 0, 0, 0, 4), before.Counts);
        foreach (var job in jobs)
        {
            Assert.Equal("Published", (await ProcessAsync(factory, job.Id)).Outcome);
        }
        Assert.Contains(requests, row => row.Context?.EntityType == TranslatableEntityType.Restaurant &&
            row.Fields.Description == "Unser Restaurant" && row.Fields.Address == "Hauptstraße");
        Assert.Contains(requests, row => row.Context?.EntityType == TranslatableEntityType.MenuItem &&
            row.Fields.Description == "Frische Suppe");
        var ready = Assert.Single(await PreparationsAsync(owner, tenant), row => row.Code == "en");
        Assert.Equal("Ready", ready.State);
        Assert.True(ready.CanActivate);
        var stillHidden = await LoadMenuAsync(guest, tenant, "en");
        Assert.Null(stillHidden.NameEn);
        Assert.Null(Assert.Single(Assert.Single(stillHidden.Categories).Items).NameEn);

        var active = await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/activate", null));
        Assert.True(active.PubliclyActive);
        var menu = await LoadMenuAsync(guest, tenant, "en");
        Assert.Equal("en", menu.ResolvedLocale);
        Assert.Equal("English profile description", menu.Description);
        Assert.Equal("English address", menu.Address);
        var category = Assert.Single(menu.Categories);
        Assert.Equal("Protected category", category.Name);
        var item = Assert.Single(category.Items);
        Assert.Equal("English menu description", item.Description);
        Assert.Equal("English double", item.Sizes!.Single(row => row.Id == tenant.RecordedSizeId).Name);
        Assert.Equal(new[] { 10m, 15m }, item.Sizes!.Select(row => row.Price));
        Assert.Equal(4, provider.TranslateCallCount);

        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/deactivate", null));
        Assert.DoesNotContain((await LoadMenuAsync(guest, tenant, "en")).SupportedLocales, row => row.Code == "en");
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(tenant.Locale + "/de/deactivate", null)).StatusCode);
        await owner.PostAsync(tenant.Locale + "/en/prepare", null);
        await ScheduleAsync(factory, tenant);
        await ScheduleAsync(factory, tenant);
        Assert.Equal(4, (await JobsAsync(factory, tenant)).Count);
        Assert.True((await PreparationsAsync(owner, tenant)).Single(row => row.Code == "en").CanActivate);
        Assert.True((await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/activate", null))).PubliclyActive);
        Assert.Equal(4, provider.TranslateCallCount);
    }

    [Fact]
    public async Task FailedTranslationsCanBeResumedOrExplicitlyActivatedWithSafeFallback()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var factory = Configure(host);
        var tenant = await SeedAsync(factory, "ar", reuseCategory: true);
        var fake = Fake(factory);
        fake.TranslateOverride = (request, _) => Task.FromResult(request.Context?.EntityType == TranslatableEntityType.MenuItem
            ? new TranslationProviderResult(false, null, [], "PROVIDER_INPUT_LIMIT", "private", IsRetryable: false)
            : Verified(request));
        using var owner = await SignInAsync(factory, tenant.Email);
        using var guest = Client(factory);

        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/prepare", null));
        await ScheduleAsync(factory, tenant);
        await ScheduleAsync(factory, tenant);
        foreach (var job in await JobsAsync(factory, tenant))
        {
            await ProcessAsync(factory, job.Id);
        }
        var options = (await PreparationsAsync(owner, tenant)).Single(row => row.Code == "en");
        Assert.Equal("Exceptions", options.State);
        Assert.Equal(1, options.Counts!.Failed);
        Assert.Equal(1, options.Counts.SafeFallback);
        Assert.True(options.CanActivateWithFallback);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(tenant.Locale + "/en/activate", null)).StatusCode);
        var exceptions = await owner.GetFromJsonAsync<TranslationManagementResult>(tenant.Translations + "/management?locale=en&attention=Failed");
        var failed = Assert.Single(exceptions!.Items);
        Assert.Equal("PROVIDER_INPUT_LIMIT", failed.ReasonCode);
        Assert.Equal("PreparingLanguage", failed.PublicationStatus);

        var oldJob = (await JobsAsync(factory, tenant)).Single(row => row.EntityType == TranslatableEntityType.MenuItem);
        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/resume", null));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(tenant.Locale + "/en/activate?allowFallback=true", null)).StatusCode);
        await ScheduleAsync(factory, tenant);
        Assert.Equal(TranslationJobStatus.Queued, (await JobsAsync(factory, tenant)).Single(row => row.Id == oldJob.Id).Status);
        await ProcessAsync(factory, oldJob.Id);

        var activated = await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/activate?allowFallback=true", null));
        Assert.True(activated.PubliclyActive);
        var item = Assert.Single(Assert.Single((await LoadMenuAsync(guest, tenant, "en")).Categories).Items);
        Assert.Equal("حساء", item.Name);
        Assert.Equal("وصف الحساء", item.Description);
    }

    [Fact]
    public async Task PreparationIsBoundedRestartableTenantScopedAndDoesNotRunWithoutValidatedProvider()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var factory = Configure(host);
        var tenant = await SeedAsync(factory, "de");
        var outsider = await SeedAsync(factory, "ar");
        using var owner = await SignInAsync(factory, tenant.Email);
        using var other = await SignInAsync(factory, outsider.Email);
        using var guest = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(tenant.Locale + "/preparations")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(tenant.Locale + "/en/prepare", null)).StatusCode);
        var fake = Fake(factory);
        fake.UsesGenerativeValidation = false;
        var preparePath = tenant.Locale + "/en/prepare";
        if (Environment.GetEnvironmentVariable(SqlVariable) is not null)
        {
            var started = await Task.WhenAll(owner.PostAsync(preparePath, null), owner.PostAsync(preparePath, null));
            Assert.Contains(started, result => result.IsSuccessStatusCode);
            Assert.All(started, result => Assert.True(result.IsSuccessStatusCode || result.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal(1, await DbReadAsync(factory, db => db.RestaurantSupportedLocales.CountAsync(row =>
                row.RestaurantId == tenant.Id && row.LocaleCode == "en")));
        }
        var first = await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(preparePath, null));
        Assert.Equal("Unavailable", first.State);
        await ScheduleAsync(factory, tenant);
        Assert.Empty(await JobsAsync(factory, tenant));
        Assert.Equal(0, fake.TranslateCallCount);

        fake.UsesGenerativeValidation = true;
        await DbWriteAsync(factory, db =>
        {
            for (var index = 0; index < 69; index++)
            {
                var item = new MenuItem { RestaurantId = tenant.Id, CategoryId = tenant.CategoryId, NameAr = "Legacy", Price = 2 };
                db.MenuItems.Add(item);
                db.MenuItemTranslations.Add(new MenuItemTranslation
                {
                    MenuItemId = item.Id, LocaleCode = "de", Name = "Gericht", PublishedSourceVersion = 1
                });
            }
            return Task.CompletedTask;
        });
        await MarkDueAsync(factory, tenant, DateTime.UtcNow.AddMinutes(-7));
        Assert.Equal("Interrupted", Assert.Single(await PreparationsAsync(owner, tenant), row => row.Code == "en").State);
        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/resume", null));
        var repeated = await Task.WhenAll(owner.PostAsync(tenant.Locale + "/en/prepare", null),
            owner.PostAsync(tenant.Locale + "/en/prepare", null));
        Assert.All(repeated, result => Assert.True(result.IsSuccessStatusCode || result.StatusCode == HttpStatusCode.Conflict));
        await ScheduleAsync(factory, tenant);
        Assert.Equal(24, (await JobsAsync(factory, tenant)).Count);
        await ScheduleAsync(factory, tenant);
        Assert.Equal(48, (await JobsAsync(factory, tenant)).Count);
        await ScheduleAsync(factory, tenant);
        Assert.Equal(48, (await JobsAsync(factory, tenant)).Count);
        Assert.Equal(48, (await JobsAsync(factory, tenant)).Select(row => row.IdempotencyKey).Distinct().Count());
        Assert.Equal(0, fake.TranslateCallCount);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(tenant.Locale + "/en/activate?allowFallback=true", null)).StatusCode);
    }

    [Theory]
    [InlineData("source", "Skipped")]
    [InlineData("disable", "Skipped")]
    [InlineData("lease", "StaleClaim")]
    public async Task InFlightWorkRechecksSourceLocaleStateAndLease(string change, string outcome)
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var factory = Configure(host);
        var tenant = await SeedAsync(factory, "ar", reuseCategory: true);
        using var owner = await SignInAsync(factory, tenant.Email);
        var fake = Fake(factory);
        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/prepare", null));
        await ScheduleAsync(factory, tenant);
        var job = Assert.Single(await JobsAsync(factory, tenant), row => row.EntityType == TranslatableEntityType.MenuItem);
        fake.TranslateOverride = async (request, _) =>
        {
            if (change == "disable")
            {
                await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/deactivate", null));
            }
            else if (change == "source")
            {
                var update = new { Name = "قائمة جديدة", Description = "وصف جديد", Price = 4,
                    IsAvailable = true, IsActive = true, CategoryId = tenant.CategoryId };
                await ReadAsync<MenuItemDto>(await owner.PutAsJsonAsync(tenant.Catalog + "/menu-items/" + tenant.ItemId, update));
            }
            else
            {
                await DbWriteAsync(factory, async db =>
                {
                    var running = await db.TranslationJobs.SingleAsync(row => row.Id == job.Id);
                    running.WorkerId = "a-different-worker";
                });
            }
            return Verified(request);
        };
        Assert.Equal(outcome, (await ProcessAsync(factory, job.Id)).Outcome);
        Assert.False(await DbReadAsync(factory, db => db.MenuItemTranslations.AnyAsync(row =>
            row.MenuItemId == tenant.ItemId && row.LocaleCode == "en")));

        if (change == "source")
        {
            await ScheduleAsync(factory, tenant);
            Assert.Contains(await JobsAsync(factory, tenant), row => row.EntityId == tenant.ItemId && row.SourceVersion == 2);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(tenant.Locale + "/en/activate", null)).StatusCode);
        }
    }

    [Fact]
    public async Task ManualReviewRemainsProtectedAndContributesToReadinessOnlyAfterApproval()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var factory = Configure(host);
        var tenant = await SeedAsync(factory, "ar");
        var fake = Fake(factory);
        fake.TranslateOverride = (request, _) => Task.FromResult(Verified(request));
        using var owner = await SignInAsync(factory, tenant.Email);
        await ReadAsync<LanguagePreparationDto>(await owner.PostAsync(tenant.Locale + "/en/prepare", null));
        var draft = await ReadAsync<TranslationReviewDto>(await owner.PutAsJsonAsync(tenant.Translations +
            $"/draft?entityType=Category&entityId={tenant.CategoryId}&locale=en",
            new { Name = "Manual course", ConfirmSourceVersion = 1, ExpectedSourceLocale = "ar" }));
        await ScheduleAsync(factory, tenant);
        await ScheduleAsync(factory, tenant);
        Assert.DoesNotContain(await JobsAsync(factory, tenant), row => row.EntityType == TranslatableEntityType.Category);
        foreach (var job in await JobsAsync(factory, tenant))
        {
            await ProcessAsync(factory, job.Id);
        }
        var options = Assert.Single(await PreparationsAsync(owner, tenant), row => row.Code == "en");
        Assert.Equal(1, options.Counts!.Review);
        Assert.False(options.CanActivate);
        Assert.True(options.CanActivateWithFallback);
        var timestamp = Uri.EscapeDataString(draft.UpdatedAt!.Value.ToString("O"));
        var approval = await ReadAsync<TranslationReviewDto>(await owner.PostAsync(
            tenant.Translations + $"/{draft.TranslationId}/approve?expectedSourceVersion=1&expectedSourceLocale=ar&expectedUpdatedAt={timestamp}", null));
        Assert.True(approval.IsProtected);
        Assert.True(Assert.Single(await PreparationsAsync(owner, tenant), row => row.Code == "en").CanActivate);
    }

    private static TranslationProviderResult Verified(TranslationProviderRequest request)
    {
        var fields = request.Context?.EntityType switch
        {
            TranslatableEntityType.Restaurant => new TranslationFields("English profile", "English profile description", "English address"),
            TranslatableEntityType.MenuItem => new TranslationFields("English soup", "English menu description"),
            TranslatableEntityType.MenuItemSize => new TranslationFields(request.SourceLocale == "ar" ? "English double" : "English large"),
            _ => new TranslationFields("English course")
        };
        return new(true, fields, [], null, null, Assessment: new(TranslationAssessmentOutcome.Verified));
    }

    private static WebApplicationFactory<Program> Configure(TestWebApplicationFactory host) =>
        host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TranslationPublicationPolicy>();
            services.AddSingleton(new TranslationPublicationPolicy(true));
            services.RemoveAll<LanguagePreparationWorkerAvailability>();
            services.AddSingleton(new LanguagePreparationWorkerAvailability(true));
        }));

    private static FakeTranslationProvider Fake(WebApplicationFactory<Program> factory)
    {
        var fake = (FakeTranslationProvider)factory.Services.GetRequiredService<ITranslationProvider>();
        fake.UsesGenerativeValidation = true;
        return fake;
    }

    private static async Task ScheduleAsync(WebApplicationFactory<Program> factory, Tenant tenant, string code = "en")
    {
        await MarkDueAsync(factory, tenant, DateTime.UtcNow.AddYears(-10), code);
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ILanguagePreparationScheduler>().ScheduleNextAsync(CancellationToken.None);
    }

    private static Task MarkDueAsync(WebApplicationFactory<Program> factory, Tenant tenant, DateTime due, string code = "en") =>
        DbWriteAsync(factory, async db =>
        {
            var locale = await db.RestaurantSupportedLocales.SingleAsync(row => row.RestaurantId == tenant.Id && row.LocaleCode == code);
            locale.PreparationNextAt = due;
        });

    private static async Task<TranslationJobProcessResult> ProcessAsync(WebApplicationFactory<Program> factory, Guid jobId)
    {
        var claimedAt = DateTime.UtcNow;
        const string worker = "preparation-test-worker";
        await DbWriteAsync(factory, async db =>
        {
            var job = await db.TranslationJobs.SingleAsync(row => row.Id == jobId);
            job.Status = TranslationJobStatus.Running;
            job.WorkerId = worker;
            job.ClaimedAt = claimedAt;
            job.LeaseExpiresAt = claimedAt.AddMinutes(2);
        });
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>()
            .ProcessClaimedJobAsync(jobId, worker, CancellationToken.None, claimedAt);
    }

    private static Task<List<TranslationJob>> JobsAsync(WebApplicationFactory<Program> factory, Tenant tenant) =>
        DbReadAsync(factory, db => db.TranslationJobs.Where(row => row.RestaurantId == tenant.Id).ToListAsync());

    private static async Task<LanguagePreparationDto[]> PreparationsAsync(HttpClient client, Tenant tenant) =>
        await client.GetFromJsonAsync<LanguagePreparationDto[]>(tenant.Locale + "/preparations") ?? [];

    private static async Task<PublicMenuDto> LoadMenuAsync(HttpClient client, Tenant tenant, string locale) =>
        (await client.GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/restaurants/{tenant.Slug}/menu?lang={locale}"))!;

    private static HttpClient Client(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        var client = Client(factory);
        var response = await ReadAsync<JsonElement>(await client.PostAsJsonAsync("/api/v1/auth/login",
            new { Email = email, Password = TestDataSeeder.CorrectPassword }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            var content = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {content}");
            return JsonSerializer.Deserialize<T>(content, Json)!;
        }
    }

    private static async Task<T> DbReadAsync<T>(WebApplicationFactory<Program> factory, Func<ApplicationDbContext, Task<T>> read)
    {
        using var scope = factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private static async Task DbWriteAsync(WebApplicationFactory<Program> factory, Func<ApplicationDbContext, Task> write)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await write(db);
        await db.SaveChangesAsync();
    }

    private static async Task<Tenant> SeedAsync(
        WebApplicationFactory<Program> factory, string primary, bool reuseCategory = false, bool seedCatalog = true)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var id = Guid.NewGuid();
        var owner = new ApplicationUser { Id = Guid.NewGuid(), EmailConfirmed = true };
        var email = $"preparation-{owner.Id:N}@test.local";
        owner.Email = owner.UserName = email;
        Assert.True((await users.CreateAsync(owner, TestDataSeeder.CorrectPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(owner, ApplicationRoles.RestaurantOwner)).Succeeded);
        foreach (var code in new[] { "ar", "de", "en" })
        {
            if (!await db.LocaleDefinitions.AnyAsync(row => row.Code == code))
            {
                db.LocaleDefinitions.Add(new LocaleDefinition { Code = code, DisplayName = code, NativeName = code });
            }
            if (code != (seedCatalog ? "en" : "de"))
            {
                db.RestaurantSupportedLocales.Add(new RestaurantSupportedLocale { RestaurantId = id, LocaleCode = code });
            }
        }
        var slug = "preparation-" + id.ToString("N");
        db.Restaurants.Add(new Restaurant { Id = id, OwnerId = owner.Id, NameAr = "مطعم", Slug = slug });
        db.RestaurantSettings.Add(new RestaurantSettings { RestaurantId = id, DefaultLocale = primary,
            TranslationMode = TranslationMode.ValidatedAutoPublish, IsPickupEnabled = true });
        owner.RestaurantId = id;
        if (!seedCatalog)
        {
            await db.SaveChangesAsync();
            return new(id, Guid.Empty, Guid.Empty, Guid.Empty, email, slug);
        }
        db.RestaurantTranslations.Add(new RestaurantTranslation
        {
            RestaurantId = id, LocaleCode = primary, Name = primary == "de" ? "Küche" : "مطعم",
            Description = primary == "de" ? "Unser Restaurant" : "وصف المطعم",
            Address = primary == "de" ? "Hauptstraße" : "عنوان المطعم", PublishedSourceVersion = 1
        });
        var category = new Category { RestaurantId = id, NameAr = "أطباق" };
        db.Categories.Add(category);
        db.CategoryTranslations.Add(new CategoryTranslation
        {
            CategoryId = category.Id, LocaleCode = primary, Name = primary == "de" ? "Suppen" : "أطباق", PublishedSourceVersion = 1
        });
        if (reuseCategory)
        {
            db.CategoryTranslations.Add(new CategoryTranslation { CategoryId = category.Id, LocaleCode = "en", Name = "Protected category",
                PublishedSourceVersion = 1, PublishedSource = TranslationSource.Manual, ApprovedByUserId = owner.Id });
        }
        var sizeId = Guid.NewGuid();
        var item = new MenuItem { RestaurantId = id, CategoryId = category.Id, NameAr = "حساء", UsesSizes = true, Price = 5,
            Sizes = [new(sizeId, "دبل", 10, true, 1), new(Guid.NewGuid(), primary == "de" ? "Groß" : "كبير", 15, true, 2)] };
        db.MenuItems.Add(item);
        db.MenuItemTranslations.Add(new MenuItemTranslation
        {
            MenuItemId = item.Id, LocaleCode = primary, Name = primary == "de" ? "Linsensuppe" : "حساء",
            Description = primary == "de" ? "Frische Suppe" : "وصف الحساء", PublishedSourceVersion = 1
        });
        db.MenuItemSizeLabels.Add(new MenuItemSizeLabel
        {
            MenuItemId = item.Id, SizeId = sizeId, SourceLocaleCode = "ar", Name = "دبل", IsAvailable = true
        });
        await db.SaveChangesAsync();
        return new(id, category.Id, item.Id, sizeId, email, slug);
    }

    private sealed record Tenant(Guid Id, Guid CategoryId, Guid ItemId, Guid RecordedSizeId, string Email, string Slug)
    {
        private string Root => $"/api/v1/admin/restaurants/{Id}";
        public string Locale => Root + "/locales";
        public string Catalog => Root + "/catalog";
        public string Translations => Root + "/translations";
    }
}
