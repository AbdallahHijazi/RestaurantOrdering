using System.Text.RegularExpressions;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Translation;

public sealed class AiTranslationPricingOptions
{
    public const string SectionName = "TranslationProvider:UsagePricing";
    public AiTranslationPrice[] Prices { get; set; } = [];

    internal bool IsValid() =>
        Prices.All(price => price.IsValid()) &&
        Prices.GroupBy(price => (price.Provider, price.Model, price.ServiceTier, price.EffectiveFrom)).All(group => group.Count() == 1) &&
        Prices.GroupBy(price => (price.Provider, price.Model, price.ServiceTier, price.Version)).All(group => group.Count() == 1);

    internal void Price(AiUsageOperation operation)
    {
        var price = Find(operation.Provider, operation.ReportedModel ?? operation.RequestedModel,
            operation.ServiceTier, operation.RequestedAt);
        if (price is null)
        {
            return;
        }

        price.Apply(operation);
    }

    internal AiTranslationPrice? Find(string provider, string model, string? tier, DateTime at) =>
        Prices.Where(row => row.Provider == provider && row.Model == model &&
                row.ServiceTier == tier && row.EffectiveFrom.UtcDateTime <= at)
            .OrderByDescending(row => row.EffectiveFrom).FirstOrDefault();
}

public sealed class AiTranslationPrice
{
    internal void Apply(AiUsageOperation operation)
    {
        var price = this;
        operation.PricingVersion = price.Version;
        operation.Currency = price.Currency;
        operation.InputPerMillion = price.InputPerMillion;
        operation.CachedInputPerMillion = price.CachedInputPerMillion;
        operation.OutputPerMillion = price.OutputPerMillion;
        operation.CacheWrite30MinutePerMillion = price.CacheWrite30MinutePerMillion;
        operation.CacheWrite12HourPerMillion = price.CacheWrite12HourPerMillion;
        operation.EstimatedCost = price.Estimate(operation);
    }
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string? ServiceTier { get; set; }
    public string Version { get; set; } = string.Empty;
    public DateTimeOffset EffectiveFrom { get; set; }
    public string Currency { get; set; } = string.Empty;
    public decimal? InputPerMillion { get; set; }
    public decimal? CachedInputPerMillion { get; set; }
    public decimal? OutputPerMillion { get; set; }
    public decimal? CacheWrite30MinutePerMillion { get; set; }
    public decimal? CacheWrite12HourPerMillion { get; set; }

    internal bool IsValid() => Provider == TranslationProviderNames.OpenAi &&
        OpenAiUsageMetadata.Identifier(Model) is not null &&
        (ServiceTier is null || OpenAiUsageMetadata.IsKnownTier(ServiceTier)) &&
        !string.IsNullOrEmpty(Version) && !string.IsNullOrEmpty(Currency) &&
        EffectiveFrom != default && Regex.IsMatch(Version, @"\A[A-Za-z0-9._-]{1,64}\z") &&
        Regex.IsMatch(Currency, @"\A[A-Z]{3}\z") && InputPerMillion.HasValue && OutputPerMillion.HasValue &&
        new[] { InputPerMillion, CachedInputPerMillion, OutputPerMillion, CacheWrite30MinutePerMillion,
            CacheWrite12HourPerMillion }.All(rate => rate is null || rate is >= 0 and <= 1000000 &&
                decimal.Round(rate.Value, 8) == rate);

    internal decimal? Estimate(AiUsageOperation operation)
    {
        if (operation.UsageStatus != AiUsageStatus.ProviderReported ||
            operation.InputTokens is not { } input || operation.OutputTokens is not { } output)
        {
            return null;
        }

        var cached = operation.CachedInputTokens;
        var writes = operation.CacheWriteTokens;
        if ((input > 0 && cached is null && CachedInputPerMillion != InputPerMillion) ||
            (input > 0 && writes is null && (CacheWrite30MinutePerMillion.HasValue || CacheWrite12HourPerMillion.HasValue)))
        {
            return null;
        }

        var positiveWrites = writes.GetValueOrDefault();
        var shortWrites = operation.CacheWrite30MinuteTokens;
        var longWrites = operation.CacheWrite12HourTokens;
        decimal writeCost = 0;
        if (positiveWrites > 0)
        {
            if (shortWrites.HasValue && longWrites.HasValue)
            {
                if ((shortWrites > 0 && !CacheWrite30MinutePerMillion.HasValue) ||
                    (longWrites > 0 && !CacheWrite12HourPerMillion.HasValue))
                {
                    return null;
                }
                writeCost = shortWrites.Value * CacheWrite30MinutePerMillion.GetValueOrDefault() +
                    longWrites.Value * CacheWrite12HourPerMillion.GetValueOrDefault();
            }
            else if (CacheWrite30MinutePerMillion is { } rate && rate == CacheWrite12HourPerMillion)
            {
                writeCost = positiveWrites * rate;
            }
            else
            {
                return null;
            }
        }

        if (cached > 0 && !CachedInputPerMillion.HasValue)
        {
            return null;
        }

        var uncached = input - cached.GetValueOrDefault() - positiveWrites;
        var total = uncached * InputPerMillion!.Value + cached.GetValueOrDefault() * CachedInputPerMillion.GetValueOrDefault() +
            output * OutputPerMillion!.Value + writeCost;
        return decimal.Round(total / 1_000_000m, 12, MidpointRounding.ToEven);
    }
}
