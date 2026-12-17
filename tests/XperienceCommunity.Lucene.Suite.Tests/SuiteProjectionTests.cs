using System.Text.Json;

using CMS.ContentEngine;

using Kentico.Content.Web.Mvc.Routing;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Projection;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Hit projectors on the search endpoint, over a real in-memory index that mixes two content types.</summary>
public sealed class SuiteProjectionTests
{
    private const string Index = "projection-test";
    private const string Route = "/api/mixed";
    private const string ProductType = SuiteDocumentWriterTests.ProductType;
    private const string ArticleType = SuiteDocumentWriterTests.ArticleType;

    // Sorted by price the content types interleave: product, article, product, article.
    private static readonly (ProductDocument Document, string ContentType)[] Documents =
    [
        (new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 10m, Url = "~/shop/mallet" }, ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Sharpening guide", Price = 20m, Url = "~/journal/sharpening" }, ArticleType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 30m, Url = "~/shop/oak-chisel" }, ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Finishing oils", Price = 40m, Url = "~/journal/oils" }, ArticleType),
    ];

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Documents);

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price))));

    private static readonly Guid[] Products = [Documents[0].Document.ItemGuid, Documents[2].Document.ItemGuid];

    [Fact]
    public async Task ContentTypeProjector_IsCalledOnceWithItsHitsInRankOrder_AndOtherTypesGetTheDefault()
    {
        var log = new ProjectorLog();
        await using var host = await Start(log, services => services.AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index));

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(Route + "?sort=price"));

        var hits = json.RootElement.GetProperty("hits").EnumerateArray().ToList();
        Guid searchId = json.RootElement.GetProperty("searchId").GetGuid();
        var call = Assert.Single(log.Calls);
        Assert.Equal(typeof(ProductCards), call.Projector);
        Assert.Equal(Products, call.Items);
        Assert.Equal([1, 2, 3, 4], hits.Select(hit => hit.GetProperty("position").GetInt32()));
        Assert.Equal(Documents.Select(item => item.Document.ItemGuid), hits.Select(hit => hit.GetProperty("itemGuid").GetGuid()));
        Assert.Equal(Documents.Select(item => item.ContentType), hits.Select(hit => hit.GetProperty("type").GetString()));
        Assert.Equal(new[] { 1, 2, 3, 4 }.Select(position => $"{searchId:N}.1.{position}"), hits.Select(hit => hit.GetProperty("sr").GetString()));
        Assert.Equal(
            ["""{"name":"Mallet","price":10.0,"link":"/shop/mallet"}""", """{"title":"Sharpening guide","url":"/journal/sharpening","summary":null}""",
                """{"name":"Oak chisel","price":30.0,"link":"/shop/oak-chisel"}""", """{"title":"Finishing oils","url":"/journal/oils","summary":null}"""],
            hits.Select(hit => hit.GetProperty("data").GetRawText()));
    }

    [Fact]
    public async Task EndpointProjector_OverridesTheOthers_AndTheIndexProjectorCoversTypesWithoutTheirOwn()
    {
        var log = new ProjectorLog();
        await using var host = await Start(log, services => services
                .AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index)
                .AddLuceneSuiteIndexProjector<IndexTitles>(Index),
            app =>
            {
                app.MapLuceneSuiteSearch(Route, Definition);
                app.MapLuceneSuiteSearch("/api/own", Definition, o => o.UseProjector<EndpointTitles>());
            });

        using var mixed = JsonDocument.Parse(await host.Client.GetStringAsync(Route + "?sort=price"));
        var mixedCalls = log.Calls.ToList();
        log.Calls.Clear();
        using var own = JsonDocument.Parse(await host.Client.GetStringAsync("/api/own?sort=price"));

        Assert.Equal([typeof(ProductCards), typeof(IndexTitles)], mixedCalls.Select(call => call.Projector));
        Assert.Equal(["Mallet", "index: Sharpening guide", "Oak chisel", "index: Finishing oils"], Data(mixed).Select(data =>
            data.ValueKind == JsonValueKind.String ? data.GetString() : data.GetProperty("name").GetString()));
        Assert.Equal([typeof(EndpointTitles)], log.Calls.Select(call => call.Projector));
        Assert.Equal(["endpoint: Mallet", "endpoint: Sharpening guide", "endpoint: Oak chisel", "endpoint: Finishing oils"], Data(own).Select(data => data.GetString()));
    }

    [Fact]
    public async Task NullFromAProjector_LeavesTheHitOut_WithoutChangingTheTotalOrOtherPositions()
    {
        var log = new ProjectorLog { Behavior = Behavior.NullForFirst };
        await using var host = await Start(log, services => services.AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index));
        await using var plain = await Start(new ProjectorLog(), null);

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(Route + "?sort=price"));
        using var unprojected = JsonDocument.Parse(await plain.Client.GetStringAsync(Route + "?sort=price"));

        Assert.Equal(4, json.RootElement.GetProperty("totalHits").GetInt32());
        Assert.Equal([2, 3, 4], json.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("position").GetInt32()));
        Assert.Equal(Documents.Skip(1).Select(item => item.Document.ItemGuid), json.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("itemGuid").GetGuid()));
        Assert.Equal(unprojected.RootElement.GetProperty("filters").GetRawText(), json.RootElement.GetProperty("filters").GetRawText());
    }

    [Theory]
    [InlineData(Behavior.Throw)]
    [InlineData(Behavior.WrongLength)]
    [InlineData(Behavior.Unserializable)]
    public async Task FailingProjection_Is200Unavailable_TheSearchStaysRecorded_AndErrorsAreLoggedOncePerMinute(Behavior behavior)
    {
        var log = new ProjectorLog { Behavior = behavior };
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await Start(log, services => services.AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index), logger: logger);
        var clock = (ManualClock)host.App.Services.GetRequiredService<TimeProvider>();

        var responses = new List<HttpResponseMessage> { await host.Client.GetAsync(Route + "?sort=price"), await host.Client.GetAsync(Route + "?sort=price") };
        int errorsWithinAMinute = Errors(logger).Count;
        clock.Now += TimeSpan.FromMinutes(1);
        responses.Add(await host.Client.GetAsync(Route + "?sort=price"));

        foreach (var response in responses)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("unavailable", json.RootElement.GetProperty("status").GetString());
            Assert.Empty(json.RootElement.GetProperty("hits").EnumerateArray());
        }

        Assert.Equal(3, host.Drain().Count);
        Assert.Equal(1, errorsWithinAMinute);
        Assert.Equal(2, Errors(logger).Count);
        Assert.All(Errors(logger), message => Assert.Contains(typeof(ProductCards).FullName!, message));
        Assert.All(Errors(logger), message => Assert.DoesNotContain("Mallet", message));
        Assert.Empty(logger.Exceptions);
    }

    [Fact]
    public async Task AbortedRequest_PropagatesTheCancellation_WithoutLoggingAFailure()
    {
        var log = new ProjectorLog { Behavior = Behavior.WaitForAbort };
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await Start(log, services => services.AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index), app =>
        {
            // Wraps the endpoint, to see how its request ended once the client has gone.
            app.Use(async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                catch (OperationCanceledException)
                {
                    log.Canceled = true;
                    throw;
                }
                finally
                {
                    log.Done.TrySetResult();
                }
            });
            app.MapLuceneSuiteSearch(Route, Definition);
        }, logger);
        using var abort = new CancellationTokenSource();

        var request = host.Client.GetAsync(Route + "?sort=price", abort.Token);
        await log.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await abort.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await log.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(log.Canceled);
        Assert.Empty(Errors(logger));
    }

    public static TheoryData<string, string> InvalidProjectors => new()
    {
        { "document", typeof(ArticleTitles).FullName! },
        { "endpoint-document", typeof(ArticleTitles).FullName! },
        { "same-type", $"{typeof(ProductCards).FullName} and {typeof(IndexTitles).FullName}" },
        { "two-index", $"{typeof(IndexTitles).FullName} and {typeof(EndpointTitles).FullName}" },
    };

    [Theory]
    [MemberData(nameof(InvalidProjectors))]
    public async Task InvalidProjectors_FailMapping_NamingTheProjectorTypes(string problem, string expected)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(new ProjectorLog(), services => _ = problem switch
        {
            "document" => services.AddLuceneSuiteIndexProjector<ArticleTitles>(Index),
            "same-type" => services.AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index).AddLuceneSuiteProjector<IndexTitles, ProductPageModel>(Index),
            "two-index" => services.AddLuceneSuiteIndexProjector<IndexTitles>(Index).AddLuceneSuiteIndexProjector<EndpointTitles>(Index),
            _ => services,
        }, app => app.MapLuceneSuiteSearch(Route, Definition, o => _ = problem == "endpoint-document" ? o.UseProjector<ArticleTitles>() : o)));

        Assert.Contains(expected, error.Message);
    }

    private const string SchemaIndex = "schema-projection-test";

    // By price: product, article, legacy page (outside every schema), product, article, legacy page.
    private static readonly (ProductDocument Document, string ContentType)[] SchemaDocuments =
    [
        (new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Price = 10m, Url = "~/shop/mallet" }, SchemaModels.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Sharpening guide", Price = 20m, Url = "~/journal/sharpening" }, SchemaModels.ArticleType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Old notes", Price = 30m, Url = "~/notes/old" }, SchemaModels.LegacyType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Price = 40m, Url = "~/shop/oak-chisel" }, SchemaModels.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Finishing oils", Price = 50m, Url = "~/journal/oils" }, SchemaModels.ArticleType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Older notes", Price = 60m, Url = "~/notes/older" }, SchemaModels.LegacyType),
    ];

    private static readonly IndexSearcher SchemaSearcher = SuiteSearchEndpointTests.Build(SchemaDocuments);

    private static readonly SuiteSearchDefinition<ProductDocument> SchemaDefinition = SuiteSearchDefinition<ProductDocument>.Create(SchemaIndex, b => b
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price))));

    [Fact]
    public async Task SchemaProjector_ComesAfterTheContentTypeAndBeforeTheIndex_OneCallEachInRankOrder_AndUseProjectorOverridesIt()
    {
        var log = new ProjectorLog();
        await using var host = await StartSchemas(log, services => services
                .AddLuceneSuiteIndexProjector<IndexTitles>(SchemaIndex)
                .AddLuceneSuiteSchemaProjector<SchemaTitles>(SchemaIndex, SchemaModels.ListingCardSchema.ToLowerInvariant())
                .AddLuceneSuiteProjector<ProductCards, SchemaModels.ProductPage>(SchemaIndex),
            app =>
            {
                app.MapLuceneSuiteSearch(Route, SchemaDefinition);
                app.MapLuceneSuiteSearch("/api/own", SchemaDefinition, o => o.UseProjector<EndpointTitles>());
            });

        using var mixed = JsonDocument.Parse(await host.Client.GetStringAsync(Route + "?sort=price"));
        var calls = log.Calls.ToList();
        log.Calls.Clear();
        using var own = JsonDocument.Parse(await host.Client.GetStringAsync("/api/own?sort=price"));

        Guid[] Items(params int[] positions) => [.. positions.Select(position => SchemaDocuments[position].Document.ItemGuid)];
        Assert.Equal([typeof(ProductCards), typeof(SchemaTitles), typeof(IndexTitles)], calls.Select(call => call.Projector));
        Assert.Equal([Items(0, 3), Items(1, 4), Items(2, 5)], calls.Select(call => call.Items));
        Assert.Equal(["Mallet", "schema: Sharpening guide", "index: Old notes", "Oak chisel", "schema: Finishing oils", "index: Older notes"], Data(mixed).Select(data =>
            data.ValueKind == JsonValueKind.String ? data.GetString() : data.GetProperty("name").GetString()));
        Assert.Equal([typeof(EndpointTitles)], log.Calls.Select(call => call.Projector));
        Assert.All(Data(own), data => Assert.StartsWith("endpoint: ", data.GetString()));
    }

    public static TheoryData<string, string[]> InvalidSchemaProjectors => new()
    {
        { "same-schema", [$"{typeof(SchemaTitles).FullName} and {typeof(IndexTitles).FullName} are all registered for reusable field schema {SchemaModels.ListingCardSchema}"] },
        { "ambiguous", [$"content type {SchemaModels.ProductType} uses the reusable field schemas {SchemaModels.ListingCardSchema} and {SchemaModels.PricedSchema}", typeof(SchemaTitles).FullName!, typeof(IndexTitles).FullName!] },
        { "unknown", [typeof(SchemaTitles).FullName!, "reusable field schema LuceneSuiteTests.Missing", "Kentico's code generator"] },
        { "document", [typeof(ArticleTitles).FullName!, "projects ArticleDocument documents"] },
    };

    [Theory]
    [MemberData(nameof(InvalidSchemaProjectors))]
    public async Task InvalidSchemaProjectors_FailMapping_NamingTheTypesAndSchemas(string problem, string[] expected)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => StartSchemas(new ProjectorLog(), services => _ = problem switch
        {
            "same-schema" => services.AddLuceneSuiteSchemaProjector<SchemaTitles>(SchemaIndex, SchemaModels.ListingCardSchema)
                .AddLuceneSuiteSchemaProjector<IndexTitles>(SchemaIndex, SchemaModels.ListingCardSchema.ToUpperInvariant()),
            "ambiguous" => services.AddLuceneSuiteSchemaProjector<SchemaTitles>(SchemaIndex, SchemaModels.ListingCardSchema)
                .AddLuceneSuiteSchemaProjector<IndexTitles>(SchemaIndex, SchemaModels.PricedSchema),
            "unknown" => services.AddLuceneSuiteSchemaProjector<SchemaTitles>(SchemaIndex, "LuceneSuiteTests.Missing"),
            "document" => services.AddLuceneSuiteSchemaProjector<ArticleTitles>(SchemaIndex, SchemaModels.ListingCardSchema),
            _ => services,
        }));

        Assert.All(expected, part => Assert.Contains(part, error.Message));
    }

    [Fact]
    public async Task TypeInTwoProjectedSchemas_MapsWhenItHasItsOwnProjector()
    {
        var log = new ProjectorLog();
        await using var host = await StartSchemas(log, services => services
            .AddLuceneSuiteSchemaProjector<SchemaTitles>(SchemaIndex, SchemaModels.ListingCardSchema)
            .AddLuceneSuiteSchemaProjector<IndexTitles>(SchemaIndex, SchemaModels.PricedSchema)
            .AddLuceneSuiteProjector<ProductCards, SchemaModels.ProductPage>(SchemaIndex));

        await host.Client.GetStringAsync(Route + "?sort=price");

        Assert.Equal([typeof(ProductCards), typeof(SchemaTitles)], log.Calls.Select(call => call.Projector));
    }

    public static TheoryData<string?, bool, string?> Languages => new()
    {
        { "en", false, "en" },
        { null, true, null },
        { " ", false, null },
    };

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task Context_DescribesTheRequest_AndLinkKeepsOnlySafeLinks(string? language, bool languageThrows, string? expectedLanguage)
    {
        var log = new ProjectorLog();
        await using var host = await Start(log, services => services
                .AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index)
                .AddSingleton<IPreferredLanguageRetriever>(new FixedLanguage(language, languageThrows)),
            app =>
            {
                app.MapLuceneSuiteSearch(Route, Definition).WithName("mixed");
                app.MapLuceneSuiteSearch("/api/unnamed", Definition);
            });

        using var request = new HttpRequestMessage(HttpMethod.Get, Route + "?sort=price");
        request.Headers.Add(SuiteSearchEndpointTests.HeaderPreview.Header, "preview");
        await (await host.Client.SendAsync(request)).Content.ReadAsStringAsync();
        var named = log.Contexts.Single();
        log.Contexts.Clear();
        await host.Client.GetStringAsync("/api/unnamed?sort=price");
        var unnamed = log.Contexts.Single();

        Assert.Equal((Index, "mixed", expectedLanguage, true), (named.IndexName, named.EndpointName, named.LanguageName, named.IsPreview));
        Assert.Equal(["price"], named.State["sort"]);
        Assert.Equal(("/api/unnamed", false), (unnamed.EndpointName, unnamed.IsPreview));
        Assert.Equal([null, null, null, "/shop/x", "https://example.com/x"], log.Links);
    }

    [Fact]
    public async Task UnreadablePreviewState_RecordsNothing_AndProjectorsSeeNoPreview()
    {
        var log = new ProjectorLog();
        await using var host = await Start(log, services => services
            .AddLuceneSuiteProjector<ProductCards, ProductPageModel>(Index)
            .AddSingleton<ISuitePreviewState>(new UnreadablePreview()));

        await host.Client.GetStringAsync(Route + "?sort=price");

        Assert.False(log.Contexts.Single().IsPreview);
        Assert.Empty(host.Drain());
    }

    /// <summary>The <c>data</c> of each hit.</summary>
    private static IEnumerable<JsonElement> Data(JsonDocument json) =>
        json.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("data"));

    /// <summary>The error entries a logger received.</summary>
    private static List<string> Errors(RecordingLogger<SuiteSearchEndpoint> logger) =>
        [.. logger.Entries.Where(entry => entry.Level == LogLevel.Error).Select(entry => entry.Message)];

    /// <summary>Starts a host over <see cref="Documents"/> with the projector log, the test's services and a tracked endpoint at <see cref="Route"/> unless <paramref name="map"/> maps others.</summary>
    private static Task<Host> Start(ProjectorLog log, Action<IServiceCollection>? services, Action<WebApplication>? map = null, RecordingLogger<SuiteSearchEndpoint>? logger = null) =>
        Host.Start(
            map: map ?? (app => app.MapLuceneSuiteSearch(Route, Definition)),
            logger: logger,
            index: Index,
            searcher: Searcher,
            services: collection =>
            {
                collection.AddSingleton(log);
                services?.Invoke(collection);
            });

    /// <summary>Starts a host over <see cref="SchemaDocuments"/> with the test schema map, the projector log and the test's services; maps <see cref="SchemaDefinition"/> at <see cref="Route"/> unless <paramref name="map"/> maps others.</summary>
    private static Task<Host> StartSchemas(ProjectorLog log, Action<IServiceCollection> services, Action<WebApplication>? map = null) =>
        Host.Start(
            map: map ?? (app => app.MapLuceneSuiteSearch(Route, SchemaDefinition)),
            index: SchemaIndex,
            searcher: SchemaSearcher,
            services: collection =>
            {
                collection.AddSingleton(log).AddSingleton(SchemaModels.Map());
                services(collection);
            });

    /// <summary>How <see cref="ProductCards"/> answers.</summary>
    public enum Behavior
    {
        /// <summary>One card per hit.</summary>
        Cards,

        /// <summary>Null for its first hit.</summary>
        NullForFirst,

        /// <summary>Throws.</summary>
        Throw,

        /// <summary>Returns no results for its hits.</summary>
        WrongLength,

        /// <summary>Returns data whose property getter throws while it is serialized.</summary>
        Unserializable,

        /// <summary>Waits until the request is aborted.</summary>
        WaitForAbort,
    }

    /// <summary>What the projectors saw, shared by the test and the host.</summary>
    public sealed class ProjectorLog
    {
        public Behavior Behavior { get; init; }

        public List<(Type Projector, Guid[] Items)> Calls { get; } = [];

        public List<SuiteProjectionContext> Contexts { get; } = [];

        public List<string?> Links { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Canceled { get; set; }
    }

    /// <summary>The content type model a content type projector is registered with.</summary>
    [RegisterContentTypeMapping(ProductType)]
    public sealed class ProductPageModel : IContentItemFieldsSource
    {
        public ContentItemFields SystemFields { get; set; } = null!;
    }

    /// <summary>A product card.</summary>
    public sealed record ProductCard(string? Name, decimal Price, string? Link);

    /// <summary>Data that cannot be serialized: its getter throws an exception whose message quotes <paramref name="title"/>.</summary>
    /// <param name="title">The hit's title, quoted by the getter's exception.</param>
    public sealed class Unserializable(string? title)
    {
        public string Name => throw new InvalidOperationException($"The getter failed on {title}.");
    }

    /// <summary>Projects products as cards, or misbehaves as <see cref="ProjectorLog.Behavior"/> says; records each call and its context.</summary>
    public sealed class ProductCards(ProjectorLog log) : SuiteHitProjector<ProductDocument, object>
    {
        public override async ValueTask<IReadOnlyList<object?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<ProductDocument>> hits, SuiteProjectionContext context,
            CancellationToken cancellationToken)
        {
            log.Calls.Add((GetType(), [.. hits.Select(hit => hit.Document.ItemGuid)]));
            log.Contexts.Add(context);
            log.Links.Clear();
            log.Links.AddRange(new[] { "javascript:alert(1)", "//evil.example/x", "/\\evil.example", "~/shop/x", "https://example.com/x" }.Select(context.Link));
            switch (log.Behavior)
            {
                case Behavior.Throw:
                    throw new InvalidOperationException($"The projector failed on {hits[0].Document.Title}.");
                case Behavior.WrongLength:
                    return [];
                case Behavior.Unserializable:
                    return [.. hits.Select(hit => new Unserializable(hit.Document.Title))];
                case Behavior.WaitForAbort:
                    log.Started.TrySetResult();
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                    break;
                case Behavior.Cards:
                case Behavior.NullForFirst:
                default:
                    break;
            }

            return [.. hits.Select((hit, index) => log.Behavior == Behavior.NullForFirst && index == 0
                ? null
                : (object?)new ProductCard(hit.Document.Title, hit.Document.Price, context.Link(hit.Document.Url)))];
        }
    }

    /// <summary>Projects every hit as "index: title".</summary>
    public sealed class IndexTitles(ProjectorLog log) : SuiteHitProjector<ProductDocument, string>
    {
        public override ValueTask<IReadOnlyList<string?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<ProductDocument>> hits, SuiteProjectionContext context,
            CancellationToken cancellationToken)
        {
            log.Calls.Add((GetType(), [.. hits.Select(hit => hit.Document.ItemGuid)]));
            return ValueTask.FromResult<IReadOnlyList<string?>>([.. hits.Select(hit => $"index: {hit.Document.Title}")]);
        }
    }

    /// <summary>Projects every hit as "schema: title".</summary>
    public sealed class SchemaTitles(ProjectorLog log) : SuiteHitProjector<ProductDocument, string>
    {
        public override ValueTask<IReadOnlyList<string?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<ProductDocument>> hits, SuiteProjectionContext context,
            CancellationToken cancellationToken)
        {
            log.Calls.Add((GetType(), [.. hits.Select(hit => hit.Document.ItemGuid)]));
            return ValueTask.FromResult<IReadOnlyList<string?>>([.. hits.Select(hit => $"schema: {hit.Document.Title}")]);
        }
    }

    /// <summary>Projects every hit as "endpoint: title"; not registered, so the endpoint creates it.</summary>
    public sealed class EndpointTitles(ProjectorLog log) : SuiteHitProjector<ProductDocument, string>
    {
        public override ValueTask<IReadOnlyList<string?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<ProductDocument>> hits, SuiteProjectionContext context,
            CancellationToken cancellationToken)
        {
            log.Calls.Add((GetType(), [.. hits.Select(hit => hit.Document.ItemGuid)]));
            return ValueTask.FromResult<IReadOnlyList<string?>>([.. hits.Select(hit => $"endpoint: {hit.Document.Title}")]);
        }
    }

    /// <summary>A projector of another document type.</summary>
    public sealed class ArticleTitles : SuiteHitProjector<SuiteDocumentWriterTests.ArticleDocument, string>
    {
        public override ValueTask<IReadOnlyList<string?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<SuiteDocumentWriterTests.ArticleDocument>> hits,
            SuiteProjectionContext context, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>Kentico's preferred language: a fixed name, or a failing lookup.</summary>
    private sealed class FixedLanguage(string? language, bool throws) : IPreferredLanguageRetriever
    {
        public string Get() => throws ? throw new InvalidOperationException("No website channel.") : language!;
    }
}
