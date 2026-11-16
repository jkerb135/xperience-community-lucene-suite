using Lucene.Net.Analysis.De;

using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class StopwordPresetTests
{
    [Fact]
    public void ShippedCodes_ArePinned()
    {
        // A Lucene.Net upgrade that adds, drops or breaks a list must fail here, not silently change the drop-down.
        string[] shipped =
        [
            "ar", "hy", "eu", "pt-br", "bg", "ca", "cs", "da", "nl", "en", "fi", "fr", "de", "el",
            "id", "it", "no", "fa", "pt", "ro", "ru", "es", "sv", "tr",
        ];

        Assert.Equal(shipped, StopwordPresets.All.Select(preset => preset.Code));
    }

    [Fact]
    public void DroppedCandidates_AreExactlyTheOnesTheSerializerRefuses()
    {
        var listed = StopwordPresets.All.Select(preset => preset.Code).ToHashSet();
        string[] dropped = [.. StopwordPresets.Candidates().Select(candidate => candidate.Code).Where(code => !listed.Contains(code))];

        // Galician, Irish, Latvian and Sorani lists carry their file's comment lines or an empty entry; Hungarian holds "ill" and "ill.";
        // Hindi words end in combining vowel signs, which the match key trims, so many words collide as duplicates.
        Assert.Equal(["gl", "hi", "hu", "ga", "lv", "ckb"], dropped);
        Assert.DoesNotContain(StopwordPresets.Candidates(), candidate => candidate.Code == "zh" || candidate.DisplayName.Contains("CJK", StringComparison.Ordinal));
    }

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
