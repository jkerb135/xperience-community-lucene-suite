using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Admin.Suggestions;

/// <summary>A suggestion text as stored: trimmed, with the match key suggestions compare it by.</summary>
/// <param name="Text">The trimmed text.</param>
/// <param name="MatchKey">The text lower-cased, with whitespace collapsed and punctuation trimmed from each word.</param>
internal sealed record SuggestionText(string Text, string MatchKey)
{
    /// <summary>
    /// Trims a blocked or curated suggestion text and checks it: it needs a letter or digit, at most <paramref name="maxLength"/> characters
    /// (text and match key), and nothing recorded searches replace: an email address, a long number, or the {email} and {number} that stand for them.
    /// </summary>
    /// <param name="text">The text as entered or handed over.</param>
    /// <param name="maxLength">Most characters the text column holds.</param>
    /// <returns>The checked text and no error, or no text and the message to show.</returns>
    public static (SuggestionText? Value, string? Error) Check(string? text, int maxLength)
    {
        string trimmed = text?.Trim() ?? string.Empty;
        string key = SynonymEngine.MatchKey(trimmed);
        if (key.Length == 0)
        {
            return (null, LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.text.empty"));
        }

        if (trimmed.Length > maxLength || key.Length > maxLength)
        {
            return (null, LuceneSuiteAdminResources.Format("lucenesuite.admin.suggestions.text.toolong", maxLength));
        }

        // Recorded searches never keep what the scrubber replaces, and suggestions reach every visitor, so a typed email address,
        // long number or placeholder is refused. The scrubbed form is lower-cased, so only its placeholders are compared.
        string scrubbed = QueryScrubber.Normalize(trimmed);
        if (scrubbed.Contains(QueryScrubber.EmailPlaceholder, StringComparison.Ordinal)
            || scrubbed.Contains(QueryScrubber.NumberPlaceholder, StringComparison.Ordinal))
        {
            return (null, LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.text.personaldata"));
        }

        return (new SuggestionText(trimmed, key), null);
    }
}
