using CMS.ContentEngine;
using CMS.ContentEngine.Internal;
using CMS.IO;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

using Stream = System.IO.Stream;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Reads the text of a content item's asset file (such as a PDF in the Content hub) for an indexing strategy, through the registered
/// <see cref="ISuiteAssetTextExtractor"/>s and within the <c>LuceneSuite:AssetText</c> limits. A file that fails or exceeds the byte or time
/// limit yields no text; one over the character limit is cut. Either way one warning is logged per call, naming the item, field and reason,
/// never the file's content. Registered by AddLuceneSuite.
/// </summary>
public sealed class SuiteAssetText
{
    private readonly IContentItemAssetFieldsProvider? assetFields;
    private readonly IContentItemAssetPathProvider? assetPaths;
    private readonly ISuiteAssetTextExtractor[] extractors;
    private readonly IOptions<SuiteSearchOptions> options;
    private readonly ILogger<SuiteAssetText> logger;

    /// <summary>Creates the reader.</summary>
    /// <param name="assetFields">Finds the asset field of a content type; null where files are never opened by path (tests).</param>
    /// <param name="assetPaths">Locates an asset's file in Kentico's storage; null where files are never opened by path (tests).</param>
    /// <param name="extractors">The registered extractors, in registration order.</param>
    /// <param name="options">Supplies the <c>LuceneSuite:AssetText</c> limits.</param>
    /// <param name="logger">Receives one warning per file that fails or exceeds a limit.</param>
    internal SuiteAssetText(
        IContentItemAssetFieldsProvider? assetFields,
        IContentItemAssetPathProvider? assetPaths,
        IEnumerable<ISuiteAssetTextExtractor> extractors,
        IOptions<SuiteSearchOptions> options,
        ILogger<SuiteAssetText> logger)
    {
        this.assetFields = assetFields;
        this.assetPaths = assetPaths;
        this.extractors = [.. extractors];
        this.options = options;
        this.logger = logger;
    }

    /// <summary>
    /// Returns the text of a content item's asset file, read from Kentico's asset storage on this instance. Returns null, without a warning,
    /// when the item has no file in the field or no extractor reads its extension; returns null with one warning when the file is missing,
    /// larger than <c>MaxBytes</c>, unreadable or slower than <c>Timeout</c>.
    /// </summary>
    /// <param name="item">The content item that holds the asset, such as a retrieved generated content type class.</param>
    /// <param name="fieldName">Code name of the item's asset field.</param>
    /// <param name="asset">The field's value on <paramref name="item"/>, or null when the field is empty.</param>
    /// <param name="cancellationToken">Cancels the read; the cancellation is thrown, not logged.</param>
    /// <returns>The file's text, cut at <c>MaxCharacters</c>; or null.</returns>
    /// <exception cref="InvalidOperationException">The item's content type has no asset field named <paramref name="fieldName"/>.</exception>
    public Task<string?> ReadAsync(IContentItemFieldsSource item, string fieldName, ContentItemAsset? asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        if (asset?.Metadata is not { } metadata)
        {
            return Task.FromResult<string?>(null);
        }

        var system = item.SystemFields;
        var field = assetFields!.GetAssetFields(system.ContentItemContentTypeID)
            .FirstOrDefault(f => f.Name.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"The content type of content item {system.ContentItemID} has no asset field '{fieldName}'.");

        // The same location Kentico's own asset handler serves the file from; CMS.IO maps it to the configured storage provider.
        string path = assetPaths!.GetFileLocation(metadata, system.ContentItemGUID, field.Guid);
        return ReadAsync(() => StorageHelper.GetFileInfo(path) is { Exists: true } file ? file.OpenRead() : null, Extension(metadata), system.ContentItemID, fieldName, cancellationToken);
    }

