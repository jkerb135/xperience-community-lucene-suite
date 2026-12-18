using System.Data;
using System.Globalization;

using Microsoft.Data.SqlClient;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Seeder;

/// <summary>Raw rows generated for a range, with the number of logical searches started per day.</summary>
internal sealed record SeedTraffic(List<RawSearchRow> Searches, List<RawInteractionRow> Interactions, IReadOnlyDictionary<DateOnly, int> LogicalSearches);

/// <summary>Dev-only demo history: contract-faithful raw searches rolled by the real <see cref="RollupEngine"/> and written to SearchDaily and ItemDaily without Kentico.</summary>
internal static class SearchSeeder
{
    public const int PageSize = 10;

    /// <summary>Query texts of no document, searched now and then; most find nothing.</summary>
    internal static readonly string[] OffTopic = ["pizza delivery", "shipping costs", "job openings", "returns policy", "parking", "wifi password"];

    /// <summary>Generates searches for every day in [<paramref name="from"/>, <paramref name="to"/>]; weekends get half of <paramref name="perWeekday"/>.</summary>
    /// <param name="languages">
    /// The index's language code names, as the site records them. With more than one, each search is in the language of the document its text
    /// (or, for a typo, its correction) comes from; a search whose text comes from no document (browse, off-topic and built-in texts) is in one of
    /// them picked in their shares of the documents (equal shares when no document has one). With one or none, searches have no language, as the
    /// site records them.
    /// </param>
    public static SeedTraffic Generate(SeedVocabulary vocabulary, DateOnly from, DateOnly to, int perWeekday, int seed, SuiteAnalyticsOptions options,
        IReadOnlyList<string>? languages = null)
    {
        var random = new Random(seed);
        var texts = vocabulary.Texts.OrderBy(_ => random.Next()).ToList();
        // Zipf-like popularity: weight 1 / rank.
        double[] cumulative = new double[texts.Count];
        for (int i = 0; i < texts.Count; i++)
        {
            cumulative[i] = (i == 0 ? 0 : cumulative[i - 1]) + (1.0 / (i + 1));
        }

        // Typing rows 2–5 s apart, always well inside the text-change window.
        var typingGap = TimeSpan.FromSeconds(Math.Min(2, options.Merge.TextChangeWindow.TotalSeconds / 5));
        var traffic = new SeedTraffic([], [], new Dictionary<DateOnly, int>());
        var perDay = (Dictionary<DateOnly, int>)traffic.LogicalSearches;
        int rowId = 0;
        int interactionId = 0;
        Guid NewGuid()
        {
            var bytes = new byte[16];
            random.NextBytes(bytes);
            return new Guid(bytes);
        }

        // The site limits searches to a language only on an index with several, and records the index's spelling of it.
        // Its own generator, so the searches seeded are the same whatever the languages.
        var languageRandom = new Random(seed);
        int[] shares = languages is { Count: > 1 } ? [.. languages.Select(vocabulary.DocumentsIn)] : [];
        string? LanguageOf(string text) => languages is not { Count: > 1 } ? null
            : languages.FirstOrDefault(name => string.Equals(name, vocabulary.LanguageOf(text), StringComparison.OrdinalIgnoreCase)) ?? Share(languageRandom, languages, shares);

        for (var day = from; day <= to; day = day.AddDays(1))
        {
            int count = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? perWeekday / 2 : perWeekday;
            perDay[day] = count;
            var sessions = Enumerable.Range(0, Math.Max(1, count / 3)).Select(_ => NewGuid()).ToArray();
            var dayStart = RollupScheduler.Midnight(day);
            for (int i = 0; i < count; i++)
            {
                var (text, correction) = PickText(random, texts, cumulative);
                var matches = vocabulary.Match(text);
                var searchId = NewGuid();
                Guid? session = random.NextDouble() < 0.4 ? sessions[random.Next(sessions.Length)] : null;
                // Starts between 00:10 and 23:00 UTC, so the search and its attribution window stay clear of the next day's rollup.
                var at = dayStart.AddSeconds(random.Next(600, 82_800));
                var rows = new List<RawSearchRow>();
                string? language = LanguageOf(correction ?? text);
                RawSearchRow Row(string queryText, int page, bool submit)
                {
                    var row = new RawSearchRow(++rowId, searchId, rows.Count + 1, session, at, "", queryText, page, PageSize, vocabulary.Match(queryText).Count, Latency(random), submit,
                        LanguageName: language);
                    rows.Add(row);
                    at = at.Add(typingGap * (1 + (1.5 * random.NextDouble())));
                    return row;
                }

                if (text.Length > 4)
                {
                    foreach (int length in Prefixes(random, text.Length))
                    {
                        Row(text[..length].TrimEnd(), 1, false);
                    }
                }

                var last = Row(text, 1, random.NextDouble() < 0.15);
                if (matches.Count > PageSize && random.NextDouble() < 0.1)
                {
                    last = Row(text, 2, false);
                }

                // Like the live result check, a typo shows its correction only when the correction finds more.
                var corrected = correction is null ? [] : vocabulary.Match(correction);
                if (correction is not null && corrected.Count > matches.Count)
                {
                    int source = random.NextDouble() < 0.7 ? SearchEventInfo.DidYouMeanSourcePopularSearch : SearchEventInfo.DidYouMeanSourceIndexTerms;
                    rows[^1] = last = last with { DidYouMeanText = correction, DidYouMeanSource = source };
                }

                traffic.Searches.AddRange(rows);
                AddInteractions(random, traffic.Interactions, last, matches, NewGuid, ref interactionId);

                if (last.DidYouMeanText is not null && random.NextDouble() < 0.45)
                {
                    // The visitor follows the suggestion: a new search that names the one that showed it.
                    var accepted = new RawSearchRow(++rowId, NewGuid(), 1, session, at.AddSeconds(random.Next(3, 20)), "", correction!, 1, PageSize, corrected.Count, Latency(random), true,
                        DidYouMeanOf: searchId, LanguageName: language);
                    traffic.Searches.Add(accepted);
                    perDay[day]++;
                    AddInteractions(random, traffic.Interactions, accepted, corrected, NewGuid, ref interactionId);
                }
            }
        }

        return traffic;
    }

