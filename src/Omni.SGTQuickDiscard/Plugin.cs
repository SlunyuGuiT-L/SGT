using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SGTQuickDiscard.Services;
using SGTQuickDiscard.Windows;

namespace SGTQuickDiscard;

/// <summary>
/// 快速丢弃：把背包物品列成一张表，标记垃圾后一键整组丢掉。
/// 只调用游戏自己的丢弃接口，不动背包以外的任何数据；每次丢弃都会回读背包确认结果。
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/qd";
    private const string CommandAlias = "/快速丢弃";

    private readonly HashSet<VirtualKey> captureBaseline = new();
    private DateTime captureStarted;
    private bool hotkeyDown;
    private bool warmedUp;

    public Configuration Configuration { get; }

    public ItemScanner Scanner { get; }

    public DiscardService Discarder { get; }

    public WindowSystem WindowSystem { get; } = new("SGTQuickDiscard");

    public MainWindow MainWindow { get; }

    public ConfigWindow ConfigWindow { get; }

    public bool CapturingHotkey { get; private set; }

    public Plugin()
    {
        Configuration = Configuration.Load();
        Scanner = new ItemScanner(DataManager);
        Discarder = new DiscardService(ChatGui);

        MainWindow = new MainWindow(this);
        ConfigWindow = new ConfigWindow(this);
        WindowSystem.AddWindow(MainWindow);
        WindowSystem.AddWindow(ConfigWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "打开/关闭「快速丢弃」。参数：junk 丢弃垃圾列表，config 设置，add <名称|ID>，remove <名称|ID>，clear 清空垃圾列表。",
        });
        CommandManager.AddHandler(CommandAlias, new CommandInfo(OnCommand)
        {
            HelpMessage = "同 /qd。",
        });

        ContextMenu.OnMenuOpened += OnMenuOpened;
        Framework.Update += OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;

        Log.Information(
            $"[快速丢弃] 已加载 {typeof(Plugin).Assembly.GetName().Version}，垃圾列表 {Configuration.JunkItemIds.Count} 种");
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        ContextMenu.OnMenuOpened -= OnMenuOpened;
        Framework.Update -= OnFrameworkUpdate;

        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(CommandAlias);

        WindowSystem.RemoveAllWindows();
        MainWindow.Dispose();
        ConfigWindow.Dispose();
    }

    public void ToggleMainUi() => MainWindow.Toggle();

    public void ToggleConfigUi() => ConfigWindow.Toggle();

    /// <summary>当前热键的文字描述。</summary>
    public string HotkeyText()
    {
        if (Configuration.HotkeyKey == 0)
        {
            return "未设置";
        }

        var parts = new List<string>();
        if (Configuration.HotkeyCtrl)
        {
            parts.Add("Ctrl");
        }

        if (Configuration.HotkeyAlt)
        {
            parts.Add("Alt");
        }

        if (Configuration.HotkeyShift)
        {
            parts.Add("Shift");
        }

        parts.Add(((VirtualKey)Configuration.HotkeyKey).ToString());
        return string.Join(" + ", parts);
    }

    public void BeginHotkeyCapture()
    {
        CapturingHotkey = true;
        captureStarted = DateTime.UtcNow;
        captureBaseline.Clear();

        foreach (var key in KeyState.GetValidVirtualKeys())
        {
            if (KeyState[key])
            {
                captureBaseline.Add(key);
            }
        }
    }

    public void CancelHotkeyCapture() => CapturingHotkey = false;

    /// <summary>把垃圾列表里当前背包中存在的物品全部丢掉。</summary>
    public void DiscardJunk()
    {
        if (!ClientState.IsLoggedIn)
        {
            ChatGui.Print("[快速丢弃] 还没进入游戏。");
            return;
        }

        var junk = Scanner.Scan(Configuration.IncludeSaddlebags, Configuration.JunkItemIds)
            .Where(stack => stack.IsJunk)
            .ToList();

        if (junk.Count == 0)
        {
            ChatGui.Print("[快速丢弃] 垃圾列表里的物品现在都不在背包里。");
            return;
        }

        RequestDiscard(junk);
    }

    /// <summary>请求丢弃这些物品：先按保护选项过滤，再决定是弹确认框还是直接丢。</summary>
    public void RequestDiscard(IReadOnlyList<ItemStack> stacks)
    {
        var plans = new List<DiscardPlan>();
        var blocked = new List<string>();

        foreach (var stack in stacks)
        {
            if (!stack.CanDiscard)
            {
                blocked.Add(stack.Name);
                continue;
            }

            if (Configuration.SkipCollectables && stack.IsCollectable)
            {
                continue;
            }

            var slots = new List<ItemSlot>();
            foreach (var slot in stack.Slots)
            {
                if (Configuration.ProtectHq && slot.IsHq)
                {
                    continue;
                }

                slots.Add(slot);
            }

            if (slots.Count > 0)
            {
                plans.Add(new DiscardPlan(stack, slots));
            }
        }

        if (blocked.Count > 0)
        {
            ChatGui.Print(
                $"[快速丢弃] 这些物品游戏不允许丢弃：{string.Join("、", blocked.Take(5))}{(blocked.Count > 5 ? " 等" : string.Empty)}");
        }

        if (plans.Count == 0)
        {
            ChatGui.Print("[快速丢弃] 没有可丢弃的物品（可能被 HQ / 收藏品保护选项跳过了）。");
            return;
        }

        if (Configuration.ConfirmBeforeDiscard)
        {
            MainWindow.AskConfirm(plans);
        }
        else
        {
            Discarder.Enqueue(plans);
        }
    }

    /// <summary>把物品加入垃圾列表（已经在列表里就返回 false）。</summary>
    public bool AddJunkItem(uint itemId, string name)
    {
        if (!Configuration.JunkItemIds.Add(itemId))
        {
            return false;
        }

        Configuration.Save();
        ChatGui.Print($"[快速丢弃] 「{name}」已加入垃圾列表。");
        return true;
    }

    /// <summary>把物品移出垃圾列表（不在列表里就返回 false）。</summary>
    public bool RemoveJunkItem(uint itemId, string name)
    {
        if (!Configuration.JunkItemIds.Remove(itemId))
        {
            return false;
        }

        Configuration.Save();
        ChatGui.Print($"[快速丢弃] 「{name}」已移出垃圾列表。");
        return true;
    }

    /// <summary>切换某个物品是否在垃圾列表里。</summary>
    public void ToggleJunk(uint itemId, string name)
    {
        if (Configuration.JunkItemIds.Remove(itemId))
        {
            Configuration.Save();
            ChatGui.Print($"[快速丢弃] 「{name}」已移出垃圾列表。");
        }
        else
        {
            Configuration.JunkItemIds.Add(itemId);
            Configuration.Save();
            ChatGui.Print($"[快速丢弃] 「{name}」已加入垃圾列表。");
        }
    }

    private void DiscardSingle(uint itemId)
    {
        var stack = Scanner.Scan(Configuration.IncludeSaddlebags, Configuration.JunkItemIds)
            .FirstOrDefault(item => item.ItemId == itemId);

        if (stack is null)
        {
            ChatGui.Print("[快速丢弃] 背包里没有这个物品。");
            return;
        }

        RequestDiscard(new[] { stack });
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!warmedUp)
        {
            try
            {
                Scanner.WarmUp();
                warmedUp = true;
            }
            catch (Exception ex)
            {
                Log.Debug($"[快速丢弃] 物品表还没准备好：{ex.Message}");
            }
        }

        Discarder.Tick();
        UpdateHotkey();
    }

    private void UpdateHotkey()
    {
        if (CapturingHotkey)
        {
            if (DateTime.UtcNow - captureStarted > TimeSpan.FromSeconds(15))
            {
                CapturingHotkey = false;
                return;
            }

            if (KeyState[VirtualKey.ESCAPE])
            {
                CapturingHotkey = false;
                ChatGui.Print("[快速丢弃] 已取消设置热键。");
                return;
            }

            foreach (var key in KeyState.GetValidVirtualKeys())
            {
                if (key is VirtualKey.CONTROL or VirtualKey.SHIFT or VirtualKey.MENU)
                {
                    continue;
                }

                if (!KeyState[key] || captureBaseline.Contains(key))
                {
                    continue;
                }

                Configuration.HotkeyKey = (int)key;
                Configuration.HotkeyCtrl = KeyState[VirtualKey.CONTROL];
                Configuration.HotkeyShift = KeyState[VirtualKey.SHIFT];
                Configuration.HotkeyAlt = KeyState[VirtualKey.MENU];
                Configuration.Save();
                CapturingHotkey = false;

                // 刚按下的这个键还按着，记下来避免设置完立刻触发一次丢弃。
                hotkeyDown = true;

                ChatGui.Print($"[快速丢弃] 热键已设为 {HotkeyText()}。");
                return;
            }

            return;
        }

        if (!Configuration.HotkeyEnabled || Configuration.HotkeyKey == 0)
        {
            hotkeyDown = false;
            return;
        }

        var hotkey = (VirtualKey)Configuration.HotkeyKey;
        var down = KeyState[hotkey];

        if (down
            && !hotkeyDown
            && ClientState.IsLoggedIn
            && KeyState[VirtualKey.CONTROL] == Configuration.HotkeyCtrl
            && KeyState[VirtualKey.SHIFT] == Configuration.HotkeyShift
            && KeyState[VirtualKey.MENU] == Configuration.HotkeyAlt)
        {
            DiscardJunk();
        }

        hotkeyDown = down;
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        try
        {
            HandleMenuOpened(args);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[快速丢弃] 右键菜单处理失败");
        }
    }

    private void HandleMenuOpened(IMenuOpenedArgs args)
    {
        if (!Configuration.ShowContextMenuEntry || args.MenuType != ContextMenuType.Inventory)
        {
            return;
        }

        if (args.Target is not MenuTargetInventory { TargetItem: { } item } || item.IsEmpty || item.ItemId == 0)
        {
            return;
        }

        var itemId = item.BaseItemId != 0 ? item.BaseItemId : item.ItemId;
        var name = Scanner.Describe(itemId).Name;
        var isJunk = Configuration.JunkItemIds.Contains(itemId);

        args.AddMenuItem(new MenuItem
        {
            Name = isJunk ? "移出快速丢弃垃圾列表" : "加入快速丢弃垃圾列表",
            UseDefaultPrefix = true,
            Priority = 0,
            OnClicked = _ => ToggleJunk(itemId, name),
        });

        args.AddMenuItem(new MenuItem
        {
            Name = "快速丢弃这一组",
            UseDefaultPrefix = true,
            Priority = 0,
            OnClicked = _ => DiscardSingle(itemId),
        });
    }

    private void OnCommand(string command, string args)
    {
        var text = (args ?? string.Empty).Trim();
        var lower = text.ToLowerInvariant();

        if (lower.StartsWith("add ", StringComparison.Ordinal))
        {
            AddJunk(text[4..].Trim());
            return;
        }

        if (lower.StartsWith("remove ", StringComparison.Ordinal))
        {
            RemoveJunk(text[7..].Trim());
            return;
        }

        switch (lower)
        {
            case "":
                ToggleMainUi();
                break;

            case "junk":
            case "丢":
                DiscardJunk();
                break;

            case "config":
            case "设置":
                ToggleConfigUi();
                break;

            case "clear":
                ClearJunk();
                break;

            case "diag":
                Diagnostics.Dump();
                ChatGui.Print("[快速丢弃] 背包诊断已写入 SGTQuickDiscard\\diag.txt");
                break;

            default:
                ChatGui.Print("[快速丢弃] 用法：/qd [junk|config|clear|add <名称|ID>|remove <名称|ID>]");
                break;
        }
    }

    private void AddJunk(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            ChatGui.Print("[快速丢弃] 用法：/qd add <物品名或 ID>");
            return;
        }

        var itemId = Scanner.FindIdByName(query);
        if (itemId == 0)
        {
            ChatGui.PrintError($"[快速丢弃] 没找到物品「{query}」。");
            return;
        }

        if (!Configuration.JunkItemIds.Add(itemId))
        {
            ChatGui.Print($"[快速丢弃] 「{Scanner.Describe(itemId).Name}」已经在垃圾列表里了。");
            return;
        }

        Configuration.Save();
        ChatGui.Print($"[快速丢弃] 「{Scanner.Describe(itemId).Name}」已加入垃圾列表。");
    }

    private void RemoveJunk(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            ChatGui.Print("[快速丢弃] 用法：/qd remove <物品名或 ID>");
            return;
        }

        var itemId = Scanner.FindIdByName(query);
        if (itemId == 0)
        {
            ChatGui.PrintError($"[快速丢弃] 没找到物品「{query}」。");
            return;
        }

        if (Configuration.JunkItemIds.Remove(itemId))
        {
            Configuration.Save();
            ChatGui.Print($"[快速丢弃] 「{Scanner.Describe(itemId).Name}」已移出垃圾列表。");
        }
        else
        {
            ChatGui.Print($"[快速丢弃] 「{Scanner.Describe(itemId).Name}」不在垃圾列表里。");
        }
    }

    /// <summary>清空垃圾列表。</summary>
    public void ClearJunk()
    {
        var count = Configuration.JunkItemIds.Count;
        Configuration.JunkItemIds.Clear();
        Configuration.Save();
        ChatGui.Print($"[快速丢弃] 已清空垃圾列表（{count} 种）。");
    }
}
