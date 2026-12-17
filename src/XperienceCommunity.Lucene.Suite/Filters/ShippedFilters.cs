using System.Globalization;

using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: RegisterSearchFilter(FacetFilter.Identifier, typeof(FacetFilter), "Facet")]
[assembly: RegisterSearchFilter(TermFilter.Identifier, typeof(TermFilter), "Term")]
[assembly: RegisterSearchFilter(BooleanFilter.Identifier, typeof(BooleanFilter), "Boolean")]
[assembly: RegisterSearchFilter(RangeFilter.Identifier, typeof(RangeFilter), "Range")]
[assembly: RegisterSearchFilter(SortFilter.Identifier, typeof(SortFilter), "Sort")]
[assembly: RegisterSearchFilter(CustomFilter.Identifier, typeof(CustomFilter), "Custom")]

namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>Settings of a filter type that has none.</summary>
public sealed class NoFilterProperties;

/// <summary>
/// Selects facet values of a facet field (<c>brand=Hart&amp;brand=Anvil</c>). Values are OR'd, and the facet counts of the other values
/// stay available (drill sideways).
/// </summary>
public sealed class FacetFilter : SearchFilterType<IReadOnlyList<string>, NoFilterProperties>
{
    /// <summary>The registered identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.Facet";

    /// <inheritdoc />
    public override void Validate(SearchFilterDeclaration<NoFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Field is not { Facet: true })
        {
            errors.Add("Facet needs a field marked [SuiteKeywordField(Facet = true)].");
        }
    }

    /// <inheritdoc />
    public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out IReadOnlyList<string> value)
    {
        value = [.. raw.Where(text => text.Length > 0).Distinct(StringComparer.Ordinal)];
        return value.Count > 0;
    }

    /// <inheritdoc />
    public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> value) =>
        new() { Facets = new Dictionary<string, IReadOnlyList<string>> { [declaration.Field!.Name] = value } };

    /// <summary>
    /// The values of the field's facet in the response, in its order, with their counts; then the selected values the facet no longer lists, with
    /// count 0, so a visitor can always clear them. Each label is the value as stored in the index.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="value">The selected values, or null.</param>
    /// <param name="response">The response, for the facet counts.</param>
    /// <returns>The options; empty when the facet lists nothing and nothing is selected.</returns>
    public override IReadOnlyList<SuiteFilterOption>? Options(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string>? value,
        SuiteSearchResponse response)
    {
        IReadOnlyList<string> selected = value ?? [];

        // A facet filter selects on its field's facet dimension, which has the field's name.
        var listed = response.Facets.FirstOrDefault(facet => facet.Dimension == declaration.Field!.Name)?.Values ?? [];
        return
        [
            .. listed.Select(facetValue => new SuiteFilterOption(facetValue.Label, facetValue.Label, facetValue.Count, selected.Contains(facetValue.Label, StringComparer.Ordinal))),
            .. selected.Where(chosen => listed.All(facetValue => facetValue.Label != chosen)).Select(chosen => new SuiteFilterOption(chosen, chosen, 0, true)),
        ];
    }
}

/// <summary>Exact values of a keyword field (<c>sku=A1&amp;sku=B2</c>); several values are OR'd.</summary>
public sealed class TermFilter : SearchFilterType<IReadOnlyList<string>, NoFilterProperties>
{
    /// <summary>The registered identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.Term";

    /// <inheritdoc />
    public override void Validate(SearchFilterDeclaration<NoFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Field is not { Kind: SuiteFieldKind.Keyword })
        {
            errors.Add("Term needs a Keyword field.");
        }
    }

    /// <inheritdoc />
    public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out IReadOnlyList<string> value)
    {
        value = [.. raw.Where(text => text.Length > 0).Distinct(StringComparer.Ordinal)];
        return value.Count > 0;
    }

    /// <inheritdoc />
    public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> value)
    {
        var field = declaration.Field!.Name;
        if (value.Count == 1)
        {
            return new() { Filters = [SuiteFilter.Equal(field, value[0])] };
        }

        var any = new BooleanQuery();
        foreach (var term in value)
        {
            any.Add(new TermQuery(new Term(field, term)), Occur.SHOULD);
        }

        return new() { Query = any };
    }
}

/// <summary>A <c>bool</c> field (<c>instock=true</c> or <c>false</c>, case-insensitive).</summary>
public sealed class BooleanFilter : SearchFilterType<bool, NoFilterProperties>
{
    /// <summary>The registered identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.Boolean";

