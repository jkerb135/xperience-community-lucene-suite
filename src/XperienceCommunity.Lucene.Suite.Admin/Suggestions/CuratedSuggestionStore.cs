using System.Data;

using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Admin.Suggestions;

/// <summary>The checked values of a curated suggestion, ready to store.</summary>
/// <param name="Text">The trimmed text.</param>
/// <param name="MatchKey">The text's match key.</param>
/// <param name="LanguageName">The language as the index lists it; null for every language.</param>
/// <param name="Enabled">Whether visitors are offered it.</param>
internal sealed record CuratedSuggestionValues(string Text, string MatchKey, string? LanguageName, bool Enabled);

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

/// <summary>Checks, adds, edits and reorders the curated suggestions of one index for the admin pages.</summary>
internal static class CuratedSuggestionStore
{
    /// <summary>Shown when the same text is already a suggestion of the index in the same language.</summary>
    internal static string DuplicateMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.duplicate");

    /// <summary>Shown when the blocklist keeps the text back, so visitors would never get it.</summary>
    internal static string BlockedMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.blocked");

    /// <summary>Shown when an add would pass the most suggestions an index has.</summary>
    internal static string LimitMessage => LuceneSuiteAdminResources.Format("lucenesuite.admin.suggestions.limit", CuratedSuggestionInfo.MaxPerIndex);

    /// <summary>Shown when the suggestion changed after the form loaded it.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.concurrency");

    /// <summary>Shown when the suggestion was deleted, or belongs to another index.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.missing");

    /// <summary>Shown when Move to top or Move up is used on the first suggestion.</summary>
    internal static string AlreadyFirstMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.alreadyfirst");

    /// <summary>Shown when Move down is used on the last suggestion.</summary>
    internal static string AlreadyLastMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.alreadylast");

