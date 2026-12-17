using XperienceCommunity.Lucene.Suite.Documents;

namespace XperienceCommunity.Lucene.Suite.Widgets.Projection;

/// <summary>
/// Turns search hits into the data a search endpoint sends for them: only what a projector returns leaves the server. Register a projector for
/// a content type with <c>AddLuceneSuiteProjector</c>, for a whole index with <c>AddLuceneSuiteIndexProjector</c>, or for one endpoint with
/// <see cref="SuiteSearchEndpointOptions.UseProjector{TProjector}"/>. Projectors are created per request from the request's services, so they may
/// use scoped services such as Kentico's content APIs.
/// </summary>
/// <typeparam name="TDocument">The index's document type; it must be the document type of the endpoints that use the projector.</typeparam>
/// <typeparam name="THit">The data sent for each hit, serialized as JSON with the host's settings.</typeparam>
public abstract class SuiteHitProjector<TDocument, THit> : ISuiteHitProjector<TDocument>
    where TDocument : SuiteDocument, new()
{
    /// <summary>
    /// Projects the hits of one page that this projector handles, called once per page with all of them in rank order. Clients render the
    /// projected text as text, never as HTML; build links with <see cref="SuiteProjectionContext.Link"/>.
    /// </summary>
    /// <param name="hits">The hits, read back into <typeparamref name="TDocument"/>, in rank order.</param>
    /// <param name="context">The request: index, endpoint, language, preview state, bound filter values and a safe-link helper.</param>
    /// <param name="cancellationToken">Canceled when the client aborts the request.</param>
    /// <returns>
    /// One entry per hit, in the same order. A null entry leaves that hit out of the response without changing the total, the other positions or
    /// the facets. A list of another length, or an exception, makes the endpoint answer with the status <c>unavailable</c>.
    /// </returns>
    public abstract ValueTask<IReadOnlyList<THit?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<TDocument>> hits, SuiteProjectionContext context,
        CancellationToken cancellationToken);

    /// <inheritdoc />
    async ValueTask<IReadOnlyList<object?>> ISuiteHitProjector<TDocument>.ProjectAsync(IReadOnlyList<SuiteSearchHit<TDocument>> hits, SuiteProjectionContext context,
        CancellationToken cancellationToken)
    {
        var projected = await ProjectAsync(hits, context, cancellationToken) ?? throw new InvalidOperationException($"{GetType().FullName} returned null instead of a list.");
        return [.. projected.Select(hit => (object?)hit)];
    }
}

/// <summary>A projector without its hit type, so the endpoint can call every projector of a page the same way.</summary>
/// <typeparam name="TDocument">The index's document type.</typeparam>
internal interface ISuiteHitProjector<TDocument>
    where TDocument : SuiteDocument, new()
{
    /// <summary>Projects the hits; see <see cref="SuiteHitProjector{TDocument, THit}.ProjectAsync"/>.</summary>
    /// <param name="hits">The hits, in rank order.</param>
    /// <param name="context">The request.</param>
    /// <param name="cancellationToken">Canceled when the client aborts the request.</param>
    /// <returns>One boxed entry per hit, null to leave a hit out.</returns>
    /// <exception cref="InvalidOperationException">When the projector returns null instead of a list.</exception>
    ValueTask<IReadOnlyList<object?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<TDocument>> hits, SuiteProjectionContext context, CancellationToken cancellationToken);
}
