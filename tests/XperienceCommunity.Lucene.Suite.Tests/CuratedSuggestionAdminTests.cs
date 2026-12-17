using XperienceCommunity.Lucene.Suite.Admin.UIPages;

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
}
