using System;
using System.Collections.Generic;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SGTQuickDiscard.Services;

/// <summary>背包里某一格物品。</summary>
public readonly record struct ItemSlot(GameInventoryType Container, uint Slot, int Quantity, bool IsHq);

/// <summary>物品名 / 图标 / 能否丢弃。</summary>
public readonly record struct ItemInfo(string Name, ushort Icon, bool CanDiscard);

/// <summary>同一种物品在背包里的所有堆叠。</summary>
public sealed class ItemStack(uint itemId, ItemInfo info)
{
    public uint ItemId { get; } = itemId;

    public string Name { get; } = string.IsNullOrWhiteSpace(info.Name) ? $"物品 #{itemId}" : info.Name;

    public ushort IconId { get; } = info.Icon;

    /// <summary>游戏数据里这个物品是否允许丢弃（比如任务物品就不行）。</summary>
    public bool CanDiscard { get; } = info.CanDiscard;

    /// <summary>是否收藏品（避免误丢）。</summary>
    public bool IsCollectable { get; set; }

    /// <summary>是否在垃圾列表里。</summary>
    public bool IsJunk { get; set; }

    public List<ItemSlot> Slots { get; } = new();

    public int TotalQuantity
    {
        get
        {
            var total = 0;
            foreach (var slot in Slots)
            {
                total += slot.Quantity;
            }

            return total;
        }
    }

    public int HqQuantity
    {
        get
        {
            var total = 0;
            foreach (var slot in Slots)
            {
                if (slot.IsHq)
                {
                    total += slot.Quantity;
                }
            }

            return total;
        }
    }
}

/// <summary>一次丢弃请求：要丢的物品 + 具体哪几格。</summary>
public sealed class DiscardPlan(ItemStack stack, List<ItemSlot> slots)
{
    public ItemStack Stack { get; } = stack;

    public List<ItemSlot> Slots { get; } = slots;

    public int Quantity
    {
        get
        {
            var total = 0;
            foreach (var slot in Slots)
            {
                total += slot.Quantity;
            }

            return total;
        }
    }
}

/// <summary>
/// 扫描玩家背包，把格子聚合成「物品 → 所有堆叠」，并提供物品名 / 图标的查询。
/// </summary>
public sealed class ItemScanner(IDataManager data)
{
    private readonly Dictionary<uint, ItemInfo> info = new();
    private ExcelSheet<Item>? sheet;

    private ExcelSheet<Item> Sheet => sheet ??= data.GetExcelSheet<Item>();

    /// <summary>提前把物品表读进内存，避免第一次打开窗口时卡一下。</summary>
    public void WarmUp() => _ = Sheet;

    /// <summary>物品名、图标和可否丢弃，带缓存。</summary>
    public ItemInfo GetInfo(uint itemId)
    {
        if (info.TryGetValue(itemId, out var cached))
        {
            return cached;
        }

        var result = new ItemInfo($"物品 #{itemId}", 0, true);
        try
        {
            var row = Sheet.GetRow(itemId);
            var name = row.Name.ToString();
            if (!string.IsNullOrWhiteSpace(name))
            {
                result = new ItemInfo(name, row.Icon, !row.IsIndisposable);
            }
        }
        catch
        {
            // 物品 ID 不在表里（比如占位物品），保留默认名字。
        }

        info[itemId] = result;
        return result;
    }

    /// <summary>物品名和图标，带缓存。</summary>
    public (string Name, ushort Icon) Describe(uint itemId)
    {
        var item = GetInfo(itemId);
        return (item.Name, item.Icon);
    }

    /// <summary>按名字（或 ID）搜物品表，用来往垃圾列表里加还没在背包里的物品。</summary>
    public List<(uint Id, string Name)> SearchSheet(string query, int maxResults = 8)
    {
        var results = new List<(uint, string)>();
        var text = query.Trim();
        if (text.Length == 0)
        {
            return results;
        }

        if (uint.TryParse(text, out var parsed) && parsed > 0)
        {
            results.Add((parsed, Describe(parsed).Name));
        }

        try
        {
            foreach (var row in Sheet)
            {
                if (row.RowId == 0)
                {
                    continue;
                }

                var name = row.Name.ToString();
                if (string.IsNullOrWhiteSpace(name) || !name.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!results.Exists(r => r.Item1 == row.RowId))
                {
                    results.Add((row.RowId, name));
                }

                if (results.Count >= maxResults)
                {
                    break;
                }
            }
        }
        catch
        {
            // 物品表异常时返回已经找到的结果。
        }

        return results;
    }

    /// <summary>按名字找第一个匹配的物品 ID；找不到返回 0。</summary>
    public uint FindIdByName(string query)
    {
        var text = query.Trim();
        if (text.Length == 0)
        {
            return 0;
        }

        if (uint.TryParse(text, out var parsed) && parsed > 0)
        {
            return parsed;
        }

        try
        {
            uint contains = 0;
            foreach (var row in Sheet)
            {
                var name = row.Name.ToString();
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
                {
                    return row.RowId;
                }

                if (contains == 0 && name.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    contains = row.RowId;
                }
            }

            return contains;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>扫描背包。返回按「垃圾优先、然后按名字」排好序的物品列表。</summary>
    public unsafe List<ItemStack> Scan(bool includeSaddlebags, ISet<uint> junkIds)
    {
        var map = new Dictionary<uint, ItemStack>();
        var manager = InventoryManager.Instance();
        if (manager == null)
        {
            return new List<ItemStack>();
        }

        foreach (var containerType in Containers(includeSaddlebags))
        {
            var container = manager->GetInventoryContainer((InventoryType)containerType);
            if (container == null || container->Items == null)
            {
                // 未登录 / 容器未加载时读不到，跳过即可。
                continue;
            }

            var size = Math.Min(container->Size, GameOrder.SlotsPerPage);
            for (var slot = 0; slot < size; slot++)
            {
                var item = container->GetInventorySlot(slot);
                if (item == null || item->ItemId == 0 || item->Quantity <= 0)
                {
                    continue;
                }

                var itemId = item->GetBaseItemId();
                if (itemId == 0)
                {
                    continue;
                }

                if (!map.TryGetValue(itemId, out var stack))
                {
                    stack = new ItemStack(itemId, GetInfo(itemId));
                    map[itemId] = stack;
                }

                var isHq = item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality);
                stack.Slots.Add(new ItemSlot(containerType, (uint)slot, item->Quantity, isHq));

                if (item->Flags.HasFlag(InventoryItem.ItemFlags.Collectable))
                {
                    stack.IsCollectable = true;
                }
            }
        }

        var list = new List<ItemStack>(map.Count);
        foreach (var stack in map.Values)
        {
            stack.IsJunk = junkIds.Contains(stack.ItemId);
            list.Add(stack);
        }

        list.Sort((a, b) =>
        {
            var byJunk = b.IsJunk.CompareTo(a.IsJunk);
            return byJunk != 0 ? byJunk : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });

        return list;
    }

    private static IEnumerable<GameInventoryType> Containers(bool includeSaddlebags)
    {
        yield return GameInventoryType.Inventory1;
        yield return GameInventoryType.Inventory2;
        yield return GameInventoryType.Inventory3;
        yield return GameInventoryType.Inventory4;

        if (!includeSaddlebags)
        {
            yield break;
        }

        yield return GameInventoryType.SaddleBag1;
        yield return GameInventoryType.SaddleBag2;
        yield return GameInventoryType.PremiumSaddleBag1;
        yield return GameInventoryType.PremiumSaddleBag2;
    }
}
