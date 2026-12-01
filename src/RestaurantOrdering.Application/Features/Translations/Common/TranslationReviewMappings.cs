using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal static class TranslationReviewMappings
{
    public static TranslationReviewDto ToDto(TranslationReviewSnapshot snapshot) =>
        new()
        {
            IsJobOnly = snapshot.IsJobOnly,
            State = GetState(snapshot),
            PublicationStatus = GetPublicationStatus(snapshot),
            PublishedSourceVersion = snapshot.PublishedSourceVersion,
            PublishedSource = snapshot.PublishedSource?.ToString(),
            HumanApproved = snapshot.HumanApproved,
            IsProtected = IsProtected(snapshot),
            CanStartDraft = CanStartDraft(snapshot),
            RequiresApprovalGuard = RequiresApprovalGuard(snapshot),
            ReasonCode = GetReasonCode(snapshot),
            TranslationId = snapshot.TranslationId,
            EntityType = snapshot.EntityType.ToString(),
            EntityId = snapshot.EntityId,
            EntityDisplayName = snapshot.EntityDisplayName,
            Locale = snapshot.LocaleCode,
            DraftStatus = snapshot.DraftStatus?.ToString(),
            DraftSource = snapshot.DraftSource == TranslationSource.ManualOverride
                ? nameof(TranslationSource.Manual) : snapshot.DraftSource?.ToString(),
            DraftName = snapshot.DraftName,
            DraftDescription = snapshot.DraftDescription,
            DraftAddress = snapshot.DraftAddress,
            PublishedName = snapshot.PublishedName,
            PublishedDescription = snapshot.PublishedDescription,
            PublishedAddress = snapshot.PublishedAddress,
            DraftSourceVersion = snapshot.DraftSourceVersion,
            CurrentContentVersion = snapshot.ContentVersion,
            IsStale = IsStale(snapshot),
            CanApprove = CanApprove(snapshot),
            CanRetry = CanRetry(snapshot),
            UpdatedAt = snapshot.UpdatedAt
        };

    private static string GetPublicationStatus(TranslationReviewSnapshot snapshot) =>
        string.IsNullOrWhiteSpace(snapshot.PublishedName) || snapshot.PublishedSourceVersion is null
            ? "Unpublished"
            : snapshot.PublishedSourceVersion != snapshot.ContentVersion ? "Outdated"
            : snapshot.LocaleAvailable ? "Current" : "Unavailable";

    private static bool IsProtected(TranslationReviewSnapshot snapshot) =>
        snapshot.HumanApproved || snapshot.PublishedSource is TranslationSource.Original or TranslationSource.Manual ||
        TranslationPublicationPolicy.IsManualDraftSource(snapshot.DraftSource);

    private static string GetState(TranslationReviewSnapshot snapshot) => snapshot.DraftStatus switch
    {
        TranslationStatus.Pending => "Processing",
        TranslationStatus.Failed when TranslationReason.IsBlocked(snapshot.ProcessingReason) => "ValidationBlocked",
        TranslationStatus.Failed => "Failed",
        _ when IsStale(snapshot) => "Outdated",
        TranslationStatus.NeedsReview => "NeedsReview",
        _ when GetPublicationStatus(snapshot) == "Outdated" => "Outdated",
        _ when IsProtected(snapshot) => "ProtectedManual",
        _ when GetPublicationStatus(snapshot) == "Current" => "Published",
        _ => "Unpublished"
    };

    private static string? GetReasonCode(TranslationReviewSnapshot snapshot) =>
        GetSafeReasonCode(snapshot.ProcessingReason, snapshot.DraftStatus == TranslationStatus.Failed);

    internal static string? GetSafeReasonCode(string? reason, bool failed)
    {
        if (TranslationReason.IsBlocked(reason))
        {
            return reason;
        }

        return failed
            ? reason switch
            {
                "PROVIDER_TIMEOUT" or "PROVIDER_THROTTLED" or "PROVIDER_UNAUTHORIZED" or "PROVIDER_NETWORK_ERROR" or
                    "PROVIDER_NOT_CONFIGURED" or "PROVIDER_QUOTA" or "PROVIDER_INPUT_LIMIT" => reason,
                _ => TranslationReason.ProviderFailure
            }
            : TranslationReason.ReviewCode(reason);
    }

    internal static bool IsStale(TranslationReviewSnapshot snapshot) =>
        snapshot.DraftStatus is not null
        && snapshot.DraftSourceVersion.HasValue
        && snapshot.DraftSourceVersion.Value != snapshot.ContentVersion;

    internal static bool CanApprove(TranslationReviewSnapshot snapshot) =>
        !IsStale(snapshot)
        && (!RequiresApprovalGuard(snapshot) || (snapshot.LocaleAvailable && !snapshot.IsPrimaryLocale &&
            snapshot.DraftSourceVersion == snapshot.ContentVersion))
        && snapshot.DraftStatus == TranslationStatus.NeedsReview
        && !string.IsNullOrWhiteSpace(snapshot.DraftName);

    internal static bool CanStartDraft(TranslationReviewSnapshot snapshot) =>
        !snapshot.IsJobOnly && !snapshot.IsPrimaryLocale && snapshot.LocaleAvailable &&
        snapshot.DraftStatus is null && snapshot.PublishedSourceVersion == snapshot.ContentVersion &&
        snapshot.UpdatedAt.HasValue && !string.IsNullOrWhiteSpace(snapshot.PublishedName);

    internal static bool RequiresApprovalGuard(TranslationReviewSnapshot snapshot) =>
        snapshot.DraftSource == TranslationSource.ManualOverride ||
        snapshot.EntityType == TranslatableEntityType.MenuItemSize;

    internal static bool CanRetry(TranslationReviewSnapshot snapshot) =>
        (!snapshot.IsJobOnly && snapshot.DraftStatus == TranslationStatus.Failed)
        || snapshot.HasFailedJobForCurrentVersion;
}
