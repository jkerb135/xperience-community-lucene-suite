using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>
/// Registers a search filter type under an identifier, the way Kentico registers widgets. Put it on an assembly marked
/// <c>[assembly: AssemblyDiscoverable]</c>.
/// </summary>
/// <param name="identifier">Unique identifier, for example <c>Acme.ColorFilter</c>.</param>
/// <param name="type">The filter type: a <see cref="SearchFilterType{TValue, TProperties}"/>.</param>
/// <param name="displayName">Name shown to people, for example in a manifest.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RegisterSearchFilterAttribute(string identifier, Type type, string displayName) : Attribute
{
    /// <summary>Unique identifier of the filter type.</summary>
    public string Identifier { get; } = identifier;

    /// <summary>The filter type.</summary>
    public Type Type { get; } = type;

    /// <summary>Name shown to people.</summary>
    public string DisplayName { get; } = displayName;
}

/// <summary>
/// What a bound filter adds to a <see cref="SuiteSearchRequest"/>. The Suite adds it to the request's own filters, facet selections and
/// filter query; it never replaces the request's access filter.
/// </summary>
public sealed record SearchFilterContribution
{
    /// <summary>A contribution that adds nothing.</summary>
    public static SearchFilterContribution None { get; } = new();

    /// <summary>Typed filters to add to <see cref="SuiteSearchRequest.Filters"/>.</summary>
    public IReadOnlyList<SuiteFilter> Filters { get; init; } = [];

    /// <summary>Facet selections to add to <see cref="SuiteSearchRequest.Facets"/> (dimension → values, OR'd within a dimension).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Facets { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The sort to use; the last filter that sets one wins.</summary>
    public Sort? Sort { get; init; }

    /// <summary>A Lucene query every hit must match, AND'd with <see cref="SuiteSearchRequest.FilterQuery"/>; it does not change scores.</summary>
    public Query? Query { get; init; }
}

/// <summary>One filter declared on a <see cref="SuiteSearchDefinition"/>.</summary>
public abstract class SearchFilterDeclaration
{
    /// <summary>Creates a declaration.</summary>
    /// <param name="name">The filter's URL key.</param>
    /// <param name="filterType">The filter type.</param>
    /// <param name="field">The document field it filters; null for a filter without one.</param>
    /// <param name="documentFields">Every field of the document type.</param>
    /// <param name="contentTypes">The content types the filter applies to; empty for every type.</param>
    /// <param name="condition">When the filter applies; null for always.</param>
    private protected SearchFilterDeclaration(string name, Type filterType, SuiteFieldInfo? field, IReadOnlyList<SuiteFieldInfo> documentFields, IReadOnlyList<string> contentTypes,
        SearchFilterCondition? condition)
    {
        Condition = condition;
        Name = name;
        FilterType = filterType;
        Field = field;
        DocumentFields = documentFields;
        ContentTypes = contentTypes;
        Label = name;
    }

    /// <summary>The filter's name, used as its URL key.</summary>
    public string Name { get; }

    /// <summary>
    /// The filter's heading for people, from <see cref="SuiteSearchDefinitionBuilder{TDocument}.Label"/>; the filter name when none is declared.
    /// Plain text: clients render it as text, never as HTML.
    /// </summary>
    public string Label { get; internal set; }

    /// <summary>The filter type.</summary>
    public Type FilterType { get; }

    /// <summary>The document field the filter tests; null for a filter declared without one.</summary>
    public SuiteFieldInfo? Field { get; }

    /// <summary>Every field of the definition's document type, for filters that refer to fields by name.</summary>
    public IReadOnlyList<SuiteFieldInfo> DocumentFields { get; }

    /// <summary>
    /// The content type code names the filter applies to, from <see cref="SuiteSearchDefinitionBuilder{TDocument}.ForContentTypes"/>, or the types
    /// that use the schema of <see cref="SuiteSearchDefinitionBuilder{TDocument}.ForSchema"/> once the definition is first bound; empty when it
    /// applies to every type. Documents of other types pass a scoped filter unfiltered.
    /// </summary>
    public IReadOnlyList<string> ContentTypes { get; internal set; }

