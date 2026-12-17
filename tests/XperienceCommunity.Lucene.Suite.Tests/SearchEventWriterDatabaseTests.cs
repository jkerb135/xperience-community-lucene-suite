using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SearchEventWriterDatabaseTests
{
    [DatabaseFact]
    public async Task Writer_OnShutdown_WritesWhatIsStillQueued()
    {
        // The rows are Kentico objects, which exist only once Kentico has started on a database.
        _ = DatabaseTestHost.KenticoServices.Value;
        var queue = LifecycleAndReadOnlyTests.Queue(readOnly: false);
        var searches = new RecordingBulkInfos<SearchEventInfo>();
        var interactions = new RecordingBulkInfos<SearchInteractionInfo>();
        var services = new ServiceCollection()
            .AddSingleton<IInfoProvider<SearchEventInfo>>(searches)
            .AddSingleton<IInfoProvider<SearchInteractionInfo>>(interactions)
            .BuildServiceProvider();
        queue.Enqueue(LifecycleAndReadOnlyTests.Search());
        queue.Enqueue(LifecycleAndReadOnlyTests.Search());
        queue.Enqueue(LifecycleAndReadOnlyTests.Interaction());

        await LifecycleAndReadOnlyTests.RunWriterUntilStopped(LifecycleAndReadOnlyTests.Writer(services, queue));

        Assert.Equal(2, searches.Inserted);
        Assert.Equal(1, interactions.Inserted);
        Assert.Equal(5, searches.LastTimeoutSeconds);
    }

    /// <summary>Counts bulk-inserted rows; every other operation is unsupported.</summary>
    private sealed class RecordingBulkInfos<TInfo> : IInfoProvider<TInfo>, IBulkInfoProvider<TInfo>
        where TInfo : AbstractInfoBase<TInfo>, new()
    {
        /// <summary>Rows inserted so far.</summary>
        public int Inserted { get; private set; }

        /// <summary>Bulk-copy timeout of the last insert.</summary>
        public int? LastTimeoutSeconds { get; private set; }

        /// <summary>Records the rows and the timeout.</summary>
        public void BulkInsert(IEnumerable<TInfo> objects, BulkInsertSettings? settings = null)
        {
            Inserted += objects.Count();
            LastTimeoutSeconds = settings?.BulkCopyTimeout;
        }

        public void BulkUpdate(IEnumerable<KeyValuePair<string, object>> values, IWhereCondition where, bool updateTimestamp) => throw new NotSupportedException();

        public void BulkUpdate(string updateExpression, QueryDataParameters parameters, IWhereCondition where) => throw new NotSupportedException();

        public void BulkDelete(IWhereCondition where, BulkDeleteSettings? settings = null) => throw new NotSupportedException();

        public ObjectQuery<TInfo> Get() => throw new NotSupportedException();

        public void Set(TInfo info) => throw new NotSupportedException();

        public void Delete(TInfo info) => throw new NotSupportedException();
    }
}
