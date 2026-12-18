using Lucene.Net.Analysis;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Typos;

/// <summary>The typo-corrected variant of a query text and what was corrected.</summary>
/// <param name="VariantText">The text with each corrected word replaced, or null when no word was corrected.</param>
/// <param name="Corrections">Each corrected word as typed (edge punctuation trimmed) and the index term that replaced it, in query order; empty when none.</param>
/// <param name="TermsExamined">Dictionary terms the fuzzy lookups enumerated, across every word and field.</param>
internal sealed record TypoCorrection(string? VariantText, IReadOnlyList<(string Word, string Correction)> Corrections, int TermsExamined)
{
    /// <summary>No correction and no work done.</summary>
    public static TypoCorrection None { get; } = new(null, [], 0);
}

/// <summary>
/// Replaces misspelled query words with the closest term the index holds in its searched fields.
/// A word is corrected only when it is long enough, has no digit, analyzes to exactly one token and that token is in no searched field (of a
/// document the visitor may see, when that is limited).
/// Candidates come from Lucene's <see cref="FuzzyTermsEnum"/>: 1 edit first, then 2 edits for a long word with no 1-edit candidate.
/// The best candidate is the term in the most documents (the visitor's visible documents, when that is limited), then the smaller edit
/// distance, then ordinal order.
/// </summary>
/// <remarks>
/// <see cref="FuzzyTermsEnum"/> yields matches in term order, not best first, and each word examines at most a capped number of terms per field,
/// so the choice is the best among the terms examined: a very large dictionary may hold a better candidate beyond the cap.
/// The correction is the index term text, so for a stemmed field it may be the stem rather than a whole word.
/// </remarks>
internal static class TypoEngine
{
    /// <summary>Most words looked up per query; later misspelled words stay as typed.</summary>
    internal const int MaxWordsPerQuery = 10;

    /// <summary>Most dictionary terms examined per query; words left when it runs out stay as typed.</summary>
    internal const int MaxTermsPerQuery = 2_000;

    /// <summary>Longest typed word (characters) that is corrected; no automaton is built for a longer one.</summary>
    internal const int MaxWordLength = 40;

    /// <summary>Builds the typo-corrected variant of <paramref name="text"/> from the terms of <paramref name="fields"/>.</summary>
    /// <param name="text">The text to correct (stopwords already removed); words are split on whitespace like synonyms and stopwords.</param>
    /// <param name="settings">Effective typo settings of the index; <see cref="TypoSettings.Enabled"/> is not checked here.</param>
    /// <param name="fields">Searched field names whose terms are both the exact-match test and the candidates.</param>
    /// <param name="reader">Reader of the index; each field's term dictionary is opened at most once per call. Nothing is modified.</param>
    /// <param name="analyzer">The index analyzer, giving each word's indexed form per field (so comparison is case-insensitive when the analyzer lowercases).</param>
    /// <param name="visible">
    /// The documents the visitor may see, or null for all: a word only hidden documents contain counts as misspelled, and only terms of visible
    /// documents are candidates.
    /// </param>
    /// <returns>The variant and its corrections; <see cref="TypoCorrection.None"/> for blank text or no fields.</returns>
    /// <exception cref="Exception">Index read or analysis failures propagate; the caller decides how to fail open.</exception>
    public static TypoCorrection Correct(string? text, TypoSettings settings, IReadOnlyList<string> fields, IndexReader reader, Analyzer analyzer,
        VisibleDocuments? visible = null)
    {
        if (string.IsNullOrWhiteSpace(text) || fields.Count == 0)
        {
            return TypoCorrection.None;
        }

        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Terms?[]? terms = null;
        var corrections = new List<(string Word, string Correction)>();
        int lookedUp = 0;
        int examined = 0;
        for (int w = 0; w < words.Length && lookedUp < MaxWordsPerQuery && examined < MaxTermsPerQuery; w++)
        {
            string word = SynonymEngine.TrimWord(words[w]);
            if (word.Length < settings.MinWordLength || word.Length > MaxWordLength || word.Any(char.IsDigit))
            {
                continue;
            }

            terms ??= [.. fields.Select(field => MultiFields.GetTerms(reader, field))];
            string?[] tokens = Tokens(word, fields, terms, analyzer, visible, out bool exact);
            if (exact || tokens.All(token => token is null))
            {
                continue;
            }

            lookedUp++;
            int[] perField = new int[fields.Count];
            var best = Lookup(1, fields, terms, tokens, settings.MaxCandidatesPerWord, perField, visible, ref examined);
            if (best is null && word.Length >= settings.TwoEditMinLength)
            {
                best = Lookup(2, fields, terms, tokens, settings.MaxCandidatesPerWord, perField, visible, ref examined);
            }

            if (best is not null)
            {
                corrections.Add((word, best.Text));

                // Only the trimmed word is replaced, so edge punctuation such as a trailing comma stays in place.
                int start = words[w].IndexOf(word, StringComparison.Ordinal);
                words[w] = string.Concat(words[w].AsSpan(0, start), best.Text, words[w].AsSpan(start + word.Length));
            }
        }

        return corrections.Count == 0
            ? new TypoCorrection(null, [], examined)
            : new TypoCorrection(string.Join(' ', words), corrections, examined);
    }

