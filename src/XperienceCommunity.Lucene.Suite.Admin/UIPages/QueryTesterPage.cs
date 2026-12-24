using System.Text.Json;

using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Membership;
using CMS.Membership.Internal;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "query-tester",
    uiPageType: typeof(QueryTesterPage),
    name: "{$lucenesuite.admin.querytester.name$}",
    templateName: "@xperience-community/lucene-suite/QueryTester",
    order: 100,
    Icon = Icons.Magnifier)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Runs ad-hoc searches against one index through <see cref="ISuiteSearchService"/>.</summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class QueryTesterPage(
    ILuceneIndexManager indexManager,
    IServiceProvider serviceProvider,
    ISuiteSearchService searchService,
    IInfoProvider<RuleInfo> rules,
    IInfoProvider<SynonymInfo> synonyms,
    IInfoProvider<StopwordSetInfo> stopwordSets,
    IInfoProvider<ContactGroupInfo> contactGroups,
    IAuthenticatedUserAccessor userAccessor,
    IApplicationPermissionEvaluator applicationPermissionEvaluator,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator) : Page<QueryTesterClientProperties>
{
    // Mirror SearchExecutor's limits so the pager never requests a rejected window.
    private const int PageSize = 10;
    internal const int MaxPageSize = 50;

    private const int MaxResultWindow = 1000;

    /// <summary>Longest draft field weights JSON accepted; refused before parsing.</summary>
    internal const int MaxDraftLength = 16_384;

    /// <summary>Shown when a draft is longer than <see cref="MaxDraftLength"/>.</summary>
    internal static string DraftTooLongMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.drafttoolong");

    /// <summary>Shown when the host replaced the query factory, which then ignores index settings and drafts.</summary>
    internal static string DraftFactoryMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.draftfactory");

    /// <summary>Identifier of the searched Lucene index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>Repeats the section's index check: Kentico validates only the requested page, never its parents, for page loads and commands alike.</summary>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <inheritdoc />
    public override async Task<QueryTesterClientProperties> ConfigureTemplateProperties(QueryTesterClientProperties properties)
    {
        var index = GetIndex();
        var strategy = (ILuceneIndexingStrategy)serviceProvider.GetRequiredService(index.LuceneIndexingStrategyType);

        properties.IsFaceted = strategy.FacetsConfigFactory() is not null;
        properties.PageSize = PageSize;
        properties.MaxResultWindow = MaxResultWindow;
        // The provider is internal to the Suite, so it is resolved here rather than injected through the public constructor.
        var settings = serviceProvider.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(index.IndexName);
        properties.KeyFields = [.. settings.FieldWeights.Select(field => field.Key)];
        properties.TypoToleranceEnabled = settings.Typos.Enabled;
        properties.DraftSupported = DraftSupported();
        var fields = serviceProvider.GetRequiredService<IndexFieldCatalog>().Read(index);
        properties.IndexFields = fields.Fields;
        properties.FieldsReadable = fields.Readable;
        properties.MaxFilters = SearchExecutor.MaxFilters;
        properties.MaxAssumedConditions = MaxAssumed;
        properties.MaxMemberRoles = RuleLimits.MemberRoles;
        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };
        properties.IndexSettingsPath = pageLinkGenerator.GetPath<IndexSettingsEditPage>(section);
        properties.CanManageRules = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_RULES)).Succeeded;
        properties.CanManageSynonyms = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded;
        properties.RuleCreatePath = pageLinkGenerator.GetPath<RuleCreatePage>(section);
        properties.SynonymCreatePath = pageLinkGenerator.GetPath<SynonymCreatePage>(section);
        properties.Languages = SearchLanguageChoice.OfIndex(serviceProvider, index);

        // The Suite's test reads are internal, so they are resolved here; a host without them offers no Test variant choice.
        properties.RunningTest = serviceProvider.GetService<TestProvider>()?.GetRunning(index.IndexName) is { } running ? QueryTesterTest.Of(running) : null;
        properties.AccessFilters = fields.Readable ? AccessFilters(index) : [];
        return properties;
    }

    /// <summary>The site's access filters for an index, run as for a search with nothing assumed.</summary>
    /// <param name="index">The index, whose files can be read.</param>
    /// <returns>The filters; empty when it has none.</returns>
    private IReadOnlyList<QueryTesterAccessFilter> AccessFilters(LuceneIndex index) =>
        serviceProvider.GetRequiredService<SiteAccessFilters>().Any(index.IndexName)
            ? QueryTesterAccess.Describe(
                serviceProvider.GetRequiredService<ILuceneSearchService>()
                    .UseSearcher(index, searcher => SuiteVisitorAccess.Public(index.IndexName, serviceProvider, shownInAdminOnly: true).Site(MultiFields.GetMergedFieldInfos(searcher.IndexReader)))
                    .Rules, [])
            : [];

    /// <summary>
    /// Searches the index; invalid input comes back as <see cref="QueryTesterResult.Error"/> instead of a server error.
    /// With <see cref="QueryTesterArguments.DraftFieldWeights"/>, the draft is checked first and the search runs as if it were saved, without saving it.
    /// With <see cref="QueryTesterArguments.ApplyTypoTolerance"/> true, this search runs with typo tolerance on even when the index has it off; nothing is saved.
    /// </summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<QueryTesterResult>> Search(QueryTesterArguments arguments)
    {
        try
        {
            var index = GetIndex();
            string indexName = index.IndexName;
            IReadOnlyList<KeyValuePair<string, float>>? draft = null;
            if (arguments.DraftFieldWeights is { } draftJson)
            {
                (draft, string? error) = CheckDraft(draftJson, index);
                if (draft is null)
                {
                    return ResponseFrom(new QueryTesterResult { Error = error });
                }
            }

            // Only forcing on needs the override: off is the request flag, and null (older clients) keeps the saved state.
            bool? forceTypos = arguments.ApplyTypoTolerance == true ? true : null;

            // Read before the override applies, so the hint reflects the saved state at search time, not when the page loaded.
            bool typoPreview = forceTypos == true && !serviceProvider.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(indexName).Typos.Enabled;
            SuiteSearchResponse response;
            // A language the index does not list is refused, never searched as every language.
            string? languageName = SearchLanguageChoice.Accept(index.LanguageNames, arguments.LanguageName, out string? languageError);
            if (languageError is not null)
            {
                return ResponseFrom(new QueryTesterResult { Error = languageError });
            }

            // A test variant is viewed through its stored changes, never assigned or counted: the tester's searches are untracked.
            (Guid TestGuid, string VariantKey)? viewed = null;
            if (arguments.TestId is { } testId)
            {
                if (ViewableTest(testId, indexName) is not { } test || !test.Variants.Any(variant => variant.Key == arguments.VariantKey))
                {
                    return ResponseFrom(new QueryTesterResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.variantgone") });
                }

                viewed = (test.TestGuid, arguments.VariantKey!);
            }

            var request = Request(arguments, indexName) with { LanguageName = languageName, ViewAsVariant = viewed };
            using (draft is null && forceTypos is null ? null : IndexSettingsProvider.UseDraft(indexName, draft, forceTypos))
            {
                response = await searchService.SearchAsync(request);
            }

            var ruleNames = RuleNames([.. response.FiredRuleIds, .. response.SkippedRules.Select(skipped => skipped.RuleId)], indexName);

            return ResponseFrom(new QueryTesterResult
            {
                Hits = response.Hits,
                TotalHits = response.TotalHits,
                Facets = response.Facets,
                ElapsedMilliseconds = response.Elapsed.TotalMilliseconds,
                RulesFailed = response.RulesFailed,
                FiredRules = FiredRules(response, ruleNames, EditUrl, serviceProvider.GetRequiredService<RuleTypeRegistry>()),
                SkippedRules = SkippedRules(response, ruleNames, EditUrl),
                SynonymsFailed = response.SynonymsFailed,
                AppliedSynonyms = AppliedSynonyms(response, ExistingSynonyms(response.AppliedSynonyms, indexName), SynonymEditUrl),
                StopwordsFailed = response.StopwordsFailed,
                RemovedStopwords = RemovedStopwords(response.RemovedStopwords, EnabledStopwordSets(response.RemovedStopwords, indexName), StopwordSetEditUrl),
                TypoToleranceFailed = response.TypoToleranceFailed,
                AppliedCorrections = [.. response.AppliedCorrections.Select(correction => new QueryTesterCorrection(correction.Word, correction.Correction))],
                TypoTolerancePreview = typoPreview,
                DidYouMean = response.DidYouMean is { } didYouMean ? new QueryTesterDidYouMean(didYouMean.Text, SourceName(didYouMean.Source)) : null,
                DidYouMeanFailed = response.DidYouMeanFailed,
                VariantRankingFailed = response.TestRankingFailed,
                AccessFilters = QueryTesterAccess.Describe(response.SiteAccess, request.AssumedAccess ?? []),
            });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return ResponseFrom(new QueryTesterResult { Error = ValidationMessage(exception) });
        }
    }

    /// <summary>The test a View as variant handoff names, for the Test variant choice: a Draft or the running test of this index.</summary>
    /// <param name="arguments">The handed test.</param>
    /// <returns>The test with its variants; null when it is not a Draft or running test of this index, or its stored variants are not valid.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<QueryTesterHandedTest>> HandedTest(QueryTesterTestArguments arguments) =>
        Task.FromResult(ResponseFrom(new QueryTesterHandedTest
        {
            Test = ViewableTest(arguments.TestId, GetIndex().IndexName) is { } test ? QueryTesterTest.Of(test) : null,
        }));

    /// <summary>A test of the index whose variants the tester can search as: a Draft, to check it before it starts, or the running test.</summary>
    /// <param name="testId">The test.</param>
    /// <param name="indexName">The searched index.</param>
    /// <returns>The test with its stored changes; null for another index's test, an ended one, or one whose stored variants are not valid. Reads the database.</returns>
    private TestDefinition? ViewableTest(int testId, string indexName) =>
        TestOwnership.Find(serviceProvider.GetRequiredService<IInfoProvider<TestInfo>>(), testId, indexName) is { Status: TestInfo.StatusDraft or TestInfo.StatusRunning } row
            ? serviceProvider.GetRequiredService<TestProvider>().Get(indexName, row.TestGuid)
            : null;

    /// <summary>
    /// Checks draft field weights before any search: length, the query factory, the stored-value rules and the index's fields.
    /// View-only users can send drafts, so nothing here trusts the client.
    /// </summary>
    /// <param name="json">Draft field weights JSON (an object of field name → weight).</param>
    /// <param name="index">The searched index.</param>
    /// <returns>The parsed draft and no error, or no draft and the message to show.</returns>
    internal (IReadOnlyList<KeyValuePair<string, float>>? Draft, string? Error) CheckDraft(string json, LuceneIndex index)
    {
        if (json.Length > MaxDraftLength)
        {
            return (null, DraftTooLongMessage);
        }

        if (!DraftSupported())
        {
            return (null, DraftFactoryMessage);
        }

        var parsed = IndexSettingsSerializer.ParseFieldWeights(json);
        if (parsed.Weights is not { } weights)
        {
            return (null, IndexSettingsEditMapping.FieldWeightsMessage(json, parsed.Errors));
        }

        var catalogErrors = IndexSettingsEditMapping.CatalogErrors(weights, serviceProvider.GetRequiredService<IndexFieldCatalog>().Read(index));
        return catalogErrors.Count > 0 ? (null, IndexSettingsEditMapping.FieldWeightsMessage(json, catalogErrors)) : (weights, null);
    }

    /// <summary>True when the registered query factory is the built-in one that reads index settings, so draft field weights reach it.</summary>
    /// <returns>Whether draft comparison works.</returns>
    private bool DraftSupported() =>
        serviceProvider.GetService<ISearchQueryFactory>() is DefaultSearchQueryFactory { ReadsIndexSettings: true };

    /// <summary>The condition types the visitor can be assumed to meet, with their names, descriptions and icons.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<RuleTypeListResult>> RuleTypes() =>
        Task.FromResult(ResponseFrom(AssumableTypes(serviceProvider.GetRequiredService<RuleTypeRegistry>())));

    /// <summary>The settings form of one assumed condition holding its values.</summary>
    /// <param name="arguments">The condition's kind, type and settings.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RuleEntryFormResult>> RuleEntryForm(RuleEntryFormArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await Rules.RuleTypes.Form(serviceProvider.GetRequiredService<RuleTypeRegistry>(), PropertiesForm, arguments, cancellationToken));

    /// <summary>Checks one assumed condition's edited settings with its type's rules and returns them as stored, or each field's error; changes nothing.</summary>
    /// <param name="arguments">The condition's kind, type and field values.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RuleEntryValidationResult>> RuleEntryValidate(RuleEntryValidateArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await Rules.RuleTypes.Validate(serviceProvider.GetRequiredService<RuleTypeRegistry>(), PropertiesForm, arguments, cancellationToken));

    /// <summary>Member roles the Member is in role condition can be assumed with; none unless the user may view Kentico's Members application.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RuleMemberRoleChoices>> MemberRoles() =>
        ResponseFrom(await MemberRoleAccess.Get(userAccessor, applicationPermissionEvaluator, serviceProvider.GetRequiredService<IInfoProvider<MemberRoleInfo>>()));

    /// <summary>Kentico's form engine over a condition type's settings class.</summary>
    private RulePropertiesForm PropertiesForm => ActivatorUtilities.CreateInstance<RulePropertiesForm>(serviceProvider);

    /// <summary>
    /// The registered condition types without the ones bound to the query or the visitor's contact groups, which the tester sets in its own
    /// controls.
    /// </summary>
    /// <param name="registry">The registered types.</param>
    /// <returns>The types in the rule editor's order.</returns>
    internal static RuleTypeListResult AssumableTypes(RuleTypeRegistry registry) => new([.. Rules.RuleTypes.List(registry).Types
        .Where(type => type.Kind == Rules.RuleTypes.ConditionKind && !QueryBoundTypes.Contains(type.Identifier, StringComparer.OrdinalIgnoreCase))]);

    /// <summary>Condition types that cannot be assumed: the query text, facet and field-value conditions, and the contact group conditions.</summary>
    internal static readonly string[] QueryBoundTypes =
        [RulePresets.QueryText, RulePresets.Facet, RulePresets.QueryMatchesField, RulePresets.ContactGroup, RulePresets.LegacyVisitorContext];

    /// <summary>Most conditions the visitor can be assumed to meet.</summary>
    internal const int MaxAssumed = 10;

    /// <summary>Largest settings of one assumed condition, in UTF-8 bytes of their JSON.</summary>
    internal const int MaxAssumedPropertiesBytes = 4096;

    /// <summary>Checks the conditions the visitor is assumed to meet.</summary>
    /// <param name="assumed">The conditions as the client sends them; null for none.</param>
    /// <returns>The conditions as the rules see them.</returns>
    /// <exception cref="ArgumentException">
    /// More than <see cref="MaxAssumed"/>, a blank or query-bound type, settings that are not an object or are over
    /// <see cref="MaxAssumedPropertiesBytes"/>, or a Member is in role condition with more roles than a rule's condition may have.
    /// </exception>
    internal static IReadOnlyList<RuleTypedEntry> AssumedConditions(List<QueryTesterAssumedCondition?>? assumed)
    {
        if (assumed is null or { Count: 0 })
        {
            return [];
        }

        if (assumed.Count > MaxAssumed)
        {
            throw new ArgumentException(LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.assumed.toomany", MaxAssumed), nameof(assumed));
        }

        return [.. assumed.Select(condition =>
            condition is { Type: { } type } && !string.IsNullOrWhiteSpace(type) && !QueryBoundTypes.Contains(type, StringComparer.OrdinalIgnoreCase)
                && condition.Properties is null or { ValueKind: JsonValueKind.Object or JsonValueKind.Null }
                ? WithinLimits(type, condition.Properties)
                    ? new RuleTypedEntry(type, condition.Properties)
                    : throw new ArgumentException(
                        LuceneSuiteAdminResources.Format("lucenesuite.admin.querytester.assumed.toolarge", RuleLimits.MemberRoles, MaxAssumedPropertiesBytes / 1024),
                        nameof(assumed))
                : throw new ArgumentException(LuceneSuiteAdminResources.Get("lucenesuite.admin.querytester.assumed.invalid"), nameof(assumed)))];
    }

    /// <summary>Whether an assumed condition's settings fit the size limit and, for Member is in role, name no more roles than a rule's condition may.</summary>
    /// <param name="type">The condition type.</param>
    /// <param name="properties">Its settings: an object or null.</param>
    /// <returns>True when the settings are within the limits.</returns>
    private static bool WithinLimits(string type, JsonElement? properties) =>
        properties is not { ValueKind: JsonValueKind.Object } settings
        || (System.Text.Encoding.UTF8.GetByteCount(settings.GetRawText()) <= MaxAssumedPropertiesBytes
            && !(string.Equals(type, RulePresets.MemberRole, StringComparison.OrdinalIgnoreCase)
                && settings.TryGetProperty("memberRoles", out var roles) && roles.ValueKind == JsonValueKind.Array
                && roles.GetArrayLength() > RuleLimits.MemberRoles));

    /// <summary>Contact groups the compare mode can simulate; empty unless the user may view Kentico's Contact groups application, and empty under the customer data platform.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<QueryTesterContactGroups>> ContactGroups() =>
        ResponseFrom(await ContactGroupAccess.Get(serviceProvider.GetRequiredService<CustomerDataPlatformGuard>(), userAccessor, applicationPermissionEvaluator, contactGroups));

    /// <summary>Builds the suite request; the tester never records analytics.</summary>
    /// <exception cref="ArgumentOutOfRangeException">PageSize is outside 1–<see cref="MaxPageSize"/>.</exception>
    /// <exception cref="ArgumentException">A filter row, the sort, an assumed condition or an assumed access value is invalid; the message names the field.</exception>
    internal static SuiteSearchRequest Request(QueryTesterArguments arguments, string indexName)
    {
        if (arguments.PageSize is < 1 or > MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(arguments), arguments.PageSize, $"PageSize must be between 1 and {MaxPageSize}.");
        }

        return new SuiteSearchRequest
        {
            IndexName = indexName,
            Filters = QueryTesterFilters.Map(arguments.Filters),
            Sort = QueryTesterFilters.MapSort(arguments.Sort),
            Query = arguments.Query,
            Facets = (arguments.Facets ?? []).ToDictionary(f => f.Key, f => (IReadOnlyList<string>)(f.Value ?? [])),
            Page = arguments.Page,
            PageSize = arguments.PageSize,
            TrackAnalytics = false,
            IsAdminSearch = true,
            ApplyRules = arguments.ApplyRules,
            ApplySynonyms = arguments.ApplySynonyms,
            ApplyStopwords = arguments.ApplyStopwords,
            ApplyTypoTolerance = arguments.ApplyTypoTolerance != false,
            // The simulated visitor's groups, never the admin's own; the client offers only the site's contact groups.
            ContactGroups = (arguments.ContactGroups ?? []).Where(group => !string.IsNullOrWhiteSpace(group)).Take(ContactGroupAccess.MaxGroups)
                .ToHashSet(StringComparer.Ordinal),
            // Conditions the simulated visitor is treated as meeting; the request is an admin search, the only kind that applies them.
            AssumedConditions = AssumedConditions(arguments.AssumedConditions),
            AssumedAccess = QueryTesterAccess.Map(arguments.AssumedAccess),
        };
    }

    /// <summary>The name the client shows a "Did you mean" source by.</summary>
    /// <param name="source">The source of the correction.</param>
    /// <returns><c>popularSearch</c> or <c>indexTerms</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The source is not a defined value.</exception>
    internal static string SourceName(SuiteDidYouMeanSource source) => source switch
    {
        SuiteDidYouMeanSource.PopularSearch => "popularSearch",
        SuiteDidYouMeanSource.IndexTerms => "indexTerms",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    /// <summary>The exception's own message, without the runtime-appended parameter name and actual value.</summary>
    internal static string ValidationMessage(Exception exception)
    {
        // Rebuilding the suffix from an empty-message twin keeps this correct under any runtime resource language.
        var suffix = exception switch
        {
            ArgumentOutOfRangeException e => new ArgumentOutOfRangeException(e.ParamName, e.ActualValue, string.Empty).Message,
            ArgumentException e => new ArgumentException(string.Empty, e.ParamName).Message,
            _ => string.Empty,
        };

        return suffix.Length > 0 && exception.Message.EndsWith(suffix, StringComparison.Ordinal)
            ? exception.Message[..^suffix.Length]
            : exception.Message;
    }

    /// <summary>Fired rules in run order, with their custom data and action summary; a rule missing from <paramref name="rules"/> was deleted since and gets no name, link or summary.</summary>
    /// <param name="response">The search's response.</param>
    /// <param name="rules">The stored rules' names and actions JSON by id.</param>
    /// <param name="editUrl">The edit page of a rule id.</param>
    /// <param name="registry">The registered types, which name developers' actions in the summary.</param>
    internal static IReadOnlyList<QueryTesterFiredRule> FiredRules(SuiteSearchResponse response, IReadOnlyDictionary<int, (string Name, string? Actions)> rules, Func<int, string> editUrl, RuleTypeRegistry registry) =>
        [.. response.FiredRuleIds.Select(id =>
        {
            bool exists = rules.TryGetValue(id, out var rule);
            return new QueryTesterFiredRule(
                id,
                exists ? rule.Name : null,
                exists ? editUrl(id) : null,
                response.UserData.FirstOrDefault(data => data.RuleId == id)?.Data,
                exists ? RuleSummaries.Actions(rule.Actions, registry) : null,
                exists ? RuleSummaries.PrimaryAction(rule.Actions) : null);
        })];

    /// <summary>Skipped rules in evaluation order, with the reason as a lower-case code; a rule missing from <paramref name="rules"/> was deleted since and gets no name or link.</summary>
    internal static IReadOnlyList<QueryTesterSkippedRule> SkippedRules(SuiteSearchResponse response, IReadOnlyDictionary<int, (string Name, string? Actions)> rules, Func<int, string> editUrl) =>
        [.. response.SkippedRules.Select(skipped =>
        {
            bool exists = rules.TryGetValue(skipped.RuleId, out var rule);
            return new QueryTesterSkippedRule(
                skipped.RuleId,
                exists ? rule.Name : null,
                exists ? editUrl(skipped.RuleId) : null,
                skipped.Type,
                skipped.Reason.ToString().ToLowerInvariant());
        })];

    /// <summary>Applied synonyms in order; one missing from <paramref name="existing"/> was deleted since and gets no link.</summary>
    internal static IReadOnlyList<QueryTesterAppliedSynonym> AppliedSynonyms(SuiteSearchResponse response, IReadOnlySet<int> existing, Func<int, string> editUrl) =>
        [.. response.AppliedSynonyms.Select(applied => new QueryTesterAppliedSynonym(
            applied.SynonymId,
            applied.Term,
            applied.Replacement,
            existing.Contains(applied.SynonymId) ? editUrl(applied.SynonymId) : null))];

    /// <summary>
    /// Each removed word with the set that removed it: the first enabled, valid set (by name, then ID) whose words contain it by match key.
    /// A word whose set was deleted or disabled since the search gets no set and no link.
    /// </summary>
    /// <param name="removed">Removed words as typed, in query order.</param>
    /// <param name="enabledSets">The index's enabled sets, in any order.</param>
    /// <param name="editUrl">Builds a set's edit page path from its ID.</param>
    /// <returns>One entry per removed word, in query order.</returns>
    internal static IReadOnlyList<QueryTesterRemovedStopword> RemovedStopwords(IReadOnlyList<string> removed, IEnumerable<StopwordSetInfo> enabledSets, Func<int, string> editUrl)
    {
        // Invalid sets are skipped by the search, so they never explain a removed word.
        var sets = enabledSets
            .OrderBy(set => set.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(set => set.StopwordSetID)
            .Select(set => (set.StopwordSetID, set.Name, Words: set.ToWords().Words?.ToHashSet(StringComparer.Ordinal)))
            .Where(set => set.Words is not null)
            .ToList();

        return [.. removed.Select(word =>
        {
            string key = SynonymEngine.MatchKey(word);
            var owner = sets.FirstOrDefault(set => set.Words!.Contains(key));
            return owner.Words is null
                ? new QueryTesterRemovedStopword(word, null, null)
                : new QueryTesterRemovedStopword(word, owner.Name, editUrl(owner.StopwordSetID));
        })];
    }

    /// <summary>Reads the index's enabled stopword sets, only when a search removed words.</summary>
    /// <param name="removed">Words the search removed.</param>
    /// <param name="indexName">Searched index.</param>
    /// <returns>The sets; empty without a database read when nothing was removed.</returns>
    private List<StopwordSetInfo> EnabledStopwordSets(IReadOnlyList<string> removed, string indexName) =>
        removed.Count == 0 ? [] : EnabledStopwordSets(stopwordSets, indexName);

    /// <summary>Reads the stopword sets of an index that are published now (one query).</summary>
    /// <param name="sets">Kentico provider of stopword set rows.</param>
    /// <param name="indexName">Index whose sets are read.</param>
    /// <returns>The sets' ID, index, name and words.</returns>
    internal static List<StopwordSetInfo> EnabledStopwordSets(IInfoProvider<StopwordSetInfo> sets, string indexName)
    {
        var now = DateTime.UtcNow;
        return [.. sets.Get()
            .WhereEquals(nameof(StopwordSetInfo.IndexName), indexName)
            .WhereNotNull(nameof(StopwordSetInfo.PublishedFromUtc))
            .Columns(
                nameof(StopwordSetInfo.StopwordSetID), nameof(StopwordSetInfo.IndexName), nameof(StopwordSetInfo.Name), nameof(StopwordSetInfo.Words),
                nameof(StopwordSetInfo.PublishedFromUtc), nameof(StopwordSetInfo.PublishedUntilUtc))
            .AsEnumerable()
            .Where(set => set.Publication().IsLiveAt(now))];
    }

    /// <summary>Admin path of a stopword set's edit page in the searched index; the page needs only View, like the tester.</summary>
    /// <param name="setId">Identifier of the set.</param>
    /// <returns>The path.</returns>
    private string StopwordSetEditUrl(int setId) => StopwordSetEditPageBase.StopwordSetEditUrl(pageLinkGenerator, IndexIdentifier, setId);

    private HashSet<int> ExistingSynonyms(IReadOnlyList<SuiteAppliedSynonym> applied, string indexName) =>
        applied.Count == 0
            ? []
            : [.. synonyms.Get()
                .WhereIn(nameof(SynonymInfo.SynonymID), [.. applied.Select(synonym => synonym.SynonymId).Distinct()])
                .WhereEquals(nameof(SynonymInfo.IndexName), indexName)
                .Columns(nameof(SynonymInfo.SynonymID))
                .Select(synonym => synonym.SynonymID)];

    private string SynonymEditUrl(int synonymId) => SynonymEditUrl(pageLinkGenerator, IndexIdentifier, synonymId);

    /// <summary>Admin path of a synonym's edit page under the index's Search tuning section.</summary>
    internal static string SynonymEditUrl(IPageLinkGenerator links, int indexIdentifier, int synonymId) => links.GetPath<SynonymEditPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), indexIdentifier },
        { typeof(SynonymEditPage), synonymId },
    });

    private Dictionary<int, (string Name, string? Actions)> RuleNames(IReadOnlyList<int> ids, string indexName) =>
        ids.Count == 0
            ? []
            : rules.Get()
                .WhereIn(nameof(RuleInfo.RuleID), [.. ids])
                .WhereEquals(nameof(RuleInfo.IndexName), indexName)
                .Columns(nameof(RuleInfo.RuleID), nameof(RuleInfo.DisplayName), nameof(RuleInfo.Actions))
                .ToDictionary(rule => rule.RuleID, rule => (rule.DisplayName, (string?)rule.Actions));

    private string EditUrl(int ruleId) => RuleEditUrl(pageLinkGenerator, IndexIdentifier, ruleId);

    /// <summary>Admin path of a rule's edit page under the index's Search tuning section.</summary>
    internal static string RuleEditUrl(IPageLinkGenerator links, int indexIdentifier, int ruleId) => links.GetPath<RuleEditPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), indexIdentifier },
        { typeof(RuleEditPage), ruleId },
    });

    private LuceneIndex GetIndex() =>
        indexManager.GetIndex(IndexIdentifier) ?? throw new InvalidOperationException($"Lucene index {IndexIdentifier} does not exist.");
}

