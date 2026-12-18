using System.Linq.Expressions;
using System.Reflection;

using Kentico.Xperience.Lucene.Core;

using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>The CLR value type a document field holds, after unwrapping nullables and collections.</summary>
public enum SuiteValueType
{
    /// <summary><see cref="string"/>.</summary>
    String,

    /// <summary><see cref="bool"/>.</summary>
    Boolean,

    /// <summary><see cref="System.Guid"/>.</summary>
    Guid,

    /// <summary><see cref="int"/>.</summary>
    Int32,

    /// <summary><see cref="long"/>.</summary>
    Int64,

    /// <summary><see cref="float"/>.</summary>
    Single,

    /// <summary><see cref="double"/>.</summary>
    Double,

    /// <summary><see cref="decimal"/>, indexed as a double.</summary>
    Decimal,

    /// <summary><see cref="System.DateTime"/>, indexed as UTC ticks.</summary>
    DateTime,
}

/// <summary>One mapped property of a document type.</summary>
/// <param name="Name">The Lucene field name.</param>
/// <param name="Property">The property it comes from.</param>
/// <param name="Kind">The kind from the property's attribute, else from its type.</param>
/// <param name="ValueType">The scalar value type.</param>
/// <param name="Stored">Whether the value is stored.</param>
/// <param name="Facet">Whether each value is also a facet value.</param>
/// <param name="MultiValued">Whether the property is a string collection.</param>
/// <param name="Display">Whether searches created in the admin may show the stored value to visitors.</param>
/// <param name="AsList">Whether a string collection is bound as a <see cref="List{T}"/> rather than an array.</param>
/// <param name="Semantic">Whether the value is part of the document's embedding input.</param>
/// <param name="Getter">Reads the property's value, boxed; null when the property is null.</param>
/// <param name="Setter">Sets the property from a boxed value of the property type (init accessors included).</param>
internal sealed record SuiteDocumentField(
    string Name,
    PropertyInfo Property,
    SuiteFieldKind Kind,
    SuiteValueType ValueType,
    bool Stored,
    bool Facet,
    bool MultiValued,
    bool Display,
    bool AsList,
    bool Semantic,
    Func<object, object?> Getter,
    Action<object, object?> Setter);

