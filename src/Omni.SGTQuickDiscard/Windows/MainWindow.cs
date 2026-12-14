using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Inventory;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SGTQuickDiscard.Services;

namespace SGTQuickDiscard.Windows;

/// <summary>
/// 主窗口：左边/上面是背包网格（框选丢一片），另一个标签页是物品列表（垃圾列表）。
/// </summary>
public sealed class MainWindow : Window, IDisposable
{
    private const string ConfirmPopupId = "确认丢弃###SGTQuickDiscardConfirm";

    private static readonly Vector4 JunkColor = new(1.00f, 0.76f, 0.40f, 1.00f);
    private static readonly Vector4 HintColor = new(0.62f, 0.64f, 0.68f, 1.00f);
    private static readonly Vector4 WarnColor = new(1.00f, 0.45f, 0.45f, 1.00f);
    private static readonly Vector4 HqColor = new(0.55f, 0.82f, 1.00f, 1.00f);

    private readonly Plugin plugin;
    private readonly InventoryGridView gridView;

    private string search = string.Empty;
    private bool onlyJunk;
    private List<ItemStack> stacks = new();
    private DateTime nextScan = DateTime.MinValue;

    private List<DiscardPlan>? pendingConfirm;
    private bool openConfirmRequested;

    public MainWindow(Plugin plugin)
        : base("快速丢弃###SGTQuickDiscardMain")
    {
        this.plugin = plugin;
        gridView = new InventoryGridView(plugin);

        Size = new Vector2(840, 680);
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    /// <summary>弹确认框。可以在命令 / 热键 / 右键菜单里调用，真正打开放到下一帧 Draw。</summary>
    public void AskConfirm(List<DiscardPlan> plans)
    {
        pendingConfirm = plans;
        openConfirmRequested = true;
        IsOpen = true;
    }

    public override void OnOpen() => nextScan = DateTime.MinValue;

    public override void Draw()
    {
        DrawConfirmPopup();

        if (!Plugin.ClientState.IsLoggedIn)
        {
            ImGui.TextColored(HintColor, "登录游戏后才能读取背包。");
            return;
        }

        RefreshIfDue();

        DrawHeader();

        if (!ImGui.BeginTabBar("##qdview"))
        {
            return;
        }

        if (ImGui.BeginTabItem("背包网格"))
        {
            gridView.Draw(stacks);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("物品列表"))
        {
            DrawItemList();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    public void Dispose()
    {
    }

    private void RefreshIfDue()
    {
        if (DateTime.UtcNow < nextScan)
        {
            return;
        }

        nextScan = DateTime.UtcNow.AddMilliseconds(700);
        stacks = plugin.Scanner.Scan(plugin.Configuration.IncludeSaddlebags, plugin.Configuration.JunkItemIds);
    }

    private void DrawHeader()
    {
        if (ImGui.Button("刷新"))
        {
            nextScan = DateTime.MinValue;
        }

        ImGui.SameLine();
        if (ImGui.Button("设置"))
        {
            plugin.ToggleConfigUi();
        }

        ImGui.SameLine();
        ImGui.TextColored(
            HintColor,
            plugin.CapturingHotkey
                ? "正在设置热键…（Esc 取消）"
                : $"热键：{plugin.HotkeyText()}");

        ImGui.SameLine();
        var slotCount = stacks.Sum(stack => stack.Slots.Count);
        ImGui.TextColored(HintColor, $"· 背包 {stacks.Count} 种 / {slotCount} 格");

        ImGui.Separator();
    }

    private void DrawItemList()
    {
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##qdsearch", "搜索物品名 / ID", ref search, 128);

        ImGui.Checkbox("只看垃圾", ref onlyJunk);
        ImGui.SameLine();
        ImGui.TextColored(HintColor, "点「标记」把物品加入垃圾列表，热键会一次丢掉它们。");

        ImGui.Separator();

        DrawTable();
        DrawFooter();
    }

    private void DrawTable()
    {
        var filtered = Filter();

        if (filtered.Count == 0)
        {
            ImGui.TextColored(HintColor, stacks.Count == 0 ? "背包是空的。" : "没有匹配的物品。");
            return;
        }

        var height = MathF.Max(120f, ImGui.GetContentRegionAvail().Y - 96f);
        var flags = ImGuiTableFlags.RowBg
                    | ImGuiTableFlags.BordersInnerV
                    | ImGuiTableFlags.ScrollY
                    | ImGuiTableFlags.SizingStretchProp;

        if (!ImGui.BeginTable("##qditems", 5, flags, new Vector2(0f, height)))
        {
            return;
        }

        ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch, 2.4f);
        ImGui.TableSetupColumn("数量", ImGuiTableColumnFlags.WidthFixed, 62f);
        ImGui.TableSetupColumn("位置", ImGuiTableColumnFlags.WidthFixed, 176f);
        ImGui.TableSetupColumn("垃圾", ImGuiTableColumnFlags.WidthFixed, 52f);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 66f);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        foreach (var stack in filtered)
        {
            DrawRow(stack);
        }

        ImGui.EndTable();
    }

    private void DrawRow(ItemStack stack)
    {
        ImGui.PushID((int)stack.ItemId);
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        DrawIcon(stack.IconId, 20f, stack.HqQuantity > 0 && stack.HqQuantity == stack.TotalQuantity);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, stack.IsJunk ? JunkColor : new Vector4(0.92f, 0.92f, 0.92f, 1f));
        ImGui.TextUnformatted(stack.Name);
        ImGui.PopStyleColor();

        if (stack.HqQuantity > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(HqColor, "HQ");
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.Text(stack.TotalQuantity.ToString());

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(HintColor, SlotSummary(stack));

        ImGui.TableNextColumn();
        if (ImGui.SmallButton(stack.IsJunk ? "已标" : "标记"))
        {
            plugin.ToggleJunk(stack.ItemId, stack.Name);
            stack.IsJunk = plugin.Configuration.JunkItemIds.Contains(stack.ItemId);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(stack.IsJunk ? "移出垃圾列表" : "加入垃圾列表");
        }

        ImGui.TableNextColumn();
        if (stack.CanDiscard)
        {
            if (ImGui.SmallButton("丢弃"))
            {
                plugin.RequestDiscard(new[] { stack });
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip($"整组丢弃 {stack.TotalQuantity} 个");
            }
        }
        else
        {
            ImGui.TextColored(HintColor, "不可丢");
        }

        ImGui.PopID();
    }

    private void DrawFooter()
    {
        ImGui.Separator();

        var junk = stacks.Where(stack => stack.IsJunk).ToList();
        var junkQuantity = junk.Sum(stack => stack.TotalQuantity);

        ImGui.TextColored(HintColor, $"共 {stacks.Count} 种物品 · 垃圾 {junk.Count} 种 / {junkQuantity} 个");

        ImGui.BeginDisabled(junk.Count == 0);
        if (ImGui.Button($"丢弃全部垃圾（{junk.Count} 种）", new Vector2(210f, 0f)))
        {
            plugin.RequestDiscard(junk);
        }

        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.BeginDisabled(plugin.Configuration.JunkItemIds.Count == 0);
        if (ImGui.Button("清空垃圾列表"))
        {
            plugin.ClearJunk();
        }

        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.TextColored(WarnColor, "丢弃不可撤销");
    }

    private void DrawConfirmPopup()
    {
        if (openConfirmRequested)
        {
            ImGui.OpenPopup(ConfirmPopupId);
            openConfirmRequested = false;
        }

        if (!ImGui.BeginPopupModal(ConfirmPopupId, ImGuiWindowFlags.AlwaysAutoResize))
        {
            return;
        }

        if (pendingConfirm is null)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var totalQuantity = pendingConfirm.Sum(plan => plan.Quantity);

        ImGui.TextColored(
            WarnColor,
            $"以下 {pendingConfirm.Count} 种 / {totalQuantity} 个物品会被永久丢弃，无法撤销：");

        ImGui.Separator();

        foreach (var plan in pendingConfirm)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextUnformatted($"{plan.Stack.Name} ×{plan.Quantity}");
        }

        ImGui.Separator();

        if (ImGui.Button("确认丢弃", new Vector2(130f, 0f)))
        {
            plugin.Discarder.Enqueue(pendingConfirm);
            pendingConfirm = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("取消", new Vector2(130f, 0f)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            pendingConfirm = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private List<ItemStack> Filter()
    {
        IEnumerable<ItemStack> source = stacks;

        if (onlyJunk)
        {
            source = source.Where(stack => stack.IsJunk);
        }

        var query = search.Trim();
        if (query.Length > 0)
        {
            var isId = uint.TryParse(query, out var id);
            source = source.Where(stack =>
                stack.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || (isId && stack.ItemId == id));
        }

        return source.ToList();
    }

    private static string SlotSummary(ItemStack stack)
    {
        var parts = new List<string>(stack.Slots.Count);
        foreach (var slot in stack.Slots)
        {
            parts.Add($"{ContainerName(slot.Container)}×{slot.Quantity}");
        }

        return string.Join(" · ", parts);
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

    private static void DrawIcon(ushort iconId, float size, bool hq)
    {
        if (iconId == 0)
        {
            return;
        }

        var texture = Plugin.TextureProvider
            .GetFromGameIcon(new GameIconLookup(iconId, hq))
            .GetWrapOrEmpty();

        ImGui.Image(texture.Handle, new Vector2(size, size) * ImGuiHelpers.GlobalScale);
    }
}
