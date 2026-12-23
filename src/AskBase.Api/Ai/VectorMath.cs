using System.Numerics.Tensors;
using System.Runtime.InteropServices;

namespace AskBase.Api.Ai;

public static class VectorMath
{
    public static byte[] ToBytes(ReadOnlySpan<float> v)
    {
        var copy = v.ToArray();
        Normalize(copy);
        return MemoryMarshal.AsBytes(copy.AsSpan()).ToArray();
    }

    public static ReadOnlySpan<float> FromBytes(byte[] b) => MemoryMarshal.Cast<byte, float>(b);

    /// <summary>Vectors are stored unit-length, so the dot product is the cosine similarity.</summary>
    public static float Similarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b) =>
        a.Length == b.Length ? TensorPrimitives.Dot(a, b) : 0f;

    public static void Normalize(Span<float> v)
    {
        var n = TensorPrimitives.Norm(v);
        if (n > 0) TensorPrimitives.Divide(v, n, v);
    }
}
