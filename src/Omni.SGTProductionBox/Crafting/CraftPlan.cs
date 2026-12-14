using System;
using System.Collections.Generic;
using System.Linq;

namespace SGTProductionBox.Crafting;

/// <summary>清单里的一行统计：某物品在某一列的需求、现有、缺口。</summary>
public sealed class PlanRow
{
    public uint ItemId { get; init; }
    public string Name { get; init; } = string.Empty;
    public ushort Icon { get; init; }

    /// <summary>配方 ID（有配方才需要制作）。</summary>
    public uint RecipeId { get; init; }

    /// <summary>这一列需要多少个（可能只是该物品总需求的一部分）。</summary>
    public int Need { get; set; }

    /// <summary>背包里现有多少个（整种物品的库存）。</summary>
    public int Have { get; init; }

    /// <summary>一次制作产出几个。</summary>
    public int OutputPerCraft { get; init; } = 1;

    /// <summary>在配方树里的层数（0 = 成品）。</summary>
    public int Depth { get; init; }

    public MaterialKind Kind { get; init; }
    public string Source { get; init; } = string.Empty;

    /// <summary>这一列还差多少个（库存按需求比例分摊到各列）。</summary>
    public int Remaining { get; set; }

    public int Gap => Remaining;

    /// <summary>还需要制作几次。</summary>
    public int Crafts => Remaining <= 0 ? 0 : (int)Math.Ceiling(Remaining / (double)Math.Max(1, OutputPerCraft));

    public bool IsCraftable => RecipeId != 0;
}

/// <summary>
/// 按层拆好的生产清单：
/// 成品（只显示需求）/ 半成品（成品下一级要做的）/ 半成品材料（做半成品所需的一切）/
/// 采集材料（成品自己直接用的采集物）/ 次级半成品材料（半成品材料里那些还要做的，它们自己需要的）。
///
/// 同一种物品如果同时被成品和半成品用到，会分别落在不同列里，各列只显示自己那部分，
/// 总需求用 <see cref="CraftPlan.TotalNeedOf"/> 拿，界面上用括号标出来。
/// 全程只做背包检测，没有"手工"模式。
/// </summary>
public sealed class CraftPlan
{
    private enum Column
    {
        Finished = 0,
        Intermediates = 1,
        Materials = 2,
        Gathered = 3,
        SubMaterials = 4,
    }

    private readonly Dictionary<uint, int> totals = new();

    /// <summary>成品：只显示需求，不排产。</summary>
    public List<PlanRow> Finished { get; } = new();

    /// <summary>半成品：成品下一级的可制作物品。</summary>
    public List<PlanRow> Intermediates { get; } = new();

    /// <summary>半成品材料：生产半成品所需的一切（采集、兑换、购买都算），以及成品自己用到的非采集材料。</summary>
    public List<PlanRow> Materials { get; } = new();

    /// <summary>采集材料：成品自己直接用的采集物。</summary>
    public List<PlanRow> Gathered { get; } = new();

    /// <summary>次级半成品材料：半成品材料里那些还要制作的东西，它们自己的材料。</summary>
    public List<PlanRow> SubMaterials { get; } = new();

    public IEnumerable<PlanRow> AllRows =>
        Finished.Concat(Intermediates).Concat(Materials).Concat(Gathered).Concat(SubMaterials);

    public bool IsEmpty => Finished.Count == 0;

    /// <summary>某种物品整张清单的总需求（跨列合计）。</summary>
    public int TotalNeedOf(uint itemId) => totals.GetValueOrDefault(itemId);

