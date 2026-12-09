using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Core;
using Lucene.Net.Analysis.En;
using Lucene.Net.Analysis.Miscellaneous;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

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
        });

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
        });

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

        Assert.Null(DidYouMeanEngine.Pick("runnig shoes", lists, Typos, _ => corrected));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("?!")]
    public void BlankOrPunctuationText_GetsNothing_AndReadsNoIndex(string? text)
    {
        Assert.Null(DidYouMeanEngine.Pick(text, Lists(("running shoes", 120)), Typos, _ => throw new InvalidOperationException("index read")));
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

    private static SuiteDidYouMean? Pick(string text, IReadOnlyList<SuggestionCandidate> candidates) =>
        DidYouMeanEngine.Pick(text, new SuggestionLists(candidates, []), Typos, _ => null);

    private static SuggestionLists Lists(params (string Text, long Searches)[] rows) => new(Candidates(rows), []);

    private static IReadOnlyList<SuggestionCandidate> Candidates(params (string Text, long Searches)[] rows) =>
        SuggestionEngine.Candidates(rows.Select(row => new SuggestionRow(row.Text, row.Searches, 0)), new SuiteSuggestionOptions());

    private static string Key(string text) => Synonyms.SynonymEngine.MatchKey(text);
}
