using System.Linq.Expressions;
using System.Reflection;

using XperienceCommunity.Lucene.Suite.Documents;

namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>
/// A search over one index with declared filters. Create it with <see cref="SuiteSearchDefinition{TDocument}.Create"/>, keep it for the
/// application's lifetime, and bind requests to it with <see cref="ISuiteSearchBinder"/>.
/// </summary>
public abstract class SuiteSearchDefinition
{
    /// <summary>Creates a definition.</summary>
    /// <param name="indexName">The index searched.</param>
    /// <param name="filters">The declared filters, in declaration order.</param>
    /// <param name="errors">Problems found while declaring; reported when the definition is first bound.</param>
    private protected SuiteSearchDefinition(string indexName, IReadOnlyList<SearchFilterDeclaration> filters, IReadOnlyList<string> errors)
    {
        IndexName = indexName;
        Filters = filters;
        Errors = errors;
    }

    /// <summary>The index searched.</summary>
    public string IndexName { get; }

    /// <summary>The declared filters, in declaration order.</summary>
    public IReadOnlyList<SearchFilterDeclaration> Filters { get; }

    /// <summary>The document type of the index.</summary>
    public abstract Type DocumentType { get; }

    /// <summary>Problems found while declaring the filters.</summary>
    internal IReadOnlyList<string> Errors { get; }
}

/// <summary>A search over one index of <typeparamref name="TDocument"/> documents, with declared filters.</summary>
/// <typeparam name="TDocument">The index's document type.</typeparam>
public sealed class SuiteSearchDefinition<TDocument> : SuiteSearchDefinition
    where TDocument : SuiteDocument, new()
{
    /// <summary>Creates a definition.</summary>
    /// <param name="indexName">The index searched.</param>
    /// <param name="filters">The declared filters.</param>
    /// <param name="errors">Problems found while declaring.</param>
    private SuiteSearchDefinition(string indexName, IReadOnlyList<SearchFilterDeclaration> filters, IReadOnlyList<string> errors)
        : base(indexName, filters, errors)
    {
    }

    /// <inheritdoc />
    public override Type DocumentType => typeof(TDocument);

    /// <summary>
    /// Declares a search over <paramref name="indexName"/>. Problems in the declarations (an unknown field, a bad name, wrong settings) do
    /// not throw here; the first bind throws one error listing them all, together with the filter types' own checks.
    /// </summary>
    /// <param name="indexName">The index searched.</param>
    /// <param name="configure">Declares the filters.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException">When <paramref name="indexName"/> is blank.</exception>
    /// <exception cref="ArgumentNullException">When <paramref name="configure"/> is null.</exception>
    public static SuiteSearchDefinition<TDocument> Create(string indexName, Action<SuiteSearchDefinitionBuilder<TDocument>> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new SuiteSearchDefinitionBuilder<TDocument>();
        configure(builder);
        builder.ApplyLabels();
        return new SuiteSearchDefinition<TDocument>(indexName, builder.Declarations, builder.Errors);
    }
}