    /// <inheritdoc />
    public override void Validate(SearchFilterDeclaration<NoFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Field is not { Kind: SuiteFieldKind.Keyword, ValueType: SuiteValueType.Boolean })
        {
            errors.Add("Boolean needs a bool Keyword field.");
        }
    }

    /// <inheritdoc />
    public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out bool value) =>
        bool.TryParse(raw[0], out value);

    /// <inheritdoc />
    public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, bool value) =>
        // The writer indexes bool fields as "true" and "false".
        new() { Filters = [SuiteFilter.Equal(declaration.Field!.Name, value ? "true" : "false")] };

    /// <summary>One option, <c>true</c>, labeled with the filter's heading like a checkbox; selected when the request asks for true.</summary>
    /// <param name="declaration">The declaration, for its heading.</param>
    /// <param name="value">The bound value; false when the request has none.</param>
    /// <param name="response">Not used: the option has no count.</param>
    /// <returns>The single option.</returns>
    public override IReadOnlyList<SuiteFilterOption>? Options(SearchFilterDeclaration<NoFilterProperties> declaration, bool value, SuiteSearchResponse response) =>
        [new SuiteFilterOption("true", declaration.Label, null, value)];
}

/// <summary>Bounds of a <see cref="RangeFilter"/>; either may be null for an open side.</summary>
/// <param name="Min">Lower bound, inclusive; for a <c>DateTime</c> field, UTC ticks.</param>
/// <param name="Max">Upper bound, inclusive; for a <c>DateTime</c> field, UTC ticks.</param>
public sealed record RangeFilterValue(decimal? Min, decimal? Max);

/// <summary>Settings of a <see cref="RangeFilter"/>.</summary>
public sealed class RangeFilterProperties
{
    /// <summary>
    /// Smallest value a visitor can ask for; lower values are raised to it, and a range without a minimum starts at it. On a whole-number field
    /// it must be a whole number the field can hold. Reported as manifest data.
    /// </summary>
    public decimal? Min { get; set; }

    /// <summary>
    /// Largest value a visitor can ask for; higher values are lowered to it, and a range without a maximum ends at it. On a whole-number field
    /// it must be a whole number the field can hold. Reported as manifest data.
    /// </summary>
    public decimal? Max { get; set; }
}

/// <summary>
/// A range on a single-valued Number field: <c>price=10..200</c>, <c>10..</c> or <c>..200</c>, numbers in the invariant culture; on a
/// <c>DateTime</c> field, ISO 8601 dates read as UTC (<c>2026-01-01..2026-06-30</c>), where a maximum written as a date without a time
/// includes that whole day.
/// </summary>
public sealed class RangeFilter : SearchFilterType<RangeFilterValue, RangeFilterProperties>
{
    /// <summary>The registered identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.Range";

    private const string Separator = "..";

    /// <inheritdoc />
    public override void Validate(SearchFilterDeclaration<RangeFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Field is not { Kind: SuiteFieldKind.Number, MultiValued: false })
        {
            errors.Add("Range needs a Number field.");
        }

        if (declaration.Properties is { Min: { } min, Max: { } max } && min > max)
        {
            errors.Add("Range's Min is above its Max.");
        }

