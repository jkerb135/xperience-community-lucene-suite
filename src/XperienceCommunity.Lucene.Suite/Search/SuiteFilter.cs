using Lucene.Net.Index;
using Lucene.Net.Search;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>
/// A typed filter on one indexed field, set in <see cref="SuiteSearchRequest.Filters"/>. Filters narrow the results without changing scores;
/// create them with <see cref="Equal"/>, <see cref="Exists"/>, the typed range methods or <see cref="TextRange"/>.
/// </summary>
/// <remarks>
/// Lucene does not record which numeric type a field holds, so a range must use the type the index's indexing strategy wrote:
/// <c>Int32Field</c> → <see cref="IntRange"/>, <c>Int64Field</c> → <see cref="LongRange"/>, <c>SingleField</c> → <see cref="FloatRange"/>,
/// <c>DoubleField</c> → <see cref="DoubleRange"/>. A range of another type matches nothing.
/// </remarks>
public abstract record SuiteFilter
{
    /// <summary>Checks and keeps the field name.</summary>
    /// <param name="field">Indexed field the filter tests.</param>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is null or blank.</exception>
    private protected SuiteFilter(string field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        Field = field;
    }

    /// <summary>Indexed field the filter tests.</summary>
    public string Field { get; }

    /// <summary>Documents whose untokenized field (for example a <c>StringField</c>) holds exactly <paramref name="value"/>.</summary>
    /// <param name="field">Indexed field name.</param>
    /// <param name="value">Exact term, case-sensitive; at most 256 characters.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> or <paramref name="value"/> is null or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="value"/> exceeds 256 characters.</exception>
    public static SuiteEqualFilter Equal(string field, string value) => new(field, value);

    /// <summary>Documents that have any value indexed in <paramref name="field"/>.</summary>
    /// <param name="field">Indexed field name.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is null or blank.</exception>
    public static SuiteExistsFilter Exists(string field) => new(field);

    /// <summary>Documents whose <c>Int32Field</c> value is in the range; a null bound leaves that end open.</summary>
    /// <param name="field">Indexed field name.</param>
    /// <param name="min">Lower bound, or null for none.</param>
    /// <param name="max">Upper bound, or null for none.</param>
    /// <param name="minInclusive">Whether <paramref name="min"/> itself matches.</param>
    /// <param name="maxInclusive">Whether <paramref name="max"/> itself matches.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is blank or <paramref name="min"/> is greater than <paramref name="max"/>.</exception>
    public static SuiteRangeFilter<int> IntRange(string field, int? min, int? max, bool minInclusive = true, bool maxInclusive = true) =>
        new(field, min, max, minInclusive, maxInclusive);

    /// <summary>Documents whose <c>Int64Field</c> value is in the range; a null bound leaves that end open.</summary>
    /// <inheritdoc cref="IntRange" path="/param"/>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is blank or <paramref name="min"/> is greater than <paramref name="max"/>.</exception>
    public static SuiteRangeFilter<long> LongRange(string field, long? min, long? max, bool minInclusive = true, bool maxInclusive = true) =>
        new(field, min, max, minInclusive, maxInclusive);

    /// <summary>Documents whose <c>SingleField</c> value is in the range; a null bound leaves that end open.</summary>
    /// <inheritdoc cref="IntRange" path="/param"/>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is blank or <paramref name="min"/> is greater than <paramref name="max"/>.</exception>
    public static SuiteRangeFilter<float> FloatRange(string field, float? min, float? max, bool minInclusive = true, bool maxInclusive = true) =>
        new(field, min, max, minInclusive, maxInclusive);

    /// <summary>Documents whose <c>DoubleField</c> value is in the range; a null bound leaves that end open.</summary>
    /// <inheritdoc cref="IntRange" path="/param"/>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is blank or <paramref name="min"/> is greater than <paramref name="max"/>.</exception>
    public static SuiteRangeFilter<double> DoubleRange(string field, double? min, double? max, bool minInclusive = true, bool maxInclusive = true) =>
        new(field, min, max, minInclusive, maxInclusive);

    /// <summary>Documents with a term of <paramref name="field"/> between the bounds in ordinal (byte) order, for example dates indexed as sortable strings; a null bound leaves that end open.</summary>
    /// <param name="field">Indexed field name.</param>
    /// <param name="min">Lower bound, or null for none; at most 256 characters.</param>
    /// <param name="max">Upper bound, or null for none; at most 256 characters.</param>
    /// <param name="minInclusive">Whether <paramref name="min"/> itself matches.</param>
    /// <param name="maxInclusive">Whether <paramref name="max"/> itself matches.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is blank or <paramref name="min"/> sorts after <paramref name="max"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When a bound exceeds 256 characters.</exception>
    public static SuiteTextRangeFilter TextRange(string field, string? min, string? max, bool minInclusive = true, bool maxInclusive = true) =>
        new(field, min, max, minInclusive, maxInclusive);

    /// <summary>The Lucene query matching the filtered documents; scores are not used.</summary>
    /// <returns>A new query.</returns>
    internal abstract Query ToQuery();

