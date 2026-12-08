using RestaurantOrdering.Domain.Common;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Domain.Entities;

public sealed class MenuItemSizeTranslation : AuditableEntity, ITranslationRecord
{
    public Guid MenuItemSizeLabelId { get; set; }
    public string LocaleCode { get; set; } = string.Empty;
    public string? Name { get; set; }
    public TranslationSource? PublishedSource { get; set; }
    public int? PublishedSourceVersion { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public string? DraftName { get; set; }
    public TranslationStatus? DraftStatus { get; set; }
    public TranslationSource? DraftSource { get; set; }
    public int? DraftSourceVersion { get; set; }
    public DateTime? DraftGeneratedAt { get; set; }
    public string? DraftLastError { get; set; }

    string? ITranslationRecord.Description { get => null; set { } }
    string? ITranslationRecord.DraftDescription { get => null; set { } }

    public MenuItemSizeLabel SizeLabel { get; set; } = null!;
    public LocaleDefinition Locale { get; set; } = null!;
}
