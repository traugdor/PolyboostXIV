using System.Numerics;

namespace PolyBoost.Core;

public sealed record BoostOptions
{
    /// <summary>Each round splits every triangle into four. 0 rewrites the file without adding geometry.</summary>
    public int Rounds { get; init; } = 1;

    /// <summary>0 keeps surfaces flat, 1 follows the curve the normals describe.</summary>
    public float Strength { get; init; } = 1f;

    /// <summary>Normals further apart than this at one point are treated as a hard edge.</summary>
    public float CreaseDegrees { get; init; } = 50f;

    /// <summary>
    /// Keeps the open edges of skin (neck, wrists, waist) exactly where they were, so they still meet the next body part.
    /// Cloth edges such as straps and hems curve with the surface.
    /// </summary>
    public bool HoldBorders { get; init; } = true;
}

/// <summary>
/// One round of 1-to-4 subdivision. Existing points never move. Each new point sits at its edge's middle, pushed out along
/// the curve that a PN triangle would give, and every copy of an edge across texture seams and meshes gets the same push,
/// so no cracks can open. All other attributes, texture coordinates included, are the average of the edge's two ends.
/// </summary>
public static class Smoother
{
    private const float MaxPushPerEdgeLength = 0.2f;

    private sealed class EdgeInfo
    {
        public Vector3 PushSum, Middle, Push;
        public int Count, Opposite = -1;
        public bool Interior, Skin;
    }

    public static List<MeshData> Subdivide(IReadOnlyList<MeshData> meshes, BoostOptions options, out float largestPush)
    {
        var positions = meshes.Select(m => m.Positions()).ToArray();
        var nodes = Weld(positions, out var nodePositions);
        var normals = SmoothedNormals(meshes, nodes, nodePositions.Count, options.CreaseDegrees);
        var edges = MeasureEdges(meshes, positions, nodes, normals);

        largestPush = 0;
        foreach (var ((a, b), edge) in edges)
        {
            Vector3 pa = nodePositions[a], pb = nodePositions[b];
            var push = options.HoldBorders && edge.Skin && !edge.Interior ? Vector3.Zero : edge.PushSum / edge.Count * options.Strength;
            var limit = Vector3.Distance(pa, pb) * MaxPushPerEdgeLength;
            if (push.Length() > limit)
                push *= limit / push.Length();
            if (!float.IsFinite(push.X + push.Y + push.Z))
                push = Vector3.Zero;
            edge.Push = push;
            edge.Middle = (pa + pb) * 0.5f + push;
            largestPush = MathF.Max(largestPush, push.Length());
        }

        var result = new List<MeshData>(meshes.Count);
        for (var m = 0; m < meshes.Count; m++)
            result.Add(SplitMesh(meshes[m], positions[m], nodes[m], edges));
        return result;
    }

    /// <summary>Groups vertices that share a position across every mesh.</summary>
    internal static int[][] Weld(Vector3[][] positions, out List<Vector3> nodePositions)
    {
        var lookup = new Dictionary<Vector3, int>();
        var found = new List<Vector3>();
        var nodes = positions.Select(mesh => mesh.Select(p =>
        {
            var key = p + Vector3.Zero; // turns -0 into +0
            if (!lookup.TryGetValue(key, out var node))
            {
                lookup[key] = node = found.Count;
                found.Add(key);
            }
            return node;
        }).ToArray()).ToArray();
        nodePositions = found;
        return nodes;
    }

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    private static Vector3[]?[] SmoothedNormals(IReadOnlyList<MeshData> meshes, int[][] nodes, int nodeCount, float creaseDegrees)
    {
        var raw = meshes.Select(m => m.Normals()).ToArray();
        var result = raw.Select(n => (Vector3[]?)n?.Clone()).ToArray();
        var threshold = MathF.Cos(creaseDegrees * MathF.PI / 180f);
        var members = new List<Vector3>[nodeCount];
        // Only drawn vertices count: shape replacements describe a different surface.
        for (var m = 0; m < meshes.Count; m++)
        {
            if (raw[m] is not { } own)
                continue;
            foreach (var v in meshes[m].Indices.Distinct())
            {
                var list = members[nodes[m][v]] ??= [];
                if (own[v] != Vector3.Zero && !list.Any(n => Vector3.Dot(n, own[v]) > 0.99999f))
                    list.Add(own[v]);
            }
        }
        for (var m = 0; m < meshes.Count; m++)
        {
            if (raw[m] is not { } own)
                continue;
            for (var v = 0; v < own.Length; v++)
            {
                if (members[nodes[m][v]] is not { Count: > 1 } list)
                    continue;
                var sum = Vector3.Zero;
                foreach (var n in list)
                    if (Vector3.Dot(n, own[v]) >= threshold)
                        sum += n;
                if (sum.LengthSquared() > 1e-8f)
                    result[m]![v] = Vector3.Normalize(sum);
            }
        }
        return result;
    }

