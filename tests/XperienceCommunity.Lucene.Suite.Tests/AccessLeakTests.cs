using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.MemberAccessSearchTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Typo corrections, Did you mean and suggestions reveal no word or search that only documents hidden from the visitor answer.</summary>
public sealed class AccessLeakTests
{
    private const string IndexName = MemberAccessSearchTests.Index;

    // "quarterly", "lodger" and "invoice" are only in the Billing document; "ledger" and "annual" are public.
    private static readonly AccessEntry[] Documents =
    [
        new("public", SuiteAccess.Public, "annual report ledger"),
        new("members", SuiteAccess.Members, "annual report"),
        new("hr", SuiteAccess.Roles(["HR"]), "salary review"),
        new("billing", SuiteAccess.Roles(["Billing"]), "invoice lodger quarterly"),
    ];

    private static readonly IndexParts Indexed = Build(Documents);
    private static readonly IndexParts WithoutAccess = Build(Documents, writeAccess: false);

    public static TheoryData<string?, string[], bool> Visitors => new()
    {
        { null, [], false },
        { "jane", ["HR"], false },
        { "jane", ["Billing"], true },
    };

    // Bug: a typo is corrected to a word only a role's documents contain, telling anyone that word exists.
    [Theory]
    [MemberData(nameof(Visitors))]
    public async Task TypoCorrection_UsesOnlyWordsOfDocumentsTheVisitorMaySee(string? member, string[] roles, bool seesBilling)
    {
        var response = await Typos(member, roles).SearchAsync(Request("quartrly"));

        Assert.Equal(seesBilling ? [new SuiteAppliedCorrection("quartrly", "quarterly")] : [], response.AppliedCorrections);
    }

    // Bug: a word only hidden documents contain counts as spelled right, so the visitor's typo is left alone and the word's existence shows.
    [Fact]
    public async Task AWordOnlyHiddenDocumentsContain_IsCorrectedLikeAnyMisspelling()
    {
        Assert.Equal([new SuiteAppliedCorrection("lodger", "ledger")], (await Typos(null, []).SearchAsync(Request("lodger"))).AppliedCorrections);
        Assert.Empty((await Typos("jane", ["Billing"]).SearchAsync(Request("lodger"))).AppliedCorrections);
    }

    // Bug: with a host query factory and no saved field weights, the per-word check has no fields to look in and lets every word through, so a
    // hidden word rides along with a visible one again.
    [Fact]
    public async Task Suggestions_WithAHostQueryFactoryAndNoFieldWeights_StillDropAHiddenWord()
    {
        var lists = new SuggestionLists([Candidate("annual quarterly", 10), Candidate("annual ledger", 5)], []);

        var anonymous = await SuggestionsFor(null, [], Indexed, lists, options: new SuiteSearchOptions(), queryFactory: new TitleQueries()).SuggestAsync(IndexName, "annu");
        var billing = await SuggestionsFor("jane", ["Billing"], Indexed, lists, options: new SuiteSearchOptions(), queryFactory: new TitleQueries()).SuggestAsync(IndexName, "annu");

        Assert.Equal(["annual ledger"], anonymous);
        Assert.Equal(["annual quarterly", "annual ledger"], billing);
    }

    // Bug: on an index without the access field, a host's AccessFilter hides documents from the results, but typo correction still treats
    // their words as spelled right and corrects to them.
    [Fact]
    public async Task HostAccessFilterAlone_LimitsCorrections_OnAnIndexWithoutTheAccessField()
    {
        var options = Options();
        options.Typos.Enabled = true;
        var service = Service(null, [], searching: request => request with { AccessFilter = new TermQuery(new Term("Name", "public")) },
            index: WithoutAccess, securedItems: false, options: options);

        Assert.Empty((await service.SearchAsync(Request("quartrly"))).AppliedCorrections);
        Assert.Equal([new SuiteAppliedCorrection("lodger", "ledger")], (await service.SearchAsync(Request("lodger"))).AppliedCorrections);
    }

    // Bug: Did you mean asked on its own (the did-you-mean endpoint) proposes a word only hidden documents contain, riding along with a visible one.
    [Fact]
    public async Task StandaloneDidYouMean_ProposesOnlyWordsTheVisitorMaySee()
    {
        var anonymous = await SuggestionsFor(null, [], Indexed, SuggestionLists.Empty).DidYouMeanAsync(IndexName, "anual quartrly");
        var billing = await SuggestionsFor("jane", ["Billing"], Indexed, SuggestionLists.Empty).DidYouMeanAsync(IndexName, "anual quartrly");

        Assert.Equal("annual quartrly", anonymous?.Text);
        Assert.Equal("annual quarterly", billing?.Text);
    }

