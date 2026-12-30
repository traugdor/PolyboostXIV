using System.Numerics;
using Dalamud.Bindings.ImGui;
using static PolyBoostXIV.Theme;

namespace PolyBoostXIV;

/// <summary>The controls ImGui does not have in the window's style.</summary>
internal static class Widgets
{
    public static bool Switch(string id, ref bool on)
    {
        var size = new Vector2(Px(36), Px(20));
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        if (clicked)
            on = !on;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, U32(!on ? Track : ImGui.IsItemHovered() ? AccentHover : Accent), size.Y / 2);
        var knob = at + new Vector2(on ? size.X - size.Y / 2 : size.Y / 2, size.Y / 2);
        draw.AddCircleFilled(knob, size.Y / 2 - Px(2), U32(on ? OnAccent : Theme.Muted));
        return clicked;
    }

    public static bool Primary(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentHover);
        ImGui.PushStyleColor(ImGuiCol.Text, OnAccent);
        var clicked = ImGui.Button(label);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    public static void Muted(string text) => ImGui.TextColored(Theme.Muted, text);

    public static void Wrapped(Vector4 colour, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>
    /// A rounded panel that is as tall as what is drawn inside it. The contents go on a second draw channel, so the
    /// background can be drawn under them once their height is known.
    /// </summary>
    public static Card Panel(string title) => new(title);

    internal readonly struct Card : IDisposable
    {
        private readonly Vector2 start;
        private readonly float width;

        public Card(string title)
        {
            start = ImGui.GetCursorScreenPos();
            width = ImGui.GetContentRegionAvail().X;
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSplit(2);
            draw.ChannelsSetCurrent(1);
            ImGui.Indent(Px(12));
            ImGui.Dummy(new Vector2(0, Px(1)));
            Widgets.Muted(title);
            ImGui.Dummy(new Vector2(0, Px(1)));
        }

        /// <summary>Where the right edge of the contents is, in window coordinates.</summary>
        public float Right => start.X - ImGui.GetWindowPos().X + width - Px(12);

        public void Line()
        {
            var y = ImGui.GetCursorScreenPos().Y - Px(3);
            ImGui.GetWindowDrawList().AddLine(new Vector2(start.X, y), new Vector2(start.X + width, y), U32(Theme.Line));
        }

        public void Dispose()
        {
            ImGui.Dummy(new Vector2(0, Px(2)));
            ImGui.Unindent(Px(12));
            var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y);
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSetCurrent(0);
            draw.AddRectFilled(start, end, U32(Surface), Px(10));
            draw.AddRect(start, end, U32(Theme.Line), Px(10));
            draw.ChannelsMerge();
            ImGui.Dummy(new Vector2(0, Px(3)));
        }
    }
}
