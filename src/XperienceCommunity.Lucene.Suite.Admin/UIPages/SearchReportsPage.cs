using System.Globalization;

using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Reports.Insights;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Chat;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Suggestions;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "reports",
    uiPageType: typeof(SearchReportsPage),
    name: "{$lucenesuite.admin.reports.name$}",
    templateName: "@xperience-community/lucene-suite/SearchReports",
    order: 50,
    Icon = Icons.Graph)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Search analytics of one index over a UTC day range, read from the daily rollups.</summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class SearchReportsPage(
    ILuceneIndexManager indexManager,
    IServiceProvider serviceProvider,
    IOptions<SuiteSearchOptions> options,
    TimeProvider clock,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator) : Page<SearchReportsClientProperties>
{
    /// <summary>Default rows per page of the query table.</summary>
    internal const int QueryPageSize = 25;

    /// <summary>Rows per page the query table accepts.</summary>
    internal static readonly int[] QueryPageSizes = [10, 25, 50];

    /// <summary>Default rows per page of the clicked-items table (the card's top 10).</summary>
    internal const int ItemPageSize = 10;

    private const string DayFormat = "yyyy-MM-dd";

    // The AI review kinds the client sends.
    private const string AiReviewNoResults = "noResults";
    private const string AiReviewSynonyms = "synonyms";
    private const string AiReviewSuggestions = "suggestions";

    /// <summary>Identifier of the reported Lucene index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>Repeats the section's index check: Kentico validates only the requested page.</summary>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <inheritdoc />
    public override async Task<SearchReportsClientProperties> ConfigureTemplateProperties(SearchReportsClientProperties properties)
    {
        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        properties.Today = Day(today);
        properties.MaxDays = (int)options.Value.Analytics.Retention.DailyRetention.TotalDays;
        properties.CanManageRules = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_RULES)).Succeeded;
        properties.CanManageSynonyms = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded;
        properties.QueryTesterPath = pageLinkGenerator.GetPath<QueryTesterPage>(section);
        properties.RuleCreatePath = pageLinkGenerator.GetPath<RuleCreatePage>(section);
        properties.SynonymCreatePath = pageLinkGenerator.GetPath<SynonymCreatePage>(section);
        properties.SuggestionCreatePath = pageLinkGenerator.GetPath<CuratedSuggestionCreatePage>(section);
        properties.IndexSettingsPath = pageLinkGenerator.GetPath<IndexSettingsEditPage>(section);
        properties.BlockedSuggestionsPath = pageLinkGenerator.GetPath<BlockedSuggestionListingPage>(section);
        string indexName = (indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.")).IndexName;
        // The settings provider is internal to the Suite, so it is resolved here rather than injected through the public constructor.
        var reports = serviceProvider.GetRequiredService<SearchReportService>();
        (properties.DidYouMeanOff, properties.DidYouMeanSince) = DidYouMeanState(serviceProvider.GetRequiredService<IndexSettingsProvider>(), reports, indexName);
        properties.Endpoints = Endpoints(reports, indexName, today, properties.MaxDays);
        var languages = reports.RetainedLanguages(indexName);
        properties.Languages = SearchLanguageChoice.Describe(serviceProvider.GetRequiredService<IInfoProvider<ContentLanguageInfo>>(), languages.LanguageNames);
        properties.HasSearchesWithoutLanguage = languages.HasUnlimitedSearches;
        properties.Segments = SegmentChoices(serviceProvider.GetRequiredService<IInfoProvider<SegmentInfo>>());
        // Each review is a paid call that sends masked search text off the site, so it is offered only to users who may manage relevance.
        properties.AiReview = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_RELEVANCE)).Succeeded
            && serviceProvider.GetRequiredService<AiReviewService>().IsAvailable(indexName);
        return properties;
    }

    /// <summary>Every report segment as a choice, enabled or not (a disabled segment keeps its history); reads the segments.</summary>
    /// <param name="segments">The segment provider.</param>
    /// <returns>The choices ordered by name ignoring case, with names and dates only.</returns>
    internal static IReadOnlyList<SearchReportsSegmentChoice> SegmentChoices(IInfoProvider<SegmentInfo> segments) =>
        [.. segments.Get()
            .Columns(nameof(SegmentInfo.SegmentID), nameof(SegmentInfo.DisplayName), nameof(SegmentInfo.Enabled), nameof(SegmentInfo.RecordedSinceUtc))
            .GetEnumerableTypedResult()
            .OrderBy(segment => segment.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(segment => segment.SegmentID)
            .Select(segment => new SearchReportsSegmentChoice
            {
                Id = segment.SegmentID,
                Name = segment.DisplayName,
                Enabled = segment.Enabled,
                RecordedSince = segment.RecordedSinceUtc is { } since ? Day(DateOnly.FromDateTime(since)) : null,
            })];

    /// <summary>Reads the client's segment choice; a missing, empty or "0" choice is all searches.</summary>
    /// <param name="segment">The segment's ID as text.</param>
    /// <param name="segmentId">The segment to report on; 0 for all searches and when the choice is invalid.</param>
    /// <returns>A message when the choice is not a whole number of at least 0; null when it is. Whether the segment exists is checked by the report service.</returns>
    internal static string? TrySegment(string? segment, out int segmentId)
    {
        segmentId = 0;
        if (string.IsNullOrEmpty(segment))
        {
            return null;
        }

        return int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out segmentId)
            ? null
            : LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.segment.invalid");
    }

    /// <summary>The endpoints with searches of the index over the whole retention window, so the source choices stay put while the range changes.</summary>
    /// <param name="reports">The report service of the daily rollups.</param>
    /// <param name="indexName">The reported index.</param>
    /// <param name="today">Today's UTC day, the window's last day.</param>
    /// <param name="maxDays">Days kept (Retention:DailyRetention), the window's length.</param>
    /// <returns>The endpoint names, ordered ignoring case; empty when the index has only page searches.</returns>
    internal static IReadOnlyList<string> Endpoints(SearchReportService reports, string indexName, DateOnly today, int maxDays) =>
        reports.Sources(indexName, today.AddDays(1 - maxDays), today).Endpoints;

    /// <summary>Reads the client's source choice; a missing choice is every source.</summary>
    /// <param name="source">The structured choice: kind all, pages or endpoint, and the endpoint's name for an endpoint.</param>
    /// <param name="result">The source to report on; <see cref="SuiteSearchSource.All"/> when the choice is invalid.</param>
    /// <returns>A message for an unknown kind or a blank or too long endpoint name; null when the choice is valid.</returns>
    internal static string? TrySource(SearchReportsSource? source, out SuiteSearchSource result)
    {
        result = SuiteSearchSource.All;
        switch (source?.Kind)
        {
            case null or "all":
                return null;
            case "pages":
                result = SuiteSearchSource.Pages;
                return null;
            case "endpoint" when !string.IsNullOrWhiteSpace(source.Endpoint) && source.Endpoint.Length <= SearchEventInfo.EndpointMaxLength:
                result = SuiteSearchSource.Endpoint(source.Endpoint);
                return null;
            case "endpoint":
                return LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.source.endpoint", SearchEventInfo.EndpointMaxLength);
            default:
                return LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.source.unknown");
        }
    }

    /// <summary>
    /// Reads the client's language choice against the languages recorded for the index over the retention window (the choices the page offers);
    /// a missing choice is every language. Reads the daily rollups unless the choice is every language.
    /// </summary>
    /// <param name="language">The structured choice: kind all, none (searches recorded without a language) or language, and the language's code name.</param>
    /// <param name="reports">The report service of the daily rollups.</param>
    /// <param name="indexName">The reported index.</param>
    /// <param name="languageName">The recorded spelling of the chosen language; null for every language and for none.</param>
    /// <param name="withoutLanguage">True when the choice is the searches recorded without a language.</param>
    /// <returns>
    /// A message for an unknown kind, a language not recorded for the index, or none when every search has a language; null when the choice is valid.
    /// An unknown choice is refused rather than read as every language, which would show every language's figures under its name.
    /// </returns>
    internal static string? TryLanguage(SearchReportsLanguage? language, SearchReportService reports, string indexName, out string? languageName, out bool withoutLanguage)
    {
        languageName = null;
        withoutLanguage = false;
        switch (language?.Kind)
        {
            case null or "all":
                return null;
            case "none":
                withoutLanguage = reports.RetainedLanguages(indexName).HasUnlimitedSearches;
                return withoutLanguage ? null : LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.language.nonone");
            case "language":
                languageName = SearchLanguageChoice.Listed(reports.RetainedLanguages(indexName).LanguageNames, language.Name);
                return languageName is null ? LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.language.notrecorded", language.Name) : null;
            default:
                return LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.language.unknown");
        }
    }

    /// <summary>Whether "Did you mean" is off for the index, and the first day its suggestions were measured; reads the index settings and the daily rollups.</summary>
    /// <param name="settings">Effective index settings; Did you mean is off when its "below" threshold is 0.</param>
    /// <param name="reports">The report service of the daily rollups.</param>
    /// <param name="indexName">The reported index.</param>
    /// <returns>The off flag, and the first day (yyyy-MM-dd) with a shown suggestion, or null when none was ever recorded.</returns>
    internal static (bool Off, string? Since) DidYouMeanState(IndexSettingsProvider settings, SearchReportService reports, string indexName) =>
        (settings.GetOrDefaults(indexName).SuggestionDidYouMeanBelow == 0, reports.DidYouMeanSince(indexName) is { } since ? Day(since) : null);

    /// <summary>Overview, trend and latency of the page's index; invalid ranges come back as <see cref="SearchReportsResult.Error"/>.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<SearchReportsResult>> Report(SearchReportsArguments arguments)
    {
        string indexName = (indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.")).IndexName;
        return Task.FromResult(ResponseFrom(Build(serviceProvider.GetRequiredService<SearchReportService>(), indexName, arguments)));
    }

    /// <summary>One page of surfaced queries plus the (other) total; invalid input comes back as <see cref="SearchReportsQueriesResult.Error"/>.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<SearchReportsQueriesResult>> Queries(SearchReportsQueriesArguments arguments)
    {
        string indexName = (indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.")).IndexName;
        return Task.FromResult(ResponseFrom(BuildQueries(serviceProvider.GetRequiredService<SearchReportService>(), indexName, arguments)));
    }

    /// <summary>One page of the items clicked or converted on, with titles from the index; invalid input comes back as <see cref="SearchReportsTopItemsResult.Error"/>.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<SearchReportsTopItemsResult>> TopItems(SearchReportsTopItemsArguments arguments)
    {
        string indexName = (indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.")).IndexName;
        var lookup = serviceProvider.GetRequiredService<SuiteItemLookup>();
        return Task.FromResult(ResponseFrom(BuildTopItems(serviceProvider.GetRequiredService<SearchReportService>(), guids => lookup.Describe(indexName, guids), indexName, arguments)));
    }

    /// <summary>Ranked insight findings of the page's index with links to the fixes that already apply; invalid ranges come back as <see cref="SearchInsightsResult.Error"/>.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<SearchInsightsResult>> Insights(SearchReportsArguments arguments)
    {
        string indexName = (indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.")).IndexName;
        return Task.FromResult(ResponseFrom(BuildInsights(
            serviceProvider.GetRequiredService<SearchInsightService>(),
            id => QueryTesterPage.RuleEditUrl(pageLinkGenerator, IndexIdentifier, id),
            id => QueryTesterPage.SynonymEditUrl(pageLinkGenerator, IndexIdentifier, id),
            indexName,
            arguments)));
    }

    /// <summary>
    /// Reviews the page's index with the site's AI service: no-result searches, synonym ideas or suggestions to block. Refused when the index has
    /// AI review off or no chat client is registered, whatever the client shows; nothing is saved. Needs the Manage relevance permission.
    /// </summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RELEVANCE)]
    public async Task<ICommandResponse<SearchReportsAiReviewResult>> AiReview(SearchReportsAiReviewArguments arguments, CancellationToken cancellationToken)
    {
        string indexName = (indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.")).IndexName;
        return ResponseFrom(await BuildAiReview(serviceProvider.GetRequiredService<AiReviewService>(), serviceProvider.GetRequiredService<SearchReportService>(), indexName,
            arguments, cancellationToken));
    }

    /// <summary>Runs the requested AI review and maps it to the client shape.</summary>
    /// <param name="review">The review service.</param>
    /// <param name="reports">Validates the language choice.</param>
    /// <param name="indexName">The page's index.</param>
    /// <param name="arguments">The kind, range, language and segment; the range and segment are not used for suggestions.</param>
    /// <param name="cancellationToken">The request's cancellation, which the client's Cancel triggers.</param>
    /// <returns>The kind's rows; <see cref="SearchReportsAiReviewResult.Error"/> for invalid input or when AI review is not available;
    /// <see cref="SearchReportsAiReviewResult.Failed"/> when the AI service failed or did not answer in time.</returns>
    internal static async Task<SearchReportsAiReviewResult> BuildAiReview(AiReviewService review, SearchReportService reports, string indexName,
        SearchReportsAiReviewArguments arguments, CancellationToken cancellationToken)
    {
        if (arguments.Kind is not (AiReviewNoResults or AiReviewSynonyms or AiReviewSuggestions))
        {
            return new SearchReportsAiReviewResult { Error = LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.aireview.unknownkind", arguments.Kind) };
        }

        if (!review.IsAvailable(indexName))
        {
            return new SearchReportsAiReviewResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.aireview.off") };
        }

        if (TryLanguage(arguments.Language, reports, indexName, out string? languageName, out bool withoutLanguage) is { } languageError)
        {
            return new SearchReportsAiReviewResult { Error = languageError };
        }

        if (arguments.Kind == AiReviewSuggestions)
        {
            return Mapped(await review.ScreenSuggestionsAsync(indexName, languageName, cancellationToken), rows => new SearchReportsAiReviewResult
            {
                Suggestions = [.. rows.Select(row => new SearchReportsAiFlaggedSuggestion { Suggestion = row.Suggestion, Searches = row.Searches, Reason = Camel(row.Reason.ToString()) })],
            });
        }

        if (!TryDay(arguments.From, out var from) || !TryDay(arguments.To, out var to))
        {
            return new SearchReportsAiReviewResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.dates") };
        }

        if (TrySegment(arguments.Segment, out int segmentId) is { } segmentError)
        {
            return new SearchReportsAiReviewResult { Error = segmentError };
        }

        try
        {
            return arguments.Kind == AiReviewNoResults
                ? Mapped(await review.TriageAsync(indexName, from, to, languageName, withoutLanguage, segmentId, cancellationToken), rows => new SearchReportsAiReviewResult
                {
                    NoResults = [.. rows.Select(row => new SearchReportsAiTriageRow
                    {
                        QueryText = row.Query,
                        HasPlaceholder = HasPlaceholder(row.Query),
                        Searches = row.Searches,
                        Kind = Camel(row.Kind.ToString()),
                        Suggestion = row.Suggestion,
                    })],
                })
                : Mapped(await review.ProposeSynonymsAsync(indexName, from, to, languageName, withoutLanguage, segmentId, cancellationToken), rows => new SearchReportsAiReviewResult
                {
                    Synonyms = [.. rows.Select(row => new SearchReportsAiSynonymIdea { Kind = row.Kind, Input = row.Input, Terms = row.Terms, Fixes = row.Fixes, Searches = row.Searches })],
                });
        }
        catch (ArgumentException exception)
        {
            return new SearchReportsAiReviewResult { Error = QueryTesterPage.ValidationMessage(exception) };
        }

        // A refusal between the check above and the run (the setting just turned off) reads like the check; a failure is only flagged.
        static SearchReportsAiReviewResult Mapped<T>(AiReviewOutcome<T> outcome, Func<IReadOnlyList<T>, SearchReportsAiReviewResult> map) => outcome.Status switch
        {
            AiReviewStatus.Done => map(outcome.Rows),
            AiReviewStatus.Off => new SearchReportsAiReviewResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.aireview.off") },
            _ => new SearchReportsAiReviewResult { Failed = true },
        };

        // The client compares kinds and reasons as camel-case names.
        static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>Keeps a reported query out of this index's suggestions (exact match); the text is re-validated, the index never comes from the client.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<BlockSuggestionResult>> BlockSuggestion(BlockSuggestionArguments arguments)
    {
        // The client confirms in the page's alert region, with Undo, so the command adds no toast.
        var result = Block(serviceProvider.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>(), indexManager.GetIndex(IndexIdentifier)?.IndexName, arguments.Query);
        return Task.FromResult(ResponseFrom(result));
    }

    /// <summary>Undoes a Block suggestion: deletes the entry it created, by ID; the index comes from the page, never the client.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<UnblockSuggestionResult>> UnblockSuggestion(UnblockSuggestionArguments arguments) =>
        Task.FromResult(ResponseFrom(Unblock(serviceProvider.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>(), indexManager.GetIndex(IndexIdentifier)?.IndexName, arguments.Id)));

    /// <summary>Deletes the exact-match entry <paramref name="id"/> of <paramref name="indexName"/>; the delete writes the usual event-log entry.</summary>
    /// <param name="blockedSuggestions">The blocklist provider.</param>
    /// <param name="indexName">The page's index; null when the index is gone.</param>
    /// <param name="id">The ID that <see cref="BlockSuggestion"/> returned.</param>
    /// <returns><see cref="UnblockSuggestionResult.Unblocked"/> when deleted; <see cref="UnblockSuggestionResult.AlreadyRemoved"/> when no such exact entry
    /// exists on this index (another index's ID gets the same answer); <see cref="UnblockSuggestionResult.Error"/> only when the index is gone.</returns>
    internal static UnblockSuggestionResult Unblock(IInfoProvider<BlockedSuggestionInfo> blockedSuggestions, string? indexName, int id)
    {
        if (string.IsNullOrEmpty(indexName))
        {
            return new UnblockSuggestionResult { Error = BlockedSuggestionValidation.IndexMissingMessage };
        }

        var entry = id > 0
            ? blockedSuggestions.Get()
                .WhereEquals(nameof(BlockedSuggestionInfo.BlockedSuggestionID), id)
                .WhereEquals(nameof(BlockedSuggestionInfo.IndexName), indexName)
                .WhereEquals(nameof(BlockedSuggestionInfo.MatchMode), BlockedSuggestionInfo.MatchModeExact)
                .TopN(1)
                .FirstOrDefault()
            : null;
        if (entry is null)
        {
            return new UnblockSuggestionResult { AlreadyRemoved = true, Message = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.unblock.alreadyremoved") };
        }

        blockedSuggestions.Delete(entry);
        return new UnblockSuggestionResult { Unblocked = true, Message = LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.unblock.done", entry.Text) };
    }

    /// <summary>Adds an exact blocklist entry unless one exists; a null <paramref name="indexName"/> means the index is gone.</summary>
    internal static BlockSuggestionResult Block(IInfoProvider<BlockedSuggestionInfo> blockedSuggestions, string? indexName, string? query)
    {
        if (string.IsNullOrEmpty(indexName))
        {
            return new BlockSuggestionResult { Error = BlockedSuggestionValidation.IndexMissingMessage };
        }

        var (entry, error) = BlockedSuggestionValidation.Validate(query, BlockedSuggestionInfo.MatchModeExact);
        if (entry is null)
        {
            return new BlockSuggestionResult { Error = error };
        }

        if (BlockedSuggestionValidation.Exists(blockedSuggestions, indexName, entry.MatchKey, entry.MatchMode))
        {
            return new BlockSuggestionResult { AlreadyBlocked = true, Message = LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.block.already", entry.Text) };
        }

        var stored = BlockedSuggestionValidation.Add(blockedSuggestions, indexName, entry);
        return new BlockSuggestionResult
        {
            Blocked = true,
            Id = stored.BlockedSuggestionID,
            Text = entry.Text,
            Message = LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.block.done", entry.Text),
        };
    }

    /// <summary>Maps one page of <see cref="SearchReportService.Queries"/> to the client shape.</summary>
    internal static SearchReportsQueriesResult BuildQueries(SearchReportService reports, string indexName, SearchReportsQueriesArguments arguments)
    {
        if (!TryDay(arguments.From, out var from) || !TryDay(arguments.To, out var to))
        {
            return new SearchReportsQueriesResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.dates") };
        }

        // Enum.TryParse also accepts numbers; only the names are part of the contract.
        if (int.TryParse(arguments.Sort, out _) || !Enum.TryParse<QuerySort>(arguments.Sort, ignoreCase: true, out var sort) || !Enum.IsDefined(sort))
        {
            return new SearchReportsQueriesResult { Error = LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.unknownsort", arguments.Sort) };
        }

        if (TrySource(arguments.Source, out var source) is { } sourceError)
        {
            return new SearchReportsQueriesResult { Error = sourceError };
        }

        if (TryLanguage(arguments.Language, reports, indexName, out string? languageName, out bool withoutLanguage) is { } languageError)
        {
            return new SearchReportsQueriesResult { Error = languageError };
        }

        if (TrySegment(arguments.Segment, out int segmentId) is { } segmentError)
        {
            return new SearchReportsQueriesResult { Error = segmentError };
        }

        if (arguments.Page < 1)
        {
            return new SearchReportsQueriesResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.page") };
        }

        int pageSize = arguments.PageSize ?? QueryPageSize;
        if (!QueryPageSizes.Contains(pageSize))
        {
            return new SearchReportsQueriesResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.pagesize") };
        }

        try
        {
            long skip = (long)(arguments.Page - 1) * pageSize;
            var page = reports.Queries(indexName, from, to, sort, (int)Math.Min(skip, int.MaxValue), pageSize, source, languageName, withoutLanguage, segmentId);
            return new SearchReportsQueriesResult
            {
                Rows = page.Rows.Select(Row).ToList(),
                Other = page.Other is { } other ? Row(other) : null,
                TotalCount = page.TotalCount,
                PageSize = pageSize,
            };
        }
        catch (ArgumentException exception)
        {
            return new SearchReportsQueriesResult { Error = QueryTesterPage.ValidationMessage(exception) };
        }
    }

    /// <summary>Maps one page of <see cref="SearchReportService.TopItems"/> to the client shape; <paramref name="describe"/> runs once for the page's items, and an item it leaves out gets a null title.</summary>
    internal static SearchReportsTopItemsResult BuildTopItems(
        SearchReportService reports, Func<IReadOnlyCollection<Guid>, IReadOnlyList<SuiteItem>> describe, string indexName, SearchReportsTopItemsArguments arguments)
    {
        if (!TryDay(arguments.From, out var from) || !TryDay(arguments.To, out var to))
        {
            return new SearchReportsTopItemsResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.dates") };
        }

        // Enum.TryParse also accepts numbers; only the names are part of the contract.
        if (int.TryParse(arguments.Sort, out _) || !Enum.TryParse<ItemSort>(arguments.Sort, ignoreCase: true, out var sort) || !Enum.IsDefined(sort))
        {
            return new SearchReportsTopItemsResult { Error = LuceneSuiteAdminResources.Format("lucenesuite.admin.reports.unknownsort", arguments.Sort) };
        }

        if (TrySource(arguments.Source, out var source) is { } sourceError)
        {
            return new SearchReportsTopItemsResult { Error = sourceError };
        }

        if (TryLanguage(arguments.Language, reports, indexName, out string? languageName, out bool withoutLanguage) is { } languageError)
        {
            return new SearchReportsTopItemsResult { Error = languageError };
        }

        if (TrySegment(arguments.Segment, out int segmentId) is { } segmentError)
        {
            return new SearchReportsTopItemsResult { Error = segmentError };
        }

        if (arguments.Page < 1)
        {
            return new SearchReportsTopItemsResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.page") };
        }

        int pageSize = arguments.PageSize ?? ItemPageSize;
        if (!QueryPageSizes.Contains(pageSize))
        {
            return new SearchReportsTopItemsResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.pagesize") };
        }

        try
        {
            long skip = (long)(arguments.Page - 1) * pageSize;
            var page = reports.TopItems(indexName, from, to, sort, (int)Math.Min(skip, int.MaxValue), pageSize, source, languageName, withoutLanguage, segmentId);
            var items = page.Rows.Count == 0 ? [] : describe(page.Rows.Select(row => row.ItemGuid).ToList()).ToDictionary(item => item.ItemGuid);
            return new SearchReportsTopItemsResult
            {
                Rows = page.Rows.Select(row => new SearchReportsItemRow
                {
                    ItemGuid = row.ItemGuid,
                    Title = items.GetValueOrDefault(row.ItemGuid)?.Title,
                    ContentType = items.GetValueOrDefault(row.ItemGuid)?.ContentType,
                    ClickedSearches = row.ClickedSearches,
                    Conversions = row.Conversions,
                    AvgClickPosition = row.AvgClickPosition,
                }).ToList(),
                TotalCount = page.TotalCount,
                PageSize = pageSize,
                ClickedSearches = page.ClickedSearches,
                Conversions = page.Conversions,
            };
        }
        catch (ArgumentException exception)
        {
            return new SearchReportsTopItemsResult { Error = QueryTesterPage.ValidationMessage(exception) };
        }
    }

    /// <summary>Maps <see cref="SearchInsightService.Insights"/> to the client shape; edit URLs come from the page's link generator.</summary>
    internal static SearchInsightsResult BuildInsights(
        SearchInsightService insights, Func<int, string> ruleEditUrl, Func<int, string> synonymEditUrl, string indexName, SearchReportsArguments arguments)
    {
        if (!TryDay(arguments.From, out var from) || !TryDay(arguments.To, out var to))
        {
            return new SearchInsightsResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.dates") };
        }

        if (TrySource(arguments.Source, out var source) is { } sourceError)
        {
            return new SearchInsightsResult { Error = sourceError };
        }

        if (TryLanguage(arguments.Language, insights.Reports, indexName, out string? languageName, out bool withoutLanguage) is { } languageError)
        {
            return new SearchInsightsResult { Error = languageError };
        }

        if (TrySegment(arguments.Segment, out int segmentId) is { } segmentError)
        {
            return new SearchInsightsResult { Error = segmentError };
        }

        try
        {
            var report = insights.Insights(indexName, from, to, source, languageName, withoutLanguage, segmentId);
            return new SearchInsightsResult
            {
                Findings = report.Findings.Select(finding => new SearchInsightRow
                {
                    Kind = finding.Kind.ToString(),
                    QueryText = finding.QueryText,
                    HasPlaceholder = HasPlaceholder(finding.QueryText),
                    Searches = finding.Searches,
                    Affected = finding.Affected,
                    NoResultRate = finding.NoResultRate,
                    Ctr = finding.Ctr,
                    AvgClickPosition = finding.AvgClickPosition,
                    LatencyP95 = Percentile(finding.LatencyP95),
                    PreviousSearches = finding.PreviousSearches,
                    PreviousNoResultRate = finding.PreviousNoResultRate,
                    PreviousCtr = finding.PreviousCtr,
                    AppliedSynonyms = finding.AppliedSynonymIds.Select(id => new SearchInsightSynonym { Id = id, EditUrl = synonymEditUrl(id) }).ToList(),
                    FiredRules = finding.FiredRules.Select(rule => new SearchInsightRule { Id = rule.Id, Name = rule.Name, EditUrl = ruleEditUrl(rule.Id) }).ToList(),
                }).ToList(),
                Omitted = report.Omitted,
                Considered = report.Considered,
                Truncated = report.Truncated,
                PreviousIsPartial = report.PreviousIsPartial,
                AnnotationsFailed = report.AnnotationsFailed,
            };
        }
        catch (ArgumentException exception)
        {
            return new SearchInsightsResult { Error = QueryTesterPage.ValidationMessage(exception) };
        }
    }

    private static bool HasPlaceholder(string? text) =>
        text is not null
        && (text.Contains(QueryScrubber.EmailPlaceholder, StringComparison.Ordinal) || text.Contains(QueryScrubber.NumberPlaceholder, StringComparison.Ordinal));

    /// <summary>Maps a service row to the client row; the Did you mean fields are empty outside the Did you mean view.</summary>
    private static SearchReportsQueryRow Row(ReportQueryRow row) => new()
    {
        QueryText = row.QueryText,
        IsBrowse = row.IsBrowse,
        HasPlaceholder = HasPlaceholder(row.QueryText),
        Searches = row.Searches,
        ZeroResultSearches = row.ZeroResultSearches,
        ClickedSearches = row.ClickedSearches,
        Ctr = row.Ctr,
        NoResultRate = row.NoResultRate,
        AvgClickPosition = row.AvgClickPosition,
        LatencyP50 = Percentile(row.LatencyP50),
        LatencyP95 = Percentile(row.LatencyP95),
        DidYouMeanShownSearches = row.DidYouMeanShownSearches,
        DidYouMeanAcceptedSearches = row.DidYouMeanAcceptedSearches,
        DidYouMeanHelpedSearches = row.DidYouMeanHelpedSearches,
        SuggestedText = row.DidYouMeanText,
        OtherSuggestedTexts = row.DidYouMeanOtherTexts ?? [],
    };

    /// <summary>Runs the three report sections and maps them to the client shape.</summary>
    internal static SearchReportsResult Build(SearchReportService reports, string indexName, SearchReportsArguments arguments)
    {
        if (!TryDay(arguments.From, out var from) || !TryDay(arguments.To, out var to))
        {
            return new SearchReportsResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.reports.dates") };
        }

        if (TrySource(arguments.Source, out var source) is { } sourceError)
        {
            return new SearchReportsResult { Error = sourceError };
        }

        if (TryLanguage(arguments.Language, reports, indexName, out string? languageName, out bool withoutLanguage) is { } languageError)
        {
            return new SearchReportsResult { Error = languageError };
        }

        if (TrySegment(arguments.Segment, out int segmentId) is { } segmentError)
        {
            return new SearchReportsResult { Error = segmentError };
        }

        try
        {
            var overview = reports.Overview(indexName, from, to, source, languageName, withoutLanguage, segmentId);
            var trend = reports.Trend(indexName, from, to, source, languageName, withoutLanguage, segmentId);
            var latency = reports.Latency(indexName, from, to, source, languageName, withoutLanguage, segmentId);
            var previous = new ReportRange(indexName, from, to).Previous;
            return new SearchReportsResult
            {
                From = Day(from),
                To = Day(to),
                PreviousFrom = Day(previous.From),
                PreviousTo = Day(previous.To),
                Current = Totals(overview.Current),
                Previous = Totals(overview.Previous),
                Deltas = new SearchReportsDeltas
                {
                    Searches = overview.Deltas.Searches,
                    ZeroResultSearches = overview.Deltas.ZeroResultSearches,
                    ClickedSearches = overview.Deltas.ClickedSearches,
                    Clicks = overview.Deltas.Clicks,
                    Conversions = overview.Deltas.Conversions,
                    SessionDays = overview.Deltas.SessionDays,
                },
                PreviousIsPartial = overview.PreviousIsPartial,
                FirstDataDay = overview.FirstDataDay is { } first ? Day(first) : null,
                CompleteThrough = overview.CompleteThrough is { } complete ? Day(complete) : null,
                Days = trend.Days.Select(day => new SearchReportsDay
                {
                    Day = Day(day.Day),
                    Searches = day.Searches,
                    ZeroResultSearches = day.ZeroResultSearches,
                    ClickedSearches = day.ClickedSearches,
                    ConvertedSearches = day.ConvertedSearches,
                    Clicks = day.Clicks,
                    ClickPositionSum = day.ClickPositionSum,
                    SessionDays = day.SessionDays,
                    Ctr = day.Ctr,
                    DidYouMeanShownSearches = day.DidYouMeanShownSearches,
                    DidYouMeanAcceptedSearches = day.DidYouMeanAcceptedSearches,
                    DidYouMeanHelpedSearches = day.DidYouMeanHelpedSearches,
                    IsComplete = day.IsComplete,
                }).ToList(),
                Latency = new SearchReportsLatency
                {
                    P50 = Percentile(latency.P50),
                    P95 = Percentile(latency.P95),
                    P99 = Percentile(latency.P99),
                    Buckets = latency.Buckets,
                    BucketUpperBoundsMs = DailyKpi.LatencyBucketUpperBoundsMs,
                },
            };
        }
        catch (ArgumentException exception)
        {
            return new SearchReportsResult { Error = QueryTesterPage.ValidationMessage(exception) };
        }
    }

    private static SearchReportsTotals Totals(ReportTotals totals) => new()
    {
        Searches = totals.Searches,
        ZeroResultSearches = totals.ZeroResultSearches,
        SubmittedSearches = totals.SubmittedSearches,
        ClickedSearches = totals.ClickedSearches,
        Clicks = totals.Clicks,
        ClickPositionSum = totals.ClickPositionSum,
        ConvertedSearches = totals.ConvertedSearches,
        Conversions = totals.Conversions,
        SessionDays = totals.SessionDays,
        NoResultRate = totals.NoResultRate,
        Ctr = totals.Ctr,
        ConversionRate = totals.ConversionRate,
        AvgClickPosition = totals.AvgClickPosition,
        DidYouMeanShownSearches = totals.DidYouMeanShownSearches,
        DidYouMeanAcceptedSearches = totals.DidYouMeanAcceptedSearches,
        DidYouMeanHelpedSearches = totals.DidYouMeanHelpedSearches,
        DidYouMeanHelpedRate = totals.DidYouMeanHelpedRate,
    };

    private static SearchReportsPercentile? Percentile(LatencyPercentile? percentile) =>
        percentile is null ? null : new SearchReportsPercentile { Ms = percentile.Ms, IsOverflow = percentile.IsOverflow };

    private static bool TryDay(string? value, out DateOnly day) =>
        DateOnly.TryParseExact(value, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    private static string Day(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);
}

/// <summary>Template properties of the reports page.</summary>
public sealed class SearchReportsClientProperties : TemplateClientProperties
{
    /// <summary>Today's UTC day (yyyy-MM-dd) on the server; the latest selectable day.</summary>
    public string Today { get; set; } = string.Empty;

    /// <summary>Longest selectable range in days (Retention:DailyRetention).</summary>
    public int MaxDays { get; set; }

    /// <summary>Whether the user may create rules (Site search → Manage rules); only enables the row action, the target page enforces it.</summary>
    public bool CanManageRules { get; set; }

    /// <summary>Whether the user may create synonyms (Site search → Manage synonyms); only enables the row action.</summary>
    public bool CanManageSynonyms { get; set; }

    /// <summary>Admin-root-relative path of this index's query tester.</summary>
    public string QueryTesterPath { get; set; } = string.Empty;

    /// <summary>Admin-root-relative path of this index's Create rule page.</summary>
    public string RuleCreatePath { get; set; } = string.Empty;

    /// <summary>Admin-root-relative path of this index's Create synonym page.</summary>
    public string SynonymCreatePath { get; set; } = string.Empty;

    /// <summary>Admin-root-relative path of this index's Add suggestion page.</summary>
    public string SuggestionCreatePath { get; set; } = string.Empty;

    /// <summary>Admin-root-relative path of this index's Index settings page (where Did you mean is turned on).</summary>
    public string IndexSettingsPath { get; set; } = string.Empty;

    /// <summary>Admin-root-relative path of this index's Blocked suggestions listing.</summary>
    public string BlockedSuggestionsPath { get; set; } = string.Empty;

    /// <summary>Whether Did you mean is off for this index (its effective "Offer Did you mean below (results)" is 0).</summary>
    public bool DidYouMeanOff { get; set; }

    /// <summary>First day (yyyy-MM-dd) with a shown Did you mean suggestion for this index; null when none was recorded.</summary>
    public string? DidYouMeanSince { get; set; }

    /// <summary>Endpoints with searches of this index in the retention window; empty when it has only page searches, which hides the source choice.</summary>
    public IReadOnlyList<string> Endpoints { get; set; } = [];

    /// <summary>The content languages with searches of this index in the retention window, with their display names; a deleted language shows its code name.</summary>
    public IReadOnlyList<SearchLanguageChoice> Languages { get; set; } = [];

    /// <summary>Whether searches recorded without a language exist in the retention window (searches of no single language, and those from before languages were recorded).</summary>
    public bool HasSearchesWithoutLanguage { get; set; }

    /// <summary>Every report segment, enabled or not, ordered by name; empty hides the segment choice.</summary>
    public IReadOnlyList<SearchReportsSegmentChoice> Segments { get; set; } = [];

    /// <summary>Whether Review with AI is offered: the user may manage relevance, the index has AI review on and a chat client is registered. Only shows the button; the command checks again.</summary>
    public bool AiReview { get; set; }
}

/// <summary>Requested AI review.</summary>
public sealed class SearchReportsAiReviewArguments
{
    /// <summary>noResults, synonyms or suggestions.</summary>
    public string? Kind { get; set; }

    /// <summary>First day (yyyy-MM-dd, UTC); not used for suggestions.</summary>
    public string? From { get; set; }

    /// <summary>Last day (yyyy-MM-dd, UTC), inclusive; not used for suggestions.</summary>
    public string? To { get; set; }

    /// <summary>The content language reviewed; null reviews every language.</summary>
    public SearchReportsLanguage? Language { get; set; }

    /// <summary>The ID of the report segment reviewed, as text; null, empty or "0" reviews all searches. Not used for suggestions.</summary>
    public string? Segment { get; set; }
}

/// <summary>An AI review's rows; only <see cref="Error"/> or <see cref="Failed"/> is set when it did not run.</summary>
public sealed class SearchReportsAiReviewResult
{
    /// <summary>Message for invalid input or when AI review is not available; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>The AI service failed or did not answer in time; the client shows a generic message.</summary>
    public bool Failed { get; set; }

    /// <summary>The no-result searches with what they lack, most no-result searches first.</summary>
    public IReadOnlyList<SearchReportsAiTriageRow> NoResults { get; set; } = [];

    /// <summary>The synonym ideas.</summary>
    public IReadOnlyList<SearchReportsAiSynonymIdea> Synonyms { get; set; } = [];

    /// <summary>The suggestions to block, most searches first.</summary>
    public IReadOnlyList<SearchReportsAiFlaggedSuggestion> Suggestions { get; set; } = [];
}

/// <summary>A no-result search with what it lacks.</summary>
public sealed class SearchReportsAiTriageRow
{
    /// <summary>The query text as the reports show it.</summary>
    public string QueryText { get; set; } = string.Empty;

    /// <summary>The text contains an analytics placeholder ({email}, {number}); a rule or synonym from it would never match.</summary>
    public bool HasPlaceholder { get; set; }

    /// <summary>No-result searches in the range.</summary>
    public long Searches { get; set; }

    /// <summary>typo, missingSynonym, missingContent or outOfScope.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The corrected spelling, the synonym or the topic; null when the AI service gave none.</summary>
    public string? Suggestion { get; set; }
}

/// <summary>A synonym idea, valid by the synonym editor's rules and not one the index already has.</summary>
public sealed class SearchReportsAiSynonymIdea
{
    /// <summary>twoWay or oneWay.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The words a one-way synonym expands; null for two-way.</summary>
    public string? Input { get; set; }

    /// <summary>The synonym's terms.</summary>
    public IReadOnlyList<string> Terms { get; set; } = [];

    /// <summary>The reported searches it would help.</summary>
    public IReadOnlyList<string> Fixes { get; set; } = [];

    /// <summary>The searches of those queries in the range.</summary>
    public long Searches { get; set; }
}

/// <summary>A suggestion the AI service would block.</summary>
public sealed class SearchReportsAiFlaggedSuggestion
{
    /// <summary>The suggestion's text.</summary>
    public string Suggestion { get; set; } = string.Empty;

    /// <summary>Its searches in the suggestion window.</summary>
    public long Searches { get; set; }

    /// <summary>offensive, personalData or sensitiveTopic.</summary>
    public string Reason { get; set; } = string.Empty;
}

/// <summary>A report segment the reports page offers as a choice: its name and dates only.</summary>
public sealed class SearchReportsSegmentChoice
{
    /// <summary>The segment's ID, sent back as the choice.</summary>
    public int Id { get; set; }

    /// <summary>The segment's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Whether new searches are matched against the segment; a disabled segment keeps its history.</summary>
    public bool Enabled { get; set; }

    /// <summary>The UTC day (yyyy-MM-dd) the segment started counting searches; null when it was never enabled.</summary>
    public string? RecordedSince { get; set; }
}

/// <summary>Which searches a report command counts by content language; a missing language is every search.</summary>
public sealed class SearchReportsLanguage
{
    /// <summary>all (every search), none (the searches recorded without a language) or language (the searches in <see cref="Name"/>).</summary>
    public string? Kind { get; set; }

    /// <summary>The language's code name when <see cref="Kind"/> is language, compared ignoring case; must be recorded for the index.</summary>
    public string? Name { get; set; }
}

/// <summary>Which searches a report command counts; a missing source is every search.</summary>
public sealed class SearchReportsSource
{
    /// <summary>all (every search), pages (page searches) or endpoint (the searches of <see cref="Endpoint"/>).</summary>
    public string? Kind { get; set; }

    /// <summary>The endpoint's name when <see cref="Kind"/> is endpoint, compared ignoring case; at most 100 characters.</summary>
    public string? Endpoint { get; set; }
}

/// <summary>Query text to keep out of the index's suggestions.</summary>
public sealed class BlockSuggestionArguments
{
    /// <summary>The reported query text; validated again on the server.</summary>
    public string? Query { get; set; }
}

/// <summary>Outcome of <see cref="SearchReportsPage.BlockSuggestion"/>; <see cref="Error"/> is set when nothing was stored for a reason other than an existing entry.</summary>
public sealed class BlockSuggestionResult
{
    /// <summary>A new entry was stored.</summary>
    public bool Blocked { get; set; }

    /// <summary>An exact entry for the text already existed; nothing was stored.</summary>
    public bool AlreadyBlocked { get; set; }

    /// <summary>Why the text was not blocked (validation or a missing index).</summary>
    public string? Error { get; set; }

    /// <summary>Confirmation shown by the page, or why nothing was stored when the text was already blocked.</summary>
    public string? Message { get; set; }

    /// <summary>ID of the stored entry when <see cref="Blocked"/>; what <see cref="SearchReportsPage.UnblockSuggestion"/> takes.</summary>
    public int Id { get; set; }

    /// <summary>The blocked text as stored when <see cref="Blocked"/>.</summary>
    public string? Text { get; set; }
}

/// <summary>The entry a Block suggestion created.</summary>
public sealed class UnblockSuggestionArguments
{
    /// <summary>The ID <see cref="SearchReportsPage.BlockSuggestion"/> returned; checked against the page's index on the server.</summary>
    public int Id { get; set; }
}

/// <summary>Outcome of <see cref="SearchReportsPage.UnblockSuggestion"/>.</summary>
public sealed class UnblockSuggestionResult
{
    /// <summary>The entry was deleted.</summary>
    public bool Unblocked { get; set; }

    /// <summary>No such exact entry exists on this index any more; nothing changed.</summary>
    public bool AlreadyRemoved { get; set; }

    /// <summary>Why nothing could be done (the index is gone).</summary>
    public string? Error { get; set; }

    /// <summary>Text the page shows for the outcome.</summary>
    public string? Message { get; set; }
}

/// <summary>Requested query-table page.</summary>
public sealed class SearchReportsQueriesArguments
{
    /// <summary>First day (yyyy-MM-dd, UTC).</summary>
    public string? From { get; set; }

    /// <summary>Last day (yyyy-MM-dd, UTC), inclusive.</summary>
    public string? To { get; set; }

    /// <summary>Searches, NoResults, LowestCtr, Slowest or DidYouMean (queries that showed a Did you mean suggestion, most shown first).</summary>
    public string? Sort { get; set; }

    /// <summary>1-based page number.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Rows per page: 10, 25 or 50; 25 when not set.</summary>
    public int? PageSize { get; set; }

    /// <summary>The searches counted; null counts every search.</summary>
    public SearchReportsSource? Source { get; set; }

    /// <summary>The content language counted; null counts every language.</summary>
    public SearchReportsLanguage? Language { get; set; }

    /// <summary>The ID of the report segment counted, as text; null, empty or "0" counts all searches. Must be an existing segment.</summary>
    public string? Segment { get; set; }
}

/// <summary>One page of surfaced queries; only <see cref="Error"/> is set when the request is invalid.</summary>
public sealed class SearchReportsQueriesResult
{
    /// <summary>Validation message for an invalid request; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>The page's rows (surfaced query texts only).</summary>
    public IReadOnlyList<SearchReportsQueryRow> Rows { get; set; } = [];

    /// <summary>Everything in range that is not a named row; null when empty.</summary>
    public SearchReportsQueryRow? Other { get; set; }

    /// <summary>Named rows before paging.</summary>
    public int TotalCount { get; set; }

    /// <summary>Rows per page.</summary>
    public int PageSize { get; set; }
}

/// <summary>One query table row.</summary>
public sealed class SearchReportsQueryRow
{
    /// <summary>Surfaced query text; null for the (other) row.</summary>
    public string? QueryText { get; set; }

    /// <summary>The empty-text browse row.</summary>
    public bool IsBrowse { get; set; }

    /// <summary>The text contains an analytics placeholder ({email}, {number}); a rule or synonym from it would never match.</summary>
    public bool HasPlaceholder { get; set; }

    /// <summary>Logical searches.</summary>
    public long Searches { get; set; }

    /// <summary>Searches without results.</summary>
    public long ZeroResultSearches { get; set; }

    /// <summary>Searches with at least one click.</summary>
    public long ClickedSearches { get; set; }

    /// <summary>Clicked searches ÷ searches.</summary>
    public double? Ctr { get; set; }

    /// <summary>Zero-result searches ÷ searches.</summary>
    public double? NoResultRate { get; set; }

    /// <summary>Sum of click positions ÷ clicks.</summary>
    public double? AvgClickPosition { get; set; }

    /// <summary>Median latency bucket.</summary>
    public SearchReportsPercentile? LatencyP50 { get; set; }

    /// <summary>95th-percentile latency bucket.</summary>
    public SearchReportsPercentile? LatencyP95 { get; set; }

    /// <summary>Searches of the query that showed a Did you mean suggestion.</summary>
    public long DidYouMeanShownSearches { get; set; }

    /// <summary>Searches whose suggestion the visitor followed.</summary>
    public long DidYouMeanAcceptedSearches { get; set; }

    /// <summary>Accepted searches whose suggested search found results.</summary>
    public long DidYouMeanHelpedSearches { get; set; }

    /// <summary>The suggestion shown in the most searches over the range; set in the DidYouMean view only.</summary>
    public string? SuggestedText { get; set; }

    /// <summary>The other suggestions recorded for the query over the range, most shown first; DidYouMean view only.</summary>
    public IReadOnlyList<string> OtherSuggestedTexts { get; set; } = [];
}

/// <summary>Requested clicked-items page.</summary>
public sealed class SearchReportsTopItemsArguments
{
    /// <summary>First day (yyyy-MM-dd, UTC).</summary>
    public string? From { get; set; }

    /// <summary>Last day (yyyy-MM-dd, UTC), inclusive.</summary>
    public string? To { get; set; }

    /// <summary>ClickedSearches, Conversions or AvgPosition.</summary>
    public string? Sort { get; set; }

    /// <summary>1-based page number.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Rows per page: 10, 25 or 50; 10 when not set.</summary>
    public int? PageSize { get; set; }

    /// <summary>The searches counted; null counts every search.</summary>
    public SearchReportsSource? Source { get; set; }

    /// <summary>The content language counted; null counts every language.</summary>
    public SearchReportsLanguage? Language { get; set; }

    /// <summary>The ID of the report segment counted, as text; null, empty or "0" counts all searches. Must be an existing segment.</summary>
    public string? Segment { get; set; }
}

/// <summary>One page of clicked items; only <see cref="Error"/> is set when the request is invalid.</summary>
public sealed class SearchReportsTopItemsResult
{
    /// <summary>Validation message for an invalid request; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>The page's items.</summary>
    public IReadOnlyList<SearchReportsItemRow> Rows { get; set; } = [];

    /// <summary>Items clicked or converted on in the range, before paging.</summary>
    public int TotalCount { get; set; }

    /// <summary>Rows per page.</summary>
    public int PageSize { get; set; }

    /// <summary>Clicked searches of every item in the range.</summary>
    public long ClickedSearches { get; set; }

    /// <summary>Conversions of every item in the range.</summary>
    public long Conversions { get; set; }
}

/// <summary>One clicked item.</summary>
public sealed class SearchReportsItemRow
{
    /// <summary>ItemGuid of the indexed item.</summary>
    public Guid ItemGuid { get; set; }

    /// <summary>Title from the index; null when the item is no longer in it.</summary>
    public string? Title { get; set; }

    /// <summary>Content type from the index, when stored.</summary>
    public string? ContentType { get; set; }

    /// <summary>Logical searches with a click on the item.</summary>
    public long ClickedSearches { get; set; }

    /// <summary>Conversions on the item.</summary>
    public long Conversions { get; set; }

    /// <summary>Sum of click positions ÷ clicked searches; null without clicked searches.</summary>
    public double? AvgClickPosition { get; set; }
}

/// <summary>Insight findings of one range; only <see cref="Error"/> is set when the request is invalid.</summary>
public sealed class SearchInsightsResult
{
    /// <summary>Validation message for an invalid range; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>Findings, most affected searches first.</summary>
    public IReadOnlyList<SearchInsightRow> Findings { get; set; } = [];

    /// <summary>Findings left out by the MaxFindings cap.</summary>
    public int Omitted { get; set; }

    /// <summary>Queries evaluated.</summary>
    public int Considered { get; set; }

    /// <summary>More queries qualified than were evaluated (MaxQueries).</summary>
    public bool Truncated { get; set; }

    /// <summary>The previous period starts before the first data; no regression is reported.</summary>
    public bool PreviousIsPartial { get; set; }

    /// <summary>Rules or synonyms could not be checked; the existing-fix links are empty.</summary>
    public bool AnnotationsFailed { get; set; }
}

/// <summary>One finding: a problem of one query with its evidence.</summary>
public sealed class SearchInsightRow
{
    /// <summary>ContentGap, RelevanceMiss, BuriedAnswer, SlowQuery or Regression.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Surfaced query text.</summary>
    public string QueryText { get; set; } = string.Empty;

    /// <summary>The text contains an analytics placeholder; a rule or synonym from it would never match.</summary>
    public bool HasPlaceholder { get; set; }

    /// <summary>Logical searches in the range.</summary>
    public long Searches { get; set; }

    /// <summary>Searches the problem affected (the ranking key).</summary>
    public long Affected { get; set; }

    /// <summary>Zero-result searches ÷ searches.</summary>
    public double? NoResultRate { get; set; }

    /// <summary>Clicked searches ÷ searches.</summary>
    public double? Ctr { get; set; }

    /// <summary>Sum of click positions ÷ clicks.</summary>
    public double? AvgClickPosition { get; set; }

    /// <summary>95th-percentile latency bucket.</summary>
    public SearchReportsPercentile? LatencyP95 { get; set; }

    /// <summary>Searches in the previous period.</summary>
    public long PreviousSearches { get; set; }

    /// <summary>No-result rate of the previous period.</summary>
    public double? PreviousNoResultRate { get; set; }

    /// <summary>CTR of the previous period.</summary>
    public double? PreviousCtr { get; set; }

    /// <summary>Synonyms that already apply to the query.</summary>
    public IReadOnlyList<SearchInsightSynonym> AppliedSynonyms { get; set; } = [];

    /// <summary>Rules that already fire for the query.</summary>
    public IReadOnlyList<SearchInsightRule> FiredRules { get; set; } = [];
}

/// <summary>A synonym that already applies to a finding's query.</summary>
public sealed class SearchInsightSynonym
{
    /// <summary>Synonym identifier.</summary>
    public int Id { get; set; }

    /// <summary>Admin path of the synonym's edit page.</summary>
    public string EditUrl { get; set; } = string.Empty;
}

/// <summary>A rule that already fires for a finding's query.</summary>
public sealed class SearchInsightRule
{
    /// <summary>Rule identifier.</summary>
    public int Id { get; set; }

    /// <summary>Display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Admin path of the rule's edit page.</summary>
    public string EditUrl { get; set; } = string.Empty;
}

/// <summary>Requested inclusive UTC day range (yyyy-MM-dd), source and language.</summary>
public sealed class SearchReportsArguments
{
    /// <summary>First day (yyyy-MM-dd, UTC).</summary>
    public string? From { get; set; }

    /// <summary>Last day (yyyy-MM-dd, UTC), inclusive.</summary>
    public string? To { get; set; }

    /// <summary>The searches counted; null counts every search.</summary>
    public SearchReportsSource? Source { get; set; }

    /// <summary>The content language counted; null counts every language.</summary>
    public SearchReportsLanguage? Language { get; set; }

    /// <summary>The ID of the report segment counted, as text; null, empty or "0" counts all searches. Must be an existing segment.</summary>
    public string? Segment { get; set; }
}

/// <summary>Report sections for one range; only <see cref="Error"/> is set when the request is invalid.</summary>
public sealed class SearchReportsResult
{
    /// <summary>Validation message for an invalid range; nothing else is set.</summary>
    public string? Error { get; set; }

    /// <summary>First reported day.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>Last reported day.</summary>
    public string To { get; set; } = string.Empty;

    /// <summary>First day of the equal-length previous period.</summary>
    public string PreviousFrom { get; set; } = string.Empty;

    /// <summary>Last day of the previous period.</summary>
    public string PreviousTo { get; set; } = string.Empty;

    /// <summary>Totals of the range.</summary>
    public SearchReportsTotals? Current { get; set; }

    /// <summary>Totals of the previous period.</summary>
    public SearchReportsTotals? Previous { get; set; }

    /// <summary>Relative changes of the counts; rate changes are percentage points, computed by the client from Current and Previous.</summary>
    public SearchReportsDeltas? Deltas { get; set; }

    /// <summary>The previous period starts before the first data; no comparison is meaningful.</summary>
    public bool PreviousIsPartial { get; set; }

    /// <summary>Earliest day with data for the index.</summary>
    public string? FirstDataDay { get; set; }

    /// <summary>Last rolled-up day; later days are not final.</summary>
    public string? CompleteThrough { get; set; }

    /// <summary>One entry per day of the range.</summary>
    public IReadOnlyList<SearchReportsDay> Days { get; set; } = [];

    /// <summary>Latency percentiles and histogram of the range.</summary>
    public SearchReportsLatency? Latency { get; set; }
}

/// <summary>Summed counts and their rates (null when the denominator is zero).</summary>
public sealed class SearchReportsTotals
{
    /// <summary>Logical searches.</summary>
    public long Searches { get; set; }

    /// <summary>Searches without results.</summary>
    public long ZeroResultSearches { get; set; }

    /// <summary>Explicitly submitted searches.</summary>
    public long SubmittedSearches { get; set; }

    /// <summary>Searches with at least one click.</summary>
    public long ClickedSearches { get; set; }

    /// <summary>Attributed clicks.</summary>
    public long Clicks { get; set; }

    /// <summary>Sum of clicked result positions (1-based); ÷ clicks = average click position.</summary>
    public long ClickPositionSum { get; set; }

    /// <summary>Searches with at least one conversion.</summary>
    public long ConvertedSearches { get; set; }

    /// <summary>Attributed conversions.</summary>
    public long Conversions { get; set; }

    /// <summary>Sum of daily distinct sessions.</summary>
    public long SessionDays { get; set; }

    /// <summary>Zero-result searches ÷ searches.</summary>
    public double? NoResultRate { get; set; }

    /// <summary>Clicked searches ÷ searches.</summary>
    public double? Ctr { get; set; }

    /// <summary>Converted searches ÷ searches.</summary>
    public double? ConversionRate { get; set; }

    /// <summary>Sum of click positions ÷ clicks.</summary>
    public double? AvgClickPosition { get; set; }

    /// <summary>Searches that showed a Did you mean suggestion.</summary>
    public long DidYouMeanShownSearches { get; set; }

    /// <summary>Searches whose suggestion the visitor followed.</summary>
    public long DidYouMeanAcceptedSearches { get; set; }

    /// <summary>Accepted searches whose suggested search found results.</summary>
    public long DidYouMeanHelpedSearches { get; set; }

    /// <summary>Helped ÷ shown searches.</summary>
    public double? DidYouMeanHelpedRate { get; set; }
}

/// <summary>Relative change (current − previous) ÷ previous per count; null without a usable previous value.</summary>
public sealed class SearchReportsDeltas
{
    /// <summary>Change of searches.</summary>
    public double? Searches { get; set; }

    /// <summary>Change of zero-result searches.</summary>
    public double? ZeroResultSearches { get; set; }

    /// <summary>Change of clicked searches.</summary>
    public double? ClickedSearches { get; set; }

    /// <summary>Change of clicks.</summary>
    public double? Clicks { get; set; }

    /// <summary>Change of conversions.</summary>
    public double? Conversions { get; set; }

    /// <summary>Change of session-days.</summary>
    public double? SessionDays { get; set; }
}

/// <summary>Counts of one UTC day.</summary>
public sealed class SearchReportsDay
{
    /// <summary>The day (yyyy-MM-dd).</summary>
    public string Day { get; set; } = string.Empty;

    /// <summary>Logical searches.</summary>
    public long Searches { get; set; }

    /// <summary>Searches without results.</summary>
    public long ZeroResultSearches { get; set; }

    /// <summary>Searches with at least one click.</summary>
    public long ClickedSearches { get; set; }

    /// <summary>Searches with at least one conversion.</summary>
    public long ConvertedSearches { get; set; }

    /// <summary>Result clicks.</summary>
    public long Clicks { get; set; }

    /// <summary>Sum of clicked result positions (1-based); ÷ clicks = average click position.</summary>
    public long ClickPositionSum { get; set; }

    /// <summary>Distinct sessions of the day.</summary>
    public long SessionDays { get; set; }

    /// <summary>Clicked searches ÷ searches; null without searches.</summary>
    public double? Ctr { get; set; }

    /// <summary>Searches that showed a Did you mean suggestion.</summary>
    public long DidYouMeanShownSearches { get; set; }

    /// <summary>Searches whose suggestion the visitor followed.</summary>
    public long DidYouMeanAcceptedSearches { get; set; }

    /// <summary>Accepted searches whose suggested search found results.</summary>
    public long DidYouMeanHelpedSearches { get; set; }

    /// <summary>Whether the day is rolled up (final).</summary>
    public bool IsComplete { get; set; }
}

/// <summary>Latency of the range from the fixed histogram.</summary>
public sealed class SearchReportsLatency
{
    /// <summary>Median.</summary>
    public SearchReportsPercentile? P50 { get; set; }

    /// <summary>95th percentile.</summary>
    public SearchReportsPercentile? P95 { get; set; }

    /// <summary>99th percentile.</summary>
    public SearchReportsPercentile? P99 { get; set; }

    /// <summary>Searches per latency bucket (10 buckets).</summary>
    public IReadOnlyList<long> Buckets { get; set; } = [];

    /// <summary>Upper bounds (ms) of buckets 0–8; the last bucket is the overflow.</summary>
    public IReadOnlyList<int> BucketUpperBoundsMs { get; set; } = [];
}

/// <summary>A histogram percentile: a bucket upper bound, or overflow with no value.</summary>
public sealed class SearchReportsPercentile
{
    /// <summary>Bucket upper bound in milliseconds; null for the overflow bucket.</summary>
    public int? Ms { get; set; }

    /// <summary>Above the last bucket bound.</summary>
    public bool IsOverflow { get; set; }
}
