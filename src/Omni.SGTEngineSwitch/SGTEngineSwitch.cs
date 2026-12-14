using System;
using System.Collections.Generic;
using System.Reflection;
using Dalamud.IoC;
using Dalamud.Plugin;
using OmniToolbox.Common.Module.Abstractions;
using OmniToolbox.Common.Module.Enums;
using OmniToolbox.Common.Module.Models;
using OmniToolbox.Host;
using OmniToolbox.UI;
using TreeTools.Lifecycle;

namespace SGT.OmniModules;

/// <summary>
/// SGT 战斗引擎切换：把 DpsOutputSwitcher 的悬浮条和切换逻辑包装成 Omni 在线模块。
/// </summary>
[ModuleApiVersion(1)]
public sealed class SGTEngineSwitch : OmniModuleBase
{
    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Combat,
        Author = "SGT",
    };

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(new Dictionary<string, string>
    {
        ["Title"] = "SGT 战斗引擎切换",
        ["Description"] = "悬浮条快速选择 RSR、PromeRotation、AEAssist4、AEAssist3，并在已安装的引擎之间切换。",
    });

    private DpsOutputSwitcher.Plugin? plugin;

    protected override void OnStart(FeatureLifetime activation)
    {
        plugin = LegacyPluginHost.Create<DpsOutputSwitcher.Plugin>();
        activation.OnStopping(StopPlugin);
    }

    protected override void OnStop() => StopPlugin();

    private void StopPlugin()
    {
        var current = plugin;
        plugin = null;
        current?.Dispose();
    }
}

/// <summary>
/// 旧版独立插件依靠卫月的 [PluginService] 注入；模块里没有这层注入，
/// 这里在构造旧插件之前，把静态 [PluginService] 属性从宿主服务里填好。
/// </summary>
internal static class LegacyPluginHost
{
    public static T Create<T>() where T : class
    {
        var type = typeof(T);
        foreach (var property in type.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (property.GetCustomAttribute<PluginServiceAttribute>() is null || !property.CanWrite)
                continue;

            var value = property.PropertyType == typeof(IDalamudPluginInterface)
                ? (object)DalamudServices.PluginInterface
                : DalamudServices.PluginInterface.GetService(property.PropertyType);

            if (value is null)
            {
                DalamudServices.PluginLog?.Warning(
                    "Legacy plugin {Type}: service {Service} not available", type.Name, property.PropertyType.Name);
                continue;
            }

            property.SetValue(null, value);
        }

        return (T)Activator.CreateInstance(type)!;
    }
}
