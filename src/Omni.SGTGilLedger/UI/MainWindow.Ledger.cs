using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GilLedger.UI;

public sealed partial class MainWindow
{
    private static readonly IReadOnlyList<LedgerCategory> FilterCategories =
        Categories.Expenses.Concat(Categories.Incomes).ToList();

    private void DrawLedger()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();

        DrawLedgerFilters(width);
        ImGui.Spacing();

        var filtered = GetFilteredEntries();
        var counted = filtered.Where(entry => !entry.Excluded).ToList();
        var expense = counted.Where(entry => entry.Kind == LedgerKind.Expense).Sum(entry => entry.Amount);
        var income = counted.Where(entry => entry.Kind == LedgerKind.Income).Sum(entry => entry.Amount);
        var excluded = filtered.Count(entry => entry.Excluded);

        var summaryPos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), summaryPos,
            Theme.U32(Theme.InkSoft), $"共 {filtered.Count} 笔");
        var expenseText = $"支出 {expense:N0} G";
        var incomeText = $"收入 {income:N0} G";
        var excludedText = excluded > 0 ? $" · {excluded} 笔不计入" : string.Empty;
        var x = summaryPos.X + ImGui.CalcTextSize($"共 {filtered.Count} 笔").X + 16f;
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(x, summaryPos.Y),
            Theme.U32(Theme.Expense), expenseText);
        x += ImGui.CalcTextSize(expenseText).X + 12f;
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(x, summaryPos.Y),
            Theme.U32(Theme.Income), incomeText);
        if (!string.IsNullOrEmpty(excludedText))
        {
            x += ImGui.CalcTextSize(incomeText).X;
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(x, summaryPos.Y),
                Theme.U32(Theme.InkMuted), excludedText);
        }

        var exportWidth = 66f;
        ImGui.SetCursorScreenPos(new Vector2(summaryPos.X + width - exportWidth, summaryPos.Y - 4f));
        if (Ui.DarkButton("导出", new Vector2(exportWidth, 24f), "ledgerExport"))
            ExportCsv();

        ImGui.SetCursorScreenPos(new Vector2(start.X, summaryPos.Y + 27f));
        ImGui.Spacing();

        CardBegin("##ledgerListCard", new Vector2(0f, 0f), ImGuiWindowFlags.None);
        if (filtered.Count == 0)
        {
            DrawLedgerEmpty();
        }
        else
        {
            var limit = Math.Min(filtered.Count, 500);
            var grouped = filtered
                .Take(limit)
                .GroupBy(entry => entry.LocalTime.Date)
                .OrderByDescending(group => group.Key);

            foreach (var group in grouped)
            {
                DrawDayHeader(group.Key, group);
                var rowWidth = ImGui.GetContentRegionAvail().X;
                foreach (var entry in group.OrderByDescending(entry => entry.TimeUtc))
                    DrawEntryRow(entry, rowWidth, false);
                ImGui.Spacing();
            }

            if (filtered.Count > limit)
                ImGui.TextColored(Theme.U32(Theme.InkMuted), $"仅展示最近 {limit} 笔，使用筛选条件缩小范围。");
        }

        CardEnd();
    }

    private void DrawLedgerFilters(float width)
    {
        var start = ImGui.GetCursorScreenPos();
        var x = start.X;

        ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
        if (Ui.DarkButton("‹", new Vector2(25f, 25f), "ledgerPrevMonth"))
        {
            if (ledgerAllMonths)
            {
                ledgerAllMonths = false;
                ledgerMonth = FirstOfMonth(DateTime.Today);
            }
            else if (ledgerMonth > new DateTime(2000, 1, 1))
            {
                ledgerMonth = ledgerMonth.AddMonths(-1);
            }
        }

        x += 30f;
        ImGui.SetCursorScreenPos(new Vector2(x, start.Y + 3f));
        ImGui.TextColored(Theme.U32(Theme.Ink), ledgerAllMonths ? "全部时间" : MonthLabel(ledgerMonth));
        x += 124f;

        var nextEnabled = !ledgerAllMonths && ledgerMonth < FirstOfMonth(DateTime.Today);
        ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
        if (Ui.DarkButton("›", new Vector2(25f, 25f), "ledgerNextMonth", nextEnabled) && nextEnabled)
            ledgerMonth = ledgerMonth.AddMonths(1);
        x += 34f;

        ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
        if (Ui.Chip("全部", ledgerAllMonths, 46f))
        {
            ledgerAllMonths = !ledgerAllMonths;
            if (!ledgerAllMonths)
                ledgerMonth = FirstOfMonth(DateTime.Today);
        }

        x += 54f;
        ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "类型");
        x += 31f;

        var kinds = new (string Label, LedgerKind? Kind)[] { ("全部", null), ("支出", LedgerKind.Expense), ("收入", LedgerKind.Income) };
        foreach (var item in kinds)
        {
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            if (Ui.Chip(item.Label, ledgerKind == item.Kind, 48f))
                ledgerKind = item.Kind;
            x += 53f;
        }

        // Put filters that need more room on a second line: they read better than a squeezed row.
        var secondLine = start.Y + 34f;
        ImGui.SetCursorScreenPos(new Vector2(start.X, secondLine));
        ImGui.SetNextItemWidth(210f);
        ImGui.InputTextWithHint("##ledgerSearch", "搜索备注、地点或分类", ref ledgerSearch, 64);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(134f);
        var options = new string[FilterCategories.Count + 1];
        options[0] = "全部分类";
        for (var i = 0; i < FilterCategories.Count; i++)
            options[i + 1] = FilterCategories[i].Name;
        ledgerCategoryIndex = Math.Clamp(ledgerCategoryIndex, 0, options.Length - 1);
        ImGui.Combo("##ledgerCategory", ref ledgerCategoryIndex, options, options.Length);

        ImGui.SameLine();
        if (Ui.Chip("清空筛选", false, 68f))
        {
            ledgerKind = null;
            ledgerCategoryIndex = 0;
            ledgerSearch = string.Empty;
            ledgerMonth = FirstOfMonth(DateTime.Today);
            ledgerAllMonths = false;
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "点击流水编辑 · 右键更多");
        ImGui.SetCursorScreenPos(new Vector2(start.X, secondLine + 32f));
    }

    private List<LedgerEntry> GetFilteredEntries()
    {
        IEnumerable<LedgerEntry> query = plugin.Ledger.Document.Entries;

        if (!ledgerAllMonths)
        {
            var first = ledgerMonth;
            var next = first.AddMonths(1);
            query = query.Where(entry => entry.LocalTime >= first && entry.LocalTime < next);
        }

        if (ledgerKind is { } kind)
            query = query.Where(entry => entry.Kind == kind);

        if (ledgerCategoryIndex > 0 && ledgerCategoryIndex <= FilterCategories.Count)
        {
            var categoryId = FilterCategories[ledgerCategoryIndex - 1].Id;
            query = query.Where(entry => entry.CategoryId == categoryId);
        }

        var search = ledgerSearch.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(entry =>
                entry.Note.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                entry.Territory.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                entry.Item.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                entry.Context.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                entry.Category.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        return query
            .OrderByDescending(entry => entry.TimeUtc)
            .ThenByDescending(entry => entry.CreatedUtc)
            .ToList();
    }

    private void DrawDayHeader(DateTime day, IEnumerable<LedgerEntry> entries)
    {
        var list = entries.ToList();
        var expense = list.Where(entry => entry.Kind == LedgerKind.Expense && !entry.Excluded).Sum(entry => entry.Amount);
        var income = list.Where(entry => entry.Kind == LedgerKind.Income && !entry.Excluded).Sum(entry => entry.Amount);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(width, 28f), Theme.U32(Theme.Bg.Alpha(0.32f)), 0f);
        var title = $"{day:M月d日}";
        var titleSize = ImGui.CalcTextSize(title);
        draw.AddText(ImGui.GetFont(), 13f, start + new Vector2(10f, 7f), Theme.U32(Theme.GoldBright), title);
        var meta = $"{WeekdayLabel(day.DayOfWeek)}  {RelativeDay(day)}";
        draw.AddText(ImGui.GetFont(), 10f, start + new Vector2(10f + titleSize.X * 13f / ImGui.GetFontSize() + 8f, 8f),
            Theme.U32(Theme.InkMuted), meta);

        var totals = string.Empty;
        if (expense > 0)
            totals = $"支出 {expense:N0} G";
        if (income > 0)
            totals += $"{(totals.Length > 0 ? "  ·  " : "")}收入 {income:N0} G";
        var totalsSize = ImGui.CalcTextSize(totals);
        draw.AddText(ImGui.GetFont(), 10.5f, start + new Vector2(width - totalsSize.X - 10f, 8f),
            Theme.U32(Theme.InkSoft), totals);
        ImGui.Dummy(new Vector2(width, 28f));
    }

    private void DrawEntryRow(LedgerEntry entry, float width, bool compact)
    {
        var rowHeight = compact ? 40f : 50f;
        var start = ImGui.GetCursorScreenPos();
        ImGui.PushID(entry.Id.ToString("N"));
        var clicked = ImGui.InvisibleButton("##entryRow", new Vector2(width, rowHeight));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();

        if (hovered)
        {
            draw.AddRectFilled(start, start + new Vector2(width, rowHeight),
                Theme.U32(Theme.Gold.Alpha(0.045f)), 5f);
        }

        var iconCenter = start + new Vector2(compact ? 16f : 18f, rowHeight * 0.5f);
        Ui.Glyph(draw, iconCenter, compact ? 24f : 28f, entry.Category);

        var textX = start.X + (compact ? 35f : 42f);
        var note = string.IsNullOrWhiteSpace(entry.Note) ? entry.Category.Name : entry.Note;
        var amountText = $"{(entry.Kind == LedgerKind.Expense ? "−" : "+")}{entry.Amount:N0}";
        var amountSize = ImGui.CalcTextSize(amountText);
        var amountSizeAt = amountSize.X * 17f / ImGui.GetFontSize();
        var right = start.X + width - 12f;
        var suffixWidth = ImGui.CalcTextSize("G").X * 9.5f / ImGui.GetFontSize();
        var amountRight = right - suffixWidth - 5f;
        var textRight = amountRight - amountSizeAt - 8f;

        var title = Ui.Truncate(note, compact ? 24 : 40);
        var titleColor = entry.Excluded ? Theme.InkMuted : Theme.Ink;
        draw.AddText(ImGui.GetFont(), compact ? 14.5f : 15f, new Vector2(textX, start.Y + (compact ? 4f : 5f)),
            Theme.U32(titleColor), title);

        var metaParts = new List<string>();
        if (!compact)
            metaParts.Add(entry.LocalTime.ToString("HH:mm"));
        metaParts.Add(entry.Category.Name);
        if (!string.IsNullOrWhiteSpace(entry.Territory))
            metaParts.Add(entry.Territory);
        if (!string.IsNullOrWhiteSpace(entry.Context) && entry.Context != "手记")
            metaParts.Add(entry.Context);
        metaParts.Add(entry.IsAuto ? "自动" : "手记");
        var meta = string.Join("  ·  ", metaParts);
        meta = Ui.Truncate(meta, compact ? 30 : 58);
        draw.AddText(ImGui.GetFont(), 10.5f, new Vector2(textX, start.Y + (compact ? 24f : 29f)),
            Theme.U32(entry.Excluded ? Theme.InkMuted.Alpha(0.7f) : Theme.InkMuted), meta);

        if (entry.Excluded)
        {
            var badge = "不计入";
            var badgeSize = ImGui.CalcTextSize(badge);
            var badgeWidth = badgeSize.X * 9f / ImGui.GetFontSize() + 10f;
            var badgePos = new Vector2(textRight - badgeWidth - 6f, start.Y + (rowHeight - 17f) * 0.5f);
            draw.AddRectFilled(badgePos, badgePos + new Vector2(badgeWidth, 17f), Theme.U32(Theme.Line.Alpha(0.5f)), 8f);
            draw.AddText(ImGui.GetFont(), 9f, badgePos + new Vector2(5f, 3f), Theme.U32(Theme.InkMuted), badge);
        }

        draw.AddText(ImGui.GetFont(), 17f,
            new Vector2(amountRight - amountSizeAt, start.Y + (rowHeight - 17f) * 0.5f),
            Theme.U32(entry.Excluded ? Theme.InkMuted : entry.Kind == LedgerKind.Expense ? Theme.Expense : Theme.Income),
            amountText);
        draw.AddText(ImGui.GetFont(), 9.5f,
            new Vector2(amountRight + 5f, start.Y + rowHeight * 0.5f + 1f),
            Theme.U32(Theme.InkMuted), "G");

        if (hovered)
        {
            draw.AddLine(new Vector2(start.X + textX, start.Y + rowHeight - 1f),
                new Vector2(start.X + width - 8f, start.Y + rowHeight - 1f),
                Theme.U32(Theme.Gold.Alpha(0.08f)), 1f);
        }

        if (clicked)
            OpenEntry(entry);

        if (ImGui.BeginPopupContextItem("##entryContext"))
        {
            if (ImGui.MenuItem("编辑这笔流水"))
                OpenEntry(entry);
            if (ImGui.MenuItem(entry.Excluded ? "恢复计入统计" : "标记为不计入"))
            {
                entry.Excluded = !entry.Excluded;
                plugin.Ledger.MarkDirty();
                ShowToast(entry.Excluded ? "已标记为不计入" : "已恢复计入统计");
            }

            ImGui.Separator();
            if (ImGui.MenuItem("删除…"))
            {
                AskConfirm("删除这笔流水？", $"将永久删除「{entry.Note}」这笔 {entry.Amount:N0} G 的记录，删除后无法恢复。", "删除",
                    () =>
                    {
                        plugin.Ledger.Remove(entry.Id);
                        plugin.Ledger.Flush();
                        ShowToast("已删除一笔流水");
                    });
            }

            ImGui.EndPopup();
        }

        ImGui.PopID();
    }

    private void DrawLedgerEmpty()
    {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = 260f;
        var draw = ImGui.GetWindowDrawList();
        var center = start + new Vector2(width * 0.5f, 70f);
        Ui.Coin(draw, center, 20f);
        var title = "没有找到匹配的流水";
        var titleWidth = ImGui.CalcTextSize(title).X * 18f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 18f, new Vector2(center.X - titleWidth * 0.5f, center.Y + 31f),
            Theme.U32(Theme.Ink), title);
        var hint = ledgerSearch.Length > 0 || ledgerCategoryIndex > 0 || ledgerKind is not null
            ? "试试清空筛选，或者换一个月份。"
            : "这个月还没有金币花销。去市场逛逛，或补记一笔。";
        var hintWidth = ImGui.CalcTextSize(hint).X * 11.5f / ImGui.GetFontSize();
        draw.AddText(ImGui.GetFont(), 11.5f, new Vector2(center.X - hintWidth * 0.5f, center.Y + 58f),
            Theme.U32(Theme.InkMuted), hint);

        ImGui.SetCursorScreenPos(new Vector2(center.X - 110f, center.Y + 92f));
        if (Ui.GoldButton("补记一笔", new Vector2(102f, 30f), "ledgerEmptyAdd"))
            OpenNewEntry();
        ImGui.SameLine();
        if (Ui.DarkButton("清空筛选", new Vector2(92f, 30f), "ledgerEmptyReset"))
        {
            ledgerKind = null;
            ledgerCategoryIndex = 0;
            ledgerSearch = string.Empty;
            ledgerAllMonths = false;
            ledgerMonth = FirstOfMonth(DateTime.Today);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + height));
    }

    private void ExportCsv()
    {
        try
        {
            var path = DataExport.ExportCsv(Plugin.DataDirectory, plugin.Ledger.Document);
            ShowToast($"CSV 已导出到 {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[GilLedger] CSV 导出失败");
            ShowToast("导出失败，详情见 Dalamud 日志", true);
        }
    }
}
