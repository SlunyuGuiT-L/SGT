using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Windowing;
using DpsOutputSwitcher.Windows;

namespace DpsOutputSwitcher;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    private const string Command = "/acrswitch";
    private readonly WindowSystem windowSystem = new("CombatEngineSwitcher");
    private readonly MainWindow window;
    public Configuration Configuration { get; }
    public EngineManager Manager { get; }

    public Plugin()
    {
        Configuration = Configuration.Load();
        Manager = new EngineManager(PluginInterface, CommandManager, Configuration);
        window = new MainWindow(this, Manager);
        window.IsOpen = true;
        windowSystem.AddWindow(window);
        CommandManager.AddHandler(Command, new CommandInfo((_, _) => window.Toggle())
        {
            HelpMessage = "打开自动战斗插件切换悬浮条",
        });
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
    }

    public void ToggleUi() => window.Toggle();

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        CommandManager.RemoveHandler(Command);
        windowSystem.RemoveAllWindows();
    }
}