/// <summary>Template properties of the query tester.</summary>
public sealed class QueryTesterClientProperties : TemplateClientProperties
{
    /// <summary>Whether the index's strategy defines facets.</summary>
    public bool IsFaceted { get; set; }

    /// <summary>Hits per page.</summary>
    public int PageSize { get; set; }

    /// <summary>Highest reachable hit position (page × page size).</summary>
    public int MaxResultWindow { get; set; }

    /// <summary>The index's effective searched fields (Index settings, else appsettings), in list order, shown as result columns.</summary>
    public IReadOnlyList<string> KeyFields { get; set; } = [];

    /// <summary>Whether draft field weights can be compared: false when the host registered its own query factory.</summary>
    public bool DraftSupported { get; set; }

    /// <summary>Admin path of the index's Index settings page, linked from the draft comparison warning and the typo tolerance preview hint.</summary>
    public string? IndexSettingsPath { get; set; }

    /// <summary>Whether the user may create rules (Site search → Manage rules); only enables the buttons, the target page enforces it.</summary>
    public bool CanManageRules { get; set; }

    /// <summary>Whether the user may create synonyms (Site search → Manage synonyms); only enables the button, the target page enforces it.</summary>
    public bool CanManageSynonyms { get; set; }

    /// <summary>Admin-root-relative path of this index's Create rule page.</summary>
    public string RuleCreatePath { get; set; } = string.Empty;

