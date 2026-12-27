using System.Globalization;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Values the query tester assumes for one field of the site's access filters, as the client sends them.</summary>
public sealed class QueryTesterAssumedAccess
{
    /// <summary>Indexed field name.</summary>
    public string? Field { get; set; }

    /// <summary>The values that replace the filters' own for the field; null or empty keeps theirs.</summary>
    public List<string?>? Values { get; set; }

    /// <summary>For a date field: the first day, <c>yyyy-MM-dd</c> in UTC; null or empty for none.</summary>
    public string? From { get; set; }

    /// <summary>For a date field: the last day, <c>yyyy-MM-dd</c> in UTC, counted to its end; null or empty for none.</summary>
    public string? To { get; set; }
}

/// <summary>One of the site's registered access filters as a query tester search applied it.</summary>
public sealed class QueryTesterAccessFilter
{
    /// <summary>The filter's class name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary><c>applied</c>, or why nothing is shown: <c>failed</c>, <c>empty</c> or <c>unknownField</c>.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The documents the filter lets through, in words; null when it failed or is empty.</summary>
    public string? Rule { get; init; }

    /// <summary>The same with the assumed values in place; null when they change nothing.</summary>
    public string? AssumedRule { get; init; }

    /// <summary>For <c>unknownField</c>: the field no document of the index holds, or that is tokenized and compared with an exact value.</summary>
    public string? UnknownField { get; init; }

    /// <summary>The fields the filter tests, each once, for which values can be assumed.</summary>
    public IReadOnlyList<QueryTesterAccessField> Fields { get; init; } = [];
}

/// <summary>A field an access filter tests.</summary>
public sealed class QueryTesterAccessField
{
    /// <summary>Indexed field name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>True when the filter compares it with dates rather than exact values.</summary>
    public bool IsDate { get; init; }
}

/// <summary>Checks the query tester's assumed access values and puts the site's access filters into words.</summary>
internal static class QueryTesterAccess
{
    /// <summary>Most fields values can be assumed for.</summary>
    internal const int MaxFields = 10;

    /// <summary>Most values of one field.</summary>
    internal const int MaxValues = 20;

    /// <summary>Longest value.</summary>
    internal const int MaxValueLength = 256;

    /// <summary>Most conditions of one group written out; the rest are counted.</summary>
    private const int MaxWritten = 20;

    /// <summary>Most characters of a rule's text.</summary>
    private const int MaxRuleLength = 4000;

    /// <summary>Checks the values the client assumes.</summary>
    /// <param name="assumed">The values by field; null for none.</param>
    /// <returns>The values as the search applies them, without blank ones; a date range ends at the last moment of its last UTC day.</returns>
    /// <exception cref="ArgumentException">
    /// Too many fields or values, a blank, repeated or too long field, a value that is too long, or a date that is not <c>yyyy-MM-dd</c> or
    /// after the range's end.
    /// </exception>
    public static IReadOnlyList<AssumedAccess> Map(List<QueryTesterAssumedAccess?>? assumed)
    {
        if (assumed is null or { Count: 0 })
        {
            return [];
        }

        var mapped = assumed.Take(MaxFields + 1).Select(Map).ToList();
        return mapped.Count <= MaxFields && mapped.DistinctBy(access => access.Field, StringComparer.Ordinal).Count() == mapped.Count ? mapped : throw Invalid();
    }

    /// <summary>The site's access filters as a search applied them.</summary>
    /// <param name="rules">The filters.</param>
    /// <param name="assumed">The values the search assumed.</param>
    /// <returns>The filters in words, in registration order.</returns>
    public static IReadOnlyList<QueryTesterAccessFilter> Describe(IReadOnlyList<SiteAccessRule> rules, IReadOnlyList<AssumedAccess> assumed)
    {
        var values = assumed.ToDictionary(access => access.Field, StringComparer.Ordinal);
        return [.. rules.Select(rule =>
        {
            string? own = rule.Rule is null ? null : Text(rule.Rule, nested: false);
            string? changed = rule is { Status: SiteAccessStatus.Applied, Rule: { } built } ? Text(built.Assume(values), nested: false) : own;
            return new QueryTesterAccessFilter
            {
                Name = rule.Name,
                Status = rule.Status switch
                {
                    SiteAccessStatus.Applied => "applied",
                    SiteAccessStatus.Empty => "empty",
                    SiteAccessStatus.UnknownField => "unknownField",
                    _ => "failed",
                },
                Rule = Shortened(own),
                AssumedRule = changed == own ? null : Shortened(changed),
                UnknownField = rule.UnknownField,
                Fields = rule is { Status: SiteAccessStatus.Applied, Rule: { } applied } ? [.. Fields(applied).DistinctBy(field => field.Name)] : [],
            };
        })];
    }

