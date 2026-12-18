using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The widgets package's services: links, endpoint URLs, the preview state, and widget registration.</summary>
public sealed class SuiteWidgetsServicesTests
{
    private static readonly Guid Sid = Guid.Parse("8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b");

    [Fact]
    public void NewSearchLink_CarriesTheShowingSearchId_OnlyWhenGiven()
    {
        Assert.Equal("?q=coffee%20mug&dym=8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b", SuiteSearchUrl.NewSearchLink("coffee mug", Sid));
        Assert.Equal("?q=coffee%20mug", SuiteSearchUrl.NewSearchLink("coffee mug"));
    }

    [Theory]
    [InlineData("/\t/evil.example/x", null)]
    [InlineData("/\n/evil.example", null)]
    [InlineData("/\r/evil.example", null)]
    [InlineData(" //evil.example", null)]
    [InlineData("/\\evil.example", null)]
    [InlineData("//evil.example", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/products/x", "/products/x")]
    [InlineData("/journal/a b", "/journal/a b")]
    [InlineData("/products/x ", null)]
    [InlineData("~/products/x", "/shop/products/x")]
    [InlineData("https://example.com/x", "https://example.com/x")]
    [InlineData("https://other.example/x", "https://other.example/x")]
    public void SafeLink_RefusesUrlsBrowsersWouldSendToAnotherHost_AndKeepsSitePathsAndHttpUrls(string url, string? expected)
    {
        var context = new DefaultHttpContext();
        context.Request.PathBase = "/shop";
        context.Request.Host = new HostString("example.com");

        Assert.Equal(expected, SuiteSearchUrl.SafeLink(url, context.Request));
    }

    [Fact]
    public void EndpointUrls_IncludeThePathBase_AndAreNullWhenNotMapped()
    {
        var events = new SuiteEventsPath();
        var suggest = new SuiteSuggestPath();
        // The URLs never read the declared searches.
        var pages = new SuiteSearchPages(null!, events, suggest);
        var context = new DefaultHttpContext();
        context.Request.PathBase = "/shop";

        Assert.Equal((null, null), (pages.EventsUrl(context), pages.SuggestUrl(context)));
        (events.Value, suggest.Value) = ("/lucenesuite/events", "/lucenesuite/suggest");
        Assert.Equal(("/shop/lucenesuite/events", "/shop/lucenesuite/suggest"), (pages.EventsUrl(context), pages.SuggestUrl(context)));
    }

    [Fact]
    public void UnreadablePreviewState_IsPreview_WithOneWarningPerMinute_WithoutTheQuery()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger<SuitePreviewReader>();
        var reader = new SuitePreviewReader(new UnreadablePreview(), clock, logger);
        SuitePreview Read()
        {
            var context = new DefaultHttpContext();
            context.Request.QueryString = new QueryString("?q=secret-text");
            return reader.Get(context);
        }

        Assert.Equal(new SuitePreview(true, false, Unreadable: true), Read());
        Assert.False(Read().KenticoPreview);
        clock.Now += TimeSpan.FromMinutes(1);
        Read();

        Assert.Equal(2, logger.Entries.Count);
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.DoesNotContain("secret", entry.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void WidgetsAssembly_IsDiscoverable_AndRegistersFourUncachedWidgets()
    {
        var assembly = typeof(SuiteSearchPages).Assembly;
        // The attribute keeps the types internally, so read the constructor arguments as written.
        var widgets = assembly.GetCustomAttributesData()
            .Where(a => a.AttributeType == typeof(Kentico.PageBuilder.Web.Mvc.RegisterWidgetAttribute))
            .Select(a => (
                (string)a.ConstructorArguments[0].Value!,
                ((Type)a.ConstructorArguments[1].Value!).Name,
                ((Type)a.ConstructorArguments[3].Value!).Name,
                (bool)a.NamedArguments.Single(n => n.MemberName == "AllowCache").TypedValue.Value!))
            .OrderBy(w => w.Item1, StringComparer.Ordinal)
            .ToList();

        Assert.NotNull(assembly.GetCustomAttributes(typeof(CMS.AssemblyDiscoverableAttribute), false).SingleOrDefault());
        Assert.Equal(
            [
                ("XperienceCommunity.LuceneSuite.RelatedItems", "LuceneSuiteRelatedItemsWidget", "LuceneSuiteRelatedItemsWidgetProperties", false),
                ("XperienceCommunity.LuceneSuite.SearchBox", "LuceneSuiteSearchBoxWidget", "LuceneSuiteSearchBoxWidgetProperties", false),
                ("XperienceCommunity.LuceneSuite.SearchFilters", "LuceneSuiteFiltersWidget", "LuceneSuiteFiltersWidgetProperties", false),
                ("XperienceCommunity.LuceneSuite.SearchResults", "LuceneSuiteResultsWidget", "LuceneSuiteResultsWidgetProperties", false),
            ],
            widgets);
    }
}
