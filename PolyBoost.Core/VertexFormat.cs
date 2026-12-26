using System.Buffers.Binary;
using System.Numerics;

namespace PolyBoost.Core;

public enum VertexType : byte
{
    Single1 = 0, Single2 = 1, Single3 = 2, Single4 = 3,
    UByte4 = 5, Short2 = 6, Short4 = 7, NByte4 = 8, NShort2 = 9, NShort4 = 10,
    Half2 = 13, Half4 = 14, UShort2 = 16, UShort4 = 17,
}

public enum VertexUsage : byte
{
    Position = 0, BlendWeights = 1, BlendIndices = 2, Normal = 3, Uv = 4, Tangent2 = 5, Tangent1 = 6, Color = 7,
}

/// <summary>One attribute of a vertex: which stream it lives in, where, and how it is encoded.</summary>
public readonly record struct VertexElement(byte Stream, byte Offset, VertexType Type, VertexUsage Usage, byte UsageIndex);

public static class VertexCodec
{
    public static int SizeOf(VertexType type) => type switch
    {
        VertexType.Single1 or VertexType.UByte4 or VertexType.NByte4 or VertexType.Half2
            or VertexType.Short2 or VertexType.NShort2 or VertexType.UShort2 => 4,
        VertexType.Single2 or VertexType.Half4 or VertexType.Short4 or VertexType.NShort4 or VertexType.UShort4 => 8,
        VertexType.Single3 => 12,
        VertexType.Single4 => 16,
        _ => throw new BoostRefusedException("vertex-type", $"Unknown vertex attribute type {(byte)type}."),
    };

    /// <summary>Raw component values. Integer types are not normalised; NByte4 is returned as 0..255.</summary>
    public static Vector4 Read(ReadOnlySpan<byte> d, VertexType type) => type switch
    {
        VertexType.Single1 => new(F(d, 0), 0, 0, 0),
        VertexType.Single2 => new(F(d, 0), F(d, 4), 0, 0),
        VertexType.Single3 => new(F(d, 0), F(d, 4), F(d, 8), 0),
        VertexType.Single4 => new(F(d, 0), F(d, 4), F(d, 8), F(d, 12)),
        VertexType.UByte4 or VertexType.NByte4 => new(d[0], d[1], d[2], d[3]),
        VertexType.Half2 => new(H(d, 0), H(d, 2), 0, 0),
        VertexType.Half4 => new(H(d, 0), H(d, 2), H(d, 4), H(d, 6)),
        VertexType.Short2 or VertexType.NShort2 => new(S(d, 0), S(d, 2), 0, 0),
        VertexType.Short4 or VertexType.NShort4 => new(S(d, 0), S(d, 2), S(d, 4), S(d, 6)),
        VertexType.UShort2 => new(U(d, 0), U(d, 2), 0, 0),
        VertexType.UShort4 => new(U(d, 0), U(d, 2), U(d, 4), U(d, 6)),
        _ => throw new BoostRefusedException("vertex-type", $"Unknown vertex attribute type {(byte)type}."),
    };

    public static void Write(Span<byte> d, VertexType type, Vector4 v)
    {
        switch (type)
        {
            case VertexType.Single1: F(d, 0, v.X); break;
            case VertexType.Single2: F(d, 0, v.X); F(d, 4, v.Y); break;
            case VertexType.Single3: F(d, 0, v.X); F(d, 4, v.Y); F(d, 8, v.Z); break;
            case VertexType.Single4: F(d, 0, v.X); F(d, 4, v.Y); F(d, 8, v.Z); F(d, 12, v.W); break;
            case VertexType.UByte4 or VertexType.NByte4: for (var i = 0; i < 4; i++) d[i] = (byte)Math.Clamp(MathF.Round(v[i]), 0, 255); break;
            case VertexType.Half2: H(d, 0, v.X); H(d, 2, v.Y); break;
            case VertexType.Half4: for (var i = 0; i < 4; i++) H(d, i * 2, v[i]); break;
            case VertexType.Short2 or VertexType.NShort2: S(d, 0, v.X); S(d, 2, v.Y); break;
            case VertexType.Short4 or VertexType.NShort4: for (var i = 0; i < 4; i++) S(d, i * 2, v[i]); break;
            case VertexType.UShort2: U(d, 0, v.X); U(d, 2, v.Y); break;
            case VertexType.UShort4: for (var i = 0; i < 4; i++) U(d, i * 2, v[i]); break;
            default: throw new BoostRefusedException("vertex-type", $"Unknown vertex attribute type {(byte)type}.");
        }
    }

    private static float F(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadSingleLittleEndian(d[o..]);
    private static float H(ReadOnlySpan<byte> d, int o) => (float)BinaryPrimitives.ReadHalfLittleEndian(d[o..]);
    private static float S(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadInt16LittleEndian(d[o..]);
    private static float U(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadUInt16LittleEndian(d[o..]);
    private static void F(Span<byte> d, int o, float v) => BinaryPrimitives.WriteSingleLittleEndian(d[o..], v);
    private static void H(Span<byte> d, int o, float v) => BinaryPrimitives.WriteHalfLittleEndian(d[o..], (Half)v);
    private static void S(Span<byte> d, int o, float v) => BinaryPrimitives.WriteInt16LittleEndian(d[o..], (short)Math.Clamp(MathF.Round(v), short.MinValue, short.MaxValue));
    private static void U(Span<byte> d, int o, float v) => BinaryPrimitives.WriteUInt16LittleEndian(d[o..], (ushort)Math.Clamp(MathF.Round(v), 0, ushort.MaxValue));
}

/// <summary>The model is valid but uses something this version does not handle, or would exceed a format limit.</summary>
public sealed class BoostRefusedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
