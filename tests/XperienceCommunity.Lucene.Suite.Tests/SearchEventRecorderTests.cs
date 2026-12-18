using CMS.Helpers;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SearchEventRecorderTests
{
    private const string BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0";

    [Fact]
    public void NewSearch_IsQueuedScrubbedAsServerSubmit_AndLogsTheActivity()
    {
        var harness = new Harness();

        var id = harness.Recorder.Record(new SearchRecord
        {
            IndexName = "products",
            Query = "  Coffee  Grinder ",
            TotalHits = 12,
            Elapsed = TimeSpan.FromMilliseconds(35.4),
            Page = 2,
            PageSize = 20,
            FacetFilterCount = 3,
        });

        var e = Assert.Single(harness.Drain());
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(id, e.SearchId);
        Assert.Equal((1, true, SearchEventOrigin.Server), (e.Sequence, e.IsSubmit, e.Origin));
        Assert.Equal(("products", "coffee grinder"), (e.IndexName, e.QueryText));
        Assert.Equal((2, 20, 3, 12, 35), (e.Page, e.PageSize, e.FacetFilterCount, e.ResultCount!.Value, e.LatencyMs!.Value));
        Assert.Equal([SuiteActivityTypes.Search], harness.Activities.Logged.Select(a => a.Code));
    }

    [Fact]
    public void Continuation_KeepsIdAndSequence_AsClient_WithoutActivity()
    {
        var harness = new Harness();
        var searchId = Guid.NewGuid();

        var id = harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee", SearchId = searchId, Sequence = 3, TotalHits = 0 });

        var e = Assert.Single(harness.Drain());
        Assert.Equal(searchId, id);
        Assert.Equal((searchId, 3, false, SearchEventOrigin.Client), (e.SearchId, e.Sequence, e.IsSubmit, e.Origin));
        Assert.Empty(harness.Activities.Logged);
    }

    [Fact]
    public void UnknownHitsAndTime_AreStoredAsNull_AndNeverLogNoResults()
    {
        var harness = new Harness();

        harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee" });

        var e = Assert.Single(harness.Drain());
        Assert.Null(e.ResultCount);
        Assert.Null(e.LatencyMs);
        Assert.Equal([SuiteActivityTypes.Search], harness.Activities.Logged.Select(a => a.Code));
    }

    [Fact]
    public void LogActivityFalse_QueuesWithoutActivity()
    {
        var harness = new Harness();

        harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee", TotalHits = 0, LogActivity = false });

        Assert.Single(harness.Drain());
        Assert.Empty(harness.Activities.Logged);
    }

    [Theory]
    [InlineData("Googlebot/2.1 (+http://www.google.com/bot.html)", false)]
    [InlineData(BrowserAgent, true)]
    public void Bots_AreExcluded_ButStillGetAnId(string userAgent, bool queued)
    {
        var harness = new Harness(userAgent);

        var id = harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee", TotalHits = 1 });

        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(queued ? 1 : 0, harness.Drain().Count);
    }

    [Fact]
    public void DisabledAnalytics_AndReadOnly_RecordNothing()
    {
        var disabled = new Harness(analyticsEnabled: false);
        var readOnly = new Harness(readOnly: true);

        disabled.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee", TotalHits = 1 });
        readOnly.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee", TotalHits = 1 });

        Assert.Empty(disabled.Drain());
        Assert.Empty(disabled.Activities.Logged);
        Assert.Empty(readOnly.Drain());
    }

    [Fact]
    public void StorageFailure_IsSwallowed()
    {
        var harness = new Harness(activityFailure: true);

        var id = harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "coffee", TotalHits = 1 });

        Assert.NotEqual(Guid.Empty, id);
        Assert.Single(harness.Drain());
    }

    [Fact]
    public void Record_DetectsARepeatedStep_ButNeverRenumbersAnotherState()
    {
        var harness = new Harness();
        var step = new SearchRecord { IndexName = "products", Query = "coffee", SearchId = Guid.NewGuid(), Sequence = 2, IsSubmit = true, FacetFilterCount = 1 };

        harness.Recorder.Record(step);
        harness.Recorder.Record(step);
        harness.Recorder.Record(step with { FacetFilterCount = 2 });

        Assert.Equal([(2, true), (2, false), (2, true)], harness.Drain().Select(e => (e.Sequence, e.IsSubmit)));
        Assert.Equal(2, harness.Activities.Logged.Count);
    }

    public static TheoryData<SearchRecord, Type> InvalidRecords => new()
    {
        { new SearchRecord { IndexName = " ", Query = "x" }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "missing", Query = "x" }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", SearchId = Guid.Empty }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", DidYouMeanOf = Guid.Empty }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", Sequence = 2 }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", SearchId = Guid.NewGuid(), Sequence = 0 }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", Page = 0 }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", PageSize = 0 }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", PageSize = 101 }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", FacetFilterCount = -1 }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", TotalHits = -1 }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", Elapsed = TimeSpan.FromMilliseconds(-1) }, typeof(ArgumentOutOfRangeException) },
        { new SearchRecord { IndexName = "products", Query = "x", Endpoint = " " }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", Endpoint = new string('e', SearchEventInfo.EndpointMaxLength + 1) }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", LanguageName = " " }, typeof(ArgumentException) },
        { new SearchRecord { IndexName = "products", Query = "x", LanguageName = new string('l', SearchEventInfo.LanguageNameMaxLength + 1) }, typeof(ArgumentException) },
    };

    public static TheoryData<string?> StoredEndpoints => new() { null, "Type-Ahead", new string('e', SearchEventInfo.EndpointMaxLength) };

    [Theory]
    [MemberData(nameof(StoredEndpoints))]
    public void Endpoint_IsStoredAsGiven_NullForAPageSearch(string? endpoint)
    {
        var harness = new Harness();

        harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "x", Endpoint = endpoint });

        Assert.Equal(endpoint, Assert.Single(harness.Drain()).Endpoint);
    }

    public static TheoryData<string?> StoredLanguages => new() { null, "de", new string('l', SearchEventInfo.LanguageNameMaxLength) };

    [Theory]
    [MemberData(nameof(StoredLanguages))]
    public void LanguageName_IsStoredAsGiven_NullForASearchOfEveryLanguage(string? languageName)
    {
        var harness = new Harness();

        harness.Recorder.Record(new SearchRecord { IndexName = "products", Query = "x", LanguageName = languageName });

        Assert.Equal(languageName, Assert.Single(harness.Drain()).LanguageName);
    }

    [Theory]
    [MemberData(nameof(InvalidRecords))]
    public void InvalidRecords_Throw_BeforeAnythingIsQueued(SearchRecord record, Type exception)
    {
        var harness = new Harness();

        Assert.Throws(exception, () => harness.Recorder.Record(record));
        Assert.Empty(harness.Drain());
        Assert.Empty(harness.Activities.Logged);
    }

    [Fact]
    public void NullRecord_Throws()
    {
        var harness = new Harness();

        Assert.Throws<ArgumentNullException>(() => harness.Recorder.Record(null!));
    }

    [Fact]
    public void ToMilliseconds_RoundsAndCaps()
    {
        Assert.Equal(13, SearchEventRecorder.ToMilliseconds(TimeSpan.FromMilliseconds(12.6)));
        Assert.Equal(int.MaxValue, SearchEventRecorder.ToMilliseconds(TimeSpan.MaxValue));
    }

    [Fact]
    public void ReplacedRecorder_IsResolved_WhileBuiltInCaptureKeepsTheSuiteRecorder()
    {
        var custom = new CustomRecorder();
        var services = new ServiceCollection();
        services.AddSingleton<ISearchEventRecorder>(custom);
        services.AddLuceneSuite();

        Assert.Same(custom, services.BuildServiceProvider().GetRequiredService<ISearchEventRecorder>());
        Assert.Contains(services, d => d.ServiceType == typeof(SearchEventRecorder));
    }

    private sealed class CustomRecorder : ISearchEventRecorder
    {
        public Guid Record(SearchRecord search) => Guid.NewGuid();
    }

    private sealed class Harness
    {
        public Harness(string userAgent = BrowserAgent, bool analyticsEnabled = true, bool readOnly = false, bool activityFailure = false)
        {
            var options = Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions());
            options.Value.Analytics.Enabled = analyticsEnabled;
            var context = new DefaultHttpContext
            {
                RequestServices = new ServiceCollection().AddSingleton<ICurrentCookieLevelProvider>(new EssentialCookies()).BuildServiceProvider(),
            };
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("shop.local");
            context.Request.Headers.UserAgent = userAgent;
            var accessor = new HttpContextAccessor { HttpContext = context };
            Activities = new SearchActivityLoggerTests.RecordingActivities(activityFailure);
            var activityLogger = new SearchActivityLogger(
                Activities,
                _ => true,
                _ => false,
                accessor,
                TimeProvider.System,
                NullLogger<SearchActivityLogger>.Instance);
            Queue = new SearchEventQueue(options, new ReadOnlyModeGuard(() => readOnly));
            Recorder = new SearchEventRecorder(
                new KnownIndexes("products"),
                Queue,
                new SearchSessionCookie(accessor, TimeProvider.System),
                new AnalyticsRequestFilter(accessor, options),
                activityLogger,
                new SearchStepLedger(options, TimeProvider.System),
                StubSegments.None,
                TimeProvider.System,
                NullLogger<SearchEventRecorder>.Instance);
        }

        public SearchEventRecorder Recorder { get; }

        public SearchEventQueue Queue { get; }

        public SearchActivityLoggerTests.RecordingActivities Activities { get; }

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

    private sealed class EssentialCookies : ICurrentCookieLevelProvider
    {
        public int GetCurrentCookieLevel() => CookieLevelConstants.ESSENTIAL;

        public int GetDefaultCookieLevel() => CookieLevelConstants.ESSENTIAL;

        public void SetCurrentCookieLevel(int cookieLevel) => throw new NotSupportedException();
    }
}

/// <summary>Index manager that knows only the named indexes, for code that checks an index exists.</summary>
internal sealed class KnownIndexes(params string[] names) : ILuceneIndexManager
{
    public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

    public LuceneIndex? GetIndex(string indexName) => names.Contains(indexName, StringComparer.Ordinal) ? TestIndexes.Named(indexName) : null;

    public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

    public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

    public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
}
