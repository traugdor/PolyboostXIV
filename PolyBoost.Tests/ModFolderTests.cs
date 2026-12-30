using System.Text.Json.Nodes;
using PolyBoost.Core;
using Xunit;

namespace PolyBoost.Tests;

public sealed class ModFolderTests : IDisposable
{
    private const string Top = "chara/equipment/e0051/model/c0201e0051_top.mdl";
    private readonly string root = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void SavedModListsItsFilesAndSurvivesAReload()
    {
        var mod = new ModFolder(Path.Combine(root, ModFolder.Name));
        var relative = ModFolder.Relative("k1", Top);
        Assert.Equal(@"files\k1\c0201e0051_top.mdl", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(mod.Full(relative))!);
        File.WriteAllText(mod.Full(relative), "model");
        mod.Save(new Dictionary<string, string> { [Top] = relative });

        var defaults = JsonNode.Parse(File.ReadAllText(Path.Combine(mod.Root, "default_mod.json")))!;
        Assert.Equal(relative, defaults["Files"]![Top]!.GetValue<string>());
        Assert.Equal("PolyBoostXIV", JsonNode.Parse(File.ReadAllText(Path.Combine(mod.Root, "meta.json")))!["Name"]!.GetValue<string>());
        Assert.Equal(relative, mod.Load()[Top]);

        File.Delete(mod.Full(relative));
        Assert.Empty(mod.Load());
    }

    [Fact]
    public void IdentifierIsKeptAndUnusedFoldersArePruned()
    {
        var mod = new ModFolder(root);
        File.WriteAllText(Path.Combine(root, "meta.json"), """{"Identifier":"abc"}""");
        foreach (var key in (string[])["old", "used", "now"])
            Directory.CreateDirectory(Path.Combine(mod.FilesRoot, key));
        var files = new Dictionary<string, string> { [Top] = ModFolder.Relative("used", Top) };
        mod.Save(files);
        mod.Prune(files, "now");
        Assert.Equal("abc", JsonNode.Parse(File.ReadAllText(Path.Combine(root, "meta.json")))!["Identifier"]!.GetValue<string>());
        Assert.Equal(["now", "used"], Directory.GetDirectories(mod.FilesRoot).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void GroupsOthersAddedSurviveAndTheirStaleRedirectsGo()
    {
        var mod = new ModFolder(root);
        const string Legs = "chara/equipment/e0051/model/c0201e0051_dwn.mdl";
        var first = new Dictionary<string, string> { [Top] = @"files\a\top.mdl", [Legs] = @"files\a\dwn.mdl" };
        mod.Save(first);
        // What Penumbra leaves once it has migrated the mod and another plugin has added a group.
        File.Delete(Path.Combine(root, "default_mod.json"));
        File.WriteAllText(Path.Combine(root, "meta.json"), $$"""
            { "FileVersion": 4, "Identifier": "abc", "Name": "PolyBoostXIV", "DefaultData": { "Files": {} },
              "Groups": [ { "Name": "Body", "Type": "Single", "Options": [ { "Name": "Off" },
                { "Name": "Refit", "Files": { "{{Top}}": "Refit\\top.mdl", "{{Legs}}": "Refit\\dwn.mdl" } } ] } ] }
            """);

        mod.Save(new Dictionary<string, string> { [Top] = @"files\b\top.mdl", [Legs] = first[Legs] });

        var meta = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "meta.json")))!;
        Assert.Equal(4, meta["FileVersion"]!.GetValue<int>());
        Assert.Equal("abc", meta["Identifier"]!.GetValue<string>());
        Assert.Equal(@"files\b\top.mdl", meta["DefaultData"]!["Files"]![Top]!.GetValue<string>());
        var options = meta["Groups"]![0]!["Options"]!.AsArray();
        Assert.Equal(2, options.Count);
        var refit = options[1]!["Files"]!.AsObject();
        Assert.False(refit.ContainsKey(Top));
        Assert.True(refit.ContainsKey(Legs));
        Assert.False(File.Exists(Path.Combine(root, "default_mod.json")));
    }
}
