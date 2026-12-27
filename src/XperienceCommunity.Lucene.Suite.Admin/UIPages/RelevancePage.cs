using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Chat;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "relevance",
    uiPageType: typeof(RelevancePage),
    name: "{$lucenesuite.admin.relevance.name$}",
    templateName: "@xperience-community/lucene-suite/Relevance",
    order: 60,
    Icon = Icons.StarSemi)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The relevance grades of one index's searches and the NDCG baseline they give, per ranking method.</summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class RelevancePage(
    ILuceneIndexManager indexManager,
    IServiceProvider serviceProvider,
    IUIPermissionEvaluator permissionEvaluator,
    TimeProvider clock) : Page<RelevanceClientProperties>
{
    /// <summary>Most frequent searches Add top searches proposes.</summary>
    internal const int TopSearchCount = 20;

    /// <summary>Days of searches Add top searches reads, today included.</summary>
    internal const int TopSearchDays = 30;

    /// <summary>Identifier of the index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>Repeats the section's index check: Kentico validates only the requested page.</summary>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <inheritdoc />
    public override async Task<RelevanceClientProperties> ConfigureTemplateProperties(RelevanceClientProperties properties)
    {
        var index = indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.");
        properties.CanManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_RELEVANCE)).Succeeded;
        properties.Languages = SearchLanguageChoice.OfIndex(serviceProvider, index);
        properties.RankingMethods = RankingMethodOption.Of(serviceProvider.GetRequiredService<RankingMethodRegistry>());
        // The options name the standard ranking with an empty identifier, as the index settings do.
        string? saved = serviceProvider.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(index.IndexName).RankingMethod;
        properties.CanDraft = properties.CanManage && serviceProvider.GetRequiredService<AiReviewService>().IsAvailable(index.IndexName);
        properties.IndexRankingMethod = saved is null || string.Equals(saved, StandardRankingMethod.Identifier, StringComparison.OrdinalIgnoreCase) ? string.Empty : saved;
        return properties;
    }

    /// <summary>The listed searches with their grades and scores, and the baseline, for a language and ranking method.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RelevanceMeasureResult>> Measure(RelevanceMeasureArguments arguments, CancellationToken cancellationToken)
    {
        if (Language(arguments.Language, out string? languageName) is { } error)
        {
            return ResponseFrom(new RelevanceMeasureResult { Error = error });
        }

        return ResponseFrom(await BuildMeasure(serviceProvider.GetRequiredService<SuiteRelevance>(), Grades(), IndexName(), languageName, arguments.Method, cancellationToken));
    }

    /// <summary>The top results of a search, as the admin preview shows them, with their stored grades; records nothing.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RelevanceSearchResult>> Search(RelevanceQueryArguments arguments, CancellationToken cancellationToken)
    {
        var (error, indexName, languageName, query, hits) = await RunSearch(arguments, cancellationToken);
        return ResponseFrom(error is not null
            ? new RelevanceSearchResult { Error = error }
            : new RelevanceSearchResult
            {
                Query = query,
                Results = Results(hits, serviceProvider.GetRequiredService<SuiteItemLookup>().TitleField(indexName), Rows(Grades(), indexName, languageName, query)),
            });
    }

    /// <summary>
    /// Drafts grades for the top results of a search with the site's AI service, when the index has AI review on. The service gets the masked search
    /// and the titles and summaries of the results the panel shows (public documents only); the drafts are returned, never saved.
    /// </summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RELEVANCE)]
    public async Task<ICommandResponse<RelevanceDraftResult>> DraftGrades(RelevanceQueryArguments arguments, CancellationToken cancellationToken)
    {
        var review = serviceProvider.GetRequiredService<AiReviewService>();
        if (IndexName() is { } name && !review.IsAvailable(name))
        {
            return ResponseFrom(new RelevanceDraftResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.aireview.off") });
        }

        var (error, indexName, _, query, hits) = await RunSearch(arguments, cancellationToken, forAiService: true);
        if (error is not null)
        {
            return ResponseFrom(new RelevanceDraftResult { Error = error });
        }

        var fields = serviceProvider.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(indexName).FieldWeights.Select(weight => weight.Key).ToList();
        return ResponseFrom(await BuildDrafts(review, indexName, query, DraftInputs(hits, fields), cancellationToken));
    }

    /// <summary>Saves the grades of one search: sets the given grades, deletes the cleared ones, and keeps the search listed.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RELEVANCE)]
    public Task<ICommandResponse<RelevanceChangeResult>> SaveGrades(RelevanceSaveArguments arguments) =>
        Task.FromResult(ResponseFrom(Language(arguments.Language, out string? languageName) is { } error
            ? new RelevanceChangeResult { Error = error }
            : Save(Grades(), IndexName(), languageName, arguments.Query, arguments.Grades)));

    /// <summary>Deletes a search with all its grades.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RELEVANCE)]
    public Task<ICommandResponse<RelevanceChangeResult>> DeleteQuery(RelevanceQueryArguments arguments) =>
        Task.FromResult(ResponseFrom(Language(arguments.Language, out string? languageName) is { } error
            ? new RelevanceChangeResult { Error = error }
            : Delete(Grades(), IndexName(), languageName, arguments.Query)));

    /// <summary>The most frequent searches of the last 30 days that are not listed yet, for Add top searches.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<RelevanceTopSearchesResult>> TopSearches(RelevanceLanguageArguments arguments)
    {
        if (IndexName() is not { } indexName)
        {
            return Task.FromResult(ResponseFrom(new RelevanceTopSearchesResult { Error = IndexMissing }));
        }

        if (Language(arguments.Language, out string? languageName) is { } error)
        {
            return Task.FromResult(ResponseFrom(new RelevanceTopSearchesResult { Error = error }));
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return Task.FromResult(ResponseFrom(new RelevanceTopSearchesResult
        {
            Searches = BuildTopSearches(serviceProvider.GetRequiredService<SearchReportService>(), Grades(), indexName, languageName, today),
        }));
    }

    /// <summary>Lists the picked searches for grading; a search already listed is left as it is.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RELEVANCE)]
    public Task<ICommandResponse<RelevanceChangeResult>> AddTopSearches(RelevanceAddArguments arguments) =>
        Task.FromResult(ResponseFrom(Language(arguments.Language, out string? languageName) is { } error
            ? new RelevanceChangeResult { Error = error }
            : Add(Grades(), IndexName(), languageName, arguments.Queries)));

    /// <summary>The listed searches of an index and language with their grade counts, scored by <paramref name="method"/>.</summary>
    /// <param name="relevance">Scores the searches.</param>
    /// <param name="grades">The grade table.</param>
    /// <param name="indexName">The page's index; null when it is gone.</param>
    /// <param name="languageName">The language; null for searches of every language.</param>
    /// <param name="method">A ranking method's identifier; empty for the standard ranking, null for the index's own.</param>
    /// <param name="cancellationToken">Cancels the searches.</param>
    /// <returns>The rows ordered by search, and the baseline; <see cref="RelevanceMeasureResult.Error"/> when the index is gone or the method is not registered.</returns>
    internal static async Task<RelevanceMeasureResult> BuildMeasure(SuiteRelevance relevance, IInfoProvider<RelevanceGradeInfo> grades, string? indexName,
        string? languageName, string? method, CancellationToken cancellationToken)
    {
        if (indexName is null)
        {
            return new RelevanceMeasureResult { Error = IndexMissing };
        }

        SuiteRelevanceMeasure measure;
        try
        {
            measure = await relevance.MeasureAsync(indexName, method == string.Empty ? StandardRankingMethod.Identifier : method, languageName, cancellationToken);
        }
        catch (ArgumentException)
        {
            return new RelevanceMeasureResult { Error = LuceneSuiteAdminResources.Format("lucenesuite.admin.relevance.unknownmethod", method) };
        }

        var scores = measure.Searches.ToDictionary(score => score.Query, StringComparer.Ordinal);
        return new RelevanceMeasureResult
        {
            RankingMethod = string.Equals(measure.RankingMethod, StandardRankingMethod.Identifier, StringComparison.OrdinalIgnoreCase) ? string.Empty : measure.RankingMethod,
            MeanNdcg = measure.MeanNdcg,
            ScoredSearches = measure.Searches.Count(score => score.Ndcg is not null),
            Rows = [.. Rows(grades, indexName, languageName, null)
                .GroupBy(row => row.QueryText, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new RelevanceRow
                {
                    Query = group.Key,
                    GradedResults = group.Count(row => row.ItemGuid is not null && !row.IsDraft),
                    Drafts = group.Count(row => row.ItemGuid is not null && row.IsDraft),
                    Ndcg = scores.GetValueOrDefault(group.Key)?.Ndcg,
                    // The listing row is written when a search is added or saved, so the latest of the item rows is the last grading.
                    LastGraded = group.Where(row => row.ItemGuid is not null).Select(row => (DateTime?)row.LastModified).Max(),
                })],
        };
    }

    /// <summary>
    /// Saves the grades of one search of <paramref name="indexName"/>: a grade sets (or replaces) the item's row, a null grade deletes it, items not
    /// given are left as they are, and the search stays listed. The search text is stored in the form the reports use.
    /// </summary>
    /// <param name="grades">The grade table; each change writes its own row, so CI/CD and the event log see it.</param>
    /// <param name="indexName">The page's index; null when it is gone.</param>
    /// <param name="languageName">The language; null for a search of every language.</param>
    /// <param name="query">The search as typed or listed.</param>
    /// <param name="changes">The changed grades.</param>
    /// <returns>The number of grades set; <see cref="RelevanceChangeResult.Error"/> (nothing saved) for a missing index, an empty search, or a grade outside 0 to 3.</returns>
    internal static RelevanceChangeResult Save(IInfoProvider<RelevanceGradeInfo> grades, string? indexName, string? languageName, string? query,
        IReadOnlyList<RelevanceGradeChange>? changes)
    {
        if (indexName is null)
        {
            return new RelevanceChangeResult { Error = IndexMissing };
        }

        string text = QueryScrubber.Normalize(query);
        if (text.Length == 0)
        {
            return new RelevanceChangeResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.relevance.noquery") };
        }

        changes ??= [];
        if (changes.Any(change => change.ItemGuid == Guid.Empty || change.Grade is < RelevanceGradeInfo.MinGrade or > RelevanceGradeInfo.MaxGrade))
        {
            return new RelevanceChangeResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.relevance.invalidgrade") };
        }

        var existing = Rows(grades, indexName, languageName, text).ToDictionary(row => row.ItemGuid ?? Guid.Empty);
        if (!existing.ContainsKey(Guid.Empty))
        {
            grades.Set(Row(indexName, languageName, text, null, 0, false));
        }

        int saved = 0;
        // The last change of an item wins.
        foreach (var change in changes.GroupBy(change => change.ItemGuid).Select(group => group.Last()))
        {
            var row = existing.GetValueOrDefault(change.ItemGuid);
            if (change.Grade is not { } grade)
            {
                if (row is not null)
                {
                    grades.Delete(row);
                }

                continue;
            }

            row ??= Row(indexName, languageName, text, change.ItemGuid, grade, change.IsDraft);
            (row.Grade, row.IsDraft) = (grade, change.IsDraft);
            grades.Set(row);
            saved++;
        }

        return new RelevanceChangeResult { Count = saved };
    }

    /// <summary>Deletes a search of <paramref name="indexName"/> with all its grades, row by row so CI/CD and the event log see each.</summary>
    /// <param name="grades">The grade table.</param>
    /// <param name="indexName">The page's index; null when it is gone.</param>
    /// <param name="languageName">The language; null for a search of every language.</param>
    /// <param name="query">The search as listed.</param>
    /// <returns>The number of rows deleted (0 when the search was not listed); <see cref="RelevanceChangeResult.Error"/> only when the index is gone.</returns>
    internal static RelevanceChangeResult Delete(IInfoProvider<RelevanceGradeInfo> grades, string? indexName, string? languageName, string? query)
    {
        if (indexName is null)
        {
            return new RelevanceChangeResult { Error = IndexMissing };
        }

        var rows = Rows(grades, indexName, languageName, QueryScrubber.Normalize(query));
        foreach (var row in rows)
        {
            grades.Delete(row);
        }

        return new RelevanceChangeResult { Count = rows.Count };
    }

    /// <summary>The <see cref="TopSearchCount"/> most frequent searches of the last <see cref="TopSearchDays"/> days that are not listed yet.</summary>
    /// <param name="reports">Reads the daily counts.</param>
    /// <param name="grades">The grade table, for the listed searches.</param>
    /// <param name="indexName">The page's index.</param>
    /// <param name="languageName">The language; null for every language.</param>
    /// <param name="today">The current UTC day.</param>
    /// <returns>The searches, most first; the browse row and searches already listed are left out.</returns>
    internal static IReadOnlyList<RelevanceTopSearch> BuildTopSearches(SearchReportService reports, IInfoProvider<RelevanceGradeInfo> grades, string indexName,
        string? languageName, DateOnly today)
    {
        var listed = Rows(grades, indexName, languageName, null).Select(row => row.QueryText).ToHashSet(StringComparer.Ordinal);
        // Read a few pages' worth, so enough are left after the listed ones are skipped.
        return [.. reports.Queries(indexName, today.AddDays(1 - TopSearchDays), today, QuerySort.Searches, 0, TopSearchCount * 5, default, languageName).Rows
            // The browse row (a search without text) is never graded.
            .Where(row => !string.IsNullOrEmpty(row.QueryText) && !listed.Contains(row.QueryText!))
            .Take(TopSearchCount)
            .Select(row => new RelevanceTopSearch { Query = row.QueryText!, Searches = row.Searches })];
    }

    /// <summary>Lists the given searches of <paramref name="indexName"/> for grading; blank and already listed searches are skipped.</summary>
    /// <param name="grades">The grade table.</param>
    /// <param name="indexName">The page's index; null when it is gone.</param>
    /// <param name="languageName">The language; null for searches of every language.</param>
    /// <param name="queries">The picked searches; at most <see cref="TopSearchCount"/>.</param>
    /// <returns>The number of searches listed; <see cref="RelevanceChangeResult.Error"/> for a missing index or too many searches.</returns>
    internal static RelevanceChangeResult Add(IInfoProvider<RelevanceGradeInfo> grades, string? indexName, string? languageName, IReadOnlyList<string>? queries)
    {
        if (indexName is null)
        {
            return new RelevanceChangeResult { Error = IndexMissing };
        }

        queries ??= [];
        if (queries.Count > TopSearchCount)
        {
            return new RelevanceChangeResult { Error = LuceneSuiteAdminResources.Format("lucenesuite.admin.relevance.toomany", TopSearchCount) };
        }

        var listed = Rows(grades, indexName, languageName, null).Select(row => row.QueryText).ToHashSet(StringComparer.Ordinal);
        int added = 0;
        foreach (string text in queries.Select(QueryScrubber.Normalize).Where(text => text.Length > 0))
        {
            if (listed.Add(text))
            {
                grades.Set(Row(indexName, languageName, text, null, 0, false));
                added++;
            }
        }

        return new RelevanceChangeResult { Count = added };
    }

    /// <summary>The results a draft grades: each item once, with its title and its first stored text of the index's other searched fields as summary.</summary>
    /// <param name="hits">The hits, best first.</param>
    /// <param name="fields">The index's searched fields, the title field first.</param>
    /// <returns>The results in hit order; hits without an ItemGuid are left out.</returns>
    internal static IReadOnlyList<AiGradeInput> DraftInputs(IReadOnlyList<SuiteSearchHit> hits, IReadOnlyList<string> fields)
    {
        var first = hits.Where(hit => hit.ItemGuid is not null).GroupBy(hit => hit.ItemGuid!.Value).ToDictionary(group => group.Key, group => group.First());
        return [.. SuiteItemLookup.FromHits(hits, fields.FirstOrDefault()).Select(item => new AiGradeInput(
            item.ItemGuid,
            item.Title,
            fields.Skip(1).Select(field => first[item.ItemGuid].Fields.GetValueOrDefault(field)?.FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)))
                .FirstOrDefault(text => text is not null)))];
    }

    /// <summary>Drafts grades for <paramref name="results"/> and maps them for the panel.</summary>
    /// <param name="review">Asks the site's AI service.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="query">The search as graded.</param>
    /// <param name="results">The results the panel shows.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The drafts; <see cref="RelevanceDraftResult.Error"/> when AI review is off or has no service, <see cref="RelevanceDraftResult.Failed"/>
    /// when the service failed or did not answer in time.</returns>
    internal static async Task<RelevanceDraftResult> BuildDrafts(AiReviewService review, string indexName, string query, IReadOnlyList<AiGradeInput> results,
        CancellationToken cancellationToken)
    {
        var outcome = await review.DraftGradesAsync(indexName, query, results, cancellationToken);
        return outcome.Status switch
        {
            AiReviewStatus.Off => new RelevanceDraftResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.aireview.off") },
            AiReviewStatus.Failed => new RelevanceDraftResult { Failed = true },
            _ => new RelevanceDraftResult { Grades = [.. outcome.Rows.Select(row => new RelevanceDraft { ItemGuid = row.ItemGuid, Grade = row.Grade })] },
        };
    }

    /// <summary>A search's hits as the grading panel lists them: once per item, with its title, safe link and stored grade.</summary>
    /// <param name="hits">The hits, best first.</param>
    /// <param name="titleField">The index's title field; null shows each item's GUID.</param>
    /// <param name="stored">The search's stored grade rows.</param>
    /// <returns>The results in hit order; hits without an ItemGuid are left out.</returns>
    internal static IReadOnlyList<RelevanceResult> Results(IReadOnlyList<SuiteSearchHit> hits, string? titleField, IEnumerable<RelevanceGradeInfo> stored)
    {
        var grades = stored.Where(row => row.ItemGuid is not null).ToDictionary(row => row.ItemGuid!.Value);
        // The first hit of an item gives its link, as it gives its title.
        var links = hits.Where(hit => hit.ItemGuid is not null).GroupBy(hit => hit.ItemGuid!.Value)
            .ToDictionary(group => group.Key, group => SearchEditMapping.SafeLink(group.First().Fields.GetValueOrDefault(BaseDocumentProperties.URL)?.FirstOrDefault()));
        return [.. SuiteItemLookup.FromHits(hits, titleField).Select(item => new RelevanceResult
        {
            ItemGuid = item.ItemGuid,
            Title = item.Title,
            Url = links[item.ItemGuid],
            Grade = grades.TryGetValue(item.ItemGuid, out var row) ? row.Grade : null,
            IsDraft = row?.IsDraft ?? false,
        })];
    }

    /// <summary>The grade rows of an index and language, of one search or of all.</summary>
    /// <param name="grades">The grade table.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The language; null matches the rows of every language only.</param>
    /// <param name="query">The search in stored form; null for every search.</param>
    /// <returns>The rows; reads the database.</returns>
    private static List<RelevanceGradeInfo> Rows(IInfoProvider<RelevanceGradeInfo> grades, string indexName, string? languageName, string? query)
    {
        var rows = grades.Get()
            .WhereEquals(nameof(RelevanceGradeInfo.IndexName), indexName)
            .And(languageName is null
                ? new WhereCondition().WhereNull(nameof(RelevanceGradeInfo.LanguageName))
                : new WhereCondition().WhereEquals(nameof(RelevanceGradeInfo.LanguageName), languageName));
        return [.. (query is null ? rows : rows.WhereEquals(nameof(RelevanceGradeInfo.QueryText), query)).GetEnumerableTypedResult()];
    }

    /// <summary>A new grade row.</summary>
    private static RelevanceGradeInfo Row(string indexName, string? languageName, string query, Guid? item, int grade, bool draft) =>
        new() { IndexName = indexName, LanguageName = languageName, QueryText = query, ItemGuid = item, Grade = grade, IsDraft = draft };

    /// <summary>The message for a gone index.</summary>
    private static string IndexMissing => LuceneSuiteAdminResources.Get("lucenesuite.admin.relevance.indexmissing");

    /// <summary>Runs a search of the page's index as the admin preview does: public documents only, nothing recorded.</summary>
    /// <param name="arguments">The search and language the client sent.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <param name="forAiService">Whether the results are sent to the AI service, so a filter that asks for a value the admin lacks shows nothing.</param>
    /// <returns>The index, language, search as graded and the top hits; or why the search was refused (missing index, unknown language, blank search).</returns>
    private async Task<(string? Error, string IndexName, string? LanguageName, string Query, IReadOnlyList<SuiteSearchHit> Hits)> RunSearch(
        RelevanceQueryArguments arguments, CancellationToken cancellationToken, bool forAiService = false)
    {
        if (IndexName() is not { } indexName)
        {
            return (IndexMissing, string.Empty, null, string.Empty, []);
        }

        if (Language(arguments.Language, out string? languageName) is { } error)
        {
            return (error, indexName, null, string.Empty, []);
        }

        string query = QueryScrubber.Normalize(arguments.Query);
        if (query.Length == 0)
        {
            return (LuceneSuiteAdminResources.Get("lucenesuite.admin.relevance.noquery"), indexName, languageName, query, []);
        }

        // An admin search reads no member, contact or variant cookie, so it shows public documents only, as the query tester does.
        var response = await serviceProvider.GetRequiredService<SuiteSearchService>().SearchAsync(
            new SuiteSearchRequest
            {
                IndexName = indexName,
                Query = query,
                LanguageName = languageName,
                PageSize = SuiteRelevance.Depth,
                TrackAnalytics = false,
                IsAdminSearch = true,
                IsForAiService = forAiService,
            },
            cancellationToken);
        return (null, indexName, languageName, query, response.Hits);
    }

    /// <summary>The page's index name; null when the index is gone.</summary>
    private string? IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName;

    /// <summary>The grade table, resolved here because its provider is generic.</summary>
    private IInfoProvider<RelevanceGradeInfo> Grades() => serviceProvider.GetRequiredService<IInfoProvider<RelevanceGradeInfo>>();

    /// <summary>The index's spelling of a requested language.</summary>
    /// <param name="requested">The language the client sent; null for every language.</param>
    /// <param name="languageName">The listed name; null for every language.</param>
    /// <returns>Why the language is refused; null when accepted (or the index is gone, which the command reports itself).</returns>
    private string? Language(string? requested, out string? languageName)
    {
        languageName = null;
        if (indexManager.GetIndex(IndexIdentifier) is not { } index)
        {
            return null;
        }

        languageName = SearchLanguageChoice.Accept(index.LanguageNames, requested, out string? error);
        return error;
    }
}

