using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace GilLedger.UI;

public sealed partial class MainWindow
{
    private void DrawOverview()
    {
        var entries = plugin.Ledger.Document.Entries;
        var today = DateTime.Today;
        var month = FirstOfMonth(today);
        var todayFlow = Analytics.ForDay(entries, today).ToList();
        var todayExpenseEntries = todayFlow.Where(entry => entry.Kind == LedgerKind.Expense).ToList();
        var todayIncomeEntries = todayFlow.Where(entry => entry.Kind == LedgerKind.Income).ToList();
        var todayTotal = todayExpenseEntries.Sum(entry => entry.Amount);
        var todayIncome = todayIncomeEntries.Sum(entry => entry.Amount);
        var monthFlow = Analytics.ForMonth(entries, month).ToList();
        var monthExpenseEntries = monthFlow.Where(entry => entry.Kind == LedgerKind.Expense).ToList();
        var monthIncomeEntries = monthFlow.Where(entry => entry.Kind == LedgerKind.Income).ToList();
        var monthTotal = monthExpenseEntries.Sum(entry => entry.Amount);
        var monthIncome = monthIncomeEntries.Sum(entry => entry.Amount);
        var budget = plugin.Configuration.MonthlyBudget;

        if (plugin.Tracker.LastCaptureAt != DateTime.MinValue &&
            DateTime.UtcNow - plugin.Tracker.LastCaptureAt < TimeSpan.FromSeconds(7))
        {
            DrawCaptureBanner();
        }

        var width = ImGui.GetContentRegionAvail().X;
        var gap = 10f;
        var cardWidth = (width - gap * 2f) / 3f;
        var start = ImGui.GetCursorScreenPos();
        const float cardHeight = 90f;

        ImGui.SetCursorScreenPos(start);
        DrawFlowSummaryCard("##todayCard", cardWidth, "TODAY · 今日", todayTotal, todayIncome,
            todayExpenseEntries.Count, todayIncomeEntries.Count, cardHeight);

        ImGui.SetCursorScreenPos(new Vector2(start.X + cardWidth + gap, start.Y));
        DrawFlowSummaryCard("##monthCard", cardWidth, "MONTH · 本月", monthTotal, monthIncome,
            monthExpenseEntries.Count, monthIncomeEntries.Count, cardHeight);

        ImGui.SetCursorScreenPos(new Vector2(start.X + (cardWidth + gap) * 2f, start.Y));
        CardBegin("##budgetCard", new Vector2(cardWidth, cardHeight));
        Ui.Kicker("BUDGET · 本月预算");
        ImGui.Spacing();
        if (budget > 0)
        {
            var remaining = budget - monthTotal;
            var fraction = (float)monthTotal / budget;
            ImGui.SetWindowFontScale(1.3f);
            ImGui.TextColored(Theme.U32(remaining >= 0 ? Theme.Ink : Theme.Danger),
                remaining >= 0 ? $"{remaining:N0} G" : $"超出 {-remaining:N0} G");
            ImGui.SetWindowFontScale(1f);
            ImGui.SameLine();
            ImGui.TextColored(Theme.U32(Theme.InkMuted), $"已用 {fraction:P0}");
            Ui.ProgressBar(fraction, new Vector2(ImGui.GetContentRegionAvail().X, 4f),
                fraction > 1f ? Theme.Danger : fraction > 0.85f ? Theme.Expense : Theme.Gold, Theme.LineSoft);
        }
        else
        {
            ImGui.TextColored(Theme.U32(Theme.InkSoft), "还没有设置月度预算");
            ImGui.SameLine();
            if (Ui.Chip("去设置", false, 52f))
                page = Page.Settings;
        }

        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + cardHeight + 10f));

        var wide = width >= 740f;
        var leftWidth = wide ? width * 0.58f - gap * 0.5f : width;
        var rightWidth = wide ? width - leftWidth - gap : width;
        var chartHeight = 220f;
        var rowStart = ImGui.GetCursorScreenPos();

        CardBegin("##spendRhythm", new Vector2(leftWidth, chartHeight));
        Ui.CardHead("LAST 14 DAYS", "最近 14 天花销",
            $"合计 {Analytics.FormatGil(Analytics.LastDays(entries, today, 14).Sum(day => day.Amount))} G");
        DrawSpendChart(Analytics.LastDays(entries, today, 14), leftWidth - 36f);
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X + leftWidth + gap, rowStart.Y));
        CardBegin("##categoryComposition", new Vector2(rightWidth, chartHeight));
        var categoryTotals = Analytics.CategoryTotals(monthExpenseEntries, LedgerKind.Expense);
        Ui.CardHead("THIS MONTH", "本月花销构成",
            categoryTotals.Count > 0 ? $"{categoryTotals.Count} 个分类" : null);
        DrawCategoryBars(categoryTotals, rightWidth - 36f);
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + chartHeight + 10f));

        var recentHeight = 240f;
        CardBegin("##recentEntries", new Vector2(width, recentHeight), ImGuiWindowFlags.NoScrollbar);
        Ui.CardHead("RECENT LEDGER", "最近流水");
        var headerCursor = new Vector2(ImGui.GetCursorPosX(), ImGui.GetCursorPosY());
        ImGui.SetCursorPos(new Vector2(ImGui.GetContentRegionAvail().X - 74f, headerCursor.Y - 27f));
        if (Ui.DarkButton("查看全部", new Vector2(74f, 24f), "overviewAll"))
        {
            page = Page.Ledger;
            ledgerMonth = month;
            ledgerAllMonths = false;
            ledgerKind = null;
            ledgerCategoryIndex = 0;
            ledgerSearch = string.Empty;
        }

        ImGui.SetCursorPos(new Vector2(0f, headerCursor.Y + 3f));
        var recent = entries
            .Where(entry => !entry.Excluded)
            .OrderByDescending(entry => entry.TimeUtc)
            .ThenByDescending(entry => entry.CreatedUtc)
            .Take(4)
            .ToList();

        if (recent.Count == 0)
        {
            DrawRecentEmpty();
        }
        else
        {
            var rowWidth = ImGui.GetContentRegionAvail().X;
            foreach (var entry in recent)
                DrawEntryRow(entry, rowWidth, true);
        }

        CardEnd();

        ImGui.Spacing();
        var footer = "每一枚金币，都有迹可循。   ·   数据只保存在本机";
        var footerWidth = ImGui.CalcTextSize(footer).X * 10.5f / ImGui.GetFontSize();
        var footerPos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), 10.5f,
            new Vector2(footerPos.X + (ImGui.GetContentRegionAvail().X - footerWidth) * 0.5f, footerPos.Y + 8f),
            Theme.U32(Theme.GoldDim.Alpha(0.75f)), footer);
        ImGui.Dummy(new Vector2(1f, 24f));
    }

    private void DrawFlowSummaryCard(string id, float width, string kicker, long expense, long income,
        int expenseCount, int incomeCount, float height)
    {
        CardBegin(id, new Vector2(width, height));
        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var left = origin.X + 14f;
        var top = origin.Y + 12f;
        draw.AddText(ImGui.GetFont(), 9f, new Vector2(left, top), Theme.U32(Theme.GoldDim), kicker);

        var columnWidth = (width - 36f) * 0.5f;
        DrawFlowColumn(draw, new Vector2(left, top + 18f), "花销", expense, expenseCount, Theme.Expense, "−", columnWidth);
        DrawFlowColumn(draw, new Vector2(left + columnWidth + 12f, top + 18f), "进账", income, incomeCount, Theme.Income, "+", columnWidth);
        draw.AddLine(new Vector2(left + columnWidth + 5f, top + 20f),
            new Vector2(left + columnWidth + 5f, top + 50f), Theme.U32(Theme.LineSoft.Alpha(0.45f)), 1f);

        var net = income - expense;
        var netText = $"净 {(net >= 0 ? "+" : "−")}{Math.Abs(net):N0} G";
        draw.AddText(ImGui.GetFont(), 9f, new Vector2(left, top + height - 30f),
            Theme.U32(net >= 0 ? Theme.Income : Theme.Expense), netText);
        var countText = $"{expenseCount + incomeCount} 笔流水";
        var countWidth = ImGui.CalcTextSize(countText).X * 8.5f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 8.5f, new Vector2(origin.X + width - 14f - countWidth, top + height - 29f),
            Theme.U32(Theme.InkMuted), countText);
        CardEnd();
    }

    private static void DrawFlowColumn(ImDrawListPtr draw, Vector2 pos, string label, long amount, int count,
        Vector4 color, string sign, float width)
    {
        draw.AddText(ImGui.GetFont(), 8.5f, pos, Theme.U32(Theme.InkMuted), $"{label}  {count} 笔");
        var value = $"{sign}{amount:N0}";
        draw.AddText(ImGui.GetFont(), 16f, pos + new Vector2(0f, 11f), Theme.U32(color), value);
        var valueWidth = ImGui.CalcTextSize(value).X * 16f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 8.5f, pos + new Vector2(valueWidth + 4f, 19f), Theme.U32(Theme.InkMuted), "G");
    }

    private void DrawCaptureBanner()
    {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        const float height = 30f;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(width, height), Theme.U32(Theme.Gold.Alpha(0.10f)), 6f);
        draw.AddCircleFilled(start + new Vector2(15f, height * 0.5f), 3f, Theme.U32(Theme.Gold));
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), start + new Vector2(25f, 6f),
            Theme.U32(Theme.GoldBright), "刚刚自动记下一笔");
        var summary = plugin.Tracker.LastCaptureSummary;
        var summaryWidth = ImGui.CalcTextSize(summary).X;
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), start + new Vector2(width - summaryWidth - 13f, 6f),
            Theme.U32(Theme.InkSoft), summary);
        ImGui.Dummy(new Vector2(width, height + 6f));
    }

    private void DrawMonthDelta(long current, long previous, int count)
    {
        if (previous <= 0)
        {
            ImGui.TextColored(Theme.U32(Theme.InkMuted), $"{count} 笔花销 · 上个月没有可比数据");
            return;
        }

        var delta = current - previous;
        var percent = (double)delta / previous;
        var color = delta > 0 ? Theme.Expense : Theme.Income;
        var arrow = delta > 0 ? "↑" : delta < 0 ? "↓" : "·";
        ImGui.TextColored(Theme.U32(color), $"{arrow} 较上月 {(percent >= 0 ? "+" : "")}{percent:P0}");
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), $"· {count} 笔");
    }

    private void DrawSpendChart(List<DayTotal> days, float width)
    {
        var plotHeight = 102f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var max = Math.Max(1, days.Max(day => day.Amount));
        var gap = 4f;
        var barWidth = MathF.Max(4f, (width - gap * (days.Count - 1)) / days.Count);
        var hovered = ImGui.InvisibleButton("##last14Bars", new Vector2(width, plotHeight + 16f));
        var mouse = ImGui.GetIO().MousePos;
        var hoveredIndex = -1;
        if (hovered && mouse.X >= start.X && mouse.X <= start.X + width)
            hoveredIndex = Math.Clamp((int)((mouse.X - start.X) / (barWidth + gap)), 0, days.Count - 1);

        for (var i = 1; i <= 3; i++)
        {
            var y = start.Y + plotHeight * i / 4f;
            draw.AddLine(new Vector2(start.X, y), new Vector2(start.X + width, y), Theme.U32(Theme.LineSoft.Alpha(0.32f)), 1f);
        }

        var today = DateTime.Today;
        for (var i = 0; i < days.Count; i++)
        {
            var day = days[i];
            var x = start.X + i * (barWidth + gap);
            var height = day.Amount <= 0 ? 2f : MathF.Max(4f, day.Amount / (float)max * (plotHeight - 8f));
            var y = start.Y + plotHeight - height;
            var isToday = day.Day == today;
            var color = isToday ? Theme.GoldBright : Theme.Gold;
            if (i == hoveredIndex)
                color = Theme.GoldBright;
            if (day.Amount <= 0)
                color = Theme.Line.Alpha(0.8f);

            if (i == hoveredIndex)
            {
                draw.AddRectFilled(new Vector2(x - gap * 0.5f, start.Y), new Vector2(x + barWidth + gap * 0.5f, start.Y + plotHeight),
                    Theme.U32(Theme.Gold.Alpha(0.055f)), 3f);
            }

            draw.AddRectFilled(new Vector2(x, y), new Vector2(x + barWidth, start.Y + plotHeight),
                Theme.U32(color), MathF.Min(barWidth * 0.5f, 3f), ImDrawFlags.RoundCornersTop);

            if (isToday)
                draw.AddCircleFilled(new Vector2(x + barWidth * 0.5f, start.Y + plotHeight + 6f), 2f, Theme.U32(Theme.Expense), 8);
        }

        if (days.All(day => day.Amount == 0))
        {
            var empty = "最近两周还没有花销记录";
            var emptySize = ImGui.CalcTextSize(empty).X * 11f / ImGui.GetFontSize();
            draw.AddText(ImGui.GetFont(), 11f,
                new Vector2(start.X + (width - emptySize) * 0.5f, start.Y + plotHeight * 0.45f),
                Theme.U32(Theme.InkMuted), empty);
        }

        if (hoveredIndex >= 0)
        {
            var day = days[hoveredIndex];
            ImGui.SetTooltip($"{day.Day:M月d日} · {WeekdayLabel(day.Day.DayOfWeek)}\n支出 {day.Amount:N0} G · {day.Count} 笔");
        }

        var labelY = start.Y + plotHeight + 5f;
        for (var i = 0; i < days.Count; i += 2)
        {
            var x = start.X + i * (barWidth + gap) + barWidth * 0.5f;
            var text = days[i].Day.Day.ToString(CultureInfo.InvariantCulture);
            var size = ImGui.CalcTextSize(text);
            draw.AddText(ImGui.GetFont(), 10f, new Vector2(x - size.X * 0.5f * 10f / ImGui.GetFontSize(), labelY),
                Theme.U32(Theme.InkMuted), text);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + plotHeight + 21f));
    }

    private void DrawCategoryBars(List<CategoryTotal> categories, float width)
    {
        if (categories.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "这个月还没有花销。");
            ImGui.Spacing();
            ImGui.TextWrapped("登录后，市场、商店、传送和修理等场景的金币变化会自动落在这里。");
            return;
        }

        var max = Math.Max(1L, categories[0].Amount);
        var shown = categories.Take(5).ToList();
        var rowHeight = 26f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        for (var i = 0; i < shown.Count; i++)
        {
            var item = shown[i];
            var y = start.Y + i * rowHeight;
            var barWidth = MathF.Max(0f, width - 30f);
            var fraction = (float)item.Amount / max;
            Ui.Glyph(draw, new Vector2(start.X + 10f, y + 12f), 19f, item.Category);
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(start.X + 26f, y + 1f),
                Theme.U32(Theme.Ink), item.Category.Name);
            var amount = $"{item.Amount:N0} G";
            var amountSize = ImGui.CalcTextSize(amount);
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(start.X + width - amountSize.X, y + 1f),
                Theme.U32(Theme.InkSoft), amount);
            draw.AddRectFilled(new Vector2(start.X + 26f, y + 21f), new Vector2(start.X + 26f + barWidth * 0.0f + 1f, y + 23f),
                Theme.U32(Theme.LineSoft), 2f);
            draw.AddRectFilled(new Vector2(start.X + 26f, y + 21f),
                new Vector2(start.X + 26f + MathF.Max(2f, (width - 26f) * fraction), y + 23f),
                Theme.U32(item.Category.Color.Alpha(0.85f)), 2f);
            draw.AddText(ImGui.GetFont(), 9.5f, new Vector2(start.X + width - 0.5f, y + 3f),
                Theme.U32(Theme.InkMuted), string.Empty);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + shown.Count * rowHeight + 2f));
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "按本月支出金额排序 · 最多展示五项");
    }

    private void DrawRecentEmpty()
    {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRect(start, start + new Vector2(width, 136f), Theme.U32(Theme.Gold.Alpha(0.18f)), 8f);
        var centerX = start.X + width * 0.5f;
        Ui.Coin(draw, new Vector2(centerX, start.Y + 30f), 15f);
        var title = "账簿还是空的";
        var titleSize = ImGui.CalcTextSize(title).X * 16f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 16f, new Vector2(centerX - titleSize * 0.5f, start.Y + 52f),
            Theme.U32(Theme.Ink), title);
        var hint = "去市场买点什么，或先补记一笔旧账";
        var hintSize = ImGui.CalcTextSize(hint).X * 11f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 11f, new Vector2(centerX - hintSize * 0.5f, start.Y + 75f),
            Theme.U32(Theme.InkMuted), hint);

        ImGui.SetCursorScreenPos(new Vector2(centerX - 105f, start.Y + 96f));
        if (Ui.GoldButton("补记第一笔", new Vector2(92f, 27f), "emptyAdd"))
            OpenNewEntry();
        ImGui.SameLine();
        if (Ui.DarkButton("去流水", new Vector2(66f, 27f), "emptyLedger"))
            page = Page.Ledger;
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 138f));
    }
}
