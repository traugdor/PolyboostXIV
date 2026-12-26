using PolyBoost.Core;
using Xunit;

namespace PolyBoost.Tests;

public class WardrobeTests
{
    private const string Top = "chara/equipment/e0051/model/c0201e0051_top.mdl";
    private const string Cache = @"C:\cfg\cache";
    private static readonly HashSet<string> None = [];

    [Theory]
    [InlineData(Top, Top, PieceKind.Original)]
    [InlineData(@"D:\Mods\x\c0201e0051_top.mdl", Top, PieceKind.Modded)]
    [InlineData(@"C:\cfg\cache\k\c0201e0051_top.mdl", Top, PieceKind.Smoothed)]
    [InlineData(@"C:\cfg\cache-other\c0201e0051_top.mdl", Top, PieceKind.Modded)]
    [InlineData("chara/equipment/e0000/model/c0201e0000_top.mdl", "chara/equipment/e0000/model/c0201e0000_top.mdl", PieceKind.Unworn)]
    public void PiecesAreClassified(string source, string path, PieceKind kind)
        => Assert.Equal(kind, Wardrobe.Read(source, path, Cache, None)!.Kind);

    [Fact]
    public void ExclusionNeverHidesAModAndNonClothingIsIgnored()
    {
        HashSet<string> excluded = ["e0051_top"];
        Assert.Equal(PieceKind.Excluded, Wardrobe.Read(Top, Top, Cache, excluded)!.Kind);
        Assert.Equal(PieceKind.Modded, Wardrobe.Read("D:/m/a.mdl", Top, Cache, excluded)!.Kind);
        Assert.Null(Wardrobe.Read("a", "chara/weapon/w0101/obj/body/b0001/model/w0101b0001.mdl", Cache, None));
    }

    [Fact]
    public void RedrawOnlyWhenSomethingChanges()
    {
        var one = new Dictionary<string, string> { [Top] = "f1" };
        var empty = new Dictionary<string, string>();
        Assert.Equal("f1", Wardrobe.NewRedirects(empty, one, None)![Top]);
        Assert.Null(Wardrobe.NewRedirects(one, one, None));
        Assert.Null(Wardrobe.NewRedirects(one, empty, None)); // taking it off keeps it ready
        Assert.Equal("f2", Wardrobe.NewRedirects(one, new Dictionary<string, string> { [Top] = "f2" }, None)![Top]);
        Assert.Empty(Wardrobe.NewRedirects(one, empty, new HashSet<string> { "e0051_top" })!);
    }

    [Fact]
    public void SettingsChangeTheCacheFolder()
    {
        var a = Wardrobe.CacheKey("2026.12.01.0000.0000", new());
        Assert.NotEqual(a, Wardrobe.CacheKey("2026.12.01.0000.0000", new() { Strength = 0.5f }));
        Assert.DoesNotContain('.', a);
    }
}
