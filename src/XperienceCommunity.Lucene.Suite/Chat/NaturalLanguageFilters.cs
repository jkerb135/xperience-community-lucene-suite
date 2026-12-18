using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Chat;

/// <summary>
/// Turns a sentence-like search into filter values with the site's registered <see cref="IChatClient"/>, for indexes with natural-language filters
/// on. The chat client receives the declared Facet, Boolean, Range and Sort filters with their known values (facet values of public documents only)
/// and the search text with email addresses and long numbers masked; nothing about the visitor. Its answer is only data: each value binds as a
/// URL value would, and the words searched instead are taken from the visitor's own text.
/// </summary>
/// <param name="services">Resolves the optional chat client.</param>
/// <param name="binder">Binds the chat client's values as URL values.</param>
/// <param name="search">Runs the search that lists the known facet values.</param>
/// <param name="indexSettings">Tells whether the index has natural-language filters on.</param>
/// <param name="options">The <c>LuceneSuite:Chat</c> limits.</param>
/// <param name="timeProvider">Times the call, the known-values cache and the failure log throttle.</param>
/// <param name="logger">Receives failures, without the search text, at most one a minute.</param>
internal sealed class NaturalLanguageFilters(IServiceProvider services, ISuiteSearchBinder binder, ISuiteSearchService search, IndexSettingsProvider indexSettings,
    IOptions<SuiteSearchOptions> options, TimeProvider timeProvider, ILogger<NaturalLanguageFilters> logger)
{
    /// <summary>How long the known facet values of an index and language are reused.</summary>
    private static readonly TimeSpan KnownValuesLifetime = TimeSpan.FromMinutes(10);

    // Only these filter types have a value format the prompt can describe; Term, Custom and third-party types are never offered.
    private static readonly Type[] Offered = [typeof(FacetFilter), typeof(BooleanFilter), typeof(RangeFilter), typeof(SortFilter)];

    // Keyed by index and language only: the values come from public documents, so every visitor may see them.
    private readonly ConcurrentDictionary<(string Index, string? Language), (DateTimeOffset Expires, IReadOnlyList<SuiteFacet> Facets)> knownFacets = new();
    private readonly LogThrottle logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>
    /// Asks the chat client for the filters in <paramref name="bound"/>'s text and binds them, when the index has natural-language filters on, a chat
    /// client is registered, and the search is a submitted text search of at least <see cref="SuiteChatOptions.NaturalLanguageMinWords"/> words
    /// without any filter value of the visitor's. Type-ahead and related-items searches are never submitted text searches.
    /// </summary>
    /// <param name="bound">The visitor's bound search.</param>
    /// <param name="languageName">The language searched, for the known facet values; null for every language.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>
    /// The search with the applied filters and the words left over as its text (the visitor's text kept for analytics), and what was applied; null
    /// when the search runs as typed: the conditions do not hold, no value binds, or the call failed, timed out or answered something unreadable
    /// (logged with the exception's type only, at most once a minute).
    /// </returns>
    /// <remarks>May run a search of the index for its facet values, cached per index and language for 10 minutes.</remarks>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<(SuiteBoundSearch Bound, SuiteInterpretation Interpretation)?> InterpretAsync(SuiteBoundSearch bound, string? languageName, CancellationToken cancellationToken)
    {
        var request = bound.Request;
        var chat = options.Value.Chat;
        if (bound.Definition is not { } definition || !request.IsSubmit || bound.State.Count > 0 || bound.Rejected.Count > 0
            || string.IsNullOrWhiteSpace(request.Query) || Words(request.Query).Count < chat.NaturalLanguageMinWords
            || !indexSettings.GetOrDefaults(request.IndexName).NaturalLanguageFilters)
        {
            return null;
        }

        var offered = definition.Filters.Where(declaration => Offered.Contains(declaration.FilterType)).ToList();
        if (offered.Count == 0 || services.GetService<IChatClient>() is not { } client)
        {
            return null;
        }

        try
        {
            var facets = offered.Any(declaration => declaration.FilterType == typeof(FacetFilter))
                ? await PublicFacetsAsync(request.IndexName, languageName, cancellationToken)
                : [];
            var known = offered.ToDictionary(declaration => declaration.Name, declaration => KnownValues(declaration, facets, chat.MaxFilterValues), StringComparer.OrdinalIgnoreCase);

            // The client gets the timeout through its token; WaitAsync stops waiting for one that ignores it.
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(chat.Timeout);
            var response = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.System, Prompt(offered, known)), new ChatMessage(ChatRole.User, QueryScrubber.Mask(request.Query))],
                new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema(offered), "search_filters", "Filter values and the remaining search words.") },
                timeoutSource.Token).WaitAsync(chat.Timeout, timeProvider, cancellationToken);
            return Apply(bound, definition, offered, known, response.Text);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (logThrottle.ShouldLog())
            {
                // The client's exception message may quote the search text, so only its type is logged.
                logger.LogWarning("Lucene Suite could not turn a search on index {Index} into filters ({ExceptionType}); it searched the text as typed (further failures suppressed for a minute).",
                    request.IndexName, exception.GetType().FullName);
            }

            return null;
        }
    }

    /// <summary>Binds the chat client's answer: declared, offered filters only, facet and sort values only from the known values.</summary>
    /// <param name="bound">The visitor's bound search.</param>
    /// <param name="definition">The search definition.</param>
    /// <param name="offered">The filters offered to the chat client.</param>
    /// <param name="known">Each offered filter's allowed values, by name; null where any value in the filter's format may bind.</param>
    /// <param name="answer">The chat client's JSON text.</param>
    /// <returns>The bound search and its interpretation; null when no value binds.</returns>
    /// <exception cref="JsonException">When <paramref name="answer"/> is not JSON.</exception>
    private (SuiteBoundSearch Bound, SuiteInterpretation Interpretation)? Apply(SuiteBoundSearch bound, SuiteSearchDefinition definition, List<SearchFilterDeclaration> offered,
        Dictionary<string, IReadOnlyList<string>?> known, string answer)
    {
        using var document = JsonDocument.Parse(answer);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("filters", out var filters) || filters.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var values = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in filters.EnumerateObject())
        {
            if (offered.FirstOrDefault(declaration => string.Equals(declaration.Name, property.Name, StringComparison.OrdinalIgnoreCase)) is not { } declaration
                || property.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var allowed = known[declaration.Name];
            string[] given = [.. property.Value.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()!.Trim())
                .Where(value => value.Length is > 0 and <= SuiteSearchBinder.MaxValueLength && (allowed is null || allowed.Contains(value, StringComparer.Ordinal)))
                .Distinct(StringComparer.Ordinal)
                // Only a facet filter takes several values; the other offered types read the first.
                .Take(declaration.FilterType == typeof(FacetFilter) ? SuiteSearchBinder.MaxValues : 1)];
            if (given.Length > 0)
            {
                values[declaration.Name] = given;
            }
        }

        string text = root.TryGetProperty("text", out var remaining) && remaining.ValueKind == JsonValueKind.String ? Remaining(bound.Request.Query!, remaining.GetString()!) : string.Empty;
        var request = bound.Request with { Query = text, RecordedQuery = bound.Request.Query };

        // A value the filter type refuses drops its filter, and the rest bind again, until every remaining filter binds.
        while (values.Count > 0)
        {
            var next = binder.Bind(definition, values, request);
            if (next.Rejected.Count == 0)
            {
                return next.State.Count == 0
                    ? null
                    : (next, new SuiteInterpretation(
                        [.. definition.Filters.Where(declaration => next.State.ContainsKey(declaration.Name))
                            .Select(declaration => new SuiteInterpretedFilter(declaration.Name, declaration.Label, next.State[declaration.Name]))],
                        text));
            }

            foreach (string name in next.Rejected)
            {
                values.Remove(name);
            }
        }

        return null;
    }

    /// <summary>
    /// The chat client's remaining words, each kept only as often as the visitor typed it (case-insensitive), so the answer can drop words but
    /// never add text of its own, a masked value included.
    /// </summary>
    /// <param name="query">The visitor's text.</param>
    /// <param name="answered">The chat client's remaining text.</param>
    /// <returns>The words to search, space-separated; empty for none.</returns>
    private static string Remaining(string query, string answered)
    {
        var typed = Words(query);
        var kept = new List<string>();
        foreach (string word in Words(answered))
        {
            int index = typed.FindIndex(candidate => string.Equals(candidate, word, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                kept.Add(typed[index]);
                typed.RemoveAt(index);
            }
        }

        return string.Join(' ', kept);
    }

    /// <summary>The whitespace-separated words of <paramref name="text"/>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words, in order.</returns>
    private static List<string> Words(string text) => [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>The values the chat client may pick for <paramref name="declaration"/>, at most <paramref name="max"/>.</summary>
    /// <param name="declaration">An offered filter.</param>
    /// <param name="facets">The public documents' facet values.</param>
    /// <param name="max">Most values listed.</param>
    /// <returns>The facet values, sort keys or <c>true</c>; null for a range, whose values are free within its format.</returns>
    private static IReadOnlyList<string>? KnownValues(SearchFilterDeclaration declaration, IReadOnlyList<SuiteFacet> facets, int max) => declaration switch
    {
        // A facet filter selects on its field's facet dimension, which has the field's name.
        _ when declaration.FilterType == typeof(FacetFilter) =>
            [.. (facets.FirstOrDefault(facet => facet.Dimension == declaration.Field!.Name)?.Values ?? []).Select(value => value.Label).Take(max)],
        SearchFilterDeclaration<SortFilterProperties> sorts => [.. sorts.Properties.Options.Select(option => option.Key).Take(max)],
        _ when declaration.FilterType == typeof(BooleanFilter) => ["true"],
        _ => null,
    };

    /// <summary>The system prompt: the task, the answer's shape, and each offered filter with its label and values or format.</summary>
    /// <param name="offered">The offered filters.</param>
    /// <param name="known">Their allowed values, by name.</param>
    /// <returns>The prompt.</returns>
    private static string Prompt(List<SearchFilterDeclaration> offered, Dictionary<string, IReadOnlyList<string>?> known)
    {
        var prompt = new StringBuilder("""
            You turn a site search into filters. Answer with JSON only: {"filters": {"<filter name>": ["value", ...]}, "text": "<remaining words>"}.
            Use only the filters and values listed below, and only for what the search clearly asks for; leave a filter out when unsure.
            Set a sort only when the search asks for an order, such as "cheapest", "newest" or "most expensive"; otherwise leave every sort out.
            "text" is the search with the words you turned into filters removed; keep the other words as typed.
            Filters:
            """);
        prompt.AppendLine();
        foreach (var declaration in offered)
        {
            prompt.Append($"- {JsonSerializer.Serialize(declaration.Name)} ({JsonSerializer.Serialize(declaration.Label)}): ");
            prompt.AppendLine(declaration switch
            {
                _ when declaration.FilterType == typeof(RangeFilter) && declaration.Field!.ValueType == SuiteValueType.DateTime =>
                    "one value \"from..to\" of ISO dates (yyyy-MM-dd); either side may be empty.",
                _ when declaration.FilterType == typeof(RangeFilter) => "one value \"min..max\" of plain numbers with a dot for decimals; either side may be empty.",
                SearchFilterDeclaration<SortFilterProperties> sorts =>
                    $"one of {string.Join(", ", sorts.Properties.Options.Select(option => $"{JsonSerializer.Serialize(option.Key)} ({JsonSerializer.Serialize(option.Label ?? option.Key)})"))}.",
                _ when declaration.FilterType == typeof(BooleanFilter) => "[\"true\"] when the search asks for it.",
                _ => $"any of {JsonSerializer.Serialize(known[declaration.Name])}.",
            });
        }

        return prompt.ToString();
    }

    /// <summary>The JSON schema of the answer: an object of the offered filters' string arrays, and the remaining text.</summary>
    /// <param name="offered">The offered filters.</param>
    /// <returns>The schema.</returns>
    private static JsonElement Schema(List<SearchFilterDeclaration> offered) => JsonSerializer.SerializeToElement(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = new Dictionary<string, object>
        {
            ["filters"] = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["properties"] = offered.ToDictionary(declaration => declaration.Name, _ => (object)new { type = "array", items = new { type = "string" } }),
                ["additionalProperties"] = false,
            },
            ["text"] = new { type = "string" },
        },
        ["required"] = new[] { "filters", "text" },
        ["additionalProperties"] = false,
    });

    /// <summary>
    /// The facet values of the index's public documents in <paramref name="languageName"/>, from a search of every document; reused for 10 minutes.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The language, or null for every language.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The facets, each cut to the index's values-per-filter setting.</returns>
    private async Task<IReadOnlyList<SuiteFacet>> PublicFacetsAsync(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        var key = (indexName.ToLowerInvariant(), languageName);
        var now = timeProvider.GetUtcNow();
        if (knownFacets.TryGetValue(key, out var cached) && cached.Expires > now)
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
            // Facet values of documents only some visitors may see never reach the chat client, whoever searches.
            AccessFilter = PublicDocuments(),
        }, cancellationToken);
        knownFacets[key] = (now + KnownValuesLifetime, response.Facets);
        return response.Facets;
    }

    /// <summary>Documents every visitor may see: those an anonymous visitor's access tokens match, and those written without the access field.</summary>
    /// <returns>A new query.</returns>
    internal static Query PublicDocuments()
    {
        var any = new BooleanQuery();
        foreach (string token in SuiteAccess.VisitorTokens(false, []))
        {
            any.Add(new TermQuery(new Term(SuiteAccess.FieldName, token)), Occur.SHOULD);
        }

        any.Add(new BooleanQuery
        {
            { new MatchAllDocsQuery(), Occur.MUST },
            { TermRangeQuery.NewStringRange(SuiteAccess.FieldName, null, null, true, true), Occur.MUST_NOT },
        }, Occur.SHOULD);
        return any;
    }
}
