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
using LegacyPlugin = global::SGTProductionBox.Plugin;

namespace SGT.OmniModules;

/// <summary>
/// SGT 生产规划：把 SGTProductionBox 的窗口和规划逻辑包装成 Omni 在线模块。
/// </summary>
[ModuleApiVersion(1)]
public sealed class SGTProductionBox : OmniModuleBase
{
    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Daily,
        Author = "SGT",
    };

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(new Dictionary<string, string>
    {
        ["Title"] = "SGT 生产规划",
        ["Description"] = "多清单生产规划：配方树、材料分类、一键 Artisan 制作。",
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
