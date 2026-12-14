using System.Numerics;
using System.Text.Json.Serialization;

namespace GilLedger;

public enum LedgerKind
{
    Expense,
    Income,
}

public sealed class LedgerEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime TimeUtc { get; set; } = DateTime.UtcNow;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public long Amount { get; set; }
    public LedgerKind Kind { get; set; } = LedgerKind.Expense;
    public string CategoryId { get; set; } = "other";
    public string Note { get; set; } = string.Empty;
    public string Territory { get; set; } = string.Empty;
    public string Context { get; set; } = string.Empty;
    public string Item { get; set; } = string.Empty;
    public bool IsAuto { get; set; }
    public bool Excluded { get; set; }
    public long BalanceAfter { get; set; }

    [JsonIgnore]
    public DateTime LocalTime => TimeUtc.ToLocalTime();

    [JsonIgnore]
    public string DisplayTime => LocalTime.ToString("MM-dd HH:mm");

    [JsonIgnore]
    public LedgerCategory Category => Categories.Get(CategoryId, Kind);

    public LedgerEntry Clone() => (LedgerEntry)MemberwiseClone();
}

public sealed class LedgerDocument
{
    public int Version { get; set; } = 1;
    public ulong ContentId { get; set; }
    public string CharacterName { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public long? StartingGil { get; set; }
    public List<LedgerEntry> Entries { get; set; } = [];

    [JsonIgnore]
    public string CharacterLabel => string.IsNullOrWhiteSpace(WorldName)
        ? CharacterName
        : $"{CharacterName} · {WorldName}";
}

public sealed record LedgerCategory(
    string Id,
    string Name,
    string Glyph,
    LedgerKind Kind,
    Vector4 Color);

public static class Categories
{
    private static readonly Vector4 Gold = new(0.86f, 0.69f, 0.38f, 1f);
    private static readonly Vector4 Amber = new(0.85f, 0.57f, 0.34f, 1f);
    private static readonly Vector4 Steel = new(0.49f, 0.62f, 0.71f, 1f);
    private static readonly Vector4 Plum = new(0.67f, 0.52f, 0.69f, 1f);
    private static readonly Vector4 Green = new(0.49f, 0.69f, 0.54f, 1f);
    private static readonly Vector4 Rose = new(0.77f, 0.51f, 0.50f, 1f);
    private static readonly Vector4 Teal = new(0.42f, 0.66f, 0.63f, 1f);
    private static readonly Vector4 Stone = new(0.63f, 0.61f, 0.55f, 1f);
    private static readonly Vector4 Crimson = new(0.72f, 0.44f, 0.40f, 1f);

    public static readonly LedgerCategory Market = new("market", "市场购物", "市", LedgerKind.Expense, Gold);
    public static readonly LedgerCategory Shop = new("shop", "商店采购", "店", LedgerKind.Expense, Amber);
    public static readonly LedgerCategory Repair = new("repair", "装备修理", "修", LedgerKind.Expense, Steel);
    public static readonly LedgerCategory Teleport = new("teleport", "传送交通", "传", LedgerKind.Expense, Teal);
    public static readonly LedgerCategory Trade = new("trade", "玩家交易", "易", LedgerKind.Expense, Plum);
    public static readonly LedgerCategory Housing = new("housing", "房屋家具", "屋", LedgerKind.Expense, Green);
    public static readonly LedgerCategory Glamour = new("glamour", "外观幻化", "幻", LedgerKind.Expense, Rose);
    public static readonly LedgerCategory Transfer = new("transfer", "金库存取", "转", LedgerKind.Expense, Stone);
    public static readonly LedgerCategory OtherExpense = new("other", "其他花销", "杂", LedgerKind.Expense, Stone);

    public static readonly LedgerCategory Quest = new("quest", "任务赏金", "赏", LedgerKind.Income, Green);
    public static readonly LedgerCategory Sale = new("sale", "出售所得", "售", LedgerKind.Income, Gold);
    public static readonly LedgerCategory Duty = new("duty", "副本收益", "战", LedgerKind.Income, Crimson);
    public static readonly LedgerCategory OtherIncome = new("other-income", "其他收入", "入", LedgerKind.Income, Teal);

    public static readonly IReadOnlyList<LedgerCategory> Expenses =
    [
        Market, Shop, Repair, Teleport, Trade, Housing, Glamour, Transfer, OtherExpense,
    ];

    public static readonly IReadOnlyList<LedgerCategory> Incomes =
    [
        Quest, Sale, Duty, OtherIncome,
    ];

    public static IReadOnlyList<LedgerCategory> For(LedgerKind kind) =>
        kind == LedgerKind.Expense ? Expenses : Incomes;

    public static LedgerCategory Get(string id, LedgerKind kind)
    {
        var list = For(kind);
        foreach (var category in list)
        {
            if (category.Id == id)
                return category;
        }

        return kind == LedgerKind.Expense ? OtherExpense : OtherIncome;
    }

    public static LedgerCategory DefaultFor(LedgerKind kind) => For(kind)[0];
}
