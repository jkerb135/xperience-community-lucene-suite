using Heartwood.Features.Search.Setup;

using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Filters;

namespace Heartwood.Features.Search;

/// <summary>One choice in a filter group.</summary>
/// <param name="Label">Text shown.</param>
/// <param name="Count">Matching documents, for facet values; null for presets and sort options.</param>
/// <param name="Selected">Whether the current search uses this choice.</param>
/// <param name="Href">Link that selects or clears this choice.</param>
public sealed record FilterOptionView(string Label, int? Count, bool Selected, string Href);

/// <summary>One registered filter as the page shows it.</summary>
/// <param name="Name">Filter name (its URL key).</param>
/// <param name="Heading">Group heading.</param>
/// <param name="Options">Choices, in display order.</param>
/// <param name="ClearHref">Link that removes this filter's values; null when it has none.</param>
public sealed record FilterGroupView(string Name, string Heading, IReadOnlyList<FilterOptionView> Options, string? ClearHref);

/// <summary>The filter panel of a registered-filter search.</summary>
/// <param name="Groups">Filter groups with at least one choice.</param>
/// <param name="ClearAllHref">Link to the same search with no filters.</param>
/// <param name="State">The applied filter values a search form must carry along, as name/value pairs; the sort's value included.</param>
/// <param name="Selected">The applied filter values the "Filters (N selected)" summary counts: the sort's value is not one.</param>
public sealed record FilterPanelView(IReadOnlyList<FilterGroupView> Groups, string ClearAllHref, IReadOnlyList<KeyValuePair<string, string?>> State, int Selected)
{
    /// <summary>Whether any filter other than the sort has a value: a chosen or default sort alone offers its own clear link, not "Clear all filters".</summary>
    public bool HasSelection => Selected > 0;

    /// <summary>
    /// The number of applied filter values, for the "Filters (N selected)" summary: every value in <paramref name="state"/> except those of a sort
    /// filter (<see cref="SortFilter"/>), whether the visitor chose it or the page supplied a default.
    /// </summary>
    /// <param name="state">The applied values by declared filter name, as a page or bound search exposes them.</param>
    /// <param name="filters">The declared filters; a filter of <paramref name="state"/> missing here is not counted.</param>
    /// <returns>The count; 0 when nothing but a sort is applied.</returns>
    public static int SelectedCount(IReadOnlyDictionary<string, IReadOnlyList<string>> state, IEnumerable<SuiteFilterManifestEntry> filters) =>
        filters.Where(filter => filter.Identifier != SortFilter.Identifier).Sum(filter => state.TryGetValue(filter.Name, out var values) ? values.Count : 0);

    /// <summary>
    /// Builds the panel from the manifest entries the page shows. Every link comes from the bound search's state
    /// (<see cref="SuiteBoundSearch.StateWith"/>, <see cref="SuiteBoundSearch.StateToggled"/>), so only values that took effect are carried.
    /// </summary>
    /// <param name="bound">The bound search.</param>
    /// <param name="entries">Manifest entries to show: <c>Visible</c> ones after <c>Describe</c>, which carry the labels and the facet and sort options.</param>
    /// <param name="presets">The store's own choices by filter name, from <see cref="HeartwoodSearches.Presets"/>, labeled in the page's language.</param>
    /// <param name="path">Path the links point to.</param>
    /// <param name="query">Query text kept on every link; null or blank for none.</param>
    /// <param name="fixedFilter">A filter whose value the page supplies itself; it is left out of every link. Null for none.</param>
    /// <returns>The panel.</returns>
    public static FilterPanelView Build(SuiteBoundSearch bound, IEnumerable<SuiteFilterManifestEntry> entries,
        IReadOnlyDictionary<string, IReadOnlyList<(string Label, string Value)>> presets, string path, string? query, string? fixedFilter = null)
    {
        string Link(IEnumerable<KeyValuePair<string, string?>> state)
        {
            // The page adds its own value for the fixed filter on every request, so links never carry it.
            var pairs = state.Where(pair => !string.Equals(pair.Key, fixedFilter, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(query))
            {
                pairs = pairs.Prepend(new("q", query));
            }

            // The page is left out, so a changed search starts again at page 1.
            return path + QueryString.Create(pairs);
        }

        var groups = new List<FilterGroupView>();
        foreach (var entry in entries.Where(entry => !string.Equals(entry.Name, fixedFilter, StringComparison.OrdinalIgnoreCase)))
        {
            var selected = bound.State.TryGetValue(entry.Name, out var values) ? values : [];
            IReadOnlyList<FilterOptionView> options = entry switch
            {
                // The store's own choices (range presets, "In stock only") take the place of the filter's options.
                _ when presets.TryGetValue(entry.Name, out var choices) =>
                    [.. choices.Select(preset => selected.Contains(preset.Value, StringComparer.Ordinal)
                        ? new FilterOptionView(preset.Label, null, true, Link(bound.StateWith(entry.Name, null)))
                        : new FilterOptionView(preset.Label, null, false, Link(bound.StateWith(entry.Name, [preset.Value]))))],
                // Exact values such as SKUs come from a link, never from a list, so only the chosen ones are shown, each removable.
                { Identifier: TermFilter.Identifier } => [.. selected.Select(value => new FilterOptionView(value, null, true, Link(bound.StateToggled(entry.Name, value))))],
                { Identifier: SortFilter.Identifier, Options: { } sorts } => SortOptions(bound, entry.Name, sorts, Link),
                // Facet values with their counts, selected values the facet no longer lists included: each link toggles its value.
                { Options: { } listed } => [.. listed.Select(option => new FilterOptionView(option.Label, option.Count, option.Selected,
                    Link(bound.StateToggled(entry.Name, option.Value))))],
                _ => [],
            };

            if (options.Count > 0)
            {
                groups.Add(new FilterGroupView(entry.Name, entry.Label, options, selected.Count > 0 ? Link(bound.StateWith(entry.Name, null)) : null));
            }
        }

        var state = bound.State
            .Where(filter => !string.Equals(filter.Key, fixedFilter, StringComparison.OrdinalIgnoreCase))
            .SelectMany(filter => filter.Value.Select(value => new KeyValuePair<string, string?>(filter.Key, value)))
            .ToList();
        // The fixed filter is the page's own, so the summary does not count it either.
        return new FilterPanelView(groups, Link([]), state,
            SelectedCount(bound.State, bound.Filters.Where(filter => !string.Equals(filter.Name, fixedFilter, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>The sort options, each a link that chooses it; relevance order ("Best match") is offered only when there is query text to rank by.</summary>
    /// <param name="bound">The bound search, for the links and the query text.</param>
    /// <param name="name">The sort filter's name.</param>
    /// <param name="options">The filter's options from the manifest; relevance order has the empty value.</param>
    /// <param name="link">Builds a link from filter state.</param>
    /// <returns>The choices, in declaration order.</returns>
    private static List<FilterOptionView> SortOptions(SuiteBoundSearch bound, string name, IReadOnlyList<SuiteFilterOption> options,
        Func<IEnumerable<KeyValuePair<string, string?>>, string> link) =>
        [.. options.Where(option => option.Value.Length > 0 || bound.Request.Query is { Length: > 0 })
            .Select(option => new FilterOptionView(option.Label, null, option.Selected, link(bound.StateWith(name, option.Value.Length > 0 ? [option.Value] : null))))];
}