    /// <summary>Throws when <paramref name="value"/> is longer than the Suite's text limit.</summary>
    /// <param name="value">Text to check; null passes.</param>
    /// <param name="name">Parameter name for the exception.</param>
    private protected static void CheckLength(string? value, string name)
    {
        if (value?.Length > SearchExecutor.MaxTextLength)
        {
            throw new ArgumentOutOfRangeException(name, value.Length, $"Filter values must not exceed {SearchExecutor.MaxTextLength} characters.");
        }
    }
}

/// <summary>Exact-term filter; create with <see cref="SuiteFilter.Equal"/>.</summary>
public sealed record SuiteEqualFilter : SuiteFilter
{
    /// <summary>Checks and keeps the term.</summary>
    internal SuiteEqualFilter(string field, string value)
        : base(field)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        CheckLength(value, nameof(value));
        Value = value;
    }

    /// <summary>Exact term the field must hold.</summary>
    public string Value { get; }

    /// <inheritdoc/>
    internal override Query ToQuery() => new TermQuery(new Term(Field, Value));
}

/// <summary>Field-has-a-value filter; create with <see cref="SuiteFilter.Exists"/>.</summary>
public sealed record SuiteExistsFilter : SuiteFilter
{
    /// <summary>Keeps the field.</summary>
    internal SuiteExistsFilter(string field)
        : base(field)
    {
    }

    /// <inheritdoc/>
    internal override Query ToQuery() => new ConstantScoreQuery(new FieldValueFilter(Field));
}

/// <summary>Numeric range filter; create with <see cref="SuiteFilter.IntRange"/>, <see cref="SuiteFilter.LongRange"/>, <see cref="SuiteFilter.FloatRange"/> or <see cref="SuiteFilter.DoubleRange"/>.</summary>
/// <typeparam name="T">Numeric type of the indexed field: <see cref="int"/>, <see cref="long"/>, <see cref="float"/> or <see cref="double"/>.</typeparam>
public sealed record SuiteRangeFilter<T> : SuiteFilter
    where T : struct, IComparable<T>
{
    /// <summary>Checks and keeps the bounds.</summary>
    internal SuiteRangeFilter(string field, T? min, T? max, bool minInclusive, bool maxInclusive)
        : base(field)
    {
        if (min is { } low && max is { } high && low.CompareTo(high) > 0)
        {
            throw new ArgumentException($"The minimum of the range on '{field}' is greater than its maximum.", nameof(min));
        }

        (Min, Max, MinInclusive, MaxInclusive) = (min, max, minInclusive, maxInclusive);
    }

    /// <summary>Lower bound, or null for none.</summary>
    public T? Min { get; }

    /// <summary>Upper bound, or null for none.</summary>
    public T? Max { get; }

    /// <summary>Whether <see cref="Min"/> itself matches.</summary>
    public bool MinInclusive { get; }

    /// <summary>Whether <see cref="Max"/> itself matches.</summary>
    public bool MaxInclusive { get; }

    /// <inheritdoc/>
    internal override Query ToQuery()
    {
        // T is one of the four types the factories create; boxing reads the nullable bounds back as that type.
        object? min = Min, max = Max;
        return typeof(T) == typeof(int) ? NumericRangeQuery.NewInt32Range(Field, (int?)min, (int?)max, MinInclusive, MaxInclusive)
            : typeof(T) == typeof(long) ? NumericRangeQuery.NewInt64Range(Field, (long?)min, (long?)max, MinInclusive, MaxInclusive)
            : typeof(T) == typeof(float) ? NumericRangeQuery.NewSingleRange(Field, (float?)min, (float?)max, MinInclusive, MaxInclusive)
            : NumericRangeQuery.NewDoubleRange(Field, (double?)min, (double?)max, MinInclusive, MaxInclusive);
    }
}

/// <summary>Term range filter; create with <see cref="SuiteFilter.TextRange"/>.</summary>
public sealed record SuiteTextRangeFilter : SuiteFilter
{
    /// <summary>Checks and keeps the bounds.</summary>
    internal SuiteTextRangeFilter(string field, string? min, string? max, bool minInclusive, bool maxInclusive)
        : base(field)
    {
        CheckLength(min, nameof(min));
        CheckLength(max, nameof(max));
        if (min is not null && max is not null && string.CompareOrdinal(min, max) > 0)
        {
            throw new ArgumentException($"The minimum of the range on '{field}' sorts after its maximum.", nameof(min));
        }

        (Min, Max, MinInclusive, MaxInclusive) = (min, max, minInclusive, maxInclusive);
    }

    /// <summary>Lower bound, or null for none.</summary>
    public string? Min { get; }

    /// <summary>Upper bound, or null for none.</summary>
    public string? Max { get; }

    /// <summary>Whether <see cref="Min"/> itself matches.</summary>
    public bool MinInclusive { get; }

    /// <summary>Whether <see cref="Max"/> itself matches.</summary>
    public bool MaxInclusive { get; }

    /// <inheritdoc/>
    internal override Query ToQuery() => TermRangeQuery.NewStringRange(Field, Min, Max, MinInclusive, MaxInclusive);
}
