using System.Numerics;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using GilLedger.UI;

namespace GilLedger;

public sealed class Plugin : IDalamudPlugin
{
    public const string Command = "/gil";
    public const string ChineseCommand = "/金币账簿";

    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IDtrBar DtrBar { get; private set; } = null!;

    private readonly WindowSystem windowSystem = new("GilLedger");
    private readonly IDtrBarEntry? dtrEntry;
    private DateTime nextDtrUpdate = DateTime.MinValue;

    public Plugin()
    {
        Configuration = Configuration.Load();
        if (Configuration.Version < 2)
        {
            // v0.2 starts recording income for existing users. Previously this was opt-in,
            // so an old configuration almost always meant that income was silently ignored.
            Configuration.TrackIncome = true;
            Configuration.Version = 2;
            Configuration.Save();
            Log.Information("[GilLedger] migrated configuration to v2; income tracking enabled");
        }

        Ledger = new LedgerRepository(DataDirectory, Log);
        Tracker = new GilTracker(this);
        Window = new MainWindow(this);
        Floating = new FloatingWindow(this, Window);
        windowSystem.AddWindow(Window);
        windowSystem.AddWindow(Floating);

        Tracker.Captured += OnCaptured;

        Framework.Update += OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        ClientState.Login += OnLogin;
        ClientState.Logout += OnLogout;

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "打开金币账簿；/gil income 进账统计；/gil add [金额] [备注] 补记；/gil addincome [金额] [备注] 补记进账；/gil pause 暂停/继续；/gil float 悬浮窗；/gil csv 导出；/gil status 状态；/gil reset 复位窗口；/gil budget 40000 设预算",
        });
        CommandManager.AddHandler(ChineseCommand, new CommandInfo(OnCommand)
        {
            HelpMessage = "同 /gil",
        });

        try
        {
            dtrEntry = DtrBar.Get("金币账簿");
            if (dtrEntry is not null)
            {
                dtrEntry.Text = "金币账簿";
                dtrEntry.Tooltip = "左键打开金币账簿";
                dtrEntry.OnClick = _ => ToggleWindow();
                dtrEntry.Shown = Configuration.ShowDtr;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[GilLedger] 无法创建 DTR 条目");
        }

        if (Configuration.OpenOnStartup)
        {
            Window.IsOpen = true;
            Configuration.OpenOnStartup = false;
            Configuration.Save();
        }

        if (Configuration.ShowFloatingWindow && ClientState.IsLoggedIn)
            Floating.IsOpen = true;

        Log.Information("[GilLedger] loaded; auto={Auto}, income={Income}, budget={Budget}",
            Configuration.TrackAutomatically, Configuration.TrackIncome, Configuration.MonthlyBudget);
    }

    public static Plugin Instance { get; private set; } = null!;
    public static string DataDirectory =>
        System.IO.Path.Combine(PluginInterface.GetPluginConfigDirectory(), "SGTGilLedger");
    public Configuration Configuration { get; }
    public LedgerRepository Ledger { get; }
    public GilTracker Tracker { get; }
    public MainWindow Window { get; }
    public FloatingWindow Floating { get; private set; } = null!;

    public void Dispose()
    {
        Ledger.Flush();
        Tracker.Captured -= OnCaptured;
        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        ClientState.Login -= OnLogin;
        ClientState.Logout -= OnLogout;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ChineseCommand);
        dtrEntry?.Remove();
        windowSystem.RemoveAllWindows();
        Window.Dispose();
        Instance = null!;
        Log.Information("[GilLedger] disposed");
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        Tracker.Update();
        Ledger.Tick();
        UpdateDtr();
    }

    private void OnCaptured(LedgerEntry entry)
    {
        Window.NotifyCaptured(entry);
        if (!Configuration.NotifyInChat)
            return;

        var kind = entry.Kind == LedgerKind.Expense ? "支出" : "收入";
        ChatGui.Print($"[金币账簿] 自动记下{kind} {entry.Amount:N0} G · {entry.Category.Name}" +
                      (string.IsNullOrWhiteSpace(entry.Note) ? string.Empty : $" · {entry.Note}"), "金币账簿");
    }

    private void UpdateDtr()
    {
        if (dtrEntry is null)
            return;

        var now = DateTime.UtcNow;
        if (now < nextDtrUpdate)
            return;
        nextDtrUpdate = now.AddSeconds(2);
        dtrEntry.Shown = Configuration.ShowDtr;
        if (!Configuration.ShowDtr)
            return;

        if (!Tracker.HasCharacter)
        {
            dtrEntry.Text = "金币账簿 · 等待登录";
            return;
        }

        var todayExpense = Analytics.ForDay(Ledger.Document.Entries, DateTime.Today, LedgerKind.Expense)
            .Sum(entry => entry.Amount);
        var todayIncome = Analytics.ForDay(Ledger.Document.Entries, DateTime.Today, LedgerKind.Income)
            .Sum(entry => entry.Amount);
        dtrEntry.Text = $"今日 −{todayExpense:N0}  +{todayIncome:N0}";
        dtrEntry.Tooltip = $"金币账簿 · 本月花销 {MonthExpense():N0} G · 本月进账 {MonthIncome():N0} G\n左键打开账簿";
    }

    private long MonthExpense()
    {
        var today = DateTime.Today;
        return Analytics.ForMonth(Ledger.Document.Entries, new DateTime(today.Year, today.Month, 1), LedgerKind.Expense)
            .Sum(entry => entry.Amount);
    }

    private long MonthIncome()
    {
        var today = DateTime.Today;
        return Analytics.ForMonth(Ledger.Document.Entries, new DateTime(today.Year, today.Month, 1), LedgerKind.Income)
            .Sum(entry => entry.Amount);
    }

    private void OnLogin()
    {
        Tracker.RefreshBaseline();
        if (Configuration.ShowFloatingWindow)
            Floating.IsOpen = true;
    }

    private void OnLogout(int type, int code)
    {
        Ledger.Flush();
        Tracker.RefreshBaseline();
        Window.IsOpen = false;
        Floating.IsOpen = false;
    }

    public void ToggleWindow()
    {
        if (!Window.IsOpen)
        {
            Window.IsOpen = true;
            Window.BringToFront();
        }
        else
        {
            Window.IsOpen = false;
        }
    }

    public void ToggleFloatingWindow() => SetFloatingVisible(!Floating.IsOpen);

    public void SetFloatingVisible(bool visible)
    {
        Floating.IsOpen = visible;
        Configuration.ShowFloatingWindow = visible;
        Configuration.Save();
        if (visible)
            Floating.BringToFront();
    }

    private void OnCommand(string command, string args)
    {
        args = (args ?? string.Empty).Trim();
        var lower = args.ToLowerInvariant();

        if (lower.StartsWith("budget ", StringComparison.Ordinal) || lower.StartsWith("预算 ", StringComparison.Ordinal))
        {
            var raw = lower.StartsWith("budget ", StringComparison.Ordinal) ? args[7..].Trim() : args[3..].Trim();
            if (!long.TryParse(raw.Replace(",", string.Empty), out var budget) || budget < 0)
            {
                ChatGui.Print("[金币账簿] 预算需要是非负整数，例如 /gil budget 40000", "金币账簿");
                return;
            }

            Configuration.MonthlyBudget = Math.Clamp(budget, 0, 999_999_999);
            Configuration.Save();
            Window.ShowPage("overview");
            Window.ShowToast(Configuration.MonthlyBudget > 0 ? $"月度预算已设为 {Configuration.MonthlyBudget:N0} G" : "已取消月度预算");
            return;
        }

        if (lower is "float" or "悬浮窗" or "浮窗")
        {
            ToggleFloatingWindow();
            Window.ShowToast(Floating.IsOpen ? "悬浮窗已打开" : "悬浮窗已关闭");
            return;
        }

        if (lower is "float collapse" or "悬浮窗收起" or "悬浮窗折叠")
        {
            SetFloatingVisible(true);
            Floating.SetCollapsed(true);
            return;
        }

        if (lower is "float expand" or "悬浮窗展开")
        {
            SetFloatingVisible(true);
            Floating.SetCollapsed(false);
            return;
        }

        if (lower is "income on" or "收入 on" or "income off" or "收入 off")
        {
            var enable = lower.EndsWith("on", StringComparison.Ordinal);
            Configuration.TrackIncome = enable;
            Configuration.Save();
            Window.ShowToast(enable ? "开始同时记录金币收入" : "只记录金币花销");
            return;
        }

        if (lower.StartsWith("addincome ", StringComparison.Ordinal) ||
            lower.StartsWith("add-income ", StringComparison.Ordinal) ||
            lower.StartsWith("补记进账 ", StringComparison.Ordinal))
        {
            var space = args.IndexOf(' ');
            var rest = space >= 0 ? args[(space + 1)..].Trim() : string.Empty;
            var parts = rest.Split([' ', '　'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !long.TryParse(parts[0].Replace(",", string.Empty), out var amount) ||
                amount is <= 0 or > 999_999_999)
            {
                ChatGui.Print("[金币账簿] 用法：/gil addincome 5000 备注", "金币账簿");
                return;
            }

            var entry = new LedgerEntry
            {
                TimeUtc = DateTime.UtcNow,
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow,
                Amount = amount,
                Kind = LedgerKind.Income,
                CategoryId = "other-income",
                Note = parts.Length > 1 ? parts[1].Trim() : string.Empty,
                Context = "手记",
                IsAuto = false,
                BalanceAfter = Tracker.CurrentGil,
            };
            Ledger.Add(entry);
            Ledger.Flush();
            Window.ShowPage("income");
            Window.ShowToast($"已补记进账 {amount:N0} G");
            ChatGui.Print($"[金币账簿] 已补记进账 {amount:N0} G{(entry.Note.Length > 0 ? $" · {entry.Note}" : string.Empty)}", "金币账簿");
            return;
        }

        if (lower.StartsWith("add ", StringComparison.Ordinal) || lower.StartsWith("补记 ", StringComparison.Ordinal))
        {
            var rest = lower.StartsWith("add ", StringComparison.Ordinal) ? args[4..].Trim() : args[3..].Trim();
            var parts = rest.Split([' ', '　'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !long.TryParse(parts[0].Replace(",", string.Empty), out var amount) ||
                amount is <= 0 or > 999_999_999)
            {
                ChatGui.Print("[金币账簿] 用法：/gil add 1250 备注", "金币账簿");
                return;
            }

            var entry = new LedgerEntry
            {
                TimeUtc = DateTime.UtcNow,
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow,
                Amount = amount,
                Kind = LedgerKind.Expense,
                CategoryId = "other",
                Note = parts.Length > 1 ? parts[1].Trim() : string.Empty,
                Context = "手记",
                IsAuto = false,
                BalanceAfter = Tracker.CurrentGil,
            };
            Ledger.Add(entry);
            Ledger.Flush();
            Window.ShowPage("ledger");
            Window.ShowToast($"已补记 {amount:N0} G");
            ChatGui.Print($"[金币账簿] 已补记 {amount:N0} G{(entry.Note.Length > 0 ? $" · {entry.Note}" : string.Empty)}", "金币账簿");
            return;
        }

        switch (lower)
        {
            case "":
                ToggleWindow();
                break;
            case "add":
            case "记":
            case "补记":
                Window.OpenNewEntry();
                break;
            case "reset":
            case "复位":
                Window.ResetPlacement();
                break;
            case "ledger":
            case "流水":
                Window.ShowPage("ledger");
                break;
            case "stats":
            case "统计":
                Window.ShowPage("stats");
                break;
            case "income":
            case "进账":
            case "收入":
                Window.ShowPage("income");
                break;
            case "settings":
            case "设置":
                Window.ShowPage("settings");
                break;
            case "overview":
            case "总览":
                Window.ShowPage("overview");
                break;
            case "pause":
            case "暂停":
                Configuration.Paused = !Configuration.Paused;
                Configuration.Save();
                Tracker.RefreshBaseline();
                Window.ShowToast(Configuration.Paused ? "自动记录已暂停" : "自动记录已继续", Configuration.Paused);
                break;
            case "status":
            case "状态":
                ChatGui.Print($"[金币账簿] {Tracker.Status} · {Tracker.CharacterLabel} · 当前金币 {Tracker.CurrentGil:N0} · 本月进账 {MonthIncome():N0} G · 本月支出 {MonthExpense():N0} G", "金币账簿");
                break;
            case "csv":
            case "导出":
                try
                {
            var path = DataExport.ExportCsv(DataDirectory, Ledger.Document);
                    ChatGui.Print($"[金币账簿] 已导出 CSV：{path}", "金币账簿");
                    Window.ShowToast("CSV 已导出到数据目录");
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "[GilLedger] CSV export failed");
                    ChatGui.PrintError($"[金币账簿] 导出失败：{ex.Message}");
                }
                break;
            default:
                ChatGui.Print("[金币账簿] 用法：/gil、/gil income、/gil add、/gil addincome、/gil pause、/gil csv、/gil status", "金币账簿");
                break;
        }
    }
}