    private static Dictionary<(int, int), EdgeInfo> MeasureEdges(IReadOnlyList<MeshData> meshes, Vector3[][] positions, int[][] nodes, Vector3[]?[] normals)
    {
        var edges = new Dictionary<(int, int), EdgeInfo>();
        for (var m = 0; m < meshes.Count; m++)
        {
            var indices = meshes[m].Indices;
            for (var t = 0; t < indices.Length; t += 3)
            {
                Vector3 p0 = positions[m][indices[t]], p1 = positions[m][indices[t + 1]], p2 = positions[m][indices[t + 2]];
                var cross = Vector3.Cross(p1 - p0, p2 - p0);
                var face = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.Zero;
                for (var c = 0; c < 3; c++)
                {
                    int a = indices[t + c], b = indices[t + (c + 1) % 3], o = nodes[m][indices[t + (c + 2) % 3]];
                    int na = nodes[m][a], nb = nodes[m][b];
                    if (na == nb)
                        continue;
                    if (!edges.TryGetValue(Key(na, nb), out var edge))
                        edges[Key(na, nb)] = edge = new EdgeInfo();
                    if (o != na && o != nb)
                    {
                        edge.Interior |= edge.Opposite >= 0 && edge.Opposite != o;
                        edge.Opposite = o;
                    }
                    edge.Count++;
                    edge.Skin |= !meshes[m].Cloth;
                    if (normals[m] is { } n)
                        edge.PushSum += Push(positions[m][a], positions[m][b], n[a], n[b]) * Trust(face, n[a], n[b]);
                }
            }
        }
        return edges;
    }

    /// <summary>Offset of a PN triangle's edge curve from the straight middle of the edge.</summary>
    private static Vector3 Push(Vector3 a, Vector3 b, Vector3 na, Vector3 nb)
    {
        var d = b - a;
        return (nb * Vector3.Dot(d, nb) - na * Vector3.Dot(d, na)) / 8f;
    }

    /// <summary>
    /// Fades the curve out where normals lean far from the face. Boxy parts shaded with averaged normals look like that,
    /// and would otherwise balloon.
    /// </summary>
    private static float Trust(Vector3 face, Vector3 na, Vector3 nb)
    {
        var lean = MathF.Min(MathF.Abs(Vector3.Dot(face, na)), MathF.Abs(Vector3.Dot(face, nb)));
        var x = Math.Clamp((lean - 0.5f) / (0.85f - 0.5f), 0f, 1f);
        return x * x * (3 - 2 * x);
    }

