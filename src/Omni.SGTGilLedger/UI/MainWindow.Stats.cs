using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GilLedger.UI;

public sealed partial class MainWindow
{
    private void DrawStats()
    {
        var entries = plugin.Ledger.Document.Entries;
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();

        if (Ui.DarkButton("‹", new Vector2(25f, 25f), "statsPrev"))
            statsMonth = statsMonth.AddMonths(-1);
        ImGui.SameLine(0f, 7f);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 3f);
        ImGui.TextColored(Theme.U32(Theme.Ink), MonthLabel(statsMonth));
        ImGui.SameLine(0f, 7f);
        var nextEnabled = statsMonth < FirstOfMonth(DateTime.Today);
        if (Ui.DarkButton("›", new Vector2(25f, 25f), "statsNext", nextEnabled) && nextEnabled)
            statsMonth = statsMonth.AddMonths(1);

        ImGui.SameLine(0f, 16f);
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "按月回看你的金币去向");
        ImGui.SameLine(0f, 14f);
        if (Ui.Chip("进账统计", false, 76f))
            page = Page.Income;

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 36f));

        var monthEntries = Analytics.ForMonth(entries, statsMonth).ToList();
        var expenses = monthEntries.Where(entry => entry.Kind == LedgerKind.Expense && !entry.Excluded).ToList();
        var incomes = monthEntries.Where(entry => entry.Kind == LedgerKind.Income && !entry.Excluded).ToList();
        var income = incomes.Sum(entry => entry.Amount);
        var expense = expenses.Sum(entry => entry.Amount);

        if (expenses.Count == 0 && income == 0)
        {
            DrawStatsEmpty(monthEntries);
            return;
        }

        var categoryTotals = Analytics.CategoryTotals(monthEntries, LedgerKind.Expense);
        var elapsed = Math.Max(1, Analytics.DaysElapsed(statsMonth));
        var average = expense / elapsed;
        var previous = Analytics.ForMonth(entries, statsMonth.AddMonths(-1), LedgerKind.Expense).Sum(entry => entry.Amount);
        var mom = previous <= 0 ? 0d : (double)(expense - previous) / previous;

        var gap = 9f;
        var cardWidth = (width - gap * 3f) / 4f;
        var cardsStart = ImGui.GetCursorScreenPos();

        ImGui.SetCursorScreenPos(cardsStart);
        DrawStatCard("##statSpend", cardWidth, "SPENT", "本月花销", $"{expense:N0} G",
            previous > 0 ? $"较上月 {(mom >= 0 ? "+" : "")}{mom:P0}" : "上月无花销",
            Theme.Expense, mom > 0 ? Theme.Expense : Theme.Income);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X + (cardWidth + gap), cardsStart.Y));
        DrawStatCard("##statCount", cardWidth, "ENTRIES", "花销笔数", $"{expenses.Count:N0} 笔",
            $"{expenses.Select(entry => entry.LocalTime.Date).Distinct().Count()} 天有花销", Theme.Ink,
            Theme.InkMuted);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X + (cardWidth + gap) * 2f, cardsStart.Y));
        DrawStatCard("##statAvg", cardWidth, "DAILY", "日均花销", $"{average:N0} G",
            statsMonth == FirstOfMonth(DateTime.Today) ? "按今日为止计算" : "按整月天数计算", Theme.GoldBright,
            Theme.InkMuted);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X + (cardWidth + gap) * 3f, cardsStart.Y));
        DrawStatCard("##statIncome", cardWidth, "INCOME", "本月进账",
            $"{income:N0} G",
            incomes.Count == 0 ? "本月还没有进账" : $"{incomes.Count} 笔进账",
            Theme.Income, Theme.InkMuted);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X, cardsStart.Y + 99f));

        var wide = width >= 740f;
        var leftWidth = wide ? width * 0.58f - gap * 0.5f : width;
        var rightWidth = wide ? width - leftWidth - gap : width;
        var rowStart = ImGui.GetCursorScreenPos();
        var panelHeight = 210f;

        CardBegin("##categoryStats", new Vector2(leftWidth, panelHeight));
        Ui.CardHead("CATEGORY RANKING", "花销分类排行",
            categoryTotals.Count == 0 ? null : $"共 {categoryTotals.Count} 类");
        DrawCategoryRanking(categoryTotals, leftWidth - 36f, 5);
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X + leftWidth + gap, rowStart.Y));
        CardBegin("##weekdayStats", new Vector2(rightWidth, panelHeight));
        Ui.CardHead("WEEKLY RHYTHM", "一周花销节奏",
            expenses.Count == 0 ? null : $"共 {expenses.Count} 笔");
        DrawWeekdayChart(Analytics.WeekdayTotals(entries, statsMonth), rightWidth - 36f);
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + panelHeight + 8f));

        CardBegin("##topSpends", new Vector2(width, 230f));
        Ui.CardHead("TOP EXPENSES", "本月最大的五笔花销",
            income > 0 ? $"本月收入 {income:N0} G" : null);
        var top = expenses.OrderByDescending(entry => entry.Amount).Take(5).ToList();
        if (top.Count == 0)
        {
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "这个月只有收入，没有花销。");
        }
        else
        {
            var rowWidth = ImGui.GetContentRegionAvail().X;
            for (var i = 0; i < top.Count; i++)
                DrawTopEntryRow(top[i], rowWidth, i + 1);
        }

        CardEnd();
    }

    private void DrawStatCard(string id, float width, string kicker, string label, string value, string detail,
        Vector4 valueColor, Vector4 detailColor)
    {
        CardBegin(id, new Vector2(width, 84f));
        Ui.Kicker($"{kicker} · {label}");
        ImGui.SetWindowFontScale(1.27f);
        ImGui.TextColored(Theme.U32(valueColor), value);
        ImGui.SetWindowFontScale(1f);
        ImGui.TextColored(Theme.U32(detailColor), detail);
        CardEnd();
    }

    private void DrawCategoryRanking(List<CategoryTotal> categories, float width, int limit,
        string emptyText = "本月还没有花销分类。")
    {
        if (categories.Count == 0)
        {
            ImGui.TextColored(Theme.U32(Theme.InkMuted), emptyText);
            return;
        }

        var top = categories.Take(limit).ToList();
        var max = Math.Max(1L, top[0].Amount);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var rowHeight = 24f;

        for (var i = 0; i < top.Count; i++)
        {
            var item = top[i];
            var y = start.Y + i * rowHeight;
            Ui.Glyph(draw, new Vector2(start.X + 8f, y + 10.5f), 16f, item.Category);
            draw.AddText(ImGui.GetFont(), 11.5f, new Vector2(start.X + 21f, y + 1f), Theme.U32(Theme.Ink), item.Category.Name);

            var amount = $"{item.Amount:N0} G";
            var amountSize = ImGui.CalcTextSize(amount).X * 10.5f / ImGui.GetFontSize();
            draw.AddText(ImGui.GetFont(), 10.5f, new Vector2(start.X + width - amountSize, y + 2f),
                Theme.U32(Theme.InkSoft), amount);
            draw.AddText(ImGui.GetFont(), 9f,
                new Vector2(start.X + width - amountSize - 40f, y + 3f), Theme.U32(Theme.InkMuted),
                $"{item.Share:P0}");

            var barWidth = width - 21f;
            draw.AddRectFilled(new Vector2(start.X + 21f, y + 18f), new Vector2(start.X + 21f + barWidth, y + 20f),
                Theme.U32(Theme.LineSoft.Alpha(0.35f)), 1f);
            draw.AddRectFilled(new Vector2(start.X + 21f, y + 18f),
                new Vector2(start.X + 21f + MathF.Max(2f, barWidth * (float)item.Amount / max), y + 20f),
                Theme.U32(item.Category.Color.Alpha(0.8f)), 1f);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + top.Count * rowHeight + 2f));
    }

    private void DrawTopEntryRow(LedgerEntry entry, float width, int rank)
    {
        const float rowHeight = 28f;
        var start = ImGui.GetCursorScreenPos();
        ImGui.PushID("top-" + entry.Id.ToString("N"));
        var clicked = ImGui.InvisibleButton("##topRow", new Vector2(width, rowHeight));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (hovered)
            draw.AddRectFilled(start, start + new Vector2(width, rowHeight), Theme.U32(Theme.Gold.Alpha(0.055f)), 4f);

        draw.AddText(ImGui.GetFont(), 10.5f, start + new Vector2(2f, 7f), Theme.U32(rank <= 3 ? Theme.Gold : Theme.InkMuted), $"{rank:00}");
        Ui.Glyph(draw, start + new Vector2(28f, rowHeight * 0.5f), 18f, entry.Category);
        var note = string.IsNullOrWhiteSpace(entry.Note) ? entry.Category.Name : entry.Note;
        draw.AddText(ImGui.GetFont(), 11.5f, start + new Vector2(43f, 3f), Theme.U32(Theme.Ink), Ui.Truncate(note, 42));
        var meta = $"{entry.LocalTime:M月d日 HH:mm}  ·  {entry.Category.Name}";
        draw.AddText(ImGui.GetFont(), 9.5f, start + new Vector2(43f, 17f), Theme.U32(Theme.InkMuted), meta);
        var amount = $"{(entry.Kind == LedgerKind.Expense ? "−" : "+")}{entry.Amount:N0} G";
        var amountWidth = ImGui.CalcTextSize(amount).X * 11f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 11f, start + new Vector2(width - amountWidth - 3f, 8f),
            Theme.U32(entry.Kind == LedgerKind.Expense ? Theme.Expense : Theme.Income), amount);

        if (clicked)
            OpenEntry(entry);
        ImGui.PopID();
    }

    private void DrawWeekdayChart(List<WeekdayTotal> days, float width)
    {
        var plotHeight = 100f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var max = Math.Max(1L, days.Max(day => day.Amount));
        var gap = 6f;
        var barWidth = (width - gap * 6f) / 7f;
        var hovered = ImGui.InvisibleButton("##weekdayBars", new Vector2(width, plotHeight + 22f));
        var mouse = ImGui.GetIO().MousePos;
        var hoveredIndex = -1;
        if (hovered && mouse.X >= start.X && mouse.X <= start.X + width)
            hoveredIndex = Math.Clamp((int)((mouse.X - start.X) / (barWidth + gap)), 0, 6);

        for (var i = 1; i <= 3; i++)
        {
            var y = start.Y + plotHeight * i / 4f;
            draw.AddLine(new Vector2(start.X, y), new Vector2(start.X + width, y), Theme.U32(Theme.LineSoft.Alpha(0.25f)), 1f);
        }

        var labels = new[] { "一", "二", "三", "四", "五", "六", "日" };
        for (var i = 0; i < days.Count; i++)
        {
            var item = days[i];
            var x = start.X + i * (barWidth + gap);
            var height = item.Amount <= 0 ? 2f : MathF.Max(4f, item.Amount / (float)max * (plotHeight - 8f));
            var y = start.Y + plotHeight - height;
            var fill = i == hoveredIndex ? Theme.GoldBright : Theme.Gold.Alpha(0.75f);
            if (item.Amount <= 0)
                fill = Theme.Line.Alpha(0.75f);
            if (i == hoveredIndex)
                draw.AddRectFilled(new Vector2(x - gap * 0.5f, start.Y), new Vector2(x + barWidth + gap * 0.5f, start.Y + plotHeight),
                    Theme.U32(Theme.Gold.Alpha(0.05f)), 3f);
            draw.AddRectFilled(new Vector2(x, y), new Vector2(x + barWidth, start.Y + plotHeight),
                Theme.U32(fill), 3f);
            var labelSize = ImGui.CalcTextSize(labels[i]);
            draw.AddText(ImGui.GetFont(), 10f, new Vector2(x + (barWidth - labelSize.X * 10f / ImGui.GetFontSize()) * 0.5f, start.Y + plotHeight + 6f),
                Theme.U32(Theme.InkMuted), labels[i]);
        }

        if (hoveredIndex >= 0)
        {
            var item = days[hoveredIndex];
            ImGui.SetTooltip($"{WeekdayLabel(item.Day)}\n{Analytics.FormatGil(item.Amount)} G · {item.Count} 笔");
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + plotHeight + 25f));
        var peak = days.OrderByDescending(day => day.Amount).FirstOrDefault();
        if (peak is not null && peak.Amount > 0)
            ImGui.TextColored(Theme.U32(Theme.InkMuted), $"花销高峰：{WeekdayLabel(peak.Day)} · {peak.Amount:N0} G");
        else
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "本月还没有花销。");
    }

    private void DrawStatsEmpty(List<LedgerEntry> monthEntries)
    {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(width, 300f), Theme.U32(Theme.Surface), 9f);
        var center = start + new Vector2(width * 0.5f, 88f);
        Ui.Coin(draw, center, 22f);
        var title = $"{statsMonth.Year} 年 {statsMonth.Month} 月还没有流水";
        var titleSize = ImGui.CalcTextSize(title).X * 18f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 18f, new Vector2(center.X - titleSize * 0.5f, center.Y + 34f),
            Theme.U32(Theme.Ink), title);
        var hint = monthEntries.Count == 0
            ? "连金币都没有动过，也算一种节俭。"
            : "这个月的流水都被标记为不计入了。";
        var hintSize = ImGui.CalcTextSize(hint).X * 11.5f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 11.5f, new Vector2(center.X - hintSize * 0.5f, center.Y + 62f),
            Theme.U32(Theme.InkMuted), hint);

        ImGui.SetCursorScreenPos(new Vector2(center.X - 57f, center.Y + 96f));
        if (Ui.GoldButton("补记一笔", new Vector2(108f, 32f), "statsEmptyAdd"))
            OpenNewEntry();
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 300f));
    }
}
