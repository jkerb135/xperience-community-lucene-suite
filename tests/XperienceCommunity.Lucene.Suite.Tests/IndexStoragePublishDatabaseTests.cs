using Kentico.Xperience.Lucene.Core.Indexing;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// Pins the Kentico.Xperience.Lucene floor the Suite's faceted search depends on: a published index must resolve to
/// the taxonomy holding its documents' ordinals, even when an earlier publish left a stale taxonomy folder behind.
/// </summary>
/// <remarks>A database test only because Kentico's file API (CMS.IO) needs an initialized Kentico container.</remarks>
[Collection(DatabaseCollection.Name)]
public sealed class IndexStoragePublishDatabaseTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lucene-suite-storage-" + Guid.NewGuid().ToString("N"));

    [DatabaseFact]
    public void PublishIndex_WithAStalePublishedTaxonomy_PairsTheIndexWithItsOwnTaxonomy()
    {
        _ = DatabaseTestHost.KenticoServices.Value;
        CreateFolder("i-g0000001-p_False", "rebuilt");
        CreateFolder("i-g0000001-p_False_taxonomy", "rebuilt");
        CreateFolder("i-g0000001-p_True_taxonomy", "stale");
        var context = CreateContext();

        context.PublishIndex(context.GetLastGeneration(false));

        // A missing or stale taxonomy makes FastTaxonomyFacetCounts throw IndexOutOfRangeException on the documents' ordinals.
        var published = context.GetPublishedIndex();
        Assert.Equal(("rebuilt", "rebuilt"), (ReadMarker(published.Path), ReadMarker(published.TaxonomyPath)));
    }

    /// <summary>Creates an index storage folder holding one file with the given text, so a test can tell which folder it was.</summary>
    private void CreateFolder(string name, string marker)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name));
        File.WriteAllText(Path.Combine(folder.FullName, "marker.txt"), marker);
    }

    /// <summary>Reads the text <see cref="CreateFolder"/> put in a folder; throws when the folder does not exist.</summary>
    private static string ReadMarker(string folder) => File.ReadAllText(Path.Combine(folder, "marker.txt"));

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