    /// <summary>
    /// Returns the text of an asset file opened by <paramref name="open"/>, applying the limits and logging as
    /// <see cref="ReadAsync(IContentItemFieldsSource, string, ContentItemAsset?, CancellationToken)"/> does.
    /// </summary>
    /// <param name="open">Opens the file; returns null when it does not exist. Called only when an extractor reads the extension.</param>
    /// <param name="extension">The file's extension with its leading dot.</param>
    /// <param name="itemId">The content item's ID, for the warning.</param>
    /// <param name="fieldName">The asset field's code name, for the warning.</param>
    /// <param name="cancellationToken">Cancels the read; the cancellation is thrown, not logged.</param>
    /// <returns>The file's text, cut at <c>MaxCharacters</c>; or null.</returns>
    internal async Task<string?> ReadAsync(Func<Stream?> open, string extension, int itemId, string fieldName, CancellationToken cancellationToken)
    {
        var extractor = extractors.FirstOrDefault(e => e.CanExtract(extension));
        if (extractor is null)
        {
            return null;
        }

        var limits = options.Value.AssetText;
        try
        {
            using var content = await ReadBoundedAsync(open, limits.MaxBytes, cancellationToken);
            if (content is null)
            {
                Warn(null, itemId, fieldName, extension, "the file was not found");
                return null;
            }

            if (content.Length > limits.MaxBytes)
            {
                Warn(null, itemId, fieldName, extension, $"the file is larger than {limits.MaxBytes} bytes");
                return null;
            }

            // The extractor checks the token between pages; WaitAsync stops waiting for one that does not return in time.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(limits.Timeout);
            string text = await Task.Run(() => extractor.Extract(content, limits.MaxCharacters, timeout.Token), timeout.Token)
                .WaitAsync(limits.Timeout, cancellationToken);
            if (text.Length > limits.MaxCharacters)
            {
                Warn(null, itemId, fieldName, extension, $"its text was cut at {limits.MaxCharacters} characters");
                return text[..limits.MaxCharacters];
            }

            return text;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            bool timedOut = exception is TimeoutException or OperationCanceledException;
            Warn(timedOut ? null : exception, itemId, fieldName, extension, timedOut ? $"reading it took longer than {limits.Timeout}" : "it could not be read");
            return null;
        }
    }

    /// <summary>Copies at most <paramref name="maxBytes"/> + 1 bytes of the file into memory, so an oversized file is detected without reading it all.</summary>
    /// <param name="open">Opens the file; returns null when it does not exist.</param>
    /// <param name="maxBytes">The byte limit.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <returns>The copy, positioned at its start; or null when the file does not exist.</returns>
    private static async Task<MemoryStream?> ReadBoundedAsync(Func<Stream?> open, long maxBytes, CancellationToken cancellationToken)
    {
        using var source = open();
        if (source is null)
        {
            return null;
        }

        var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while (copy.Length <= maxBytes && (read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maxBytes + 1 - copy.Length)), cancellationToken)) > 0)
        {
            copy.Write(buffer, 0, read);
        }

        copy.Position = 0;
        return copy;
    }

    /// <summary>The asset's extension with its leading dot, from its metadata or else its file name.</summary>
    /// <param name="metadata">The asset's metadata.</param>
    private static string Extension(ContentItemAssetBaseMetadata metadata) =>
        string.IsNullOrWhiteSpace(metadata.Extension) ? System.IO.Path.GetExtension(metadata.Name ?? string.Empty) : metadata.Extension;

    /// <summary>Logs that an item's asset was indexed without (all of) its text; never the file's name or content.</summary>
    /// <param name="exception">The failure, logged by type only; or null.</param>
    /// <param name="itemId">The content item's ID.</param>
    /// <param name="fieldName">The asset field's code name.</param>
    /// <param name="extension">The file's extension.</param>
    /// <param name="reason">Why, without file content.</param>
    private void Warn(Exception? exception, int itemId, string fieldName, string extension, string reason) =>
        logger.LogWithoutText(LogLevel.Warning, exception, "Indexed the {Extension} asset in field {FieldName} of content item {ContentItemId} without its full text: {Reason}.", extension, fieldName, itemId, reason);
}