    private static MeshData SplitMesh(MeshData mesh, Vector3[] positions, int[] nodes, Dictionary<(int, int), EdgeInfo> edges)
    {
        var added = new List<(int A, int B, Vector3 Position)>();
        var middles = new Dictionary<(int A, int B, Vector3 Push), int>();
        var positionElement = mesh.Find(VertexUsage.Position)!.Value;

        int Middle(int a, int b, int baseA, int baseB)
        {
            if (a == b)
                return a;
            var edge = edges.GetValueOrDefault(Key(nodes[baseA], nodes[baseB]));
            var push = edge?.Push ?? Vector3.Zero;
            var (low, high) = Key(a, b);
            if (middles.TryGetValue((low, high, push), out var index))
                return index;
            var isBase = Key(a, b) == Key(baseA, baseB);
            var position = isBase && edge != null ? edge.Middle : (positions[low] + positions[high]) * 0.5f + push;
            index = mesh.VertexCount + added.Count;
            added.Add((low, high, position));
            return middles[(low, high, push)] = index;
        }

        void Split(int v0, int v1, int v2, int b0, int b1, int b2, Span<int> to)
        {
            int m01 = Middle(v0, v1, b0, b1), m12 = Middle(v1, v2, b1, b2), m20 = Middle(v2, v0, b2, b0);
            to[0] = v0; to[1] = m01; to[2] = m20;
            to[3] = m01; to[4] = v1; to[5] = m12;
            to[6] = m20; to[7] = m12; to[8] = v2;
            to[9] = m01; to[10] = m12; to[11] = m20;
        }

        var source = mesh.Indices;
        var indices = new int[source.Length * 4];
        for (var t = 0; t < source.Length; t += 3)
            Split(source[t], source[t + 1], source[t + 2], source[t], source[t + 1], source[t + 2], indices.AsSpan(t * 4, 12));

        var shapes = new Dictionary<int, Dictionary<int, int>>();
        Span<int> replaced = stackalloc int[12];
        foreach (var (shape, edits) in mesh.Shapes)
        {
            var output = shapes[shape] = [];
            foreach (var t in edits.Keys.Select(slot => slot / 3 * 3).Distinct().Order())
            {
                Split(edits.GetValueOrDefault(t, source[t]), edits.GetValueOrDefault(t + 1, source[t + 1]), edits.GetValueOrDefault(t + 2, source[t + 2]),
                    source[t], source[t + 1], source[t + 2], replaced);
                for (var i = 0; i < 12; i++)
                    if (replaced[i] != indices[t * 4 + i])
                        output[t * 4 + i] = replaced[i];
            }
        }

        var total = mesh.VertexCount + added.Count;
        if (total > ushort.MaxValue)
            throw new BoostRefusedException("vertex-limit", $"Mesh {mesh.MeshIndex} would need {total:N0} vertices; the format allows 65,535.");

        var streams = new byte[mesh.Streams.Length][];
        for (var s = 0; s < streams.Length; s++)
        {
            streams[s] = new byte[total * mesh.Strides[s]];
            mesh.Streams[s].CopyTo(streams[s], 0);
        }
        for (var i = 0; i < added.Count; i++)
        {
            var (a, b, position) = added[i];
            Blend(mesh, a, b, streams, mesh.VertexCount + i);
            VertexCodec.Write(At(streams, mesh, mesh.VertexCount + i, positionElement), positionElement.Type,
                new Vector4(position, mesh.Value(a, positionElement).W));
        }

        return new MeshData
        {
            MeshIndex = mesh.MeshIndex, Cloth = mesh.Cloth, Elements = mesh.Elements, Strides = mesh.Strides, Streams = streams, VertexCount = total,
            Indices = indices, Shapes = shapes, BoneTable = mesh.BoneTable,
            Submeshes = [.. mesh.Submeshes.Select(r => r with { Start = r.Start * 4, Count = r.Count * 4 })],
        };
    }

    private static Span<byte> At(byte[][] streams, MeshData mesh, int vertex, in VertexElement e)
        => streams[e.Stream].AsSpan(vertex * mesh.Strides[e.Stream] + e.Offset, VertexCodec.SizeOf(e.Type));

