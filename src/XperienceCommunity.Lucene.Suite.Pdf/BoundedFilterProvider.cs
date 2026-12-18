using System.IO.Compression;
using System.Runtime.InteropServices;

using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

namespace XperienceCommunity.Lucene.Suite.Pdf;

/// <summary>
/// PdfPig's filters with a budget of decoded bytes for one document: every stream PdfPig decodes counts against it, and a decode that would
/// take the total past it throws instead. Flate data is measured by inflating it into a small reused buffer before PdfPig inflates it for
/// real, so an over-budget stream is never held in memory. One instance serves one document.
/// </summary>
/// <param name="maxDecodedBytes">Most bytes all streams of the document may decode to together.</param>
/// <param name="cancellationToken">Checked before each decode, so a canceled extraction stops at its next stream.</param>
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

    /// <summary>Wraps each filter so its output counts against the budget.</summary>
    /// <param name="filters">PdfPig's filters.</param>
    /// <returns>The wrapped filters, in order.</returns>
    private IReadOnlyList<IFilter> Wrap(IReadOnlyList<IFilter> filters) => [.. filters.Select(filter => new Bounded(filter, this))];

    /// <summary>Decodes with PdfPig's filter, refusing data that would pass the budget; Flate data is measured before it is inflated.</summary>
    /// <param name="filter">PdfPig's filter.</param>
    /// <param name="input">The encoded data.</param>
    /// <param name="streamDictionary">The stream's dictionary.</param>
    /// <param name="filterProvider">The provider PdfPig passes on.</param>
    /// <param name="filterIndex">The filter's place in the stream's filter chain.</param>
    /// <returns>The decoded data.</returns>
    /// <exception cref="InvalidDataException">The budget would be passed.</exception>
    /// <exception cref="OperationCanceledException">The extraction was canceled.</exception>
    private Memory<byte> Decode(IFilter filter, Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long remaining = maxDecodedBytes - decoded;
        if (filter is FlateFilter && InflatedLength(input, remaining) > remaining)
        {
            Spend(remaining + 1);
        }

        var output = filter.Decode(input, streamDictionary, filterProvider, filterIndex);
        Spend(output.Length);
        return output;
    }

    /// <summary>Counts <paramref name="bytes"/> against the budget.</summary>
    /// <param name="bytes">Bytes a decode produces.</param>
    /// <exception cref="InvalidDataException">The total would pass the budget.</exception>
    private void Spend(long bytes)
    {
        if (bytes > maxDecodedBytes - decoded)
        {
            throw new InvalidDataException($"The PDF decompresses to more than {maxDecodedBytes} bytes.");
        }

        decoded += bytes;
    }

    /// <summary>How many bytes Flate data inflates to, counting no further than <paramref name="limit"/> + 1.</summary>
    /// <param name="input">Zlib data; a corrupt tail ends the count where it starts.</param>
    /// <param name="limit">Counting stops past this.</param>
    /// <returns>The inflated length, or <paramref name="limit"/> + 1 at most.</returns>
    private static long InflatedLength(Memory<byte> input, long limit)
    {
        // The 2-byte zlib header is skipped, as PdfPig does, so streams with a bad header or checksum are measured as PdfPig reads them.
        if (input.Length <= 2)
        {
            return 0;
        }

        var segment = MemoryMarshal.TryGetArray<byte>(input, out var array) ? array : new ArraySegment<byte>(input.ToArray());
        using var deflate = new DeflateStream(new MemoryStream(segment.Array!, segment.Offset + 2, segment.Count - 2, writable: false), CompressionMode.Decompress);
        var buffer = new byte[81920];
        long length = 0;
        try
        {
            int read;
            while (length <= limit && (read = deflate.Read(buffer)) > 0)
            {
                length += read;
            }
        }
        catch (InvalidDataException)
        {
        }

        return length;
    }

    /// <summary>A PdfPig filter whose output counts against the document's budget.</summary>
    /// <param name="filter">PdfPig's filter.</param>
    /// <param name="budget">The document's provider, which holds the budget.</param>
    private sealed class Bounded(IFilter filter, BoundedFilterProvider budget) : IFilter
    {
        /// <inheritdoc />
        public bool IsSupported => filter.IsSupported;

        /// <inheritdoc cref="BoundedFilterProvider.Decode"/>
        public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex) =>
            budget.Decode(filter, input, streamDictionary, filterProvider, filterIndex);
    }
}
