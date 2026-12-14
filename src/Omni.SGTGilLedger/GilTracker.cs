using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace GilLedger;

public sealed class GilTracker
{
    private sealed record AddonProbe(string Addon, string Context, string CategoryId, int Priority);

    private static readonly AddonProbe[] AddonProbes =
    [
        new("MarketBoard", "市场板", "market", 100),
        new("MarketBoardItemList", "市场板", "market", 100),
        new("ItemSearch", "市场板", "market", 95),
        new("Shop", "商店", "shop", 90),
        new("ShopExchangeCurrency", "商店", "shop", 90),
        new("ShopExchangeItem", "商店", "shop", 90),
        new("InclusionShop", "商店", "shop", 90),
        new("FreeCompanyCreditShop", "商店", "shop", 90),
        new("Repair", "修理", "repair", 80),
        new("RepairGear", "修理", "repair", 80),
        new("Trade", "交易", "trade", 70),
        new("Housing", "房屋", "housing", 60),
        new("Furniture", "家具", "housing", 60),
        new("HousingGoods", "房屋", "housing", 60),
        new("MiragePrism", "幻化", "glamour", 55),
        new("MiragePrismPrismBox", "幻化", "glamour", 55),
        new("ColorantColoring", "染色", "glamour", 55),
        new("Retainer", "雇员", "transfer", 50),
        new("RetainerList", "雇员", "transfer", 50),
        new("FreeCompanyChest", "部队金库", "transfer", 50),
        new("Teleport", "传送", "teleport", 40),
        new("TelepotTown", "传送", "teleport", 40),
        new("TeleportTown", "传送", "teleport", 40),
    ];

    private readonly Plugin plugin;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly IDataManager dataManager;
    private readonly IGameGui gameGui;
    private readonly IPluginLog log;

    private readonly Dictionary<string, DateTime> visibleAddons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> loadedAddons = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, string> territoryNames = [];
    private readonly Dictionary<uint, string> itemNames = [];

    private DateTime nextPollAt = DateTime.MinValue;
    private DateTime readyAt = DateTime.MinValue;
    private DateTime lastTerritoryChangeAt = DateTime.MinValue;
    private DateTime lastHoverItemAt = DateTime.MinValue;
    private DateTime lastTeleportContextAt = DateTime.MinValue;
    private DateTime candidateSince = DateTime.MinValue;
    private ulong sessionContentId;
    private uint lastTerritory;
    private long? acceptedGil;
    private long? candidateGil;
    private long? hoveredItem;
    private bool wasLoggedIn;

    public GilTracker(Plugin plugin)
    {
        this.plugin = plugin;
        clientState = Plugin.ClientState;
        playerState = Plugin.PlayerState;
        dataManager = Plugin.DataManager;
        gameGui = Plugin.GameGui;
        log = Plugin.Log;
    }

    public long CurrentGil { get; private set; } = -1;
    public bool HasCharacter { get; private set; }
    public bool Available { get; private set; }
    public string Status { get; private set; } = "等待登录";
    public string CharacterLabel { get; private set; } = string.Empty;
    public string LastCaptureSummary { get; private set; } = string.Empty;
    public DateTime LastCaptureAt { get; private set; } = DateTime.MinValue;
    public LedgerEntry? LastEntry { get; private set; }

    public event Action<LedgerEntry>? Captured;

    public bool Paused => plugin.Configuration.Paused || !plugin.Configuration.TrackAutomatically;

