using RestaurantOrdering.Application.Common.Localization;
using MediatR;
using RestaurantOrdering.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Features.MenuItems.Common;
using RestaurantOrdering.Application.Features.MenuItems.DTOs;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.MenuItems.Commands.CreateMenuItem;

public sealed class CreateMenuItemCommandHandler
    : IRequestHandler<CreateMenuItemCommand, MenuItemDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IDateTimeService _dateTimeService;
    private readonly IPublishedTranslationWriter _publishedTranslationWriter;
    private readonly ITranslationJobEnqueuer _translationJobEnqueuer;

    public CreateMenuItemCommandHandler(
        IApplicationDbContext context,
        IDateTimeService dateTimeService,
        IPublishedTranslationWriter publishedTranslationWriter,
        ITranslationJobEnqueuer translationJobEnqueuer)
    {
        _context = context;
        _dateTimeService = dateTimeService;
        _publishedTranslationWriter = publishedTranslationWriter;
        _translationJobEnqueuer = translationJobEnqueuer;
    }

    public async Task<MenuItemDto> Handle(
        CreateMenuItemCommand request,
        CancellationToken cancellationToken)
    {
        await _publishedTranslationWriter.EnsureLegacyBilingualWriteSupportedAsync(
            request.RestaurantId,
            cancellationToken);

        var restaurantExists = await _context.Restaurants
            .AnyAsync(r => r.Id == request.RestaurantId, cancellationToken);

        if (!restaurantExists)
        {
            throw new NotFoundException("Restaurant", request.RestaurantId);
        }

        var categoryExists = await _context.Categories
            .AnyAsync(
                c => c.Id == request.CategoryId && c.RestaurantId == request.RestaurantId,
                cancellationToken);

        if (!categoryExists)
        {
            throw new NotFoundException("Category", request.CategoryId);
        }

        if (request.ImageFileId.HasValue)
        {
            var imageExists = await _context.MediaFiles
                .AnyAsync(
                    m => m.Id == request.ImageFileId.Value && m.RestaurantId == request.RestaurantId,
                    cancellationToken);

            if (!imageExists)
            {
                throw new NotFoundException("MediaFile", request.ImageFileId.Value);
            }
        }

        var menuItem = new MenuItem
        {
            RestaurantId = request.RestaurantId,
            CategoryId = request.CategoryId,
            ImageFileId = request.ImageFileId,
            NameAr = request.NameAr.Trim(),
            NameEn = request.NameEn?.Trim(),
            DescriptionAr = request.DescriptionAr?.Trim(),
            DescriptionEn = request.DescriptionEn?.Trim(),
            Price = request.Price,
            DiscountPrice = request.DiscountPrice,
            DisplayOrder = request.DisplayOrder,
            IsAvailable = request.IsAvailable,
            IsActive = request.IsActive,
            IsDeleted = false,
            CreatedAt = _dateTimeService.UtcNow
        };

        MenuDiscountConfiguration.Validate(menuItem);
        var source = await _publishedTranslationWriter.GetRestaurantDefaultLocaleAsync(
            request.RestaurantId, cancellationToken);
        TranslatableContentVersion.RequireLegacySourceName(source, menuItem.NameAr, menuItem.NameEn);
        _context.MenuItems.Add(menuItem);
        await _publishedTranslationWriter.UpsertMenuItemPublishedTranslationsAsync(
            menuItem,
            isManualEdit: false,
            cancellationToken);

        await _translationJobEnqueuer.EnqueueForEntityAsync(request.RestaurantId, TranslatableEntityType.MenuItem,
            menuItem.Id, menuItem.ContentVersion, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);

        return await MenuItemDtoProjections.GetProjectedDtoByIdAsync(
            _context,
            menuItem.Id,
            menuItem.RestaurantId,
            cancellationToken);
    }
}
