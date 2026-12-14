using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SGTProductionBox.Windows;

/// <summary>
/// 改数量的内联编辑条：输入某个材料的新需求数量，整张清单按比例缩放。
/// 主窗口（材料卡片）和制作栏（任务行）共用同一套状态，同一时间只有一处打开。
/// </summary>
internal static class ScaleEditor
{
    private static uint itemId;
    private static string itemName = string.Empty;
    private static int currentNeed;
    private static int currentHave;
    private static int input = 1;

    public static bool IsOpen => itemId != 0;

    public static void Open(uint id, string name, int need, int have)
    {
        itemId = id;
        itemName = name;
        currentNeed = Math.Max(0, need);
        currentHave = Math.Max(0, have);
        input = Math.Max(1, need);
    }

    public static void Close() => itemId = 0;

    /// <summary>画编辑条。返回 true 表示刚刚应用了缩放，调用方要失效自己的缓存。</summary>
    public static bool Draw(Plugin plugin)
    {
        if (itemId == 0)
        {
            return false;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var applied = false;

        ImGui.PushID("##scale-editor");
        ImGui.TextColored(new Vector4(1f, 0.82f, 0.45f, 1f), "改数量 · 按比例缩放整张清单");
        ImGui.TextDisabled($"{itemName}：当前需求 {currentNeed}，背包已有 {currentHave}");

        ImGui.SetNextItemWidth(120f * scale);
        ImGui.InputInt("新数量", ref input, 0, 0);
        input = Math.Clamp(input, 1, 99999);

        var factor = currentNeed > 0 ? input / (double)currentNeed : 0;
        ImGui.SameLine();
        ImGui.TextDisabled($"×{factor:F3}");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("清单里每个目标物品的数量都会乘以这个系数；制作次数按向上取整重算。");
        }

        var canApply = currentNeed > 0 && input > 0;
        using (var disabled = ImRaii.Disabled(!canApply))
        {
            if (ImGui.Button("应用等比缩放"))
            {
                if (plugin.ScaleActiveList(factor, out var count) && count > 0)
                {
                    Plugin.ChatGui.Print($"[SGT] 已按 ×{factor:F3} 缩放 {count} 个清单项。");
                    applied = true;
                }

                itemId = 0;
            }

            ImGui.SameLine();
            if (ImGui.Button("取消"))
            {
                itemId = 0;
            }
        }

        ImGui.Separator();
        ImGui.PopID();
        return applied;
    }
}