    /// <summary>Rolls each day with the real engine; returns every day's query and item KPIs.</summary>
    public static DailyRollup Roll(SeedTraffic traffic, string indexName, SuiteAnalyticsOptions options)
    {
        var settings = RollupSettings.From(options);
        var searches = traffic.Searches.Select(row => row with { IndexName = indexName }).ToList();
        var days = traffic.LogicalSearches.Keys.Order()
            .Select(day => RollupEngine.Roll(day, searches.Where(row => DateOnly.FromDateTime(row.ReceivedUtc) == day), traffic.Interactions.Where(row => DateOnly.FromDateTime(row.ReceivedUtc) == day), settings))
            .ToList();
        return new DailyRollup(days.SelectMany(day => day.Kpis).ToList(), days.SelectMany(day => day.Items).ToList());
    }

    /// <summary>Refuses unless <paramref name="confirm"/> is the target's database name.</summary>
    public static void Confirm(string connectionString, string? confirm)
    {
        string catalog = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (string.IsNullOrEmpty(catalog) || !string.Equals(confirm, catalog, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Set LUCENESUITE_SEED_CONFIRM to the target database name ('{catalog}') to seed or clear it.");
        }
    }

    /// <summary>The <paramref name="days"/> days ending before the first day that real data or the rollup job can own.</summary>
    public static (DateOnly From, DateOnly To) Range(SqlConnection connection, SqlTransaction? transaction, string indexName, int days, DateOnly today)
    {
        if (!int.TryParse(Scalar(connection, transaction, "SELECT KeyValue FROM CMS_SettingsKey WHERE KeyName = @key", ("@key", AnalyticsModuleInstaller.VersionKeyName)) as string, out int version) || version < 8)
        {
            throw new InvalidOperationException("Lucene Suite analytics (installer version 8 or later) is not installed in the target database.");
        }

        var limits = new List<DateOnly> { today };
        if (DateOnly.TryParseExact(Scalar(connection, transaction, "SELECT KeyValue FROM CMS_SettingsKey WHERE KeyName = @key", ("@key", AnalyticsModuleInstaller.WatermarkKeyName)) as string, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var watermark))
        {
            limits.Add(watermark.AddDays(1));
        }

        if (Scalar(connection, transaction, "SELECT MIN(ReceivedUtc) FROM LuceneSuite_SearchEvent") is DateTime earliestRaw)
        {
            limits.Add(DateOnly.FromDateTime(earliestRaw));
        }

        if (Scalar(connection, transaction, "SELECT MIN(Day) FROM LuceneSuite_SearchDaily WHERE IndexName = @index", ("@index", indexName)) is DateTime firstDaily)
        {
            limits.Add(DateOnly.FromDateTime(firstDaily));
        }

        var to = limits.Min().AddDays(-1);
        return (to.AddDays(1 - days), to);
    }

    /// <summary>The language code names the Kentico Lucene index lists in the database, in the order they were added; empty when it lists none or the Lucene tables do not exist.</summary>
    public static IReadOnlyList<string> Languages(SqlConnection connection, SqlTransaction? transaction, string indexName)
    {
        using var command = new SqlCommand(
            """
            IF OBJECT_ID('KenticoLucene_LuceneIndexLanguageItem') IS NOT NULL
                SELECT l.LuceneIndexLanguageItemName FROM KenticoLucene_LuceneIndexLanguageItem l
                JOIN KenticoLucene_LuceneIndexItem i ON i.LuceneIndexItemId = l.LuceneIndexLanguageItemIndexItemId
                WHERE i.LuceneIndexItemIndexName = @index ORDER BY l.LuceneIndexLanguageItemID
            """, connection, transaction);
        command.Parameters.AddWithValue("@index", indexName);
        var names = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>
    /// Seeds the range under the rollup lock in one serializable transaction, and, when there is no rollup watermark, sets it to the day before the job's first day (the earliest raw search day, or today);
    /// returns the range and the SearchDaily and ItemDaily rows written.
    /// <paramref name="rollup"/> gets the range and the index's languages (<see cref="Languages"/>); a row outside the range or index, or with a
    /// language the site would not record for the index, writes nothing and throws.
    /// </summary>
    public static (DateOnly From, DateOnly To, int Rows, int ItemRows) Seed(string connectionString, string indexName, int days, DateOnly today,
        Func<DateOnly, DateOnly, IReadOnlyList<string>, DailyRollup> rollup)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(days, 400);
        using var rollupLock = RollupLock.TryAcquire(connectionString) ?? throw new InvalidOperationException("The rollup job holds the rollup lock; try again when it has finished.");
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        var (from, to) = Range(connection, transaction, indexName, days, today);
        foreach (string table in (string[])["LuceneSuite_SearchDaily", "LuceneSuite_ItemDaily"])
        {
            if ((int)Scalar(connection, transaction, $"SELECT COUNT(*) FROM {table} WHERE IndexName = @index AND Day BETWEEN @from AND @to", ("@index", indexName), ("@from", Day(from)), ("@to", Day(to)))! > 0)
            {
                throw new InvalidOperationException($"{table} already has rows for '{indexName}' between {from:yyyy-MM-dd} and {to:yyyy-MM-dd}.");
            }
        }

        var languages = Languages(connection, transaction, indexName);
        var (kpis, items) = rollup(from, to, languages);
        if (kpis.Any(kpi => kpi.Day < from || kpi.Day > to || kpi.IndexName != indexName) || items.Any(item => item.Day < from || item.Day > to || item.IndexName != indexName))
        {
            throw new InvalidOperationException("Generated rows fall outside the seed range or index.");
        }

        // An index with several languages records each search's language; one with a single language records none.
        bool Foreign(string? language) => languages.Count > 1 ? !languages.Contains(language ?? "", StringComparer.Ordinal) : language is not null;
        if (kpis.Any(kpi => Foreign(kpi.LanguageName)) || items.Any(item => Foreign(item.LanguageName)))
        {
            throw new InvalidOperationException($"Generated rows of '{indexName}' must carry one of its languages ({string.Join(", ", languages)}) when it lists several, and none otherwise.");
        }

        BulkCopy(connection, transaction, "LuceneSuite_SearchDaily", ToTable(kpis));
        BulkCopy(connection, transaction, "LuceneSuite_ItemDaily", ToTable(items));
        // Reports call every day after the watermark not final, and with no watermark and no raw searches the job never sets one.
        // With no watermark the job has rolled nothing, so every daily row is seeded and its first day will be the earliest raw day (or today):
        // the days before that are final, and the job still rolls every live day.
        var firstLive = Scalar(connection, transaction, "SELECT MIN(ReceivedUtc) FROM LuceneSuite_SearchEvent") is DateTime earliestRaw && DateOnly.FromDateTime(earliestRaw) < today
            ? DateOnly.FromDateTime(earliestRaw)
            : today;
        Scalar(connection, transaction, "UPDATE CMS_SettingsKey SET KeyValue = @day WHERE KeyName = @key AND TRY_CONVERT(date, NULLIF(KeyValue, ''), 23) IS NULL",
            ("@day", firstLive.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("@key", AnalyticsModuleInstaller.WatermarkKeyName));
        transaction.Commit();
        return (from, to, kpis.Count, items.Count);
    }

    /// <summary>Deletes the index's SearchDaily and ItemDaily rows in the range under the rollup lock, in one transaction; returns SearchDaily rows deleted per day and the ItemDaily rows deleted.</summary>
    public static (SortedDictionary<DateOnly, int> Daily, int Items) Clear(string connectionString, string indexName, DateOnly from, DateOnly to)
    {
        using var rollupLock = RollupLock.TryAcquire(connectionString) ?? throw new InvalidOperationException("The rollup job holds the rollup lock; try again when it has finished.");
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        int items = (int)Scalar(connection, transaction, "DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = @index AND Day BETWEEN @from AND @to; SELECT @@ROWCOUNT", ("@index", indexName), ("@from", Day(from)), ("@to", Day(to)))!;
        var perDay = new SortedDictionary<DateOnly, int>();
        using (var command = new SqlCommand("DELETE FROM LuceneSuite_SearchDaily OUTPUT deleted.Day WHERE IndexName = @index AND Day BETWEEN @from AND @to", connection, transaction))
        {
            command.Parameters.AddWithValue("@index", indexName);
            command.Parameters.AddWithValue("@from", Day(from));
            command.Parameters.AddWithValue("@to", Day(to));
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var day = DateOnly.FromDateTime(reader.GetDateTime(0));
                perDay[day] = perDay.GetValueOrDefault(day) + 1;
            }
        }

        transaction.Commit();
        return (perDay, items);
    }

    /// <summary>Picks the next search text: browse, off-topic, a vocabulary text by popularity, or a typo of one.</summary>
    /// <returns>The text, and for a typo the vocabulary text it misspells (null otherwise).</returns>
    /// <summary>One of <paramref name="languages"/>, picked with the chance of its share; equal chances when every share is 0.</summary>
    /// <param name="random">The generator.</param>
    /// <param name="languages">The index's languages.</param>
    /// <param name="shares">Each language's document count, in the same order.</param>
    /// <returns>The picked language.</returns>
    private static string Share(Random random, IReadOnlyList<string> languages, int[] shares)
    {
        int total = shares.Sum();
        if (total == 0)
        {
            return languages[random.Next(languages.Count)];
        }

        int pick = random.Next(total);
        for (int i = 0; ; i++)
        {
            pick -= shares[i];
            if (pick < 0)
            {
                return languages[i];
            }
        }
    }

    private static (string Text, string? Correction) PickText(Random random, List<string> texts, double[] cumulative)
    {
        double r = random.NextDouble();
        if (r < 0.02)
        {
            return ("", null);
        }

        if (r < 0.06)
        {
            return (OffTopic[random.Next(OffTopic.Length)], null);
        }

        int index = Array.BinarySearch(cumulative, random.NextDouble() * cumulative[^1]);
        string text = texts[index >= 0 ? index : ~index];
        if (r < 0.14 && text.Length >= 5)
        {
            // A typo: one interior letter dropped.
            int drop = random.Next(1, text.Length - 1);
            string typo = SeedVocabulary.Normalize(text.Remove(drop, 1));
            return (typo, typo == text ? null : text);
        }

        return (text, null);
    }

    private static IEnumerable<int> Prefixes(Random random, int length)
    {
        int first = Math.Min(3, length - 1);
        yield return first;
        if (length > 8 && random.NextDouble() < 0.5)
        {
            yield return random.Next(first + 1, length);
        }
    }

    private static int Latency(Random random)
    {
        // Log-normal: median ≈ 60 ms with a tail past one second.
        double normal = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        return (int)Math.Clamp(Math.Exp(Math.Log(60) + (0.9 * normal)), 1, 20_000);
    }

    private static void AddInteractions(Random random, List<RawInteractionRow> interactions, RawSearchRow last, IReadOnlyList<Guid> matches, Func<Guid> newGuid, ref int id)
    {
        int pageStart = (last.Page - 1) * PageSize;
        int onPage = Math.Min(PageSize, last.ResultCount!.Value - pageStart);
        if (onPage <= 0 || random.NextDouble() >= 0.35)
        {
            return;
        }

        var clickAt = last.ReceivedUtc;
        int clicks = random.NextDouble() < 0.15 ? 2 : 1;
        for (int c = 0; c < clicks; c++)
        {
            int position = pageStart + WeightedRank(random, onPage);
            clickAt = clickAt.AddSeconds(random.Next(5, 60));
            interactions.Add(new RawInteractionRow(++id, last.SearchId, last.Sequence, matches[position - 1], position, SearchInteractionType.Click, newGuid(), clickAt));
        }

        if (random.NextDouble() < 0.08)
        {
            interactions.Add(new RawInteractionRow(++id, last.SearchId, last.Sequence, matches[pageStart], null, SearchInteractionType.Conversion, newGuid(), clickAt.AddMinutes(5)));
        }
    }

    // Rank k in 1..n with weight 1/k: top results are clicked most.
    private static int WeightedRank(Random random, int n)
    {
        double total = Enumerable.Range(1, n).Sum(k => 1.0 / k);
        double pick = random.NextDouble() * total;
        for (int k = 1; k <= n; k++)
        {
            pick -= 1.0 / k;
            if (pick <= 0)
            {
                return k;
            }
        }

        return n;
    }

    private static void BulkCopy(SqlConnection connection, SqlTransaction transaction, string tableName, DataTable table)
    {
        using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction) { DestinationTableName = tableName };
        foreach (DataColumn column in table.Columns)
        {
            bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }

        bulk.WriteToServer(table);
    }

