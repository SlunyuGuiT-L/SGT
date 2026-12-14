using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Inventory;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using SGTQuickDiscard.Services;

namespace SGTQuickDiscard.Windows;

/// <summary>
/// 背包网格：按游戏背包的实际显示顺序（ITEMORDER）摆格子，支持「分页 5×7」和「全部 10×14」，
/// 鼠标拖出一片矩形区域，一键把区域内的物品全部丢掉。
/// </summary>
public sealed class InventoryGridView(Plugin plugin)
{
    private const int Columns = 5;
    private const int Rows = 7;
    private const int SlotsPerPage = 35;

    private const int AllAreaKey = -1;
    private const int AllColumns = 10;
    private const int AllRows = 14;
    private const int AllSlots = SlotsPerPage * 4;

    private static readonly Vector4 CellBackground = new(0.145f, 0.150f, 0.165f, 1f);
    private static readonly Vector4 SelectFill = new(0.25f, 0.55f, 1.00f, 0.30f);
    private static readonly Vector4 SelectBorder = new(0.38f, 0.70f, 1.00f, 1f);
    private static readonly Vector4 HoverBorder = new(1.00f, 1.00f, 1.00f, 0.70f);
    private static readonly Vector4 HqColor = new(0.55f, 0.82f, 1.00f, 1f);
    private static readonly Vector4 HintColor = new(0.62f, 0.64f, 0.68f, 1f);
    private static readonly Vector4 SectionColor = new(0.85f, 0.90f, 1.00f, 1f);

    private static readonly (GameInventoryType Type, string Label)[] BagPages =
    [
        (GameInventoryType.Inventory1, "背包1"),
        (GameInventoryType.Inventory2, "背包2"),
        (GameInventoryType.Inventory3, "背包3"),
        (GameInventoryType.Inventory4, "背包4"),
    ];

    private static readonly (GameInventoryType Type, string Label)[] SaddlePages =
    [
        (GameInventoryType.SaddleBag1, "骑兵包1"),
        (GameInventoryType.SaddleBag2, "骑兵包2"),
        (GameInventoryType.PremiumSaddleBag1, "骑兵包3"),
        (GameInventoryType.PremiumSaddleBag2, "骑兵包4"),
    ];

    /// <summary>每一块网格当前框选的区域（格子线性下标，含首尾）；-1 表示「全部」网格。</summary>
    private readonly Dictionary<int, (int Start, int End)> areas = new();

    /// <summary>每次插件加载换一个页签 ID，保证打开时停在「背包1」而不是上次的页。</summary>
    private readonly string sessionId = Guid.NewGuid().ToString("N")[..8];

    private bool dragging;
    private int dragKey = int.MinValue;
    private int dragStart = -1;
    private int dragEnd = -1;

    public void Clear() => areas.Clear();

    public void Draw(List<ItemStack> stacks)
    {
        DrawModeBar();

        var lookup = BuildLookup(stacks);

        if (plugin.Configuration.ShowAllSlots)
        {
            DrawAll(stacks, lookup);
        }
        else
        {
            DrawPages(stacks, lookup);
        }
    }

    private void DrawModeBar()
    {
        var all = plugin.Configuration.ShowAllSlots;

        if (ImGui.RadioButton("分页 5×7", !all) && all)
        {
            plugin.Configuration.ShowAllSlots = false;
            plugin.Configuration.Save();
            Clear();
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("全部 10×14", all) && !all)
        {
            plugin.Configuration.ShowAllSlots = true;
            plugin.Configuration.Save();
            Clear();
        }

        ImGui.SameLine();
        var orderRead = plugin.Configuration.UseGameDisplayOrder && GameOrder.GetInventoryOrder() != null;
        ImGui.TextColored(
            HintColor,
            !plugin.Configuration.UseGameDisplayOrder
                ? "排列：按内存槽位顺序"
                : orderRead
                    ? "排列：跟随游戏背包排序"
                    : "排列：槽位顺序（读不到游戏排序）");

        ImGui.Separator();
    }

