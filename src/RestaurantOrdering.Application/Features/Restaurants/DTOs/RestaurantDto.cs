namespace RestaurantOrdering.Application.Features.Restaurants.DTOs;

using RestaurantOrdering.Application.Features.Restaurants.Common;

public class RestaurantDto
{
    public Guid Id { get; init; }
    public Guid OwnerId { get; init; }
    public string Slug { get; init; } = string.Empty;
    public string? PrimaryLocale { get; init; }
    public string? PrimaryName { get; init; }
    public string? PrimaryDescription { get; init; }
    public string? PrimaryAddress { get; init; }
    public string NameAr { get; init; } = string.Empty;
    public string? NameEn { get; init; }
    public string? DescriptionAr { get; init; }
    public string? DescriptionEn { get; init; }
    public Guid? LogoFileId { get; init; }
    public string? LogoUrl { get; init; }
    public Guid? CoverImageFileId { get; init; }
    public string? CoverImageUrl { get; init; }
    public string AccentColor { get; init; } = RestaurantAccentColor.Default;
    public string PhoneNumber { get; init; } = string.Empty;
    public string? WhatsAppNumber { get; init; }
    public string? CountryCode { get; init; }
    public string? PhoneCountryCode { get; init; }
    public string? Email { get; init; }
    public string? City { get; init; }
    public string? AddressAr { get; init; }
    public string? AddressEn { get; init; }
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
    public bool IsActive { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
