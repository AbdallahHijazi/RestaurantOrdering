using MediatR;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.Common;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Queries.GetTranslationById;

public sealed class GetTranslationByIdQueryHandler
    : IRequestHandler<GetTranslationByIdQuery, TranslationReviewDto>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IRestaurantPermissionService _permissionService;

    public GetTranslationByIdQueryHandler(
        IApplicationDbContext context,
        ICurrentUserService currentUserService,
        IRestaurantPermissionService permissionService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _permissionService = permissionService;
    }

    public async Task<TranslationReviewDto> Handle(
        GetTranslationByIdQuery request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId
            ?? throw new UnauthorizedAccessException("Authentication is required.");

        await _permissionService.EnsurePermissionAsync(
            userId,
            request.RestaurantId,
            RestaurantPermission.TranslationsView,
            cancellationToken);

        try
        {
            var resolved = await TranslationReviewLoader.ResolveAsync(
                _context,
                request.RestaurantId,
                request.TranslationId,
                cancellationToken);

            var hasFailedJob = await TranslationReviewLoader.HasFailedJobForCurrentVersionAsync(
                _context,
                resolved.RestaurantId,
                resolved.EntityType,
                resolved.EntityId,
                resolved.LocaleCode,
                resolved.ContentVersion,
                cancellationToken);

            var snapshot = resolved.ToSnapshot(hasFailedJob);
            var availableLocales = await TranslationReviewLoader.LoadAvailableLocalesAsync(
                _context, request.RestaurantId, cancellationToken);
            snapshot.LocaleAvailable = availableLocales.Enabled.Contains(snapshot.LocaleCode);
            snapshot.IsPrimaryLocale = snapshot.LocaleCode == availableLocales.Primary ||
                snapshot.LocaleCode == resolved.SizeSourceLocale;
            var dto = TranslationReviewMappings.ToDto(snapshot);
            if (!request.IncludeSource)
            {
                return dto;
            }

            var source = await TranslationManagementRead.Rows(
                    _context, request.RestaurantId, availableLocales.Primary, true, snapshot.EntityType)
                .Where(row => row.Source.Id == snapshot.EntityId && row.Source.Type == snapshot.EntityType &&
                    row.Locale.Code == snapshot.LocaleCode)
                .Select(row => new
                {
                    row.Source.Name, row.Source.Description, row.Source.Address, row.Source.ParentName,
                    row.Publication, row.Reason
                })
                .SingleOrDefaultAsync(cancellationToken);
            var allowsRetry = resolved.SizeSourceLocale is null || await _context.RestaurantSettings.AnyAsync(
                settings => settings.RestaurantId == request.RestaurantId && settings.TranslationMode != TranslationMode.ManualOnly,
                cancellationToken);

            return dto with
            {
                SourceLocale = resolved.SizeSourceLocale ?? availableLocales.Primary,
                SourceName = source?.Name,
                SourceDescription = source?.Description,
                SourceAddress = source?.Address,
                ParentName = source?.ParentName,
                ManagementPublicationStatus = source?.Publication ?? dto.PublicationStatus,
                ReasonCode = dto.ReasonCode ?? TranslationReviewMappings.GetSafeReasonCode(source?.Reason, hasFailedJob),
                CanWriteDraft = !string.IsNullOrWhiteSpace(source?.Name) && snapshot.LocaleAvailable && !snapshot.IsPrimaryLocale,
                CanRetry = dto.CanRetry && snapshot.LocaleAvailable && !snapshot.IsPrimaryLocale && !dto.IsProtected && allowsRetry,
                CanApprove = dto.CanApprove && snapshot.LocaleAvailable && !snapshot.IsPrimaryLocale
            };
        }
        catch (TranslationReviewNotFoundException)
        {
            throw new NotFoundException("Translation", request.TranslationId);
        }
    }
}
