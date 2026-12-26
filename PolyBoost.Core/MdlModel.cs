using System.Buffers.Binary;
using System.Numerics;

namespace PolyBoost.Core;

/// <summary>
/// Reads and writes the game's .mdl container. Everything that does not depend on geometry size is carried over byte for
/// byte; only the closest level of detail and the tables that describe it are rebuilt.
/// </summary>
public sealed class MdlModel
{
    private const int FileHeaderSize = 0x44, DeclarationSize = 17 * 8, ModelHeaderSize = 56;
    private const int LodSize = 60, MeshSize = 36, SubmeshSize = 16, ShapeSize = 16, ShapeMeshSize = 12, ShapeValueSize = 4;
    private const int BoxSize = 32;
    private const uint V5 = 0x01000005, V6 = 0x01000006;

    private readonly record struct ShapeRecord(uint NameOffset, ushort[] Start, ushort[] Count);
    private readonly record struct ShapeMeshRecord(uint IndexOffset, (ushort Slot, ushort Vertex)[] Values);

    private readonly byte[] _d;
    private readonly int _modelHeader, _lods, _meshes, _submeshes, _shapes, _afterShapes, _paddingAt, _boxes, _metadataEnd;
    private readonly ShapeRecord[] _shapeRecords;
    private readonly ShapeMeshRecord[] _shapeMeshes;
    private readonly int _firstMesh, _lodMeshCount;

    public uint Version { get; }
    public int LodCount { get; }
    public int BoneCount { get; }
    public int MeshCount { get; }
    public int ShapeCount => _shapeRecords.Length;

    /// <summary>Drawable meshes of the closest level of detail. Positions are always full floats.</summary>
    public List<MeshData> Meshes { get; } = [];

