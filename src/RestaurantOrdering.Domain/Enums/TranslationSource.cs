namespace RestaurantOrdering.Domain.Enums;

public enum TranslationSource : byte
{
    Original = 1,
    Machine = 2,
    Manual = 3,
    TranslationMemory = 4,
    ManualOverride = 5
}
