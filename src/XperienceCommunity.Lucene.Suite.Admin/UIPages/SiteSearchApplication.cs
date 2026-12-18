using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.UIPages;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

[assembly: UIApplication(
    identifier: SiteSearchApplication.IDENTIFIER,
    type: typeof(SiteSearchApplication),
    slug: SiteSearchApplication.SLUG,
    name: "{$lucenesuite.admin.application.name$}",
    category: BaseApplicationCategories.DIGITAL_MARKETING,
    icon: Icons.Magnifier,
    templateName: TemplateNames.SECTION_LAYOUT)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Root of the Site search application; owns the permissions every Suite admin page evaluates.</summary>
[UIPermission(SystemPermissions.VIEW)]
[UIPermission(SiteSearchPermissions.MANAGE_RULES, SiteSearchPermissions.MANAGE_RULES_DISPLAY_NAME)]
[UIPermission(SiteSearchPermissions.MANAGE_SYNONYMS, SiteSearchPermissions.MANAGE_SYNONYMS_DISPLAY_NAME)]
[UIPermission(SiteSearchPermissions.MANAGE_INDEX_SETTINGS, SiteSearchPermissions.MANAGE_INDEX_SETTINGS_DISPLAY_NAME)]
[UIPermission(SiteSearchPermissions.MANAGE_SEARCHES, SiteSearchPermissions.MANAGE_SEARCHES_DISPLAY_NAME)]
[UIPermission(SiteSearchPermissions.MANAGE_TESTS, SiteSearchPermissions.MANAGE_TESTS_DISPLAY_NAME)]
[UIPermission(SiteSearchPermissions.MANAGE_SEGMENTS, SiteSearchPermissions.MANAGE_SEGMENTS_DISPLAY_NAME)]
[UIPermission(SiteSearchPermissions.MANAGE_RELEVANCE, SiteSearchPermissions.MANAGE_RELEVANCE_DISPLAY_NAME)]
public sealed class SiteSearchApplication : ApplicationPage
{
    /// <summary>Application identifier; also the application name that role permissions are stored under.</summary>
    public const string IDENTIFIER = "XperienceCommunity.Lucene.Suite.SiteSearch";

    internal const string SLUG = "site-search";
}
