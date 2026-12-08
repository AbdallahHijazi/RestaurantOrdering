using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Infrastructure.Authentication;
using RestaurantOrdering.Infrastructure.Files;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.Persistence.Seed;
using RestaurantOrdering.Infrastructure.Services;
using RestaurantOrdering.Infrastructure.Translation;

namespace RestaurantOrdering.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")));
        services.AddScoped<IApplicationDbContext>(provider =>
            provider.GetRequiredService<ApplicationDbContext>());

        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<ApplicationDbContext>();

        services.AddScoped<RestaurantOrdering.Infrastructure.Commercial.CommercialService>();
        services.AddScoped<SupportService>();
        services.AddScoped<RestaurantDomains>();
        services.AddHttpClient("domain-resolver", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = 64 * 1024;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<RestaurantOrdering.Infrastructure.Commercial.CommercialAccess>();
        services.AddScoped<ICommercialAccess>(provider =>
            provider.GetRequiredService<RestaurantOrdering.Infrastructure.Commercial.CommercialAccess>());

        services.AddScoped<IUserAuthenticationService, UserAuthenticationService>();
        services.AddScoped<IRestaurantOwnerRegistrationService, RestaurantOwnerRegistrationService>();
        services.AddScoped<IRestaurantUserManagementService, RestaurantUserManagementService>();
        services.AddScoped<IUserDashboardAccessReader, UserDashboardAccessReader>();
        services.AddScoped<IRestaurantPermissionService, RestaurantPermissionService>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();

        services.AddScoped<IDateTimeService, DateTimeService>();
        services.AddScoped<IFileStorageService>(provider =>
            new LocalFileStorageService(
                provider.GetRequiredService<IOptions<FileStorageOptions>>(),
                contentRootPath));
        services.AddScoped<DevelopmentDataSeeder>();
        services.AddScoped<ApplicationRoleInitializer>();

        services.AddOptions<FileStorageOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection(FileStorageOptions.SectionName);
                options.RootPath = section["RootPath"] ?? string.Empty;
                options.PublicBasePath = section["PublicBasePath"] ?? string.Empty;
                options.ValidateImageHeaders = section.GetValue<bool>("ValidateImageHeaders");
                options.MaxFileSizeBytes = long.TryParse(section["MaxFileSizeBytes"], out var maxFileSizeBytes)
                    ? maxFileSizeBytes
                    : 0;
                options.AllowedContentTypes = section
                    .GetSection(nameof(FileStorageOptions.AllowedContentTypes))
                    .GetChildren()
                    .Select(item => item.Value)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value!)
                    .ToArray();
                options.AllowedExtensions = section
                    .GetSection(nameof(FileStorageOptions.AllowedExtensions))
                    .GetChildren()
                    .Select(item => item.Value)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value!)
                    .ToArray();
            })
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.RootPath),
                "FileStorage:RootPath is required.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.PublicBasePath),
                "FileStorage:PublicBasePath is required.")
            .Validate(
                options => options.MaxFileSizeBytes > 0,
                "FileStorage:MaxFileSizeBytes must be greater than zero.")
            .Validate(
                options => options.AllowedContentTypes is { Length: > 0 },
                "FileStorage:AllowedContentTypes must contain at least one value.")
            .Validate(
                options => options.AllowedExtensions is { Length: > 0 },
                "FileStorage:AllowedExtensions must contain at least one value.")
            .ValidateOnStart();

        services.AddOptions<JwtOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection(JwtOptions.SectionName);
                options.Issuer = section[nameof(JwtOptions.Issuer)] ?? string.Empty;
                options.Audience = section[nameof(JwtOptions.Audience)] ?? string.Empty;
                options.SigningKey = section[nameof(JwtOptions.SigningKey)] ?? string.Empty;
                options.AccessTokenLifetimeMinutes =
                    int.TryParse(section[nameof(JwtOptions.AccessTokenLifetimeMinutes)], out var lifetimeMinutes)
                        ? lifetimeMinutes
                        : 0;
            })
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Issuer),
                "Jwt:Issuer is required.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Audience),
                "Jwt:Audience is required.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.SigningKey),
                "Jwt:SigningKey is required.")
            .Validate(
                options => JwtSigningKeyHelper.TryGetSigningKeyBytes(options.SigningKey, out _),
                "Jwt:SigningKey must be at least 32 bytes.")
            .Validate(
                options => options.AccessTokenLifetimeMinutes > 0 && options.AccessTokenLifetimeMinutes <= 1440,
                "Jwt:AccessTokenLifetimeMinutes must be between 1 and 1440.")
            .ValidateOnStart();

        services.AddOptions<TranslationProviderOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection(TranslationProviderOptions.SectionName);
                options.Provider = section[nameof(TranslationProviderOptions.Provider)]
                    ?? TranslationProviderNames.NoOp;
            })
            .ValidateOnStart();

        services.AddOptions<AzureTranslatorOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection(AzureTranslatorOptions.SectionName);
                options.Endpoint = section[nameof(AzureTranslatorOptions.Endpoint)] ?? string.Empty;
                options.Region = section[nameof(AzureTranslatorOptions.Region)] ?? string.Empty;
                options.TimeoutSeconds = int.TryParse(
                    section[nameof(AzureTranslatorOptions.TimeoutSeconds)],
                    out var timeoutSeconds)
                    ? timeoutSeconds
                    : 30;
                options.SubscriptionKey = configuration["TranslationProvider:AzureTranslator:SubscriptionKey"]
                    ?? string.Empty;
            })
            .ValidateOnStart();

        services.AddOptions<OpenAiTranslationOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection(OpenAiTranslationOptions.SectionName);
                options.ApiKey = section[nameof(OpenAiTranslationOptions.ApiKey)] ?? string.Empty;
                options.Model = section[nameof(OpenAiTranslationOptions.Model)] ?? string.Empty;
                options.TimeoutSeconds = section.GetValue(nameof(OpenAiTranslationOptions.TimeoutSeconds), 45);
                options.MaxOutputTokens = section.GetValue(nameof(OpenAiTranslationOptions.MaxOutputTokens), 1600);
                options.AssessmentMaxOutputTokens = section.GetValue<int?>(nameof(OpenAiTranslationOptions.AssessmentMaxOutputTokens));
            })
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<TranslationProviderOptions>, TranslationProviderOptionsValidator>();
        services.AddSingleton<IValidateOptions<AzureTranslatorOptions>, AzureTranslatorOptionsValidator>();
        services.AddSingleton<IValidateOptions<OpenAiTranslationOptions>, OpenAiTranslationOptionsValidator>();

        services.AddOptions<AiTranslationPricingOptions>()
            .Bind(configuration.GetSection(AiTranslationPricingOptions.SectionName))
            .Validate(options => options.IsValid(), "Translation usage pricing contains an invalid or duplicate price.")
            .ValidateOnStart();
        services.AddScoped<IAiTranslationUsageLedger, AiTranslationUsageLedger>();
        services.AddOptions<AiBudgetOptions>()
            .Bind(configuration.GetSection(AiBudgetOptions.SectionName))
            .Validate(options => options.IsValid(), "AI budget options contain an invalid mode, currency, bound or exchange rate.");
        services.AddScoped<AiBudgetAccounting>();
        services.AddScoped<AiBudgetManagement>();
        services.AddScoped<RestaurantOrdering.Application.Features.Translations.Budgets.IAiOperationsReporting, AiOperationsReporting>();
        services.AddScoped<RestaurantOrdering.Application.Features.Translations.Budgets.IAiBudgetManagement>(
            provider => provider.GetRequiredService<AiBudgetManagement>());
        RegisterTranslationProvider(services);
        services.AddSingleton(provider => new TranslationPublicationPolicy(
            configuration.GetValue<bool>("TranslationProvider:EnableValidatedAutoPublish") &&
            string.Equals(provider.GetRequiredService<IOptions<TranslationProviderOptions>>().Value.Provider,
                TranslationProviderNames.OpenAi, StringComparison.OrdinalIgnoreCase)));

        services.AddOptions<TranslationWorkerOptions>()
            .Configure(options =>
            {
                var section = configuration.GetSection(TranslationWorkerOptions.SectionName);
                options.Enabled = bool.TryParse(section[nameof(TranslationWorkerOptions.Enabled)], out var enabled)
                    && enabled;
                options.PollingIntervalSeconds = int.TryParse(
                    section[nameof(TranslationWorkerOptions.PollingIntervalSeconds)],
                    out var pollingIntervalSeconds)
                    ? pollingIntervalSeconds
                    : 10;
                options.BatchSize = int.TryParse(
                    section[nameof(TranslationWorkerOptions.BatchSize)],
                    out var batchSize)
                    ? batchSize
                    : 10;
                options.LeaseDurationSeconds = int.TryParse(
                    section[nameof(TranslationWorkerOptions.LeaseDurationSeconds)],
                    out var leaseDurationSeconds)
                    ? leaseDurationSeconds
                    : 120;
            })
            .Validate(
                options => options.PollingIntervalSeconds >= 1,
                "TranslationWorker:PollingIntervalSeconds must be at least 1.")
            .Validate(
                options => options.BatchSize >= 1,
                "TranslationWorker:BatchSize must be at least 1.")
            .Validate(
                options => options.LeaseDurationSeconds >= 1,
                "TranslationWorker:LeaseDurationSeconds must be at least 1.")
            .ValidateOnStart();

        services.AddSingleton<ITranslationJobWorkerIdentity, TranslationJobWorkerIdentity>();
        services.AddScoped<ITranslationJobClaimService, TranslationJobClaimService>();
        services.AddSingleton(provider => new LanguagePreparationWorkerAvailability(
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<TranslationWorkerOptions>>().Value.Enabled));
        services.AddScoped<ITranslationJobWorkerExecutor, TranslationJobWorkerExecutor>();
        services.AddHostedService<TranslationJobWorker>();

        return services;
    }

    private static void RegisterTranslationProvider(IServiceCollection services)
    {
        services.AddHttpClient(AzureTranslatorProvider.HttpClientName, (serviceProvider, client) =>
        {
            var azureOptions = serviceProvider.GetRequiredService<IOptions<AzureTranslatorOptions>>().Value;
            client.BaseAddress = new Uri(azureOptions.Endpoint.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(azureOptions.TimeoutSeconds);
        });

        services.AddScoped<NoOpTranslationProvider>();
        services.AddScoped<AzureTranslatorProvider>();
        services.AddHttpClient(OpenAiTranslationProvider.HttpClientName, client =>
        {
            client.BaseAddress = new Uri("https://api.openai.com/");
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<OpenAiTranslationProvider>();
        services.AddScoped<ITranslationProvider>(serviceProvider =>
        {
            var providerOptions = serviceProvider.GetRequiredService<IOptions<TranslationProviderOptions>>().Value;

            if (string.Equals(providerOptions.Provider, TranslationProviderNames.OpenAi, StringComparison.OrdinalIgnoreCase))
            {
                return serviceProvider.GetRequiredService<OpenAiTranslationProvider>();
            }

            return string.Equals(
                providerOptions.Provider,
                TranslationProviderNames.AzureTranslator,
                StringComparison.OrdinalIgnoreCase)
                ? serviceProvider.GetRequiredService<AzureTranslatorProvider>()
                : serviceProvider.GetRequiredService<NoOpTranslationProvider>();
        });
    }
}
