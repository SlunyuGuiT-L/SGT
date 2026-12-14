using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.Inventory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace SGTQuickDiscard.Services;

/// <summary>
/// 临时诊断：把背包排序结构（ItemOrderModule）和背包容器的原始数据写到 diag.txt，
/// 用来确认为什么网格和游戏里的排列对不上。发布前可以删掉。
/// </summary>
internal static unsafe class Diagnostics
{
    private const string DumpPath = @"E:\dshku\SGTQuickDiscard\diag.txt";

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(nint hProcess, nint lpBaseAddress, void* lpBuffer, nint nSize, out nint lpNumberOfBytesRead);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    public static void Dump()
    {
        var sb = new StringBuilder();

        try
        {
            sb.AppendLine($"time = {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"loggedIn = {Plugin.ClientState.IsLoggedIn}");

            var module = ItemOrderModule.Instance();
            sb.AppendLine($"ItemOrderModule = 0x{(ulong)module:X}");
            sb.AppendLine($"sizeof(ItemOrderModule) = {sizeof(ItemOrderModule)}");

            if (module != null)
            {
                var offset = (byte*)&module->InventorySorter - (byte*)module;
                sb.AppendLine($"offset(InventorySorter) = 0x{offset:X} (expect 0x48)");
                sb.AppendLine($"offset(SaddleBagSorter) = 0x{(byte*)&module->SaddleBagSorter - (byte*)module:X} (expect 0xD0)");

                DumpSorter(sb, "Inventory", module->InventorySorter);
                DumpSorter(sb, "SaddleBag", module->SaddleBagSorter);
                DumpSorter(sb, "PremiumSaddleBag", module->PremiumSaddleBagSorter);
            }

            var manager = InventoryManager.Instance();
            sb.AppendLine($"InventoryManager = 0x{(ulong)manager:X}");
            if (manager != null)
            {
                for (var page = 0; page < 4; page++)
                {
                    var container = manager->GetInventoryContainer((InventoryType)page);
                    sb.AppendLine($"container[{page}] = 0x{(ulong)container:X}");
                    if (container == null)
                    {
                        continue;
                    }

                    sb.AppendLine($"  size={container->Size} loaded={container->IsLoaded} items=0x{(ulong)container->Items:X}");
                    var limit = Math.Min(5, container->Size);
                    for (var slot = 0; slot < limit; slot++)
                    {
                        var item = container->GetInventorySlot(slot);
                        if (item == null)
                        {
                            sb.AppendLine($"  slot{slot}: null");
                            continue;
                        }

                        sb.AppendLine(
                            $"  slot{slot}: itemId={item->ItemId} base={item->GetBaseItemId()} qty={item->Quantity} slotField={item->Slot} containerField={(int)item->Container} flags={(int)item->Flags}");
                    }
                }
            }

            var inventoryOrder = GameOrder.GetInventoryOrder();
            sb.AppendLine(
                $"InventoryOrder = {(inventoryOrder == null ? "null" : inventoryOrder.Length + " entries")}");
            if (inventoryOrder != null)
            {
                sb.AppendLine("  first20 = " + string.Join(",", inventoryOrder.Take(20).Select(cell => $"{cell.Page}/{cell.Slot}")));
            }

            var saddleOrder = GameOrder.GetSaddleOrder();
            sb.AppendLine($"SaddleOrder = {(saddleOrder == null ? "null" : saddleOrder.Length + " entries")}");
            var premiumOrder = GameOrder.GetPremiumSaddleOrder();
            sb.AppendLine($"PremiumSaddleOrder = {(premiumOrder == null ? "null" : premiumOrder.Length + " entries")}");
        }
        catch (Exception ex)
        {
            sb.AppendLine("dump failed:");
            sb.AppendLine(ex.ToString());
        }

        try
        {
            File.WriteAllText(DumpPath, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
            // 写不出来就算了。
        }
    }

    private static void DumpSorter(StringBuilder sb, string name, ItemOrderModuleSorter* sorter)
    {
        sb.AppendLine($"{name}Sorter = 0x{(ulong)sorter:X}");
        if (sorter == null)
        {
            return;
        }

        if (!IsReadable(sorter, sizeof(ItemOrderModuleSorter)))
        {
            sb.AppendLine("  unreadable sorter memory");
            return;
        }

        sb.AppendLine(
            $"  InventoryType={(int)sorter->InventoryType} ItemsPerPage={sorter->ItemsPerPage} SortFunctionIndex={sorter->SortFunctionIndex} PercentComplete={sorter->PercentComplete}");

        var items = sorter->Items;
        sb.AppendLine($"  Items.Count={items.Count} Capacity={items.LongCapacity} First=0x{(ulong)items.First:X}");

        var count = items.Count;
        if (count <= 0 || count > 1000)
        {
            return;
        }

        if (items.First == null || !IsReadable(items.First, count * 8))
        {
            sb.AppendLine("  unreadable item pointer array");
            return;
        }

        sb.Append("  entries = ");
        for (var i = 0; i < count; i++)
        {
            var entryPointer = items.First[i];
            var entry = entryPointer.Value;
            if (entry == null || !IsReadable(entry, sizeof(ItemOrderModuleSorterItemEntry)))
            {
                sb.Append($"[{i}:bad] ");
                continue;
            }

            sb.Append($"[{i}:{entry->Page}/{entry->Slot}/{entry->Index}]");
        }

        sb.AppendLine();
    }

    private static bool IsReadable(void* address, int length)
    {
        if (address == null || length <= 0)
        {
            return false;
        }

        var buffer = new byte[length];
        fixed (byte* pointer = buffer)
        {
            return ReadProcessMemory(GetCurrentProcess(), (nint)address, pointer, length, out _);
        }
    }
}
