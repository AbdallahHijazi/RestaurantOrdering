using RestaurantOrdering.Application.Common.Exceptions;
using FluentValidation;
using FluentValidation.Results;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal static class TranslationReviewValidation
{
    public static void EnsureDraftExists(ResolvedTranslation resolved)
    {
        if (!HasDraft(resolved))
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("draft", "No draft translation is available for review.")
            });
        }
    }

    public static void EnsureNotStale(ResolvedTranslation resolved)
    {
        if (IsStale(resolved))
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure(
                    "draftSourceVersion",
                    "The draft is stale because the source content version has changed. Retry translation before editing or approving.")
            });
        }
    }

    public static void EnsureApprovable(
        ResolvedTranslation resolved, DateTime? expectedUpdatedAt = null, int? expectedSourceVersion = null,
        bool guardSourceSnapshot = false)
    {
        var size = resolved.Kind == TranslationReviewKind.MenuItemSize;
        if (!size)
        {
            EnsureDraftExists(resolved);
        }
        if (!guardSourceSnapshot)
        {
            EnsureNotStale(resolved);
        }
        var snapshot = resolved.ToSnapshot(hasFailedJobForCurrentVersion: false);
        if ((TranslationReviewMappings.RequiresApprovalGuard(snapshot) &&
                (!expectedSourceVersion.HasValue || !expectedUpdatedAt.HasValue ||
                 snapshot.DraftSourceVersion != resolved.ContentVersion)) ||
            (expectedSourceVersion.HasValue && resolved.ContentVersion != expectedSourceVersion) ||
            (expectedUpdatedAt.HasValue && snapshot.UpdatedAt != expectedUpdatedAt))
        {
            throw new ConflictException("The selected draft changed. Reload it before approving.");
        }
        if (size)
        {
            EnsureDraftExists(resolved);
        }
        if (guardSourceSnapshot)
        {
            EnsureNotStale(resolved);
        }

        if (resolved.Record?.DraftStatus != TranslationStatus.NeedsReview)
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("draftStatus", "Only drafts with NeedsReview status can be approved.")
            });
        }

        var draftName = resolved.Record?.DraftName;

        if (string.IsNullOrWhiteSpace(draftName))
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("draftName", "Draft name is required before approval.")
            });
        }
    }

    internal static async Task EnsureTargetAvailableAsync(
        IApplicationDbContext context, ResolvedTranslation resolved, CancellationToken cancellationToken,
        string? expectedSourceLocale = null)
    {
        var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(
            context, resolved.RestaurantId, cancellationToken);
        var sourceLocale = resolved.SizeSourceLocale ?? locales.Primary;
        if ((expectedSourceLocale is not null && expectedSourceLocale != sourceLocale) ||
            resolved.LocaleCode == locales.Primary || resolved.LocaleCode == sourceLocale ||
            !locales.Enabled.Contains(resolved.LocaleCode))
        {
            throw new ConflictException("This translation is no longer for an enabled target language.");
        }
    }

    public static void EnsureRetryAllowed(ResolvedTranslation resolved, bool hasFailedJob)
    {
        if (resolved.Job?.Status == TranslationJobStatus.Failed)
        {
            return;
        }

        var draftStatus = resolved.Record?.DraftStatus;

        if (draftStatus != TranslationStatus.Failed && !hasFailedJob)
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure(
                    "retry",
                    "Retry is only allowed when the draft failed or a translation job failed for the current content version.")
            });
        }
    }

    private static bool HasDraft(ResolvedTranslation resolved) => resolved.Record?.DraftStatus is not null;

    private static bool IsStale(ResolvedTranslation resolved)
    {
        var draftSourceVersion = resolved.Record?.DraftSourceVersion;

        return draftSourceVersion.HasValue && draftSourceVersion.Value != resolved.ContentVersion;
    }
}
