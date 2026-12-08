using RestaurantOrdering.Application.Common.Translation;
using MediatR;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Commands.UpdateTranslationDraft;

public sealed record UpdateTranslationDraftCommand(
    Guid RestaurantId,
    Guid TranslationId,
    string Name,
    string? Description,
    string? Address,
    int? ConfirmSourceVersion = null,
    DateTime? ExpectedUpdatedAt = null,
    bool StartFromPublication = false,
    bool ReviewCurrentSource = false,
    NewManualTranslationTarget? Target = null,
    string? ExpectedSourceLocale = null)
    : IRequest<TranslationReviewDto>, IRestaurantDashboardScopedRequest, ITranslationWriteRequest;

public sealed record NewManualTranslationTarget(TranslatableEntityType EntityType, Guid EntityId, string Locale);
