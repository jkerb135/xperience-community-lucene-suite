using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using XperienceCommunity.Lucene.Suite.Documents;

namespace XperienceCommunity.Lucene.Suite.Pdf;

/// <summary>Registers PDF text reading for the Lucene Suite.</summary>
public static class LuceneSuitePdfServiceCollectionExtensions
{
    /// <summary>
    /// Lets <see cref="SuiteAssetText"/> read the text of PDF assets, so an indexing strategy can index a PDF's words. Calling it again adds
    /// nothing.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns><paramref name="services"/>.</returns>
    public static IServiceCollection AddLuceneSuitePdf(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISuiteAssetTextExtractor, PdfAssetTextExtractor>());
        return services;
    }
}
