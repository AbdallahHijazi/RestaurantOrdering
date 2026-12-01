using RestaurantOrdering.Application.Common.Translation;

namespace RestaurantOrdering.Application.Common.Interfaces;

public interface ITranslationProvider
{
    bool UsesGenerativeValidation => false;
    bool TracksUsage => false;

    Task<TranslationProviderResult> TranslateAsync(
        TranslationProviderRequest request,
        CancellationToken cancellationToken);
}
