using RestaurantOrdering.Application.Common.Translation;
using MediatR;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.DTOs;

namespace RestaurantOrdering.Application.Features.Translations.Commands.ApproveTranslation;

public sealed record ApproveTranslationCommand(
    Guid RestaurantId,
    Guid TranslationId,
    DateTime? ExpectedUpdatedAt = null,
    int? ExpectedSourceVersion = null)
    : IRequest<TranslationReviewDto>, IRestaurantDashboardScopedRequest, ITranslationWriteRequest;
