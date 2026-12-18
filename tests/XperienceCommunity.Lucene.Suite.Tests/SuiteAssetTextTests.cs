using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Pdf;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Reading the text of asset files with the PDF extractor, within the byte, character and time limits.</summary>
public sealed class SuiteAssetTextTests
{
    [Fact]
    public async Task APdf_YieldsTheTextOfEveryPage_InOrder_WithoutAWarning()
    {
        var (text, logger) = await Read(Pdf("first page holiday policy", "second page parental leave", "third page pension scheme"));

        Assert.NotNull(text);
        int first = text.IndexOf("holiday", StringComparison.Ordinal);
        int second = text.IndexOf("parental", StringComparison.Ordinal);
        int third = text.IndexOf("pension", StringComparison.Ordinal);
        Assert.True(first >= 0 && first < second && second < third, text);
        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData("corrupt")]
    [InlineData("encrypted")]
    public async Task AnUnreadablePdf_YieldsNoText_AndOneWarningWithoutTheFileContent(string kind)
    {
        byte[] file = kind == "corrupt" ? Encoding.ASCII.GetBytes("%PDF-1.7 confidential salary bands, then garbage") : EncryptedPdf();

        var (text, logger) = await Read(file);

        Assert.Null(text);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("content item 7", entry.Message, StringComparison.Ordinal);
        Assert.Contains("File", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("salary", entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("confidential", entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(logger.Exceptions);
    }

    [Fact]
    public async Task AFileOverTheByteLimit_YieldsNoText_AndOneWarning_WhileOneAtTheLimitIsRead()
    {
        byte[] file = Pdf("benefits handbook");

        var (over, overLogger) = await Read(file, limits => limits.MaxBytes = file.Length - 1);
        var (at, atLogger) = await Read(file, limits => limits.MaxBytes = file.Length);

        Assert.Null(over);
        Assert.Contains($"larger than {file.Length - 1} bytes", Assert.Single(overLogger.Entries).Message, StringComparison.Ordinal);
        Assert.Contains("benefits handbook", at, StringComparison.Ordinal);
        Assert.Empty(atLogger.Entries);
    }

    [Fact]
    public async Task TextOverTheCharacterLimit_IsCutAtTheLimit_WithOneWarning_WhileTextAtTheLimitIsKept()
    {
        byte[] file = Pdf("abcdefghij", "klmnopqrst");
        var (full, _) = await Read(file);
        Assert.NotNull(full);

        var (cut, cutLogger) = await Read(file, limits => limits.MaxCharacters = 12);
        var (kept, keptLogger) = await Read(file, limits => limits.MaxCharacters = full.Length);

        Assert.Equal(full[..12], cut);
        Assert.Contains("cut at 12 characters", Assert.Single(cutLogger.Entries).Message, StringComparison.Ordinal);
        Assert.Equal(full, kept);
        Assert.Empty(keptLogger.Entries);
    }

    // Bug: a few kilobytes of PDF whose content stream inflates hundreds of times over is decoded in full, so a small upload takes the
    // indexing process's memory and time far beyond the byte limit.
    [Theory]
    [InlineData("FlateDecode")]
    [InlineData("ASCIIHexDecode")]
    public async Task APdfThatDecompressesPastTheDecodedLimit_YieldsNoText_AndOneWarning_WhileTheSameFileWithinTheLimitIsRead(string filter)
    {
        byte[] file = InflatingPdf(20_000, filter);

        var (over, overLogger) = await Read(file, limits => limits.MaxDecodedBytes = 100_000);
        var (within, withinLogger) = await Read(file);

        Assert.Null(over);
        Assert.Contains("could not be read", Assert.Single(overLogger.Entries).Message, StringComparison.Ordinal);
        Assert.Contains("AAAAAAAA", within, StringComparison.Ordinal);
        Assert.Empty(withinLogger.Entries);
    }

    // Bug: a stream far past the decoded limit is decoded in full and only then refused, so the memory spike the limit exists to prevent still
    // happens: a Flate stream, or an 8 KB Flate stream that inflates to 8 MB, within the limit, whose RunLength stage then expands to 512 MB.
    [Theory]
    [InlineData("flate", 100_000)]
    [InlineData("flate+runlength", 9 * 1024 * 1024)]
    public void APdfFarPastTheDecodedLimit_IsRefusedWithoutDecodingIt(string kind, long maxDecodedBytes)
    {
        byte[] file = kind == "flate" ? InflatingPdf(500_000) : ChainedPdf(4_000_000);
        var limits = new SuiteAssetTextOptions { MaxDecodedBytes = maxDecodedBytes };

        // PdfPig's one-time setup (its standard font metrics) is done first; then the extraction runs on this thread, so the allocation count
        // is its own.
        new PdfAssetTextExtractor().Extract(new MemoryStream(InflatingPdf(10)), new SuiteAssetTextOptions(), CancellationToken.None);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.ThrowsAny<Exception>(() => new PdfAssetTextExtractor().Extract(new MemoryStream(file), limits, CancellationToken.None));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(file.Length < 64 * 1024, $"{file.Length} bytes");
        Assert.True(allocated < 2 * 1024 * 1024, $"{allocated} bytes allocated");
    }

    // Bug: at the default settings a 23 KB PDF that inflates to 7.8 MB of text operators is read, holding over 600 MB of heap.
    [Fact]
    public async Task ThePublishedReproduction_IsRefusedAtTheDefaultSettings()
    {
        var (text, logger) = await Read(InflatingPdf(200_000));

        Assert.Null(text);
        Assert.Contains("could not be read", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExtractionSlowerThanTheTimeout_YieldsNoText_AndOneWarning()
    {
        var logger = new RecordingLogger<SuiteAssetText>();
        var reader = Reader(logger, [new SlowExtractor()], limits => limits.Timeout = TimeSpan.FromMilliseconds(50));

        string? text = await reader.ReadAsync(() => new MemoryStream([1]), ".pdf", 7, "File", CancellationToken.None);

        Assert.Null(text);
        Assert.Contains("took longer than", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileNoExtractorReads_IsNeverOpened_AndYieldsNoTextWithoutAWarning()
    {
        var logger = new RecordingLogger<SuiteAssetText>();
        bool opened = false;

        string? text = await Reader(logger).ReadAsync(() => { opened = true; return new MemoryStream(); }, ".docx", 7, "File", CancellationToken.None);

        Assert.Null(text);
        Assert.False(opened);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task AMissingFile_YieldsNoText_AndOneWarning()
    {
        var logger = new RecordingLogger<SuiteAssetText>();

        string? text = await Reader(logger).ReadAsync(() => null, ".PDF", 7, "File", CancellationToken.None);

        Assert.Null(text);
        Assert.Contains("not found", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCallersCancellation_IsThrown_NotLogged()
    {
        var logger = new RecordingLogger<SuiteAssetText>();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Reader(logger).ReadAsync(() => new MemoryStream(Pdf("policy")), ".pdf", 7, "File", canceled.Token));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void AddLuceneSuitePdf_CalledTwice_RegistersOnePdfExtractor()
    {
        using var provider = new ServiceCollection().AddLuceneSuitePdf().AddLuceneSuitePdf().BuildServiceProvider();

        var extractor = Assert.Single(provider.GetServices<ISuiteAssetTextExtractor>());
        Assert.True(extractor.CanExtract(".PDF"));
        Assert.False(extractor.CanExtract(".pdfx"));
    }

    /// <summary>Reads a PDF file with the PDF extractor, as field File of content item 7.</summary>
    private static async Task<(string? Text, RecordingLogger<SuiteAssetText> Logger)> Read(byte[] file, Action<SuiteAssetTextOptions>? limits = null)
    {
        var logger = new RecordingLogger<SuiteAssetText>();
        string? text = await Reader(logger, null, limits).ReadAsync(() => new MemoryStream(file), ".pdf", 7, "File", CancellationToken.None);
        return (text, logger);
    }

    /// <summary>A reader over the given extractors (the PDF extractor by default) with the given limits; it never opens files by path.</summary>
    private static SuiteAssetText Reader(RecordingLogger<SuiteAssetText> logger, ISuiteAssetTextExtractor[]? extractors = null, Action<SuiteAssetTextOptions>? limits = null)
    {
        var options = new SuiteSearchOptions();
        limits?.Invoke(options.AssetText);
        return new SuiteAssetText(null, null, extractors ?? [new PdfAssetTextExtractor()], Options.Create(options), logger);
    }

    /// <summary>A PDF with one page per text, written by PdfPig's builder.</summary>
    private static byte[] Pdf(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (string page in pages)
        {
            builder.AddPage(PageSize.A4).AddText(page, 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);
        }

        return builder.Build();
    }

    /// <summary>
    /// A one-page PDF whose content stream repeats one 39-byte text operation <paramref name="repeats"/> times, so it decodes to
    /// 39 × <paramref name="repeats"/> bytes: Flate-compressed (a file of a few kilobytes) or hex-encoded.
    /// </summary>
    private static byte[] InflatingPdf(int repeats, string filter = "FlateDecode")
    {
        var operations = new MemoryStream();
        byte[] operation = Encoding.ASCII.GetBytes("BT /F1 12 Tf 10 10 Td (AAAAAAAA) Tj ET\n");
        for (int i = 0; i < repeats; i++)
        {
            operations.Write(operation);
        }

        byte[] content = filter == "ASCIIHexDecode" ? Encoding.ASCII.GetBytes(Convert.ToHexString(operations.ToArray())) : Zlib(operations.ToArray());
        return OnePage(content, "/" + filter);
    }

    /// <summary>
    /// A one-page PDF of about 8 KB whose content stream is RunLength data, Flate-compressed: <paramref name="runs"/> runs of 128 spaces, so its
    /// first filter inflates to 2 × <paramref name="runs"/> bytes and its second expands those to 128 × <paramref name="runs"/>.
    /// </summary>
    private static byte[] ChainedPdf(int runs)
    {
        byte[] runLength = new byte[(runs * 2) + 1];
        for (int i = 0; i < runs; i++)
        {
            // 257 - 129 = 128 copies of a space.
            runLength[i * 2] = 129;
            runLength[(i * 2) + 1] = (byte)' ';
        }

        runLength[^1] = 128;
        return OnePage(Zlib(runLength), "[/FlateDecode /RunLengthDecode]");
    }

    /// <summary>Zlib-compresses data at the smallest size.</summary>
    private static byte[] Zlib(byte[] data)
    {
        var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return compressed.ToArray();
    }

    /// <summary>A one-page PDF with Helvetica as F1 whose content stream is <paramref name="content"/>, encoded with <paramref name="filter"/>.</summary>
    private static byte[] OnePage(byte[] content, string filter)
    {
        var pdf = new MemoryStream();
        var offsets = new List<long>();
        void Write(string text) => pdf.Write(Encoding.ASCII.GetBytes(text));
        Write("%PDF-1.4\n");
        offsets.Add(pdf.Length);
        Write("1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n");
        offsets.Add(pdf.Length);
        Write("2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n");
        offsets.Add(pdf.Length);
        Write("3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >> endobj\n");
        offsets.Add(pdf.Length);
        Write($"4 0 obj << /Length {content.Length} /Filter {filter} >> stream\n");
        pdf.Write(content);
        Write("\nendstream endobj\n");
        offsets.Add(pdf.Length);
        Write("5 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj\n");
        long xref = pdf.Length;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets)
        {
            Write($"{offset:D10} 00000 n \n");
        }

        Write($"trailer << /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return pdf.ToArray();
    }

    /// <summary>A one-page PDF protected by the standard security handler with a user password, so it cannot be opened without one.</summary>
    private static byte[] EncryptedPdf()
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>",
            "<< /Filter /Standard /V 1 /R 2 /O <" + new string('A', 64) + "> /U <" + new string('B', 64) + "> /P -4 >>",
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append($"{offset:D10} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R /Encrypt 4 0 R /ID [<0123456789ABCDEF0123456789ABCDEF> <0123456789ABCDEF0123456789ABCDEF>] >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    /// <summary>An extractor that takes far longer than any test's timeout and ignores cancellation.</summary>
    private sealed class SlowExtractor : ISuiteAssetTextExtractor
    {
        public bool CanExtract(string extension) => true;

        public string Extract(Stream content, SuiteAssetTextOptions limits, CancellationToken cancellationToken)
        {
            Thread.Sleep(TimeSpan.FromSeconds(2));
            return "late";
        }
    }
}
