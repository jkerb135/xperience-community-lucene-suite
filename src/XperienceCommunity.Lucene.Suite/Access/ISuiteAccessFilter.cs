namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>
/// Says which documents the current visitor may see by the site's own rule, such as a tenant, a license or a region. Register it with
/// <see cref="RegisterAccessFilterAttribute"/>; it then limits every search, suggestion, Did you mean and typo correction of its index, pins included.
/// </summary>
/// <remarks>
/// An instance is created for each search and each suggestion request through dependency injection, in a service scope of its own: scoped services
/// are not the web request's, so read the visitor from <c>IHttpContextAccessor</c>. For the admin's searches, and
/// for text sent to AI services, that request has only its scheme, host and website channel: no user, cookies, path, query string or session. Before a document's text is sent for embedding,
/// the filter is asked about that document alone, for a visitor of the page's website channel who is not signed in. Every other value of a request,
/// and the channel of an item that is not a web page, is not known: asking for it throws, and the document is not embedded. When <see cref="Build"/> throws, adds no condition or names a field the index does not hold, nothing is shown.
/// </remarks>
public interface ISuiteAccessFilter
{
    /// <summary>
    /// Adds the conditions a document must meet for the current visitor to see it. Conditions added to <paramref name="access"/> itself must all
    /// be met; use <see cref="SuiteAccessFilterBuilder.AnyOf"/> for alternatives.
    /// </summary>
    /// <param name="access">Takes the conditions; call <see cref="SuiteAccessFilterBuilder.Everything"/> to show every document.</param>
    /// <param name="context">The searched index, or the one a document is written for. It never holds the visitor's text, so what is visible does not depend on what is typed.</param>
    void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context);
}

/// <summary>What an <see cref="ISuiteAccessFilter"/> is asked about.</summary>
public sealed class SuiteAccessContext
{
    /// <summary>Keeps the searched index, language and fields.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="languageName">The searched language, or null for every language.</param>
    /// <param name="fields">The index's indexed field names.</param>
    internal SuiteAccessContext(string indexName, string? languageName, IReadOnlySet<string> fields) =>
        (IndexName, LanguageName, Fields) = (indexName, languageName, fields);

    /// <summary>Name of the searched index.</summary>
    public string IndexName { get; }

    /// <summary>Code name of the language searched, null for every language; for a document being indexed, its language.</summary>
    public string? LanguageName { get; }

    /// <summary>
    /// Names of the fields at least one document of the index holds, matched exactly; for a document being indexed, those its class declares
    /// and those Kentico adds. Asking for another field then throws: only a
    /// search knows what all documents of the index hold.
    /// </summary>
    public IReadOnlySet<string> Fields { get; }
}
