using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace PolyBoost.Core;

public sealed record MaterialInfo(string Version, string Shader, IReadOnlyList<string> Textures, int UvSets, int ColorSets, int DataSetBytes);

public sealed record MeshInfo(int Index, int Vertices, int Triangles, int MaterialIndex, int Submeshes, int BoneTable, int Streams,
    int[] Strides, IReadOnlyList<string> Attributes);

public sealed record LodInfo(int FirstMesh, int MeshCount, float ModelRange, float TextureRange);

public sealed record ModelInfo(string Version, int LodCount, IReadOnlyList<LodInfo> Lods, IReadOnlyList<MeshInfo> Meshes,
    IReadOnlyList<string> Materials, IReadOnlyList<string> Bones, IReadOnlyList<string> Attributes, IReadOnlyList<string> Shapes,
    int Submeshes, int ElementIds, int NeckMorphs, int TerrainShadowMeshes, int Flags1, int Flags2);

/// <summary>Read-only descriptions of game files, for finding out what is in them.</summary>
public static partial class GameFiles
{
    [GeneratedRegex(@"^[a-z0-9_\-]+(/[a-z0-9_\-.]+)+$", RegexOptions.IgnoreCase)]
    private static partial Regex PathShape();

    /// <summary>A plain relative game path: nothing that could climb out of a folder when used as a file name.</summary>
    public static bool IsGamePath(string? path)
        => path is { Length: <= 260 } && PathShape().IsMatch(path) && !path.Split('/').Any(p => p.StartsWith('.') || p.EndsWith('.'));

    public static MaterialInfo Material(byte[] d)
    {
        int U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
        int stringBytes = U16(8), shaderAt = U16(10), textures = d[12], uvSets = d[13], colorSets = d[14];
        var table = 16 + (textures + uvSets + colorSets) * 4;
        var strings = d.AsSpan(table, stringBytes);
        string Text(ReadOnlySpan<byte> s, int at)
        {
            var rest = s[at..];
            var end = rest.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end < 0 ? rest : rest[..end]);
        }
        var names = new List<string>();
        for (var i = 0; i < textures; i++)
            names.Add(Text(strings, U16(16 + i * 4)));
        return new MaterialInfo($"0x{BinaryPrimitives.ReadUInt32LittleEndian(d):X8}", Text(strings, shaderAt), names, uvSets, colorSets, U16(6));
    }

    public static ModelInfo Model(byte[] d)
    {
        int U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
        uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
        float F32(int o) => BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(o));

        const int fileHeader = 0x44, declaration = 136;
        var p = fileHeader + U16(12) * declaration;
        int stringCount = U16(p), stringBytes = checked((int)U32(p + 4)), table = p + 8;
        var names = new Dictionary<uint, string>();
        for (int i = 0, at = 0; i < stringCount; i++)
        {
            var end = d.AsSpan(table + at, stringBytes - at).IndexOf((byte)0);
            names[(uint)at] = Encoding.UTF8.GetString(d, table + at, end);
            at += end + 1;
        }

        var h = table + stringBytes;
        int meshCount = U16(h + 4), attributes = U16(h + 6), submeshes = U16(h + 8), materials = U16(h + 10), bones = U16(h + 12);
        int boneTables = U16(h + 14), shapes = U16(h + 16), elementIds = U16(h + 24), lodCount = d[h + 22];
        var lods = h + 56 + elementIds * 32;
        var meshes = lods + 3 * 60 + ((d[h + 27] & 0x10) != 0 ? 3 * 40 : 0);
        var attributeAt = meshes + meshCount * 36;
        var submeshAt = attributeAt + attributes * 4 + d[h + 26] * 20;
        var materialAt = submeshAt + submeshes * 16 + U16(h + 38) * 12;
        var boneAt = materialAt + materials * 4;
        var tablesAt = boneAt + bones * 4;
        var version = U32(0);
        var shapesAt = tablesAt + (version == 0x01000005 ? boneTables * 132 : boneTables * 4 + U16(h + 44) * 2);

        string[] Names(int at, int count, int stride = 4) =>
            [.. Enumerable.Range(0, count).Select(i => names.GetValueOrDefault(U32(at + i * stride), ""))];
        var attributeNames = Names(attributeAt, attributes);

        var meshList = new List<MeshInfo>();
        for (var m = 0; m < meshCount; m++)
        {
            var o = meshes + m * 36;
            int first = U16(o + 10), count = U16(o + 12);
            uint mask = 0;
            for (var s = first; s < first + count; s++)
                mask |= U32(submeshAt + s * 16 + 8);
            meshList.Add(new MeshInfo(m, U16(o), checked((int)U32(o + 4)) / 3, U16(o + 8), count, U16(o + 14), d[o + 35] & 3,
                [d[o + 32], d[o + 33], d[o + 34]], [.. attributeNames.Where((_, i) => i < 32 && (mask & (1u << i)) != 0)]));
        }

        return new ModelInfo($"0x{version:X8}", lodCount,
            [.. Enumerable.Range(0, Math.Min(lodCount, 3)).Select(l => new LodInfo(U16(lods + l * 60), U16(lods + l * 60 + 2), F32(lods + l * 60 + 4), F32(lods + l * 60 + 8)))],
            meshList, Names(materialAt, materials), Names(boneAt, bones), attributeNames, Names(shapesAt, shapes, 16),
            submeshes, elementIds, d[h + 43], d[h + 26], d[h + 23], d[h + 27]);
    }

    /// <summary>The material folder number an item variant uses, from a gear set's .imc file.</summary>
    /// <param name="slot">0 head, 1 body, 2 hands, 3 legs, 4 feet.</param>
    public static int ImcMaterialId(byte[] imc, int variant, int slot)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(imc), mask = BinaryPrimitives.ReadUInt16LittleEndian(imc.AsSpan(2));
        var parts = System.Numerics.BitOperations.PopCount((uint)mask);
        if (slot >= parts || variant < 0 || variant > count)
            return 0;
        return imc[4 + (variant * parts + slot) * 6];
    }

    /// <summary>Turns the material name a gear model stores into a game path. Other names are returned unchanged.</summary>
    public static string MaterialPath(string name, int set, int materialId)
        => name.StartsWith('/') && name.Contains($"e{set:D4}_")
            ? $"chara/equipment/e{set:D4}/material/v{Math.Max(materialId, 1):D4}{name}"
            : name;
}
