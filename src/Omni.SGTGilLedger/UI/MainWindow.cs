using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace GilLedger.UI;

public sealed partial class MainWindow : Window, IDisposable
{
    private enum Page
    {
        Overview,
        Ledger,
        Stats,
        Income,
        Settings,
    }

    private readonly Plugin plugin;
    private readonly EntryEditor editor;

    private Page page = Page.Overview;
    private Page lastPage = Page.Overview;
    private bool resetBodyScroll = true;
    private DateTime ledgerMonth = FirstOfMonth(DateTime.Today);
    private DateTime statsMonth = FirstOfMonth(DateTime.Today);
    private DateTime incomeMonth = FirstOfMonth(DateTime.Today);
    private bool ledgerAllMonths;
    private LedgerKind? ledgerKind;
    private string ledgerSearch = string.Empty;
    private int ledgerCategoryIndex;
    private string budgetBuffer = string.Empty;
    private bool budgetInitialized;

    private string toastMessage = string.Empty;
    private bool toastError;
    private DateTime toastUntil = DateTime.MinValue;

    private bool confirmRequested;
    private bool confirmOpen;
    private string confirmTitle = string.Empty;
    private string confirmBody = string.Empty;
    private string confirmButton = "确认";
    private Action? confirmAction;
    private bool confirmDanger = true;

    public MainWindow(Plugin plugin)
        : base("金币账簿 · GIL LEDGER###GilLedgerMain")
    {
        this.plugin = plugin;
        editor = new EntryEditor(plugin, this);
        Size = new Vector2(1080f, 800f);
        SizeCondition = ImGuiCond.FirstUseEver;
        Position = new Vector2(140f, 80f);
        PositionCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(800f, 600f),
            MaximumSize = new Vector2(1600f, 1200f),
        };
        Flags = ImGuiWindowFlags.NoCollapse;
        RespectCloseHotkey = true;
        ShowCloseButton = true;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    internal Plugin LedgerPlugin => plugin;

    private bool placementResetPending;

    public void Dispose()
    {
        editor.Dispose();
    }

    public void ResetPlacement()
    {
        placementResetPending = true;
        Position = new Vector2(140f, 80f);
        Size = new Vector2(1080f, 800f);
        PositionCondition = ImGuiCond.Always;
        SizeCondition = ImGuiCond.Always;
        IsOpen = true;
        BringToFront();
        plugin.Floating.ResetPosition();
    }

    public override void PostDraw()
    {
        base.PostDraw();
        if (!placementResetPending)
            return;

        PositionCondition = ImGuiCond.Appearing;
        SizeCondition = ImGuiCond.Appearing;
        placementResetPending = false;
    }

    public override void Draw()
    {
        Theme.PushWindowStyle();
        try
        {
            DrawHeader();
            DrawTabs();

            if (page != lastPage)
            {
                lastPage = page;
                resetBodyScroll = true;
            }

            using (var body = ImRaii.Child($"##GilLedgerBody{(int)page}", new Vector2(0f, 0f), false, ImGuiWindowFlags.None))
            {
                if (body)
                {
                    ImGui.SetScrollX(0f);
                    var forceScrollTop = resetBodyScroll;
                    if (forceScrollTop)
                        resetBodyScroll = false;
                    switch (page)
                    {
                        case Page.Overview:
                            DrawOverview();
                            break;
                        case Page.Ledger:
                            DrawLedger();
                            break;
                        case Page.Stats:
                            DrawStats();
                            break;
                        case Page.Income:
                            DrawIncome();
                            break;
                        case Page.Settings:
                            DrawSettings();
                            break;
                    }

                    if (forceScrollTop)
                        ImGui.SetScrollY(0f);
                }
            }

            editor.Draw();
            DrawConfirm();
            DrawToast();
        }
        finally
        {
            Theme.PopWindowStyle();
        }
    }

