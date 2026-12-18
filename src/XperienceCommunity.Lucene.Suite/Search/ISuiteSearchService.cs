namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>The suite's single search entry point over Kentico Lucene indexes.</summary>
public interface ISuiteSearchService
{
    /// <summary>Runs <paramref name="request"/> and returns one page of hits with facet counts and timing.</summary>
    /// <param name="request">The search to run.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The response.</returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default);
}