    /// <summary>Admin-root-relative path of this index's Create synonym page.</summary>
    public string SynonymCreatePath { get; set; } = string.Empty;

    /// <summary>Whether typo tolerance is on for the index (Index settings, else appsettings) when the page loaded; the starting state of the tester's switch.</summary>
    public bool TypoToleranceEnabled { get; set; }

    /// <summary>The index's indexed field names, ordinal-sorted, offered by the developer filters panel; empty when the index files could not be read.</summary>
    public IReadOnlyList<string> IndexFields { get; set; } = [];

    /// <summary>False when the index files could not be read, so the panel takes typed field names.</summary>
    public bool FieldsReadable { get; set; }

    /// <summary>Most developer filter rows per search (server limit).</summary>
    public int MaxFilters { get; set; }

    /// <summary>Most conditions the visitor can be assumed to meet per search (server limit).</summary>
    public int MaxAssumedConditions { get; set; }

    /// <summary>Most member roles of an assumed Member is in role condition, as a rule's condition holds.</summary>
    public int MaxMemberRoles { get; set; }

    /// <summary>The index's languages with their display names when it lists several; empty otherwise, which hides the language choice.</summary>
    public IReadOnlyList<SearchLanguageChoice> Languages { get; set; } = [];

    /// <summary>The index's running A/B test, which the Test variant choice offers; null when none runs.</summary>
    public QueryTesterTest? RunningTest { get; set; }

