using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal static class TranslationReviewMutations
{
    public static void ApplyManualDraftEdit(
        ResolvedTranslation resolved,
        string name,
        string? description,
        string? address,
        DateTime now,
        bool startFromPublication)
    {
        var translation = resolved.Record ?? throw new InvalidOperationException("A translation record is required.");

        translation.DraftName = name;
        translation.DraftDescription = NormalizeOptional(description);
        if (translation is RestaurantTranslation restaurant)
        {
            restaurant.DraftAddress = NormalizeOptional(address);
        }

        translation.DraftSource = startFromPublication || translation.DraftSource == TranslationSource.ManualOverride
            ? TranslationSource.ManualOverride : TranslationSource.Manual;
        translation.DraftStatus = TranslationStatus.NeedsReview;
        translation.DraftSourceVersion = resolved.ContentVersion;
        translation.DraftLastError = null;
        translation.UpdatedAt = now;
    }

    public static void ApplyApproval(
        ResolvedTranslation resolved,
        Guid approvedByUserId,
        DateTime approvedAt)
    {
        PublishedTranslationWriter.PublishApprovedDraft(
            resolved.Record ?? throw new InvalidOperationException("A translation record is required."), approvedByUserId, approvedAt);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
