namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>Collects the conditions of an <see cref="ISuiteAccessFilter"/>.</summary>
public sealed class SuiteAccessFilterBuilder
{
    private readonly List<AccessCondition> conditions = [];

    /// <summary>Created by the Suite only.</summary>
    internal SuiteAccessFilterBuilder()
    {
    }

    /// <summary>The conditions added so far.</summary>
    internal IReadOnlyList<AccessCondition> Conditions => conditions;

    /// <summary>Documents whose untokenized field (a keyword field) holds exactly <paramref name="value"/>; for a field with several values, one of them.</summary>
    /// <param name="field">Indexed field name. Nothing is shown when no document of the index holds the field.</param>
    /// <param name="value">The exact value, case-sensitive.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> or <paramref name="value"/> is null or blank; thrown out of the filter, it shows nothing.</exception>
    public SuiteAccessFilterBuilder Field(string field, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Add(new AccessFieldCondition(field, value));
    }

    /// <summary>Documents whose date field is between the bounds, both included; a document without a date is left out.</summary>
    /// <param name="field">Indexed name of a <see cref="DateTime"/> field of a Suite document. Nothing is shown when no document of the index holds the field.</param>
    /// <param name="from">Earliest date and time, or null for none.</param>
    /// <param name="to">Latest date and time, or null for none.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> is null or blank, both bounds are null or <paramref name="from"/> is after <paramref name="to"/>.</exception>
    public SuiteAccessFilterBuilder Range(string field, DateTime? from, DateTime? to)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        if (from is null && to is null)
        {
            throw new ArgumentException($"The date range on '{field}' has no bound.", nameof(from));
        }

        if (from > to)
        {
            throw new ArgumentException($"The date range on '{field}' starts after it ends.", nameof(from));
        }

        return Add(new AccessRangeCondition(field, from, to));
    }

    /// <summary>Documents that meet at least one of the conditions <paramref name="conditions"/> adds. None added matches no document.</summary>
    /// <param name="conditions">Adds the alternatives to the builder it gets.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="conditions"/> is null.</exception>
    public SuiteAccessFilterBuilder AnyOf(Action<SuiteAccessFilterBuilder> conditions) => Group(true, conditions);

    /// <summary>Documents that meet every condition <paramref name="conditions"/> adds. None added matches no document.</summary>
    /// <param name="conditions">Adds the conditions to the builder it gets.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="conditions"/> is null.</exception>
    public SuiteAccessFilterBuilder AllOf(Action<SuiteAccessFilterBuilder> conditions) => Group(false, conditions);

    /// <summary>Every document: the explicit way for a filter to hide nothing, for example from the site's staff. Other conditions still apply.</summary>
    /// <returns>This builder.</returns>
    public SuiteAccessFilterBuilder Everything() => Add(AccessEverythingCondition.Instance);

    /// <summary>Adds a group of nested conditions.</summary>
    /// <param name="any">Whether one condition is enough.</param>
    /// <param name="conditions">Adds the nested conditions.</param>
    /// <returns>This builder.</returns>
    private SuiteAccessFilterBuilder Group(bool any, Action<SuiteAccessFilterBuilder> conditions)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        var group = new SuiteAccessFilterBuilder();
        conditions(group);
        return Add(new AccessGroupCondition(any, [.. group.conditions]));
    }

    /// <summary>Adds one condition.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>This builder.</returns>
    private SuiteAccessFilterBuilder Add(AccessCondition condition)
    {
        conditions.Add(condition);
        return this;
    }
}
