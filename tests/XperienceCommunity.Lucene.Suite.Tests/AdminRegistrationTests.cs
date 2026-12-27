using System.Reflection;
using System.Runtime.CompilerServices;

using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Lucene.Admin;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Publishing;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

namespace XperienceCommunity.Lucene.Suite.Tests;

public class AdminRegistrationTests
{
    private static readonly Assembly AdminAssembly = typeof(SiteSearchApplication).Assembly;

    private static IEnumerable<UIPageAttribute> Pages =>
        AdminAssembly.GetCustomAttributes<UIPageAttribute>().Where(p => p is not UIApplicationAttribute);

    [Fact]
    public void Application_IsSiteSearchInDigitalMarketing()
    {
        var application = Assert.Single(AdminAssembly.GetCustomAttributes<UIApplicationAttribute>());

        // Literals, not constants: role grants are stored under these names, so they must never change.
        Assert.Equal("XperienceCommunity.Lucene.Suite.SiteSearch", application.Identifier);
        Assert.Equal(typeof(SiteSearchApplication), application.Type);
        Assert.Equal("site-search", application.Slug);
        Assert.Equal("Site search", AdminText.Resolve(application.Name));
        Assert.Equal(Icons.Magnifier, application.Icon);
        Assert.Equal(BaseApplicationCategories.DIGITAL_MARKETING, application.Category);
    }