    public MdlModel(byte[] data)
    {
        _d = data;
        if (data.Length < FileHeaderSize + ModelHeaderSize)
            throw new InvalidDataException("File is too short to be a model.");
        Version = U32(0);
        if (Version is not (V5 or V6))
            throw new BoostRefusedException("version", $"Unsupported model version 0x{Version:X8}.");
        int declarations = U16(12);
        LodCount = data[64];
        if (LodCount is < 1 or > 3)
            throw new BoostRefusedException("lod-count", $"Unexpected level-of-detail count {LodCount}.");
        _metadataEnd = checked((int)(FileHeaderSize + U32(4) + U32(8)));

        var p = FileHeaderSize + declarations * DeclarationSize;
        p += 8 + checked((int)U32(p + 4));
        _modelHeader = p;
        MeshCount = U16(p + 4);
        int attributes = U16(p + 6), submeshes = U16(p + 8), materials = U16(p + 10), boneTables = U16(p + 14);
        BoneCount = U16(p + 12);
        int shapes = U16(p + 16), shapeMeshes = U16(p + 18), shapeValues = U16(p + 20), elementIds = U16(p + 24);
        int neckMorphs = data[p + 43], boneTableTotal = U16(p + 44), patch72 = U16(p + 48);
        if (declarations != MeshCount)
            throw new BoostRefusedException("declarations", "Vertex declarations do not match the meshes.");
        if (data[p + 26] != 0 || U16(p + 38) != 0)
            throw new BoostRefusedException("terrain-shadow", "Model has terrain shadow meshes.");
        if ((data[p + 27] & 0x10) != 0)
            throw new BoostRefusedException("extra-lod", "Model has extra levels of detail.");

        _lods = p + ModelHeaderSize + elementIds * 32;
        _meshes = _lods + 3 * LodSize;
        _submeshes = _meshes + MeshCount * MeshSize + attributes * 4;
        var boneTablesAt = _submeshes + submeshes * SubmeshSize + materials * 4 + BoneCount * 4;
        _shapes = boneTablesAt + (Version is V5 ? boneTables * 132 : boneTables * 4 + boneTableTotal * 2);
        var shapeMeshesAt = _shapes + shapes * ShapeSize;
        var shapeValuesAt = shapeMeshesAt + shapeMeshes * ShapeMeshSize;
        _afterShapes = shapeValuesAt + shapeValues * ShapeValueSize;
        _paddingAt = _afterShapes + 4 + checked((int)U32(_afterShapes)) + neckMorphs * 32 + patch72 * 16;
        _boxes = _paddingAt + 1 + data[_paddingAt];
        if (_boxes + (4 + BoneCount) * BoxSize > _metadataEnd || _metadataEnd > data.Length)
            throw new BoostRefusedException("layout", "Model tables are not where the format says they are.");

        _shapeRecords = new ShapeRecord[shapes];
        for (var i = 0; i < shapes; i++)
        {
            var o = _shapes + i * ShapeSize;
            _shapeRecords[i] = new ShapeRecord(U32(o), [U16(o + 4), U16(o + 6), U16(o + 8)], [U16(o + 10), U16(o + 12), U16(o + 14)]);
        }
        _shapeMeshes = new ShapeMeshRecord[shapeMeshes];
        for (var i = 0; i < shapeMeshes; i++)
        {
            var o = shapeMeshesAt + i * ShapeMeshSize;
            int count = checked((int)U32(o + 4)), start = checked((int)U32(o + 8));
            if (start + count > shapeValues)
                throw new BoostRefusedException("layout", "Shape values run past their table.");
            var values = new (ushort, ushort)[count];
            for (var j = 0; j < count; j++)
                values[j] = (U16(shapeValuesAt + (start + j) * 4), U16(shapeValuesAt + (start + j) * 4 + 2));
            _shapeMeshes[i] = new ShapeMeshRecord(U32(o), values);
        }

        _firstMesh = U16(_lods);
        _lodMeshCount = U16(_lods + 2);
        for (var l = 0; l < 3; l++)
        {
            var o = _lods + l * LodSize;
            if (U16(o + 14) != 0 || U16(o + 18) != 0 || U16(o + 22) != 0 || U16(o + 26) != 0)
                throw new BoostRefusedException("special-meshes", "Model has water, shadow or fog meshes.");
            if (U32(o + 28) != 0)
                throw new BoostRefusedException("edge-geometry", "Model has edge geometry.");
            if (l > 0 && l < LodCount && U16(o + 2) > 0 && U16(o) < _firstMesh + _lodMeshCount)
                throw new BoostRefusedException("shared-lod", "Levels of detail share meshes.");
        }
        if (_lodMeshCount == 0 || _firstMesh + _lodMeshCount > MeshCount)
            throw new BoostRefusedException("empty", "Closest level of detail has no meshes.");

        for (var m = 0; m < _lodMeshCount; m++)
            Meshes.Add(ReadMesh(_firstMesh + m, boneTablesAt, boneTables));
    }

    /// <summary>Skin uses a body material, named like /mt_c0201b0001_a.mtrl.</summary>
    private bool IsCloth(int material)
    {
        var declarations = U16(12);
        var strings = FileHeaderSize + declarations * DeclarationSize + 8;
        var stringBytes = checked((int)U32(strings - 4));
        if (material >= U16(_modelHeader + 10))
            return false;
        var offset = checked((int)U32(_submeshes + U16(_modelHeader + 8) * SubmeshSize + material * 4));
        if (offset >= stringBytes || strings + stringBytes > _d.Length)
            return false;
        var text = _d.AsSpan(strings + offset, stringBytes - offset);
        var end = text.IndexOf((byte)0);
        if (end <= 0)
            return false;
        var name = System.Text.Encoding.UTF8.GetString(text[..end]);
        return !System.Text.RegularExpressions.Regex.IsMatch(name, @"mt_c\d{4}b\d{4}_");
    }

