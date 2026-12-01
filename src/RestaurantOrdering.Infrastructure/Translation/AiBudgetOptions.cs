using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Translation;

public enum AiBudgetEnforcementMode { Disabled, ObserveOnly, Enforced }
public enum AiBudgetCacheWriteBilling { IncludedInInput = 1, SeparatelyPriced }

public sealed class AiBudgetOptions
{
    public const string SectionName = "TranslationProvider:Budgets";
    public AiBudgetEnforcementMode Mode { get; set; }
    public string? Currency { get; set; }
    public int[]? Thresholds { get; set; }
    public AiBudgetModelBound[] ModelBounds { get; set; } = [];
    public AiBudgetExchangeRate[] ExchangeRates { get; set; } = [];

    internal bool IsValid() => Enum.IsDefined(Mode) && (Currency is null || IsCurrency(Currency)) &&
        WarningThresholds.Distinct().Count() == WarningThresholds.Length && WarningThresholds.All(value => value is >= 1 and <= 100) &&
        ModelBounds.All(row => OpenAiUsageMetadata.Identifier(row.Model) is not null &&
            row.MaximumBillableInputTokens is > 0 and <= 10_000_000 && Enum.IsDefined(row.CacheWriteBilling)) &&
        ModelBounds.GroupBy(row => row.Model, StringComparer.Ordinal).All(group => group.Count() == 1) &&
        ExchangeRates.All(row => IsCurrency(row.FromCurrency) && IsCurrency(row.ToCurrency) && row.FromCurrency != row.ToCurrency &&
            row.EffectiveFrom != default && row.Rate is > 0 and <= 100_000 &&
            decimal.Round(row.Rate, 10) == row.Rate && OpenAiUsageMetadata.Identifier(row.Version) is not null &&
            row.Version.Length <= 64) &&
        ExchangeRates.GroupBy(row => (row.FromCurrency, row.ToCurrency, row.EffectiveFrom)).All(group => group.Count() == 1) &&
        ExchangeRates.GroupBy(row => (row.FromCurrency, row.ToCurrency, row.Version)).All(group => group.Count() == 1);

    internal int[] WarningThresholds => Thresholds ?? [70, 85, 100];

    internal static bool IsCurrency(string? value) => value is { Length: 3 } && value.All(letter => letter is >= 'A' and <= 'Z');

    internal (string Version, decimal Rate)? Exchange(string? from, string to, DateTime at)
    {
        if (from is null || !IsCurrency(to))
        {
            return null;
        }

        if (from == to)
        {
            return ("identity", 1m);
        }

        var rate = ExchangeRates.Where(row => row.FromCurrency == from && row.ToCurrency == to && row.EffectiveFrom.UtcDateTime <= at)
            .OrderByDescending(row => row.EffectiveFrom).FirstOrDefault();
        return rate is null ? null : (rate.Version, rate.Rate);
    }
}

public sealed class AiBudgetModelBound
{
    public string Model { get; set; } = string.Empty;
    public int MaximumBillableInputTokens { get; set; }
    public AiBudgetCacheWriteBilling CacheWriteBilling { get; set; }
}

public sealed class AiBudgetExchangeRate
{
    public string FromCurrency { get; set; } = string.Empty;
    public string ToCurrency { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public DateTimeOffset EffectiveFrom { get; set; }
    public decimal Rate { get; set; }
}

public sealed record AiBudgetDispatchRequest(int MaximumOutputTokens, string ServiceTier, int PayloadBytes);
public enum AiBudgetDispatchDecision { Unavailable, Authorized, Deferred }

internal static class AiBudgetMath
{
    internal const decimal MaxAmount = 999_999_999_999.999999999999m;
    internal static DateOnly Month(DateTime utcNow) => new(utcNow.Year, utcNow.Month, 1);
    internal static DateTime Start(DateOnly period) => period.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    internal static decimal? Convert(decimal amount, decimal rate)
    {
        var value = amount * rate;
        return value <= MaxAmount
            ? decimal.Round(value, 12, MidpointRounding.ToPositiveInfinity) : null;
    }

    internal static void SetHold(AiBudgetReservation reservation, AiTranslationPrice price, int input, int output,
        (string Version, decimal Rate) fx)
    {
        var maxInputRate = new[] { price.InputPerMillion, price.CachedInputPerMillion,
            price.CacheWrite30MinutePerMillion, price.CacheWrite12HourPerMillion }.Max()!.Value;
        var upperAmount = (input * maxInputRate + output * price.OutputPerMillion!.Value) / 1_000_000m;
        reservation.ReservedAmount = Convert(upperAmount, fx.Rate);
        reservation.ReservedTokens = (long)input + output;
        reservation.PriceVersion = price.Version;
        reservation.PriceModel = price.Model;
        reservation.PriceTier = price.ServiceTier;
        reservation.PriceCurrency = price.Currency;
        reservation.InputRate = price.InputPerMillion;
        reservation.CachedRate = price.CachedInputPerMillion;
        reservation.OutputRate = price.OutputPerMillion;
        reservation.Write30MinuteRate = price.CacheWrite30MinutePerMillion;
        reservation.Write12HourRate = price.CacheWrite12HourPerMillion;
        reservation.ReservedFxVersion = fx.Version;
        reservation.ReservedFxRate = fx.Rate;
    }
}
