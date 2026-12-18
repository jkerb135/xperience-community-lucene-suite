namespace XperienceCommunity.Lucene.Suite.Admin;

/// <summary>Custom permissions of the Site search application, assignable per role in the Roles application.</summary>
public static class SiteSearchPermissions
{
    /// <summary>Create, edit and delete search rules.</summary>
    public const string MANAGE_RULES = "LuceneSuite.ManageRules";

    /// <summary>Display name of <see cref="MANAGE_RULES"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_RULES_DISPLAY_NAME = "{$lucenesuite.admin.permission.managerules$}";

    /// <summary>Create, edit and delete synonyms.</summary>
    public const string MANAGE_SYNONYMS = "LuceneSuite.ManageSynonyms";

    /// <summary>Display name of <see cref="MANAGE_SYNONYMS"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_SYNONYMS_DISPLAY_NAME = "{$lucenesuite.admin.permission.managesynonyms$}";

    /// <summary>Change an index's settings (field weights and tuning values).</summary>
    public const string MANAGE_INDEX_SETTINGS = "LuceneSuite.ManageIndexSettings";

    /// <summary>Display name of <see cref="MANAGE_INDEX_SETTINGS"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_INDEX_SETTINGS_DISPLAY_NAME = "{$lucenesuite.admin.permission.manageindexsettings$}";

    /// <summary>Create, edit and delete the searches stored in the admin.</summary>
    public const string MANAGE_SEARCHES = "LuceneSuite.ManageSearches";

    /// <summary>Display name of <see cref="MANAGE_SEARCHES"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_SEARCHES_DISPLAY_NAME = "{$lucenesuite.admin.permission.managesearches$}";

    /// <summary>Create, start, stop and apply A/B tests.</summary>
    public const string MANAGE_TESTS = "LuceneSuite.ManageTests";

    /// <summary>Display name of <see cref="MANAGE_TESTS"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_TESTS_DISPLAY_NAME = "{$lucenesuite.admin.permission.managetests$}";

    /// <summary>Create, edit, enable and delete report segments.</summary>
    public const string MANAGE_SEGMENTS = "LuceneSuite.ManageSegments";

    /// <summary>Display name of <see cref="MANAGE_SEGMENTS"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_SEGMENTS_DISPLAY_NAME = "{$lucenesuite.admin.permission.managesegments$}";

    /// <summary>Save and delete the relevance grades of an index's searches.</summary>
    public const string MANAGE_RELEVANCE = "LuceneSuite.ManageRelevance";

    /// <summary>Display name of <see cref="MANAGE_RELEVANCE"/>: a localization expression Kentico resolves in the editor's admin language.</summary>
    public const string MANAGE_RELEVANCE_DISPLAY_NAME = "{$lucenesuite.admin.permission.managerelevance$}";
}
