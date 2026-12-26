using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace PolyBoostXIV;

internal sealed class MainWindow : Window
{
    private static readonly Vector4 Good = new(0.56f, 0.82f, 0.62f, 1f);
    private static readonly Vector4 Warn = new(0.91f, 0.77f, 0.45f, 1f);
    private static readonly Vector4 Dim = new(0.66f, 0.66f, 0.71f, 1f);
    private static readonly Dictionary<string, string> SlotNames = new()
    {
        ["met"] = "Head", ["top"] = "Body", ["glv"] = "Hands", ["dwn"] = "Legs", ["sho"] = "Feet",
    };

    private readonly Configuration config;
    private readonly Engine engine;
    private readonly Action save, openPenumbra;
    private long cacheBytes;
    private DateTime cacheCounted;

    public MainWindow(Configuration config, Engine engine, Action save, Action openPenumbra) : base("PolyBoostXIV")
    {
        (this.config, this.engine, this.save, this.openPenumbra) = (config, engine, save, openPenumbra);
        Size = new Vector2(620, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var enabled = config.Enabled;
        if (ImGui.Checkbox("Smooth my clothing", ref enabled))
        {
            config.Enabled = enabled;
            save();
            engine.Refresh();
        }
        ImGui.SameLine();
        var smoothed = engine.Rows.Count(r => r.Status == "Smoothed");
        if (!config.Enabled)
            ImGui.TextColored(Dim, "Off. The mod is turned off.");
        else if (engine.ShowOriginal)
            ImGui.TextColored(Warn, "Showing the originals.");
        else if (engine.Working)
            ImGui.TextColored(Dim, "Smoothing...");
        else
            ImGui.TextColored(Good, $"On. {smoothed} of {engine.Rows.Count} pieces smoothed.");

        if (config.Enabled)
            DrawBlock();

        if (!ImGui.BeginTabBar("tabs"))
            return;
        if (ImGui.BeginTabItem("Gear"))
        {
            DrawGear();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Settings"))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Excluded"))
        {
            DrawExcluded();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawBlock()
    {
        switch (engine.Block)
        {
            case Block.NoPenumbra:
                Warning("Penumbra is not running. PolyBoostXIV needs it to swap models in.");
                if (ImGui.Button("Check again")) engine.Refresh();
                break;
            case Block.ModsOff:
                Warning("\"Enable Mods\" is off in Penumbra, so smoothed models are ignored.");
                if (ImGui.Button("Open Penumbra")) openPenumbra();
                break;
            case Block.Combat:
                ImGui.TextColored(Dim, "Waiting for combat to end.");
                break;
            default:
                if (engine.Rows.Count > 0 && engine.Rows.All(r => r.Piece.Kind == PolyBoost.Core.PieceKind.Modded))
                    ImGui.TextColored(Dim, "Everything you are wearing is modded, so there is nothing to do.");
                break;
        }
    }

    private static void Warning(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Warn);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private void DrawGear()
    {
        if (ImGui.BeginTable("gear", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Smooth");
            ImGui.TableSetupColumn("Slot");
            ImGui.TableSetupColumn("Wearing", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Status");
            ImGui.TableHeadersRow();
            foreach (var row in engine.Rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var key = row.Piece.Item;
                var on = !config.Excluded.ContainsKey(key) && row.Piece.Kind is not (PolyBoost.Core.PieceKind.Modded or PolyBoost.Core.PieceKind.Unworn);
                ImGui.BeginDisabled(row.Piece.Kind is PolyBoost.Core.PieceKind.Modded or PolyBoost.Core.PieceKind.Unworn);
                if (ImGui.Checkbox($"##{row.Piece.Slot}{key}", ref on))
                {
                    if (on) config.Excluded.Remove(key);
                    else config.Excluded[key] = $"{SlotNames[row.Piece.Slot]}: {row.Name}";
                    save();
                    engine.Refresh();
                }
                ImGui.EndDisabled();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(SlotNames[row.Piece.Slot]);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Name);
                ImGui.TableNextColumn();
                ImGui.TextColored(row.Problem ? Warn : row.Status == "Smoothed" ? Good : Dim, row.Status);
            }
            ImGui.EndTable();
        }

        ImGui.BeginDisabled(!config.Enabled || engine.Working);
        if (ImGui.Button(engine.ShowOriginal ? "Show smoothed" : "Show original")) engine.SetShowOriginal(!engine.ShowOriginal);
        ImGui.SameLine();
        if (ImGui.Button("Smooth again")) engine.Restart();
        ImGui.EndDisabled();
        if (engine.Rows.Any(r => r.Problem))
        {
            ImGui.SameLine();
            if (ImGui.Button("Copy details")) ImGui.SetClipboardText(engine.LastError);
        }
        var before = engine.Rows.Sum(r => r.TrianglesBefore);
        if (before > 0)
            ImGui.TextColored(Dim, $"Triangles in smoothed pieces: {before:N0} to {engine.Rows.Sum(r => r.TrianglesAfter):N0}");
    }

    private void DrawSettings()
    {
        var strength = config.Strength * 100f;
        if (ImGui.SliderFloat("Smoothing strength", ref strength, 0f, 100f, "%.0f%%")) config.Strength = strength / 100f;
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
        ImGui.TextColored(Dim, "Lower it if armour looks puffy.");

        var crease = config.CreaseDegrees;
        if (ImGui.SliderFloat("Keep hard edges above", ref crease, 20f, 80f, "%.0f deg")) config.CreaseDegrees = crease;
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
        ImGui.TextColored(Dim, "Corners sharper than this stay sharp.");

        ImGui.TextUnformatted("Detail: one round (4x triangles).");

        var wait = config.WaitForCombat;
        if (ImGui.Checkbox("Wait until combat ends", ref wait))
        {
            config.WaitForCombat = wait;
            save();
        }
        ImGui.TextColored(Dim, "Smoothing redraws your character, so it should not happen mid-fight.");

        if (DateTime.UtcNow - cacheCounted > TimeSpan.FromSeconds(3))
            (cacheBytes, cacheCounted) = (engine.CacheBytes(), DateTime.UtcNow);
        ImGui.TextUnformatted($"Saved models: {cacheBytes / 1048576.0:F1} MB");
        ImGui.SameLine();
        ImGui.BeginDisabled(engine.Working);
        if (ImGui.Button("Clear"))
        {
            engine.ClearCache();
            cacheCounted = default;
        }
        ImGui.EndDisabled();
        ImGui.TextColored(Dim, "These are the PolyBoostXIV mod in Penumbra. They stay after you close the game.");
    }

    private void Changed()
    {
        save();
        engine.Refresh();
    }

    private void DrawExcluded()
    {
        if (config.Excluded.Count == 0)
            ImGui.TextColored(Dim, "Nothing excluded. Untick an item on the Gear tab to exclude it.");
        foreach (var (key, name) in config.Excluded.ToArray())
        {
            if (ImGui.Button($"Allow again##{key}"))
            {
                config.Excluded.Remove(key);
                save();
                engine.Refresh();
            }
            ImGui.SameLine();
            ImGui.TextUnformatted(name);
        }
    }
}
