using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GilLedger.UI;

public sealed partial class MainWindow
{
    private void DrawSettings()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        var gap = 10f;
        var leftWidth = width * 0.55f - gap * 0.5f;
        var rightWidth = width - leftWidth - gap;

        ImGui.SetCursorScreenPos(start);
        CardBegin("##trackingSettings", new Vector2(leftWidth, 425f));
        ImGui.SetScrollY(0f);
        Ui.CardHead("AUTO CAPTURE", "自动记录", plugin.Tracker.Status);
        DrawTrackingSettings();
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 435f));
        CardBegin("##budgetSettings", new Vector2(leftWidth, 186f));
        ImGui.SetScrollY(0f);
        Ui.CardHead("BUDGET", "月度预算",
            plugin.Configuration.MonthlyBudget > 0 ? $"{plugin.Configuration.MonthlyBudget:N0} G" : "未设置");
        DrawBudgetSettings();
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(start.X + leftWidth + gap, start.Y));
        CardBegin("##dataSettings", new Vector2(rightWidth, 292f));
        ImGui.SetScrollY(0f);
        Ui.CardHead("DATA & BACKUP", "数据与备份",
            $"{plugin.Ledger.Document.Entries.Count} 条记录");
        DrawDataSettings();
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(start.X + leftWidth + gap, start.Y + 302f));
        CardBegin("##aboutSettings", new Vector2(rightWidth, 270f), ImGuiWindowFlags.None);
        ImGui.SetScrollY(0f);
        Ui.CardHead("ABOUT", "关于金币账簿", "v0.2.0");
        DrawAbout();
        CardEnd();

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 631f));
    }

    private void DrawTrackingSettings()
    {
        DrawToggleRow("trackAuto", "自动捕获金币变动",
            "在金币真正变化时记账，不读取聊天、不注入操作。", plugin.Configuration.TrackAutomatically,
            value =>
            {
                plugin.Configuration.TrackAutomatically = value;
                plugin.Configuration.Save();
                plugin.Tracker.RefreshBaseline();
            });

        DrawToggleRow("trackIncome", "同时记录金币收入",
            "关闭时只记花销；开启后，任务、出售和副本收入也会成账。", plugin.Configuration.TrackIncome,
            value =>
            {
                plugin.Configuration.TrackIncome = value;
                plugin.Configuration.Save();
            });

        DrawToggleRow("notifyChat", "自动记录时在聊天栏提示",
            "每笔自动捕获会发一条简短通知，方便当场核对。", plugin.Configuration.NotifyInChat,
            value =>
            {
                plugin.Configuration.NotifyInChat = value;
                plugin.Configuration.Save();
            });

        DrawToggleRow("showDtr", "在服务器信息栏显示今日花销",
            "鼠标左键点击服务器信息栏条目可打开账簿。", plugin.Configuration.ShowDtr,
            value =>
            {
                plugin.Configuration.ShowDtr = value;
                plugin.Configuration.Save();
            });

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var statusColor = !plugin.Tracker.HasCharacter
            ? Theme.InkMuted
            : plugin.Tracker.Paused
                ? Theme.Expense
                : Theme.Income;
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        draw.AddCircleFilled(pos + new Vector2(4f, 8f), 3f, Theme.U32(statusColor), 12);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 13f);
        ImGui.TextColored(Theme.U32(statusColor), plugin.Tracker.Status);
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), $"· {plugin.Tracker.CharacterLabel}");

        ImGui.Spacing();
        if (Ui.DarkButton(plugin.Configuration.Paused ? "继续记录" : "暂停记录", new Vector2(88f, 28f), "pauseToggle"))
        {
            plugin.Configuration.Paused = !plugin.Configuration.Paused;
            plugin.Configuration.Save();
            plugin.Tracker.RefreshBaseline();
            ShowToast(plugin.Configuration.Paused ? "自动记录已暂停" : "自动记录已继续", plugin.Configuration.Paused);
        }

        ImGui.SameLine();
        if (Ui.DarkButton("重新校准", new Vector2(82f, 28f), "recalibrate"))
        {
            plugin.Tracker.RefreshBaseline();
            ShowToast("已重新读取当前金币作为基准");
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "切换角色 / 登录后会自动校准");
    }

    private void DrawToggleRow(string id, string label, string hint, bool value, Action<bool> set)
    {
        var startX = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.U32(Theme.Ink), label);
        ImGui.SameLine();
        var toggleX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 38f;
        ImGui.SetCursorPosX(toggleX);
        var next = Ui.Toggle(id, value);
        if (next != value)
            set(next);

        ImGui.SetCursorPosX(startX);
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X - 8f);
        ImGui.TextColored(Theme.U32(Theme.InkMuted), hint);
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
    }

    private void DrawBudgetSettings()
    {
        if (!budgetInitialized)
        {
            budgetInitialized = true;
            budgetBuffer = plugin.Configuration.MonthlyBudget > 0
                ? plugin.Configuration.MonthlyBudget.ToString()
                : string.Empty;
        }

        ImGui.TextColored(Theme.U32(Theme.InkSoft), "每月花销上限（G）");
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "留空或 0 表示不设预算");
        ImGui.SetNextItemWidth(168f);
        ImGui.InputTextWithHint("##monthlyBudget", "例如 50000", ref budgetBuffer, 12);
        budgetBuffer = new string(budgetBuffer.Where(char.IsDigit).ToArray());
        ImGui.SameLine();
        if (Ui.GoldButton("保存", new Vector2(62f, 27f), "budgetSave"))
        {
            long parsed = 0;
            if (!string.IsNullOrWhiteSpace(budgetBuffer))
                long.TryParse(budgetBuffer, out parsed);
            plugin.Configuration.MonthlyBudget = Math.Clamp(parsed, 0, 999_999_999);
            plugin.Configuration.Save();
            budgetBuffer = plugin.Configuration.MonthlyBudget > 0
                ? plugin.Configuration.MonthlyBudget.ToString()
                : string.Empty;
            ShowToast(plugin.Configuration.MonthlyBudget > 0 ? "月度预算已保存" : "已取消月度预算");
        }

        ImGui.Spacing();
        var month = FirstOfMonth(DateTime.Today);
        var spent = Analytics.ForMonth(plugin.Ledger.Document.Entries, month, LedgerKind.Expense).Sum(entry => entry.Amount);
        var budget = plugin.Configuration.MonthlyBudget;
        if (budget > 0)
        {
            var fraction = (float)spent / budget;
            Ui.ProgressBar(fraction, new Vector2(ImGui.GetContentRegionAvail().X, 5f),
                fraction > 1f ? Theme.Danger : fraction > 0.85f ? Theme.Expense : Theme.Gold, Theme.LineSoft);
            ImGui.TextColored(Theme.U32(fraction > 1f ? Theme.Danger : Theme.InkMuted),
                fraction > 1f
                    ? $"本月已花 {spent:N0} G，超出预算 {spent - budget:N0} G"
                    : $"本月已花 {spent:N0} G，还剩 {budget - spent:N0} G");
        }
        else
        {
            ImGui.TextColored(Theme.U32(Theme.InkMuted), "设置预算后，总览会显示月度额度进度。");
        }
    }

    private void DrawDataSettings()
    {
        var path = plugin.Ledger.CurrentPath;
        ImGui.TextColored(Theme.U32(Theme.InkSoft), "当前角色");
        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), plugin.Tracker.CharacterLabel);
        ImGui.TextColored(Theme.U32(Theme.InkSoft), "账簿位置");
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Theme.U32(Theme.InkMuted), string.IsNullOrEmpty(path) ? "登录后自动创建" : path);
        ImGui.PopTextWrapPos();

        ImGui.Spacing();
        if (Ui.DarkButton("导出 CSV", new Vector2(92f, 29f), "settingsCsv"))
            ExportCsv();
        ImGui.SameLine();
        if (Ui.DarkButton("JSON 备份", new Vector2(92f, 29f), "settingsJson"))
        {
            try
            {
            var output = DataExport.ExportJson(Plugin.DataDirectory, plugin.Ledger.Document);
                ShowToast($"备份已写入 {Path.GetFileName(output)}");
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[GilLedger] JSON 备份失败");
                ShowToast("备份失败，详情见 Dalamud 日志", true);
            }
        }

        ImGui.SameLine();
        if (Ui.DarkButton("打开文件夹", new Vector2(96f, 29f), "settingsFolder"))
        {
            try
            {
                DataExport.OpenFolder(plugin.Ledger.DataDirectory);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[GilLedger] 打开数据目录失败");
                ShowToast("无法打开数据目录", true);
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (Ui.DangerButton("清空全部流水", new Vector2(112f, 29f), "settingsClear"))
        {
            AskConfirm("清空全部流水？",
                "这会删除当前角色的所有金币流水，并把起始余额重新设为当前金库余额。角色和设置会保留，操作无法撤销。",
                "清空", () =>
                {
                    plugin.Ledger.Clear();
                    if (plugin.Tracker.CurrentGil >= 0)
                        plugin.Ledger.SetStartingGil(plugin.Tracker.CurrentGil);
                    plugin.Ledger.Flush();
                    ShowToast("账簿已清空");
                });
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "建议先导出备份");
        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "删除角色或重装插件不会自动删除这些本地账簿。");
    }

    private void DrawAbout()
    {
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Theme.U32(Theme.InkSoft),
            "自动记录读取的是你当前角色金库余额的整数变化。一次金币减少会落成一笔花销，增加则在你开启「记录收入」后落成收入。");
        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.InkMuted),
            "插件不会读取聊天、物品详情或市场报价，也不发送任何网络请求。分类是根据当时打开的界面推断的，猜错了可以直接点开修改。");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(Theme.U32(Theme.GoldDim), "每一枚金币，都有迹可循。");
        ImGui.TextColored(Theme.U32(Theme.InkMuted), "金币账簿 · Gil Ledger · 本地数据");
        ImGui.Spacing();
        if (Ui.DarkButton("复位窗口", new Vector2(82f, 26f), "settingsResetWindow"))
            ResetPlacement();
    }
}
