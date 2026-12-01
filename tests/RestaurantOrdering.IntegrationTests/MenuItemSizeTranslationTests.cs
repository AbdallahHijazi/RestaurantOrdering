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
using RestaurantOrdering.Application.Features.MenuItems.DTOs;
using RestaurantOrdering.Application.Features.Orders.DTOs;
using RestaurantOrdering.Application.Features.PublicMenu.DTOs;
using RestaurantOrdering.Application.Features.Translations.Commands.InitializeMenuItemSizes;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class MenuItemSizeTranslationTests
{
    [Theory]
    [InlineData("ar", "دبل", "شاورما")]
    [InlineData("de", "Doppelt", "Linsensuppe")]
    public async Task AuthoringPublishesLocalizedLabelsWithoutChangingPricingOrHistoricalOrders(
        string source, string label, string parent)
    {
        using var primaryFactory = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_PHASE3B_TEST_SQLSERVER");
        using var factory = WithValidatedProvider(primaryFactory);
        var tenant = await SeedAsync(factory, source);
        using var admin = await SignInAsync(factory, tenant.Email);
        using var guest = CreateClient(factory);
        var item = await CreateItemAsync(admin, tenant, parent, label);
        var siblingItem = await CreateItemAsync(admin, tenant, "Another dish", label);
        var selected = Assert.Single(item.Sizes!, size => size.Name == label);
        var siblingSize = Assert.Single(siblingItem.Sizes!, size => size.Name == label);
        Assert.NotEqual(selected.Id, siblingSize.Id);
        var rows = await ReadAsync(factory, db => db.MenuItemSizeLabels.Where(row => row.MenuItemId == item.Id).ToListAsync());
        Assert.Equal(2, rows.Count);
        var labelRow = Assert.Single(rows, row => row.SizeId == selected.Id);
        Assert.Equal(source, labelRow.SourceLocaleCode);
        var job = await FindJobAsync(factory, labelRow.Id, "en");
        var locales = await ReadAsync(factory, db => db.TranslationJobs.Where(row => row.EntityId == labelRow.Id)
            .OrderBy(row => row.TargetLocaleCode).Select(row => row.TargetLocaleCode).ToListAsync());
        Assert.Equal(source == "ar" ? new[] { "de", "en" } : new[] { "ar", "en" }, locales);
        var provider = Fake(factory);
        provider.TranslateOverride = (request, _) =>
        {
            Assert.Equal(source, request.SourceLocale);
            Assert.Equal("en", request.TargetLocale);
            Assert.Equal(label, request.Fields.Name);
            Assert.Null(request.Fields.Description);
            Assert.Equal(TranslatableEntityType.MenuItemSize, request.Context?.EntityType);
            Assert.Equal(parent, request.Context?.ParentMenuItemName);
            Assert.Equal(tenant.CategoryName, request.Context?.ParentCategoryName);
            return Task.FromResult(Verified("Double"));
        };

        Assert.Equal("Published", (await ProcessAsync(factory, job.Id)).Outcome);
        var translated = await PublicItemAsync(guest, tenant, item.Id, "en");
        var mapped = Assert.Single(translated.Sizes!, size => size.Id == selected.Id);
        Assert.Equal(selected with { Name = "Double" }, mapped);
        Assert.Equal(8m, translated.SizePrices![selected.Id!.Value].FinalPrice);
        Assert.Equal(label, Assert.Single((await PublicItemAsync(guest, tenant, item.Id, source)).Sizes!, size => size.Id == selected.Id).Name);
        Assert.Equal(label, Assert.Single((await PublicItemAsync(guest, tenant, siblingItem.Id, "en")).Sizes!, size => size.Id == siblingSize.Id).Name);
        Assert.Equal(1, provider.TranslateCallCount);
        if (source == "ar")
        {
            var germanJob = await FindJobAsync(factory, labelRow.Id, "de");
            provider.TranslateOverride = (request, _) =>
            {
                Assert.Equal("de", request.TargetLocale);
                return Task.FromResult(Verified("Doppelt"));
            };
            Assert.Equal("Published", (await ProcessAsync(factory, germanJob.Id)).Outcome);
            Assert.Equal("Doppelt",
                Assert.Single((await PublicItemAsync(guest, tenant, item.Id, "de")).Sizes!, size => size.Id == selected.Id).Name);
        }

        var order = await JsonAsync<PublicOrderConfirmationDto>(await guest.PostAsJsonAsync(tenant.Public + "/orders", new
        {
            GuestName = "Size Guest", GuestPhone = "+15550101010", OrderType = OrderType.Pickup,
            Items = new[] { new { MenuItemId = item.Id, MenuItemSizeId = selected.Id, Quantity = 2, ExpectedUnitPrice = 8m } }
        }));
        Assert.Equal(16m, order.Subtotal);
        Assert.Equal(selected.Id, Assert.Single(order.Items).MenuItemSizeId);
        Assert.Equal(label, Assert.Single(order.Items).SizeName);

        var editedSizes = item.Sizes!.Select(size => size.Id == selected.Id ? size with { Name = "Revised label" } : size).ToArray();
        await UpdateItemAsync(admin, tenant, item.Id, parent, editedSizes);
        var after = await PublicItemAsync(guest, tenant, item.Id, "en");
        Assert.Equal("Revised label", Assert.Single(after.Sizes!, size => size.Id == selected.Id).Name);
        Assert.Equal(8m, after.SizePrices![selected.Id!.Value].FinalPrice);
        var history = await admin.GetFromJsonAsync<OrderDetailsDto>(tenant.Admin + "/orders/" + order.OrderId);
        Assert.Equal(label, Assert.Single(history!.Items).SizeName);
        Assert.Equal(16m, history.Subtotal);
        Assert.Equal(2, (await FindSourceAsync(factory, item.Id, selected.Id.Value)).ContentVersion);
    }

    [Fact]
    public async Task NonTextEditsDoNotGenerateWorkAndRemovedSizesAreNotPublished()
    {
        using var primaryFactory = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_PHASE3B_TEST_SQLSERVER");
        using var factory = WithValidatedProvider(primaryFactory);
        var tenant = await SeedAsync(factory, "ar");
        using var admin = await SignInAsync(factory, tenant.Email);
        using var guest = CreateClient(factory);
        var item = await CreateItemAsync(admin, tenant, "Parent", "دبل");
        var sizes = item.Sizes!.ToArray();
        var id = sizes[0].Id!.Value;
        var source = await FindSourceAsync(factory, item.Id, id);
        var queued = await FindJobAsync(factory, source.Id, "de");
        Fake(factory).TranslateOverride = (_, _) => Task.FromResult(Verified("Generated label"));
        Assert.Equal("Published", (await ProcessAsync(factory, (await FindJobAsync(factory, source.Id, "en")).Id)).Outcome);
        var changes = new Func<MenuItemSize, MenuItemSize>[]
        {
            size => size with { Price = 12m },
            size => size with { Discount = new MenuDiscount(MenuDiscountType.FixedAmount, 1m) },
            size => size with { IsAvailable = false },
            size => size with { DisplayOrder = 3 }
        };
        foreach (var change in changes)
        {
            sizes = sizes.Select(size => size.Id == id ? change(size) : size).ToArray();
            await UpdateItemAsync(admin, tenant, item.Id, "Parent", sizes);
            Assert.Equal(1, (await FindSourceAsync(factory, item.Id, id)).ContentVersion);
            Assert.Equal(2, await ReadAsync(factory, db => db.TranslationJobs.CountAsync(row => row.EntityId == source.Id)));
            Assert.Equal("Generated label",
                Assert.Single((await PublicItemAsync(guest, tenant, item.Id, "en")).Sizes!, size => size.Id == id).Name);
        }

        var replacement = sizes.Where(size => size.Id != id).Append(new MenuItemSize(null, "كبير", 15m, true, 4)).ToArray();
        await UpdateItemAsync(admin, tenant, item.Id, "Parent", replacement);
        Assert.True((await FindSourceAsync(factory, item.Id, id)).IsRetired);
        Assert.Equal("Skipped", (await ProcessAsync(factory, queued.Id)).Outcome);
        Assert.Equal(1, Fake(factory).TranslateCallCount);
        Assert.DoesNotContain((await PublicItemAsync(guest, tenant, item.Id, "en")).Sizes!, size => size.Id == id);
    }

    [Theory]
    [InlineData("provider", TranslationReason.ProviderFailure)]
    [InlineData("numeric", TranslationReason.NumericMismatch)]
    [InlineData("unit", TranslationReason.MeasurementMismatch)]
    [InlineData("ambiguous", TranslationReason.Uncertain)]
    public async Task FailedAndAmbiguousLabelsAreSearchableInTheExistingWorkspace(string scenario, string reason)
    {
        using var primaryFactory = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_PHASE3B_TEST_SQLSERVER");
        using var factory = WithValidatedProvider(primaryFactory);
        var tenant = await SeedAsync(factory, "ar");
        using var admin = await SignInAsync(factory, tenant.Email);
        using var guest = CreateClient(factory);
        var item = await CreateItemAsync(admin, tenant, "Parent searchable", "100 غ");
        var id = Assert.Single(item.Sizes!, size => size.Name == "100 غ").Id!.Value;
        var source = await FindSourceAsync(factory, item.Id, id);
        var job = await FindJobAsync(factory, source.Id, "en");
        Fake(factory).TranslateOverride = (_, _) => Task.FromResult(scenario switch
        {
            "provider" => new TranslationProviderResult(false, null, [], "private", "sensitive", IsRetryable: false),
            "numeric" => Verified("200 g"),
            "unit" => Verified("100 ml"),
            _ => Verified("100 g") with { Assessment = new(TranslationAssessmentOutcome.NeedsReview) }
        });

        var processed = await ProcessAsync(factory, job.Id);
        Assert.Equal(scenario == "ambiguous" ? "Succeeded" : "Failed", processed.Outcome);
        var query = tenant.Translations + "/management?entityType=MenuItemSize&locale=en&search=Parent%20searchable";
        var inbox = (await admin.GetFromJsonAsync<TranslationManagementResult>(query))!;
        var result = Assert.Single(inbox.Items, row => row.EntityId == source.Id);
        Assert.Equal(reason, result.ReasonCode);
        Assert.Equal("Parent searchable", result.ParentName);
        Assert.Equal(scenario == "ambiguous" ? "Review" : "Failed", result.Attention);
        Assert.True(scenario == "ambiguous" ? inbox.Summary.Review > 0 : inbox.Summary.Failed > 0);
        Assert.Equal("100 غ", Assert.Single((await PublicItemAsync(guest, tenant, item.Id, "en")).Sizes!, size => size.Id == id).Name);
        if (scenario == "provider")
        {
            var history = (await admin.GetFromJsonAsync<TranslationManagementJobsResult>(
                tenant.Translations + "/jobs?status=Failed&entityType=MenuItemSize&locale=en"))!;
            var failed = Assert.Single(history.Items);
            Assert.Equal(job.Id, failed.Id);
            Assert.True(failed.CanRetry);
            using var response = await admin.PostAsync(tenant.Translations + "/" + job.Id + "/retry", null);
            response.EnsureSuccessStatusCode();
            Assert.Equal(TranslationJobStatus.Queued, (await FindJobAsync(factory, source.Id, "en")).Status);
            await WriteAsync(factory, async db =>
            {
                var retry = await db.TranslationJobs.SingleAsync(row => row.Id == job.Id);
                retry.Status = TranslationJobStatus.Skipped;
                retry.CompletedAt = DateTime.UtcNow;
            });
        }
    }

    [Fact]
    public async Task ManualDraftRemainsPrivateUntilApprovedAndConcurrentWritesAreGuarded()
    {
        using var primaryFactory = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_PHASE3B_TEST_SQLSERVER");
        using var factory = WithValidatedProvider(primaryFactory);
        var tenant = await SeedAsync(factory, "ar");
        var outsider = await SeedAsync(factory, "de");
        using var admin = await SignInAsync(factory, tenant.Email);
        using var otherClient = await SignInAsync(factory, outsider.Email);
        using var guest = CreateClient(factory);
        var item = await CreateItemAsync(admin, tenant, "Manual dish", "دبل");
        var sizeId = Assert.Single(item.Sizes!, size => size.Name == "دبل").Id!.Value;
        var label = await FindSourceAsync(factory, item.Id, sizeId);
        var job = await FindJobAsync(factory, label.Id, "en");
        Fake(factory).TranslateOverride = (_, _) => Task.FromResult(Verified("Double"));
        Assert.Equal("Published", (await ProcessAsync(factory, job.Id)).Outcome);
        var search = (await admin.GetFromJsonAsync<TranslationManagementResult>(
            tenant.Translations + "/management?search=Double&entityType=MenuItemSize"))!;
        var row = Assert.Single(search.Items);
        var detailPath = tenant.Translations + "/" + row.TranslationId;
        var detail = (await admin.GetFromJsonAsync<TranslationReviewDto>(detailPath + "?includeSource=true"))!;
        Assert.Equal("Manual dish", detail.ParentName);
        Assert.Equal("دبل", detail.SourceName);
        Assert.Equal("ar", detail.SourceLocale);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync(detailPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherClient.GetAsync(outsider.Translations + "/" + row.TranslationId)).StatusCode);

        var request = new { Name = "Double portion", StartFromPublication = true, ConfirmSourceVersion = 1,
            ExpectedSourceLocale = "ar", ExpectedUpdatedAt = detail.UpdatedAt };
        TranslationReviewDto draft;
        if (Environment.GetEnvironmentVariable("RESTAURANT_PHASE3B_TEST_SQLSERVER") is not null)
        {
            var competing = await Task.WhenAll(admin.PutAsJsonAsync(detailPath, request), admin.PutAsJsonAsync(detailPath, request));
            draft = await JsonAsync<TranslationReviewDto>(Assert.Single(competing, result => result.IsSuccessStatusCode));
            using var loser = Assert.Single(competing, result => !result.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
        }
        else
        {
            draft = await JsonAsync<TranslationReviewDto>(await admin.PutAsJsonAsync(detailPath, request));
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(detailPath, request)).StatusCode);
        }
        Assert.True(draft.IsProtected);
        Assert.Equal("Double", Assert.Single((await PublicItemAsync(guest, tenant, item.Id, "en")).Sizes!, size => size.Id == sizeId).Name);
        var approve = detailPath + "/approve?expectedSourceVersion=1&expectedSourceLocale=ar&expectedUpdatedAt=" +
            Uri.EscapeDataString(draft.UpdatedAt!.Value.ToString("O"));
        TranslationReviewDto published;
        if (Environment.GetEnvironmentVariable("RESTAURANT_PHASE3B_TEST_SQLSERVER") is not null)
        {
            var competing = await Task.WhenAll(admin.PostAsync(approve, null), admin.PostAsync(approve, null));
            published = await JsonAsync<TranslationReviewDto>(Assert.Single(competing, result => result.IsSuccessStatusCode));
            using var loser = Assert.Single(competing, result => !result.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
        }
        else
        {
            published = await JsonAsync<TranslationReviewDto>(await admin.PostAsync(approve, null));
        }
        Assert.True(published.IsProtected);
        Assert.Equal("Double portion", Assert.Single((await PublicItemAsync(guest, tenant, item.Id, "en")).Sizes!, size => size.Id == sizeId).Name);

        var revised = item.Sizes!.Select(size => size.Id == sizeId ? size with { Name = "حجم مضاعف" } : size).ToArray();
        await UpdateItemAsync(admin, tenant, item.Id, "Manual dish", revised);
        var outdated = (await admin.GetFromJsonAsync<TranslationManagementResult>(
            tenant.Translations + "/management?search=Double%20portion&entityType=MenuItemSize"))!;
        Assert.Equal("Outdated", Assert.Single(outdated.Items).PublicationStatus);
        Assert.Equal("حجم مضاعف", Assert.Single((await PublicItemAsync(guest, tenant, item.Id, "en")).Sizes!, size => size.Id == sizeId).Name);
        var newJob = await FindJobAsync(factory, label.Id, "en", 2);
        Fake(factory).TranslateOverride = (_, _) => Task.FromResult(Verified("Double size"));
        Assert.Equal("Succeeded", (await ProcessAsync(factory, newJob.Id)).Outcome);
        var stored = await ReadAsync(factory, db => db.MenuItemSizeTranslations.SingleAsync(record => record.Id == row.TranslationId));
        Assert.Equal("Double portion", stored.Name);
        Assert.Equal(1, stored.PublishedSourceVersion);
        Assert.Equal("Double size", stored.DraftName);
    }

    [Theory]
    [InlineData("lease", "StaleClaim")]
    [InlineData("disabled", "Skipped")]
    [InlineData("version", "Skipped")]
    public async Task InFlightChangesPreventPublication(string scenario, string outcome)
    {
        using var primaryFactory = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_PHASE3B_TEST_SQLSERVER");
        using var factory = WithValidatedProvider(primaryFactory);
        var tenant = await SeedAsync(factory, "ar");
        using var admin = await SignInAsync(factory, tenant.Email);
        var item = await CreateItemAsync(admin, tenant, "Race dish", "دبل");
        var id = Assert.Single(item.Sizes!, size => size.Name == "دبل").Id!.Value;
        var source = await FindSourceAsync(factory, item.Id, id);
        var claim = await FindJobAsync(factory, source.Id, "en");
        Fake(factory).TranslateOverride = async (_, _) =>
        {
            if (scenario == "version")
            {
                await UpdateItemAsync(admin, tenant, item.Id, "Race dish",
                    item.Sizes!.Select(size => size.Id == id ? size with { Name = "جامبو" } : size).ToArray());
            }
            else
            {
                await WriteAsync(factory, async db =>
                {
                    if (scenario == "lease")
                    {
                        var job = await db.TranslationJobs.SingleAsync(row => row.Id == claim.Id);
                        job.WorkerId = "other-worker";
                    }
                    else
                    {
                        var enabled = await db.RestaurantSupportedLocales.SingleAsync(row => row.RestaurantId == tenant.Id && row.LocaleCode == "en");
                        enabled.IsEnabled = false;
                    }
                });
            }
            return Verified("Double");
        };
        Assert.Equal(outcome, (await ProcessAsync(factory, claim.Id)).Outcome);
        Assert.False(await ReadAsync(factory, db => db.MenuItemSizeTranslations.AnyAsync(record =>
            record.MenuItemSizeLabelId == source.Id && record.LocaleCode == "en")));
    }

    [Fact]
    public async Task ExistingSizeInitializationIsBoundedIdempotentAndTenantScoped()
    {
        using var primaryFactory = TestWebApplicationFactory.CreateTranslationVerification("RESTAURANT_PHASE3B_TEST_SQLSERVER");
        using var factory = WithValidatedProvider(primaryFactory);
        var tenant = await SeedAsync(factory, "de");
        var outsider = await SeedAsync(factory, "ar");
        using var admin = await SignInAsync(factory, tenant.Email);
        using var other = await SignInAsync(factory, outsider.Email);
        var old = new MenuItem
        {
            RestaurantId = tenant.Id, CategoryId = tenant.CategoryId, NameAr = "Legacy item",
            UsesSizes = true, Price = 7m, Sizes =
            [
                new(Guid.NewGuid(), "Klein", 7m, true, 1),
                new(Guid.NewGuid(), "Groß", 12m, true, 2)
            ]
        };
        await WriteAsync(factory, db => { db.MenuItems.Add(old); return Task.CompletedTask; });
        var endpoint = tenant.Translations + $"/sizes/{old.Id}/initialize?batchSize=1";
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(endpoint, null)).StatusCode);
        var start = await JsonAsync<InitializeMenuItemSizesResult>(await admin.PostAsync(endpoint, null));
        Assert.Equal(1, start.InitializedCount);
        Assert.NotNull(start.NextAfterSizeId);
        var final = endpoint + "&afterSizeId=" + start.NextAfterSizeId;
        Assert.Equal(1, (await JsonAsync<InitializeMenuItemSizesResult>(await admin.PostAsync(final, null))).InitializedCount);
        Assert.Equal(0, (await JsonAsync<InitializeMenuItemSizesResult>(await admin.PostAsync(endpoint, null))).InitializedCount);
        Assert.Equal(0, (await JsonAsync<InitializeMenuItemSizesResult>(await admin.PostAsync(final, null))).InitializedCount);

        var labels = await ReadAsync(factory, db => db.MenuItemSizeLabels.Where(row => row.MenuItemId == old.Id).ToListAsync());
        Assert.Equal(2, labels.Count);
        Assert.All(labels, row => Assert.Equal("de", row.SourceLocaleCode));
        Assert.Equal(old.Sizes, await ReadAsync(factory,
            async db => (await db.MenuItems.SingleAsync(row => row.Id == old.Id)).Sizes));
        Assert.Equal(4, await ReadAsync(factory, db => db.TranslationJobs.CountAsync(row =>
            row.RestaurantId == tenant.Id && row.EntityType == TranslatableEntityType.MenuItemSize)));
        var target = labels.Single(row => row.Name == "Klein");
        var manual = tenant.Translations + $"/draft?entityType=MenuItemSize&entityId={target.Id}&locale=en";
        var draft = await JsonAsync<TranslationReviewDto>(await admin.PutAsJsonAsync(manual,
            new { Name = "Small", ConfirmSourceVersion = 1, ExpectedSourceLocale = "de" }));
        Assert.Equal("Small", draft.DraftName);
        Assert.Null(draft.PublishedName);
        Assert.True(draft.IsProtected);
        await JsonAsync<InitializeMenuItemSizesResult>(await admin.PostAsync(endpoint, null));
        await JsonAsync<InitializeMenuItemSizesResult>(await admin.PostAsync(final, null));
        var stored = await ReadAsync(factory, db => db.MenuItemSizeTranslations.SingleAsync(row => row.Id == draft.TranslationId));
        Assert.Equal("Small", stored.DraftName);
        Assert.Equal(4, await ReadAsync(factory, db => db.TranslationJobs.CountAsync(row =>
            row.RestaurantId == tenant.Id && row.EntityType == TranslatableEntityType.MenuItemSize)));
        Assert.Equal(0, Fake(factory).TranslateCallCount);
    }

    private static WebApplicationFactory<Program> WithValidatedProvider(TestWebApplicationFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TranslationPublicationPolicy>();
            services.AddSingleton(new TranslationPublicationPolicy(true));
        }));

    private static FakeTranslationProvider Fake(WebApplicationFactory<Program> factory)
    {
        var fake = (FakeTranslationProvider)factory.Services.GetRequiredService<ITranslationProvider>();
        fake.UsesGenerativeValidation = true;
        return fake;
    }

    private static TranslationProviderResult Verified(string name) =>
        new(true, new TranslationFields(name), [], null, null, Assessment: new(TranslationAssessmentOutcome.Verified));

    private static async Task<TranslationJobProcessResult> ProcessAsync(WebApplicationFactory<Program> factory, Guid jobId)
    {
        var claimedAt = DateTime.UtcNow;
        const string worker = "size-test-worker";
        await WriteAsync(factory, async db =>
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

    private static Task<MenuItemSizeLabel> FindSourceAsync(WebApplicationFactory<Program> factory, Guid item, Guid size) =>
        ReadAsync(factory, db => db.MenuItemSizeLabels.SingleAsync(row => row.MenuItemId == item && row.SizeId == size));

    private static Task<TranslationJob> FindJobAsync(WebApplicationFactory<Program> factory, Guid label, string target, int version = 1) =>
        ReadAsync(factory, db => db.TranslationJobs.SingleAsync(row => row.EntityType == TranslatableEntityType.MenuItemSize &&
            row.EntityId == label && row.TargetLocaleCode == target && row.SourceVersion == version));

    private static async Task<PublicMenuItemDto> PublicItemAsync(HttpClient client, Tenant tenant, Guid item, string locale)
    {
        var menu = await client.GetFromJsonAsync<PublicMenuDto>(tenant.Public + "/menu?lang=" + locale);
        return menu!.Categories.SelectMany(category => category.Items).Single(row => row.Id == item);
    }

    private static async Task<MenuItemDto> CreateItemAsync(HttpClient admin, Tenant tenant, string name, string label) =>
        await JsonAsync<MenuItemDto>(await admin.PostAsJsonAsync(tenant.Catalog, Item(tenant, name,
        [
            new(null, label, 10m, true, 1, new MenuDiscount(MenuDiscountType.FixedAmount, 2m)),
            new(null, "Classic", 5m, true, 2)
        ])));

    private static async Task<MenuItemDto> UpdateItemAsync(
        HttpClient admin, Tenant tenant, Guid id, string name, MenuItemSize[] sizes) =>
        await JsonAsync<MenuItemDto>(await admin.PutAsJsonAsync(tenant.Catalog + "/" + id, Item(tenant, name, sizes)));

    private static object Item(Tenant tenant, string name, MenuItemSize[] sizes) => new
    {
        tenant.CategoryId, Name = name, Price = 7m, IsAvailable = true, IsActive = true,
        UsesSizes = true, Sizes = sizes, SizeDiscountMode = SizeDiscountMode.Individual
    };

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        var client = CreateClient(factory);
        var result = await JsonAsync<JsonElement>(await client.PostAsJsonAsync("/api/v1/auth/login",
            new { Email = email, Password = TestDataSeeder.CorrectPassword }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<T> JsonAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            var value = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}: {value}");
            return JsonSerializer.Deserialize<T>(value, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        }
    }

    private static async Task<T> ReadAsync<T>(WebApplicationFactory<Program> factory, Func<ApplicationDbContext, Task<T>> read)
    {
        using var scope = factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private static async Task WriteAsync(WebApplicationFactory<Program> factory, Func<ApplicationDbContext, Task> write)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await write(db);
        await db.SaveChangesAsync();
    }

    private static async Task<Tenant> SeedAsync(WebApplicationFactory<Program> factory, string source)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var id = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var email = $"size-{ownerId:N}@test.local";
        var slug = $"size-{id:N}";
        var category = new Category { RestaurantId = id, NameAr = source == "ar" ? "أطباق" : "Suppen" };
        var owner = new ApplicationUser { Id = ownerId, Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(owner, TestDataSeeder.CorrectPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(owner, ApplicationRoles.RestaurantOwner)).Succeeded);

        foreach (var code in new[] { "ar", "de", "en" })
        {
            if (!await db.LocaleDefinitions.AnyAsync(locale => locale.Code == code))
            {
                db.LocaleDefinitions.Add(new LocaleDefinition
                {
                    Code = code, DisplayName = code, NativeName = code,
                    Direction = code == "ar" ? TextDirection.Rtl : TextDirection.Ltr
                });
            }
            db.RestaurantSupportedLocales.Add(new RestaurantSupportedLocale { RestaurantId = id, LocaleCode = code });
        }
        db.Restaurants.Add(new Restaurant { Id = id, OwnerId = ownerId, Slug = slug, NameAr = "Restaurant" });
        db.RestaurantSettings.Add(new RestaurantSettings
        {
            RestaurantId = id, DefaultLocale = source, IsPickupEnabled = true, TranslationMode = TranslationMode.ValidatedAutoPublish
        });
        db.Categories.Add(category);
        db.CategoryTranslations.Add(new CategoryTranslation
        {
            CategoryId = category.Id, LocaleCode = source, Name = category.NameAr,
            PublishedSource = TranslationSource.Original, PublishedSourceVersion = 1
        });
        owner.RestaurantId = id;
        await db.SaveChangesAsync();
        return new Tenant(id, category.Id, email, slug, category.NameAr);
    }

    private sealed record Tenant(Guid Id, Guid CategoryId, string Email, string Slug, string CategoryName)
    {
        public string Admin => $"/api/v1/admin/restaurants/{Id}";
        public string Catalog => Admin + "/catalog/menu-items";
        public string Translations => Admin + "/translations";
        public string Public => "/api/v1/public/restaurants/" + Slug;
    }
}
