using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Dalamud.Configuration;
using SGTProductionBox.Crafting;

namespace SGTProductionBox;

/// <summary>
/// 插件配置：生产清单都保存在这里，跟着 Dalamud 的插件配置一起持久化。
/// </summary>
[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

    /// <summary>所有生产清单。</summary>
    public List<CraftList> CraftLists { get; set; } = new();

    /// <summary>当前选中的清单下标。</summary>
    public int ActiveListIndex { get; set; }

    /// <summary>是否显示 Artisan 制作按钮。</summary>
    public bool UseArtisan { get; set; } = true;

    /// <summary>主窗口背景不透明度。</summary>
    public float WindowOpacity { get; set; } = 1.0f;

    /// <summary>自动流程：采集完成后回哪里。0 = 不返回，1 = 个人房屋，2 = 部队房屋。</summary>
    public int AutoReturnTarget { get; set; } = 1;

    /// <summary>手机推送渠道（PushProvider）。</summary>
    public int PushProvider { get; set; }

    /// <summary>推送 Token / Webhook 地址。</summary>
    public string PushToken { get; set; } = string.Empty;

    /// <summary>自动流程失败时推送到手机。</summary>
    public bool PushOnError { get; set; } = true;

    /// <summary>自动流程完成时推送到手机。</summary>
    public bool PushOnDone { get; set; } = true;

    /// <summary>按物品手动指定的配方 ID（物品 ID → 配方 ID）。</summary>
    public Dictionary<uint, uint> RecipeOverrides { get; set; } = new();

    /// <summary>一键开始时自动开启 GBR 自动采集。</summary>
    public bool AutoEnableGather { get; set; } = true;

    /// <summary>制作监督：多久没有背包进度就判定为"中途停了"（秒）。</summary>
    public int SupervisorStallSeconds { get; set; } = 90;

    /// <summary>制作监督：判定停住后等多少秒再重投。</summary>
    public int SupervisorRetryDelaySeconds { get; set; } = 20;

    /// <summary>制作监督：同一项最多重投几次。</summary>
    public int SupervisorMaxRetries { get; set; } = 3;

    /// <summary>制作监督：每隔多少分钟确认一次 Artisan 插件还在加载。</summary>
    public int SupervisorHealthMinutes { get; set; } = 15;

    /// <summary>制作监督：检测到开始制作时自动接手（不用手动点开始监督）。</summary>
    public bool SupervisorAutoStart { get; set; } = true;

    public static Configuration Load()
    {
        try
        {
            var path = Path.Combine(Plugin.DataDirectory, "config.json");
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Configuration>(File.ReadAllText(path)) ?? new Configuration();
        }
        catch
        {
        }

        return new Configuration();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Plugin.DataDirectory);
            File.WriteAllText(
                Path.Combine(Plugin.DataDirectory, "config.json"),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    /// <summary>只重置显示/联动设置，不动用户的清单。</summary>
    public void ResetSettings()
    {
        UseArtisan = true;
        WindowOpacity = 1.0f;
    }
}
