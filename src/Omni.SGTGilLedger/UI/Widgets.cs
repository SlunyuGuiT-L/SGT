using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GilLedger.UI;

public static class Ui
{
    public static void Text(string text, Vector4 color) =>
        ImGui.TextColored(Theme.U32(color), text);

    public static void TextSoft(string text) => Text(text, Theme.InkSoft);

    public static void TextMuted(string text) => Text(text, Theme.InkMuted);

    public static void Kicker(string text)
    {
        ImGui.TextColored(Theme.U32(Theme.GoldDim), text.ToUpperInvariant());
    }

    public static void Heading(string text, float scale = 1.25f)
    {
        var size = ImGui.GetFontSize() * scale;
        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), size, pos, Theme.U32(Theme.Ink), text);
        ImGui.Dummy(new Vector2(ImGui.CalcTextSize(text).X * scale, ImGui.GetTextLineHeight() * scale));
    }

    public static void DrawText(ImDrawListPtr draw, Vector2 pos, Vector4 color, string text, float size = 0f)
    {
        var fontSize = size <= 0 ? ImGui.GetFontSize() : size;
        draw.AddText(ImGui.GetFont(), fontSize, pos, Theme.U32(color), text);
    }

    public static bool GoldButton(string label, Vector2 size, string id, bool enabled = true)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##gold-" + id, size);
        var hovered = enabled && ImGui.IsItemHovered();

        var draw = ImGui.GetWindowDrawList();
        var top = enabled ? (hovered ? Theme.Mix(Theme.Gold, Theme.GoldBright, 0.45f) : Theme.Gold) : Theme.Mix(Theme.Line, Theme.InkMuted, 0.25f);
        var bottom = enabled ? (hovered ? Theme.Gold : Theme.GoldDim) : Theme.Line;
        draw.AddRectFilledMultiColor(pos, pos + size, Theme.U32(top), Theme.U32(top), Theme.U32(bottom), Theme.U32(bottom));
        draw.AddRect(pos, pos + size, Theme.U32(enabled ? Theme.GoldBright.Alpha(0.55f) : Theme.Line), 7f);

        var textSize = ImGui.CalcTextSize(label);
        DrawText(draw, pos + (size - textSize) * 0.5f, enabled ? Theme.Bg : Theme.InkMuted, label);
        return clicked && enabled;
    }

    public static bool DarkButton(string label, Vector2 size, string id, bool enabled = true, bool primary = false)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##btn-" + id, size);
        var hovered = enabled && ImGui.IsItemHovered();
        var active = enabled && ImGui.IsItemActive();
        var draw = ImGui.GetWindowDrawList();

        var fill = !enabled
            ? Theme.Surface
            : primary
                ? (hovered ? Theme.Mix(Theme.GoldDim, Theme.Gold, 0.45f) : Theme.Mix(Theme.SurfaceHover, Theme.GoldDim, 0.35f))
                : (hovered ? Theme.SurfaceHover : Theme.SurfaceRaised);
        var border = !enabled
            ? Theme.LineSoft
            : primary
                ? Theme.Gold.Alpha(0.65f)
                : (hovered ? Theme.Gold.Alpha(0.45f) : Theme.Line);

        if (active)
            fill = Theme.Mix(fill, Theme.Gold, 0.08f);

        draw.AddRectFilled(pos, pos + size, Theme.U32(fill), 7f);
        draw.AddRect(pos, pos + size, Theme.U32(border), 7f);
        var textSize = ImGui.CalcTextSize(label);
        DrawText(draw, pos + (size - textSize) * 0.5f, enabled ? Theme.Ink : Theme.InkMuted, label);
        return clicked && enabled;
    }

    public static bool DangerButton(string label, Vector2 size, string id, bool enabled = true)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##danger-" + id, size);
        var hovered = enabled && ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var fill = enabled ? (hovered ? Theme.Danger.Alpha(0.24f) : Theme.Danger.Alpha(0.13f)) : Theme.Surface;
        var border = enabled ? Theme.Danger.Alpha(hovered ? 0.8f : 0.48f) : Theme.LineSoft;
        draw.AddRectFilled(pos, pos + size, Theme.U32(fill), 7f);
        draw.AddRect(pos, pos + size, Theme.U32(border), 7f);
        var textSize = ImGui.CalcTextSize(label);
        DrawText(draw, pos + (size - textSize) * 0.5f, enabled ? Theme.Danger : Theme.InkMuted, label);
        return clicked && enabled;
    }

    public static bool Tab(string label, bool active, float width)
    {
        var pos = ImGui.GetCursorScreenPos();
        var height = 34f;
        var clicked = ImGui.InvisibleButton("##tab-" + label, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        var textSize = ImGui.CalcTextSize(label);
        var textPos = pos + new Vector2((width - textSize.X) * 0.5f, (height - textSize.Y) * 0.5f);
        DrawText(draw, textPos, active ? Theme.GoldBright : hovered ? Theme.Ink : Theme.InkSoft, label);

        if (active)
        {
            draw.AddRectFilled(pos + new Vector2(8f, height - 2f), pos + new Vector2(width - 8f, height), Theme.U32(Theme.Gold), 1f);
        }
        else if (hovered)
        {
            draw.AddRectFilled(pos + new Vector2(8f, height - 1f), pos + new Vector2(width - 8f, height), Theme.U32(Theme.LineSoft), 1f);
        }

        return clicked;
    }

    public static bool Chip(string label, bool active, float width)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 26f);
        var clicked = ImGui.InvisibleButton("##chip-" + label, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        var fill = active ? Theme.Gold.Alpha(0.17f) : hovered ? Theme.SurfaceHover : Theme.Surface;
        var border = active ? Theme.Gold.Alpha(0.65f) : Theme.LineSoft;
        var textColor = active ? Theme.GoldBright : Theme.InkSoft;
        draw.AddRectFilled(pos, pos + size, Theme.U32(fill), 13f);
        draw.AddRect(pos, pos + size, Theme.U32(border), 13f);
        var textSize = ImGui.CalcTextSize(label);
        DrawText(draw, pos + (size - textSize) * 0.5f, textColor, label);
        return clicked;
    }

    public static bool Toggle(string id, bool value)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(38f, 21f);
        var clicked = ImGui.InvisibleButton("##toggle-" + id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        var track = value ? Theme.Gold.Alpha(hovered ? 0.85f : 0.65f) : Theme.Mix(Theme.SurfaceHover, Theme.Line, 0.5f);
        draw.AddRectFilled(pos, pos + size, Theme.U32(track), 11f);
        var knobX = value ? pos.X + size.X - 17f : pos.X + 3f;
        draw.AddCircleFilled(new Vector2(knobX + 7f, pos.Y + size.Y * 0.5f), 7.5f, Theme.U32(value ? Theme.Bg : Theme.InkSoft), 24);
        return clicked ? !value : value;
    }

    public static void Pill(string text, Vector4 foreground, Vector4 background, bool dot = false)
    {
        var textSize = ImGui.CalcTextSize(text);
        var height = 23f;
        var width = textSize.X + 18f + (dot ? 9f : 0f);
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, height), Theme.U32(background), height * 0.5f);
        var textX = pos.X + 9f;
        if (dot)
        {
            draw.AddCircleFilled(new Vector2(textX + 2.5f, pos.Y + height * 0.5f), 2.5f, Theme.U32(foreground), 12);
            textX += 9f;
        }

        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(textX, pos.Y + (height - textSize.Y) * 0.5f - 0.5f), Theme.U32(foreground), text);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void ProgressBar(float fraction, Vector2 size, Vector4 fill, Vector4 track)
    {
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, Theme.U32(track), size.Y * 0.5f);
        var clamped = Math.Clamp(fraction, 0f, 1f);
        if (clamped > 0.001f)
        {
            var width = Math.Max(size.Y, size.X * clamped);
            draw.AddRectFilled(pos, pos + new Vector2(width, size.Y), Theme.U32(fill), size.Y * 0.5f);
        }
        ImGui.Dummy(size);
    }

    public static void Coin(ImDrawListPtr draw, Vector2 center, float radius)
    {
        draw.AddCircleFilled(center, radius, Theme.U32(Theme.GoldDim), 40);
        draw.AddCircleFilled(center, radius * 0.87f, Theme.U32(Theme.Gold), 40);
        draw.AddCircle(center, radius * 0.74f, Theme.U32(Theme.GoldBright.Alpha(0.8f)), 40, 1f);
        draw.AddCircle(center, radius * 0.60f, Theme.U32(Theme.GoldDim.Alpha(0.7f)), 40, 1f);

        var text = "G";
        var textSize = ImGui.CalcTextSize(text);
        var scale = radius * 0.78f / Math.Max(1f, textSize.Y);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * scale, center - textSize * scale * 0.5f + new Vector2(0f, -0.5f), Theme.U32(Theme.Bg), text);
    }

    public static void Glyph(ImDrawListPtr draw, Vector2 center, float size, LedgerCategory category)
    {
        draw.AddCircleFilled(center, size * 0.5f, Theme.U32(category.Color.Alpha(0.16f)), 28);
        draw.AddCircle(center, size * 0.5f, Theme.U32(category.Color.Alpha(0.36f)), 28, 1f);
        var glyph = category.Glyph;
        var textSize = ImGui.CalcTextSize(glyph);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), center - textSize * 0.5f, Theme.U32(category.Color), glyph);
    }

    public static void Divider(Vector4? color = null, float inset = 0f)
    {
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X - inset * 2f;
        ImGui.GetWindowDrawList().AddLine(pos + new Vector2(inset, 1f), pos + new Vector2(width + inset, 1f), Theme.U32(color ?? Theme.LineSoft), 1f);
        ImGui.Dummy(new Vector2(1f, 9f));
    }

    public static void CardHead(string kicker, string title, string? right = null)
    {
        Kicker(kicker);
        ImGui.Spacing();
        var cursor = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 1.18f, cursor, Theme.U32(Theme.Ink), title);
        if (right is not null)
        {
            var rightSize = ImGui.CalcTextSize(right);
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.86f,
                new Vector2(cursor.X + ImGui.GetContentRegionAvail().X - rightSize.X * 0.86f, cursor.Y + 4f),
                Theme.U32(Theme.InkMuted), right);
        }
        ImGui.Dummy(new Vector2(1f, ImGui.GetTextLineHeight() * 1.18f));
    }

    public static string Truncate(string text, int max)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        return text.Length <= max ? text : text[..Math.Max(0, max - 1)] + "…";
    }

    public static void HelpTooltip(string text)
    {
        if (!ImGui.IsItemHovered())
            return;

        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(320f);
        ImGui.TextColored(Theme.U32(Theme.InkSoft), text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    public static bool IconTextButton(string glyph, string label, string id, Vector2 size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##icontext-" + id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var fill = hovered ? Theme.SurfaceHover : Theme.Surface;
        draw.AddRectFilled(pos, pos + size, Theme.U32(fill), 6f);
        draw.AddRect(pos, pos + size, Theme.U32(hovered ? Theme.Gold.Alpha(0.4f) : Theme.LineSoft), 6f);
        var text = $"{glyph}  {label}";
        var textSize = ImGui.CalcTextSize(text);
        DrawText(draw, pos + (size - textSize) * 0.5f, hovered ? Theme.GoldBright : Theme.InkSoft, text);
        return clicked;
    }
}
