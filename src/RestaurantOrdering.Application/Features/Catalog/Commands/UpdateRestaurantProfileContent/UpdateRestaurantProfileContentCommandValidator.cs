using FluentValidation;
using RestaurantOrdering.Application.Features.Restaurants.Common;

namespace RestaurantOrdering.Application.Features.Catalog.Commands.UpdateRestaurantProfileContent;

public sealed class UpdateRestaurantProfileContentCommandValidator : AbstractValidator<UpdateRestaurantProfileContentCommand>
{
    public UpdateRestaurantProfileContentCommandValidator()
    {
        RuleFor(x => x.RestaurantId)
            .NotEmpty();

        RuleFor(x => x.Name)
            .Must(name => !string.IsNullOrWhiteSpace(name))
            .WithMessage("Name is required.")
            .MaximumLength(100);

        RuleFor(x => x.Description)
            .MaximumLength(500);

        RuleFor(x => x.Address)
            .MaximumLength(300);

        RuleFor(x => x.Profile!).SetValidator(new RestaurantProfileDetailsValidator())
            .When(x => x.Profile is not null);
    }
}
