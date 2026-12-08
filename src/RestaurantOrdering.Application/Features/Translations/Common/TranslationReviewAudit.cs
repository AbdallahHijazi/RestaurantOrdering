using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Common;

internal static class TranslationReviewAudit
{
    public static TranslationAuditLog Create(
        Guid restaurantId,
        Guid actorUserId,
        TranslationAuditEventType eventType,
        TranslatableEntityType entityType,
        Guid entityId,
        string? localeCode,
        DateTime createdAt,
        string? payloadJson = null) =>
        new()
        {
            RestaurantId = restaurantId,
            ActorUserId = actorUserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            LocaleCode = localeCode,
            PayloadJson = payloadJson,
            CreatedAt = createdAt
        };

    public static void Add(
        IApplicationDbContext context,
        Guid restaurantId,
        Guid actorUserId,
        TranslationAuditEventType eventType,
        ResolvedTranslation resolved,
        IDateTimeService dateTimeService,
        string? payloadJson = null) =>
        context.TranslationAuditLogs.Add(Create(
            restaurantId,
            actorUserId,
            eventType,
            resolved.EntityType,
            resolved.EntityId,
            resolved.LocaleCode,
            dateTimeService.UtcNow,
            payloadJson));
}
