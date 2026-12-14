using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GilLedger.UI;

public sealed class FloatingWindow : Window
{
    private static readonly Vector2 ExpandedSize = new(312f, 334f);
    private static readonly Vector2 CollapsedSize = new(60f, 60f);
    private static readonly Vector2 DefaultPosition = new(1260f, 140f);

    private readonly Plugin plugin;
    private readonly MainWindow host;
    private bool resetPositionPending;
    private bool clampOnExpandPending;

    public FloatingWindow(Plugin plugin, MainWindow host)
        : base("金币账簿浮窗###GilLedgerFloat")
    {
        this.plugin = plugin;
        this.host = host;

        Size = ExpandedSize;
        SizeCondition = ImGuiCond.FirstUseEver;
        Position = DefaultPosition;
        PositionCondition = ImGuiCond.FirstUseEver;
        Flags = ImGuiWindowFlags.NoTitleBar
                | ImGuiWindowFlags.NoResize
                | ImGuiWindowFlags.NoScrollbar
                | ImGuiWindowFlags.NoBackground
                | ImGuiWindowFlags.NoCollapse;
        BgAlpha = 0f;
        IsTopMost = true;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    public void SetCollapsed(bool collapsed)
    {
        if (plugin.Configuration.FloatingCollapsed == collapsed)
            return;

        plugin.Configuration.FloatingCollapsed = collapsed;
        plugin.Configuration.Save();
        if (!collapsed)
            clampOnExpandPending = true;
    }

    public void ResetPosition()
    {
        resetPositionPending = true;
        clampOnExpandPending = false;
    }

    public override void Draw()
    {
        var collapsed = plugin.Configuration.FloatingCollapsed;
        var size = collapsed ? CollapsedSize : ExpandedSize;

        ImGui.SetWindowSize(size, ImGuiCond.Always);
        Size = size;

        if (resetPositionPending)
        {
            resetPositionPending = false;
            ImGui.SetWindowPos(DefaultPosition);
        }

        if (collapsed)
        {
            DrawCollapsed();
            return;
        }

        if (clampOnExpandPending)
        {
            clampOnExpandPending = false;
            ClampToViewport(size);
        }

        DrawExpanded();
    }

    private void DrawCollapsed()
    {
        var pos = ImGui.GetWindowPos();
        var draw = ImGui.GetWindowDrawList();
        var center = pos + new Vector2(30f, 30f);

        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton("##expandFloat", CollapsedSize);
        var hovered = ImGui.IsItemHovered();

        draw.AddCircleFilled(center + new Vector2(0f, 2f), 28f,
            Theme.U32(new Vector4(0f, 0f, 0f, 0.32f)), 48);
        if (hovered)
            draw.AddCircleFilled(center, 27f, Theme.U32(Theme.Gold.Alpha(0.16f)), 48);
        Ui.Coin(draw, center, 22f);
        draw.AddCircle(center, 24f, Theme.U32(Theme.GoldBright.Alpha(hovered ? 0.85f : 0.4f)), 48, hovered ? 2f : 1f);

        if (hovered)
        {
            var todayExpense = Analytics.ForDay(plugin.Ledger.Document.Entries, DateTime.Today, LedgerKind.Expense)
                .Sum(entry => entry.Amount);
            var todayIncome = Analytics.ForDay(plugin.Ledger.Document.Entries, DateTime.Today, LedgerKind.Income)
                .Sum(entry => entry.Amount);
            ImGui.SetTooltip($"金币账簿\n今日花销 −{todayExpense:N0} G · 进账 +{todayIncome:N0} G\n左键展开");
        }

        if (clicked)
            SetCollapsed(false);
    }

    private void DrawExpanded()
    {
        var pos = ImGui.GetWindowPos();
        var draw = ImGui.GetWindowDrawList();
        var size = ExpandedSize;
        var entries = plugin.Ledger.Document.Entries;
        var balance = host.CurrentBalanceValue();
        var todayExpense = Analytics.ForDay(entries, DateTime.Today, LedgerKind.Expense).Sum(entry => entry.Amount);
        var todayIncome = Analytics.ForDay(entries, DateTime.Today, LedgerKind.Income).Sum(entry => entry.Amount);
        var month = FirstOfMonth(DateTime.Today);
        var monthTotal = Analytics.ForMonth(entries, month, LedgerKind.Expense).Sum(entry => entry.Amount);
        var monthIncome = Analytics.ForMonth(entries, month, LedgerKind.Income).Sum(entry => entry.Amount);
        var budget = plugin.Configuration.MonthlyBudget;

        draw.AddRectFilled(pos + new Vector2(1f, 1f), pos + size - new Vector2(1f, 1f),
            Theme.U32(Theme.Bg.Alpha(0.975f)), 12f);
        draw.AddRectFilledMultiColor(pos + new Vector2(1f, 1f), pos + new Vector2(size.X - 1f, 48f),
            Theme.U32(Theme.Mix(Theme.SurfaceRaised, Theme.Bg, 0.25f)),
            Theme.U32(Theme.Mix(Theme.SurfaceRaised, Theme.Bg, 0.25f)),
            Theme.U32(Theme.Bg.Alpha(0.0f)),
            Theme.U32(Theme.Bg.Alpha(0.0f)));
        draw.AddRect(pos + new Vector2(1f, 1f), pos + size - new Vector2(1f, 1f),
            Theme.U32(Theme.Gold.Alpha(0.35f)), 12f);
        draw.AddLine(pos + new Vector2(12f, 48f), pos + new Vector2(size.X - 12f, 48f),
            Theme.U32(Theme.Gold.Alpha(0.22f)), 1f);

        ImGui.SetCursorScreenPos(pos + new Vector2(6f, 6f));
        ImGui.InvisibleButton("##floatDrag", new Vector2(size.X - 70f, 36f));
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);

        Ui.Coin(draw, pos + new Vector2(24f, 23f), 11.5f);
        draw.AddText(ImGui.GetFont(), 14f, pos + new Vector2(42f, 9f), Theme.U32(Theme.Ink), "金币账簿");
        draw.AddText(ImGui.GetFont(), 8.5f, pos + new Vector2(42f, 27f), Theme.U32(Theme.GoldDim), "GIL LEDGER · FLOAT");

        if (SmallIconButton("floatCollapse", pos + new Vector2(size.X - 54f, 12f), "−", "折叠成金币按钮"))
            SetCollapsed(true);
        if (SmallIconButton("floatClose", pos + new Vector2(size.X - 30f, 12f), "×", "关闭悬浮窗（可从账簿重新打开）"))
        {
            plugin.SetFloatingVisible(false);
            return;
        }

        draw.AddText(ImGui.GetFont(), 9.5f, pos + new Vector2(16f, 53f), Theme.U32(Theme.InkMuted), "金库余额  CURRENT GIL");
        var balanceText = Analytics.FormatGil(balance);
        var balanceWidth = ImGui.CalcTextSize(balanceText).X * 25f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 25f, pos + new Vector2(15f, 65f), Theme.U32(Theme.GoldBright), balanceText);
        draw.AddText(ImGui.GetFont(), 10f, pos + new Vector2(17f + balanceWidth, 76f), Theme.U32(Theme.InkMuted), "G");

