using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.En;
using Lucene.Net.Analysis.Miscellaneous;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Typos;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class DidYouMeanSearchTests
{
    private const string Index = "didyoumean-test";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    [Fact]
    public void ZeroHitSearch_GetsTheClosePopularSearch()
    {
        var lists = new FixedSuggestionLists(Lists(("running shoes", 120), ("running shorts", 40)));

        var response = Search("runnig shoez", lists: lists);

        Assert.Equal(0, response.TotalHits);
        Assert.Equal(new SuiteDidYouMean("running shoes", SuiteDidYouMeanSource.PopularSearch), response.DidYouMean);
        Assert.False(response.DidYouMeanFailed);
        Assert.Equal(1, lists.Loads);
    }

    [Fact]
    public void WithoutACandidate_TheIndexTermsCorrectionIsProposed_WithTyposOffForTheIndex()
    {
        var response = Search("trial sokcs");

        Assert.Equal(0, response.TotalHits);
        Assert.Equal(new SuiteDidYouMean("trail socks", SuiteDidYouMeanSource.IndexTerms), response.DidYouMean);

        // Typo tolerance is off for the index, so the search itself searched no corrected variant.
        Assert.Empty(response.AppliedCorrections);
    }

    [Fact]
    public void TheSuggestionIsTheTypedText_KeepingStopwordsAndPunctuation_NotTheStopwordFreeSearchText()
    {
        var factory = new RecordingQueryFactory();

        var response = Search("The runnig shoez,", factory: factory, stopwords: ["the"]);

        Assert.Equal(["the"], response.RemovedStopwords.Select(word => word.ToLowerInvariant()));

        // The search, then the result check: the suggestion and the search text, both counted without the stopword.
        Assert.Equal(["runnig shoez,", "running shoes,", "runnig shoez,"], factory.Texts);
        Assert.Equal(new SuiteDidYouMean("The running shoes,", SuiteDidYouMeanSource.IndexTerms), response.DidYouMean);
    }

    // "sale" is one edit from the index term "sole", but as a stopword of the index it was never searched, so it must not be corrected.
    [Fact]
    public void AStopwordThatIsNotAnIndexTerm_IsKeptAsTyped_WhileTheWordNextToItIsCorrected()
    {
        var response = Search("sale runnig shoez", stopwords: ["sale"]);
        var withoutStopwords = Run(Service(Settings(), stopwords: ["sale"]), Request("sale runnig shoez") with { ApplyStopwords = false });

        Assert.Equal(new SuiteDidYouMean("sale running shoes", SuiteDidYouMeanSource.IndexTerms), response.DidYouMean);

        // Turning stopword removal off searches every word, so every word may be corrected, as before.
        Assert.Equal("sole running shoes", withoutStopwords.DidYouMean?.Text);
    }

    [Fact]
    public void TheTypedWhitespaceIsKept()
    {
        Assert.Equal("trail  socks", Search("trial  sokcs").DidYouMean?.Text);
        Assert.Equal("trail\tsocks ", Search("trial\tsokcs ").DidYouMean?.Text);
    }

    [Theory]
    [InlineData("runnig, runnig!", "running, running!")]
    [InlineData("the  runnig\tshoes", "the  running\tshoes")]
    [InlineData("shoes", null)]
    public void Corrections_ReplaceOnlyTheTrimmedTypedWords_InOrder(string typed, string? expected)
    {
        IReadOnlyList<WordChange> changes = typed == "shoes" ? [] : typed.StartsWith("the", StringComparison.Ordinal) ? [new(1, 1, "running")] : [new(0, 1, "running"), new(1, 1, "running")];

        Assert.Equal(expected, DidYouMeanEngine.Apply(typed, changes));
    }

    [Theory]
    [InlineData("runningshoes", "running shoes")]
    [InlineData("Best runningshoes?", "Best running shoes?")]
    [InlineData("note book", "notebook")]
    [InlineData("the note book", "the notebook")]
    [InlineData("note the book", null)] // "the" is removed as a stopword, but the typed words are not adjacent
    [InlineData("note, book", null)]
    [InlineData("ice cream", null)] // "ice" is shorter than the minimum word length
    public void ZeroHitSearch_GetsASplitOrJoinFromTheIndexTerms(string query, string? expected)
    {
        var response = Search(query, stopwords: ["the"]);

        Assert.Equal(0, response.TotalHits);
        Assert.Equal(expected, response.DidYouMean?.Text);
        Assert.False(response.DidYouMeanFailed);
    }

    [Fact]
    public void ZeroHitSearch_GetsASplitOrJoinFromPopularSearches_AsTheCandidateText()
    {
        var lists = new FixedSuggestionLists(Lists(("Running Shoes", 120), ("Notebook", 40)));

        Assert.Equal(new SuiteDidYouMean("Running Shoes", SuiteDidYouMeanSource.PopularSearch), Search("runningshoes!", lists: lists).DidYouMean);
        Assert.Equal(new SuiteDidYouMean("Notebook", SuiteDidYouMeanSource.PopularSearch), Search("NOTE BOOK", lists: lists).DidYouMean);
    }

    // "cheap trainerz" finds the 2 "cheap" documents; "cheap trainer" (popular) and "cheap trainers" (index words) find the same 2.
    [Fact]
    public void ASuggestionFindingNoMoreThanTheTypedText_IsNotShown_FromEitherSource()
    {
        var factory = new RecordingQueryFactory();

        var response = Search("cheap trainerz", below: 5, lists: new FixedSuggestionLists(Lists(("cheap trainer", 50))), factory: factory);

        Assert.Equal(2, response.TotalHits);
        Assert.Null(response.DidYouMean);
        Assert.False(response.DidYouMeanFailed);

        // The search, then three count queries: each picked suggestion once and the typed text once, counted lazily after the first suggestion.
        Assert.Equal(["cheap trainerz", "cheap trainer", "cheap trainerz", "cheap trainers"], factory.Texts);
    }

    // "socks cheep" finds the 3 socks; the popular "sock cheap" finds only the 2 "cheap" documents, the index words "socks cheap" find 4.
    [Fact]
    public void APopularSearchFindingFewer_GivesWayToTheIndexWords()
    {
        var lists = new FixedSuggestionLists(Lists(("sock cheap", 50)));

        var response = Search("socks cheep", below: 5, lists: lists);

        Assert.Equal(3, response.TotalHits);
        Assert.Equal(new SuiteDidYouMean("socks cheap", SuiteDidYouMeanSource.IndexTerms), response.DidYouMean);
    }

    [Theory]
    [InlineData("chaep socks", 1)] // 3 hits, at the threshold or above
    [InlineData("zzqqxx", 1)] // no hits, but nothing close to suggest
    public void NoCountQueryRuns_AtOrAboveTheThreshold_OrWithoutASuggestion(string query, int below)
    {
        var factory = new RecordingQueryFactory();

        var response = Search(query, below: below, lists: new FixedSuggestionLists(Lists(("running shoes", 120))), factory: factory);

        Assert.Null(response.DidYouMean);
        Assert.Equal([query], factory.Texts);
    }

    // With the Shoes filter "wool sockz" finds nothing, but without facets it finds the 3 wool documents, as many as "wool socks".
    [Fact]
    public void FacetFiltersChangeNeitherCount()
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            foreach (var (title, category) in new[] { ("wool hat", "Hats"), ("wool scarf", "Hats"), ("wool socks", "Socks"), ("running shoes", "Shoes") })
            {
                var document = Document(title);
                document.Add(new FacetField("Category", category));
                writer.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        var drillSideways = new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory));
        var filtered = Request("wool sockz") with { Facets = new Dictionary<string, IReadOnlyList<string>> { ["Category"] = ["Shoes"] } };
        var unfiltered = Request("wool sockz");

        var response = Service(Settings()).SearchWithRules(filtered, executor => executor.Search(filtered, Analyzer, searcher, drillSideways, config));
        var broader = Service(Settings(below: 5)).SearchWithRules(unfiltered, executor => executor.Search(unfiltered, Analyzer, searcher, drillSideways, config));

        Assert.Equal(0, response.TotalHits);
        Assert.Null(response.DidYouMean);
        Assert.False(response.DidYouMeanFailed);

        // The same plain counts without a filter: still none.
        Assert.Equal(3, broader.TotalHits);
        Assert.Null(broader.DidYouMean);
    }

    [Fact]
    public void ACountFailure_FlagsTheResponse_KeepsTheHits_AndWarns()
    {
        var logger = new RecordingLogger<SuiteSearchService>();
        var factory = new RecordingQueryFactory { Fail = text => text == "running shoes" ? new InvalidOperationException("index read") : null };

        var response = Run(Service(Settings(), factory: factory, logger: logger), Request("runnig shoez"));

        Assert.Equal(0, response.TotalHits);
        Assert.Null(response.DidYouMean);
        Assert.True(response.DidYouMeanFailed);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("Did-you-mean", StringComparison.Ordinal));
    }

    [Fact]
    public void ARequestCanceledDuringTheCount_IsNotAFailure_AndLogsNothing()
    {
        using var aborted = new CancellationTokenSource();
        var logger = new RecordingLogger<SuiteSearchService>();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted.Token } };
        var factory = new RecordingQueryFactory
        {
            Fail = text =>
            {
                if (text != "running shoes")
                {
                    return null;
                }

                aborted.Cancel();
                return new OperationCanceledException(aborted.Token);
            },
        };

        var response = Run(Service(Settings(), accessor: accessor, logger: logger, factory: factory), Request("runnig shoez"));

        Assert.True(aborted.IsCancellationRequested);
        Assert.Null(response.DidYouMean);
        Assert.False(response.DidYouMeanFailed);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task DidYouMeanAsync_AppliesTheSameResultCheck_BorrowingTheSearcherOnce()
    {
        var search = new CountingSearch(new IndexSearcher(BuildIndex()));
        var factory = new RecordingQueryFactory();

        Assert.Null(await Source(Lists(("cheap trainer", 50)), search, factory: factory).DidYouMeanAsync(Index, "cheap trainerz"));
        Assert.Equal(["cheap trainer", "cheap trainerz", "cheap trainers"], factory.Texts);
        Assert.Equal(
            new SuiteDidYouMean("socks cheap", SuiteDidYouMeanSource.IndexTerms),
            await Source(Lists(("sock cheap", 50)), search).DidYouMeanAsync(Index, "socks cheep"));
        Assert.Equal(
            new SuiteDidYouMean("running shoes", SuiteDidYouMeanSource.IndexTerms),
            await Source(SuggestionLists.Empty, search).DidYouMeanAsync(Index, "runningshoes"));

        // A popular search also needs the searcher now, for its count; it is still borrowed once per call.
        Assert.NotNull(await Source(Lists(("running shoes", 120)), search).DidYouMeanAsync(Index, "runnig shoez"));
        Assert.Equal(4, search.Calls);
    }

    [Fact]
    public void NothingClose_GivesNoSuggestion_AndNoFailure()
    {
        var response = Search("zzqqxx");

        Assert.Null(response.DidYouMean);
        Assert.False(response.DidYouMeanFailed);
    }

    [Fact]
    public void ThresholdZero_TurnsItOff_WithoutLoadingAnything()
    {
        var lists = new FixedSuggestionLists(Lists(("running shoes", 120)));

        var response = Search("runnig shoez", below: 0, lists: lists);

        Assert.Null(response.DidYouMean);
        Assert.Equal(0, lists.Loads);
    }

    [Fact]
    public void ARaisedThreshold_ProposesForLowResultSearches_AndTheDefaultOnlyForZeroResults()
    {
        var raised = Search("chaep socks", below: 5);
        var standard = Search("chaep socks");

        Assert.Equal((3, 3), (raised.TotalHits, standard.TotalHits));
        Assert.Equal(new SuiteDidYouMean("cheap socks", SuiteDidYouMeanSource.IndexTerms), raised.DidYouMean);
        Assert.Null(standard.DidYouMean);

        // The suggestion never replaces the hits.
        Assert.Equal(standard.Hits.Select(hit => hit.Fields["Title"][0]), raised.Hits.Select(hit => hit.Fields["Title"][0]));
    }

    [Fact]
    public void ABlockedSuggestion_IsNotProposedFromEitherSource()
    {
        var blocked = new FixedSuggestionLists(new SuggestionLists(Lists(("running shoes", 120)).Candidates, [new SuggestionBlock("running", true)]));

        Assert.Null(Search("runnig shoez", lists: blocked).DidYouMean);
        Assert.Null(Search("runnig shoez", lists: new FixedSuggestionLists(new SuggestionLists([], [new SuggestionBlock("running shoes", false)]))).DidYouMean);
    }

    [Fact]
    public void WhenTypoToleranceAlreadyLiftsTheHits_NoSuggestionIsMade()
    {
        var lists = new FixedSuggestionLists(Lists(("running shoes", 120)));

        var lifted = Search("runnig shoez", typos: true, lists: lists);
        var plain = Search("runnig shoez", lists: lists);

        Assert.Equal(1, lifted.TotalHits);
        Assert.NotEmpty(lifted.AppliedCorrections);
        Assert.Null(lifted.DidYouMean);
        Assert.NotNull(plain.DidYouMean);
    }

    [Fact]
    public void ACandidateLoadFailure_FlagsTheResponse_KeepsTheHits_AndWarnsAtMostOnceAMinute()
    {
        var logger = new RecordingLogger<SuiteSearchService>();
        var service = Service(Settings(), new FixedSuggestionLists(SuggestionLists.Empty, new InvalidOperationException("database down")), logger: logger);

        var first = Run(service, Request("runnig shoez"));
        var second = Run(service, Request("runnig shoez"));

        Assert.True(first.DidYouMeanFailed && second.DidYouMeanFailed);
        Assert.Null(first.DidYouMean);
        Assert.False(first.RulesFailed || first.SynonymsFailed || first.StopwordsFailed || first.TypoToleranceFailed);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("Did-you-mean", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACanceledRequest_IsNotAFailure_AndLogsNothing()
    {
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        var lists = new FixedSuggestionLists(Lists(("running shoes", 120)));
        var logger = new RecordingLogger<SuiteSearchService>();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted.Token } };
        var service = Service(Settings(), lists, accessor, logger);

        var response = Run(service, Request("runnig shoez"));

        Assert.Equal(aborted.Token, lists.LastToken);
        Assert.Null(response.DidYouMean);
        Assert.False(response.DidYouMeanFailed);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void TheCandidateLoad_GetsTheRequestToken()
    {
        using var request = new CancellationTokenSource();
        var lists = new FixedSuggestionLists(Lists(("running shoes", 120)));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = request.Token } };

        var response = Run(Service(Settings(), lists, accessor), Request("runnig shoez"));

        Assert.NotNull(response.DidYouMean);
        Assert.Equal(request.Token, lists.LastToken);
    }

    // "runnig shoez" would become "running shoes", but the only running shoes lie outside the show-only restriction (wool items).
    [Fact]
    public void ACorrectionFindingMoreOnlyOutsideTheShowOnlyRestriction_IsNotShown()
    {
        var scoped = Run(Service(Settings()), Request("runnig shoez") with { ShowOnly = new TermQuery(new Term("Title", "wool")) });

        Assert.Equal("running shoes", Search("runnig shoez").DidYouMean?.Text);
        Assert.Null(scoped.DidYouMean);
        Assert.False(scoped.DidYouMeanFailed);
    }

    [Fact]
    public void BlankText_GetsNoSuggestion()
    {
        var lists = new FixedSuggestionLists(Lists(("running shoes", 120)));

        Assert.Null(Search("   ", below: 1000, lists: lists).DidYouMean);
        Assert.Equal(0, lists.Loads);
    }

    [Fact]
    public void FacetedSearch_GetsASuggestionToo()
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            var document = Document("trail socks");
            document.Add(new FacetField("Category", "Socks"));
            writer.AddDocument(config.Build(taxonomyWriter, document));
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        var drillSideways = new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory));
        var request = Request("trial sokcs");

        var response = Service(Settings()).SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher, drillSideways, config));

        Assert.Equal(new SuiteDidYouMean("trail socks", SuiteDidYouMeanSource.IndexTerms), response.DidYouMean);
    }

    // "happiness" is indexed as "happi" by the English stemmer. Without the eligibility check, the stem would be offered for "happines";
    // the same word in a field with a word-keeping analyzer is offered whole.
    [Fact]
    public void AStemmingField_NeverSuppliesAStem_WhileAWordKeepingFieldOnTheSameIndexStillDoes()
    {
        var analyzer = new PerFieldAnalyzerWrapper(
            new StandardAnalyzer(LuceneVersion.LUCENE_48),
            new Dictionary<string, Analyzer> { ["Stemmed"] = new EnglishAnalyzer(LuceneVersion.LUCENE_48) });
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, analyzer)))
        {
            writer.AddDocument([new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES), new TextField("Stemmed", "happiness", Field.Store.YES)]);
            writer.AddDocument([new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES), new TextField("Plain", "happiness", Field.Store.YES)]);
        }

        var reader = DirectoryReader.Open(directory);
        var stemmedOnly = Settings() with { FieldWeights = [new("Stemmed", 1f)] };
        var both = Settings() with { FieldWeights = [new("Stemmed", 2f), new("Plain", 1f)] };

        // What the typo engine alone offers from the stemmed field: a stem no visitor would type.
        Assert.Equal("happi", TypoEngine.Correct("happines", stemmedOnly.Typos, ["Stemmed"], reader, analyzer).VariantText);

        Assert.Null(DidYouMeanEngine.FromIndexTerms("happines", "happines", stemmedOnly, reader, analyzer));
        Assert.Equal("happiness", DidYouMeanEngine.FromIndexTerms("happines", "happines", both, reader, analyzer));

        // The searches query the same fields as their settings, as the registered factory does, so the result check counts in them too.
        var request = Request("happines");
        var stemmedSearch = Service(stemmedOnly, factory: Factory(stemmedOnly)).SearchWithRules(request, executor => executor.Search(request, analyzer, new IndexSearcher(reader)));
        var bothSearch = Service(both, factory: Factory(both)).SearchWithRules(request, executor => executor.Search(request, analyzer, new IndexSearcher(reader)));

        Assert.Equal((0, 0), (stemmedSearch.TotalHits, bothSearch.TotalHits));
        Assert.Null(stemmedSearch.DidYouMean);
        Assert.False(stemmedSearch.DidYouMeanFailed);
        Assert.Equal(new SuiteDidYouMean("happiness", SuiteDidYouMeanSource.IndexTerms), bothSearch.DidYouMean);
    }

    [Fact]
    public async Task DidYouMeanAsync_UsesTheSameSources_IgnoringTheThreshold()
    {
        var searcher = new IndexSearcher(BuildIndex());
        var off = Settings(below: 0);

        Assert.Equal(
            new SuiteDidYouMean("running shoes", SuiteDidYouMeanSource.PopularSearch),
            await Source(Lists(("running shoes", 120)), searcher, off).DidYouMeanAsync(Index, "runnig shoez"));
        Assert.Equal(
            new SuiteDidYouMean("The trail socks,", SuiteDidYouMeanSource.IndexTerms),
            await Source(SuggestionLists.Empty, searcher, off).DidYouMeanAsync(Index.ToUpperInvariant(), "The trial sokcs,"));
        Assert.Null(await Source(new SuggestionLists([], [new SuggestionBlock("trail", true)]), searcher, off).DidYouMeanAsync(Index, "trial sokcs"));

        // The index's stopwords are removed before correcting, as search removes them; the typed spacing is kept.
        Assert.Equal(
            new SuiteDidYouMean("sale  trail socks", SuiteDidYouMeanSource.IndexTerms),
            await Source(SuggestionLists.Empty, searcher, off, stopwords: ["sale"]).DidYouMeanAsync(Index, "sale  trial sokcs"));
        Assert.Equal("sole  trail socks", (await Source(SuggestionLists.Empty, searcher, off).DidYouMeanAsync(Index, "sale  trial sokcs"))?.Text);

        // A search that found results still gets a correction: the caller decided to ask.
        Assert.Equal("cheap socks", (await Source(SuggestionLists.Empty, searcher, off).DidYouMeanAsync(Index, "chaep socks"))?.Text);
    }

    [Fact]
    public async Task DidYouMeanAsync_UnknownIndexBlankOrLongText_IsNull_WithoutLoadingAnything()
    {
        var source = Source(Lists(("running shoes", 120)), new IndexSearcher(BuildIndex()));

        Assert.Null(await source.DidYouMeanAsync("unknown", "runnig shoez"));
        Assert.Null(await source.DidYouMeanAsync(" ", "runnig shoez"));
        Assert.Null(await source.DidYouMeanAsync(Index, null));
        Assert.Null(await source.DidYouMeanAsync(Index, "  "));
        Assert.Null(await source.DidYouMeanAsync(Index, "?!"));
        Assert.Null(await source.DidYouMeanAsync(Index, "runnig shoez" + new string(' ', ISuiteSuggestions.MaxInputLength)));
        Assert.Equal(0, source.Loads);

        Assert.NotNull(await source.DidYouMeanAsync(Index, "runnig shoez" + new string(' ', ISuiteSuggestions.MaxInputLength - 12)));
        Assert.Equal(1, source.Loads);
    }

    [Fact]
    public async Task DidYouMeanAsync_PassesTheTokenToTheLoad_AndACanceledTokenReadsNoIndex()
    {
        var search = new CountingSearch(new IndexSearcher(BuildIndex()));
        var source = Source(SuggestionLists.Empty, search);
        using var cancel = new CancellationTokenSource();

        Assert.NotNull(await source.DidYouMeanAsync(Index, "trial sokcs", cancellationToken: cancel.Token));
        Assert.Equal((cancel.Token, 1), (source.LastToken, search.Calls));

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.DidYouMeanAsync(Index, "trial sokcs", cancellationToken: cancel.Token));
        Assert.Equal(1, search.Calls);
    }

    private static EffectiveIndexSettings Settings(int below = 1, bool typos = false)
    {
        var options = SearchOptions();
        return EffectiveIndexSettings.Defaults(options, Index) with
        {
            SuggestionDidYouMeanBelow = below,
            Typos = new TypoSettings(typos, 4, 8, 0.5, 50),
        };
    }

    private static SuiteSearchResponse Search(
        string query,
        int below = 1,
        bool typos = false,
        FixedSuggestionLists? lists = null,
        ISearchQueryFactory? factory = null,
        string[]? stopwords = null) =>
        Run(Service(Settings(below, typos), lists, factory: factory, stopwords: stopwords), Request(query));

    private static SuiteSearchResponse Run(SuiteSearchService service, SuiteSearchRequest request)
    {
        var searcher = new IndexSearcher(BuildIndex());
        return service.SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher));
    }

    private static SuiteSearchService Service(
        EffectiveIndexSettings settings,
        FixedSuggestionLists? lists = null,
        IHttpContextAccessor? accessor = null,
        ILogger<SuiteSearchService>? logger = null,
        ISearchQueryFactory? factory = null,
        string[]? stopwords = null)
    {
        var options = SearchOptions();
        return new SuiteSearchService(
            null!,
            null!,
            null!,
            factory ?? new DefaultSearchQueryFactory(Options.Create(options)),
            new FixedIndexSettings(options, settings),
            new FixedRules([]),
            FixedSynonyms.None,
            new FixedStopwords(stopwords ?? []),
            lists ?? FixedSuggestionLists.None,
            accessor ?? new HttpContextAccessor(),
            TimeProvider.System,
            logger ?? new RecordingLogger<SuiteSearchService>());
    }

    private static FixedSuggestionLists Source(SuggestionLists lists, IndexSearcher searcher, EffectiveIndexSettings? settings = null, string[]? stopwords = null) =>
        Source(lists, new CountingSearch(searcher), settings, stopwords);

    private static FixedSuggestionLists Source(SuggestionLists lists, CountingSearch search, EffectiveIndexSettings? settings = null, string[]? stopwords = null, ISearchQueryFactory? factory = null) =>
        new(
            lists,
            indexManager: new NamedIndex(TestIndexes.Named(Index, analyzer: Analyzer)),
            searchService: search,
            indexSettings: new FixedIndexSettings(SearchOptions(), settings ?? Settings()),
            stopwords: new FixedStopwords(stopwords ?? []),
            queryFactory: factory ?? new DefaultSearchQueryFactory(Options.Create(SearchOptions())));

    private static SuiteSearchRequest Request(string query) => new() { IndexName = Index, Query = query, TrackAnalytics = false };

    /// <summary>The default query factory searching the fields of <paramref name="settings"/>.</summary>
    private static DefaultSearchQueryFactory Factory(EffectiveIndexSettings settings)
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = settings.FieldWeights.ToDictionary(field => field.Key, field => field.Value);
        return new DefaultSearchQueryFactory(Options.Create(options));
    }

    private static SuggestionLists Lists(params (string Text, long Searches)[] rows) =>
        new(SuggestionEngine.Candidates(rows.Select(row => new SuggestionRow(row.Text, row.Searches, 0)), new SuiteSuggestionOptions()), []);

    private static SuiteSearchOptions SearchOptions()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return options;
    }

    private static DirectoryReader BuildIndex()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            foreach (string title in new[] { "running shoes", "trail socks", "wool socks", "cheap socks", "cheap trainers", "rubber sole", "notebook", "icecream" })
            {
                writer.AddDocument(Document(title));
            }
        }

        return DirectoryReader.Open(directory);
    }

    private static Document Document(string title) =>
    [
        new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
        new TextField("Title", title, Field.Store.YES),
    ];

    /// <summary>Builds the default query and records every text it is given; <see cref="Fail"/> can make it throw for chosen texts.</summary>
    private sealed class RecordingQueryFactory : ISearchQueryFactory
    {
        private readonly DefaultSearchQueryFactory inner = new(Options.Create(SearchOptions()));

        public List<string> Texts { get; } = [];

        public Func<string, Exception?> Fail { get; init; } = _ => null;

        public Query Create(string indexName, string queryText, Analyzer analyzer)
        {
            Texts.Add(queryText);
            if (Fail(queryText) is { } failure)
            {
                throw failure;
            }

            return inner.Create(indexName, queryText, analyzer);
        }
    }

    /// <summary>Resolves one index by name, ignoring case.</summary>
    private sealed class NamedIndex(LuceneIndex index) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, index.IndexName, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}