    private static DataTable ToTable(IEnumerable<ItemKpi> items)
    {
        var table = new DataTable();
        table.Columns.Add(nameof(ItemDailyInfo.Day), typeof(DateTime));
        table.Columns.Add(nameof(ItemDailyInfo.IndexName), typeof(string));
        table.Columns.Add(nameof(ItemDailyInfo.ItemGuid), typeof(Guid));
        table.Columns.Add(nameof(ItemDailyInfo.ClickedSearches), typeof(int));
        table.Columns.Add(nameof(ItemDailyInfo.ClickPositionSum), typeof(long));
        table.Columns.Add(nameof(ItemDailyInfo.Conversions), typeof(int));
        table.Columns.Add(nameof(ItemDailyInfo.LanguageName), typeof(string));
        foreach (var item in items)
        {
            table.Rows.Add(RollupScheduler.Midnight(item.Day), item.IndexName, item.ItemGuid, item.ClickedSearches, item.ClickPositionSum, item.Conversions, (object?)item.LanguageName ?? DBNull.Value);
        }

        return table;
    }

    private static DataTable ToTable(IEnumerable<DailyKpi> kpis)
    {
        var table = new DataTable();
        table.Columns.Add(nameof(SearchDailyInfo.Day), typeof(DateTime));
        table.Columns.Add(nameof(SearchDailyInfo.IndexName), typeof(string));
        table.Columns.Add(nameof(SearchDailyInfo.QueryText), typeof(string));
        string[] ints =
        [
            nameof(SearchDailyInfo.Searches), nameof(SearchDailyInfo.ZeroResultSearches), nameof(SearchDailyInfo.SubmittedSearches),
            nameof(SearchDailyInfo.ClickedSearches), nameof(SearchDailyInfo.Clicks),
        ];
        foreach (string column in ints)
        {
            table.Columns.Add(column, typeof(int));
        }

        table.Columns.Add(nameof(SearchDailyInfo.ClickPositionSum), typeof(long));
        foreach (string column in (string[])
            [
                nameof(SearchDailyInfo.ConvertedSearches), nameof(SearchDailyInfo.Conversions), nameof(SearchDailyInfo.SessionCount), .. Enumerable.Range(0, SearchDailyInfo.LatencyBucketCount).Select(i => $"LatencyBucket{i}"),
                nameof(SearchDailyInfo.DidYouMeanShownSearches), nameof(SearchDailyInfo.DidYouMeanAcceptedSearches), nameof(SearchDailyInfo.DidYouMeanHelpedSearches),
                nameof(SearchDailyInfo.DidYouMeanPopularShownSearches), nameof(SearchDailyInfo.DidYouMeanPopularAcceptedSearches), nameof(SearchDailyInfo.DidYouMeanPopularHelpedSearches),
            ])
        {
            table.Columns.Add(column, typeof(int));
        }

        table.Columns.Add(nameof(SearchDailyInfo.DidYouMeanText), typeof(string));
        table.Columns.Add(nameof(SearchDailyInfo.LanguageName), typeof(string));

        foreach (var kpi in kpis)
        {
            table.Rows.Add(
            [
                RollupScheduler.Midnight(kpi.Day), kpi.IndexName, kpi.QueryText, kpi.Searches, kpi.ZeroResultSearches, kpi.SubmittedSearches,
                kpi.ClickedSearches, kpi.Clicks, kpi.ClickPositionSum, kpi.ConvertedSearches, kpi.Conversions, kpi.SessionCount, .. kpi.LatencyBuckets.Cast<object>(),
                kpi.DidYouMeanShownSearches, kpi.DidYouMeanAcceptedSearches, kpi.DidYouMeanHelpedSearches,
                kpi.DidYouMeanPopularShownSearches, kpi.DidYouMeanPopularAcceptedSearches, kpi.DidYouMeanPopularHelpedSearches, (object?)kpi.DidYouMeanText ?? DBNull.Value,
                (object?)kpi.LanguageName ?? DBNull.Value,
            ]);
        }

        return table;
    }

    private static DateTime Day(DateOnly day) => RollupScheduler.Midnight(day);

    private static object? Scalar(SqlConnection connection, SqlTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = new SqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command.ExecuteScalar() is var result and not DBNull ? result : null;
    }
}
