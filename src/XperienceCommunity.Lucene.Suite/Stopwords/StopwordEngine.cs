using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Stopwords;

/// <summary>The stopwords of one index as a set of match keys, built once per cache entry.</summary>
internal sealed class StopwordSet
{
    private readonly HashSet<string> keys;

    /// <summary>A set without words; removing with it changes nothing.</summary>
    public static StopwordSet Empty { get; } = new([]);

    /// <summary>Builds the set from words of any case or edge punctuation.</summary>
    /// <param name="words">Words of every enabled, valid set of the index; duplicates across sets are fine.</param>
    public StopwordSet(IEnumerable<string> words) =>
        keys = new HashSet<string>(words.Select(word => SynonymEngine.MatchKey(word)).Where(key => key.Length > 0), StringComparer.Ordinal);

    /// <summary>Number of distinct words.</summary>
    public int Count => keys.Count;

    /// <summary>Whether <paramref name="key"/> (a match key) is a stopword.</summary>
    /// <param name="key">A word already normalized with <see cref="SynonymEngine.MatchKey"/>.</param>
    /// <returns>True when the word is in the set.</returns>
    public bool Contains(string key) => keys.Contains(key);
}

/// <summary>The text to search after stopword removal, and the words removed from it.</summary>
/// <param name="Text">The kept words joined by one space, or the original text when nothing was removed.</param>
/// <param name="Removed">Removed words as typed, trimmed of edge punctuation, in first-occurrence order, without duplicates.</param>
internal sealed record StopwordRemoval(string Text, IReadOnlyList<string> Removed);

/// <summary>Removes stopwords from query text.</summary>
internal static class StopwordEngine
{
    /// <summary>Removes the words of <paramref name="set"/> from <paramref name="text"/>.</summary>
    /// <param name="set">Stopwords of the index.</param>
    /// <param name="text">Query text as typed (or a synonym variant).</param>
    /// <returns>
    /// The kept text and removed words. When no word is removed, or nothing meaningful would be left (only stopwords,
    /// punctuation or symbols), the original text is returned unchanged with no removed words.
    /// </returns>
    public static StopwordRemoval Remove(StopwordSet set, string text)
    {
        if (set.Count == 0 || string.IsNullOrWhiteSpace(text))
        {
            return new StopwordRemoval(text, []);
        }

        var kept = new List<string>();
        var removed = new List<string>();
        var removedKeys = new HashSet<string>(StringComparer.Ordinal);
        bool keptMeaningful = false;
        foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string key = SynonymEngine.MatchKey(word);

            // A word without letters or digits ("-", "&") is never a stopword, but it produces no Lucene terms either,
            // so it does not count as something left to search.
            if (key.Length > 0 && set.Contains(key))
            {
                if (removedKeys.Add(key))
                {
                    removed.Add(SynonymEngine.TrimWord(word));
                }

                continue;
            }

            kept.Add(word);
            keptMeaningful |= key.Length > 0;
        }

        // Searching nothing would match nothing: keep the full text when only stopwords and symbols were typed.
        return removed.Count == 0 || !keptMeaningful
            ? new StopwordRemoval(text, [])
            : new StopwordRemoval(string.Join(' ', kept), removed);
    }
}
