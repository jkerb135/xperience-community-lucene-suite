using System.Security.Claims;

using CMS.Base.Internal;
using CMS.Websites.Routing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

using static XperienceCommunity.Lucene.Suite.Tests.SiteAccessFilterTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The registered access filters of an index decide, while it is written, whose text the embedding generator receives.</summary>
public sealed class EmbeddingAccessTests
{
    private const string IndexName = "guides";
    private static readonly DateTime Today = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid ItemGuid = new("5f0c2a6e-6f0b-4d0b-9c55-3f1f0a2b7c11");

    /// <summary>Rules, and whether they show <see cref="Guide"/> to everyone.</summary>
    private static readonly Dictionary<string, (Action<SuiteAccessFilterBuilder, SuiteAccessContext> Rule, bool Shown)> Rules = new()
    {
        ["its value"] = ((access, _) => access.Field("Region", "EU"), true),
        ["one of its values"] = ((access, _) => access.Field("Tags", "steel"), true),
        ["another value"] = ((access, _) => access.Field("Region", "US"), false),
        ["its value in another case"] = ((access, _) => access.Field("Region", "eu"), false),
        ["one of several"] = ((access, _) => access.AnyOf(any => any.Field("Region", "US").Field("Region", "EU")), true),
        ["all of several"] = ((access, _) => access.AllOf(all => all.Field("Region", "EU").Field("Tags", "wood")), false),
        ["a group without conditions"] = ((access, _) => access.AnyOf(_ => { }), false),
        ["everything"] = ((access, _) => access.Everything(), true),
        ["dated up to today"] = ((access, _) => access.Range("Published", null, Today), true),
        ["dated before today"] = ((access, _) => access.Range("Published", null, Today.AddTicks(-1)), false),
        ["a field it has no value for"] = ((access, _) => access.Field("Tenant", "shared"), false),
        ["a field it has no value for, or its value"] = ((access, _) => access.AnyOf(any => any.Field("Tenant", "shared").Field("Region", "EU")), true),
        ["a word of its title"] = ((access, _) => access.Field("Title", "sharpening"), false),
        ["open when the index has no tenants"] = ((access, context) => (context.Fields.Contains("Tenant") ? access.Field("Tenant", "shared") : access.Everything()).Everything(), false),
        ["its content type"] = ((access, _) => access.Field("ContentTypeName", "Shop.Guide"), true),
        ["its language"] = ((access, context) => access.Field("LanguageName", context.LanguageName!), true),
        ["its item"] = ((access, _) => access.Field("ItemGuid", ItemGuid.ToString()), true),
        ["public access"] = ((access, _) => access.Field(SuiteAccess.FieldName, "public"), true),
    };

    public static TheoryData<string> RuleNames => [.. Rules.Keys];

