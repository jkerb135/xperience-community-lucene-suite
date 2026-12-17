namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>
/// When filters declared in a <see cref="SuiteSearchDefinitionBuilder{TDocument}.AppliesWhen"/> group apply. A condition reads the request values
/// of other filters in the same definition, as the visitor sent them, compared ordinal (case-sensitive). A filter that is inactive, did not bind,
/// or was left out by the request's filter limit has no value.
/// </summary>
public abstract class SearchFilterCondition
{
    /// <summary>Creates a condition; only the factories of this class do.</summary>
    private protected SearchFilterCondition()
    {
    }

    /// <summary>True when <paramref name="filter"/> applied and its values include <paramref name="value"/>.</summary>
    /// <param name="filter">The name of another filter in the definition.</param>
    /// <param name="value">The request value to look for.</param>
    /// <returns>The condition.</returns>
    public static SearchFilterCondition Is(string filter, string value) => new ValuesCondition(nameof(Is), filter, [value]);

    /// <summary>True when <paramref name="filter"/> applied and its values include any of <paramref name="values"/>.</summary>
    /// <param name="filter">The name of another filter in the definition.</param>
    /// <param name="values">The request values to look for; at least one.</param>
    /// <returns>The condition.</returns>
    public static SearchFilterCondition AnyOf(string filter, params string[] values) => new ValuesCondition(nameof(AnyOf), filter, values);

    /// <summary>True when <paramref name="filter"/> applied with any value.</summary>
    /// <param name="filter">The name of another filter in the definition.</param>
    /// <returns>The condition.</returns>
    public static SearchFilterCondition HasValue(string filter) => new ValuesCondition(nameof(HasValue), filter, null);

    /// <summary>True when every one of <paramref name="conditions"/> is true.</summary>
    /// <param name="conditions">The conditions; at least one.</param>
    /// <returns>The condition.</returns>
    public static SearchFilterCondition All(params SearchFilterCondition[] conditions) => new CombinedCondition(nameof(All), conditions, all: true);

    /// <summary>True when at least one of <paramref name="conditions"/> is true.</summary>
    /// <param name="conditions">The conditions; at least one.</param>
    /// <returns>The condition.</returns>
    public static SearchFilterCondition Any(params SearchFilterCondition[] conditions) => new CombinedCondition(nameof(Any), conditions, all: false);

    /// <summary>The names of the filters the condition reads; blank names are left out (they are reported by <see cref="Problems"/>).</summary>
    internal abstract IEnumerable<string> Names { get; }

    /// <summary>Evaluates the condition.</summary>
    /// <param name="values">Returns a filter's applied request values, or null when it has none.</param>
    /// <returns>Whether the condition holds.</returns>
    internal abstract bool Evaluate(Func<string, IReadOnlyList<string>?> values);

    /// <summary>Describes what is wrong with the condition as declared.</summary>
    /// <returns>One sentence per problem; empty when valid.</returns>
    internal abstract IEnumerable<string> Problems();

    /// <summary>A condition on one filter's values: Is, AnyOf or HasValue (no values).</summary>
    /// <param name="kind">The factory name, for messages.</param>
    /// <param name="filter">The filter read.</param>
    /// <param name="expected">The values looked for; null for HasValue.</param>
    private sealed class ValuesCondition(string kind, string filter, string[]? expected) : SearchFilterCondition
    {
        /// <inheritdoc />
        internal override IEnumerable<string> Names => string.IsNullOrWhiteSpace(filter) ? [] : [filter];

        /// <inheritdoc />
        internal override bool Evaluate(Func<string, IReadOnlyList<string>?> values) =>
            values(filter) is { } applied && (expected is null || expected.Any(value => applied.Contains(value, StringComparer.Ordinal)));

        /// <inheritdoc />
        internal override IEnumerable<string> Problems()
        {
            if (string.IsNullOrWhiteSpace(filter))
            {
                yield return $"{kind}: the filter name is blank.";
            }

            if (expected is not null && (expected.Length == 0 || expected.Any(string.IsNullOrWhiteSpace)))
            {
                yield return $"{this}: give at least one value, none blank.";
            }
        }

        /// <summary>The condition as written, for messages.</summary>
        /// <returns>For example <c>Is(category, Shoes)</c>.</returns>
        public override string ToString() => expected is null ? $"{kind}({filter})" : $"{kind}({string.Join(", ", [filter, .. expected])})";
    }

    /// <summary>All or Any of several conditions.</summary>
    /// <param name="kind">The factory name, for messages.</param>
    /// <param name="conditions">The combined conditions.</param>
    /// <param name="all">True for All, false for Any.</param>
    private sealed class CombinedCondition(string kind, SearchFilterCondition[]? conditions, bool all) : SearchFilterCondition
    {
        /// <inheritdoc />
        internal override IEnumerable<string> Names => (conditions ?? []).OfType<SearchFilterCondition>().SelectMany(condition => condition.Names);

        /// <inheritdoc />
        internal override bool Evaluate(Func<string, IReadOnlyList<string>?> values) =>
            all ? conditions!.All(condition => condition.Evaluate(values)) : conditions!.Any(condition => condition.Evaluate(values));

        /// <inheritdoc />
        internal override IEnumerable<string> Problems()
        {
            if (conditions is null || conditions.Length == 0 || conditions.Any(condition => condition is null))
            {
                return [$"{kind}: give at least one condition, none null."];
            }

            return conditions.SelectMany(condition => condition.Problems());
        }

        /// <summary>The condition as written, for messages.</summary>
        /// <returns>For example <c>All(Is(a, x), HasValue(b))</c>.</returns>
        public override string ToString() => $"{kind}({string.Join(", ", (conditions ?? []).Select(condition => condition?.ToString()))})";
    }
}
