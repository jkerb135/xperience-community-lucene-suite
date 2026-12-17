using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class RollupDidYouMeanTests
{
    private const string Index = "dancinggoat";
    private const int Popular = SearchEventInfo.DidYouMeanSourcePopularSearch;
    private const int IndexTerms = SearchEventInfo.DidYouMeanSourceIndexTerms;
    private static readonly DateOnly Day = new(2026, 10, 9);
    private static readonly DateTime T0 = new(2026, 10, 9, 10, 0, 0, DateTimeKind.Utc);
    private static readonly RollupSettings Defaults = RollupSettings.From(new SuiteAnalyticsOptions());
    private static int nextId;

    [Fact]
    public void ShownOnly_CountsShown_WithTheText_AndNothingAccepted()
    {
        var kpi = Single(Roll([Shown(Guid.NewGuid(), 0, "colombia", "columbia", IndexTerms, results: 0)]));

        Assert.Equal(("colombia", 1, 0, 0, 0, 0, 0, "columbia"), Counts(kpi));
    }

    [Fact]
    public void Accepted_WithoutResults_IsAcceptedButNotHelped_OnTheTypedQuerysRow()
    {
        var shownBy = Guid.NewGuid();

        var kpis = Roll([Shown(shownBy, 0, "colombia", "columbia", IndexTerms), Following(shownBy, 30, "columbia", results: 0)]);

        Assert.Equal(("colombia", 1, 1, 0, 0, 0, 0, "columbia"), Counts(Of(kpis, "colombia")));
        // The accepting search is also an ordinary search of its own text, with no Did you mean credit there.
        var accepting = Of(kpis, "columbia");
        Assert.Equal((1, 1), (accepting.Searches, accepting.ZeroResultSearches));
        Assert.Equal(("columbia", 0, 0, 0, 0, 0, 0, (string?)null), Counts(accepting));
    }

    [Fact]
    public void Accepted_WithUnknownResults_IsAcceptedButNotHelped()
    {
        var shownBy = Guid.NewGuid();

        var kpis = Roll([Shown(shownBy, 0, "colombia", "columbia", IndexTerms), Following(shownBy, 30, "columbia") with { ResultCount = null }]);

        Assert.Equal((1, 1, 0), DidYouMean(Of(kpis, "colombia")));
    }

    [Fact]
    public void Accepted_WithResults_IsHelped()
    {
        var shownBy = Guid.NewGuid();

        var kpi = Of(Roll([Shown(shownBy, 0, "colombia", "columbia", Popular), Following(shownBy, 30, "columbia", results: 4)]), "colombia");

        Assert.Equal(("colombia", 1, 1, 1, 1, 1, 1, "columbia"), Counts(kpi));
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.001, false)]
    public void AcceptingRow_JustInsideOrOutsideTheWindow(double secondsPastWindow, bool accepted)
    {
        var shownBy = Guid.NewGuid();

        var kpi = Of(Roll([Shown(shownBy, 0, "colombia", "columbia", IndexTerms), Following(shownBy, Defaults.AttributionWindow.TotalSeconds + secondsPastWindow, "columbia")]), "colombia");

        Assert.Equal((1, accepted ? 1 : 0, accepted ? 1 : 0), (kpi.DidYouMeanShownSearches, kpi.DidYouMeanAcceptedSearches, kpi.DidYouMeanHelpedSearches));
    }

    [Fact]
    public void AcceptingRowAfterMidnight_WithinTheWindow_IsCreditedToTheShowingDay_AndCountedAsASearchTheNextDay()
    {
        var shownBy = Guid.NewGuid();
        var showingAt = new DateTime(2026, 10, 9, 23, 50, 0, DateTimeKind.Utc);
        RawSearchRow[] rows = [Shown(shownBy, showingAt, "colombia", "columbia", IndexTerms), Following(shownBy, showingAt.AddMinutes(20), "columbia", results: 2)];

        var today = Single(Roll(rows));
        var tomorrow = Single(Roll(rows, day: Day.AddDays(1)));

        Assert.Equal(("colombia", 1, 1, 1, 0, 0, 0, "columbia"), Counts(today));
        Assert.Equal(("columbia", 1), (tomorrow.QueryText, tomorrow.Searches));
        Assert.Equal(("columbia", 0, 0, 0, 0, 0, 0, (string?)null), Counts(tomorrow));
    }

    [Fact]
    public void AcceptingRowOnAnotherIndex_IsNotAccepted_AndStaysAnOrdinarySearch()
    {
        var shownBy = Guid.NewGuid();

        var kpis = Roll([Shown(shownBy, 0, "colombia", "columbia", IndexTerms), Following(shownBy, 30, "columbia") with { IndexName = "articles" }]);

        Assert.Equal((1, 0, 0), DidYouMean(Of(kpis, "colombia")));
        Assert.Equal(1, kpis.Single(kpi => kpi.IndexName == "articles").Searches);
    }

    [Fact]
    public void UnknownDidYouMeanOf_IsAcceptedNowhere_AndStaysAnOrdinarySearch()
    {
        var kpis = Roll([Shown(Guid.NewGuid(), 0, "colombia", "columbia", IndexTerms), Following(Guid.NewGuid(), 30, "columbia")]);

        Assert.All(kpis, kpi => Assert.Equal(0, kpi.DidYouMeanAcceptedSearches));
        Assert.Equal(1, Of(kpis, "columbia").Searches);
    }

    [Fact]
    public void AcceptingRowReceivedBeforeTheShowingRow_IsNotAccepted()
    {
        var shownBy = Guid.NewGuid();

        var kpi = Of(Roll([Shown(shownBy, 30, "colombia", "columbia", IndexTerms), Following(shownBy, 0, "columbia")]), "colombia");

        Assert.Equal((1, 0, 0), DidYouMean(kpi));
    }

    [Fact]
    public void DidYouMeanOfASearchThatShowedNothing_IsNotAccepted()
    {
        var shownBy = Guid.NewGuid();

        var kpis = Roll([Row(shownBy, 1, T0, "colombia"), Following(shownBy, 30, "columbia")]);

        Assert.All(kpis, kpi => Assert.Equal((0, 0, 0), DidYouMean(kpi)));
    }

    [Fact]
    public void DoubleClickOnOneSuggestion_CountsOnce_HelpedWhenEitherFoundResults()
    {
        var shownBy = Guid.NewGuid();

        var kpi = Of(
            Roll([Shown(shownBy, 0, "colombia", "columbia", Popular), Following(shownBy, 30, "columbia", results: 0), Following(shownBy, 31, "columbia", results: 6)]),
            "colombia");

        Assert.Equal(("colombia", 1, 1, 1, 1, 1, 1, "columbia"), Counts(kpi));
    }

    [Fact]
    public void ShownOnlyOnAFragmentRow_IsNotShown()
    {
        var id = Guid.NewGuid();

        // "colom" showed a suggestion, but the counted text is "colombia", whose row showed none.
        var kpi = Single(Roll([Row(id, 1, T0, "colom") with { DidYouMeanText = "colombo", DidYouMeanSource = IndexTerms }, Row(id, 2, T0.AddSeconds(2), "colombia")]));

        Assert.Equal(("colombia", 0, 0, 0, 0, 0, 0, (string?)null), Counts(kpi));
    }

    [Fact]
    public void TwoSuggestionsOnOneQuery_KeepTheMostShownText()
    {
        var kpi = Single(Roll(
        [
            Shown(Guid.NewGuid(), 0, "colombia", "columbo", IndexTerms),
            Shown(Guid.NewGuid(), 100, "colombia", "columbia", Popular),
            Shown(Guid.NewGuid(), 200, "colombia", "columbia", Popular),
        ]));

        Assert.Equal(("colombia", 3, 0, 0, 2, 0, 0, "columbia"), Counts(kpi));
    }

    [Fact]
    public void TwoSuggestionsShownEquallyOften_KeepTheOrdinalFirstText()
    {
        var kpi = Single(Roll([Shown(Guid.NewGuid(), 0, "colombia", "columbo", IndexTerms), Shown(Guid.NewGuid(), 100, "colombia", "columbia", IndexTerms)]));

        Assert.Equal("columbia", kpi.DidYouMeanText);
    }

    [Fact]
    public void PerSourceCounts_SplitPopularFromIndexTerms()
    {
        Guid popular = Guid.NewGuid(), terms = Guid.NewGuid(), termsHelped = Guid.NewGuid();

        var kpi = Of(
            Roll(
            [
                Shown(popular, 0, "colombia", "columbia", Popular), Following(popular, 10, "columbia", results: 0),
                Shown(terms, 100, "colombia", "colombo", IndexTerms), Following(terms, 110, "colombo", results: 0),
                Shown(termsHelped, 200, "colombia", "colombo", IndexTerms), Following(termsHelped, 210, "colombo", results: 3),
                Shown(Guid.NewGuid(), 300, "colombia", "columbia", Popular),
            ]),
            "colombia");

        Assert.Equal(("colombia", 4, 3, 1, 2, 1, 0, "colombo"), Counts(kpi));
    }

    [Fact]
    public void RowsWithoutDidYouMeanColumns_CountAsZero()
    {
        var kpi = Single(Roll([Row(Guid.NewGuid(), 1, T0, "coffee"), Row(Guid.NewGuid(), 1, T0.AddMinutes(1), "coffee")]));

        Assert.Equal(("coffee", 0, 0, 0, 0, 0, 0, (string?)null), Counts(kpi));
    }

    [Fact]
    public void CollationMerge_SumsTheCounters_AndKeepsTheTextOfTheMostShownDuplicate()
    {
        DailyKpi Kpi(string text, int searches, int shown, string? suggestion) =>
            new(Day, Index, text, searches, 0, 0, 0, 0, 0, 0, 0, 1, new int[SearchDailyInfo.LatencyBucketCount], shown, 1, 1, shown, 1, 0, suggestion);

        var merged = DailyRollupStore.MergeCollationDuplicates(
            [Kpi("strasse", 10, 1, "strand"), Kpi("straße", 2, 3, "strasse"), Kpi("strasze", 1, 3, "strasbourg")],
            new Dictionary<(string, string), string> { [(Index, "straße")] = "strasse", [(Index, "strasze")] = "strasse" });

        var kpi = Assert.Single(merged);
        Assert.Equal(("strasse", 13), (kpi.QueryText, kpi.Searches));
        // Equal shown counts (3 and 3) fall back to the ordinal-first text.
        Assert.Equal(("strasse", 7, 3, 3, 7, 3, 0, "strasbourg"), Counts(kpi));
    }

    private static (string QueryText, int Shown, int Accepted, int Helped, int PopularShown, int PopularAccepted, int PopularHelped, string? Text) Counts(DailyKpi kpi) =>
        (kpi.QueryText, kpi.DidYouMeanShownSearches, kpi.DidYouMeanAcceptedSearches, kpi.DidYouMeanHelpedSearches,
            kpi.DidYouMeanPopularShownSearches, kpi.DidYouMeanPopularAcceptedSearches, kpi.DidYouMeanPopularHelpedSearches, kpi.DidYouMeanText);

    private static (int Shown, int Accepted, int Helped) DidYouMean(DailyKpi kpi) =>
        (kpi.DidYouMeanShownSearches, kpi.DidYouMeanAcceptedSearches, kpi.DidYouMeanHelpedSearches);

    private static RawSearchRow Row(Guid searchId, int sequence, DateTime receivedUtc, string query, int results = 10) =>
        new(Interlocked.Increment(ref nextId), searchId, sequence, null, receivedUtc, Index, query, 1, 10, results, 20, true);

    private static RawSearchRow Shown(Guid searchId, double seconds, string query, string suggestion, int source, int results = 0) =>
        Shown(searchId, T0.AddSeconds(seconds), query, suggestion, source, results);

    private static RawSearchRow Shown(Guid searchId, DateTime receivedUtc, string query, string suggestion, int source, int results = 0) =>
        Row(searchId, 1, receivedUtc, query, results) with { DidYouMeanText = suggestion, DidYouMeanSource = source };

    private static RawSearchRow Following(Guid shownBy, double seconds, string query, int results = 10) =>
        Following(shownBy, T0.AddSeconds(seconds), query, results);

    private static RawSearchRow Following(Guid shownBy, DateTime receivedUtc, string query, int results = 10) =>
        Row(Guid.NewGuid(), 1, receivedUtc, query, results) with { DidYouMeanOf = shownBy };

    private static IReadOnlyList<DailyKpi> Roll(IEnumerable<RawSearchRow> searches, DateOnly? day = null) =>
        RollupEngine.Roll(day ?? Day, searches, [], Defaults).Kpis;

    private static DailyKpi Single(IReadOnlyList<DailyKpi> kpis) => Assert.Single(kpis);

    private static DailyKpi Of(IReadOnlyList<DailyKpi> kpis, string queryText) => kpis.Single(kpi => kpi.QueryText == queryText && kpi.IndexName == Index);
}