    private void DrawPages(
        List<ItemStack> stacks,
        IReadOnlyDictionary<(GameInventoryType Type, uint Slot), (ItemStack Stack, ItemSlot Slot)> lookup)
    {
        var pages = Pages();

        if (!ImGui.BeginTabBar($"##qdpages{sessionId}"))
        {
            return;
        }

        for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
        {
            var page = pages[pageIndex];
            if (!ImGui.BeginTabItem($"{page.Label}##qdpage{pageIndex}"))
            {
                continue;
            }

            var cells = CellsForPage(pageIndex);
            var height = DrawGrid(pageIndex, Columns, Rows, 54f, cells, lookup);

            ImGui.SameLine();
            DrawSummary(pageIndex, height, stacks);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawAll(
        List<ItemStack> stacks,
        IReadOnlyDictionary<(GameInventoryType Type, uint Slot), (ItemStack Stack, ItemSlot Slot)> lookup)
    {
        var cells = CellsForAll();
        var height = DrawGrid(AllAreaKey, AllColumns, AllRows, 30f, cells, lookup);

        ImGui.SameLine();
        DrawSummary(AllAreaKey, height, stacks);
    }

    /// <summary>某一页 35 格在真实背包里的位置（跟随游戏排序）。</summary>
    private (GameInventoryType Container, int Slot)[] CellsForPage(int pageIndex)
    {
        var pages = Pages();
        var page = pages[pageIndex];
        var cells = new (GameInventoryType, int)[SlotsPerPage];

        if (pageIndex < BagPages.Length)
        {
            var order = OrderForInventory();
            for (var display = 0; display < SlotsPerPage; display++)
            {
                if (order is { Length: 140 })
                {
                    var cell = order[pageIndex * SlotsPerPage + display];
                    cells[display] = (GameOrder.ContainerOf(GameInventoryType.Inventory1, cell.Page), cell.Slot);
                }
                else
                {
                    cells[display] = (page.Type, display);
                }
            }

            return cells;
        }

        var saddleIndex = pageIndex - BagPages.Length;
        var premium = saddleIndex >= 2;
        var groupPage = saddleIndex % 2;
        var saddleOrder = premium ? OrderForPremiumSaddle() : OrderForSaddle();
        var firstContainer = premium ? GameInventoryType.PremiumSaddleBag1 : GameInventoryType.SaddleBag1;

        for (var display = 0; display < SlotsPerPage; display++)
        {
            if (saddleOrder is { Length: 70 })
            {
                var cell = saddleOrder[groupPage * SlotsPerPage + display];
                cells[display] = (GameOrder.ContainerOf(firstContainer, cell.Page), cell.Slot);
            }
            else
            {
                cells[display] = (page.Type, display);
            }
        }

        return cells;
    }

    /// <summary>「全部」140 格在真实背包里的位置。</summary>
    private (GameInventoryType Container, int Slot)[] CellsForAll()
    {
        var cells = new (GameInventoryType, int)[AllSlots];
        var order = OrderForInventory();

        for (var display = 0; display < AllSlots; display++)
        {
            if (order is { Length: 140 })
            {
                var cell = order[display];
                cells[display] = (GameOrder.ContainerOf(GameInventoryType.Inventory1, cell.Page), cell.Slot);
            }
            else
            {
                cells[display] = (GameOrder.ContainerOf(GameInventoryType.Inventory1, display / SlotsPerPage), display % SlotsPerPage);
            }
        }

        return cells;
    }

    /// <summary>画一块网格并处理拖选，返回网格高度。</summary>
    private float DrawGrid(
        int key,
        int columns,
        int rows,
        float cellSize,
        IReadOnlyList<(GameInventoryType Container, int Slot)> cells,
        IReadOnlyDictionary<(GameInventoryType Type, uint Slot), (ItemStack Stack, ItemSlot Slot)> lookup)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var cell = cellSize * scale;
        var gap = 5f * scale;
        var step = cell + gap;
        var cellCount = cells.Count;
        var gridSize = new Vector2(
            columns * cell + (columns - 1) * gap,
            rows * cell + (rows - 1) * gap);

        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton($"##qdgrid{key}", gridSize);

        var drawList = ImGui.GetWindowDrawList();
        var mouse = ImGui.GetIO().MousePos;
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();

        var cellUnderMouse = -1;
        if (hovered)
        {
            cellUnderMouse = CellAt(mouse, origin, step, columns, rows, false);
        }
        else if (dragging && active)
        {
            cellUnderMouse = CellAt(mouse, origin, step, columns, rows, true);
        }

        if (ImGui.IsItemActivated() && cellUnderMouse >= 0 && cellUnderMouse < cellCount)
        {
            dragging = true;
            dragKey = key;
            dragStart = cellUnderMouse;
            dragEnd = cellUnderMouse;
        }

        if (dragging && dragKey == key)
        {
            if (cellUnderMouse >= 0 && cellUnderMouse < cellCount)
            {
                dragEnd = cellUnderMouse;
            }

            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                dragging = false;
                if (dragStart >= 0 && dragEnd >= 0)
                {
                    areas[key] = (Math.Min(dragStart, dragEnd), Math.Max(dragStart, dragEnd));
                }
            }
        }

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            areas.Remove(key);
            dragging = false;
        }

