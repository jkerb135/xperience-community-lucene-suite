namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>A spelling correction proposed for a search that found few or no results ("Did you mean …?").</summary>
/// <param name="Text">
/// The corrected query text: a popular past search as visitors typed it, or the visitor's text with only the corrected words replaced.
/// It is visitor input or indexed content: render it as text, never as HTML.
/// </param>
/// <param name="Source">Where the correction came from.</param>
public sealed record SuiteDidYouMean(string Text, SuiteDidYouMeanSource Source);

/// <summary>Where a <see cref="SuiteDidYouMean"/> correction came from.</summary>
public enum SuiteDidYouMeanSource
{
    /// <summary>A close, popular past search that mostly found results.</summary>
    PopularSearch,

    /// <summary>The index's own terms: each misspelled word replaced by the closest term in the searched fields.</summary>
    IndexTerms,
}