    private MeshData ReadMesh(int index, int boneTablesAt, int boneTableCount)
    {
        var o = _meshes + index * MeshSize;
        int vertexCount = U16(o), indexCount = checked((int)U32(o + 4)), firstSubmesh = U16(o + 10), submeshCount = U16(o + 12), table = U16(o + 14);
        var startIndex = checked((int)U32(o + 16));
        int streamCount = _d[o + 35] & 3; // the upper bits hold flags, which the writer carries over
        if (indexCount % 3 != 0)
            throw new BoostRefusedException("index-count", $"Mesh {index} is not a triangle list.");
        if (streamCount is < 1 or > 3)
            throw new BoostRefusedException("streams", $"Mesh {index} has {streamCount} vertex streams.");

        var elements = new List<VertexElement>();
        for (var i = 0; i < 17; i++)
        {
            var e = FileHeaderSize + index * DeclarationSize + i * 8;
            if (_d[e] == 255)
                break;
            var element = new VertexElement(_d[e], _d[e + 1], (VertexType)_d[e + 2], (VertexUsage)_d[e + 3], _d[e + 4]);
            VertexCodec.SizeOf(element.Type);
            if (element.Stream >= streamCount)
                throw new BoostRefusedException("streams", $"Mesh {index} declares an attribute in a missing stream.");
            elements.Add(element);
        }

        var vertexBase = checked((int)U32(16));
        var indexBase = checked((int)U32(28));
        var strides = new int[streamCount];
        var streams = new byte[streamCount][];
        for (var s = 0; s < streamCount; s++)
        {
            strides[s] = _d[o + 32 + s];
            var at = checked(vertexBase + (int)U32(o + 20 + s * 4));
            streams[s] = _d.AsSpan(at, vertexCount * strides[s]).ToArray();
        }
        foreach (var e in elements)
            if (e.Offset + VertexCodec.SizeOf(e.Type) > strides[e.Stream])
                throw new BoostRefusedException("streams", $"Mesh {index} declares an attribute past its stride.");

        var indices = new int[indexCount];
        for (var i = 0; i < indexCount; i++)
        {
            indices[i] = U16(indexBase + (startIndex + i) * 2);
            if (indices[i] >= vertexCount)
                throw new BoostRefusedException("index-range", $"Mesh {index} points at a missing vertex.");
        }

        var ranges = new SubmeshRange[submeshCount];
        for (var i = 0; i < submeshCount; i++)
        {
            var so = _submeshes + (firstSubmesh + i) * SubmeshSize;
            int start = checked((int)U32(so)) - startIndex, count = checked((int)U32(so + 4));
            if (count == 0)
                start = Math.Clamp(start - start % 3, 0, indexCount);
            if (start < 0 || start % 3 != 0 || count % 3 != 0 || start + count > indexCount)
                throw new BoostRefusedException("submesh-range", $"Submesh {i} of mesh {index} does not line up with its mesh.");
            ranges[i] = new SubmeshRange(firstSubmesh + i, start, count);
        }

        var shapes = new Dictionary<int, Dictionary<int, int>>();
        for (var s = 0; s < _shapeRecords.Length; s++)
        {
            var r = _shapeRecords[s];
            for (var i = 0; i < r.Count[0]; i++)
            {
                var record = _shapeMeshes[r.Start[0] + i];
                foreach (var (slot, vertex) in record.Values)
                {
                    var relative = (long)record.IndexOffset + slot - startIndex;
                    if (relative < 0 || relative >= indexCount)
                        continue;
                    if (vertex >= vertexCount)
                        throw new BoostRefusedException("shape-range", $"A shape of mesh {index} points at a missing vertex.");
                    if (!shapes.TryGetValue(s, out var edits))
                        shapes[s] = edits = [];
                    edits[(int)relative] = vertex;
                }
            }
        }

        var bones = ReadBoneTable(table, boneTablesAt, boneTableCount);
        return UpgradePositions(new MeshData
        {
            Cloth = IsCloth(U16(o + 8)),
            MeshIndex = index, Elements = [.. elements], Strides = strides, Streams = streams, VertexCount = vertexCount,
            Indices = indices, Submeshes = ranges, Shapes = shapes, BoneTable = bones,
        });
    }

    private ushort[] ReadBoneTable(int table, int at, int count)
    {
        if (table >= count)
            return [];
        int start, size;
        if (Version is V5)
        {
            start = at + table * 132;
            size = Math.Min(64, checked((int)U32(start + 128)));
        }
        else
        {
            start = at + table * 4 + U16(at + table * 4) * 4;
            size = U16(at + table * 4 + 2);
        }
        var bones = new ushort[size];
        for (var i = 0; i < size; i++)
            bones[i] = U16(start + i * 2);
        return bones;
    }

