using System.Data;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using CMS.Activities;
using CMS.DataEngine;
using CMS.FormEngine;
using CMS.Helpers;
using CMS.Modules;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Creates or updates the Suite module and its analytics classes; safe to run on every instance at once.</summary>
internal sealed class AnalyticsModuleInstaller(
    IInfoProvider<ResourceInfo> resources,
    IInfoProvider<SettingsKeyInfo> settingsKeys,
    IInfoProvider<ActivityTypeInfo> activityTypes,
    CustomerDataPlatformGuard customerDataPlatform,
    ReadOnlyModeGuard readOnlyMode,
    ILogger<AnalyticsModuleInstaller> logger)
{
    /// <summary>Code name of the Suite module (resource).</summary>
    internal const string ResourceName = "LuceneSuite";

    /// <summary>Settings key holding the installed schema version.</summary>
    internal const string VersionKeyName = "LuceneSuiteInstalledVersion";

    /// <summary>Hidden settings key holding the last fully rolled UTC day (yyyy-MM-dd), empty before the first rollup.</summary>
    internal const string WatermarkKeyName = "LuceneSuiteRollupWatermark";

    /// <summary>Schema version this build installs; bump it and add a migration step when the schema changes.</summary>
    internal const int Version = 28;

    internal const string ReceivedIndexName = "IX_LuceneSuite_SearchEvent_ReceivedUtc_SearchId";

    internal const string InteractionReceivedIndexName = "IX_LuceneSuite_SearchInteraction_ReceivedUtc_SearchId";

    internal const string DailyKeyIndexName = "IX_LuceneSuite_SearchDaily_Day_IndexName_Endpoint_LanguageName_QueryText_SegmentID";

    internal const string ItemDailyKeyIndexName = "IX_LuceneSuite_ItemDaily_Day_IndexName_Endpoint_LanguageName_ItemGuid_SegmentID";

    /// <summary>The SearchDaily unique key of versions 17 to 24, without the segment; dropped when found.</summary>
    internal const string LanguageDailyKeyIndexName = "IX_LuceneSuite_SearchDaily_Day_IndexName_Endpoint_LanguageName_QueryText";

    /// <summary>The ItemDaily unique key of versions 17 to 24, without the segment; dropped when found.</summary>
    internal const string LanguageItemDailyKeyIndexName = "IX_LuceneSuite_ItemDaily_Day_IndexName_Endpoint_LanguageName_ItemGuid";

    /// <summary>The SearchDaily unique key of versions 15 and 16, without the language; dropped when found.</summary>
    internal const string EndpointDailyKeyIndexName = "IX_LuceneSuite_SearchDaily_Day_IndexName_Endpoint_QueryText";

    /// <summary>The ItemDaily unique key of versions 15 and 16, without the language; dropped when found.</summary>
    internal const string EndpointItemDailyKeyIndexName = "IX_LuceneSuite_ItemDaily_Day_IndexName_Endpoint_ItemGuid";

    /// <summary>The SearchDaily unique key before version 15, without the endpoint; dropped when found.</summary>
    internal const string LegacyDailyKeyIndexName = "IX_LuceneSuite_SearchDaily_Day_IndexName_QueryText";

    /// <summary>The ItemDaily unique key before version 15, without the endpoint; dropped when found.</summary>
    internal const string LegacyItemDailyKeyIndexName = "IX_LuceneSuite_ItemDaily_Day_IndexName_ItemGuid";

    internal const string RuleIndexName = "IX_LuceneSuite_Rule_IndexName";

    /// <summary>The unique key on the rule GUID, so concurrent creates with one GUID store one rule.</summary>
    internal const string RuleGuidIndexName = "IX_LuceneSuite_Rule_RuleGuid";
    internal const string SynonymIndexName = "IX_LuceneSuite_Synonym_IndexName";
    internal const string BlockedSuggestionIndexName = "IX_LuceneSuite_BlockedSuggestion_IndexName";
    internal const string StopwordSetIndexName = "IX_LuceneSuite_StopwordSet_IndexName";
    internal const string IndexSettingsIndexName = "IX_LuceneSuite_IndexSettings_IndexName";
    internal const string SearchDefinitionIndexName = "IX_LuceneSuite_SearchDefinition_SearchName";
    internal const string CuratedSuggestionIndexName = "IX_LuceneSuite_CuratedSuggestion_IndexName_LanguageName_MatchKey";
    internal const string TestGuidIndexName = "IX_LuceneSuite_Test_TestGuid";

    /// <summary>Unique filtered key: one running test per index.</summary>
    internal const string RunningTestIndexName = "IX_LuceneSuite_Test_IndexName_Running";
    internal const string TestVariantKeyIndexName = "IX_LuceneSuite_TestVariant_TestID_VariantKey";
    internal const string TestDailyKeyIndexName = "IX_LuceneSuite_TestDaily_Day_TestGuid_VariantKey";

    /// <summary>The unique key of relevance grades: one grade per index, language, search and item (one listing row per search, its item NULL).</summary>
    internal const string RelevanceGradeKeyIndexName = "IX_LuceneSuite_RelevanceGrade_IndexName_LanguageName_QueryText_ItemGuid";

    private const string LockResource = "LuceneSuite.Install";
    private const int LockTimeoutMs = 120_000;

    /// <summary>Installs under a farm-wide SQL application lock so concurrent starts cannot duplicate objects. Does nothing, and logs why, while Kentico runs in read-only mode.</summary>
    public void Install()
    {
        // Read-only deployments refuse every write; the next writable start installs.
        if (readOnlyMode.IsReadOnly)
        {
            logger.LogInformation("Lucene Suite skipped analytics installation: the application runs in read-only mode.");
            return;
        }

        using var connection = new SqlConnection(ConnectionHelper.ConnectionString);
        connection.Open();
        // A transaction-owned lock is released by the rollback on dispose, even when the connection returns to the pool.
        using var transaction = connection.BeginTransaction();
        AcquireLock(connection, transaction);

        var versionKey = GetVersionKey();
        int installed = ParseVersion(versionKey);
        if (installed > Version)
        {
            logger.LogWarning(
                "Lucene Suite analytics schema version {Installed} is newer than this build's version {Version}; nothing was changed.",
                installed,
                Version);
            return;
        }

        // Every step is add-only and idempotent, so fresh and older databases take the same path.
        var resource = EnsureResource();
        EnsureClass(resource, SearchEventInfo.TYPEINFO, "Lucene Suite search event", SearchEventForm());
        EnsureReceivedIndex(ReceivedIndexName, SearchEventInfo.CLASS_NAME);

        // Version 2: click and conversion events.
        EnsureClass(resource, SearchInteractionInfo.TYPEINFO, "Lucene Suite search interaction", SearchInteractionForm());
        EnsureReceivedIndex(InteractionReceivedIndexName, SearchInteractionInfo.CLASS_NAME);

        // Version 3: daily KPIs. Since version 15 the unique key includes the endpoint, since version 17 the language and since version 25 the
        // segment; this step runs on every start, so it must create the current key and drop the older ones, or an old key would come back and
        // reject a second source's, language's or segment's row.
        EnsureClass(resource, SearchDailyInfo.TYPEINFO, "Lucene Suite search daily KPIs", SearchDailyForm());
        DropIndexIfExists(LegacyDailyKeyIndexName, SearchDailyInfo.CLASS_NAME);
        DropIndexIfExists(EndpointDailyKeyIndexName, SearchDailyInfo.CLASS_NAME);
        DropIndexIfExists(LanguageDailyKeyIndexName, SearchDailyInfo.CLASS_NAME);
        CreateAscendingIndex(
            DailyKeyIndexName,
            SearchDailyInfo.CLASS_NAME,
            true,
            nameof(SearchDailyInfo.Day),
            nameof(SearchDailyInfo.IndexName),
            nameof(SearchDailyInfo.Endpoint),
            nameof(SearchDailyInfo.LanguageName),
            nameof(SearchDailyInfo.QueryText),
            nameof(SearchDailyInfo.SegmentID));
        EnsureWatermarkKey();

        // Version 4: search rules.
        EnsureClass(resource, RuleInfo.TYPEINFO, "Lucene Suite search rule", RuleForm());
        PublishEnabledRows(RuleInfo.CLASS_NAME, withValidity: true);
        RemoveFields(RuleInfo.CLASS_NAME, "Enabled", "ValidFromUtc", "ValidUntilUtc");
        CreateAscendingIndex(RuleIndexName, RuleInfo.CLASS_NAME, false, nameof(RuleInfo.IndexName));

        // Version 5: synonyms.
        EnsureClass(resource, SynonymInfo.TYPEINFO, "Lucene Suite synonym", SynonymForm());
        PublishEnabledRows(SynonymInfo.CLASS_NAME, withValidity: false);
        RemoveFields(SynonymInfo.CLASS_NAME, "Enabled");
        CreateAscendingIndex(SynonymIndexName, SynonymInfo.CLASS_NAME, false, nameof(SynonymInfo.IndexName));

        // Version 6: suggestion blocklist.
        EnsureClass(resource, BlockedSuggestionInfo.TYPEINFO, "Lucene Suite blocked suggestion", BlockedSuggestionForm());
        CreateAscendingIndex(BlockedSuggestionIndexName, BlockedSuggestionInfo.CLASS_NAME, false, nameof(BlockedSuggestionInfo.IndexName));

        // Version 7: custom activity types, created disabled; an existing type is never changed (a marketer owns its flag).
        // Kentico does not support custom activities under the customer data platform, so none are created there;
        // types created before it was enabled are left as they are.
        if (customerDataPlatform.Enabled)
        {
            logger.LogInformation(
                "Lucene Suite activity types {Search}, {SearchNoResults} and {ResultClick} were not installed because the customer data platform is enabled.",
                SuiteActivityTypes.Search,
                SuiteActivityTypes.SearchNoResults,
                SuiteActivityTypes.ResultClick);
        }
        else
        {
            EnsureActivityType(
                SuiteActivityTypes.Search,
                "Search performed",
                "A visitor submitted a site search. Value: the search text with emails and long numbers removed; comment: the index. Logged only for contacts tracked with consent.");
            EnsureActivityType(
                SuiteActivityTypes.SearchNoResults,
                "Search without results",
                "A submitted site search returned no results. Value: the search text with emails and long numbers removed; comment: the index. Logged only for contacts tracked with consent.");
            EnsureActivityType(
                SuiteActivityTypes.ResultClick,
                "Search result clicked",
                "A visitor clicked a site search result. Title: the result and its position; value: the search text with emails and long numbers removed. Logged only for contacts tracked with consent.");
        }

        // Version 8: per-item daily popularity; the key gained the endpoint in version 15, the language in version 17 and the segment in version
        // 25, as for SearchDaily above.
        EnsureClass(resource, ItemDailyInfo.TYPEINFO, "Lucene Suite item daily popularity", ItemDailyForm());
        DropIndexIfExists(LegacyItemDailyKeyIndexName, ItemDailyInfo.CLASS_NAME);
        DropIndexIfExists(EndpointItemDailyKeyIndexName, ItemDailyInfo.CLASS_NAME);
        DropIndexIfExists(LanguageItemDailyKeyIndexName, ItemDailyInfo.CLASS_NAME);
        CreateAscendingIndex(
            ItemDailyKeyIndexName,
            ItemDailyInfo.CLASS_NAME,
            true,
            nameof(ItemDailyInfo.Day),
            nameof(ItemDailyInfo.IndexName),
            nameof(ItemDailyInfo.Endpoint),
            nameof(ItemDailyInfo.LanguageName),
            nameof(ItemDailyInfo.ItemGuid),
            nameof(ItemDailyInfo.SegmentID));

        // Version 9: stopword sets.
        EnsureClass(resource, StopwordSetInfo.TYPEINFO, "Lucene Suite stopword set", StopwordSetForm());
        PublishEnabledRows(StopwordSetInfo.CLASS_NAME, withValidity: false);
        RemoveFields(StopwordSetInfo.CLASS_NAME, "Enabled");
        CreateAscendingIndex(StopwordSetIndexName, StopwordSetInfo.CLASS_NAME, false, nameof(StopwordSetInfo.IndexName));

        // Version 10: per-index settings, at most one row per index.
        EnsureClass(resource, IndexSettingsInfo.TYPEINFO, "Lucene Suite index settings", IndexSettingsForm());
        CreateAscendingIndex(IndexSettingsIndexName, IndexSettingsInfo.CLASS_NAME, true, nameof(IndexSettingsInfo.IndexName));

        // Version 11: typo tolerance settings. Their four nullable columns are in IndexSettingsForm, so the step above adds them to a version 10 class.

        // Version 12: the nullable "Did you mean below" column, likewise added to an older class by the index settings step.

        // Version 13: nullable Did you mean columns, added to older SearchEvent and SearchDaily classes by their steps above.

        // Version 14: total hits and response time may be unknown for searches a site records itself.
        EnsureNullable(SearchEventInfo.CLASS_NAME, nameof(SearchEventInfo.ResultCount), nameof(SearchEventInfo.LatencyMs));

        // Version 15: nullable Endpoint columns (NULL = page searches), added to older SearchEvent, SearchDaily and ItemDaily classes by
        // their steps above, which also replace the daily unique keys with ones that include the endpoint.

        // Version 16: searches set up in the admin. The unique key on the name follows the database collation, which is case-insensitive by
        // default, so two names that differ only in case cannot both be saved.
        EnsureClass(resource, SearchDefinitionInfo.TYPEINFO, "Lucene Suite search definition", SearchDefinitionForm());
        CreateAscendingIndex(SearchDefinitionIndexName, SearchDefinitionInfo.CLASS_NAME, true, nameof(SearchDefinitionInfo.SearchName));

        // Version 17: nullable LanguageName columns (NULL = not limited to a language), added to older SearchEvent, SearchDaily and ItemDaily
        // classes by their steps above, which also replace the daily unique keys with ones that include the language.

        // Version 18: curated suggestions. SQL Server treats two NULL languages as equal in the unique key, so one text cannot be added twice
        // for every language either.
        EnsureClass(resource, CuratedSuggestionInfo.TYPEINFO, "Lucene Suite curated suggestion", CuratedSuggestionForm());
        PublishEnabledRows(CuratedSuggestionInfo.CLASS_NAME, withValidity: false);
        RemoveFields(CuratedSuggestionInfo.CLASS_NAME, "Enabled");
        CreateAscendingIndex(
            CuratedSuggestionIndexName,
            CuratedSuggestionInfo.CLASS_NAME,
            true,
            nameof(CuratedSuggestionInfo.IndexName),
            nameof(CuratedSuggestionInfo.LanguageName),
            nameof(CuratedSuggestionInfo.MatchKey));

        // Version 19: one rule per GUID. Rows stored twice by concurrent creates before the key existed are removed first, keeping the
        // most recently edited, or the unique key could not be created.
        RemoveDuplicateRules();
        CreateAscendingIndex(RuleGuidIndexName, RuleInfo.CLASS_NAME, true, nameof(RuleInfo.RuleGuid));

        // Version 20: A/B tests and their variants. The filtered unique key lets the database, not only the code, refuse a second running
        // test on one index, even from two instances starting tests at once.
        EnsureClass(resource, TestInfo.TYPEINFO, "Lucene Suite A/B test", TestForm());
        CreateAscendingIndex(TestGuidIndexName, TestInfo.CLASS_NAME, true, nameof(TestInfo.TestGuid));
        CreateRunningTestIndex();
        EnsureClass(resource, TestVariantInfo.TYPEINFO, "Lucene Suite A/B test variant", TestVariantForm());
        CreateAscendingIndex(TestVariantKeyIndexName, TestVariantInfo.CLASS_NAME, true, nameof(TestVariantInfo.TestID), nameof(TestVariantInfo.VariantKey));

        // Version 21: nullable TestGuid and VariantKey columns, added to an older SearchEvent class by its step above, and the daily counts per
        // test variant.
        EnsureClass(resource, TestDailyInfo.TYPEINFO, "Lucene Suite A/B test daily KPIs", TestDailyForm());
        CreateAscendingIndex(TestDailyKeyIndexName, TestDailyInfo.CLASS_NAME, true, nameof(TestDailyInfo.Day), nameof(TestDailyInfo.TestGuid), nameof(TestDailyInfo.VariantKey));

        // Version 22: the nullable RankingMethod column (NULL = standard ranking) and the nullable AppliedVariantKey column, added to older
        // IndexSettings and Test classes by their steps above.

        // Version 23: rule conditions of the removed visitor context type become contact group conditions with the same names. Runs on every
        // start, so a rule restored from an older CI/CD repository is rewritten too.
        RenameVisitorContextConditions();

        // Version 24: report segments.
        EnsureClass(resource, SegmentInfo.TYPEINFO, "Lucene Suite report segment", SegmentForm());

        // Version 25: the nullable SegmentIds column, added to an older SearchEvent class by its step above, and the SegmentID columns (0 for
        // existing rows) and unique keys of SearchDaily and ItemDaily, added and replaced by their steps above.

        // Version 26: the nullable NaturalLanguageFilters column (NULL = off), added to an older IndexSettings class by its step above.

        // Version 27: the nullable AiReview column (NULL = off), added to an older IndexSettings class by its step above.

        // Version 28: relevance grades. SQL Server treats two NULLs as equal in the unique key, so a search is listed once per language (and
        // once for every language), and its listing row (item NULL) exists once.
        EnsureClass(resource, RelevanceGradeInfo.TYPEINFO, "Lucene Suite relevance grade", RelevanceGradeForm());
        CreateAscendingIndex(
            RelevanceGradeKeyIndexName,
            RelevanceGradeInfo.CLASS_NAME,
            true,
            nameof(RelevanceGradeInfo.IndexName),
            nameof(RelevanceGradeInfo.LanguageName),
            nameof(RelevanceGradeInfo.QueryText),
            nameof(RelevanceGradeInfo.ItemGuid));

        if (installed < Version)
        {
            versionKey.KeyValue = Version.ToString(CultureInfo.InvariantCulture);
            settingsKeys.Set(versionKey);
        }
    }

    internal static FormInfo SearchEventForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(SearchEventInfo.SearchEventID));
        Add(form, nameof(SearchEventInfo.SearchId), FieldDataType.Guid);
        Add(form, nameof(SearchEventInfo.Sequence), FieldDataType.Integer);
        Add(form, nameof(SearchEventInfo.SessionId), FieldDataType.Guid, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.ReceivedUtc), FieldDataType.DateTime);
        Add(form, nameof(SearchEventInfo.IndexName), FieldDataType.Text, SearchEventInfo.IndexNameMaxLength);
        // Nullable for safety; a match-all search is stored as ''.
        Add(form, nameof(SearchEventInfo.QueryText), FieldDataType.Text, SearchEventInfo.QueryTextMaxLength, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.Page), FieldDataType.Integer);
        Add(form, nameof(SearchEventInfo.PageSize), FieldDataType.Integer);
        Add(form, nameof(SearchEventInfo.FacetFilterCount), FieldDataType.Integer);
        Add(form, nameof(SearchEventInfo.ResultCount), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.LatencyMs), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.IsSubmit), FieldDataType.Boolean);
        Add(form, nameof(SearchEventInfo.Origin), FieldDataType.Integer);
        Add(form, nameof(SearchEventInfo.DidYouMeanText), FieldDataType.Text, SearchEventInfo.QueryTextMaxLength, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.DidYouMeanSource), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.DidYouMeanOf), FieldDataType.Guid, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.Endpoint), FieldDataType.Text, SearchEventInfo.EndpointMaxLength, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.LanguageName), FieldDataType.Text, SearchEventInfo.LanguageNameMaxLength, allowEmpty: true);

        // Nullable: searches outside an A/B test, excluded from one, or recorded before version 21 count toward no variant.
        Add(form, nameof(SearchEventInfo.TestGuid), FieldDataType.Guid, allowEmpty: true);
        Add(form, nameof(SearchEventInfo.VariantKey), FieldDataType.Text, TestVariantInfo.VariantKeyMaxLength, allowEmpty: true);

        // Nullable: searches matching no segment, or recorded before version 25.
        Add(form, nameof(SearchEventInfo.SegmentIds), FieldDataType.Text, SearchEventInfo.SegmentIdsMaxLength, allowEmpty: true);
        return form;
    }

    internal static FormInfo SearchInteractionForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(SearchInteractionInfo.SearchInteractionID));
        Add(form, nameof(SearchInteractionInfo.SearchId), FieldDataType.Guid);
        Add(form, nameof(SearchInteractionInfo.Sequence), FieldDataType.Integer);
        Add(form, nameof(SearchInteractionInfo.ItemGuid), FieldDataType.Guid);
        Add(form, nameof(SearchInteractionInfo.Position), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchInteractionInfo.Type), FieldDataType.Integer);
        Add(form, nameof(SearchInteractionInfo.EventId), FieldDataType.Guid);
        Add(form, nameof(SearchInteractionInfo.SessionId), FieldDataType.Guid, allowEmpty: true);
        Add(form, nameof(SearchInteractionInfo.ReceivedUtc), FieldDataType.DateTime);
        return form;
    }

    internal static FormInfo SearchDailyForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(SearchDailyInfo.SearchDailyID));
        Add(form, nameof(SearchDailyInfo.Day), FieldDataType.Date);
        Add(form, nameof(SearchDailyInfo.IndexName), FieldDataType.Text, SearchEventInfo.IndexNameMaxLength);
        // Nullable like SearchEvent.QueryText; the browse bucket is stored as ''.
        Add(form, nameof(SearchDailyInfo.QueryText), FieldDataType.Text, SearchEventInfo.QueryTextMaxLength, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.Searches), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.ZeroResultSearches), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.SubmittedSearches), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.ClickedSearches), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.Clicks), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.ClickPositionSum), FieldDataType.LongInteger);
        Add(form, nameof(SearchDailyInfo.ConvertedSearches), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.Conversions), FieldDataType.Integer);
        Add(form, nameof(SearchDailyInfo.SessionCount), FieldDataType.Integer);
        for (int i = 0; i < SearchDailyInfo.LatencyBucketCount; i++)
        {
            Add(form, $"LatencyBucket{i}", FieldDataType.Integer);
        }

        // Nullable: rows rolled up before version 13 have no Did you mean counts and read as 0.
        Add(form, nameof(SearchDailyInfo.DidYouMeanShownSearches), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.DidYouMeanAcceptedSearches), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.DidYouMeanHelpedSearches), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.DidYouMeanPopularShownSearches), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.DidYouMeanPopularAcceptedSearches), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.DidYouMeanPopularHelpedSearches), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(SearchDailyInfo.DidYouMeanText), FieldDataType.Text, SearchEventInfo.QueryTextMaxLength, allowEmpty: true);

        // Nullable: page searches and rows rolled up before version 15 have no endpoint.
        Add(form, nameof(SearchDailyInfo.Endpoint), FieldDataType.Text, SearchEventInfo.EndpointMaxLength, allowEmpty: true);

        // Nullable: searches not limited to a language and rows rolled up before version 17 have none.
        Add(form, nameof(SearchDailyInfo.LanguageName), FieldDataType.Text, SearchEventInfo.LanguageNameMaxLength, allowEmpty: true);

        // Required with a default, so rows rolled up before version 25 become the rows of all searches.
        Add(form, nameof(SearchDailyInfo.SegmentID), FieldDataType.Integer, defaultValue: "0");

        return form;
    }

    internal static FormInfo ItemDailyForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(ItemDailyInfo.ItemDailyID));
        Add(form, nameof(ItemDailyInfo.Day), FieldDataType.Date);
        Add(form, nameof(ItemDailyInfo.IndexName), FieldDataType.Text, SearchEventInfo.IndexNameMaxLength);
        Add(form, nameof(ItemDailyInfo.ItemGuid), FieldDataType.Guid);
        Add(form, nameof(ItemDailyInfo.ClickedSearches), FieldDataType.Integer);
        Add(form, nameof(ItemDailyInfo.ClickPositionSum), FieldDataType.LongInteger);
        Add(form, nameof(ItemDailyInfo.Conversions), FieldDataType.Integer);
        Add(form, nameof(ItemDailyInfo.Endpoint), FieldDataType.Text, SearchEventInfo.EndpointMaxLength, allowEmpty: true);
        Add(form, nameof(ItemDailyInfo.LanguageName), FieldDataType.Text, SearchEventInfo.LanguageNameMaxLength, allowEmpty: true);
        Add(form, nameof(ItemDailyInfo.SegmentID), FieldDataType.Integer, defaultValue: "0");
        return form;
    }

    internal static FormInfo SynonymForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(SynonymInfo.SynonymID));
        Add(form, nameof(SynonymInfo.SynonymGuid), FieldDataType.Guid);
        Add(form, nameof(SynonymInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(SynonymInfo.Kind), FieldDataType.Text, SynonymInfo.KindMaxLength);
        Add(form, nameof(SynonymInfo.Input), FieldDataType.Text, SynonymLimits.TermLength, allowEmpty: true);
        Add(form, nameof(SynonymInfo.Terms), FieldDataType.LongText);
        Add(form, nameof(SynonymInfo.PublishedFromUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(SynonymInfo.PublishedUntilUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(SynonymInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the search definition class.</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    internal static FormInfo SearchDefinitionForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(SearchDefinitionInfo.SearchDefinitionID));
        Add(form, nameof(SearchDefinitionInfo.SearchDefinitionGuid), FieldDataType.Guid);
        Add(form, nameof(SearchDefinitionInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(SearchDefinitionInfo.SearchName), FieldDataType.Text, SearchDefinitionInfo.SearchNameMaxLength);
        Add(form, nameof(SearchDefinitionInfo.Definition), FieldDataType.LongText);
        Add(form, nameof(SearchDefinitionInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the stopword set class.</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    internal static FormInfo StopwordSetForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(StopwordSetInfo.StopwordSetID));
        Add(form, nameof(StopwordSetInfo.StopwordSetGuid), FieldDataType.Guid);
        Add(form, nameof(StopwordSetInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(StopwordSetInfo.Name), FieldDataType.Text, StopwordSetInfo.NameMaxLength);
        Add(form, nameof(StopwordSetInfo.Words), FieldDataType.LongText);
        Add(form, nameof(StopwordSetInfo.PublishedFromUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(StopwordSetInfo.PublishedUntilUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(StopwordSetInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the index settings class; every setting allows NULL, meaning "use the appsettings default".</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    internal static FormInfo IndexSettingsForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(IndexSettingsInfo.IndexSettingsID));
        Add(form, nameof(IndexSettingsInfo.IndexSettingsGuid), FieldDataType.Guid);
        Add(form, nameof(IndexSettingsInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(IndexSettingsInfo.FieldWeights), FieldDataType.LongText, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.SynonymWeight), FieldDataType.Double, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.SynonymMaxExpansions), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.RuleMaxBoostFactor), FieldDataType.Double, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.FacetValuesPerDimension), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.SuggestionMaxResults), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.SuggestionMinInputLength), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.SuggestionDidYouMeanBelow), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.TypoEnabled), FieldDataType.Boolean, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.TypoMinWordLength), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.TypoTwoEditMinLength), FieldDataType.Integer, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.TypoWeight), FieldDataType.Double, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.RankingMethod), FieldDataType.Text, TestVariantChanges.RankingMethodMaxLength, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.NaturalLanguageFilters), FieldDataType.Boolean, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.AiReview), FieldDataType.Boolean, allowEmpty: true);
        Add(form, nameof(IndexSettingsInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    internal static FormInfo BlockedSuggestionForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(BlockedSuggestionInfo.BlockedSuggestionID));
        Add(form, nameof(BlockedSuggestionInfo.BlockedSuggestionGuid), FieldDataType.Guid);
        Add(form, nameof(BlockedSuggestionInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(BlockedSuggestionInfo.Text), FieldDataType.Text, BlockedSuggestionInfo.TextMaxLength);
        Add(form, nameof(BlockedSuggestionInfo.MatchKey), FieldDataType.Text, BlockedSuggestionInfo.TextMaxLength);
        Add(form, nameof(BlockedSuggestionInfo.MatchMode), FieldDataType.Text, BlockedSuggestionInfo.MatchModeMaxLength);
        Add(form, nameof(BlockedSuggestionInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the curated suggestion class; only the language allows NULL, meaning every language.</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    internal static FormInfo CuratedSuggestionForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(CuratedSuggestionInfo.CuratedSuggestionID));
        Add(form, nameof(CuratedSuggestionInfo.CuratedSuggestionGuid), FieldDataType.Guid);
        Add(form, nameof(CuratedSuggestionInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(CuratedSuggestionInfo.LanguageName), FieldDataType.Text, SearchEventInfo.LanguageNameMaxLength, allowEmpty: true);
        Add(form, nameof(CuratedSuggestionInfo.Text), FieldDataType.Text, CuratedSuggestionInfo.TextMaxLength);
        Add(form, nameof(CuratedSuggestionInfo.MatchKey), FieldDataType.Text, CuratedSuggestionInfo.TextMaxLength);
        Add(form, nameof(CuratedSuggestionInfo.PublishedFromUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(CuratedSuggestionInfo.PublishedUntilUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(CuratedSuggestionInfo.SortOrder), FieldDataType.Integer);
        Add(form, nameof(CuratedSuggestionInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    internal static FormInfo RuleForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(RuleInfo.RuleID));
        Add(form, nameof(RuleInfo.RuleGuid), FieldDataType.Guid);
        Add(form, nameof(RuleInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(RuleInfo.DisplayName), FieldDataType.Text, RuleInfo.DisplayNameMaxLength);
        Add(form, nameof(RuleInfo.Description), FieldDataType.LongText, allowEmpty: true);
        Add(form, nameof(RuleInfo.Priority), FieldDataType.Integer);
        Add(form, nameof(RuleInfo.PublishedFromUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(RuleInfo.PublishedUntilUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(RuleInfo.Conditions), FieldDataType.LongText);
        Add(form, nameof(RuleInfo.Actions), FieldDataType.LongText);
        Add(form, nameof(RuleInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the report segment class; only the first-enabled time allows NULL, meaning never enabled.</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    /// <summary>The relevance grade class's columns.</summary>
    internal static FormInfo RelevanceGradeForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(RelevanceGradeInfo.RelevanceGradeID));
        Add(form, nameof(RelevanceGradeInfo.RelevanceGradeGuid), FieldDataType.Guid);
        Add(form, nameof(RelevanceGradeInfo.IndexName), FieldDataType.Text, SearchEventInfo.IndexNameMaxLength);
        Add(form, nameof(RelevanceGradeInfo.LanguageName), FieldDataType.Text, SearchEventInfo.LanguageNameMaxLength, allowEmpty: true);
        Add(form, nameof(RelevanceGradeInfo.QueryText), FieldDataType.Text, SearchEventInfo.QueryTextMaxLength);
        Add(form, nameof(RelevanceGradeInfo.ItemGuid), FieldDataType.Guid, allowEmpty: true);
        Add(form, nameof(RelevanceGradeInfo.Grade), FieldDataType.Integer);
        Add(form, nameof(RelevanceGradeInfo.IsDraft), FieldDataType.Boolean);
        Add(form, nameof(RelevanceGradeInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    internal static FormInfo SegmentForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(SegmentInfo.SegmentID));
        Add(form, nameof(SegmentInfo.SegmentGuid), FieldDataType.Guid);
        Add(form, nameof(SegmentInfo.DisplayName), FieldDataType.Text, SegmentInfo.DisplayNameMaxLength);
        Add(form, nameof(SegmentInfo.Conditions), FieldDataType.LongText);
        Add(form, nameof(SegmentInfo.Enabled), FieldDataType.Boolean);
        Add(form, nameof(SegmentInfo.RecordedSinceUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(SegmentInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the daily counts per A/B test variant; every column is required.</summary>
    /// <returns>The form definition.</returns>
    internal static FormInfo TestDailyForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(TestDailyInfo.TestDailyID));
        Add(form, nameof(TestDailyInfo.Day), FieldDataType.Date);
        Add(form, nameof(TestDailyInfo.TestGuid), FieldDataType.Guid);
        Add(form, nameof(TestDailyInfo.VariantKey), FieldDataType.Text, TestVariantInfo.VariantKeyMaxLength);
        Add(form, nameof(TestDailyInfo.IndexName), FieldDataType.Text, SearchEventInfo.IndexNameMaxLength);
        Add(form, nameof(TestDailyInfo.Searches), FieldDataType.Integer);
        Add(form, nameof(TestDailyInfo.ZeroResultSearches), FieldDataType.Integer);
        Add(form, nameof(TestDailyInfo.ClickedSearches), FieldDataType.Integer);
        Add(form, nameof(TestDailyInfo.Clicks), FieldDataType.Integer);
        Add(form, nameof(TestDailyInfo.ClickPositionSum), FieldDataType.LongInteger);
        Add(form, nameof(TestDailyInfo.ConvertedSearches), FieldDataType.Integer);
        Add(form, nameof(TestDailyInfo.Conversions), FieldDataType.Integer);
        Add(form, nameof(TestDailyInfo.SessionCount), FieldDataType.Integer);
        return form;
    }

    /// <summary>Declared columns of the A/B test class.</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    internal static FormInfo TestForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(TestInfo.TestID));
        Add(form, nameof(TestInfo.TestGuid), FieldDataType.Guid);
        Add(form, nameof(TestInfo.IndexName), FieldDataType.Text, RuleLimits.IndexNameLength);
        Add(form, nameof(TestInfo.DisplayName), FieldDataType.Text, TestInfo.DisplayNameMaxLength);
        Add(form, nameof(TestInfo.Description), FieldDataType.LongText, allowEmpty: true);
        Add(form, nameof(TestInfo.Status), FieldDataType.Text, TestInfo.StatusMaxLength);
        Add(form, nameof(TestInfo.StartedUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(TestInfo.StoppedUtc), FieldDataType.DateTime, allowEmpty: true);
        Add(form, nameof(TestInfo.AppliedVariantKey), FieldDataType.Text, TestVariantInfo.VariantKeyMaxLength, allowEmpty: true);
        Add(form, nameof(TestInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Declared columns of the A/B test variant class; only the changes allow NULL, meaning the variant changes nothing.</summary>
    /// <returns>A form definition with every column; only missing columns are added to an existing class.</returns>
    internal static FormInfo TestVariantForm()
    {
        var form = FormHelper.GetBasicFormDefinition(nameof(TestVariantInfo.VariantID));
        Add(form, nameof(TestVariantInfo.TestID), FieldDataType.Integer);
        Add(form, nameof(TestVariantInfo.VariantKey), FieldDataType.Text, TestVariantInfo.VariantKeyMaxLength);
        Add(form, nameof(TestVariantInfo.DisplayName), FieldDataType.Text, TestVariantInfo.DisplayNameMaxLength);
        Add(form, nameof(TestVariantInfo.TrafficPercent), FieldDataType.Integer);
        Add(form, nameof(TestVariantInfo.Changes), FieldDataType.LongText, allowEmpty: true);
        Add(form, nameof(TestVariantInfo.LastModified), FieldDataType.DateTime);
        return form;
    }

    /// <summary>Creates the unique key on the index name of running tests when it is missing; Kentico's index API cannot filter rows.</summary>
    private static void CreateRunningTestIndex()
    {
        string table = TestInfo.CLASS_NAME.Replace('.', '_');
        ConnectionHelper.ExecuteNonQuery(
            $"""
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{RunningTestIndexName}' AND object_id = OBJECT_ID(N'[{table}]'))
                CREATE UNIQUE INDEX [{RunningTestIndexName}] ON [{table}] ([{nameof(TestInfo.IndexName)}]) WHERE [{nameof(TestInfo.Status)}] = N'{TestInfo.StatusRunning}'
            """,
            null,
            QueryTypeEnum.SQLQuery);
    }

    private static void EnsureReceivedIndex(string indexName, string className) =>
        CreateAscendingIndex(indexName, className, false, nameof(SearchEventInfo.ReceivedUtc), nameof(SearchEventInfo.SearchId));

    // The tuple bool is "ascending" (undocumented; false produced a DESC index in 02-01). No-op when the index exists.
    private static void CreateAscendingIndex(string indexName, string className, bool isUnique, params string[] columns) =>
        new TableManager(null).CreateIndex(indexName, className.Replace('.', '_'), isUnique, columns.Select(column => (column, true)).ToList());

    /// <summary>Drops the named index of a class's table when it exists; a no-op otherwise.</summary>
    /// <param name="indexName">Index to drop; a constant of this class, never input.</param>
    /// <param name="className">Class whose table holds the index.</param>
    private static void DropIndexIfExists(string indexName, string className) =>
        ConnectionHelper.ExecuteNonQuery($"DROP INDEX IF EXISTS [{indexName}] ON [{className.Replace('.', '_')}]", null, QueryTypeEnum.SQLQuery);

    /// <summary>
    /// Deletes every rule whose GUID another rule has too, keeping the most recently modified of each GUID (on a tie, the highest ID); logs the
    /// deleted rules' IDs and GUIDs and, when any were deleted, clears the cached rules.
    /// </summary>
    private void RemoveDuplicateRules()
    {
        string table = RuleInfo.CLASS_NAME.Replace('.', '_');
        var deleted = ConnectionHelper.ExecuteQuery(
            $"""
            DELETE r OUTPUT deleted.[RuleID], deleted.[RuleGuid] FROM [{table}] r
            WHERE EXISTS (SELECT 1 FROM [{table}] k WHERE k.[RuleGuid] = r.[RuleGuid]
                AND (k.[LastModified] > r.[LastModified] OR (k.[LastModified] = r.[LastModified] AND k.[RuleID] > r.[RuleID])))
            """,
            null,
            QueryTypeEnum.SQLQuery).Tables[0].Rows.Cast<DataRow>().ToList();
        if (deleted.Count > 0)
        {
            // IDs and GUIDs only: a rule's name and content are the editors' text.
            logger.LogWarning(
                "Lucene Suite removed {Count} rules that repeated another rule's GUID, keeping the most recently modified of each: {Removed}.",
                deleted.Count,
                string.Join(", ", deleted.Select(row => $"{row["RuleID"]} ({row["RuleGuid"]})")));
            CacheHelper.TouchKey($"{RuleInfo.OBJECT_TYPE}|all");
        }
    }

    /// <summary>
    /// Rewrites every stored rule whose grouped conditions use the removed visitor context type to the contact group type, keeping its names; other
    /// rules are not written. Touches the rules cache key when any rule changed.
    /// </summary>
    private void RenameVisitorContextConditions()
    {
        string table = RuleInfo.CLASS_NAME.Replace('.', '_');
        var rows = ConnectionHelper.ExecuteQuery(
            $"SELECT [RuleID], [Conditions] FROM [{table}] WHERE [Conditions] LIKE '%' + @type + '%'",
            new QueryDataParameters { { "@type", RulePresets.LegacyVisitorContext } },
            QueryTypeEnum.SQLQuery).Tables[0].Rows.Cast<DataRow>().ToList();
        int renamed = 0;
        foreach (var row in rows)
        {
            if (RenameVisitorContext((string)row["Conditions"]) is { } conditions)
            {
                ConnectionHelper.ExecuteNonQuery(
                    $"UPDATE [{table}] SET [Conditions] = @conditions WHERE [RuleID] = @id",
                    new QueryDataParameters { { "@conditions", conditions }, { "@id", row["RuleID"] } },
                    QueryTypeEnum.SQLQuery);
                renamed++;
            }
        }

        if (renamed > 0)
        {
            logger.LogInformation("Lucene Suite changed the visitor context conditions of {Count} rules to contact group conditions.", renamed);
            CacheHelper.TouchKey($"{RuleInfo.OBJECT_TYPE}|all");
        }
    }

    /// <summary>Grouped rule conditions with each visitor context condition turned into a contact group condition with the same names.</summary>
    /// <param name="conditions">A rule's stored conditions JSON.</param>
    /// <returns>The rewritten JSON, or null when there is nothing to rewrite (another shape, unreadable JSON or no such condition).</returns>
    internal static string? RenameVisitorContext(string conditions)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(conditions);
        }
        catch (JsonException)
        {
            // An unreadable rule is left for the editor to fix; it already reads as invalid.
            return null;
        }

        bool changed = false;
        var entries = (root as JsonObject)?["groups"] as JsonArray ?? [];
        foreach (var entry in entries.OfType<JsonObject>().SelectMany(group => group["conditions"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (entry["type"] is JsonValue type && type.TryGetValue<string>(out var identifier)
                && string.Equals(identifier, RulePresets.LegacyVisitorContext, StringComparison.OrdinalIgnoreCase))
            {
                entry["type"] = RulePresets.ContactGroup;
                if (entry["properties"] is JsonObject properties && properties.Remove("contexts", out var names))
                {
                    properties["contactGroups"] = names;
                }

                changed = true;
            }
        }

        return changed ? root!.ToJsonString(MigrationJson) : null;
    }

    /// <summary>Writes rewritten rule JSON without escaping characters that are safe in the database, so names stay as stored.</summary>
    private static readonly JsonSerializerOptions MigrationJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static void AcquireLock(SqlConnection connection, SqlTransaction transaction)
    {
        int result = GetAppLock(connection, transaction, LockResource, "Transaction", LockTimeoutMs);
        if (result < 0)
        {
            throw new TimeoutException($"sp_getapplock '{LockResource}' returned {result}.");
        }
    }

    /// <summary>Runs an exclusive sp_getapplock and returns its result; negative means the lock was not granted.</summary>
    internal static int GetAppLock(SqlConnection connection, SqlTransaction? transaction, string resource, string owner, int timeoutMs)
    {
        using var command = new SqlCommand("sp_getapplock", connection, transaction)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = (timeoutMs / 1000) + 30,
        };
        command.Parameters.AddWithValue("@Resource", resource);
        command.Parameters.AddWithValue("@LockMode", "Exclusive");
        command.Parameters.AddWithValue("@LockOwner", owner);
        command.Parameters.AddWithValue("@LockTimeout", timeoutMs);
        var result = command.Parameters.Add("@Result", SqlDbType.Int);
        result.Direction = ParameterDirection.ReturnValue;
        command.ExecuteNonQuery();
        return (int)result.Value;
    }

    private ResourceInfo EnsureResource()
    {
        var resource = resources.Get().WhereEquals(nameof(ResourceInfo.ResourceName), ResourceName).FirstOrDefault() ?? new ResourceInfo();
        resource.ResourceName = ResourceName;
        resource.ResourceDisplayName = "Lucene Suite";
        resource.ResourceDescription = "Storage of XperienceCommunity.Lucene.Suite (search analytics and rules).";
        resource.ResourceIsInDevelopment = false;
        if (resource.HasChanged)
        {
            resources.Set(resource);
        }

        return resource;
    }

    private static void EnsureClass(ResourceInfo resource, ObjectTypeInfo typeInfo, string displayName, FormInfo declared)
    {
        var dataClass = DataClassInfoProvider.GetDataClassInfo(typeInfo.ObjectClassName);
        var form = declared;
        if (dataClass is null)
        {
            dataClass = DataClassInfo.New(typeInfo.ObjectType);
        }
        else
        {
            // Add-only: columns already installed (and their data) are never dropped or retyped here.
            form = new FormInfo(dataClass.ClassFormDefinition);
            form.CombineWithForm(declared, new CombineWithFormSettings());
        }

        dataClass.ClassName = typeInfo.ObjectClassName;
        dataClass.ClassTableName = typeInfo.ObjectClassName.Replace('.', '_');
        dataClass.ClassDisplayName = displayName;
        dataClass.ClassType = ClassType.OTHER;
        dataClass.ClassResourceID = resource.ResourceID;
        dataClass.ClassFormDefinition = form.GetXmlDefinition();
        if (dataClass.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(dataClass);
        }
    }

    /// <summary>
    /// Publishes the rows an older version had enabled, before their Enabled column (and a rule's validity window) is removed: an enabled
    /// row is published from its old start, or else from its last change, and until its old end. Does nothing once Enabled is gone.
    /// </summary>
    /// <param name="className">The class whose table holds the rows.</param>
    /// <param name="withValidity">Whether the table also has the rule's ValidFromUtc and ValidUntilUtc columns.</param>
    private static void PublishEnabledRows(string className, bool withValidity)
    {
        var form = new FormInfo(DataClassInfoProvider.GetDataClassInfo(className).ClassFormDefinition);
        if (form.GetFormField("Enabled") is null)
        {
            return;
        }

        // The dates stay in the server-local time the columns hold. A start left open becomes the last change, moved before an old end
        // that has already passed, so the publish date always precedes the unpublish date.
        string from = withValidity
            ? "COALESCE([ValidFromUtc], CASE WHEN [ValidUntilUtc] <= [LastModified] THEN DATEADD(second, -1, [ValidUntilUtc]) ELSE [LastModified] END)"
            : "[LastModified]";
        string until = withValidity ? "[ValidUntilUtc]" : "NULL";
        ConnectionHelper.ExecuteNonQuery(
            $"UPDATE [{className.Replace('.', '_')}] SET [PublishedFromUtc] = {from}, [PublishedUntilUtc] = {until} WHERE [Enabled] = 1 AND [PublishedFromUtc] IS NULL",
            null,
            QueryTypeEnum.SQLQuery);
    }

    /// <summary>Drops the named columns of an installed class with their data; columns it doesn't have are skipped.</summary>
    /// <param name="className">Class whose table is altered.</param>
    /// <param name="fieldNames">Columns the class no longer declares.</param>
    /// <remarks>Saves the class only when a column was there, which makes Kentico alter the table.</remarks>
    private static void RemoveFields(string className, params string[] fieldNames)
    {
        var dataClass = DataClassInfoProvider.GetDataClassInfo(className);
        var form = new FormInfo(dataClass.ClassFormDefinition);
        var present = fieldNames.Where(name => form.GetFormField(name) is not null).ToList();
        if (present.Count == 0)
        {
            return;
        }

        foreach (string name in present)
        {
            form.RemoveFormField(name);
        }

        dataClass.ClassFormDefinition = form.GetXmlDefinition();
        DataClassInfoProvider.SetDataClassInfo(dataClass);
    }

    /// <summary>Lets the named columns of an installed class store NULL; columns that already allow it are left alone, and existing values are kept.</summary>
    /// <param name="className">Class whose table is altered.</param>
    /// <param name="fieldNames">Columns that must allow NULL.</param>
    /// <remarks>Saves the class only when a column changed, which makes Kentico alter the table.</remarks>
    private static void EnsureNullable(string className, params string[] fieldNames)
    {
        var dataClass = DataClassInfoProvider.GetDataClassInfo(className);
        var form = new FormInfo(dataClass.ClassFormDefinition);
        bool changed = false;
        foreach (string name in fieldNames)
        {
            var field = form.GetFormField(name);
            if (!field.AllowEmpty)
            {
                field.AllowEmpty = true;
                form.UpdateFormField(name, field);
                changed = true;
            }
        }

        if (changed)
        {
            dataClass.ClassFormDefinition = form.GetXmlDefinition();
            DataClassInfoProvider.SetDataClassInfo(dataClass);
        }
    }

    private void EnsureActivityType(string codeName, string displayName, string description)
    {
        if (!activityTypes.Get().WhereEquals(nameof(ActivityTypeInfo.ActivityTypeName), codeName).Any())
        {
            activityTypes.Set(new ActivityTypeInfo
            {
                ActivityTypeName = codeName,
                ActivityTypeDisplayName = displayName,
                ActivityTypeDescription = description,
                ActivityTypeIsCustom = true,
                ActivityTypeEnabled = false,
            });
        }
    }

    private SettingsKeyInfo GetVersionKey() =>
        settingsKeys.Get().WhereEquals(nameof(SettingsKeyInfo.KeyName), VersionKeyName).FirstOrDefault() ?? new SettingsKeyInfo
        {
            KeyName = VersionKeyName,
            KeyDisplayName = "Lucene Suite installed schema version",
            KeyType = "int",
            KeyIsCustom = true,
            KeyIsHidden = true,
        };

    private void EnsureWatermarkKey()
    {
        if (!settingsKeys.Get().WhereEquals(nameof(SettingsKeyInfo.KeyName), WatermarkKeyName).Any())
        {
            settingsKeys.Set(new SettingsKeyInfo
            {
                KeyName = WatermarkKeyName,
                KeyDisplayName = "Lucene Suite rollup watermark (last rolled UTC day)",
                KeyType = "string",
                KeyValue = string.Empty,
                KeyIsCustom = true,
                KeyIsHidden = true,
            });
        }
    }

    private static int ParseVersion(SettingsKeyInfo key) =>
        int.TryParse(key.KeyValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    /// <summary>Declares one visible column on a form definition.</summary>
    /// <param name="form">The form receiving the column.</param>
    /// <param name="name">The column name.</param>
    /// <param name="dataType">A <see cref="FieldDataType"/> value.</param>
    /// <param name="size">Text length; 0 for other types.</param>
    /// <param name="allowEmpty">Whether the column allows NULL.</param>
    /// <param name="defaultValue">The column's default, or null for none.</param>
    private static void Add(FormInfo form, string name, string dataType, int size = 0, bool allowEmpty = false, string? defaultValue = null)
    {
        var field = new FormFieldInfo
        {
            Name = name,
            DataType = dataType,
            Size = size,
            AllowEmpty = allowEmpty,
            Visible = true,
            Enabled = true,
        };
        if (defaultValue is not null)
        {
            // The column's database default, which fills existing rows when the column is added.
            field.SetPropertyValue(FormFieldPropertyEnum.DefaultValue, defaultValue);
        }

        form.AddFormItem(field, -1);
    }
}
