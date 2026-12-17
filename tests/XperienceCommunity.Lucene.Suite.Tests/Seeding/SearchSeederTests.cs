using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Store;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Seeder;

namespace XperienceCommunity.Lucene.Suite.Tests.Seeding;

public sealed class SearchSeederTests
{
    private static readonly DateOnly From = new(2030, 3, 4);
    private static readonly DateOnly To = From.AddDays(59);
    private static readonly SuiteAnalyticsOptions Options = new();

    [Fact]
    public void SameSeed_GivesIdenticalKpis()
    {
        var first = Kpis(seed: 11);
        var second = Kpis(seed: 11);

        Assert.Equal(first.Select(Format), second.Select(Format));
        Assert.NotEqual(first.Select(Format), Kpis(seed: 12).Select(Format));
    }

    [Fact]
    public void RolledSearchesPerDay_EqualTheGeneratedLogicalSearches()
    {
        var traffic = Generate(seed: 3);
        var kpis = SearchSeeder.Roll(traffic, "seed", Options).Kpis;

        foreach (var (day, count) in traffic.LogicalSearches)
        {
            Assert.Equal(count, kpis.Where(kpi => kpi.Day == day).Sum(kpi => kpi.Searches));
        }
    }

    [Fact]
    public void Traffic_LooksLikeASite()
    {
        var traffic = Generate(seed: 5);
        var kpis = SearchSeeder.Roll(traffic, "seed", Options).Kpis;
        double searches = kpis.Sum(kpi => kpi.Searches);

        double noResults = kpis.Sum(kpi => kpi.ZeroResultSearches) / searches;
        Assert.InRange(noResults, 0.05, 0.25);
        Assert.InRange(kpis.Sum(kpi => kpi.ClickedSearches) / searches, 0.15, 0.45);
        Assert.True(kpis.Sum(kpi => kpi.Conversions) > 0);
        Assert.True(kpis.Sum(kpi => kpi.SessionCount) > 0);
        // 2030-03-04 is a Monday.
        Assert.True(traffic.LogicalSearches[From] > traffic.LogicalSearches[From.AddDays(5)]);
    }

    [Fact]
    public void Typos_ShowDidYouMean_AndSomeAreFollowed()
    {
        var kpis = SearchSeeder.Roll(Generate(seed: 5), "seed", Options).Kpis;
        int shown = kpis.Sum(kpi => kpi.DidYouMeanShownSearches);
        int accepted = kpis.Sum(kpi => kpi.DidYouMeanAcceptedSearches);
        int helped = kpis.Sum(kpi => kpi.DidYouMeanHelpedSearches);

        Assert.InRange(accepted, shown / 5, shown * 3 / 4);
        Assert.InRange(helped, 1, accepted);
        Assert.InRange(kpis.Sum(kpi => kpi.DidYouMeanPopularShownSearches), 1, shown - 1);
        Assert.All(kpis.Where(kpi => kpi.DidYouMeanShownSearches > 0), kpi => Assert.NotNull(kpi.DidYouMeanText));
    }

    [Fact]
    public void Clicks_StayOnTheReturnedPage_AndNeverFollowZeroResults()
    {
        var traffic = Generate(seed: 9);
        var rows = traffic.Searches.ToDictionary(row => (row.SearchId, row.Sequence));

        Assert.NotEmpty(traffic.Interactions);
        foreach (var click in traffic.Interactions.Where(i => i.Type == SearchInteractionType.Click))
        {
            var row = rows[(click.SearchId, click.Sequence)];
            Assert.InRange(click.Position!.Value, ((row.Page - 1) * row.PageSize) + 1, Math.Min(row.Page * row.PageSize, row.ResultCount!.Value));
        }
    }

