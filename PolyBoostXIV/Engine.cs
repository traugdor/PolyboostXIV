using System.Globalization;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;
using PolyBoost.Core;
using Action = System.Action;
using Booster = PolyBoost.Core.Booster;

namespace PolyBoostXIV;

internal sealed record Row(WornPiece Piece, string Name, string Status, bool Problem, int TrianglesBefore, int TrianglesAfter);

internal enum Block { None, NoPenumbra, ModsOff, Combat, Busy, NotLoggedIn }

/// <summary>Watches what the character wears and keeps the smoothed models in place. Ticks on the framework thread.</summary>
internal sealed class Engine : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan BetweenRedraws = TimeSpan.FromSeconds(5);

    private readonly Configuration config;
    private readonly Penumbra penumbra;
    private readonly IDataManager data;
    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly Action save;
    private readonly CancellationTokenSource disposed = new();

    private ModFolder? mod;
    private Dictionary<string, string> active = [];
    private Dictionary<string, string>? names;
    private long seen;
    private DateTime nextTick, changedAt = DateTime.UtcNow, lastRedraw;
    private bool dirty = true, working, showOriginal;

    public IReadOnlyList<Row> Rows { get; private set; } = [];
    public Block Block { get; private set; }
    public string LastError { get; private set; } = "";
    public bool Working => working;
    public bool ShowOriginal => showOriginal;

    public Engine(Configuration config, Penumbra penumbra, IDataManager data, IFramework framework, ICondition condition,
        IObjectTable objects, IPluginLog log, Action save)
    {
        (this.config, this.penumbra, this.data, this.framework, this.condition, this.objects, this.log)
            = (config, penumbra, data, framework, condition, objects, log);
        this.save = save;
        framework.Update += Tick;
    }

    /// <summary>Look again soon, after a setting changed or on request.</summary>
    public void Refresh()
    {
        dirty = true;
        changedAt = DateTime.UtcNow;
    }

    public void SetShowOriginal(bool value)
    {
        showOriginal = value;
        Refresh();
    }

    /// <summary>Rebuilds what is worn from the base-game files.</summary>
    public void Restart()
    {
        showOriginal = false;
        config.Generation++;
        save();
        Refresh();
    }

    public long CacheBytes()
    {
        try
        {
            return mod != null && Directory.Exists(mod.FilesRoot)
                ? new DirectoryInfo(mod.FilesRoot).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Empties the mod. What is worn is then built again.</summary>
    public void ClearCache()
    {
        if (working || mod == null)
            return;
        try
        {
            active = [];
            mod.Save(active);
            penumbra.Load(ModFolder.Name);
            mod.Prune(active, null);
        }
        catch (Exception e)
        {
            LastError = e.Message;
            log.Warning(e, "Could not clear saved models.");
        }
        Restart();
    }

    /// <summary>Turns the mod off, keeping it and its models, and redraws once.</summary>
    private void Suspend()
    {
        if (config.Suspended || config.EnabledIn.Count == 0)
            return;
        try
        {
            foreach (var collection in config.EnabledIn.ToArray())
                try { penumbra.SetEnabled(collection, ModFolder.Name, false); }
                catch (InvalidOperationException) { config.EnabledIn.Remove(collection); } // collection or mod deleted
            penumbra.RedrawPlayer();
            lastRedraw = DateTime.UtcNow;
            config.Suspended = true;
            save();
        }
        catch (Exception e)
        {
            log.Debug(e, "Penumbra is not there to turn the mod off.");
        }
    }

    private void Tick(IFramework f)
    {
        var now = DateTime.UtcNow;
        if (now < nextTick)
            return;
        nextTick = now.AddMilliseconds(500);

        if (!config.Enabled || showOriginal)
        {
            if (!working)
                Suspend();
            Block = Block.None;
            dirty = true;
            return;
        }

        var fingerprint = Fingerprint();
        if (fingerprint != seen)
        {
            seen = fingerprint;
            Refresh();
        }
        var block = FindBlock(fingerprint);
        if (Block is Block.ModsOff or Block.NoPenumbra && block != Block)
            Refresh();
        Block = block;

        if (block != Block.None || working || !dirty || now - changedAt < Settle || now - lastRedraw < BetweenRedraws)
            return;
        dirty = false;
        working = true;
        var excluded = config.Excluded.Keys.ToHashSet();
        var options = new BoostOptions
        {
            Strength = Math.Clamp(config.Strength, 0f, 1f), CreaseDegrees = Math.Clamp(config.CreaseDegrees, 0f, 180f),
        };
        _ = Task.Run(() => Update(excluded, options, disposed.Token));
    }

    private Block FindBlock(long fingerprint)
    {
        try
        {
            if (!penumbra.ModsEnabled())
                return Block.ModsOff;
        }
        catch (Exception)
        {
            return Block.NoPenumbra;
        }
        if (fingerprint == 0)
            return Block.NotLoggedIn;
        if (config.WaitForCombat && condition[ConditionFlag.InCombat])
            return Block.Combat;
        if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.OccupiedInCutSceneEvent])
            return Block.Busy;
        return Block.None;
    }

    /// <summary>Changes when any of the five clothing models on the player changes. 0 when there is no character to see.</summary>
    private unsafe long Fingerprint()
    {
        var player = objects.LocalPlayer;
        if (player == null)
            return 0;
        var draw = ((GameObject*)player.Address)->DrawObject;
        if (draw == null)
            return 0;
        var body = (CharacterBase*)draw;
        if (body->Models == null)
            return 0;
        var hash = 17L;
        for (var i = 0; i < Math.Min(body->SlotCount, Wardrobe.Slots.Length); i++)
        {
            var model = body->Models[i];
            hash = unchecked(hash * 31 + (model == null ? 0 : (long)model->ModelResourceHandle));
        }
        return hash;
    }

    private async Task Update(HashSet<string> excluded, BoostOptions options, CancellationToken token)
    {
        try
        {
            var (resources, modRoot) = await framework.RunOnFrameworkThread(() => (penumbra.PlayerResources(), penumbra.ModDirectory()));
            if (string.IsNullOrWhiteSpace(modRoot) || !Directory.Exists(modRoot))
                throw new InvalidOperationException("Penumbra has no mod folder set.");
            var folderPath = Path.Combine(modRoot, ModFolder.Name);
            if (mod?.Root != folderPath)
            {
                mod = new ModFolder(folderPath);
                active = mod.Load();
            }
            if (active.Count > 0 && !File.Exists(Path.Combine(mod.Root, "meta.json")))
            {
                active = []; // deleted in Penumbra, so start over
                config.EnabledIn.Clear();
            }
            var worn = resources?.SelectMany(r => r.Value.Select(path => Wardrobe.Read(r.Key, path, mod.Root, excluded)))
                .OfType<WornPiece>().OrderBy(p => Array.IndexOf(Wardrobe.Slots, p.Slot)).ToArray() ?? [];
            if (worn.Length == 0)
            {
                Refresh(); // still being drawn
                return;
            }

            var version = data.GameData.Repositories.TryGetValue("ffxiv", out var repository) ? repository.Version : "";
            var key = $"{Wardrobe.CacheKey(version, options)}-{config.Generation.ToString(CultureInfo.InvariantCulture)}";
            var wanted = new Dictionary<string, string>();
            var rows = new List<Row>();
            foreach (var piece in worn)
            {
                token.ThrowIfCancellationRequested();
                var (status, problem, before, after) = ("", false, 0, 0);
                if (piece.Kind is PieceKind.Original or PieceKind.Smoothed)
                {
                    var relative = ModFolder.Relative(key, piece.GamePath);
                    var file = mod.Full(relative);
                    var counts = file + ".count";
                    if (!File.Exists(file) || !File.Exists(counts))
                    {
                        var result = data.GetFile(piece.GamePath) is { } original ? Booster.Run(original.Data, options) : null;
                        if (result?.Output is { } output)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                            await File.WriteAllBytesAsync(file, output, token);
                            await File.WriteAllTextAsync(counts, FormattableString.Invariant($"{result.Before!.Triangles} {result.After!.Triangles}"), token);
                        }
                        else
                        {
                            (status, problem) = (result?.Status == "refused" ? "Can't smooth this one" : "Failed its safety checks", true);
                            LastError = $"{piece.GamePath}: {result?.Code} {result?.Message ?? "not a base-game file"}";
                            log.Warning(LastError);
                        }
                    }
                    if (!problem)
                    {
                        var numbers = (await File.ReadAllTextAsync(counts, token)).Split(' ');
                        (before, after) = (int.Parse(numbers[0], CultureInfo.InvariantCulture), int.Parse(numbers[1], CultureInfo.InvariantCulture));
                        // A piece that was already in the mod and still shows the original is being overridden or ignored.
                        var ignored = piece.Kind == PieceKind.Original && !config.Suspended
                            && active.GetValueOrDefault(piece.GamePath) == relative;
                        wanted[piece.GamePath] = relative;
                        (status, problem) = ignored ? ("In the mod, not showing", true) : ("Smoothed", false);
                    }
                }
                else
                    status = piece.Kind switch
                    {
                        PieceKind.Modded => "Modded, left alone",
                        PieceKind.Excluded => "Excluded",
                        _ => "Nothing worn",
                    };
                rows.Add(new Row(piece, Name(piece), status, problem, before, after));
            }

            await framework.RunOnFrameworkThread(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!config.Enabled || showOriginal)
                    return;
                if (config.WaitForCombat && condition[ConditionFlag.InCombat])
                {
                    Refresh();
                    return;
                }
                var collection = penumbra.PlayerCollection();
                if (collection == Guid.Empty)
                    throw new InvalidOperationException("Your character has no Penumbra collection assigned.");

                // Entries made with other settings or an older game version are dropped.
                var current = active.Where(p => p.Value == ModFolder.Relative(key, p.Key)).ToDictionary(p => p.Key, p => p.Value);
                var next = Wardrobe.NewRedirects(current, wanted, excluded) ?? (current.Count != active.Count ? current : null);
                var enable = config.Suspended || !config.EnabledIn.Contains(collection);
                if (next == null && (!enable || active.Count == 0))
                    return;
                if (next != null)
                {
                    mod.Save(next);
                    penumbra.Load(ModFolder.Name);
                    active = next;
                }
                // Turned on once per collection. After that the user's own choice in Penumbra stands.
                if (enable)
                {
                    foreach (var one in config.Suspended ? config.EnabledIn.Append(collection).Distinct().ToArray() : [collection])
                        try { penumbra.SetEnabled(one, ModFolder.Name, true); }
                        catch (InvalidOperationException) when (one != collection) { config.EnabledIn.Remove(one); }
                    config.EnabledIn.Add(collection);
                    config.Suspended = false;
                    save();
                }
                lastRedraw = DateTime.UtcNow;
                penumbra.RedrawPlayer();
                mod.Prune(active, key);
            });
            Rows = rows;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            LastError = e.Message;
            log.Error(e, "Could not smooth the current gear.");
        }
        finally
        {
            working = false;
        }
    }

    private string Name(WornPiece piece)
    {
        if (names == null)
        {
            var found = new Dictionary<string, (string Name, int More)>();
            foreach (var item in data.GetExcelSheet<Item>())
            {
                if (item.EquipSlotCategory.RowId == 0 || item.EquipSlotCategory.ValueNullable is not { } c)
                    continue;
                var slot = c.Head == 1 ? "met" : c.Body == 1 ? "top" : c.Gloves == 1 ? "glv" : c.Legs == 1 ? "dwn" : c.Feet == 1 ? "sho" : null;
                var name = item.Name.ExtractText();
                var set = (int)(item.ModelMain & 0xFFFF);
                if (slot == null || set == 0 || name.Length == 0)
                    continue;
                var key = $"e{set:D4}_{slot}";
                found[key] = found.TryGetValue(key, out var now) ? (now.Name, now.More + 1) : (name, 0);
            }
            names = found.ToDictionary(f => f.Key, f => f.Value.More == 0 ? f.Value.Name : $"{f.Value.Name} (+{f.Value.More} alike)");
        }
        return names.GetValueOrDefault(piece.Item, piece.Item);
    }

    public void Dispose()
    {
        framework.Update -= Tick;
        disposed.Cancel(); // the mod stays, so the smoothing carries on without the plugin
    }
}