        if (declaration.Field is { } field
            && ((declaration.Properties.Min is { } lowest && !Fits(field.ValueType, lowest)) || (declaration.Properties.Max is { } highest && !Fits(field.ValueType, highest))))
        {
            errors.Add("Range's Min and Max must be whole numbers the field can hold.");
        }
    }

    /// <inheritdoc />
    public override bool TryBind(SearchFilterDeclaration<RangeFilterProperties> declaration, IReadOnlyList<string> raw, out RangeFilterValue value)
    {
        value = new RangeFilterValue(null, null);
        var text = raw[0];
        var separator = text.IndexOf(Separator, StringComparison.Ordinal);
        if (separator < 0)
        {
            return false;
        }

        var type = declaration.Field!.ValueType;
        if (!TryParse(type, text[..separator], out var min, isMax: false) || !TryParse(type, text[(separator + Separator.Length)..], out var max, isMax: true)
            || (min is null && max is null))
        {
            return false;
        }

        min = Clamp(min, declaration.Properties);
        max = Clamp(max, declaration.Properties);
        if (min > max)
        {
            return false;
        }

        value = new RangeFilterValue(min, max);
        return true;
    }

    /// <summary>Filters on the range; a side the visitor left open uses the declared Min or Max, when set.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="value">The range the visitor asked for.</param>
    /// <returns>One range filter on the field.</returns>
    public override SearchFilterContribution Apply(SearchFilterDeclaration<RangeFilterProperties> declaration, RangeFilterValue value)
    {
        var field = declaration.Field!;

        // Only the query gets the declared limits: the bound value keeps its open side, so the visitor's empty box stays empty.
        value = new RangeFilterValue(value.Min ?? declaration.Properties.Min, value.Max ?? declaration.Properties.Max);
        SuiteFilter filter = field.ValueType switch
        {
            SuiteValueType.Int32 => SuiteFilter.IntRange(field.Name, (int?)value.Min, (int?)value.Max),
            SuiteValueType.Int64 or SuiteValueType.DateTime => SuiteFilter.LongRange(field.Name, (long?)value.Min, (long?)value.Max),
            SuiteValueType.Single => SuiteFilter.FloatRange(field.Name, (float?)value.Min, (float?)value.Max),
            _ => SuiteFilter.DoubleRange(field.Name, (double?)value.Min, (double?)value.Max),
        };

        return new() { Filters = [filter] };
    }

    /// <inheritdoc />
    public override object? Data(SearchFilterDeclaration<RangeFilterProperties> declaration) =>
        declaration.Properties.Min is null && declaration.Properties.Max is null ? null : new RangeFilterValue(declaration.Properties.Min, declaration.Properties.Max);

    /// <summary>
    /// Parses one side of a range for the field's value type; empty text is an open side. On a <c>DateTime</c> field a maximum written as an ISO
    /// date without a time (<c>2026-06-30</c>) is the last tick of that UTC day, so the named day is included.
    /// </summary>
    /// <param name="type">The field's value type.</param>
    /// <param name="text">The text.</param>
    /// <param name="value">The bound, or null for an open side.</param>
    /// <param name="isMax">Whether the text is the range's maximum.</param>
    /// <returns>False for text that is not a finite value of the type (fractions are rejected on whole-number fields).</returns>
    private static bool TryParse(SuiteValueType type, string text, out decimal? value, bool isMax)
    {
        value = null;
        if (text.Length == 0)
        {
            return true;
        }

        if (type == SuiteValueType.DateTime)
        {
            if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
            {
                return false;
            }

            // The maximum is inclusive, so a whole day ends one tick before the next midnight; only an ISO date without a time names a whole day.
            value = isMax && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? date.Ticks + TimeSpan.TicksPerDay - 1 : date.Ticks;
            return true;
        }

        // decimal rejects NaN and Infinity, which double would accept.
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        value = number;
        return Fits(type, number);
    }

    /// <summary>
    /// Whether a number fits a range on a field of <paramref name="type"/>: a whole number within <see cref="int"/>'s range on Int32 fields and
    /// within <see cref="long"/>'s on Int64 and DateTime (UTC ticks) fields; any number on the other number fields.
    /// </summary>
    /// <param name="type">The field's value type.</param>
    /// <param name="number">The number.</param>
    /// <returns>True when the filter can apply it.</returns>
    internal static bool Fits(SuiteValueType type, decimal number) => type switch
    {
        SuiteValueType.Int32 => decimal.Truncate(number) == number && number is >= int.MinValue and <= int.MaxValue,
        SuiteValueType.Int64 or SuiteValueType.DateTime => decimal.Truncate(number) == number && number is >= long.MinValue and <= long.MaxValue,
        _ => true,
    };

    /// <summary>Moves a bound inside the declared Min and Max.</summary>
    /// <param name="value">The bound, or null.</param>
    /// <param name="properties">The settings.</param>
    /// <returns>The clamped bound, or null.</returns>
    private static decimal? Clamp(decimal? value, RangeFilterProperties properties)
    {
        if (value is not { } bound)
        {
            return null;
        }

        if (properties.Min is { } min && bound < min)
        {
            bound = min;
        }

        if (properties.Max is { } max && bound > max)
        {
            bound = max;
        }

        return bound;
    }
}

/// <summary>One sort a <see cref="SortFilter"/> offers.</summary>
/// <param name="Key">The URL value that selects it.</param>
/// <param name="Field">The Lucene field name: a single-valued Keyword or Number field of the document.</param>
/// <param name="Descending">Whether it sorts high to low.</param>
public sealed record SortFilterOption(string Key, string Field, bool Descending)
{
    /// <summary>Text for people, sent as the option's label; null uses <see cref="Key"/>. Plain text: clients render it as text.</summary>
    public string? Label { get; init; }
}

