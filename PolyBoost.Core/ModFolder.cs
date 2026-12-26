using System.Text.Json;
using System.Text.Json.Nodes;

namespace PolyBoost.Core;

/// <summary>
/// The Penumbra mod the smoothed models live in. The plugin owns every file in it. The mod's own list of what it holds is
/// kept apart from Penumbra's files, which newer Penumbra versions rewrite into a layout of their own.
/// </summary>
public sealed class ModFolder(string root)
{
    public const string Name = "PolyBoostXIV";
    private const string ListFile = "polyboost.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Root { get; } = root;
    public string FilesRoot => Path.Combine(Root, "files");

    /// <summary>A game path's model for one cache key, relative to the mod. Penumbra writes these with backslashes.</summary>
    public static string Relative(string key, string gamePath) => $@"files\{key}\{gamePath[(gamePath.LastIndexOf('/') + 1)..]}";

    public string Full(string relative) => Path.Combine([Root, .. relative.Split('\\')]);

    /// <summary>Game path to relative file, leaving out anything whose file has gone.</summary>
    public Dictionary<string, string> Load()
    {
        try
        {
            var path = Path.Combine(Root, ListFile);
            var stored = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) : null;
            return stored?.Where(p => p.Value.StartsWith(@"files\", StringComparison.Ordinal) && !p.Value.Contains("..") && File.Exists(Full(p.Value)))
                .ToDictionary(p => p.Key, p => p.Value) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Writes the mod so that it redirects exactly <paramref name="files"/>.</summary>
    public void Save(IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(Root);
        var meta = new JsonObject
        {
            ["FileVersion"] = 3,
            ["Name"] = Name,
            ["Author"] = Name,
            ["Description"] = "Smoothed copies of base-game clothing, made by the PolyBoostXIV plugin from your own game files. "
                + "The plugin rewrites this mod, so changes made to it by hand are lost.",
            ["Version"] = "1",
            ["Website"] = "",
            ["ModTags"] = new JsonArray(),
        };
        // Keeps the identity Penumbra gave the mod, if it gave one.
        if (ReadIdentifier() is { } identifier)
            meta["Identifier"] = identifier;
        var redirects = new JsonObject();
        foreach (var (gamePath, file) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            redirects[gamePath] = file;
        var defaults = new JsonObject
        {
            ["Version"] = 0, ["Files"] = redirects, ["FileSwaps"] = new JsonObject(), ["Manipulations"] = new JsonArray(),
        };
        Write("default_mod.json", defaults.ToJsonString(Json));
        Write("meta.json", meta.ToJsonString(Json));
        Write(ListFile, JsonSerializer.Serialize(files, Json));
    }

    private string? ReadIdentifier()
    {
        try
        {
            var path = Path.Combine(Root, "meta.json");
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))?["Identifier"]?.GetValue<string>() : null;
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private void Write(string name, string text)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, true);
    }

    /// <summary>Removes saved models nothing points at any more, keeping the folder of <paramref name="key"/>.</summary>
    public void Prune(IReadOnlyDictionary<string, string> files, string? key)
    {
        if (!Directory.Exists(FilesRoot))
            return;
        var used = files.Values.Select(v => v.Split('\\')[1]).Append(key ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Directory.GetDirectories(FilesRoot))
            if (!used.Contains(Path.GetFileName(folder)))
                Directory.Delete(folder, true);
    }
}