    // Bug: the text of a document the site's rule hides is sent to the provider, a document the rule shows gets no embedding, or a hidden one is
    // not written at all. Covers what a search would decide for the same rule, and the fields Kentico adds only after the writer.
    [Theory]
    [MemberData(nameof(RuleNames))]
    public async Task ADocument_IsEmbeddedOnlyWhenTheRuleShowsItToEveryone(string name)
    {
        var (rule, shown) = Rules[name];
        var generator = Generator();

        var written = await Write(TestAccess.Embeddings(generator, services: Box(rule), filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Equal(shown ? 1 : 0, generator.Calls.Count);
        Assert.Equal(shown, written.GetField(SuiteEmbedding.FieldName) is not null);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
    }

    // Bug: one filter that shows the document outvotes one that hides it, or a filter of another index decides for this one.
    [Theory]
    [InlineData(null, IndexName, false)]
    [InlineData("GUIDES", null, false)]
    [InlineData(IndexName, "tools", true)]
    public async Task EveryFilterOfTheIndexMustShowIt_AndOnlyThose(string? showing, string? hiding, bool embedded)
    {
        var generator = Generator();
        var services = Box((access, _) => access.Everything());

        await Write(TestAccess.Embeddings(generator, services: services, filters:
            [new RegisterAccessFilterAttribute(typeof(BoxedRule)) { IndexName = showing }, new RegisterAccessFilterAttribute(typeof(AmericanOnly)) { IndexName = hiding }]));

        Assert.Equal(embedded, generator.Calls.Count > 0);
    }

    // Bug: a filter that cannot be applied lets the text out, loses the document from the index, or the log says nothing, repeats itself for
    // every document of a rebuild, or holds what the filter threw.
    [Theory]
    [InlineData(true, "failed")]
    [InlineData(false, "Everything()")]
    public async Task AFilterThatCannotBeApplied_SendsNothing_KeepsTheDocument_AndIsLoggedOnce(bool throws, string reason)
    {
        var generator = Generator();
        var logger = new RecordingLogger<SiteAccessFilters>();
        var filters = Box((_, _) => { if (throws) { throw new FormatException("secret-tenant not found"); } })
            .AddSiteAccess(null, logger, new RegisterAccessFilterAttribute(typeof(BoxedRule))).BuildServiceProvider().GetRequiredService<SiteAccessFilters>();
        var embeddings = new SuiteDocumentEmbeddings(generator, new SuiteSemanticOptions(), () => filters);

        var first = await Write(embeddings);
        var second = await Write(embeddings);

        Assert.Empty(generator.Calls);
        Assert.Equal(["Sharpening a gouge", "Sharpening a gouge"], [first.Get("Title"), second.Get("Title")]);
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("sends no text for embedding", message);
        Assert.Contains(reason, message);
        Assert.DoesNotContain("secret", message);
    }

    // Bug: filters that cannot even be asked, as for a registration that is not valid, take the document, and with it the rest of its batch, out of
    // the index, or let its text out.
    [Fact]
    public async Task WhenTheFiltersCannotBeAsked_NothingIsSent_AndTheDocumentIsWritten()
    {
        var generator = Generator();
        var twice = new RegisterAccessFilterAttribute(typeof(AmericanOnly));

        var written = await Write(TestAccess.Embeddings(generator, filters: [twice, twice]));

        Assert.Empty(generator.Calls);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
    }

    // Bug: a filter that hides one website channel's documents from anonymous visitors and shows everything elsewhere lets that channel's pages be
    // embedded, because indexing knows no channel or takes the publisher's; or no other channel's pages are embedded either. An item without a
    // channel, or of one that no longer exists, may belong to the hidden channel.
    [Theory]
    [InlineData("Intranet", null, 0)]
    [InlineData("Intranet", "Shop", 0)]
    [InlineData("intranet", null, 0)]
    [InlineData("Shop", null, 1)]
    [InlineData("Shop", "Intranet", 1)]
    [InlineData("Deleted", "Shop", 0)]
    [InlineData("", "Shop", 0)]
    [InlineData(null, "Shop", 0)]
    public async Task AFilterThatHidesOneChannel_KeepsThatChannelsPagesFromBeingEmbedded(string? pageChannel, string? publisherChannel, int sent)
    {
        var accessor = new HttpContextAccessor();
        var channel = TestAccess.KenticoChannel(accessor);
        if (publisherChannel is not null)
        {
            accessor.HttpContext = new DefaultHttpContext();
            TestAccess.SetChannel(channel, 9, publisherChannel);
        }

        var generator = Generator();
        var services = Box((access, context) => _ = channel.WebsiteChannelName == "Intranet" && accessor.HttpContext?.User.Identity?.IsAuthenticated != true
            ? access.Field("Region", "nobody") : access.Everything()).AddChannels(accessor, "Intranet", "Shop");

        var written = await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))),
            pageChannel is null ? Item() : Page(pageChannel));

        Assert.Equal(sent, generator.Calls.Count);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
        Assert.Equal(publisherChannel, accessor.HttpContext is null ? null : channel.WebsiteChannelName);
    }

    // Bug: a filter that compares the channel's ID is told another one than a visitor's request has, or a preview.
    [Fact]
    public async Task AFilter_IsToldThePagesChannelAsAVisitorsRequestWould()
    {
        var accessor = new HttpContextAccessor();
        var channel = TestAccess.KenticoChannel(accessor);
        (int, string, bool) seen = default;
        var services = Box((access, _) =>
        {
            seen = (channel.WebsiteChannelID, channel.WebsiteChannelName, channel.IsPreview);
            access.Everything();
        }).AddChannels(accessor, "Intranet", "Shop");

        await Write(TestAccess.Embeddings(Generator(), services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))), Page("Shop"));

        Assert.Equal((2, "Shop", false), seen);
    }

    /// <summary>Ways to ask for something only a visitor's request knows, each of which opens on an empty value, and what the log calls it.</summary>
    private static readonly Dictionary<string, (Func<HttpContext, bool> IsRestricted, string Name)> UnknownValues = new()
    {
        ["host"] = (request => request.Request.Host.Host == "acme.test", "the host"),
        ["host header"] = (request => request.Request.Headers["Host"] == "acme.test", "the host"),
        ["scheme"] = (request => request.Request.IsHttps, "the scheme"),
        ["path"] = (request => request.Request.Path.StartsWithSegments("/acme"), "the path"),
        ["query"] = (request => request.Request.Query.ContainsKey("tenant"), "the query string"),
        ["header"] = (request => request.Request.Headers.TryGetValue("X-Tenant", out _), "a request header"),
        ["headers"] = (request => request.Request.Headers.Any(header => header.Key == "X-Tenant"), "the request headers"),
        ["header names"] = (request => request.Request.Headers.Keys.Contains("X-Tenant"), "the request headers"),
        ["header count"] = (request => request.Request.Headers.Count > 0, "the request headers"),
        ["content length"] = (request => request.Request.ContentLength > 0, "a request header"),
        ["address"] = (request => request.Connection.RemoteIpAddress is not null, "the IP address"),
        ["item"] = (request => request.Items.ContainsKey("Tenant"), "an item of the web request"),
        ["items"] = (request => request.Items.Any(item => item.Key is "Tenant"), "an item of the web request"),
        ["item names"] = (request => request.Items.Keys.Contains("Tenant"), "an item of the web request"),
        ["item list"] = (request => request.Items.ToList().Count > 0, "an item of the web request"),
        ["removed item"] = (request => request.Items.Remove("Tenant"), "an item of the web request"),
        ["caught session"] = (request => { try { return request.Session.Keys.Any(); } catch (InvalidOperationException) { return false; } }, "the session"),
        ["certificate"] = (request => request.Connection.ClientCertificate is not null, "the client certificate"),
        ["culture"] = (request => request.Features.Get<IRequestCultureFeature>()?.RequestCulture.Culture.Name == "de", "the request's culture"),
        ["route value"] = (request => request.Request.RouteValues.ContainsKey("tenant"), "the route values"),
        ["endpoint"] = (request => request.GetEndpoint() is not null, "the endpoint"),
        ["caught"] = (request => { try { return request.Request.Host.Host == "acme.test"; } catch (InvalidOperationException) { return false; } }, "the host"),
    };

    public static TheoryData<string> UnknownValueNames => [.. UnknownValues.Keys];

    // Bug: a filter that restricts one tenant and shows everything elsewhere takes a value that is missing while a document is indexed for another
    // tenant's and lets the text out; or the log does not say what it asked for.
    [Theory]
    [MemberData(nameof(UnknownValueNames))]
    public async Task AFilterThatAsksForAnUnknownValue_SendsNothing_AndTheLogNamesIt(string name)
    {
        var (isRestricted, value) = UnknownValues[name];
        var accessor = new HttpContextAccessor();
        var logger = new RecordingLogger<SiteAccessFilters>();
        var generator = Generator();
        var filters = Box((access, context) => _ = isRestricted(accessor.HttpContext!) ? access.Field("Region", "nobody") : access.Everything())
            .AddSingleton<IHttpContextAccessor>(accessor)
            .AddSiteAccess(null, logger, new RegisterAccessFilterAttribute(typeof(BoxedRule))).BuildServiceProvider().GetRequiredService<SiteAccessFilters>();

        var written = await Write(new SuiteDocumentEmbeddings(generator, new SuiteSemanticOptions(), () => filters));

        Assert.Empty(generator.Calls);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
        Assert.Contains($"asks for {value},", Assert.Single(logger.Entries).Message);
    }

    // Bug: a filter that opens when the index has no such field opens for a document whose class has none, though other documents of the index have
    // it and a search hides this one; or a filter that asks only for fields the document has is refused as well.
    [Theory]
    [InlineData("License", false, 0)]
    [InlineData("license", true, 0)]
    [InlineData("Region", false, 1)]
    [InlineData("region", true, 1)]
    public async Task AFieldTheDocumentDoesNotDeclare_IsUnknown_NotMissing(string field, bool ignoreCase, int sent)
    {
        var generator = Generator();
        var services = Box((access, context) =>
        {
            bool has = ignoreCase ? context.Fields.Contains(field, StringComparer.OrdinalIgnoreCase) : context.Fields.Contains(field);
            _ = has ? access.Field("Region", "EU") : access.Everything();
        });

        await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Equal(sent, generator.Calls.Count);
    }

    // Bug: with a channel service of the site's own, a filter is told another channel than the page's and opens, or no page is embedded although
    // that service only wraps Kentico's.
    [Theory]
    [InlineData(true, "Intranet", 0)]
    [InlineData(true, "Shop", 1)]
    [InlineData(false, "Intranet", 0)]
    public async Task WithTheSitesOwnChannelService_APageIsEmbeddedOnlyWhenItSaysThePagesChannel(bool wrapsKenticos, string pageChannel, int sent)
    {
        var accessor = new HttpContextAccessor();
        IWebsiteChannelContext channel = new OwnChannel(wrapsKenticos ? TestAccess.KenticoChannel(accessor) : null);
        var generator = Generator();
        var services = Box((access, context) => _ = channel.WebsiteChannelName == "Intranet" ? access.Field("Region", "nobody") : access.Everything())
            .AddChannels(accessor, "Intranet", "Shop").AddSingleton(channel);

        await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))), Page(pageChannel));

        Assert.Equal(sent, generator.Calls.Count);
    }

    // Bug: a filter that reads the current user through Kentico is refused, because Kentico keeps its view of the request in the request's items.
    [Fact]
    public async Task AFilter_CanUseKenticosViewOfTheRequest()
    {
        var accessor = new HttpContextAccessor();
        var kentico = (IHttpContextRetriever)Activator.CreateInstance(
            System.Reflection.Assembly.Load("Kentico.AspNetCore.Platform").GetType("Kentico.AspNetCore.Platform.HttpContextRetrieverImpl", throwOnError: true)!, accessor)!;
        var generator = Generator();
        var services = Box((access, _) =>
        {
            Assert.NotNull(kentico.GetContext());
            access.Everything();
        }).AddSingleton<IHttpContextAccessor>(accessor);

        await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Single(generator.Calls);
    }

    // Bug: publishing as a signed-in user, or with the publisher's cookies, decides what is embedded; the request is taken away from the code that runs
    // after it; or a filter reading the visitor fails outside a web request, as on a rebuild, so that nothing is embedded at all.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFilter_SeesNobodySignedIn_WhateverTriggersTheIndexing(bool inRequest)
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([], "Admin")) };
        context.Request.Headers.Cookie = "member=1";
        var accessor = new HttpContextAccessor { HttpContext = inRequest ? context : null };
        var generator = Generator();
        (bool? SignedIn, int Cookies) seen = default;
        var services = Box((access, _) =>
        {
            seen = (accessor.HttpContext!.User.Identity?.IsAuthenticated ?? false, accessor.HttpContext.Request.Cookies.Count);
            access.Field("Region", "EU");
        }).AddSingleton<IHttpContextAccessor>(accessor);

        await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Equal((false, 0), seen);
        Assert.Single(generator.Calls);
        Assert.Same(inRequest ? context : null, accessor.HttpContext);
    }

    // Bug: a site whose provider may have every text cannot embed the documents a rule hides, such as those dated ahead.
    [Fact]
    public async Task EmbedSecuredDocuments_EmbedsWhatARuleHidesToo()
    {
        var generator = Generator();

        await Write(TestAccess.Embeddings(generator, new SuiteSemanticOptions { EmbedSecuredDocuments = true }, filters: new RegisterAccessFilterAttribute(typeof(AmericanOnly))));

        Assert.Single(generator.Calls);
    }

    // Bug: a document that was not embedded is lost to visitors who may see it, throws while it is ranked by meaning, or pushes the embedded ones
    // out; also when no document of the index is embedded.
    [Theory]
    [InlineData("Region", "jug|stove")]
    [InlineData("Tenant", "stove")]
    public async Task ADocumentWithoutAnEmbedding_IsFoundByItsWords_NextToEmbeddedOnes(string field, string expected)
    {
        var writer = new SuiteDocumentWriter<GuideDocument>
        {
            Embeddings = TestAccess.Embeddings(new FakeEmbeddings(_ => [1, 0, 0]), services: Box((access, _) => access.Field(field, "EU")), filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))),
        };
        var index = await HybridSearchTests.IndexAsync(writer, new[] { ("jug", "EU"), ("stove", "US"), ("hose", "US") }
            .Select(guide => (new GuideDocument { Title = guide.Item1, Region = guide.Item2 }, Item())));
        // The query means the same as every embedded title, so only those without an embedding need a word in common.
        var service = HybridSearchTests.Service(index, "LuceneSuite.Hybrid", new FakeEmbeddings(_ => [1, 0, 0]));

        var response = await service.SearchAsync(new SuiteSearchRequest { IndexName = HybridSearchTests.Index, Query = "stove", TrackAnalytics = false });

        Assert.Equal(expected, string.Join("|", response.Hits.Select(hit => hit.Fields["Title"][0]).Order(StringComparer.Ordinal)));
    }

    /// <summary>Writes the document the rules are about.</summary>
    private static Task<Document> Write(SuiteDocumentEmbeddings embeddings, IIndexEventItemModel? item = null) => new SuiteDocumentWriter<GuideDocument> { Embeddings = embeddings, IncludeContentTypeFacet = true }.WriteAsync(
        new GuideDocument { Title = "Sharpening a gouge", Region = "EU", Tags = ["steel", "stone"], Published = Today }, item ?? Item(), TestAccess.For(IndexName));

    private static IIndexEventItemModel Item() => new IndexEventReusableItemModel(1, ItemGuid, "en", "Shop.Guide", "item", false, 1, 1);

    private static IIndexEventItemModel Page(string channel) => new IndexEventWebPageItemModel(1, ItemGuid, "en", "Shop.Guide", "item", false, 1, 1, channel, "/guide", 0);

    private static FakeEmbeddings Generator() => new(_ => [1f, 0f]);

    private static IServiceCollection Box(Action<SuiteAccessFilterBuilder, SuiteAccessContext> rule) => new ServiceCollection().AddSingleton(new RuleBox(rule));

    /// <summary>A site's channel service: Kentico's behind it, or one that knows nothing of the request.</summary>
    private sealed class OwnChannel(IWebsiteChannelContext? kentico) : IWebsiteChannelContext
    {
        /// <inheritdoc/>
        public int WebsiteChannelID => kentico?.WebsiteChannelID ?? 2;

        /// <inheritdoc/>
        public string WebsiteChannelName => kentico is null ? "Shop" : kentico.WebsiteChannelName;

        /// <inheritdoc/>
        public bool IsPreview => kentico?.IsPreview ?? false;
    }

    /// <summary>Hides the European guide.</summary>
    private sealed class AmericanOnly : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => access.Field("Region", "US");
    }

    /// <summary>A guide with every kind of field a rule can test.</summary>
    public sealed class GuideDocument : SuiteDocument
    {
        [SuiteTextField(Semantic = true)]
        public string? Title { get; init; }

        [SuiteKeywordField(Facet = true)]
        public string? Region { get; init; }

        [SuiteKeywordField]
        public string[] Tags { get; init; } = [];

        [SuiteKeywordField]
        public string? Tenant { get; init; }

        [SuiteNumberField]
        public DateTime? Published { get; init; }
    }
}