    /// <summary>The reusable field schema of a <see cref="SuiteSearchDefinitionBuilder{TDocument}.ForSchema"/> group, resolved to <see cref="ContentTypes"/> at the first bind; null otherwise.</summary>
    internal string? Schema { get; set; }

    /// <summary>
    /// When the filter applies, from <see cref="SuiteSearchDefinitionBuilder{TDocument}.AppliesWhen"/>; null when it always applies. An inactive
    /// filter ignores its request values and adds nothing to the search.
    /// </summary>
    public SearchFilterCondition? Condition { get; }

    /// <summary>The filter's settings, as an object.</summary>
    internal abstract object PropertiesObject { get; }
}

/// <summary>One filter declared on a <see cref="SuiteSearchDefinition"/>, with its typed settings.</summary>
/// <typeparam name="TProperties">The filter type's settings class.</typeparam>
public sealed class SearchFilterDeclaration<TProperties> : SearchFilterDeclaration
    where TProperties : class, new()
{
    /// <summary>Creates a declaration.</summary>
    /// <param name="name">The filter's URL key.</param>
    /// <param name="filterType">The filter type.</param>
    /// <param name="field">The document field it filters; null for a filter without one.</param>
    /// <param name="documentFields">Every field of the document type.</param>
    /// <param name="contentTypes">The content types the filter applies to; empty for every type.</param>
    /// <param name="condition">When the filter applies; null for always.</param>
    /// <param name="properties">The settings.</param>
    internal SearchFilterDeclaration(string name, Type filterType, SuiteFieldInfo? field, IReadOnlyList<SuiteFieldInfo> documentFields, IReadOnlyList<string> contentTypes,
        SearchFilterCondition? condition, TProperties properties)
        : base(name, filterType, field, documentFields, contentTypes, condition) => Properties = properties;

    /// <summary>The filter's settings. Set once in the definition; filter types must not change them.</summary>
    public TProperties Properties { get; }

    /// <inheritdoc />
    internal override object PropertiesObject => Properties;
}

/// <summary>
/// Base of every search filter type. Derive from <see cref="SearchFilterType{TValue, TProperties}"/>; this class only lets definitions
/// refer to filter types without their type arguments.
/// </summary>
public abstract class SearchFilterType
{
    /// <summary>Creates a filter type. Its internal members can only be implemented by <see cref="SearchFilterType{TValue, TProperties}"/>.</summary>
    protected SearchFilterType()
    {
    }

    /// <summary>Checks a declaration at definition time.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="errors">Receives problems.</param>
    internal abstract void ValidateDeclaration(SearchFilterDeclaration declaration, ICollection<string> errors);

    /// <summary>Binds raw values and builds the contribution.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="raw">Raw values, already capped.</param>
    /// <param name="value">The bound value when bound.</param>
    /// <param name="contribution">The contribution when bound.</param>
    /// <returns>Whether the values bound.</returns>
    internal abstract bool BindDeclaration(SearchFilterDeclaration declaration, IReadOnlyList<string> raw, out object? value, out SearchFilterContribution? contribution);

    /// <summary>Static data for the manifest.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns>The data, or null.</returns>
    internal abstract object? DataFor(SearchFilterDeclaration declaration);

    /// <summary>The choices to offer for the manifest, from a search's response.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="value">The bound value, or null when the request has none.</param>
    /// <param name="response">The response of the bound search.</param>
    /// <returns>The options, or null when the filter type offers none.</returns>
    internal abstract IReadOnlyList<SuiteFilterOption>? OptionsFor(SearchFilterDeclaration declaration, object? value, SuiteSearchResponse response);
}

