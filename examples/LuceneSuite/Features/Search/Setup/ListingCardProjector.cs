using Heartwood.Indexing;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Widgets.Projection;

namespace Heartwood.Features.Search.Setup;

/// <summary>What the store's search endpoints send for a hit of a type with the Listing card schema and no projector of its own.</summary>
/// <param name="Title">Card title: the listing card title when the page sets one, else the page's own title.</param>
/// <param name="Url">Page path; null when the stored URL is missing or unsafe.</param>
/// <param name="Summary">Card summary: the listing card summary when the page sets one, else the page's own summary; null when empty.</param>
/// <param name="Image">Card image path: the listing card image when the page sets one, else the page's own image; null when none or unsafe.</param>
/// <param name="Type">Kind of hit, for example "Journal", as the header search labels it; null when the document has none.</param>
public sealed record ListingCard(string? Title, string? Url, string? Summary, string? Image, string? Type);

/// <summary>
/// Projects hits of the Heartwood index whose content type uses the Listing card reusable field schema, from the indexed document only: it runs
/// no queries. The index already holds the card overrides, so this reads the stored title, summary and image. Registered for the schema in
/// <c>Program.cs</c>; product pages use the schema too but keep <see cref="ProductProjector"/>, because a content type's own projector wins.
/// </summary>
public sealed class ListingCardProjector : SuiteHitProjector<HeartwoodDocument, ListingCard>
{
    /// <summary>One card per hit, in the same order.</summary>
    /// <param name="hits">The page's hits of the schema's types, in rank order.</param>
    /// <param name="context">The request, for safe links.</param>
    /// <param name="cancellationToken">Not used: projection reads no data.</param>
    /// <returns>The cards.</returns>
    public override ValueTask<IReadOnlyList<ListingCard?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<HeartwoodDocument>> hits, SuiteProjectionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<ListingCard?>>([.. hits.Select(hit => Card(hit.Document, context))]);

    /// <summary>The card of one hit.</summary>
    /// <param name="document">The hit's indexed document.</param>
    /// <param name="context">The request, for safe links.</param>
    /// <returns>The card.</returns>
    private static ListingCard Card(HeartwoodDocument document, SuiteProjectionContext context) => new(
        document.Title,
        context.Link(document.Url),
        string.IsNullOrEmpty(document.Summary) ? null : document.Summary,
        context.Link(document.Image),
        document.Type);
}
