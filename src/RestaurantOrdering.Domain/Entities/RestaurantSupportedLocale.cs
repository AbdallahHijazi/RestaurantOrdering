using RestaurantOrdering.Domain.Common;

namespace RestaurantOrdering.Domain.Entities;

public class RestaurantSupportedLocale : BaseEntity
{
    public Guid RestaurantId { get; set; }
    public string LocaleCode { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public bool IsPubliclyActive { get; set; } = true;
    public DateTime? PreparationStartedAt { get; set; }
    public DateTime? PreparationNextAt { get; set; }
    public DateTime? PreparationLastAt { get; set; }
    public DateTime? PreparationRetryAt { get; set; }
    public bool PreparationSizesScanned { get; set; }
    public Guid? PreparationMenuCursor { get; set; }
    public Guid? PreparationSizeCursor { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;
    public LocaleDefinition Locale { get; set; } = null!;
}
