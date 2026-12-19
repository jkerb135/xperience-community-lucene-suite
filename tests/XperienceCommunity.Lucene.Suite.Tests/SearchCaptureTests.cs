using CMS.Helpers;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SearchCaptureTests
{
    private const string BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0";

    [Fact]
    public async Task ClientIds_AreStoredUnchanged_WithAllFields()
    {
        var searchId = Guid.NewGuid();
        var harness = new Harness();

        var response = await harness.SearchAsync(new SuiteSearchRequest
        {
            IndexName = "products",
            Query = "  Coffee  Beans ",
            Page = 2,
            PageSize = 20,
            Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["a", "b"], ["Size"] = ["l"] },
            Filters = [SuiteFilter.Exists("Brand"), SuiteFilter.IntRange("Stock", 1, null)],
            FilterQuery = new global::Lucene.Net.Search.MatchAllDocsQuery(),
            AccessFilter = new global::Lucene.Net.Search.MatchAllDocsQuery(),
            SearchId = searchId,
            Sequence = 4,
        });

        var e = Assert.Single(harness.Drain());
        Assert.Equal(searchId, response.SearchId);
        Assert.Equal(searchId, e.SearchId);
        Assert.Equal(4, e.Sequence);
        Assert.Equal("products", e.IndexName);
        Assert.Equal("coffee beans", e.QueryText);
        Assert.Equal((2, 20, 5, 42, 13), (e.Page, e.PageSize, e.FacetFilterCount, e.ResultCount, e.LatencyMs));
        Assert.False(e.IsSubmit);
        Assert.Equal(SearchEventOrigin.Client, e.Origin);
        Assert.Equal(Harness.Now.UtcDateTime, e.ReceivedUtc);
    }

    [Fact]
    public async Task ClientSubmitFlag_IsStored()
    {
        var harness = new Harness();

        await harness.SearchAsync(Request() with { SearchId = Guid.NewGuid(), Sequence = 2, IsSubmit = true });

        Assert.True(Assert.Single(harness.Drain()).IsSubmit);
    }

    [Fact]
    public async Task MissingSearchId_IsMintedAsServerSubmit_AndReturned()
    {
        var harness = new Harness();

        var response = await harness.SearchAsync(Request() with { Sequence = 7 });

        var e = Assert.Single(harness.Drain());
        Assert.NotEqual(Guid.Empty, response.SearchId);
        Assert.Equal(response.SearchId, e.SearchId);
        Assert.Equal(1, e.Sequence);
        Assert.True(e.IsSubmit);
        Assert.Equal(SearchEventOrigin.Server, e.Origin);
    }

    [Fact]
    public async Task SearchIdIsMinted_EvenWhenNotTracked()
    {
        var harness = new Harness();

        var response = await harness.SearchAsync(Request() with { TrackAnalytics = false });

        Assert.NotEqual(Guid.Empty, response.SearchId);
    }

    // Bug: showing related items on a page records a search the visitor never made, or mints a search id clicks would be attributed to.
    [Fact]
    public async Task RelatedItemsRequest_IsNotRecorded_AndHasNoSearchId()
    {
        var harness = new Harness();

        var response = await harness.SearchAsync(Request() with { Query = null, RelatedTo = Guid.NewGuid() });

        Assert.Empty(harness.Drain());
        Assert.Equal(Guid.Empty, response.SearchId);
        Assert.Empty(harness.Activities.Logged);
    }

    [Theory]
    [InlineData(SuiteDidYouMeanSource.PopularSearch, SearchEventInfo.DidYouMeanSourcePopularSearch)]
    [InlineData(SuiteDidYouMeanSource.IndexTerms, SearchEventInfo.DidYouMeanSourceIndexTerms)]
    public async Task ShownDidYouMean_IsStoredScrubbed_WithItsSource(SuiteDidYouMeanSource source, int stored)
    {
        var harness = new Harness(didYouMean: new SuiteDidYouMean("  Call  Jane@Example.com " + new string('x', 300), source));

        await harness.SearchAsync(Request());

        var e = Assert.Single(harness.Drain());
        Assert.StartsWith("call {email} xxx", e.DidYouMeanText, StringComparison.Ordinal);
        Assert.Equal(SearchEventInfo.QueryTextMaxLength, e.DidYouMeanText!.Length);
        Assert.Equal(stored, e.DidYouMeanSource);
        Assert.Null(e.DidYouMeanOf);
    }

    // Bug: a caller's source is lost or recorded untrimmed (splitting one source in two in Search reports), or a blank or overlong name fails
    // the capture instead of counting as a page search.
    [Theory]
    [InlineData(null, null)]
    [InlineData("type-ahead", "type-ahead")]
    [InlineData("  Chat ", "Chat")]
    [InlineData("   ", null)]
    [InlineData("101", null)]
    public async Task TheRequestsSource_IsRecordedTrimmed_NullForAPageSearchOrABlankOrOverlongName(string? source, string? recorded)
    {
        var harness = new Harness();

        await harness.SearchAsync(Request() with { Source = source == "101" ? new string('s', SearchEventInfo.EndpointMaxLength + 1) : source });

        Assert.Equal(recorded, Assert.Single(harness.Drain()).Endpoint);
    }

    // Bug: the caller's recorded text is ignored (a chat assistant's keywords are recorded instead of the visitor's question), or it skips the
    // masking the query text gets, so an email address reaches the search statistics.
    [Fact]
    public async Task RecordedQuery_IsRecordedInsteadOfTheQuery_MaskedLikeIt()
    {
        var harness = new Harness();

        await harness.SearchAsync(Request() with { Query = "gouge", RecordedQuery = "  A gouge?  Mail Jane@Example.com " });

        Assert.Equal("a gouge? mail {email}", Assert.Single(harness.Drain()).QueryText);
    }

    [Theory]
    [InlineData("de", "de")]
    [InlineData(null, null)]
    // A search service subclass changed the language in OnSearching: the language searched is recorded, not the one the page asked for.
    [InlineData("en", "de")]
    public async Task TheLanguageSearched_IsRecorded_NullForASearchOfEveryLanguage(string? requested, string? searched)
    {
        var harness = new Harness(searchedLanguage: searched);

        await harness.SearchAsync(Request() with { LanguageName = requested });

        Assert.Equal(searched, Assert.Single(harness.Drain()).LanguageName);
    }

    [Fact]
    public async Task SearchWithoutDidYouMean_StoresNulls()
    {
        var harness = new Harness();

        await harness.SearchAsync(Request());

        var e = Assert.Single(harness.Drain());
        Assert.Null(e.DidYouMeanText);
        Assert.Null(e.DidYouMeanSource);
        Assert.Null(e.DidYouMeanOf);
    }

    [Fact]
    public async Task DidYouMeanOf_IsStored_AndTheSearchKeepsItsOwnId()
    {
        var shownBy = Guid.NewGuid();
        var harness = new Harness();

        var response = await harness.SearchAsync(Request() with { DidYouMeanOf = shownBy, IsSubmit = true });

        var e = Assert.Single(harness.Drain());
        Assert.Equal(shownBy, e.DidYouMeanOf);
        Assert.NotEqual(shownBy, response.SearchId);
        Assert.Equal(response.SearchId, e.SearchId);
        Assert.Equal(("coffee", 1, true, SearchEventOrigin.Server), (e.QueryText, e.Sequence, e.IsSubmit, e.Origin));
    }

    [Fact]
    public async Task UntrackedSearch_WithDidYouMeanAndDidYouMeanOf_RecordsNothing()
    {
        var harness = new Harness(didYouMean: new SuiteDidYouMean("coffee", SuiteDidYouMeanSource.IndexTerms));

        await harness.SearchAsync(Request() with { TrackAnalytics = false, DidYouMeanOf = Guid.NewGuid() });

        Assert.Empty(harness.Drain());
    }

    [Fact]
    public async Task QueryText_IsScrubbed()
    {
        var harness = new Harness();

        await harness.SearchAsync(Request() with { Query = "Jane@Example.com 0123456789" });

        Assert.Equal("{email} {number}", Assert.Single(harness.Drain()).QueryText);
    }

    [Fact]
    public async Task OverlongIndexName_IsTruncatedToColumnLength()
    {
        var harness = new Harness();

        await harness.SearchAsync(Request() with { IndexName = new string('x', 300) });

        Assert.Equal(SearchEventInfo.IndexNameMaxLength, Assert.Single(harness.Drain()).IndexName.Length);
    }

    [Theory]
    [InlineData("untracked")]
    [InlineData("disabled")]
    [InlineData("emptyIndex")]
    [InlineData("googlebot")]
    [InlineData("noUserAgent")]
    [InlineData("secPurposePrefetch")]
    [InlineData("secPurposePrerender")]
    [InlineData("purposePrefetch")]
    public async Task ExcludedSearches_ReturnResults_ButEnqueueNothing(string scenario)
    {
        var harness = new Harness(
            userAgent: scenario switch { "googlebot" => "Mozilla/5.0 (compatible; Googlebot/2.1)", "noUserAgent" => null, _ => BrowserAgent },
            indexDocumentCount: scenario == "emptyIndex" ? 0 : 100);
        harness.Options.Analytics.Enabled = scenario != "disabled";
        var headers = harness.Context.Request.Headers;
        switch (scenario)
        {
            case "secPurposePrefetch":
                headers["Sec-Purpose"] = "prefetch";
                break;
            case "secPurposePrerender":
                headers["Sec-Purpose"] = "prefetch;prerender";
                break;
            case "purposePrefetch":
                headers["Purpose"] = "prefetch";
                break;
        }

        var response = await harness.SearchAsync(Request() with { TrackAnalytics = scenario != "untracked" });

        Assert.Equal(42, response.TotalHits);
        Assert.Empty(harness.Drain());
    }

    [Fact]
    public async Task UnknownDocumentCount_IsCaptured()
    {
        var harness = new Harness(indexDocumentCount: null);

        await harness.SearchAsync(Request());

        Assert.Single(harness.Drain());
    }

    [Fact]
    public async Task OutsideHttpRequest_IsCaptured_WithoutSession()
    {
        var harness = new Harness();
        harness.Accessor.HttpContext = null;

        await harness.SearchAsync(Request());

        Assert.Null(Assert.Single(harness.Drain()).SessionId);
    }

    [Fact]
    public async Task FullQueue_DropsAndCounts_WithoutBlocking()
    {
        var harness = new Harness(queueCapacity: 2);

        for (int i = 0; i < 5; i++)
        {
            await harness.SearchAsync(Request());
        }

        Assert.Equal(2, harness.Drain().Count);
        Assert.Equal(3, harness.Queue.Dropped);
    }

    [Fact]
    public async Task CaptureFailure_NeverReachesCaller()
    {
        var harness = new Harness(cookieLevel: new ThrowingCookieLevelProvider());

        var response = await harness.SearchAsync(Request());

        Assert.Equal(42, response.TotalHits);
        Assert.Empty(harness.Drain());
    }

    [Fact]
    public async Task InnerSearchFailure_Propagates()
    {
        var harness = new Harness(innerFailure: new ArgumentException("bad"));

        await Assert.ThrowsAsync<ArgumentException>(() => harness.SearchAsync(Request()));
        Assert.Empty(harness.Drain());
    }

    [Theory]
    [InlineData("searchIdEmpty")]
    [InlineData("sequence0")]
    [InlineData("sequenceNegative")]
    public void InvalidSearchIdOrSequence_IsRejectedBeforeSearch(string scenario)
    {
        var request = scenario switch
        {
            "searchIdEmpty" => Request() with { SearchId = Guid.Empty, Sequence = 1 },
            "sequence0" => Request() with { SearchId = Guid.NewGuid(), Sequence = 0 },
            _ => Request() with { SearchId = Guid.NewGuid(), Sequence = -3 },
        };

        Assert.ThrowsAny<ArgumentException>(() => SearchExecutor.Validate(request));
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(0)]
    [InlineData(100)]
    public void SessionCookie_BelowVisitor_IsNullAndNotWritten(int level)
    {
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(level));

        Assert.Null(harness.Cookie.GetSessionId());
        Assert.False(harness.Context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Theory]
    [InlineData(CookieLevelConstants.VISITOR)]
    [InlineData(CookieLevelConstants.ALL)]
    public void SessionCookie_AtVisitorOrAll_IsCreatedWithSlidingExpiry(int level)
    {
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(level));

        var id = harness.Cookie.GetSessionId();

        Assert.NotNull(id);
        string setCookie = harness.Context.Response.Headers.SetCookie.ToString();
        Assert.Contains($"{SearchSessionCookie.Name}={id:N}", setCookie);
        Assert.Contains("expires=" + (Harness.Now + SearchSessionCookie.SlidingExpiration).ToString("R"), setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SessionCookie_Existing_IsReusedAndReissued()
    {
        var existing = Guid.NewGuid();
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(CookieLevelConstants.VISITOR));
        harness.Context.Request.Headers.Cookie = $"{SearchSessionCookie.Name}={existing:N}";

        Assert.Equal(existing, harness.Cookie.GetSessionId());
        Assert.Contains($"{SearchSessionCookie.Name}={existing:N}", harness.Context.Response.Headers.SetCookie.ToString());
    }

    [Fact]
    public void SessionCookie_ResponseStarted_UsesExistingWithoutWriting()
    {
        var existing = Guid.NewGuid();
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(CookieLevelConstants.ALL));
        harness.Context.Request.Headers.Cookie = $"{SearchSessionCookie.Name}={existing:N}";
        harness.Context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());

        Assert.Equal(existing, harness.Cookie.GetSessionId());
        Assert.False(harness.Context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public void SessionCookie_ResponseStarted_WithoutCookie_IsNull()
    {
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(CookieLevelConstants.ALL));
        harness.Context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());

        Assert.Null(harness.Cookie.GetSessionId());
    }

    [Fact]
    public void SessionCookie_NoHttpContext_IsNull()
    {
        var harness = new Harness();
        harness.Accessor.HttpContext = null;

        Assert.Null(harness.Cookie.GetSessionId());
    }

    [Fact]
    public void SessionCookie_IsResolvedPerRequest()
    {
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(CookieLevelConstants.VISITOR));
        Assert.NotNull(harness.Cookie.GetSessionId());

        harness.Accessor.HttpContext = Harness.CreateContext(BrowserAgent, new FixedCookieLevelProvider(CookieLevelConstants.ESSENTIAL));

        Assert.Null(harness.Cookie.GetSessionId());
    }

    [Fact]
    public async Task CapturedSearch_AtVisitor_StoresSessionId()
    {
        var harness = new Harness(cookieLevel: new FixedCookieLevelProvider(CookieLevelConstants.VISITOR));

        await harness.SearchAsync(Request());

        Assert.NotNull(Assert.Single(harness.Drain()).SessionId);
    }

    [Fact]
    public async Task RepeatedStep_IsQueuedAgainUnderItsSequence_WithoutSubmitActivityOrSuggestionCredit()
    {
        var harness = new Harness();
        var step = Request() with { SearchId = Guid.NewGuid(), Sequence = 1, IsSubmit = true, DidYouMeanOf = Guid.NewGuid() };

        var first = await harness.SearchAsync(step);
        var again = await harness.SearchAsync(step);

        var events = harness.Drain();
        Assert.Equal([(1, true, step.DidYouMeanOf), (1, false, null)], events.Select(e => (e.Sequence, e.IsSubmit, e.DidYouMeanOf)));
        Assert.Equal((1, 1), (first.RecordedSequence, again.RecordedSequence));
        Assert.Equal([SuiteActivityTypes.Search], harness.Activities.Logged.Select(a => a.Code));
    }

    private static readonly SuiteSearchRequest FilterA = Request() with
    {
        Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["a"] },
        Filters = [SuiteFilter.IntRange("Stock", 1, null)],
    };

    public static TheoryData<SuiteSearchRequest> OtherStates => new()
    {
        FilterA with { Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["b"] } },
        FilterA with { Filters = [SuiteFilter.IntRange("Stock", 2, null)] },
        FilterA with { FilterQuery = new global::Lucene.Net.Search.TermQuery(new global::Lucene.Net.Index.Term("Brand", "b")) },
        FilterA with { Sort = new global::Lucene.Net.Search.Sort(new global::Lucene.Net.Search.SortField("Price", global::Lucene.Net.Search.SortFieldType.DOUBLE)) },
        FilterA with { Page = 2 },
        FilterA with { Query = "tea" },
        FilterA with { LanguageName = "de" },
    };

    [Theory]
    [MemberData(nameof(OtherStates))]
    public async Task ReusedSequence_ForAnotherState_IsRecordedAfterTheHighest_AndKeepsItsSubmit(SuiteSearchRequest other)
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();
        await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 1 });
        await harness.SearchAsync(FilterA with { SearchId = searchId, Sequence = 2 });

        var reused = await harness.SearchAsync(other with { SearchId = searchId, Sequence = 2, IsSubmit = true });

        Assert.Equal(3, reused.RecordedSequence);
        var last = harness.Drain()[^1];
        Assert.Equal((3, true), (last.Sequence, last.IsSubmit));
    }

    [Fact]
    public async Task SameState_InAnotherOrder_IsARepeat()
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();
        var step = Request() with
        {
            SearchId = searchId,
            Sequence = 2,
            Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["a", "b"], ["Size"] = ["l"], ["Empty"] = [] },
            Filters = [SuiteFilter.Exists("Brand"), SuiteFilter.IntRange("Stock", 1, null)],
        };

        await harness.SearchAsync(step);
        var reordered = await harness.SearchAsync(step with
        {
            Query = "  COFFEE ",
            Facets = new Dictionary<string, IReadOnlyList<string>> { ["Size"] = ["l"], ["Brand"] = ["b", "a", "b"] },
            Filters = [SuiteFilter.IntRange("Stock", 1, null), SuiteFilter.Exists("Brand")],
        });

        Assert.Equal(2, reordered.RecordedSequence);
        Assert.Equal([2, 2], harness.Drain().Select(e => e.Sequence));
    }

    [Fact]
    public async Task RenumberedStep_RequestedAgain_IsARepeat_AndItsFreshSequenceCountsAsSeen()
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();
        var filterA = Request() with { SearchId = searchId, Sequence = 2, Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["a"] } };
        var filterB = filterA with { Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["b"] } };
        await harness.SearchAsync(filterA);
        await harness.SearchAsync(filterB);

        // Reloading filter B's page resends its URL's sequence; a stale link may carry the fresh sequence for yet another state.
        var reload = await harness.SearchAsync(filterB);
        var stale = await harness.SearchAsync(filterA with { Sequence = 3, Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["c"] } });

        Assert.Equal((3, 4), (reload.RecordedSequence, stale.RecordedSequence));
    }

    [Fact]
    public async Task UnseenStep_BelowTheMark_IsRecordedAsSent()
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();
        await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 5 });

        var below = await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 2, Query = "tea" });

        Assert.Equal(2, below.RecordedSequence);
    }

    [Fact]
    public async Task MintedSearch_IsRecordedAtOne_AndItsClientStepsFollowTheLedger()
    {
        var harness = new Harness();

        var minted = await harness.SearchAsync(Request());
        var repeat = await harness.SearchAsync(Request() with { SearchId = minted.SearchId, Sequence = 1 });
        var other = await harness.SearchAsync(Request() with { SearchId = minted.SearchId, Sequence = 1, Query = "tea" });

        Assert.Equal((1, 1, 2), (minted.RecordedSequence, repeat.RecordedSequence, other.RecordedSequence));
        Assert.Equal([(1, true), (1, false), (2, false)], harness.Drain().Select(e => (e.Sequence, e.IsSubmit)));
    }

    [Theory]
    [InlineData(59, 3)]
    [InlineData(60, 2)]
    public async Task Step_OlderThanTheAttributionWindow_IsForgotten(int minutesLater, int expected)
    {
        var harness = new Harness();
        harness.Options.Analytics.Attribution.AttributionWindow = TimeSpan.FromHours(1);
        var searchId = Guid.NewGuid();
        await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 2 });
        harness.Clock.Now += TimeSpan.FromMinutes(minutesLater);

        var reused = await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 2, Query = "tea" });

        Assert.Equal(expected, reused.RecordedSequence);
    }

    [Theory]
    [InlineData(SearchStepLedger.Capacity - 1, 2)]
    [InlineData(SearchStepLedger.Capacity, 1)]
    public async Task PastTheCapacity_TheOldestStepIsForgotten(int laterSteps, int expected)
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();
        await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 1 });
        var other = Guid.NewGuid();
        for (int sequence = 1; sequence <= laterSteps; sequence++)
        {
            await harness.SearchAsync(Request() with { SearchId = other, Sequence = sequence });
        }

        var reused = await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 1, Query = "tea" });

        Assert.Equal(expected, reused.RecordedSequence);
    }

    [Fact]
    public async Task ParallelCaptures_OfOneReusedSequence_EachGetTheirOwnSequence()
    {
        var harness = new Harness(queueCapacity: 1000);
        var searchId = Guid.NewGuid();
        var recorded = new int?[500];

        await Parallel.ForAsync(0, recorded.Length, async (i, _) => recorded[i] = (await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = 1, Query = $"q{i}" })).RecordedSequence);

        Assert.Equal(Enumerable.Range(1, recorded.Length), recorded.Select(sequence => sequence!.Value).Order());
        Assert.Equal(Enumerable.Range(1, recorded.Length), harness.Drain().Select(e => e.Sequence).Order());
    }

    [Fact]
    public async Task Renumbering_StopsAtTheHighestSequenceLinksMayCarry()
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();
        int max = SearchStepLedger.MaxSequence;
        await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = max - 1 });

        var last = await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = max - 1, Query = "tea" });
        var capped = await harness.SearchAsync(Request() with { SearchId = searchId, Sequence = max - 1, Query = "milk" });

        Assert.Equal((max, max - 1), (last.RecordedSequence, capped.RecordedSequence));
    }

    // Bug: a search excluded from the test (no assignment, a viewed variant, a failed ranking method) is counted toward a variant, or an
    // included one is not.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyAnIncludedVariant_IsRecordedWithTheSearch(bool included)
    {
        var test = Guid.NewGuid();
        var harness = new Harness(testVariant: new SuiteTestVariant(test, "b", included));

        await harness.SearchAsync(Request());

        var e = Assert.Single(harness.Drain());
        Assert.Equal(included ? (test, "b") : (null, null), (e.TestGuid, e.VariantKey));
    }

    // Bug: a search during an index rebuild (possibly against a partial index) counts toward a variant; a search on a published index does
    // not; or a storage read failure drops every variant.
    [Theory]
    [InlineData("published", true)]
    [InlineData("rebuilding", false)]
    [InlineData("unreadable", true)]
    public async Task SearchDuringARebuild_RecordsNoVariant(string storage, bool recorded)
    {
        var test = Guid.NewGuid();
        var generations = storage switch
        {
            "published" => new FakeStorage(new(1, true), new(2, true)),
            "rebuilding" => new FakeStorage(new(2, true), new(3, false)),
            _ => null,
        };
        var harness = new Harness(testVariant: new SuiteTestVariant(test, "b", Included: true), storage: generations);

        await harness.SearchAsync(Request());

        Assert.Equal(recorded ? test : null, Assert.Single(harness.Drain()).TestGuid);
    }

    // Bug: the rebuild state is read once and kept, so a finished rebuild excludes the index's searches for good.
    [Fact]
    public async Task FinishedRebuild_CountsAgain_AfterTheShortCache()
    {
        var storage = new FakeStorage(new(2, true), new(3, false));
        var harness = new Harness(testVariant: new SuiteTestVariant(Guid.NewGuid(), "b", Included: true), storage: storage);
        await harness.SearchAsync(Request());

        storage.Generations = [new(3, true)];
        await harness.SearchAsync(Request());
        harness.Clock.Now += IndexRebuildSignal.CacheFor;
        await harness.SearchAsync(Request());

        Assert.Equal([false, false, true], harness.Drain().Select(e => e.TestGuid.HasValue));
    }

    // Bug: a recorded search stores segments it does not match, misses one it matches, or stores them unsorted; or an untracked, bot or admin
    // search reads and evaluates the segments.
    [Fact]
    public async Task TrackedSearch_StoresTheSegmentsItMatches_AndUntrackedBotAndAdminSearchesEvaluateNone()
    {
        (int, string)[] segments =
        [
            (7, Conditions("""{"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["vip"]}}""")),
            (5, Conditions("""{"type":"LuceneSuite.QueryText","properties":{"anchoring":"contains","pattern":"tea"}}""")),
            (3, Conditions("""{"type":"LuceneSuite.QueryText","properties":{"anchoring":"contains","pattern":"coffee"}}""")),
        ];
        var stub = new StubSegments(segments);
        var harness = new Harness(segments: stub);

        await harness.SearchAsync(Request() with { ContactGroups = new HashSet<string> { "vip" } });
        Assert.Equal("3,7", Assert.Single(harness.Drain()).SegmentIds);

        int reads = stub.Reads;
        await harness.SearchAsync(Request() with { TrackAnalytics = false });
        await harness.SearchAsync(Request() with { IsAdminSearch = true });
        var bot = new Harness(userAgent: "Mozilla/5.0 (compatible; Googlebot/2.1)", segments: stub);
        await bot.SearchAsync(Request());

        Assert.Equal(reads, stub.Reads);
        Assert.All(harness.Drain(), e => Assert.Null(e.SegmentIds));
        Assert.Empty(bot.Drain());
    }

    // Bug: a developer's condition that throws or never ends fails the search's capture or holds it past the budget, or the segments it decides
    // are stored as matched.
    [Fact]
    public async Task ThrowingOrSlowSegmentConditions_LeaveTheirSegmentsUnmatched_WithinTheBudget_AndTheSearchIsRecorded()
    {
        var services = new ServiceCollection()
            .AddSingleton(new Rules.RuleTypeRegistry([typeof(RuleEvaluationSearchTests).Assembly, typeof(Rules.RuleTypeRegistry).Assembly]))
            .BuildServiceProvider();
        (int, string)[] segments =
        [
            (1, Conditions("""{"type":"Tests.Eval.Flag","properties":{"matches":true}}""")),
            (2, Conditions("""{"type":"Tests.Eval.Throws"}""")),
            (3, Conditions("""{"type":"Tests.Eval.Waits"}""")),
            // Decided after the budget ran out, so it can't match.
            (4, Conditions("""{"type":"Tests.Eval.Flag","properties":{"matches":true}}""")),
            (5, Conditions("""{"type":"LuceneSuite.QueryText","properties":{"anchoring":"contains","pattern":"coffee"}}""")),
        ];
        // Long enough that the first condition, run cold on a busy machine, still finishes inside it; the waiting condition uses the rest.
        var harness = new Harness(segments: new StubSegments(segments, services, TimeSpan.FromMilliseconds(500)));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        await harness.SearchAsync(Request());

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.Equal("1,5", Assert.Single(harness.Drain()).SegmentIds);
    }

    private static string Conditions(string condition) => $$"""{"match":"any","groups":[{"match":"all","conditions":[{{condition}}]}]}""";

    private static SuiteSearchRequest Request() => new() { IndexName = "products", Query = "coffee" };

    private sealed class Harness
    {
        public static readonly DateTimeOffset Now = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);

        private readonly SearchCaptureService service;

        public Harness(
            string? userAgent = BrowserAgent,
            int? indexDocumentCount = 100,
            int queueCapacity = 100,
            ICurrentCookieLevelProvider? cookieLevel = null,
            Exception? innerFailure = null,
            SuiteDidYouMean? didYouMean = null,
            string? searchedLanguage = null,
            SuiteTestVariant? testVariant = null,
            FakeStorage? storage = null,
            SegmentEvaluator? segments = null)
        {
            var time = Clock;
            var options = Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions());
            options.Value.Analytics.QueueCapacity = queueCapacity;
            Options = options.Value;
            Context = CreateContext(userAgent, cookieLevel ?? new FixedCookieLevelProvider(CookieLevelConstants.ESSENTIAL));
            Accessor = new HttpContextAccessor { HttpContext = Context };
            Queue = new SearchEventQueue(options, ReadOnly.Writable);
            Cookie = new SearchSessionCookie(Accessor, time);
            var activityLogger = new SearchActivityLogger(Activities, _ => true, _ => false, Accessor, time, NullLogger<SearchActivityLogger>.Instance);
            var recorder = new SearchEventRecorder(
                new KnownIndexes("products"), Queue, Cookie, new AnalyticsRequestFilter(Accessor, options), activityLogger, new SearchStepLedger(options, time),
                segments ?? StubSegments.None, time, NullLogger<SearchEventRecorder>.Instance);
            service = new SearchCaptureService(
                new FakeInner(indexDocumentCount, innerFailure, didYouMean, searchedLanguage, testVariant),
                recorder,
                new IndexRebuildSignal(storage is null ? new KnownIndexes("products") : new StoredIndexes(storage), time),
                time, NullLogger<SearchCaptureService>.Instance);
        }

        public SuiteSearchOptions Options { get; }

        public ManualClock Clock { get; } = new(Now);

        public SearchActivityLoggerTests.RecordingActivities Activities { get; } = new();

        public DefaultHttpContext Context { get; }

        public HttpContextAccessor Accessor { get; }

        public SearchEventQueue Queue { get; }

        public SearchSessionCookie Cookie { get; }

        public static DefaultHttpContext CreateContext(string? userAgent, ICurrentCookieLevelProvider cookieLevel)
        {
            var context = new DefaultHttpContext
            {
                RequestServices = new ServiceCollection().AddSingleton(cookieLevel).BuildServiceProvider(),
            };
            if (userAgent is not null)
            {
                context.Request.Headers.UserAgent = userAgent;
            }

            return context;
        }

        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request) => service.SearchAsync(request);

        public List<SearchEvent> Drain()
        {
            var events = new List<SearchEvent>();
            while (Queue.Reader.TryRead(out var e))
            {
                events.Add((SearchEvent)e);
            }

            return events;
        }
    }

    private sealed class FakeInner(int? indexDocumentCount, Exception? failure, SuiteDidYouMean? didYouMean, string? searchedLanguage, SuiteTestVariant? testVariant) : ISuiteSearchService
    {
        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default) =>
            failure is not null
                ? throw failure
                : Task.FromResult(new SuiteSearchResponse([], 42, [], TimeSpan.FromMilliseconds(12.6))
                {
                    IndexDocumentCount = indexDocumentCount,
                    DidYouMean = didYouMean,
                    LanguageName = searchedLanguage,
                    TestVariant = testVariant,
                });
    }

    /// <summary>Index storage holding the given generations (number, published); they can be replaced as a rebuild publishes.</summary>
    private sealed class FakeStorage(params (int Generation, bool Published)[] generations) : ILuceneIndexStorageStrategy
    {
        public (int Generation, bool Published)[] Generations { get; set; } = generations;

        public IEnumerable<IndexStorageModel> GetExistingIndices(string indexStoragePath) =>
            Generations.Select(g => new IndexStorageModel($"{indexStoragePath}/{g.Generation}", string.Empty, g.Generation, g.Published));

        public string FormatPath(string indexRoot, int generation, bool isPublished) => $"{indexRoot}/{generation}";

        public string FormatTaxonomyPath(string indexRoot, int generation, bool isPublished) => string.Empty;

        public void PublishIndex(IndexStorageModel storage) => throw new NotSupportedException();

        public bool ScheduleRemoval(IndexStorageModel storage) => throw new NotSupportedException();

        public bool PerformCleanup(string indexStoragePath) => throw new NotSupportedException();

        public Task<bool> DeleteIndex(string indexStoragePath) => throw new NotSupportedException();
    }

    /// <summary>Resolves "products" to an index kept in <paramref name="storage"/>.</summary>
    private sealed class StoredIndexes(FakeStorage storage) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName)
        {
            if (indexName != "products")
            {
                return null;
            }

            var index = TestIndexes.Named(indexName);
            typeof(LuceneIndex).GetField("<StorageContext>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(index, new IndexStorageContext(storage, "products", new IndexRetentionPolicy(0)));
            return index;
        }

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    private sealed class FixedCookieLevelProvider(int level) : ICurrentCookieLevelProvider
    {
        public int GetCurrentCookieLevel() => level;

        public int GetDefaultCookieLevel() => level;

        public void SetCurrentCookieLevel(int cookieLevel) => throw new NotSupportedException();
    }

    private sealed class ThrowingCookieLevelProvider : ICurrentCookieLevelProvider
    {
        public int GetCurrentCookieLevel() => throw new InvalidOperationException("cookie level unavailable");

        public int GetDefaultCookieLevel() => throw new InvalidOperationException("cookie level unavailable");

        public void SetCurrentCookieLevel(int cookieLevel) => throw new NotSupportedException();
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}