/// <summary>Template properties of the Relevance page.</summary>
public sealed class RelevanceClientProperties : TemplateClientProperties
{
    /// <summary>Whether the user may save and delete grades (Site search → Manage relevance grades); the commands check it again.</summary>
    public bool CanManage { get; set; }

    /// <summary>Whether Draft with AI is offered: the user may manage grades, the index has AI review on, and an AI service is registered.</summary>
    public bool CanDraft { get; set; }

    /// <summary>The index's languages; empty (no choice) when it lists one or none.</summary>
    public IReadOnlyList<SearchLanguageChoice> Languages { get; set; } = [];

    /// <summary>The registered ranking methods, the standard ranking first with an empty identifier.</summary>
    public IReadOnlyList<RankingMethodOption> RankingMethods { get; set; } = [];

    /// <summary>The index's own ranking method; empty for the standard ranking.</summary>
    public string IndexRankingMethod { get; set; } = string.Empty;
}

/// <summary>Requested baseline.</summary>
public sealed class RelevanceMeasureArguments
{
    /// <summary>The language code name; null for searches of every language.</summary>
    public string? Language { get; set; }

    /// <summary>A ranking method's identifier; empty for the standard ranking, null for the index's own.</summary>
    public string? Method { get; set; }
}

/// <summary>The listed searches and the baseline; only <see cref="Error"/> is set when the request is refused.</summary>
public sealed class RelevanceMeasureResult
{
    /// <summary>Why the request is refused; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>The ranking method measured; empty for the standard ranking.</summary>
    public string RankingMethod { get; set; } = string.Empty;

