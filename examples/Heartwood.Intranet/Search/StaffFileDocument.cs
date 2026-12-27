using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Intranet.Search;

/// <summary>
/// One document of the documents index: a staff document from the Content hub with its file's text and the membership access Kentico checks
/// for it. Written by <see cref="DocumentsIndexingStrategy"/>; its URL is the file's asset URL, which Kentico serves only to members the item
/// lets in.
/// </summary>
public sealed class StaffFileDocument : SuiteDocument
{
    /// <summary>Value of <see cref="Audience"/> for a document any visitor may find; no staff document has it.</summary>
    public const string Everyone = "Everyone";

    /// <summary>Value of <see cref="Audience"/> for a document signed-in members may find.</summary>
    public const string Staff = "Staff";

    /// <summary>The document title; searched, and shown as the hit's title.</summary>
    [SuiteTextField(Display = true, Semantic = true)]
    public string? Title { get; init; }

    /// <summary>The document summary; searched, and shown under a hit.</summary>
    [SuiteTextField(Display = true, Semantic = true)]
    public string? Summary { get; init; }

    /// <summary>The text of the document's file; searched, not stored.</summary>
    [SuiteTextField(Stored = false, Semantic = true)]
    public string? Body { get; init; }

    /// <summary>Who the document is meant for, which <see cref="StaffDocumentsForStaff"/> reads; always staff.</summary>
    [SuiteKeywordField]
    public string Audience { get; init; } = Staff;
}