    /// <summary>
    /// Checks the form values without reading the database: the text (see <see cref="SuggestionText.Check"/>) and the language, which must be
    /// <see cref="CuratedSuggestionEditModel.EveryLanguage"/> or one the index lists.
    /// </summary>
    /// <param name="text">The text as entered.</param>
    /// <param name="languageName">The chosen language value.</param>
    /// <param name="indexLanguages">The languages the index lists.</param>
    /// <param name="enabled">Whether visitors are offered it.</param>
    /// <returns>The values to store and no error, or no values and the message to show.</returns>
    public static (CuratedSuggestionValues? Values, string? Error) Validate(string? text, string? languageName, IEnumerable<string> indexLanguages, bool enabled)
    {
        var (checkedText, error) = SuggestionText.Check(text, CuratedSuggestionInfo.TextMaxLength);
        if (checkedText is null)
        {
            return (null, error);
        }

        if (string.IsNullOrEmpty(languageName))
        {
            return (null, LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.field.language.required"));
        }

        string? listed = null;
        if (languageName != CuratedSuggestionEditModel.EveryLanguage)
        {
            listed = SearchLanguageChoice.Accept(indexLanguages, languageName, out string? languageError);
            if (languageError is not null)
            {
                return (null, LuceneSuiteAdminResources.Format("lucenesuite.admin.suggestions.field.language.notheld", languageName));
            }
        }

        return (new CuratedSuggestionValues(checkedText.Text, checkedText.MatchKey, listed, enabled), null);
    }

    /// <summary>Why saving these values would be refused for reasons that need the database: a duplicate in the same language, or the blocklist.</summary>
    /// <param name="suggestions">Kentico provider of curated suggestions.</param>
    /// <param name="blocks">The index's blocklist, as suggestions read it.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="editedId">The edited suggestion, which is not its own duplicate; null when adding.</param>
    /// <param name="values">Checked values.</param>
    /// <returns>The message to show; null when the values can be saved.</returns>
    public static string? Conflict(
        IInfoProvider<CuratedSuggestionInfo> suggestions,
        IReadOnlyCollection<SuggestionBlock> blocks,
        string indexName,
        int? editedId,
        CuratedSuggestionValues values) =>
        SuggestionEngine.IsBlocked(values.MatchKey, blocks) ? BlockedMessage
        : suggestions.Get()
            .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), indexName)
            .WhereEquals(nameof(CuratedSuggestionInfo.LanguageName), values.LanguageName)
            .WhereEquals(nameof(CuratedSuggestionInfo.MatchKey), values.MatchKey)
            .WhereNotEquals(nameof(CuratedSuggestionInfo.CuratedSuggestionID), editedId ?? 0)
            .TopN(1)
            .Column(nameof(CuratedSuggestionInfo.CuratedSuggestionID))
            .Any() ? DuplicateMessage
        : null;

    /// <summary>
    /// Adds a suggestion at the end of the index's list, or changes an existing one's text, language and Enabled flag, in one transaction that
    /// holds an update lock on the index's rows: an add is refused at <see cref="CuratedSuggestionInfo.MaxPerIndex"/> rows, so two adds at one
    /// below the limit never both pass, and every check is repeated under the lock.
    /// </summary>
    /// <param name="suggestions">Kentico provider of curated suggestions.</param>
    /// <param name="blocks">The index's blocklist, as suggestions read it.</param>
    /// <param name="indexName">The index (from the page parameter, never from the client).</param>
    /// <param name="editedId">The edited suggestion; null to add one.</param>
    /// <param name="loadedVersion">The edited suggestion's <see cref="VersionOf"/> when the form loaded it; ignored when adding.</param>
    /// <param name="values">Checked values.</param>
    /// <returns>The saved row and no error, or no row and the message to show; writes the row, its event log entry and its CI/CD file.</returns>
    public static (CuratedSuggestionInfo? Saved, string? Error) Save(
        IInfoProvider<CuratedSuggestionInfo> suggestions,
        IReadOnlyCollection<SuggestionBlock> blocks,
        string indexName,
        int? editedId,
        string? loadedVersion,
        CuratedSuggestionValues values)
    {
        using var scope = new CMSTransactionScope();
        var order = LockIndex(indexName);
        CuratedSuggestionInfo? info;
        if (editedId is { } id)
        {
            info = Find(suggestions, id, indexName);
            if (info is null)
            {
                return (null, MissingMessage);
            }

            if (VersionOf(info) != loadedVersion)
            {
                return (null, ConcurrencyMessage);
            }
        }
        else
        {
            if (order.Count >= CuratedSuggestionInfo.MaxPerIndex)
            {
                return (null, LimitMessage);
            }

            info = new CuratedSuggestionInfo { IndexName = indexName, SortOrder = order.Count == 0 ? 1 : order.Max(row => row.SortOrder) + 1 };
        }

        if (Conflict(suggestions, blocks, indexName, editedId, values) is { } conflict)
        {
            return (null, conflict);
        }

        info.Text = values.Text;
        info.MatchKey = values.MatchKey;
        info.LanguageName = values.LanguageName;
        info.Enabled = values.Enabled;
        suggestions.Set(info);
        scope.Commit();
        return (info, null);
    }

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

    /// <summary>The warning shown after saving a text that finds no results today.</summary>
    /// <param name="text">The saved text.</param>
    /// <returns>The message.</returns>
    public static string NoResultsMessage(string text) =>
        LuceneSuiteAdminResources.Format("lucenesuite.admin.suggestions.noresults", text);

    /// <summary>
    /// Whether a saved suggestion finds no results today: one search in its language, as a visitor's page in that language searches, which is not
    /// recorded in Search reports.
    /// </summary>
    /// <param name="searchService">The Suite's search.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="values">The saved values.</param>
    /// <returns>True only when the search ran and found nothing; a failed search says nothing, so it never stops or spoils a save.</returns>
    public static async Task<bool> FindsNothingAsync(ISuiteSearchService searchService, string indexName, CuratedSuggestionValues values)
    {
        try
        {
            return (await searchService.SearchAsync(new SuiteSearchRequest
            {
                IndexName = indexName,
                Query = values.Text,
                LanguageName = values.LanguageName,
                PageSize = 1,
                TrackAnalytics = false,
                IsAdminSearch = true,
            })).TotalHits == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The version token an edit form carries: the fields the form edits. A move changes only the order, so it never makes an open form out of date.
    /// </summary>
    /// <param name="suggestion">The stored suggestion.</param>
    /// <returns>The token.</returns>
    public static string VersionOf(CuratedSuggestionInfo suggestion) =>
        $"{suggestion.Enabled}|{suggestion.LanguageName}|{suggestion.Text}";

    /// <summary>
    /// Takes an update lock on the index's entries of the unique (index, language, match key) key, and on the range a new row of the index would
    /// fall in, until the caller's transaction ends; then reads the index's rows in the order visitors get them. Every add, edit and move takes
    /// this lock first, so they run one after another per index, and a lock on that one index range never blocks or deadlocks another index.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <returns>Each row's identifier and sort order, in order.</returns>
    private static List<(int Id, int SortOrder)> LockIndex(string indexName)
    {
        string table = CuratedSuggestionInfo.CLASS_NAME.Replace('.', '_');
        return [.. ConnectionHelper.ExecuteQuery(
                $"""
                SELECT COUNT(*) FROM {table} WITH (UPDLOCK, HOLDLOCK, INDEX({AnalyticsModuleInstaller.CuratedSuggestionIndexName})) WHERE IndexName = @IndexName;
                SELECT CuratedSuggestionID, SortOrder FROM {table} WHERE IndexName = @IndexName ORDER BY SortOrder, Text, CuratedSuggestionID;
                """,
                new QueryDataParameters { { "@IndexName", indexName } },
                QueryTypeEnum.SQLQuery)
            .Tables[1].Rows.Cast<DataRow>()
            .Select(row => ((int)row["CuratedSuggestionID"], (int)row["SortOrder"]))];
    }
}
