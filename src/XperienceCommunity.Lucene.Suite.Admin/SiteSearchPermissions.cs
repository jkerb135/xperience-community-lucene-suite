namespace XperienceCommunity.Lucene.Suite.Admin;

/// <summary>Custom permissions of the Site search application, assignable per role in the Roles application.</summary>
public static class SiteSearchPermissions
{
    /// <summary>Create, edit and delete search rules.</summary>
    public const string MANAGE_RULES = "LuceneSuite.ManageRules";

    /// <summary>Display name of <see cref="MANAGE_RULES"/>.</summary>
    public const string MANAGE_RULES_DISPLAY_NAME = "Manage rules";

    /// <summary>Create, edit and delete synonyms.</summary>
    public const string MANAGE_SYNONYMS = "LuceneSuite.ManageSynonyms";

    /// <summary>Display name of <see cref="MANAGE_SYNONYMS"/>.</summary>
    public const string MANAGE_SYNONYMS_DISPLAY_NAME = "Manage synonyms";

    /// <summary>Change an index's settings (field weights and tuning values).</summary>
    public const string MANAGE_INDEX_SETTINGS = "LuceneSuite.ManageIndexSettings";

    /// <summary>Display name of <see cref="MANAGE_INDEX_SETTINGS"/>.</summary>
    public const string MANAGE_INDEX_SETTINGS_DISPLAY_NAME = "Manage index settings";

    /// <summary>Create, edit and delete the searches stored in the admin.</summary>
    public const string MANAGE_SEARCHES = "LuceneSuite.ManageSearches";

    /// <summary>Display name of <see cref="MANAGE_SEARCHES"/>.</summary>
    public const string MANAGE_SEARCHES_DISPLAY_NAME = "Manage searches";
}
