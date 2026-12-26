using System.Numerics;
using PolyBoost.Core;
using Xunit;

namespace PolyBoost.Tests;

public class BoosterTests
{
    private static BoostResult Ok(byte[] data, BoostOptions options)
    {
        var r = Booster.Run(data, options);
        Assert.True(r.Status == "ok", $"{r.Status} {r.Code} {r.Message}");
        return r;
    }

    [Theory]
    [InlineData(0, true)] [InlineData(1, true)] [InlineData(2, true)] [InlineData(1, false)]
    public void EveryCheckPassesAndTrianglesQuadruple(int rounds, bool v6)
    {
        var r = Ok(SyntheticModel.Default(v6), new() { Rounds = rounds });
        Assert.Equal(r.Before!.Triangles << (2 * rounds), r.After!.Triangles);
    }

    [Fact]
    public void NewPointsApproachTheRealCurve()
    {
        var mesh = new MdlModel(Ok(SyntheticModel.Default(), new() { Rounds = 1 }).Output!).Meshes[0];
        // The middle ring is interior, so its new points should sit on the tube, not on the flat side of the polygon.
        var ring = mesh.Positions().Where(p => MathF.Abs(p.Y - 1f) < 1e-3f).Select(p => new Vector2(p.X, p.Z).Length()).Where(x => x < 0.27f).ToArray();
        Assert.True(ring.Length > SyntheticModel.Sides);
        var flat = 0.25f * MathF.Cos(MathF.PI / SyntheticModel.Sides);
        Assert.All(ring, x => Assert.InRange(x, flat + 0.9f * (0.25f - flat), 0.2505f));
    }

    [Theory]
    [InlineData(true, SyntheticModel.Skin, true)]
    [InlineData(false, SyntheticModel.Skin, false)]
    [InlineData(true, "/mt_c0201e0051_top_a.mtrl", false)]
    public void OnlySkinBordersAreHeld(bool option, string material, bool held)
    {
        var mesh = new MdlModel(Ok(SyntheticModel.Default(material: material), new() { HoldBorders = option }).Output!).Meshes[0];
        var flat = 0.25f * MathF.Cos(MathF.PI / SyntheticModel.Sides);
        var bottom = mesh.Positions().Min(p => p.Y);
        var lowest = mesh.Positions().Where(p => p.Y == bottom).Min(p => new Vector2(p.X, p.Z).Length());
        if (held) Assert.InRange(lowest, flat - 5e-4f, flat + 5e-4f);
        else Assert.True(lowest > flat + 5e-3f);
    }

    [Fact]
    public void MeshesStayJoinedWithEqualBonesAcrossTheSeam()
    {
        var model = new MdlModel(Ok(SyntheticModel.Default(), new() { Rounds = 2 }).Output!);
        Dictionary<Vector3, string> Border(MeshData m)
        {
            var w = m.Find(VertexUsage.BlendWeights)!.Value;
            var b = m.Find(VertexUsage.BlendIndices)!.Value;
            var p = m.Positions();
            var join = p.Where(x => MathF.Abs(x.Y - 1.1f) < 1e-3f).Select(x => x.Y).First();
            var result = new Dictionary<Vector3, string>();
            for (var i = 0; i < p.Length; i++)
                if (p[i].Y == join)
                {
                    var ws = m.Raw(i, w).ToArray(); var bs = m.Raw(i, b).ToArray();
                    result[p[i]] = string.Join(",", ws.Zip(bs).Where(x => x.First > 0).Select(x => $"{m.BoneTable[x.Second]}:{x.First}").Order());
                }
            return result;
        }
        var one = Border(model.Meshes[0]);
        var two = Border(model.Meshes[1]);
        Assert.Equal(SyntheticModel.Sides * 4, one.Count);
        Assert.Equal(one.OrderBy(k => k.Key.X).ThenBy(k => k.Key.Z), two.OrderBy(k => k.Key.X).ThenBy(k => k.Key.Z));
    }

