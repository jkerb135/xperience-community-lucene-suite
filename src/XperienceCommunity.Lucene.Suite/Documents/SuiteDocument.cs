namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Base class of a typed index document. Each public property with a setter or init accessor is one index field,
/// named after the property unless <see cref="SuiteFieldAttribute"/> says otherwise. Write instances with
/// <see cref="SuiteDocumentWriter{T}"/> inside a Kentico indexing strategy.
/// </summary>
/// <remarks>
/// The other properties declared here hold the fields Kentico adds to every document itself, after the strategy maps it.
/// The writer never writes them, except <see cref="Url"/> when it is set; it always writes <see cref="Access"/>.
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

    /// <summary>
    /// Who may see the document, written as the <see cref="SuiteAccess.FieldName"/> field and never read back from hits. Set it from the indexed
    /// item's own membership access (<see cref="SuiteAccess.Of(CMS.ContentEngine.IContentItemFieldsSource)"/>), as Kentico's page check does, and
    /// leave secured linked items out of the document's text (<see cref="SuiteAccess.IsSecured"/>). When null, an unsecured item is
    /// <see cref="SuiteAccess.Public"/> and a secured one <see cref="SuiteAccess.Nobody"/>; a secured item is never written as public.
    /// </summary>
    public SuiteAccess? Access { get; init; }
}
