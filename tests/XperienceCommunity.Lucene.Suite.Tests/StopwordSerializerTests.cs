using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class StopwordSerializerTests
{
    private static string Paths(StopwordParseResult result) => string.Join(",", result.Errors.Select(error => error.Path));

    [Fact]
    public void Words_AreNormalizedToMatchKeys()
    {
        var result = StopwordSerializer.Parse("articles", """[" Buy ","CHEAP.","t-shirt"]""");

        Assert.Empty(result.Errors);
        Assert.Equal(["buy", "cheap", "t-shirt"], result.Words);
    }

    [Theory]
    [InlineData("""["buy",""]""", "words[1]")]
    [InlineData("""["buy","!!!"]""", "words[1]")]
    [InlineData("""["buy",null]""", "words[1]")]
    [InlineData("""["buy","two words"]""", "words[1]")]
    [InlineData("""["buy","a - b"]""", "words[1]")]
    [InlineData("""["buy","Buy!"]""", "words[1]")]
    [InlineData("""["buy","the","BUY"]""", "words[2]")]
    [InlineData("[\"buy\",", "words")]
    [InlineData("""{"buy":1}""", "words")]
    public void InvalidWords_ReportTheirPath(string words, string expected) =>
        Assert.Equal(expected, Paths(StopwordSerializer.Parse("articles", words)));

    [Fact]
    public void Limits_AreEnforced()
    {
        string tooMany = "[" + string.Join(",", Enumerable.Range(0, StopwordLimits.Words + 1).Select(i => $"\"w{i}\"")) + "]";
        string longest = new('x', StopwordLimits.WordLength);

        Assert.Equal("words", Paths(StopwordSerializer.Parse("articles", tooMany)));
        Assert.Equal("words[0]", Paths(StopwordSerializer.Parse("articles", $"""["{longest}x"]""")));
        Assert.NotNull(StopwordSerializer.Parse("articles", $"""["{longest}"]""").Words);
        Assert.Equal("indexName", Paths(StopwordSerializer.Parse(" ", """["buy"]""")));
        Assert.Equal("indexName", Paths(StopwordSerializer.Parse(new string('i', 201), """["buy"]""")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    public void NoWords_IsAValidEmptySet(string? words) =>
        Assert.Equal([], StopwordSerializer.Parse("articles", words).Words);

    [Fact]
    public void ReadWords_ReturnsEntriesAsStored_OrNullWhenNotAnArray()
    {
        Assert.Equal(["Buy", "the"], StopwordSerializer.ReadWords("""["Buy","the"]"""));
        Assert.Null(StopwordSerializer.ReadWords("[\"buy\","));
    }
}
