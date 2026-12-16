using System;
using System.Collections.Generic;
using System.Reflection;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using OmniToolbox.Common.Module.Abstractions;
using OmniToolbox.Common.Module.Enums;
using OmniToolbox.Common.Module.Models;
using OmniToolbox.Host;
using OmniToolbox.UI;
using TreeTools.Lifecycle;

namespace SGT.OmniModules;

/// <summary>
/// SGT 自动加载 AE3：把 AE3AutoLoader 包装成 Omni 在线模块，
/// 启用时自动加载 AEAssist V3 并用保存的卡密连接验证服务器。
/// </summary>
[ModuleApiVersion(1)]
public sealed class SGTEngineAutoLoad : OmniModuleBase
{
    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Combat,
        Author = "SGT",
    };

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(new Dictionary<string, string>
    {
        ["Title"] = "SGT AE3 自动加载",
        ["Description"] = "启用后自动加载 AEAssist V3，并用已保存的卡密连接验证服务器；需要 AEAssist V3 文件（目录可用 AEASSIST3_DIR 指定）。",
    });

    private AE3AutoLoader.Plugin? loader;

    protected override void OnStart(FeatureLifetime activation)
    {
        if (DalamudServices.PluginInterface.InstalledPlugins.Any(
                plugin => string.Equals(plugin.InternalName, "AEAssistV3", StringComparison.OrdinalIgnoreCase) && plugin.IsLoaded))
        {
            DalamudServices.PluginLog?.Warning(
                "SGTEngineAutoLoad: AEAssistV3 插件已由 Dalamud 加载，本模块不再重复加载 AE3。请二选一。");
            return;
        }

        loader = LegacyPluginHost.Create<AE3AutoLoader.Plugin>();
        activation.OnStopping(StopLoader);
    }

    protected override void OnStop() => StopLoader();

    private void StopLoader()
    {
        var current = loader;
        loader = null;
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