    /// <summary>
    /// Half floats step by about a millimetre at chest height, which is coarser than the curves being added, so positions
    /// are widened to full floats first. The original values are unchanged.
    /// </summary>
    private static MeshData UpgradePositions(MeshData mesh)
    {
        if (mesh.Find(VertexUsage.Position) is not { } position)
            throw new BoostRefusedException("no-position", $"Mesh {mesh.MeshIndex} has no positions.");
        if (position.Type is VertexType.Single3 or VertexType.Single4)
            return mesh;
        if (position.Type is not VertexType.Half4)
            throw new BoostRefusedException("position-type", $"Mesh {mesh.MeshIndex} stores positions as {position.Type}.");

        const int oldSize = 8, newSize = 12;
        int stream = position.Stream, oldStride = mesh.Strides[stream], newStride = oldStride + newSize - oldSize;
        var bytes = new byte[mesh.VertexCount * newStride];
        for (var v = 0; v < mesh.VertexCount; v++)
        {
            var from = mesh.Streams[stream].AsSpan(v * oldStride, oldStride);
            var to = bytes.AsSpan(v * newStride, newStride);
            from[..position.Offset].CopyTo(to);
            VertexCodec.Write(to[position.Offset..], VertexType.Single3, VertexCodec.Read(from[position.Offset..], position.Type));
            from[(position.Offset + oldSize)..].CopyTo(to[(position.Offset + newSize)..]);
        }
        var elements = mesh.Elements.Select(e =>
            e == position ? e with { Type = VertexType.Single3 }
            : e.Stream == stream && e.Offset > position.Offset ? e with { Offset = (byte)(e.Offset + newSize - oldSize) }
            : e).ToArray();
        var strides = (int[])mesh.Strides.Clone();
        strides[stream] = newStride;
        var streams = (byte[][])mesh.Streams.Clone();
        streams[stream] = bytes;
        return new MeshData
        {
            Cloth = mesh.Cloth, MeshIndex = mesh.MeshIndex, Elements = elements, Strides = strides, Streams = streams, VertexCount = mesh.VertexCount,
            Indices = mesh.Indices, Submeshes = mesh.Submeshes, Shapes = mesh.Shapes, BoneTable = mesh.BoneTable,
        };
    }

    /// <summary>TexTools documents that a vertex buffer of 2^23 bytes or more wraps around in the game.</summary>
    public const int MaxVertexBufferBytes = 1 << 23;

    /// <summary>Builds a new file with <paramref name="meshes"/> as the closest level of detail.</summary>
    /// <param name="grow">How far any point moved, added to every bone's culling box.</param>
    public byte[] Write(IReadOnlyList<MeshData> meshes, float grow)
    {
        if (meshes.Count != _lodMeshCount)
            throw new ArgumentException("Mesh count must not change.", nameof(meshes));

        using var vertices = new MemoryStream();
        using var indices = new MemoryStream();
        var meshVertexOffsets = new uint[meshes.Count][];
        var meshStarts = new int[meshes.Count];
        for (var m = 0; m < meshes.Count; m++)
        {
            var mesh = meshes[m];
            if (mesh.VertexCount > ushort.MaxValue)
                throw new BoostRefusedException("vertex-limit", $"Mesh {mesh.MeshIndex} would need {mesh.VertexCount} vertices; the format allows 65,535.");
            meshVertexOffsets[m] = new uint[3];
            for (var s = 0; s < mesh.Streams.Length; s++)
            {
                meshVertexOffsets[m][s] = (uint)vertices.Position;
                vertices.Write(mesh.Streams[s]);
            }
            meshStarts[m] = (int)(indices.Position / 2);
            var bytes = new byte[mesh.Indices.Length * 2];
            for (var i = 0; i < mesh.Indices.Length; i++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), checked((ushort)mesh.Indices[i]));
            indices.Write(bytes);
            while (indices.Position % 16 != 0)
                indices.WriteByte(0);
        }
        if (vertices.Length >= MaxVertexBufferBytes)
            throw new BoostRefusedException("buffer-limit", $"Vertex data would be {vertices.Length:N0} bytes; the game wraps around at {MaxVertexBufferBytes:N0}.");