/// <summary>The validated field plan of one document type, built once per type on first use.</summary>
/// <typeparam name="T">The document type.</typeparam>
internal static class SuiteDocumentMap<T>
    where T : SuiteDocument, new()
{
    private static readonly Lazy<(IReadOnlyList<SuiteDocumentField> Fields, string? Error)> plan =
        new(() => SuiteDocumentMapBuilder.Build(typeof(T)), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Returns the type's fields.</summary>
    /// <exception cref="InvalidOperationException">When the type is invalid; the same message on every call.</exception>
    public static IReadOnlyList<SuiteDocumentField> Fields =>
        plan.Value.Error is { } error ? throw new InvalidOperationException(error) : plan.Value.Fields;
}

/// <summary>Builds and validates the field plan of a document type.</summary>
internal static class SuiteDocumentMapBuilder
{
    /// <summary>
    /// Field names every document gets from Kentico or the writer; <c>Url</c> is allowed only on <see cref="SuiteDocument.Url"/>, the access
    /// field only from <see cref="SuiteDocument.Access"/>, and the embedding field only from the writer's embedding generator.
    /// </summary>
    private static readonly HashSet<string> ReservedNames =
    [
        BaseDocumentProperties.ITEM_GUID,
        BaseDocumentProperties.LANGUAGE_NAME,
        BaseDocumentProperties.CONTENT_TYPE_NAME,
        BaseDocumentProperties.URL,
        SuiteAccess.FieldName,
        SuiteEmbedding.FieldName,
        SuiteEmbedding.ModelFieldName,
    ];

    private static readonly Dictionary<Type, SuiteValueType> ScalarTypes = new()
    {
        [typeof(string)] = SuiteValueType.String,
        [typeof(bool)] = SuiteValueType.Boolean,
        [typeof(Guid)] = SuiteValueType.Guid,
        [typeof(int)] = SuiteValueType.Int32,
        [typeof(long)] = SuiteValueType.Int64,
        [typeof(float)] = SuiteValueType.Single,
        [typeof(double)] = SuiteValueType.Double,
        [typeof(decimal)] = SuiteValueType.Decimal,
        [typeof(DateTime)] = SuiteValueType.DateTime,
    };

    /// <summary>
    /// Maps every public instance property of <paramref name="type"/> that has a getter and a public setter or init
    /// accessor, except those declared on <see cref="SuiteDocument"/> and those marked ignored.
    /// </summary>
    /// <param name="type">The document type.</param>
    /// <returns>The fields, or an error naming the type and listing every problem (the fields are then empty).</returns>
    public static (IReadOnlyList<SuiteDocumentField> Fields, string? Error) Build(Type type)
    {
        var fields = new List<SuiteDocumentField>();
        var errors = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.DeclaringType == typeof(SuiteDocument)
                || property.GetIndexParameters().Length > 0
                || property.GetMethod?.IsPublic != true
                || property.SetMethod?.IsPublic != true)
            {
                continue;
            }

            if (property.IsDefined(typeof(SuiteIgnoreAttribute), inherit: true))
            {
                continue;
            }

            // AllowMultiple only stops one attribute class from repeating, so two different kind attributes are caught here.
            var attributes = property.GetCustomAttributes<SuiteFieldAttribute>(inherit: true).ToList();
            if (attributes.Count > 1)
            {
                errors.Add($"{property.Name}: give it one kind attribute, not {string.Join(" and ", attributes.Select(attribute => attribute.GetType().Name))}.");
                continue;
            }

            var attribute = attributes.FirstOrDefault();
            var name = attribute?.Name ?? property.Name;
            var problem = Validate(property, attribute, name, out var field);
            if (problem is not null)
            {
                errors.Add($"{property.Name}: {problem}");
                continue;
            }

            if (names.TryGetValue(name, out var other))
            {
                errors.Add($"{property.Name}: field name '{name}' is already used by {other}.");
                continue;
            }

            names[name] = property.Name;
            fields.Add(field!);
        }

        return errors.Count == 0
            ? (fields, null)
            : ([], $"Document type {type.FullName} is not a valid Suite document:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
    }

    /// <summary>Checks one property and resolves its field.</summary>
    /// <param name="property">The property.</param>
    /// <param name="attribute">Its attribute, if any.</param>
    /// <param name="name">The resolved field name.</param>
    /// <param name="field">The field when valid; otherwise null.</param>
    /// <returns>A description of the problem, or null when the property is valid.</returns>
    private static string? Validate(PropertyInfo property, SuiteFieldAttribute? attribute, string name, out SuiteDocumentField? field)
    {
        field = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            return "the field name is empty.";
        }

        if (ReservedNames.Contains(name))
        {
            return $"'{name}' is a field every document gets; use another name.";
        }

        if (!TryGetValueType(property.PropertyType, out var valueType, out var multiValued))
        {
            return $"type {property.PropertyType.Name} is not supported (string, bool, Guid, int, long, float, double, decimal and DateTime, nullable or not; string collections as string[], List<string> or an interface string[] implements, such as IReadOnlyList<string>).";
        }

        var kind = attribute?.Kind ?? Infer(valueType, multiValued);
        var stored = attribute?.IsStored ?? true;
        var facet = attribute?.IsFacet ?? false;
        var display = attribute?.IsDisplay ?? false;
        var compatible = kind switch
        {
            SuiteFieldKind.Text => valueType == SuiteValueType.String,
            SuiteFieldKind.Keyword => valueType is SuiteValueType.String or SuiteValueType.Boolean or SuiteValueType.Guid,
            SuiteFieldKind.Number => !multiValued && valueType is SuiteValueType.Int32 or SuiteValueType.Int64 or SuiteValueType.Single
                or SuiteValueType.Double or SuiteValueType.Decimal or SuiteValueType.DateTime,
            SuiteFieldKind.StoredOnly => true,
            _ => false,
        };
        if (!compatible)
        {
            return $"kind {kind} does not fit type {property.PropertyType.Name}.";
        }

        if (facet && valueType != SuiteValueType.String)
        {
            return "Facet needs a string or string collection property.";
        }

        // A flag that could never take effect is a mistake in the declaration, not a setting to ignore.
        if (display && (!stored || valueType != SuiteValueType.String))
        {
            return "Display needs a stored string or string collection property.";
        }

        field = new SuiteDocumentField(name, property, kind, valueType, stored, facet, multiValued, display, property.PropertyType == typeof(List<string>),
            attribute?.IsSemantic ?? false, CompileGetter(property), CompileSetter(property));
        return null;
    }

    /// <summary>
    /// Resolves the scalar type of a supported property type. String collections are supported only in shapes a search hit can be read back
    /// into: <c>string[]</c>, <see cref="List{T}"/> of string, or an interface that <c>string[]</c> implements.
    /// </summary>
    /// <param name="type">The property type.</param>
    /// <param name="valueType">The scalar value type when supported.</param>
    /// <param name="multiValued">Whether the type is a string collection.</param>
    /// <returns>Whether the type is supported.</returns>
    private static bool TryGetValueType(Type type, out SuiteValueType valueType, out bool multiValued)
    {
        multiValued = false;
        if (ScalarTypes.TryGetValue(Nullable.GetUnderlyingType(type) ?? type, out valueType))
        {
            return true;
        }

        multiValued = type == typeof(string[]) || type == typeof(List<string>) || (type.IsInterface && type.IsAssignableFrom(typeof(string[])));
        valueType = SuiteValueType.String;
        return multiValued;
    }

    /// <summary>The default kind of a value type.</summary>
    /// <param name="valueType">The scalar value type.</param>
    /// <param name="multiValued">Whether the property is a string collection.</param>
    /// <returns>The inferred kind.</returns>
    private static SuiteFieldKind Infer(SuiteValueType valueType, bool multiValued) => valueType switch
    {
        SuiteValueType.String => multiValued ? SuiteFieldKind.Keyword : SuiteFieldKind.Text,
        SuiteValueType.Boolean or SuiteValueType.Guid => SuiteFieldKind.Keyword,
        _ => SuiteFieldKind.Number,
    };

    /// <summary>Compiles a boxed getter for <paramref name="property"/>, so writing reflects nothing per document.</summary>
    /// <param name="property">The property.</param>
    /// <returns>A delegate taking the document as <see cref="object"/>.</returns>
    private static Func<object, object?> CompileGetter(PropertyInfo property)
    {
        var instance = Expression.Parameter(typeof(object), "document");
        var body = Expression.Convert(Expression.Property(Expression.Convert(instance, property.DeclaringType!), property), typeof(object));
        return Expression.Lambda<Func<object, object?>>(body, instance).Compile();
    }

    /// <summary>Compiles a boxed setter for <paramref name="property"/>, calling its set or init accessor, so binding reflects nothing per hit.</summary>
    /// <param name="property">The property; it must have a public set or init accessor.</param>
    /// <returns>A delegate taking the document and the value as <see cref="object"/>; the value must be of the property type, or null.</returns>
    internal static Action<object, object?> CompileSetter(PropertyInfo property)
    {
        var instance = Expression.Parameter(typeof(object), "document");
        var value = Expression.Parameter(typeof(object), "value");
        var body = Expression.Call(Expression.Convert(instance, property.DeclaringType!), property.SetMethod!, Expression.Convert(value, property.PropertyType));
        return Expression.Lambda<Action<object, object?>>(body, instance, value).Compile();
    }
}
