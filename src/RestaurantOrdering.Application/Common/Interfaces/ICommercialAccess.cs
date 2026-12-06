namespace RestaurantOrdering.Application.Common.Interfaces;

public interface ICommercialAccess
{
    Task EnsureNewOrdersAsync(Guid restaurantId, CancellationToken cancellationToken);
}

