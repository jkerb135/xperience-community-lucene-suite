using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Intranet.Search;

/// <summary>
/// One document of the intranet index: an intranet page with the membership access Kentico checks for it. Written by
/// <see cref="IntranetIndexingStrategy"/>; its URL is the page's, added by Kentico Lucene.
/// </summary>
public sealed class IntranetDocument : SuiteDocument
{
    /// <summary>The page title; searched, and shown as the hit's title.</summary>
    [SuiteTextField(Display = true)]
    public string? Title { get; init; }

    /// <summary>The page summary shown under a hit.</summary>
    [SuiteStoredField(Display = true)]
    public string? Summary { get; init; }

    /// <summary>The page's rich text without its markup; searched, not stored.</summary>
    [SuiteTextField(Stored = false)]
    public string? Body { get; init; }
}
