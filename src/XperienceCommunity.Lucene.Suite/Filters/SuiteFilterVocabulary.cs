using System.Collections.Concurrent;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>The kind of a filter a chat client or agent may set, which says what its values look like.</summary>
public enum SuiteFilterKind
{
    /// <summary>A <see cref="FacetFilter"/>: one or more of the listed values.</summary>
    Facet,

    /// <summary>A <see cref="BooleanFilter"/>: the value <c>true</c>, or the filter left out.</summary>
    Boolean,

    /// <summary>
    /// A <see cref="RangeFilter"/>: one value <c>min..max</c> of plain numbers with a dot for decimals, or <c>from..to</c> of ISO dates
    /// (<c>yyyy-MM-dd</c>) when <see cref="SuiteFilterVocabularyEntry.RangeType"/> is <see cref="SuiteValueType.DateTime"/>; either side may be empty.
    /// </summary>
    Range,

    /// <summary>A <see cref="SortFilter"/>: one of the listed option keys.</summary>
    Sort,
}

/// <summary>One value a chat client or agent may set on a filter.</summary>
/// <param name="Value">The value as the query string carries it.</param>
/// <param name="Label">Text for people: the sort option's label (its key when it has none), else the value. Plain text.</param>
public sealed record SuiteFilterVocabularyValue(string Value, string Label);

/// <summary>
/// One filter of a declared search that a chat client or agent may set, with the values it may set it to: the list text-to-filters offers the
/// site's chat client.
/// </summary>
/// <param name="Name">The filter's name, its query-string key.</param>
/// <param name="Label">The filter's heading for people. Plain text.</param>
/// <param name="Kind">The filter's kind, which says the format of its values.</param>
/// <param name="Values">
/// The values it may be set to, in the search's order: facet values of documents a visitor who is not signed in may see, sort option keys, or
/// <c>true</c>; null for a range, whose values are free within the format <see cref="RangeType"/> gives.
/// </param>
/// <param name="RangeType">The value type of a range filter's field (number or <see cref="SuiteValueType.DateTime"/>); null for other kinds.</param>
public sealed record SuiteFilterVocabularyEntry(string Name, string Label, SuiteFilterKind Kind, IReadOnlyList<SuiteFilterVocabularyValue>? Values, SuiteValueType? RangeType);

/// <summary>
/// Lists the Facet, Boolean, Range and Sort filters of a search with the values a chat client or agent may set them to. Facet values come from a
/// search of the index's public documents, cached per index and language for 10 minutes unless the site registered an access filter for the
/// index.
/// </summary>
/// <param name="search">Runs the search that lists the facet values.</param>
/// <param name="options">The <c>LuceneSuite:Chat</c> limit on values per filter.</param>
/// <param name="timeProvider">Times the facet values cache.</param>
/// <param name="indexes">Lists the languages of each index, the only ones facet values are listed and cached for.</param>
/// <param name="siteAccess">Says whether what is public differs between visitors, whose facet values are then not shared.</param>
internal sealed class SuiteFilterVocabularyBuilder(ISuiteSearchService search, IOptions<SuiteSearchOptions> options, TimeProvider timeProvider, ILuceneIndexManager indexes, SiteAccessFilters siteAccess)
{
    /// <summary>How long the facet values of an index and language are reused.</summary>
    private static readonly TimeSpan FacetValuesLifetime = TimeSpan.FromMinutes(10);

    // Keyed by index and language only: the values come from public documents, so every caller may see them. Indexes with a registered access
    // filter never get here, since it may show each visitor other public documents.
    private readonly ConcurrentDictionary<(string Index, string? Language), (DateTimeOffset Expires, IReadOnlyList<SuiteFacet> Facets)> publicFacets = new();

