using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Common.Translation;

public static class TranslationJobFailure
{
    public static void Apply(
        TranslationJob job, DateTime now, string message, bool retryable = true, TimeSpan? retryAfter = null)
    {
        job.AttemptCount++;
        job.LastError = message;
        TranslationJobLease.Clear(job);

        if (!retryable || job.AttemptCount >= job.MaxAttempts)
        {
            job.Status = TranslationJobStatus.Failed;
            job.CompletedAt = now;
            job.NextAttemptAt = null;
            return;
        }

        var delay = TimeSpan.FromMinutes(Math.Min(15, 1 << Math.Min(4, job.AttemptCount - 1)));
        if (retryAfter > delay)
        {
            delay = retryAfter.Value;
        }

        job.Status = TranslationJobStatus.Queued;
        job.CompletedAt = null;
        job.NextAttemptAt = now + (delay > DateTime.MaxValue - now ? DateTime.MaxValue - now : delay);
    }
}
