using System.Globalization;
using System.Reflection;

using Kentico.Xperience.Lucene.Core;

using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>A search hit read back into its document type.</summary>
/// <typeparam name="T">The document type.</typeparam>
/// <param name="Document">The document, filled from the hit's stored fields and Kentico's base fields.</param>
/// <param name="Hit">The untyped hit: score, pin and every stored field as text.</param>
public sealed record SuiteSearchHit<T>(T Document, SuiteSearchHit Hit)
    where T : SuiteDocument, new();

/// <summary>Reads search hits back into typed documents.</summary>
public static class SuiteSearchHitExtensions
{
    /// <summary>
    /// Creates a <typeparamref name="T"/> per hit, in hit order, filling <see cref="SuiteDocument"/>'s properties from Kentico's fields and
    /// every stored field from the hit, parsed the way <see cref="SuiteDocumentWriter{T}"/> wrote it. A field that is missing or not stored
    /// keeps the value the constructor gave it. A stored value that cannot be converted keeps that value too, and is logged as a warning
    /// once per field and type per call, with a count and the first item's GUID but never the value. To bind an index that holds several
    /// document types, filter the hits by their <c>ContentTypeName</c> field first.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="hits">The hits, usually <see cref="SuiteSearchResponse.Hits"/>.</param>
    /// <param name="logger">Receives conversion warnings; without one, they are not reported.</param>
    /// <returns>One typed hit per hit.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="hits"/> is null.</exception>
    /// <exception cref="InvalidOperationException">When <typeparamref name="T"/> is not a valid document type; the message lists every problem.</exception>
    public static IReadOnlyList<SuiteSearchHit<T>> Bind<T>(this IEnumerable<SuiteSearchHit> hits, ILogger? logger = null)
        where T : SuiteDocument, new()
    {
        ArgumentNullException.ThrowIfNull(hits);
        var fields = SuiteDocumentMap<T>.Fields;
        var failures = new Dictionary<SuiteDocumentField, (int Count, Guid? FirstItem)>();
        var bound = new List<SuiteSearchHit<T>>();

        foreach (var hit in hits)
        {
            var document = new T();
            BaseFields.Set(document, hit);
            foreach (var field in fields)
            {
                if (!field.Stored || !hit.Fields.TryGetValue(field.Name, out var values) || values.Count == 0)
                {
                    continue;
                }

                if (!TryConvert(field, values, out var value))
                {
                    failures[field] = failures.TryGetValue(field, out var failure) ? (failure.Count + 1, failure.FirstItem) : (1, hit.ItemGuid);
                    continue;
                }

                field.Setter(document, value);
            }

            bound.Add(new SuiteSearchHit<T>(document, hit));
        }

        if (logger is not null)
        {
            foreach (var (field, failure) in failures)
            {
                // Field and type names only: stored values may hold visitor-facing content and are never logged.
                logger.LogWarning(
                    "Lucene Suite could not read {Count} stored value(s) of field {Field} as {Type} for document type {DocumentType} (first item {ItemGuid}); those properties keep their defaults. Rebuild the index after changing the document class.",
                    failure.Count, field.Name, field.ValueType, typeof(T).Name, failure.FirstItem);
            }
        }

        return bound;
    }

    /// <summary>Converts a field's stored text values to a boxed value of the property type.</summary>
    /// <param name="field">The field.</param>
    /// <param name="values">Its stored values, at least one; a single-valued property takes the first.</param>
    /// <param name="value">The converted value when successful.</param>
    /// <returns>Whether every value converted.</returns>
    private static bool TryConvert(SuiteDocumentField field, IReadOnlyList<string> values, out object? value)
    {
        if (field.MultiValued)
        {
            value = field.AsList ? new List<string>(values) : values.ToArray();
            return true;
        }

        try
        {
            value = Parse(field.ValueType, values[0]);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>Parses one stored value in the writer's format: invariant numbers, <c>true</c>/<c>false</c>, GUIDs and UTC ticks.</summary>
    /// <param name="type">The value type.</param>
    /// <param name="text">The stored text.</param>
    /// <returns>The boxed value.</returns>
    /// <exception cref="FormatException">When the text has the wrong format.</exception>
    /// <exception cref="OverflowException">When the number does not fit the type.</exception>
    /// <exception cref="ArgumentException">When ticks are outside the <see cref="DateTime"/> range.</exception>
    private static object Parse(SuiteValueType type, string text) => type switch
    {
        SuiteValueType.String => text,
        SuiteValueType.Boolean => bool.Parse(text),
        SuiteValueType.Guid => Guid.Parse(text),
        SuiteValueType.Int32 => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture),
        SuiteValueType.Int64 => long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture),
        SuiteValueType.Single => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
        SuiteValueType.Double => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
        SuiteValueType.Decimal => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
        SuiteValueType.DateTime => new DateTime(long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture), DateTimeKind.Utc),
        _ => throw new FormatException($"Unsupported value type {type}."),
    };

    /// <summary>Compiled setters for the properties <see cref="SuiteDocument"/> declares.</summary>
    private static class BaseFields
    {
        private static readonly Action<object, object?> ItemGuid = Setter(nameof(SuiteDocument.ItemGuid));
        private static readonly Action<object, object?> ContentTypeName = Setter(nameof(SuiteDocument.ContentTypeName));
        private static readonly Action<object, object?> LanguageName = Setter(nameof(SuiteDocument.LanguageName));
        private static readonly Action<object, object?> Url = Setter(nameof(SuiteDocument.Url));

        /// <summary>Sets the base properties from the hit: <c>ItemGuid</c> from the parsed hit (empty when missing), the rest from Kentico's stored fields.</summary>
        /// <param name="document">The new document.</param>
        /// <param name="hit">The hit.</param>
        public static void Set(SuiteDocument document, SuiteSearchHit hit)
        {
            ItemGuid(document, hit.ItemGuid ?? Guid.Empty);
            ContentTypeName(document, First(hit, BaseDocumentProperties.CONTENT_TYPE_NAME));
            LanguageName(document, First(hit, BaseDocumentProperties.LANGUAGE_NAME));
            Url(document, First(hit, BaseDocumentProperties.URL));
        }

        /// <summary>The first stored value of a field, or null.</summary>
        /// <param name="hit">The hit.</param>
        /// <param name="name">The field name.</param>
        /// <returns>The value, or null when the field is missing.</returns>
        private static string? First(SuiteSearchHit hit, string name) =>
            hit.Fields.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

        /// <summary>Compiles the setter of a <see cref="SuiteDocument"/> property.</summary>
        /// <param name="name">The property name.</param>
        /// <returns>The setter.</returns>
        private static Action<object, object?> Setter(string name) =>
            SuiteDocumentMapBuilder.CompileSetter(typeof(SuiteDocument).GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!);
    }
}