    /// <summary>The site's access filters for the index, so their fields can be assumed before the first search; empty when it has none.</summary>
    public IReadOnlyList<QueryTesterAccessFilter> AccessFilters { get; set; } = [];
}

/// <summary>An A/B test whose variants the query tester can search as.</summary>
/// <param name="TestId">The test.</param>
/// <param name="Name">The test's name.</param>
/// <param name="Variants">Its variants, the control first.</param>
public sealed record QueryTesterTest(int TestId, string Name, IReadOnlyList<QueryTesterTestVariant> Variants)
{
    /// <summary>A stored test as the Test variant choice offers it.</summary>
    /// <param name="test">The test.</param>
    /// <returns>The choice, its variants in key order.</returns>
    internal static QueryTesterTest Of(TestDefinition test) => new(
        test.TestId,
        test.DisplayName,
        [.. test.Variants.OrderBy(variant => TestValidator.VariantKeys.ToList().IndexOf(variant.Key)).Select(variant => new QueryTesterTestVariant(variant.Key, variant.DisplayName))]);
}

/// <summary>A variant of an A/B test the query tester can search as.</summary>
/// <param name="Key">control, b, c or d.</param>
/// <param name="Name">The variant's name.</param>
public sealed record QueryTesterTestVariant(string Key, string Name);

