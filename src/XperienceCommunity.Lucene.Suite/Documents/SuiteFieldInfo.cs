namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>A read-only description of one field of a <see cref="SuiteDocument"/> type, as the writer indexes it.</summary>
/// <param name="Name">The Lucene field name (and facet dimension when <paramref name="Facet"/>).</param>
/// <param name="PropertyName">The document property it comes from.</param>
/// <param name="Kind">How the field is indexed.</param>
/// <param name="ValueType">The property's value type, nullables and collections unwrapped.</param>
/// <param name="Stored">Whether hits can read the value back.</param>
/// <param name="Facet">Whether each value is also a facet value.</param>
/// <param name="MultiValued">Whether the property is a string collection.</param>
public sealed record SuiteFieldInfo(
    string Name,
    string PropertyName,
    SuiteFieldKind Kind,
    SuiteValueType ValueType,
    bool Stored,
    bool Facet,
    bool MultiValued)
{
    /// <summary>Whether searches created in the admin may show the stored value to visitors as a result's title or summary.</summary>
    public bool Display { get; init; }

    /// <summary>Describes a mapped field.</summary>
    /// <param name="field">The field.</param>
    /// <returns>Its description.</returns>
    internal static SuiteFieldInfo From(SuiteDocumentField field) =>
        new(field.Name, field.Property.Name, field.Kind, field.ValueType, field.Stored, field.Facet, field.MultiValued) { Display = field.Display };
}
