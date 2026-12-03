using System.Text.Json;
using System.Text.RegularExpressions;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Translation;

public sealed record OpenAiUsageMetadata(
    string? RequestId, string? ResponseId, string? Model, string? ServiceTier,
    int? Input, int? Output, int? Total, int? CachedInput, int? CacheWrite,
    int? CacheWrite30Minute, int? CacheWrite12Hour, int? Reasoning, bool PricingIdentityInvalid = false)
{
    internal static OpenAiUsageMetadata Read(JsonElement body, string? requestId)
    {
        var usage = Child(body, "usage");
        var input = Child(usage, "input_tokens_details");
        var writes = Child(input, "cache_write_tokens_details");
        var model = Identifier(String(body, "model"));
        var tier = String(body, "service_tier") is { } value && IsKnownTier(value) ? value : null;
        return new(Identifier(requestId, "req_"), Identifier(String(body, "id"), "resp_"),
            model, tier,
            Count(usage, "input_tokens"), Count(usage, "output_tokens"), Count(usage, "total_tokens"),
            Count(input, "cached_tokens"), Count(input, "cache_write_tokens"), Count(writes, "ttl_30m_tokens"),
            Count(writes, "ttl_12h_tokens"), Count(Child(usage, "output_tokens_details"), "reasoning_tokens"),
            (model is null && Present(body, "model")) || (tier is null && Present(body, "service_tier")));
    }

    internal void Apply(AiUsageOperation operation)
    {
        operation.ProviderRequestId = RequestId;
        operation.ProviderResponseId = ResponseId;
        operation.ReportedModel = Model;
        operation.ServiceTier = ServiceTier;
        operation.InputTokens = Input;
        operation.OutputTokens = Output;
        operation.TotalTokens = Total;
        operation.CachedInputTokens = CachedInput;
        operation.CacheWriteTokens = CacheWrite;
        operation.CacheWrite30MinuteTokens = CacheWrite30Minute;
        operation.CacheWrite12HourTokens = CacheWrite12Hour;
        operation.ReasoningOutputTokens = Reasoning;
        operation.UsageStatus = Input.HasValue && Output.HasValue && Total.HasValue &&
            (long)Input.Value + Output.Value == Total && (long)CachedInput.GetValueOrDefault() + CacheWrite.GetValueOrDefault() <= Input &&
            Reasoning.GetValueOrDefault() <= Output &&
            (long)CacheWrite30Minute.GetValueOrDefault() + CacheWrite12Hour.GetValueOrDefault() <= CacheWrite.GetValueOrDefault() &&
            (!CacheWrite30Minute.HasValue || !CacheWrite12Hour.HasValue || (long)CacheWrite30Minute.Value + CacheWrite12Hour.Value == CacheWrite)
            ? AiUsageStatus.ProviderReported
            : new[] { Input, Output, Total, CachedInput, CacheWrite, CacheWrite30Minute, CacheWrite12Hour, Reasoning }.Any(value => value.HasValue)
                ? AiUsageStatus.PartialProviderReport : AiUsageStatus.Unknown;
    }

    internal static string? Identifier(string? value, string prefix = "") =>
        value is { Length: > 0 and <= 128 } && value.StartsWith(prefix, StringComparison.Ordinal) &&
        Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9._:-]*\z") ? value : null;

    internal static bool IsKnownTier(string value) => value is "default" or "priority" or "flex" or "scale" or "auto" or "fast";

    private static JsonElement Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;

    private static bool Present(JsonElement parent, string name) =>
        Child(parent, name).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);

    private static int? Count(JsonElement parent, string name) =>
        Child(parent, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var count) && count >= 0 ? count : null;

    private static string? String(JsonElement parent, string name) =>
        Child(parent, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
