using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Synonyms;
using XperienceCommunity.Lucene.Suite.Typos;

namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>The suggestion candidates and blocklist of one index, as loaded and cached for suggestions.</summary>
/// <param name="Candidates">Suggestible past searches, most searched first.</param>
/// <param name="Blocks">The index's blocklist.</param>
internal sealed record SuggestionLists(IReadOnlyList<SuggestionCandidate> Candidates, IReadOnlyCollection<SuggestionBlock> Blocks)
{
    /// <summary>No candidates and no blocks.</summary>
    public static SuggestionLists Empty { get; } = new([], []);
}

/// <summary>
/// Proposes one corrected query ("Did you mean …?"): a close, popular past search first, otherwise the visitor's text with misspelled words
/// replaced by the index's own terms. Neither source ever proposes a blocked text.
/// </summary>
internal static class DidYouMeanEngine
{
    // Lowercase words that stemming, plural folding or other rewriting changes; a field whose analyzer keeps all three keeps words as typed.
    private static readonly string[] ProbeWords = ["running", "shoes", "jumped"];
    private static readonly string Probe = string.Join(' ', ProbeWords);

    // Keyed by analyzer instance (one per index), so each field is probed once for as long as the index's analyzer lives.
    private static readonly ConditionalWeakTable<Analyzer, ConcurrentDictionary<string, bool>> LiteralByAnalyzer = new();

    /// <summary>Proposes a correction of <paramref name="text"/> from the index's candidates, then from the terms of its searched fields.</summary>
    /// <param name="text">The visitor's text as typed.</param>
    /// <param name="lists">The index's suggestion candidates and blocklist.</param>
    /// <param name="settings">Effective settings of the index: its searched fields and typo lengths (used whether or not typo tolerance is on).</param>
    /// <param name="reader">Reader of the index; only read when no candidate qualifies.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <returns>The correction, or null when neither source has one.</returns>
    /// <exception cref="Exception">Index read or analysis failures propagate; the caller decides how to fail open.</exception>
    public static SuiteDidYouMean? Suggest(string? text, SuggestionLists lists, EffectiveIndexSettings settings, IndexReader reader, Analyzer analyzer) =>
        Pick(text, lists, settings.Typos, typed => FromIndexTerms(typed, settings, reader, analyzer));

    /// <summary>Corrects <paramref name="text"/> from the terms of the searched fields whose analyzer keeps words as typed.</summary>
    /// <param name="text">The visitor's text as typed; words the analyzer drops (stopwords) and edge punctuation stay as they are.</param>
    /// <param name="settings">Effective settings of the index: its searched fields and typo lengths (used whether or not typo tolerance is on).</param>
    /// <param name="reader">Reader of the index.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <returns>The text with each corrected word replaced, or null when nothing was corrected or no searched field is eligible.</returns>
    /// <exception cref="Exception">Index read or analysis failures propagate.</exception>
    public static string? FromIndexTerms(string text, EffectiveIndexSettings settings, IndexReader reader, Analyzer analyzer) =>
        TypoEngine.Correct(text, settings.Typos, LiteralFields(analyzer, settings.FieldWeights.Select(field => field.Key)), reader, analyzer).VariantText;

    /// <summary>Combines the two sources: a qualifying candidate wins; otherwise <paramref name="correct"/>'s text when it differs from the query and is not blocked.</summary>
    /// <param name="text">The visitor's text as typed.</param>
    /// <param name="lists">The index's suggestion candidates and blocklist.</param>
    /// <param name="typos">Typo lengths deciding how many edits each word may differ by.</param>
    /// <param name="correct">Corrects the typed text from the index's terms, or returns null; called only when no candidate qualifies.</param>
    /// <returns>The correction with its source, or null for blank text or when neither source has one.</returns>
    public static SuiteDidYouMean? Pick(string? text, SuggestionLists lists, TypoSettings typos, Func<string, string?> correct)
    {
        string key = SynonymEngine.MatchKey(text);
        if (key.Length == 0)
        {
            return null;
        }

        if (FromCandidates(key, lists.Candidates, lists.Blocks, typos) is { } popular)
        {
            return new SuiteDidYouMean(popular, SuiteDidYouMeanSource.PopularSearch);
        }

        string? corrected = correct(text!);
        string correctedKey = SynonymEngine.MatchKey(corrected);
        return correctedKey.Length > 0 && correctedKey != key && !SuggestionEngine.IsBlocked(correctedKey, lists.Blocks)
            ? new SuiteDidYouMean(corrected!, SuiteDidYouMeanSource.IndexTerms)
            : null;
    }

