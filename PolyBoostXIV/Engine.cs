using System.Collections.Concurrent;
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

internal enum Tone { Dim, Good, Warn }

/// <summary>One worn piece as the window shows it. Modded means a mod supplies the model.</summary>
internal sealed record Row(string Slot, string Item, string Name, string Status, Tone Tone, int TrianglesBefore, int TrianglesAfter,
    bool Modded = false, string Mod = "")
{
    public bool Smoothed => TrianglesAfter > 0 && Tone == Tone.Good;
}

internal enum Block { None, NoPenumbra, ModsOff, Combat, Busy, NotLoggedIn }

/// <summary>Watches what the character wears and keeps the smoothed models in place. Ticks on the framework thread.</summary>
internal sealed class Engine : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan BetweenRedraws = TimeSpan.FromSeconds(5);

    /// <summary>One of the two Penumbra mods, with what it currently redirects.</summary>
    private sealed class Layer(string name, int priority, HashSet<Guid> enabledIn)
    {
        public readonly string Name = name;
        public readonly int Priority = priority;
        public readonly HashSet<Guid> EnabledIn = enabledIn;
        public ModFolder? Folder;
        public Dictionary<string, string> Active = [];
    }

    /// <summary>The file a modded model was read from, and the mark of that version of it.</summary>
    private sealed record SourceFile(string Path, string Stamp, string Mod);

    private readonly Configuration config;
    private readonly Penumbra penumbra;
    private readonly IDataManager data;
    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly Action save;
    private readonly CancellationTokenSource disposed = new();

    // Low, so any mod of the user's that replaces the same model wins.
    private readonly Layer baseMod;
    // High, because it has to win over the mod its model was made from.
    private readonly Layer inclusions;
    // Only known for this run. Without its source, a redirect in the inclusions mod is dropped and made again.
    private readonly ConcurrentDictionary<string, SourceFile> sources = new();

    // Re-reading redraws the character, which makes other plugins change things, so it is not allowed to go on and on.
    private readonly RateLimit rereads = new(3, TimeSpan.FromMinutes(1));
    private string settingsMark = "";
    private bool settingsTouched, sourceEdited;
    private DateTime touchedAt;

    private Dictionary<string, string>? names;
    private long seen;
    private DateTime nextTick, changedAt = DateTime.UtcNow, lastRedraw;
    private bool dirty = true, working, showOriginal;
    private int modChanges;
    private Guid lastCollection;

    public IReadOnlyList<Row> Rows { get; private set; } = [];
    public Block Block { get; private set; }
    public string LastError { get; private set; } = "";
    public bool Working => working;
    public bool ShowOriginal => showOriginal;

    /// <summary>Set when mod settings changed too often to keep following them.</summary>
    public bool Held { get; private set; }

    public Engine(Configuration config, Penumbra penumbra, IDataManager data, IFramework framework, ICondition condition,
        IObjectTable objects, IPluginLog log, Action save)
    {
        (this.config, this.penumbra, this.data, this.framework, this.condition, this.objects, this.log)
            = (config, penumbra, data, framework, condition, objects, log);
        this.save = save;
        baseMod = new Layer(ModFolder.Name, -99, config.EnabledIn);
        inclusions = new Layer(ModFolder.InclusionsName, 9999, config.IncludedIn);
        penumbra.SettingChanged += OnModSettingChanged;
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

    /// <summary>Rebuilds what is worn from its source files.</summary>
    public void Restart()
    {
        showOriginal = false;
        sources.Clear();
        rereads.Reset();
        Held = false;
        config.Generation++;
        save();
        Refresh();
    }

    public long CacheBytes()
    {
        try
        {
            return new[] { baseMod, inclusions }.Where(l => l.Folder != null && Directory.Exists(l.Folder.FilesRoot))
                .Sum(l => new DirectoryInfo(l.Folder!.FilesRoot).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Empties the mods. What is worn is then built again.</summary>
    public void ClearCache()
    {
        if (working)
            return;
        try
        {
            foreach (var layer in new[] { baseMod, inclusions })
            {
                if (layer.Folder == null || !File.Exists(Path.Combine(layer.Folder.Root, "meta.json")))
                    continue;
                layer.Active = [];
                layer.Folder.Save(layer.Active);
                penumbra.Load(layer.Name);
                layer.Folder.Prune(layer.Active, null);
            }
        }
        catch (Exception e)
        {
            LastError = e.Message;
            log.Warning(e, "Could not clear saved models.");
        }
        Restart();
    }

    private void OnModSettingChanged(int change, Guid collection, string mod)
    {
        const int temporaryMod = 6, edited = 7, temporarySetting = 8;
        if (config.Included.Count == 0 || mod is ModFolder.Name or ModFolder.InclusionsName)
            return;
        // Sync plugins change temporary settings for other players all the time.
        if (change is temporaryMod or temporarySetting && collection != lastCollection)
            return;
        if (collection != Guid.Empty && lastCollection != Guid.Empty && collection != lastCollection)
            return;
        sourceEdited |= change == edited && sources.Values.Any(s => s.Mod == mod);
        settingsTouched = true;
        touchedAt = DateTime.UtcNow;
    }

    private string SettingsMark() => penumbra.SettingsMark(lastCollection, ModFolder.Name, ModFolder.InclusionsName);

    /// <summary>
    /// Glamourer and others set the same mod options again on every redraw, so a change message alone means nothing.
    /// Once things are quiet, included pieces are read again only if the settings really differ.
    /// </summary>
    private void CheckSettings()
    {
        if (!settingsTouched || working || DateTime.UtcNow - touchedAt < Settle)
            return;
        settingsTouched = false;
        var edited = sourceEdited;
        sourceEdited = false;
        try
        {
            var mark = SettingsMark();
            if (!edited && mark == settingsMark)
                return;
            settingsMark = mark;
            ForgetSources();
        }
        catch (Exception e)
        {
            log.Debug(e, "Could not read the mod settings.");
        }
    }

    /// <summary>What a mod supplies may have changed, so included pieces are read again.</summary>
    private void ForgetSources()
    {
        if (!rereads.Allow(DateTime.UtcNow))
        {
            if (!Held)
                log.Warning("Mod settings keep changing. Included pieces are not being re-read until Smooth again is pressed.");
            Held = true;
            return;
        }
        Held = false;
        modChanges++;
        sources.Clear();
        Refresh();
    }

    /// <summary>Turns the mods off, keeping them and their models, and redraws once.</summary>
    private void Suspend()
    {
        if (config.Suspended || config.EnabledIn.Count + config.IncludedIn.Count == 0)
            return;
        try
        {
            foreach (var layer in new[] { baseMod, inclusions })
                foreach (var collection in layer.EnabledIn.ToArray())
                    try { penumbra.SetEnabled(collection, layer.Name, false, layer.Priority); }
                    catch (InvalidOperationException) { layer.EnabledIn.Remove(collection); } // collection or mod deleted
            penumbra.RedrawPlayer();
            lastRedraw = DateTime.UtcNow;
            config.Suspended = true;
            save();
        }
        catch (Exception e)
        {
            log.Debug(e, "Penumbra is not there to turn the mods off.");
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

        CheckSettings();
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
        var plan = new Plan(config);
        _ = Task.Run(() => Update(plan, disposed.Token));
    }

    private Block FindBlock(long fingerprint)
    {
        try
        {
            if (!penumbra.ModsEnabled())
                return Block.ModsOff;
            if (fingerprint != 0 && config.Included.Count > 0)
            {
                var collection = penumbra.PlayerCollection();
                if (collection != lastCollection)
                {
                    if (lastCollection != Guid.Empty)
                        ForgetSources();
                    lastCollection = collection;
                }
            }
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

    /// <summary>Changes when any clothing or accessory model on the player changes. 0 when there is no character to see.</summary>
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

    /// <summary>The settings as they were when a pass started, so changing them mid-pass cannot mix two sets.</summary>
    private sealed class Plan(Configuration config)
    {
        private readonly float strength = config.Strength, crease = config.CreaseDegrees;
        private readonly int generation = config.Generation;
        private readonly Dictionary<string, (float, float)> items
            = config.Items.ToDictionary(i => i.Key, i => (i.Value.Strength, i.Value.CreaseDegrees));

        public readonly bool Accessories = config.Accessories;
        public readonly HashSet<string> Excluded = [.. config.Excluded.Keys];
        public readonly HashSet<string> Included = [.. config.Included.Where(i => i.Value.Enabled).Select(i => i.Key)];

        public BoostOptions Options(string item)
        {
            var (s, c) = items.TryGetValue(item, out var own) ? own : (strength, crease);
            return new BoostOptions { Strength = Math.Clamp(s, 0f, 1f), CreaseDegrees = Math.Clamp(c, 0f, 180f) };
        }

        public string Key(string gameVersion, string item)
            => $"{Wardrobe.CacheKey(gameVersion, Options(item))}-{generation.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>True when an item is not to be smoothed at all.</summary>
        public bool Skips(string slot, string item) => Excluded.Contains(item) || !Accessories && Wardrobe.IsAccessory(slot);
    }

    private static string? StampOf(string source)
    {
        if (!Path.IsPathRooted(source))
            return Wardrobe.SourceStamp(source, 0, 0); // a mod that swaps in another game file
        var file = new FileInfo(source);
        return file.Exists ? Wardrobe.SourceStamp(source, file.Length, file.LastWriteTimeUtc.Ticks) : null;
    }

    private async Task Update(Plan plan, CancellationToken token)
    {
        try
        {
            var changesAtStart = modChanges;
            var (resources, modRoot) = await framework.RunOnFrameworkThread(() =>
            {
                // Noted as the sources are first read, to compare against when something reports a change.
                if (sources.IsEmpty && plan.Included.Count > 0)
                {
                    lastCollection = penumbra.PlayerCollection();
                    settingsMark = SettingsMark();
                }
                return (penumbra.PlayerResources(), penumbra.ModDirectory());
            });
            if (string.IsNullOrWhiteSpace(modRoot) || !Directory.Exists(modRoot))
                throw new InvalidOperationException("Penumbra has no mod folder set.");
            Open(baseMod, modRoot);
            Open(inclusions, modRoot);

            var worn = resources?.SelectMany(r => r.Value.Select(path =>
                    Wardrobe.Read(r.Key, path, baseMod.Folder!.Root, inclusions.Folder!.Root, plan.Excluded)))
                .OfType<WornPiece>().OrderBy(p => Array.IndexOf(Wardrobe.Slots, p.Slot)).ToArray() ?? [];
            if (worn.Length == 0)
            {
                Refresh(); // still being drawn
                return;
            }

            var version = data.GameData.Repositories.TryGetValue("ffxiv", out var repository) ? repository.Version : "";
            var wanted = new Dictionary<string, string>();
            var wantedIncluded = new Dictionary<string, string>();
            var rows = new List<Row>();
            var again = false;
            foreach (var piece in worn)
            {
                token.ThrowIfCancellationRequested();
                var name = Name(piece);
                var modded = piece.Kind == PieceKind.Modded || piece.FromInclusions;
                var mod = modded ? ModName(modRoot, piece) : "";
                Row Plain(string status, Tone tone = Tone.Dim) => new(piece.Slot, piece.Item, name, status, tone, 0, 0, modded, mod);

                if (piece.Kind == PieceKind.Unworn)
                    rows.Add(Plain("Nothing worn"));
                else if (!plan.Accessories && Wardrobe.IsAccessory(piece.Slot))
                    rows.Add(Plain("Accessories are off"));
                else if (plan.Excluded.Contains(piece.Item))
                    rows.Add(Plain("Excluded"));
                else if (modded && !plan.Included.Contains(piece.Item))
                {
                    again |= piece.FromInclusions;
                    rows.Add(Plain("Modded, left alone"));
                }
                else if (modded)
                {
                    SourceFile? source;
                    if (!piece.FromInclusions)
                        source = StampOf(piece.Source) is { } stamp ? new SourceFile(piece.Source, stamp, mod) : null;
                    else if (sources.TryGetValue(piece.GamePath, out source) && StampOf(source.Path) != source.Stamp)
                        source = null;
                    if (source == null)
                    {
                        // Our redirect hides the mod, so it has to go before the mod's file can be read again.
                        sources.TryRemove(piece.GamePath, out _);
                        again = true;
                        rows.Add(Plain("Re-reading after a mod change"));
                        continue;
                    }
                    sources[piece.GamePath] = source;
                    var relative = ModFolder.Relative($"{plan.Key(version, piece.Item)}-m{source.Stamp}", piece.GamePath);
                    var built = await Build(inclusions, relative, piece, source.Path, plan.Options(piece.Item), token);
                    if (built is var (before, after))
                    {
                        wantedIncluded[piece.GamePath] = relative;
                        // Already redirected and the mod's own file still shows: something with a higher priority wins.
                        var ignored = !piece.FromInclusions && !config.Suspended
                            && inclusions.Active.GetValueOrDefault(piece.GamePath) == relative;
                        rows.Add(new Row(piece.Slot, piece.Item, name, ignored ? "In the mod, not showing" : "Smoothed",
                            ignored ? Tone.Warn : Tone.Good, before, after, true, ModName(modRoot, source.Path)));
                    }
                    else
                        rows.Add(Plain("Can't smooth this one", Tone.Warn));
                }
                else
                {
                    var relative = ModFolder.Relative(plan.Key(version, piece.Item), piece.GamePath);
                    var built = await Build(baseMod, relative, piece, piece.GamePath, plan.Options(piece.Item), token);
                    if (built is var (before, after))
                    {
                        var ignored = piece.Kind == PieceKind.Original && !config.Suspended
                            && baseMod.Active.GetValueOrDefault(piece.GamePath) == relative;
                        wanted[piece.GamePath] = relative;
                        rows.Add(new Row(piece.Slot, piece.Item, name, ignored ? "In the mod, not showing" : "Smoothed",
                            ignored ? Tone.Warn : Tone.Good, before, after));
                    }
                    else
                        rows.Add(Plain("Can't smooth this one", Tone.Warn));
                }
            }

            await framework.RunOnFrameworkThread(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!config.Enabled || showOriginal)
                    return;
                if (changesAtStart != modChanges || config.WaitForCombat && condition[ConditionFlag.InCombat])
                {
                    Refresh();
                    return;
                }
                Apply(plan, version, wanted, wantedIncluded);
                if (again)
                {
                    // Come back soon, so the unsmoothed model only shows briefly.
                    lastRedraw = DateTime.UtcNow - BetweenRedraws + TimeSpan.FromSeconds(2);
                    Refresh();
                }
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

    private static void Open(Layer layer, string modRoot)
    {
        var path = Path.Combine(modRoot, layer.Name);
        if (layer.Folder?.Root != path)
        {
            layer.Folder = new ModFolder(path, layer.Name);
            layer.Active = layer.Folder.Load();
        }
        if ((layer.Active.Count > 0 || layer.EnabledIn.Count > 0) && !File.Exists(Path.Combine(path, "meta.json")))
        {
            layer.Active = []; // deleted in Penumbra, so start over
            layer.EnabledIn.Clear();
        }
    }

    /// <summary>Makes sure the smoothed file exists. Returns its triangle counts, or null if the model cannot be smoothed.</summary>
    private async Task<(int Before, int After)?> Build(Layer layer, string relative, WornPiece piece, string source, BoostOptions options,
        CancellationToken token)
    {
        var file = layer.Folder!.Full(relative);
        var counts = file + ".count";
        if (!File.Exists(file) || !File.Exists(counts))
        {
            var original = Path.IsPathRooted(source) ? await File.ReadAllBytesAsync(source, token) : data.GetFile(source)?.Data;
            var result = original != null ? Booster.Run(original, options) : null;
            if (result?.Output is not { } output)
            {
                LastError = $"{piece.GamePath}: {result?.Code} {result?.Message ?? "the model could not be read"}";
                log.Warning(LastError);
                return null;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, output, token);
            await File.WriteAllTextAsync(counts, FormattableString.Invariant($"{result.Before!.Triangles} {result.After!.Triangles}"), token);
        }
        var numbers = (await File.ReadAllTextAsync(counts, token)).Split(' ');
        return (int.Parse(numbers[0], CultureInfo.InvariantCulture), int.Parse(numbers[1], CultureInfo.InvariantCulture));
    }

    /// <summary>Writes whatever changed in the two mods, turns them on where needed, and redraws once.</summary>
    private void Apply(Plan plan, string version, Dictionary<string, string> wanted, Dictionary<string, string> wantedIncluded)
    {
        var collection = penumbra.PlayerCollection();
        if (collection == Guid.Empty)
            throw new InvalidOperationException("Your character has no Penumbra collection assigned.");

        // Entries made with other settings, another game version or an unknown source are dropped.
        var changed = Write(baseMod, wanted, (path, file) => Wardrobe.Parse(path) is not var (slot, item, _)
            || plan.Skips(slot, item) || file != ModFolder.Relative(plan.Key(version, item), path));
        changed |= Write(inclusions, wantedIncluded, (path, file) => Wardrobe.Parse(path) is not var (slot, item, _)
            || plan.Skips(slot, item) || !plan.Included.Contains(item)
            || !sources.TryGetValue(path, out var source)
            || file != ModFolder.Relative($"{plan.Key(version, item)}-m{source.Stamp}", path));

        foreach (var layer in new[] { baseMod, inclusions })
        {
            var resume = config.Suspended && layer.EnabledIn.Count > 0;
            // Turned on once per collection. After that the user's own choice in Penumbra stands.
            var enable = layer.Active.Count > 0 && !layer.EnabledIn.Contains(collection);
            if (!resume && !enable)
                continue;
            foreach (var one in (resume ? layer.EnabledIn.ToArray() : []).Append(collection).Distinct().ToArray())
                try
                {
                    penumbra.SetEnabled(one, layer.Name, true, layer.Priority);
                    layer.EnabledIn.Add(one);
                }
                catch (InvalidOperationException) when (one != collection) { layer.EnabledIn.Remove(one); }
            changed = true;
        }

        if (!changed)
            return;
        config.Suspended = false;
        save();
        lastRedraw = DateTime.UtcNow;
        penumbra.RedrawPlayer();
        foreach (var layer in new[] { baseMod, inclusions })
            layer.Folder!.Prune(layer.Active, null);
    }

    private bool Write(Layer layer, Dictionary<string, string> wanted, Func<string, string, bool> drop)
    {
        if (Wardrobe.NewRedirects(layer.Active, wanted, drop) is not { } next)
            return false;
        layer.Folder!.Save(next);
        penumbra.Load(layer.Name);
        layer.Active = next;
        return true;
    }

    private static string ModName(string modRoot, WornPiece piece) => piece.FromInclusions ? "" : ModName(modRoot, piece.Source);

    /// <summary>The folder under Penumbra's mod folder that a file came from.</summary>
    private static string ModName(string modRoot, string source)
    {
        if (!Path.IsPathRooted(source))
            return "a file swap";
        var relative = Path.GetRelativePath(modRoot, source);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? "a temporary mod" : relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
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
                var slot = c.Head == 1 ? "met" : c.Body == 1 ? "top" : c.Gloves == 1 ? "glv" : c.Legs == 1 ? "dwn" : c.Feet == 1 ? "sho"
                    : c.Ears == 1 ? "ear" : c.Neck == 1 ? "nek" : c.Wrists == 1 ? "wrs" : c.FingerR == 1 || c.FingerL == 1 ? "rir" : null;
                var name = item.Name.ExtractText();
                var set = (int)(item.ModelMain & 0xFFFF);
                if (slot == null || set == 0 || name.Length == 0)
                    continue;
                var key = Wardrobe.ItemKey(set, slot);
                found[key] = found.TryGetValue(key, out var now) ? (now.Name, now.More + 1) : (name, 0);
            }
            names = found.ToDictionary(f => f.Key, f => f.Value.More == 0 ? f.Value.Name : $"{f.Value.Name} (+{f.Value.More} alike)");
        }
        return names.GetValueOrDefault(piece.Item, piece.Item);
    }

    public void Dispose()
    {
        framework.Update -= Tick;
        penumbra.SettingChanged -= OnModSettingChanged;
        disposed.Cancel();
        // The base-game mod stays, so that smoothing carries on without the plugin. Inclusions would go stale and hide
        // later changes to the mods they were made from, so they are emptied and made again next time.
        try
        {
            if (inclusions.Active.Count > 0 && inclusions.Folder != null)
            {
                inclusions.Folder.Save(new Dictionary<string, string>());
                penumbra.Load(inclusions.Name);
            }
        }
        catch (Exception e)
        {
            log.Debug(e, "Could not empty the inclusions mod.");
        }
    }
}
