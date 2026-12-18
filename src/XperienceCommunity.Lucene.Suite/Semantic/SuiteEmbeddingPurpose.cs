using Microsoft.Extensions.AI;

namespace XperienceCommunity.Lucene.Suite.Semantic;

/// <summary>
/// Says what the Suite embeds on each call to the host's embedding generator: every call carries <see cref="PropertyName"/> in
/// <see cref="EmbeddingGenerationOptions.AdditionalProperties"/> set to <see cref="Document"/> or <see cref="Query"/>. Models that embed documents
/// and queries differently (with task prefixes) read it to pick the prefix.
/// </summary>
public static class SuiteEmbeddingPurpose
{
    /// <summary>The key of the purpose in <see cref="EmbeddingGenerationOptions.AdditionalProperties"/>.</summary>
    public const string PropertyName = "LuceneSuite.Purpose";

    /// <summary>The text of a document being indexed.</summary>
    public const string Document = "document";

    /// <summary>The text of a visitor's search.</summary>
    public const string Query = "query";

    /// <summary>New generation options carrying <paramref name="purpose"/>, one instance per call so a generator may change them.</summary>
    /// <param name="purpose"><see cref="Document"/> or <see cref="Query"/>.</param>
    /// <returns>The options.</returns>
    internal static EmbeddingGenerationOptions Options(string purpose) => new() { AdditionalProperties = new() { [PropertyName] = purpose } };
}
