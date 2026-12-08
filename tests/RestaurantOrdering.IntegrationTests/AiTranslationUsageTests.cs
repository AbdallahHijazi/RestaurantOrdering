using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Translations.Queries.AiTranslationUsage;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.Translation;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class AiTranslationUsageTests
{
    private const string SqlVariable = "RESTAURANT_PHASE4A_TEST_SQLSERVER";
    private const string RequestedModel = "synthetic-alias";
    private const string ReportedModel = "synthetic-model";
    private static readonly CancellationToken Token = CancellationToken.None;

    [Theory]
    [InlineData("publish", "Published", AiOperationOutcome.Succeeded, AiTranslationDisposition.Published, 2, true)]
    [InlineData("review", "Succeeded", AiOperationOutcome.Succeeded, AiTranslationDisposition.ReviewRequired, 2, true)]
    [InlineData("invalid", "Failed", AiOperationOutcome.Rejected, AiTranslationDisposition.Rejected, 1, true)]
    [InlineData("error-with-usage", "Failed", AiOperationOutcome.ProviderError, AiTranslationDisposition.Failed, 1, true)]
    [InlineData("error", "Failed", AiOperationOutcome.ProviderError, AiTranslationDisposition.Failed, 1, false)]
    [InlineData("rate-limit", "Failed", AiOperationOutcome.RateLimited, AiTranslationDisposition.Failed, 1, false)]
    [InlineData("unknown-tier", "Published", AiOperationOutcome.Succeeded, AiTranslationDisposition.Published, 2, true)]
    [InlineData("source-change", "Skipped", AiOperationOutcome.Succeeded, AiTranslationDisposition.Skipped, 2, true)]
    [InlineData("lease-loss", "StaleClaim", AiOperationOutcome.Succeeded, null, 1, true)]
    public async Task JobMetersEachExternalOutcome(string scenario, string jobOutcome, AiOperationOutcome operationOutcome,
        AiTranslationDisposition? disposition, int callCount, bool hasUsage)
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        WebApplicationFactory<Program> factory = null!;
        Fixture tenant = null!;
        using var handler = new Stub(async sequence =>
        {
            if (sequence == 2 && scenario == "source-change")
            {
                await DbAsync(factory, async db =>
                {
                    var source = await db.Categories.SingleAsync(row => row.Id == tenant.CategoryId);
                    source.ContentVersion++;
                    await db.SaveChangesAsync();
                    return true;
                });
            }
            if (sequence == 1 && scenario == "lease-loss")
            {
                await DbAsync(factory, async db =>
                {
                    var job = await db.TranslationJobs.SingleAsync(row => row.Id == tenant.JobId);
                    job.WorkerId = "other-worker";
                    job.LeaseExpiresAt = DateTime.UtcNow.AddSeconds(-1);
                    await db.SaveChangesAsync();
                    return true;
                });
            }
            return scenario switch
            {
                "invalid" => Response("wrong schema"),
                "error-with-usage" => Response(null, HttpStatusCode.ServiceUnavailable),
                "error" => Response(null, HttpStatusCode.ServiceUnavailable, usage: false),
                "rate-limit" => Response(null, HttpStatusCode.TooManyRequests, usage: false),
                "unknown-tier" => Response(sequence == 1 ? Generation : Assessment("verified"), serviceTier: "unrecognized-tier"),
                _ => sequence == 1 ? Response(Generation) : Response(Assessment(scenario == "review" ? "review" : "verified"))
            };
        });
        var pricing = Prices();
        var priceForMissingTier = Price("without-tier", 2m, .5m);
        priceForMissingTier.ServiceTier = null;
        pricing.Prices = [.. pricing.Prices, priceForMissingTier];
        using (factory = Configure(host, handler, pricing))
        {
            tenant = await SeedAsync(factory);
            var attempt = await ClaimForTestAsync(factory, tenant);
            var outcome = await ProcessAsync(factory, attempt);
            Assert.Equal(jobOutcome, outcome.Outcome);
            var rows = await ReadAsync(factory, tenant);
            Assert.Equal(callCount, handler.Requests.Count);
            Assert.Equal(callCount, rows.Count);
            Assert.Single(rows.Select(row => row.AttemptId).Distinct());
            Assert.Equal(handler.Requests.Order(), rows.Select(row => row.Id).Order());
            Assert.All(rows, row =>
            {
                Assert.Equal((tenant.RestaurantId, tenant.JobId, 1), (row.RestaurantId, row.TranslationJobId, row.AttemptNumber));
                Assert.Equal(operationOutcome, row.Outcome);
                Assert.Equal(disposition, row.TranslationDisposition);
                Assert.Equal("req_synthetic", row.ProviderRequestId);
                Assert.Equal("resp_synthetic", row.ProviderResponseId);
                Assert.NotNull(row.CompletedAt);
                Assert.NotNull(row.DispatchedAt);
                Assert.Equal(hasUsage ? AiUsageStatus.ProviderReported : AiUsageStatus.Unknown, row.UsageStatus);
                Assert.Equal(hasUsage ? 105 : null, row.TotalTokens);
                Assert.Equal(hasUsage && scenario != "unknown-tier" ? 0.00019m : null, row.EstimatedCost);
            });
            Assert.Equal(AiOperationCategory.Translation, rows[0].Category);
            if (callCount == 2)
            {
                Assert.Equal(AiOperationCategory.SemanticEvaluation, rows[1].Category);
            }
            if (scenario == "lease-loss")
            {
                await DbAsync(factory, async db =>
                {
                    var job = await db.TranslationJobs.SingleAsync(row => row.Id == tenant.JobId);
                    job.Status = TranslationJobStatus.Skipped;
                    await db.SaveChangesAsync();
                    return true;
                });
            }
        }
    }

    [Fact]
    public async Task RetryUsesDistinctOperationsAndHistoricalPriceAndAggregatesRemainScoped()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var handler = new Stub(sequence => Task.FromResult(sequence == 1
            ? Response(null, HttpStatusCode.ServiceUnavailable)
            : sequence == 2 ? Response(Generation) : Response(Assessment("verified"))));
        var configured = Prices();
        using var factory = Configure(host, handler, configured);
        var tenant = await SeedAsync(factory);
        var other = await SeedAsync(factory);
        Assert.Equal("Failed", (await ProcessAsync(factory, await ClaimForTestAsync(factory, tenant))).Outcome);
        configured.Prices[0] = Price("v2", 4m, 1m);
        Assert.Equal("Published", (await ProcessAsync(factory, await ClaimForTestAsync(factory, tenant))).Outcome);
        var history = await ReadAsync(factory, tenant);
        Assert.Equal(new[] { 1, 2, 2 }, history.Select(row => row.AttemptNumber));
        Assert.Equal(new[] { "v1", "v2", "v2" }, history.Select(row => row.PricingVersion));
        Assert.Equal(new[] { .00019m, .00036m, .00036m }, history.Select(row => row.EstimatedCost!.Value));
        Assert.Equal(3, history.Select(row => row.Id).Distinct().Count());
        Assert.Equal(2, history.Select(row => row.AttemptId).Distinct().Count());

        var otherAttempt = await ClaimForTestAsync(factory, other);
        using var scope = factory.Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IAiTranslationUsageLedger>();
        var unknown = Guid.NewGuid();
        Assert.True(await ledger.BeginAsync(unknown, otherAttempt, AiOperationCategory.Translation, RequestedModel, Token));
        Assert.True(await ledger.MarkDispatchAsync(unknown, otherAttempt, Token));
        await ledger.FinishAsync(unknown, otherAttempt, AiOperationOutcome.TimedOut, OpenAiUsageMetadata.Read(default, null), Token);
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        try
        {
            accessor.HttpContext = Context(tenant.OwnerId, ApplicationRoles.RestaurantOwner);
            var daily = await sender.Send(new GetRestaurantAiUsageQuery(tenant.RestaurantId, day, day.AddDays(1), AiUsagePeriod.Day));
            var generated = Assert.Single(daily, row => row.Category == AiOperationCategory.Translation);
            Assert.Equal((day, 2L, 210L, .00055m, 1L, 105L, .00036m), (generated.PeriodStart, generated.OperationCount,
                generated.ReportedTotalTokens!.Value, generated.EstimatedCost!.Value, generated.RetryOperationCount,
                generated.RetryReportedTotalTokens!.Value, generated.RetryEstimatedCost!.Value));
            await Assert.ThrowsAsync<NotFoundException>(() =>
                sender.Send(new GetRestaurantAiUsageQuery(other.RestaurantId, day, day.AddDays(1), AiUsagePeriod.Day)));
            await Assert.ThrowsAsync<ForbiddenException>(() =>
                sender.Send(new GetPlatformAiUsageQuery(day, day.AddDays(1), AiUsagePeriod.Day)));

            accessor.HttpContext = Context(Guid.NewGuid(), ApplicationRoles.PlatformAiUsageReader);
            var monthly = await sender.Send(new GetPlatformAiUsageQuery(day, day.AddDays(1), AiUsagePeriod.Month));
            Assert.True(monthly.Sum(row => row.OperationCount) >= 4);
            Assert.All(monthly, row => Assert.Equal(new DateOnly(day.Year, day.Month, 1), row.PeriodStart));
            var unknownGroup = Assert.Single(await sender.Send(
                new GetPlatformAiUsageQuery(day, day.AddDays(1), AiUsagePeriod.Month, other.RestaurantId)));
            Assert.Null(unknownGroup.ReportedTotalTokens);
            Assert.Null(unknownGroup.EstimatedCost);
            Assert.Equal(1, unknownGroup.UnknownCostCount);
            Assert.Equal(1, unknownGroup.ReconciliationRequiredCount);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [SqlUsageFact]
    public async Task SqlServerSerializesClaimsAndRetriesOneOperationWithoutDoubleCounting()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var handler = new Stub(_ => throw new InvalidOperationException("No network is expected in the ledger scenario."));
        var commitFault = new CommitAcknowledgementFault();
        using var factory = Configure(host, handler, new AiTranslationPricingOptions(), commitFault);
        var tenant = await SeedAsync(factory);
        var other = await SeedAsync(factory);
        await DbAsync(factory, async db =>
        {
            var job = await db.TranslationJobs.SingleAsync(row => row.Id == tenant.JobId);
            job.CreatedAt = DateTime.UtcNow.AddDays(-30);
            await db.SaveChangesAsync();
            return true;
        });

        async Task<IReadOnlyList<TranslationJobClaimResult>> ClaimAsync(string name) =>
            await DbAsync(factory, db => new TranslationJobClaimService(db, new Worker(name),
                Options.Create(new TranslationWorkerOptions { LeaseDurationSeconds = 120 }))
                .ClaimReadyJobsAsync(1, DateTime.UtcNow, Token));

        var winner = Assert.Single((await Task.WhenAll(ClaimAsync("first"), ClaimAsync("second")))
            .SelectMany(row => row), claim => claim.JobId == tenant.JobId);
        var attempt = new TranslationProviderAttempt(Guid.NewGuid(), tenant.RestaurantId, winner.JobId, winner.WorkerId, winner.ClaimedAt);
        using var scope = factory.Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IAiTranslationUsageLedger>();
        var operationId = Guid.NewGuid();
        commitFault.Arm();
        Assert.All(await Task.WhenAll(
            ledger.BeginAsync(operationId, attempt, AiOperationCategory.Translation, RequestedModel, Token),
            ledger.BeginAsync(operationId, attempt, AiOperationCategory.Translation, RequestedModel, Token)), started => Assert.True(started));
        var pending = Assert.Single(await ReadAsync(factory, tenant));
        Assert.Equal(AiOperationOutcome.Pending, pending.Outcome);
        Assert.Null(pending.DispatchedAt);
        Assert.Null(pending.TotalTokens);
        Assert.Equal(1, commitFault.Failures);
        Assert.False(await ledger.BeginAsync(Guid.NewGuid(), attempt with { RestaurantId = other.RestaurantId },
            AiOperationCategory.Translation, RequestedModel, Token));
        Assert.False(await ledger.MarkDispatchAsync(operationId, attempt with { RestaurantId = other.RestaurantId }, Token));
        Assert.Single((await Task.WhenAll(ledger.MarkDispatchAsync(operationId, attempt, Token),
            ledger.MarkDispatchAsync(operationId, attempt, Token))).Where(started => started));

        var usage = new OpenAiUsageMetadata(null, null, ReportedModel, "default", 100, 5, 105, 20, 0, null, null, 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ledger.FinishAsync(operationId, attempt with { RestaurantId = other.RestaurantId }, AiOperationOutcome.Succeeded, usage, Token));
        commitFault.Arm();
        await Task.WhenAll(ledger.FinishAsync(operationId, attempt, AiOperationOutcome.Succeeded, usage, Token),
            ledger.FinishAsync(operationId, attempt, AiOperationOutcome.Succeeded, usage, Token));
        var finished = Assert.Single(await ReadAsync(factory, tenant));
        Assert.Equal(AiUsageStatus.ProviderReported, finished.UsageStatus);
        Assert.Equal(105, finished.TotalTokens);
        Assert.Null(finished.EstimatedCost);
        Assert.Null(finished.PricingVersion);
        Assert.Equal(2, commitFault.Failures);
        Assert.Empty(handler.Requests);

        await Assert.ThrowsAsync<DbUpdateException>(() => DbAsync(factory, async db =>
        {
            db.AiUsageOperations.Add(new AiUsageOperation
            {
                Id = operationId, RestaurantId = tenant.RestaurantId, TranslationJobId = tenant.JobId,
                AttemptId = attempt.Id, AttemptNumber = 1, Category = AiOperationCategory.Translation,
                Provider = "OpenAI", RequestedModel = RequestedModel, RequestedAt = DateTime.UtcNow
            });
            return await db.SaveChangesAsync();
        }));

        await Assert.ThrowsAsync<DbUpdateException>(() => DbAsync(factory, async db =>
        {
            db.AiUsageOperations.Add(new AiUsageOperation
            {
                RestaurantId = other.RestaurantId, TranslationJobId = tenant.JobId, AttemptId = attempt.Id, AttemptNumber = 1,
                Category = AiOperationCategory.Translation, Provider = "OpenAI", RequestedModel = RequestedModel, RequestedAt = DateTime.UtcNow
            });
            return await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task RetriedEvaluationRetainsEveryCompletedAndUncertainOperation()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var handler = new Stub(sequence => Task.FromResult(sequence switch
        {
            2 => Response(null, HttpStatusCode.TooManyRequests, usage: false),
            4 => Response(Assessment("verified")),
            _ => Response(Generation)
        }));
        using var factory = Configure(host, handler, Prices());
        var tenant = await SeedAsync(factory);
        Assert.Equal("Failed", (await ProcessAsync(factory, await ClaimForTestAsync(factory, tenant))).Outcome);
        Assert.Equal("Published", (await ProcessAsync(factory, await ClaimForTestAsync(factory, tenant))).Outcome);
        var operations = await ReadAsync(factory, tenant);
        Assert.Equal(new[] { 1, 1, 2, 2 }, operations.Select(row => row.AttemptNumber));
        Assert.Equal(4, operations.Select(row => row.Id).Distinct().Count());
        var evaluations = operations.Where(row => row.Category == AiOperationCategory.SemanticEvaluation).ToArray();
        Assert.Equal(AiOperationOutcome.RateLimited, evaluations[0].Outcome);
        Assert.Null(evaluations[0].TotalTokens);
        Assert.Equal(AiOperationOutcome.Succeeded, evaluations[1].Outcome);
        Assert.Equal(105, evaluations[1].TotalTokens);
        Assert.Equal(.00057m, operations.Sum(row => row.EstimatedCost));
    }

    [Fact]
    public async Task CancellationAfterDispatchKeepsAnUnknownUsageOperation()
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var cancellation = new CancellationTokenSource();
        using var handler = new Stub(_ =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(cancellation.Token);
        });
        using var factory = Configure(host, handler, Prices());
        var tenant = await SeedAsync(factory);
        var claim = await ClaimForTestAsync(factory, tenant);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProcessAsync(factory, claim, cancellation.Token));
        var operation = Assert.Single(await ReadAsync(factory, tenant));
        Assert.Equal(AiOperationOutcome.Cancelled, operation.Outcome);
        Assert.Equal(AiUsageStatus.Unknown, operation.UsageStatus);
        Assert.Null(operation.TotalTokens);
        Assert.Null(operation.EstimatedCost);
        Assert.Null(operation.TranslationDisposition);
    }

    [Theory]
    [InlineData("reserve", 0, 0)]
    [InlineData("dispatch", 0, 1)]
    [InlineData("finish", 1, 1)]
    [InlineData("publication", 2, 2)]
    public async Task PersistenceFailuresDoNotSendUnmeteredRequestsOrEraseUsage(string failure, int calls, int reservations)
    {
        using var host = TestWebApplicationFactory.CreateTranslationVerification(SqlVariable);
        using var handler = new Stub(sequence => Task.FromResult(sequence == (failure == "finish" ? 3 : 2)
            ? Response(Assessment("verified")) : Response(Generation)));
        var fault = new PersistenceFault(failure);
        using var factory = Configure(host, handler, Prices(), fault);
        var tenant = await SeedAsync(factory);
        var claim = await ClaimForTestAsync(factory, tenant);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(factory, claim));
        Assert.Equal(1, fault.Failures);
        Assert.Equal(calls, handler.Requests.Count);
        var records = await ReadAsync(factory, tenant);
        Assert.Equal(reservations, records.Count);
        Assert.All(records, row =>
        {
            Assert.Equal(failure != "dispatch", row.DispatchedAt.HasValue);
            Assert.Null(row.TranslationDisposition);
            Assert.Equal(failure == "publication" ? AiOperationOutcome.Succeeded : AiOperationOutcome.Pending, row.Outcome);
            Assert.Equal(failure == "publication" ? 105 : null, row.TotalTokens);
            Assert.Equal(failure == "publication" ? .00019m : null, row.EstimatedCost);
        });
        Assert.False(await DbAsync(factory, db => db.CategoryTranslations.AnyAsync(row =>
            row.CategoryId == tenant.CategoryId && row.LocaleCode == "en")));
        await DbAsync(factory, async db =>
        {
            var job = await db.TranslationJobs.SingleAsync(row => row.Id == tenant.JobId);
            job.LeaseExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            return true;
        });

        if (failure == "finish")
        {
            using var scope = factory.Services.CreateScope();
            var ledger = scope.ServiceProvider.GetRequiredService<IAiTranslationUsageLedger>();
            var uncertain = Assert.Single(records);
            Assert.False(await ledger.MarkDispatchAsync(uncertain.Id, claim with { Id = uncertain.AttemptId }, Token));
            var recovery = await ClaimForTestAsync(factory, tenant);
            Assert.Equal("Published", (await ProcessAsync(factory, recovery)).Outcome);
            var recovered = await ReadAsync(factory, tenant);
            Assert.Equal(new[] { 1, 2, 2 }, recovered.Select(row => row.AttemptNumber));
            Assert.Equal(2, recovered.Select(row => row.AttemptId).Distinct().Count());
            Assert.Equal(uncertain.Id, recovered[0].Id);
            Assert.Null(recovered[0].EstimatedCost);
            Assert.All(recovered.Skip(1), row => Assert.Equal(.00019m, row.EstimatedCost));
        }
    }

    [Fact]
    public async Task NoOpAndAzureDoNotCreateOpenAiLedgerEntries()
    {
        using var azureStub = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(AzureTranslatorTestResponses.Success("Starters"), System.Text.Encoding.UTF8, "application/json")
        });
        using var noOp = TestWebApplicationFactory.CreateForProviderSelection(useFakeTranslationProvider: false);
        using var azure = TestWebApplicationFactory.CreateWithAzureTranslator(azureStub);
        var noOpTenant = await SeedAsync(noOp);
        var azureTenant = await SeedAsync(azure);
        Assert.Equal("Failed", (await ProcessAsync(noOp, await ClaimForTestAsync(noOp, noOpTenant))).Outcome);
        Assert.Equal("Succeeded", (await ProcessAsync(azure, await ClaimForTestAsync(azure, azureTenant))).Outcome);
        Assert.NotNull(azureStub.LastRequest);
        Assert.Empty(await ReadAsync(noOp, noOpTenant));
        Assert.Empty(await ReadAsync(azure, azureTenant));
    }

    [Fact]
    public void EstimatesUseReportedModelAndCacheWriteRatesWithTwelveDecimalPlaces()
    {
        var price = Price("precision", 0.00012345m, 0.00001234m);
        price.CacheWrite30MinutePerMillion = .0002m;
        price.CacheWrite12HourPerMillion = .0003m;
        var pricing = new AiTranslationPricingOptions { Prices = [price, new() {
            Provider = "OpenAI", Model = RequestedModel, ServiceTier = "default", Currency = "USD", Version = "alias",
            EffectiveFrom = DateTimeOffset.UnixEpoch, InputPerMillion = 100m, OutputPerMillion = 100m
        }] };
        Assert.True(pricing.IsValid());
        var row = new AiUsageOperation { Provider = "OpenAI", RequestedModel = RequestedModel, RequestedAt = DateTime.UtcNow };
        new OpenAiUsageMetadata(null, null, ReportedModel, "default", 7, 1, 8, 2, 2, 1, 1, 1).Apply(row);
        pricing.Price(row);
        Assert.Equal("precision", row.PricingVersion);
        Assert.Equal(.000004000895m, row.EstimatedCost);
        price.InputPerMillion = -1;
        Assert.False(pricing.IsValid());
    }

    [SqlUsageFact]
    public async Task UsageMigrationPreservesExistingJobsAndManualTranslations()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SqlVariable));
        Assert.Equal("lpc:localhost", connection.DataSource);
        Assert.StartsWith("RestaurantOrdering_TranslationPhase1_Verification_", connection.InitialCatalog);
        connection.InitialCatalog = $"RestaurantOrdering_TranslationPhase1_Verification_Phase4A_Upgrade_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "usage-upgrade" };
        var restaurant = new Restaurant { OwnerId = user.Id, Slug = "usage-upgrade", NameAr = "مطعم" };
        var category = new Category { RestaurantId = restaurant.Id, NameAr = "فئة" };
        var job = new TranslationJob
        {
            RestaurantId = restaurant.Id, EntityId = category.Id, EntityType = TranslatableEntityType.Category,
            SourceLocaleCode = "ar", TargetLocaleCode = "en", IdempotencyKey = "usage-upgrade", AttemptCount = 2
        };
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.False(await db.Database.CanConnectAsync());
            await db.GetService<IMigrator>().MigrateAsync("20261126202705_AddRestaurantLanguagePreparation");
            db.Users.Add(user);
            db.Restaurants.Add(restaurant);
            db.Categories.Add(category);
            db.CategoryTranslations.Add(new CategoryTranslation
            {
                CategoryId = category.Id, LocaleCode = "en", Name = "Owner wording", PublishedSourceVersion = 1,
                PublishedSource = TranslationSource.Manual, ApprovedByUserId = user.Id, DraftName = "Preserved owner draft",
                DraftSource = TranslationSource.Manual, DraftSourceVersion = 1, DraftStatus = TranslationStatus.NeedsReview
            });
            await db.SaveChangesAsync();
            // Insert using the Phase 3C schema, which predates the budget deferral flag.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [TranslationJobs] ([Id], [RestaurantId], [EntityType], [EntityId], [SourceLocaleCode],
                    [TargetLocaleCode], [IdempotencyKey], [AttemptCount], [CreatedAt])
                VALUES ({job.Id}, {job.RestaurantId}, {(byte)job.EntityType}, {job.EntityId}, {job.SourceLocaleCode},
                    {job.TargetLocaleCode}, {job.IdempotencyKey}, {job.AttemptCount}, {job.CreatedAt})
                """);
            await db.Database.MigrateAsync();
        }
        await using (var db = new ApplicationDbContext(options))
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Empty(await db.AiUsageOperations.ToListAsync());
            Assert.Equal(2, (await db.TranslationJobs.SingleAsync(row => row.Id == job.Id)).AttemptCount);
            var translation = await db.CategoryTranslations.SingleAsync(row => row.CategoryId == category.Id);
            Assert.Equal(("Owner wording", "Preserved owner draft", TranslationSource.Manual, user.Id),
                (translation.Name, translation.DraftName, translation.PublishedSource, translation.ApprovedByUserId!.Value));
            var timestamp = DateTime.UtcNow;
            var operation = new AiUsageOperation
            {
                RestaurantId = restaurant.Id, TranslationJobId = job.Id, AttemptId = Guid.NewGuid(), AttemptNumber = 1,
                Category = AiOperationCategory.Translation, Outcome = AiOperationOutcome.Succeeded,
                Provider = "OpenAI", RequestedModel = RequestedModel, UsageStatus = AiUsageStatus.ProviderReported,
                RequestedAt = timestamp, DispatchedAt = timestamp, CompletedAt = timestamp,
                InputTokens = 3, OutputTokens = 2, TotalTokens = 5, Currency = "USD", PricingVersion = "precision",
                InputPerMillion = .00000123m, OutputPerMillion = .00000234m, EstimatedCost = .000000000008m
            };
            db.AiUsageOperations.Add(operation);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var stored = await db.AiUsageOperations.SingleAsync(row => row.Id == operation.Id);
            Assert.Equal(operation.EstimatedCost, stored.EstimatedCost);
            Assert.Equal(operation.InputPerMillion, stored.InputPerMillion);
            Assert.Equal(operation.TotalTokens, stored.TotalTokens);
        }
    }

    private static readonly object Generation = new { targetLocale = "en", name = "Starters", description = (string?)null, address = (string?)null };
    private static object Assessment(string decision) => new { targetLocale = "en", decision, keepSourceName = false };

    private static HttpResponseMessage Response(object? payload, HttpStatusCode status = HttpStatusCode.OK,
        bool usage = true, string serviceTier = "default")
    {
        var response = new HttpResponseMessage(status)
        {
            Content = JsonContent.Create(new
            {
                id = "resp_synthetic", model = ReportedModel, service_tier = serviceTier, status = "completed",
                usage = usage ? new { input_tokens = 100, output_tokens = 5, total_tokens = 105,
                    input_tokens_details = new { cached_tokens = 20, cache_write_tokens = 0 },
                    output_tokens_details = new { reasoning_tokens = 2 } } : null,
                output = new[] { new { type = "message", role = "assistant", content = new[]
                    { new { type = "output_text", text = System.Text.Json.JsonSerializer.Serialize(payload) } } } }
            })
        };
        response.Headers.Add("x-request-id", "req_synthetic");
        return response;
    }

    private static AiTranslationPricingOptions Prices() => new() { Prices = [Price("v1", 2m, .5m)] };
    private static AiTranslationPrice Price(string version, decimal input, decimal cached) => new()
    {
        Provider = "OpenAI", Model = ReportedModel, ServiceTier = "default", Currency = "USD", Version = version,
        EffectiveFrom = DateTimeOffset.UnixEpoch, InputPerMillion = input, CachedInputPerMillion = cached, OutputPerMillion = 4m
    };

    private static WebApplicationFactory<Program> Configure(TestWebApplicationFactory host, Stub handler,
        AiTranslationPricingOptions prices, IInterceptor? interceptor = null) =>
        host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITranslationProvider>();
            services.AddScoped<ITranslationProvider>(provider => provider.GetRequiredService<OpenAiTranslationProvider>());
            services.PostConfigure<OpenAiTranslationOptions>(options =>
            {
                options.ApiKey = "synthetic-test-key";
                options.Model = RequestedModel;
            });
            services.AddSingleton<IOptions<AiTranslationPricingOptions>>(Options.Create(prices));
            services.AddHttpClient(OpenAiTranslationProvider.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
            services.RemoveAll<TranslationPublicationPolicy>();
            services.AddSingleton(new TranslationPublicationPolicy(true));
            if (interceptor is not null)
            {
                services.ConfigureDbContext<ApplicationDbContext>(options => options.AddInterceptors(interceptor));
            }
        }));

    private static Task<Fixture> SeedAsync(WebApplicationFactory<Program> factory) => DbAsync(factory, async db =>
    {
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = Guid.NewGuid().ToString("N") };
        var restaurant = new Restaurant { OwnerId = owner.Id, Slug = "usage-" + owner.Id.ToString("N"), NameAr = "مطعم" };
        var category = new Category { RestaurantId = restaurant.Id, NameAr = "المقبلات" };
        var job = new TranslationJob { RestaurantId = restaurant.Id, EntityId = category.Id, EntityType = TranslatableEntityType.Category,
            SourceLocaleCode = "ar", TargetLocaleCode = "en", IdempotencyKey = category.Id.ToString("N") };
        db.Users.Add(owner);
        db.Restaurants.Add(restaurant);
        db.RestaurantSettings.Add(new RestaurantSettings { RestaurantId = restaurant.Id, DefaultLocale = "ar",
            TranslationMode = TranslationMode.ValidatedAutoPublish });
        foreach (var code in new[] { "ar", "en" })
        {
            if (!await db.LocaleDefinitions.AnyAsync(row => row.Code == code))
            {
                db.LocaleDefinitions.Add(new LocaleDefinition { Code = code, DisplayName = code, NativeName = code });
            }
            db.RestaurantSupportedLocales.Add(new RestaurantSupportedLocale { RestaurantId = restaurant.Id, LocaleCode = code });
        }
        db.Categories.Add(category);
        db.CategoryTranslations.Add(new CategoryTranslation { CategoryId = category.Id, LocaleCode = "ar", Name = category.NameAr,
            PublishedSourceVersion = 1, PublishedSource = TranslationSource.Original });
        db.TranslationJobs.Add(job);
        await db.SaveChangesAsync();
        return new Fixture(restaurant.Id, owner.Id, category.Id, job.Id);
    });

    private static Task<TranslationProviderAttempt> ClaimForTestAsync(WebApplicationFactory<Program> factory, Fixture fixture) =>
        DbAsync(factory, async db =>
        {
            var job = await db.TranslationJobs.SingleAsync(row => row.Id == fixture.JobId);
            var now = DateTime.UtcNow;
            job.Status = TranslationJobStatus.Running;
            job.WorkerId = "usage-test";
            job.ClaimedAt = now;
            job.LeaseExpiresAt = now.AddMinutes(2);
            await db.SaveChangesAsync();
            return new TranslationProviderAttempt(Guid.NewGuid(), job.RestaurantId, job.Id, job.WorkerId, now);
        });

    private static async Task<TranslationJobProcessResult> ProcessAsync(WebApplicationFactory<Program> factory,
        TranslationProviderAttempt claim, CancellationToken cancellationToken = default)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ITranslationJobProcessor>()
            .ProcessClaimedJobAsync(claim.JobId, claim.WorkerId, cancellationToken, claim.ClaimedAt);
    }

    private static Task<List<AiUsageOperation>> ReadAsync(WebApplicationFactory<Program> factory, Fixture fixture) =>
        DbAsync(factory, db => db.AiUsageOperations.AsNoTracking().Where(row => row.TranslationJobId == fixture.JobId)
            .OrderBy(row => row.AttemptNumber).ThenBy(row => row.Category).ToListAsync());

    private static async Task<T> DbAsync<T>(WebApplicationFactory<Program> factory, Func<ApplicationDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private static DefaultHttpContext Context(Guid userId, string role) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)], "test"))
    };

    private sealed record Fixture(Guid RestaurantId, Guid OwnerId, Guid CategoryId, Guid JobId);
    private sealed record Worker(string WorkerId) : ITranslationJobWorkerIdentity;

    private sealed class CommitAcknowledgementFault : DbTransactionInterceptor
    {
        private int _armed;
        private int _failures;
        public int Failures => Volatile.Read(ref _failures);
        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Interlocked.Increment(ref _failures);
                throw new TimeoutException("Synthetic loss of the SQL commit acknowledgement.");
            }
            return Task.CompletedTask;
        }
    }

    private sealed class PersistenceFault(string target) : SaveChangesInterceptor
    {
        public int Failures { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var entries = eventData.Context!.ChangeTracker.Entries<AiUsageOperation>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified).ToArray();
            var fail = target switch
            {
                "reserve" => entries.Any(entry => entry.State == EntityState.Added),
                "dispatch" => entries.Any(entry => entry.Property(row => row.DispatchedAt).IsModified),
                "finish" => entries.Any(entry => entry.Property(row => row.CompletedAt).IsModified),
                "publication" => entries.Any(entry => entry.Property(row => row.TranslationDisposition).IsModified),
                _ => false
            };
            if (fail && Failures == 0)
            {
                Failures++;
                throw new InvalidOperationException("Synthetic ledger or publication database failure.");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class Stub(Func<int, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public List<Guid> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(Guid.ParseExact(request.Headers.GetValues("X-Client-Request-Id").Single(), "N"));
            return answer(Requests.Count);
        }
    }

    public sealed class SqlUsageFactAttribute : FactAttribute
    {
        public SqlUsageFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlVariable)))
            {
                Skip = "A dedicated SQL Server usage-verification database is required.";
            }
        }
    }
}
