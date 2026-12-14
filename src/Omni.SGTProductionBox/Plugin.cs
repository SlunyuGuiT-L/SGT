using System;
using System.Collections.Generic;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SGTProductionBox.Crafting;
using SGTProductionBox.Services;
using SGTProductionBox.Windows;

namespace SGTProductionBox;

/// <summary>插件入口。</summary>
public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IGameInventory GameInventory { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/sgt";
    private const string CommandAlias = "/sgtbox";

    public Configuration Configuration { get; init; }
    public static string DataDirectory =>
        System.IO.Path.Combine(PluginInterface.GetPluginConfigDirectory(), "SGTProductionBox");
    public CraftData CraftData { get; init; }
    public ArtisanIpc Artisan { get; init; }
    public InventoryService Inventory { get; init; }
    public GatherBuddyIpc GatherBuddy { get; init; }
    public LifestreamIpc Lifestream { get; init; }
    public ProductionAutomation Automation { get; init; }
    public PushService Push { get; init; }
    public ArtisanSupervisor Supervisor { get; init; }

    public readonly WindowSystem WindowSystem = new("SGTProductionBox");

    private MainWindow MainWindow { get; init; }
    private ConfigWindow ConfigWindow { get; init; }
    private CraftBarWindow CraftBarWindow { get; init; }

    public Plugin()
    {
        Configuration = Configuration.Load();

        if (Configuration.CraftLists.Count == 0)
        {
            Configuration.CraftLists.Add(new CraftList { Name = "默认清单" });
            Configuration.ActiveListIndex = 0;
            Configuration.Save();
        }

        CraftData = new CraftData(DataManager.Excel);
        Artisan = new ArtisanIpc(PluginInterface);
        Inventory = new InventoryService(GameInventory);
        GatherBuddy = new GatherBuddyIpc(PluginInterface);
        Lifestream = new LifestreamIpc(PluginInterface);
        Push = new PushService(Log);
        Automation = new ProductionAutomation(CraftData, Inventory, GatherBuddy, Lifestream, Artisan, ChatGui, Push, Configuration);
        Supervisor = new ArtisanSupervisor(
            CraftData,
            Inventory,
            Artisan,
            ChatGui,
            Push,
            Configuration,
            Log,
            () => MainWindow?.ActiveCraftList(),
            () => Automation.Running);
        Framework.Update += OnFrameworkUpdate;

        MainWindow = new MainWindow(this);
        ConfigWindow = new ConfigWindow(this);
        CraftBarWindow = new CraftBarWindow(this);

        WindowSystem.AddWindow(MainWindow);
        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(CraftBarWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "打开/关闭 SGT Production Box。参数：craft 打开制作栏，config 打开设置，add <物品名> 直接加入当前清单。",
        });

        CommandManager.AddHandler(CommandAlias, new CommandInfo(OnCommand)
        {
            HelpMessage = "同 /sgt。",
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;

        Log.Information($"SGT Production Box 已加载：{typeof(Plugin).Assembly.GetName().Name} {typeof(Plugin).Assembly.GetName().Version}");
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;

        WindowSystem.RemoveAllWindows();
        Supervisor.Stop(silent: true);
        MainWindow.Dispose();
        ConfigWindow.Dispose();
        CraftBarWindow.Dispose();
        Artisan.Dispose();
        GatherBuddy.Dispose();
        Lifestream.Dispose();
        Framework.Update -= OnFrameworkUpdate;
        Automation.Dispose();

        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(CommandAlias);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        Automation.Tick();
        Supervisor.Tick();
    }

    /// <summary>按当前清单启动制作监督（制作栏用）。</summary>
    public void StartSupervisor()
    {
        if (!Configuration.UseArtisan)
        {
            ChatGui.PrintError("[SGT] 设置里关闭了 Artisan 联动，先打开。");
            return;
        }

        Supervisor.Start(MainWindow.ActiveCraftList(), out _);
    }

    /// <summary>当前清单（制作栏生成任务用）。</summary>
    public CraftList ActiveCraftList() => MainWindow.ActiveCraftList();

    /// <summary>
    /// 把当前清单里所有目标物品数量乘以 <paramref name="factor"/>（逆推：改一个材料，全表按比例变）。
    /// </summary>
    public bool ScaleActiveList(double factor, out int count)
    {
        count = 0;
        if (double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0)
        {
            return false;
        }

        var list = MainWindow.ActiveCraftList();
        if (list.Entries.Count == 0)
        {
            ChatGui.PrintError("[SGT] 清单是空的，先加物品。");
            return false;
        }

        foreach (var entry in list.Entries)
        {
            entry.Amount = Math.Clamp((int)Math.Round(entry.Amount * factor), 1, 99999);
            count++;
        }

        Configuration.Save();
        MainWindow.InvalidateCaches();
        return true;
    }

    /// <summary>从设置窗口启动自动流程：当前清单 → 采集等待 → 回房屋 → Artisan 制作。</summary>
    public void StartAutomation()
    {
        if (!Artisan.IsInstalled)
        {
            ChatGui.PrintError("[SGT] 未检测到 Artisan，无法自动制作。");
            return;
        }

        if (Configuration.AutoReturnTarget != 0 && !Lifestream.IsInstalled)
        {
            ChatGui.PrintError("[SGT] 未检测到 Lifestream，无法自动回房屋。请选择「不返回」或安装 Lifestream。");
            return;
        }

        Automation.Start(MainWindow.ActiveCraftList(), Configuration.AutoReturnTarget);
    }

    private void OnCommand(string command, string args)
    {
        var text = args.Trim();

        if (text.StartsWith("add ", StringComparison.OrdinalIgnoreCase))
        {
            var query = text[4..].Trim();
            if (MainWindow.AddItemByName(query))
            {
                ChatGui.Print($"[SGT] 已把「{query}」加入清单。");
            }
            else
            {
                ChatGui.PrintError($"[SGT] 没找到「{query}」，试试更完整的物品名。");
            }

            return;
        }

        switch (text.ToLowerInvariant())
        {
            case "config":
            case "settings":
            case "设置":
                ConfigWindow.Toggle();
                break;

            case "craft":
            case "bar":
            case "制作栏":
                CraftBarWindow.Toggle();
                break;

            default:
                MainWindow.Toggle();
                break;
        }
    }

    public void ToggleConfigUi() => ConfigWindow.Toggle();

    public void ToggleMainUi() => MainWindow.Toggle();

    public void ToggleCraftBar() => CraftBarWindow.Toggle();
}