/// <summary>Declares the filters of a <see cref="SuiteSearchDefinition{TDocument}"/>.</summary>
/// <typeparam name="TDocument">The index's document type.</typeparam>
public sealed class SuiteSearchDefinitionBuilder<TDocument>
    where TDocument : SuiteDocument, new()
{
    private readonly IReadOnlyList<SuiteFieldInfo> fields;
    private readonly string? documentError;
    private readonly IReadOnlyList<string> contentTypes;
    private readonly string? schema;
    private readonly SearchFilterCondition? condition;

    /// <summary>Creates a builder; an invalid document type is recorded as an error.</summary>
    internal SuiteSearchDefinitionBuilder()
    {
        contentTypes = [];
        try
        {
            fields = [.. SuiteDocumentMap<TDocument>.Fields.Select(SuiteFieldInfo.From)];
        }
        catch (InvalidOperationException exception)
        {
            fields = [];
            documentError = exception.Message;
            Errors.Add(exception.Message);
        }
    }

    /// <summary>Creates the builder of a group; it adds to <paramref name="parent"/>'s declarations and errors.</summary>
    /// <param name="parent">The definition's builder.</param>
    /// <param name="contentTypes">The group's content types; empty for every type or a schema's types.</param>
    /// <param name="schema">The group's reusable field schema, resolved to content types at the first bind; null for none.</param>
    /// <param name="condition">The group's condition; null for always.</param>
    private SuiteSearchDefinitionBuilder(SuiteSearchDefinitionBuilder<TDocument> parent, IReadOnlyList<string> contentTypes, string? schema, SearchFilterCondition? condition)
    {
        this.condition = condition;
        this.schema = schema;
        fields = parent.fields;
        documentError = parent.documentError;
        Declarations = parent.Declarations;
        Errors = parent.Errors;
        Labels = parent.Labels;
        this.contentTypes = contentTypes;
    }

    /// <summary>The declarations, in order.</summary>
    internal List<SearchFilterDeclaration> Declarations { get; } = [];

    /// <summary>Problems found so far.</summary>
    internal List<string> Errors { get; } = [];

    /// <summary>The declared headings, in call order: (filter name, heading).</summary>
    private List<(string? Name, string? Heading)> Labels { get; } = [];

    /// <summary>Whether this builder is a content type or schema group, which another such group cannot be nested in.</summary>
    private bool Scoped => contentTypes.Count > 0 || schema is not null;

    /// <summary>
    /// Gives filter <paramref name="filterName"/> a heading for people, sent as the manifest entry's <c>Label</c>; without one, the heading is
    /// the filter name. The filter may be declared before or after this call, in any group. A name that no filter has, a blank heading, or a
    /// second heading for the same filter is a definition error reported at the first bind. The text is plain: clients render it as text. The
    /// Widgets package's pages and search endpoints show the site string whose key is this text in the request's language, else the text as written.
    /// </summary>
    /// <param name="filterName">The declared filter's name.</param>
    /// <param name="heading">The heading, for example <c>Brand</c>.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> Label(string filterName, string heading)
    {
        Labels.Add((filterName, heading));
        return this;
    }

    /// <summary>Sets the declared headings on their declarations once every filter is declared, recording the problems that prevent one.</summary>
    internal void ApplyLabels()
    {
        var labeled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, heading) in Labels)
        {
            var declaration = Declarations.FirstOrDefault(candidate => candidate.Name == name);
            if (declaration is null)
            {
                Errors.Add($"{name}: Label names a filter that is not declared.");
            }
            else if (string.IsNullOrWhiteSpace(heading))
            {
                Errors.Add($"{name}: the label is blank.");
            }
            else if (!labeled.Add(declaration.Name))
            {
                Errors.Add($"{name}: the filter is labeled twice.");
            }
            else
            {
                declaration.Label = heading;
            }
        }
    }

    /// <summary>
    /// Declares filters that apply to some content types only. A scoped filter narrows documents of its types and lets every other type
    /// through unfiltered, so a price range on products keeps articles in the results. Facet selections of a scoped filter still narrow the
    /// results to the documents that have the value, which are of its types.
    /// </summary>
    /// <param name="contentTypes">Content type code names, for example <c>ProductPage.CONTENT_TYPE_NAME</c>; at least one, none blank or repeated.</param>
    /// <param name="configure">Declares the group's filters, with the same <c>Filter</c> methods; it may contain an <see cref="AppliesWhen"/> group but not another ForContentTypes or <see cref="ForSchema"/> group.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> ForContentTypes(string[] contentTypes, Action<SuiteSearchDefinitionBuilder<TDocument>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var label = $"ForContentTypes({string.Join(", ", contentTypes ?? [])})";
        if (Scoped)
        {
            Errors.Add($"{label}: content type groups do not nest; list every type in one group.");
        }

        if (contentTypes is null || contentTypes.Length == 0 || contentTypes.Any(string.IsNullOrWhiteSpace))
        {
            Errors.Add($"{label}: list at least one content type code name, none blank.");
        }
        else if (contentTypes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != contentTypes.Length)
        {
            Errors.Add($"{label}: a content type is listed twice.");
        }

        Group(label, new SuiteSearchDefinitionBuilder<TDocument>(this, [.. contentTypes ?? []], null, condition), configure);
        return this;
    }

    /// <summary>
    /// Declares filters that apply to the content types that use a reusable field schema, exactly as <see cref="ForContentTypes"/> would with those
    /// types listed: for example a price range on every type with the "Priced" schema, without listing types that change as the model grows. The
    /// types come from the site's generated content type classes and schema interfaces (Kentico's code generator) and are resolved at the first
    /// bind; a schema that no generated class uses is a definition error then.
    /// </summary>
    /// <param name="schemaName">The schema's code name, for example <c>IPriced.REUSABLE_FIELD_SCHEMA_NAME</c>; matched ignoring case.</param>
    /// <param name="configure">Declares the group's filters; it may contain an <see cref="AppliesWhen"/> group but not a ForContentTypes or another ForSchema group.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> ForSchema(string schemaName, Action<SuiteSearchDefinitionBuilder<TDocument>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var label = $"ForSchema({schemaName})";
        if (Scoped)
        {
            Errors.Add($"{label}: content type groups do not nest; list every type in one group.");
        }

        if (string.IsNullOrWhiteSpace(schemaName))
        {
            Errors.Add($"{label}: name a reusable field schema code name, not blank.");
        }

        Group(label, new SuiteSearchDefinitionBuilder<TDocument>(this, [], schemaName ?? string.Empty, condition), configure);
        return this;
    }

    /// <summary>
    /// Declares filters that apply only while <paramref name="condition"/> holds for the request, for example a size filter only while the
    /// category is Shoes. An inactive filter ignores its request values, adds nothing to the search, and is marked inactive in the manifest.
    /// A condition may name filters declared anywhere in the definition; naming an undeclared filter, or conditions that depend on each other in
    /// a loop, is a definition error.
    /// </summary>
    /// <param name="condition">When the group's filters apply; combine several with <see cref="SearchFilterCondition.All"/> or <see cref="SearchFilterCondition.Any"/>.</param>
    /// <param name="configure">Declares the group's filters; it may contain a <see cref="ForContentTypes"/> or <see cref="ForSchema"/> group but not another AppliesWhen group.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> AppliesWhen(SearchFilterCondition condition, Action<SuiteSearchDefinitionBuilder<TDocument>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var label = $"AppliesWhen({condition})";
        if (this.condition is not null)
        {
            Errors.Add($"{label}: AppliesWhen groups do not nest; combine the conditions with SearchFilterCondition.All.");
        }

        if (condition is null)
        {
            Errors.Add($"{label}: the condition is null.");
        }
        else
        {
            Errors.AddRange(condition.Problems().Select(problem => $"{label}: {problem}"));
        }

        Group(label, new SuiteSearchDefinitionBuilder<TDocument>(this, contentTypes, schema, condition), configure);
        return this;
    }

    /// <summary>Runs a group's declarations and reports a group that attempted none.</summary>
    /// <param name="label">The group, for messages.</param>
    /// <param name="group">The group's builder.</param>
    /// <param name="configure">Declares the group's filters.</param>
    private void Group(string label, SuiteSearchDefinitionBuilder<TDocument> group, Action<SuiteSearchDefinitionBuilder<TDocument>> configure)
    {
        var (declarations, errors) = (Declarations.Count, Errors.Count);
        configure(group);

        // A filter that failed to declare already has its own error; only a group that attempted nothing is reported as empty.
        if (Declarations.Count == declarations && Errors.Count == errors)
        {
            Errors.Add($"{label}: the group declares no filters.");
        }
    }

    /// <summary>Declares a filter on a document field, with the filter type's default settings.</summary>
    /// <typeparam name="TFilter">The filter type, a registered <see cref="SearchFilterType{TValue, TProperties}"/>.</typeparam>
    /// <param name="name">The URL key: lowercase letters, digits and hyphens, starting with a letter, at most 40 characters, unique.</param>
    /// <param name="field">The document property, as a direct property access such as <c>d =&gt; d.Price</c>.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> Filter<TFilter>(string name, Expression<Func<TDocument, object?>> field)
        where TFilter : SearchFilterType => Filter<TFilter>(name, field, null);

    /// <summary>Declares a filter on a document field.</summary>
    /// <typeparam name="TFilter">The filter type, a registered <see cref="SearchFilterType{TValue, TProperties}"/>.</typeparam>
    /// <param name="name">The URL key: lowercase letters, digits and hyphens, starting with a letter, at most 40 characters, unique.</param>
    /// <param name="field">The document property, as a direct property access such as <c>d =&gt; d.Price</c>.</param>
    /// <param name="properties">The filter type's settings object, or null for its defaults.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> Filter<TFilter>(string name, Expression<Func<TDocument, object?>> field, object? properties)
        where TFilter : SearchFilterType
    {
        if (Resolve(name, field) is { } info)
        {
            Declare(typeof(TFilter), name, info, properties);
        }

        return this;
    }

    /// <summary>Declares a filter that is not tied to one field, with the filter type's default settings.</summary>
    /// <typeparam name="TFilter">The filter type, a registered <see cref="SearchFilterType{TValue, TProperties}"/>.</typeparam>
    /// <param name="name">The URL key: lowercase letters, digits and hyphens, starting with a letter, at most 40 characters, unique.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> Filter<TFilter>(string name)
        where TFilter : SearchFilterType => Filter<TFilter>(name, (object?)null);

    /// <summary>Declares a filter that is not tied to one field, such as a sort or a custom filter.</summary>
    /// <typeparam name="TFilter">The filter type, a registered <see cref="SearchFilterType{TValue, TProperties}"/>.</typeparam>
    /// <param name="name">The URL key: lowercase letters, digits and hyphens, starting with a letter, at most 40 characters, unique.</param>
    /// <param name="properties">The filter type's settings object, or null for its defaults.</param>
    /// <returns>This builder.</returns>
    public SuiteSearchDefinitionBuilder<TDocument> Filter<TFilter>(string name, object? properties)
        where TFilter : SearchFilterType
    {
        Declare(typeof(TFilter), name, null, properties);
        return this;
    }

    /// <summary>Declares a filter whose type and field are known only at run time, as a search stored in the admin names them.</summary>
    /// <param name="filterType">The filter type, a registered <see cref="SearchFilterType{TValue, TProperties}"/>.</param>
    /// <param name="name">The URL key.</param>
    /// <param name="field">The field's Lucene name; null for a filter not tied to one field.</param>
    /// <param name="properties">The filter type's settings object, or null for its defaults.</param>
    /// <returns>This builder; a field the document does not index is recorded as an error.</returns>
    internal SuiteSearchDefinitionBuilder<TDocument> Filter(Type filterType, string name, string? field, object? properties)
    {
        var info = field is null ? null : fields.FirstOrDefault(candidate => candidate.Name == field);
        if (field is not null && info is null)
        {
            Errors.Add($"{name}: {typeof(TDocument).Name} has no indexed field '{field}'.");
            return this;
        }

        Declare(filterType, name, info, properties);
        return this;
    }

    /// <summary>Resolves a selector to the field of the property it reads.</summary>
    /// <param name="name">The filter name, for messages.</param>
    /// <param name="selector">The selector.</param>
    /// <returns>The field, or null after recording an error.</returns>
    private SuiteFieldInfo? Resolve(string name, Expression<Func<TDocument, object?>>? selector)
    {
        var body = selector?.Body;

        // Value-type properties are boxed to object, which wraps the access in a Convert node.
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
        {
            body = convert.Operand;
        }

        if (body is not MemberExpression { Member: PropertyInfo property } member || member.Expression != selector!.Parameters[0])
        {
            Errors.Add($"{name}: the field must be a property of {typeof(TDocument).Name}, written as d => d.Property.");
            return null;
        }

        var info = fields.FirstOrDefault(candidate => candidate.PropertyName == property.Name);
        if (info is null && documentError is null)
        {
            Errors.Add($"{name}: {typeof(TDocument).Name}.{property.Name} is not an indexed field.");
        }

        return info;
    }

    /// <summary>Records a declaration with typed settings, or the problems that prevent it.</summary>
    /// <param name="filterType">The filter type.</param>
    /// <param name="name">The URL key.</param>
    /// <param name="field">The resolved field, or null.</param>
    /// <param name="properties">The settings, or null for defaults.</param>
    private void Declare(Type filterType, string name, SuiteFieldInfo? field, object? properties)
    {
        if (SuiteFilterKeys.Problem(name) is { } problem)
        {
            Errors.Add($"{name}: {problem}");
            return;
        }

        if (Declarations.Any(declaration => declaration.Name == name))
        {
            Errors.Add($"{name}: the name is declared twice.");
            return;
        }

        if (PropertiesType(filterType) is not { } propertiesType)
        {
            Errors.Add($"{name}: {filterType.Name} does not derive from SearchFilterType<TValue, TProperties>.");
            return;
        }

        properties ??= Activator.CreateInstance(propertiesType);
        if (!propertiesType.IsInstanceOfType(properties))
        {
            Errors.Add($"{name}: {filterType.Name} takes settings of type {propertiesType.Name}, not {properties!.GetType().Name}.");
            return;
        }

        var declarationType = typeof(SearchFilterDeclaration<>).MakeGenericType(propertiesType);
        var declaration = (SearchFilterDeclaration)Activator.CreateInstance(declarationType, BindingFlags.NonPublic | BindingFlags.Instance, null,
            [name, filterType, field, fields, contentTypes, condition, properties], null)!;
        declaration.Schema = schema;
        Declarations.Add(declaration);
    }

    /// <summary>Finds the settings type of a filter type from its <see cref="SearchFilterType{TValue, TProperties}"/> base.</summary>
    /// <param name="filterType">The filter type.</param>
    /// <returns>The settings type, or null when the type does not derive from it.</returns>
    private static Type? PropertiesType(Type filterType)
    {
        for (var type = filterType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(SearchFilterType<,>))
            {
                return type.GetGenericArguments()[1];
            }
        }

        return null;
    }
}
