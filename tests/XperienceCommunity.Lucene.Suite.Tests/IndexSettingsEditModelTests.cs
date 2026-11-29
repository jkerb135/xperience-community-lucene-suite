using System.Reflection;
using System.Runtime.CompilerServices;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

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
    private static readonly IndexFieldCatalogResult Fields = new(["Content", "Summary", "Title"], true);
    private static readonly IndexFieldCatalogResult NoFields = new([], true);
    private static readonly IndexFieldCatalogResult Unreadable = new([], false);

    private static StoredIndexSettings Saved(string? fieldWeights = """{"Title":2,"Summary":1.5}""") =>
        new(fieldWeights, 0.5, 4, 25.5, 15, 5, 3, new DateTime(2026, 11, 27, 9, 0, 0, 250, DateTimeKind.Utc));

    [Fact]
    public void StoredSettings_RoundTripThroughTheForm()
    {
        var stored = Saved();

        var model = IndexSettingsEditMapping.FromStored(stored);

        Assert.Empty(IndexSettingsEditMapping.Validate(model, stored, Fields));
        Assert.Equal(stored with { LastModified = null }, IndexSettingsEditMapping.ToStored(model));
        Assert.Equal((0.5m, 4, 25.5m, 15, 5, 3), (model.SynonymWeight, model.SynonymMaxExpansions, model.RuleMaxBoostFactor, model.FacetValuesPerDimension, model.SuggestionMaxResults, model.SuggestionMinInputLength));
        Assert.False(IndexSettingsEditMapping.IsStale(model.LoadedVersion, stored));
        Assert.True(IndexSettingsEditMapping.IsStale(model.LoadedVersion, stored with { LastModified = stored.LastModified!.Value.AddMilliseconds(1) }));
    }

    [Fact]
    public void AnIndexWithoutARow_OpensEmpty_AndARowCreatedSinceMakesTheFormStale()
    {
        var model = IndexSettingsEditMapping.FromStored(StoredIndexSettings.None);

        Assert.Equal((string.Empty, string.Empty), (model.FieldWeights, model.LoadedVersion));
        Assert.Equal(new decimal?[] { null, null }, [model.SynonymWeight, model.RuleMaxBoostFactor]);
        Assert.Equal(new int?[] { null, null, null, null }, [model.SynonymMaxExpansions, model.FacetValuesPerDimension, model.SuggestionMaxResults, model.SuggestionMinInputLength]);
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

        Assert.Empty(IndexSettingsEditMapping.Validate(model, Saved(), NoFields));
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
    public void OutOfRangeNumbers_AreRefused_OnTheirOwnField(string property, string path)
    {
        var model = new IndexSettingsEditModel();
        object outOfRange = property switch
        {
            nameof(IndexSettingsEditModel.SynonymWeight) => (object)1.5m,
            nameof(IndexSettingsEditModel.RuleMaxBoostFactor) => 1m,
            _ => 0,
        };
        typeof(IndexSettingsEditModel).GetProperty(property)!.SetValue(model, outOfRange);

        var error = Assert.Single(IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, Fields));

        Assert.Equal(path, error.Path);
        Assert.Equal(property, IndexSettingsEditMapping.FieldOf(error.Path));
    }

    [Theory]
    [InlineData("""{"Title":0}""", "fieldWeights.Title")]
    [InlineData("""{"Title":101}""", "fieldWeights.Title")]
    [InlineData("""{"Title":1,"title":2}""", "fieldWeights.title")]
    [InlineData("""["Title"]""", "fieldWeights")]
    public void InvalidFieldWeights_AreRefused_ByTheStoredValueRules(string fieldWeights, string path)
    {
        var errors = IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { FieldWeights = fieldWeights }, StoredIndexSettings.None, Fields);

        Assert.Equal(path, Assert.Single(errors).Path);
        Assert.Equal(nameof(IndexSettingsEditModel.FieldWeights), IndexSettingsEditMapping.FieldOf(path));
    }

    [Fact]
    public void FiftyOneFields_AreRefused()
    {
        string json = "{" + string.Join(",", Enumerable.Range(1, 51).Select(i => $"\"F{i}\":1")) + "}";

        var errors = IndexSettingsEditMapping.Validate(new IndexSettingsEditModel { FieldWeights = json }, StoredIndexSettings.None, Fields);

        Assert.Contains(errors, error => error.Path == "fieldWeights" && error.Message.Contains("50", StringComparison.Ordinal));
    }

    [Fact]
    public void AFieldTheIndexDoesNotHave_IsRefusedByName_MatchedOrdinally()
    {
        var model = new IndexSettingsEditModel { FieldWeights = """{"Title":2,"Body":1,"summary":1}""" };

        var errors = IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, Fields);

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
            Assert.Equal([new RuleError("fieldWeights", IndexSettingsEditMapping.RebuildMessage)], IndexSettingsEditMapping.Validate(changed, stored, catalog));

            // Re-serialized differently, but the same names, order and weights: not a change, so the field check is skipped.
            var unchanged = new IndexSettingsEditModel { FieldWeights = """{ "Title": 2.0, "Body": 1 }""", SynonymWeight = 0.25m, FacetValuesPerDimension = 7 };
            Assert.Empty(IndexSettingsEditMapping.Validate(unchanged, stored, catalog));

            var reordered = new IndexSettingsEditModel { FieldWeights = """{"Body":1,"Title":2}""" };
            Assert.NotEmpty(IndexSettingsEditMapping.Validate(reordered, stored, catalog));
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
            "Searched fields in priority order. The first field is the result title. Leave empty to use the site defaults: Title (2), Content (1).",
            IndexSettingsEditMapping.FieldWeightsExplanation(options, "shop"));
        Assert.Equal("Leave empty to use the site default (0.8).", IndexSettingsEditMapping.DefaultText(0.8));
        Assert.Equal("Leave empty to use the site default (20).", IndexSettingsEditMapping.DefaultText(20));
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
    /// <summary>A LuceneIndex carrying only its name (LuceneIndex has only an internal constructor; the code under test reads nothing else).</summary>
    public static LuceneIndex Named(string name)
    {
        var index = (LuceneIndex)RuntimeHelpers.GetUninitializedObject(typeof(LuceneIndex));
        typeof(LuceneIndex).GetField("<IndexName>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(index, name);
        return index;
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
