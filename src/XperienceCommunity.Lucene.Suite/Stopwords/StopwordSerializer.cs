using System.Text.Encodings.Web;
using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Stopwords;

/// <summary>Either the normalized words of a set (no errors) or every error found (no words).</summary>
/// <param name="Words">Normalized words (match keys), in stored order; null when invalid.</param>
/// <param name="Errors">All errors; empty when valid. Paths: <c>indexName</c>, <c>words</c>, <c>words[2]</c>.</param>
internal sealed record StopwordParseResult(IReadOnlyList<string>? Words, IReadOnlyList<RuleError> Errors);

/// <summary>Size limits enforced by <see cref="StopwordSerializer"/>.</summary>
internal static class StopwordLimits
{
    /// <summary>Words per set.</summary>
    public const int Words = 1_000;

    /// <summary>Characters per normalized word.</summary>
    public const int WordLength = 50;
}

/// <summary>Validates and normalizes the stored words of a stopword set.</summary>
internal static class StopwordSerializer
{
    /// <summary>Parses and validates the words of a set. Words are a JSON array of strings; null or blank is an empty array.</summary>
    /// <param name="indexName">Index the set belongs to.</param>
    /// <param name="wordsJson">Stored words JSON.</param>
    /// <returns>The words normalized to their match keys, or every error found; never throws on bad input.</returns>
    public static StopwordParseResult Parse(string? indexName, string? wordsJson)
    {
        var errors = new List<RuleError>();
        if (string.IsNullOrWhiteSpace(indexName) || indexName.Length > RuleLimits.IndexNameLength)
        {
            errors.Add(new RuleError("indexName", $"Required, at most {RuleLimits.IndexNameLength} characters."));
        }

        var normalized = new List<string>();
        var raw = ReadWords(wordsJson, errors);
        if (raw is not null)
        {
            if (raw.Count > StopwordLimits.Words)
            {
                errors.Add(new RuleError("words", $"At most {StopwordLimits.Words} words."));
            }

            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < raw.Count; i++)
            {
                // A stopword is compared like a query word: case-insensitive, edge punctuation ignored.
                string key = SynonymEngine.MatchKey(raw[i]);
                if (key.Length is 0 or > StopwordLimits.WordLength)
                {
                    errors.Add(new RuleError($"words[{i}]", $"Required, at most {StopwordLimits.WordLength} characters, with a letter or digit."));
                }
                else if (key.Contains(' ', StringComparison.Ordinal))
                {
                    errors.Add(new RuleError($"words[{i}]", "One word only."));
                }
                else if (!keys.Add(key))
                {
                    errors.Add(new RuleError($"words[{i}]", "Duplicate word."));
                }
                else
                {
                    normalized.Add(key);
                }
            }
        }

        return errors.Count > 0 ? new StopwordParseResult(null, errors) : new StopwordParseResult(normalized, []);
    }

    // Stored text, never written into HTML: keeping non-ASCII literal lets the admin listing's text search find "für".
    private static readonly JsonSerializerOptions StoredText = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Serializes words to the stored JSON shape (an array of strings); non-ASCII text stays literal.</summary>
    /// <param name="words">Words to store, in order.</param>
    /// <returns>The JSON array.</returns>
    public static string SerializeWords(IEnumerable<string> words) => JsonSerializer.Serialize(words, StoredText);

    /// <summary>Reads the stored words JSON as written, without validating the words.</summary>
    /// <param name="json">Stored words JSON; null or blank is an empty array.</param>
    /// <returns>The entries, or null when the JSON is not an array of strings.</returns>
    public static List<string?>? ReadWords(string? json) => ReadWords(json, []);

    /// <summary>Reads the stored words JSON, adding an error at path <c>words</c> when it is not an array of strings.</summary>
    /// <param name="json">Stored words JSON; null or blank is an empty array.</param>
    /// <param name="errors">Receives the parse error, if any.</param>
    /// <returns>The entries, or null when the JSON could not be read.</returns>
    private static List<string?>? ReadWords(string? json, List<RuleError> errors)
    {
        try
        {
            var words = JsonSerializer.Deserialize<List<string?>>(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            if (words is null)
            {
                errors.Add(new RuleError("words", "Must be an array."));
            }

            return words;
        }
        catch (JsonException exception)
        {
            errors.Add(new RuleError("words", exception.Message));
            return null;
        }
    }
}
