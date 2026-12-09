using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Core;
using Lucene.Net.Analysis.En;
using Lucene.Net.Analysis.Miscellaneous;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Store;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Typos;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class DidYouMeanEngineTests
{
    private static readonly TypoSettings Typos = new(false, 4, 8, 0.5, 50);

    [Fact]
    public void ClosePopularSearch_IsProposed_TheMostSearchedWinning()
    {
        var candidates = Candidates(("running shoes", 120), ("running shorts", 40));

        Assert.Equal(new SuiteDidYouMean("running shoes", SuiteDidYouMeanSource.PopularSearch), Pick("runnig shoes", candidates));
    }

    [Fact]
    public void ACandidateNeedsTheSameNumberOfWords()
    {
        var candidates = Candidates(("running shoes", 120), ("running", 5));

        Assert.Equal("running", DidYouMeanEngine.FromCandidates("runnig", candidates, [], Typos));
        Assert.Null(DidYouMeanEngine.FromCandidates("runnig shoes trail", candidates, [], Typos));
    }

    [Theory]
    [InlineData("tee cup", null)] // 3 letters: shorter than the minimum word length, so it must match exactly
    [InlineData("cofe cup", "cafe cup")] // 4 letters: one edit
    [InlineData("cofee cupp", "coffee cup")] // a different word may differ in every word, each within its limit
    [InlineData("esprso cup", null)] // 6 letters: two edits are too many
    [InlineData("capuccinno cup", "cappuccino cup")] // 10 letters: two edits
    public void EachWordMayDifferByItsTypoEditLimit(string query, string? expected)
    {
        var candidates = Candidates(("tea cup", 10), ("cafe cup", 10), ("coffee cup", 10), ("espresso cup", 10), ("cappuccino cup", 10));

        Assert.Equal(expected, DidYouMeanEngine.FromCandidates(Key(query), candidates, [], Typos));
    }

    [Fact]
    public void TheTwoEditLengthComesFromTheSettings()
    {
        var candidates = Candidates(("cappuccino cup", 10));

        Assert.Null(DidYouMeanEngine.FromCandidates("capuccinno cup", candidates, [], Typos with { TwoEditMinLength = 11 }));
        Assert.Null(DidYouMeanEngine.FromCandidates("cofe cup", Candidates(("cafe cup", 10)), [], Typos with { MinWordLength = 5, TwoEditMinLength = 8 }));
    }

    [Fact]
    public void TiesGoToTheFirstTextInOrdinalOrder()
    {
        var candidates = Candidates(("running shoes", 50), ("runnin shoes", 50));

        Assert.Equal("runnin shoes", DidYouMeanEngine.FromCandidates("runnig shoes", candidates, [], Typos));
    }

    [Fact]
    public void ACandidateEqualToTheQuery_IsNeverProposed()
    {
        var candidates = Candidates(("Running Shoes", 120), ("runnin shoes", 5));

        // The query's key equals the most searched candidate's key: the visitor already searched it, so only a different text may be proposed.
        Assert.Equal("runnin shoes", DidYouMeanEngine.FromCandidates(Key("running  SHOES!"), candidates, [], Typos));
        Assert.Null(DidYouMeanEngine.FromCandidates("running shoes", Candidates(("running shoes", 120)), [], Typos));
    }

    [Fact]
    public void BlockedCandidates_AreSkipped_ForTheNextQualifyingOne()
    {
        var candidates = Candidates(("running shoes", 120), ("runnin shoes", 40));

        Assert.Equal("runnin shoes", DidYouMeanEngine.FromCandidates("runnig shoes", candidates, [new SuggestionBlock("running shoes", false)], Typos));
        Assert.Null(DidYouMeanEngine.FromCandidates("runnig shoes", candidates, [new SuggestionBlock("shoes", true)], Typos));
    }

    [Fact]
    public void WithoutAQualifyingCandidate_TheIndexTermsCorrectionIsUsed()
    {
        var calls = new List<string>();

        var result = DidYouMeanEngine.Pick("The runnig shoes,", Lists(("trail socks", 99)), Typos, typed =>
        {
            calls.Add(typed);
            return "The running shoes,";
        }, Always);

        Assert.Equal(new SuiteDidYouMean("The running shoes,", SuiteDidYouMeanSource.IndexTerms), result);

        // The correction gets the visitor's text exactly as typed.
        Assert.Equal(["The runnig shoes,"], calls);
    }

    [Fact]
    public void AQualifyingCandidate_WinsWithoutReadingTheIndex()
    {
        int calls = 0;

        var result = DidYouMeanEngine.Pick("runnig shoes", Lists(("running shoes", 120)), Typos, _ =>
        {
            calls++;
            return "running shoes";
        }, Always);

        Assert.Equal(SuiteDidYouMeanSource.PopularSearch, result?.Source);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(null)] // nothing corrected
    [InlineData("Runnig  SHOES")] // only case and spacing differ from the query
    [InlineData("running shoes")] // blocked
    public void NoIndexTermsCorrection_WhenNothingChangedOrItIsBlocked(string? corrected)
    {
        var lists = new SuggestionLists([], [new SuggestionBlock("running", true)]);

        Assert.Null(DidYouMeanEngine.Pick("runnig shoes", lists, Typos, _ => corrected, Always));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("?!")]
    public void BlankOrPunctuationText_GetsNothing_AndReadsNoIndex(string? text)
    {
        Assert.Null(DidYouMeanEngine.Pick(text, Lists(("running shoes", 120)), Typos, _ => throw new InvalidOperationException("index read"), _ => throw new InvalidOperationException("count")));
    }

    [Fact]
    public void APopularSearchThatFindsNoMore_GivesTheIndexWordsTheirTurn_CheckedTheSameWay()
    {
        var lists = Lists(("running shoes", 120));
        var checkedTexts = new List<string>();

        var indexWords = DidYouMeanEngine.Pick("runnig shoes", lists, Typos, _ => "running shoez", text =>
        {
            checkedTexts.Add(text);
            return text != "running shoes";
        });
        var neither = DidYouMeanEngine.Pick("runnig shoes", lists, Typos, _ => "running shoez", _ => false);

        Assert.Equal(new SuiteDidYouMean("running shoez", SuiteDidYouMeanSource.IndexTerms), indexWords);
        Assert.Equal(["running shoes", "running shoez"], checkedTexts);
        Assert.Null(neither);
    }

    [Fact]
    public void TheResultCheck_RunsOnlyForAPickedSuggestion()
    {
        int checks = 0;

        // Nothing picked from either source: blocked, unchanged or none.
        Assert.Null(DidYouMeanEngine.Pick("runnig shoes", new SuggestionLists([], [new SuggestionBlock("running", true)]), Typos, _ => "running shoes", _ => ++checks > 0));
        Assert.Null(DidYouMeanEngine.Pick("runnig shoes", Lists(), Typos, _ => "Runnig  SHOES", _ => ++checks > 0));
        Assert.Null(DidYouMeanEngine.Pick("runnig shoes", Lists(), Typos, _ => null, _ => ++checks > 0));
        Assert.Equal(0, checks);
    }

    [Fact]
    public void OnlyFieldsWhoseAnalyzerKeepsWordsAsTyped_AreEligibleForIndexTerms()
    {
        var english = new EnglishAnalyzer(LuceneVersion.LUCENE_48);
        var analyzer = new PerFieldAnalyzerWrapper(
            new StandardAnalyzer(LuceneVersion.LUCENE_48),
            new Dictionary<string, Analyzer> { ["Stemmed"] = english, ["Keyword"] = new KeywordAnalyzer() });

        Assert.Equal(["Title", "Body"], DidYouMeanEngine.LiteralFields(analyzer, ["Title", "Stemmed", "Body", "Keyword"]));
        Assert.Empty(DidYouMeanEngine.LiteralFields(english, ["Title"]));

        // Asked again, the cached answer is the same.
        Assert.Equal(["Title", "Body"], DidYouMeanEngine.LiteralFields(analyzer, ["Title", "Stemmed", "Body", "Keyword"]));
    }

    [Theory]
    [InlineData("runningshoes", "running shoes")] // split, exact
    [InlineData("runingshoes", "running shoes")] // split with one more edit
    [InlineData("note book", "notebook")] // join, exact
    [InlineData("notte book", "notebook")] // join with one more edit
    [InlineData("runningshoes cheep", "running shoes cheap")] // the other words still pair within their edit limits
    [InlineData("runningshoes boots", null)] // ... and "boots" pairs with no candidate word
    [InlineData("web site", null)] // join: "web" is shorter than the minimum word length
    [InlineData("website", null)] // split: same
    [InlineData("note, book", null)] // join across punctuation
    [InlineData("note -book", null)]
    [InlineData("note - book", null)] // a punctuation-only word between
    [InlineData("runningshoes trailsocks", null)] // two splits
    [InlineData("runningshoestrail", null)] // a three-part split
    public void PopularSearches_MatchOneSplitOrJoin(string query, string? expected)
    {
        var candidates = Candidates(("running shoes", 10), ("notebook", 10), ("running shoes cheap", 10), ("website", 10), ("web site", 10), ("running shoes trail socks", 10), ("running shoes trail", 1));

        Assert.Equal(expected, DidYouMeanEngine.FromCandidates(query, candidates, [], Typos));
    }

    [Fact]
    public void ASplitOrJoinCandidate_IsRankedLikeAnyOther()
    {
        var candidates = Candidates(("running shoes", 50), ("runningshoe", 80));

        Assert.Equal("runningshoe", DidYouMeanEngine.FromCandidates("runningshoes", candidates, [], Typos));
        Assert.Equal("running shoes", DidYouMeanEngine.FromCandidates("runningshoes", Candidates(("running shoes", 80), ("runningshoe", 50)), [], Typos));
    }

    [Fact]
    public void ThePartLengthComesFromTheSettings()
    {
        var candidates = Candidates(("web site", 10));

        Assert.Equal("web site", DidYouMeanEngine.FromCandidates("website", candidates, [], Typos with { MinWordLength = 3 }));
        Assert.Null(DidYouMeanEngine.FromCandidates("runningshoes", Candidates(("running shoes", 10)), [], Typos with { MinWordLength = 8, TwoEditMinLength = 9 }));
    }

    [Theory]
    [InlineData("runningshoes", "running shoes")]
    [InlineData("The Runningshoes!", "The running shoes!")] // edge punctuation and other words stay as typed
    [InlineData("note book", "notebook")]
    [InlineData("  (note\t book)  ", "  (notebook)  ")] // the whitespace between joined words goes, all other whitespace stays
    [InlineData("note book trial", "notebook trail")] // spelling corrections still apply to the other words
    [InlineData("runningshoes trial", "running shoes trail")]
    [InlineData("trial runningshoes", "trail running shoes")]
    [InlineData("runningshoes trailsocks", "running shoes trailsocks")] // one split per suggestion: the leftmost
    [InlineData("trailsocks note book", "trailsocks notebook")] // a join wins over an earlier split
    [InlineData("note, book", null)] // no join across punctuation
    [InlineData("note -book", null)]
    public void IndexTerms_SplitOrJoinOncePerSuggestion(string typed, string? expected)
    {
        var reader = Reader("running shoes", "trail socks", "notebook");

        Assert.Equal(expected, DidYouMeanEngine.FromIndexTerms(typed, typed, Settings, reader, StandardAnalyzer));
    }

    [Fact]
    public void PartsShorterThanTheMinimumWordLength_AreNeverJoinedOrSplit()
    {
        var joined = Reader("website");
        var parts = Reader("web", "site");

        Assert.Null(DidYouMeanEngine.FromIndexTerms("web site", "web site", Settings, joined, StandardAnalyzer));
        Assert.Null(DidYouMeanEngine.FromIndexTerms("website", "website", Settings, parts, StandardAnalyzer));

        // The minimum comes from the index's typo settings.
        var three = Settings with { Typos = Typos with { MinWordLength = 3 } };
        Assert.Equal("website", DidYouMeanEngine.FromIndexTerms("web site", "web site", three, joined, StandardAnalyzer));
        Assert.Equal("web site", DidYouMeanEngine.FromIndexTerms("website", "website", three, parts, StandardAnalyzer));
    }

    [Fact]
    public void TwoWordsThatAreBothIndexTerms_AreNotJoined()
    {
        Assert.Null(DidYouMeanEngine.FromIndexTerms("running shoes", "running shoes", Settings, Reader("running shoes", "runningshoes"), StandardAnalyzer));
        Assert.Equal("runningshoes", DidYouMeanEngine.FromIndexTerms("running shoes", "running shoes", Settings, Reader("running", "runningshoes"), StandardAnalyzer));
    }

    [Fact]
    public void AJoin_IsFoundBeforeSpellingCorrections()
    {
        // "note" is one edit from "nose", but "note book" is the index term "notebook".
        var reader = Reader("notebook", "nose", "nose", "nose");

        Assert.Equal("notebook", DidYouMeanEngine.FromIndexTerms("note book", "note book", Settings, reader, StandardAnalyzer));
        Assert.Equal("nose", DidYouMeanEngine.FromIndexTerms("note", "note", Settings, reader, StandardAnalyzer));
    }

    [Fact]
    public void AJoinNeedsTheWordsAdjacentAsTyped_NotAcrossARemovedStopword()
    {
        var reader = Reader("notebook");

        Assert.Null(DidYouMeanEngine.FromIndexTerms("note the book", "note book", Settings, reader, StandardAnalyzer));
        Assert.Equal("the notebook", DidYouMeanEngine.FromIndexTerms("the note book", "note book", Settings, reader, StandardAnalyzer));
    }

    [Fact]
    public void ASplitIsTriedOnlyWhenSpellingCorrectionFails()
    {
        // "runningshoes" is one edit from the index term "runningshoe", so it is corrected and never split.
        Assert.Equal("runningshoe", DidYouMeanEngine.FromIndexTerms("runningshoes", "runningshoes", Settings, Reader("running shoes", "runningshoe"), StandardAnalyzer));
    }

    [Fact]
    public void AStopwordIsNeverSplit()
    {
        Assert.Equal("runningshoes trail", DidYouMeanEngine.FromIndexTerms("runningshoes trial", "trial", Settings, Reader("running shoes", "trail"), StandardAnalyzer));
    }

    [Fact]
    public void OfSeveralSplitPoints_TheOneWhoseRarerPartIsInMostDocumentsWins_ThenTheEarlierOne()
    {
        // blue|bellstone: the rarer part is in 1 document; bluebell|stone: in 2.
        var favorsLater = Reader("blue", "blue", "blue", "bellstone", "bluebell", "bluebell", "stone", "stone");
        var tied = Reader("blue", "bellstone", "bluebell", "stone");

        Assert.Equal("bluebell stone", DidYouMeanEngine.FromIndexTerms("bluebellstone", "bluebellstone", Settings, favorsLater, StandardAnalyzer));
        Assert.Equal("blue bellstone", DidYouMeanEngine.FromIndexTerms("bluebellstone", "bluebellstone", Settings, tied, StandardAnalyzer));
    }

    [Fact]
    public void DocumentCountsAreSummedOverTheEligibleFields()
    {
        // In Title alone, "bellstone" is in 1 document and "bluebell|stone" (2 each) wins; Body adds two "bellstone" documents, so "blue|bellstone" (3 each) wins.
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, StandardAnalyzer)))
        {
            foreach (var (title, body) in new[] { ("blue", "bellstone"), ("blue", "bellstone"), ("blue", ""), ("bellstone", ""), ("bluebell stone", ""), ("bluebell stone", "") })
            {
                writer.AddDocument([new TextField("Title", title, Field.Store.NO), new TextField("Body", body, Field.Store.NO)]);
            }
        }

        var reader = DirectoryReader.Open(directory);
        var both = Settings with { FieldWeights = [new("Title", 1f), new("Body", 1f)] };

        Assert.Equal("bluebell stone", DidYouMeanEngine.FromIndexTerms("bluebellstone", "bluebellstone", Settings, reader, StandardAnalyzer));
        Assert.Equal("blue bellstone", DidYouMeanEngine.FromIndexTerms("bluebellstone", "bluebellstone", both, reader, StandardAnalyzer));
    }

    [Fact]
    public void OnlyTheFirstWordsTheTypoEngineLooksAtAreSplitOrJoined()
    {
        var reader = Reader("running shoes", "trail");
        string filler = string.Join(' ', Enumerable.Repeat("trail", TypoEngine.MaxWordsPerQuery - 1));

        Assert.Equal(filler + " running shoes", DidYouMeanEngine.FromIndexTerms(filler + " runningshoes", filler + " runningshoes", Settings, reader, StandardAnalyzer));
        Assert.Null(DidYouMeanEngine.FromIndexTerms(filler + " trail runningshoes", filler + " trail runningshoes", Settings, reader, StandardAnalyzer));
    }

    [Theory]
    [InlineData("runningshoes,", 0, 1, "running shoes", "running shoes,")]
    [InlineData("the  (note\t book)! x", 1, 2, "notebook", "the  (notebook)! x")]
    [InlineData("a b", 0, 2, "ab", "ab")]
    public void Apply_SplitsAndJoins_KeepingEdgePunctuationAndOtherWhitespace(string typed, int token, int count, string replacement, string expected)
    {
        Assert.Equal(expected, DidYouMeanEngine.Apply(typed, [new WordChange(token, count, replacement)]));
    }

    private static readonly Analyzer StandardAnalyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    private static readonly EffectiveIndexSettings Settings =
        EffectiveIndexSettings.Defaults(new SuiteSearchOptions(), "engine-test") with { FieldWeights = [new("Title", 1f)], Typos = Typos };

    private static DirectoryReader Reader(params string[] titles) => TestIndexes.Titles(titles);

    private static SuiteDidYouMean? Pick(string text, IReadOnlyList<SuggestionCandidate> candidates) =>
        DidYouMeanEngine.Pick(text, new SuggestionLists(candidates, []), Typos, _ => null, Always);

    /// <summary>A result check every suggestion passes.</summary>
    private static bool Always(string suggestion) => true;

    private static SuggestionLists Lists(params (string Text, long Searches)[] rows) => new(Candidates(rows), []);

    private static IReadOnlyList<SuggestionCandidate> Candidates(params (string Text, long Searches)[] rows) =>
        SuggestionEngine.Candidates(rows.Select(row => new SuggestionRow(row.Text, row.Searches, 0)), new SuiteSuggestionOptions());

    private static string Key(string text) => Synonyms.SynonymEngine.MatchKey(text);
}
