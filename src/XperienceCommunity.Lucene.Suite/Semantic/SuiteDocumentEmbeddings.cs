using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Semantic;

/// <summary>
/// What a <see cref="SuiteDocumentWriter{T}"/> needs to embed documents: the site's embedding generator, when it registered one, its
/// <c>LuceneSuite:Semantic</c> settings, and its access filters, which decide whose text the generator may receive. Registered by AddLuceneSuite:
/// take it in the indexing strategy's constructor and set <see cref="SuiteDocumentWriter{T}.Embeddings"/>.
/// </summary>
public sealed class SuiteDocumentEmbeddings
{
    /// <summary>Keeps the site's services.</summary>
    /// <param name="generator">The site's generator, or null when it has none.</param>
    /// <param name="semantic">The site's settings.</param>
    /// <param name="filters">Gives the site's access filters, asked only when a document is about to be embedded; throws for an invalid registration.</param>
    internal SuiteDocumentEmbeddings(IEmbeddingGenerator<string, Embedding<float>>? generator, SuiteSemanticOptions semantic, Func<SiteAccessFilters> filters) =>
        (Generator, Semantic, Filters) = (generator, semantic, filters);

    /// <summary>Generates the embeddings; null stores none.</summary>
    internal IEmbeddingGenerator<string, Embedding<float>>? Generator { get; }

    /// <summary>Whether documents that are not public are embedded too, and how long one embedding may take.</summary>
    internal SuiteSemanticOptions Semantic { get; }

    /// <summary>Decide, with the document's own access, whether it is public.</summary>
    internal Func<SiteAccessFilters> Filters { get; }
}
