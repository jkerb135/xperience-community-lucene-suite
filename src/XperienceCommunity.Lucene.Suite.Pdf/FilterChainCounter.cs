using System.IO.Compression;

using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

namespace XperienceCommunity.Lucene.Suite.Pdf;

/// <summary>
/// Counts what a PDF stream's whole filter chain decodes to, without keeping it: each filter decodes lazily from the previous one's output,
/// byte by byte, and every byte any stage produces is counted. Counting stops as soon as the total passes the limit, so a stream that would
/// decode to gigabytes costs a few kilobytes to refuse.
/// </summary>
internal static class FilterChainCounter
{
    /// <summary>The bytes all stages of the chain produce together, counting no further than <paramref name="limit"/> + 1.</summary>
    /// <param name="filters">The stream's filters, in decoding order.</param>
    /// <param name="input">The encoded stream data.</param>
    /// <param name="streamDictionary">The stream's dictionary, for each filter's decode parameters.</param>
    /// <param name="limit">Counting stops past this.</param>
    /// <returns>The total, at most <paramref name="limit"/> + 1. A corrupt stage ends where its data stops making sense.</returns>
    /// <exception cref="InvalidDataException">A filter this counter cannot measure, such as an image filter, is in the chain.</exception>
    public static long Count(IReadOnlyList<IFilter> filters, Memory<byte> input, DictionaryToken streamDictionary, long limit)
    {
        long total = 0;
        IEnumerable<byte> bytes = Bytes(input);
        for (int i = 0; i < filters.Count; i++)
        {
            var stage = filters[i] switch
            {
                FlateFilter => Flate(bytes),
                RunLengthFilter => RunLength(bytes),
                LzwFilter => Lzw(bytes, EarlyChange(streamDictionary, i)),
                AsciiHexDecodeFilter => AsciiHex(bytes),
                Ascii85Filter => Ascii85(bytes),
                var other => throw new InvalidDataException($"The PDF uses the {other.GetType().Name} on a stream PdfPig decodes; its decoded size cannot be measured."),
            };
            bytes = Counted(stage);
        }

        foreach (byte _ in bytes)
        {
        }

        return total;

        // Counts every byte a stage produces and stops the whole chain once the total passes the limit.
        IEnumerable<byte> Counted(IEnumerable<byte> stage)
        {
            foreach (byte b in stage)
            {
                if (++total > limit)
                {
                    yield break;
                }

                yield return b;
            }
        }
    }

    /// <summary>The bytes of <paramref name="input"/>, one at a time.</summary>
    /// <param name="input">The data.</param>
    /// <returns>Its bytes.</returns>
    private static IEnumerable<byte> Bytes(Memory<byte> input)
    {
        for (int i = 0; i < input.Length; i++)
        {
            yield return input.Span[i];
        }
    }

    /// <summary>Inflates zlib data, skipping its 2-byte header as PdfPig does; a corrupt tail ends the output.</summary>
    /// <param name="input">The compressed bytes.</param>
    /// <returns>The inflated bytes.</returns>
    private static IEnumerable<byte> Flate(IEnumerable<byte> input)
    {
        using var source = input.GetEnumerator();
        if (!source.MoveNext() || !source.MoveNext())
        {
            yield break;
        }

        using var inflater = new DeflateStream(new EnumeratorStream(source), CompressionMode.Decompress);
        var buffer = new byte[8192];
        while (true)
        {
            int read;
            try
            {
                read = inflater.Read(buffer);
            }
            catch (InvalidDataException)
            {
                yield break;
            }

            if (read == 0)
            {
                yield break;
            }

            for (int i = 0; i < read; i++)
            {
                yield return buffer[i];
            }
        }
    }

    /// <summary>Decodes RunLengthDecode data: a length byte below 128 copies that many plus one bytes, above 128 repeats the next byte 257 minus it times, 128 ends.</summary>
    /// <param name="input">The encoded bytes.</param>
    /// <returns>The decoded bytes.</returns>
    private static IEnumerable<byte> RunLength(IEnumerable<byte> input)
    {
        using var source = input.GetEnumerator();
        while (source.MoveNext() && source.Current != 128)
        {
            int length = source.Current;
            if (length < 128)
            {
                for (int i = 0; i <= length && source.MoveNext(); i++)
                {
                    yield return source.Current;
                }
            }
            else if (source.MoveNext())
            {
                byte repeated = source.Current;
                for (int i = 0; i < 257 - length; i++)
                {
                    yield return repeated;
                }
            }
        }
    }

