using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class StopwordEngineTests
{
    private static StopwordRemoval Remove(string text, params string[] words) => StopwordEngine.Remove(new StopwordSet(words), text);

    [Fact]
    public void Stopwords_AreRemoved_KeptWordsKeepTheirTypedForm()
    {
        var result = Remove("Buy the  Matrix", "buy", "the");

        Assert.Equal("Matrix", result.Text);
        Assert.Equal(["Buy", "the"], result.Removed);
    }

    [Fact]
    public void Matching_IgnoresCaseAndEdgePunctuation_AndRemovedWordsAreTrimmed()
    {
        var result = Remove("\"BUY,\" cheap matrix!", "buy", "Cheap.");

        Assert.Equal("matrix!", result.Text);
        Assert.Equal(["BUY", "cheap"], result.Removed);
    }

    [Fact]
    public void RemovedWords_AreInFirstOccurrenceOrder_WithoutDuplicates()
    {
        var result = Remove("the buy matrix the Buy reloaded", "buy", "the");

        Assert.Equal("matrix reloaded", result.Text);
        Assert.Equal(["the", "buy"], result.Removed);
    }

    [Theory]
    [InlineData("the buy")]
    [InlineData("The, BUY!")]
    [InlineData("the - buy")]
    [InlineData("the & ?")]
    public void NothingMeaningfulLeft_SearchesTheOriginalText(string text)
    {
        var result = Remove(text, "buy", "the");

        Assert.Equal(text, result.Text);
        Assert.Empty(result.Removed);
    }

    [Fact]
    public void SymbolsBesideAMeaningfulWord_AreKeptAsTyped() =>
        Assert.Equal("- matrix", Remove("the - matrix", "the").Text);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("matrix reloaded")]
    public void NoStopwordInTheText_ReturnsItUnchanged(string text)
    {
        var result = Remove(text, "buy");

        Assert.Same(text, result.Text);
        Assert.Empty(result.Removed);
    }

    [Fact]
    public void EmptySet_ChangesNothing()
    {
        var result = StopwordEngine.Remove(StopwordSet.Empty, "buy the matrix");

        Assert.Equal("buy the matrix", result.Text);
        Assert.Empty(result.Removed);
        Assert.Equal(0, StopwordSet.Empty.Count);
    }

    [Fact]
    public void Words_AreMatchedWhole_NotAsPrefixes() =>
        Assert.Equal("buying theater", Remove("buying theater", "buy", "the").Text);
}
