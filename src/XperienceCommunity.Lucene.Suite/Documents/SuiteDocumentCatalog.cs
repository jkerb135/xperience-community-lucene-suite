using System.ComponentModel;
using System.Reflection;
using System.Text.RegularExpressions;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Filters;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>The kinds of visitor filter a field can carry, each one a shipped filter type.</summary>
[Flags]
internal enum SuiteFilterKinds
{
    /// <summary>No filter.</summary>
    None = 0,

    /// <summary>A list of values (<see cref="FacetFilter"/>).</summary>
    Values = 1,

    /// <summary>A range (<see cref="RangeFilter"/>).</summary>
    Range = 2,

    /// <summary>Yes/no (<see cref="BooleanFilter"/>).</summary>
    YesNo = 4,

    /// <summary>A sort option (<see cref="SortFilter"/>).</summary>
    Sort = 8,
}

/// <summary>One field of a <see cref="SuiteDocumentCatalog"/>.</summary>
/// <param name="Field">The field as the writer indexes it: name, kind, value type, stored and facet flags.</param>
/// <param name="DisplayName">The name shown to people: the property's <see cref="DisplayNameAttribute"/>, else its name split into words; never empty.</param>
/// <param name="Allowed">The filter kinds whose own field rules accept the field.</param>
internal sealed record SuiteCatalogField(SuiteFieldInfo Field, string DisplayName, SuiteFilterKinds Allowed)
{
    /// <summary>Whether a show-only restriction may test the field: a Keyword string field, whose values are exact, case-sensitive terms.</summary>
    public bool ShowOnly => Field is { Kind: SuiteFieldKind.Keyword, ValueType: SuiteValueType.String };

    /// <summary>Whether a search created in the admin may show the field to visitors as a result's title or summary: a stored string field its developer marked for display.</summary>
    public bool HitText => Field is { Stored: true, ValueType: SuiteValueType.String, Display: true };
}

/// <summary>
/// Code that needs a document type as a type argument, run by <see cref="SuiteDocumentCatalog.Invoke{TResult}"/> with the catalog's type,
/// so callers holding only a catalog never reflect over generic methods.
/// </summary>
/// <typeparam name="TResult">What the code returns.</typeparam>
internal interface ISuiteDocumentFunc<out TResult>
{
    /// <summary>Runs the code for one document type.</summary>
    /// <typeparam name="TDocument">The catalog's document type.</typeparam>
    /// <returns>The code's result.</returns>
    TResult Invoke<TDocument>()
        where TDocument : SuiteDocument, new();
}

/// <summary>
/// The fields of one document type as people choose from them: the typed fields of the document map plus Kentico's <c>ContentTypeName</c>,
/// each with its display name and the filter kinds it allows.
/// </summary>
internal abstract partial class SuiteDocumentCatalog
{
    /// <summary>Builds the catalog of a document type's fields.</summary>
    /// <param name="documentType">The document type.</param>
    /// <param name="fields">Its mapped fields.</param>
    private protected SuiteDocumentCatalog(Type documentType, IReadOnlyList<SuiteDocumentField> fields)
    {
        DocumentType = documentType;

        // Kentico indexes ContentTypeName as a stored term on every document; the writer never maps it, so it is added here.
        var contentType = typeof(SuiteDocument).GetProperty(nameof(SuiteDocument.ContentTypeName))!;
        var described = fields.Select(field => (Info: SuiteFieldInfo.From(field), field.Property))
            .Append((Info: new SuiteFieldInfo(BaseDocumentProperties.CONTENT_TYPE_NAME, contentType.Name, SuiteFieldKind.Keyword, SuiteValueType.String,
                Stored: true, Facet: false, MultiValued: false), Property: contentType))
            .ToList();
        // A search definition's filters see the document map's fields only, so the kinds are checked against those, never ContentTypeName.
        var mapped = fields.Select(SuiteFieldInfo.From).ToList();
        Fields = [.. described.Select(field => new SuiteCatalogField(field.Info, DisplayName(field.Property), AllowedKinds(field.Info, mapped)))];
    }

