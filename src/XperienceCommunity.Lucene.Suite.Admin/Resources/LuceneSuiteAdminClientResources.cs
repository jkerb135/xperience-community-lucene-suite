using CMS.Base;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

// The admin client's strings in English, the fallback for every admin UI language.
[assembly: RegisterLocalizationResource(typeof(LuceneSuiteAdminClientResources), LocalizationTarget.Client, SystemContext.SYSTEM_CULTURE_NAME)]

namespace XperienceCommunity.Lucene.Suite.Admin.Resources;

/// <summary>
/// The Site search admin's client strings (the React screens' labels, messages and announcements), from
/// LuceneSuiteAdminClientResources.resx, which the admin serves to the client in the editor's admin language.
/// </summary>
internal sealed class LuceneSuiteAdminClientResources;
