namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>A search the site ran itself, as passed to <see cref="ISearchEventRecorder.Record"/>.</summary>
/// <remarks>Query text is scrubbed of e-mail addresses and phone-like numbers and normalized before it is stored. No visitor identity is accepted or stored.</remarks>
public sealed record SearchRecord
{
    /// <summary>Code name of the Kentico Lucene index that was searched.</summary>
    public required string IndexName { get; init; }

    /// <summary>The text the visitor searched for; empty for a browse without text.</summary>
    public required string Query { get; init; }

    /// <summary>Total matching hits; null when unknown. Unknown searches are never counted as searches without results.</summary>
    public int? TotalHits { get; init; }

    /// <summary>Time the search took; null when unknown. Unknown searches are left out of response times.</summary>
    public TimeSpan? Elapsed { get; init; }

    /// <summary>Id of the search this request belongs to; null starts a new submitted search with a new id.</summary>
    public Guid? SearchId { get; init; }

    /// <summary>1-based number of this request within <see cref="SearchId"/>; 1 when null. Only valid with a search id.</summary>
    public int? Sequence { get; init; }

    /// <summary>Whether the visitor submitted this request (as opposed to paging or refining); always true when <see cref="SearchId"/> is null.</summary>
    public bool IsSubmit { get; init; }

    /// <summary>1-based page shown.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Hits per page.</summary>
    public int PageSize { get; init; } = 10;

    /// <summary>Number of filter values applied (for example selected facet values).</summary>
    public int FacetFilterCount { get; init; }

    /// <summary>Id of the search whose "Did you mean" suggestion the visitor followed to start this one; null when none.</summary>
    public Guid? DidYouMeanOf { get; init; }

    /// <summary>
    /// Name of the endpoint or app that ran the search, shown as its source in Search reports (at most 100 characters, stored as given); null for
    /// a page search. Not a visitor identity: use a fixed name per caller.
    /// </summary>
    public string? Endpoint { get; init; }

    /// <summary>
    /// Code name of the Kentico content language the search was limited to (at most 200 characters, stored as given), so Search reports can be
    /// read per language; null when it searched every language. Pass the resolved code name, not a language tag the visitor sent.
    /// </summary>
    public string? LanguageName { get; init; }

    /// <summary>Whether a submitted search also logs the Kentico "Search performed" activity (subject to Kentico consent). Default true.</summary>
    public bool LogActivity { get; init; } = true;
}
