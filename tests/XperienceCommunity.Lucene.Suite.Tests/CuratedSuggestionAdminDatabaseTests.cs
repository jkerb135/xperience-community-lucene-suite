using CMS.DataEngine;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Synonyms;
using XperienceCommunity.Lucene.Suite.Suggestions;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CuratedSuggestionAdminDatabaseTests
{
    private const string Index = "curated-admin-test";
    private const string OtherIndex = "curated-admin-other";

    // Bug: a move swaps the wrong rows, leaves gaps or two rows on one place, or lets the ends move past the list.
    [DatabaseFact]
    public void Moves_ReorderTheList_KeepItConsecutive_AndTheEndsStay()
    {
        Cleanup();
        try
        {
            var ids = Add(Index, ("alpha", 1), ("bravo", 2), ("charlie", 3), ("delta", 4));

            Assert.Null(CuratedSuggestionStore.Move(Provider, Index, ids["alpha"], CuratedSuggestionMove.Down));
            Assert.Equal(["bravo", "alpha", "charlie", "delta"], Texts(Index));
            Assert.Null(CuratedSuggestionStore.Move(Provider, Index, ids["delta"], CuratedSuggestionMove.Up));
            Assert.Equal(["bravo", "alpha", "delta", "charlie"], Texts(Index));
            Assert.Null(CuratedSuggestionStore.Move(Provider, Index, ids["delta"], CuratedSuggestionMove.Top));
            Assert.Equal(["delta", "bravo", "alpha", "charlie"], Texts(Index));
            Assert.Equal([1, 2, 3, 4], SortOrders(Index));

            var before = Rows(Index).Select(row => (row.CuratedSuggestionID, row.SortOrder, row.LastModified)).ToList();
            Assert.Equal(CuratedSuggestionStore.AlreadyFirstMessage, CuratedSuggestionStore.Move(Provider, Index, ids["delta"], CuratedSuggestionMove.Up));
            Assert.Equal(CuratedSuggestionStore.AlreadyFirstMessage, CuratedSuggestionStore.Move(Provider, Index, ids["delta"], CuratedSuggestionMove.Top));
            Assert.Equal(CuratedSuggestionStore.AlreadyLastMessage, CuratedSuggestionStore.Move(Provider, Index, ids["charlie"], CuratedSuggestionMove.Down));
            Assert.Equal(before, Rows(Index).Select(row => (row.CuratedSuggestionID, row.SortOrder, row.LastModified)).ToList());
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: rows with one order value (as CI/CD or code can leave them) move in an order visitors don't get, or stay tied.
    [DatabaseFact]
    public void Moves_OfRowsWithEqualOrderValues_FollowTheOrderVisitorsGet()
    {
        Cleanup();
        try
        {
            var ids = Add(Index, ("bravo", 5), ("alpha", 5), ("charlie", 5), ("zulu", 2));
            Assert.Equal(["zulu", "alpha", "bravo", "charlie"], Texts(Index));

            Assert.Null(CuratedSuggestionStore.Move(Provider, Index, ids["alpha"], CuratedSuggestionMove.Down));

            Assert.Equal(["zulu", "bravo", "alpha", "charlie"], Texts(Index));
            Assert.Equal([1, 2, 3, 4], SortOrders(Index));
            Assert.Equal(CuratedSuggestionStore.Order(Provider, Index), Rows(Index).Select(row => row.CuratedSuggestionID));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a row deleted meanwhile, or a row of another index posted to this listing, is moved or breaks the list.
    [DatabaseFact]
    public void Move_RefusesADeletedRowAndARowOfAnotherIndex_AndChangesNothing()
    {
        Cleanup();
        try
        {
            var ids = Add(Index, ("alpha", 1), ("bravo", 2));
            var other = Add(OtherIndex, ("other one", 1), ("other two", 2));
            Provider.Delete(Provider.Get().WhereEquals(nameof(CuratedSuggestionInfo.CuratedSuggestionID), ids["alpha"]).First());

            Assert.Equal(CuratedSuggestionStore.MissingMessage, CuratedSuggestionStore.Move(Provider, Index, ids["alpha"], CuratedSuggestionMove.Down));
            Assert.Equal(CuratedSuggestionStore.MissingMessage, CuratedSuggestionStore.Move(Provider, Index, other["other two"], CuratedSuggestionMove.Up));

            Assert.Equal(["bravo"], Texts(Index));
            Assert.Equal(["other one", "other two"], Texts(OtherIndex));
            Assert.Null(CuratedSuggestionStore.Find(Provider, other["other one"], Index));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: two people moving rows at once both read the old order, so a row is lost or two rows share a place.
    [DatabaseFact]
    public async Task ConcurrentMoves_NeverLoseARow_OrGiveTwoRowsOnePlace()
    {
        await LeaveTestContext();
        Cleanup();
        try
        {
            var ids = Add(Index, ("alpha", 1), ("bravo", 2), ("charlie", 3), ("delta", 4), ("echo", 5)).Values.ToList();

            var moves = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
            {
                var random = new Random(worker);
                for (int i = 0; i < 25; i++)
                {
                    CuratedSuggestionStore.Move(Provider, Index, ids[random.Next(ids.Count)], (CuratedSuggestionMove)random.Next(3));
                }
            }));
            await Task.WhenAll(moves);

            Assert.Equal([1, 2, 3, 4, 5], SortOrders(Index));
            Assert.Equal(ids.Order(), Rows(Index).Select(row => row.CuratedSuggestionID).Order());
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: an add lands mid-list, a duplicate in the same language or a blocked text is stored, or a text is refused for another language's copy.
    [DatabaseFact]
    public async Task Save_AddsAtTheEnd_AndRefusesDuplicatesInTheSameLanguageAndBlockedTexts()
    {
        await LeaveTestContext();
        Cleanup();
        try
        {
            Add(Index, ("alpha", 3), ("bravo", 7));
            var blocks = await SuggestionSource.LoadBlocks(Blocklist, Index, CancellationToken.None);

            var (added, error) = CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("Gift  cards"));
            Assert.Null(error);
            Assert.Equal(("Gift  cards", "gift cards", 8, true, null), (added!.Text, added.MatchKey, added.SortOrder, added.Enabled, added.LanguageName));

            // Same language (every language), other case and punctuation: a duplicate. Another language: a different suggestion.
            Assert.Equal(CuratedSuggestionStore.DuplicateMessage, CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("GIFT cards!")).Error);
            Assert.Null(CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("gift cards", "en")).Error);
            Assert.Equal(CuratedSuggestionStore.DuplicateMessage, CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("Gift Cards", "en")).Error);
            Assert.Null(CuratedSuggestionStore.Save(Provider, blocks, OtherIndex, null, null, Values("gift cards")).Error);

            // The blocklist suggestions read, exact and by word.
            Blocklist.Set(new BlockedSuggestionInfo { IndexName = Index, Text = "Cheap stuff", MatchKey = "cheap stuff", MatchMode = BlockedSuggestionInfo.MatchModeExact });
            Blocklist.Set(new BlockedSuggestionInfo { IndexName = Index, Text = "rubbish", MatchKey = "rubbish", MatchMode = BlockedSuggestionInfo.MatchModeWord });
            blocks = await SuggestionSource.LoadBlocks(Blocklist, Index, CancellationToken.None);
            Assert.Equal(CuratedSuggestionStore.BlockedMessage, CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("cheap STUFF")).Error);
            Assert.Equal(CuratedSuggestionStore.BlockedMessage, CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("Rubbish bins")).Error);
            Assert.Null(CuratedSuggestionStore.Save(Provider, blocks, Index, null, null, Values("cheap stuff deals")).Error);

            Assert.Equal(["alpha", "bravo", "Gift  cards", "gift cards", "cheap stuff deals"], Texts(Index));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: an edit overwrites someone else's change, saves a row of another index, or counts the row as its own duplicate; a move makes the form stale.
    [DatabaseFact]
    public void Save_EditsOnlyAnUpToDateRowOfThisIndex_AndAMoveNeverMakesTheFormStale()
    {
        Cleanup();
        try
        {
            var ids = Add(Index, ("alpha", 1), ("bravo", 2));
            var other = Add(OtherIndex, ("other", 1));
            string token = CuratedSuggestionStore.VersionOf(Stored(ids["alpha"]));

            Assert.Null(CuratedSuggestionStore.Move(Provider, Index, ids["alpha"], CuratedSuggestionMove.Down));
            var (saved, error) = CuratedSuggestionStore.Save(Provider, [], Index, ids["alpha"], token, Values("ALPHA", enabled: false));
            Assert.Null(error);
            Assert.Equal(("ALPHA", false, 2), (saved!.Text, saved.Enabled, saved.SortOrder));

            // The token the form loaded before that save is now out of date.
            Assert.Equal(CuratedSuggestionStore.ConcurrencyMessage, CuratedSuggestionStore.Save(Provider, [], Index, ids["alpha"], token, Values("alpha 2")).Error);
            Assert.Equal(CuratedSuggestionStore.DuplicateMessage, CuratedSuggestionStore.Save(Provider, [], Index, ids["bravo"], CuratedSuggestionStore.VersionOf(Stored(ids["bravo"])), Values("alpha")).Error);
            Assert.Equal(CuratedSuggestionStore.MissingMessage, CuratedSuggestionStore.Save(Provider, [], Index, other["other"], CuratedSuggestionStore.VersionOf(Stored(other["other"])), Values("mine")).Error);
            Assert.Equal(["bravo", "ALPHA"], Texts(Index));
            Assert.Equal(["other"], Texts(OtherIndex));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the 101st suggestion is added, or a full index refuses edits.
    [DatabaseFact]
    public void Save_RefusesTheSuggestionPastTheLimit_ButEditsAFullIndex()
    {
        Cleanup();
        try
        {
            AddMany(Index, CuratedSuggestionInfo.MaxPerIndex);
            int first = CuratedSuggestionStore.Order(Provider, Index)[0];

            Assert.Equal(CuratedSuggestionStore.LimitMessage, CuratedSuggestionStore.Save(Provider, [], Index, null, null, Values("one too many")).Error);
            Assert.Null(CuratedSuggestionStore.Save(Provider, [], Index, first, CuratedSuggestionStore.VersionOf(Stored(first)), Values("renamed")).Error);
            Assert.Equal(CuratedSuggestionInfo.MaxPerIndex, Rows(Index).Count);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: two adds at one below the limit both count 99 and both insert, so the index holds 101.
    [DatabaseFact]
    public async Task Save_WaitsForAnotherAddInProgress_AndCountsAfterIt()
    {
        await LeaveTestContext();
        Cleanup();
        try
        {
            AddMany(Index, CuratedSuggestionInfo.MaxPerIndex - 1);
            Task<(CuratedSuggestionInfo? Saved, string? Error)> late;
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                // Another add that has counted 99 under the same lock and not yet inserted.
                using (var count = new SqlCommand($"SELECT COUNT(*) FROM LuceneSuite_CuratedSuggestion WITH (UPDLOCK, HOLDLOCK, INDEX({AnalyticsModuleInstaller.CuratedSuggestionIndexName})) WHERE IndexName = '{Index}'", connection, transaction))
                {
                    Assert.Equal(CuratedSuggestionInfo.MaxPerIndex - 1, (int)count.ExecuteScalar());
                }

                late = Task.Run(() => CuratedSuggestionStore.Save(Provider, [], Index, null, null, Values("late")));
                await Task.Delay(1000);
                Assert.False(late.IsCompleted);

                using (var insert = new SqlCommand(InsertSql(Index, "first", CuratedSuggestionInfo.MaxPerIndex), connection, transaction))
                {
                    insert.ExecuteNonQuery();
                }

                transaction.Commit();
            }

            Assert.Equal(CuratedSuggestionStore.LimitMessage, (await late).Error);
            Assert.Equal(CuratedSuggestionInfo.MaxPerIndex, Rows(Index).Count);
        }
        finally
        {
            Cleanup();
        }
    }

    private static IInfoProvider<BlockedSuggestionInfo> Blocklist => KenticoServices.Value.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>();

    private static CuratedSuggestionValues Values(string text, string? language = null, bool enabled = true) =>
        new(text.Trim(), SynonymEngine.MatchKey(text), language, enabled);

    private static CuratedSuggestionInfo Stored(int id) => Provider.Get().WhereEquals(nameof(CuratedSuggestionInfo.CuratedSuggestionID), id).First();

    /// <summary>Stores <paramref name="count"/> rows in one statement.</summary>
    private static void AddMany(string index, int count) =>
        Execute(string.Join(";", Enumerable.Range(1, count).Select(i => InsertSql(index, $"text {i}", i))));

    private static string InsertSql(string index, string text, int sortOrder) =>
        $"INSERT INTO LuceneSuite_CuratedSuggestion (CuratedSuggestionGuid, IndexName, LanguageName, Text, MatchKey, Enabled, SortOrder, LastModified) "
        + $"VALUES (NEWID(), '{index}', NULL, '{text}', '{text}', 1, {sortOrder}, GETDATE())";

    private static IInfoProvider<CuratedSuggestionInfo> Provider => KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();

    /// <summary>Stores enabled rows for every language and returns their identifiers by text.</summary>
    private static Dictionary<string, int> Add(string index, params (string Text, int SortOrder)[] rows)
    {
        var ids = new Dictionary<string, int>();
        foreach (var (text, sortOrder) in rows)
        {
            var info = new CuratedSuggestionInfo { IndexName = index, Text = text, MatchKey = SynonymEngine.MatchKey(text), Enabled = true, SortOrder = sortOrder };
            Provider.Set(info);
            ids[text] = info.CuratedSuggestionID;
        }

        return ids;
    }

    /// <summary>The index's rows in the order visitors get them.</summary>
    private static List<CuratedSuggestionInfo> Rows(string index) =>
        [.. Provider.Get()
            .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), index)
            .OrderByAscending(nameof(CuratedSuggestionInfo.SortOrder), nameof(CuratedSuggestionInfo.Text))
            .GetEnumerableTypedResult()];

    private static List<string> Texts(string index) => [.. Rows(index).Select(row => row.Text)];

    private static List<int> SortOrders(string index) => [.. Rows(index).Select(row => row.SortOrder)];

    private static void Cleanup()
    {
        _ = KenticoServices.Value;
        Execute($"DELETE FROM LuceneSuite_CuratedSuggestion WHERE IndexName IN ('{Index}', '{OtherIndex}'); DELETE FROM LuceneSuite_BlockedSuggestion WHERE IndexName = '{Index}'");
    }
}
