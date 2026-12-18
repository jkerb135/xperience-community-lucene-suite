using Heartwood.Features.Pages.LanguageSwitch;
using Heartwood.Features.Search.Synonyms;
using Heartwood.Indexing;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's British English store: its spelling synonyms and the language switch that keeps a search's text.</summary>
public sealed class HeartwoodBritishEnglishTests
{
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly string Index = HeartwoodMarket.UnitedKingdom.IndexName;

    // Bug: the seeded synonyms are stored on another index, in a form the Suite rejects, or without the pair, so a British English visitor who
    // types the US spelling misses the British text (or the other way round).
    [Theory]
    [InlineData("color", "A colour guide to bowl blanks")]
    [InlineData("colour", "A color guide to bowl blanks")]
    [InlineData("gray", "Grey heartwood")]
    [InlineData("centers", "18 inches between centres")]
    [InlineData("stabilize", "Stabilise cracks with thin CA")]
    public void OnTheBritishEnglishIndex_EitherSpellingFindsTheOther(string typed, string text)
    {
        var request = new SuiteSearchRequest { IndexName = Index, Query = typed, TrackAnalytics = false };
        var synonyms = BritishSpellingSynonymSeeder.Synonyms
            .Select((synonym, i) => SynonymSerializer.Parse(i + 1, synonym.IndexName, synonym.Kind, null, synonym.Terms).Definition!)
            // As the Suite reads them: only the synonyms of the searched index.
            .Where(definition => definition.IndexName == Index);

        var response = Service(new FixedSynonyms(synonyms)).SearchWithRules(request, executor => executor.Search(request, Analyzer, IndexOf(text)));

        Assert.Single(response.Hits);
        Assert.NotEmpty(response.AppliedSynonyms);
    }

    // Bug: switching language drops the search text, keeps another search's continuation, filters or page, or links to a path that does not
    // exist in the other language.
    [Theory]
    [InlineData("/search", "", "/en-GB", "bowl", "/en-GB/search?q=bowl")]
    [InlineData("/en-GB/search", "/en-GB", "", "bowl gouge", "/search?q=bowl%20gouge")]
    [InlineData("/de/journal", "/de", "/en-GB", null, "/en-GB/journal")]
    [InlineData("/", "", "/de", "", "/de")]
    [InlineData("/en-GB", "/en-GB", "", null, "/")]
    [InlineData("/design", "/de", "/en-GB", null, "/en-GB/design")]
    public void LanguageSwitch_MovesThePageToTheOtherPrefix_KeepingOnlyTheSearchText(string path, string currentPrefix, string targetPrefix, string? query, string expected) =>
        Assert.Equal(expected, LanguageSwitchViewComponent.Href(path, currentPrefix, targetPrefix, query));

    /// <summary>A search service with the given synonyms over the British English index's title field.</summary>
    private static SuiteSearchService Service(SynonymProvider synonyms)
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return new(null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options), new FixedRules([]), synonyms,
            FixedStopwords.None, FixedSuggestionLists.None, new Microsoft.AspNetCore.Http.HttpContextAccessor(), TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
    }

    /// <summary>An index of one document whose title is <paramref name="title"/>.</summary>
    private static IndexSearcher IndexOf(string title)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            writer.AddDocument(
            [
                new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
                new TextField("Title", title, Field.Store.YES),
            ]);
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }
}
