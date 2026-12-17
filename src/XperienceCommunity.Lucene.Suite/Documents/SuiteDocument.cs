namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Base class of a typed index document. Each public property with a setter or init accessor is one index field,
/// named after the property unless <see cref="SuiteFieldAttribute"/> says otherwise. Write instances with
/// <see cref="SuiteDocumentWriter{T}"/> inside a Kentico indexing strategy.
/// </summary>
/// <remarks>
/// The properties declared here hold the fields Kentico adds to every document itself, after the strategy maps it.
/// The writer never writes them, except <see cref="Url"/> when it is set.
/// </remarks>
public abstract class SuiteDocument
{
    /// <summary>The indexed item's GUID (Kentico's <c>ItemGuid</c> field).</summary>
    public Guid ItemGuid { get; init; }

    /// <summary>The indexed item's content type code name (Kentico's <c>ContentTypeName</c> field).</summary>
    public string? ContentTypeName { get; init; }

    /// <summary>The indexed item's language code name (Kentico's <c>LanguageName</c> field).</summary>
    public string? LanguageName { get; init; }

    /// <summary>
    /// The page's relative URL (Kentico's <c>Url</c> field). When set before writing, the writer stores it and
    /// Kentico keeps it instead of resolving the page URL itself.
    /// </summary>
    public string? Url { get; init; }
}
