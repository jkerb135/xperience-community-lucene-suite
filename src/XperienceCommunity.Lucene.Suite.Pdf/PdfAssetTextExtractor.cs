using System.Text;

using UglyToad.PdfPig;

using XperienceCommunity.Lucene.Suite.Documents;

namespace XperienceCommunity.Lucene.Suite.Pdf;

/// <summary>Reads the words of a PDF file, page by page, with PdfPig. Reads text only: a scanned page without a text layer yields nothing.</summary>
internal sealed class PdfAssetTextExtractor : ISuiteAssetTextExtractor
{
    /// <summary>Whether the extension is <c>.pdf</c>, in any case.</summary>
    /// <param name="extension">The asset's extension with its leading dot.</param>
    /// <returns>True for PDF files.</returns>
    public bool CanExtract(string extension) => string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the PDF's words separated by spaces, its pages by line breaks; stops after the page that takes the text past
    /// <paramref name="maxCharacters"/>. Throws when PdfPig cannot open the file, such as a corrupt or password-protected PDF.
    /// </summary>
    /// <param name="content">The whole PDF file.</param>
    /// <param name="maxCharacters">Most characters the caller keeps.</param>
    /// <param name="cancellationToken">Checked before each page.</param>
    /// <returns>The PDF's text, or an empty string when it has none.</returns>
    public string Extract(Stream content, int maxCharacters, CancellationToken cancellationToken)
    {
        using var document = PdfDocument.Open(content);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.AppendJoin(' ', page.GetWords().Select(word => word.Text));
            if (text.Length > maxCharacters)
            {
                break;
            }
        }

        return text.ToString();
    }
}
