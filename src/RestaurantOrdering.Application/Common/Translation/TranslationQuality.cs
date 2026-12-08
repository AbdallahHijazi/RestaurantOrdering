using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

public static partial class TranslationQuality
{
    public static bool ValidLocale(string locale) => locale is { Length: > 0 and <= 20 } && LocalePattern().IsMatch(locale);

    public static string? BlockingReason(
        TranslatableEntityType entityType, TranslationFields source, TranslationProviderResult result, bool generative)
    {
        var output = result.TranslatedFields;
        if (output is null || result.FailedFieldKeys.Count != 0 ||
            !ValidField(output.Name, 150, required: true) ||
            !ValidField(output.Description, 500, required: Present(source.Description)) ||
            (entityType == TranslatableEntityType.MenuItemSize && Present(output.Description)) ||
            (entityType == TranslatableEntityType.Restaurant
                ? !ValidField(output.Address, 300, required: Present(source.Address))
                : Present(output.Address)))
        {
            return TranslationReason.OutputInvalid;
        }

        if (new[] { output.Name, output.Description, output.Address }.Any(UnsafeText))
        {
            return TranslationReason.UnsafeText;
        }

        if (!generative && entityType != TranslatableEntityType.MenuItemSize)
        {
            return null;
        }

        if (Present(source.Description) != Present(output.Description) ||
            Present(source.Address) != Present(output.Address))
        {
            return TranslationReason.OutputInvalid;
        }

        return CompareValues(source.Name, output.Name) ??
            CompareValues(source.Description, output.Description) ??
            CompareValues(source.Address, output.Address);
    }

    internal static string? ReviewReason(TranslationFields source, TranslationFields output, TranslationAssessment? assessment)
    {
        if (assessment?.Outcome == TranslationAssessmentOutcome.FoodSafetyRisk ||
            new[] { source.Name, source.Description, output.Name, output.Description }
                .Any(value => value is not null && FoodSafetyPattern().IsMatch(value.Normalize(NormalizationForm.FormKC))))
        {
            return TranslationReason.FoodSafety;
        }

        return assessment?.Outcome switch
        {
            TranslationAssessmentOutcome.MeaningChanged => TranslationReason.MeaningChanged,
            TranslationAssessmentOutcome.NeedsReview => TranslationReason.Uncertain,
            TranslationAssessmentOutcome.Verified when
                (!assessment.KeepSourceName && Echo(source.Name, output.Name)) ||
                Echo(source.Description, output.Description) || Echo(source.Address, output.Address)
                => TranslationReason.SourceUnchanged,
            TranslationAssessmentOutcome.Verified => null,
            _ => TranslationReason.AssessmentUnavailable
        };
    }

    private static string? CompareValues(string? original, string? translated)
    {
        var left = NormalizeNumbers(original);
        var right = NormalizeNumbers(translated);
        if (!Numbers().Matches(left).Select(match => match.Value).Order(StringComparer.Ordinal)
            .SequenceEqual(Numbers().Matches(right).Select(match => match.Value).Order(StringComparer.Ordinal)))
        {
            return TranslationReason.NumericMismatch;
        }

        return Measurements(left).SequenceEqual(Measurements(right), StringComparer.Ordinal)
            ? null
            : TranslationReason.MeasurementMismatch;
    }

    private static IEnumerable<string> Measurements(string value) =>
        MeasurementPattern().Matches(value)
            .Select(match => $"{match.Groups[1].Value}:{Units[match.Groups[2].Value.ToLowerInvariant()]}")
            .Order(StringComparer.Ordinal);

    private static string NormalizeNumbers(string? value)
    {
        var normalized = (value ?? string.Empty).Normalize(NormalizationForm.FormKC);
        var result = new StringBuilder(normalized.Length);
        foreach (var current in normalized)
        {
            var digit = CharUnicodeInfo.GetDecimalDigitValue(current);
            result.Append(digit >= 0 ? (char)('0' + digit) : current switch
            {
                '\u066B' => '.',
                '\u066C' => ',',
                '\u2212' => '-',
                '\u066A' => '%',
                _ => current
            });
        }

        return UnambiguousDecimalComma().Replace(result.ToString(), ".");
    }

    private static bool UnsafeText(string? value)
    {
        if (value is null)
        {
            return false;
        }

        var normalized = WebUtility.HtmlDecode(WebUtility.HtmlDecode(value)).Normalize(NormalizationForm.FormKC);
        return normalized.Any(character => character is '<' or '>' or '\uFFFD' ||
            character is >= '\u202A' and <= '\u202E' ||
            character is >= '\u2066' and <= '\u2069' ||
            (char.IsControl(character) && character is not ('\n' or '\r' or '\t')));
    }

    private static bool Echo(string? source, string? output) =>
        Present(source) && Present(output) &&
        string.Equals(source!.Trim().Normalize(NormalizationForm.FormKC),
            output!.Trim().Normalize(NormalizationForm.FormKC), StringComparison.OrdinalIgnoreCase);

    private static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);

    private static bool ValidField(string? value, int limit, bool required) =>
        (value?.Length ?? 0) <= limit + 24 && (Present(value) ? value!.Trim().Length <= limit : !required);

    private static readonly IReadOnlyDictionary<string, string> Units = new Dictionary<string, string>
    {
        ["g"] = "gram", ["gr"] = "gram", ["gram"] = "gram", ["grams"] = "gram",
        ["gramm"] = "gram", ["gramme"] = "gram", ["grammes"] = "gram",
        ["غ"] = "gram", ["غرام"] = "gram", ["جرام"] = "gram",
        ["kg"] = "kilogram", ["كغ"] = "kilogram", ["كيلوغرام"] = "kilogram",
        ["mg"] = "milligram", ["ملغ"] = "milligram",
        ["ml"] = "millilitre", ["مل"] = "millilitre",
        ["l"] = "litre", ["litre"] = "litre", ["litres"] = "litre", ["liter"] = "litre",
        ["liters"] = "litre", ["litern"] = "litre", ["لتر"] = "litre",
        ["oz"] = "ounce", ["lb"] = "pound", ["cm"] = "centimetre", ["mm"] = "millimetre",
        ["%"] = "percent", ["°c"] = "celsius", ["°f"] = "fahrenheit"
    };

    [GeneratedRegex(@"\A[a-z]{2,3}(?:-[a-z0-9]{2,8})*\z", RegexOptions.CultureInvariant)]
    private static partial Regex LocalePattern();

    [GeneratedRegex(@"(?<=[0-9]),(?=[0-9]{1,2}(?![0-9.,]))", RegexOptions.CultureInvariant)]
    private static partial Regex UnambiguousDecimalComma();

    [GeneratedRegex(@"[+\-]?[0-9]+(?:[.,][0-9]+)*|[%$€£¥]", RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"([+\-]?[0-9]+(?:[.,][0-9]+)*)\s*(كيلوغرام|غرام|جرام|ملغ|لتر|كغ|مل|غ|grammes|gramme|grams|gramm|gram|gr|kg|mg|ml|litres|litre|litern|liters|liter|oz|lb|cm|mm|°c|°f|%|l|g)(?![\p{L}\p{M}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MeasurementPattern();

    [GeneratedRegex(@"\b(?:allergen\w*|allerg\w+|gluten[\s-]*free|glutenfrei|sans\s+gluten|glutensiz|nut[\s-]*free|dairy[\s-]*free|lactose[\s-]*free|may contain|vegan\w*|halal|kosher)\b|حساسي[هة]|خالي[هة]?\s+من|خالية\s+من|قد\s+يحتوي|نباتي|حلال", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FoodSafetyPattern();
}
