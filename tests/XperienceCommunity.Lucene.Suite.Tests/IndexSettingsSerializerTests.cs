using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class IndexSettingsSerializerTests
{
    private static string Paths(FieldWeightsParseResult result) => string.Join(",", result.Errors.Select(error => error.Path));

    [Theory]
    [InlineData(double.Epsilon, true)]
    [InlineData(0.5, true)]
    [InlineData(1.0, true)]
    [InlineData(0.0, false)]
    [InlineData(-0.1, false)]
    [InlineData(1.0000001, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void SynonymWeight_IsAboveZeroAndAtMostOne(double value, bool valid) =>
        Assert.Equal(valid ? null : "synonymWeight", IndexSettingsSerializer.CheckSynonymWeight(value)?.Path);

    [Theory]
    [InlineData(1.0000001, true)]
    [InlineData(1000.0, true)]
    [InlineData(1.0, false)]
    [InlineData(1000.0001, false)]
    [InlineData(double.NaN, false)]
    public void RuleMaxBoostFactor_IsAboveOneAndAtMostOneThousand(double value, bool valid) =>
        Assert.Equal(valid ? null : "ruleMaxBoostFactor", IndexSettingsSerializer.CheckRuleMaxBoostFactor(value)?.Path);

    [Theory]
    [InlineData("synonymMaxExpansions", 1, 50)]
    [InlineData("facetValuesPerDimension", 1, 100)]
    [InlineData("suggestionMaxResults", 1, 20)]
    [InlineData("suggestionMinInputLength", 1, 20)]
    [InlineData("suggestionDidYouMeanBelow", 0, 1000)]
    public void IntegerSettings_AcceptTheirRangeEdges_AndRejectOneBeyond(string path, int min, int max)
    {
        Func<int, string?> check = path switch
        {
            "synonymMaxExpansions" => value => IndexSettingsSerializer.CheckSynonymMaxExpansions(value)?.Path,
            "facetValuesPerDimension" => value => IndexSettingsSerializer.CheckFacetValuesPerDimension(value)?.Path,
            "suggestionMaxResults" => value => IndexSettingsSerializer.CheckSuggestionMaxResults(value)?.Path,
            "suggestionDidYouMeanBelow" => value => IndexSettingsSerializer.CheckSuggestionDidYouMeanBelow(value)?.Path,
            _ => value => IndexSettingsSerializer.CheckSuggestionMinInputLength(value)?.Path,
        };

        Assert.Null(check(min));
        Assert.Null(check(max));
        Assert.Equal(path, check(min - 1));
        Assert.Equal(path, check(max + 1));
    }

    [Fact]
    public void TypoChecks_EnforceTheirRanges_AndTheTwoEditLengthIsCheckedAgainstTheMinimum()
    {
        Assert.Null(IndexSettingsSerializer.CheckTypoMinWordLength(3));
        Assert.Null(IndexSettingsSerializer.CheckTypoMinWordLength(20));
        Assert.Equal("typoMinWordLength", IndexSettingsSerializer.CheckTypoMinWordLength(2)?.Path);
        Assert.Equal("typoMinWordLength", IndexSettingsSerializer.CheckTypoMinWordLength(21)?.Path);

        Assert.Null(IndexSettingsSerializer.CheckTypoTwoEditMinLength(6, 6));
        Assert.Null(IndexSettingsSerializer.CheckTypoTwoEditMinLength(30, 6));
        Assert.Equal("typoTwoEditMinLength", IndexSettingsSerializer.CheckTypoTwoEditMinLength(5, 6)?.Path);
        Assert.Equal("typoTwoEditMinLength", IndexSettingsSerializer.CheckTypoTwoEditMinLength(31, 6)?.Path);

        Assert.Null(IndexSettingsSerializer.CheckTypoWeight(double.Epsilon));
        Assert.Null(IndexSettingsSerializer.CheckTypoWeight(1));
        Assert.Equal("typoWeight", IndexSettingsSerializer.CheckTypoWeight(0)?.Path);
        Assert.Equal("typoWeight", IndexSettingsSerializer.CheckTypoWeight(1.0000001)?.Path);
        Assert.Equal("typoWeight", IndexSettingsSerializer.CheckTypoWeight(double.NaN)?.Path);
    }

    // Bug: a removed or misspelled method is saved without an error, a blank or overlong identifier reaches searches, or an invalid saved
    // method replaces the one a variant merges over.
    [Fact]
    public void RankingMethod_IsCheckedByTheRegistry_AndAnInvalidSavedOneKeepsTheUnderlyingMethod()
    {
        Func<string, bool> registered = id => id == "Acme.Semantic";
        Assert.Null(IndexSettingsSerializer.CheckRankingMethod("Acme.Semantic", registered));
        Assert.Equal("rankingMethod", IndexSettingsSerializer.CheckRankingMethod("Acme.Removed", registered)?.Path);
        Assert.Null(IndexSettingsSerializer.CheckRankingMethod("Acme.Removed"));
        Assert.Equal("rankingMethod", IndexSettingsSerializer.CheckRankingMethod(" ")?.Path);
        Assert.Equal("rankingMethod", IndexSettingsSerializer.CheckRankingMethod(new string('a', 201))?.Path);
        Assert.Equal(["rankingMethod"], IndexSettingsSerializer.Validate(new IndexSettingsValues(RankingMethod: "Acme.Removed"), registered).Select(error => error.Path));

        var index = EffectiveIndexSettings.Defaults(new SuiteSearchOptions(), "Articles") with { RankingMethod = "Acme.Semantic" };
        Assert.Equal("Acme.Semantic", IndexSettingsProvider.Merge(new IndexSettingsValues(SynonymWeight: 0.5), index).Settings.RankingMethod);
        var (settings, invalid) = IndexSettingsProvider.Merge(new IndexSettingsValues(RankingMethod: new string('a', 201)), index);
        Assert.Equal("Acme.Semantic", settings.RankingMethod);
        Assert.Equal(["rankingMethod"], invalid);
    }

    [Fact]
    public void Defaults_CarryTheAppsettingsTypoValues()
    {
        var options = Options();
        options.Typos.Enabled = true;
        options.Typos.MinWordLength = 5;
        options.Typos.TwoEditMinLength = 9;
        options.Typos.Weight = 0.3;
        options.Typos.MaxCandidatesPerWord = 20;

        Assert.Equal(new TypoSettings(true, 5, 9, 0.3, 20), IndexSettingsProvider.Merge(null, options, "Articles").Settings.Typos);
        Assert.Equal(new TypoSettings(false, 4, 8, 0.5, 50), IndexSettingsProvider.Merge(null, new SuiteSearchOptions(), "Articles").Settings.Typos);
    }

    [Fact]
    public void FieldWeights_KeepTheirStoredOrder()
    {
        var result = IndexSettingsSerializer.ParseFieldWeights("""{"Summary":2,"Title":3.5,"Content":0.25}""");

        Assert.Empty(result.Errors);
        Assert.Equal(
            [new("Summary", 2f), new("Title", 3.5f), new("Content", 0.25f)],
            result.Weights!);
    }

    [Theory]
    [InlineData("""{"":1}""", "fieldWeights[0]")]
    [InlineData("""{"title":1,"  ":1}""", "fieldWeights[1]")]
    [InlineData("""{"title":1,"Title":2}""", "fieldWeights.Title")]
    [InlineData("""{"title":0}""", "fieldWeights.title")]
    [InlineData("""{"title":-1}""", "fieldWeights.title")]
    [InlineData("""{"title":100.001}""", "fieldWeights.title")]
    [InlineData("""{"title":101}""", "fieldWeights.title")]
    [InlineData("""{"title":1e-50}""", "fieldWeights.title")]
    [InlineData("""{"title":1e400}""", "fieldWeights.title")]
    [InlineData("""{"title":"2"}""", "fieldWeights.title")]
    [InlineData("""{"title":null}""", "fieldWeights.title")]
    [InlineData("{}", "fieldWeights")]
    [InlineData("""["title"]""", "fieldWeights")]
    [InlineData("null", "fieldWeights")]
    [InlineData("3", "fieldWeights")]
    [InlineData("""{"title":1""", "fieldWeights")]
    [InlineData("", "fieldWeights")]
    public void InvalidFieldWeights_ReportTheirPath(string json, string expected)
    {
        var result = IndexSettingsSerializer.ParseFieldWeights(json);

        Assert.Null(result.Weights);
        Assert.Equal(expected, Paths(result));
    }

    [Fact]
    public void FieldWeights_LimitsAreEnforced()
    {
        string Fields(int count) => "{" + string.Join(",", Enumerable.Range(0, count).Select(i => $"\"f{i}\":1")) + "}";
        string longest = new('x', IndexSettingsLimits.FieldNameLength);

        Assert.NotNull(IndexSettingsSerializer.ParseFieldWeights(Fields(50)).Weights);
        Assert.Equal("fieldWeights", Paths(IndexSettingsSerializer.ParseFieldWeights(Fields(51))));
        Assert.NotNull(IndexSettingsSerializer.ParseFieldWeights($$"""{"{{longest}}":100}""").Weights);
        Assert.Equal("fieldWeights[0]", Paths(IndexSettingsSerializer.ParseFieldWeights($$"""{"{{longest}}x":1}""")));
    }

    [Fact]
    public void SerializedFieldWeights_ParseBackInTheSameOrder()
    {
        string json = IndexSettingsSerializer.SerializeFieldWeights([("Title", 3f), ("Zusammenfassung", 1.5f), ("Ünterschrift", 0.5f)]);

        Assert.Equal("""{"Title":3,"Zusammenfassung":1.5,"Ünterschrift":0.5}""", json);
        Assert.Equal(
            [new("Title", 3f), new("Zusammenfassung", 1.5f), new("Ünterschrift", 0.5f)],
            IndexSettingsSerializer.ParseFieldWeights(json).Weights!);
    }

    [Fact]
    public void Merge_WithoutARow_IsExactlyTheAppsettingsValues()
    {
        var options = Options();

        var (settings, invalid) = IndexSettingsProvider.Merge(null, options, "Articles");

        Assert.Empty(invalid);
        Assert.Equal([new("Title", 3f), new("Content", 1f)], settings.FieldWeights);
        Assert.Equal((0.7, 12, 20.0, 9, 6, 3), (settings.SynonymWeight, settings.SynonymMaxExpansions, settings.RuleMaxBoostFactor, settings.FacetValuesPerDimension, settings.SuggestionMaxResults, settings.SuggestionMinInputLength));
    }

    [Fact]
    public void Merge_IndexWithoutAppsettingsFields_HasNoDefaultFields()
    {
        Assert.Empty(IndexSettingsProvider.Merge(null, Options(), "unknown").Settings.FieldWeights);
    }

    private static SuiteSearchOptions Options()
    {
        var options = new SuiteSearchOptions { FacetValuesPerDimension = 9 };
        options.SearchFields["articles"] = new() { ["Title"] = 3f, ["Content"] = 1f };
        options.Synonyms.Weight = 0.7;
        options.Synonyms.MaxExpansions = 12;
        options.Rules.MaxBoostFactor = 20;
        options.Suggestions.MaxResults = 6;
        options.Suggestions.MinInputLength = 3;
        return options;
    }
}
