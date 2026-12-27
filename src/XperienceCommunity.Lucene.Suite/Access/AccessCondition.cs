using Lucene.Net.Index;
using Lucene.Net.Search;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>A condition of an access filter, as built: turned into the Lucene filter and shown in the query tester from the same value.</summary>
internal abstract record AccessCondition
{
    /// <summary>The fields the condition tests, repeats included.</summary>
    public virtual IEnumerable<string> Fields => [];

    /// <summary>Those of <see cref="Fields"/> compared with an exact value.</summary>
    public virtual IEnumerable<string> KeywordFields => [];

    /// <summary>The documents that meet the condition.</summary>
    /// <returns>A new query; scores are not used.</returns>
    /// <exception cref="BooleanQuery.TooManyClausesException">When a group holds more conditions than Lucene allows.</exception>
    public abstract Query ToQuery();

    /// <summary>The condition with the query tester's assumed values in place of the ones the filter built.</summary>
    /// <param name="assumed">The assumed values by field name.</param>
    /// <returns>The condition, unchanged when none of its fields is assumed.</returns>
    public virtual AccessCondition Assume(IReadOnlyDictionary<string, AssumedAccess> assumed) => this;
}

/// <summary>A keyword field holds a value.</summary>
/// <param name="Field">The field.</param>
/// <param name="Value">The value.</param>
internal sealed record AccessFieldCondition(string Field, string Value) : AccessCondition
{
    /// <inheritdoc/>
    public override IEnumerable<string> Fields => [Field];

    /// <inheritdoc/>
    public override IEnumerable<string> KeywordFields => Fields;

    /// <inheritdoc/>
    public override Query ToQuery() => new TermQuery(new Term(Field, Value));

    /// <inheritdoc/>
    public override AccessCondition Assume(IReadOnlyDictionary<string, AssumedAccess> assumed) =>
        assumed.TryGetValue(Field, out var access) && access.Values.Count > 0
            ? new AccessGroupCondition(true, [.. access.Values.Select(value => new AccessFieldCondition(Field, value))])
            : this;
}

/// <summary>A date field is between two bounds, both included.</summary>
/// <param name="Field">The field, holding ticks.</param>
/// <param name="From">The earliest date in UTC, or null.</param>
/// <param name="To">The latest date in UTC, or null.</param>
internal sealed record AccessRangeCondition(string Field, DateTime? From, DateTime? To) : AccessCondition
{
    /// <inheritdoc/>
    public override IEnumerable<string> Fields => [Field];

    /// <inheritdoc/>
    public override Query ToQuery() => NumericRangeQuery.NewInt64Range(Field, From?.Ticks, To?.Ticks, true, true);

    /// <inheritdoc/>
    public override AccessCondition Assume(IReadOnlyDictionary<string, AssumedAccess> assumed) =>
        assumed.TryGetValue(Field, out var access) && (access.From is not null || access.To is not null) ? this with { From = access.From, To = access.To } : this;
}

/// <summary>Several conditions, of which one or all must be met; a group without conditions matches no document.</summary>
/// <param name="Any">Whether one is enough.</param>
/// <param name="Conditions">The conditions.</param>
internal sealed record AccessGroupCondition(bool Any, IReadOnlyList<AccessCondition> Conditions) : AccessCondition
{
    /// <inheritdoc/>
    public override IEnumerable<string> Fields => Conditions.SelectMany(condition => condition.Fields);

    /// <inheritdoc/>
    public override IEnumerable<string> KeywordFields => Conditions.SelectMany(condition => condition.KeywordFields);

    /// <inheritdoc/>
    public override Query ToQuery()
    {
        // A Boolean query without clauses matches no document.
        var group = new BooleanQuery();
        foreach (var condition in Conditions)
        {
            group.Add(condition.ToQuery(), Any ? Occur.SHOULD : Occur.MUST);
        }

        return group;
    }

    /// <inheritdoc/>
    public override AccessCondition Assume(IReadOnlyDictionary<string, AssumedAccess> assumed) => this with { Conditions = [.. Conditions.Select(condition => condition.Assume(assumed))] };
}

/// <summary>Every document.</summary>
internal sealed record AccessEverythingCondition : AccessCondition
{
    /// <summary>The one instance.</summary>
    public static AccessEverythingCondition Instance { get; } = new();

    /// <inheritdoc/>
    public override Query ToQuery() => new MatchAllDocsQuery();
}

/// <summary>Values the query tester assumes for the current visitor in every condition on one field.</summary>
/// <param name="Field">The field.</param>
/// <param name="Values">The values of keyword conditions, of which a document must hold one; empty keeps the filter's.</param>
/// <param name="From">The earliest date of date conditions, or null.</param>
/// <param name="To">The latest date of date conditions, or null; with <paramref name="From"/> null too, the filter's bounds are kept.</param>
internal sealed record AssumedAccess(string Field, IReadOnlyList<string> Values, DateTime? From, DateTime? To);
