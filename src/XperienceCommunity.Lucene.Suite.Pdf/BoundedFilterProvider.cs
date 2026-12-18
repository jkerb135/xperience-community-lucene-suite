using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

namespace XperienceCommunity.Lucene.Suite.Pdf;

/// <summary>
/// PdfPig's filters with a budget of decoded bytes for one document. Before PdfPig decodes a stream, its whole filter chain is measured with
/// <see cref="FilterChainCounter"/>, every stage's output counted against the budget; a stream that would take the total past it is refused
/// before any of it is decoded, so an over-budget stream is never held in memory. One instance serves one document.
/// </summary>
/// <param name="maxDecodedBytes">Most bytes all streams of the document, every filter stage included, may decode to together.</param>
/// <param name="cancellationToken">Checked before each stream is measured, so a canceled extraction stops at its next stream.</param>
internal sealed class BoundedFilterProvider(long maxDecodedBytes, CancellationToken cancellationToken) : IFilterProvider
{
    private readonly IFilterProvider inner = DefaultFilterProvider.Instance;

    // Bytes decoded so far, across every stream of the document.
    private long decoded;

    /// <inheritdoc />
    public IReadOnlyList<IFilter> GetFilters(DictionaryToken dictionary) => Wrap(inner.GetFilters(dictionary));

    /// <inheritdoc />
    public IReadOnlyList<IFilter> GetNamedFilters(IReadOnlyList<NameToken> names) => Wrap(inner.GetNamedFilters(names));

    /// <inheritdoc />
    public IReadOnlyList<IFilter> GetAllFilters() => Wrap(inner.GetAllFilters());

    /// <summary>Wraps a stream's filter chain so its first filter measures the whole chain before anything is decoded.</summary>
    /// <param name="filters">PdfPig's filters, in decoding order.</param>
    /// <returns>The wrapped filters, in order.</returns>
    private IReadOnlyList<IFilter> Wrap(IReadOnlyList<IFilter> filters) => [.. filters.Select((filter, position) => new Bounded(filter, filters, position, this))];

    /// <summary>Measures the chain's decoded size and counts it against the budget.</summary>
    /// <param name="filters">The stream's filter chain.</param>
    /// <param name="input">The encoded stream data.</param>
    /// <param name="streamDictionary">The stream's dictionary.</param>
    /// <exception cref="InvalidDataException">The budget would be passed, or the chain holds a filter that cannot be measured.</exception>
    /// <exception cref="OperationCanceledException">The extraction was canceled.</exception>
    private void Spend(IReadOnlyList<IFilter> filters, Memory<byte> input, DictionaryToken streamDictionary)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long remaining = maxDecodedBytes - decoded;
        long size = FilterChainCounter.Count(filters, input, streamDictionary, remaining);
        if (size > remaining)
        {
            throw new InvalidDataException($"The PDF decompresses to more than {maxDecodedBytes} bytes.");
        }

        decoded += size;
    }

    /// <summary>A PdfPig filter whose chain is measured against the document's budget before its first filter decodes.</summary>
    /// <param name="filter">PdfPig's filter.</param>
    /// <param name="chain">The whole chain the filter belongs to.</param>
    /// <param name="position">The filter's place in the chain.</param>
    /// <param name="budget">The document's provider, which holds the budget.</param>
    private sealed class Bounded(IFilter filter, IReadOnlyList<IFilter> chain, int position, BoundedFilterProvider budget) : IFilter
    {
        /// <inheritdoc />
        public bool IsSupported => filter.IsSupported;

        /// <summary>Decodes with PdfPig's filter; the chain's first filter first measures the whole chain, refusing data past the budget.</summary>
        /// <exception cref="InvalidDataException">The budget would be passed, or a filter in the chain cannot be measured.</exception>
        /// <exception cref="OperationCanceledException">The extraction was canceled.</exception>
        public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
        {
            if (position == 0)
            {
                budget.Spend(chain, input, streamDictionary);
            }

            return filter.Decode(input, streamDictionary, filterProvider, filterIndex);
        }
    }
}