/// <summary>Arguments of the query tester's HandedTest command.</summary>
public sealed class QueryTesterTestArguments
{
    /// <summary>The test a View as variant handoff names.</summary>
    public int TestId { get; set; }
}

/// <summary>Result of the query tester's HandedTest command.</summary>
public sealed class QueryTesterHandedTest
{
    /// <summary>The test; null when it can't be viewed (another index's, ended, deleted or not valid).</summary>
    public QueryTesterTest? Test { get; init; }
}

/// <summary>Arguments of the query tester's Search command.</summary>
public sealed class QueryTesterArguments
{
    /// <summary>Query text; empty lists every document.</summary>
    public string? Query { get; set; }

    /// <summary>1-based page number.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Selected facet values per dimension.</summary>
    public Dictionary<string, List<string>>? Facets { get; set; }

    /// <summary>Whether rules apply to the search.</summary>
    public bool ApplyRules { get; set; } = true;

    /// <summary>Whether synonyms expand the query.</summary>
    public bool ApplySynonyms { get; set; } = true;

    /// <summary>Whether the index's stopwords are removed from the query.</summary>
    public bool ApplyStopwords { get; set; } = true;

    /// <summary>Code names of the simulated visitor's contact groups; null or empty is a visitor in none.</summary>
    public List<string>? ContactGroups { get; set; }