        // 格子底色和物品图标
        for (var index = 0; index < cellCount; index++)
        {
            var pMin = origin + new Vector2(index % columns * step, index / columns * step);
            var pMax = pMin + new Vector2(cell, cell);

            drawList.AddRectFilled(pMin, pMax, ImGui.GetColorU32(CellBackground), 4f * scale);

            var cellRef = cells[index];
            if (!TryGet(lookup, cellRef, out var entry))
            {
                continue;
            }

            var texture = Plugin.TextureProvider
                .GetFromGameIcon(new GameIconLookup(entry.Stack.IconId, entry.Slot.IsHq))
                .GetWrapOrEmpty();

            var pad = MathF.Max(2f, cell * 0.08f);
            drawList.AddImage(texture.Handle, pMin + new Vector2(pad, pad), pMax - new Vector2(pad, pad));
        }

        // 选区高亮 + 正在拖拽的预览
        if (areas.TryGetValue(key, out var area))
        {
            DrawArea(drawList, origin, step, gap, columns, area.Start, area.End, scale);
        }

        if (dragging && dragKey == key && dragStart >= 0 && dragEnd >= 0)
        {
            DrawArea(drawList, origin, step, gap, columns, dragStart, dragEnd, scale);
        }

        // 鼠标悬停边框
        if (hovered && cellUnderMouse >= 0 && cellUnderMouse < cellCount && !dragging)
        {
            var pMin = origin + new Vector2(cellUnderMouse % columns * step, cellUnderMouse / columns * step);
            drawList.AddRect(pMin, pMin + new Vector2(cell, cell), ImGui.GetColorU32(HoverBorder), 4f * scale, ImDrawFlags.None, 2f * scale);
        }

        // 数量和 HQ 标记（画在最上层）
        for (var index = 0; index < cellCount; index++)
        {
            var cellRef = cells[index];
            if (!TryGet(lookup, cellRef, out var entry))
            {
                continue;
            }

            var pMin = origin + new Vector2(index % columns * step, index / columns * step);
            var quantity = entry.Slot.Quantity.ToString();
            var quantitySize = ImGui.CalcTextSize(quantity);
            var textPos = pMin + new Vector2(cell - quantitySize.X - 3f * scale, cell - quantitySize.Y - 1f * scale);
            drawList.AddText(textPos + new Vector2(1f, 1f), 0xCC000000, quantity);
            drawList.AddText(textPos, 0xFFFFFFFF, quantity);

            if (entry.Slot.IsHq)
            {
                var hqPos = pMin + new Vector2(3f * scale, 2f * scale);
                drawList.AddText(hqPos + new Vector2(1f, 1f), 0xCC000000, "HQ");
                drawList.AddText(hqPos, ImGui.GetColorU32(HqColor), "HQ");
            }
        }

        if (hovered && !dragging && cellUnderMouse >= 0 && cellUnderMouse < cellCount)
        {
            var cellRef = cells[cellUnderMouse];
            if (TryGet(lookup, cellRef, out var entry))
            {
                ImGui.SetTooltip(
                    $"{entry.Stack.Name} ×{entry.Slot.Quantity}\n"
                    + $"{ContainerName(cellRef.Container)} 第 {cellRef.Slot + 1} 格");
            }
        }