    /// <summary>Analyzes <paramref name="word"/> once per field and tests whether its token is already an index term.</summary>
    /// <param name="word">The trimmed word as typed.</param>
    /// <param name="fields">Searched field names.</param>
    /// <param name="terms">Term dictionary of each field, null where the field has none.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="visible">The documents the visitor may see, or null for all; a token only hidden documents hold is not exact.</param>
    /// <param name="exact">True when the word's token exists in any field; the returned tokens are then incomplete.</param>
    /// <returns>Per field, the word's single token, or null when the field has no terms or the word analyzes to zero or several tokens there.</returns>
    private static string?[] Tokens(string word, IReadOnlyList<string> fields, Terms?[] terms, Analyzer analyzer, VisibleDocuments? visible, out bool exact)
    {
        string?[] tokens = new string?[fields.Count];
        exact = false;
        for (int i = 0; i < fields.Count; i++)
        {
            if (terms[i] is not { } fieldTerms || SingleToken(analyzer, fields[i], word) is not { } token)
            {
                continue;
            }

            var bytes = new BytesRef(token);
            if (fieldTerms.GetEnumerator().SeekExact(bytes) && (visible is null || visible.Contains(fields[i], bytes)))
            {
                exact = true;
                return tokens;
            }

            tokens[i] = token;
        }

        return tokens;
    }

    /// <summary>Runs one fuzzy pass over every field and keeps the best acceptable candidate.</summary>
    /// <param name="maxEdits">1 or 2.</param>
    /// <param name="fields">Searched field names.</param>
    /// <param name="terms">Term dictionary of each field.</param>
    /// <param name="tokens">The word's token per field; fields with null are skipped.</param>
    /// <param name="cap">Most terms examined per field for this word, across passes.</param>
    /// <param name="perField">Terms already examined per field for this word; updated.</param>
    /// <param name="visible">
    /// The documents the visitor may see, or null for all; a term only hidden documents hold is no candidate, and candidates are ranked by
    /// their visible documents.
    /// </param>
    /// <param name="examined">Terms examined in the whole query; updated, and the pass stops at <see cref="MaxTermsPerQuery"/>.</param>
    /// <returns>The best candidate without a digit, or null when the pass found none.</returns>
    private static Candidate? Lookup(int maxEdits, IReadOnlyList<string> fields, Terms?[] terms, string?[] tokens, int cap, int[] perField, VisibleDocuments? visible, ref int examined)
    {
        Candidate? best = null;
        for (int i = 0; i < fields.Count && examined < MaxTermsPerQuery; i++)
        {
            if (tokens[i] is not { } token || terms[i] is not { } fieldTerms || perField[i] >= cap)
            {
                continue;
            }

            var fuzzy = new FuzzyTermsEnum(fieldTerms, new AttributeSource(), new Term(fields[i], token), maxEdits, 0, true);
            while (perField[i] < cap && examined < MaxTermsPerQuery && fuzzy.MoveNext())
            {
                perField[i]++;
                examined++;
                string text = fuzzy.Term.Utf8ToString();

                // Terms with digits are SKUs, codes or GUID fragments, never a correction of a digit-free word.
                if (text.Any(char.IsDigit))
                {
                    continue;
                }

                // Hidden documents neither make a term a candidate nor rank it.
                int docFreq = visible is null ? fuzzy.DocFreq : visible.Count(fields[i], fuzzy.Term);
                if (docFreq == 0)
                {
                    continue;
                }

                var candidate = new Candidate(text, docFreq, Distance(token, text));
                if (best is null || IsBetter(candidate, best))
                {
                    best = candidate;
                }
            }
        }

        return best;
    }

    /// <summary>Whether <paramref name="candidate"/> beats <paramref name="current"/>: more documents, then fewer edits, then ordinal order.</summary>
    /// <param name="candidate">The newly seen candidate.</param>
    /// <param name="current">The best so far.</param>
    /// <returns>True when the candidate should replace the current best.</returns>
    internal static bool IsBetter(Candidate candidate, Candidate current) =>
        candidate.DocFreq != current.DocFreq ? candidate.DocFreq > current.DocFreq
        : candidate.Distance != current.Distance ? candidate.Distance < current.Distance
        : string.CompareOrdinal(candidate.Text, current.Text) < 0;

    /// <summary>Optimal string alignment distance: insertions, deletions, substitutions and adjacent transpositions each cost 1.</summary>
    /// <param name="a">First text.</param>
    /// <param name="b">Second text.</param>
    /// <returns>The number of edits turning <paramref name="a"/> into <paramref name="b"/>, compared by UTF-16 code unit.</returns>
    internal static int Distance(string a, string b)
    {
        // Three rolling rows: the transposition step looks two rows back.
        int[] previous2 = new int[b.Length + 1];
        int[] previous = new int[b.Length + 1];
        int[] current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    current[j] = Math.Min(current[j], previous2[j - 2] + 1);
                }
            }

            (previous2, previous, current) = (previous, current, previous2);
        }

        return previous[b.Length];
    }

    /// <summary>Analyzes <paramref name="word"/> as <paramref name="field"/> would be.</summary>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="field">Field whose analysis applies.</param>
    /// <param name="word">The trimmed word as typed.</param>
    /// <returns>The single token, or null when analysis yields no token (a stopword) or more than one ("e-mail").</returns>
    internal static string? SingleToken(Analyzer analyzer, string field, string word)
    {
        using var stream = analyzer.GetTokenStream(field, word);
        var term = stream.AddAttribute<ICharTermAttribute>();
        stream.Reset();
        string? token = null;
        int count = 0;
        while (count < 2 && stream.IncrementToken())
        {
            token = term.ToString();
            count++;
        }

        stream.End();
        return count == 1 ? token : null;
    }

    /// <summary>A candidate correction.</summary>
    /// <param name="Text">The index term.</param>
    /// <param name="DocFreq">Documents holding the term in the field it was found in.</param>
    /// <param name="Distance">Edits between the word's token and the term.</param>
    internal sealed record Candidate(string Text, int DocFreq, int Distance);
}
