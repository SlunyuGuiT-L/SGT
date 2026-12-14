using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GilLedger.UI;

public static class Theme
{
    public static readonly Vector4 Bg = Hex("#0B1510");
    public static readonly Vector4 Surface = Hex("#15271E");
    public static readonly Vector4 SurfaceRaised = Hex("#1B3127");
    public static readonly Vector4 SurfaceHover = Hex("#20392D");
    public static readonly Vector4 Line = Hex("#33463A");
    public static readonly Vector4 LineSoft = new(0.35f, 0.42f, 0.36f, 0.35f);
    public static readonly Vector4 Gold = Hex("#D4AE65");
    public static readonly Vector4 GoldBright = Hex("#F0D69A");
    public static readonly Vector4 GoldDim = Hex("#94753D");
    public static readonly Vector4 Ink = Hex("#F0E7D5");
    public static readonly Vector4 InkSoft = Hex("#B9AF9D");
    public static readonly Vector4 InkMuted = Hex("#7E7B6E");
    public static readonly Vector4 Expense = Hex("#E2A071");
    public static readonly Vector4 Income = Hex("#8FC6A0");
    public static readonly Vector4 Danger = Hex("#E27D6A");
    public static readonly Vector4 Shadow = new(0f, 0f, 0f, 0.28f);

    private static readonly (ImGuiCol Index, Vector4 Color)[] WindowColors =
    [
        (ImGuiCol.WindowBg, Bg),
        (ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.PopupBg, Hex("#17271F")),
        (ImGuiCol.Border, Line),
        (ImGuiCol.FrameBg, Hex("#1B2C23")),
        (ImGuiCol.FrameBgHovered, Hex("#22382C")),
        (ImGuiCol.FrameBgActive, Hex("#2A4335")),
        (ImGuiCol.TitleBg, Hex("#0D1B14")),
        (ImGuiCol.TitleBgActive, Hex("#152920")),
        (ImGuiCol.TitleBgCollapsed, Hex("#0B1510")),
        (ImGuiCol.Button, Hex("#20352A")),
        (ImGuiCol.ButtonHovered, Hex("#2B4738")),
        (ImGuiCol.ButtonActive, Hex("#355542")),
        (ImGuiCol.Header, new Vector4(0.83f, 0.68f, 0.40f, 0.16f)),
        (ImGuiCol.HeaderHovered, new Vector4(0.83f, 0.68f, 0.40f, 0.25f)),
        (ImGuiCol.HeaderActive, new Vector4(0.83f, 0.68f, 0.40f, 0.32f)),
        (ImGuiCol.Separator, Line),
        (ImGuiCol.ScrollbarBg, new Vector4(0, 0, 0, 0)),
        (ImGuiCol.ScrollbarGrab, new Vector4(0.83f, 0.68f, 0.40f, 0.25f)),
        (ImGuiCol.ScrollbarGrabHovered, new Vector4(0.83f, 0.68f, 0.40f, 0.45f)),
        (ImGuiCol.ScrollbarGrabActive, new Vector4(0.83f, 0.68f, 0.40f, 0.60f)),
        (ImGuiCol.CheckMark, GoldBright),
        (ImGuiCol.SliderGrab, Gold),
        (ImGuiCol.SliderGrabActive, GoldBright),
        (ImGuiCol.TextSelectedBg, new Vector4(0.83f, 0.68f, 0.40f, 0.28f)),
        (ImGuiCol.NavHighlight, Gold),
        (ImGuiCol.ModalWindowDimBg, new Vector4(0.02f, 0.04f, 0.03f, 0.72f)),
    ];

    private static readonly (ImGuiStyleVar Index, Vector2 Value)[] WindowVars =
    [
        (ImGuiStyleVar.WindowPadding, new Vector2(18f, 14f)),
        (ImGuiStyleVar.FramePadding, new Vector2(10f, 6f)),
        (ImGuiStyleVar.ItemSpacing, new Vector2(8f, 7f)),
        (ImGuiStyleVar.ItemInnerSpacing, new Vector2(6f, 4f)),
    ];

    public static void PushWindowStyle()
    {
        foreach (var (index, color) in WindowColors)
            ImGui.PushStyleColor(index, U32(color));
        foreach (var (index, value) in WindowVars)
            ImGui.PushStyleVar(index, value);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 9f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 9f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 7f);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }

    public static void PopWindowStyle()
    {
        ImGui.PopStyleVar(WindowVars.Length + 10);
        ImGui.PopStyleColor(WindowColors.Length);
    }

    public static void PushModalStyle()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg, U32(Hex("#15261E")));
        ImGui.PushStyleColor(ImGuiCol.Border, U32(GoldDim));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, U32(Hex("#182A21")));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, U32(Hex("#1D3026")));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, U32(Hex("#263E31")));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, U32(Hex("#2D4939")));
        ImGui.PushStyleColor(ImGuiCol.Text, U32(Ink));
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, U32(InkMuted));
        ImGui.PushStyleColor(ImGuiCol.Button, U32(Hex("#22382C")));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, U32(Hex("#2C4938")));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, U32(Hex("#365843")));
        ImGui.PushStyleColor(ImGuiCol.Separator, U32(Line));
        ImGui.PushStyleColor(ImGuiCol.ModalWindowDimBg, U32(new Vector4(0.01f, 0.025f, 0.018f, 0.72f)));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(20f, 18f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 7f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
    }

    public static void PopModalStyle()
    {
        ImGui.PopStyleVar(4);
        ImGui.PopStyleColor(13);
    }

    public static uint U32(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);

    public static Vector4 Alpha(this Vector4 color, float alpha) => new(color.X, color.Y, color.Z, alpha);

    public static Vector4 Mix(Vector4 a, Vector4 b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Vector4(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t,
            a.W + (b.W - a.W) * t);
    }

    public static Vector4 Hex(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 8)
        {
            var a = byte.Parse(hex[..2], NumberStyles.HexNumber);
            var r = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
            var g = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);
            var b = byte.Parse(hex.Substring(6, 2), NumberStyles.HexNumber);
            return new Vector4(r / 255f, g / 255f, b / 255f, a / 255f);
        }

        var red = byte.Parse(hex[..2], NumberStyles.HexNumber);
        var green = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
        var blue = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);
        return new Vector4(red / 255f, green / 255f, blue / 255f, 1f);
    }
}
