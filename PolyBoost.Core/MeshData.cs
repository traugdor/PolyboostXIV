using System.Numerics;

namespace PolyBoost.Core;

public sealed record SubmeshRange(int SubmeshIndex, int Start, int Count);

/// <summary>One drawable mesh of the closest level of detail, unpacked for editing.</summary>
public sealed class MeshData
{
    public required int MeshIndex { get; init; }
    public required VertexElement[] Elements { get; init; }
    public required int[] Strides { get; init; }
    public required byte[][] Streams { get; init; }
    public required int VertexCount { get; init; }

    /// <summary>Set for a mesh known not to be skin, whose open edges are free to curve. Unknown counts as skin.</summary>
    public bool Cloth { get; init; }
    public required int[] Indices { get; init; }
    public required SubmeshRange[] Submeshes { get; init; }

    /// <summary>Local bone slot to model bone. Only used to break ties identically across meshes.</summary>
    public required ushort[] BoneTable { get; init; }

    /// <summary>Shape index to (index slot, replacement vertex).</summary>
    public required Dictionary<int, Dictionary<int, int>> Shapes { get; init; }

    public VertexElement? Find(VertexUsage usage, int usageIndex = 0)
    {
        foreach (var e in Elements)
            if (e.Usage == usage && e.UsageIndex == usageIndex)
                return e;
        return null;
    }

    public ReadOnlySpan<byte> Raw(int vertex, in VertexElement e)
        => Streams[e.Stream].AsSpan(vertex * Strides[e.Stream] + e.Offset, VertexCodec.SizeOf(e.Type));

    public Vector4 Value(int vertex, in VertexElement e) => VertexCodec.Read(Raw(vertex, e), e.Type);

    public Vector3[] Positions()
    {
        var e = Find(VertexUsage.Position) ?? throw new BoostRefusedException("no-position", $"Mesh {MeshIndex} has no positions.");
        var result = new Vector3[VertexCount];
        for (var i = 0; i < VertexCount; i++)
        {
            var v = Value(i, e);
            result[i] = new Vector3(v.X, v.Y, v.Z);
        }
        return result;
    }

    public Vector3[]? Normals()
    {
        if (Find(VertexUsage.Normal) is not { } e)
            return null;
        var result = new Vector3[VertexCount];
        for (var i = 0; i < VertexCount; i++)
        {
            var v = Value(i, e);
            var n = e.Type is VertexType.NByte4 ? new Vector3(v.X, v.Y, v.Z) * (2f / 255f) - Vector3.One : new Vector3(v.X, v.Y, v.Z);
            result[i] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.Zero;
        }
        return result;
    }
}
