using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Infrastructure.Translation;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class TranslationProviderStartupValidationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenAiSelectionAndPublicationGateAreExplicit(bool publicationEnabled)
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(
            useFakeTranslationProvider: false,
            configure: config =>
            {
                config["TranslationProvider:Provider"] = TranslationProviderNames.OpenAi;
                config["TranslationProvider:OpenAI:Model"] = "test-model";
                config["TranslationProvider:OpenAI:ApiKey"] = "test-only";
                config["TranslationProvider:EnableValidatedAutoPublish"] = publicationEnabled.ToString();
            });
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITranslationProvider>().Should().BeOfType<OpenAiTranslationProvider>();
        scope.ServiceProvider.GetRequiredService<TranslationPublicationPolicy>().Enabled.Should().Be(publicationEnabled);
    }

    [Fact]
    public void OpenAiWithoutCredentialsFailsStartupWhenSelected()
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(
            useFakeTranslationProvider: false,
            configure: config =>
            {
                config["TranslationProvider:Provider"] = TranslationProviderNames.OpenAi;
                config["TranslationProvider:OpenAI:Model"] = "test-model";
                config["TranslationProvider:OpenAI:ApiKey"] = string.Empty;
            });

        Action start = () => factory.CreateClient();
        start.Should().Throw<OptionsValidationException>().WithMessage("*server-side API key*");
    }
    [Fact]
    public void DefaultProvider_ResolvesNoOpTranslationProvider()
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(useFakeTranslationProvider: false);

        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<ITranslationProvider>();

        provider.Should().BeOfType<NoOpTranslationProvider>();
    }

    [Fact]
    public void AzureTranslatorProvider_IsSelectedWhenConfigured()
    {
        using var factory = TestWebApplicationFactory.CreateWithAzureTranslator(
            new StubHttpMessageHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)));

        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<ITranslationProvider>();

        provider.Should().BeOfType<AzureTranslatorProvider>();
    }

    [Fact]
    public void Startup_WithAzureEnabledAndMissingSubscriptionKey_FailsFast()
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(
            useFakeTranslationProvider: false,
            configure: config =>
            {
                config["TranslationProvider:Provider"] = TranslationProviderNames.AzureTranslator;
                config["TranslationProvider:AzureTranslator:Endpoint"] = "https://fake-translator.test";
                config["TranslationProvider:AzureTranslator:SubscriptionKey"] = string.Empty;
                config["TranslationProvider:AzureTranslator:TimeoutSeconds"] = "30";
            });

        Action act = () => factory.CreateClient();

        act.Should()
            .Throw<OptionsValidationException>()
            .WithMessage("*SubscriptionKey*");
    }

    [Fact]
    public void Startup_WithAzureEnabledAndMissingEndpoint_FailsFast()
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(
            useFakeTranslationProvider: false,
            configure: config =>
            {
                config["TranslationProvider:Provider"] = TranslationProviderNames.AzureTranslator;
                config["TranslationProvider:AzureTranslator:Endpoint"] = string.Empty;
                config["TranslationProvider:AzureTranslator:SubscriptionKey"] = "test-subscription-key-not-a-secret";
                config["TranslationProvider:AzureTranslator:TimeoutSeconds"] = "30";
            });

        Action act = () => factory.CreateClient();

        act.Should()
            .Throw<OptionsValidationException>()
            .WithMessage("*Endpoint*");
    }

    [Fact]
    public void Startup_WithAzureEnabledAndNonPositiveTimeout_FailsFast()
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(
            useFakeTranslationProvider: false,
            configure: config =>
            {
                config["TranslationProvider:Provider"] = TranslationProviderNames.AzureTranslator;
                config["TranslationProvider:AzureTranslator:Endpoint"] = "https://fake-translator.test";
                config["TranslationProvider:AzureTranslator:SubscriptionKey"] = "test-subscription-key-not-a-secret";
                config["TranslationProvider:AzureTranslator:TimeoutSeconds"] = "0";
            });

        Action act = () => factory.CreateClient();

        act.Should()
            .Throw<OptionsValidationException>()
            .WithMessage("*TimeoutSeconds*");
    }

    [Fact]
    public void Startup_WithAzureEnabledAndTimeoutGreaterThanOrEqualLease_FailsFast()
    {
        using var factory = TestWebApplicationFactory.CreateForProviderSelection(
            useFakeTranslationProvider: false,
            configure: config =>
            {
                config["TranslationProvider:Provider"] = TranslationProviderNames.AzureTranslator;
                config["TranslationProvider:AzureTranslator:Endpoint"] = "https://fake-translator.test";
                config["TranslationProvider:AzureTranslator:SubscriptionKey"] = "test-subscription-key-not-a-secret";
                config["TranslationProvider:AzureTranslator:TimeoutSeconds"] = "120";
                config["TranslationWorker:LeaseDurationSeconds"] = "120";
            });

        Action act = () => factory.CreateClient();

        act.Should()
            .Throw<OptionsValidationException>()
            .WithMessage("*TimeoutSeconds must be less than TranslationWorker:LeaseDurationSeconds*");
    }
}
