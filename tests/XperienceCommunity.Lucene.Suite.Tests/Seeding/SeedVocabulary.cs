using System.Globalization;
using System.Text.RegularExpressions;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Index;
using Lucene.Net.Store;

namespace XperienceCommunity.Lucene.Suite.Tests.Seeding;

/// <summary>Searchable titles with their ItemGuids and languages; query texts, their languages and clicked items for the seed generator.</summary>
internal sealed partial class SeedVocabulary
{
    private const int MaxTextLength = 100;

    private static readonly string[] BuiltInTitles =
    [
        "Espresso blend", "Colombia single origin", "Ethiopia Yirgacheffe", "Kenya AA", "Decaf house blend", "Cold brew bags",
        "French press", "Pour over dripper", "Paper filters", "Burr grinder", "Hand grinder", "Espresso machine", "Milk frother",
        "Travel mug", "Ceramic mug", "Tea sampler", "Green tea", "Chai latte mix", "Hot chocolate", "Coffee scale",
        "Barista course", "Latte art guide", "Brewing guide", "Cafe Amsterdam", "Cafe Boston", "Cafe London", "Gift card",
        "Coffee subscription", "Descaling tablets", "Cleaning brush", "Kettle gooseneck", "Moka pot", "Aeropress filters",
        "Oat milk barista", "Caramel syrup", "Vanilla syrup", "Dark roast", "Light roast", "Medium roast", "Store opening hours",
    ];

    private readonly IReadOnlyList<(Guid ItemGuid, string Title, string? Language)> documents;

    /// <summary>The language of each text: that of the first document the text comes from.</summary>
    private readonly Dictionary<string, string?> languages = new(StringComparer.Ordinal);

    /// <summary>Builds the vocabulary of the given documents; titles that normalize to nothing are left out.</summary>
    /// <param name="documents">Each document's ItemGuid, title and content language code name (null when unknown).</param>
    internal SeedVocabulary(IEnumerable<(Guid ItemGuid, string Title, string? Language)> documents)
    {
        this.documents = documents.Select(document => (document.ItemGuid, Normalize(document.Title), document.Language)).Where(document => document.Item2.Length > 0).ToList();
        var texts = new List<string>();
        foreach (var (_, title, language) in this.documents)
        {
            foreach (string text in WordPattern().Matches(title).Select(word => word.Value).Where(word => word.Length >= 4).Prepend(title))
            {
                if (languages.TryAdd(text, language))
                {
                    texts.Add(text);
                }
            }
        }

        Texts = texts;
    }

    /// <summary>Candidate query texts: every title and every word of four or more letters, normalized and distinct.</summary>
    public IReadOnlyList<string> Texts { get; }

    public int DocumentCount => documents.Count;

    /// <summary>The number of documents in a content language, compared ignoring case.</summary>
    /// <param name="language">The language's code name.</param>
    /// <returns>0 when no document is in it.</returns>
    public int DocumentsIn(string language) => documents.Count(document => string.Equals(document.Language, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>The content language of a text of <see cref="Texts"/>: that of the first document whose title holds it.</summary>
    /// <param name="text">A normalized text.</param>
    /// <returns>The language's code name as the index stores it; null for a text of no document, or a document without a language.</returns>
    public string? LanguageOf(string text) => languages.GetValueOrDefault(text);

    /// <summary>Distinct ItemGuids whose title contains <paramref name="text"/> (case-insensitive), in document order.</summary>
    public IReadOnlyList<Guid> Match(string text)
    {
        string needle = Normalize(text);
        return documents.Where(document => needle.Length > 0 && document.Title.Contains(needle, StringComparison.Ordinal)).Select(document => document.ItemGuid).Distinct().ToList();
    }

    /// <summary>A fixed coffee-shop catalogue with deterministic ItemGuids (for databases without an index).</summary>
    public static SeedVocabulary BuiltIn() =>
        new(BuiltInTitles.Select((title, i) => (new Guid(i + 1, 0, 0, new byte[8]), title, (string?)null)));

    /// <summary>
    /// Reads stored titles, ItemGuids and languages from a Kentico Lucene index folder (or one of its generation folders), read-only.
    /// Throws when the folder holds no index, or when no document of the index has a title in <paramref name="titleField"/>.
    /// </summary>
    public static SeedVocabulary FromIndex(string path, string titleField)
    {
        string folder = IndexFolder(path) ?? throw new DirectoryNotFoundException($"No Lucene index found in '{path}' or its i-g* generation folders.");
        using var directory = FSDirectory.Open(folder);
        using var reader = DirectoryReader.Open(directory);
        var liveDocs = MultiFields.GetLiveDocs(reader);
        var documents = new List<(Guid, string, string?)>();
        for (int doc = 0; doc < reader.MaxDoc; doc++)
        {
            if (liveDocs is not null && !liveDocs.Get(doc))
            {
                continue;
            }

            var document = reader.Document(doc);
            if (Guid.TryParse(document.Get(BaseDocumentProperties.ITEM_GUID), out var itemGuid) && document.Get(titleField) is { } title)
            {
                documents.Add((itemGuid, title, document.Get(BaseDocumentProperties.LANGUAGE_NAME)));
            }
        }

        var vocabulary = new SeedVocabulary(documents);
        return vocabulary.DocumentCount > 0
            ? vocabulary
            : throw new InvalidOperationException($"No document of the index in '{folder}' has a title in the stored field '{titleField}'. Build the index first, or set LUCENESUITE_SEED_TITLEFIELD to its title field.");
    }

    /// <summary>Lowercase, single-spaced, trimmed and capped: SQL Server compares case-insensitively and ignores trailing spaces, so texts must not differ only by those.</summary>
    internal static string Normalize(string text)
    {
        string normalized = SpacePattern().Replace(text.ToLower(CultureInfo.InvariantCulture), " ").Trim();
        return normalized.Length <= MaxTextLength ? normalized : normalized[..MaxTextLength].TrimEnd();
    }

    private static string? IndexFolder(string path)
    {
        if (OpenableIndex(path))
        {
            return path;
        }

        return System.IO.Directory.Exists(path)
            ? System.IO.Directory.GetDirectories(path, "i-g*")
                .Where(folder => !folder.EndsWith("_taxonomy", StringComparison.Ordinal))
                .OrderByDescending(folder => Path.GetFileName(folder), StringComparer.Ordinal)
                .FirstOrDefault(OpenableIndex)
            : null;
    }

    private static bool OpenableIndex(string folder)
    {
        if (!System.IO.Directory.Exists(folder))
        {
            return false;
        }

        using var directory = FSDirectory.Open(folder);
        return DirectoryReader.IndexExists(directory);
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacePattern();
}
