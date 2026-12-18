namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>Rollup input mirroring one <see cref="SearchEventInfo"/> row.</summary>
/// <remarks>
/// <see cref="DidYouMeanText"/> and <see cref="DidYouMeanSource"/> describe the suggestion the row showed (null when none);
/// <see cref="DidYouMeanOf"/> is the id of the search whose suggestion started this row's search (null otherwise).
/// <see cref="ResultCount"/> and <see cref="LatencyMs"/> are null when the recording caller did not know them.
/// <see cref="Endpoint"/> is the search endpoint that answered the row; null for page searches.
/// <see cref="LanguageName"/> is the content language the row's search was limited to; null when it searched every language.
/// <see cref="TestGuid"/> and <see cref="VariantKey"/> are the A/B test variant the row counts toward; null when none.
/// <see cref="SegmentIds"/> are the existing report segments the row matched; null when none.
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
    int? ResultCount,
    int? LatencyMs,
    bool IsSubmit,
    string? DidYouMeanText = null,
    int? DidYouMeanSource = null,
    Guid? DidYouMeanOf = null,
    string? Endpoint = null,
    string? LanguageName = null,
    Guid? TestGuid = null,
    string? VariantKey = null,
    IReadOnlyList<int>? SegmentIds = null);