/// <summary>Settings of a <see cref="SortFilter"/>: the sorts it offers.</summary>
public sealed class SortFilterProperties
{
    /// <summary>The sorts, selected by key.</summary>
    public List<SortFilterOption> Options { get; } = [];

    /// <summary>
    /// Label of relevance order, the option with the empty value that every sort filter offers first. The Widgets package's pages and search
    /// endpoints show the site string whose key is this text in the request's language, else the text as written. Null (the default) labels it
    /// "Relevance"; those pages and endpoints replace that with the visitor string <c>Sort.Relevance</c> in the request's language.
    /// </summary>
    public string? RelevanceLabel { get; set; }

    /// <summary>Adds a sort.</summary>
    /// <param name="key">The URL value that selects it.</param>
    /// <param name="field">The Lucene field name, for example <c>nameof(ProductDocument.Price)</c> unless <c>[SuiteField]</c> renames it.</param>
    /// <param name="descending">Whether it sorts high to low.</param>
    /// <param name="label">
    /// Text for people, for example "Price: low to high"; null uses the key. The Widgets package's pages and search endpoints show the site string
    /// whose key is this text in the request's language, else the text as written.
    /// </param>
    /// <returns>These settings.</returns>
    public SortFilterProperties Option(string key, string field, bool descending = false, string? label = null)
    {
        Options.Add(new SortFilterOption(key, field, descending) { Label = label });
        return this;
    }
}

/// <summary>Chooses one of the declared sorts by key (<c>sort=price</c>); without a value, results keep relevance order.</summary>
public sealed class SortFilter : SearchFilterType<SortFilterOption, SortFilterProperties>
{
    /// <summary>The registered identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.Sort";

    /// <summary>The label of relevance order when <see cref="SortFilterProperties.RelevanceLabel"/> is not set.</summary>
    private const string DefaultRelevanceLabel = "Relevance";

    /// <inheritdoc />
    public override void Validate(SearchFilterDeclaration<SortFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Properties.Options.Count == 0)
        {
            errors.Add("Sort needs at least one option.");
        }

        foreach (var option in declaration.Properties.Options)
        {
            var field = declaration.DocumentFields.FirstOrDefault(candidate => candidate.Name == option.Field);
            if (field is not { MultiValued: false, Kind: SuiteFieldKind.Keyword or SuiteFieldKind.Number })
            {
                errors.Add($"Sort option '{option.Key}' needs a single-valued Keyword or Number field; '{option.Field}' is not one.");
            }
        }

        foreach (var key in declaration.Properties.Options.GroupBy(option => option.Key).Where(group => group.Count() > 1).Select(group => group.Key))
        {
            errors.Add($"Sort option '{key}' is declared twice.");
        }

        foreach (var option in declaration.Properties.Options.Where(option => option.Label is not null && string.IsNullOrWhiteSpace(option.Label)))
        {
            errors.Add($"Sort option '{option.Key}' has a blank label; leave it null to use the key.");
        }

