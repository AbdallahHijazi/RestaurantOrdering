using MediatR;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.MenuItems.Common;
using RestaurantOrdering.Application.Features.MenuItems.DTOs;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Catalog.Commands.UpdateCatalogMenuItem;

public sealed class UpdateCatalogMenuItemCommandHandler
    : IRequestHandler<UpdateCatalogMenuItemCommand, MenuItemDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IDateTimeService _dateTimeService;
    private readonly IPublishedTranslationWriter _publishedTranslationWriter;
    private readonly ITranslationJobEnqueuer _translationJobEnqueuer;

    public UpdateCatalogMenuItemCommandHandler(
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
        UpdateCatalogMenuItemCommand request,
        CancellationToken cancellationToken)
    {
        var menuItem = await _context.MenuItems
            .FirstOrDefaultAsync(
                item => item.Id == request.MenuItemId && item.RestaurantId == request.RestaurantId,
                cancellationToken);

        if (menuItem is null)
        {
            throw new NotFoundException("MenuItem", request.MenuItemId);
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

        var defaultLocale = await _publishedTranslationWriter.GetRestaurantDefaultLocaleAsync(
            request.RestaurantId,
            cancellationToken);

        var name = request.Name.Trim();
        var description = request.Description?.Trim();
        var (currentName, currentDescription) = await PrimaryLocaleContentVersion.GetMenuItemContentAsync(
            _context,
            menuItem,
            defaultLocale,
            cancellationToken);

        var contentChanged = PrimaryLocaleContentVersion.BumpMenuItemIfPrimaryContentChanged(
            menuItem,
            currentName,
            currentDescription,
            name,
            description);

        menuItem.CategoryId = request.CategoryId;
        menuItem.ImageFileId = request.ImageFileId;
        var discount = request.Discount;
        if (discount is null && !menuItem.UsesSizes && request.UsesSizes != true &&
            menuItem.Discount is not null && request.DiscountPrice == MenuPricing.ForItem(menuItem).FinalPrice)
        {
            // Legacy clients can send the projected sale price back unchanged when editing other fields.
            discount = menuItem.Discount;
        }

        var sizes = request.Sizes;
        if (!request.SizeDiscountMode.HasValue && sizes is not null && menuItem.Sizes is not null)
        {
            var savedSizes = menuItem.Sizes.ToDictionary(size => size.Id!.Value);
            sizes = sizes.Select(size => size is { Id: Guid id, Discount: null } && savedSizes.TryGetValue(id, out var saved)
                ? size with { Discount = saved.Discount }
                : size).ToArray();
        }

        menuItem.Price = request.Price;
        menuItem.DiscountPrice = request.DiscountPrice;
        menuItem.DisplayOrder = request.DisplayOrder;
        menuItem.IsAvailable = request.IsAvailable;
        menuItem.IsActive = request.IsActive;
        var previousSizes = menuItem.Sizes;
        MenuItemSizeConfiguration.Apply(menuItem, request.UsesSizes, sizes, request.IsAvailable && request.IsActive);
        MenuDiscountConfiguration.Apply(menuItem, discount, request.SizeDiscountMode, request.UniformDiscount);
        menuItem.UpdatedAt = _dateTimeService.UtcNow;
        await MenuItemSizeLocalization.SynchronizeAsync(
            _context, _translationJobEnqueuer, menuItem, previousSizes, defaultLocale, menuItem.UpdatedAt.Value, cancellationToken);

        if (contentChanged)
        {
            await _publishedTranslationWriter.UpsertMenuItemPrimaryLocaleTranslationAsync(
                menuItem,
                defaultLocale,
                name,
                description,
                isManualEdit: true,
                cancellationToken);

            await _translationJobEnqueuer.EnqueueForEntityAsync(
                request.RestaurantId,
                TranslatableEntityType.MenuItem,
                menuItem.Id,
                menuItem.ContentVersion,
                cancellationToken);
        }

        await _context.SaveChangesAsync(cancellationToken);

        return await MenuItemDtoProjections.GetProjectedDtoByIdAsync(
            _context,
            menuItem.Id,
            menuItem.RestaurantId,
            cancellationToken);
    }
}
