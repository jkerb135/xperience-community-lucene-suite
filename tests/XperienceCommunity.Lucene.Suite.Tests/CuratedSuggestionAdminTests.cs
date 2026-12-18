using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class CuratedSuggestionAdminTests
{
    // Bug: the listing calls a suggestion Active although visitors never get it.
    [Theory]
    [InlineData(true, false, 1, "Active")]
    [InlineData(true, false, 100, "Active")]
    [InlineData(false, false, 1, "Disabled")]
    [InlineData(false, true, 1, "Disabled")]
    [InlineData(true, true, 1, "Blocked")]
    [InlineData(true, false, 101, "Not offered (past 100)")]
    public void Status_SaysInWordsWhetherVisitorsGetTheSuggestion(bool enabled, bool blocked, int position, string status) =>
        Assert.Equal(status, CuratedSuggestionListingPage.Status(enabled, blocked, position));

    // Bug: a text the engine can't use is saved (no letter or digit, too long for the column, a removed value), or a typed email
    // address or long number is published to every visitor although recorded searches never keep one.
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(" ?! ... ")]
    [InlineData("gift {email}")]
    [InlineData("{NUMBER} cards")]
    [InlineData("order for Jane.Doe@Example.com")]
    [InlineData("call 555 123 4567")]
    [InlineData("card 4111-1111")]
    public void Validate_RefusesTextsSuggestionsCannotUse(string? text) =>
        Assert.NotNull(CuratedSuggestionStore.Validate(text, CuratedSuggestionEditModel.EveryLanguage, ["en"], true).Error);

    // Bug: the personal data check refuses ordinary product text with short numbers.
    [Theory]
    [InlineData("Stillwater 12x18")]
    [InlineData("4-jaw")]
    [InlineData("top 100 2024")]
    public void Validate_AcceptsTextWithShortNumbers(string text) =>
        Assert.Null(CuratedSuggestionStore.Validate(text, CuratedSuggestionEditModel.EveryLanguage, ["en"], true).Error);

    [Fact]
    public void Validate_AllowsExactly100Characters_AfterTrimming()
    {
        var (values, _) = CuratedSuggestionStore.Validate("  " + new string('a', 100) + "  ", CuratedSuggestionEditModel.EveryLanguage, [], true);

        Assert.Equal(new string('a', 100), values!.Text);
        Assert.NotNull(CuratedSuggestionStore.Validate(new string('a', 101), CuratedSuggestionEditModel.EveryLanguage, [], true).Error);
    }

    // Bug: a language the index does not list is stored, so no visitor ever gets the suggestion; or "every language" is stored as a language.
    [Fact]
    public void Validate_TakesEveryLanguageOrOneTheIndexLists_InTheIndexSpelling()
    {
        string[] listed = ["en-US", "de"];

        Assert.Equal(new CuratedSuggestionValues("Gift cards", "gift cards", null, true), CuratedSuggestionStore.Validate(" Gift cards ", CuratedSuggestionEditModel.EveryLanguage, listed, true).Values);
        Assert.Equal("en-US", CuratedSuggestionStore.Validate("Gift cards", "EN-us", listed, false).Values!.LanguageName);
        Assert.Contains("\"fr\"", CuratedSuggestionStore.Validate("Gift cards", "fr", listed, true).Error, StringComparison.Ordinal);
        Assert.NotNull(CuratedSuggestionStore.Validate("Gift cards", null, listed, true).Error);
        Assert.NotNull(CuratedSuggestionStore.Validate("Gift cards", "", listed, true).Error);
    }

    // Bug: a stored language the index no longer lists has no option, so the form shows nothing and a save silently changes it.
    [Fact]
    public void LanguageOptions_StartWithEveryLanguage_AndKeepAStoredLanguageTheIndexDropped()
    {
        SearchLanguageChoice[] listed = [new("de", "Deutsch"), new("en", "English")];

        Assert.Equal(
            [(CuratedSuggestionEditModel.EveryLanguage, "Every language"), ("de", "Deutsch"), ("en", "English")],
            CuratedSuggestionEditPageBase.LanguageOptions(listed, "EN").Select(option => (option.Name, option.DisplayName)));
        Assert.Equal(("fr", "fr (not in this index)"), CuratedSuggestionEditPageBase.LanguageOptions(listed, "fr").Select(option => (option.Name, option.DisplayName)).Last());
    }

    // Bug: checking a new suggestion records a search in Search reports, warns although the text finds results, or a failed check stops the save.
    [Theory]
    [InlineData(0, true)]
    [InlineData(3, false)]
    public async Task FindsNothing_SearchesTheTextInItsLanguage_Unrecorded(int hits, bool nothing)
    {
        var search = new RecordingSearch(hits);

        Assert.Equal(nothing, await CuratedSuggestionStore.FindsNothingAsync(search, "products", new CuratedSuggestionValues("Gift cards", "gift cards", "de", true)));

        var request = Assert.Single(search.Requests);
        Assert.Equal(("products", "Gift cards", "de", false), (request.IndexName, request.Query, request.LanguageName, request.TrackAnalytics));
    }

    [Fact]
    public async Task FindsNothing_SaysNothingWhenTheSearchFails() =>
        Assert.False(await CuratedSuggestionStore.FindsNothingAsync(new RefusingSearch(), "products", new CuratedSuggestionValues("Gift cards", "gift cards", null, true)));

    /// <summary>Answers every search with a fixed number of hits and keeps the requests.</summary>
    private sealed class RecordingSearch(int hits) : ISuiteSearchService
    {
        public List<SuiteSearchRequest> Requests { get; } = [];

        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new SuiteSearchResponse([], hits, [], TimeSpan.Zero));
        }
    }
}
