namespace RestaurantOrdering.Application.Common.Interfaces;

public interface ITranslationJobProcessor
{
    Task<TranslationJobProcessResult?> ProcessNextQueuedJobAsync(CancellationToken cancellationToken);

    Task<TranslationJobProcessResult> ProcessJobAsync(Guid jobId, CancellationToken cancellationToken);

    Task<TranslationJobProcessResult> ProcessClaimedJobAsync(
        Guid jobId,
        string workerId,
        CancellationToken cancellationToken,
        DateTime? expectedClaimedAt = null);
}

public sealed record TranslationJobProcessResult(
    Guid JobId,
    string Outcome,
    string? ErrorMessage = null);
