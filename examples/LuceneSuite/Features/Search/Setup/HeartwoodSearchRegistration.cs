using Anthropic;

using Kentico.Xperience.Lucene.Core;

using Heartwood.Features.Search.AbTesting;
using Heartwood.Features.Search.Rules;
using Heartwood.Features.Search.Segments;
using Heartwood.Features.Search.Synonyms;
using Heartwood.Indexing;
using Heartwood.Intranet.Search;
using Heartwood.Models;

using Lucene.Net.Util;

using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace Heartwood.Features.Search.Setup;

/// <summary>Registers Kentico Lucene, the Lucene Suite, the Suite widgets and the sample's index.</summary>
public static class HeartwoodSearchRegistration
{
    /// <summary>Name of the declared store search, which is also its source in Search reports.</summary>
    public const string StoreSearchName = "Store";

    /// <summary>Name of the declared store search over the British English pages' index, with prices in pounds.</summary>
    public const string BritishStoreSearchName = "Store en-GB";

    /// <summary>The declared store search of a page language: the British one on British English pages, the store search on every other.</summary>
    /// <param name="languageName">The page's language code name.</param>
    /// <returns>The declared search's name.</returns>
    public static string StoreSearchNameFor(string? languageName) =>
        HeartwoodMarket.For(languageName) == HeartwoodMarket.UnitedKingdom ? BritishStoreSearchName : StoreSearchName;

    /// <summary>Name of the declared search behind the product pages' related tools: the store search, showing only products.</summary>
    public const string RelatedToolsSearchName = "Related tools";

    /// <summary>Name of the related tools search over the British English pages' index.</summary>
    public const string BritishRelatedToolsSearchName = "Related tools en-GB";

    /// <summary>The related tools search of a page language: the British one on British English pages, the other on every other.</summary>
    /// <param name="languageName">The page's language code name.</param>
    /// <returns>The declared search's name.</returns>
    public static string RelatedToolsSearchNameFor(string? languageName) =>
        HeartwoodMarket.For(languageName) == HeartwoodMarket.UnitedKingdom ? BritishRelatedToolsSearchName : RelatedToolsSearchName;