    private void DrawHeader()
    {
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        const float height = 82f;
        var draw = ImGui.GetWindowDrawList();

        draw.AddRectFilledMultiColor(
            origin,
            origin + new Vector2(width, height),
            Theme.U32(Theme.Mix(Theme.Bg, Theme.SurfaceRaised, 0.60f)),
            Theme.U32(Theme.Mix(Theme.Bg, Theme.SurfaceRaised, 0.28f)),
            Theme.U32(Theme.Bg),
            Theme.U32(Theme.Bg));
        draw.AddLine(origin + new Vector2(0f, height - 1f), origin + new Vector2(width, height - 1f),
            Theme.U32(Theme.Gold.Alpha(0.24f)), 1f);

        Ui.Coin(draw, origin + new Vector2(27f, 35f), 20f);

        draw.AddText(ImGui.GetFont(), 22f, origin + new Vector2(58f, 15f), Theme.U32(Theme.Ink), "金币账簿");
        draw.AddText(ImGui.GetFont(), 10.5f, origin + new Vector2(59f, 44f),
            Theme.U32(Theme.GoldDim), "GIL LEDGER  ·  艾欧泽亚账房");
        draw.AddLine(origin + new Vector2(58f, 39f), origin + new Vector2(105f, 39f),
            Theme.U32(Theme.Gold.Alpha(0.40f)), 1f);

        var balance = CurrentBalance();
        var balanceText = Analytics.FormatGil(balance);
        const float balanceSize = 27f;
        var textWidth = ImGui.CalcTextSize(balanceText).X * (balanceSize / ImGui.GetFontSize());
        var suffixSize = ImGui.CalcTextSize(" G").X * (13f / ImGui.GetFontSize());
        var blockWidth = textWidth + suffixSize + 4f;
        var right = origin.X + width - 18f;
        var textX = right - blockWidth;

        draw.AddText(ImGui.GetFont(), 10f, new Vector2(textX, origin.Y + 13f), Theme.U32(Theme.InkMuted), "金库余额  CURRENT GIL");
        draw.AddText(ImGui.GetFont(), balanceSize, new Vector2(textX, origin.Y + 27f),
            Theme.U32(Theme.GoldBright), balanceText);
        draw.AddText(ImGui.GetFont(), 13f, new Vector2(textX + textWidth + 4f, origin.Y + 40f),
            Theme.U32(Theme.InkMuted), "G");

        var statusText = !plugin.Tracker.HasCharacter
            ? "等待登录"
            : plugin.Tracker.Paused
                ? "记录已暂停"
                : "自动记录中";
        var statusColor = !plugin.Tracker.HasCharacter
            ? Theme.InkMuted
            : plugin.Tracker.Paused
                ? Theme.Expense
                : Theme.Income;
        var statusWidth = ImGui.CalcTextSize(statusText).X + 27f;
        var statusPos = new Vector2(right - statusWidth, origin.Y + 58f);

        ImGui.SetCursorScreenPos(statusPos);
        if (ImGui.InvisibleButton("##GilLedgerTrackingStatus", new Vector2(statusWidth, 20f)))
        {
            if (!plugin.Configuration.TrackAutomatically)
                page = Page.Settings;
            else
            {
                plugin.Configuration.Paused = !plugin.Configuration.Paused;
                plugin.Configuration.Save();
                plugin.Tracker.RefreshBaseline();
                ShowToast(plugin.Configuration.Paused ? "自动记录已暂停" : "自动记录已继续", plugin.Configuration.Paused);
            }
        }

        var statusHovered = ImGui.IsItemHovered();
        var pillFill = Theme.SurfaceRaised.Alpha(statusHovered ? 0.95f : 0.75f);
        draw.AddRectFilled(statusPos, statusPos + new Vector2(statusWidth, 20f), Theme.U32(pillFill), 10f);
        draw.AddRect(statusPos, statusPos + new Vector2(statusWidth, 20f),
            Theme.U32(statusColor.Alpha(statusHovered ? 0.55f : 0.28f)), 10f);
        draw.AddCircleFilled(statusPos + new Vector2(10f, 10f), 3f, Theme.U32(statusColor), 12);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), statusPos + new Vector2(17f, 2f), Theme.U32(statusColor), statusText);

        if (statusHovered)
        {
            ImGui.SetTooltip(plugin.Tracker.Status + "\n左键暂停 / 继续自动记录");
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + height));
        ImGui.Dummy(new Vector2(1f, 2f));
    }

    private void DrawTabs()
    {
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var x = origin.X;
        var labels = new[] { "总览", "流水", "统计", "进账", "设置" };

        for (var i = 0; i < labels.Length; i++)
        {
            ImGui.SetCursorScreenPos(new Vector2(x, origin.Y));
            if (Ui.Tab(labels[i], (int)page == i, 78f))
                page = (Page)i;

            x += 82f;
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X + width - 198f, origin.Y + 1f));
        if (Ui.DarkButton("浮窗", new Vector2(62f, 32f), "headerFloat",
                enabled: true, primary: plugin.Floating.IsOpen))
            plugin.ToggleFloatingWindow();
        Ui.HelpTooltip("显示 / 隐藏右下角的迷你悬浮窗");

        ImGui.SetCursorScreenPos(new Vector2(origin.X + width - 128f, origin.Y + 1f));
        if (Ui.GoldButton("＋  补记一笔", new Vector2(128f, 32f), "headerAdd"))
            OpenNewEntry();

        var draw = ImGui.GetWindowDrawList();
        draw.AddLine(origin + new Vector2(0f, 39f), origin + new Vector2(width, 39f), Theme.U32(Theme.LineSoft), 1f);
        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + 45f));
        ImGui.Dummy(new Vector2(1f, 1f));
    }

    internal long CurrentBalanceValue() => CurrentBalance();

    private long CurrentBalance()
    {
        if (plugin.Tracker.CurrentGil >= 0)
            return plugin.Tracker.CurrentGil;

        var document = plugin.Ledger.Document;
        var income = document.Entries.Where(entry => entry.Kind == LedgerKind.Income && !entry.Excluded).Sum(entry => entry.Amount);
        var expense = document.Entries.Where(entry => entry.Kind == LedgerKind.Expense && !entry.Excluded).Sum(entry => entry.Amount);
        return (document.StartingGil ?? 0) + income - expense;
    }

    public void OpenNewEntry() => OpenNewEntry(LedgerKind.Expense);

    public void OpenNewEntry(LedgerKind kind)
    {
        IsOpen = true;
        BringToFront();
        editor.OpenNew(kind);
    }

    public void ShowPage(string pageName)
    {
        page = pageName.Trim().ToLowerInvariant() switch
        {
            "ledger" or "流水" or "账目" => Page.Ledger,
            "stats" or "统计" or "统计报表" => Page.Stats,
            "income" or "进账" or "收入" => Page.Income,
            "settings" or "设置" => Page.Settings,
            _ => Page.Overview,
        };
        resetBodyScroll = true;
        IsOpen = true;
        BringToFront();
    }

    internal void OpenEntry(LedgerEntry entry)
    {
        IsOpen = true;
        editor.OpenEdit(entry);
    }

    public void NotifyCaptured(LedgerEntry entry)
    {
        ShowToast($"已自动记下  {entry.Category.Name}  {(entry.Kind == LedgerKind.Expense ? "−" : "+")}{entry.Amount:N0} G");
    }

    public void ShowToast(string message, bool error = false)
    {
        toastMessage = message;
        toastError = error;
        toastUntil = DateTime.UtcNow.AddSeconds(4.5);
    }

    internal void OnEntrySaved(LedgerEntry entry, bool isNew)
    {
        ShowToast($"{(isNew ? "已记下" : "已更新")} {entry.Category.Name} · {entry.Amount:N0} G");
        if (!isNew)
            return;

        page = Page.Ledger;
        ledgerMonth = FirstOfMonth(entry.LocalTime);
        ledgerAllMonths = false;
        ledgerKind = null;
        ledgerCategoryIndex = 0;
        ledgerSearch = string.Empty;
    }

    private void DrawToast()
    {
        if (string.IsNullOrEmpty(toastMessage) || DateTime.UtcNow >= toastUntil)
            return;

        var remaining = (float)(toastUntil - DateTime.UtcNow).TotalSeconds;
        var alpha = remaining > 0.6f ? 1f : Math.Clamp(remaining / 0.6f, 0f, 1f);
        var viewport = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var textSize = ImGui.CalcTextSize(toastMessage);
        var width = Math.Min(size.X - 40f, textSize.X + 48f);
        var pos = new Vector2(viewport.X + (size.X - width) * 0.5f, viewport.Y + size.Y - 48f);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, 32f), Theme.U32(Theme.Bg.Alpha(0.94f * alpha)), 8f);
        draw.AddRect(pos, pos + new Vector2(width, 32f),
            Theme.U32((toastError ? Theme.Danger : Theme.Gold).Alpha(0.5f * alpha)), 8f);
        draw.AddCircleFilled(pos + new Vector2(17f, 16f), 3.5f,
            Theme.U32((toastError ? Theme.Danger : Theme.Income).Alpha(alpha)), 12);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), pos + new Vector2(28f, 8f),
            Theme.U32(Theme.Ink.Alpha(alpha)), toastMessage);
    }

    private void AskConfirm(string title, string body, string button, Action action, bool danger = true)
    {
        confirmTitle = title;
        confirmBody = body;
        confirmButton = button;
        confirmAction = action;
        confirmDanger = danger;
        confirmRequested = true;
    }

    private void DrawConfirm()
    {
        if (confirmRequested)
        {
            confirmRequested = false;
            confirmOpen = true;
            ImGui.OpenPopup("##GilLedgerConfirm");
        }

        if (!confirmOpen)
            return;

        Theme.PushModalStyle();
        try
        {
            var open = true;
            ImGui.SetNextWindowSize(new Vector2(430f, 0f), ImGuiCond.Appearing);
            if (ImGui.BeginPopupModal("##GilLedgerConfirm", ref open,
                    ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize))
            {
                Ui.Kicker("ACCOUNT LEDGER");
                ImGui.Spacing();
                Ui.Heading(confirmTitle, 1.35f);
                ImGui.Spacing();
                ImGui.PushTextWrapPos(380f);
                ImGui.TextColored(Theme.U32(Theme.InkSoft), confirmBody);
                ImGui.PopTextWrapPos();
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                var buttonWidth = 88f;
                if (Ui.DarkButton("取消", new Vector2(buttonWidth, 32f), "confirmCancel"))
                {
                    ImGui.CloseCurrentPopup();
                    confirmOpen = false;
                }

                ImGui.SameLine();
                if (confirmDanger)
                {
                    if (Ui.DangerButton(confirmButton, new Vector2(buttonWidth, 32f), "confirmOk"))
                    {
                        var action = confirmAction;
                        ImGui.CloseCurrentPopup();
                        confirmOpen = false;
                        action?.Invoke();
                    }
                }
                else if (Ui.GoldButton(confirmButton, new Vector2(buttonWidth, 32f), "confirmOkGold"))
                {
                    var action = confirmAction;
                    ImGui.CloseCurrentPopup();
                    confirmOpen = false;
                    action?.Invoke();
                }

                ImGui.EndPopup();
            }

            if (!open)
                confirmOpen = false;
        }
        finally
        {
            Theme.PopModalStyle();
        }
    }

    private static DateTime FirstOfMonth(DateTime value) => new(value.Year, value.Month, 1);

    private static string MonthLabel(DateTime month) => $"{month.Year} 年 {month.Month} 月";

    private static string RelativeDay(DateTime date)
    {
        var delta = (date.Date - DateTime.Today).Days;
        return delta switch
        {
            0 => "今天",
            -1 => "昨天",
            _ => string.Empty,
        };
    }

    private static string WeekdayLabel(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    private void CardBegin(string id, Vector2 size, ImGuiWindowFlags flags = ImGuiWindowFlags.NoScrollbar, Vector4? background = null)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.U32(background ?? Theme.Surface));
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.U32(Theme.Line.Alpha(0.72f)));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 9f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 1f);
        ImGui.BeginChild(id, size, true, flags | ImGuiWindowFlags.AlwaysUseWindowPadding);
    }

    private void CardEnd()
    {
        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }
}
