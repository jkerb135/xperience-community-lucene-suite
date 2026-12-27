using System.Net;
using System.Security.Claims;
using System.Text.Json;

using CMS.ContentEngine;
using CMS.Websites;

using Heartwood.Intranet;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The intranet example's declared searches over indexes its strategies wrote.</summary>
public sealed class IntranetSearchTests
{
    private const string Api = "/api/intranet";

    // Bug: the intranet's search answers every request with "unavailable" (its index has no searched fields), or misses a page its strategy wrote.
    [Fact]
    public async Task IntranetSearch_FindsAPageByItsTitle()
    {
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await Start(logger, map: app => app.MapLuceneSuiteSearch(Api, IntranetSearch.SearchName));

        using var response = await host.Client.GetAsync($"{Api}?q=payroll");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(1, JsonDocument.Parse(body).RootElement.GetProperty("hits").GetArrayLength());
    }

    // Bug: the search page's federated search leaves out the documents or the pages, a member finds a document by text from its PDF that
    // their roles do not open, or an HR member does not find the HR document by text that is only in its file.
    [Theory]
    [InlineData("mediation panel", new[] { "HRAdmin" }, 1)]
    [InlineData("mediation panel", new string[0], 0)]
    [InlineData("spindle lock", new string[0], 1)]
    public async Task Everything_FindsADocumentByItsFilesText_OnlyForMembersItsRolesOpen(string text, string[] roles, int documents)
    {
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await Start(logger, roles, app => app.MapLuceneSuiteSearch(IntranetSearch.EverythingApiPath, IntranetSearch.EverythingSearchName));

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{IntranetSearch.EverythingApiPath}?q={Uri.EscapeDataString(text)}"));

        var groups = json.RootElement.GetProperty("groups").EnumerateArray()
            .ToDictionary(group => group.GetProperty("name").GetString()!, group => group.GetProperty("result"));
        Assert.Equal([IntranetSearch.SearchName, IntranetSearch.DocumentsSearchName], groups.Keys);
        Assert.All(groups.Values, result => Assert.Equal("ok", result.GetProperty("status").GetString()));
        Assert.Equal(documents, groups[IntranetSearch.DocumentsSearchName].GetProperty("totalHits").GetInt32());
        Assert.Equal(0, groups[IntranetSearch.SearchName].GetProperty("totalHits").GetInt32());
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    /// <summary>
    /// Starts a host with the intranet's searches (<c>AddIntranetSearch</c>) over the pages and documents indexes its strategies wrote, with
    /// secured items indexed, mapped by <paramref name="map"/>. The visitor is a signed-in member with <paramref name="roles"/> when given,
    /// else anonymous.
    /// </summary>
    private static Task<SuiteSearchEndpointTests.Host> Start(RecordingLogger<SuiteSearchEndpoint> logger, string[]? roles = null, Action<WebApplication>? map = null) =>
        SuiteSearchEndpointTests.Host.Start(
            logger: logger,
            index: IntranetIndexingStrategy.IndexName,
            services: services =>
            {
                services.AddSingleton<ILuceneIndexManager>(new NamedIndexes(
                    (IntranetIndexingStrategy.IndexName, typeof(IntranetIndexingStrategy)), (DocumentsIndexingStrategy.IndexName, typeof(DocumentsIndexingStrategy))));
                services.AddSingleton<ILuceneSearchService>(new PerIndexSearch(new Dictionary<string, IndexSearcher>(StringComparer.OrdinalIgnoreCase)
                {
                    [IntranetIndexingStrategy.IndexName] = Pages(),
                    [DocumentsIndexingStrategy.IndexName] = Documents(),
                }));
                services.AddSingleton(Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }));
                services.AddTransient(_ => PagesStrategy());
                services.AddTransient(_ => DocumentsStrategy());
                if (roles is not null)
                {
                    var context = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "staff")], "Identity.Application")),
                        RequestServices = new ServiceCollection().BuildServiceProvider(),
                    };
                    services.AddSingleton<MemberRoleReader>(new StubMember(roles, context));
                    services.AddSingleton<IStartupFilter>(new SignedIn(context.User));
                }

                // The Suite's own query factory and index settings, as AddLuceneSuite registers them, with no field weights saved in the admin:
                // the searched fields come from the site's options only.
                services.AddSingleton<IndexSettingsProvider>(provider => new FixedIndexSettings(provider.GetRequiredService<IOptions<SuiteSearchOptions>>().Value));
                services.AddSingleton<ISearchQueryFactory>(provider => new DefaultSearchQueryFactory(
                    provider.GetRequiredService<IOptions<SuiteSearchOptions>>(), provider.GetRequiredService<IndexSettingsProvider>()));
                services.AddIntranetSearch();
            },
            map: map);

    /// <summary>Signs every request in as <paramref name="user"/>, as the intranet's cookie does.</summary>
    /// <param name="user">The member.</param>
    private sealed class SignedIn(ClaimsPrincipal user) : IStartupFilter
    {
        /// <inheritdoc/>
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.User = user;
                return following(context);
            });
            next(app);
        };
    }

    /// <summary>The intranet pages strategy as Kentico resolves it, with secured items indexed.</summary>
    private static IntranetIndexingStrategy PagesStrategy() =>
        new(null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }), NullLogger<IntranetIndexingStrategy>.Instance);

    /// <summary>The intranet documents strategy as Kentico resolves it, with secured items indexed; its file reader is never used here.</summary>
    private static DocumentsIndexingStrategy DocumentsStrategy() =>
        new(null!, null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }), TestAccess.Embeddings(null), NullLogger<DocumentsIndexingStrategy>.Instance);

    /// <summary>One public intranet page, written by the pages strategy.</summary>
    private static IndexSearcher Pages() => Searcher(writer =>
    {
        var page = new IntranetPage { Title = "Payroll calendar", Summary = "When salaries are paid.", Body = "<p>Paid monthly.</p>", SystemFields = new WebPageFields() };
        var item = new IndexEventWebPageItemModel(1, Guid.NewGuid(), "en", IntranetPage.CONTENT_TYPE_NAME, "payroll", false, 1, 1, "HeartwoodIntranet", "/payroll", 0);
        writer.AddDocument(PagesStrategy().Map(page, item));
    });

    /// <summary>
    /// The seed's two staff documents, written by the documents strategy with their files' text: the grievance procedure for the HRAdmin role
    /// and the safety checklist for any signed-in member. Each searched phrase is only in a file's text.
    /// </summary>
    private static IndexSearcher Documents() => Searcher(writer =>
    {
        (string Name, string Title, string Text, string[] Roles)[] documents =
        [
            ("GrievanceProcedure", "Grievance procedure", "If the meeting does not settle it, the case goes to a confidential mediation panel.", ["HRAdmin"]),
            ("WorkshopSafetyChecklist", "Workshop safety checklist", "Check the guard is fitted and the spindle lock is released.", []),
        ];
        foreach (var (name, title, text, roles) in documents)
        {
            var staffDocument = new StaffDocument
            {
                Title = title,
                Summary = "A staff document.",
                File = new ContentItemAsset { Url = $"~/getContentAsset/{Guid.NewGuid()}/{Guid.NewGuid()}/{name}.pdf" },
                SystemFields = new ContentItemFields { ContentItemIsSecured = true, ContentItemRequiredMemberRoleNames = roles },
            };
            var item = new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", StaffDocument.CONTENT_TYPE_NAME, name, true, 1, 1);
            // Without a generator nothing is awaited, so the task is complete.
            writer.AddDocument(DocumentsStrategy().Map(staffDocument, text, item, TestAccess.For(DocumentsIndexingStrategy.IndexName)).GetAwaiter().GetResult());
        }
    });

    /// <summary>An in-memory index filled by <paramref name="write"/>.</summary>
    private static IndexSearcher Searcher(Action<IndexWriter> write)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, SuiteDocumentWriterTests.Analyzer)))
        {
            write(writer);
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }
}