    /// <summary>
    /// The Facet, Boolean, Range and Sort filters of <paramref name="definition"/> in declaration order, with their values; Term, Custom and
    /// third-party filter types are left out, since no value format can be described for them.
    /// </summary>
    /// <param name="definition">The search.</param>
    /// <param name="languageName">The language whose facet values are listed, one the index lists (matched ignoring case); null for every language.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The entries; empty when the search has none of those filters. Facet values are cut to <see cref="SuiteChatOptions.MaxFilterValues"/>.</returns>
    /// <remarks>Runs a search of the index for its facet values when the search has a facet filter and they are not cached.</remarks>
    /// <exception cref="ArgumentException">When <paramref name="languageName"/> is not null and the index does not list it (or does not exist); nothing is searched or cached.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<IReadOnlyList<SuiteFilterVocabularyEntry>> BuildAsync(SuiteSearchDefinition definition, string? languageName, CancellationToken cancellationToken)
    {
        // The facet values are cached per language, so a caller-chosen language that the index does not list would add an entry per value.
        if (languageName is not null)
        {
            languageName = indexes.GetIndex(definition.IndexName)?.LanguageNames.Find(name => string.Equals(name, languageName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"The index '{definition.IndexName}' does not list the language.", nameof(languageName));
        }

        var offered = definition.Filters.Where(declaration => KindOf(declaration) is not null).ToList();
        var facets = offered.Any(declaration => declaration.FilterType == typeof(FacetFilter))
            ? await PublicFacetsAsync(definition.IndexName, languageName, cancellationToken)
            : [];
        int max = options.Value.Chat.MaxFilterValues;
        return [.. offered.Select(declaration => Entry(declaration, KindOf(declaration)!.Value, facets, max))];
    }

    /// <summary>The kind of <paramref name="declaration"/>'s filter type.</summary>
    /// <param name="declaration">A declared filter.</param>
    /// <returns>The kind; null for a filter type that is never offered.</returns>
    private static SuiteFilterKind? KindOf(SearchFilterDeclaration declaration) => declaration.FilterType switch
    {
        var type when type == typeof(FacetFilter) => SuiteFilterKind.Facet,
        var type when type == typeof(BooleanFilter) => SuiteFilterKind.Boolean,
        var type when type == typeof(RangeFilter) => SuiteFilterKind.Range,
        var type when type == typeof(SortFilter) => SuiteFilterKind.Sort,
        _ => null,
    };

    /// <summary>The entry of an offered filter.</summary>
    /// <param name="declaration">An offered filter.</param>
    /// <param name="kind">Its kind.</param>
    /// <param name="facets">The public documents' facet values.</param>
    /// <param name="max">Most facet values listed.</param>
    /// <returns>The entry.</returns>
    private static SuiteFilterVocabularyEntry Entry(SearchFilterDeclaration declaration, SuiteFilterKind kind, IReadOnlyList<SuiteFacet> facets, int max) => kind switch
    {
        // A facet filter selects on its field's facet dimension, which has the field's name.
        SuiteFilterKind.Facet => new(declaration.Name, declaration.Label, kind,
            [.. (facets.FirstOrDefault(facet => facet.Dimension == declaration.Field!.Name)?.Values ?? []).Take(max).Select(value => new SuiteFilterVocabularyValue(value.Label, value.Label))], null),
        SuiteFilterKind.Sort => new(declaration.Name, declaration.Label, kind,
            [.. ((SearchFilterDeclaration<SortFilterProperties>)declaration).Properties.Options.Select(option => new SuiteFilterVocabularyValue(option.Key, option.Label ?? option.Key))], null),
        SuiteFilterKind.Boolean => new(declaration.Name, declaration.Label, kind, [new SuiteFilterVocabularyValue("true", "true")], null),
        _ => new(declaration.Name, declaration.Label, kind, null, declaration.Field!.ValueType),
    };

    /// <summary>
    /// The facet values of the index's public documents in <paramref name="languageName"/>, from a search of every document; reused for 10 minutes
    /// unless the site registered an access filter for the index.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The language as the index lists it, or null for every language.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The facets, each cut to the index's values-per-filter setting.</returns>
    private async Task<IReadOnlyList<SuiteFacet>> PublicFacetsAsync(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        var key = (indexName.ToLowerInvariant(), languageName);
        var now = timeProvider.GetUtcNow();
        if (publicFacets.TryGetValue(key, out var cached) && cached.Expires > now)
        {
            return cached.Facets;
        }

        var response = await search.SearchAsync(new SuiteSearchRequest
        {
            IndexName = indexName,
            LanguageName = languageName,
            PageSize = 1,
            TrackAnalytics = false,
            ApplyRules = false,
            // Facet values of documents only some visitors may see are never listed, whoever asks: an admin search sees what a visitor who is not
            // signed in may see, failing closed, and that restriction is applied after OnSearching, so a hook cannot widen it.
            // The site's registered access filters are asked for such a visitor too.
            IsAdminSearch = true,
            IsForAiService = true,
        }, cancellationToken);
        if (!siteAccess.Any(indexName))
        {
            publicFacets[key] = (now + FacetValuesLifetime, response.Facets);
        }

        return response.Facets;
    }
}