    /// <summary>
    /// The most searched candidate (then the first by ordinal text) with as many words as the query, each equal to the query's word or within its
    /// typo edit limit, at least one different, and not blocked.
    /// </summary>
    /// <param name="queryKey">Match key of the visitor's text.</param>
    /// <param name="candidates">Suggestible past searches.</param>
    /// <param name="blocks">The index's blocklist.</param>
    /// <param name="typos">Typo lengths: 1 edit from <see cref="TypoSettings.MinWordLength"/>, 2 from <see cref="TypoSettings.TwoEditMinLength"/>, shorter words exact.</param>
    /// <returns>The candidate's display text, or null when none qualifies.</returns>
    public static string? FromCandidates(string queryKey, IReadOnlyList<SuggestionCandidate> candidates, IReadOnlyCollection<SuggestionBlock> blocks, TypoSettings typos)
    {
        string[] words = queryKey.Split(' ');
        SuggestionCandidate? best = null;
        foreach (var candidate in candidates)
        {
            if (candidate.Key == queryKey || !Close(words, candidate.Key.Split(' '), typos) || SuggestionEngine.IsBlocked(candidate.Key, blocks))
            {
                continue;
            }

            if (best is null || candidate.Searches > best.Searches || (candidate.Searches == best.Searches && string.CompareOrdinal(candidate.Text, best.Text) < 0))
            {
                best = candidate;
            }
        }

        return best?.Text;
    }

    /// <summary>The searched fields whose analyzer keeps words as typed apart from lowercasing, so their terms can be shown to visitors.</summary>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="fields">Searched field names.</param>
    /// <returns>The eligible fields in the given order; each field is probed once per analyzer instance and the answer cached.</returns>
    public static IReadOnlyList<string> LiteralFields(Analyzer analyzer, IEnumerable<string> fields)
    {
        var literal = LiteralByAnalyzer.GetValue(analyzer, _ => new ConcurrentDictionary<string, bool>(StringComparer.Ordinal));
        return [.. fields.Where(field => literal.GetOrAdd(field, name => KeepsWords(analyzer, name)))];
    }

    /// <summary>Whether two keys' words pair up one to one, each pair equal or within the query word's edit limit.</summary>
    /// <param name="query">Words of the query key.</param>
    /// <param name="candidate">Words of the candidate key.</param>
    /// <param name="typos">Typo lengths.</param>
    /// <returns>True when the candidate is a close spelling of the query.</returns>
    private static bool Close(string[] query, string[] candidate, TypoSettings typos)
    {
        if (query.Length != candidate.Length)
        {
            return false;
        }

        for (int i = 0; i < query.Length; i++)
        {
            if (query[i] == candidate[i])
            {
                continue;
            }

            int allowed = query[i].Length >= typos.TwoEditMinLength ? 2 : query[i].Length >= typos.MinWordLength ? 1 : 0;

            // The length difference alone is a lower bound of the distance, so most pairs are rejected without computing it.
            if (Math.Abs(query[i].Length - candidate[i].Length) > allowed || TypoEngine.Distance(query[i], candidate[i]) > allowed)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Analyzes the probe text as <paramref name="field"/> would be and compares the tokens with the probe words.</summary>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="field">Field whose analysis applies.</param>
    /// <returns>True when the field yields exactly the probe words.</returns>
    private static bool KeepsWords(Analyzer analyzer, string field)
    {
        using var stream = analyzer.GetTokenStream(field, Probe);
        var term = stream.AddAttribute<ICharTermAttribute>();
        stream.Reset();
        var tokens = new List<string>();
        while (tokens.Count <= ProbeWords.Length && stream.IncrementToken())
        {
            tokens.Add(term.ToString());
        }

        stream.End();
        return tokens.SequenceEqual(ProbeWords, StringComparer.Ordinal);
    }
}