    [Fact]
    public void ShapesFollowTheNewGeometry()
    {
        var before = new MdlModel(SyntheticModel.Default()).Meshes[0];
        var after = new MdlModel(Ok(SyntheticModel.Default(), new() { Rounds = 1 }).Output!).Meshes[0];
        int[] Apply(MeshData m) { var i = (int[])m.Indices.Clone(); foreach (var (s, v) in m.Shapes[0]) i[s] = v; return i; }
        float Reach(MeshData m, int[] i) { var p = m.Positions(); return i.Max(v => new Vector2(p[v].X, p[v].Z).Length()); }
        Assert.Equal(Reach(before, Apply(before)), Reach(after, Apply(after)), 4);
        Assert.True(after.Shapes[0].Count > before.Shapes[0].Count);
        // With the shape on, the surface must stay closed: no edge may be used by a single triangle except the two rims.
        var p = after.Positions(); var drawn = Apply(after);
        var uses = new Dictionary<(Vector3, Vector3), int>();
        for (var t = 0; t < drawn.Length; t += 3)
            for (var c = 0; c < 3; c++)
            {
                Vector3 a = p[drawn[t + c]], b = p[drawn[t + (c + 1) % 3]];
                var k = (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) < 0 ? (a, b) : (b, a);
                uses[k] = uses.GetValueOrDefault(k) + 1;
            }
        Assert.Equal(SyntheticModel.Sides * 2 * 2, uses.Values.Count(x => x == 1));
    }

    [Fact]
    public void FarLevelOfDetailIsCopiedExactly()
    {
        var data = SyntheticModel.Default();
        var o = Ok(data, new() { Rounds = 1 }).Output!;
        byte[] Far(byte[] d) => d.AsSpan((int)BitConverter.ToUInt32(d, 20), (int)BitConverter.ToUInt32(d, 44)).ToArray()
            .Concat(d.AsSpan((int)BitConverter.ToUInt32(d, 32), (int)BitConverter.ToUInt32(d, 56)).ToArray()).ToArray();
        Assert.Equal(Far(data), Far(o));
        Assert.Equal((long)o.Length, (long)BitConverter.ToUInt32(o, 32) + BitConverter.ToUInt32(o, 56));
    }

    [Fact]
    public void LargeMeshShapesUseSeveralWindows()
    {
        var data = SyntheticModel.Build([SyntheticModel.Tube(0.9f, 1.1f, true, 0, 1, 40, 80)], []);
        var r = Ok(data, new() { Rounds = 2 });
        Assert.True(r.After!.Triangles * 3 > 65536 * 4);
        Assert.Equal(new MdlModel(data).Meshes[0].Shapes[0].Count > 0, new MdlModel(r.Output!).Meshes[0].Shapes[0].Count > 0);
    }

    [Fact]
    public void TooManyVerticesIsRefusedNotWrapped()
    {
        var r = Booster.Run(SyntheticModel.Build([SyntheticModel.Tube(0.9f, 1.1f, false, 0, 1, 100, 200)], []), new() { Rounds = 1 });
        Assert.Equal(("refused", "vertex-limit"), (r.Status, r.Code));
        Assert.Null(r.Output);
    }

    [Fact]
    public void DamagedFilesNeverThrow()
    {
        var good = SyntheticModel.Default();
        var random = new Random(1);
        for (var i = 0; i < 3000; i++)
        {
            var bad = (byte[])good.Clone();
            for (var k = 0; k < 4; k++) bad[random.Next(1600)] = (byte)random.Next(256);
            Booster.Run(bad, new());
        }
        Booster.Run(good[..500], new());
        Booster.Run([], new());
    }

    /// <summary>Set POLYBOOST_MODELS to a folder of real .mdl files to run them all.</summary>
    [Fact]
    public void RealModels()
    {
        if (Environment.GetEnvironmentVariable("POLYBOOST_MODELS") is not { Length: > 0 } folder)
            return;
        foreach (var file in Directory.GetFiles(folder, "*.mdl", SearchOption.AllDirectories))
            for (var rounds = 0; rounds <= 1; rounds++)
            {
                var r = Booster.Run(File.ReadAllBytes(file), new() { Rounds = rounds });
                Console.WriteLine($"{Path.GetFileName(file)} r{rounds} {r.Status} {r.Code} {r.Message} {r.Before} -> {r.After} push {r.LargestPushMm:F2}mm {r.Milliseconds:F0}ms | {string.Join(" | ", r.Checks.Select(c => c.Name + ": " + c.Detail))}");
                Assert.Contains(r.Status, new[] { "ok", "refused" });
            }
    }
}
