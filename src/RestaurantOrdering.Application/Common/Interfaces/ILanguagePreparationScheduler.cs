namespace RestaurantOrdering.Application.Common.Interfaces;

public interface ILanguagePreparationScheduler
{
    Task ScheduleNextAsync(CancellationToken cancellationToken);
}

public sealed record LanguagePreparationWorkerAvailability(bool Enabled);
