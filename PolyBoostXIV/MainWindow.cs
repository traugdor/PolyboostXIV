using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using PolyBoost.Core;
using static PolyBoostXIV.Theme;

namespace PolyBoostXIV;

internal sealed class MainWindow : Window
{
    private enum Page { Gear, Inclusions, Excluded, Settings }

    private static readonly Dictionary<string, string> SlotNames = new()
    {
        ["met"] = "Head", ["top"] = "Body", ["glv"] = "Hands", ["dwn"] = "Legs", ["sho"] = "Feet",
        ["ear"] = "Earrings", ["nek"] = "Necklace", ["wrs"] = "Bracelets", ["rir"] = "Right ring", ["ril"] = "Left ring",
    };

    private static readonly (Page Page, FontAwesomeIcon Icon)[] Pages =
    [
        (Page.Gear, FontAwesomeIcon.Tshirt), (Page.Inclusions, FontAwesomeIcon.PlusCircle),
        (Page.Excluded, FontAwesomeIcon.Ban), (Page.Settings, FontAwesomeIcon.SlidersH),
    ];

    private readonly Configuration config;
    private readonly Engine engine;
    private readonly IUiBuilder ui;
    private readonly ITextureProvider textures;
    private readonly Action save, openPenumbra;
    private Page page;
    private string expanded = "";
    private long cacheBytes;
    private DateTime cacheCounted;

