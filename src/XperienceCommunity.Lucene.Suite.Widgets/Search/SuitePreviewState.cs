using CMS.Websites.Routing;

using Kentico.PageBuilder.Web.Mvc;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>Kentico preview and Page Builder edit state of a request.</summary>
/// <param name="IsPreview">Whether searches must be treated as preview: Kentico's preview, or true when the state could not be read.</param>
/// <param name="IsEditMode">Whether the request is in Page Builder edit mode.</param>
/// <param name="Unreadable">Whether the state could not be read.</param>
internal readonly record struct SuitePreview(bool IsPreview, bool IsEditMode, bool Unreadable = false)
{
    /// <summary>Kentico's own preview state, false when it could not be read; for content lookups, never for the tracking decision.</summary>
    public bool KenticoPreview => IsPreview && !Unreadable;
}

/// <summary>Reads <see cref="SuitePreview"/>; replaceable in tests.</summary>
internal interface ISuitePreviewState
{
    /// <summary>The preview state of <paramref name="context"/>.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The state.</returns>
    SuitePreview Get(HttpContext context);
}

/// <summary>Reads the state from Kentico's request services (edit mode only exists inside preview).</summary>
internal sealed class KenticoPreviewState : ISuitePreviewState
{
    /// <inheritdoc/>
    public SuitePreview Get(HttpContext context)
    {
        bool preview = context.RequestServices.GetRequiredService<IWebsiteChannelContext>().IsPreview;
        return new SuitePreview(preview, preview && context.RequestServices.GetRequiredService<IPageBuilderDataContextRetriever>().Retrieve().EditMode);
    }
}

/// <summary>
/// The preview state the search endpoint, the components and the widgets share: read once per request, and treated as preview when it cannot
/// be read, so editors' searches are never recorded as visitor traffic. Content lookups use <see cref="SuitePreview.KenticoPreview"/>, which
/// stays false then, so no draft content reaches visitors.
/// </summary>
internal sealed class SuitePreviewReader
{
    private readonly ISuitePreviewState state;
    private readonly ILogger<SuitePreviewReader> logger;
    private readonly LogThrottle failures;

    /// <summary>Creates the reader.</summary>
    /// <param name="state">Reads Kentico's state.</param>
    /// <param name="timeProvider">Times the failure log throttle.</param>
    /// <param name="logger">Receives read failures, at most one a minute.</param>
    public SuitePreviewReader(ISuitePreviewState state, TimeProvider timeProvider, ILogger<SuitePreviewReader> logger)
    {
        (this.state, this.logger) = (state, logger);
        failures = new LogThrottle(timeProvider, TimeSpan.FromMinutes(1));
    }

    /// <summary>The preview state of <paramref name="context"/>, read on the first call and cached in its <see cref="HttpContext.Items"/>.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The state; preview without edit mode, marked unreadable, when it cannot be read, with a warning logged at most once a minute.</returns>
    /// <exception cref="OperationCanceledException">When reading the state is canceled.</exception>
    public SuitePreview Get(HttpContext context)
    {
        if (context.Items.TryGetValue(typeof(SuitePreview), out var cached))
        {
            return (SuitePreview)cached!;
        }

        SuitePreview preview;
        try
        {
            preview = state.Get(context);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Unknown state counts as preview so editors' searches are never recorded as visitor traffic.
            preview = new SuitePreview(true, false, Unreadable: true);
            if (failures.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite could not read the Kentico preview state; treating the request as preview (not tracked).");
            }
        }

        context.Items[typeof(SuitePreview)] = preview;
        return preview;
    }
}
