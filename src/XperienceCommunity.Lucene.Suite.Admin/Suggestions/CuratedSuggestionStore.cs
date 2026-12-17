using System.Data;

using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Admin.Suggestions;

/// <summary>Where a move puts a curated suggestion in its index's list.</summary>
internal enum CuratedSuggestionMove
{
    /// <summary>First in the list.</summary>
    Top,

    /// <summary>One place up.</summary>
    Up,

    /// <summary>One place down.</summary>
    Down,
}

/// <summary>Reorders the curated suggestions of one index for the admin pages.</summary>
internal static class CuratedSuggestionStore
{
    /// <summary>Shown when the suggestion was deleted, or belongs to another index.</summary>
    internal const string MissingMessage = "The suggestion no longer exists in this index.";

    /// <summary>Shown when Move to top or Move up is used on the first suggestion.</summary>
    internal const string AlreadyFirstMessage = "This suggestion is already first.";

    /// <summary>Shown when Move down is used on the last suggestion.</summary>
    internal const string AlreadyLastMessage = "This suggestion is already last.";

    /// <summary>
    /// Moves a suggestion within its index's list and renumbers the list 1, 2, 3… in its new order, in one transaction that re-reads the list under
    /// an update lock, so two people moving rows at once never lose a row or give two rows one place.
    /// </summary>
    /// <param name="suggestions">Kentico provider of curated suggestions.</param>
    /// <param name="indexName">The index (from the page parameter, never from the client).</param>
    /// <param name="id">The moved suggestion.</param>
    /// <param name="move">Where it goes.</param>
    /// <returns>Null when moved; otherwise the message to show, and nothing changed. Writes each renumbered row with its event log entry and CI/CD file.</returns>
    public static string? Move(IInfoProvider<CuratedSuggestionInfo> suggestions, string indexName, int id, CuratedSuggestionMove move)
    {
        using var scope = new CMSTransactionScope();
        var order = LockIndex(indexName).Select(row => row.Id).ToList();
        int at = order.IndexOf(id);
        if (at < 0)
        {
            return MissingMessage;
        }

        int to = move switch
        {
            CuratedSuggestionMove.Top => 0,
            CuratedSuggestionMove.Up => at - 1,
            _ => at + 1,
        };
        if (to < 0 || to == at)
        {
            return AlreadyFirstMessage;
        }

        if (to >= order.Count)
        {
            return AlreadyLastMessage;
        }

        order.RemoveAt(at);
        order.Insert(to, id);
        var rows = suggestions.Get()
            .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), indexName)
            .GetEnumerableTypedResult()
            .ToDictionary(row => row.CuratedSuggestionID);
        for (int i = 0; i < order.Count; i++)
        {
            var row = rows[order[i]];
            if (row.SortOrder != i + 1)
            {
                row.SortOrder = i + 1;
                suggestions.Set(row);
            }
        }

        scope.Commit();
        return null;
    }

    /// <summary>The index's suggestion identifiers in the order visitors get them: by sort order, then text, then identifier.</summary>
    /// <param name="suggestions">Kentico provider of curated suggestions.</param>
    /// <param name="indexName">The index.</param>
    /// <returns>The identifiers; reads without locking.</returns>
    public static IReadOnlyList<int> Order(IInfoProvider<CuratedSuggestionInfo> suggestions, string indexName) =>
        [.. suggestions.Get()
            .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), indexName)
            .OrderByAscending(nameof(CuratedSuggestionInfo.SortOrder), nameof(CuratedSuggestionInfo.Text), nameof(CuratedSuggestionInfo.CuratedSuggestionID))
            .Column(nameof(CuratedSuggestionInfo.CuratedSuggestionID))
            .GetListResult<int>()];

    /// <summary>Loads a suggestion of the given index.</summary>
    /// <param name="suggestions">Kentico provider of curated suggestions.</param>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <param name="indexName">Index the caller is working in (from the page parameter, never from the client).</param>
    /// <returns>The suggestion, or null when it does not exist, belongs to another index, or the index name is empty.</returns>
    public static CuratedSuggestionInfo? Find(IInfoProvider<CuratedSuggestionInfo> suggestions, int id, string indexName) =>
        indexName.Length == 0
            ? null
            : suggestions.Get()
                .WhereEquals(nameof(CuratedSuggestionInfo.CuratedSuggestionID), id)
                .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), indexName)
                .FirstOrDefault();

    /// <summary>
    /// Reads the index's rows in the order visitors get them and holds an update lock on them, and on the range a new row of the index would
    /// fall in, until the caller's transaction ends.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <returns>Each row's identifier and sort order, in order.</returns>
    private static List<(int Id, int SortOrder)> LockIndex(string indexName) =>
        [.. ConnectionHelper.ExecuteQuery(
                $"""
                SELECT CuratedSuggestionID, SortOrder FROM {CuratedSuggestionInfo.CLASS_NAME.Replace('.', '_')} WITH (UPDLOCK, HOLDLOCK)
                WHERE IndexName = @IndexName
                ORDER BY SortOrder, Text, CuratedSuggestionID
                """,
                new QueryDataParameters { { "@IndexName", indexName } },
                QueryTypeEnum.SQLQuery)
            .Tables[0].Rows.Cast<DataRow>()
            .Select(row => ((int)row["CuratedSuggestionID"], (int)row["SortOrder"]))];
}