    /// <summary>Conditions the simulated visitor is assumed to meet, at most 10; null or empty assumes none.</summary>
    public List<QueryTesterAssumedCondition?>? AssumedConditions { get; set; }

    /// <summary>
    /// Values that replace the site's access filters' own, at most 10 fields; null or empty assumes none. Kentico's member access always applies.
    /// </summary>
    public List<QueryTesterAssumedAccess?>? AssumedAccess { get; set; }

    /// <summary>Hits per page, 1–50.</summary>
    public int PageSize { get; set; } = 10;

    /// <summary>Unsaved field weights JSON (an object of field name → weight) to search with instead of the saved ones; null searches the saved settings.</summary>
    public string? DraftFieldWeights { get; set; }

    /// <summary>
    /// True searches with typo tolerance on, using the saved (or default) lengths and weight, even when the index has it off; false searches without it;
    /// null (absent) follows the index's saved state.
    /// </summary>
    public bool? ApplyTypoTolerance { get; set; }

    /// <summary>Developer filter rows (at most 20). Null for none.</summary>
    public List<QueryTesterFilter?>? Filters { get; set; }

    /// <summary>The sort; null or a blank field sorts by relevance.</summary>
    public QueryTesterSort? Sort { get; set; }

    /// <summary>Code name of the language the search is limited to, as on a visitor's page in that language; null searches every language. Must be one the index lists.</summary>
    public string? LanguageName { get; set; }

