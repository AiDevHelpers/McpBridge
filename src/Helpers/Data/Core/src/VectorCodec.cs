using System.Runtime.InteropServices;

namespace AiDevHelpers.Data.Core;

/// <summary>float32 vectors as little-endian BLOB bytes (the platform's layout, which is little-endian on supported targets).</summary>
public static class VectorCodec
{
    public static byte[] ToBytes(float[] vector) => MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();

    public static float[] FromBytes(byte[] blob) => MemoryMarshal.Cast<byte, float>(blob.AsSpan()).ToArray();
}

