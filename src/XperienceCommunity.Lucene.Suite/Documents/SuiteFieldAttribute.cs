namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>How a <see cref="SuiteDocument"/> field is indexed, as resolved from its attribute or, without one, from its property type.</summary>
public enum SuiteFieldKind
{
    /// <summary>
    /// Analyzed full text (a Lucene <c>TextField</c>), searched word by word. It cannot be sorted on, and it cannot be a list-of-values or
    /// show-only field, because an exact value never matches analyzed text.
    /// </summary>
    Text = 1,

    /// <summary>
    /// One exact, case-sensitive value (a Lucene <c>StringField</c>), for equality filters and sorting.
    /// <see cref="bool"/> is written as <c>true</c>/<c>false</c>, <see cref="Guid"/> in lowercase <c>D</c> format.
    /// </summary>
    Keyword = 2,

    /// <summary>
    /// A number (<c>Int32Field</c>, <c>Int64Field</c>, <c>SingleField</c> or <c>DoubleField</c>) for range filters and
    /// sorting. <see cref="decimal"/> is written as a double; <see cref="DateTime"/> as UTC ticks in a long.
    /// </summary>
    Number = 3,

    /// <summary>Stored for reading back only; not searchable, filterable or sortable.</summary>
    StoredOnly = 4,
}

/// <summary>
/// Sets how a <see cref="SuiteDocument"/> property is indexed: use <see cref="SuiteTextFieldAttribute"/>, <see cref="SuiteKeywordFieldAttribute"/>,
/// <see cref="SuiteNumberFieldAttribute"/> or <see cref="SuiteStoredFieldAttribute"/>, at most one per property. A property without one is
/// indexed by its type: <see cref="string"/> as text; numbers and <see cref="DateTime"/> as numbers; <see cref="bool"/>, <see cref="Guid"/> and
/// string collections as keywords.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public abstract class SuiteFieldAttribute : Attribute
{
    /// <summary>Creates the attribute.</summary>
    /// <param name="name">The field name; null keeps the property name. Field names are case-sensitive.</param>
    private protected SuiteFieldAttribute(string? name) => Name = name;

    /// <summary>The field name, or null to use the property name.</summary>
    public string? Name { get; }

    /// <summary>The kind the attribute sets.</summary>
    internal abstract SuiteFieldKind Kind { get; }

    /// <summary>Whether hits can read the value back.</summary>
    internal virtual bool IsStored => true;

    /// <summary>Whether each value is also a facet value.</summary>
    internal virtual bool IsFacet => false;

    /// <summary>Whether searches created in the admin may show the stored value to visitors.</summary>
    internal virtual bool IsDisplay => false;

    /// <summary>Whether the value is part of the text a document's embedding is generated from.</summary>
    internal virtual bool IsSemantic => false;
}

/// <summary>
/// Indexes a <see cref="string"/> property as analyzed full text, searched word by word. Text cannot be sorted on, and cannot be a list-of-values
/// or show-only field; use <see cref="SuiteKeywordFieldAttribute"/> for exact values.
/// </summary>
/// <param name="name">The field name; null keeps the property name.</param>
public sealed class SuiteTextFieldAttribute(string? name = null) : SuiteFieldAttribute(name)
{
    /// <summary>Whether the value is stored so search hits can read it back. Default true; set false for large bodies.</summary>
    public bool Stored { get; set; } = true;

    /// <summary>
    /// Whether searches created in the admin may show the stored value to visitors as a result's title or summary. Default false, so only
    /// fields a developer chose reach visitors that way. Needs a stored string or string collection property.
    /// </summary>
    public bool Display { get; set; }

    /// <summary>
    /// Whether the value is part of the text the document's embedding is generated from, for searching by meaning. Default false. The
    /// semantic fields' values are joined in declaration order; the value need not be stored. Takes effect only when the writer has an
    /// embedding generator, and only after the index is rebuilt.
    /// </summary>
    public bool Semantic { get; set; }

    /// <inheritdoc />
    internal override SuiteFieldKind Kind => SuiteFieldKind.Text;

    /// <inheritdoc />
    internal override bool IsStored => Stored;

    /// <inheritdoc />
    internal override bool IsDisplay => Display;

    /// <inheritdoc />
    internal override bool IsSemantic => Semantic;
}

/// <summary>
/// Indexes one exact, case-sensitive value: a <see cref="string"/>, a string collection, a <see cref="bool"/> or a <see cref="Guid"/>. Keywords
/// can be filtered on, sorted on (single values) and, as strings with <see cref="Facet"/>, offered as a list of values.
/// </summary>
/// <param name="name">The field name; null keeps the property name.</param>
public sealed class SuiteKeywordFieldAttribute(string? name = null) : SuiteFieldAttribute(name)
{
    /// <summary>Whether the value is stored so search hits can read it back. Default true.</summary>
    public bool Stored { get; set; } = true;

    /// <summary>Whether each value is also a facet value of the dimension named like the field. Strings and string collections only.</summary>
    public bool Facet { get; set; }

    /// <summary>
    /// Whether searches created in the admin may show the stored value to visitors as a result's title or summary. Default false, so only
    /// fields a developer chose reach visitors that way. Needs a stored string or string collection property.
    /// </summary>
    public bool Display { get; set; }

    /// <inheritdoc />
    internal override SuiteFieldKind Kind => SuiteFieldKind.Keyword;

    /// <inheritdoc />
    internal override bool IsStored => Stored;

    /// <inheritdoc />
    internal override bool IsFacet => Facet;

    /// <inheritdoc />
    internal override bool IsDisplay => Display;
}

/// <summary>Indexes a number or a <see cref="DateTime"/> (as UTC ticks), for range filters and sorting.</summary>
/// <param name="name">The field name; null keeps the property name.</param>
public sealed class SuiteNumberFieldAttribute(string? name = null) : SuiteFieldAttribute(name)
{
    /// <summary>Whether the value is stored so search hits can read it back. Default true.</summary>
    public bool Stored { get; set; } = true;

    /// <inheritdoc />
    internal override SuiteFieldKind Kind => SuiteFieldKind.Number;

    /// <inheritdoc />
    internal override bool IsStored => Stored;
}

/// <summary>Stores a value for reading back from hits only; it is not searchable, filterable or sortable.</summary>
/// <param name="name">The field name; null keeps the property name.</param>
public sealed class SuiteStoredFieldAttribute(string? name = null) : SuiteFieldAttribute(name)
{
    /// <summary>
    /// Whether searches created in the admin may show the stored value to visitors as a result's title or summary. Default false, so only
    /// fields a developer chose reach visitors that way. Needs a stored string or string collection property.
    /// </summary>
    public bool Display { get; set; }

    /// <inheritdoc />
    internal override SuiteFieldKind Kind => SuiteFieldKind.StoredOnly;

    /// <inheritdoc />
    internal override bool IsDisplay => Display;
}

/// <summary>Leaves a <see cref="SuiteDocument"/> property out of the index entirely.</summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class SuiteIgnoreAttribute : Attribute;
