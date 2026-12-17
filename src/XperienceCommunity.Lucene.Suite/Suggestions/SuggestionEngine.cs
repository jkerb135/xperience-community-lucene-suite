using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>A query text's totals over the suggestion window; <see cref="QueryText"/> is null for "(other)" and empty for browse.</summary>
internal sealed record SuggestionRow(string? QueryText, long Searches, long ZeroResultSearches);

/// <summary>A suggestible query: its most-searched text, the match key it is compared by, and the searches of every text sharing that key.</summary>
internal sealed record SuggestionCandidate(string Text, string Key, long Searches);

/// <summary>A blocklist entry by match key; <see cref="Word"/> blocks every candidate containing the key as whole words, otherwise only an equal key.</summary>
internal sealed record SuggestionBlock(string Key, bool Word);

/// <summary>A stored curated suggestion as loaded: its text, whether it is offered, and its place in the index's list.</summary>
internal sealed record CuratedRow(string Text, bool Enabled, int SortOrder);

/// <summary>An offered curated suggestion: its text and the match key it is compared by.</summary>
internal sealed record CuratedSuggestion(string Text, string Key);

/// <summary>Filters suggestion candidates and matches visitor input against them; pure, so the cached candidates are shared by all requests.</summary>
internal static class SuggestionEngine
{
    /// <summary>
    /// Drops browse, "(other)", placeholder texts, texts below <see cref="SuiteSuggestionOptions.MinSearches"/> and texts at or above
    /// <see cref="SuiteSuggestionOptions.MaxNoResultRate"/>; merges texts with one match key under the most-searched text and keeps the
    /// <see cref="SuiteSuggestionOptions.MaxCandidates"/> most searched.
    /// </summary>
    public static IReadOnlyList<SuggestionCandidate> Candidates(IEnumerable<SuggestionRow> rows, SuiteSuggestionOptions options) =>
        rows
            .Where(row => !string.IsNullOrEmpty(row.QueryText)
                && !row.QueryText.Contains(QueryScrubber.EmailPlaceholder, StringComparison.OrdinalIgnoreCase)
                && !row.QueryText.Contains(QueryScrubber.NumberPlaceholder, StringComparison.OrdinalIgnoreCase)
                && row.Searches >= options.MinSearches
                && row.ZeroResultSearches < options.MaxNoResultRate * row.Searches)
            .Select(row => (Text: row.QueryText!, Key: SynonymEngine.MatchKey(row.QueryText), row.Searches))
            .Where(row => row.Key.Length > 0)
            .GroupBy(row => row.Key, StringComparer.Ordinal)
            .Select(group => new SuggestionCandidate(
                group.OrderByDescending(row => row.Searches).ThenBy(row => row.Text, StringComparer.Ordinal).First().Text,
                group.Key,
                group.Sum(row => row.Searches)))
            .OrderByDescending(candidate => candidate.Searches)
            .ThenBy(candidate => candidate.Text, StringComparer.Ordinal)
            .Take(options.MaxCandidates)
            .ToList();

    /// <summary>
    /// Drops disabled suggestions and texts without a match key, orders the rest by sort order, then text, and keeps the first of each match
    /// key, so a text stored for every language and for one language is offered once.
    /// </summary>
    /// <param name="rows">The curated rows of an index that apply to the requested language.</param>
    /// <returns>The offered curated suggestions in the order visitors get them.</returns>
    public static IReadOnlyList<CuratedSuggestion> Curated(IEnumerable<CuratedRow> rows) =>
        rows
            .Where(row => row.Enabled)
            .Select(row => new { row.Text, Key = SynonymEngine.MatchKey(row.Text), row.SortOrder })
            .Where(row => row.Key.Length > 0)
            .OrderBy(row => row.SortOrder)
            .ThenBy(row => row.Text, StringComparer.Ordinal)
            .DistinctBy(row => row.Key, StringComparer.Ordinal)
            .Select(row => new CuratedSuggestion(row.Text, row.Key))
            .ToList();

    /// <summary>
    /// Matching curated suggestions in their order, then matching candidates: those whose key starts with the input's key, then those where it
    /// starts at a later word, each group by searches, then text. A candidate with a curated suggestion's match key is left out, blocked
    /// texts are skipped, and at most <paramref name="max"/> are returned in all; an input whose key is shorter than
    /// <paramref name="minInputLength"/> matches nothing.
    /// </summary>
    public static IReadOnlyList<string> Match(
        IReadOnlyList<CuratedSuggestion> curated,
        IReadOnlyList<SuggestionCandidate> candidates,
        IReadOnlyCollection<SuggestionBlock> blocked,
        string? input,
        int minInputLength,
        int max)
    {
        string key = SynonymEngine.MatchKey(input);
        if (key.Length < minInputLength || max < 1)
        {
            return [];
        }

        var first = curated.Where(c => Matches(c.Key, key) is not null && !IsBlocked(c.Key, blocked)).Select(c => c.Text);
        var curatedKeys = curated.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var prefix = new List<SuggestionCandidate>();
        var later = new List<SuggestionCandidate>();
        foreach (var candidate in candidates)
        {
            var group = Matches(candidate.Key, key) switch
            {
                true => prefix,
                false => later,
                null => null,
            };
            if (group is not null && !curatedKeys.Contains(candidate.Key) && !IsBlocked(candidate.Key, blocked))
            {
                group.Add(candidate);
            }
        }

        return first
            .Concat(prefix.OrderByDescending(c => c.Searches).ThenBy(c => c.Text, StringComparer.Ordinal).Select(c => c.Text))
            .Concat(later.OrderByDescending(c => c.Searches).ThenBy(c => c.Text, StringComparer.Ordinal).Select(c => c.Text))
            .Take(max)
            .ToList();
    }

    /// <summary>How a suggestion's match key matches the input's: the input's words whole and in order, the last one as a prefix.</summary>
    /// <param name="suggestionKey">Match key of the suggestion.</param>
    /// <param name="inputKey">Match key of the input; not empty.</param>
    /// <returns>True when the suggestion starts with the input, false when a later word does, null when it does not match.</returns>
    private static bool? Matches(string suggestionKey, string inputKey) =>
        // Keys are words joined by single spaces, so " " + input found inside the suggestion means the input starts at a later word.
        suggestionKey.StartsWith(inputKey, StringComparison.Ordinal) ? true
        : suggestionKey.Contains(" " + inputKey, StringComparison.Ordinal) ? false
        : null;

    /// <summary>Whether a suggestion is on the blocklist: its key equals an exact entry, or contains a word entry as whole words.</summary>
    /// <param name="key">Match key of the suggestion.</param>
    /// <param name="blocked">The index's blocklist.</param>
    /// <returns>True when the suggestion must not be shown.</returns>
    internal static bool IsBlocked(string key, IReadOnlyCollection<SuggestionBlock> blocked)
    {
        string padded = " " + key + " ";
        foreach (var block in blocked)
        {
            if (block.Word ? padded.Contains(" " + block.Key + " ", StringComparison.Ordinal) : key == block.Key)
            {
                return true;
            }
        }

        return false;
    }
}
