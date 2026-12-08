using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Domain.Entities;

public interface ITranslationRecord
{
    string? Name { get; set; }
    string? Description { get; set; }
    TranslationSource? PublishedSource { get; set; }
    int? PublishedSourceVersion { get; set; }
    DateTime? ApprovedAt { get; set; }
    Guid? ApprovedByUserId { get; set; }
    string? DraftName { get; set; }
    string? DraftDescription { get; set; }
    TranslationStatus? DraftStatus { get; set; }
    TranslationSource? DraftSource { get; set; }
    int? DraftSourceVersion { get; set; }
    DateTime? DraftGeneratedAt { get; set; }
    string? DraftLastError { get; set; }
    DateTime? UpdatedAt { get; set; }
}
