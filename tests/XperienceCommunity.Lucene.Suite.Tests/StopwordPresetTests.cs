using Lucene.Net.Analysis.De;

using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class StopwordPresetTests
{
    [Fact]
    public void ShippedCodes_ArePinned()
    {
        // A Lucene.Net upgrade that adds, drops or breaks a list must fail here, not silently change the drop-down.
        string[] shipped =
        [
            "ar", "hy", "eu", "pt-br", "bg", "ca", "cs", "da", "nl", "en", "fi", "fr", "gl", "de", "el",
            "hu", "id", "ga", "it", "lv", "no", "fa", "pt", "ro", "ru", "ckb", "es", "sv", "tr",
        ];

        Assert.Equal(shipped, StopwordPresets.All.Select(preset => preset.Code));
    }

    [Fact]
    public void EveryCandidate_IsListed_AndCjkAndHindiAreNotCandidates()
    {
        Assert.Equal(StopwordPresets.Candidates().Select(candidate => candidate.Code), StopwordPresets.All.Select(preset => preset.Code));
        Assert.DoesNotContain(StopwordPresets.Candidates(), candidate => candidate.Code is "zh" or "hi" || candidate.DisplayName.Contains("CJK", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("gl")]
    [InlineData("ga")]
    [InlineData("lv")]
    [InlineData("ckb")]
    [InlineData("hu")]
    public void CleanedPresets_DropCommentLinesBlanksAndPunctuationTwins(string code)
    {
        var preset = StopwordPresets.Find(code)!;

        Assert.DoesNotContain(preset.Words, word => word.TrimStart().StartsWith('#') || string.IsNullOrWhiteSpace(word));
        Assert.Equal(preset.Words.Count, preset.Words.Select(word => SynonymEngine.MatchKey(word)).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Hungarian_KeepsOneOfIllAndIllDot() =>
        Assert.Single(StopwordPresets.Find("hu")!.Words, word => word is "ill" or "ill.");

    [Fact]
    public void EveryListedPreset_PassesTheSerializer_UnchangedBySorting()
    {
        Assert.All(StopwordPresets.All, preset =>
        {
            var parsed = StopwordSerializer.Parse("preset", StopwordSerializer.SerializeWords(preset.Words));
            Assert.Empty(parsed.Errors);
            Assert.InRange(preset.Words.Count, 1, StopwordLimits.Words);
            Assert.Equal(preset.Words.Order(StringComparer.Ordinal), preset.Words);
        });
    }

    [Theory]
    [InlineData("en", "English")]
    [InlineData("de", "German")]
    [InlineData("fr", "French")]
    [InlineData("es", "Spanish")]
    public void MainLanguages_AreListed(string code, string name) =>
        Assert.Equal(name, StopwordPresets.Find(code)?.DisplayName);

    [Fact]
    public void German_EqualsTheAnalyzerSet()
    {
        var german = StopwordPresets.Find("de")!;

        Assert.Equal(GermanAnalyzer.DefaultStopSet.Count, german.Words.Count);
        Assert.All(german.Words, word => Assert.True(GermanAnalyzer.DefaultStopSet.Contains(word), word));
        Assert.Contains("und", german.Words);
    }

    [Fact]
    public void Find_ReturnsNullForAnUnknownCode()
    {
        Assert.Null(StopwordPresets.Find("xx"));
        Assert.Null(StopwordPresets.Find(null));
        Assert.Null(StopwordPresets.Find("DE"));
    }

    [Fact]
    public async Task DropDownOptions_AreTheListedPresets()
    {
        var options = (await new StopwordPresetOptionsProvider().GetOptionItems()).ToList();

        Assert.Equal(StopwordPresets.All.Select(preset => (preset.Code, preset.DisplayName)), options.Select(option => (option.Value, option.Text)));
    }
}
