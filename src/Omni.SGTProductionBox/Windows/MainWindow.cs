using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SGTProductionBox.Crafting;

namespace SGTProductionBox.Windows;

/// <summary>
/// 主窗口：左边是清单（成品只显示需求），右边按四列纵向排开
/// 半成品 / 半成品素材 / 采集素材 / 兑换。
/// </summary>
public sealed class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    private string searchQuery = string.Empty;
    private string newListName = string.Empty;
    private bool openStartFlow;
    private bool forceOpenActiveList;

    private CraftPlan plan = new();
    private string planKey = string.Empty;

    public MainWindow(Plugin plugin)
        : base("SGT Production Box###SGTProductionBoxMain", ImGuiWindowFlags.NoScrollbar)
    {
        this.plugin = plugin;

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(900, 480),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        Size = new Vector2(1280, 760);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
    }

    public override void PreDraw()
    {
        ImGui.SetNextWindowBgAlpha(plugin.Configuration.WindowOpacity);
    }

    public override void Draw()
    {
        EnsureLists();

        // 先算好四列，左侧成品区和右侧列用的是同一份数据。
        plugin.Inventory.RefreshIfDue();
        EnsurePlan();

        var leftWidth = 300f * ImGuiHelpers.GlobalScale;
        using (var left = ImRaii.Child("##left", new Vector2(leftWidth, 0), true))
        {
            if (left.Success)
            {
                DrawLeftPanel();
            }
        }

        ImGui.SameLine();

        using (var right = ImRaii.Child("##right", Vector2.Zero, true))
        {
            if (right.Success)
            {
                DrawRightPanel();
            }
        }

        if (openStartFlow)
        {
            ImGui.OpenPopup("##start-flow");
            openStartFlow = false;
        }

        DrawStartFlowPopup();
    }

    /// <summary>给 /sgt add 用：按名字添加第一个匹配的物品。</summary>
    public bool AddItemByName(string name)
    {
        var result = plugin.CraftData.SearchItems(name, 1).FirstOrDefault();
        if (result.ItemId == 0)
        {
            return false;
        }

        AddEntry(result.ItemId);
        return true;
    }

    /// <summary>给自动流程/制作栏用：取当前清单。</summary>
    public CraftList ActiveCraftList() => CurrentList();

    /// <summary>清单或背包变了，强制重建四列。</summary>
    public void InvalidateCaches()
    {
        planKey = string.Empty;
    }

    private void EnsureLists()
    {
        var config = plugin.Configuration;
        if (config.CraftLists.Count > 0)
        {
            return;
        }

        config.CraftLists.Add(new CraftList { Name = "默认清单" });
        config.ActiveListIndex = 0;
        config.Save();
    }

    private void DrawLeftPanel()
    {
        DrawListHeader();
        ImGui.Separator();
        DrawSearch();
        ImGui.Separator();

        // 清单和成品区放在同一个滚动区域里，成品紧跟在清单条目下面，不留空档。
        using var scroll = ImRaii.Child("##lists", Vector2.Zero, false);
        if (!scroll.Success)
        {
            return;
        }

        DrawAllLists();
    }

    private void DrawListHeader()
    {
        var config = plugin.Configuration;
        var lists = config.CraftLists;
        var index = Math.Clamp(config.ActiveListIndex, 0, lists.Count - 1);

        if (ImGui.BeginCombo("##list-combo", lists[index].Name))
        {
            for (var i = 0; i < lists.Count; i++)
            {
                if (ImGui.Selectable(lists[i].Name, i == index))
                {
                    SwitchToList(i);
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button("新建"))
        {
            newListName = $"清单 {lists.Count + 1}";
            ImGui.OpenPopup("new-list");
        }

        ImGui.SameLine();
        using (var disabled = ImRaii.Disabled(lists.Count <= 1))
        {
            if (ImGui.Button("删除"))
            {
                lists.RemoveAt(index);
                config.ActiveListIndex = Math.Clamp(index, 0, lists.Count - 1);
                config.Save();
                InvalidateCaches();
            }
        }

        if (ImGui.BeginPopup("new-list"))
        {
            ImGui.InputText("清单名称", ref newListName, 64);

            if (ImGui.Button("创建") && !string.IsNullOrWhiteSpace(newListName))
            {
                lists.Add(new CraftList { Name = newListName.Trim() });
                config.ActiveListIndex = lists.Count - 1;
                config.Save();
                InvalidateCaches();
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button("取消"))
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }
    }

    private void SwitchToList(int index)
    {
        plugin.Configuration.ActiveListIndex = index;
        forceOpenActiveList = true;
        plugin.Configuration.Save();
        InvalidateCaches();
    }

    private void DrawSearch()
    {
        ImGui.InputTextWithHint("##search", "搜索物品名或 ID，回车添加", ref searchQuery, 128);

        if (string.IsNullOrWhiteSpace(searchQuery))
        {
            ImGui.TextDisabled("例如：爆发药 / 8级暗物质 / 44123");
            return;
        }

        var results = plugin.CraftData.SearchItems(searchQuery, 12);

        using var child = ImRaii.Child("##search-results", new Vector2(0, 120), true);
        if (!child.Success)
        {
            return;
        }

        foreach (var result in results)
        {
            ImGui.PushID((int)result.ItemId);
            if (result.Icon != 0)
            {
                DrawItemIcon(result.Icon, 18f);
                ImGui.SameLine();
            }

            if (ImGui.Selectable(result.Name))
            {
                AddEntry(result.ItemId);
                searchQuery = string.Empty;
            }

            ImGui.PopID();
        }

        if (results.Count == 0)
        {
            ImGui.TextDisabled("没找到匹配的物品。");
        }
    }

    /// <summary>每个清单一个可折叠分组，展开后显示该清单的物品。</summary>
    private void DrawAllLists()
    {
        var config = plugin.Configuration;
        var forceOpen = forceOpenActiveList;
        forceOpenActiveList = false;

        for (var i = 0; i < config.CraftLists.Count; i++)
        {
            var list = config.CraftLists[i];
            var active = i == config.ActiveListIndex;

            ImGui.PushID(i);

            if (active && forceOpen)
            {
                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            }

            if (active)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.65f, 0.85f, 1.0f, 1.0f));
            }

            var open = ImGui.CollapsingHeader($"{list.Name}（{list.Entries.Count}）###list{i}");

            if (active)
            {
                ImGui.PopStyleColor();
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && !active)
            {
                SwitchToList(i);
            }

            if (open)
            {
                DrawEntryRows(list);
            }

            ImGui.PopID();
        }
    }

    private void DrawEntryRows(CraftList list)
    {
        var isActive = plugin.Configuration.CraftLists.IndexOf(list) == plugin.Configuration.ActiveListIndex;

        foreach (var entry in list.Entries.ToList())
        {
            var (name, icon) = plugin.CraftData.GetItemInfo(entry.ItemId);

            ImGui.PushID((int)entry.ItemId);

            var nameWidth = Math.Max(60f, ImGui.GetContentRegionAvail().X - 150f * ImGuiHelpers.GlobalScale);
            if (ImGui.Selectable(name, false, ImGuiSelectableFlags.None, new Vector2(nameWidth, 0)))
            {
                plugin.Configuration.ActiveListIndex = plugin.Configuration.CraftLists.IndexOf(list);
                plugin.Configuration.Save();
            }

            if (ImGui.BeginPopupContextItem("entry-menu"))
            {
                if (ImGui.MenuItem("删除"))
                {
                    list.Entries.Remove(entry);
                    plugin.Configuration.Save();
                    InvalidateCaches();
                }

                ImGui.EndPopup();
            }

            if (ImGui.IsItemHovered() && icon != 0)
            {
                ImGui.BeginTooltip();
                DrawItemIcon(icon, 40);
                ImGui.EndTooltip();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(70f * ImGuiHelpers.GlobalScale);
            var amount = entry.Amount;
            if (ImGui.InputInt("##amount", ref amount, 0, 0))
            {
                entry.Amount = Math.Clamp(amount, 1, 99999);
                plugin.Configuration.Save();
                InvalidateCaches();
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("-"))
            {
                entry.Amount = Math.Max(1, entry.Amount - 1);
                plugin.Configuration.Save();
                InvalidateCaches();
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("+"))
            {
                entry.Amount++;
                plugin.Configuration.Save();
                InvalidateCaches();
            }

            ImGui.PopID();

            // 成品条目正下方跟两行数：需求 / 制作 / 成品 / 现有。
            if (isActive)
            {
                var row = plan.Finished.FirstOrDefault(item => item.ItemId == entry.ItemId);
                if (row is not null)
                {
                    DrawFinishedSummary(row);
                }
            }
        }
    }

    /// <summary>成品条目下面的四个数：需求 / 制作次数 / 成品 / 现有。</summary>
    private static void DrawFinishedSummary(PlanRow row)
    {
        var indent = 14f * ImGuiHelpers.GlobalScale;
        ImGui.Indent(indent);

        // 需求是清单里填的目标数量（不扣背包）；制作是次数；成品/现有分别对账。
        ImGui.TextDisabled($"需求 {row.Need}   制作 {row.Crafts} 次");

        var gapColor = row.Gap > 0
            ? new Vector4(1f, 0.68f, 0.42f, 1f)
            : new Vector4(0.55f, 0.88f, 0.62f, 1f);
        ImGui.TextColored(gapColor, $"成品 {row.Gap}");
        ImGui.SameLine();
        ImGui.TextDisabled($"现有 {row.Have}");

        ImGui.Unindent(indent);
        ImGui.Spacing();
    }

    private void DrawRightPanel()
    {
        DrawToolbar();

        if (ScaleEditor.Draw(plugin))
        {
            InvalidateCaches();
        }

        ImGui.Separator();
        DrawColumns();
    }

    private void EnsurePlan()
    {
        var list = CurrentList();
        var key = string.Join(';', list.Entries.Select(entry => $"{entry.ItemId}:{entry.Amount}"))
                  + $"|{plugin.Inventory.Version}"
                  + $"|{string.Join(',', plugin.Configuration.RecipeOverrides.Select(pair => $"{pair.Key}:{pair.Value}"))}";

        if (key == planKey)
        {
            return;
        }

        planKey = key;
        plan = CraftPlan.Build(list, plugin.CraftData, plugin.Inventory.Count, plugin.Configuration.RecipeOverrides);
    }

    private void DrawToolbar()
    {
        if (ImGui.Button("制作栏"))
        {
            plugin.ToggleCraftBar();
        }

        ImGui.SameLine();
        if (ImGui.Button("一键开始"))
        {
            openStartFlow = true;
        }

        ImGui.SameLine();
        if (ImGui.Button("刷新背包"))
        {
            plugin.Inventory.Refresh();
            InvalidateCaches();
        }

        ImGui.SameLine();
        if (ImGui.Button("复制清单"))
        {
            CopyPlan();
        }

        ImGui.SameLine();
        if (ImGui.Button("设置"))
        {
            plugin.ToggleConfigUi();
        }

        ImGui.SameLine();
        var summary = $"半成品 {plan.Intermediates.Count} · 半成品材料 {plan.Materials.Count} · 采集材料 {plan.Gathered.Count}";
        if (plan.SubMaterials.Count > 0)
        {
            summary += $" · 次级半成品材料 {plan.SubMaterials.Count}";
        }

        ImGui.TextDisabled(summary);
    }

    private void CopyPlan()
    {
        var lines = new List<string>();
        lines.AddRange(plan.Intermediates.Select(row => $"[半成品] {row.Name} ×{row.Need}（还需 {row.Gap}，{row.Crafts} 次）"));
        lines.AddRange(plan.Materials.Select(row => $"[半成品材料] {row.Name} ×{row.Need}（还需 {row.Gap}）"));
        lines.AddRange(plan.Gathered.Select(row => $"[采集材料] {row.Name} ×{row.Need}（还需 {row.Gap}）"));
        lines.AddRange(plan.SubMaterials.Select(row => $"[次级半成品材料] {row.Name} ×{row.Need}（还需 {row.Gap}）"));

        if (lines.Count == 0)
        {
            Plugin.ChatGui.PrintError("[SGT] 清单是空的，没有可复制的材料。");
            return;
        }

        ImGui.SetClipboardText(string.Join('\n', lines));
        Plugin.ChatGui.Print("[SGT] 清单已复制到剪贴板。");
    }

    private void DrawColumns()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;

        var columns = new List<(string Title, List<PlanRow> Rows)>
        {
            ("半成品", plan.Intermediates),
            ("半成品材料", plan.Materials),
            ("采集材料", plan.Gathered),
        };

        // 有两级半成品时才出「次级半成品材料」列，没有就不显示。
        if (plan.SubMaterials.Count > 0)
        {
            columns.Add(("次级半成品材料", plan.SubMaterials));
        }

        var width = Math.Max(150f * scale, (ImGui.GetContentRegionAvail().X - spacing * (columns.Count - 1)) / columns.Count);

        for (var i = 0; i < columns.Count; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine();
            }

            DrawColumn(columns[i].Title, columns[i].Rows, width);
        }
    }

    private void DrawColumn(string title, List<PlanRow> rows, float width)
    {
        using var child = ImRaii.Child($"##col{title}", new Vector2(width, 0), true);
        if (!child.Success)
        {
            return;
        }

        ImGui.TextColored(new Vector4(0.80f, 0.88f, 1.0f, 1f), title);
        ImGui.SameLine();
        ImGui.TextDisabled($"{rows.Count} 种");
        ImGui.Separator();

        if (rows.Count == 0)
        {
            ImGui.TextDisabled("—");
            return;
        }

        foreach (var row in rows)
        {
            DrawPlanRow(row);
        }
    }

    private void DrawPlanRow(PlanRow row)
    {
        ImGui.PushID((int)row.ItemId);

        if (row.Icon != 0)
        {
            DrawItemIcon(row.Icon, 18f);
            ImGui.SameLine();
        }

        ImGui.TextUnformatted(Truncate(row.Name, 10));
        if (ImGui.IsItemHovered())
        {
            if (plugin.CraftData.GetRecipes(row.ItemId).Count > 0)
            {
                DrawRecipeTooltip(row);
            }
            else
            {
                ImGui.SetTooltip(row.Name + (string.IsNullOrEmpty(row.Source) ? string.Empty : "\n" + row.Source));
            }
        }

        if (row.Kind == MaterialKind.Currency)
        {
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(0.95f, 0.80f, 0.45f, 1f), "兑换");
        }
        else if (row.Kind == MaterialKind.Vendor)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("购买");
        }
        else if (row.Kind == MaterialKind.Gathered)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("采集");
        }

        if (ImGui.BeginPopupContextItem("##row-menu"))
        {
            var recipes = plugin.CraftData.GetRecipes(row.ItemId);
            if (recipes.Count > 1 && ImGui.BeginMenu($"选择配方（{recipes.Count} 张）"))
            {
                var pinned = plugin.Configuration.RecipeOverrides.TryGetValue(row.ItemId, out var pinnedId);
                foreach (var recipe in recipes)
                {
                    var label = DescribeRecipe(recipe);
                    var selected = pinned && pinnedId == recipe.RowId;
                    if (ImGui.MenuItem($"{label}##r{recipe.RowId}", string.Empty, selected))
                    {
                        plugin.Configuration.RecipeOverrides[row.ItemId] = recipe.RowId;
                        plugin.Configuration.Save();
                        InvalidateCaches();
                    }
                }

                if (pinned && ImGui.MenuItem("恢复默认配方"))
                {
                    plugin.Configuration.RecipeOverrides.Remove(row.ItemId);
                    plugin.Configuration.Save();
                    InvalidateCaches();
                }

                ImGui.EndMenu();
            }

            if (ImGui.MenuItem("改数量（等比缩放）"))
            {
                ScaleEditor.Open(row.ItemId, row.Name, row.Need, row.Have);
            }

            if (row.RecipeId != 0 && row.Crafts > 0 && ImGui.MenuItem($"交给 Artisan 做 {row.Crafts} 次"))
            {
                if (plugin.Artisan.TryCraft(row.RecipeId, row.Crafts, out var error))
                {
                    Plugin.ChatGui.Print($"[SGT] 已把「{row.Name}」×{row.Crafts} 次交给 Artisan。");
                }
                else
                {
                    Plugin.ChatGui.PrintError("[SGT] " + error);
                }
            }

            ImGui.EndPopup();
        }

        var total = plan.TotalNeedOf(row.ItemId);
        var needText = total > row.Need ? $"需求 {row.Need}（总 {total}）" : $"需求 {row.Need}";
        ImGui.TextDisabled($"{needText}   现有 {row.Have}");

        var gapColor = row.Gap > 0
            ? new Vector4(1f, 0.68f, 0.42f, 1f)
            : new Vector4(0.55f, 0.88f, 0.62f, 1f);
        ImGui.TextColored(gapColor, row.Gap > 0 ? $"还需 {row.Gap}" : "已备齐");

        if (row.Crafts > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"{row.Crafts} 次");
        }

        ImGui.SameLine();
        if (ImGui.SmallButton($"改##edit{row.ItemId}"))
        {
            ScaleEditor.Open(row.ItemId, row.Name, row.Need, row.Have);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("改这个材料的数量，整张清单按比例缩放");
        }

        ImGui.Spacing();
        ImGui.PopID();
    }

    /// <summary>一键开始流程的确认弹窗。</summary>
    private void DrawStartFlowPopup()
    {
        if (!ImGui.BeginPopup("##start-flow"))
        {
            return;
        }

        var config = plugin.Configuration;

        ImGui.TextColored(new Vector4(0.85f, 0.90f, 1.00f, 1f), "一键开始流程");
        ImGui.Separator();
        ImGui.TextWrapped("1. 等待 GBR 采集完成（清单里的采集材料够数）");
        ImGui.TextWrapped("2. 返回房屋");
        ImGui.TextWrapped("3. 制作半成品（成品不排产，材料齐了请手动开成品）");
        ImGui.Spacing();
        ImGui.TextWrapped("请确认 GatherBuddyReborn 已经设置好要采集的材料。");

        if (plugin.GatherBuddy.TryGetStatus(out var enabled, out var statusText))
        {
            ImGui.Text($"GBR 自动采集：{(enabled ? "已开启" : "已关闭")}");
            if (!string.IsNullOrWhiteSpace(statusText))
            {
                ImGui.TextDisabled(statusText);
            }
        }
        else
        {
            ImGui.TextColored(new Vector4(0.95f, 0.55f, 0.50f, 1f), "未检测到 GatherBuddyReborn");
        }

        string[] targets = { "不返回（原地制作）", "个人房屋", "部队房屋" };
        var target = Math.Clamp(config.AutoReturnTarget, 0, 2);
        if (ImGui.Combo("返回地点", ref target, targets, targets.Length))
        {
            config.AutoReturnTarget = target;
            config.Save();
        }

        var autoEnable = config.AutoEnableGather;
        if (ImGui.Checkbox("开始时自动开启 GBR 自动采集", ref autoEnable))
        {
            config.AutoEnableGather = autoEnable;
            config.Save();
        }

        ImGui.Spacing();

        if (ImGui.Button("开始流程"))
        {
            if (config.AutoEnableGather)
            {
                plugin.GatherBuddy.TrySetEnabled(true, out _);
            }

            plugin.StartAutomation();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("取消"))
        {
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    /// <summary>把一张配方写成一行字：等级 + 材料。</summary>
    private string DescribeRecipe(Lumina.Excel.Sheets.Recipe recipe)
    {
        var parts = new List<string>();
        for (var i = 0; i < recipe.Ingredient.Count; i++)
        {
            var id = recipe.Ingredient[i].RowId;
            var amount = i < recipe.AmountIngredient.Count ? recipe.AmountIngredient[i] : (byte)0;
            if (id == 0 || amount == 0)
            {
                continue;
            }

            parts.Add($"{plugin.CraftData.GetItemInfo(id).Name}×{amount}");
        }

        var text = $"Lv{CraftData.GetRecipeLevel(recipe)}  {string.Join(" + ", parts)}";
        return text;
    }

    /// <summary>悬停小窗：这个物品一次制作需要哪些材料。</summary>
    private void DrawRecipeTooltip(PlanRow row)
    {
        var recipe = row.RecipeId != 0
            ? plugin.CraftData.GetRecipe(row.RecipeId)
            : plugin.CraftData.GetPrimaryRecipe(row.ItemId);

        if (recipe is not { } value)
        {
            ImGui.SetTooltip(row.Name);
            return;
        }

        var output = Math.Max(1, (int)value.AmountResult);
        var ingredients = value.Ingredient;
        var amounts = value.AmountIngredient;

        ImGui.BeginTooltip();
        ImGui.TextColored(new Vector4(0.85f, 0.92f, 1f, 1f), row.Name);
        ImGui.TextDisabled($"一次制作产出 {output} 个 · 计划 {row.Crafts} 次");
        ImGui.Separator();

        var any = false;
        for (var i = 0; i < ingredients.Count; i++)
        {
            var ingredientId = ingredients[i].RowId;
            if (ingredientId == 0)
            {
                continue;
            }

            var perCraft = i < amounts.Count ? amounts[i] : (byte)0;
            if (perCraft == 0)
            {
                continue;
            }

            var (name, icon) = plugin.CraftData.GetItemInfo(ingredientId);
            if (icon != 0)
            {
                DrawItemIcon(icon, 16f);
                ImGui.SameLine();
            }

            ImGui.TextUnformatted($"{name}  ×{perCraft}");
            any = true;
        }

        if (!any)
        {
            ImGui.TextDisabled("没有材料数据。");
        }

        ImGui.EndTooltip();
    }

    private void AddEntry(uint itemId)
    {
        var list = CurrentList();
        var entry = list.Entries.FirstOrDefault(item => item.ItemId == itemId);
        if (entry is null)
        {
            list.Entries.Add(new CraftEntry { ItemId = itemId, Amount = 1 });
        }
        else
        {
            entry.Amount = Math.Min(99999, entry.Amount + 1);
        }

        plugin.Configuration.Save();
        InvalidateCaches();
    }

    private CraftList CurrentList()
    {
        var config = plugin.Configuration;
        var index = Math.Clamp(config.ActiveListIndex, 0, config.CraftLists.Count - 1);
        return config.CraftLists[index];
    }

    private void DrawItemIcon(ushort iconId, float size = 20f)
    {
        var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
        ImGui.Image(texture.Handle, new Vector2(size, size) * ImGuiHelpers.GlobalScale);
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..(max - 1)] + "…";
}
