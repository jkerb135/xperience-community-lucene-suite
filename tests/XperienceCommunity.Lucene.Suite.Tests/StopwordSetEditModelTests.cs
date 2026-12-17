using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class StopwordSetEditModelTests
{
    private static StoredStopwordSet Stored(string words, string name = "Shop words") =>
        new(7, name, words, true, new DateTime(2026, 11, 16, 9, 0, 0, 250, DateTimeKind.Utc));

    [Fact]
    public void Set_RoundTripsThroughTheForm()
    {
        var stored = Stored("""["buy","cheap","shoes"]""");

        var model = StopwordSetEditMapping.FromSet(stored);
        var result = StopwordSetEditMapping.Validate(model.Name, model.Words, "shop");
        var saved = StopwordSetEditMapping.Apply(result, model.Enabled, stored);

        Assert.Equal(stored, saved);
        Assert.Null(model.UnreadableWords);
        Assert.False(StopwordSetEditMapping.IsStale(model.LoadedVersion, stored));
        Assert.True(StopwordSetEditMapping.IsStale(model.LoadedVersion, stored with { LastModified = stored.LastModified.AddMilliseconds(1) }));
        Assert.True(StopwordSetEditMapping.IsStale(null, stored));
    }

    [Fact]
    public void Apply_NormalizesWordsAndTrimsTheName()
    {
        var result = StopwordSetEditMapping.Validate("  Shop ", """[" Buy ","CHEAP!","für"]""", "shop");
        var saved = StopwordSetEditMapping.Apply(result, enabled: false, Stored("[]"));

        Assert.Equal(("Shop", """["buy","cheap","für"]""", false), (saved.Name, saved.Words, saved.Enabled));
        Assert.Throws<ArgumentException>(() => StopwordSetEditMapping.Apply(StopwordSetEditMapping.Validate("", "[]", "shop"), true, Stored("[]")));
    }

    [Theory]
    [InlineData("", """["buy"]""", "name")]
    [InlineData("   ", """["buy"]""", "name")]
    [InlineData("Shop", "", "words")]
    [InlineData("Shop", "[]", "words")]
    [InlineData("Shop", """["buy","Buy."]""", "words[1]")]
    [InlineData("Shop", """["buy now"]""", "words[0]")]
    [InlineData("Shop", """["!?"]""", "words[0]")]
    [InlineData("Shop", "{\"a\":1}", "words")]
    public void EveryErrorCase_LandsOnItsField(string name, string words, string path)
    {
        var result = StopwordSetEditMapping.Validate(name, words, "shop");

        Assert.Equal([path], result.Errors.Select(error => error.Path));
        Assert.Null(result.Words);
    }

    [Fact]
    public void LongNameAndWord_AndTooManyWords_AreRefused()
    {
        Assert.Equal(["name"], StopwordSetEditMapping.Validate(new string('n', StopwordSetInfo.NameMaxLength + 1), """["buy"]""", "shop").Errors.Select(error => error.Path));
        Assert.Empty(StopwordSetEditMapping.Validate(new string('n', StopwordSetInfo.NameMaxLength), """["buy"]""", "shop").Errors);
        Assert.Equal(["words[0]"], StopwordFieldErrors.Words($"[\"{new string('w', StopwordLimits.WordLength + 1)}\"]").Select(error => error.Path));

        string tooMany = StopwordSerializer.SerializeWords(Enumerable.Range(0, StopwordLimits.Words + 1).Select(i => $"w{i}"));
        Assert.Equal(["words"], StopwordFieldErrors.Words(tooMany).Select(error => error.Path));
    }

    [Fact]
    public void FieldErrors_SplitWordsFromName_AndSummarizeChips()
    {
        Assert.Equal(["words[1]"], StopwordFieldErrors.Words("""["buy","BUY"]""").Select(error => error.Path));
        Assert.Empty(StopwordFieldErrors.Words("""["buy"]"""));
        Assert.Equal(["name"], StopwordFieldErrors.Name(" ").Select(error => error.Path));
        Assert.Empty(StopwordFieldErrors.Name("Shop"));

        Assert.Equal("Fix the highlighted word.", StopwordFieldErrors.Message([new RuleError("words[1]", "Duplicate word.")]));
        Assert.Equal("Fix the 2 highlighted problems.", StopwordFieldErrors.Message([new RuleError("words[0]", "a"), new RuleError("words[1]", "b")]));
        Assert.Equal("At most 1000 words.", StopwordFieldErrors.Message([new RuleError("words", "At most 1000 words.")]));
    }

    [Fact]
    public void UnreadableWords_LoadAsNoChipsWithTheClippedRawText()
    {
        var model = StopwordSetEditMapping.FromSet(Stored("{\"buy\":true}"));

        Assert.Equal(string.Empty, model.Words);
        Assert.Equal("{\"buy\":true}", model.UnreadableWords);

        string longRaw = "[" + new string('x', 2_000);
        string clipped = StopwordSetEditMapping.FromSet(Stored(longRaw)).UnreadableWords!;
        Assert.Equal(StopwordSetEditMapping.UnreadableClipLength + 1, clipped.Length);
        Assert.StartsWith("[xxx", clipped, StringComparison.Ordinal);
        Assert.EndsWith("…", clipped, StringComparison.Ordinal);

        // Saving still needs at least one valid word: an empty save is refused as before.
        Assert.Equal(["words"], StopwordSetEditMapping.Validate(model.Name, model.Words, "shop").Errors.Select(error => error.Path));
        Assert.Equal(
            "The stored words can't be read and will be replaced when you save: {\"buy\":true}",
            StopwordFieldErrors.Unreadable(model.UnreadableWords!));
    }

    [Fact]
    public void ArrayWithInvalidEntries_LoadsAsStored_SoEachEntryIsFlagged()
    {
        const string stored = """["buy","buy now","BUY","x"]""";

        var model = StopwordSetEditMapping.FromSet(Stored(stored));

        Assert.Equal(stored, model.Words);
        Assert.Null(model.UnreadableWords);
        Assert.Equal(["words[1]", "words[2]"], StopwordFieldErrors.Words(model.Words).Select(error => error.Path));
    }

    [Fact]
    public void EmptyStoredWords_LoadAsNoChips_WithoutTheUnreadableFlag()
    {
        Assert.Equal((string.Empty, (string?)null), (StopwordSetEditMapping.FromSet(Stored("[]")).Words, StopwordSetEditMapping.FromSet(Stored("[]")).UnreadableWords));
        Assert.Equal((string.Empty, (string?)null), (StopwordSetEditMapping.FromSet(Stored(" ")).Words, StopwordSetEditMapping.FromSet(Stored(" ")).UnreadableWords));
    }

    [Fact]
    public async Task WordsRule_ReportsUnreadableStoredWords_UntilWordsReplaceThem()
    {
        var rule = new StopwordWordsValidationRule();
        var unreadable = new Fields(new() { [nameof(StopwordSetEditModel.UnreadableWords)] = """{"buy":true}""" });

        var loaded = await rule.Validate(string.Empty, unreadable);
        Assert.False(loaded.IsValid);
        Assert.Equal("""The stored words can't be read and will be replaced when you save: {"buy":true}""", loaded.ErrorMessage);

        Assert.True((await rule.Validate("""["buy"]""", unreadable)).IsValid);
        Assert.True((await rule.Validate(string.Empty, new Fields([]))).IsValid);
        Assert.Equal("Fix the highlighted word.", (await rule.Validate("""["buy","Buy"]""", new Fields([]))).ErrorMessage);
    }

    [Fact]
    public async Task PresetRule_RefusesAnUnknownCode()
    {
        var rule = new StopwordPresetValidationRule();

        Assert.Equal(StopwordPresetValidationRule.UnknownMessage, (await rule.Validate("xx", new Fields([]))).ErrorMessage);
        Assert.True((await rule.Validate("de", new Fields([]))).IsValid);
        Assert.True((await rule.Validate(string.Empty, new Fields([]))).IsValid);
    }

    [Theory]
    [InlineData("""["buy","cheap","shoes"]""", "3 words: buy, cheap, shoes")]
    [InlineData("""["buy","cheap","shoes","sale"]""", "4 words: buy, cheap, shoes…")]
    [InlineData("""["buy"]""", "1 word: buy")]
    [InlineData("[]", "0 words")]
    [InlineData("""["a","b c"]""", "2 words: a, b c")]
    [InlineData("""["buy",""", "Invalid words: fix or delete this set")]
    [InlineData("""{"buy":1}""", "Invalid words: fix or delete this set")]
    public void ListingSummary_ReadsTheStoredWords(string words, string expected) =>
        Assert.Equal(expected, StopwordSetListingPage.Summary(words));

    [Fact]
    public void ListingSummary_PassesMarkupThroughAsText()
    {
        // The native listing renders the string as text; the summary must not encode or strip it.
        Assert.Equal("2 words: <b>buy</b>, <script>", StopwordSetListingPage.Summary("""["<b>buy</b>","<script>"]"""));
    }

    /// <summary>Form values by field name, as Kentico passes them to validation rules.</summary>
    private sealed class Fields(Dictionary<string, object?> values) : IFormFieldValueProvider
    {
        public bool TryGet<T>(string fieldName, out T value)
        {
            bool found = values.TryGetValue(fieldName, out var raw) && raw is T;
            value = found ? (T)raw! : default!;
            return found;
        }
    }
}
