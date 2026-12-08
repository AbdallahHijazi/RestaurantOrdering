using FluentValidation;

namespace RestaurantOrdering.Application.Features.Translations.Commands.UpdateTranslationDraft;

public sealed class UpdateTranslationDraftCommandValidator : AbstractValidator<UpdateTranslationDraftCommand>
{
    public UpdateTranslationDraftCommandValidator()
    {
        RuleFor(command => command.RestaurantId).NotEmpty();
        RuleFor(command => command.TranslationId).NotEmpty().When(command => command.Target is null);
        When(command => command.Target is not null, () =>
        {
            RuleFor(command => command.Target!.EntityType).IsInEnum();
            RuleFor(command => command.Target!.EntityId).NotEmpty();
            RuleFor(command => command.Target!.Locale).NotEmpty().MaximumLength(20);
            RuleFor(command => command.ConfirmSourceVersion).NotNull().GreaterThan(0);
        });
        RuleFor(command => command.Name)
            .Must(name => !string.IsNullOrWhiteSpace(name))
            .WithMessage("Name is required.")
            .MaximumLength(150);
        RuleFor(command => command.Description).MaximumLength(500);
        RuleFor(command => command.Address).MaximumLength(300);
    }
}
