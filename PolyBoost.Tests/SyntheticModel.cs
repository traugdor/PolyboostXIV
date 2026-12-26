using System.Numerics;
using System.Text;

namespace PolyBoost.Tests;

/// <summary>Builds a small, complete .mdl: a tube cut by a texture seam and shared between two meshes, plus a far level of detail.</summary>
public static class SyntheticModel
{
    public const int Sides = 12;

    public sealed record Vertex(Vector3 Position, Vector3 Normal, Vector2 Uv, byte[] Weights, byte[] Bones);
    public sealed record Mesh(List<Vertex> Vertices, List<ushort> Indices, (int Start, int Count)[] Submeshes, List<(int Slot, int Vertex)> Shape);

    public static Mesh Tube(float bottom, float top, bool shape, byte lowBone, byte highBone, int rings = 2, int sides = Sides)
    {
        var vertices = new List<Vertex>();
        var indices = new List<ushort>();
        for (var r = 0; r <= rings; r++)
            for (var i = 0; i <= sides; i++) // the last column repeats the first with other texture coordinates
            {
                var angle = MathF.Tau * (i % sides) / sides;
                var n = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                var y = bottom + (top - bottom) * r / rings;
                var high = (byte)(255 * r / rings);
                vertices.Add(new(new Vector3(n.X * 0.25f, y, n.Z * 0.25f), n, new Vector2((float)i / sides, y), [(byte)(255 - high), high, 0, 0, 0, 0, 0, 0], [lowBone, highBone, 0, 0, 0, 0, 0, 0]));
            }
        for (var r = 0; r < rings; r++)
            for (var i = 0; i < sides; i++)
            {
                int a = r * (sides + 1) + i, b = a + 1, c = a + sides + 1, d = c + 1;
                indices.AddRange([(ushort)a, (ushort)c, (ushort)b, (ushort)b, (ushort)c, (ushort)d]);
            }
        var edits = new List<(int, int)>();
        if (shape)
        {
            var original = sides + 3; // a point of the middle ring
            var moved = vertices[original];
            vertices.Add(moved with { Position = moved.Position + moved.Normal * 0.05f });
            for (var s = 0; s < indices.Count; s++)
                if (indices[s] == original)
                    edits.Add((s, vertices.Count - 1));
        }
        var half = indices.Count / 6 * 3;
        return new Mesh(vertices, indices, [(0, half), (half, indices.Count - half)], edits);
    }

