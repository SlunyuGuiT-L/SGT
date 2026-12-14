using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GilLedger.UI;

public sealed partial class MainWindow
{
    private void DrawIncome()
    {
        var entries = plugin.Ledger.Document.Entries;
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();

        if (Ui.DarkButton("‹", new Vector2(25f, 25f), "incomePrev"))
            incomeMonth = incomeMonth.AddMonths(-1);
        ImGui.SameLine(0f, 7f);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 3f);
        ImGui.TextColored(Theme.U32(Theme.Ink), MonthLabel(incomeMonth));
        ImGui.SameLine(0f, 7f);
        var nextEnabled = incomeMonth < FirstOfMonth(DateTime.Today);
        if (Ui.DarkButton("›", new Vector2(25f, 25f), "incomeNext", nextEnabled) && nextEnabled)
            incomeMonth = incomeMonth.AddMonths(1);

        ImGui.SameLine(0f, 16f);
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "每一笔进账，也算数");
        ImGui.SameLine(0f, 12f);
        ImGui.TextColored(Theme.U32(plugin.Configuration.TrackIncome ? Theme.Income : Theme.Expense),
            plugin.Configuration.TrackIncome ? "自动进账已开启 · 旧账可补记" : "自动进账未开启");

        ImGui.SetCursorScreenPos(new Vector2(start.X + width - 112f, start.Y));
        if (Ui.GoldButton("＋ 补记进账", new Vector2(112f, 28f), "incomeAdd"))
            OpenNewEntry(LedgerKind.Income);

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 36f));

        var monthEntries = Analytics.ForMonth(entries, incomeMonth).ToList();
        var incomes = monthEntries.Where(entry => entry.Kind == LedgerKind.Income && !entry.Excluded).ToList();
        var income = incomes.Sum(entry => entry.Amount);
        var previousIncome = Analytics.ForMonth(entries, incomeMonth.AddMonths(-1), LedgerKind.Income)
            .Sum(entry => entry.Amount);
        var mom = previousIncome <= 0 ? 0d : (double)(income - previousIncome) / previousIncome;
        var elapsed = Math.Max(1, Analytics.DaysElapsed(incomeMonth));
        var average = income / elapsed;
        var largest = incomes.OrderByDescending(entry => entry.Amount).FirstOrDefault();
        var categoryTotals = Analytics.CategoryTotals(monthEntries, LedgerKind.Income);
        var series = Analytics.MonthSeries(entries, incomeMonth, 6);
        var activeDays = incomes.Select(entry => entry.LocalTime.Date).Distinct().Count();

        var gap = 9f;
        var cardWidth = (width - gap * 3f) / 4f;
        var cardsStart = ImGui.GetCursorScreenPos();

        var totalDetail = income == 0
            ? plugin.Configuration.TrackIncome ? "本月暂无进账 · 自动记录中" : "本月暂无进账"
            : previousIncome > 0 ? $"较上月 {(mom >= 0 ? "+" : "")}{mom:P0}" : "上月没有进账";
        ImGui.SetCursorScreenPos(cardsStart);
        DrawStatCard("##incomeTotal", cardWidth, "EARNED", "本月进账", $"{income:N0} G",
            totalDetail, Theme.Income, income == 0 ? Theme.InkMuted : mom >= 0 ? Theme.Income : Theme.Expense);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X + cardWidth + gap, cardsStart.Y));
        DrawStatCard("##incomeCount", cardWidth, "ENTRIES", "进账笔数", $"{incomes.Count:N0} 笔",
            $"{activeDays} 天有进账", Theme.Ink, Theme.InkMuted);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X + (cardWidth + gap) * 2f, cardsStart.Y));
        DrawStatCard("##incomeAverage", cardWidth, "DAILY", "日均进账", $"{average:N0} G",
            incomeMonth == FirstOfMonth(DateTime.Today) ? "按今日为止计算" : "按整月天数计算",
            Theme.GoldBright, Theme.InkMuted);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X + (cardWidth + gap) * 3f, cardsStart.Y));
        DrawStatCard("##incomeLargest", cardWidth, "LARGEST", "最大单笔进账",
            largest is null ? "—" : $"{largest.Amount:N0} G",
            largest is null ? "本月还没有进账" : $"{largest.Category.Name} · {largest.LocalTime:M月d日}",
            Theme.Gold, Theme.InkMuted);

        ImGui.SetCursorScreenPos(new Vector2(cardsStart.X, cardsStart.Y + 99f));

        var wide = width >= 740f;
        var leftWidth = wide ? width * 0.58f - gap * 0.5f : width;
        var rightWidth = wide ? width - leftWidth - gap : width;
        var rowStart = ImGui.GetCursorScreenPos();
        const float panelHeight = 210f;

        CardBegin("##incomeTrend", new Vector2(leftWidth, panelHeight));
        var seriesTotal = series.Sum(month => month.Income);
        Ui.CardHead("6-MONTH INCOME", "近 6 个月进账", $"合计 {seriesTotal:N0} G");
        DrawIncomeTrend(series, leftWidth - 36f);
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X + leftWidth + gap, rowStart.Y));
        CardBegin("##incomeCategories", new Vector2(rightWidth, panelHeight));
        Ui.CardHead("INCOME SOURCES", "进账来源",
            categoryTotals.Count == 0 ? null : $"{categoryTotals.Count} 个分类");
        DrawCategoryRanking(categoryTotals, rightWidth - 36f, 4, "本月还没有进账来源。");
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + panelHeight + 8f));

        CardBegin("##incomeRecent", new Vector2(width, 230f));
        Ui.CardHead("RECENT INCOME", "最近进账", incomes.Count > 0 ? $"共 {incomes.Count} 笔" : null);
        var topIncomes = incomes.OrderByDescending(entry => entry.Amount).Take(5).ToList();
        if (topIncomes.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "本月还没有进账记录。");
            ImGui.Spacing();
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.U32(Theme.InkMuted.Alpha(0.8f)),
                "自动进账已开启，金币增加时会自动落到这里；此前未记录的旧账可以补记。");
            ImGui.PopTextWrapPos();
            ImGui.Spacing();
            if (Ui.GoldButton("补记一笔进账", new Vector2(112f, 28f), "incomeEmptyAdd"))
                OpenNewEntry(LedgerKind.Income);
        }
        else
        {
            var rowWidth = ImGui.GetContentRegionAvail().X;
            for (var i = 0; i < topIncomes.Count; i++)
                DrawTopEntryRow(topIncomes[i], rowWidth, i + 1);
        }

        CardEnd();
    }

    private void DrawIncomeTrend(List<MonthFlow> series, float width)
    {
        const float plotHeight = 105f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var max = Math.Max(1L, series.Max(month => month.Income));
        var gap = 9f;
        var barWidth = MathF.Max(12f, (width - gap * (series.Count - 1)) / series.Count);
        var hovered = ImGui.InvisibleButton("##incomeMonthBars", new Vector2(width, plotHeight + 22f));
        var mouse = ImGui.GetIO().MousePos;
        var hoveredIndex = -1;
        if (hovered && mouse.X >= start.X && mouse.X <= start.X + width)
            hoveredIndex = Math.Clamp((int)((mouse.X - start.X) / (barWidth + gap)), 0, series.Count - 1);

        for (var i = 1; i <= 3; i++)
        {
            var y = start.Y + plotHeight * i / 4f;
            draw.AddLine(new Vector2(start.X, y), new Vector2(start.X + width, y),
                Theme.U32(Theme.LineSoft.Alpha(0.28f)), 1f);
        }

        for (var i = 0; i < series.Count; i++)
        {
            var month = series[i];
            var x = start.X + i * (barWidth + gap);
            var height = month.Income <= 0
                ? 2f
                : MathF.Max(4f, month.Income / (float)max * (plotHeight - 8f));
            var y = start.Y + plotHeight - height;
            var selected = month.Month == incomeMonth;
            var color = selected ? Theme.Income : Theme.Income.Alpha(0.72f);
            if (month.Income <= 0)
                color = Theme.Line.Alpha(0.75f);
            if (i == hoveredIndex)
                draw.AddRectFilled(new Vector2(x - gap * 0.5f, start.Y),
                    new Vector2(x + barWidth + gap * 0.5f, start.Y + plotHeight),
                    Theme.U32(Theme.Income.Alpha(0.06f)), 3f);
            draw.AddRectFilled(new Vector2(x, y), new Vector2(x + barWidth, start.Y + plotHeight),
                Theme.U32(color), 3f, ImDrawFlags.RoundCornersTop);

            var label = $"{month.Month.Month}月";
            var labelSize = ImGui.CalcTextSize(label).X * 9.5f / ImGui.GetFontSize();
            draw.AddText(ImGui.GetFont(), 9.5f,
                new Vector2(x + (barWidth - labelSize) * 0.5f, start.Y + plotHeight + 6f),
                Theme.U32(selected ? Theme.GoldBright : Theme.InkMuted), label);
        }

        if (series.All(month => month.Income == 0))
        {
            var empty = "最近 6 个月还没有进账记录";
            var emptyWidth = ImGui.CalcTextSize(empty).X * 10.5f / ImGui.GetFontSize();
            draw.AddText(ImGui.GetFont(), 10.5f,
                new Vector2(start.X + (width - emptyWidth) * 0.5f, start.Y + plotHeight * 0.45f),
                Theme.U32(Theme.InkMuted), empty);
        }

        if (hoveredIndex >= 0)
        {
            var month = series[hoveredIndex];
            ImGui.SetTooltip($"{month.Month.Year} 年 {month.Month.Month} 月\n进账 {month.Income:N0} G · {month.IncomeCount} 笔");
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + plotHeight + 24f));
        var peak = series.OrderByDescending(month => month.Income).FirstOrDefault();
        if (peak is not null && peak.Income > 0)
            ImGui.TextColored(Theme.U32(Theme.InkMuted),
                $"进账最多的月份：{peak.Month.Month} 月 · {peak.Income:N0} G");
        else
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "自动进账已开启，下一笔金币增加会记在这里。");
    }
}