    /// <summary>The catalog of an index whose strategy has no registered document: a document type without fields of its own.</summary>
    public static SuiteDocumentCatalog Fallback => SuiteDocumentCatalog<SuiteFallbackDocument>.Instance;

    /// <summary>The document type.</summary>
    public Type DocumentType { get; }

    /// <summary>The fields, in the document type's property order, then <c>ContentTypeName</c>.</summary>
    public IReadOnlyList<SuiteCatalogField> Fields { get; }

    /// <summary>Finds a field by its Lucene name.</summary>
    /// <param name="name">The field name, matched case-sensitively like Lucene field names.</param>
    /// <returns>The field, or null when the catalog has none of that name.</returns>
    public SuiteCatalogField? Field(string name) => Fields.FirstOrDefault(field => string.Equals(field.Field.Name, name, StringComparison.Ordinal));

    /// <summary>Runs <paramref name="func"/> with the catalog's document type as its type argument.</summary>
    /// <typeparam name="TResult">What <paramref name="func"/> returns.</typeparam>
    /// <param name="func">The code to run.</param>
    /// <returns>Its result.</returns>
    public abstract TResult Invoke<TResult>(ISuiteDocumentFunc<TResult> func);

    /// <summary>
    /// The filter kinds whose shipped filter type accepts <paramref name="field"/>, found by running that type's own declaration check, so the
    /// catalog never offers a filter the search definition would refuse.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <param name="all">The document map's fields, which a sort option's check looks its field up in.</param>
    /// <returns>The allowed kinds.</returns>
    private static SuiteFilterKinds AllowedKinds(SuiteFieldInfo field, IReadOnlyList<SuiteFieldInfo> all) =>
        (Accepts(new FacetFilter(), field, all, new NoFilterProperties()) ? SuiteFilterKinds.Values : SuiteFilterKinds.None)
        | (Accepts(new RangeFilter(), field, all, new RangeFilterProperties()) ? SuiteFilterKinds.Range : SuiteFilterKinds.None)
        | (Accepts(new BooleanFilter(), field, all, new NoFilterProperties()) ? SuiteFilterKinds.YesNo : SuiteFilterKinds.None)
        | (Accepts(new SortFilter(), field, all, new SortFilterProperties().Option("sort", field.Name)) ? SuiteFilterKinds.Sort : SuiteFilterKinds.None);

    /// <summary>Whether a filter type's declaration check passes for a declaration on <paramref name="field"/>.</summary>
    /// <typeparam name="TValue">The filter type's value.</typeparam>
    /// <typeparam name="TProperties">The filter type's settings.</typeparam>
    /// <param name="type">The filter type.</param>
    /// <param name="field">The field.</param>
    /// <param name="all">The document map's fields.</param>
    /// <param name="properties">Settings that pass on their own, so only the field decides.</param>
    /// <returns>True when the check reports no problem.</returns>
    private static bool Accepts<TValue, TProperties>(SearchFilterType<TValue, TProperties> type, SuiteFieldInfo field, IReadOnlyList<SuiteFieldInfo> all, TProperties properties)
        where TProperties : class, new()
    {
        var errors = new List<string>();
        type.Validate(new SearchFilterDeclaration<TProperties>("field", type.GetType(), field, all, [], null, properties), errors);
        return errors.Count == 0;
    }

    /// <summary>The name shown to people for a property: its non-blank <see cref="DisplayNameAttribute"/>, else its name split into words in sentence case.</summary>
    /// <param name="property">The document property.</param>
    /// <returns>The display name; never empty.</returns>
    private static string DisplayName(PropertyInfo property)
    {
        if (property.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName is { } declared && !string.IsNullOrWhiteSpace(declared))
        {
            return declared.Trim();
        }

        // "InStock" → "In stock", "PriceUSD" → "Price USD", "added_on" → "Added on"; acronyms keep their case.
        var words = WordBoundary().Split(property.Name.Replace('_', ' '))
            .SelectMany(part => part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select((word, index) => index == 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word.All(char.IsUpper) ? word : word.ToLowerInvariant())
            .ToList();
        return words.Count == 0 ? property.Name : string.Join(' ', words);
    }

    /// <summary>Where a property name starts a new word: before an upper-case letter after a lower-case letter or digit, and before the last capital of an acronym followed by a lower-case letter.</summary>
    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.CultureInvariant)]
    private static partial Regex WordBoundary();
}