    public static byte[] Build(Mesh[] near, Mesh[] far, bool v6 = true, string material = Skin)
    {
        var all = near.Concat(far).ToArray();
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write(new byte[0x44]);
        foreach (var _ in all)
        {
            void E(byte stream, byte offset, byte type, byte usage) { w.Write(stream); w.Write(offset); w.Write(type); w.Write(usage); w.Write(0); }
            E(0, 0, 14, 0); E(0, 8, 17, 1); E(0, 16, 17, 2);
            E(1, 0, 14, 3); E(1, 8, 8, 6); E(1, 12, 8, 7); E(1, 16, 13, 4);
            w.Write((byte)255); w.Write(new byte[7]);
            w.Write(new byte[(17 - 8) * 8]);
        }
        var names = new[] { "j_low", "j_high", material, "shp_test" };
        var offsets = new List<uint>();
        var strings = new MemoryStream();
        foreach (var n in names) { offsets.Add((uint)strings.Position); strings.Write(Encoding.UTF8.GetBytes(n + "\0")); }
        while (strings.Length % 4 != 0) strings.WriteByte(0);
        w.Write((ushort)names.Length); w.Write((ushort)0); w.Write((uint)strings.Length); w.Write(strings.ToArray());

        var shapeMeshes = near.Where(m => m.Shape.Count > 0).ToArray();
        w.Write(1f); w.Write((ushort)all.Length); w.Write((ushort)0); w.Write((ushort)all.Sum(m => m.Submeshes.Length)); w.Write((ushort)1);
        w.Write((ushort)2); w.Write((ushort)2); w.Write((ushort)1); w.Write((ushort)shapeMeshes.Length); w.Write((ushort)shapeMeshes.Sum(m => m.Shape.Count));
        w.Write((byte)(far.Length > 0 ? 2 : 1)); w.Write((byte)0); w.Write((ushort)0); w.Write((byte)0); w.Write((byte)0);
        w.Write(0f); w.Write(0f); w.Write((ushort)0); w.Write((ushort)0); w.Write(new byte[4]); w.Write((ushort)(v6 ? 4 : 0)); w.Write(new byte[10]);

        var lodAt = (int)file.Position;
        w.Write(new byte[180]);

        const int s0 = 24, s1 = 20;
        uint[] Layout(Mesh[] meshes, out uint[] starts)
        {
            uint v = 0, i = 0;
            var vs = new List<uint>(); var ist = new List<uint>();
            foreach (var m in meshes) { vs.Add(v); v += (uint)(m.Vertices.Count * (s0 + s1)); ist.Add(i); i += (uint)((m.Indices.Count + 7) / 8 * 8); }
            starts = [.. ist];
            return [.. vs];
        }
        var submesh = 0;
        var nearV = Layout(near, out var nearI);
        var farV = Layout(far, out var farI);
        for (var k = 0; k < all.Length; k++)
        {
            var m = all[k];
            var isNear = k < near.Length;
            var v = isNear ? nearV[k] : farV[k - near.Length];
            w.Write((ushort)m.Vertices.Count); w.Write((ushort)0); w.Write((uint)m.Indices.Count); w.Write((ushort)0);
            w.Write((ushort)submesh); w.Write((ushort)m.Submeshes.Length); w.Write((ushort)(k % 2)); w.Write(isNear ? nearI[k] : farI[k - near.Length]);
            w.Write(v); w.Write((uint)(v + m.Vertices.Count * s0)); w.Write(0u); w.Write((byte)s0); w.Write((byte)s1); w.Write((byte)0); w.Write((byte)2);
            submesh += m.Submeshes.Length;
        }
        for (var k = 0; k < all.Length; k++)
            foreach (var (start, count) in all[k].Submeshes)
            {
                w.Write((k < near.Length ? nearI[k] : farI[k - near.Length]) + (uint)start); w.Write((uint)count); w.Write(0u); w.Write((ushort)0); w.Write((ushort)2);
            }
        w.Write(offsets[2]);
        w.Write(offsets[0]); w.Write(offsets[1]);
        // Two bone tables that number the same bones differently.
        ushort[][] tables = [[0, 1], [1, 0]];
        if (v6)
        {
            w.Write((ushort)2); w.Write((ushort)2); w.Write((ushort)2); w.Write((ushort)2);
            foreach (var t in tables) foreach (var b in t) w.Write(b);
        }
        else
            foreach (var t in tables) { foreach (var b in t) w.Write(b); w.Write(new byte[124]); w.Write(2u); }

        w.Write(offsets[3]); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)shapeMeshes.Length); w.Write(0u);
        uint value = 0;
        for (var k = 0; k < near.Length; k++)
            if (near[k].Shape.Count > 0) { w.Write(nearI[k]); w.Write((uint)near[k].Shape.Count); w.Write(value); value += (uint)near[k].Shape.Count; }
        foreach (var m in near) foreach (var (slot, vertex) in m.Shape) { w.Write((ushort)slot); w.Write((ushort)vertex); }
        w.Write(4u); w.Write((ushort)0); w.Write((ushort)1);
        var pad = (int)((8 - (file.Position + 1) % 8) % 8);
        w.Write((byte)pad); w.Write(new byte[pad]);
        for (var b = 0; b < 6; b++)
        {
            var size = b is 2 or 3 ? 0f : 1f;
            w.Write(-size); w.Write(-size); w.Write(-size); w.Write(1f); w.Write(size); w.Write(size); w.Write(size); w.Write(1f);
        }

        var metadataEnd = (uint)file.Position;
        var vo = new uint[3]; var io = new uint[3]; var vz = new uint[3]; var iz = new uint[3];
        void Buffers(Mesh[] meshes, int l)
        {
            vo[l] = (uint)file.Position;
            foreach (var m in meshes)
            {
                foreach (var v in m.Vertices)
                {
                    w.Write((Half)v.Position.X); w.Write((Half)v.Position.Y); w.Write((Half)v.Position.Z); w.Write((Half)1f);
                    w.Write(v.Weights); w.Write(v.Bones);
                }
                foreach (var v in m.Vertices)
                {
                    w.Write((Half)v.Normal.X); w.Write((Half)v.Normal.Y); w.Write((Half)v.Normal.Z); w.Write((Half)0f);
                    w.Write([128, 255, 128, 255]); w.Write([255, 0, 255, 255]);
                    w.Write((Half)v.Uv.X); w.Write((Half)v.Uv.Y);
                }
            }
            vz[l] = (uint)file.Position - vo[l];
            io[l] = (uint)file.Position;
            foreach (var m in meshes) { foreach (var i in m.Indices) w.Write(i); w.Write(new byte[((m.Indices.Count + 7) / 8 * 8 - m.Indices.Count) * 2]); }
            iz[l] = (uint)file.Position - io[l];
        }
        Buffers(near, 0);
        if (far.Length > 0) Buffers(far, 1);

        var end = file.Position;
        file.Position = 0;
        w.Write(v6 ? 0x01000006u : 0x01000005u); w.Write((uint)(all.Length * 136)); w.Write(metadataEnd - 0x44 - (uint)(all.Length * 136));
        w.Write((ushort)all.Length); w.Write((ushort)1);
        foreach (var a in new[] { vo, io, vz, iz }) foreach (var x in a) w.Write(x);
        w.Write((byte)(far.Length > 0 ? 2 : 1));
        file.Position = lodAt;
        for (var l = 0; l < 3; l++)
        {
            w.Write((ushort)(l == 0 ? 0 : near.Length)); w.Write((ushort)(l == 0 ? near.Length : l == 1 ? far.Length : 0));
            w.Write(0f); w.Write(0f); w.Write(new byte[16]); w.Write(0u); w.Write(io[l]); w.Write(0u); w.Write(0u);
            w.Write(vz[l]); w.Write(iz[l]); w.Write(vo[l]); w.Write(io[l]);
        }
        file.Position = end;
        return file.ToArray();
    }

    public const string Skin = "/mt_c0201b0001_a.mtrl";

    public static byte[] Default(bool v6 = true, string material = Skin) => Build(
        [Tube(0.9f, 1.1f, true, 0, 1), Tube(1.1f, 1.3f, false, 0, 1)], [Tube(0.9f, 1.3f, false, 0, 1, 1)], v6, material);
}
