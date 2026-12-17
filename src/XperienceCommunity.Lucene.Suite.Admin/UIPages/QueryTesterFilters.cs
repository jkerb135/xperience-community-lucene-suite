using System.Globalization;
using System.Numerics;

using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>One developer filter row of the query tester, as the client sends it.</summary>
public sealed class QueryTesterFilter
{
    /// <summary>Indexed field name.</summary>
    public string? Field { get; set; }

    /// <summary><c>equals</c>, <c>exists</c> or <c>between</c>.</summary>
    public string? Condition { get; set; }

    /// <summary>For <c>between</c>: <c>text</c>, <c>int32</c>, <c>int64</c>, <c>single</c> or <c>double</c>.</summary>
    public string? Type { get; set; }

    /// <summary>For <c>equals</c>: the exact term.</summary>
    public string? Value { get; set; }

    /// <summary>For <c>between</c>: lower bound; empty for none.</summary>
    public string? From { get; set; }

    /// <summary>For <c>between</c>: upper bound; empty for none.</summary>
    public string? To { get; set; }

    /// <summary>True sends the row as part of the access filter (applied to pins whatever the rule says) instead of the filters.</summary>
    public bool Access { get; set; }
}

/// <summary>The query tester's sort, as the client sends it.</summary>
public sealed class QueryTesterSort
{
    /// <summary>Indexed field name; empty sorts by relevance.</summary>
    public string? Field { get; set; }

    /// <summary><c>text</c>, <c>int32</c>, <c>int64</c>, <c>single</c> or <c>double</c>.</summary>
    public string? Type { get; set; }

    /// <summary>True sorts from the highest value down.</summary>
    public bool Descending { get; set; }
}

/// <summary>Turns the query tester's filter rows and sort into the search request's filters, access filter and sort.</summary>
internal static class QueryTesterFilters
{
    /// <summary>Longest field name the tester accepts.</summary>
    internal const int MaxFieldLength = 100;

    /// <summary>Maps the rows: access rows become one access filter (all must match), the rest typed filters.</summary>
    /// <param name="rows">Rows from the client; null for none.</param>
    /// <returns>The typed filters and the access filter (null when no row is an access row).</returns>
    /// <exception cref="ArgumentException">When a row is incomplete, has an unknown condition or type, a value that does not parse, or there are too many rows; the message names the field.</exception>
    public static (IReadOnlyList<SuiteFilter> Filters, Query? Access) Map(IReadOnlyList<QueryTesterFilter?>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return ([], null);
        }

        if (rows.Count > SearchExecutor.MaxFilters)
        {
            throw new ArgumentOutOfRangeException(nameof(rows), rows.Count, LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.toomany", SearchExecutor.MaxFilters));
        }

        var filters = new List<SuiteFilter>();
        BooleanQuery? access = null;
        foreach (var row in rows)
        {
            if (row is null)
            {
                throw new ArgumentException(LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.filters.emptyrow"), nameof(rows));
            }

            var filter = ToFilter(row);
            if (row.Access)
            {
                (access ??= []).Add(filter.ToQuery(), Occur.MUST);
            }
            else
            {
                filters.Add(filter);
            }
        }

        return (filters, access);
    }

    /// <summary>Maps the sort.</summary>
    /// <param name="sort">The client's sort; null or a blank field sorts by relevance.</param>
    /// <returns>The Lucene sort, or null for relevance.</returns>
    /// <exception cref="ArgumentException">When the field is too long or the type is unknown.</exception>
    public static Sort? MapSort(QueryTesterSort? sort)
    {
        if (string.IsNullOrWhiteSpace(sort?.Field))
        {
            return null;
        }

        string field = CheckField(sort.Field);
        var type = sort.Type switch
        {
            "text" => SortFieldType.STRING,
            "int32" => SortFieldType.INT32,
            "int64" => SortFieldType.INT64,
            "single" => SortFieldType.SINGLE,
            "double" => SortFieldType.DOUBLE,
            _ => throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.sorttype", field), nameof(sort)),
        };
        return new Sort(new SortField(field, type, sort.Descending));
    }

    /// <summary>One row as a typed filter.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">When the row is incomplete or a value does not parse.</exception>
    private static SuiteFilter ToFilter(QueryTesterFilter row)
    {
        if (string.IsNullOrWhiteSpace(row.Field))
        {
            throw new ArgumentException(LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.filters.field"), nameof(row));
        }

        string field = CheckField(row.Field);
        switch (row.Condition)
        {
            case "equals":
                if (string.IsNullOrEmpty(row.Value))
                {
                    throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.value", field), nameof(row));
                }

                return SuiteFilter.Equal(field, row.Value);
            case "exists":
                return SuiteFilter.Exists(field);
            case "between":
                string? from = Bound(row.From);
                string? to = Bound(row.To);
                if (from is null && to is null)
                {
                    throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.range", field), nameof(row));
                }

                return row.Type switch
                {
                    "text" => SuiteFilter.TextRange(field, from, to),
                    "int32" => SuiteFilter.IntRange(field, Parse(from, field, int.Parse), Parse(to, field, int.Parse)),
                    "int64" => SuiteFilter.LongRange(field, Parse(from, field, long.Parse), Parse(to, field, long.Parse)),
                    "single" => SuiteFilter.FloatRange(field, Finite(Parse(from, field, float.Parse), field), Finite(Parse(to, field, float.Parse), field)),
                    "double" => SuiteFilter.DoubleRange(field, Finite(Parse(from, field, double.Parse), field), Finite(Parse(to, field, double.Parse), field)),
                    _ => throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.type", field), nameof(row)),
                };
            default:
                throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.condition", field), nameof(row));
        }
    }

    /// <summary>Trims a field name and rejects one over <see cref="MaxFieldLength"/> characters.</summary>
    private static string CheckField(string field)
    {
        field = field.Trim();
        return field.Length <= MaxFieldLength
            ? field
            : throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.fieldlength", MaxFieldLength), nameof(field));
    }

    /// <summary>A trimmed bound, or null when it is empty.</summary>
    private static string? Bound(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Parses a numeric bound in the invariant culture; integers accept no decimals, overflow is an error.</summary>
    /// <exception cref="ArgumentException">When the bound is not a number of the type.</exception>
    private static T? Parse<T>(string? value, string field, Func<string, NumberStyles, IFormatProvider, T> parse)
        where T : struct
    {
        if (value is null)
        {
            return null;
        }

        var styles = typeof(T) == typeof(int) || typeof(T) == typeof(long) ? NumberStyles.Integer : NumberStyles.Float;
        try
        {
            return parse(value, styles, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        {
            throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.parse", value, typeof(T).Name, field), nameof(value), exception);
        }
    }

    /// <summary>Rejects NaN and infinity, which parse but never match a range meaningfully.</summary>
    private static T? Finite<T>(T? value, string field)
        where T : struct, IFloatingPoint<T> =>
        value is { } number && !T.IsFinite(number)
            ? throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.filters.finite", field), nameof(value))
            : value;
}