        BuildShapeTables(meshes, meshStarts, out var shapeRecords, out var shapeMeshes, out var shapeValues);

        using var output = new MemoryStream();
        output.Write(_d, 0, _shapes);
        var u16 = new byte[2];
        var u32 = new byte[4];
        void W16(int v) { BinaryPrimitives.WriteUInt16LittleEndian(u16, checked((ushort)v)); output.Write(u16); }
        void W32(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(u32, v); output.Write(u32); }
        foreach (var r in shapeRecords)
        {
            W32(r.NameOffset);
            foreach (var v in r.Start) W16(v);
            foreach (var v in r.Count) W16(v);
        }
        foreach (var (offset, count, start) in shapeMeshes) { W32(offset); W32((uint)count); W32((uint)start); }
        foreach (var (slot, vertex) in shapeValues) { W16(slot); W16(vertex); }
        output.Write(_d, _afterShapes, _paddingAt - _afterShapes);
        var padding = (int)((8 - (output.Position + 1) % 8) % 8);
        output.WriteByte((byte)padding);
        for (var i = 0; i < padding; i++)
            output.WriteByte(0);
        var boxes = (int)output.Position;
        output.Write(_d, _boxes, _metadataEnd - _boxes);
        var metadataEnd = (int)output.Position;

        var newVertex = new uint[3];
        var newIndex = new uint[3];
        var vertexSize = new uint[3];
        var indexSize = new uint[3];
        for (var l = 0; l < LodCount; l++)
        {
            if (l == 0)
            {
                (newVertex[0], vertexSize[0]) = ((uint)output.Position, (uint)vertices.Length);
                vertices.WriteTo(output);
                (newIndex[0], indexSize[0]) = ((uint)output.Position, (uint)indices.Length);
                indices.WriteTo(output);
                continue;
            }
            vertexSize[l] = U32(40 + l * 4);
            indexSize[l] = U32(52 + l * 4);
            newVertex[l] = (uint)output.Position;
            output.Write(_d, checked((int)U32(16 + l * 4)), checked((int)vertexSize[l]));
            newIndex[l] = (uint)output.Position;
            output.Write(_d, checked((int)U32(28 + l * 4)), checked((int)indexSize[l]));
        }

