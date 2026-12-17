using System.Reflection;

using CMS.Activities;
using CMS.DataEngine;
using CMS.Modules;
using CMS.Websites.Internal;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class LifecycleAndReadOnlyTests
{
    private static readonly IOptions<SuiteSearchOptions> Defaults = Options.Create(new SuiteSearchOptions());

    [Fact]
    public void BackgroundWork_RunsOnKenticosLifecycle_RestartsAfterFailures_AndStopsInReadOnlyMode()
    {
        var writer = Writer(new ServiceCollection().BuildServiceProvider(), Queue(readOnly: false));
        var job = new AnalyticsRollupJob(new ServiceCollection().BuildServiceProvider(), Defaults, TimeProvider.System, NullLogger<AnalyticsRollupJob>.Instance);

        AssertLifecycle(writer, restartDelay: 5_000);
        AssertLifecycle(job, restartDelay: 60_000);
    }

    [Fact]
    public void Queue_InReadOnlyMode_AcceptsNothing_AndCountsNoDrops()
    {
        bool readOnly = true;
        var queue = new SearchEventQueue(Capacity(1), new ReadOnlyModeGuard(() => readOnly));

        queue.Enqueue(Search());
        queue.Enqueue(Interaction());

        Assert.False(queue.Reader.TryRead(out _));
        Assert.Equal(0, queue.Dropped);

        // Kentico can leave read-only mode while the application runs; capture resumes at once.
        readOnly = false;
        queue.Enqueue(Search());
        queue.Enqueue(Search());

        Assert.True(queue.Reader.TryRead(out _));
        Assert.Equal(1, queue.Dropped);
    }

    [Fact]
    public void Installer_InReadOnlyMode_TouchesNothing_AndSaysWhy()
    {
        var logger = new RecordingLogger<AnalyticsModuleInstaller>();
        var installer = new AnalyticsModuleInstaller(
            new SearchActivityLoggerTests.UnreachableInfos<ResourceInfo>(),
            new SearchActivityLoggerTests.UnreachableInfos<SettingsKeyInfo>(),
            new SearchActivityLoggerTests.UnreachableInfos<ActivityTypeInfo>(),
            new CustomerDataPlatformGuard(false),
            new ReadOnlyModeGuard(() => true),
            logger);

        // No connection string is configured here, so any database work would throw.
        installer.Install();

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains("read-only mode", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ActivityLogger_InReadOnlyMode_LogsNothing_AndNeverReadsTheActivityTypes()
    {
        var activities = new SearchActivityLoggerTests.RecordingActivities();
        var types = new SearchActivityLoggerTests.UnreachableInfos<ActivityTypeInfo>();
        var pages = new SearchActivityLoggerTests.UnreachableInfos<WebPageItemInfo>();
        using var provider = SearchActivityLoggerTests.CreateServices(activities, types, pages, cdpEnabled: false, readOnly: true);
        var logger = SearchActivityLogger.Create(provider);

        logger.LogSearch("products", "coffee", 3);
        logger.LogSearch("products", "coffee", 0);
        logger.LogClick(Guid.NewGuid(), 1, "coffee", "Grinder");

        Assert.Empty(activities.Logged);
        Assert.Equal(0, types.Calls);
    }

    [DatabaseFact]
    public void Guard_ReadsKenticosProvider_FromKenticosContainer()
    {
        Assert.False(ReadOnlyModeGuard.Create(DatabaseTestHost.KenticoServices.Value).IsReadOnly);
    }

    private static void AssertLifecycle(ApplicationLifecycleBackgroundService service, int restartDelay)
    {
        Assert.False(Protected<bool>(service, "AllowReadOnlyModeExecution"));
        Assert.True(Protected<bool>(service, "ShouldRestart"));
        Assert.Equal(restartDelay, Protected<int>(service, "RestartDelay"));
    }

    private static T Protected<T>(object target, string property) =>
        (T)typeof(ApplicationLifecycleBackgroundService)
            .GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(target)!;

    /// <summary>Runs the writer's loop with a stop already requested, which is what a host shutdown looks like to it.</summary>
    internal static Task RunWriterUntilStopped(SearchEventWriter writer)
    {
        var execute = typeof(SearchEventWriter).GetMethod("ExecuteInternal", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task)execute.Invoke(writer, [new CancellationToken(canceled: true)])!;
    }

    /// <summary>A writer over the queue with default options that logs nothing.</summary>
    internal static SearchEventWriter Writer(IServiceProvider services, SearchEventQueue queue) =>
        new(queue, services, Defaults, TimeProvider.System, NullLogger<SearchEventWriter>.Instance);

    /// <summary>A queue with default options on a site that is, or is not, read-only.</summary>
    internal static SearchEventQueue Queue(bool readOnly) => new(Defaults, new ReadOnlyModeGuard(() => readOnly));

    private static IOptions<SuiteSearchOptions> Capacity(int capacity)
    {
        var options = new SuiteSearchOptions();
        options.Analytics.QueueCapacity = capacity;
        return Options.Create(options);
    }

    /// <summary>A search with results.</summary>
    internal static SearchEvent Search() =>
        new(Guid.NewGuid(), 1, null, DateTime.UtcNow, "products", "coffee", 1, 10, 0, 3, 12, true, SearchEventOrigin.Client);

    /// <summary>A result click.</summary>
    internal static SearchInteractionEvent Interaction() =>
        new(Guid.NewGuid(), 1, Guid.NewGuid(), 1, SearchInteractionType.Click, Guid.NewGuid(), null, DateTime.UtcNow);
}

/// <summary>Read-only mode switches for tests.</summary>
internal static class ReadOnly
{
    /// <summary>A guard that is never read-only.</summary>
    public static ReadOnlyModeGuard Writable => new(() => false);
}
