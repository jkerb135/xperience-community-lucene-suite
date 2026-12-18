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

        public string Extract(Stream content, int maxCharacters, CancellationToken cancellationToken)
        {
            Thread.Sleep(TimeSpan.FromSeconds(2));
            return "late";
        }
    }
}
