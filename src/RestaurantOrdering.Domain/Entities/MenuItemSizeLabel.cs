using RestaurantOrdering.Domain.Common;

namespace RestaurantOrdering.Domain.Entities;

/// <summary>Versioned source text linked to a size in the menu item's size configuration.</summary>
public sealed class MenuItemSizeLabel : AuditableEntity
{
    public Guid MenuItemId { get; set; }
    public Guid SizeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SourceLocaleCode { get; set; } = string.Empty;
    public int ContentVersion { get; set; } = 1;
    public bool IsRetired { get; set; }
    public bool IsAvailable { get; set; }

    public MenuItem MenuItem { get; set; } = null!;
    public LocaleDefinition SourceLocale { get; set; } = null!;
}
