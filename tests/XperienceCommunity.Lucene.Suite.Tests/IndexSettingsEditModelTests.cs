using System.Reflection;
using System.Runtime.CompilerServices;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class IndexSettingsEditModelTests
{
    [Fact]
    public void SettingsRowGuidIsTheSameInEveryDatabaseForAnIndex()
    {
        Assert.Equal(IndexSettingsInfo.GuidFor("Heartwood"), IndexSettingsInfo.GuidFor("heartwood"));
        Assert.NotEqual(IndexSettingsInfo.GuidFor("Heartwood"), IndexSettingsInfo.GuidFor("Journal"));
        Assert.Equal(5, IndexSettingsInfo.GuidFor("Heartwood").Version);
    }

    private static readonly IndexFieldCatalogResult Fields = new(["Content", "Summary", "Title"], true);
    private static readonly IndexFieldCatalogResult NoFields = new([], true);
    private static readonly IndexFieldCatalogResult Unreadable = new([], false);

    // Appsettings typo defaults: off, minimum word length 4, two-edit minimum length 8, weight 0.5.
    private static readonly SuiteTyposOptions Typos = new();

    private static StoredIndexSettings Saved(string? fieldWeights = """{"Title":2,"Summary":1.5}""") =>
        new(fieldWeights, 0.5, 4, 25.5, 15, 5, 3, 0, true, 5, 9, 0.25, new DateTime(2026, 11, 27, 9, 0, 0, 250, DateTimeKind.Utc));

    [Fact]
    public void StoredSettings_RoundTripThroughTheForm()
    {
        var stored = Saved();

        var model = IndexSettingsEditMapping.FromStored(stored);

        Assert.Empty(IndexSettingsEditMapping.Validate(model, stored, Fields, Typos));
        Assert.Equal(stored with { LastModified = null }, IndexSettingsEditMapping.ToStored(model));
        Assert.Equal((0.5m, 4, 25.5m, 15, 5, 3), (model.SynonymWeight, model.SynonymMaxExpansions, model.RuleMaxBoostFactor, model.FacetValuesPerDimension, model.SuggestionMaxResults, model.SuggestionMinInputLength));
        // A stored 0 (Did you mean off) is shown and stored as 0, not as empty.
        Assert.Equal((int?)0, model.SuggestionDidYouMeanBelow);
        Assert.Equal(("on", 5, 9, 0.25m), (model.TypoEnabled, model.TypoMinWordLength, model.TypoTwoEditMinLength, model.TypoWeight));
        Assert.False(IndexSettingsEditMapping.IsStale(model.LoadedVersion, stored));
        Assert.True(IndexSettingsEditMapping.IsStale(model.LoadedVersion, stored with { LastModified = stored.LastModified!.Value.AddMilliseconds(1) }));
    }

    [Fact]
    public void AnIndexWithoutARow_OpensEmpty_AndARowCreatedSinceMakesTheFormStale()
    {
        var model = IndexSettingsEditMapping.FromStored(StoredIndexSettings.None);

        Assert.Equal((string.Empty, string.Empty), (model.FieldWeights, model.LoadedVersion));
        Assert.Equal(new decimal?[] { null, null }, [model.SynonymWeight, model.RuleMaxBoostFactor]);
        Assert.Equal(new int?[] { null, null, null, null, null, null, null }, [model.SynonymMaxExpansions, model.FacetValuesPerDimension, model.SuggestionMaxResults, model.SuggestionMinInputLength, model.SuggestionDidYouMeanBelow, model.TypoMinWordLength, model.TypoTwoEditMinLength]);
        Assert.Equal(("default", (decimal?)null), (model.TypoEnabled, model.TypoWeight));
        Assert.False(IndexSettingsEditMapping.IsStale(null, StoredIndexSettings.None));
        Assert.False(IndexSettingsEditMapping.IsStale(string.Empty, StoredIndexSettings.None));
        Assert.True(IndexSettingsEditMapping.IsStale(string.Empty, Saved()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}")]
    [InlineData(" { } ")]
    public void BlankOrEmptyFieldWeights_StoreNull_AndEmptyNumbersStoreNull(string fieldWeights)
    {
        var model = new IndexSettingsEditModel { FieldWeights = fieldWeights };

        Assert.Empty(IndexSettingsEditMapping.Validate(model, Saved(), NoFields, Typos));
        Assert.Equal(StoredIndexSettings.None, IndexSettingsEditMapping.ToStored(model));
        Assert.Equal(string.Empty, IndexSettingsEditMapping.FromStored(Saved(fieldWeights)).FieldWeights);
    }

    [Fact]
    public void StoredFieldWeights_AreReSerializedInOrder()
    {
        var model = new IndexSettingsEditModel { FieldWeights = """{ "Title" : 2.0, "Content": 1 }""" };

        Assert.Equal("""{"Title":2,"Content":1}""", IndexSettingsEditMapping.ToStored(model).FieldWeights);
    }

    [Theory]
    [InlineData(nameof(IndexSettingsEditModel.SynonymWeight), "synonymWeight")]
    [InlineData(nameof(IndexSettingsEditModel.FacetValuesPerDimension), "facetValuesPerDimension")]
    [InlineData(nameof(IndexSettingsEditModel.SynonymMaxExpansions), "synonymMaxExpansions")]
    [InlineData(nameof(IndexSettingsEditModel.RuleMaxBoostFactor), "ruleMaxBoostFactor")]
    [InlineData(nameof(IndexSettingsEditModel.SuggestionMaxResults), "suggestionMaxResults")]
    [InlineData(nameof(IndexSettingsEditModel.SuggestionMinInputLength), "suggestionMinInputLength")]
    [InlineData(nameof(IndexSettingsEditModel.SuggestionDidYouMeanBelow), "suggestionDidYouMeanBelow")]
    public void OutOfRangeNumbers_AreRefused_OnTheirOwnField(string property, string path)
    {
        var model = new IndexSettingsEditModel();
        object outOfRange = property switch
        {
            nameof(IndexSettingsEditModel.SynonymWeight) => (object)1.5m,
            nameof(IndexSettingsEditModel.RuleMaxBoostFactor) => 1m,
            nameof(IndexSettingsEditModel.SuggestionDidYouMeanBelow) => -1,
            _ => 0,
        };
        typeof(IndexSettingsEditModel).GetProperty(property)!.SetValue(model, outOfRange);

        var error = Assert.Single(IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, Fields, Typos));

        Assert.Equal(path, error.Path);
        Assert.Equal(property, IndexSettingsEditMapping.FieldOf(error.Path));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1000, false)]
    [InlineData(1001, true)]
    public void DidYouMeanBelow_AcceptsZeroToOneThousand_OnItsOwnField(int value, bool refused)
    {
        var model = new IndexSettingsEditModel { SuggestionDidYouMeanBelow = value };

        var errors = IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, Fields, Typos);

        Assert.Equal(refused, errors.Count == 1 && IndexSettingsEditMapping.FieldOf(errors[0].Path) == nameof(IndexSettingsEditModel.SuggestionDidYouMeanBelow));
        Assert.Equal(refused ? 1 : 0, errors.Count);
        if (!refused)
        {
            Assert.Equal((int?)value, IndexSettingsEditMapping.ToStored(model).SuggestionDidYouMeanBelow);
        }
    }

    [Theory]
    [InlineData(null, "default")]
    [InlineData(true, "on")]
    [InlineData(false, "off")]
    public void TypoToleranceSwitch_RoundTripsThroughTheDropDown_DefaultStoringNull(bool? stored, string shown)
    {
        var settings = StoredIndexSettings.None with { TypoEnabled = stored, TypoMinWordLength = 5, TypoTwoEditMinLength = 9, TypoWeight = 0.75 };

        var model = IndexSettingsEditMapping.FromStored(settings);

        Assert.Equal(shown, model.TypoEnabled);
        Assert.Empty(IndexSettingsEditMapping.Validate(model, settings, Fields, Typos));
        Assert.Equal(settings, IndexSettingsEditMapping.ToStored(model));
    }

    [Fact]
    public void StoredInvalidTypoValues_AreShownAsStored_SoTheSaveReportsThem()
    {
        var stored = StoredIndexSettings.None with { TypoMinWordLength = 2, TypoTwoEditMinLength = 31, TypoWeight = 1.5 };

        var model = IndexSettingsEditMapping.FromStored(stored);

        Assert.Equal((2, 31, 1.5m), (model.TypoMinWordLength, model.TypoTwoEditMinLength, model.TypoWeight));
        Assert.Equal(["typoMinWordLength", "typoTwoEditMinLength", "typoWeight"], IndexSettingsEditMapping.Validate(model, stored, Fields, Typos).Select(error => error.Path));
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("")]
    [InlineData("On")]
    [InlineData(null)]
    public void AnUnknownTypoToleranceValue_IsRefused_OnTheDropDown(string? value)
    {
        var error = Assert.Single(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoEnabled = value! }, StoredIndexSettings.None, Fields, Typos));

        Assert.Equal((IndexSettingsEditMapping.TypoEnabledPath, IndexSettingsEditMapping.TypoEnabledMessage), (error.Path, error.Message));
        Assert.Equal(nameof(IndexSettingsEditModel.TypoEnabled), IndexSettingsEditMapping.FieldOf(error.Path));
    }

    [Theory]
    [InlineData(2, null, null, "typoMinWordLength")]
    [InlineData(21, 30, null, "typoMinWordLength")]
    [InlineData(null, 31, null, "typoTwoEditMinLength")]
    [InlineData(null, null, 0.0, "typoWeight")]
    [InlineData(null, null, 1.01, "typoWeight")]
    public void OutOfRangeTypoValues_AreRefused_OnTheirOwnField(int? min, int? twoEdit, double? weight, string path)
    {
        var model = new IndexSettingsEditModel { TypoMinWordLength = min, TypoTwoEditMinLength = twoEdit, TypoWeight = (decimal?)weight };

        var error = Assert.Single(IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, Fields, Typos));

        Assert.Equal(path, error.Path);
        Assert.NotNull(IndexSettingsEditMapping.FieldOf(error.Path));
    }

    [Fact]
    public void TwoEditLength_BelowTheSubmittedMinimum_IsRefusedOnTwoEditOnly()
    {
        var errors = IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoMinWordLength = 10, TypoTwoEditMinLength = 9 }, StoredIndexSettings.None, Fields, Typos);

        var error = Assert.Single(errors);
        Assert.Equal((nameof(IndexSettingsEditModel.TypoTwoEditMinLength), "Must be between 10 and 30."), (IndexSettingsEditMapping.FieldOf(error.Path), error.Message));
        Assert.Empty(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoMinWordLength = 10, TypoTwoEditMinLength = 10 }, StoredIndexSettings.None, Fields, Typos));
    }

    [Fact]
    public void TwoEditLength_AloneIsCheckedAgainstTheDefaultMinimum()
    {
        // The appsettings minimum is 4, so 3 conflicts even though 3 is a valid minimum on its own.
        var error = Assert.Single(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoTwoEditMinLength = 3 }, StoredIndexSettings.None, Fields, Typos));
        Assert.Equal("typoTwoEditMinLength", error.Path);

        var higherDefault = new SuiteTyposOptions { MinWordLength = 6, TwoEditMinLength = 10 };
        Assert.Single(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoTwoEditMinLength = 5 }, StoredIndexSettings.None, Fields, higherDefault));
        Assert.Empty(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoTwoEditMinLength = 6 }, StoredIndexSettings.None, Fields, higherDefault));
    }

    [Fact]
    public void Minimum_AboveTheDefaultTwoEditLength_IsRefusedOnTheMinimum_WhenTwoEditIsEmpty()
    {
        // The default two-edit length is 8; a stored minimum of 10 would be discarded when the settings are read.
        var error = Assert.Single(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoMinWordLength = 10 }, StoredIndexSettings.None, Fields, Typos));

        Assert.Equal(nameof(IndexSettingsEditModel.TypoMinWordLength), IndexSettingsEditMapping.FieldOf(error.Path));
        Assert.Contains("two-edit minimum length (site default 8)", error.Message, StringComparison.Ordinal);
        Assert.Empty(IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { TypoMinWordLength = 8 }, StoredIndexSettings.None, Fields, Typos));
    }

    [Fact]
    public async Task TheDropDownOptions_NameTheSiteDefault()
    {
        var off = (await new TypoEnabledOptionsProvider(Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions())).GetOptionItems()).ToList();
        var onOptions = new SuiteSearchOptions();
        onOptions.Typos.Enabled = true;
        var on = (await new TypoEnabledOptionsProvider(Microsoft.Extensions.Options.Options.Create(onOptions)).GetOptionItems()).ToList();

        Assert.Equal([("default", "Site default (Off)"), ("on", "On"), ("off", "Off")], off.Select(item => (item.Value, item.Text)));
        Assert.Equal("Site default (On)", on[0].Text);
    }

    [Fact]
    public void TypoExplanations_NameTheAppsettingsDefaults()
    {
        Assert.Equal("Leave empty to use the site default (4).", IndexSettingsEditMapping.DefaultText(Typos.MinWordLength));
        Assert.Equal("Leave empty to use the site default (0.5).", IndexSettingsEditMapping.DefaultText(Typos.Weight));
        Assert.Equal("Also searches a corrected version of misspelled words, ranked below exact matches.", IndexSettingsEditMapping.TypoEnabledExplanation);
    }

    [Theory]
    [InlineData("""{"Title":0}""", "fieldWeights.Title")]
    [InlineData("""{"Title":101}""", "fieldWeights.Title")]
    [InlineData("""{"Title":1,"title":2}""", "fieldWeights.title")]
    [InlineData("""["Title"]""", "fieldWeights")]
    public void InvalidFieldWeights_AreRefused_ByTheStoredValueRules(string fieldWeights, string path)
    {
        var errors = IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { FieldWeights = fieldWeights }, StoredIndexSettings.None, Fields, Typos);

        Assert.Equal(path, Assert.Single(errors).Path);
        Assert.Equal(nameof(IndexSettingsEditModel.FieldWeights), IndexSettingsEditMapping.FieldOf(path));
    }

    [Fact]
    public void FiftyOneFields_AreRefused()
    {
        string json = "{" + string.Join(",", Enumerable.Range(1, 51).Select(i => $"\"F{i}\":1")) + "}";

        var errors = IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { FieldWeights = json }, StoredIndexSettings.None, Fields, Typos);

        Assert.Contains(errors, error => error.Path == "fieldWeights" && error.Message.Contains("50", StringComparison.Ordinal));
    }

    [Fact]
    public void AFieldTheIndexDoesNotHave_IsRefusedByName_MatchedOrdinally()
    {
        var model = new IndexSettingsEditModel { FieldWeights = """{"Title":2,"Body":1,"summary":1}""" };

        var errors = IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, Fields, Typos);

        Assert.Equal(
            [new RuleError("fieldWeights.Body", "Body is not a field of this index."), new RuleError("fieldWeights.summary", "summary is not a field of this index.")],
            errors);
        Assert.Equal(
            "Row 2 (Body): Body is not a field of this index. Row 3 (summary): summary is not a field of this index.",
            IndexSettingsEditMapping.FieldWeightsMessage(model.FieldWeights, errors));
    }

    [Fact]
    public void AnIndexWithoutFields_RefusesAChangedList_ButAnUnchangedListAndTheNumbersSave()
    {
        var stored = Saved("""{"Title":2,"Body":1}""");
        foreach (var catalog in new[] { NoFields, Unreadable })
        {
            var changed = new IndexSettingsEditModel { FieldWeights = """{"Title":3}""" };
            Assert.Equal([new RuleError("fieldWeights", IndexSettingsEditMapping.RebuildMessage)], IndexSettingsEditMapping.Validate(changed, stored, catalog, Typos));

            // Re-serialized differently, but the same names, order and weights: not a change, so the field check is skipped.
            var unchanged = new IndexSettingsEditModel { FieldWeights = """{ "Title": 2.0, "Body": 1 }""", SynonymWeight = 0.25m, FacetValuesPerDimension = 7 };
            Assert.Empty(IndexSettingsEditMapping.Validate(unchanged, stored, catalog, Typos));

            var reordered = new IndexSettingsEditModel { FieldWeights = """{"Body":1,"Title":2}""" };
            Assert.NotEmpty(IndexSettingsEditMapping.Validate(reordered, stored, catalog, Typos));
        }
    }

    [Fact]
    public void FieldWeightErrors_NameTheirRow_DuplicatesPointAtTheLaterRow()
    {
        string json = """{"a":0,"A":1,"b":2,"":1}""";
        var parsed = IndexSettingsSerializer.ParseFieldWeights(json);

        string message = IndexSettingsEditMapping.FieldWeightsMessage(json, parsed.Errors);

        Assert.StartsWith("Row 1 (a): Weight must be", message, StringComparison.Ordinal);
        Assert.Contains("Row 2 (A): Duplicate field", message, StringComparison.Ordinal);
        Assert.Contains("Row 4 (): Field name required", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Row 3", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Explanations_NameTheAppsettingsDefaults()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields["shop"] = new() { ["Title"] = 2f, ["Content"] = 1f };

        Assert.Equal("Title (2), Content (1)", IndexSettingsEditMapping.DefaultFieldsText(options, "SHOP"));
        Assert.Equal("none configured", IndexSettingsEditMapping.DefaultFieldsText(options, "other"));
        Assert.Equal(
            "Searches look in these fields. The weights decide the ranking; the order does not. The first field is only the title shown in the admin. Leave empty to use the site defaults: Title (2), Content (1).",
            IndexSettingsEditMapping.FieldWeightsExplanation(options, "shop"));
        Assert.Equal("Leave empty to use the site default (0.8).", IndexSettingsEditMapping.DefaultText(0.8));
        Assert.Equal("Leave empty to use the site default (20).", IndexSettingsEditMapping.DefaultText(20));
        Assert.Equal(
            "Searches with fewer results than this get a Did you mean suggestion. 0 turns it off. Leave empty to use the site default (1).",
            IndexSettingsEditMapping.DidYouMeanBelowExplanation(options.Suggestions.DidYouMeanBelow));
    }

    [Fact]
    public void FieldCatalog_ListsTheIndexedFieldsSorted_AndAnUnreadableIndexLogsOneWarning()
    {
        var catalog = new IndexFieldCatalog(new FakeLuceneSearch(TestIndexes.Searcher(("Title", "espresso"), ("Content", "beans"))), NullLogger<IndexFieldCatalog>.Instance);
        var result = catalog.Read(TestIndexes.Named("shop"));

        Assert.True(result.Readable);
        Assert.Equal(["Content", "Title"], result.Fields);

        var logger = new RecordingLogger<IndexFieldCatalog>();
        var broken = new IndexFieldCatalog(new FakeLuceneSearch(null), logger).Read(TestIndexes.Named("shop"));

        Assert.Empty(broken.Fields);
        Assert.False(broken.Readable);
        Assert.Single(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning && entry.Message.Contains("shop", StringComparison.Ordinal));
    }
}

