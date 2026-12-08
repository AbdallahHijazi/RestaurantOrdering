using MediatR;
using RestaurantOrdering.Application.Common.Translation;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Application.Features.Categories.Common;
using RestaurantOrdering.Application.Features.Categories.DTOs;

namespace RestaurantOrdering.Application.Features.Categories.Commands.UpdateCategory;

public sealed class UpdateCategoryCommandHandler
    : IRequestHandler<UpdateCategoryCommand, CategoryDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IDateTimeService _dateTimeService;
    private readonly IPublishedTranslationWriter _publishedTranslationWriter;
    private readonly ITranslationJobEnqueuer _translationJobEnqueuer;

    public UpdateCategoryCommandHandler(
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

    public async Task<CategoryDto> Handle(
        UpdateCategoryCommand request,
        CancellationToken cancellationToken)
    {
        await _publishedTranslationWriter.EnsureLegacyBilingualWriteSupportedAsync(
            request.RestaurantId,
            cancellationToken);

        var category = await _context.Categories
            .FirstOrDefaultAsync(
                c => c.Id == request.CategoryId && c.RestaurantId == request.RestaurantId,
                cancellationToken);

        if (category is null)
        {
            throw new NotFoundException("Category", request.CategoryId);
        }

        await TranslatableContentVersion.UpdateCategoryAsync(
            _context, _publishedTranslationWriter, _translationJobEnqueuer, category,
            new TranslationFields(request.NameAr.Trim(), request.DescriptionAr?.Trim()),
            new TranslationFields(request.NameEn?.Trim() ?? string.Empty, request.DescriptionEn?.Trim()),
            cancellationToken);

        category.DisplayOrder = request.DisplayOrder;
        category.IsActive = request.IsActive;
        category.UpdatedAt = _dateTimeService.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        var itemCount = await _context.MenuItems
            .AsNoTracking()
            .CountAsync(item => item.CategoryId == category.Id, cancellationToken);

        var translations = await LegacyBilingualTranslationLoader.LoadCategoriesAsync(
            _context,
            [category.Id],
            cancellationToken);

        return category.ToDto(
            itemCount,
            LegacyBilingualTranslationLoader.GetCategoryTranslation(translations, category.Id, "ar"),
            LegacyBilingualTranslationLoader.GetCategoryTranslation(translations, category.Id, "en"));
    }
}
