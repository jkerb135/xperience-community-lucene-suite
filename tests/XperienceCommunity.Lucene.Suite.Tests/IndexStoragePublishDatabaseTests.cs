using Kentico.Xperience.Lucene.Core.Indexing;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// Pins the Kentico.Xperience.Lucene floor the Suite's faceted search depends on: a publish that renamed the
/// document folder but not the taxonomy folder must still resolve to the taxonomy holding the documents' ordinals.
/// </summary>
/// <remarks>A database test only because Kentico's file API (CMS.IO) needs an initialized Kentico container.</remarks>
[Collection(DatabaseCollection.Name)]
public sealed class IndexStoragePublishDatabaseTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lucene-suite-storage-" + Guid.NewGuid().ToString("N"));

    [DatabaseFact]
    public void PublishedIndex_AfterTaxonomyRenameFailed_ResolvesTheExistingTaxonomyFolder()
    {
        _ = DatabaseTestHost.KenticoServices.Value;
        // The folders a 15.0.5 rebuild left behind when a search reader held the taxonomy folder open during publish.
        Directory.CreateDirectory(Path.Combine(root, "i-g0000001-p_True"));
        Directory.CreateDirectory(Path.Combine(root, "i-g0000001-p_False_taxonomy"));

        var published = CreateContext().GetPublishedIndex();

        // 15.0.5 answers i-g0000001-p_True_taxonomy, a folder that does not exist; the first faceted search then
        // creates it empty and FastTaxonomyFacetCounts throws IndexOutOfRangeException on the documents' ordinals.
        Assert.Equal(("i-g0000001-p_True", "i-g0000001-p_False_taxonomy"), (Path.GetFileName(published.Path), Path.GetFileName(published.TaxonomyPath)));
    }

    /// <summary>Creates the storage context Kentico gives every index, over this test's temporary root.</summary>
    private IndexStorageContext CreateContext()
    {
        var strategyType = typeof(IndexStorageContext).Assembly.GetType("Kentico.Xperience.Lucene.Core.Indexing.GenerationStorageStrategy", throwOnError: true)!;
        // The default strategy is internal; LuceneIndex creates it the same way for every index.
        var strategy = (ILuceneIndexStorageStrategy)Activator.CreateInstance(strategyType, nonPublic: true)!;
        return new IndexStorageContext(strategy, root, new IndexRetentionPolicy(0));
    }

    /// <summary>Deletes this test's temporary index root.</summary>
    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