    /// <summary>The mean NDCG@10 of the scored searches; null when none has a score.</summary>
    public double? MeanNdcg { get; set; }

    /// <summary>The searches with a score.</summary>
    public int ScoredSearches { get; set; }

    /// <summary>Every listed search, ordered by text.</summary>
    public IReadOnlyList<RelevanceRow> Rows { get; set; } = [];
}

/// <summary>A listed search.</summary>
public sealed class RelevanceRow
{
    /// <summary>The search, in the form the reports store it.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Its confirmed grades.</summary>
    public int GradedResults { get; set; }

    /// <summary>Its drafted grades not yet confirmed.</summary>
    public int Drafts { get; set; }

    /// <summary>Its NDCG@10; null when no confirmed grade is above 0.</summary>
    public double? Ndcg { get; set; }

    /// <summary>When a grade of it last changed (UTC); null when it has none.</summary>
    public DateTime? LastGraded { get; set; }
}

/// <summary>A search of the page's index in a language.</summary>
public sealed class RelevanceQueryArguments
{
    /// <summary>The search as typed or listed.</summary>
    public string? Query { get; set; }

    /// <summary>The language code name; null for every language.</summary>
    public string? Language { get; set; }
}

/// <summary>A search's top results; only <see cref="Error"/> is set when the request is refused.</summary>
public sealed class RelevanceSearchResult
{
    /// <summary>Why the request is refused; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>The search as graded: trimmed, lower-cased, emails and long numbers masked.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>The top results, best first.</summary>
    public IReadOnlyList<RelevanceResult> Results { get; set; } = [];
}

