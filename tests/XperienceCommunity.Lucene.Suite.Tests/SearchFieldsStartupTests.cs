using Lucene.Net.Analysis;
using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Declared and mapped searches over an index the Suite's query factory has no searched fields for.</summary>
public sealed class SearchFieldsStartupTests
{
    private const string Bare = "bare";

    private static readonly SuiteSearchDefinition<SuiteDocumentWriterTests.ProductDocument> Definition = SuiteSearchDefinition<SuiteDocumentWriterTests.ProductDocument>.Create(Bare, _ => { });

    // Bug: a search over an index with no searched fields starts fine and then answers every request with "unavailable", logging only the
    // exception's type, so the site owner cannot tell what to configure.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SearchOverAnIndexWithoutSearchFields_FailsAtStartup_NamingTheIndexAndTheSetting(bool declared)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Start(declared, settings: null));

        string message = error is OptionsValidationException validation ? string.Join(" ", validation.Failures) : error.Message;
        Assert.Contains($"'{Bare}'", message);
        Assert.Contains($"LuceneSuite:SearchFields[\"{Bare}\"]", message);
    }

    // Bug: the startup check rejects an index whose fields are saved in the admin's Index settings, or a site whose own query factory picks
    // the fields itself.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task FieldsFromIndexSettings_OrTheSitesOwnQueryFactory_LetItStart(bool fieldsInTheAdmin, bool ownFactory)
    {
        var withFields = new SuiteSearchOptions();
        withFields.SearchFields[Bare] = new() { ["Title"] = 1f };

        await using var host = await Start(declared: true, fieldsInTheAdmin ? EffectiveIndexSettings.Defaults(withFields, Bare) : null, ownFactory);

        Assert.NotNull(host);
    }

    /// <summary>
    /// Starts a host whose Suite query factory reads <paramref name="settings"/> as the admin's Index settings of every index (none saved when
    /// null) and has no <c>LuceneSuite:SearchFields</c> for <see cref="Bare"/>, with a search over <see cref="Bare"/> declared or mapped.
    /// </summary>
    private static Task<SuiteSearchEndpointTests.Host> Start(bool declared, EffectiveIndexSettings? settings, bool ownFactory = false) =>
        SuiteSearchEndpointTests.Host.Start(
            services: services =>
            {
                services.AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(new SuiteSearchOptions(), settings));
                services.AddSingleton<ISearchQueryFactory>(provider => ownFactory
                    ? new EverythingFactory()
                    : new DefaultSearchQueryFactory(provider.GetRequiredService<IOptions<SuiteSearchOptions>>(), provider.GetRequiredService<IndexSettingsProvider>()));
                if (declared)
                {
                    services.AddLuceneSuiteSearch("Bare", Definition);
                }
            },
            map: app =>
            {
                if (!declared)
                {
                    app.MapLuceneSuiteSearch("/api/bare", Definition);
                }
            });

    /// <summary>A site's own query factory: matches every document, whatever the fields.</summary>
    private sealed class EverythingFactory : ISearchQueryFactory
    {
        public Query Create(string indexName, string queryText, Analyzer analyzer) => new MatchAllDocsQuery();
    }
}
