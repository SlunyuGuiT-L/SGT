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
using LegacyPlugin = global::GilLedger.Plugin;

namespace SGT.OmniModules;

/// <summary>
/// SGT 金币账簿：把 GilLedger 的窗口和记账逻辑包装成 Omni 在线模块。
/// </summary>
[ModuleApiVersion(1)]
public sealed class SGTGilLedger : OmniModuleBase
{
    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Daily,
        Author = "SGT",
    };

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(new Dictionary<string, string>
    {
        ["Title"] = "SGT 金币账簿",
        ["Description"] = "自动记录金币收支并按市场、商店、传送、修理等场景归类。",
    });

    private LegacyPlugin? plugin;

    protected override void OnStart(FeatureLifetime activation)
    {
        plugin = LegacyPluginHost.Create<LegacyPlugin>();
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
