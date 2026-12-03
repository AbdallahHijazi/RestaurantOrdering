using MediatR;
using RestaurantOrdering.Application.Common.Translation;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Localization;
using RestaurantOrdering.Application.Features.Restaurants.Common;
using RestaurantOrdering.Application.Features.Restaurants.DTOs;

namespace RestaurantOrdering.Application.Features.Restaurants.Commands.UpdateRestaurant;

public sealed class UpdateRestaurantCommandHandler
    : IRequestHandler<UpdateRestaurantCommand, RestaurantDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IDateTimeService _dateTimeService;
    private readonly IPublishedTranslationWriter _publishedTranslationWriter;
    private readonly ITranslationJobEnqueuer _translationJobEnqueuer;

    public UpdateRestaurantCommandHandler(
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

    public async Task<RestaurantDto> Handle(
        UpdateRestaurantCommand request,
        CancellationToken cancellationToken)
    {
        await _publishedTranslationWriter.EnsureLegacyBilingualWriteSupportedAsync(
            request.RestaurantId,
            cancellationToken);

        var restaurant = await _context.Restaurants
            .FirstOrDefaultAsync(r => r.Id == request.RestaurantId, cancellationToken);

        if (restaurant is null)
        {
            throw new NotFoundException("Restaurant", request.RestaurantId);
        }

        await new RestaurantProfileDetails(request.Slug, request.PhoneNumber, request.WhatsAppNumber, request.Latitude, request.Longitude, request.AccentColor, request.CountryCode, request.PhoneCountryCode, request.Email, request.City).ApplyAsync(_context, restaurant, cancellationToken);

        await TranslatableContentVersion.UpdateRestaurantAsync(
            _context, _publishedTranslationWriter, _translationJobEnqueuer, restaurant,
            new TranslationFields(request.NameAr.Trim(), request.DescriptionAr?.Trim(), request.AddressAr?.Trim()),
            new TranslationFields(request.NameEn?.Trim() ?? string.Empty, request.DescriptionEn?.Trim(), request.AddressEn?.Trim()),
            cancellationToken);

        restaurant.UpdatedAt = _dateTimeService.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        var (logoUrl, coverImageUrl) = await RestaurantBrandingMediaResolver.ResolveUrlsAsync(
            _context,
            restaurant.LogoFileId,
            restaurant.CoverImageFileId,
            cancellationToken);

        var translations = await LegacyBilingualTranslationLoader.LoadRestaurantAsync(
            _context,
            restaurant.Id,
            cancellationToken);

        translations.TryGetValue("ar", out var arTranslation);
        translations.TryGetValue("en", out var enTranslation);

        return restaurant.ToDto(logoUrl, coverImageUrl, arTranslation, enTranslation);
    }
}
