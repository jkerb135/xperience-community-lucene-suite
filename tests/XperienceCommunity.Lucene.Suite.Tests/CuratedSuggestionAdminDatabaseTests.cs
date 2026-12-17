using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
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
        Cleanup();
        try
        {
            var ids = Add(Index, ("alpha", 1), ("bravo", 2), ("charlie", 3), ("delta", 4), ("echo", 5)).Values.ToList();

            var moves = Enumerable.Range(0, 2).Select(worker => Task.Run(() =>
            {
                var random = new Random(worker);
                for (int i = 0; i < 15; i++)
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
        Execute($"DELETE FROM LuceneSuite_CuratedSuggestion WHERE IndexName IN ('{Index}', '{OtherIndex}')");
    }
}