        if (declaration.Properties.RelevanceLabel is { } relevance && string.IsNullOrWhiteSpace(relevance))
        {
            errors.Add("Sort's RelevanceLabel is blank; leave it null for the default.");
        }
    }

    /// <inheritdoc />
    public override bool TryBind(SearchFilterDeclaration<SortFilterProperties> declaration, IReadOnlyList<string> raw, out SortFilterOption value)
    {
        value = declaration.Properties.Options.FirstOrDefault(option => option.Key == raw[0])!;
        return value is not null;
    }

    /// <inheritdoc />
    public override SearchFilterContribution Apply(SearchFilterDeclaration<SortFilterProperties> declaration, SortFilterOption value)
    {
        var field = declaration.DocumentFields.First(candidate => candidate.Name == value.Field);
        var type = field.ValueType switch
        {
            SuiteValueType.Int32 => SortFieldType.INT32,
            SuiteValueType.Int64 or SuiteValueType.DateTime => SortFieldType.INT64,
            SuiteValueType.Single => SortFieldType.SINGLE,
            SuiteValueType.Double or SuiteValueType.Decimal => SortFieldType.DOUBLE,
            _ => SortFieldType.STRING,
        };

        // Documents without the field (other content types in a mixed index) sort after every document that has it, in both directions.
        // Lucene.NET compares numeric missing values as J2N boxes, not as CLR numbers.
        var sortField = new SortField(field.Name, type, value.Descending);
        sortField.SetMissingValue((object)((type, value.Descending) switch
        {
            (SortFieldType.INT32, false) => J2N.Numerics.Int32.GetInstance(int.MaxValue),
            (SortFieldType.INT32, true) => J2N.Numerics.Int32.GetInstance(int.MinValue),
            (SortFieldType.INT64, false) => J2N.Numerics.Int64.GetInstance(long.MaxValue),
            (SortFieldType.INT64, true) => J2N.Numerics.Int64.GetInstance(long.MinValue),
            (SortFieldType.SINGLE, false) => J2N.Numerics.Single.GetInstance(float.MaxValue),
            (SortFieldType.SINGLE, true) => J2N.Numerics.Single.GetInstance(float.MinValue),
            (SortFieldType.DOUBLE, false) => J2N.Numerics.Double.GetInstance(double.MaxValue),
            (SortFieldType.DOUBLE, true) => J2N.Numerics.Double.GetInstance(double.MinValue),
            (_, false) => SortField.STRING_LAST,
            _ => SortField.STRING_FIRST,
        }));

        return new() { Sort = new Sort(sortField) };
    }

    /// <inheritdoc />
    public override object? Data(SearchFilterDeclaration<SortFilterProperties> declaration) =>
        declaration.Properties.Options.Select(option => option.Key).ToArray();

    /// <summary>
    /// Relevance order first (the empty value, labeled <see cref="SortFilterProperties.RelevanceLabel"/>, "Relevance" when it is not set), then the declared sorts in declaration
    /// order, each labeled with its label or key; the current sort is selected, relevance when the request has none.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="value">The chosen sort, or null for relevance.</param>
    /// <param name="response">Not used: sorts have no counts.</param>
    /// <returns>The options.</returns>
    public override IReadOnlyList<SuiteFilterOption>? Options(SearchFilterDeclaration<SortFilterProperties> declaration, SortFilterOption? value, SuiteSearchResponse response) =>
    [
        new SuiteFilterOption(string.Empty, declaration.Properties.RelevanceLabel ?? DefaultRelevanceLabel, null, value is null),
        .. declaration.Properties.Options.Select(option => new SuiteFilterOption(option.Key, option.Label ?? option.Key, null, option.Key == value?.Key)),
    ];
}

/// <summary>What a <see cref="CustomFilterProperties.Apply"/> delegate receives.</summary>
/// <param name="Values">The filter's raw request values: at least one, at most 20, none longer than 256 characters.</param>
/// <param name="TimeProvider">The application's clock, for cutoffs such as "the last 90 days"; tests replace it to fix the date.</param>
/// <param name="Services">
/// The application's root service provider. Singleton services only: request-scoped services are not available to filters, and resolving one
/// throws when scope validation is on.
/// </param>
public sealed record CustomFilterContext(IReadOnlyList<string> Values, TimeProvider TimeProvider, IServiceProvider Services);

/// <summary>Settings of a <see cref="CustomFilter"/>.</summary>
public sealed class CustomFilterProperties
{
    /// <summary>Turns the raw values into a contribution, or null when they do not bind. Must be thread-safe.</summary>
    public Func<CustomFilterContext, SearchFilterContribution?>? Apply { get; set; }
}

/// <summary>A filter defined by a delegate in its settings, for one-off needs that do not merit a filter type of their own.</summary>
/// <param name="timeProvider">The clock passed to <see cref="CustomFilterProperties.Apply"/>.</param>
/// <param name="services">The root service provider passed to <see cref="CustomFilterProperties.Apply"/>.</param>
/// <remarks>The search binder creates the filter type from the application's services, so a delegate gets the same clock and services as the rest of the Suite.</remarks>
public sealed class CustomFilter(TimeProvider timeProvider, IServiceProvider services) : SearchFilterType<SearchFilterContribution, CustomFilterProperties>
{
    /// <summary>The registered identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.Custom";

    /// <inheritdoc />
    public override void Validate(SearchFilterDeclaration<CustomFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Properties.Apply is null)
        {
            errors.Add("Custom needs CustomFilterProperties.Apply.");
        }
    }

    /// <inheritdoc />
    public override bool TryBind(SearchFilterDeclaration<CustomFilterProperties> declaration, IReadOnlyList<string> raw, out SearchFilterContribution value)
    {
        value = declaration.Properties.Apply!(new CustomFilterContext(raw, timeProvider, services))!;
        return value is not null;
    }

    /// <inheritdoc />
    public override SearchFilterContribution Apply(SearchFilterDeclaration<CustomFilterProperties> declaration, SearchFilterContribution value) => value;
}
