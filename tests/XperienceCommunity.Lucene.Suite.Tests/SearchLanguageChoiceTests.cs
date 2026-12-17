using XperienceCommunity.Lucene.Suite.Admin.UIPages;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SearchLanguageChoiceTests
{
    // Bug: a recorded language that was deleted or renamed in Kentico disappears from the choices, so its searches can no longer be read.
    [Fact]
    public void ALanguageKenticoNoLongerHas_ShowsByItsCodeName_AndTheOthersByTheirDisplayNames()
    {
        var choices = SearchLanguageChoice.Describe(["EN", "de-old", "fr"], [("en", "English"), ("fr", "French"), ("es", "Spanish")]);

        Assert.Equal(
            [new SearchLanguageChoice("de-old", "de-old"), new SearchLanguageChoice("EN", "English"), new SearchLanguageChoice("fr", "French")],
            choices);
    }
}