/// <summary>A search result with its stored grade.</summary>
public sealed class RelevanceResult
{
    /// <summary>The item.</summary>
    public Guid ItemGuid { get; set; }

    /// <summary>Its title (the index's first searched field), or its GUID.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Its link (a root-relative path or an http or https URL); null when the index stores none or it is not safe to follow.</summary>
    public string? Url { get; set; }

    /// <summary>Its stored grade; null when ungraded.</summary>
    public int? Grade { get; set; }

    /// <summary>Whether the stored grade is a draft.</summary>
    public bool IsDraft { get; set; }
}

/// <summary>The drafted grades of a search's results; only <see cref="Error"/> or <see cref="Failed"/> is set when there are none to show.</summary>
public sealed class RelevanceDraftResult
{
    /// <summary>Why drafting was refused.</summary>
    public string? Error { get; set; }

    /// <summary>Whether the AI service failed or did not answer in time; the panel shows a generic message.</summary>
    public bool Failed { get; set; }

    /// <summary>The drafts, for results of the search only.</summary>
    public IReadOnlyList<RelevanceDraft> Grades { get; set; } = [];
}

/// <summary>A drafted grade.</summary>
public sealed class RelevanceDraft
{
    /// <summary>The result's item.</summary>
    public Guid ItemGuid { get; set; }