        var f = output.ToArray();
        void P16(int o, int v) => BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(o), checked((ushort)v));
        void P32(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(o), v);

        P32(8, (uint)metadataEnd - FileHeaderSize - U32(4));
        for (var l = 0; l < LodCount; l++)
        {
            P32(16 + l * 4, newVertex[l]);
            P32(28 + l * 4, newIndex[l]);
            P32(40 + l * 4, vertexSize[l]);
            P32(52 + l * 4, indexSize[l]);
            var o = _lods + l * LodSize;
            if (U32(o + 32) != 0)
                P32(o + 32, newIndex[l]);
            P32(o + 44, vertexSize[l]);
            P32(o + 48, indexSize[l]);
            P32(o + 52, newVertex[l]);
            P32(o + 56, newIndex[l]);
        }
        if (U32(_lods + 36) != 0)
            P32(_lods + 36, (uint)meshes.Sum(m => m.Indices.Length / 3));
        P16(_modelHeader + 18, shapeMeshes.Count);
        P16(_modelHeader + 20, shapeValues.Count);

        for (var m = 0; m < meshes.Count; m++)
        {
            var mesh = meshes[m];
            var o = _meshes + mesh.MeshIndex * MeshSize;
            P16(o, mesh.VertexCount);
            P32(o + 4, (uint)mesh.Indices.Length);
            P32(o + 16, (uint)meshStarts[m]);
            for (var s = 0; s < mesh.Streams.Length; s++)
            {
                P32(o + 20 + s * 4, meshVertexOffsets[m][s]);
                f[o + 32 + s] = checked((byte)mesh.Strides[s]);
            }
            for (var e = 0; e < mesh.Elements.Length; e++)
            {
                var eo = FileHeaderSize + mesh.MeshIndex * DeclarationSize + e * 8;
                f[eo + 1] = mesh.Elements[e].Offset;
                f[eo + 2] = (byte)mesh.Elements[e].Type;
            }
            foreach (var r in mesh.Submeshes)
            {
                P32(_submeshes + r.SubmeshIndex * SubmeshSize, (uint)(meshStarts[m] + r.Start));
                P32(_submeshes + r.SubmeshIndex * SubmeshSize + 4, (uint)r.Count);
            }
        }

        for (var b = 0; b < 4 + BoneCount && grow > 0; b++)
            GrowBox(f.AsSpan(boxes + b * BoxSize, BoxSize), grow);
        if (grow > 0)
            BinaryPrimitives.WriteSingleLittleEndian(f.AsSpan(_modelHeader), BinaryPrimitives.ReadSingleLittleEndian(_d.AsSpan(_modelHeader)) + grow);
        return f;
    }

    private static void GrowBox(Span<byte> box, float grow)
    {
        var empty = true;
        for (var i = 0; i < 3; i++)
            empty &= BinaryPrimitives.ReadSingleLittleEndian(box[(i * 4)..]) == BinaryPrimitives.ReadSingleLittleEndian(box[(16 + i * 4)..]);
        if (empty)
            return;
        for (var i = 0; i < 3; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(box[(i * 4)..], BinaryPrimitives.ReadSingleLittleEndian(box[(i * 4)..]) - grow);
            BinaryPrimitives.WriteSingleLittleEndian(box[(16 + i * 4)..], BinaryPrimitives.ReadSingleLittleEndian(box[(16 + i * 4)..]) + grow);
        }
    }

    /// <summary>Slots are 16-bit, so a mesh with more than 65,536 indices gets one record per window of that size.</summary>
    private void BuildShapeTables(IReadOnlyList<MeshData> meshes, int[] meshStarts, out List<ShapeRecord> records,
        out List<(uint Offset, int Count, int Start)> shapeMeshes, out List<(int Slot, int Vertex)> values)
    {
        records = [];
        shapeMeshes = [];
        values = [];
        for (var s = 0; s < _shapeRecords.Length; s++)
        {
            var old = _shapeRecords[s];
            var starts = new ushort[3];
            var counts = new ushort[3];
            for (var l = 0; l < 3; l++)
            {
                var first = shapeMeshes.Count;
                if (l == 0)
                {
                    for (var m = 0; m < meshes.Count; m++)
                    {
                        if (!meshes[m].Shapes.TryGetValue(s, out var edits))
                            continue;
                        foreach (var window in edits.OrderBy(e => e.Key).GroupBy(e => e.Key >> 16))
                        {
                            var start = values.Count;
                            foreach (var (slot, vertex) in window)
                                values.Add((slot & 0xFFFF, vertex));
                            shapeMeshes.Add(((uint)(meshStarts[m] + (window.Key << 16)), values.Count - start, start));
                        }
                    }
                }
                else
                {
                    for (var i = 0; i < old.Count[l]; i++)
                    {
                        var record = _shapeMeshes[old.Start[l] + i];
                        shapeMeshes.Add((record.IndexOffset, record.Values.Length, values.Count));
                        foreach (var (slot, vertex) in record.Values)
                            values.Add((slot, vertex));
                    }
                }
                counts[l] = checked((ushort)(shapeMeshes.Count - first));
                starts[l] = counts[l] == 0 ? old.Count[l] == 0 ? old.Start[l] : (ushort)0 : checked((ushort)first);
            }
            records.Add(new ShapeRecord(old.NameOffset, starts, counts));
        }
        if (values.Count > ushort.MaxValue)
            throw new BoostRefusedException("shape-limit", $"Shapes would need {values.Count:N0} entries; the format allows 65,535.");
    }

    private ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(_d.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(_d.AsSpan(o));
}
