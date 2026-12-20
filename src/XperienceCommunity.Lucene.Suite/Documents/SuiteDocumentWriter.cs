using System.Globalization;
using System.Text;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Turns <typeparamref name="T"/> instances into Lucene documents inside a Kentico indexing strategy: return
/// <see cref="Write"/> from <c>MapToLuceneDocumentOrNull</c> and <see cref="CreateFacetsConfig"/> from
/// <c>FacetsConfigFactory</c>. Kentico then adds its own fields (<c>ItemGuid</c>, <c>LanguageName</c>,
/// <c>ContentTypeName</c>, <c>Url</c>) and builds the facets. Every document also gets the <see cref="SuiteAccess.FieldName"/> field
/// from <see cref="SuiteDocument.Access"/>. To search by meaning, set <see cref="Embeddings"/> and return <see cref="WriteAsync"/> instead.
/// </summary>
/// <typeparam name="T">The document type.</typeparam>
public sealed class SuiteDocumentWriter<T>
    where T : SuiteDocument, new()
{
    // One warning per document type per process: a strategy that never sets Access would otherwise log once per secured item.
    private static int securedWithoutAccessReported;

    // One warning per document type per process: a provider that is down would otherwise log once per item of a rebuild.
    private static int embeddingFailureReported;

    private readonly IReadOnlyList<SuiteDocumentField> fields;
    private readonly SuiteDocumentField[] semanticFields;
    private readonly string[] indexedFields;
    private readonly int maxEmbeddingCharacters = 2000;

    /// <summary>Creates a writer for <typeparamref name="T"/>; the type is validated once per process.</summary>
    /// <exception cref="InvalidOperationException">When <typeparamref name="T"/> is not a valid document type; the message lists every problem.</exception>
    public SuiteDocumentWriter()
    {
        fields = SuiteDocumentMap<T>.Fields;
        semanticFields = [.. fields.Where(field => field.Semantic)];
        indexedFields = [SuiteAccess.FieldName, .. fields.Where(field => field.Kind != SuiteFieldKind.StoredOnly).Select(field => field.Name)];
    }

    /// <summary>
    /// Whether every document also gets a <c>ContentTypeName</c> facet value (the item's content type), for counting
    /// results per type. Off by default: searches return every facet dimension, so facet lists would show it.
    /// </summary>
    public bool IncludeContentTypeFacet { get; init; }

    /// <summary>
    /// Receives the warning, once per document type per process, that a secured item was written as visible to nobody because its document
    /// had no access that requires sign-in. The warning names the document type and item GUID only. Without a logger it is not reported.
    /// </summary>
    public ILogger? Logger { get; init; }

    /// <summary>
    /// The site's embeddings, from dependency injection: <see cref="WriteAsync"/> stores one for each document with semantic fields
    /// (<see cref="SuiteTextFieldAttribute.Semantic"/>). Null, the default, stores none, and neither does a site without a generator. The generator
    /// receives the semantic fields' text, so a hosted provider receives the indexed content of the documents a visitor who is not signed in may
    /// see, and of the others only with <see cref="SuiteSemanticOptions.EmbedSecuredDocuments"/>.
    /// </summary>
    public SuiteDocumentEmbeddings? Embeddings { get; init; }

    /// <summary>
    /// Most characters of a document's semantic text sent to <see cref="Embeddings"/>, counted on the plain text after markup is removed; longer
    /// text is cut at the last whitespace before the limit. Default 2000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxEmbeddingCharacters
    {
        get => maxEmbeddingCharacters;
        init => maxEmbeddingCharacters = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(MaxEmbeddingCharacters), value, "Must be at least 1.");
    }

    /// <summary>Builds the Lucene document of <paramref name="document"/>.</summary>
    /// <param name="document">The values to index. Null values and empty collections add no field.</param>
    /// <param name="item">The item Kentico is indexing; its content type feeds the optional content type facet.</param>
    /// <returns>A new document; add raw fields to it for anything the writer does not cover.</returns>
    /// <remarks>
    /// A secured item (<see cref="IIndexEventItemModel.IsSecured"/>) whose document has no <see cref="SuiteDocument.Access"/>, or
    /// <see cref="SuiteAccess.Public"/>, is written as <see cref="SuiteAccess.Nobody"/> and reported to <see cref="Logger"/>.
    /// </remarks>
    public Document Write(T document, IIndexEventItemModel item) => Build(document, item).Document;

    /// <summary>Builds the Lucene document of <paramref name="document"/>, as <see cref="Write"/> describes.</summary>
    /// <param name="document">The values to index.</param>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <returns>The document and the access written into it.</returns>
    private (Document Document, SuiteAccess Access) Build(T document, IIndexEventItemModel item)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(item);

        var result = new Document();
        foreach (var field in fields)
        {
            switch (field.Getter(document))
            {
                case null:
                    break;
                case IEnumerable<string> values when field.MultiValued:
                    foreach (var value in values)
                    {
                        AddString(result, field, value);
                    }

                    break;
                case var value:
                    Add(result, field, value);
                    break;
            }
        }

        if (!string.IsNullOrEmpty(document.Url))
        {
            // Kentico adds its own Url only when the document has none.
            result.Add(new StringField(BaseDocumentProperties.URL, document.Url, Field.Store.YES));
        }

        if (IncludeContentTypeFacet && !string.IsNullOrEmpty(item.ContentTypeName))
        {
            result.Add(new FacetField(BaseDocumentProperties.CONTENT_TYPE_NAME, item.ContentTypeName));
        }

        var access = Access(document, item);
        foreach (var token in access.Tokens)
        {
            result.Add(new StringField(SuiteAccess.FieldName, token, Field.Store.NO));
        }

        return (result, access);
    }

    /// <summary>
    /// Builds the Lucene document of <paramref name="document"/> like <see cref="Write"/> and, when <see cref="Embeddings"/> is set and the document
    /// has semantic text, adds its embedding as the <see cref="SuiteEmbedding.FieldName"/> field, with the generator's model id, when it reports
    /// one, as <see cref="SuiteEmbedding.ModelFieldName"/>. The generator receives plain text: HTML in the
    /// semantic fields (rich text) is sent without its tags, scripts and styles, with entities decoded. A document a visitor who is not signed in
    /// may not see (members-only, role-restricted, written as visible to nobody, or hidden by an access filter registered for the index) gets no
    /// embedding, so its text never reaches the provider, unless <see cref="SuiteSemanticOptions.EmbedSecuredDocuments"/> is on; it is still found by its words.
    /// </summary>
    /// <param name="document">The values to index.</param>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <param name="context">The index the document is for, as Kentico passes it to the strategy; its access filters are asked.</param>
    /// <param name="cancellationToken">Cancels the embedding call.</param>
    /// <returns>
    /// A new document; without an embedding when the generator fails or takes longer than <see cref="SuiteSemanticOptions.DocumentTimeout"/>, or the
    /// access filters cannot be asked, which is reported to <see cref="Logger"/> once per document type.
    /// </returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    /// <remarks>
    /// Calls the generator once per document, with <see cref="SuiteEmbeddingPurpose.Document"/> as the purpose. An access filter sees the fields this
    /// writer and Kentico add, not those the strategy adds to the returned document, and a document whose visibility changes later keeps what it
    /// was indexed with until it is indexed again.
    /// </remarks>
    public async Task<Document> WriteAsync(T document, IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken = default)
    {
        var (result, access) = Build(document, item);
        ArgumentNullException.ThrowIfNull(context);
        // Public as the search sees it: the access holds a token of a visitor who is not signed in.
        bool isPublic = access.Tokens.Intersect(SuiteAccess.VisitorTokens(false, []), StringComparer.Ordinal).Any();
        if (Embeddings is not { Generator: { } generator, Semantic: var semantic }
            || !isPublic && !semantic.EmbedSecuredDocuments
            || EmbeddingInput(document) is not { Length: > 0 } input)
        {
            return result;
        }

        try
        {
            // Inside the try: filters that cannot even be asked leave the document without an embedding, never out of the index.
            if (!semantic.EmbedSecuredDocuments && !Embeddings.Filters().ShowsEveryone(context.IndexName, result, item, indexedFields))
            {
                return result;
            }

            // The generator gets the timeout through its token; WaitAsync stops waiting for one that ignores it.
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(semantic.DocumentTimeout);
            var vector = await generator.GenerateVectorAsync(input, SuiteEmbeddingPurpose.Options(SuiteEmbeddingPurpose.Document), timeoutSource.Token)
                .WaitAsync(semantic.DocumentTimeout, cancellationToken);
            result.Add(new StoredField(SuiteEmbedding.FieldName, SuiteEmbedding.Encode(vector.Span)
                ?? throw new InvalidOperationException("The embedding generator returned an empty, zero or non-finite vector.")));
            // The model is stored with the vector, so searches never compare it with another model's embeddings.
            if (SuiteEmbedding.ModelId(generator) is { } model)
            {
                result.Add(new StoredField(SuiteEmbedding.ModelFieldName, model));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (Logger is not null && Interlocked.Exchange(ref embeddingFailureReported, 1) == 0)
            {
                // Type names only: a provider's exception message may quote the document's text.
                Logger.LogWarning(
                    "Lucene Suite indexed item {ItemGuid} without an embedding: asking the access filters or generating the embedding of its {DocumentType} document failed ({ExceptionType}). It is still found by its words. Further failures of this document type are not reported.",
                    item.ItemGuid, typeof(T).Name, exception.GetType().FullName);
            }
        }

        return result;
    }

    /// <summary>
    /// The text the embedding of <paramref name="document"/> is generated from: the plain text (<see cref="SuiteEmbedding.PlainText"/>) of the
    /// non-blank values of its semantic fields in declaration order, joined with a blank line and cut to <see cref="MaxEmbeddingCharacters"/>.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>The text; empty when the type has no semantic field or they hold no text.</returns>
    internal string EmbeddingInput(T document)
    {
        var text = new StringBuilder();
        foreach (var field in semanticFields)
        {
            IEnumerable<string?> values = field.Getter(document) switch
            {
                string value => [value],
                IEnumerable<string?> list => list,
                _ => [],
            };
            foreach (string? value in values)
            {
                if (string.IsNullOrWhiteSpace(value) || text.Length > maxEmbeddingCharacters || SuiteEmbedding.PlainText(value) is not { Length: > 0 } plain)
                {
                    continue;
                }

                text.Append(text.Length > 0 ? "\n\n" : string.Empty).Append(plain);
            }
        }

        return Cut(text.ToString(), maxEmbeddingCharacters);
    }

    /// <summary>Cuts <paramref name="text"/> to at most <paramref name="max"/> characters, at the last whitespace before the limit when there is one.</summary>
    /// <param name="text">The text.</param>
    /// <param name="max">The most characters to keep.</param>
    /// <returns>The text, or its start without trailing whitespace; never half of a surrogate pair.</returns>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        // The character at max is the first one cut; whitespace there means the word before it is whole.
        int end = max;
        while (end > 0 && !char.IsWhiteSpace(text[end]))
        {
            end--;
        }

        if (end == 0)
        {
            end = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        }

        return text[..end].TrimEnd();
    }

    /// <summary>Creates the facet configuration for <typeparamref name="T"/>, with every multi-valued facet marked as such.</summary>
    /// <returns>A new configuration the strategy may extend.</returns>
    public FacetsConfig CreateFacetsConfig()
    {
        var config = new FacetsConfig();
        foreach (var field in fields.Where(field => field.Facet && field.MultiValued))
        {
            config.SetMultiValued(field.Name, true);
        }

        return config;
    }

    /// <summary>
    /// The access written for <paramref name="document"/>: its own, else public for an unsecured item. A secured item without access that
    /// requires sign-in fails closed to <see cref="SuiteAccess.Nobody"/> and logs the first such item of the document type.
    /// </summary>
    /// <param name="document">The document being written.</param>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <returns>The access to write.</returns>
    private SuiteAccess Access(T document, IIndexEventItemModel item)
    {
        var access = document.Access ?? SuiteAccess.Public;
        if (!item.IsSecured || access != SuiteAccess.Public)
        {
            return access;
        }

        if (Logger is not null && Interlocked.Exchange(ref securedWithoutAccessReported, 1) == 0)
        {
            // Type and GUID only: titles and text of secured items must not reach the logs.
            Logger.LogWarning(
                "Lucene Suite indexed secured item {ItemGuid} as visible to nobody: its {DocumentType} document has no access that requires sign-in. Set SuiteDocument.Access in the indexing strategy, for example SuiteAccess.Of(page). Further items of this document type are not reported.",
                item.ItemGuid, typeof(T).Name);
        }

        return SuiteAccess.Nobody;
    }

    /// <summary>Adds one non-null scalar value.</summary>
    /// <param name="document">The document being built.</param>
    /// <param name="field">The field.</param>
    /// <param name="value">The boxed value.</param>
    private static void Add(Document document, SuiteDocumentField field, object value)
    {
        var store = field.Stored ? Field.Store.YES : Field.Store.NO;
        switch (value)
        {
            case string text:
                AddString(document, field, text);
                break;
            case bool flag:
                AddString(document, field, flag ? "true" : "false");
                break;
            case Guid guid:
                AddString(document, field, guid.ToString("D"));
                break;
            case int number when field.Kind == SuiteFieldKind.Number:
                document.Add(new Int32Field(field.Name, number, store));
                break;
            case long number when field.Kind == SuiteFieldKind.Number:
                document.Add(new Int64Field(field.Name, number, store));
                break;
            case float number when field.Kind == SuiteFieldKind.Number:
                document.Add(new SingleField(field.Name, number, store));
                break;
            case double number when field.Kind == SuiteFieldKind.Number:
                document.Add(new DoubleField(field.Name, number, store));
                break;
            case decimal number when field.Kind == SuiteFieldKind.Number:
                document.Add(new DoubleField(field.Name, (double)number, store));
                break;
            case DateTime date when field.Kind == SuiteFieldKind.Number:
                document.Add(new Int64Field(field.Name, UtcTicks(date), store));
                break;
            default:
                // StoredOnly numbers keep their numeric type, so hits read them back in invariant format.
                document.Add(value switch
                {
                    int number => new StoredField(field.Name, number),
                    long number => new StoredField(field.Name, number),
                    float number => new StoredField(field.Name, number),
                    double number => new StoredField(field.Name, number),
                    decimal number => new StoredField(field.Name, (double)number),
                    DateTime date => new StoredField(field.Name, UtcTicks(date)),
                    _ => new StoredField(field.Name, Convert.ToString(value, CultureInfo.InvariantCulture)),
                });
                break;
        }
    }

    /// <summary>Adds one string value as its kind's field, plus a facet value when the field is a facet.</summary>
    /// <param name="document">The document being built.</param>
    /// <param name="field">The field.</param>
    /// <param name="value">The value; null adds nothing, and an empty string adds no facet value.</param>
    private static void AddString(Document document, SuiteDocumentField field, string? value)
    {
        if (value is null)
        {
            return;
        }

        var store = field.Stored ? Field.Store.YES : Field.Store.NO;
        document.Add(field.Kind switch
        {
            SuiteFieldKind.Text => new TextField(field.Name, value, store),
            SuiteFieldKind.Keyword => new StringField(field.Name, value, store),
            _ => new StoredField(field.Name, value),
        });

        if (field.Facet && value.Length > 0)
        {
            document.Add(new FacetField(field.Name, value));
        }
    }

    /// <summary>UTC ticks of <paramref name="date"/>; an unspecified kind is taken as UTC.</summary>
    /// <param name="date">The date.</param>
    /// <returns>The ticks.</returns>
    private static long UtcTicks(DateTime date) => ServerTime.AsUtc(date).Ticks;
}
