using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Reads the text of one kind of content item asset file, such as PDF, for <see cref="SuiteAssetText"/>. Register implementations as
/// singletons of this interface; the first one that accepts an asset's extension reads it.
/// </summary>
public interface ISuiteAssetTextExtractor
{
    /// <summary>Whether this extractor reads files with the extension.</summary>
    /// <param name="extension">The asset's file extension with its leading dot, such as <c>.pdf</c>; compare it case-insensitively.</param>
    /// <returns>True when <see cref="Extract"/> reads such files.</returns>
    bool CanExtract(string extension);

    /// <summary>
    /// Returns the text of a file. May stop reading once the text is longer than <see cref="SuiteAssetTextOptions.MaxCharacters"/>; the caller
    /// cuts it. Throws when the file cannot be read (corrupt, encrypted) or would decompress past
    /// <see cref="SuiteAssetTextOptions.MaxDecodedBytes"/>; the caller logs the failure without its message.
    /// </summary>
    /// <param name="content">The whole file, readable and seekable; the caller disposes it.</param>
    /// <param name="limits">The <c>LuceneSuite:AssetText</c> limits the extractor keeps to.</param>
    /// <param name="cancellationToken">Canceled when the extraction runs out of time; check it between pages or parts.</param>
    /// <returns>The file's text, or an empty string when it has none.</returns>
    string Extract(Stream content, SuiteAssetTextOptions limits, CancellationToken cancellationToken);
}
