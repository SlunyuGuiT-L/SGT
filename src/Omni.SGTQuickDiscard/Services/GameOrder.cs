using System;
using System.Collections.Generic;
using Dalamud.Game.Inventory;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace SGTQuickDiscard.Services;

/// <summary>背包显示顺序里的一格：哪个背包页、哪个槽位。</summary>
public readonly record struct SlotRef(int Page, int Slot);

/// <summary>
/// 游戏背包的「显示顺序」。游戏把玩家排好的物品顺序存在客户端（ITEMORDER 用户文件）里，
/// 背包窗口的 4 个页签显示的是这个全局顺序的 35 格一段，而不是容器里的槽位顺序。
/// 所以网格必须按这个顺序摆，才能和游戏里看到的一致。
/// </summary>
public static unsafe class GameOrder
{
    public const int SlotsPerPage = 35;

    private static readonly HashSet<string> Logged = new();

    /// <summary>背包1~4 的全局显示顺序（140 格）；读不到返回 null。</summary>
    public static SlotRef[]? GetInventoryOrder()
    {
        try
        {
            var module = ItemOrderModule.Instance();
            return module == null ? null : ReadSorter(module->InventorySorter, 4, "Inventory");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>骑兵包 2 页的显示顺序（70 格）；读不到返回 null。</summary>
    public static SlotRef[]? GetSaddleOrder()
    {
        try
        {
            var module = ItemOrderModule.Instance();
            return module == null ? null : ReadSorter(module->SaddleBagSorter, 2, "SaddleBag");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>高级骑兵包 2 页的显示顺序（70 格）；读不到返回 null。</summary>
    public static SlotRef[]? GetPremiumSaddleOrder()
    {
        try
        {
            var module = ItemOrderModule.Instance();
            return module == null ? null : ReadSorter(module->PremiumSaddleBagSorter, 2, "PremiumSaddleBag");
        }
        catch
        {
            return null;
        }
    }

    private static SlotRef[]? ReadSorter(ItemOrderModuleSorter* sorter, int pages, string name)
    {
        if (sorter == null)
        {
            return null;
        }

        if (sorter->ItemsPerPage != SlotsPerPage)
        {
            return null;
        }

        var count = sorter->Items.Count;
        if (count != pages * SlotsPerPage)
        {
            return null;
        }

        var result = new SlotRef[count];
        var seen = new bool[pages * SlotsPerPage];

        for (var display = 0; display < count; display++)
        {
            var entry = sorter->Items[display].Value;
            if (entry == null)
            {
                return null;
            }

            var page = entry->Page;
            var slot = entry->Slot;
            if (page >= pages || slot >= SlotsPerPage)
            {
                return null;
            }

            var flat = page * SlotsPerPage + slot;
            if (seen[flat])
            {
                return null;
            }

            seen[flat] = true;
            result[display] = new SlotRef(page, slot);
        }

        LogOnce(name, result);
        return result;
    }

    private static void LogOnce(string name, SlotRef[] order)
    {
        if (!Logged.Add(name))
        {
            return;
        }

        var identity = true;
        for (var i = 0; i < order.Length; i++)
        {
            var expectedPage = i / SlotsPerPage;
            var expectedSlot = i % SlotsPerPage;
            if (order[i].Page != expectedPage || order[i].Slot != expectedSlot)
            {
                identity = false;
                break;
            }
        }

        Plugin.Log.Information(
            $"[快速丢弃] {name} 游戏排序：{order.Length} 格，{(identity ? "与槽位顺序一致" : "与槽位顺序不同，按游戏排序显示")}");
    }

    /// <summary>显示顺序里某一页（35 格）对应的容器类型。</summary>
    public static GameInventoryType ContainerOf(GameInventoryType first, int pageOffset) =>
        (GameInventoryType)((int)first + pageOffset);
}
