using System.Diagnostics;
using System.Numerics;

namespace PolyBoost.Core;

public sealed record ModelStats(int Meshes, int Vertices, int Triangles, int LargestMeshVertices, int ShapeEntries, int FileBytes);

public sealed record CheckResult(string Name, bool Passed, string Detail);

public sealed record BoostResult
{
    /// <summary>"ok", "refused" (a limit or an unsupported feature), "failed" (a check failed) or "error".</summary>
    public required string Status { get; init; }
    public string? Code { get; init; }
    public string? Message { get; init; }
    public ModelStats? Before { get; init; }
    public ModelStats? After { get; init; }
    public float LargestPushMm { get; init; }
    public double Milliseconds { get; init; }
    public IReadOnlyList<CheckResult> Checks { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? Output { get; init; }
}

/// <summary>Runs the whole job on one model file and checks the result before anyone uses it.</summary>
public static class Booster
{
    public static BoostResult Run(byte[] source, BoostOptions options)
    {
        var clock = Stopwatch.StartNew();
        ModelStats? before = null;
        try
        {
            if (options.Rounds is < 0 or > 2)
                throw new ArgumentOutOfRangeException(nameof(options), "Rounds must be 0, 1 or 2.");
            var model = new MdlModel(source);
            before = Stats(model.Meshes, source.Length);
            IReadOnlyList<MeshData> meshes = model.Meshes;
            var pushed = 0f;
            for (var i = 0; i < options.Rounds; i++)
            {
                meshes = Smoother.Subdivide(meshes, options, out var push);
                pushed += push;
            }
            var output = model.Write(meshes, pushed);
            var reread = new MdlModel(output);
            var checks = Validator.Check(model, reread, options);
            var failed = checks.Where(c => !c.Passed).ToArray();
            return new BoostResult
            {
                Status = failed.Length == 0 ? "ok" : "failed",
                Code = failed.Length == 0 ? null : "check",
                Message = failed.Length == 0 ? null : string.Join("; ", failed.Select(c => $"{c.Name}: {c.Detail}")),
                Before = before,
                After = Stats(reread.Meshes, output.Length),
                LargestPushMm = pushed * 1000f,
                Checks = checks,
                Milliseconds = clock.Elapsed.TotalMilliseconds,
                Output = failed.Length == 0 ? output : null,
            };
        }
        catch (BoostRefusedException e)
        {
            return new BoostResult { Status = "refused", Code = e.Code, Message = e.Message, Before = before, Milliseconds = clock.Elapsed.TotalMilliseconds };
        }
        catch (Exception e)
        {
            return new BoostResult { Status = "error", Code = e.GetType().Name, Message = e.Message, Before = before, Milliseconds = clock.Elapsed.TotalMilliseconds };
        }
    }

    private static ModelStats Stats(IReadOnlyList<MeshData> meshes, int bytes) => new(meshes.Count, meshes.Sum(m => m.VertexCount),
        meshes.Sum(m => m.Indices.Length / 3), meshes.Max(m => m.VertexCount), meshes.Sum(m => m.Shapes.Values.Sum(s => s.Count)), bytes);
}

public static class Validator
{
    /// <summary>Compares the original with the finished file as it reads back.</summary>
    public static IReadOnlyList<CheckResult> Check(MdlModel before, MdlModel after, BoostOptions options)
    {
        var checks = new List<CheckResult>();
        var factor = 1 << (2 * options.Rounds);

        var countsOk = before.Meshes.Count == after.Meshes.Count && before.ShapeCount == after.ShapeCount;
        for (var m = 0; countsOk && m < before.Meshes.Count; m++)
            countsOk = after.Meshes[m].Indices.Length == before.Meshes[m].Indices.Length * factor
                && before.Meshes[m].Submeshes.Zip(after.Meshes[m].Submeshes).All(p => p.Second.Count == p.First.Count * factor);
        checks.Add(new("triangle counts", countsOk, countsOk ? $"x{factor}" : "Meshes or submeshes have the wrong size."));
        if (!countsOk)
            return checks;

        int moved = 0, notFinite = 0, badWeights = 0;
        double uvBefore = 0, uvAfter = 0, uvWorst = 0;
        for (var m = 0; m < before.Meshes.Count; m++)
        {
            MeshData a = before.Meshes[m], b = after.Meshes[m];
            Vector3[] pa = a.Positions(), pb = b.Positions();
            for (var v = 0; v < pa.Length; v++)
                if (pa[v] != pb[v])
                    moved++;
            notFinite += pb.Count(p => !float.IsFinite(p.X + p.Y + p.Z));

            if (b.Find(VertexUsage.BlendWeights) is { } w)
                for (var v = a.VertexCount; v < b.VertexCount; v++)
                {
                    var sum = 0;
                    foreach (var x in b.Raw(v, w))
                        sum += x;
                    if (sum is not (255 or 0))
                        badWeights++;
                }

            if (a.Find(VertexUsage.Uv) is not { } uv)
                continue;
            for (var t = 0; t < a.Indices.Length; t += 3)
            {
                var whole = UvArea(a, uv, t);
                double parts = 0;
                for (var k = 0; k < factor; k++)
                    parts += UvArea(b, uv, t * factor + k * 3);
                uvBefore += Math.Abs(whole);
                uvAfter += Math.Abs(parts);
                uvWorst = Math.Max(uvWorst, Math.Abs(whole - parts));
            }
        }
        checks.Add(new("original points unmoved", moved == 0, $"{moved} moved"));
        checks.Add(new("positions finite", notFinite == 0, $"{notFinite} bad"));
        checks.Add(new("bone weights add up", badWeights == 0, $"{badWeights} bad"));
        // Half-float texture coordinates round each new point, so allow for that and nothing more.
        checks.Add(new("texture layout kept", uvWorst < 0.002, $"worst triangle differs by {uvWorst:G3} of the texture area; total {uvBefore:F4} to {uvAfter:F4}"));

        int openBefore = OpenEdges(before.Meshes), openAfter = OpenEdges(after.Meshes), expected = openBefore << options.Rounds;
        checks.Add(new("no new cracks", openAfter <= expected, $"{openBefore} open edges became {openAfter}, at most {expected} expected"));
        return checks;
    }

    private static double UvArea(MeshData mesh, in VertexElement uv, int t)
    {
        Vector4 a = mesh.Value(mesh.Indices[t], uv), b = mesh.Value(mesh.Indices[t + 1], uv), c = mesh.Value(mesh.Indices[t + 2], uv);
        return ((double)(b.X - a.X) * (c.Y - a.Y) - (double)(c.X - a.X) * (b.Y - a.Y)) * 0.5;
    }

    /// <summary>Edges with only one triangle on them once points sharing a position are joined.</summary>
    internal static int OpenEdges(IReadOnlyList<MeshData> meshes)
    {
        var nodes = Smoother.Weld([.. meshes.Select(m => m.Positions())], out _);
        var uses = new Dictionary<(int, int), int>();
        for (var m = 0; m < meshes.Count; m++)
        {
            var indices = meshes[m].Indices;
            for (var t = 0; t < indices.Length; t += 3)
                for (var c = 0; c < 3; c++)
                {
                    int a = nodes[m][indices[t + c]], b = nodes[m][indices[t + (c + 1) % 3]];
                    if (a == b)
                        continue;
                    var key = a < b ? (a, b) : (b, a);
                    uses[key] = uses.GetValueOrDefault(key) + 1;
                }
        }
        return uses.Values.Count(n => n == 1);
    }
}
