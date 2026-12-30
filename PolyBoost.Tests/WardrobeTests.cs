using PolyBoost.Core;
using Xunit;

namespace PolyBoost.Tests;

public class WardrobeTests
{
    private const string Top = "chara/equipment/e0051/model/c0201e0051_top.mdl";
    private const string Cache = @"C:\cfg\cache";
    private const string Extra = @"C:\cfg\cache Inclusions";
    private const string Ring = "chara/accessory/a0012/model/c0101a0012_ril.mdl";
    private static readonly HashSet<string> None = [];
    private static readonly Func<string, string, bool> Keep = (_, _) => false;

    [Theory]
    [InlineData(Top, Top, PieceKind.Original)]
    [InlineData(@"D:\Mods\x\c0201e0051_top.mdl", Top, PieceKind.Modded)]
    [InlineData(@"C:\cfg\cache\k\c0201e0051_top.mdl", Top, PieceKind.Smoothed)]
    [InlineData(@"C:\cfg\cache-other\c0201e0051_top.mdl", Top, PieceKind.Modded)]
    [InlineData("chara/equipment/e0000/model/c0201e0000_top.mdl", "chara/equipment/e0000/model/c0201e0000_top.mdl", PieceKind.Unworn)]
    public void PiecesAreClassified(string source, string path, PieceKind kind)
        => Assert.Equal(kind, Wardrobe.Read(source, path, Cache, Extra, None)!.Kind);

    [Fact]
    public void ExclusionNeverHidesAModAndNonClothingIsIgnored()
    {
        HashSet<string> excluded = ["e0051_top"];
        Assert.Equal(PieceKind.Excluded, Wardrobe.Read(Top, Top, Cache, Extra, excluded)!.Kind);
        Assert.Equal(PieceKind.Modded, Wardrobe.Read("D:/m/a.mdl", Top, Cache, Extra, excluded)!.Kind);
        Assert.Null(Wardrobe.Read("a", "chara/weapon/w0101/obj/body/b0001/model/w0101b0001.mdl", Cache, Extra, None));
    }

    [Fact]
    public void RedrawOnlyWhenSomethingChanges()
    {
        var one = new Dictionary<string, string> { [Top] = "f1" };
        var empty = new Dictionary<string, string>();
        Assert.Equal("f1", Wardrobe.NewRedirects(empty, one, Keep)![Top]);
        Assert.Null(Wardrobe.NewRedirects(one, one, Keep));
        Assert.Null(Wardrobe.NewRedirects(one, empty, Keep)); // taking it off keeps it ready
        Assert.Equal("f2", Wardrobe.NewRedirects(one, new Dictionary<string, string> { [Top] = "f2" }, Keep)![Top]);
        Assert.Empty(Wardrobe.NewRedirects(one, empty, (path, _) => path == Top)!);
    }

    [Fact]
    public void SettingsChangeTheCacheFolder()
    {
        var a = Wardrobe.CacheKey("2026.12.01.0000.0000", new());
        Assert.NotEqual(a, Wardrobe.CacheKey("2026.12.01.0000.0000", new() { Strength = 0.5f }));
        Assert.DoesNotContain('.', a);
    }

    [Fact]
    public void RingsShareAKeyAndAccessoriesAreRecognised()
    {
        var piece = Wardrobe.Read(Ring, Ring, Cache, Extra, None)!;
        Assert.Equal(("ril", "a0012_rin", PieceKind.Original), (piece.Slot, piece.Item, piece.Kind));
        Assert.Equal(piece.Item, Wardrobe.Parse(Ring.Replace("_ril", "_rir"))!.Value.Item);
        Assert.True(Wardrobe.IsAccessory("ear"));
        Assert.False(Wardrobe.IsAccessory("sho"));
        Assert.Null(Wardrobe.Parse("chara/accessory/a0012/model/c0101a0012_top.mdl"));
    }

    [Fact]
    public void InclusionFilesAreOursAndMarked()
    {
        var piece = Wardrobe.Read(Extra + @"\files\k\c0201e0051_top.mdl", Top, Cache, Extra, None)!;
        Assert.Equal((PieceKind.Smoothed, true), (piece.Kind, piece.FromInclusions));
        Assert.False(Wardrobe.Read(Cache + @"\files\k\c0201e0051_top.mdl", Top, Cache, Extra, None)!.FromInclusions);
    }

    [Fact]
    public void AChangedSourceFileGetsANewStamp()
    {
        var a = Wardrobe.SourceStamp("D:/m/a.mdl", 10, 1);
        Assert.Equal(a, Wardrobe.SourceStamp("D:/m/a.mdl", 10, 1));
        Assert.NotEqual(a, Wardrobe.SourceStamp("D:/m/a.mdl", 10, 2));
        Assert.NotEqual(a, Wardrobe.SourceStamp("D:/m/b.mdl", 10, 1));
    }
}
