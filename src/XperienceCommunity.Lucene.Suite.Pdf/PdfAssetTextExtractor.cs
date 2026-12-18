using System.Text;

using UglyToad.PdfPig;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Pdf;

/// <summary>Reads the words of a PDF file, page by page, with PdfPig. Reads text only: a scanned page without a text layer yields nothing.</summary>
internal sealed class PdfAssetTextExtractor : ISuiteAssetTextExtractor
{
    /// <summary>Whether the extension is <c>.pdf</c>, in any case.</summary>
    /// <param name="extension">The asset's extension with its leading dot.</param>
    /// <returns>True for PDF files.</returns>
    public bool CanExtract(string extension) => string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the PDF's words separated by spaces, its pages by line breaks; stops at the word that takes the text past
    /// <see cref="SuiteAssetTextOptions.MaxCharacters"/>. Throws when PdfPig cannot open the file, such as a corrupt or password-protected PDF, or
    /// when its streams decompress past <see cref="SuiteAssetTextOptions.MaxDecodedBytes"/>.
    /// </summary>
    /// <param name="content">The whole PDF file.</param>
    /// <param name="limits">The character and decompressed-size limits.</param>
    /// <param name="cancellationToken">Checked before each page and each stream PdfPig decodes.</param>
    /// <returns>The PDF's text, or an empty string when it has none.</returns>
    /// <exception cref="InvalidDataException">The PDF decompresses past the limit.</exception>
    public string Extract(Stream content, SuiteAssetTextOptions limits, CancellationToken cancellationToken)
    {
        var filters = new BoundedFilterProvider(limits.MaxDecodedBytes, cancellationToken);
        using var document = PdfDocument.Open(content, new ParsingOptions { FilterProvider = filters });
        return Words(document, limits.MaxCharacters, cancellationToken);
    }

    /// <summary>The document's words, spaces between words and line breaks between pages, up to the word that passes <paramref name="maxCharacters"/>.</summary>
    /// <param name="document">The open PDF.</param>
    /// <param name="maxCharacters">Reading stops once the text is longer.</param>
    /// <param name="cancellationToken">Checked before each page.</param>
    /// <returns>The text.</returns>
    private static string Words(PdfDocument document, int maxCharacters, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            char separator = '\n';
            foreach (var word in page.GetWords())
            {
                if (text.Length > maxCharacters)
                {
                    return text.ToString();
                }

                if (text.Length > 0)
                {
                    text.Append(separator);
                }

                text.Append(word.Text);
                separator = ' ';
            }
        }

        return text.ToString();
    }
}