    // Bug: a role cannot be granted A/B test management, or it is granted under the old ManageExperiments code name that old grants may still hold.
    [Fact]
    public void Application_DeclaresViewAndTheSevenCustomPermissions()
    {
        var permissions = typeof(SiteSearchApplication).GetCustomAttributes<UIPermissionAttribute>()
            .ToDictionary(p => p.Name, p => p.DisplayName);

        Assert.Equal(
            new HashSet<string> { SystemPermissions.VIEW, "LuceneSuite.ManageRules", "LuceneSuite.ManageSynonyms", "LuceneSuite.ManageIndexSettings", "LuceneSuite.ManageSearches", "LuceneSuite.ManageTests", "LuceneSuite.ManageSegments", "LuceneSuite.ManageRelevance" },
            permissions.Keys.ToHashSet());
        Assert.Equal("Manage rules", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_RULES]));
        Assert.Equal("Manage synonyms, stopwords and suggestions", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_SYNONYMS]));
        Assert.Equal("Manage index settings", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_INDEX_SETTINGS]));
        Assert.Equal("Manage searches", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_SEARCHES]));
        Assert.Equal("Manage A/B tests", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_TESTS]));
        Assert.Equal("Manage report segments", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_SEGMENTS]));
        Assert.Equal("Manage relevance grades", AdminText.Resolve(permissions[SiteSearchPermissions.MANAGE_RELEVANCE]));
    }

    // Bug: a viewer can change grades by calling the commands directly, a viewer cannot open the page or measure, or the page is not beside
    // Search reports in the index section.
    [Fact]
    public void RelevancePage_SitsInTheIndexSection_AndEveryWriteCommandNeedsManageRelevance()
    {
        const string manageRelevance = "LuceneSuite.ManageRelevance";
        var page = Assert.Single(Pages, p => p.Type == typeof(RelevancePage));
        Assert.Equal((typeof(SearchTuningSectionPage), "relevance", "Relevance", "@xperience-community/lucene-suite/Relevance"), (page.ParentType, page.Slug, AdminText.Resolve(page.Name), page.TemplateName));

        Assert.Equal(SystemPermissions.VIEW, typeof(RelevancePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(SystemPermissions.VIEW, Command(nameof(RelevancePage.Measure)));
        Assert.Equal(SystemPermissions.VIEW, Command(nameof(RelevancePage.Search)));
        Assert.Equal(SystemPermissions.VIEW, Command(nameof(RelevancePage.TopSearches)));
        Assert.Equal(manageRelevance, Command(nameof(RelevancePage.SaveGrades)));
        Assert.Equal(manageRelevance, Command(nameof(RelevancePage.DeleteQuery)));
        Assert.Equal(manageRelevance, Command(nameof(RelevancePage.AddTopSearches)));

        static string? Command(string method) =>
            typeof(RelevancePage).GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    // Bug: a user without Manage segments can change segments by calling the commands directly, or a viewer cannot open the list and the
    // read-only edit page (the condition types and settings forms they show); or the segments list is not next to Indexes.
    [Fact]
    public void SegmentPages_SitNextToIndexes_AndEveryWriteCommandNeedsManageSegments()
    {
        const string manageSegments = "LuceneSuite.ManageSegments";
        var listing = Assert.Single(Pages, p => p.Type == typeof(SegmentListingPage));
        Assert.Equal((typeof(SiteSearchApplication), "segments", "Segments", TemplateNames.LISTING), (listing.ParentType, listing.Slug, AdminText.Resolve(listing.Name), listing.TemplateName));
        Assert.Equal((typeof(SegmentListingPage), TemplateNames.EDIT), Assert.Single(Pages, p => p.Type == typeof(SegmentCreatePage)) is var create ? (create.ParentType, create.TemplateName) : default);
        Assert.Equal((typeof(SegmentListingPage), TemplateNames.EDIT), Assert.Single(Pages, p => p.Type == typeof(SegmentEditPage)) is var edit ? (edit.ParentType, edit.TemplateName) : default);

        Assert.Equal(SystemPermissions.VIEW, typeof(SegmentListingPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSegments, typeof(SegmentCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(SystemPermissions.VIEW, typeof(SegmentEditPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSegments, Command(typeof(SegmentListingPage), nameof(SegmentListingPage.Delete)));
        foreach (var page in new[] { typeof(SegmentCreatePage), typeof(SegmentEditPage) })
        {
            Assert.Equal(manageSegments, Command(page, nameof(SegmentEditPageBase.Submit)));
            Assert.Equal(manageSegments, Command(page, nameof(SegmentEditPageBase.Change)));
            Assert.Equal(manageSegments, Command(page, nameof(SegmentEditPageBase.ValidateSection)));
            Assert.Equal(manageSegments, Command(page, nameof(SegmentEditPageBase.RuleEntryValidate)));
            Assert.Equal(SystemPermissions.VIEW, Command(page, nameof(SegmentEditPageBase.RuleTypes)));
            Assert.Equal(SystemPermissions.VIEW, Command(page, nameof(SegmentEditPageBase.RuleEntryForm)));
        }

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void Pages_FormTheChainApplicationListingSectionQueryTester()
    {
        var parents = Pages.ToDictionary(p => p.Type, p => p.ParentType);

        Assert.Equal(typeof(SiteSearchApplication), parents[typeof(SiteSearchIndexListingPage)]);
        Assert.Equal(typeof(SiteSearchIndexListingPage), parents[typeof(SearchTuningSectionPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(QueryTesterPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(RuleListingPage)]);
        Assert.Equal(typeof(RuleListingPage), parents[typeof(RuleCreatePage)]);
        Assert.Equal(typeof(RuleListingPage), parents[typeof(RuleEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(SynonymListingPage)]);
        Assert.Equal(typeof(SynonymListingPage), parents[typeof(SynonymCreatePage)]);
        Assert.Equal(typeof(SynonymListingPage), parents[typeof(SynonymEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(SearchReportsPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(BlockedSuggestionListingPage)]);
        Assert.Equal(typeof(BlockedSuggestionListingPage), parents[typeof(BlockedSuggestionCreatePage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(CuratedSuggestionListingPage)]);
        Assert.Equal(typeof(CuratedSuggestionListingPage), parents[typeof(CuratedSuggestionCreatePage)]);
        Assert.Equal(typeof(CuratedSuggestionListingPage), parents[typeof(CuratedSuggestionEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(StopwordSetListingPage)]);
        Assert.Equal(typeof(StopwordSetListingPage), parents[typeof(StopwordSetCreatePage)]);
        Assert.Equal(typeof(StopwordSetListingPage), parents[typeof(StopwordSetEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(IndexSettingsEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(SearchListingPage)]);
        Assert.Equal(typeof(SearchListingPage), parents[typeof(SearchCreatePage)]);
        Assert.Equal(typeof(SearchListingPage), parents[typeof(SearchEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(TestListingPage)]);
        Assert.Equal(typeof(TestListingPage), parents[typeof(TestCreatePage)]);
        Assert.Equal(typeof(TestListingPage), parents[typeof(TestSectionPage)]);
        Assert.Equal(typeof(TestSectionPage), parents[typeof(TestResultsPage)]);
        Assert.Equal(typeof(TestSectionPage), parents[typeof(TestSettingsPage)]);
        Assert.Equal(typeof(SiteSearchApplication), parents[typeof(SegmentListingPage)]);
        Assert.Equal(typeof(SegmentListingPage), parents[typeof(SegmentCreatePage)]);
        Assert.Equal(typeof(SegmentListingPage), parents[typeof(SegmentEditPage)]);
        Assert.Equal(typeof(SearchTuningSectionPage), parents[typeof(RelevancePage)]);
        Assert.Equal(31, parents.Count);
    }

    [Fact]
    public void Pages_AreNeverParentedToLuceneAdminPages()
    {
        var luceneAdmin = typeof(IndexListingPage).Assembly;

        Assert.All(Pages, p => Assert.NotEqual(luceneAdmin, p.ParentType.Assembly));
    }

    [Fact]
    public void Pages_EvaluateViewAndTheSearchCommandRequiresView()
    {
        Type[] createPages = [typeof(RuleCreatePage), typeof(SynonymCreatePage), typeof(BlockedSuggestionCreatePage), typeof(CuratedSuggestionCreatePage), typeof(StopwordSetCreatePage), typeof(SearchCreatePage), typeof(TestCreatePage), typeof(SegmentCreatePage)];
        Assert.All(Pages.Where(p => !createPages.Contains(p.Type)), p => Assert.Equal(SystemPermissions.VIEW, p.Type.GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission));
        Assert.Equal(SystemPermissions.VIEW, typeof(QueryTesterPage).GetMethod(nameof(QueryTesterPage.Search))!.GetCustomAttribute<PageCommandAttribute>()!.Permission);
        Assert.Equal(SystemPermissions.VIEW, typeof(SearchReportsPage).GetMethod(nameof(SearchReportsPage.Report))!.GetCustomAttribute<PageCommandAttribute>()!.Permission);
        Assert.Equal(SystemPermissions.VIEW, typeof(SearchReportsPage).GetMethod(nameof(SearchReportsPage.Queries))!.GetCustomAttribute<PageCommandAttribute>()!.Permission);
        Assert.Equal(SystemPermissions.VIEW, typeof(SearchReportsPage).GetMethod(nameof(SearchReportsPage.TopItems))!.GetCustomAttribute<PageCommandAttribute>()!.Permission);
    }

    [Fact]
    public void ReportsPage_IsTheFirstSectionPage_WithItsClientTemplate()
    {
        var reports = Assert.Single(Pages, p => p.Type == typeof(SearchReportsPage));

        Assert.Equal(("reports", "@xperience-community/lucene-suite/SearchReports", Icons.Graph), (reports.Slug, reports.TemplateName, reports.Icon));
        Assert.True(reports.Order < Assert.Single(Pages, p => p.Type == typeof(QueryTesterPage)).Order);
    }

    [Fact]
    public void RulePages_AreRegistered_TheListingWithItsClientTemplate()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(RuleListingPage));
        Assert.Equal(("rules", "@xperience-community/lucene-suite/RuleListing", Icons.ListBullets), (listing.Slug, listing.TemplateName, listing.Icon));
        Assert.True(listing.Order > Assert.Single(Pages, p => p.Type == typeof(QueryTesterPage)).Order);

        var create = Assert.Single(Pages, p => p.Type == typeof(RuleCreatePage));
        Assert.Equal(("create", TemplateNames.EDIT), (create.Slug, create.TemplateName));

        var edit = Assert.Single(Pages, p => p.Type == typeof(RuleEditPage));
        Assert.Equal((PageParameterConstants.PARAMETERIZED_SLUG, TemplateNames.EDIT), (edit.Slug, edit.TemplateName));
    }

    [Fact]
    public void RuleChanges_RequireManageRules_NotSystemPermissionsTheAppLacks()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageRules = "LuceneSuite.ManageRules";

        Assert.Equal(manageRules, typeof(RuleCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        foreach (string bulk in new[] { nameof(RuleListingPage.Publish), nameof(RuleListingPage.Unpublish), nameof(RuleListingPage.ChangePriority), nameof(RuleListingPage.Delete) })
        {
            Assert.Equal(manageRules, Command(typeof(RuleListingPage), bulk));
        }

        Assert.Equal(SystemPermissions.VIEW, Command(typeof(RuleListingPage), nameof(RuleListingPage.List)));
        foreach (var page in new[] { typeof(RuleCreatePage), typeof(RuleEditPage) })
        {
            Assert.Equal(manageRules, Command(page, nameof(RuleEditPageBase.Submit)));
            Assert.Equal(manageRules, Command(page, nameof(RuleEditPageBase.Change)));
            Assert.Equal(manageRules, Command(page, nameof(RuleEditPageBase.ValidateSection)));
            Assert.Equal(manageRules, Command(page, nameof(RuleEditPageBase.RuleEntryValidate)));
            Assert.Equal(manageRules, Command(page, nameof(RuleEditPageBase.Publish)));
            // Display only, and shown to read-only viewers of the edit page.
            Assert.Equal(SystemPermissions.VIEW, Command(page, nameof(RuleEditPageBase.RuleTypes)));
            Assert.Equal(SystemPermissions.VIEW, Command(page, nameof(RuleEditPageBase.RuleEntryForm)));
            Assert.Equal(SystemPermissions.VIEW, Command(page, nameof(RuleEditPageBase.IndexFields)));
        }

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void RuleFormComponents_HaveTheirClientNames()
    {
        // The names must match the exports registered in Client/src/entry.tsx; the components need no state to answer.
        Assert.Equal("@xperience-community/lucene-suite/RuleConditions", Uninitialized<RuleConditionsFormComponent>().ClientComponentName);
        Assert.Equal("@xperience-community/lucene-suite/PublishStatus", Uninitialized<PublishStatusFormComponent>().ClientComponentName);

        static T Uninitialized<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }

    [Fact]
    public void SynonymPages_AreRegisteredWithNativeTemplates()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(SynonymListingPage));
        Assert.Equal(("synonyms", TemplateNames.LISTING, Icons.ArrowsH), (listing.Slug, listing.TemplateName, listing.Icon));
        Assert.True(listing.Order > Assert.Single(Pages, p => p.Type == typeof(RuleListingPage)).Order);
        Assert.Equal(("create", TemplateNames.EDIT), Shape(typeof(SynonymCreatePage)));
        Assert.Equal((PageParameterConstants.PARAMETERIZED_SLUG, TemplateNames.EDIT), Shape(typeof(SynonymEditPage)));

        static (string, string) Shape(Type page) => Assert.Single(Pages, p => p.Type == page) is var registered ? (registered.Slug, registered.TemplateName) : default;
    }

    [Fact]
    public void SynonymChanges_RequireManageSynonyms_NotSystemPermissionsTheAppLacks()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageSynonyms = "LuceneSuite.ManageSynonyms";

        Assert.Equal(manageSynonyms, typeof(SynonymCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSynonyms, Command(typeof(SynonymListingPage), nameof(SynonymListingPage.Delete)));
        foreach (var page in new[] { typeof(SynonymCreatePage), typeof(SynonymEditPage) })
        {
            Assert.Equal(manageSynonyms, Command(page, nameof(SynonymEditPageBase.Submit)));
            Assert.Equal(manageSynonyms, Command(page, nameof(SynonymEditPageBase.Change)));
            Assert.Equal(manageSynonyms, Command(page, nameof(SynonymEditPageBase.ValidateTerms)));
        }

        // Publishing a synonym, stopword set or suggestion changes searches like saving it.
        foreach (var page in new[] { typeof(SynonymEditPage), typeof(StopwordSetEditPage), typeof(CuratedSuggestionEditPage) })
        {
            Assert.Equal(manageSynonyms, Command(page, "Publish"));
        }

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void CuratedSuggestionPages_AreRegisteredWithNativeTemplates_DirectlyAboveBlockedSuggestions()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(CuratedSuggestionListingPage));
        Assert.Equal(("suggestions", "Suggestions", TemplateNames.LISTING, Icons.LightBulb), (listing.Slug, AdminText.Resolve(listing.Name), listing.TemplateName, listing.Icon));

        // Nothing in the section's menu sits between Suggestions and Blocked suggestions.
        int blocked = Assert.Single(Pages, p => p.Type == typeof(BlockedSuggestionListingPage)).Order;
        Assert.True(listing.Order < blocked);
        Assert.DoesNotContain(Pages, p => p.ParentType == typeof(SearchTuningSectionPage) && p.Order > listing.Order && p.Order < blocked);

        Assert.Equal(("create", "Add suggestion", TemplateNames.EDIT), Shape(typeof(CuratedSuggestionCreatePage)));
        Assert.Equal((PageParameterConstants.PARAMETERIZED_SLUG, "Edit suggestion", TemplateNames.EDIT), Shape(typeof(CuratedSuggestionEditPage)));
        Assert.Equal(2, Pages.Count(p => p.ParentType == typeof(CuratedSuggestionListingPage)));

        // The name must match the export registered in Client/src/entry.tsx.
        Assert.Equal("@xperience-community/lucene-suite/CuratedSuggestionText", ((CuratedSuggestionTextFormComponent)RuntimeHelpers.GetUninitializedObject(typeof(CuratedSuggestionTextFormComponent))).ClientComponentName);

        static (string, string, string) Shape(Type page) => Assert.Single(Pages, p => p.Type == page) is var registered ? (registered.Slug, AdminText.Resolve(registered.Name), registered.TemplateName) : default;
    }

    [Fact]
    public void CuratedSuggestionChanges_RequireManageSynonyms_AndViewingNeedsOnlyView()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageSynonyms = "LuceneSuite.ManageSynonyms";

        Assert.Equal(SystemPermissions.VIEW, typeof(CuratedSuggestionListingPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(SystemPermissions.VIEW, typeof(CuratedSuggestionEditPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSynonyms, typeof(CuratedSuggestionCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        foreach (var page in new[] { typeof(CuratedSuggestionCreatePage), typeof(CuratedSuggestionEditPage) })
        {
            Assert.Equal(manageSynonyms, Command(page, nameof(CuratedSuggestionEditPageBase.Submit)));
            Assert.Equal(manageSynonyms, Command(page, nameof(CuratedSuggestionEditPageBase.Change)));
        }

        foreach (string command in new[] { nameof(CuratedSuggestionListingPage.MoveToTop), nameof(CuratedSuggestionListingPage.MoveUp), nameof(CuratedSuggestionListingPage.MoveDown), nameof(CuratedSuggestionListingPage.Delete) })
        {
            Assert.Equal(manageSynonyms, Command(typeof(CuratedSuggestionListingPage), command));
        }

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void BlockedSuggestionPages_AreRegisteredWithNativeTemplates_AfterSynonyms()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(BlockedSuggestionListingPage));
        Assert.Equal(("blocked-suggestions", TemplateNames.LISTING, Icons.BanSign, 400), (listing.Slug, listing.TemplateName, listing.Icon, listing.Order));
        Assert.True(listing.Order > Assert.Single(Pages, p => p.Type == typeof(SynonymListingPage)).Order);

        var create = Assert.Single(Pages, p => p.Type == typeof(BlockedSuggestionCreatePage));
        Assert.Equal(("create", TemplateNames.EDIT), (create.Slug, create.TemplateName));
        Assert.DoesNotContain(Pages, p => p.ParentType == typeof(BlockedSuggestionListingPage) && p.Type != typeof(BlockedSuggestionCreatePage));
    }

    [Fact]
    public void BlockedSuggestionChanges_RequireManageSynonyms_NotSystemPermissionsTheAppLacks()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageSynonyms = "LuceneSuite.ManageSynonyms";

        Assert.Equal(manageSynonyms, typeof(BlockedSuggestionCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSynonyms, Command(typeof(BlockedSuggestionListingPage), nameof(BlockedSuggestionListingPage.Delete)));
        Assert.Equal(manageSynonyms, Command(typeof(BlockedSuggestionCreatePage), nameof(BlockedSuggestionCreatePage.Submit)));
        Assert.Equal(manageSynonyms, Command(typeof(BlockedSuggestionCreatePage), nameof(BlockedSuggestionCreatePage.Change)));
        Assert.Equal(manageSynonyms, Command(typeof(SearchReportsPage), nameof(SearchReportsPage.BlockSuggestion)));

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void StopwordPages_AreRegisteredWithNativeTemplates_BetweenSynonymsAndBlockedSuggestions()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(StopwordSetListingPage));
        Assert.Equal(("stopwords", "Stopwords", TemplateNames.LISTING, Icons.RestrictionList, 350), (listing.Slug, AdminText.Resolve(listing.Name), listing.TemplateName, listing.Icon, listing.Order));
        Assert.True(listing.Order > Assert.Single(Pages, p => p.Type == typeof(SynonymListingPage)).Order);
        Assert.True(listing.Order < Assert.Single(Pages, p => p.Type == typeof(BlockedSuggestionListingPage)).Order);

        Assert.Equal(("create", TemplateNames.EDIT), Shape(typeof(StopwordSetCreatePage)));
        // One Create page covers empty sets and presets: the listing's only other child is the edit page.
        Assert.Equal(2, Pages.Count(p => p.ParentType == typeof(StopwordSetListingPage)));
        Assert.Equal((PageParameterConstants.PARAMETERIZED_SLUG, TemplateNames.EDIT), Shape(typeof(StopwordSetEditPage)));

        // The name must match the export registered in Client/src/entry.tsx.
        Assert.Equal("@xperience-community/lucene-suite/StopwordWords", ((StopwordWordsFormComponent)RuntimeHelpers.GetUninitializedObject(typeof(StopwordWordsFormComponent))).ClientComponentName);

        static (string, string) Shape(Type page) => Assert.Single(Pages, p => p.Type == page) is var registered ? (registered.Slug, registered.TemplateName) : default;
    }

    [Fact]
    public void StopwordChanges_RequireManageSynonyms_AndViewingNeedsOnlyView()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageSynonyms = "LuceneSuite.ManageSynonyms";

        Assert.Equal(SystemPermissions.VIEW, typeof(StopwordSetListingPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(SystemPermissions.VIEW, typeof(StopwordSetEditPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSynonyms, typeof(StopwordSetCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageSynonyms, Command(typeof(StopwordSetListingPage), nameof(StopwordSetListingPage.Delete)));
        foreach (var page in new[] { typeof(StopwordSetCreatePage), typeof(StopwordSetEditPage) })
        {
            Assert.Equal(manageSynonyms, Command(page, nameof(StopwordSetEditPageBase.Submit)));
            Assert.Equal(manageSynonyms, Command(page, nameof(StopwordSetEditPageBase.Change)));
            Assert.Equal(manageSynonyms, Command(page, nameof(StopwordSetEditPageBase.ValidateWords)));
        }

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void IndexSettingsPage_IsANativeEditPage_AfterTheOtherTuningPages()
    {
        var page = Assert.Single(Pages, p => p.Type == typeof(IndexSettingsEditPage));

        Assert.Equal(("settings", "Index settings", TemplateNames.EDIT, Icons.Cogwheel), (page.Slug, AdminText.Resolve(page.Name), page.TemplateName, page.Icon));
        Assert.All(Pages.Where(p => p.ParentType == typeof(SearchTuningSectionPage) && p.Type != typeof(IndexSettingsEditPage) && p.Type != typeof(SearchListingPage)), other => Assert.True(other.Order < page.Order, other.Name));

        // The name must match the export registered in Client/src/entry.tsx.
        Assert.Equal("@xperience-community/lucene-suite/FieldWeights", ((FieldWeightsFormComponent)RuntimeHelpers.GetUninitializedObject(typeof(FieldWeightsFormComponent))).ClientComponentName);
    }

    [Fact]
    public void IndexSettingsChanges_RequireManageIndexSettings_AndNothingElseUsesIt()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageIndexSettings = "LuceneSuite.ManageIndexSettings";

        Assert.Equal(SystemPermissions.VIEW, typeof(IndexSettingsEditPage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        Assert.Equal(manageIndexSettings, Command(typeof(IndexSettingsEditPage), nameof(IndexSettingsEditPage.Submit)));
        Assert.Equal(manageIndexSettings, Command(typeof(IndexSettingsEditPage), nameof(IndexSettingsEditPage.Change)));
        Assert.Equal(manageIndexSettings, Command(typeof(IndexSettingsEditPage), nameof(IndexSettingsEditPage.ResetToSiteDefaults)));

        // Rule and synonym managers gain nothing here, and the new permission gates nothing else.
        var users = AdminAssembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttribute<PageCommandAttribute>()?.Permission == manageIndexSettings)
                .Select(method => $"{type.Name}.{method.Name}")
                .Concat(type.GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission == manageIndexSettings ? [type.Name] : []))
            .Order(StringComparer.Ordinal);
        Assert.Equal(["IndexSettingsEditPage.Change", "IndexSettingsEditPage.ResetToSiteDefaults", "IndexSettingsEditPage.Submit"], users);

        static string? Command(Type page, string method) =>
            page.GetMethods().Single(m => m.Name == method && m.GetCustomAttribute<PageCommandAttribute>() is not null).GetCustomAttribute<PageCommandAttribute>()!.Permission;
    }

    [Fact]
    public void SearchPages_AreRegisteredWithNativeTemplates_AfterIndexSettings()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(SearchListingPage));
        Assert.Equal(("searches", "Searches", TemplateNames.LISTING, 500), (listing.Slug, AdminText.Resolve(listing.Name), listing.TemplateName, listing.Order));
        Assert.True(listing.Order > Assert.Single(Pages, p => p.Type == typeof(IndexSettingsEditPage)).Order);
        Assert.Equal(("create", TemplateNames.EDIT), Shape(typeof(SearchCreatePage)));
        Assert.Equal((PageParameterConstants.PARAMETERIZED_SLUG, TemplateNames.EDIT), Shape(typeof(SearchEditPage)));

        // The names must match the exports registered in Client/src/entry.tsx.
        Assert.Equal(
            ["SearchShowOnly", "SearchFilters", "SearchSorts", "SearchStatus", "SearchSample"],
            new[] { typeof(SearchShowOnlyFormComponent), typeof(SearchFiltersFormComponent), typeof(SearchSortsFormComponent), typeof(SearchStatusFormComponent), typeof(SearchSampleFormComponent) }
                .Select(type => ((string)type.GetProperty("ClientComponentName")!.GetValue(RuntimeHelpers.GetUninitializedObject(type))!).Replace("@xperience-community/lucene-suite/", string.Empty, StringComparison.Ordinal)));

        static (string, string) Shape(Type page) => Assert.Single(Pages, p => p.Type == page) is var registered ? (registered.Slug, registered.TemplateName) : default;
    }

    // Bug: the menu entry lands elsewhere, a test opens on Settings instead of Results, or a component name drifts from entry.tsx so the field renders blank.
    [Fact]
    public void TestPages_AreRegistered_AfterSearchReports_WithResultsFirst_AndTheirClientComponents()
    {
        var listing = Assert.Single(Pages, p => p.Type == typeof(TestListingPage));
        Assert.Equal(("ab-tests", TemplateNames.LISTING, 75), (listing.Slug, listing.TemplateName, listing.Order));
        Assert.True(listing.Order > Assert.Single(Pages, p => p.Type == typeof(SearchReportsPage)).Order);
        Assert.True(listing.Order < Assert.Single(Pages, p => p.Type == typeof(QueryTesterPage)).Order);
        Assert.Equal(("create", TemplateNames.EDIT), Shape(typeof(TestCreatePage)));
        Assert.Equal((PageParameterConstants.PARAMETERIZED_SLUG, TemplateNames.SECTION_LAYOUT), Shape(typeof(TestSectionPage)));
        Assert.Equal(("results", "@xperience-community/lucene-suite/TestResults"), Shape(typeof(TestResultsPage)));
        Assert.Equal(("settings", TemplateNames.EDIT), Shape(typeof(TestSettingsPage)));
        Assert.True(Assert.Single(Pages, p => p.Type == typeof(TestResultsPage)).Order < Assert.Single(Pages, p => p.Type == typeof(TestSettingsPage)).Order);

        // The names must match the exports registered in Client/src/entry.tsx.
        Assert.Equal(
            ["TestStatus", "TestVariants", "RankingMethod"],
            new[] { typeof(TestStatusFormComponent), typeof(TestVariantsFormComponent), typeof(RankingMethodFormComponent) }
                .Select(type => ((string)type.GetProperty("ClientComponentName")!.GetValue(RuntimeHelpers.GetUninitializedObject(type))!).Replace("@xperience-community/lucene-suite/", string.Empty, StringComparison.Ordinal)));

        static (string, string) Shape(Type page) => Assert.Single(Pages, p => p.Type == page) is var registered ? (registered.Slug, registered.TemplateName) : default;
    }

    // Bug: a View-only role can save, start, stop or delete a test by calling the command directly.
    [Fact]
    public void TestCommands_ChangesNeedManageTests_ReadsNeedView_AndEveryCommandDeclaresOne()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageTests = "LuceneSuite.ManageTests";
        var expected = new Dictionary<string, string>
        {
            ["Submit"] = manageTests,
            ["Change"] = manageTests,
            ["Delete"] = manageTests,
            ["StartTest"] = manageTests,
            ["StopTest"] = manageTests,
            ["DeleteTest"] = manageTests,
            ["ValidateTest"] = manageTests,
            ["SearchRules"] = manageTests,
            ["Apply"] = manageTests,
            ["LoadData"] = SystemPermissions.VIEW,
            ["Load"] = SystemPermissions.VIEW,
        };

        Assert.Equal(manageTests, typeof(TestCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        foreach (var page in new[] { typeof(TestListingPage), typeof(TestCreatePage), typeof(TestSettingsPage), typeof(TestSectionPage), typeof(TestResultsPage) })
        {
            var commands = page.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(method => method.GetCustomAttribute<PageCommandAttribute>() is not null && method.Name is not ("ExportListingData" or "ComponentCommand"))
                .ToList();
            // The listing's Change is Kentico's filter-form change, a read.
            Assert.All(commands, command => Assert.Equal(
                (command.Name, page == typeof(TestListingPage) && command.Name == "Change" ? SystemPermissions.VIEW : expected.GetValueOrDefault(command.Name)),
                (command.Name, command.GetCustomAttribute<PageCommandAttribute>()!.Permission)));
        }
    }

    [Fact]
    public void SearchCommands_ChangesNeedManageSearches_ReadsNeedView_AndEveryCommandDeclaresOne()
    {
        // Literal, not the constant: role grants are stored under this name.
        const string manageSearches = "LuceneSuite.ManageSearches";
        var expected = new Dictionary<string, string>
        {
            ["Submit"] = manageSearches,
            ["Change"] = manageSearches,
            ["Delete"] = manageSearches,
            ["Validate"] = manageSearches,
            ["CheckName"] = manageSearches,
            ["SampleDocuments"] = SystemPermissions.VIEW,
            ["FieldValues"] = SystemPermissions.VIEW,
            ["Preview"] = SystemPermissions.VIEW,
            // Kentico's own listing commands: the rows and the column settings.
            ["LoadData"] = SystemPermissions.VIEW,
        };

        Assert.Equal(manageSearches, typeof(SearchCreatePage).GetCustomAttribute<UIEvaluatePermissionAttribute>()?.Permission);
        foreach (var page in new[] { typeof(SearchListingPage), typeof(SearchCreatePage), typeof(SearchEditPage) })
        {
            // Every public command the client can call, declared here or inherited from Kentico; ExportListingData and ComponentCommand
            // carry no permission in Kentico and are left to its own checks.
            var commands = page.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(method => method.GetCustomAttribute<PageCommandAttribute>() is not null && method.Name is not ("ExportListingData" or "ComponentCommand"))
                .ToList();
            Assert.NotEmpty(commands);
            // The listing's Change is Kentico's filter-form change, a read.
            Assert.All(commands, command => Assert.Equal(
                (command.Name, page == typeof(SearchListingPage) && command.Name == "Change" ? SystemPermissions.VIEW : expected.GetValueOrDefault(command.Name)),
                (command.Name, command.GetCustomAttribute<PageCommandAttribute>()!.Permission)));
        }

        // Kentico's Submit, Change and Delete check only View, so the pages must override them.
        Assert.Equal(typeof(SearchEditPageBase), typeof(SearchEditPage).GetMethod("Submit")!.DeclaringType);
        Assert.Equal(typeof(SearchEditPageBase), typeof(SearchEditPage).GetMethod("Change")!.DeclaringType);
        Assert.Equal(typeof(SearchListingPage), typeof(SearchListingPage).GetMethod("Delete")!.DeclaringType);
    }

    [Fact]
    public void EveryRoutedSuitePage_ValidatesItsIndex()
    {
        // Kentico validates only the requested node, so each page below the section must repeat the index check. The segments listing has no index.
        var routed = Pages.Where(p => p.Type != typeof(SiteSearchIndexListingPage) && p.Type != typeof(SegmentListingPage)).Select(p => p.Type);

        Assert.All(routed, page => Assert.Equal(AdminAssembly, page.GetMethod("ValidatePage")!.DeclaringType!.Assembly));
    }

    [Fact]
    public void QueryTester_HasAMenuIcon() =>
        Assert.Equal(Icons.Magnifier, Assert.Single(Pages, p => p.Type == typeof(QueryTesterPage)).Icon);

    [Fact]
    public void IndexListing_FormatsEntriesByIndexNameAndHasAnEmptyStateCallout()
    {
        var entries = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["dancinggoat"] = 38 };

        Assert.Equal("38", SiteSearchIndexListingPage.FormatEntries(entries, "DancingGoat"));
        Assert.Equal(string.Empty, SiteSearchIndexListingPage.FormatEntries(entries, "missing"));
        Assert.Equal(string.Empty, SiteSearchIndexListingPage.FormatEntries(entries, null));

        var callout = SiteSearchIndexListingPage.NoIndexesCallout();
        Assert.Equal(SiteSearchIndexListingPage.NoIndexesHeadline, callout.Headline);
        Assert.Equal(CalloutType.QuickTip, callout.Type);
    }
}
