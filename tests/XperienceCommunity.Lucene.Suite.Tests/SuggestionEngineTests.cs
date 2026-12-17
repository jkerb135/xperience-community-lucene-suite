using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SuggestionEngineTests
{
    private static readonly SuggestionBlock[] NoBlocks = [];

    private static IReadOnlyList<SuggestionCandidate> Candidates(params (string? Text, long Searches, long Zero)[] rows) =>
        SuggestionEngine.Candidates(rows.Select(row => new SuggestionRow(row.Text, row.Searches, row.Zero)), new SuiteSuggestionOptions());

    private static IReadOnlyList<string> Match(IReadOnlyList<SuggestionCandidate> candidates, string? input, int max = 8, params SuggestionBlock[] blocks) =>
        SuggestionEngine.Match([], candidates, blocks, input, 2, max);

    /// <summary>Matches with curated rows (text, enabled, sort order) before the candidates, minimum input length 2.</summary>
    private static IReadOnlyList<string> Merge(
        (string Text, bool Enabled, int SortOrder)[] curated, IReadOnlyList<SuggestionCandidate> candidates, string? input, int max = 8, params SuggestionBlock[] blocks) =>
        SuggestionEngine.Match(SuggestionEngine.Curated(curated.Select(row => new CuratedRow(row.Text, row.Enabled, row.SortOrder))), candidates, blocks, input, 2, max);

    [Fact]
    public void Candidates_DropBrowseOtherPlaceholdersRareAndMostlyEmptyTexts()
    {
        var candidates = Candidates(
            ("coffee", 10, 4),
            ("", 50, 0),
            (null, 50, 0),
            ("mail {email}", 20, 0),
            ("order {number}", 20, 0),
            ("rare", 4, 0),
            ("half empty", 10, 5),
            ("!!!", 10, 0));

        Assert.Equal(["coffee"], candidates.Select(c => c.Text));
    }

    [Fact]
    public void Candidates_MergeTextsWithOneMatchKey_UnderTheMostSearchedText_AndCapByMaxCandidates()
    {
        var options = new SuiteSuggestionOptions { MaxCandidates = 2 };
        var rows = new[] { new SuggestionRow("coffee!", 6, 0), new SuggestionRow("Coffee", 9, 0), new SuggestionRow("tea", 10, 0), new SuggestionRow("milk", 5, 0) };

        var candidates = SuggestionEngine.Candidates(rows, options);

        Assert.Equal([new SuggestionCandidate("Coffee", "coffee", 15), new SuggestionCandidate("tea", "tea", 10)], candidates);
    }

    [Fact]
    public void PrefixMatchesRankFirst_ThenLaterWordMatches_EachBySearchesThenText()
    {
        var candidates = Candidates(
            ("best coffee grinder", 50, 0),
            ("coffee grinder", 10, 0),
            ("coffee green", 10, 0),
            ("coffee great", 30, 0),
            ("cheap coffee grinders", 50, 0),
            ("grinder coffee", 99, 0),
            ("coffeegrinder", 99, 0));

        Assert.Equal(
            ["coffee great", "coffee green", "coffee grinder", "best coffee grinder", "cheap coffee grinders"],
            Match(candidates, "Coffee  GR"));
    }

    [Fact]
    public void LaterWordMatch_NeedsTheEarlierWordsWhole()
    {
        var candidates = Candidates(("best coffee grinder", 10, 0), ("decaf coffee", 10, 0), ("coffeehouse menu", 10, 0));

        Assert.Equal(["coffeehouse menu", "best coffee grinder", "decaf coffee"], Match(candidates, "coffee"));
        Assert.Equal(["best coffee grinder"], Match(candidates, "coffee g"));
        Assert.Empty(Match(candidates, "offee"));
    }

    [Fact]
    public void Diacritics_AndCase_FollowTheMatchKey()
    {
        var candidates = Candidates(("Crème brûlée", 10, 0), ("creme caramel", 10, 0));

        Assert.Equal(["Crème brûlée"], Match(candidates, "CRÈME"));
        Assert.Equal(["creme caramel"], Match(candidates, "creme"));
    }

    [Fact]
    public void ShortOrNullInput_MatchesNothing()
    {
        var candidates = Candidates(("coffee", 10, 0));

        Assert.Empty(Match(candidates, null));
        Assert.Empty(Match(candidates, "c"));
        Assert.Empty(Match(candidates, " c! "));
        Assert.Equal(["coffee"], Match(candidates, "co"));
        Assert.Equal(["coffee"], SuggestionEngine.Match([], candidates, NoBlocks, "c", 1, 8));
    }

    [Fact]
    public void ExactBlock_RemovesOnlyAnEqualKey()
    {
        var candidates = Candidates(("coffee", 30, 0), ("coffee grinder", 20, 0));

        Assert.Equal(["coffee grinder"], Match(candidates, "cof", blocks: new SuggestionBlock("coffee", false)));
    }

    [Fact]
    public void WordBlock_RemovesEveryCandidateWithTheWholeWord()
    {
        var candidates = Candidates(("acme grinder", 30, 0), ("grinder acme deal", 20, 0), ("grinder acmeco", 10, 0), ("grinder", 5, 0));

        Assert.Equal(["grinder acmeco", "grinder"], Match(candidates, "grin", blocks: new SuggestionBlock("acme", true)));
        Assert.Equal(["grinder acme deal", "grinder"], Match(candidates, "grin", blocks: [new SuggestionBlock("grinder acmeco", true), new SuggestionBlock("acme grinder", true)]));
    }

    [Fact]
    public void Ties_AreOrderedByText_AndMaxCapsTheResult()
    {
        var candidates = Candidates(("tea b", 5, 0), ("tea a", 5, 0), ("tea c", 5, 0));

        Assert.Equal(["tea a", "tea b"], Match(candidates, "tea", max: 2));
    }

    // Bug: curated texts come after popular ones, in the wrong order (ties by ordinal text), or a later-word match is missed; or the popular copy of a curated text
    // (other case or punctuation) shows a second time.
    [Fact]
    public void Curated_ComeFirstInTheirOrder_TiesByText_AndThePopularCopyOfTheirKeyIsLeftOut()
    {
        var candidates = Candidates(("coffee grinder", 90, 0), ("COFFEE BEANS!", 80, 0), ("best coffee", 70, 0));
        (string, bool, int)[] curated = [("Coffee mugs", true, 2), ("decaf coffee", true, 1), ("coffee beans", true, 2), ("tea", true, 0)];

        Assert.Equal(["decaf coffee", "Coffee mugs", "coffee beans", "coffee grinder", "best coffee"], Merge(curated, candidates, "coffee"));
    }

    // Bug: the blocklist loses to a curated text, by exact entry or by word.
    [Fact]
    public void Blocklist_WinsOverCurated_ByExactEntryAndByWord()
    {
        (string, bool, int)[] curated = [("coffee acme", true, 1), ("Coffee!", true, 2), ("coffee mugs", true, 3)];

        Assert.Equal(["coffee mugs"], Merge(curated, [], "cof", blocks: [new SuggestionBlock("acme", true), new SuggestionBlock("coffee", false)]));
    }

    // Bug: a disabled suggestion is offered, or it also hides its text's popular copy.
    [Fact]
    public void Disabled_IsNeverOffered_ButItsTextCanStillBePopular()
    {
        var candidates = Candidates(("coffee beans", 10, 0));

        Assert.Equal(["coffee beans"], Merge([("Coffee beans", false, 1)], candidates, "coffee"));
        Assert.Empty(Merge([("coffee mugs", false, 1)], [], "coffee"));
    }

    // Bug: maximum results or minimum input length apply to the popular part only; no candidates at all hides the curated list.
    [Fact]
    public void MaxResultsAndMinInputLength_ApplyToTheWholeList_AndNoCandidatesStillSuggestsCurated()
    {
        var candidates = Candidates(("coffee grinder", 90, 0));
        (string, bool, int)[] curated = [("coffee a", true, 1), ("coffee b", true, 2), ("coffee c", true, 3)];

        Assert.Equal(["coffee a", "coffee b"], Merge(curated, candidates, "coffee", max: 2));
        Assert.Empty(Merge(curated, candidates, "c"));
        Assert.Equal(["coffee a", "coffee b", "coffee c"], Merge(curated, [], "coffee"));
    }

    // Bug: one text stored for every language and for one language (or twice in other case) shows twice.
    [Fact]
    public void OneMatchKeyStoredTwice_IsOfferedOnce_AtItsFirstPlace()
    {
        (string, bool, int)[] curated = [("coffee mugs", true, 5), ("Coffee Mugs!", true, 1), ("coffee beans", true, 3)];

        Assert.Equal(["Coffee Mugs!", "coffee beans"], Merge(curated, [], "coffee"));
    }
}
