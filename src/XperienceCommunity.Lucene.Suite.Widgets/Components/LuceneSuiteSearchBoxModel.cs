using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Widgets.Assets;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components;

/// <summary>Model of the search box view (<c>~/Views/Shared/LuceneSuite/SearchBox.cshtml</c>), which a site overrides by placing a view at the same path.</summary>
/// <param name="Query">The query text as the visitor typed it, trimmed; empty when missing or longer than the search accepts.</param>
/// <param name="ActionUrl">Where the form submits (GET).</param>
/// <param name="Label">Visible label of the input.</param>
/// <param name="Placeholder">Placeholder text, if any.</param>
public sealed record LuceneSuiteSearchBoxModel(string Query, string ActionUrl, string Label, string? Placeholder)
{
    /// <summary>
    /// The page language's culture name, written as the form's <c>lang</c>; for the invariant culture "en", the language of the shipped strings it
    /// then shows.
    /// </summary>
    public required string Language { get; init; }

    /// <summary>
    /// The visitor strings of the shipped scripts in the page language, as a JSON object of templates by key (a plural key holds an object of
    /// templates by CLDR category), written as the form's <c>data-lucene-suite-strings</c>.
    /// </summary>
    public required string ScriptStrings { get; init; }

    /// <summary>True in Page Builder edit mode.</summary>
    public bool IsEditMode { get; init; }

    /// <summary>True in Kentico preview (including edit mode), where the form is rendered disabled: Kentico signs preview URLs, so a submitted query would fail.</summary>
    public bool IsPreview { get; init; }

    /// <summary>Suggest endpoint URL (with PathBase) when suggestions are enabled for this box; null otherwise.</summary>
    public string? SuggestUrl { get; init; }

    /// <summary>Index the suggestions come from; null when suggestions are off.</summary>
    public string? SuggestIndex { get; init; }

    /// <summary>Shortest input that requests suggestions (the suggestion index's Index settings value, else <c>LuceneSuite:Suggestions:MinInputLength</c>); null when suggestions are off.</summary>
    public int? SuggestMinLength { get; init; }

    /// <summary>Input id, unique per request; null when suggestions are off. The listbox and status ids derive from it.</summary>
    public string? InputId { get; init; }

    /// <summary>Whether this box references the suggest script (the first enhanced box of the request, unless <see cref="SuiteWidgetsOptions.AssetsInLayout"/> is on).</summary>
    public bool IncludeAssets { get; init; }

    /// <summary>Whether this box also references the shipped stylesheet (<see cref="IncludeAssets"/> and <see cref="SuiteWidgetsOptions.SuggestionStyles"/>).</summary>
    public bool IncludeStyles { get; init; }

    /// <summary>Per-request count of search boxes with suggestions, which numbers their input ids.</summary>
    private static readonly object SuggestBoxes = new();

    /// <summary>
    /// The model of a search box on <paramref name="context"/>: the request's trimmed query text, the page language and the scripts' strings in it,
    /// disabled in preview, and the suggest attributes when suggestions are on for <paramref name="indexName"/>.
    /// </summary>
    /// <param name="context">The current request.</param>
    /// <param name="actionUrl">Where the form submits; null submits to the current page.</param>
    /// <param name="label">The input's visible label and the button text.</param>
    /// <param name="placeholder">The input's placeholder, if any.</param>
    /// <param name="indexName">The declared search's index; the box suggests only when it is in <see cref="SuiteWidgetsOptions.SuggestionIndexes"/>.</param>
    /// <returns>The model.</returns>
    /// <remarks>Counts the request's boxes with suggestions in <see cref="HttpContext.Items"/>, so each gets a unique input id and only the first references the assets.</remarks>
    internal static LuceneSuiteSearchBoxModel Build(HttpContext context, string? actionUrl, string label, string? placeholder, string indexName)
    {
        var preview = LuceneSuiteHtmlHelper.Preview(context);
        var services = context.RequestServices;
        var (language, scriptStrings) = services.GetRequiredService<LuceneSuiteText>().Script();
        var model = new LuceneSuiteSearchBoxModel(SuiteSearchUrl.TypedQuery(context.Request.Query), actionUrl ?? context.Request.PathBase + context.Request.Path, label, placeholder)
        {
            Language = language,
            ScriptStrings = scriptStrings,
            IsEditMode = preview.IsEditMode,
            IsPreview = preview.IsPreview,
        };

        string? suggestUrl = services.GetRequiredService<SuiteSearchPages>().SuggestUrl(context);
        var widgets = services.GetRequiredService<IOptions<SuiteWidgetsOptions>>().Value;
        string? index = widgets.SuggestionIndexes.FirstOrDefault(name => string.Equals(name, indexName, StringComparison.OrdinalIgnoreCase));
        if (preview.IsPreview || suggestUrl is null || index is null)
        {
            return model;
        }

        int box = (context.Items.TryGetValue(SuggestBoxes, out var count) ? (int)count! : 0) + 1;
        context.Items[SuggestBoxes] = box;
        return model with
        {
            SuggestUrl = suggestUrl,
            SuggestIndex = index,
            SuggestMinLength = services.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(index).SuggestionMinInputLength,
            InputId = "lucene-suite-q-" + box,
            // With AssetsInLayout the layout's helpers write the tags instead.
            IncludeAssets = box == 1 && !widgets.AssetsInLayout,
            IncludeStyles = box == 1 && !widgets.AssetsInLayout && widgets.SuggestionStyles,
        };
    }
}