/// <summary>Lends one in-memory searcher and counts the loans.</summary>
/// <param name="searcher">The searcher lent for every index.</param>
internal sealed class CountingSearch(IndexSearcher searcher) : ILuceneSearchService
{
    public int Calls { get; private set; }

    public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher)
    {
        Calls++;
        return useIndexSearcher(searcher);
    }

    public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
        throw new NotSupportedException();

    public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
        throw new NotSupportedException();
}

/// <summary>A suggestion source returning fixed candidates and blocks (or failing), recording each load; reads no database.</summary>
/// <param name="lists">What every load returns.</param>
/// <param name="failure">Thrown by every load instead, when given.</param>
/// <param name="indexManager">Resolves indexes for DidYouMeanAsync; null when only the search path uses the source.</param>
/// <param name="searchService">Lends index searchers for DidYouMeanAsync.</param>
/// <param name="indexSettings">Supplies the index settings for DidYouMeanAsync.</param>
/// <param name="stopwords">Supplies the index's stopwords for DidYouMeanAsync; none when null.</param>
/// <param name="queryFactory">Builds the count queries of DidYouMeanAsync.</param>
/// <param name="languages">What each load returns instead of <paramref name="lists"/>, by language (the empty key for every language); a language missing from it gets no lists.</param>
/// <param name="services">Resolves the visitor's member reader; none when null, so no member is signed in.</param>
/// <param name="httpContextAccessor">The current request; none when null.</param>
/// <param name="curated">The curated suggestions every load returns; none when null.</param>
internal sealed class FixedSuggestionLists(
    SuggestionLists lists,
    Exception? failure = null,
    ILuceneIndexManager? indexManager = null,
    ILuceneSearchService? searchService = null,
    IndexSettingsProvider? indexSettings = null,
    StopwordProvider? stopwords = null,
    ISearchQueryFactory? queryFactory = null,
    IReadOnlyDictionary<string, SuggestionLists>? languages = null,
    IServiceProvider? services = null,
    IHttpContextAccessor? httpContextAccessor = null,
    IReadOnlyList<CuratedSuggestion>? curated = null)
    : SuggestionSource(null!, null!, null!, indexManager!, searchService!, queryFactory!, null!, Options.Create(new SuiteSearchOptions()), indexSettings!, stopwords ?? FixedStopwords.None, TimeProvider.System,
        services ?? new ServiceCollection().AddSingleton<MemberRoleReader>(new StubMember([], null)).BuildServiceProvider(), httpContextAccessor ?? new HttpContextAccessor())
{
    /// <summary>No candidates and no blocks.</summary>
    public static FixedSuggestionLists None => new(SuggestionLists.Empty);

    public int Loads { get; private set; }

    public CancellationToken LastToken { get; private set; }

    internal override Task<SuggestionLists> LoadListsAsync(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        Loads++;
        LastToken = cancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        var loaded = languages is null ? lists : languages.GetValueOrDefault(languageName ?? string.Empty, SuggestionLists.Empty);
        return failure is null ? Task.FromResult(loaded) : Task.FromException<SuggestionLists>(failure);
    }

    internal override Task<IReadOnlyList<CuratedSuggestion>> LoadCuratedAsync(string indexName, string? languageName, CancellationToken cancellationToken) =>
        Task.FromResult(curated ?? []);
}
