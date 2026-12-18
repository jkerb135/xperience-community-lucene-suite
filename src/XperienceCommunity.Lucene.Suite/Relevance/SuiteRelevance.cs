using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Relevance;

/// <summary>One graded search's score.</summary>
/// <param name="Query">The search, in the form the reports store it.</param>
/// <param name="Ndcg">Its NDCG@<see cref="SuiteRelevance.Depth"/>, 0 to 1; null when no confirmed grade is above 0, so no ranking can be judged.</param>
/// <param name="GradedResults">Its confirmed grades.</param>
public sealed record SuiteRelevanceScore(string Query, double? Ndcg, int GradedResults);

/// <summary>How well an index ranks its graded searches.</summary>
/// <param name="RankingMethod">The ranking method's identifier the searches ran with.</param>
/// <param name="MeanNdcg">The mean NDCG@<see cref="SuiteRelevance.Depth"/> of the searches with a score; null when none has one.</param>
/// <param name="Searches">Every search with a confirmed grade, ordered by text.</param>
public sealed record SuiteRelevanceMeasure(string RankingMethod, double? MeanNdcg, IReadOnlyList<SuiteRelevanceScore> Searches);

/// <summary>
/// The site's relevance baseline: runs each search that a person graded in Site search → Relevance and scores the top results against the
/// confirmed grades with NDCG, so ranking changes can be compared on the site's own content. Drafted grades never count.
/// </summary>
public sealed class SuiteRelevance
{
    /// <summary>The number of top results each search is scored on.</summary>
    public const int Depth = 10;

    private readonly SuiteSearchService search;
    private readonly IInfoProvider<RelevanceGradeInfo> grades;
    private readonly ILuceneIndexManager indexes;
    private readonly IndexSettingsProvider indexSettings;
    private readonly RankingMethodRegistry rankingMethods;

    /// <summary>Creates the measure over the Suite's search.</summary>
    /// <param name="search">Runs the graded searches (never the analytics-capturing service).</param>
    /// <param name="grades">The grade table.</param>
    /// <param name="indexes">Kentico Lucene's indexes.</param>
    /// <param name="indexSettings">Each index's ranking method.</param>
    /// <param name="rankingMethods">The registered ranking methods.</param>
    internal SuiteRelevance(
        SuiteSearchService search,
        IInfoProvider<RelevanceGradeInfo> grades,
        ILuceneIndexManager indexes,
        IndexSettingsProvider indexSettings,
        RankingMethodRegistry rankingMethods)
    {
        (this.search, this.grades, this.indexes, this.indexSettings, this.rankingMethods) = (search, grades, indexes, indexSettings, rankingMethods);
    }

