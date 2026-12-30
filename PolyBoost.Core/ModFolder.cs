using System.Text.Json;
using System.Text.Json.Nodes;

namespace PolyBoost.Core;

/// <summary>
/// A Penumbra mod the smoothed models live in. The plugin owns every file in it. The mod's own list of what it holds is
/// kept apart from Penumbra's files, which newer Penumbra versions rewrite into a layout of their own.
/// </summary>
public sealed class ModFolder(string root, string name = ModFolder.Name)
{
    public const string Name = "PolyBoostXIV";

    /// <summary>The second mod, for modded pieces the user chose to have smoothed.</summary>
    public const string InclusionsName = "PolyBoostXIV Inclusions";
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
        var redirects = new JsonObject();
        foreach (var (gamePath, file) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            redirects[gamePath] = file;

        // Once Penumbra has rewritten the mod in its own layout, only the redirects are changed. Other plugins add option
        // groups to it, and Penumbra fails to reload a mod that has lost groups it still holds settings for.
        if (ReadMeta() is { } current && current["FileVersion"]?.GetValue<int>() >= 4)
        {
            if (current["DefaultData"] is not JsonObject data)
                current["DefaultData"] = data = [];
            data["Files"] = redirects;
            RemoveStale(current["Groups"], Listed(), files);
            Write("meta.json", current.ToJsonString(Json));
            Write(ListFile, JsonSerializer.Serialize(files, Json));
            return;
        }

        var meta = new JsonObject
        {
            ["FileVersion"] = 3,
            ["Name"] = name,
            ["Author"] = Name,
            ["Description"] = (name == InclusionsName
                    ? "Smoothed copies of the modded pieces you included in PolyBoostXIV. Made from other mods, so do not share it. "
                    : "Smoothed copies of base-game clothing and accessories, made by the PolyBoostXIV plugin from your own game files. ")
                + "The plugin rewrites this mod, so changes made to it by hand are lost.",
            ["Version"] = "1",
            ["Website"] = "",
            ["ModTags"] = new JsonArray(),
        };
        // Keeps the identity Penumbra gave the mod, if it gave one.
        if (ReadIdentifier() is { } identifier)
            meta["Identifier"] = identifier;
        var defaults = new JsonObject
        {
            ["Version"] = 0, ["Files"] = redirects, ["FileSwaps"] = new JsonObject(), ["Manipulations"] = new JsonArray(),
        };
        Write("default_mod.json", defaults.ToJsonString(Json));
        Write("meta.json", meta.ToJsonString(Json));
        Write(ListFile, JsonSerializer.Serialize(files, Json));
    }

    /// <summary>
    /// Takes out of the option groups every redirect for a model that is gone or has been rebuilt. Such an option was made
    /// from the old file and would win over the new one. The groups and options themselves stay.
    /// </summary>
    private static void RemoveStale(JsonNode? node, Dictionary<string, string> before, IReadOnlyDictionary<string, string> now)
    {
        if (node is JsonArray array)
            foreach (var child in array)
                RemoveStale(child, before, now);
        if (node is not JsonObject obj)
            return;
        foreach (var (name, child) in obj)
        {
            if (name != "Files" || child is not JsonObject redirects)
            {
                RemoveStale(child, before, now);
                continue;
            }
            foreach (var gamePath in redirects.Select(r => r.Key).ToArray())
                if (!now.TryGetValue(gamePath, out var file) || !before.TryGetValue(gamePath, out var old)
                    || !file.Equals(old, StringComparison.OrdinalIgnoreCase))
                    redirects.Remove(gamePath);
        }
    }

    private Dictionary<string, string> Listed()
    {
        try
        {
            var path = Path.Combine(Root, ListFile);
            var stored = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) : null;
            return new Dictionary<string, string>(stored ?? [], StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private JsonObject? ReadMeta()
    {
        try
        {
            var path = Path.Combine(Root, "meta.json");
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string? ReadIdentifier()
        => ReadMeta()?["Identifier"] is JsonValue value && value.TryGetValue<string>(out var id) ? id : null;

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