/// <summary>
/// A search filter type: binds a typed value from a request's raw values and turns it into a <see cref="SearchFilterContribution"/>.
/// Register it with <see cref="RegisterSearchFilterAttribute"/>. Instances are created once through dependency injection and shared by
/// every request, so they must be stateless.
/// </summary>
/// <typeparam name="TValue">The bound value.</typeparam>
/// <typeparam name="TProperties">The settings a definition gives each declared filter.</typeparam>
public abstract class SearchFilterType<TValue, TProperties> : SearchFilterType
    where TProperties : class, new()
{
    /// <summary>Checks a declaration when its definition is first bound, for example that the field has the right kind.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="errors">Receives one sentence per problem; any problem fails the definition.</param>
    public virtual void Validate(SearchFilterDeclaration<TProperties> declaration, ICollection<string> errors)
    {
    }

    /// <summary>Binds the filter's raw values (the request's values for its name).</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="raw">The raw values: at least one, at most 20, none longer than 256 characters.</param>
    /// <param name="value">The bound value when the method returns true.</param>
    /// <returns>False when the values do not bind; the filter then adds nothing.</returns>
    public abstract bool TryBind(SearchFilterDeclaration<TProperties> declaration, IReadOnlyList<string> raw, out TValue value);

    /// <summary>Builds what the bound value adds to the request.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="value">The bound value.</param>
    /// <returns>The contribution.</returns>
    public abstract SearchFilterContribution Apply(SearchFilterDeclaration<TProperties> declaration, TValue value);

    /// <summary>Static data about the declared filter for the manifest, for example a range's bounds.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns>The data, or null (the default).</returns>
    public virtual object? Data(SearchFilterDeclaration<TProperties> declaration) => null;

    /// <summary>
    /// The choices a client can offer for the filter after a search, for example facet values with their counts or the declared sorts. Called
    /// only for active filters; an exception leaves the filter without options. Labels are plain text that clients render as text.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="value">The bound value; the type's default when the request has none or it did not bind.</param>
    /// <param name="response">The response of the bound search, for counts.</param>
    /// <returns>The options in display order, or null (the default) when the filter type offers none.</returns>
    public virtual IReadOnlyList<SuiteFilterOption>? Options(SearchFilterDeclaration<TProperties> declaration, TValue? value, SuiteSearchResponse response) => null;

    /// <inheritdoc />
    internal override void ValidateDeclaration(SearchFilterDeclaration declaration, ICollection<string> errors) =>
        Validate((SearchFilterDeclaration<TProperties>)declaration, errors);

    /// <inheritdoc />
    internal override bool BindDeclaration(SearchFilterDeclaration declaration, IReadOnlyList<string> raw, out object? value, out SearchFilterContribution? contribution)
    {
        var typed = (SearchFilterDeclaration<TProperties>)declaration;
        if (!TryBind(typed, raw, out var bound))
        {
            value = null;
            contribution = null;
            return false;
        }

        value = bound;
        contribution = Apply(typed, bound);
        return true;
    }

    /// <inheritdoc />
    internal override object? DataFor(SearchFilterDeclaration declaration) => Data((SearchFilterDeclaration<TProperties>)declaration);

    /// <inheritdoc />
    internal override IReadOnlyList<SuiteFilterOption>? OptionsFor(SearchFilterDeclaration declaration, object? value, SuiteSearchResponse response) =>
        Options((SearchFilterDeclaration<TProperties>)declaration, value is TValue typed ? typed : default, response);
}

/// <summary>One choice of a filter in the manifest, from <see cref="SearchFilterType{TValue, TProperties}.Options"/>.</summary>
/// <param name="Value">The request value that selects it; the empty string for a sort's relevance order.</param>
/// <param name="Label">Text for people: a facet value as stored, a sort option's label, or a Boolean filter's heading. Clients render it as text, never as HTML.</param>
/// <param name="Count">Matching documents, for facet values; 0 for a selected value the facet no longer lists; null when the option has no count.</param>
/// <param name="Selected">Whether the current search uses it.</param>
public sealed record SuiteFilterOption(string Value, string Label, int? Count, bool Selected);