/// <summary>The catalog of <typeparamref name="TDocument"/>, built once per type on first use.</summary>
/// <typeparam name="TDocument">The document type.</typeparam>
internal sealed class SuiteDocumentCatalog<TDocument> : SuiteDocumentCatalog
    where TDocument : SuiteDocument, new()
{
    private static readonly Lazy<SuiteDocumentCatalog<TDocument>> instance = new(() => new(), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Builds the catalog from the type's document map.</summary>
    /// <exception cref="InvalidOperationException">When <typeparamref name="TDocument"/> is not a valid Suite document.</exception>
    private SuiteDocumentCatalog()
        : base(typeof(TDocument), SuiteDocumentMap<TDocument>.Fields)
    {
    }

    /// <summary>The type's catalog.</summary>
    /// <exception cref="InvalidOperationException">When <typeparamref name="TDocument"/> is not a valid Suite document; the same message on every call.</exception>
    public static SuiteDocumentCatalog<TDocument> Instance => instance.Value;

    /// <inheritdoc />
    public override TResult Invoke<TResult>(ISuiteDocumentFunc<TResult> func) => func.Invoke<TDocument>();
}

/// <summary>The document type of an index whose strategy has no registered document: Kentico's base fields only.</summary>
internal sealed class SuiteFallbackDocument : SuiteDocument;

/// <summary>A document type registered for an indexing strategy with <c>AddLuceneSuiteStrategyDocument</c>.</summary>
/// <param name="Strategy">The indexing strategy type.</param>
/// <param name="Catalog">The catalog of the document type its indexes hold.</param>
/// <param name="SearchServiceType">The search service of the searches created in the admin on its indexes; null for the site-wide service.</param>
internal sealed record SuiteStrategyDocument(Type Strategy, SuiteDocumentCatalog Catalog, Type? SearchServiceType);

/// <summary>Finds the document catalog of an index through its indexing strategy, so indexes created later in Kentico's Lucene app are covered too.</summary>
/// <param name="indexes">Kentico's indexes.</param>
/// <param name="registrations">The registered strategy documents; at most one per strategy.</param>
internal sealed class SuiteDocumentCatalogs(ILuceneIndexManager indexes, IEnumerable<SuiteStrategyDocument> registrations)
{
    private readonly Dictionary<Type, SuiteStrategyDocument> byStrategy = registrations.ToDictionary(registration => registration.Strategy);

    /// <summary>The catalog of the document type registered for the index's strategy.</summary>
    /// <param name="indexName">The Kentico index name.</param>
    /// <returns>The catalog; <see cref="SuiteDocumentCatalog.Fallback"/> when the index's strategy has no registered document; null when the index does not exist.</returns>
    public SuiteDocumentCatalog? ForIndex(string indexName) =>
        indexes.GetIndex(indexName) is not { } index ? null
        : byStrategy.TryGetValue(index.LuceneIndexingStrategyType, out var registration) ? registration.Catalog
        : SuiteDocumentCatalog.Fallback;

    /// <summary>The search service registered for the index's strategy, which searches created in the admin on the index run through.</summary>
    /// <param name="indexName">The Kentico index name.</param>
    /// <returns>The service type; null when the index does not exist, its strategy has no registered document, or the registration uses the site-wide service.</returns>
    public Type? SearchServiceType(string indexName) =>
        indexes.GetIndex(indexName) is { } index && byStrategy.TryGetValue(index.LuceneIndexingStrategyType, out var registration) ? registration.SearchServiceType : null;
}