        draw.AddLine(pos + new Vector2(size.X * 0.51f, 101f), pos + new Vector2(size.X * 0.51f, 139f),
            Theme.U32(Theme.LineSoft.Alpha(0.55f)), 1f);
        DrawStat(draw, pos + new Vector2(16f, 101f), "TODAY · 今日花销", $"{todayExpense:N0} G",
            $"{todayIncome:N0} G");
        DrawStat(draw, pos + new Vector2(size.X * 0.55f, 101f), "MONTH · 本月花销", $"{monthTotal:N0} G",
            $"{monthIncome:N0} G");

        if (budget > 0)
        {
            var remaining = budget - monthTotal;
            var fraction = (float)monthTotal / budget;
            draw.AddText(ImGui.GetFont(), 9f, pos + new Vector2(16f, 146f), Theme.U32(Theme.InkMuted), "本月预算");
            var budgetText = remaining >= 0 ? $"剩余 {remaining:N0} G" : $"超出 {-remaining:N0} G";
            var budgetWidth = ImGui.CalcTextSize(budgetText).X * 9f / ImGui.GetFontSize();
            draw.AddText(ImGui.GetFont(), 9f, pos + new Vector2(size.X - 16f - budgetWidth, 146f),
                Theme.U32(remaining >= 0 ? Theme.InkSoft : Theme.Danger), budgetText);
            draw.AddRectFilled(pos + new Vector2(16f, 159f), pos + new Vector2(size.X - 16f, 162f),
                Theme.U32(Theme.LineSoft.Alpha(0.5f)), 2f);
            draw.AddRectFilled(pos + new Vector2(16f, 159f),
                pos + new Vector2(16f + (size.X - 32f) * Math.Clamp(fraction, 0f, 1f), 162f),
                Theme.U32(fraction > 1f ? Theme.Danger : fraction > 0.85f ? Theme.Expense : Theme.Gold), 2f);
        }
        else
        {
            draw.AddText(ImGui.GetFont(), 9f, pos + new Vector2(16f, 146f), Theme.U32(Theme.InkMuted), "本月预算未设置");
        }

        var dividerY = budget > 0 ? 173f : 161f;
        draw.AddLine(pos + new Vector2(12f, dividerY), pos + new Vector2(size.X - 12f, dividerY),
            Theme.U32(Theme.LineSoft.Alpha(0.45f)), 1f);
        draw.AddText(ImGui.GetFont(), 10f, pos + new Vector2(16f, dividerY + 7f),
            Theme.U32(Theme.InkSoft), "最近流水");

        if (SmallTextButton("floatHistory", pos + new Vector2(size.X - 54f, dividerY + 5f), "全部", "打开完整账簿"))
        {
            host.ShowPage("ledger");
            return;
        }

        var recent = entries
            .Where(entry => !entry.Excluded)
            .OrderByDescending(entry => entry.TimeUtc)
            .Take(3)
            .ToList();

