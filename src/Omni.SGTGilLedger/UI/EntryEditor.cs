using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace GilLedger.UI;

public sealed class EntryEditor : IDisposable
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd H:mm",
        "yyyy/MM/dd HH:mm",
        "yyyy-MM-dd",
    ];

    private readonly Plugin plugin;
    private readonly MainWindow host;

    private bool modalOpen;
    private bool requestOpen;
    private bool requestClose;
    private bool focusAmount;
    private bool deleteArmed;
    private LedgerEntry? editing;
    private LedgerKind kind;
    private string categoryId = "other";
    private string amount = string.Empty;
    private string note = string.Empty;
    private string timeText = string.Empty;
    private bool excluded;
    private string error = string.Empty;

    public EntryEditor(Plugin plugin, MainWindow host)
    {
        this.plugin = plugin;
        this.host = host;
    }

    public void OpenNew(LedgerKind initialKind = LedgerKind.Expense)
    {
        editing = null;
        kind = initialKind;
        categoryId = initialKind == LedgerKind.Income
            ? "other-income"
            : Categories.Expenses[0].Id;
        amount = string.Empty;
        note = string.Empty;
        timeText = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        excluded = false;
        error = string.Empty;
        deleteArmed = false;
        focusAmount = true;
        modalOpen = true;
        requestOpen = true;
    }

    public void OpenEdit(LedgerEntry entry)
    {
        editing = entry;
        kind = entry.Kind;
        categoryId = entry.CategoryId;
        amount = entry.Amount.ToString(CultureInfo.InvariantCulture);
        note = entry.Note;
        timeText = entry.LocalTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        excluded = entry.Excluded;
        error = string.Empty;
        deleteArmed = false;
        focusAmount = false;
        modalOpen = true;
        requestOpen = true;
    }

    public void Draw()
    {
        if (!modalOpen)
            return;

        if (requestOpen)
        {
            requestOpen = false;
            ImGui.OpenPopup("##GilLedgerEntryModal");
        }

        var center = ImGui.GetWindowPos() + ImGui.GetWindowSize() * 0.5f;
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(560f, 648f), ImGuiCond.Appearing);

        Theme.PushModalStyle();
        try
        {
            var open = true;
            if (ImGui.BeginPopupModal("##GilLedgerEntryModal", ref open,
                    ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar))
            {
                DrawHeader();
                ImGui.Separator();
                ImGui.Spacing();

                using (var form = ImRaii.Child("##GilLedgerEntryForm", new Vector2(0f, -52f), false,
                           ImGuiWindowFlags.None))
                {
                    if (form)
                        DrawForm();
                }

                DrawFooter();

                if (!requestClose && ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Enter))
                    Save();

                if (requestClose)
                {
                    ImGui.CloseCurrentPopup();
                    requestClose = false;
                    modalOpen = false;
                }

                ImGui.EndPopup();
            }

            if (!open)
                modalOpen = false;
        }
        finally
        {
            Theme.PopModalStyle();
        }
    }

    private void DrawHeader()
    {
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();

        Ui.Kicker(editing is null ? "NEW ENTRY · 手记" : "EDIT ENTRY · 修订");
        ImGui.Spacing();
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 1.32f, ImGui.GetCursorScreenPos(),
            Theme.U32(Theme.Ink), editing is null
                ? kind == LedgerKind.Income ? "补记一笔金币进账" : "补记一笔金币流水"
                : "编辑这笔流水");
        ImGui.Dummy(new Vector2(1f, ImGui.GetTextLineHeight() * 1.32f));

        var subtitle = editing is null
            ? kind == LedgerKind.Income
                ? "自动记录之外的进账、旧账或临时收入，都可以补在这里。"
                : "自动记录之外的消费、旧账或临时开销，都可以补在这里。"
            : editing.IsAuto
                ? "这条流水由金币变化自动捕获，可以补备注、改分类或标记为不计入。"
                : "修改金额、分类与备注，保存后会立即更新统计。";
        ImGui.TextColored(Theme.U32(Theme.InkMuted), subtitle);

        var closePos = new Vector2(origin.X + width - 26f, origin.Y + 1f);
        ImGui.SetCursorScreenPos(closePos);
        if (Ui.DarkButton("×", new Vector2(26f, 24f), "entryClose"))
        {
            requestClose = true;
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + 59f));
        ImGui.Spacing();
    }

    private void DrawForm()
    {
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);

        ImGui.TextColored(Theme.U32(Theme.InkSoft), "类型");
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 12f);
        if (Ui.Chip("支出", kind == LedgerKind.Expense, 66f))
            SwitchKind(LedgerKind.Expense);
        ImGui.SameLine();
        if (Ui.Chip("收入", kind == LedgerKind.Income, 66f))
            SwitchKind(LedgerKind.Income);

        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.InkSoft), "金额");
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "整数，单位 G");
        if (focusAmount)
        {
            ImGui.SetKeyboardFocusHere();
            focusAmount = false;
        }

        ImGui.SetWindowFontScale(1.22f);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 28f);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Theme.U32(Theme.Bg.Alpha(0.8f)));
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.U32(Theme.Gold.Alpha(0.35f)));
        if (ImGui.InputTextWithHint("##entryAmount", "0", ref amount, 18))
            amount = new string(amount.Where(char.IsDigit).ToArray());
        ImGui.PopStyleColor(2);
        ImGui.SetWindowFontScale(1f);
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.Gold), "G");

        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "快捷金额");
        ImGui.SameLine();
        var addValues = new[] { 100, 1_000, 10_000, 100_000 };
        for (var i = 0; i < addValues.Length; i++)
        {
            var value = addValues[i];
            if (Ui.Chip($"+{Analytics.FormatCompact(value)}", false, 54f))
            {
                var current = ParseAmount();
                amount = ((current < 0 ? 0 : current) + value).ToString(CultureInfo.InvariantCulture);
            }

            if (i < addValues.Length - 1)
                ImGui.SameLine();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(Theme.U32(Theme.InkSoft), "分类");
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "点击选择，自动记录也能重新归档");
        DrawCategoryGrid();

        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.InkSoft), "时间");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(202f);
        ImGui.InputTextWithHint("##entryTime", "YYYY-MM-DD HH:mm", ref timeText, 24);
        ImGui.SameLine();
        if (Ui.Chip("现在", false, 48f))
            timeText = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.InkSoft), "备注");
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), $"{note.Length}/64");
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##entryNote", "例如：市场板淘到一张乐谱 / 修理了生产装", ref note, 64);

        if (editing is not null)
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (editing.IsAuto)
            {
                var details = new List<string> { "自动捕获" };
                if (!string.IsNullOrWhiteSpace(editing.Context))
                    details.Add(editing.Context);
                if (!string.IsNullOrWhiteSpace(editing.Territory))
                    details.Add(editing.Territory);
                if (editing.BalanceAfter > 0)
                    details.Add($"结算后 {editing.BalanceAfter:N0} G");
                ImGui.TextColored(Theme.U32(Theme.GoldDim), string.Join("  ·  ", details));
            }

            ImGui.TextColored(Theme.U32(Theme.InkSoft), "不计入统计");
            ImGui.SameLine();
            excluded = Ui.Toggle("entryExcluded", excluded);

            ImGui.SameLine();
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "转账、雇员存取等可以排除在花销之外");
        }

        if (!string.IsNullOrEmpty(error))
        {
            ImGui.Spacing();
            ImGui.TextColored(Theme.U32(Theme.Danger), error);
        }

        ImGui.PopTextWrapPos();
    }

    private void DrawCategoryGrid()
    {
        var categories = Categories.For(kind);
        var available = ImGui.GetContentRegionAvail().X;
        const float gap = 6f;
        var cellWidth = MathF.Max(90f, (available - gap * 3f) / 4f);
        const float cellHeight = 46f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        for (var i = 0; i < categories.Count; i++)
        {
            var category = categories[i];
            var col = i % 4;
            var row = i / 4;
            var pos = start + new Vector2(col * (cellWidth + gap), row * (cellHeight + gap));
            ImGui.SetCursorScreenPos(pos);
            var selected = category.Id == categoryId;
            var clicked = ImGui.InvisibleButton("##cat-" + category.Id, new Vector2(cellWidth, cellHeight));
            var hovered = ImGui.IsItemHovered();

            var fill = selected
                ? category.Color.Alpha(0.18f)
                : hovered ? Theme.SurfaceHover : Theme.Bg.Alpha(0.25f);
            var border = selected
                ? category.Color.Alpha(0.75f)
                : hovered ? Theme.Line : Theme.LineSoft;
            draw.AddRectFilled(pos, pos + new Vector2(cellWidth, cellHeight), Theme.U32(fill), 7f);
            draw.AddRect(pos, pos + new Vector2(cellWidth, cellHeight), Theme.U32(border), 7f);
            Ui.Glyph(draw, pos + new Vector2(19f, cellHeight * 0.5f), 23f, category);
            var nameSize = ImGui.CalcTextSize(category.Name);
            draw.AddText(ImGui.GetFont(), 13f, pos + new Vector2(36f, (cellHeight - nameSize.Y * 13f / ImGui.GetFontSize()) * 0.5f),
                Theme.U32(selected ? Theme.Ink : Theme.InkSoft), category.Name);

            if (clicked)
                categoryId = category.Id;
        }

        var rows = (categories.Count + 3) / 4;
        ImGui.SetCursorScreenPos(start + new Vector2(0f, rows * (cellHeight + gap) + 1f));
        ImGui.Dummy(new Vector2(1f, 1f));
    }

    private void DrawFooter()
    {
        ImGui.Separator();
        ImGui.Spacing();

        if (editing is not null)
        {
            if (Ui.DangerButton(deleteArmed ? "再次确认删除" : "删除", new Vector2(deleteArmed ? 105f : 68f, 30f), "entryDelete"))
            {
                if (!deleteArmed)
                {
                    deleteArmed = true;
                }
                else
                {
                    plugin.Ledger.Remove(editing.Id);
                    host.ShowToast("已删除这笔流水");
                    requestClose = true;
                }
            }

            if (deleteArmed)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.U32(Theme.InkMuted), "点击后无法恢复");
            }

            ImGui.SameLine();
        }

        var rightWidth = 186f;
        var cursor = ImGui.GetCursorPosX();
        var available = ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorPosX(cursor + MathF.Max(0f, available - rightWidth));

        if (Ui.DarkButton("取消", new Vector2(80f, 32f), "entryCancel"))
            requestClose = true;
        ImGui.SameLine();
        if (Ui.GoldButton(editing is null ? "记下这笔" : "保存修改", new Vector2(96f, 32f), "entrySave"))
            Save();
    }

    private void SwitchKind(LedgerKind next)
    {
        if (kind == next)
            return;

        kind = next;
        categoryId = Categories.DefaultFor(kind).Id;
    }

    private long ParseAmount() =>
        long.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;

    private void Save()
    {
        error = string.Empty;
        var parsedAmount = ParseAmount();
        if (parsedAmount <= 0)
        {
            error = "请输入大于 0 的金币金额。";
            return;
        }

        if (parsedAmount > 999_999_999)
        {
            error = "单笔金额不能超过 999,999,999 G。";
            return;
        }

        if (!DateTime.TryParseExact(timeText.Trim(), DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var localTime))
        {
            error = "时间格式应为 YYYY-MM-DD HH:mm。";
            return;
        }

        if (localTime > DateTime.Now.AddMinutes(5))
        {
            error = "不能记录未来时间，请检查日期。";
            return;
        }

        if (!Categories.For(kind).Any(category => category.Id == categoryId))
            categoryId = Categories.DefaultFor(kind).Id;

        var cleanNote = note.Trim().Replace('\r', ' ').Replace('\n', ' ');
        var isNew = editing is null;
        LedgerEntry entry;
        if (isNew)
        {
            entry = new LedgerEntry
            {
                TimeUtc = localTime.ToUniversalTime(),
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow,
                Amount = parsedAmount,
                Kind = kind,
                CategoryId = categoryId,
                Note = cleanNote,
                Context = "手记",
                IsAuto = false,
                Excluded = false,
                BalanceAfter = plugin.Tracker.CurrentGil,
            };
            plugin.Ledger.Add(entry);
        }
        else
        {
            entry = editing!;
            entry.TimeUtc = localTime.ToUniversalTime();
            entry.UpdatedUtc = DateTime.UtcNow;
            entry.Amount = parsedAmount;
            entry.Kind = kind;
            entry.CategoryId = categoryId;
            entry.Note = cleanNote;
            entry.Excluded = excluded;
            plugin.Ledger.MarkDirty();
        }

        host.OnEntrySaved(entry, isNew);
        requestClose = true;
    }

    public void Dispose()
    {
    }
}
