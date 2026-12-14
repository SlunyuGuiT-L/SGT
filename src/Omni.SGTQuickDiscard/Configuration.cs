using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;

namespace SGTQuickDiscard;

/// <summary>
/// 插件配置：垃圾列表和丢弃选项都跟着 Dalamud 的插件配置一起持久化。
/// </summary>
[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>垃圾物品 ID（基础物品 ID，HQ 也按同一个 ID 记）。</summary>
    public HashSet<uint> JunkItemIds { get; set; } = new();

    /// <summary>丢弃前弹窗确认。关掉之后热键会直接丢，慎用。</summary>
    public bool ConfirmBeforeDiscard { get; set; } = true;

    /// <summary>保护 HQ 物品：整组丢弃时跳过 HQ 的堆叠。</summary>
    public bool ProtectHq { get; set; }

    /// <summary>跳过收藏品。</summary>
    public bool SkipCollectables { get; set; } = true;

    /// <summary>扫描时包含骑兵包（SaddleBag）。</summary>
    public bool IncludeSaddlebags { get; set; }

    /// <summary>在物品右键菜单里显示「加入垃圾列表」。</summary>
    public bool ShowContextMenuEntry { get; set; } = true;

    /// <summary>背包网格按游戏里的排序显示（关掉就按内存槽位顺序）。</summary>
    public bool UseGameDisplayOrder { get; set; } = true;

    /// <summary>背包网格显示「全部 140 格」而不是分页。</summary>
    public bool ShowAllSlots { get; set; }

    /// <summary>是否启用热键。</summary>
    public bool HotkeyEnabled { get; set; } = true;

    /// <summary>热键主键（VirtualKey 的值），0 表示未设置。</summary>
    public int HotkeyKey { get; set; } = (int)VirtualKey.D;

    public bool HotkeyCtrl { get; set; } = true;

    public bool HotkeyShift { get; set; } = true;

    public bool HotkeyAlt { get; set; }

    private static string ConfigDirectory =>
        Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "SGTQuickDiscard");

    public static Configuration Load()
    {
        try
        {
            var path = Path.Combine(ConfigDirectory, "config.json");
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
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(
                Path.Combine(ConfigDirectory, "config.json"),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }
}