    private static void Blend(MeshData mesh, int a, int b, byte[][] streams, int target)
    {
        // Start from one end so bytes no attribute describes stay sensible.
        for (var s = 0; s < streams.Length; s++)
            mesh.Streams[s].AsSpan(a * mesh.Strides[s], mesh.Strides[s]).CopyTo(streams[s].AsSpan(target * mesh.Strides[s]));

        foreach (var e in mesh.Elements)
        {
            var to = At(streams, mesh, target, e);
            Vector4 va = mesh.Value(a, e), vb = mesh.Value(b, e);
            switch (e.Usage)
            {
                case VertexUsage.Position or VertexUsage.BlendIndices or VertexUsage.BlendWeights:
                    break;
                case VertexUsage.Normal or VertexUsage.Tangent1 or VertexUsage.Tangent2:
                    VertexCodec.Write(to, e.Type, BlendDirection(va, vb, e.Type is VertexType.NByte4 or VertexType.UByte4));
                    break;
                default:
                    VertexCodec.Write(to, e.Type, (va + vb) * 0.5f);
                    break;
            }
        }
        if (mesh.Find(VertexUsage.BlendWeights) is { } weights && mesh.Find(VertexUsage.BlendIndices) is { } bones)
            BlendBones(mesh, a, b, weights, bones, At(streams, mesh, target, weights), At(streams, mesh, target, bones));
    }

    private static Vector4 BlendDirection(Vector4 a, Vector4 b, bool bytes)
    {
        Vector3 Decode(Vector4 v) => bytes ? new Vector3(v.X, v.Y, v.Z) * (2f / 255f) - Vector3.One : new Vector3(v.X, v.Y, v.Z);
        Vector3 da = Decode(a), db = Decode(b);
        var sum = da + db;
        var length = sum.Length();
        if (length < 1e-4f)
            return a; // opposite directions have no middle
        var wanted = (da.Length() + db.Length()) * 0.5f;
        var middle = sum * (wanted / length);
        return bytes ? new Vector4((middle + Vector3.One) * 127.5f, a.W) : new Vector4(middle, a.W);
    }

    /// <summary>Averages two sets of bone weights and keeps the strongest that fit. Bytes at the same place pair up.</summary>
    private static void BlendBones(MeshData mesh, int a, int b, in VertexElement weights, in VertexElement bones, Span<byte> toWeights, Span<byte> toBones)
    {
        var slots = Math.Min(toWeights.Length, toBones.Length);
        Span<int> bone = stackalloc int[16];
        Span<int> weight = stackalloc int[16];
        var used = 0;
        foreach (var v in (ReadOnlySpan<int>)[a, b])
        {
            ReadOnlySpan<byte> w = mesh.Raw(v, weights), i = mesh.Raw(v, bones);
            for (var s = 0; s < slots; s++)
            {
                if (w[s] == 0)
                    continue;
                var at = bone[..used].IndexOf(i[s]);
                if (at < 0)
                {
                    at = used++;
                    bone[at] = i[s];
                    weight[at] = 0;
                }
                weight[at] += w[s];
            }
        }
        if (used == 0)
            return;

        // Ties are broken by the model's bone, not the mesh's own numbering, so both sides of a seam choose alike.
        int Bone(int local) => local < mesh.BoneTable.Length ? mesh.BoneTable[local] : 0x10000 + local;
        for (var x = 1; x < used; x++)
            for (var y = x; y > 0 && (weight[y] > weight[y - 1] || weight[y] == weight[y - 1] && Bone(bone[y]) < Bone(bone[y - 1])); y--)
            {
                (weight[y], weight[y - 1]) = (weight[y - 1], weight[y]);
                (bone[y], bone[y - 1]) = (bone[y - 1], bone[y]);
            }

        var kept = Math.Min(used, slots);
        var total = 0;
        for (var i = 0; i < kept; i++)
            total += weight[i];
        toWeights.Clear();
        toBones.Clear();
        var assigned = 0;
        for (var i = 0; i < kept; i++)
        {
            var value = (int)MathF.Round(weight[i] * 255f / total);
            toWeights[i] = (byte)value;
            toBones[i] = (byte)bone[i];
            assigned += value;
        }
        toWeights[0] = (byte)(toWeights[0] + 255 - assigned); // the game shows a visible defect unless weights add up exactly
    }
}
