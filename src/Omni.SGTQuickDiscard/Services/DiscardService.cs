using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace SGTQuickDiscard.Services;

/// <summary>
/// 真正执行丢弃的地方：把待丢的堆叠排成队列，一格一格地发丢弃请求。
/// 游戏接口没有可靠的返回值，所以每一格都要回读背包、确认它真的空了才算成功；
/// 如果游戏只丢一个而不是整组，会根据数量的减少自动补发下一次请求。
/// </summary>
public sealed class DiscardService(IChatGui chat)
{
    private sealed class PendingStack
    {
        public required GameInventoryType Container { get; init; }

        public required uint Slot { get; init; }

        public required uint ItemId { get; init; }

        public required string Name { get; init; }

        public required int StartQuantity { get; init; }

        public int LastQuantity { get; set; }

        public int Calls { get; set; }

        /// <summary>数量减少了、需要补发一次请求（应对「一次只丢一个」的接口版本）。</summary>
        public bool NeedsResend { get; set; }

        public DateTime LastRequestAt { get; set; } = DateTime.MinValue;

        public DateTime StartedAt { get; } = DateTime.UtcNow;
    }

    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>发出请求后，等游戏把这一格变空的时间。</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan StackTimeout = TimeSpan.FromMinutes(10);

    private const int MaxCallsPerStack = 999;

    private readonly List<PendingStack> queue = new();
    private readonly List<string> failures = new();

    private PendingStack? current;
    private DateTime nextTick = DateTime.MinValue;
    private bool sessionOpen;
    private int sessionStacks;
    private int sessionItems;

    public bool IsBusy => current is not null || queue.Count > 0;

    /// <summary>把一批要丢的物品排进队列。</summary>
    public void Enqueue(IReadOnlyList<DiscardPlan> plans)
    {
        if (IsBusy)
        {
            chat.PrintError("[快速丢弃] 上一批还没丢完，等它结束再试。");
            return;
        }

        var totalStacks = 0;
        var totalItems = 0;

        foreach (var plan in plans)
        {
            foreach (var slot in plan.Slots)
            {
                queue.Add(new PendingStack
                {
                    Container = slot.Container,
                    Slot = slot.Slot,
                    ItemId = plan.Stack.ItemId,
                    Name = plan.Stack.Name,
                    StartQuantity = slot.Quantity,
                    LastQuantity = slot.Quantity,
                });

                totalStacks++;
                totalItems += slot.Quantity;
            }
        }

        if (queue.Count == 0)
        {
            chat.Print("[快速丢弃] 没有可丢弃的堆叠。");
            return;
        }

        sessionOpen = true;
        sessionStacks = 0;
        sessionItems = 0;
        failures.Clear();
        nextTick = DateTime.MinValue;

        Plugin.Log.Information($"[快速丢弃] 开始丢弃 {totalStacks} 组 / {totalItems} 个物品");
        chat.Print($"[快速丢弃] 开始丢弃 {totalStacks} 组 / {totalItems} 个物品…");
    }

    /// <summary>由 <see cref="Plugin"/> 每帧调用。</summary>
    public void Tick()
    {
        if (!sessionOpen && !IsBusy)
        {
            return;
        }

        if (!Plugin.ClientState.IsLoggedIn)
        {
            Abort("已经掉线，剩下的物品不丢了。");
            return;
        }

        if (current is null)
        {
            if (queue.Count == 0)
            {
                Finish();
                return;
            }

            current = queue[0];
            queue.RemoveAt(0);
            nextTick = DateTime.MinValue;
        }

        var now = DateTime.UtcNow;
        if (now < nextTick)
        {
            return;
        }

        nextTick = now + TickInterval;
        ProcessCurrent(now);
    }

    private void ProcessCurrent(DateTime now)
    {
        var task = current!;

        if (!TryRead(task.Container, task.Slot, out var itemId, out var quantity) || itemId != task.ItemId || quantity <= 0)
        {
            // 这一格已经空了（或者被别的物品占了）——原来的堆叠确实没了。
            Complete(task.StartQuantity);
            return;
        }

        if (quantity < task.LastQuantity)
        {
            // 上一次请求确实丢掉了东西，但格子还没空：如果是「一次丢一个」的版本，就补发一次。
            task.LastQuantity = quantity;
            task.NeedsResend = true;
        }

        if (now - task.StartedAt > StackTimeout || task.Calls > MaxCallsPerStack)
        {
            Fail($"超时，还剩 {quantity} 个");
            return;
        }

        if (task.Calls > 0 && !task.NeedsResend)
        {
            if (now - task.LastRequestAt >= RequestTimeout)
            {
                Fail($"游戏没有确认，还剩 {quantity} 个");
            }

            return;
        }

        var result = InvokeDiscard(task.Container, task.Slot);
        task.Calls++;
        task.NeedsResend = false;
        task.LastRequestAt = now;

        Plugin.Log.Debug(
            $"[快速丢弃] DiscardItem({task.Container}[{task.Slot}]) 第 {task.Calls} 次返回 {result}，当前 {quantity}");
    }

    private void Complete(int discarded)
    {
        sessionStacks++;
        sessionItems += Math.Max(0, discarded);
        current = null;
    }

    private void Fail(string reason)
    {
        if (current is not null)
        {
            failures.Add($"{current.Name} ×{current.StartQuantity}（{reason}）");
            Plugin.Log.Warning($"[快速丢弃] {current.Name} ×{current.StartQuantity} 丢弃失败：{reason}");
        }

        current = null;
    }

    private void Finish()
    {
        sessionOpen = false;

        if (sessionStacks > 0)
        {
            chat.Print($"[快速丢弃] 已丢弃 {sessionStacks} 组 / {sessionItems} 个物品。");
        }

        foreach (var failure in failures.Take(5))
        {
            chat.PrintError($"[快速丢弃] 丢弃失败：{failure}");
        }

        if (failures.Count > 5)
        {
            chat.PrintError($"[快速丢弃] 另外还有 {failures.Count - 5} 组也失败了。");
        }

        failures.Clear();
        sessionStacks = 0;
        sessionItems = 0;
    }

    private void Abort(string reason)
    {
        queue.Clear();
        current = null;
        sessionOpen = false;
        failures.Clear();
        chat.PrintError("[快速丢弃] " + reason);
    }

    private static unsafe bool TryRead(GameInventoryType container, uint slot, out uint itemId, out int quantity)
    {
        itemId = 0;
        quantity = 0;

        var manager = InventoryManager.Instance();
        if (manager == null)
        {
            return false;
        }

        var inventory = manager->GetInventoryContainer((InventoryType)container);
        if (inventory == null || inventory->Items == null || slot >= inventory->Size)
        {
            return false;
        }

        var item = inventory->GetInventorySlot((int)slot);
        if (item == null || item->ItemId == 0 || item->Quantity <= 0)
        {
            return false;
        }

        itemId = item->GetBaseItemId();
        quantity = item->Quantity;
        return true;
    }

    private static unsafe int InvokeDiscard(GameInventoryType container, uint slot)
    {
        var manager = InventoryManager.Instance();
        return manager is null ? -1 : manager->DiscardItem((InventoryType)container, (ushort)slot);
    }
}