        return gridSize.Y;
    }

    private static bool TryGet(
        IReadOnlyDictionary<(GameInventoryType Type, uint Slot), (ItemStack Stack, ItemSlot Slot)> lookup,
        (GameInventoryType Container, int Slot) cellRef,
        out (ItemStack Stack, ItemSlot Slot) entry)
    {
        entry = default;
        return cellRef.Slot >= 0
               && cellRef.Slot < GameOrder.SlotsPerPage
               && lookup.TryGetValue((cellRef.Container, (uint)cellRef.Slot), out entry);
    }

    private static void DrawArea(
        ImDrawListPtr drawList,
        Vector2 origin,
        float step,
        float gap,
        int columns,
        int start,
        int end,
        float scale)
    {
        var bounds = Bounds(Math.Min(start, end), Math.Max(start, end), columns);
        var pMin = origin + new Vector2(bounds.MinColumn * step, bounds.MinRow * step);
        var pMax = origin + new Vector2((bounds.MaxColumn + 1) * step - gap, (bounds.MaxRow + 1) * step - gap);

        drawList.AddRectFilled(pMin, pMax, ImGui.GetColorU32(SelectFill), 4f * scale);
        drawList.AddRect(pMin, pMax, ImGui.GetColorU32(SelectBorder), 4f * scale, ImDrawFlags.None, 2f * scale);
    }

    private void DrawSummary(int key, float gridHeight, List<ItemStack> stacks)
    {
        ImGui.BeginChild($"##qdselection{key}", new Vector2(0f, gridHeight), true);

        var selected = SelectedStacks(stacks);
        var slotCount = 0;
        var quantity = 0;
        foreach (var stack in selected)
        {
            slotCount += stack.Slots.Count;
            quantity += stack.TotalQuantity;
        }

        ImGui.TextColored(SectionColor, "框选区域");
        ImGui.TextColored(HintColor, $"已选 {slotCount} 格 · {selected.Count} 种 · {quantity} 个");
        ImGui.Separator();

        ImGui.BeginDisabled(selected.Count == 0);
        if (ImGui.Button("丢弃选中区域", new Vector2(-1f, 0f)))
        {
            plugin.RequestDiscard(selected);
        }

        ImGui.EndDisabled();

        if (ImGui.Button("清空选择", new Vector2(-1f, 0f)))
        {
            Clear();
        }

        ImGui.Separator();

        if (selected.Count == 0)
        {
            ImGui.TextColored(HintColor, "在左边按住左键拖出一片区域。\n每一页的选区会分别保留，可以选好几页一起丢。");
        }
        else
        {
            foreach (var stack in selected.OrderByDescending(stack => stack.TotalQuantity).Take(80))
            {
                ImGui.TextUnformatted($"{stack.Name} ×{stack.TotalQuantity}");
            }
        }

        ImGui.EndChild();
    }

    /// <summary>把当前所有选区里的物品聚合成「物品 → 选中的格子」。</summary>
    private List<ItemStack> SelectedStacks(List<ItemStack> stacks)
    {
        var result = new List<ItemStack>();
        if (areas.Count == 0)
        {
            return result;
        }

        var selected = SelectedSlots();
        if (selected.Count == 0)
        {
            return result;
        }

        foreach (var stack in stacks)
        {
            var slots = new List<ItemSlot>();
            foreach (var slot in stack.Slots)
            {
                if (selected.Contains((slot.Container, slot.Slot)))
                {
                    slots.Add(slot);
                }
            }

            if (slots.Count == 0)
            {
                continue;
            }

            var copy = new ItemStack(stack.ItemId, new ItemInfo(stack.Name, stack.IconId, stack.CanDiscard))
            {
                IsCollectable = stack.IsCollectable,
            };

            copy.Slots.AddRange(slots);
            result.Add(copy);
        }

        return result;
    }

    private HashSet<(GameInventoryType Type, uint Slot)> SelectedSlots()
    {
        var result = new HashSet<(GameInventoryType, uint)>();

        if (plugin.Configuration.ShowAllSlots)
        {
            if (!areas.TryGetValue(AllAreaKey, out var allArea))
            {
                return result;
            }

            var cells = CellsForAll();
            var start = Math.Max(0, Math.Min(allArea.Start, allArea.End));
            var end = Math.Min(cells.Length - 1, Math.Max(allArea.Start, allArea.End));

            for (var index = start; index <= end; index++)
            {
                AddCell(result, cells[index]);
            }

            return result;
        }

        var pages = Pages();
        foreach (var (pageIndex, area) in areas)
        {
            if (pageIndex < 0 || pageIndex >= pages.Length)
            {
                continue;
            }

            var cells = CellsForPage(pageIndex);
            var bounds = Bounds(Math.Min(area.Start, area.End), Math.Max(area.Start, area.End), Columns);

            for (var row = bounds.MinRow; row <= bounds.MaxRow; row++)
            {
                for (var column = bounds.MinColumn; column <= bounds.MaxColumn; column++)
                {
                    var display = row * Columns + column;
                    if (display >= 0 && display < cells.Length)
                    {
                        AddCell(result, cells[display]);
                    }
                }
            }
        }

        return result;
    }

    private static void AddCell(HashSet<(GameInventoryType, uint)> target, (GameInventoryType Container, int Slot) cell)
    {
        if (cell.Slot >= 0 && cell.Slot < GameOrder.SlotsPerPage)
        {
            target.Add((cell.Container, (uint)cell.Slot));
        }
    }

    private SlotRef[]? OrderForInventory() =>
        GameOrder.GetInventoryOrder() is { } order && plugin.Configuration.UseGameDisplayOrder ? order : null;

    private SlotRef[]? OrderForSaddle() =>
        GameOrder.GetSaddleOrder() is { } order && plugin.Configuration.UseGameDisplayOrder ? order : null;

    private SlotRef[]? OrderForPremiumSaddle() =>
        GameOrder.GetPremiumSaddleOrder() is { } order && plugin.Configuration.UseGameDisplayOrder ? order : null;

    private (GameInventoryType Type, string Label)[] Pages() =>
        plugin.Configuration.IncludeSaddlebags ? [.. BagPages, .. SaddlePages] : BagPages;

    private static Dictionary<(GameInventoryType Type, uint Slot), (ItemStack Stack, ItemSlot Slot)> BuildLookup(
        List<ItemStack> stacks)
    {
        var lookup = new Dictionary<(GameInventoryType, uint), (ItemStack, ItemSlot)>();
        foreach (var stack in stacks)
        {
            foreach (var slot in stack.Slots)
            {
                lookup[(slot.Container, slot.Slot)] = (stack, slot);
            }
        }

        return lookup;
    }

    private static string ContainerName(GameInventoryType type) => type switch
    {
        GameInventoryType.Inventory1 => "背包1",
        GameInventoryType.Inventory2 => "背包2",
        GameInventoryType.Inventory3 => "背包3",
        GameInventoryType.Inventory4 => "背包4",
        GameInventoryType.SaddleBag1 => "骑兵包1",
        GameInventoryType.SaddleBag2 => "骑兵包2",
        GameInventoryType.PremiumSaddleBag1 => "骑兵包3",
        GameInventoryType.PremiumSaddleBag2 => "骑兵包4",
        _ => type.ToString(),
    };

    private static (int MinRow, int MaxRow, int MinColumn, int MaxColumn) Bounds(int start, int end, int columns)
    {
        var startRow = start / columns;
        var startColumn = start % columns;
        var endRow = end / columns;
        var endColumn = end % columns;
        return (Math.Min(startRow, endRow), Math.Max(startRow, endRow), Math.Min(startColumn, endColumn), Math.Max(startColumn, endColumn));
    }

    private static int CellAt(Vector2 mouse, Vector2 origin, float step, int columns, int rows, bool clamp)
    {
        var column = (int)MathF.Floor((mouse.X - origin.X) / step);
        var row = (int)MathF.Floor((mouse.Y - origin.Y) / step);

        if (clamp)
        {
            column = Math.Clamp(column, 0, columns - 1);
            row = Math.Clamp(row, 0, rows - 1);
        }
        else if (column < 0 || column >= columns || row < 0 || row >= rows)
        {
            return -1;
        }

        return row * columns + column;
    }
}