    /// <summary>
    /// The normalized discounted cumulative gain at <paramref name="k"/>: the gain 2^grade − 1 of each of the first <paramref name="k"/> results,
    /// discounted by log2 of its rank + 1, divided by the same sum for every grade of the search in the best order. 1 is the ideal ranking,
    /// 0 finds nothing relevant.
    /// </summary>
    /// <param name="k">How many top results count; at least 1.</param>
    /// <param name="rankedGrades">The grade of each result, best-ranked first; an ungraded result is 0.</param>
    /// <param name="allGrades">Every grade the search has, in any order.</param>
    /// <returns>The NDCG, 0 to 1; 0 when no grade is above 0.</returns>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="k"/> is below 1.</exception>
    public static double Ndcg(int k, IReadOnlyList<int> rankedGrades, IReadOnlyList<int> allGrades)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        ArgumentNullException.ThrowIfNull(rankedGrades);
        ArgumentNullException.ThrowIfNull(allGrades);
        double ideal = Dcg(k, allGrades.OrderDescending());
        return ideal == 0 ? 0 : Dcg(k, rankedGrades) / ideal;
    }

    /// <summary>
    /// Runs every search of <paramref name="indexName"/> with a confirmed grade, as the admin's preview does (public documents only, no analytics),
    /// and scores its top <see cref="Depth"/> results.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <param name="rankingMethod">A registered ranking method's identifier to compare with; null for the index's own.</param>
    /// <param name="languageName">The language whose grades are measured; null for the grades of searches in every language.</param>
    /// <param name="cancellationToken">Cancels the reads and searches.</param>
    /// <returns>The measure; reads the grades from the database and runs one search per graded search.</returns>
    /// <exception cref="ArgumentException">When the index does not exist or the ranking method is not registered.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<SuiteRelevanceMeasure> MeasureAsync(string indexName, string? rankingMethod = null, string? languageName = null, CancellationToken cancellationToken = default)
    {
        string index = Registered(indexName);
        cancellationToken.ThrowIfCancellationRequested();
        var confirmed = grades.Get()
            .WhereEquals(nameof(RelevanceGradeInfo.IndexName), index)
            .And(languageName is null
                ? new WhereCondition().WhereNull(nameof(RelevanceGradeInfo.LanguageName))
                : new WhereCondition().WhereEquals(nameof(RelevanceGradeInfo.LanguageName), languageName))
            .WhereNotNull(nameof(RelevanceGradeInfo.ItemGuid))
            .WhereFalse(nameof(RelevanceGradeInfo.IsDraft))
            .Columns(nameof(RelevanceGradeInfo.QueryText), nameof(RelevanceGradeInfo.ItemGuid), nameof(RelevanceGradeInfo.Grade))
            .GetEnumerableTypedResult()
            .GroupBy(row => row.QueryText, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyDictionary<Guid, int>)group.ToDictionary(row => row.ItemGuid!.Value, row => row.Grade),
                StringComparer.Ordinal);
        return MeasureAsync(index, rankingMethod, languageName, confirmed, cancellationToken);
    }

    /// <summary>Scores <paramref name="confirmed"/> on <paramref name="indexName"/>; see <see cref="MeasureAsync(string, string?, string?, CancellationToken)"/>.</summary>
    /// <param name="indexName">The index, as registered.</param>
    /// <param name="rankingMethod">A ranking method's identifier; null for the index's own.</param>
    /// <param name="languageName">The language searched; null for every language.</param>
    /// <param name="confirmed">The confirmed grades of each search, by item.</param>
    /// <param name="cancellationToken">Cancels the searches.</param>
    /// <returns>The measure.</returns>
    /// <exception cref="ArgumentException">When the ranking method is not registered.</exception>
    internal async Task<SuiteRelevanceMeasure> MeasureAsync(string indexName, string? rankingMethod, string? languageName,
        IReadOnlyDictionary<string, IReadOnlyDictionary<Guid, int>> confirmed, CancellationToken cancellationToken)
    {
        if (rankingMethod is not null && rankingMethods.Find(rankingMethod) is null)
        {
            throw new ArgumentException($"Ranking method '{rankingMethod}' is not registered.", nameof(rankingMethod));
        }

        string method = rankingMethod ?? indexSettings.GetOrDefaults(indexName).RankingMethod ?? StandardRankingMethod.Identifier;
        var scores = new List<SuiteRelevanceScore>();
        foreach (var (query, itemGrades) in confirmed.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            SuiteSearchResponse response;
            // The compared method replaces the index's for these searches only; other searches keep the saved settings.
            using (rankingMethod is null ? null : IndexSettingsProvider.UseOverride(indexName, settings => settings with { RankingMethod = rankingMethod }))
            {
                // An admin search reads no member, contact or variant cookie, so it sees public documents only, as the query tester does.
                response = await search.SearchAsync(
                    new SuiteSearchRequest
                    {
                        IndexName = indexName,
                        Query = query,
                        LanguageName = languageName,
                        PageSize = Depth,
                        TrackAnalytics = false,
                        IsAdminSearch = true,
                    },
                    cancellationToken);
            }

            int[] all = [.. itemGrades.Values];
            int[] ranked = [.. response.Hits.Select(hit => hit.ItemGuid is { } item ? itemGrades.GetValueOrDefault(item) : 0)];
            scores.Add(new SuiteRelevanceScore(query, all.Any(grade => grade > 0) ? Ndcg(Depth, ranked, all) : null, all.Length));
        }

        double[] scored = [.. scores.Where(score => score.Ndcg is not null).Select(score => score.Ndcg!.Value)];
        return new SuiteRelevanceMeasure(method, scored.Length == 0 ? null : scored.Average(), scores);
    }

    /// <summary>The discounted cumulative gain of the first <paramref name="k"/> grades, in rank order.</summary>
    private static double Dcg(int k, IEnumerable<int> grades) =>
        grades.Take(k).Select((grade, index) => (Math.Pow(2, grade) - 1) / Math.Log2(index + 2)).Sum();

    /// <summary>The index's registered name.</summary>
    /// <exception cref="ArgumentException">When no index has <paramref name="indexName"/>.</exception>
    private string Registered(string indexName) =>
        !string.IsNullOrWhiteSpace(indexName) && indexes.GetIndex(indexName) is { } found
            ? found.IndexName
            : throw new ArgumentException($"Lucene index '{indexName}' does not exist.", nameof(indexName));
}
