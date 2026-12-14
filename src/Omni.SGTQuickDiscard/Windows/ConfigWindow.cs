using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace SGTQuickDiscard.Windows;

/// <summary>
/// 设置窗口：热键、保护选项、垃圾列表管理。
/// </summary>
public sealed class ConfigWindow : Window, IDisposable
{
    private static readonly Vector4 HintColor = new(0.62f, 0.64f, 0.68f, 1.00f);
    private static readonly Vector4 SectionColor = new(0.85f, 0.90f, 1.00f, 1.00f);

    private readonly Plugin plugin;

    private string addQuery = string.Empty;
    private List<(uint Id, string Name)> searchResults = new();

    public ConfigWindow(Plugin plugin)
        : base("快速丢弃 · 设置###SGTQuickDiscardConfig")
    {
        this.plugin = plugin;

        Size = new Vector2(560, 640);
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        var config = plugin.Configuration;

        ImGui.TextColored(SectionColor, "热键");
        ImGui.Separator();

        Checkbox("启用热键", config.HotkeyEnabled, value =>
        {
            config.HotkeyEnabled = value;
            config.Save();
        });

        ImGui.Text($"当前热键：{plugin.HotkeyText()}");

        if (ImGui.Button(plugin.CapturingHotkey ? "请按下一个按键…（Esc 取消）" : "设置热键"))
        {
            plugin.BeginHotkeyCapture();
        }

        ImGui.SameLine();
        if (ImGui.Button("清除热键"))
        {
            config.HotkeyKey = 0;
            config.Save();
        }

        if (plugin.CapturingHotkey)
        {
            ImGui.SameLine();
            if (ImGui.Button("取消"))
            {
                plugin.CancelHotkeyCapture();
            }
        }

        ImGui.TextColored(HintColor, "按一下热键就会丢弃垃圾列表里、当前背包中存在的物品。");

        ImGui.Spacing();
        ImGui.TextColored(SectionColor, "丢弃选项");
        ImGui.Separator();

        Checkbox("丢弃前弹窗确认（推荐）", config.ConfirmBeforeDiscard, value =>
        {
            config.ConfirmBeforeDiscard = value;
            config.Save();
        });

        Checkbox("保护 HQ 物品", config.ProtectHq, value =>
        {
            config.ProtectHq = value;
            config.Save();
        });

        Checkbox("跳过收藏品", config.SkipCollectables, value =>
        {
            config.SkipCollectables = value;
            config.Save();
        });

        Checkbox("扫描范围包含骑兵包", config.IncludeSaddlebags, value =>
        {
            config.IncludeSaddlebags = value;
            config.Save();
        });

        Checkbox("在物品右键菜单里显示", config.ShowContextMenuEntry, value =>
        {
            config.ShowContextMenuEntry = value;
            config.Save();
        });

        ImGui.Spacing();
        ImGui.TextColored(SectionColor, "背包网格");
        ImGui.Separator();

        Checkbox("按游戏背包排序显示", config.UseGameDisplayOrder, value =>
        {
            config.UseGameDisplayOrder = value;
            config.Save();
        });

        ImGui.TextColored(
            HintColor,
            "游戏把物品排列存在客户端，显示顺序和内存里的槽位不一定一样；\n关掉这个选项就退回按槽位顺序显示。");

        ImGui.Spacing();
        ImGui.TextColored(SectionColor, $"垃圾列表（{config.JunkItemIds.Count} 种）");
        ImGui.Separator();

        ImGui.SetNextItemWidth(-110f);
        if (ImGui.InputTextWithHint("##qdadd", "输入物品名或 ID", ref addQuery, 96)
            && ImGui.IsItemDeactivatedAfterEdit())
        {
            SearchForAdd();
        }

        ImGui.SameLine();
        if (ImGui.Button("搜索"))
        {
            SearchForAdd();
        }

        foreach (var (id, name) in searchResults)
        {
            ImGui.TextUnformatted($"{name} (#{id})");
            ImGui.SameLine();
            if (ImGui.SmallButton($"加入##qdadd{id}"))
            {
                plugin.AddJunkItem(id, name);
            }
        }

        ImGui.BeginChild("##qdjunklist", new Vector2(0f, 200f), true);

        var junk = config.JunkItemIds
            .OrderBy(id => plugin.Scanner.Describe(id).Name, StringComparer.Ordinal)
            .ToList();

        if (junk.Count == 0)
        {
            ImGui.TextColored(HintColor, "还没有标记任何物品。可以在主窗口点 ☆，或者在物品右键菜单里加入。");
        }

        foreach (var id in junk)
        {
            var name = plugin.Scanner.Describe(id).Name;
            ImGui.TextUnformatted($"{name} (#{id})");
            ImGui.SameLine();
            if (ImGui.SmallButton($"移除##qdrm{id}"))
            {
                plugin.RemoveJunkItem(id, name);
            }
        }

        ImGui.EndChild();

        if (ImGui.Button("清空垃圾列表"))
        {
            plugin.ClearJunk();
        }

        ImGui.Spacing();
        ImGui.TextColored(SectionColor, "命令");
        ImGui.Separator();

        ImGui.TextColored(HintColor, "/qd            打开或关闭主窗口");
        ImGui.TextColored(HintColor, "/qd junk       立即丢弃垃圾列表（会弹确认）");
        ImGui.TextColored(HintColor, "/qd config     打开这个设置窗口");
        ImGui.TextColored(HintColor, "/qd add <名/ID>  加入垃圾列表");
        ImGui.TextColored(HintColor, "/qd remove <名/ID>  移出垃圾列表");
        ImGui.TextColored(HintColor, "/qd clear      清空垃圾列表");

        ImGui.Spacing();
        ImGui.TextColored(HintColor, "丢弃操作不可撤销，第一次用建议保持「丢弃前弹窗确认」。");
    }

    public void Dispose()
    {
    }

    private void SearchForAdd()
    {
        searchResults = plugin.Scanner.SearchSheet(addQuery, 8);
    }

    private static void Checkbox(string label, bool current, Action<bool> set)
    {
        var value = current;
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
        }
    }
}
