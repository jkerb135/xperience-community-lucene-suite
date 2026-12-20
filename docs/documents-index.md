---
title: Searching PDF documents
parent: Developers
nav_order: 43
---

# Searching PDF documents

Content hub items that hold a PDF in a content item asset field can be found by the words inside the PDF. Your indexing strategy asks `SuiteAssetText` for the file's text and writes it into a searched field. The `XperienceCommunity.Lucene.Suite.Pdf` package reads PDFs; the core package takes no PDF dependency.

## Install

```powershell
dotnet add package XperienceCommunity.Lucene.Suite.Pdf --prerelease
```

Register it after `AddLuceneSuite`, in every application that indexes, which includes the one that hosts the admin:

```csharp
builder.Services.AddLuceneSuite();
builder.Services.AddLuceneSuitePdf();
```

The package reads PDFs with [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0), which has no further dependencies.

## Index a document's text

Give the index a typed document with a field for the text ([Typed documents](typed-documents)), and set the document's URL to the file's asset URL:

```csharp
public sealed class FileDocument : SuiteDocument
{
    [SuiteTextField(Display = true)]
    public string? Title { get; init; }

    [SuiteTextField(Stored = false)]
    public string? Body { get; init; }
}
```

Inject `SuiteAssetText` into the strategy and read the file of the retrieved item:

```csharp
public sealed class DocumentsStrategy(IContentRetriever retriever, SuiteAssetText assetText, ILogger<DocumentsStrategy> logger)
    : DefaultLuceneIndexingStrategy
{
    private readonly SuiteDocumentWriter<FileDocument> writer = new() { Logger = logger };

    public override async Task<Document?> MapToLuceneDocumentOrNull(
        IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventReusableItemModel { ContentTypeName: Policy.CONTENT_TYPE_NAME } reusable)
        {
            return null;
        }

        var policy = (await retriever.RetrieveContentByGuids<Policy>([reusable.ItemGuid],
            new RetrieveContentParameters { LanguageName = reusable.LanguageName, IsForPreview = false, IncludeSecuredItems = true },
            null, RetrievalCacheSettings.CacheDisabled, cancellationToken)).FirstOrDefault();
        if (policy is null)
        {
            return null;
        }

        string? text = await assetText.ReadAsync(policy, nameof(Policy.PolicyFile), policy.PolicyFile, cancellationToken);
        return writer.Write(new FileDocument
        {
            Access = SuiteAccess.Of(policy),
            Title = policy.PolicyTitle,
            Body = text,
            Url = policy.PolicyFile?.Url
        }, item);
    }
}
```

In Kentico Lucene's admin, add the content type under the index's **Reusable content types**. Then add `Body` to the index's searched fields (`LuceneSuite:SearchFields` or the index's [Index settings](index-settings)).

`ReadAsync` returns null when the field is empty or no registered extractor reads the file's extension; the item is still indexed by its other fields. It throws `InvalidOperationException` when the item's content type has no asset field with that name.

## What is read

- The words of every page, in page order: words separated by spaces, pages by line breaks.
- Text only. A scanned PDF whose pages are images has no text to read, so it is indexed without its text. There is no OCR.
- A password-protected or corrupt PDF yields no text.

## Limits

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:AssetText:MaxBytes` | 20 971 520 (20 MB) | at least 1 | Largest file read. A larger file is indexed without its text. |
| `LuceneSuite:AssetText:MaxCharacters` | 200 000 | at least 1 | Most characters of a file's text kept. Longer text is cut there, and reading stops at the word that passes it. |
| `LuceneSuite:AssetText:MaxDecodedBytes` | 3 145 728 (3 MB) | at least 1 | Most bytes one file's compressed parts may decompress to, all together, every filter stage counted. A file that needs more is indexed without its text, before any of it is decompressed. A small PDF can decompress thousands of times over, and PdfPig holds a page at about 80 times its decompressed size: a page of dense text decompressed to 3 MB peaked at 250 MB of memory while it was read. This limit stops the common decompression bombs, but it does not bound the memory one file can take: malformed filter data, large image-row parameters, repeated form objects and large uncompressed streams can still make PdfPig use a gigabyte or more. Index PDFs only from editors you trust, and run the site with memory headroom. A PDF whose streams use a filter that cannot be measured (an image filter on a stream read for text) is indexed without its text. |
| `LuceneSuite:AssetText:Timeout` | 00:00:30 | above zero | Longest time reading one file may take. A slower file is indexed without its text. |

Each file that is missing, too large, unreadable (including over `MaxDecodedBytes`) or too slow, and each text that is cut, logs one warning naming the content item ID, the field and the reason. The warning never holds the file's name or any of its text.

## Where the file is read

`SuiteAssetText` reads the file from Kentico's asset storage on the instance that indexes, at the same location Kentico's own asset handler serves it from, through `CMS.IO`. Every instance that keeps its own copy of the index must be able to read the file:

- With shared storage, such as Azure Blob storage for `~/assets`, every instance reads the same file.
- Without it, Kentico's web farm copies each uploaded asset file to the other instances. An instance that was not running when the file was uploaded may not have it. Its document is then indexed without the text, with a warning saying the file was not found. Rebuild that instance's index once it has the file.

## Secured documents

The index files hold each file's text, up to `MaxCharacters`, in plain form, secured files included; protect `App_Data` and rebuild after an erasure request ([Secured content › The index files hold secured text](secured-content#the-index-files-hold-secured-text)).

Set `Access` from the item's own membership access with `SuiteAccess.Of(item)`, as for pages ([Secured content](secured-content)). A search then shows the document only to members whose roles open the item.

The hit can link straight to the file's asset URL (`ContentItemAsset.Url`). Kentico checks the item's membership access before it serves the asset, with the same role logic as for the item: a visitor who is not signed in gets 401, and a signed-in member without one of the required roles gets 403. A copied link does not open the file for anyone the item does not let in.

## Other file types

Implement `ISuiteAssetTextExtractor` and register it as a singleton of that interface. `CanExtract` receives the extension with its dot (`.docx`). `Extract` receives the whole file as a seekable stream, the `LuceneSuite:AssetText` limits (keep to `MaxCharacters` and `MaxDecodedBytes`) and a token that is canceled when the timeout passes; check the token between pages or parts. Throw when the file cannot be read; the Suite logs the failure without its message. The first registered extractor that accepts an extension reads it.

## In the example

The [intranet example](example-store#intranet-example) indexes staff documents from the Content hub: `Search/DocumentsIndexingStrategy.cs` writes the `HeartwoodDocuments` index with each document's title, summary, PDF text and access. Its search page runs a [federated search](multiple-indexes#federated-search) over the pages and the documents, so a member sees both in one answer, and a link to the documents search's own page, `/search/documents`, when there are more documents than the first page. `hr.admin` finds the grievance procedure by the words "mediation panel", which appear only inside its PDF; `staff` does not.

### Related pages

- [Typed documents](typed-documents)
- [Secured content](secured-content)
- [One index or several](multiple-indexes)
- [Configuration](configuration)