    // Bug: a past search changing two words is offered because its visible word finds more, though its other word is only in hidden documents.
    [Fact]
    public async Task InSearchDidYouMean_DropsAPastSearchWhoseChangedWordIsHidden()
    {
        var lists = new SuggestionLists([Candidate("annual quarterly", 10)], []);
        var request = Request("anual quartrly") with { ApplyTypoTolerance = false };

        var anonymous = (await Service(null, [], index: Indexed, lists: lists).SearchAsync(request)).DidYouMean;
        var billing = (await Service("jane", ["Billing"], index: Indexed, lists: lists).SearchAsync(request)).DidYouMean;

        Assert.Equal(new SuiteDidYouMean("annual quartrly", SuiteDidYouMeanSource.IndexTerms), anonymous);
        Assert.Equal(new SuiteDidYouMean("annual quarterly", SuiteDidYouMeanSource.PopularSearch), billing);
    }

    // Bug: suggestions offer a search (logged or curated) that only a role's documents answer to visitors outside the role, or an index built
    // before the access field loses its suggestions while secured items are off.
    [Fact]
    public async Task Suggestions_OfferOnlySearchesThatFindSomethingTheVisitorMaySee()
    {
        var lists = new SuggestionLists([Candidate("quarterly invoice", 10), Candidate("annual report", 5)], []);
        CuratedSuggestion[] curated = [new("invoice lodger", SynonymEngine.MatchKey("invoice lodger")), new("salary review", SynonymEngine.MatchKey("salary review"))];

        Assert.Empty(await SuggestionsFor(null, [], Indexed, lists).SuggestAsync(IndexName, "quar"));
        Assert.Equal(["quarterly invoice"], await SuggestionsFor("jane", ["Billing"], Indexed, lists).SuggestAsync(IndexName, "quar"));
        Assert.Empty(await SuggestionsFor("jane", ["HR"], Indexed, lists, curated).SuggestAsync(IndexName, "invo"));
        Assert.Equal(["salary review"], await SuggestionsFor("jane", ["HR"], Indexed, lists, curated).SuggestAsync(IndexName, "sal"));
        Assert.Equal(["annual report"], await SuggestionsFor(null, [], Indexed, lists).SuggestAsync(IndexName, "annu"));
        Assert.Equal(["quarterly invoice"], await SuggestionsFor(null, [], WithoutAccess, lists, securedItems: false).SuggestAsync(IndexName, "quar"));
    }

    // Bug: a past search mixing a public word and a word only a role's documents hold is offered to everyone, because the public word alone
    // makes the search find something visible.
    [Fact]
    public async Task Suggestions_DropASearchWithAWordOnlyHiddenDocumentsHold()
    {
        var lists = new SuggestionLists([Candidate("annual quarterly", 10), Candidate("annual ledger", 5)], []);

        Assert.Equal(["annual ledger"], await SuggestionsFor(null, [], Indexed, lists).SuggestAsync(IndexName, "annu"));
        Assert.Equal(["annual quarterly", "annual ledger"], await SuggestionsFor("jane", ["Billing"], Indexed, lists).SuggestAsync(IndexName, "annu"));
    }

    // Bug: of two visible corrections (typo or Did you mean), the one common in hidden documents wins, hinting at how often secured content uses it.
    [Fact]
    public async Task Corrections_PreferTheWordInMoreDocumentsTheVisitorMaySee()
    {
        // "book" is in more documents overall, "boat" in more documents an anonymous visitor may see.
        var index = Build([
            new("boat-1", SuiteAccess.Public, "boat"),
            new("boat-2", SuiteAccess.Public, "boat"),
            new("book-1", SuiteAccess.Public, "book"),
            new("book-2", SuiteAccess.Roles(["Billing"]), "book"),
            new("book-3", SuiteAccess.Roles(["Billing"]), "book"),
            new("book-4", SuiteAccess.Roles(["Billing"]), "book"),
        ]);

        Assert.Equal([new SuiteAppliedCorrection("boak", "boat")], (await Typos(null, [], index).SearchAsync(Request("boak"))).AppliedCorrections);
        Assert.Equal([new SuiteAppliedCorrection("boak", "book")], (await Typos("jane", ["Billing"], index).SearchAsync(Request("boak"))).AppliedCorrections);
        Assert.Equal("boat", (await SuggestionsFor(null, [], index, SuggestionLists.Empty).DidYouMeanAsync(IndexName, "boak"))?.Text);
    }

    /// <summary>The search service with typo tolerance on, for a visitor signed in as <paramref name="member"/> (null: anonymous).</summary>
    private static SuiteSearchService Typos(string? member, string[] roles, IndexParts? index = null)
    {
        var options = Options();
        options.Typos.Enabled = true;
        return Service(member, roles, index: index ?? Indexed, options: options);
    }

    private static SuiteSearchRequest Request(string query) => new() { IndexName = IndexName, Query = query, TrackAnalytics = false };

    private static SuggestionCandidate Candidate(string text, long searches) => new(text, SynonymEngine.MatchKey(text), searches);

    /// <summary>A host query factory that searches the Title field on its own, without the Suite's field weights.</summary>
    private sealed class TitleQueries : ISearchQueryFactory
    {
        public Query Create(string indexName, string queryText, global::Lucene.Net.Analysis.Analyzer analyzer) =>
            new global::Lucene.Net.Util.QueryBuilder(analyzer).CreateBooleanQuery("Title", queryText) ?? new BooleanQuery();
    }
}
