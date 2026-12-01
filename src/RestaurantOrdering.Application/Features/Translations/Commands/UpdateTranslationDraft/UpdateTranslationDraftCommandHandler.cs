using MediatR;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Translations.Common;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Translations.Commands.UpdateTranslationDraft;

public sealed class UpdateTranslationDraftCommandHandler
    : IRequestHandler<UpdateTranslationDraftCommand, TranslationReviewDto>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IRestaurantPermissionService _permissionService;
    private readonly IDateTimeService _dateTimeService;

    public UpdateTranslationDraftCommandHandler(
        IApplicationDbContext context,
        ICurrentUserService currentUserService,
        IRestaurantPermissionService permissionService,
        IDateTimeService dateTimeService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _permissionService = permissionService;
        _dateTimeService = dateTimeService;
    }

    public async Task<TranslationReviewDto> Handle(
        UpdateTranslationDraftCommand request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId
            ?? throw new UnauthorizedAccessException("Authentication is required.");

        await _permissionService.EnsurePermissionAsync(
            userId,
            request.RestaurantId,
            RestaurantPermission.TranslationsEdit,
            cancellationToken);

        try
        {
            var resolved = request.Target is { } target
                ? await CreateMissingAsync(request, target, cancellationToken)
                : await TranslationReviewLoader.ResolveAsync(
                    _context, request.RestaurantId, request.TranslationId, cancellationToken);

            var snapshot = resolved.ToSnapshot(hasFailedJobForCurrentVersion: false);
            if (request.ReviewCurrentSource && request.Target is null)
            {
                var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(
                    _context, request.RestaurantId, cancellationToken);
                if (resolved.Job is not null || !request.ConfirmSourceVersion.HasValue || !request.ExpectedUpdatedAt.HasValue ||
                    resolved.LocaleCode == locales.Primary || resolved.LocaleCode == resolved.SizeSourceLocale ||
                    !locales.Enabled.Contains(resolved.LocaleCode) ||
                    !MatchesSourceLocale(request, resolved.SizeSourceLocale ?? locales.Primary))
                {
                    throw new ConflictException("Reload the source and the translation before saving.");
                }
                var currentSource = await TranslationManagementRead.Sources(_context, request.RestaurantId, locales.Primary, snapshot.EntityType)
                    .Where(row => row.Id == resolved.EntityId && row.Type == snapshot.EntityType)
                    .Select(row => row.Name).SingleOrDefaultAsync(cancellationToken);
                if (string.IsNullOrWhiteSpace(currentSource))
                {
                    throw new ConflictException("Current source content is unavailable.");
                }
            }
            else if (request.StartFromPublication)
            {
                var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(
                    _context, request.RestaurantId, cancellationToken);
                snapshot.LocaleAvailable = locales.Enabled.Contains(snapshot.LocaleCode);
                snapshot.IsPrimaryLocale = snapshot.LocaleCode == locales.Primary || snapshot.LocaleCode == resolved.SizeSourceLocale;
                if (!TranslationReviewMappings.CanStartDraft(snapshot) ||
                    !MatchesSourceLocale(request, resolved.SizeSourceLocale ?? locales.Primary) ||
                    !request.ConfirmSourceVersion.HasValue ||
                    !request.ExpectedUpdatedAt.HasValue)
                {
                    throw new ConflictException("A manual draft cannot be started from this publication. Reload and review the translation.");
                }
            }
            else if (request.Target is null)
            {
                TranslationReviewValidation.EnsureDraftExists(resolved);
                if (TranslationReviewMappings.RequiresApprovalGuard(snapshot))
                {
                    if (!request.ConfirmSourceVersion.HasValue || !request.ExpectedUpdatedAt.HasValue)
                    {
                        throw new ConflictException("Reload the translation before saving this manual draft.");
                    }

                    await TranslationReviewValidation.EnsureTargetAvailableAsync(
                        _context, resolved, cancellationToken, request.ExpectedSourceLocale);
                }
            }
            if ((request.ExpectedUpdatedAt.HasValue && request.ExpectedUpdatedAt != snapshot.UpdatedAt) ||
                (request.ConfirmSourceVersion.HasValue && request.ConfirmSourceVersion != resolved.ContentVersion))
            {
                throw new ConflictException("Translation or source changed. Reload before saving your draft.");
            }
            if (request.Target is null && !request.ReviewCurrentSource &&
                (request.ConfirmSourceVersion is null || !TranslationPublicationPolicy.IsManualDraftSource(snapshot.DraftSource)))
            {
                TranslationReviewValidation.EnsureNotStale(resolved);
            }

            ValidateFields(request, resolved);
            TranslationReviewMutations.ApplyManualDraftEdit(
                resolved,
                request.Name.Trim(),
                request.Description?.Trim(),
                request.Address?.Trim(),
                _dateTimeService.UtcNow,
                request.StartFromPublication || request.ReviewCurrentSource || request.Target is not null);

            TranslationReviewAudit.Add(
                _context,
                request.RestaurantId,
                userId,
                TranslationAuditEventType.TranslationManuallyEdited,
                resolved,
                _dateTimeService);

            await _context.SaveChangesAsync(cancellationToken);

            var hasFailedJob = await TranslationReviewLoader.HasFailedJobForCurrentVersionAsync(
                _context,
                resolved.RestaurantId,
                resolved.EntityType,
                resolved.EntityId,
                resolved.LocaleCode,
                resolved.ContentVersion,
                cancellationToken);

            return TranslationReviewMappings.ToDto(resolved.ToSnapshot(hasFailedJob));
        }
        catch (TranslationReviewNotFoundException)
        {
            throw new NotFoundException("Translation", request.Target?.EntityId ?? request.TranslationId);
        }
    }

    private async Task<ResolvedTranslation> CreateMissingAsync(
        UpdateTranslationDraftCommand request, NewManualTranslationTarget target, CancellationToken cancellationToken)
    {
        var locale = target.Locale.Trim().ToLowerInvariant();
        var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(_context, request.RestaurantId, cancellationToken);
        var source = await TranslationManagementRead.Sources(_context, request.RestaurantId, locales.Primary, target.EntityType)
            .SingleOrDefaultAsync(row => row.Id == target.EntityId && row.Type == target.EntityType, cancellationToken)
            ?? throw new TranslationReviewNotFoundException();

        var sourceLocale = source.SourceLocale ?? locales.Primary;
        if (!MatchesSourceLocale(request, sourceLocale) || locale == locales.Primary || locale == sourceLocale ||
            !locales.Enabled.Contains(locale) || string.IsNullOrWhiteSpace(source.Name) ||
            source.Version != request.ConfirmSourceVersion)
        {
            throw new ConflictException("The source or target language changed. Reload before starting the draft.");
        }

        var now = _dateTimeService.UtcNow;
        var restaurant = target.EntityType == TranslatableEntityType.Restaurant
            ? new RestaurantTranslation { RestaurantId = target.EntityId, LocaleCode = locale, CreatedAt = now } : null;
        var category = target.EntityType == TranslatableEntityType.Category
            ? new CategoryTranslation { CategoryId = target.EntityId, LocaleCode = locale, CreatedAt = now } : null;
        var item = target.EntityType == TranslatableEntityType.MenuItem
            ? new MenuItemTranslation { MenuItemId = target.EntityId, LocaleCode = locale, CreatedAt = now } : null;
        var size = target.EntityType == TranslatableEntityType.MenuItemSize
            ? new MenuItemSizeTranslation { MenuItemSizeLabelId = target.EntityId, LocaleCode = locale, CreatedAt = now } : null;

        var exists = target.EntityType switch
        {
            TranslatableEntityType.Restaurant => await _context.RestaurantTranslations.AnyAsync(
                row => row.RestaurantId == target.EntityId && row.LocaleCode == locale, cancellationToken),
            TranslatableEntityType.Category => await _context.CategoryTranslations.AnyAsync(
                row => row.CategoryId == target.EntityId && row.LocaleCode == locale, cancellationToken),
            TranslatableEntityType.MenuItem => await _context.MenuItemTranslations.AnyAsync(
                row => row.MenuItemId == target.EntityId && row.LocaleCode == locale, cancellationToken),
            TranslatableEntityType.MenuItemSize => await _context.MenuItemSizeTranslations.AnyAsync(
                row => row.MenuItemSizeLabelId == target.EntityId && row.LocaleCode == locale, cancellationToken),
            _ => true
        };
        if (exists)
        {
            throw new ConflictException("A translation was created while you were editing. Reload before saving.");
        }

        if (restaurant is not null) _context.RestaurantTranslations.Add(restaurant);
        if (category is not null) _context.CategoryTranslations.Add(category);
        if (item is not null) _context.MenuItemTranslations.Add(item);
        if (size is not null) _context.MenuItemSizeTranslations.Add(size);

        return new ResolvedTranslation
        {
            Kind = restaurant is not null ? TranslationReviewKind.Restaurant :
                category is not null ? TranslationReviewKind.Category :
                item is not null ? TranslationReviewKind.MenuItem : TranslationReviewKind.MenuItemSize,
            TranslationId = restaurant?.Id ?? category?.Id ?? item?.Id ?? size!.Id,
            RestaurantId = request.RestaurantId,
            EntityId = target.EntityId,
            LocaleCode = locale,
            ContentVersion = source.Version,
            EntityDisplayName = source.Name,
            RestaurantTranslation = restaurant,
            CategoryTranslation = category,
            MenuItemTranslation = item,
            MenuItemSizeTranslation = size,
            SizeSourceLocale = source.SourceLocale
        };
    }

    private static bool MatchesSourceLocale(UpdateTranslationDraftCommand request, string primary) =>
        request.ExpectedSourceLocale is null || request.ExpectedSourceLocale == primary;

    private static void ValidateFields(UpdateTranslationDraftCommand request, ResolvedTranslation resolved)
    {
        if (resolved.Kind != TranslationReviewKind.MenuItemSize)
        {
            if (request.Name.Length > 100)
            {
                throw new ValidationException([new ValidationFailure("Name", "The name must be 100 characters or fewer.")]);
            }
            return;
        }

        var reason = TranslationQuality.BlockingReason(
            TranslatableEntityType.MenuItemSize, new TranslationFields(resolved.EntityDisplayName),
            new TranslationProviderResult(true, new TranslationFields(request.Name, request.Description, request.Address), [], null, null),
            generative: true);
        if (reason is not null)
        {
            throw new ValidationException([new ValidationFailure("Name", reason)]);
        }
    }
}