/// <summary>Builds the Lucene indexes and index objects the index settings tests search.</summary>
internal static class TestIndexes
{
    /// <summary>A LuceneIndex carrying only its name and, when given, its indexing strategy type, analyzer and languages (LuceneIndex has only an internal constructor).</summary>
    public static LuceneIndex Named(string name, Type? strategy = null, Analyzer? analyzer = null, IEnumerable<string>? languages = null)
    {
        if (languages is not null)
        {
            var listed = Named(name, strategy, analyzer);
            typeof(LuceneIndex).GetField("<LanguageNames>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(listed, languages.ToList());
            return listed;
        }

        var index = (LuceneIndex)RuntimeHelpers.GetUninitializedObject(typeof(LuceneIndex));
        typeof(LuceneIndex).GetField("<IndexName>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(index, name);
        if (strategy is not null)
        {
            typeof(LuceneIndex).GetField("<LuceneIndexingStrategyType>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(index, strategy);
        }

        if (analyzer is not null)
        {
            typeof(LuceneIndex).GetField("<LuceneAnalyzer>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(index, analyzer);
        }

        return index;
    }

    /// <summary>An in-memory index with one document per title, each in an unstored "Title" text field analyzed by the standard analyzer.</summary>
    public static DirectoryReader Titles(params string[] titles)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48))))
        {
            foreach (string title in titles)
            {
                writer.AddDocument([new TextField("Title", title, Field.Store.NO)]);
            }
        }

        return DirectoryReader.Open(directory);
    }

    /// <summary>A one-document in-memory index with the given text fields.</summary>
    public static IndexSearcher Searcher(params (string Field, string Text)[] fields)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48))))
        {
            var document = new Document();
            foreach (var (field, text) in fields)
            {
                document.Add(new TextField(field, text, Field.Store.YES));
            }

            writer.AddDocument(document);
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }
}

/// <summary>Runs UseSearcher on a fixed searcher, or throws as an index that was never built does.</summary>
internal sealed class FakeLuceneSearch(IndexSearcher? searcher) : ILuceneSearchService
{
    public int Calls { get; private set; }

    public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher)
    {
        Calls++;
        return useIndexSearcher(searcher ?? throw new DirectoryNotFoundException("index was never built"));
    }

    public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
        throw new NotSupportedException();

    public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
        throw new NotSupportedException();
}
