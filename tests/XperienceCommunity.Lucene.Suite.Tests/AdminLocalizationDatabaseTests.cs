using CMS.Core;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class AdminLocalizationDatabaseTests
{
    private const string Key = "lucenesuite.admin.application.name";

    [DatabaseTheory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public void Kentico_ReadsTheAdminStrings_AndALanguageWithoutThemFallsBackToEnglish(string culture)
    {
        var localization = KenticoServices.Value.GetRequiredService<ILocalizationService>();

        Assert.Equal("Site search", localization.GetString(Key, culture));
    }

    [DatabaseFact]
    public void TheAdminStrings_FollowKenticosLocalization_OnceTheModuleStarted()
    {
        _ = KenticoServices.Value;

        Assert.Same(Service.Resolve<ILocalizationService>(), LuceneSuiteAdminResources.Localization);
        Assert.Equal("Site search", LuceneSuiteAdminResources.Get(Key));
    }
}
