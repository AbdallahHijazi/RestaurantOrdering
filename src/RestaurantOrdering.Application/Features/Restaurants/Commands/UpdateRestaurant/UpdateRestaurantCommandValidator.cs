using FluentValidation;
using RestaurantOrdering.Application.Features.Restaurants.Common;

namespace RestaurantOrdering.Application.Features.Restaurants.Commands.UpdateRestaurant;

public sealed class UpdateRestaurantCommandValidator : AbstractValidator<UpdateRestaurantCommand>
{
    public UpdateRestaurantCommandValidator()
    {
        RuleFor(x => x.RestaurantId)
            .NotEmpty();

        RuleFor(x => x.NameAr)
            .NotEmpty()
            .MaximumLength(150);

        RuleFor(x => x.NameEn)
            .MaximumLength(150);

        RuleFor(x => x.DescriptionAr)
            .MaximumLength(500);

        RuleFor(x => x.DescriptionEn)
            .MaximumLength(500);

        RuleFor(x => x.AddressAr)
            .MaximumLength(300);

        RuleFor(x => x.AddressEn)
            .MaximumLength(300);
        RuleFor(x => x).Custom((request, context) =>
        {
            var result = new RestaurantProfileDetailsValidator().Validate(new RestaurantProfileDetails(request.Slug, request.PhoneNumber, request.WhatsAppNumber, request.Latitude, request.Longitude, request.AccentColor, request.CountryCode, request.PhoneCountryCode, request.Email, request.City));
            foreach (var failure in result.Errors)
            {
                context.AddFailure(failure);
            }
        });
    }
}
