using CMS;
using CMS.Core;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;

[assembly: RegisterModule(typeof(LuceneSuiteAdminModule))]
[assembly: AssemblyDiscoverable]

namespace XperienceCommunity.Lucene.Suite.Admin;

/// <summary>The Site search admin module: registers the admin client and reads the admin's strings through Kentico's localization.</summary>
internal sealed class LuceneSuiteAdminModule : AdminModule
{
    /// <summary>Names the module.</summary>
    public LuceneSuiteAdminModule()
        : base("XperienceCommunity.Lucene.Suite.Admin")
    {
    }

    /// <summary>Registers the admin client module and hands the admin's strings Kentico's localization, so they follow the editor's admin language.</summary>
    protected override void OnInit()
    {
        base.OnInit();
        RegisterClientModule("xperience-community", "lucene-suite");
        LuceneSuiteAdminResources.Localization = Service.Resolve<ILocalizationService>();
    }
}