    /// <summary>Decodes LZWDecode data: 9- to 12-bit codes, 256 clears the table, 257 ends; an invalid code ends the output.</summary>
    /// <param name="input">The encoded bytes.</param>
    /// <param name="earlyChange">The stream's EarlyChange parameter: 1 (the default) widens codes one entry early.</param>
    /// <returns>The decoded bytes.</returns>
    private static IEnumerable<byte> Lzw(IEnumerable<byte> input, int earlyChange)
    {
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var length = new int[4096];
        var entry = new byte[4096];
        for (int i = 0; i < 256; i++)
        {
            prefix[i] = -1;
            suffix[i] = (byte)i;
            length[i] = 1;
        }

        int next = 258, width = 9, previous = -1, bits = 0, held = 0;
        foreach (byte b in input)
        {
            held = (held << 8) | b;
            bits += 8;
            while (bits >= width)
            {
                int code = (held >> (bits - width)) & ((1 << width) - 1);
                bits -= width;
                held &= (1 << bits) - 1;
                if (code == 256)
                {
                    (next, width, previous) = (258, 9, -1);
                    continue;
                }

                if (code == 257 || code > next || (previous == -1 && code > 255) || (code == next && previous == -1))
                {
                    yield break;
                }

                // The code's string, or for the code being defined, the previous string plus its own first byte.
                int source = code == next ? previous : code;
                int size = length[source];
                for (int c = source, at = size - 1; c != -1; c = prefix[c], at--)
                {
                    entry[at] = suffix[c];
                }

                if (code == next)
                {
                    entry[size++] = entry[0];
                }

                for (int i = 0; i < size; i++)
                {
                    yield return entry[i];
                }

                if (previous != -1 && next < 4096)
                {
                    prefix[next] = previous;
                    suffix[next] = entry[0];
                    length[next] = length[previous] + 1;
                    next++;
                }

                previous = code;
                if (next + earlyChange >= 1 << width && width < 12)
                {
                    width++;
                }
            }
        }
    }

    /// <summary>Decodes ASCIIHexDecode data: hex digit pairs, whitespace skipped, <c>&gt;</c> ends; an odd last digit is followed by 0.</summary>
    /// <param name="input">The encoded bytes.</param>
    /// <returns>The decoded bytes.</returns>
    private static IEnumerable<byte> AsciiHex(IEnumerable<byte> input)
    {
        int high = -1;
        foreach (byte b in input)
        {
            if (char.IsWhiteSpace((char)b))
            {
                continue;
            }

            int digit = b >= '0' && b <= '9' ? b - '0' : (b | 0x20) >= 'a' && (b | 0x20) <= 'f' ? (b | 0x20) - 'a' + 10 : -1;
            if (digit < 0)
            {
                break;
            }

            if (high < 0)
            {
                high = digit;
            }
            else
            {
                yield return (byte)((high << 4) | digit);
                high = -1;
            }
        }

        if (high >= 0)
        {
            yield return (byte)(high << 4);
        }
    }

    /// <summary>Decodes ASCII85Decode data: groups of five characters to four bytes, <c>z</c> for four zeros, <c>~</c> ends.</summary>
    /// <param name="input">The encoded bytes.</param>
    /// <returns>The decoded bytes.</returns>
    private static IEnumerable<byte> Ascii85(IEnumerable<byte> input)
    {
        var group = new int[5];
        int n = 0;
        foreach (byte b in input)
        {
            if (char.IsWhiteSpace((char)b))
            {
                continue;
            }

            if (b == 'z' && n == 0)
            {
                for (int i = 0; i < 4; i++)
                {
                    yield return 0;
                }

                continue;
            }

            if (b < '!' || b > 'u')
            {
                break;
            }

            group[n++] = b - '!';
            if (n == 5)
            {
                foreach (byte decoded in Group(group, 4))
                {
                    yield return decoded;
                }

                n = 0;
            }
        }

        if (n > 1)
        {
            for (int i = n; i < 5; i++)
            {
                group[i] = 84;
            }

            foreach (byte decoded in Group(group, n - 1))
            {
                yield return decoded;
            }
        }

        // The first count bytes of a five-character group's 32-bit value.
        static IEnumerable<byte> Group(int[] digits, int count)
        {
            uint value = 0;
            foreach (int digit in digits)
            {
                value = unchecked((value * 85) + (uint)digit);
            }

            for (int i = 0; i < count; i++)
            {
                yield return (byte)(value >> (24 - (8 * i)));
            }
        }
    }

    /// <summary>The stream's EarlyChange decode parameter for the filter at <paramref name="index"/>; 1 when absent.</summary>
    /// <param name="streamDictionary">The stream's dictionary.</param>
    /// <param name="index">The filter's place in the chain.</param>
    /// <returns>0 or 1.</returns>
    private static int EarlyChange(DictionaryToken streamDictionary, int index)
    {
        var parameters = streamDictionary.Data.GetValueOrDefault("DecodeParms") ?? streamDictionary.Data.GetValueOrDefault("DP");
        var forFilter = parameters is ArrayToken array ? (index < array.Data.Count ? array.Data[index] : null) : parameters;
        return forFilter is DictionaryToken dictionary && dictionary.Data.GetValueOrDefault("EarlyChange") is NumericToken { Int: 0 } ? 0 : 1;
    }

    /// <summary>A read-only stream over bytes produced one at a time, for the inflater.</summary>
    /// <param name="source">The bytes; its current byte is the stream's position.</param>
    private sealed class EnumeratorStream(IEnumerator<byte> source) : Stream
    {
        private bool ended;

        /// <inheritdoc />
        public override bool CanRead => true;

        /// <inheritdoc />
        public override bool CanSeek => false;

        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc />
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        /// <summary>Copies the next bytes of the source into the buffer.</summary>
        /// <param name="buffer">The destination.</param>
        /// <param name="offset">Where to start writing.</param>
        /// <param name="count">Most bytes to copy.</param>
        /// <returns>The bytes copied; 0 at the end.</returns>
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count && !ended && source.MoveNext())
            {
                buffer[offset + read++] = source.Current;
            }

            ended |= read < count;
            return read;
        }

        /// <inheritdoc />
        public override void Flush()
        {
        }

        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