    public MainWindow(Configuration config, Engine engine, IUiBuilder ui, ITextureProvider textures, Action save, Action openPenumbra)
        : base("PolyBoostXIV", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        (this.config, this.engine, this.ui, this.textures, this.save, this.openPenumbra) = (config, engine, ui, textures, save, openPenumbra);
        Size = new Vector2(760, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(640, 420), MaximumSize = new Vector2(1400, 1400) };
    }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        DrawSidebar();
        ImGui.BeginGroup();
        DrawHeader();
        var footer = Px(34);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Px(16));
        if (ImGui.BeginChild("content", new Vector2(ImGui.GetContentRegionAvail().X - Px(16), ImGui.GetContentRegionAvail().Y - footer)))
        {
            if (config.Enabled)
                DrawBlock();
            switch (page)
            {
                case Page.Gear: DrawGear(); break;
                case Page.Inclusions: DrawInclusions(); break;
                case Page.Excluded: DrawExcluded(); break;
                default: DrawSettings(); break;
            }
        }
        ImGui.EndChild();
        DrawFooter();
        ImGui.EndGroup();
    }

    private void DrawSidebar()
    {
        var width = Px(180);
        var min = ImGui.GetWindowPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + new Vector2(width, ImGui.GetWindowHeight()), U32(Theme.Sidebar), Px(12), ImDrawFlags.RoundCornersLeft);
        draw.AddLine(min + new Vector2(width, 0), min + new Vector2(width, ImGui.GetWindowHeight()), U32(Line));

        ImGui.SetCursorPos(new Vector2(Px(12), Px(14)));
        ImGui.BeginGroup();
        var inner = width - Px(24);

        var at = ImGui.GetCursorScreenPos();
        var icon = textures.GetFromManifestResource(Assembly.GetExecutingAssembly(), "PolyBoostXIV.icon.png").GetWrapOrDefault();
        var side = new Vector2(Px(34));
        if (icon != null)
        {
            draw.AddRectFilled(at, at + side, U32(Vector4.One), Px(8));
            draw.AddImageRounded(icon.Handle, at, at + side, Vector2.Zero, Vector2.One, U32(Vector4.One), Px(8));
        }
        var nameAt = at + new Vector2(side.X + Px(9), (side.Y - ImGui.GetTextLineHeight()) / 2);
        draw.AddText(nameAt, U32(Text), "PolyBoost");
        draw.AddText(nameAt + new Vector2(ImGui.CalcTextSize("PolyBoost").X, 0), U32(Accent), "XIV");
        ImGui.Dummy(new Vector2(inner, side.Y));
        ImGui.Dummy(new Vector2(0, Px(4)));

        var box = ImGui.GetCursorScreenPos();
        var boxSize = new Vector2(inner, Px(38));
        draw.AddRectFilled(box, box + boxSize, U32(Surface), Px(10));
        draw.AddRect(box, box + boxSize, U32(Line), Px(10));
        draw.AddText(box + new Vector2(Px(11), (boxSize.Y - ImGui.GetTextLineHeight()) / 2), U32(Text),
            config.Enabled ? "Smoothing on" : "Smoothing off");
        ImGui.SetCursorScreenPos(box + new Vector2(boxSize.X - Px(46), Px(9)));
        var enabled = config.Enabled;
        if (Widgets.Switch("##enabled", ref enabled))
        {
            config.Enabled = enabled;
            save();
            engine.SetShowOriginal(false);
        }
        ImGui.SetCursorScreenPos(box + new Vector2(0, boxSize.Y + Px(10)));

        foreach (var (target, glyph) in Pages)
            Navigation(target, glyph, inner);
        ImGui.EndGroup();

        ImGui.SetCursorPos(new Vector2(Px(12), ImGui.GetWindowHeight() - Px(46)));
        ImGui.BeginGroup();
        Widgets.Muted("/polyboost on, off, compare");
        Widgets.Muted($"Version {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}");
        ImGui.EndGroup();

        ImGui.SetCursorPos(new Vector2(width, 0));
    }

    private void Navigation(Page target, FontAwesomeIcon glyph, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, Px(32));
        if (ImGui.InvisibleButton($"##page{target}", size))
            page = target;
        var draw = ImGui.GetWindowDrawList();
        var selected = page == target;
        if (selected || ImGui.IsItemHovered())
            draw.AddRectFilled(at, at + size, U32(Surface), Px(8));
        if (selected)
            draw.AddRect(at, at + size, U32(Line), Px(8));
        var colour = U32(selected ? Accent : Muted);
        var y = (size.Y - ImGui.GetTextLineHeight()) / 2;
        using (ui.IconFontFixedWidthHandle.Push())
            draw.AddText(at + new Vector2(Px(10), y), colour, glyph.ToIconString());
        draw.AddText(at + new Vector2(Px(36), y), colour, target.ToString());
    }

    private void DrawHeader()
    {
        var smoothed = engine.Rows.Count(r => r.Smoothed);
        var (title, text, colour) = page switch
        {
            Page.Gear when !config.Enabled => ("Gear", "Smoothing is off.", Muted),
            Page.Gear when engine.ShowOriginal => ("Gear", "Showing the originals.", Warn),
            Page.Gear when engine.Working => ("Gear", "Smoothing...", Muted),
            Page.Gear => ("Gear", $"What you are wearing now. {smoothed} {(smoothed == 1 ? "piece" : "pieces")} smoothed.", Muted),
            Page.Inclusions => ("Inclusions", "Modded pieces you have chosen to smooth.", Muted),
            Page.Excluded => ("Excluded", "Pieces that are never smoothed.", Muted),
            _ => ("Settings", "Used by every piece without its own settings.", Muted),
        };
        var left = ImGui.GetCursorPosX() + Px(16);
        ImGui.SetCursorPos(new Vector2(left, Px(14)));
        ImGui.SetWindowFontScale(1.25f);
        ImGui.TextUnformatted(title);
        ImGui.SetWindowFontScale(1f);
        ImGui.SetCursorPosX(left);
        ImGui.TextColored(colour, text);
        var next = ImGui.GetCursorPosY() + Px(4);

        ImGui.SetCursorPos(new Vector2(ImGui.GetWindowWidth() - Px(42), Px(12)));
        if (ImGui.Button("×##close", new Vector2(Px(28), Px(26))))
            IsOpen = false;
        ImGui.SetCursorPos(new Vector2(left - Px(16), next));
    }

    private void DrawFooter()
    {
        var top = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - Px(34);
        var x = ImGui.GetWindowPos().X + Px(180);
        ImGui.GetWindowDrawList().AddLine(new Vector2(x, top), new Vector2(ImGui.GetWindowPos().X + ImGui.GetWindowWidth(), top), U32(Line));
        var before = engine.Rows.Sum(r => r.TrianglesBefore);
        var (left, right) = page switch
        {
            Page.Gear => (before > 0 ? $"Triangles on you: {before:N0} to {engine.Rows.Sum(r => r.TrianglesAfter):N0}" : "",
                engine.Block == Block.NoPenumbra ? "Penumbra not found" : "Penumbra connected"),
            Page.Inclusions => ($"{config.Included.Count} included", $"Saved in the {ModFolder.InclusionsName} mod"),
            Page.Excluded => ($"{config.Excluded.Count} excluded", ""),
            _ => ("Changes apply when you release a slider", ""),
        };
        var y = ImGui.GetWindowHeight() - Px(25);
        ImGui.SetCursorPos(new Vector2(Px(196), y));
        Widgets.Muted(left);
        ImGui.SetCursorPos(new Vector2(ImGui.GetWindowWidth() - Px(26) - ImGui.CalcTextSize(right).X, y));
        Widgets.Muted(right);
    }

    private void DrawBlock()
    {
        if (engine.Held)
            Widgets.Wrapped(Warn, "Mod settings keep changing, so included pieces are not being re-read. "
                + "If one looks out of date, press Smooth again.");
        switch (engine.Block)
        {
            case Block.NoPenumbra:
                Widgets.Wrapped(Warn, "Penumbra is not running. PolyBoostXIV needs it to swap models in.");
                if (ImGui.Button("Check again")) engine.Refresh();
                break;
            case Block.ModsOff:
                Widgets.Wrapped(Warn, "\"Enable Mods\" is off in Penumbra, so smoothed models are ignored.");
                if (ImGui.Button("Open Penumbra")) openPenumbra();
                break;
            case Block.Combat:
                Widgets.Muted("Waiting for combat to end.");
                break;
        }
    }

    private void DrawGear()
    {
        var rows = engine.Rows;
        using (var card = Widgets.Panel("CLOTHING"))
        {
            var clothing = rows.Where(r => !Wardrobe.IsAccessory(r.Slot)).ToArray();
            if (clothing.Length == 0)
                Widgets.Muted("Nothing to show yet.");
            foreach (var row in clothing)
                GearRow(card, row);
        }
        using (var card = Widgets.Panel("ACCESSORIES"))
        {
            foreach (var slot in Wardrobe.Slots.Where(Wardrobe.IsAccessory))
                GearRow(card, rows.FirstOrDefault(r => r.Slot == slot) ?? new Row(slot, "", "Nothing worn", "", Tone.Dim, 0, 0));
        }

        ImGui.BeginDisabled(!config.Enabled || engine.Working);
        if (Widgets.Primary(engine.ShowOriginal ? "Show smoothed" : "Show original")) engine.SetShowOriginal(!engine.ShowOriginal);
        ImGui.SameLine();
        if (ImGui.Button("Smooth again")) engine.Restart();
        ImGui.EndDisabled();
        if (rows.Any(r => r.Tone == Tone.Warn))
        {
            ImGui.SameLine();
            if (ImGui.Button("Copy details")) ImGui.SetClipboardText(engine.LastError);
        }
    }

    private void GearRow(Widgets.Card card, Row row)
    {
        card.Line();
        ImGui.PushID(row.Slot);
        var worn = row.Item.Length > 0 && row.Status != "Nothing worn";
        var included = config.Included.TryGetValue(row.Item, out var inclusion) && inclusion.Enabled;
        var leftAlone = row.Modded && !included && !config.Excluded.ContainsKey(row.Item);
        var x = ImGui.GetCursorPosX();

        if (worn && !leftAlone)
        {
            var on = !config.Excluded.ContainsKey(row.Item);
            if (Widgets.Switch("##smooth", ref on))
                SetExcluded(row, !on);
        }
        else
            ImGui.Dummy(new Vector2(Px(36), Px(20)));

        ImGui.SameLine(x + Px(46));
        ImGui.AlignTextToFramePadding();
        Widgets.Muted(SlotNames[row.Slot]);
        ImGui.SameLine(x + Px(130));
        ImGui.TextUnformatted(worn ? row.Name : "Nothing worn");
        if (worn && config.Items.ContainsKey(row.Item))
        {
            ImGui.SameLine();
            ImGui.TextColored(Accent, "(custom)");
        }

        if (worn)
        {
            var status = leftAlone ? "Modded, left alone" : row.Status;
            var buttonWidth = leftAlone ? ImGui.CalcTextSize("Include").X + Px(20) : Px(30);
            ImGui.SameLine(card.Right - buttonWidth - Px(8) - ImGui.CalcTextSize(status).X);
            ImGui.TextColored(row.Tone switch { Tone.Good => Good, Tone.Warn => Warn, _ => Muted }, status);
            ImGui.SameLine(card.Right - buttonWidth);
            if (leftAlone)
            {
                if (ImGui.Button("Include"))
                    Include(row);
            }
            else if (ImGui.Button("...", new Vector2(buttonWidth, 0)))
                expanded = expanded == row.Slot ? "" : row.Slot;
            if (expanded == row.Slot && !leftAlone)
                ItemPanel(row.Item, card);
        }
        ImGui.PopID();
    }

    private void ItemPanel(string item, Widgets.Card card)
    {
        var custom = config.Items.TryGetValue(item, out var own);
        var strength = (own?.Strength ?? config.Strength) * 100f;
        var crease = own?.CreaseDegrees ?? config.CreaseDegrees;
        var width = card.Right - ImGui.GetCursorPosX() - Px(150);

        ItemSettings Own() => config.Items.TryGetValue(item, out var now) ? now
            : config.Items[item] = new ItemSettings { Strength = config.Strength, CreaseDegrees = config.CreaseDegrees };

        if (Slider("Strength", ref strength, 0f, 100f, "%.0f%%", width)) Own().Strength = strength / 100f;
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
        if (Slider("Hard edges above", ref crease, 20f, 80f, "%.0f deg", width)) Own().CreaseDegrees = crease;
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();

        Widgets.Muted(custom ? "This item has its own settings." : "This item uses the global settings.");
        if (custom)
        {
            ImGui.SameLine(card.Right - ImGui.CalcTextSize("Use global settings").X - Px(20));
            if (ImGui.Button("Use global settings"))
            {
                config.Items.Remove(item);
                Changed();
            }
        }
    }

    private static bool Slider(string label, ref float value, float min, float max, string format, float width)
    {
        var x = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        Widgets.Muted(label);
        ImGui.SameLine(x + Px(140));
        ImGui.SetNextItemWidth(width);
        return ImGui.SliderFloat($"##{label}", ref value, min, max, format);
    }

    private void SetExcluded(Row row, bool excluded)
    {
        if (excluded)
            config.Excluded[row.Item] = $"{SlotName(row.Item, row.Slot)}: {row.Name}";
        else
            config.Excluded.Remove(row.Item);
        Changed();
    }

    private static string SlotName(string item, string slot) => item.EndsWith("_rin", StringComparison.Ordinal) ? "Rings" : SlotNames[slot];

    private void Include(Row row)
    {
        config.Included[row.Item] = new Inclusion { Name = row.Name, Slot = SlotName(row.Item, row.Slot), Mod = row.Mod };
        Changed();
    }

    private void DrawInclusions()
    {
        using (var card = Widgets.Panel("INCLUDED"))
        {
            if (config.Included.Count == 0)
                Widgets.Muted("Nothing included.");
            foreach (var (key, inclusion) in config.Included.ToArray())
            {
                card.Line();
                ImGui.PushID(key);
                var x = ImGui.GetCursorPosX();
                var on = inclusion.Enabled;
                if (Widgets.Switch("##on", ref on))
                {
                    inclusion.Enabled = on;
                    Changed();
                }
                ImGui.SameLine(x + Px(46));
                ImGui.BeginGroup();
                ImGui.TextUnformatted($"{inclusion.Name}  ·  {inclusion.Slot}");
                Widgets.Muted($"From mod: {inclusion.Mod}");
                ImGui.EndGroup();

                var row = engine.Rows.FirstOrDefault(r => r.Item == key);
                var status = !inclusion.Enabled ? "Paused" : row?.Status ?? "Not worn";
                var remove = ImGui.CalcTextSize("Remove").X + Px(20);
                ImGui.SameLine(card.Right - remove - Px(8) - ImGui.CalcTextSize(status).X);
                ImGui.TextColored(row?.Tone switch { Tone.Good => Good, Tone.Warn => Warn, _ => Muted }, status);
                ImGui.SameLine(card.Right - remove);
                if (ImGui.Button("Remove"))
                {
                    config.Included.Remove(key);
                    Changed();
                }
                ImGui.PopID();
            }
        }

        var offered = engine.Rows.Where(r => r.Modded && !config.Included.ContainsKey(r.Item) && !config.Excluded.ContainsKey(r.Item))
            .ToArray();
        using (var card = Widgets.Panel("WEARING NOW, MODDED, NOT INCLUDED"))
        {
            if (offered.Length == 0)
                Widgets.Muted("Nothing modded to add.");
            foreach (var row in offered)
            {
                card.Line();
                ImGui.PushID(row.Slot);
                var x = ImGui.GetCursorPosX();
                ImGui.AlignTextToFramePadding();
                Widgets.Muted(SlotNames[row.Slot]);
                ImGui.SameLine(x + Px(90));
                ImGui.TextUnformatted(row.Name);
                var button = ImGui.CalcTextSize("Include").X + Px(20);
                ImGui.SameLine(card.Right - button - Px(8) - ImGui.CalcTextSize(row.Mod).X);
                Widgets.Muted(row.Mod);
                ImGui.SameLine(card.Right - button);
                if (Widgets.Primary("Include"))
                    Include(row);
                ImGui.PopID();
            }
        }
        Widgets.Wrapped(Muted, "You can add a piece only while wearing it. Smoothed copies of other people's mods are for your own use. "
            + "Sync plugins may send them to people paired with you.");
    }

    private void DrawExcluded()
    {
        using (var card = Widgets.Panel("EXCLUDED"))
        {
            if (config.Excluded.Count == 0)
                Widgets.Muted("Nothing excluded.");
            foreach (var (key, name) in config.Excluded.ToArray())
            {
                card.Line();
                ImGui.PushID(key);
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(name);
                ImGui.SameLine(card.Right - ImGui.CalcTextSize("Allow again").X - Px(20));
                if (ImGui.Button("Allow again"))
                {
                    config.Excluded.Remove(key);
                    Changed();
                }
                ImGui.PopID();
            }
        }
        Widgets.Muted("Turn off a piece on the Gear page to add it here.");
    }

    private void DrawSettings()
    {
        using (var card = Widgets.Panel("SMOOTHING"))
        {
            var width = card.Right - ImGui.GetCursorPosX() - Px(150);
            var strength = config.Strength * 100f;
            if (Slider("Strength", ref strength, 0f, 100f, "%.0f%%", width)) config.Strength = strength / 100f;
            if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
            Widgets.Muted("Lower it if armour looks puffy.");

            var crease = config.CreaseDegrees;
            if (Slider("Hard edges above", ref crease, 20f, 80f, "%.0f deg", width)) config.CreaseDegrees = crease;
            if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
            Widgets.Muted("Corners sharper than this stay sharp.");
        }

        using (var card = Widgets.Panel("BEHAVIOUR"))
        {
            var wait = config.WaitForCombat;
            if (Option(card, "Wait until combat ends", "Smoothing redraws your character.", ref wait))
            {
                config.WaitForCombat = wait;
                save();
            }
            var accessories = config.Accessories;
            if (Option(card, "Smooth accessories", "Earrings, necklace, bracelets and rings.", ref accessories))
            {
                config.Accessories = accessories;
                Changed();
            }
        }

        using (var card = Widgets.Panel("STORAGE"))
        {
            if (DateTime.UtcNow - cacheCounted > TimeSpan.FromSeconds(3))
                (cacheBytes, cacheCounted) = (engine.CacheBytes(), DateTime.UtcNow);
            card.Line();
            ImGui.BeginGroup();
            ImGui.TextUnformatted($"Saved models: {cacheBytes / 1048576.0:F1} MB");
            Widgets.Muted("Kept as Penumbra mods, even after you close the game.");
            ImGui.EndGroup();
            ImGui.SameLine(card.Right - ImGui.CalcTextSize("Clear").X - Px(20));
            ImGui.BeginDisabled(engine.Working);
            if (ImGui.Button("Clear"))
            {
                engine.ClearCache();
                cacheCounted = default;
            }
            ImGui.EndDisabled();
        }
    }

    private static bool Option(Widgets.Card card, string title, string detail, ref bool on)
    {
        card.Line();
        ImGui.BeginGroup();
        ImGui.TextUnformatted(title);
        Widgets.Muted(detail);
        ImGui.EndGroup();
        ImGui.SameLine(card.Right - Px(36));
        return Widgets.Switch($"##{title}", ref on);
    }

    private void Changed()
    {
        save();
        engine.Refresh();
    }
}
