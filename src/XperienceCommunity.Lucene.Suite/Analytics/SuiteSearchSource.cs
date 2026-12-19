using CMS.DataEngine;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>
/// Which recorded searches a metric counts: <see cref="All"/> (the default), the <see cref="Pages"/> searches, those of one search
/// <see cref="Endpoint"/>, or the <see cref="Suggestible"/> searches. Endpoint names are compared ignoring case.
/// </summary>
public readonly record struct SuiteSearchSource
{
    /// <summary>Creates a source; only the factory members call it.</summary>
    /// <param name="pages">True for the page searches.</param>
    /// <param name="endpointName">The endpoint's name, or null.</param>
    /// <param name="suggestible">True for the searches of every source but the excluded ones.</param>
    private SuiteSearchSource(bool pages, string? endpointName, bool suggestible = false) =>
        (IsPages, EndpointName, IsSuggestible) = (pages, endpointName, suggestible);

    /// <summary>Every search, whatever its source; the same as <c>default</c>.</summary>
    public static SuiteSearchSource All => default;

    /// <summary>Searches made on the site's pages, and searches recorded without an endpoint.</summary>
    public static SuiteSearchSource Pages { get; } = new(true, null);

    /// <summary>
    /// Every search except those of the sources listed in <c>LuceneSuite:Suggestions:ExcludedSources</c>, the searches query suggestions are
    /// made from; page searches always count. Use it for anything shown to visitors, such as a list of popular searches. Its queries are named
    /// by the surfacing threshold met over these searches only.
    /// </summary>
    public static SuiteSearchSource Suggestible { get; } = new(false, null, suggestible: true);

    /// <summary>True for <see cref="Suggestible"/>, whose excluded sources the report range applies.</summary>
    internal bool IsSuggestible { get; }

    /// <summary>True for <see cref="Pages"/>.</summary>
    internal bool IsPages { get; }

    /// <summary>The endpoint name of an <see cref="Endpoint"/> source; null otherwise.</summary>
    internal string? EndpointName { get; }

    /// <summary>The searches answered by one search endpoint.</summary>
    /// <param name="name">The endpoint's name: its <c>WithName</c>, else its route pattern, or the name site code recorded. Compared ignoring case.</param>
    /// <returns>The source.</returns>
    /// <exception cref="ArgumentException">When <paramref name="name"/> is null, blank or longer than <see cref="SearchEventInfo.EndpointMaxLength"/> characters.</exception>
    public static SuiteSearchSource Endpoint(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name.Length > SearchEventInfo.EndpointMaxLength
            ? throw new ArgumentException($"An endpoint name has at most {SearchEventInfo.EndpointMaxLength} characters.", nameof(name))
            : new(false, name);
    }

    /// <summary>Restricts <paramref name="where"/> to this source's rows of a table with an <c>Endpoint</c> column.</summary>
    /// <typeparam name="TWhere">The query or condition type.</typeparam>
    /// <param name="where">The condition to extend.</param>
    /// <returns><paramref name="where"/>, unchanged for <see cref="All"/> and <see cref="Suggestible"/>.</returns>
    /// <remarks>Pages use IS NULL; an endpoint is a parameter compared under the column's case-insensitive collation.</remarks>
    internal TWhere Apply<TWhere>(TWhere where)
        where TWhere : WhereConditionBase<TWhere>, new() =>
        IsPages ? where.WhereNull(nameof(SearchDailyInfo.Endpoint))
        : EndpointName is { } name ? where.WhereEquals(nameof(SearchDailyInfo.Endpoint), name)
        : where;
}