    /// <summary>
    /// 需要交给 Artisan 做的所有东西（任意层级），同一种物品合并成一个任务，深的先做。
    /// </summary>
    public IEnumerable<PlanRow> CraftablesInCraftOrder => AllRows
        .Where(row => row.IsCraftable)
        .GroupBy(row => row.ItemId)
        .Select(group =>
        {
            var first = group.First();
            return new PlanRow
            {
                ItemId = first.ItemId,
                Name = first.Name,
                Icon = first.Icon,
                RecipeId = first.RecipeId,
                Need = group.Sum(row => row.Need),
                Have = first.Have,
                OutputPerCraft = first.OutputPerCraft,
                Depth = group.Max(row => row.Depth),
                Kind = first.Kind,
                Source = first.Source,
                Remaining = group.Sum(row => row.Remaining),
            };
        })
        .Where(row => row.Remaining > 0)
        .OrderByDescending(row => row.Depth)
        .ThenBy(row => row.Name, StringComparer.Ordinal);

    /// <summary>按清单构建各列。stock 返回背包里该物品的数量。</summary>
    public static CraftPlan Build(
        CraftList list,
        CraftData data,
        Func<uint, int> stock,
        IReadOnlyDictionary<uint, uint>? recipeOverrides)
    {
        var plan = new CraftPlan();
        var buckets = new Dictionary<(Column Column, uint ItemId), PlanRow>();

        void Add(Column column, MaterialNode node, int depth)
        {
            var key = (column, node.ItemId);
            plan.totals[node.ItemId] = plan.totals.GetValueOrDefault(node.ItemId) + node.Amount;

            if (buckets.TryGetValue(key, out var existing))
            {
                existing.Need += node.Amount;
                return;
            }

            buckets[key] = new PlanRow
            {
                ItemId = node.ItemId,
                Name = node.Name,
                Icon = node.Icon,
                RecipeId = node.RecipeId,
                Need = node.Amount,
                Have = Math.Max(0, stock(node.ItemId)),
                OutputPerCraft = Math.Max(1, node.OutputPerCraft),
                Depth = depth,
                Kind = node.Kind,
                Source = node.Source,
            };
        }

        void Walk(MaterialNode node, int depth)
        {
            if (depth == 0)
            {
                // 成品：只统计需求，不排产。
                Add(Column.Finished, node, depth);
            }
            else if (depth == 1 && node.Kind == MaterialKind.Craftable)
            {
                Add(Column.Intermediates, node, depth);
            }
            else if (depth == 1 && node.Kind == MaterialKind.Gathered)
            {
                // 采集材料 = 成品自己直接用的采集物；半成品用的采集物归「半成品材料」。
                Add(Column.Gathered, node, depth);
            }
            else if (depth <= 2)
            {
                Add(Column.Materials, node, depth);
            }
            else
            {
                Add(Column.SubMaterials, node, depth);
            }

            foreach (var child in node.Children)
            {
                Walk(child, depth + 1);
            }
        }

        foreach (var entry in list.Entries)
        {
            Walk(data.BuildTree(entry.ItemId, entry.Amount, 12, stock, recipeOverrides), 0);
        }

        // 库存按各列需求比例分摊，保证 Σ各列剩余 = max(0, 总需求 - 库存)。
        foreach (var group in buckets.Values.GroupBy(row => row.ItemId))
        {
            var rows = group.OrderByDescending(row => row.Need).ToList();
            var total = plan.totals[group.Key];
            var have = Math.Min(total, Math.Max(0, stock(group.Key)));
            var remaining = total - have;
            var assigned = 0;

            foreach (var row in rows)
            {
                var share = (int)((long)remaining * row.Need / total);
                row.Remaining = share;
                assigned += share;
            }

            var left = remaining - assigned;
            if (left > 0 && rows.Count > 0)
            {
                rows[0].Remaining += left;
            }
        }

        foreach (var pair in buckets)
        {
            var target = pair.Key.Column switch
            {
                Column.Finished => plan.Finished,
                Column.Intermediates => plan.Intermediates,
                Column.Materials => plan.Materials,
                Column.Gathered => plan.Gathered,
                _ => plan.SubMaterials,
            };
            target.Add(pair.Value);
        }

        Sort(plan.Finished);
        Sort(plan.Intermediates);
        Sort(plan.Materials);
        Sort(plan.Gathered);
        Sort(plan.SubMaterials);
        return plan;

        static void Sort(List<PlanRow> rows)
            => rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
    }
}