    /// <summary>A Draft or running A/B test of the index whose <see cref="VariantKey"/> the search applies, unassigned and uncounted; null searches the index as it is.</summary>
    public int? TestId { get; set; }

    /// <summary>The variant of <see cref="TestId"/> to search as.</summary>
    public string? VariantKey { get; set; }
}

/// <summary>A condition the query tester's visitor is assumed to meet: a rule condition of the same type with equal settings counts as met.</summary>
public sealed class QueryTesterAssumedCondition
{
    /// <summary>The condition type's identifier; not one bound to the query or to contact groups.</summary>
    public string? Type { get; set; }

    /// <summary>The condition's settings as stored in rules; null for a type without settings.</summary>
    public JsonElement? Properties { get; set; }
}

/// <summary>Contact groups for the compare mode's context picker.</summary>
/// <param name="Allowed">False when the user may not view Kentico's Contact groups application.</param>
/// <param name="Truncated">True when more groups exist than were returned.</param>
/// <param name="Groups">Groups ordered by display name.</param>
public sealed record QueryTesterContactGroups(bool Allowed, bool Truncated, IReadOnlyList<QueryTesterContactGroup> Groups)
{
    /// <summary>True when Kentico's customer data platform is on, which replaces contact groups with segments; Allowed is then false and Groups empty.</summary>
    public bool CustomerDataPlatform { get; init; }
}

/// <summary>A contact group as the picker shows it.</summary>
/// <param name="Name">Code name, sent as the context.</param>
/// <param name="DisplayName">Name shown to marketers.</param>
public sealed record QueryTesterContactGroup(string Name, string DisplayName);

/// <summary>Result of the query tester's Search command.</summary>
public sealed class QueryTesterResult
{
    /// <summary>Hits on the requested page.</summary>
    public IReadOnlyList<SuiteSearchHit> Hits { get; init; } = [];

    /// <summary>Number of matching documents.</summary>
    public int TotalHits { get; init; }

