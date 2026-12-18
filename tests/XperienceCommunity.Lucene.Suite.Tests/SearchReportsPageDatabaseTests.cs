using System.Globalization;

using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Seeder;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SearchReportsPageDatabaseTests
{
    private const string Index = "reports-page-test";
    private static readonly DateOnly Today = new(2030, 3, 1);

    [DatabaseFact]
    public void Report_MapsEverySectionOfTheService()
    {
        var (from, to) = Seed(days: 30);
        var service = Service();

        var result = SearchReportsPage.Build(service, Index, Arguments(from, to));

        var overview = service.Overview(Index, from, to);
        Assert.Null(result.Error);
        Assert.Equal(("2030-01-30", "2030-02-28", "2029-12-31", "2030-01-29"), (result.From, result.To, result.PreviousFrom, result.PreviousTo));
        Assert.Equal(overview.Current.Searches, result.Current!.Searches);
        Assert.Equal(overview.Current.Ctr, result.Current.Ctr);
        Assert.Equal(overview.Current.SessionDays, result.Current.SessionDays);
        Assert.Equal(0, result.Previous!.Searches);
        Assert.True(result.PreviousIsPartial);
        Assert.Equal("2030-01-30", result.FirstDataDay);
        Assert.Equal("2030-02-28", result.CompleteThrough);
        Assert.Equal(30, result.Days.Count);
        Assert.Equal(overview.Current.Searches, result.Days.Sum(day => day.Searches));
        Assert.Equal(
            (overview.Current.ConvertedSearches, overview.Current.Clicks, overview.Current.ClickPositionSum, overview.Current.SessionDays),
            (result.Days.Sum(day => day.ConvertedSearches), result.Days.Sum(day => day.Clicks), result.Days.Sum(day => day.ClickPositionSum), result.Days.Sum(day => day.SessionDays)));
        Assert.All(result.Days, day => Assert.True(day.IsComplete));
        Assert.Equal(overview.Current.Searches, result.Latency!.Buckets.Sum());
        Assert.Equal(9, result.Latency.BucketUpperBoundsMs.Count);
        Assert.NotNull(result.Latency.P50);
    }

    [DatabaseFact]
    public void Report_InvalidRanges_ReturnAnErrorInsteadOfThrowing()
    {
        var service = Service();

        Assert.NotNull(SearchReportsPage.Build(service, Index, new SearchReportsArguments { From = "2030-02-01", To = "2030-01-01" }).Error);
        Assert.NotNull(SearchReportsPage.Build(service, Index, new SearchReportsArguments { From = "2030-02-01", To = "2030-03-02" }).Error);
        Assert.NotNull(SearchReportsPage.Build(service, Index, new SearchReportsArguments { From = "2030-02-01", To = null }).Error);
        Assert.NotNull(SearchReportsPage.Build(service, Index, new SearchReportsArguments { From = "1/2/2030", To = "2030-02-01" }).Error);
        Assert.Null(SearchReportsPage.Build(service, Index, new SearchReportsArguments { From = "2030-02-01", To = "2030-02-01" }).Error);
    }

    [DatabaseFact]
    public void Queries_MapEverySortAndPage_OfTheService()
    {
        var (from, to) = Seed(days: 30);
        var service = Service();

        foreach (var sort in Enum.GetValues<QuerySort>())
        {
            var expected = service.Queries(Index, from, to, sort, 0, SearchReportsPage.QueryPageSize);
            var result = SearchReportsPage.BuildQueries(service, Index, Queries(from, to, sort.ToString().ToLowerInvariant(), 1));

            Assert.Null(result.Error);
            Assert.Equal(expected.Rows.Select(row => (row.QueryText, row.Searches)), result.Rows.Select(row => (row.QueryText, row.Searches)));
            Assert.Equal(expected.TotalCount, result.TotalCount);
            Assert.Equal(expected.Other?.Searches, result.Other?.Searches);
            Assert.Equal(SearchReportsPage.QueryPageSize, result.PageSize);
        }

        var second = SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 2));
        var expectedSecond = service.Queries(Index, from, to, QuerySort.Searches, SearchReportsPage.QueryPageSize, SearchReportsPage.QueryPageSize);
        Assert.Equal(expectedSecond.Rows.Select(row => row.QueryText), second.Rows.Select(row => row.QueryText));

        var beyond = SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 1000));
        Assert.Null(beyond.Error);
        Assert.Empty(beyond.Rows);
        Assert.Equal(expectedSecond.TotalCount, beyond.TotalCount);
    }

    [DatabaseFact]
    public void Queries_PageSize_TakesAndSkipsThatManyRows_AndAcceptsOnly10_25_50()
    {
        var (from, to) = Seed(days: 30);
        var service = Service();

        foreach (int size in new[] { 10, 50 })
        {
            var expected = service.Queries(Index, from, to, QuerySort.Searches, size, size);
            var result = SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 2, size));

            Assert.Null(result.Error);
            Assert.Equal(size, result.PageSize);
            Assert.Equal(expected.Rows.Select(row => row.QueryText), result.Rows.Select(row => row.QueryText));
            Assert.Equal(expected.TotalCount, result.TotalCount);
        }

        Assert.True(service.Queries(Index, from, to, QuerySort.Searches, 0, 50).Rows.Count > 10, "The seed must fill more than one 10-row page.");
        Assert.Equal(25, SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 1)).PageSize);
        Assert.Equal("Page size must be 10, 25 or 50.", SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 1, 7)).Error);
    }

    [DatabaseFact]
    public void Queries_InvalidInput_ReturnsAnError_AndPlaceholderTextsAreFlagged()
    {
        var (from, to) = Seed(days: 30);
        var service = Service();

        Assert.NotNull(SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "popular", 1)).Error);
        Assert.NotNull(SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "0", 1)).Error);
        Assert.NotNull(SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 0)).Error);
        Assert.NotNull(SearchReportsPage.BuildQueries(service, Index, Queries(to, from, "Searches", 1)).Error);

        // Surfaced (2 days, top of the Searches sort) and containing the scrubber's number placeholder.
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
            new[] { from, from.AddDays(1) }.Select(day => DailyRollupStore.ToInfo(new DailyKpi(day, Index, "order {number}", 50, 0, 0, 0, 0, 0, 0, 0, 1, new int[SearchDailyInfo.LatencyBucketCount]))));

        var rows = SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 1)).Rows;
        Assert.True(Assert.Single(rows, row => row.QueryText == "order {number}").HasPlaceholder);
        Assert.DoesNotContain(rows, row => row.QueryText != "order {number}" && row.HasPlaceholder);
    }

    [DatabaseFact]
    public void TopItems_MapThePage_WithOneTitleLookupForItsItems_AndKeepMissingItems()
    {
        SearchReportDatabaseTests.SeedItems();
        var service = Service();
        var lookups = new List<IReadOnlyCollection<Guid>>();
        IReadOnlyList<SuiteItem> Describe(IReadOnlyCollection<Guid> guids)
        {
            lookups.Add(guids);
            // ItemC is no longer in the index.
            return guids.Where(guid => guid != SearchReportDatabaseTests.ItemC).Select(guid => new SuiteItem(guid, $"title {guid}", "Article")).ToList();
        }

        var result = SearchReportsPage.BuildTopItems(service, Describe, SearchReportDatabaseTests.Index, TopItems("conversions", 1));

        Assert.Null(result.Error);
        Assert.Equal((5, 10, 13L, 7L), (result.TotalCount, result.PageSize, result.ClickedSearches, result.Conversions));
        var expected = service.TopItems(SearchReportDatabaseTests.Index, ItemsFrom, ItemsTo, ItemSort.Conversions, 0, 10).Rows;
        Assert.Equal(
            expected.Select(row => (row.ItemGuid, row.ClickedSearches, row.Conversions, row.AvgClickPosition)),
            result.Rows.Select(row => (row.ItemGuid, row.ClickedSearches, row.Conversions, row.AvgClickPosition)));
        Assert.Equal(expected.Select(row => row.ItemGuid), Assert.Single(lookups));
        var missing = result.Rows[0];
        Assert.Equal((SearchReportDatabaseTests.ItemC, null, null), (missing.ItemGuid, missing.Title, missing.ContentType));
        Assert.All(result.Rows.Skip(1), row => Assert.Equal(($"title {row.ItemGuid}", "Article"), (row.Title, row.ContentType)));

        var second = SearchReportsPage.BuildTopItems(service, Describe, SearchReportDatabaseTests.Index, TopItems("AvgPosition", 2, 25));
        Assert.Equal((25, 5), (second.PageSize, second.TotalCount));
        Assert.Empty(second.Rows);
        // An empty page makes no lookup.
        Assert.Single(lookups);
    }

    [DatabaseFact]
    public void TopItems_InvalidInput_ReturnsAnError()
    {
        SearchReportDatabaseTests.SeedItems();
        var service = Service();
        string? Error(SearchReportsTopItemsArguments arguments) => SearchReportsPage.BuildTopItems(service, guids => [], SearchReportDatabaseTests.Index, arguments).Error;

        Assert.Equal("Unknown sort 'popular'.", Error(TopItems("popular", 1)));
        Assert.Equal("Unknown sort '1'.", Error(TopItems("1", 1)));
        Assert.Equal("Unknown sort ''.", Error(TopItems(null, 1)));
        Assert.Equal("Page must be 1 or higher.", Error(TopItems("ClickedSearches", 0)));
        Assert.Equal("Page size must be 10, 25 or 50.", Error(TopItems("ClickedSearches", 1, 7)));
        Assert.Equal("Page size must be 10, 25 or 50.", Error(TopItems("ClickedSearches", 1, 200)));
        Assert.Equal("From and To must be dates in the yyyy-MM-dd format.", Error(new SearchReportsTopItemsArguments { From = "1/21/2030", To = "2030-01-30", Sort = "ClickedSearches" }));
        Assert.NotNull(Error(new SearchReportsTopItemsArguments { From = "2030-01-30", To = "2030-01-21", Sort = "ClickedSearches" }));
        Assert.Null(Error(TopItems("clickedsearches", 1, 50)));
    }

    [DatabaseFact]
    public void Insights_MapTheFindings_WithEditUrlsOfTheFixesThatApply_AndWriteNothing()
    {
        SearchInsightDatabaseTests.Seed();
        var services = KenticoServices.Value;
        SearchInsightDatabaseTests.CleanupFixes();
        try
        {
            var synonym = new SynonymInfo { IndexName = SearchInsightDatabaseTests.Index, Kind = SynonymSerializer.TwoWay, Input = string.Empty, Terms = """["alpha","alfa"]""", Enabled = true };
            services.GetRequiredService<IInfoProvider<SynonymInfo>>().Set(synonym);
            var rule = SearchInsightDatabaseTests.Rule("Alpha fix", """[{"anchoring":"contains","pattern":"alpha"}]""");
            services.GetRequiredService<IInfoProvider<RuleInfo>>().Set(rule);
            const string counts =
                """
                SELECT (SELECT COUNT(*) FROM LuceneSuite_SearchDaily) + (SELECT COUNT(*) FROM LuceneSuite_SearchEvent) + (SELECT COUNT(*) FROM LuceneSuite_SearchInteraction)
                    + (SELECT COUNT(*) FROM LuceneSuite_Rule) + (SELECT COUNT(*) FROM LuceneSuite_Synonym)
                """;
            int before = Scalar(counts);
            string checksum = SearchInsightDatabaseTests.Checksum();

            var result = SearchReportsPage.BuildInsights(
                SearchInsightDatabaseTests.Service(), id => $"rule/{id}", id => $"synonym/{id}", SearchInsightDatabaseTests.Index, Arguments(SearchInsightDatabaseTests.From, SearchInsightDatabaseTests.To));

            Assert.Equal((before, checksum), (Scalar(counts), SearchInsightDatabaseTests.Checksum()));
            Assert.Null(result.Error);
            Assert.Equal(
                ["BuriedAnswer delta 11", "ContentGap alpha 10", "SlowQuery beta 10", "Regression alpha 10", "RelevanceMiss beta 9"],
                result.Findings.Select(f => $"{f.Kind} {f.QueryText.ToLowerInvariant()} {f.Affected}"));
            Assert.Equal((0, 3, false, false, false), (result.Omitted, result.Considered, result.Truncated, result.PreviousIsPartial, result.AnnotationsFailed));
            Assert.True(result.Findings.Single(f => f.Kind == "SlowQuery").LatencyP95!.IsOverflow);
            foreach (var finding in result.Findings)
            {
                bool alpha = finding.QueryText.Equals("alpha", StringComparison.OrdinalIgnoreCase);
                Assert.Equal(alpha ? [(synonym.SynonymID, $"synonym/{synonym.SynonymID}")] : [], finding.AppliedSynonyms.Select(s => (s.Id, s.EditUrl)));
                Assert.Equal(alpha ? [(rule.RuleID, "Alpha fix", $"rule/{rule.RuleID}")] : [], finding.FiredRules.Select(r => (r.Id, r.Name, r.EditUrl)));
                Assert.False(finding.HasPlaceholder);
            }
        }
        finally
        {
            SearchInsightDatabaseTests.CleanupFixes();
        }
    }

    [DatabaseFact]
    public void Insights_InvalidRanges_ReturnAnErrorInsteadOfThrowing()
    {
        var service = SearchInsightDatabaseTests.Service();
        string Error(string? from, string? to) =>
            SearchReportsPage.BuildInsights(service, id => "", id => "", SearchInsightDatabaseTests.Index, new SearchReportsArguments { From = from, To = to }).Error!;

        Assert.Equal("From and To must be dates in the yyyy-MM-dd format.", Error("1/2/2030", "2030-01-30"));
        Assert.Equal("From and To must be dates in the yyyy-MM-dd format.", Error("2030-01-01", null));
        Assert.NotNull(Error("2030-01-30", "2030-01-01"));
        Assert.NotNull(Error("2020-01-01", "2030-01-30"));
    }

    [DatabaseFact]
    public void DidYouMean_IsMappedIntoTotalsDaysAndTheDidYouMeanView()
    {
        var (from, to) = SeedDidYouMean();
        var service = Service();

        var report = SearchReportsPage.Build(service, Index, Arguments(from, to));
        // Totals and days include the query below the surfacing threshold.
        Assert.Equal((4L, 2L, 1L, 0.25), (report.Current!.DidYouMeanShownSearches, report.Current.DidYouMeanAcceptedSearches, report.Current.DidYouMeanHelpedSearches, report.Current.DidYouMeanHelpedRate));
        Assert.Equal(
            [("2030-01-21", 3L, 1L, 1L), ("2030-01-22", 1L, 1L, 0L)],
            report.Days.Select(day => (day.Day, day.DidYouMeanShownSearches, day.DidYouMeanAcceptedSearches, day.DidYouMeanHelpedSearches)));
        Assert.Null(report.Previous!.DidYouMeanHelpedRate);

        var view = SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "DidYouMean", 1));
        Assert.Null(view.Error);
        var row = Assert.Single(view.Rows);
        Assert.Equal(("colombia", "columbia", "colombo", 3L, 2L, 1L), (row.QueryText, row.SuggestedText, string.Join(",", row.OtherSuggestedTexts), row.DidYouMeanShownSearches, row.DidYouMeanAcceptedSearches, row.DidYouMeanHelpedSearches));
        Assert.Equal(1L, view.Other!.DidYouMeanShownSearches);
        Assert.Null(view.Other.SuggestedText);
        Assert.Empty(view.Other.OtherSuggestedTexts);

        // Other views carry the counts but no texts.
        var top = Assert.Single(SearchReportsPage.BuildQueries(service, Index, Queries(from, to, "Searches", 1)).Rows, r => r.QueryText == "colombia");
        Assert.Equal((3L, null, 0), (top.DidYouMeanShownSearches, top.SuggestedText, top.OtherSuggestedTexts.Count));
    }

    [DatabaseFact]
    public void EveryCommand_CountsTheChosenSource_AndTheSourceChoicesCoverTheRetentionWindow()
    {
        SuiteSearchMetricsDatabaseTests.SeedSources();
        var service = SearchReportDatabaseTests.Service();
        const string index = SearchReportDatabaseTests.Index;
        (long, long, long) Measure(SearchReportsSource? source)
        {
            var report = SearchReportsPage.Build(service, index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Source = source });
            var queries = SearchReportsPage.BuildQueries(service, index, new SearchReportsQueriesArguments { From = "2030-01-21", To = "2030-01-30", Sort = "Searches", Page = 1, Source = source });
            var items = SearchReportsPage.BuildTopItems(service, guids => [], index, new SearchReportsTopItemsArguments { From = "2030-01-21", To = "2030-01-30", Sort = "ClickedSearches", Page = 1, Source = source });
            Assert.Null(report.Error ?? queries.Error ?? items.Error);
            return (report.Current!.Searches, queries.Rows.SingleOrDefault(row => row.QueryText == "oil")?.Searches ?? 0, items.ClickedSearches);
        }

        Assert.Equal((9L, 8L, 3L), Measure(null));
        Assert.Equal((9L, 8L, 3L), Measure(new SearchReportsSource { Kind = "all" }));
        Assert.Equal((3L, 3L, 1L), Measure(new SearchReportsSource { Kind = "pages" }));
        Assert.Equal((6L, 5L, 2L), Measure(new SearchReportsSource { Kind = "endpoint", Endpoint = "/API/STORE" }));
        // An endpoint without searches is not an error: its report is empty.
        Assert.Equal((0L, 0L, 0L), Measure(new SearchReportsSource { Kind = "endpoint", Endpoint = "/api/other" }));

        // The service's today is 2030-01-31; the endpoint's last search was on 2030-01-30.
        DateOnly today = new(2030, 1, 31);
        Assert.Equal(["/api/store"], SearchReportsPage.Endpoints(service, index, today, maxDays: 2));
        Assert.Empty(SearchReportsPage.Endpoints(service, index, today, maxDays: 1));
    }

    // Bug: a language that is not recorded is read as every language, so every language's figures show under its name.
    [DatabaseFact]
    public void EveryCommand_CountsTheChosenLanguage_OrTheSearchesWithoutOne_AndRefusesALanguageNotRecorded()
    {
        SuiteSearchMetricsDatabaseTests.SeedLanguages();
        var service = SearchReportDatabaseTests.Service();
        var insights = SearchInsightDatabaseTests.Service();
        const string index = SearchReportDatabaseTests.Index;
        (string? Error, long Searches, long Oil, long Clicked) Measure(SearchReportsLanguage? language)
        {
            var report = SearchReportsPage.Build(service, index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Language = language });
            var queries = SearchReportsPage.BuildQueries(service, index, new SearchReportsQueriesArguments { From = "2030-01-21", To = "2030-01-30", Sort = "Searches", Page = 1, Language = language });
            var items = SearchReportsPage.BuildTopItems(service, guids => [], index, new SearchReportsTopItemsArguments { From = "2030-01-21", To = "2030-01-30", Sort = "ClickedSearches", Page = 1, Language = language });
            var findings = SearchReportsPage.BuildInsights(insights, id => "", id => "", index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Language = language });
            string? error = report.Error ?? queries.Error ?? items.Error ?? findings.Error;
            Assert.Equal(error is null ? 0 : 4, new[] { report.Error, queries.Error, items.Error, findings.Error }.Count(message => message is not null));
            return (error, report.Current?.Searches ?? 0, queries.Rows.SingleOrDefault(row => row.QueryText == "oil")?.Searches ?? 0, items.ClickedSearches);
        }

        Assert.Equal(((string?)null, 6L, 6L, 4L), Measure(null));
        Assert.Equal(((string?)null, 6L, 6L, 4L), Measure(new SearchReportsLanguage { Kind = "all" }));
        Assert.Equal(((string?)null, 3L, 3L, 1L), Measure(new SearchReportsLanguage { Kind = "language", Name = "en" }));
        // Recorded languages compare ignoring case.
        Assert.Equal(((string?)null, 2L, 2L, 2L), Measure(new SearchReportsLanguage { Kind = "language", Name = "DE" }));
        Assert.Equal(((string?)null, 1L, 1L, 1L), Measure(new SearchReportsLanguage { Kind = "none" }));

        Assert.Equal("No searches in the language \"fr\" are recorded for this index.", Measure(new SearchReportsLanguage { Kind = "language", Name = "fr" }).Error);
        Assert.NotNull(Measure(new SearchReportsLanguage { Kind = "language" }).Error);
        Assert.NotNull(Measure(new SearchReportsLanguage { Kind = "de" }).Error);

        // The page offers the languages recorded over the retention window, and the searches without one.
        var offered = service.RetainedLanguages(index);
        Assert.Equal(["de", "en"], offered.LanguageNames);
        Assert.True(offered.HasUnlimitedSearches);
    }

    // Bug: a command ignores the chosen segment (showing all searches under its name) or sums it with all searches; an invalid or deleted segment
    // ID throws instead of coming back as a validation message, or is read as all searches.
    [DatabaseFact]
    public void EveryCommand_CountsTheChosenSegment_AndRefusesAnInvalidOrUnknownSegment()
    {
        SuiteSearchMetricsDatabaseTests.SeedLanguages();
        var segments = KenticoServices.Value.GetRequiredService<IInfoProvider<SegmentInfo>>();
        var segment = new SegmentInfo { DisplayName = "English readers", Conditions = """{"conditions":[]}""", Enabled = false };
        segments.Set(segment);
        try
        {
            // The segment's rows are the English searches' rows.
            RollupDb.CopyAsSegment(segment.SegmentID);
            Execute(
                $"""
                DELETE FROM LuceneSuite_SearchDaily WHERE SegmentID = {segment.SegmentID} AND (LanguageName IS NULL OR LanguageName <> 'en');
                DELETE FROM LuceneSuite_ItemDaily WHERE SegmentID = {segment.SegmentID} AND (LanguageName IS NULL OR LanguageName <> 'en');
                """);
            var service = SearchReportDatabaseTests.Service();
            var insights = SearchInsightDatabaseTests.Service();
            const string index = SearchReportDatabaseTests.Index;
            (string? Error, long Searches, long Oil, long Clicked) Measure(string? chosen)
            {
                var report = SearchReportsPage.Build(service, index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Segment = chosen });
                var queries = SearchReportsPage.BuildQueries(service, index, new SearchReportsQueriesArguments { From = "2030-01-21", To = "2030-01-30", Sort = "Searches", Page = 1, Segment = chosen });
                var items = SearchReportsPage.BuildTopItems(service, guids => [], index, new SearchReportsTopItemsArguments { From = "2030-01-21", To = "2030-01-30", Sort = "ClickedSearches", Page = 1, Segment = chosen });
                var findings = SearchReportsPage.BuildInsights(insights, id => "", id => "", index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Segment = chosen });
                string? error = report.Error ?? queries.Error ?? items.Error ?? findings.Error;
                Assert.Equal(error is null ? 0 : 4, new[] { report.Error, queries.Error, items.Error, findings.Error }.Count(message => message is not null));
                return (error, report.Current?.Searches ?? 0, queries.Rows.SingleOrDefault(row => row.QueryText == "oil")?.Searches ?? 0, items.ClickedSearches);
            }

            Assert.Equal(((string?)null, 6L, 6L, 4L), Measure(null));
            Assert.Equal(((string?)null, 6L, 6L, 4L), Measure("0"));
            // A disabled segment is still reported, for its history; its 3 "oil" searches are too few to name, so they count in "(other)".
            Assert.Equal(((string?)null, 3L, 0L, 1L), Measure(segment.SegmentID.ToString(CultureInfo.InvariantCulture)));
            Assert.Equal(
                SearchInsightDatabaseTests.Service().Insights(index, new DateOnly(2030, 1, 21), new DateOnly(2030, 1, 30), languageName: "en").Considered,
                SearchReportsPage.BuildInsights(insights, id => "", id => "", index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Segment = segment.SegmentID.ToString(CultureInfo.InvariantCulture) }).Considered);

            foreach (string invalid in new[] { "abc", "-1", "1.5", " 1", (segment.SegmentID + 1000).ToString(CultureInfo.InvariantCulture) })
            {
                Assert.False(string.IsNullOrEmpty(Measure(invalid).Error));
            }

            // The page offers every segment by name, the disabled one too, with the day it started counting (never, here).
            var choice = Assert.Single(SearchReportsPage.SegmentChoices(segments), choice => choice.Id == segment.SegmentID);
            Assert.Equal(("English readers", false, (string?)null), (choice.Name, choice.Enabled, choice.RecordedSince));
        }
        finally
        {
            segments.Delete(segment);
        }
    }

    [DatabaseFact]
    public void Insights_FollowTheChosenSource()
    {
        // Every seeded search is a page search.
        SearchInsightDatabaseTests.Seed();
        var service = SearchInsightDatabaseTests.Service();
        int Considered(SearchReportsSource source)
        {
            var arguments = Arguments(SearchInsightDatabaseTests.From, SearchInsightDatabaseTests.To);
            arguments.Source = source;
            return SearchReportsPage.BuildInsights(service, id => "", id => "", SearchInsightDatabaseTests.Index, arguments).Considered;
        }

        Assert.Equal(3, Considered(new SearchReportsSource { Kind = "pages" }));
        Assert.Equal(0, Considered(new SearchReportsSource { Kind = "endpoint", Endpoint = "/api/store" }));
    }

    [DatabaseTheory]
    [InlineData("endpoint", null)]
    [InlineData("endpoint", " ")]
    [InlineData("endpoint", "101")]
    [InlineData("api", null)]
    [InlineData("", null)]
    public void AnInvalidSource_IsAnErrorOfEveryCommand(string kind, string? endpoint)
    {
        var source = new SearchReportsSource { Kind = kind, Endpoint = endpoint == "101" ? new string('e', 101) : endpoint };
        var service = SearchReportDatabaseTests.Service();
        const string index = SearchReportDatabaseTests.Index;

        Assert.All(
            [
                SearchReportsPage.Build(service, index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Source = source }).Error,
                SearchReportsPage.BuildQueries(service, index, new SearchReportsQueriesArguments { From = "2030-01-21", To = "2030-01-30", Sort = "Searches", Page = 1, Source = source }).Error,
                SearchReportsPage.BuildTopItems(service, guids => [], index, new SearchReportsTopItemsArguments { From = "2030-01-21", To = "2030-01-30", Sort = "ClickedSearches", Page = 1, Source = source }).Error,
                SearchReportsPage.BuildInsights(SearchInsightDatabaseTests.Service(), id => "", id => "", index, new SearchReportsArguments { From = "2030-01-21", To = "2030-01-30", Source = source }).Error,
            ],
            error => Assert.False(string.IsNullOrEmpty(error)));
    }

    [DatabaseFact]
    public void DidYouMeanState_IsOffAtBelowZero_AndMeasuredSinceTheFirstShownDay()
    {
        var options = new SuiteSearchOptions();
        var on = EffectiveIndexSettings.Defaults(options, Index) with { SuggestionDidYouMeanBelow = 1 };
        var service = Service();

        RollupDb.Reset();
        Assert.Equal((false, (string?)null), SearchReportsPage.DidYouMeanState(new FixedIndexSettings(options, on), service, Index));
        Assert.Equal((true, (string?)null), SearchReportsPage.DidYouMeanState(new FixedIndexSettings(options, on with { SuggestionDidYouMeanBelow = 0 }), service, Index));

        SeedDidYouMean();
        Assert.Equal((false, "2030-01-21"), SearchReportsPage.DidYouMeanState(new FixedIndexSettings(options, on), service, Index));
        Assert.Equal((false, (string?)null), SearchReportsPage.DidYouMeanState(new FixedIndexSettings(options, on), service, "another-index"));
    }

    /// <summary>One surfaced query with two suggestion texts over two days, one with none, and one below the surfacing threshold.</summary>
    private static (DateOnly From, DateOnly To) SeedDidYouMean()
    {
        RollupDb.Reset();
        DateOnly first = new(2030, 1, 21), second = new(2030, 1, 22);
        SearchDailyInfo Row(DateOnly day, string query, int searches, int shown = 0, int accepted = 0, int helped = 0, string? text = null) =>
            DailyRollupStore.ToInfo(new DailyKpi(day, Index, query, searches, 0, 0, 0, 0, 0, 0, 0, 1, new int[SearchDailyInfo.LatencyBucketCount])
            {
                DidYouMeanShownSearches = shown,
                DidYouMeanAcceptedSearches = accepted,
                DidYouMeanHelpedSearches = helped,
                DidYouMeanText = text,
            });

        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
        [
            Row(first, "colombia", 3, 2, 1, 1, "columbia"),
            Row(second, "colombia", 3, 1, 1, 0, "colombo"),
            Row(first, "tea", 3),
            Row(second, "tea", 3),
            Row(first, "rare", 1, 1, 0, 0, "rarely"),
        ]);
        return (first, second);
    }

    private static readonly DateOnly ItemsFrom = new(2030, 1, 21);
    private static readonly DateOnly ItemsTo = new(2030, 1, 30);

    private static SearchReportsTopItemsArguments TopItems(string? sort, int page, int? pageSize = null) => new()
    {
        From = ItemsFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        To = ItemsTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Sort = sort,
        Page = page,
        PageSize = pageSize,
    };

    private static SearchReportsQueriesArguments Queries(DateOnly from, DateOnly to, string sort, int page, int? pageSize = null) => new()
    {
        From = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        To = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Sort = sort,
        Page = page,
        PageSize = pageSize,
    };

    private static (DateOnly From, DateOnly To) Seed(int days)
    {
        RollupDb.Reset();
        var options = new SuiteAnalyticsOptions();
        var (from, to, _, _) = SearchSeeder.Seed(
            Environment.GetEnvironmentVariable(DatabaseFactAttribute.Variable)!,
            Index,
            days,
            Today,
            (first, last, languages) => SearchSeeder.Roll(SearchSeeder.Generate(SeedVocabulary.BuiltIn(), first, last, 40, 3, options, languages), Index, options));
        return (from, to);
    }

    private static SearchReportsArguments Arguments(DateOnly from, DateOnly to) => new()
    {
        From = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        To = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };

    private static SearchReportService Service() => new(
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
        KenticoServices.Value.GetRequiredService<IInfoProvider<SegmentInfo>>(),
        RollupDb.Store(),
        Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()),
        new ManualClock(new DateTimeOffset(Today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)));
}
