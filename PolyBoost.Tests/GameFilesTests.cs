using PolyBoost.Core;
using Xunit;

namespace PolyBoost.Tests;

public class GameFilesTests
{
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void ModelListingMatchesWhatWasBuilt(bool v6)
    {
        var m = GameFiles.Model(SyntheticModel.Default(v6));
        Assert.Equal([SyntheticModel.Skin], m.Materials);
        Assert.Equal(["j_low", "j_high"], m.Bones);
        Assert.Equal(["shp_test"], m.Shapes);
        Assert.Equal((2, 3), (m.LodCount, m.Meshes.Count));
    }

    [Theory]
    [InlineData("chara/equipment/e0001/e0001.imc", true)]
    [InlineData("../secrets.txt", false)]
    [InlineData("chara/../../x", false)]
    [InlineData("chara\\x.mdl", false)]
    [InlineData("/chara/x.mdl", false)]
    [InlineData("c:/x.mdl", false)]
    [InlineData("chara/x.", false)]
    public void OnlyPlainGamePathsAreAccepted(string path, bool ok) => Assert.Equal(ok, GameFiles.IsGamePath(path));

    [Fact]
    public void ImcGivesTheMaterialForVariantAndSlot()
    {
        var imc = new byte[4 + 3 * 5 * 6];
        imc[0] = 2; imc[2] = 0x1F;
        imc[4 + (2 * 5 + 1) * 6] = 7; // variant 2, body
        Assert.Equal(7, GameFiles.ImcMaterialId(imc, 2, 1));
        Assert.Equal(0, GameFiles.ImcMaterialId(imc, 3, 1));
        Assert.Equal("chara/equipment/e0005/material/v0007/mt_c0101e0005_top_a.mtrl", GameFiles.MaterialPath("/mt_c0101e0005_top_a.mtrl", 5, 7));
        Assert.Equal("/mt_c0201b0001_a.mtrl", GameFiles.MaterialPath("/mt_c0201b0001_a.mtrl", 5, 7));
    }

    /// <summary>Set POLYBOOST_MODELS to a folder of real .mdl and .mtrl files.</summary>
    [Fact]
    public void RealFiles()
    {
        if (Environment.GetEnvironmentVariable("POLYBOOST_MODELS") is not { Length: > 0 } folder)
            return;
        foreach (var file in Directory.GetFiles(folder, "*.mtrl"))
        {
            var m = GameFiles.Material(File.ReadAllBytes(file));
            Console.WriteLine($"{Path.GetFileName(file)} {m.Shader} {string.Join(' ', m.Textures)}");
            Assert.EndsWith(".shpk", m.Shader);
        }
        foreach (var file in Directory.GetFiles(folder, "*.mdl"))
        {
            var m = GameFiles.Model(File.ReadAllBytes(file));
            Console.WriteLine($"{Path.GetFileName(file)} {m.Version} lods {m.LodCount} meshes {m.Meshes.Count} {string.Join(' ', m.Materials)} shapes {string.Join(' ', m.Shapes.Take(3))}");
            Assert.All(m.Materials, x => Assert.EndsWith(".mtrl", x));
            Assert.All(m.Bones, x => Assert.NotEmpty(x));
        }
    }
}