    /// <summary>A rule's text, cut where no one reads on; nested groups multiply its length.</summary>
    /// <param name="rule">The text, or null.</param>
    /// <returns>At most <see cref="MaxRuleLength"/> characters and an ellipsis, or null.</returns>
    private static string? Shortened(string? rule) => rule?.Length > MaxRuleLength ? $"{rule[..MaxRuleLength]}…" : rule;

    /// <summary>One field's assumed values, checked.</summary>
    /// <param name="access">The values.</param>
    /// <returns>The values as the search applies them.</returns>
    /// <exception cref="ArgumentException">As <see cref="Map(List{QueryTesterAssumedAccess?})"/>.</exception>
    private static AssumedAccess Map(QueryTesterAssumedAccess? access)
    {
        if (string.IsNullOrWhiteSpace(access?.Field) || access.Field.Length > QueryTesterFilters.MaxFieldLength
            || access.Values is { } values && (values.Count > MaxValues || values.Exists(value => value?.Length > MaxValueLength)))
        {
            throw Invalid();
        }

        var from = Day(access.From, access.Field);
        var to = Day(access.To, access.Field)?.AddDays(1).AddTicks(-1);
        return from > to
            ? throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.order", access.Field), nameof(access))
            : new AssumedAccess(access.Field, [.. (access.Values ?? []).OfType<string>().Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal)], from, to);
    }

    /// <summary>Reads a day.</summary>
    /// <param name="day">The day as <c>yyyy-MM-dd</c>; null or blank for none.</param>
    /// <param name="field">The field named in the message.</param>
    /// <returns>Its start in UTC, or null.</returns>
    /// <exception cref="ArgumentException">When it is not a day, or the last one a date can hold.</exception>
    private static DateTime? Day(string? day, string field) =>
        string.IsNullOrWhiteSpace(day) ? null
        : DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            && parsed < DateTime.MaxValue.Date ? parsed
        : throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.date", field), nameof(day));

    /// <summary>The error for values outside the limits, which the client's own form does not send.</summary>
    /// <returns>The exception to throw.</returns>
    private static ArgumentException Invalid() =>
        new(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.invalid", MaxFields, MaxValues, MaxValueLength));

    /// <summary>The fields a condition tests.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>The fields in order, repeats included.</returns>
    private static IEnumerable<QueryTesterAccessField> Fields(AccessCondition condition) => condition switch
    {
        AccessGroupCondition group => group.Conditions.SelectMany(Fields),
        AccessFieldCondition { Field: var field } => [new QueryTesterAccessField { Name = field }],
        AccessRangeCondition { Field: var field } => [new QueryTesterAccessField { Name = field, IsDate = true }],
        _ => [],
    };

    /// <summary>A condition in words, e.g. <c>Type = Product or Published up to 2026-12-19 23:59 UTC</c>.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="nested">Whether it stands inside a group, so a group of several conditions needs parentheses.</param>
    /// <returns>The text; a group's conditions after the first <see cref="MaxWritten"/> are counted only.</returns>
    private static string Text(AccessCondition condition, bool nested)
    {
        switch (condition)
        {
            case AccessFieldCondition field:
                return LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.value", field.Field, field.Value);
            case AccessRangeCondition { From: { } from, To: { } to } range:
                return LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.between", range.Field, Time(from), Time(to));
            case AccessRangeCondition { From: { } from } range:
                return LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.from", range.Field, Time(from));
            case AccessRangeCondition { To: { } to } range:
                return LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.to", range.Field, Time(to));
            case AccessGroupCondition { Conditions: [var only] }:
                return Text(only, nested);
            case AccessGroupCondition { Conditions.Count: > 0 } group:
                var written = group.Conditions.Take(MaxWritten).Select(inner => Text(inner, nested: true)).ToList();
                if (group.Conditions.Count > MaxWritten)
                {
                    written.Add(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.access.more", group.Conditions.Count - MaxWritten));
                }

                string joined = string.Join(LuceneSuiteAdminResources.Get(group.Any ? "lucenesuite.admin.querytester.access.or" : "lucenesuite.admin.querytester.access.and"), written);
                return nested ? $"({joined})" : joined;
            case AccessGroupCondition:
                return LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.access.nothing");
            default:
                return LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.access.everything");
        }
    }

    /// <summary>A bound as the index holds it, to the minute; the same in every admin language.</summary>
    /// <param name="value">The bound.</param>
    /// <returns>The date, with its time unless it is midnight.</returns>
    private static string Time(DateTime value) => value.ToString(value.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