    /// <summary>Facet counts; empty for non-faceted indexes.</summary>
    public IReadOnlyList<SuiteFacet> Facets { get; init; } = [];

    /// <summary>Search time in milliseconds.</summary>
    public double ElapsedMilliseconds { get; init; }

    /// <summary>Validation message when the request was rejected; otherwise null.</summary>
    public string? Error { get; init; }

    /// <summary>True when rules could not be applied, so these results are unruled.</summary>
    public bool RulesFailed { get; init; }

    /// <summary>Rules that fired, in run order.</summary>
    public IReadOnlyList<QueryTesterFiredRule> FiredRules { get; init; } = [];

    /// <summary>Rules the search skipped because a custom condition or action could not be evaluated, in evaluation order.</summary>
    public IReadOnlyList<QueryTesterSkippedRule> SkippedRules { get; init; } = [];

    /// <summary>True when synonyms could not be applied, so the original text was searched alone.</summary>
    public bool SynonymsFailed { get; init; }

    /// <summary>Synonym substitutions used by the search, in order.</summary>
    public IReadOnlyList<QueryTesterAppliedSynonym> AppliedSynonyms { get; init; } = [];

    /// <summary>True when stopwords could not be applied, so the full text was searched.</summary>
    public bool StopwordsFailed { get; init; }

    /// <summary>Stopwords removed from the query text, as typed, in query order, each with the set that removed it.</summary>
    public IReadOnlyList<QueryTesterRemovedStopword> RemovedStopwords { get; init; } = [];

    /// <summary>True when typo tolerance could not be applied, so the search ran without corrections.</summary>
    public bool TypoToleranceFailed { get; init; }

    /// <summary>Typo corrections the search made, in query order; empty when typo tolerance was off or corrected nothing.</summary>
    public IReadOnlyList<QueryTesterCorrection> AppliedCorrections { get; init; } = [];

    /// <summary>True when this search forced typo tolerance on while the index's saved setting (read at search time) has it off.</summary>
    public bool TypoTolerancePreview { get; init; }

    /// <summary>The "Did you mean" correction of this search; null when none was proposed.</summary>
    public QueryTesterDidYouMean? DidYouMean { get; init; }

    /// <summary>True when the "Did you mean" correction could not be computed.</summary>
    public bool DidYouMeanFailed { get; init; }

    /// <summary>True when the viewed variant's own ranking method failed, so this search used the standard ranking.</summary>
    public bool VariantRankingFailed { get; init; }

    /// <summary>The site's registered access filters as this search applied them, in registration order; empty when the index has none.</summary>
    public IReadOnlyList<QueryTesterAccessFilter> AccessFilters { get; init; } = [];
}

/// <summary>A "Did you mean" correction proposed by a query tester search.</summary>
/// <param name="Text">The corrected query text.</param>
/// <param name="Source">Where it came from: <c>popularSearch</c> or <c>indexTerms</c>.</param>
public sealed record QueryTesterDidYouMean(string Text, string Source);

/// <summary>A typo correction made by a query tester search.</summary>
/// <param name="Word">The word as typed.</param>
/// <param name="Correction">The index term it was replaced with in the corrected variant.</param>
public sealed record QueryTesterCorrection(string Word, string Correction);

/// <summary>A stopword removed from a query tester search.</summary>
/// <param name="Word">The word as typed.</param>
/// <param name="SetName">Name of the enabled set that removed it; null when no such set exists any more.</param>
/// <param name="EditUrl">Path of that set's edit page; null when no such set exists any more.</param>
public sealed record QueryTesterRemovedStopword(string Word, string? SetName, string? EditUrl);

/// <summary>A synonym substitution used by a query tester search.</summary>
/// <param name="SynonymId">Synonym identifier.</param>
/// <param name="Term">Query words it matched.</param>
/// <param name="Replacement">What replaced them in the variant.</param>
/// <param name="EditUrl">Path of the synonym's edit page; null when it was deleted since.</param>
public sealed record QueryTesterAppliedSynonym(int SynonymId, string Term, string Replacement, string? EditUrl);

/// <summary>A rule that fired for a query tester search.</summary>
/// <param name="RuleId">Rule identifier.</param>
/// <param name="Name">Display name; null when the rule was deleted since.</param>
/// <param name="EditUrl">Path of the rule's edit page; null when the rule was deleted since.</param>
/// <param name="UserData">Custom data the rule returned, or null.</param>
/// <param name="Actions">Summary of the rule's actions, e.g. "2 pins, 1 boost"; null when the rule was deleted since.</param>
/// <param name="PrimaryAction">"pin", "boost", "hide" or "data" (first that applies, in that order); null when the rule was deleted since, has no actions or invalid action JSON.</param>
public sealed record QueryTesterFiredRule(int RuleId, string? Name, string? EditUrl, JsonElement? UserData, string? Actions, string? PrimaryAction);

/// <summary>A rule a query tester search skipped.</summary>
/// <param name="RuleId">Rule identifier.</param>
/// <param name="Name">Display name; null when the rule was deleted since.</param>
/// <param name="EditUrl">Path of the rule's edit page; null when the rule was deleted since.</param>
/// <param name="Type">Identifier of the condition or action type that caused the skip.</param>
/// <param name="Reason"><c>unregistered</c>, <c>invalidproperties</c>, <c>failed</c> or <c>timeout</c>.</param>
public sealed record QueryTesterSkippedRule(int RuleId, string? Name, string? EditUrl, string Type, string Reason);
