using System.Globalization;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Turns <typeparamref name="T"/> instances into Lucene documents inside a Kentico indexing strategy: return
/// <see cref="Write"/> from <c>MapToLuceneDocumentOrNull</c> and <see cref="CreateFacetsConfig"/> from
/// <c>FacetsConfigFactory</c>. Kentico then adds its own fields (<c>ItemGuid</c>, <c>LanguageName</c>,
/// <c>ContentTypeName</c>, <c>Url</c>) and builds the facets.
/// </summary>
/// <typeparam name="T">The document type.</typeparam>
public sealed class SuiteDocumentWriter<T>
    where T : SuiteDocument, new()
{
    private readonly IReadOnlyList<SuiteDocumentField> fields;

    /// <summary>Creates a writer for <typeparamref name="T"/>; the type is validated once per process.</summary>
    /// <exception cref="InvalidOperationException">When <typeparamref name="T"/> is not a valid document type; the message lists every problem.</exception>
    public SuiteDocumentWriter() => fields = SuiteDocumentMap<T>.Fields;

    /// <summary>
    /// Whether every document also gets a <c>ContentTypeName</c> facet value (the item's content type), for counting
    /// results per type. Off by default: searches return every facet dimension, so facet lists would show it.
    /// </summary>
    public bool IncludeContentTypeFacet { get; init; }

    /// <summary>Builds the Lucene document of <paramref name="document"/>.</summary>
    /// <param name="document">The values to index. Null values and empty collections add no field.</param>
    /// <param name="item">The item Kentico is indexing; its content type feeds the optional content type facet.</param>
    /// <returns>A new document; add raw fields to it for anything the writer does not cover.</returns>
    public Document Write(T document, IIndexEventItemModel item)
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

        return result;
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
    private static long UtcTicks(DateTime date) =>
        (date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : date).Ticks;
}
