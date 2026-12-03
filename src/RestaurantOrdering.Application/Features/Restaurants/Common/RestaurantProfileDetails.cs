using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Application.Features.Restaurants.Common;

public sealed record RestaurantProfileDetails(
    string Slug,
    string PhoneNumber,
    string? WhatsAppNumber,
    decimal? Latitude,
    decimal? Longitude,
    string AccentColor,
    string? CountryCode,
    string? PhoneCountryCode,
    string? Email,
    string? City)
{
    internal async Task ApplyAsync(IApplicationDbContext context, Restaurant restaurant, CancellationToken cancellationToken)
    {
        var profile = this;
        var normalizedSlug = SlugNormalizer.Normalize(Slug);
        var slugInUse = await context.Restaurants
            .AnyAsync(
                r => r.Slug == normalizedSlug && r.Id != restaurant.Id,
                cancellationToken);

        if (slugInUse)
        {
            throw new ConflictException("Restaurant slug is already in use.");
        }

        restaurant.Slug = normalizedSlug;
        restaurant.PhoneNumber = profile.PhoneNumber;
        restaurant.WhatsAppNumber = profile.WhatsAppNumber;
        restaurant.Latitude = profile.Latitude;
        restaurant.Longitude = profile.Longitude;
        restaurant.AccentColor = RestaurantAccentColor.Normalize(profile.AccentColor);

        // null = not supplied (older clients): keep the stored value instead of erasing it.
        if (profile.CountryCode is not null)
        {
            restaurant.CountryCode = RestaurantContactNormalizer.NormalizeCountryCode(profile.CountryCode);
        }

        if (profile.PhoneCountryCode is not null)
        {
            restaurant.PhoneCountryCode = RestaurantContactNormalizer.NormalizePhoneCountryCode(profile.PhoneCountryCode);
        }

        if (profile.Email is not null)
        {
            restaurant.Email = RestaurantContactNormalizer.NormalizeOptionalText(profile.Email);
        }

        if (profile.City is not null)
        {
            restaurant.City = RestaurantContactNormalizer.NormalizeOptionalText(profile.City);
        }
    }
}

internal sealed class RestaurantProfileDetailsValidator : AbstractValidator<RestaurantProfileDetails>
{
    public RestaurantProfileDetailsValidator()
    {
        RuleFor(x => x.Slug)
            .NotEmpty()
            .MaximumLength(150)
            .Must(slug => SlugPatternRegex.IsMatch(SlugNormalizer.Normalize(slug)))
            .WithMessage("Slug must contain only lowercase letters, numbers, and hyphens.");

        RuleFor(x => x.PhoneNumber)
            .NotEmpty()
            .MaximumLength(20);

        RuleFor(x => x.WhatsAppNumber)
            .MaximumLength(20);

        RuleFor(x => x.CountryCode)
            .Must(code => RestaurantContactNormalizer.CountryCodePattern.IsMatch(code!.Trim()))
            .WithMessage("Country code must be a two-letter ISO 3166-1 code such as JO.")
            .When(x => x.CountryCode is not null);

        RuleFor(x => x.PhoneCountryCode)
            .Must(code => RestaurantContactNormalizer.PhoneCountryCodePattern.IsMatch(code!.Trim()))
            .WithMessage("Phone country code must look like +962 (1 to 4 digits).")
            .When(x => x.PhoneCountryCode is not null);

        RuleFor(x => x.Email)
            .MaximumLength(254)
            .EmailAddress()
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.City)
            .MaximumLength(100);

        RuleFor(x => x.Latitude)
            .InclusiveBetween(-90m, 90m)
            .When(x => x.Latitude.HasValue);

        RuleFor(x => x.Longitude)
            .InclusiveBetween(-180m, 180m)
            .When(x => x.Longitude.HasValue);

        RuleFor(x => x.AccentColor)
            .NotEmpty()
            .Must(RestaurantAccentColor.IsValid)
            .WithMessage("Accent color must be a valid hex color such as #B8663F.");
    }

    private static readonly System.Text.RegularExpressions.Regex SlugPatternRegex =
        new(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", System.Text.RegularExpressions.RegexOptions.Compiled);
}