    /// <summary>0 to 3.</summary>
    public int Grade { get; set; }
}

/// <summary>The grades of one search to save.</summary>
public sealed class RelevanceSaveArguments
{
    /// <summary>The search.</summary>
    public string? Query { get; set; }

    /// <summary>The language code name; null for every language.</summary>
    public string? Language { get; set; }

    /// <summary>The changed grades; items not listed keep theirs.</summary>
    public IReadOnlyList<RelevanceGradeChange>? Grades { get; set; }
}

/// <summary>One item's grade to save.</summary>
public sealed class RelevanceGradeChange
{
    /// <summary>The item.</summary>
    public Guid ItemGuid { get; set; }

    /// <summary>0 to 3; null deletes the item's grade.</summary>
    public int? Grade { get; set; }

    /// <summary>Whether the grade is a draft no person confirmed.</summary>
    public bool IsDraft { get; set; }
}

/// <summary>The outcome of a change; only <see cref="Error"/> is set when nothing was changed.</summary>
public sealed class RelevanceChangeResult
{
    /// <summary>Why nothing was changed.</summary>
    public string? Error { get; set; }

    /// <summary>The grades set, rows deleted or searches listed.</summary>
    public int Count { get; set; }
}

/// <summary>A language of the page's index.</summary>
public sealed class RelevanceLanguageArguments
{
    /// <summary>The language code name; null for every language.</summary>
    public string? Language { get; set; }
}

/// <summary>Searches to offer for grading; only <see cref="Error"/> is set when the request is refused.</summary>
public sealed class RelevanceTopSearchesResult
{
    /// <summary>Why the request is refused.</summary>
    public string? Error { get; set; }

    /// <summary>The searches, most first.</summary>
    public IReadOnlyList<RelevanceTopSearch> Searches { get; set; } = [];
}

/// <summary>A frequent search not listed yet.</summary>
public sealed class RelevanceTopSearch
{
    /// <summary>The search, in the form the reports store it.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Its searches in the last 30 days.</summary>
    public long Searches { get; set; }
}

/// <summary>Searches to list for grading.</summary>
public sealed class RelevanceAddArguments
{
    /// <summary>The language code name; null for every language.</summary>
    public string? Language { get; set; }

    /// <summary>The picked searches.</summary>
    public IReadOnlyList<string>? Queries { get; set; }
}