    [Fact]
    public void LongTail_SomeQueriesSurface_OthersStayBelowTheThreshold()
    {
        var byText = SearchSeeder.Roll(Generate(seed: 1), "seed", Options).Kpis
            .Where(kpi => kpi.QueryText.Length > 0)
            .GroupBy(kpi => kpi.QueryText)
            .Select(group => (Searches: group.Sum(kpi => kpi.Searches), Days: group.Count()))
            .ToList();
        var surfacing = Options.Surfacing;

        Assert.Contains(byText, q => q.Searches >= surfacing.MinSearches && q.Days >= surfacing.MinDistinctDays);
        Assert.Contains(byText, q => q.Searches < surfacing.MinSearches || q.Days < surfacing.MinDistinctDays);
    }

    [Fact]
    public void BuiltInVocabulary_MatchesCaseInsensitively_AndNormalizesTexts()
    {
        var vocabulary = SeedVocabulary.BuiltIn();

        Assert.Equal(vocabulary.Match("espresso"), vocabulary.Match("  ESPRESSO "));
        Assert.Equal(2, vocabulary.Match("espresso").Count);
        Assert.Empty(vocabulary.Match("pizza delivery"));
        Assert.All(vocabulary.Texts, text => Assert.Equal(SeedVocabulary.Normalize(text), text));
        Assert.Equal("a b", SeedVocabulary.Normalize(" A \t B  "));
    }

    [Fact]
    public void FromIndex_ReadsTheNewestGeneration_SkippingTaxonomyFolders()
    {
        string root = Path.Combine(Path.GetTempPath(), $"seed-index-{Guid.NewGuid():N}");
        var plunger = Guid.NewGuid();
        try
        {
            WriteIndex(Path.Combine(root, "i-g0000001-p_True"), (Guid.NewGuid(), "Old generation"));
            WriteIndex(Path.Combine(root, "i-g0000002-p_True"), (plunger, "Coffee Plunger"), (plunger, "Cafetera de émbolo"), (Guid.NewGuid(), "Burr Grinder"));
            System.IO.Directory.CreateDirectory(Path.Combine(root, "i-g0000003-p_True_taxonomy"));

            var vocabulary = SeedVocabulary.FromIndex(root, "Title");

            Assert.Equal(3, vocabulary.DocumentCount);
            Assert.Equal([plunger], vocabulary.Match("PLUNGER"));
            Assert.Contains("coffee plunger", vocabulary.Texts);
            Assert.Contains("grinder", vocabulary.Texts);
            Assert.DoesNotContain("old generation", vocabulary.Texts);
        }
        finally
        {
            System.IO.Directory.Delete(root, recursive: true);
        }
    }