        if (recent.Count == 0)
        {
            draw.AddText(ImGui.GetFont(), 9.5f, pos + new Vector2(16f, dividerY + 27f),
                Theme.U32(Theme.InkMuted), "还没有流水，点击下方补记。");
        }
        else
        {
            for (var i = 0; i < recent.Count; i++)
                DrawRecentEntry(recent[i], pos + new Vector2(10f, dividerY + 20f + i * 29f), size.X - 20f);
        }

        var buttonY = size.Y - 42f;
        ImGui.SetCursorScreenPos(pos + new Vector2(16f, buttonY));
        if (Ui.GoldButton("＋ 记一笔", new Vector2(96f, 28f), "floatAdd"))
        {
            host.OpenNewEntry();
            return;
        }

        ImGui.SetCursorScreenPos(pos + new Vector2(120f, buttonY));
        if (Ui.DarkButton("打开账簿", new Vector2(84f, 28f), "floatOpen"))
            host.ShowPage("overview");

        var hint = "拖动标题移动";
        var hintWidth = ImGui.CalcTextSize(hint).X * 8.5f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 8.5f,
            pos + new Vector2(size.X - hintWidth - 14f, buttonY + 10f),
            Theme.U32(Theme.InkMuted.Alpha(0.7f)), hint);
    }

    private static void DrawStat(ImDrawListPtr draw, Vector2 pos, string label, string expense, string income)
    {
        draw.AddText(ImGui.GetFont(), 9f, pos, Theme.U32(Theme.InkMuted), label);
        draw.AddText(ImGui.GetFont(), 14f, pos + new Vector2(0f, 12f), Theme.U32(Theme.Expense), $"−{expense}");
        draw.AddText(ImGui.GetFont(), 8.5f, pos + new Vector2(0f, 31f), Theme.U32(Theme.Income), $"进账 +{income}");
    }

    private void DrawRecentEntry(LedgerEntry entry, Vector2 pos, float width)
    {
        ImGui.PushID("float-" + entry.Id.ToString("N"));
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton("##floatRow", new Vector2(width, 26f));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (hovered)
            draw.AddRectFilled(pos, pos + new Vector2(width, 26f), Theme.U32(Theme.Gold.Alpha(0.055f)), 4f);

        Ui.Glyph(draw, pos + new Vector2(10f, 13f), 17f, entry.Category);
        var note = string.IsNullOrWhiteSpace(entry.Note) ? entry.Category.Name : entry.Note;
        draw.AddText(ImGui.GetFont(), 10.5f, pos + new Vector2(23f, 3f), Theme.U32(Theme.Ink), Ui.Truncate(note, 15));
        draw.AddText(ImGui.GetFont(), 8.2f, pos + new Vector2(23f, 15f), Theme.U32(Theme.InkMuted),
            $"{entry.LocalTime:HH:mm}  ·  {entry.Category.Name}");

        var amount = $"{(entry.Kind == LedgerKind.Expense ? "−" : "+")}{entry.Amount:N0} G";
        var amountWidth = ImGui.CalcTextSize(amount).X * 11f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 11f, pos + new Vector2(width - amountWidth - 2f, 5f),
            Theme.U32(entry.Kind == LedgerKind.Expense ? Theme.Expense : Theme.Income), amount);

        if (clicked)
            host.OpenEntry(entry);
        ImGui.PopID();
    }

    private static bool SmallIconButton(string id, Vector2 pos, string glyph, string tooltip)
    {
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton("##" + id, new Vector2(20f, 20f));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (hovered)
            draw.AddRectFilled(pos, pos + new Vector2(20f, 20f), Theme.U32(Theme.Gold.Alpha(0.12f)), 5f);
        var textSize = ImGui.CalcTextSize(glyph);
        draw.AddText(ImGui.GetFont(), 13f, pos + (new Vector2(20f, 20f) - textSize * 13f / ImGui.GetFontSize()) * 0.5f,
            Theme.U32(hovered ? Theme.GoldBright : Theme.InkSoft), glyph);
        if (hovered)
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    private static bool SmallTextButton(string id, Vector2 pos, string label, string tooltip)
    {
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton("##" + id, new Vector2(34f, 16f));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(ImGui.GetFont(), 8.5f, pos + new Vector2(2f, 2f),
            Theme.U32(hovered ? Theme.GoldBright : Theme.GoldDim), label);
        if (hovered)
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    private void ClampToViewport(Vector2 size)
    {
        var viewport = ImGui.GetMainViewport();
        var min = viewport.WorkPos + new Vector2(8f, 8f);
        var max = viewport.WorkPos + viewport.WorkSize - size - new Vector2(8f, 8f);
        var current = ImGui.GetWindowPos();
        var clamped = new Vector2(
            Math.Clamp(current.X, min.X, MathF.Max(min.X, max.X)),
            Math.Clamp(current.Y, min.Y, MathF.Max(min.Y, max.Y)));
        if (clamped != current)
            ImGui.SetWindowPos(clamped);
    }

    private static DateTime FirstOfMonth(DateTime value) => new(value.Year, value.Month, 1);
}
