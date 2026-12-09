namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>Rollup input mirroring one <see cref="SearchEventInfo"/> row.</summary>
/// <remarks>
/// <see cref="DidYouMeanText"/> and <see cref="DidYouMeanSource"/> describe the suggestion the row showed (null when none);
/// <see cref="DidYouMeanOf"/> is the id of the search whose suggestion started this row's search (null otherwise).
/// </remarks>
internal sealed record RawSearchRow(
    int Id,
    Guid SearchId,
    int Sequence,
    Guid? SessionId,
    DateTime ReceivedUtc,
    string IndexName,
    string QueryText,
    int Page,
    int PageSize,
    int ResultCount,
    int LatencyMs,
    bool IsSubmit,
    string? DidYouMeanText = null,
    int? DidYouMeanSource = null,
    Guid? DidYouMeanOf = null);
