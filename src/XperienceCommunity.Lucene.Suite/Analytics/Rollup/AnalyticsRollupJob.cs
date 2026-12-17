using System.Globalization;

using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>Outcome of one rollup run.</summary>
internal sealed record RollupRun(bool LockAcquired, bool Installed, DateOnly? SkippedThrough, IReadOnlyList<DateOnly> Rolled);

/// <summary>
/// Hosted job on every node: once Kentico has initialized the application and then every RollupInterval, the node holding the rollup lock rolls completed days and enforces retention.
/// Kentico restarts it after an uncaught exception and keeps it stopped in read-only mode.
/// </summary>
internal sealed class AnalyticsRollupJob : ApplicationLifecycleBackgroundService
{
    /// <summary>Delay before Kentico restarts the job after an uncaught exception.</summary>
    internal const int RestartDelayMilliseconds = 60_000;

    private readonly IServiceProvider serviceProvider;
    private readonly IOptions<SuiteSearchOptions> options;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<AnalyticsRollupJob> logger;
    private readonly LogThrottle failureThrottle;
    private readonly LogThrottle newerSchemaThrottle;

    /// <summary>Creates the job and turns on Kentico's restart after an uncaught exception.</summary>
    public AnalyticsRollupJob(
        IServiceProvider serviceProvider,
        IOptions<SuiteSearchOptions> options,
        TimeProvider timeProvider,
        ILogger<AnalyticsRollupJob> logger)
    {
        this.serviceProvider = serviceProvider;
        this.options = options;
        this.timeProvider = timeProvider;
        this.logger = logger;
        failureThrottle = new(timeProvider, TimeSpan.FromHours(1));
        newerSchemaThrottle = new(timeProvider, TimeSpan.FromHours(1));
        ShouldRestart = true;
        RestartDelay = RestartDelayMilliseconds;
    }

    /// <summary>One run: lock, installed-version gate, watermark, schedule, roll each day, retention. Returns without work when another node holds the lock.</summary>
    internal RollupRun RunOnce(CancellationToken cancellationToken)
    {
        using var rollupLock = RollupLock.TryAcquire(ConnectionHelper.ConnectionString);
        if (rollupLock is null)
        {
            return new RollupRun(false, false, null, []);
        }

        var store = serviceProvider.GetRequiredService<DailyRollupStore>();
        int installed = store.ReadInstalledVersion();
        // Older: the installer has not finished yet. Newer: a newer node upgraded the schema; rolling here would skip its tables.
        if (installed != AnalyticsModuleInstaller.Version)
        {
            if (installed > AnalyticsModuleInstaller.Version && newerSchemaThrottle.ShouldLog())
            {
                logger.LogWarning(
                    "Lucene Suite analytics schema version {Installed} is newer than this build's version {Version}; this node does not roll up (further warnings suppressed for an hour).",
                    installed,
                    AnalyticsModuleInstaller.Version);
            }

            return new RollupRun(true, false, null, []);
        }

        var analytics = options.Value.Analytics;
        var now = timeProvider.GetUtcNow();
        var watermark = store.ReadWatermark();
        var plan = RollupScheduler.Plan(watermark, watermark is null ? store.EarliestRawDay() : null, now, analytics);
        if (plan.SkipThrough is DateOnly skipThrough)
        {
            store.WriteWatermark(skipThrough);
            watermark = skipThrough;
            logger.LogError(
                "Lucene Suite skipped the rollup of UTC days up to {Day}: their raw rows may already be past Retention:RawRetention, so rolling them could replace correct KPIs with partial ones. Their existing daily KPIs were kept.",
                skipThrough.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        var settings = RollupSettings.From(analytics);
        foreach (var day in plan.Days)
        {
            cancellationToken.ThrowIfCancellationRequested();
            store.Replace(day, store.Compute(day, settings));
            watermark = day;
        }

        serviceProvider.GetRequiredService<AnalyticsRetention>().Run(now, watermark, analytics);
        return new RollupRun(true, true, plan.SkipThrough, plan.Days);
    }

    /// <summary>Runs the rollup immediately and then every RollupInterval until shutdown; returns at once when analytics is disabled. An early run before the installer finished is a no-op.</summary>
    protected override async Task ExecuteInternal(CancellationToken stoppingToken)
    {
        var analytics = options.Value.Analytics;
        if (!analytics.Enabled)
        {
            return;
        }

        try
        {
            using var timer = new PeriodicTimer(analytics.Job.RollupInterval, timeProvider);
            do
            {
                Tick(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }

    private void Tick(CancellationToken stoppingToken)
    {
        try
        {
            RunOnce(stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            if (failureThrottle.ShouldLog())
            {
                logger.LogError(exception, "Lucene Suite analytics rollup failed; it is retried on the next run (further failures suppressed for an hour).");
            }
        }
    }
}
