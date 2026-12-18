using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Intranet.Search;

/// <summary>
/// One document of the documents index: a staff document from the Content hub with its file's text and the membership access Kentico checks
/// for it. Written by <see cref="DocumentsIndexingStrategy"/>; its URL is the file's asset URL, which Kentico serves only to members the item
/// lets in.
/// </summary>
public sealed class StaffFileDocument : SuiteDocument
{
    /// <summary>The document title; searched, and shown as the hit's title.</summary>
    [SuiteTextField(Display = true)]
    public string? Title { get; init; }

    /// <summary>The document summary; searched, and shown under a hit.</summary>
    [SuiteTextField(Display = true)]
    public string? Summary { get; init; }

    /// <summary>The text of the document's file; searched, not stored.</summary>
    [SuiteTextField(Stored = false)]
    public string? Body { get; init; }
}