    // Suggestions on an index with several languages offer only searches recorded in a language, so seeded rows without one would feed none.
    [Fact]
    public void OnAnIndexWithSeveralLanguages_EverySeededSearchCarriesTheLanguageOfItsDocument_AndWithOneLanguageNone()
    {
        string root = Path.Combine(Path.GetTempPath(), $"seed-index-{Guid.NewGuid():N}");
        var chisel = Guid.NewGuid();
        try
        {
            WriteIndex(Path.Combine(root, "i-g0000001-p_True"), (chisel, "Oak chisel", "en"), (chisel, "Eichenmeissel", "de"), (Guid.NewGuid(), "Bowl gouge", "en"));
            var vocabulary = SeedVocabulary.FromIndex(root, "Title");

            var several = SearchSeeder.Roll(SearchSeeder.Generate(vocabulary, From, To, 120, 4, Options, ["en", "de"]), "seed", Options).Kpis;
            var one = SearchSeeder.Roll(SearchSeeder.Generate(vocabulary, From, To, 120, 4, Options, ["en"]), "seed", Options).Kpis;

            Assert.All(several, kpi => Assert.Contains(kpi.LanguageName, (string?[])["en", "de"]));
            Assert.All(several.Where(kpi => kpi.QueryText == "eichenmeissel"), kpi => Assert.Equal("de", kpi.LanguageName));
            Assert.Contains(several, kpi => kpi.QueryText == "eichenmeissel");
            Assert.All(several.Where(kpi => kpi.QueryText == "bowl gouge"), kpi => Assert.Equal("en", kpi.LanguageName));
            Assert.All(one, kpi => Assert.Null(kpi.LanguageName));
            // Only the language changes: the same searches are seeded either way.
            Assert.Equal(one.Sum(kpi => kpi.Searches), several.Sum(kpi => kpi.Searches));
            // Off-topic searches come from no document and mostly find nothing; they fall in both languages, so either language's report has them.
            Assert.Equal(["de", "en"], several.Where(kpi => SearchSeeder.OffTopic.Contains(kpi.QueryText) && kpi.Searches > 0).Select(kpi => kpi.LanguageName).Distinct().Order());
        }
        finally
        {
            System.IO.Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("Title", " ")]
    [InlineData("Headline", "Bowl gouge")]
    public void FromIndex_WithoutTitledDocuments_IsRefused(string titleField, string title)
    {
        string root = Path.Combine(Path.GetTempPath(), $"seed-index-{Guid.NewGuid():N}");
        try
        {
            WriteIndex(Path.Combine(root, "i-g0000001-p_True"), (Guid.NewGuid(), title));

            Assert.Throws<InvalidOperationException>(() => SeedVocabulary.FromIndex(root, titleField));
        }
        finally
        {
            System.IO.Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Confirm_RequiresTheTargetDatabaseName()
    {
        const string connection = "Data Source=localhost;Initial Catalog=demo_db;Integrated Security=True";

        Assert.Throws<InvalidOperationException>(() => SearchSeeder.Confirm(connection, null));
        Assert.Throws<InvalidOperationException>(() => SearchSeeder.Confirm(connection, "DEMO_DB"));
        SearchSeeder.Confirm(connection, "demo_db");
    }

    private static void WriteIndex(string folder, params (Guid ItemGuid, string Title)[] documents) =>
        WriteIndex(folder, documents.Select(document => (document.ItemGuid, document.Title, (string?)null)).ToArray());

    /// <summary>Writes one document per entry with its ItemGuid, stored title and, when given, its language as Kentico indexes it.</summary>
    private static void WriteIndex(string folder, params (Guid ItemGuid, string Title, string? Language)[] documents)
    {
        using var directory = FSDirectory.Open(folder);
        using var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48)));
        foreach (var (itemGuid, title, language) in documents)
        {
            var document = new Document
            {
                new StringField(BaseDocumentProperties.ITEM_GUID, itemGuid.ToString(), Field.Store.YES),
                new TextField("Title", title, Field.Store.YES),
            };
            if (language is not null)
            {
                document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, language, Field.Store.YES));
            }

            writer.AddDocument(document);
        }

        writer.Commit();
    }

    private static SeedTraffic Generate(int seed) => SearchSeeder.Generate(SeedVocabulary.BuiltIn(), From, To, 120, seed, Options);

    [Fact]
    public void CommandLine_ReadsBareSwitchesAndValuedOptionsInAnyOrder()
    {
        var options = SeedCommand.Parse(["--heartwood-example", "--days", "90", "--clear", "2030-01-01..2030-01-31", "--help"]);

        Assert.Equal("true", options["heartwood-example"]);
        Assert.Equal("90", options["days"]);
        Assert.Equal("2030-01-01..2030-01-31", options["clear"]);
        Assert.Equal("true", options["help"]);
    }

    private static IReadOnlyList<Analytics.Rollup.DailyKpi> Kpis(int seed) => SearchSeeder.Roll(Generate(seed), "seed", Options).Kpis;

    private static string Format(Analytics.Rollup.DailyKpi kpi) =>
        $"{kpi.Day}|{kpi.QueryText}|{kpi.Searches}|{kpi.ZeroResultSearches}|{kpi.ClickedSearches}|{kpi.Clicks}|{kpi.ClickPositionSum}|{kpi.Conversions}|{kpi.SessionCount}|{string.Join(',', kpi.LatencyBuckets)}";
}
