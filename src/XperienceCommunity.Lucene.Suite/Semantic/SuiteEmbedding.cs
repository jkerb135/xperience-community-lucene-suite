using System.Buffers.Binary;

namespace XperienceCommunity.Lucene.Suite.Semantic;

/// <summary>The stored embedding of a document, written by the document writer when it has an embedding generator.</summary>
public static class SuiteEmbedding
{
    /// <summary>
    /// Name of the stored binary field holding a document's embedding, normalized to unit length, as little-endian 32-bit floats. Documents
    /// may not declare a field of this name.
    /// </summary>
    public const string FieldName = "LuceneSuiteEmbedding";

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
}
