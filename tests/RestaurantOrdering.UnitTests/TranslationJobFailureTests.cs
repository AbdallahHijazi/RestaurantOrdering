using FluentAssertions;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using Xunit;

namespace RestaurantOrdering.UnitTests;

public sealed class TranslationJobFailureTests
{
    [Fact]
    public void TransientFailureHonorsRetryAfterAndStopsAtAttemptLimit()
    {
        var now = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        var job = new TranslationJob { MaxAttempts = 2, WorkerId = "worker", LeaseExpiresAt = now.AddMinutes(2) };
        TranslationJobFailure.Apply(job, now, "Rate limited", retryAfter: TimeSpan.FromMinutes(7));
        job.Status.Should().Be(TranslationJobStatus.Queued);
        job.NextAttemptAt.Should().Be(now.AddMinutes(7));
        job.WorkerId.Should().BeNull();

        TranslationJobFailure.Apply(job, now.AddMinutes(7), "Rate limited");
        job.Status.Should().Be(TranslationJobStatus.Failed);
        job.AttemptCount.Should().Be(2);
        job.NextAttemptAt.Should().BeNull();
    }

    [Fact]
    public void PermanentFailureImmediatelyBecomesManuallyRetryable()
    {
        var job = new TranslationJob { MaxAttempts = 3 };
        TranslationJobFailure.Apply(job, DateTime.UtcNow, "Authentication failed", retryable: false);
        job.Status.Should().Be(TranslationJobStatus.Failed);
        job.AttemptCount.Should().Be(1);
        job.NextAttemptAt.Should().BeNull();
    }
}