    public void Update()
    {
        var now = DateTime.UtcNow;
        if (now < nextPollAt)
            return;

        nextPollAt = now.AddMilliseconds(Math.Clamp(plugin.Configuration.PollIntervalMs, 200, 2000));

        if (!clientState.IsLoggedIn || !playerState.IsLoaded || playerState.ContentId == 0)
        {
            if (wasLoggedIn)
                LeaveSession();

            wasLoggedIn = false;
            return;
        }

        wasLoggedIn = true;
        HasCharacter = true;
        Available = true;

        var contentId = playerState.ContentId;
        var character = playerState.CharacterName ?? "未知冒险者";
        var world = playerState.HomeWorld.ValueNullable?.Name.ToString() ?? string.Empty;
        CharacterLabel = string.IsNullOrWhiteSpace(world) ? character : $"{character} · {world}";

        if (contentId != sessionContentId)
            BeginSession(contentId, character, world, now);

        var territory = clientState.TerritoryType;
        if (territory != lastTerritory)
        {
            lastTerritory = territory;
            lastTerritoryChangeAt = now;
        }

        var gil = ReadGil();
        if (gil < 0)
        {
            Available = false;
            Status = "无法读取金币";
            return;
        }

        CurrentGil = gil;
        ObserveAddons(now);
        ObserveHoveredItem(now);

        if (plugin.Ledger.Document.StartingGil is null && now >= readyAt)
            SetStartingGilIfNeeded(gil);

        if (now < readyAt)
        {
            acceptedGil = gil;
            Status = "正在同步金币…";
            return;
        }

        if (Paused)
        {
            acceptedGil = gil;
            candidateGil = null;
            Status = plugin.Configuration.TrackAutomatically ? "已暂停记录" : "自动记录已关闭";
            return;
        }

        Status = "自动记录中";

        if (acceptedGil is null)
        {
            acceptedGil = gil;
            SetStartingGilIfNeeded(gil);
            return;
        }

        if (gil == acceptedGil)
        {
            candidateGil = null;
            return;
        }

        if (candidateGil != gil)
        {
            candidateGil = gil;
            candidateSince = now;
            return;
        }

        if (now - candidateSince < TimeSpan.FromMilliseconds(120))
            return;

        var previous = acceptedGil.Value;
        acceptedGil = gil;
        candidateGil = null;
        var delta = gil - previous;
        if (delta == 0)
            return;

        SetStartingGilIfNeeded(previous);

        if (delta > 0 && !plugin.Configuration.TrackIncome)
            return;

        if (delta < 0 && -delta < 1)
            return;

        var entry = BuildEntry(delta, gil, now);
        if (entry is null)
            return;

        plugin.Ledger.Add(entry);
        LastEntry = entry;
        LastCaptureAt = now;
        LastCaptureSummary = $"{(entry.Kind == LedgerKind.Expense ? "−" : "+")}{entry.Amount:N0} G · {entry.Category.Name}";
        Captured?.Invoke(entry);

        log.Debug("[GilLedger] captured {Kind} {Amount} gil, {Category}, balance={Balance}",
            entry.Kind, entry.Amount, entry.CategoryId, gil);
    }

    private void BeginSession(ulong contentId, string character, string world, DateTime now)
    {
        plugin.Ledger.Flush();
        sessionContentId = contentId;
        plugin.Ledger.Load(contentId, character, world);
        acceptedGil = null;
        candidateGil = null;
        readyAt = now.AddSeconds(1.2);
        lastTerritory = clientState.TerritoryType;
        lastTerritoryChangeAt = DateTime.MinValue;
        visibleAddons.Clear();
        loadedAddons.Clear();
        hoveredItem = null;

        log.Information("[GilLedger] session started: {Character} ({ContentId}), entries={Count}",
            CharacterLabel, contentId, plugin.Ledger.Document.Entries.Count);
    }

    private void LeaveSession()
    {
        plugin.Ledger.Flush();
        sessionContentId = 0;
        acceptedGil = null;
        candidateGil = null;
        HasCharacter = false;
        Available = false;
        CurrentGil = -1;
        CharacterLabel = string.Empty;
        Status = "等待登录";
        visibleAddons.Clear();
        loadedAddons.Clear();
    }

    private void SetStartingGilIfNeeded(long gil)
    {
        if (plugin.Ledger.Document.StartingGil is not null)
            return;

        plugin.Ledger.SetStartingGil(gil);
    }

    private LedgerEntry? BuildEntry(long delta, long balance, DateTime now)
    {
        var isExpense = delta < 0;
        var context = ResolveContext(now, isExpense);
        var categoryId = context?.CategoryId ?? (isExpense ? "other" : "other-income");
        if (!isExpense && categoryId is "market" or "shop" or "repair" or "teleport" or "trade" or "housing" or "glamour")
            categoryId = "other-income";

        if (!isExpense && context is { CategoryId: "transfer" })
            categoryId = "other-income";

        var category = Categories.Get(categoryId, isExpense ? LedgerKind.Expense : LedgerKind.Income);
        var item = !string.IsNullOrWhiteSpace(GetRecentItemName(now)) ? GetRecentItemName(now) : string.Empty;
        var note = BuildNote(category, isExpense, item, context?.Context);
        var excluded = context?.CategoryId == "transfer";

        var entry = new LedgerEntry
        {
            TimeUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now,
            Amount = Math.Abs(delta),
            Kind = isExpense ? LedgerKind.Expense : LedgerKind.Income,
            CategoryId = category.Id,
            Note = note,
            Territory = TerritoryName(clientState.TerritoryType),
            Context = context?.Context ?? string.Empty,
            Item = item,
            IsAuto = true,
            Excluded = excluded,
            BalanceAfter = balance,
        };

        return entry;
    }

