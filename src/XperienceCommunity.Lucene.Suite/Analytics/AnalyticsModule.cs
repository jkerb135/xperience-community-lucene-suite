using CMS;
using CMS.Base;
using CMS.Core;
using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Segments;

[assembly: AssemblyDiscoverable]
[assembly: RegisterModule(typeof(AnalyticsModule))]

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Installs the analytics classes on application start, and registers the Suite's Kentico object event handlers.</summary>
internal sealed class AnalyticsModule : Module
{
    private IServiceProvider? services;

    public AnalyticsModule()
        : base("XperienceCommunity.Lucene.Suite.Analytics")
    {
    }

    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);
        services = parameters.Services;
        SuiteChangeLog.Register(parameters.Services);
        StaleRoleTokenGuard.Register(parameters.Services);

        // A test's daily counts refer to it by GUID only, so they are deleted with it.
        TestInfo.TYPEINFO.Events.Delete.After += (_, e) =>
            parameters.Services.GetRequiredService<IInfoProvider<TestDailyInfo>>()
                .BulkDelete(new WhereCondition().WhereEquals(nameof(TestDailyInfo.TestGuid), ((TestInfo)e.Object).TestGuid));
        // A segment's daily rows count only its searches and refer to it by ID, so they are deleted with it.
        SegmentInfo.TYPEINFO.Events.Delete.After += (_, e) =>
        {
            var where = new WhereCondition().WhereEquals(nameof(SearchDailyInfo.SegmentID), ((SegmentInfo)e.Object).SegmentID);
            parameters.Services.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkDelete(where);
            parameters.Services.GetRequiredService<IInfoProvider<ItemDailyInfo>>().BulkDelete(where);
        };
        ApplicationEvents.Initialized.Execute += (_, _) => Install();
    }

    private void Install()
    {
        // Registered only by AddLuceneSuite; without it there is nothing to install.
        if (services?.GetService<AnalyticsModuleInstaller>() is not { } installer)
        {
            return;
        }

        try
        {
            installer.Install();
        }
        catch (Exception exception)
        {
            // Search must keep working without analytics; the writer logs failed batches separately.
            services.GetService<ILogger<AnalyticsModule>>()?.LogError(exception, "Lucene Suite analytics installation failed; search events will not be stored.");
        }
    }
}
