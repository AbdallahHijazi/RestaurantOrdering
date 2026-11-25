using MediatR;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Translation;

namespace RestaurantOrdering.Application.Common.Behaviors;

public sealed class TranslationWriteBehavior<TRequest, TResponse>(IApplicationDbContext context)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : ITranslationWriteRequest
{
    public Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken) =>
        context.ExecuteTranslationWriteAsync(() => next(), cancellationToken);
}
