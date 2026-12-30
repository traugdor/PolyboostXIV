using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace PolyBoostXIV;

/// <summary>The window's own colours and spacing, so the user's Dalamud style does not change how it looks.</summary>
internal static class Theme
{
    public static readonly Vector4 Background = Rgb(0x10131a), Sidebar = Rgb(0x0b0e14), Surface = Rgb(0x171c26),
        Line = Rgb(0x262d3b), Track = Rgb(0x343c4c), Text = Rgb(0xe9eef6), Muted = Rgb(0x9aa6b8), Accent = Rgb(0x35c6f0),
        AccentHover = Rgb(0x62d4f5), OnAccent = Rgb(0x06222c), Good = Rgb(0x4fd69c), Warn = Rgb(0xf0c265);

    private static int colours, variables;

    private static Vector4 Rgb(uint v) => new((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f, 1f);

    public static float Px(float value) => value * ImGuiHelpers.GlobalScale;

    public static uint U32(Vector4 colour) => ImGui.GetColorU32(colour);

    public static void Push()
    {
        (colours, variables) = (0, 0);
        Colour(ImGuiCol.WindowBg, Background);
        Colour(ImGuiCol.ChildBg, Vector4.Zero);
        Colour(ImGuiCol.PopupBg, Surface);
        Colour(ImGuiCol.Border, Line);
        Colour(ImGuiCol.Text, Text);
        Colour(ImGuiCol.TextDisabled, Muted);
        Colour(ImGuiCol.Button, Surface);
        Colour(ImGuiCol.ButtonHovered, Line);
        Colour(ImGuiCol.ButtonActive, Track);
        Colour(ImGuiCol.FrameBg, Track);
        Colour(ImGuiCol.FrameBgHovered, Track);
        Colour(ImGuiCol.FrameBgActive, Track);
        Colour(ImGuiCol.SliderGrab, Accent);
        Colour(ImGuiCol.SliderGrabActive, AccentHover);
        Colour(ImGuiCol.Separator, Line);
        Colour(ImGuiCol.ScrollbarBg, Vector4.Zero);
        Colour(ImGuiCol.ScrollbarGrab, Track);
        Colour(ImGuiCol.ResizeGrip, Line);
        Colour(ImGuiCol.ResizeGripHovered, Accent);
        Colour(ImGuiCol.ResizeGripActive, Accent);

        Variable(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        Variable(ImGuiStyleVar.WindowRounding, Px(12));
        Variable(ImGuiStyleVar.WindowBorderSize, 1f);
        Variable(ImGuiStyleVar.ChildRounding, Px(10));
        Variable(ImGuiStyleVar.ChildBorderSize, 0f);
        Variable(ImGuiStyleVar.FrameRounding, Px(7));
        Variable(ImGuiStyleVar.FrameBorderSize, 0f);
        Variable(ImGuiStyleVar.FramePadding, new Vector2(Px(10), Px(5)));
        Variable(ImGuiStyleVar.ItemSpacing, new Vector2(Px(8), Px(7)));
        Variable(ImGuiStyleVar.GrabRounding, Px(6));
    }

    public static void Pop()
    {
        ImGui.PopStyleVar(variables);
        ImGui.PopStyleColor(colours);
    }

    private static void Colour(ImGuiCol target, Vector4 value)
    {
        ImGui.PushStyleColor(target, value);
        colours++;
    }

    private static void Variable(ImGuiStyleVar target, float value)
    {
        ImGui.PushStyleVar(target, value);
        variables++;
    }

    private static void Variable(ImGuiStyleVar target, Vector2 value)
    {
        ImGui.PushStyleVar(target, value);
        variables++;
    }
}
