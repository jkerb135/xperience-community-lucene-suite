using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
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
/// replaced by the index's own terms. Both sources also fix one missing or extra space ("runningshoes", "note book").
/// Neither source ever proposes a blocked text.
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
    /// <param name="searchText">The text the search ran with (the index's stopwords removed); only its words are corrected.</param>
    /// <param name="lists">The index's suggestion candidates and blocklist.</param>
    /// <param name="settings">Effective settings of the index: its searched fields and typo lengths (used whether or not typo tolerance is on).</param>
    /// <param name="reader">Reader of the index; its terms are only read when no candidate is shown.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="findsMore">Whether a suggestion finds more results than the visitor's text; a suggestion that does not is never proposed.</param>
    /// <param name="visible">The documents whose terms the correction may use, or null for every document.</param>
    /// <returns>The correction, or null when neither source has one.</returns>
    /// <exception cref="Exception">Index read, analysis and <paramref name="findsMore"/> failures propagate; the caller decides how to fail open.</exception>
    public static SuiteDidYouMean? Suggest(string? text, string searchText, SuggestionLists lists, EffectiveIndexSettings settings, IndexReader reader, Analyzer analyzer,
        Func<string, bool> findsMore, VisibleDocuments? visible = null) =>
        Pick(text, lists, settings.Typos, typed => FromIndexTerms(typed, searchText, settings, reader, analyzer, visible), findsMore);

    /// <summary>
    /// Corrects the words of <paramref name="searchText"/> from the terms of the searched fields whose analyzer keeps words as typed, and applies
    /// the changes to <paramref name="typed"/>. Besides spelling corrections, at most one change adds or removes a space: two adjacent words
    /// whose concatenation is an index term are joined (found first), otherwise the first word that is no index term, got no spelling correction
    /// and splits into two index terms is split. Words removed as stopwords were never searched, so they are never changed.
    /// </summary>
    /// <param name="typed">The visitor's text as typed; stopwords, word order, edge punctuation and whitespace stay as they are.</param>
    /// <param name="searchText">The text the search ran with: <paramref name="typed"/> without the index's stopwords, or <paramref name="typed"/> itself.</param>
    /// <param name="settings">Effective settings of the index: its searched fields and typo lengths (used whether or not typo tolerance is on).</param>
    /// <param name="reader">Reader of the index; only exact term seeks are added to the typo engine's lookups.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="visible">The documents the visitor may see, or null for all; a term only hidden documents hold is treated as no index term.</param>
    /// <returns>The typed text with the changed words replaced, or null when nothing changed or no searched field is eligible.</returns>
    /// <exception cref="Exception">Index read or analysis failures propagate.</exception>
    public static string? FromIndexTerms(string typed, string searchText, EffectiveIndexSettings settings, IndexReader reader, Analyzer analyzer,
        VisibleDocuments? visible = null)
    {
        var fields = LiteralFields(analyzer, settings.FieldWeights.Select(field => field.Key));
        if (fields.Count == 0)
        {
            return null;
        }

        var typos = settings.Typos;
        var lexicon = new Lexicon(fields, reader, analyzer, visible);
        var words = Locate(typed, searchText);

        // Joins and splits look at no more words than the typo engine corrects.
        int considered = Math.Min(words.Count, TypoEngine.MaxWordsPerQuery);
        var join = Join(words, considered, lexicon, typos);

        // The joined term is an index term, so the typo engine leaves it alone; the words around it are corrected as before.
        var texts = words.Select(word => word.Raw).ToList();
        if (join is { } joined)
        {
            texts[joined.Index] = joined.Term;
            texts.RemoveAt(joined.Index + 1);
        }

        var corrections = TypoEngine.Correct(string.Join(' ', texts), typos, fields, reader, analyzer, visible).Corrections;
        var changes = new List<WordChange>();
        var corrected = new bool[words.Count];
        int next = 0;
        for (int i = 0; i < words.Count && next < corrections.Count; i++)
        {
            // Corrections come in word order, so each belongs to the next word with the same trimmed text.
            if (join is { } skipped && (i == skipped.Index || i == skipped.Index + 1))
            {
                continue;
            }

            if (words[i].Word == corrections[next].Word)
            {
                changes.Add(new WordChange(words[i].Token, 1, corrections[next++].Correction));
                corrected[i] = true;
            }
        }

        if (join is { } pair)
        {
            changes.Add(new WordChange(words[pair.Index].Token, 2, pair.Term));
        }
        else
        {
            for (int i = 0; i < considered; i++)
            {
                if (!corrected[i] && Split(words[i].Word, lexicon, typos) is { } split)
                {
                    changes.Add(new WordChange(words[i].Token, 1, split));
                    break;
                }
            }
        }

        changes.Sort((a, b) => a.Token.CompareTo(b.Token));
        return Apply(typed, changes);
    }

    /// <summary>
    /// Applies changes to the visitor's text: each replaces its words, from the first letter or digit of the first to the last letter or digit of
    /// the last, so edge punctuation stays; everything else (other words, punctuation, whitespace) is copied unchanged.
    /// </summary>
    /// <param name="typed">The visitor's text as typed.</param>
    /// <param name="changes">Changes ordered by word and not overlapping; their words are the typed text's whitespace-separated words.</param>
    /// <returns>The changed text, or null when there is no change.</returns>
    internal static string? Apply(string typed, IReadOnlyList<WordChange> changes)
    {
        if (changes.Count == 0)
        {
            return null;
        }

        var spans = Spans(typed);
        var output = new StringBuilder(typed.Length + 16);
        int copied = 0;
        foreach (var change in changes)
        {
            var (first, last) = (spans[change.Token], spans[change.Token + change.Count - 1]);
            int from = first.Start;
            while (from < first.End && !char.IsLetterOrDigit(typed[from]))
            {
                from++;
            }

            int to = last.End;
            while (to > from && !char.IsLetterOrDigit(typed[to - 1]))
            {
                to--;
            }

            // A join replaces the whitespace between its two words too.
            output.Append(typed, copied, from - copied).Append(change.Replacement);
            copied = to;
        }

        return output.Append(typed, copied, typed.Length - copied).ToString();
    }

    /// <summary>
    /// Combines the two sources: a qualifying candidate wins when it finds more results than the query; otherwise <paramref name="correct"/>'s
    /// text when it differs from the query, is not blocked and finds more results.
    /// </summary>
    /// <param name="text">The visitor's text as typed.</param>
    /// <param name="lists">The index's suggestion candidates and blocklist.</param>
    /// <param name="typos">Typo lengths deciding how many edits each word may differ by.</param>
    /// <param name="correct">Corrects the typed text from the index's terms, or returns null; called only when no candidate is shown.</param>
    /// <param name="findsMore">Whether a suggestion finds more results than the visitor's text; asked once per picked suggestion, at most twice.</param>
    /// <returns>The correction with its source, or null for blank text or when neither source has one.</returns>
    public static SuiteDidYouMean? Pick(string? text, SuggestionLists lists, TypoSettings typos, Func<string, string?> correct, Func<string, bool> findsMore)
    {
        string key = SynonymEngine.MatchKey(text);
        if (key.Length == 0)
        {
            return null;
        }

        // A popular search that finds no more results than the visitor's text gives the index words their turn.
        if (FromCandidates(text!, lists.Candidates, lists.Blocks, typos) is { } popular && findsMore(popular))
        {
            return new SuiteDidYouMean(popular, SuiteDidYouMeanSource.PopularSearch);
        }

        string? corrected = correct(text!);
        string correctedKey = SynonymEngine.MatchKey(corrected);
        return correctedKey.Length > 0 && correctedKey != key && !SuggestionEngine.IsBlocked(correctedKey, lists.Blocks) && findsMore(corrected!)
            ? new SuiteDidYouMean(corrected!, SuiteDidYouMeanSource.IndexTerms)
            : null;
    }

    /// <summary>
    /// The most searched candidate (then the first by ordinal text) that is a close spelling of the query, different from it and not blocked.
    /// Close means the words pair up one to one, each equal or within the query word's typo edit limit; or, once per candidate, one query word
    /// lines up with two candidate words (split) or two query words with one candidate word (join), compared without the space.
    /// </summary>
    /// <param name="text">The visitor's text as typed (or its match key); two words are joined only when nothing but whitespace separates them.</param>
    /// <param name="candidates">Suggestible past searches.</param>
    /// <param name="blocks">The index's blocklist.</param>
    /// <param name="typos">Typo lengths: 1 edit from <see cref="TypoSettings.MinWordLength"/>, 2 from <see cref="TypoSettings.TwoEditMinLength"/>, shorter words exact.</param>
    /// <returns>The candidate's display text, or null when none qualifies.</returns>
    public static string? FromCandidates(string text, IReadOnlyList<SuggestionCandidate> candidates, IReadOnlyCollection<SuggestionBlock> blocks, TypoSettings typos)
    {
        string queryKey = SynonymEngine.MatchKey(text);
        string[] words = queryKey.Split(' ');
        bool[] glued = Glued(text, words.Length);
        SuggestionCandidate? best = null;
        foreach (var candidate in candidates)
        {
            if (candidate.Key == queryKey || !Close(words, glued, candidate.Key.Split(' '), typos) || SuggestionEngine.IsBlocked(candidate.Key, blocks))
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

    /// <summary>
    /// Whether two keys' words pair up one to one, each pair equal or within the query word's edit limit; or, when the word counts differ by one,
    /// whether they do so around one split or join whose concatenated side is equal to or within the edit limit of the other side.
    /// </summary>
    /// <param name="query">Words of the query key.</param>
    /// <param name="glued">Per pair of adjacent query words, whether only whitespace separates them in the typed text (they may be joined).</param>
    /// <param name="candidate">Words of the candidate key.</param>
    /// <param name="typos">Typo lengths; both parts of a split or join need at least <see cref="TypoSettings.MinWordLength"/> characters.</param>
    /// <returns>True when the candidate is a close spelling of the query.</returns>
    private static bool Close(string[] query, bool[] glued, string[] candidate, TypoSettings typos)
    {
        int extra = candidate.Length - query.Length;
        if (extra is < -1 or > 1)
        {
            return false;
        }

        // Words pairing from the start, then from the end; a split or join at word i needs every word before it paired from the start and every
        // word after it paired from the end.
        int shorter = Math.Min(query.Length, candidate.Length);
        int lead = 0;
        while (lead < shorter && Within(query[lead], candidate[lead], typos))
        {
            lead++;
        }

        if (extra == 0)
        {
            return lead == query.Length;
        }

        int trail = 0;
        while (trail < shorter && Within(query[^(trail + 1)], candidate[^(trail + 1)], typos))
        {
            trail++;
        }

        int min = typos.MinWordLength;
        for (int i = 0; i < shorter && i <= lead; i++)
        {
            bool fits = extra > 0
                // Split: query word i lines up with candidate words i and i + 1.
                ? query.Length - 1 - i <= trail && candidate[i].Length >= min && candidate[i + 1].Length >= min
                    && Within(query[i], candidate[i] + candidate[i + 1], typos)
                // Join: query words i and i + 1 line up with candidate word i.
                : candidate.Length - 1 - i <= trail && glued[i] && query[i].Length >= min && query[i + 1].Length >= min
                    && Within(query[i] + query[i + 1], candidate[i], typos);
            if (fits)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a typed word (or two typed words concatenated) is equal to or within its edit limit of another text.</summary>
    /// <param name="typed">The typed side; its length decides the limit.</param>
    /// <param name="other">The candidate side.</param>
    /// <param name="typos">Typo lengths: 1 edit from <see cref="TypoSettings.MinWordLength"/>, 2 from <see cref="TypoSettings.TwoEditMinLength"/>, shorter words exact.</param>
    /// <returns>True when the two are close.</returns>
    private static bool Within(string typed, string other, TypoSettings typos)
    {
        if (typed == other)
        {
            return true;
        }

        int allowed = typed.Length >= typos.TwoEditMinLength ? 2 : typed.Length >= typos.MinWordLength ? 1 : 0;

        // The length difference alone is a lower bound of the distance, so most pairs are rejected without computing it.
        return Math.Abs(typed.Length - other.Length) <= allowed && TypoEngine.Distance(typed, other) <= allowed;
    }

    /// <summary>For each pair of adjacent words of <paramref name="text"/>'s match key, whether only whitespace separates them in the text.</summary>
    /// <param name="text">The visitor's text as typed.</param>
    /// <param name="count">Number of words in the text's match key.</param>
    /// <returns>One flag per adjacent pair; all false when the text's words do not line up with the key's.</returns>
    private static bool[] Glued(string text, int count)
    {
        var words = Locate(text, text).Where(word => word.Word.Length > 0).ToList();
        bool[] glued = new bool[Math.Max(count - 1, 0)];
        if (words.Count == count)
        {
            for (int i = 0; i < glued.Length; i++)
            {
                glued[i] = Glued(words[i], words[i + 1]);
            }
        }

        return glued;
    }

    /// <summary>Whether two words may be joined: consecutive in the typed text with nothing but whitespace between them.</summary>
    /// <param name="first">The earlier word.</param>
    /// <param name="second">The word after it.</param>
    /// <returns>False when a stopword, a punctuation-only word or edge punctuation ("note, book") separates them.</returns>
    private static bool Glued(SearchWord first, SearchWord second) =>
        second.Token == first.Token + 1 && char.IsLetterOrDigit(first.Raw[^1]) && char.IsLetterOrDigit(second.Raw[0]);

    /// <summary>Finds each word of <paramref name="searchText"/> among the whitespace-separated words of <paramref name="typed"/>.</summary>
    /// <param name="typed">The visitor's text as typed.</param>
    /// <param name="searchText">The text the search ran with: the typed words in order, some removed as stopwords.</param>
    /// <returns>The searched words with their typed position, in order; a word not found ends the list.</returns>
    private static List<SearchWord> Locate(string typed, string searchText)
    {
        string[] tokens = typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var words = new List<SearchWord>();
        int token = 0;
        foreach (string raw in searchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            // Stopword removal keeps the remaining words as typed and in order, so each is the next equal typed word.
            while (token < tokens.Length && tokens[token] != raw)
            {
                token++;
            }

            if (token == tokens.Length)
            {
                break;
            }

            words.Add(new SearchWord(raw, SynonymEngine.TrimWord(raw), token++));
        }

        return words;
    }

    /// <summary>The start and end of each whitespace-separated word of <paramref name="text"/>.</summary>
    /// <param name="text">Any text.</param>
    /// <returns>The words' character ranges (end exclusive), in order.</returns>
    private static List<(int Start, int End)> Spans(string text)
    {
        var spans = new List<(int Start, int End)>();
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            spans.Add((start, i));
        }

        return spans;
    }

    /// <summary>
    /// The leftmost pair of adjacent searched words that may be joined into an index term: both at least <see cref="TypoSettings.MinWordLength"/>
    /// long, only whitespace between them as typed, at least one of them no index term, and their concatenation an index term.
    /// </summary>
    /// <param name="words">The searched words.</param>
    /// <param name="considered">How many of the first words are looked at.</param>
    /// <param name="lexicon">Term lookups of the eligible fields.</param>
    /// <param name="typos">Typo lengths.</param>
    /// <returns>The first word's index in <paramref name="words"/> and the joined term, or null when no pair qualifies.</returns>
    private static (int Index, string Term)? Join(List<SearchWord> words, int considered, Lexicon lexicon, TypoSettings typos)
    {
        for (int i = 0; i + 1 < considered; i++)
        {
            var (first, second) = (words[i], words[i + 1]);
            if (first.Word.Length < typos.MinWordLength || second.Word.Length < typos.MinWordLength || !Glued(first, second))
            {
                continue;
            }

            if (lexicon.Find(first.Word + second.Word) is { } joined && (lexicon.Find(first.Word) is null || lexicon.Find(second.Word) is null))
            {
                return (i, joined.Term);
            }
        }

        return null;
    }

    /// <summary>
    /// Splits a word that is no index term into two index terms, each at least <see cref="TypoSettings.MinWordLength"/> long. Of several split
    /// points, the one whose rarer part is in the most documents wins, then the earlier one.
    /// </summary>
    /// <param name="word">The trimmed searched word.</param>
    /// <param name="lexicon">Term lookups of the eligible fields.</param>
    /// <param name="typos">Typo lengths.</param>
    /// <returns>The two terms separated by a space, or null when the word is an index term, too short, or has no qualifying split.</returns>
    private static string? Split(string word, Lexicon lexicon, TypoSettings typos)
    {
        int min = typos.MinWordLength;
        if (word.Length < 2 * min || lexicon.Find(word) is not null)
        {
            return null;
        }

        string? best = null;
        int bestDocs = 0;
        for (int at = min; at <= word.Length - min; at++)
        {
            if (lexicon.Find(word[..at]) is not { } left || lexicon.Find(word[at..]) is not { } right)
            {
                continue;
            }

            // Strictly more documents, so an earlier split point keeps a tie.
            int docs = Math.Min(left.DocFreq, right.DocFreq);
            if (best is null || docs > bestDocs)
            {
                (best, bestDocs) = (left.Term + " " + right.Term, docs);
            }
        }

        return best;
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

    /// <summary>A word the search used, located in the visitor's typed text.</summary>
    /// <param name="Raw">The word as typed, edge punctuation included.</param>
    /// <param name="Word">The word trimmed of edge punctuation; empty for punctuation only.</param>
    /// <param name="Token">Its position among the typed text's whitespace-separated words.</param>
    private sealed record SearchWord(string Raw, string Word, int Token);

    /// <summary>Exact term lookups in the eligible fields of one index; each field's term dictionary is opened once.</summary>
    /// <param name="fields">Eligible field names.</param>
    /// <param name="reader">Reader of the index.</param>
    /// <param name="analyzer">The index analyzer, giving each word's indexed form per field.</param>
    /// <param name="visible">
    /// The documents the visitor may see, or null for all; a field holding the word only in hidden documents does not count, and document counts
    /// are of visible documents.
    /// </param>
    private sealed class Lexicon(IReadOnlyList<string> fields, IndexReader reader, Analyzer analyzer, VisibleDocuments? visible)
    {
        private readonly Terms?[] terms = [.. fields.Select(field => MultiFields.GetTerms(reader, field))];

        /// <summary>Looks a word up as each field analyzes it, with an exact seek.</summary>
        /// <param name="word">A trimmed word as typed.</param>
        /// <returns>
        /// The term of the first field holding it and its document count summed over every field holding it, or null when no field does
        /// (including when the word analyzes to no token or several).
        /// </returns>
        public (string Term, int DocFreq)? Find(string word)
        {
            string? found = null;
            int docFreq = 0;
            for (int i = 0; i < fields.Count; i++)
            {
                if (terms[i] is not { } fieldTerms || TypoEngine.SingleToken(analyzer, fields[i], word) is not { } token)
                {
                    continue;
                }

                var termsEnum = fieldTerms.GetEnumerator();
                var bytes = new BytesRef(token);
                if (!termsEnum.SeekExact(bytes))
                {
                    continue;
                }

                int count = visible is null ? termsEnum.DocFreq : visible.Count(fields[i], bytes);
                if (count > 0)
                {
                    found ??= token;
                    docFreq += count;
                }
            }

            return found is null ? null : (found, docFreq);
        }
    }
}

/// <summary>A change to the visitor's typed text.</summary>
/// <param name="Token">Position of the first changed word among the typed text's whitespace-separated words.</param>
/// <param name="Count">Words changed: 1 to correct or split a word, 2 to join a word with the next one.</param>
/// <param name="Replacement">Replaces the words (and the whitespace between them), keeping the first word's leading and the last word's trailing punctuation; a space in it splits the word.</param>
internal readonly record struct WordChange(int Token, int Count, string Replacement);
