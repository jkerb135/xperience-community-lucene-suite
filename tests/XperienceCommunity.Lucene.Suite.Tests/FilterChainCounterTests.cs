using System.IO.Compression;
using System.Text;

using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

using XperienceCommunity.Lucene.Suite.Pdf;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The measured size of a PDF stream's filter chain is what PdfPig decodes from it, every stage counted.</summary>
public sealed class FilterChainCounterTests
{
    private static readonly DictionaryToken NoParameters = new(new Dictionary<NameToken, IToken>());

    public static TheoryData<string, string[], byte[]> Streams => new()
    {
        { "flate", ["FlateDecode"], Zlib(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("BT (holiday policy) Tj ET\n", 500)))) },
        // "abc", then 4 copies of x, then the end marker.
        { "runlength", ["RunLengthDecode"], [2, (byte)'a', (byte)'b', (byte)'c', 253, (byte)'x', 128] },
        // The LZW example of the PDF specification: 45 45 45 45 45 65 45 45 45 66.
        { "lzw", ["LZWDecode"], [0x80, 0x0B, 0x60, 0x50, 0x22, 0x0C, 0x0C, 0x85, 0x01] },
        // Long enough for the codes to widen from 9 to 10 bits.
        { "lzw-wide", ["LZWDecode"], LiteralLzw([.. Enumerable.Range(0, 1000).Select(i => (byte)(i * 7))]) },
        { "asciihex", ["ASCIIHexDecode"], Encoding.ASCII.GetBytes("48 65 6C6C6F2>") },
        { "ascii85", ["ASCII85Decode"], Encoding.ASCII.GetBytes("87cURD]i,\"Ebo80~>") },
        // Two full groups, then a partial group of four characters.
        { "ascii85-partial", ["ASCII85Decode"], Encoding.ASCII.GetBytes("87cURD]i,\"Ebo8~>") },
        { "asciihex+flate", ["ASCIIHexDecode", "FlateDecode"], Encoding.ASCII.GetBytes(Convert.ToHexString(Zlib(Encoding.ASCII.GetBytes("pension scheme"))) + ">") },
    };

    // Bug: the counter undercounts a filter (or a chain's intermediate stage), so a stream decodes past the limit the count allowed.
    [Theory]
    [MemberData(nameof(Streams))]
    public void Count_IsEveryStagePdfPigDecodes(string label, string[] names, byte[] data)
    {
        var filters = DefaultFilterProvider.Instance.GetNamedFilters([.. names.Select(NameToken.Create)]);
        long expected = 0;
        Memory<byte> stage = data;
        for (int i = 0; i < filters.Count; i++)
        {
            stage = filters[i].Decode(stage, NoParameters, DefaultFilterProvider.Instance, i);
            expected += stage.Length;
        }

        Assert.True(expected > 0, label);
        Assert.Equal(expected, FilterChainCounter.Count(filters, data, NoParameters, long.MaxValue));
    }

    // Bug: counting stops late, or a filter the counter cannot measure (an image filter) is let through unmeasured.
    [Fact]
    public void Count_StopsJustPastTheLimit_AndRefusesAnUnmeasuredFilter()
    {
        var runLength = DefaultFilterProvider.Instance.GetNamedFilters([NameToken.Create("RunLengthDecode")]);
        var dct = DefaultFilterProvider.Instance.GetNamedFilters([NameToken.Create("DCTDecode")]);

        Assert.Equal(11, FilterChainCounter.Count(runLength, new byte[] { 129, (byte)' ', 129, (byte)' ', 128 }, NoParameters, 10));
        Assert.Throws<InvalidDataException>(() => FilterChainCounter.Count(dct, new byte[] { 0xFF, 0xD8 }, NoParameters, 10));
    }

    /// <summary>
    /// LZW data that codes each byte as its own literal, ending with the end code: as a decoder adds a table entry for every code after the
    /// first, codes widen from 9 bits once the table reaches 511 entries (EarlyChange 1).
    /// </summary>
    private static byte[] LiteralLzw(byte[] data)
    {
        var output = new List<byte>();
        int width = 9, next = 258, held = 0, bits = 0;
        void Emit(int code)
        {
            held = (held << width) | code;
            bits += width;
            while (bits >= 8)
            {
                output.Add((byte)(held >> (bits - 8)));
                bits -= 8;
                held &= (1 << bits) - 1;
            }
        }

        for (int i = 0; i < data.Length; i++)
        {
            Emit(data[i]);
            if (i > 0)
            {
                next++;
            }

            if (next + 1 >= 1 << width && width < 12)
            {
                width++;
            }
        }

        Emit(257);
        if (bits > 0)
        {
            output.Add((byte)(held << (8 - bits)));
        }

        return [.. output];
    }

    /// <summary>Zlib-compresses data.</summary>
    private static byte[] Zlib(byte[] data)
    {
        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return compressed.ToArray();
    }
}