    private AddonProbe? ResolveContext(DateTime now, bool isExpense)
    {
        AddonProbe? best = null;
        var bestSeenAt = DateTime.MinValue;
        foreach (var probe in AddonProbes)
        {
            if (!visibleAddons.TryGetValue(probe.Addon, out var visibleAt))
                continue;
            if (now - visibleAt > TimeSpan.FromSeconds(5))
                continue;
            if (best is null || visibleAt > bestSeenAt || (visibleAt == bestSeenAt && probe.Priority > best.Priority))
            {
                best = probe;
                bestSeenAt = visibleAt;
            }
        }

        if (best is not null)
            return best;

        foreach (var probe in AddonProbes)
        {
            if (!loadedAddons.TryGetValue(probe.Addon, out var loadedAt))
                continue;
            if (now - loadedAt > TimeSpan.FromSeconds(30))
                continue;
            if (best is null || loadedAt > bestSeenAt || (loadedAt == bestSeenAt && probe.Priority > best.Priority))
            {
                best = probe;
                bestSeenAt = loadedAt;
            }
        }

        if (best is not null)
            return best;

        if (isExpense && lastTeleportContextAt != DateTime.MinValue &&
            now - lastTeleportContextAt < TimeSpan.FromSeconds(30) &&
            lastTerritoryChangeAt != DateTime.MinValue &&
            now - lastTerritoryChangeAt < TimeSpan.FromSeconds(15))
        {
            return new AddonProbe("", "传送", "teleport", 0);
        }

        return null;
    }

    private string BuildNote(LedgerCategory category, bool isExpense, string item, string? context)
    {
        if (!isExpense)
        {
            return context switch
            {
                "雇员" => "雇员收益",
                "部队金库" => "部队金库取出",
                _ => "金币收入",
            };
        }

        if (category.Id == "market" && !string.IsNullOrWhiteSpace(item))
            return $"购买「{item}」";
        if (category.Id == "shop" && !string.IsNullOrWhiteSpace(item))
            return $"商店购买「{item}」";

        return category.Id switch
        {
            "market" => "市场板消费",
            "shop" => "商店消费",
            "repair" => "装备修理",
            "teleport" => "传送费用",
            "trade" => "玩家交易支出",
            "housing" => "房屋 / 家具支出",
            "glamour" => "外观 / 染色消费",
            "transfer" => "雇员或部队金库变动",
            _ => "金币支出",
        };
    }

    private void ObserveAddons(DateTime now)
    {
        foreach (var probe in AddonProbes)
        {
            try
            {
                var addon = gameGui.GetAddonByName(probe.Addon, 1);
                if (!addon.IsNull)
                {
                    loadedAddons[probe.Addon] = now;
                    if (addon.IsVisible)
                        visibleAddons[probe.Addon] = now;
                    if (probe.CategoryId == "teleport")
                        lastTeleportContextAt = now;
                }
            }
            catch (Exception ex)
            {
                log.Debug(ex, "[GilLedger] addon probe failed: {Addon}", probe.Addon);
            }
        }
    }

    private void ObserveHoveredItem(DateTime now)
    {
        try
        {
            var raw = gameGui.HoveredItem;
            if (raw == 0)
                return;
            if (raw > 1_000_000)
                raw -= 1_000_000;

            if (raw > uint.MaxValue || raw == 0)
                return;

            var itemId = (uint)raw;
            if (hoveredItem == itemId)
                return;

            hoveredItem = itemId;
            lastHoverItemAt = now;
            if (!itemNames.ContainsKey(itemId))
            {
                var row = dataManager.GetExcelSheet<Item>()?.GetRowOrDefault(itemId);
                itemNames[itemId] = row?.Name.ToString() ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            log.Debug(ex, "[GilLedger] hovered item probe failed");
        }
    }

    private string GetRecentItemName(DateTime now)
    {
        if (hoveredItem is null || now - lastHoverItemAt > TimeSpan.FromSeconds(20))
            return string.Empty;

        return itemNames.TryGetValue((uint)hoveredItem.Value, out var name) ? name : string.Empty;
    }

    private string TerritoryName(uint territoryId)
    {
        if (territoryId == 0)
            return string.Empty;
        if (territoryNames.TryGetValue(territoryId, out var cached))
            return cached;

        try
        {
            var row = dataManager.GetExcelSheet<TerritoryType>()?.GetRowOrDefault(territoryId);
            var name = row?.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty;
            territoryNames[territoryId] = name;
            return name;
        }
        catch
        {
            territoryNames[territoryId] = string.Empty;
            return string.Empty;
        }
    }

    private static unsafe long ReadGil()
    {
        try
        {
            var manager = InventoryManager.Instance();
            return manager == null ? -1 : manager->GetGil();
        }
        catch
        {
            return -1;
        }
    }

    public void RefreshBaseline()
    {
        acceptedGil = null;
        candidateGil = null;
        readyAt = DateTime.UtcNow.AddSeconds(0.3);
    }

    public void Flush() => plugin.Ledger.Flush();
}
