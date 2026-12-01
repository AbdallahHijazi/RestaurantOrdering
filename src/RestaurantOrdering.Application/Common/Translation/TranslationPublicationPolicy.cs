using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

public sealed record TranslationPublicationPolicy(bool Enabled)
{
    internal bool AllowsAutomaticPublication(TranslationJob job, TranslationMode? mode) =>
        Enabled && job.Status == TranslationJobStatus.Running && job.WorkerId is not null &&
        mode == TranslationMode.ValidatedAutoPublish;

    public static bool HasProtectedPublication(ITranslationRecord record) =>
        record.PublishedSource is TranslationSource.Manual or TranslationSource.Original ||
        record.ApprovedByUserId.HasValue;

    public static bool HasCurrentPublication(ITranslationRecord record, int sourceVersion) =>
        record.PublishedSourceVersion == sourceVersion && !string.IsNullOrWhiteSpace(record.Name);

    internal static bool HasProtectedDraft(ITranslationRecord record) =>
        IsManualDraftSource(record.DraftSource);

    internal static bool IsManualDraftSource(TranslationSource? source) =>
        source is TranslationSource.Manual or TranslationSource.ManualOverride;
}