    /// <summary>
    /// Adds search services, <see cref="HeartwoodSearchService"/>, the declared store search, the startup index seeder, the winter sale rule
    /// created in code and the demo A/B test; with <c>Heartwood:Ollama:Enabled</c> on, also the <see cref="OllamaEmbeddingGenerator"/> and the
    /// <see cref="OllamaChatClient"/>; with <c>Heartwood:Anthropic:Enabled</c> on, a Claude chat client in place of the Ollama one.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <param name="configuration">Configuration holding the <c>CMSLuceneSearch</c>, <c>LuceneSuite</c>, <c>Heartwood:Ollama</c> and <c>Heartwood:Anthropic</c> sections.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddHeartwoodSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddKenticoLucene(builder => builder
                // Writes both store indexes: English and German pages in dollars, British English pages in pounds.
                .RegisterStrategy<HeartwoodIndexingStrategy>(HeartwoodIndexingStrategy.StrategyName)
                // The intranet example's indexes: pages and documents published in this admin are indexed here as well as in the intranet's own copies.
                .RegisterStrategy<IntranetIndexingStrategy>(IntranetIndexingStrategy.StrategyName)
                .RegisterStrategy<DocumentsIndexingStrategy>(DocumentsIndexingStrategy.StrategyName)
                .SetAnalyzerLuceneVersion(LuceneVersion.LUCENE_48),
            configuration);

        // Both markets' indexes hold the same kind of document, so they search the same fields.
        services.AddLuceneSuite(options =>
        {
            foreach (string index in new[] { HeartwoodIndexingStrategy.IndexName, HeartwoodMarket.BritishIndexName })
            {
                options.SearchFields[index] = new()
                {
                    [HeartwoodIndexingStrategy.TitleField] = 3f,
                    [HeartwoodIndexingStrategy.BodyField] = 1f
                };
            }
        });

        services.AddLuceneSuiteSearchService<HeartwoodSearchService>();

        // Embeddings from a local Ollama, so documents are found by meaning too: the strategy writes one per document, and searches of an
        // index (or A/B test variant) set to the Hybrid ranking method embed the query. Off by default; the site works the same without it.
        if (configuration.GetValue<bool>("Heartwood:Ollama:Enabled"))
        {
            var baseUrl = new Uri(configuration["Heartwood:Ollama:BaseUrl"] ?? "http://localhost:11434/");
            string model = configuration["Heartwood:Ollama:Model"] ?? "nomic-embed-text";
            services.AddHttpClient("Ollama", client => client.BaseAddress = baseUrl)
                .AddTypedClient<IEmbeddingGenerator<string, Embedding<float>>>(client => new OllamaEmbeddingGenerator(client, model));

            // The chat model for natural-language filters, AI review and relevance drafts; each index turns those on in its settings. The Suite's
            // LuceneSuite:Chat timeouts cancel a call, so the HTTP client sets none of its own. Claude, when turned on below, answers instead.
            if (!configuration.GetValue<bool>("Heartwood:Anthropic:Enabled"))
            {
                string chatModel = configuration["Heartwood:Ollama:ChatModel"] ?? "qwen2.5:7b";
                services.AddHttpClient("OllamaChat", client =>
                    {
                        client.BaseAddress = baseUrl;
                        client.Timeout = Timeout.InfiniteTimeSpan;
                    })
                    .AddTypedClient<IChatClient>(client => new OllamaChatClient(client, chatModel));
            }
        }

        // The chat features from Claude through the Anthropic API; embeddings stay with Ollama, as Anthropic offers none. The API key comes from
        // Heartwood:Anthropic:ApiKey (user secrets in Development), else the SDK reads the ANTHROPIC_API_KEY environment variable. Masked search
        // text and public page text leave the site for Anthropic's servers.
        if (configuration.GetValue<bool>("Heartwood:Anthropic:Enabled"))
        {
            string claudeModel = configuration["Heartwood:Anthropic:Model"] ?? "claude-haiku-5-5";
            string? apiKey = configuration["Heartwood:Anthropic:ApiKey"];
            services.AddSingleton<IChatClient>(_ =>
            {
                var client = string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
                return new LowEffortChatClient(client.AsIChatClient(claudeModel));
            });
        }

        // AddLuceneSuiteWidgets requires AddLuceneSuite first.
        services.AddLuceneSuiteWidgets(options =>
        {
            // Each language's search box suggests from its own index's searches.
            options.SuggestionIndexes = [HeartwoodIndexingStrategy.IndexName, HeartwoodMarket.BritishIndexName];
            // Twelve fills whole rows of the three- and four-column result grids.
            options.PageSize = 12;
            // The layout loads the widgets' scripts and styles once (lucene-suite-styles and lucene-suite-scripts), so the widgets print none.
            options.AssetsInLayout = true;
            // The sort control submits on change (the tag-helpers page shows it); this fails WCAG 3.2.2 for keyboard users, which the
            // example accepts to show the option.
            options.SortSubmitsOnChange = true;
        });

        // The store search, declared once by name: /api/search maps it for the JavaScript page, the other interfaces render it on the
        // server, and Search reports record all of them under "Store". Rule custom data (the banner) is sent to browsers because Heartwood's rules
        // hold only visitor-facing text. Product and journal hits render with Heartwood's hit templates; the summary field is what a hit of any
        // other type, without a projector, shows in the shipped template.
        services.AddLuceneSuiteSearch(StoreSearchName, HeartwoodSearches.Store, StoreOptions);

        // The British English store search: the en-GB search page's template names it, and the HeartwoodUK index's reports record it as "Store en-GB".
        services.AddLuceneSuiteSearch(BritishStoreSearchName, HeartwoodSearches.StoreBritish, StoreOptions);

        // Related tools on product pages: each market's store search limited to products, so an article is never offered as a tool.
        services.AddLuceneSuiteSearch(RelatedToolsSearchName, HeartwoodSearches.Store, RelatedToolsOptions);
        services.AddLuceneSuiteSearch(BritishRelatedToolsSearchName, HeartwoodSearches.StoreBritish, RelatedToolsOptions);

        services.AddHostedService<HeartwoodIndexSeeder>();

        // The British English index's spelling synonyms (colour and color, …), created once like the rules below.
        services.AddHostedService<BritishSpellingSynonymSeeder>();

        // Hosted services start in order, so the index the rule needs exists by the time the rule is created.
        services.AddHostedService<WinterSaleRuleSeeder>();

        // Development only: a stopped A/B test with sample results, so its Results page has data to show.
        services.AddHostedService<DemoTestSeeder>();

        // Development only: report segments with sample history, and a member role with a rule for the query tester's Assume visitor.
        services.AddHostedService<DemoSegmentSeeder>();
        services.AddHostedService<WoodturnersRuleSeeder>();

        return services;
    }

    /// <summary>The related tools searches' settings: the store's, showing only product pages.</summary>
    /// <param name="o">The search's settings.</param>
    private static void RelatedToolsOptions(SuiteSearchEndpointOptions o)
    {
        StoreOptions(o);
        o.ShowOnly("ContentTypeName", ProductPage.CONTENT_TYPE_NAME);
    }

    /// <summary>The settings both markets' store searches share.</summary>
    /// <param name="o">The search's settings.</param>
    private static void StoreOptions(SuiteSearchEndpointOptions o)
    {
        o.PageSize = 12;
        o.IncludeRuleData = true;
        o.SummaryField = nameof(HeartwoodDocument.Summary);
    }
}
