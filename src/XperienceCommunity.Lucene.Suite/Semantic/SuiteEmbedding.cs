using System.Buffers.Binary;
using System.Net;
using System.Text.RegularExpressions;

using Microsoft.Extensions.AI;

namespace XperienceCommunity.Lucene.Suite.Semantic;

/// <summary>The stored embedding of a document, written by the document writer when it has an embedding generator.</summary>
public static partial class SuiteEmbedding
{
    /// <summary>
    /// Name of the stored binary field holding a document's embedding, normalized to unit length, as little-endian 32-bit floats. Documents
    /// may not declare a field of this name.
    /// </summary>
    public const string FieldName = "LuceneSuiteEmbedding";

    /// <summary>
    /// Name of the stored field holding the model id of the generator that produced <see cref="FieldName"/>, when the generator reports one.
    /// Documents may not declare a field of this name.
    /// </summary>
    public const string ModelFieldName = "LuceneSuiteEmbeddingModel";

    /// <summary>The model id <paramref name="generator"/> reports in its metadata.</summary>
    /// <param name="generator">The generator, or null for none.</param>
    /// <returns>The id; null when there is no generator or it reports none.</returns>
    internal static string? ModelId(IEmbeddingGenerator<string, Embedding<float>>? generator) =>
        generator?.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId is { Length: > 0 } id ? id : null;

    /// <summary>Encodes <paramref name="vector"/> scaled to unit length, so a dot product of two stored vectors is their cosine similarity.</summary>
    /// <param name="vector">The embedding as the generator returned it.</param>
    /// <returns>The field's bytes; null when the vector is empty, has a non-finite value or has zero length.</returns>
    internal static byte[]? Encode(ReadOnlySpan<float> vector)
    {
        if (Normalized(vector) is not { } unit)
        {
            return null;
        }

        var bytes = new byte[unit.Length * sizeof(float)];
        for (int i = 0; i < unit.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), unit[i]);
        }

        return bytes;
    }

    /// <summary>Decodes a stored embedding.</summary>
    /// <param name="bytes">The field's bytes.</param>
    /// <returns>The unit vector; null when the bytes are not a whole number of floats or are empty.</returns>
    internal static float[]? Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length % sizeof(float) != 0)
        {
            return null;
        }

        var vector = new float[bytes.Length / sizeof(float)];
        for (int i = 0; i < vector.Length; i++)
        {
            vector[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(i * sizeof(float))..]);
        }

        return vector;
    }

    /// <summary>Scales <paramref name="vector"/> to unit length.</summary>
    /// <param name="vector">The embedding.</param>
    /// <returns>A new unit vector; null when the vector is empty, has a non-finite value or has zero length.</returns>
    internal static float[]? Normalized(ReadOnlySpan<float> vector)
    {
        double sum = 0;
        foreach (float value in vector)
        {
            sum += (double)value * value;
        }

        double length = Math.Sqrt(sum);
        if (vector.Length == 0 || length == 0 || !double.IsFinite(length))
        {
            return null;
        }

        var unit = new float[vector.Length];
        for (int i = 0; i < unit.Length; i++)
        {
            unit[i] = (float)(vector[i] / length);
        }

        return unit;
    }

    /// <summary>
    /// The plain text of a semantic field's value, as it is embedded: script and style elements are dropped with their content, every other tag
    /// becomes a space, entities are decoded and whitespace runs become one space.
    /// </summary>
    /// <param name="value">The field's value, plain text or HTML such as a rich text field.</param>
    /// <returns>The text, trimmed; empty when it holds only markup.</returns>
    internal static string PlainText(string value) =>
        Whitespace().Replace(WebUtility.HtmlDecode(Tag().Replace(ScriptOrStyle().Replace(value, " "), " ")), " ").Trim();

    // Non-backtracking: the time is linear in the text, so a large or unclosed element cannot stall indexing.
    [GeneratedRegex(@"<script\b.*?</script\s*>|<style\b.*?</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ScriptOrStyle();

    // A tag starts with a letter, "/", "!" or "?" after "<", so a lone "<" in text ("a < b") is kept.
    [GeneratedRegex(@"<[a-zA-Z/!?][^>]*>", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Whitespace();
}
