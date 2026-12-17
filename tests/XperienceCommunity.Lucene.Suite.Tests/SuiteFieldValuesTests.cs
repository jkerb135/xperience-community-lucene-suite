using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SuiteFieldValuesTests
{
    [Fact]
    public void Counts_MatchTheLiveDocumentsHoldingEachValue_AcrossSegmentsUpdatesAndDeletes()
    {
        using var reader = DirectoryReader.Open(Index());
        var searcher = new IndexSearcher(reader);
        var values = SuiteFieldValues.Top(reader, "Type", null, 12);

        Assert.All(values, value => Assert.Equal(searcher.Search(new TermQuery(new Term("Type", value.Value)), 1).TotalHits, value.Count));
        Assert.Equal([new SuiteFieldValue("Journal", 13), new SuiteFieldValue("Product", 2)], values);
    }

    // Bug: a rare value the capped list leaves out gets a false warning, or a value only deleted documents had looks fine.
    [Fact]
    public void Missing_AreTheValuesWithoutALiveDocument_WhateverTheListShows()
    {
        using var reader = DirectoryReader.Open(Index());

        Assert.Equal(["Journal"], SuiteFieldValues.Top(reader, "Type", null, 1).Select(value => value.Value));
        Assert.Equal(["Retired", "product", "Workshop"], SuiteFieldValues.Missing(reader, "Type", ["Retired", "Product", "product", "Workshop", "Journal"]));
        Assert.Equal(["Journal"], SuiteFieldValues.Missing(reader, "NoSuchField", ["Journal"]));
    }

    /// <summary>An index of three segments: 13 live Journal and 2 live Product documents; every Retired document is deleted but not merged away.</summary>
    private static RAMDirectory Index()
    {
        var directory = new RAMDirectory();
        var config = new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48)) { MergePolicy = NoMergePolicy.COMPOUND_FILES };
        using (var writer = new IndexWriter(directory, config))
        {
            for (int batch = 0; batch < 3; batch++)
            {
                for (int i = 0; i < 4; i++)
                {
                    writer.AddDocument(Doc($"{batch}-{i}", "Journal"));
                }

                writer.AddDocument(Doc($"{batch}-p", "Product"));
                writer.AddDocument(Doc($"{batch}-r", "Retired"));
                writer.Commit();
            }

            // Kentico updates a document by deleting and re-adding it.
            writer.UpdateDocument(new Term("id", "0-0"), Doc("0-0", "Journal"));
            writer.UpdateDocument(new Term("id", "1-p"), Doc("1-p", "Journal"));
            writer.DeleteDocuments(new Term("Type", "Retired"));
            writer.Commit();
        }

        return directory;
    }

    private static Document Doc(string id, string type) =>
    [
        new StringField("id", id, Field.Store.YES),
        new StringField("Type", type, Field.Store.YES),
    ];
}
