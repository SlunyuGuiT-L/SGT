namespace GilLedger;

public sealed record CategoryTotal(LedgerCategory Category, long Amount, int Count, double Share);

public sealed record DayTotal(DateTime Day, long Amount, int Count);

public sealed record WeekdayTotal(DayOfWeek Day, long Amount, int Count);

public sealed record MonthFlow(DateTime Month, long Income, long Expense, int IncomeCount, int ExpenseCount)
{
    public long Net => Income - Expense;
}

public static class Analytics
{
    public static IEnumerable<LedgerEntry> Counted(IEnumerable<LedgerEntry> entries) =>
        entries.Where(entry => !entry.Excluded);

    public static IEnumerable<LedgerEntry> ForMonth(IEnumerable<LedgerEntry> entries, DateTime month, LedgerKind? kind = null)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var next = first.AddMonths(1);
        return Counted(entries).Where(entry =>
        {
            var local = entry.LocalTime;
            return local >= first && local < next && (kind is null || entry.Kind == kind);
        });
    }

    public static IEnumerable<LedgerEntry> ForDay(IEnumerable<LedgerEntry> entries, DateTime day, LedgerKind? kind = null)
    {
        var date = day.Date;
        return Counted(entries).Where(entry =>
            entry.LocalTime.Date == date && (kind is null || entry.Kind == kind));
    }

    public static long Total(IEnumerable<LedgerEntry> entries, LedgerKind kind) =>
        entries.Where(entry => entry.Kind == kind && !entry.Excluded).Sum(entry => entry.Amount);

    public static int Count(IEnumerable<LedgerEntry> entries, LedgerKind? kind = null) =>
        entries.Count(entry => !entry.Excluded && (kind is null || entry.Kind == kind));

    public static List<CategoryTotal> CategoryTotals(IEnumerable<LedgerEntry> entries, LedgerKind kind)
    {
        var filtered = entries.Where(entry => entry.Kind == kind && !entry.Excluded).ToList();
        var total = filtered.Sum(entry => entry.Amount);
        return filtered
            .GroupBy(entry => entry.CategoryId)
            .Select(group =>
            {
                var amount = group.Sum(entry => entry.Amount);
                var category = Categories.Get(group.Key, kind);
                return new CategoryTotal(category, amount, group.Count(), total <= 0 ? 0 : (double)amount / total);
            })
            .OrderByDescending(item => item.Amount)
            .ToList();
    }

    public static List<DayTotal> LastDays(IEnumerable<LedgerEntry> entries, DateTime endDay, int days,
        LedgerKind kind = LedgerKind.Expense)
    {
        var end = endDay.Date;
        var start = end.AddDays(-(days - 1));
        var byDay = Counted(entries)
            .Where(entry => entry.Kind == kind)
            .Where(entry => entry.LocalTime.Date >= start && entry.LocalTime.Date <= end)
            .GroupBy(entry => entry.LocalTime.Date)
            .ToDictionary(group => group.Key, group => (Amount: group.Sum(entry => entry.Amount), Count: group.Count()));

        var list = new List<DayTotal>(days);
        for (var i = 0; i < days; i++)
        {
            var day = start.AddDays(i);
            byDay.TryGetValue(day, out var total);
            list.Add(new DayTotal(day, total.Amount, total.Count));
        }

        return list;
    }

    public static List<DayTotal> DaysInMonth(IEnumerable<LedgerEntry> entries, DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var byDay = Counted(entries)
            .Where(entry => entry.Kind == LedgerKind.Expense)
            .Where(entry => entry.LocalTime.Year == first.Year && entry.LocalTime.Month == first.Month)
            .GroupBy(entry => entry.LocalTime.Date)
            .ToDictionary(group => group.Key, group => (Amount: group.Sum(entry => entry.Amount), Count: group.Count()));

        var list = new List<DayTotal>(days);
        for (var i = 0; i < days; i++)
        {
            var day = first.AddDays(i);
            byDay.TryGetValue(day, out var total);
            list.Add(new DayTotal(day, total.Amount, total.Count));
        }

        return list;
    }

    public static List<WeekdayTotal> WeekdayTotals(IEnumerable<LedgerEntry> entries, DateTime month)
    {
        var totals = new long[7];
        var counts = new int[7];
        foreach (var entry in ForMonth(entries, month, LedgerKind.Expense))
        {
            var index = ((int)entry.LocalTime.DayOfWeek + 6) % 7; // Monday first.
            totals[index] += entry.Amount;
            counts[index]++;
        }

        return Enumerable.Range(0, 7)
            .Select(index => new WeekdayTotal((DayOfWeek)((index + 1) % 7), totals[index], counts[index]))
            .ToList();
    }

    public static List<MonthFlow> MonthSeries(IEnumerable<LedgerEntry> entries, DateTime endMonth, int count)
    {
        var end = new DateTime(endMonth.Year, endMonth.Month, 1);
        var start = end.AddMonths(-(count - 1));
        var window = Counted(entries)
            .Where(entry => entry.LocalTime >= start && entry.LocalTime < end.AddMonths(1))
            .ToList();

        var result = new List<MonthFlow>(count);
        for (var i = 0; i < count; i++)
        {
            var month = start.AddMonths(i);
            var monthEntries = window
                .Where(entry => entry.LocalTime.Year == month.Year && entry.LocalTime.Month == month.Month)
                .ToList();
            var income = monthEntries.Where(entry => entry.Kind == LedgerKind.Income).Sum(entry => entry.Amount);
            var expense = monthEntries.Where(entry => entry.Kind == LedgerKind.Expense).Sum(entry => entry.Amount);
            var incomeCount = monthEntries.Count(entry => entry.Kind == LedgerKind.Income);
            var expenseCount = monthEntries.Count(entry => entry.Kind == LedgerKind.Expense);
            result.Add(new MonthFlow(month, income, expense, incomeCount, expenseCount));
        }

        return result;
    }

    public static double MonthOverMonth(IEnumerable<LedgerEntry> entries, DateTime month)
    {
        var current = Total(ForMonth(entries, month), LedgerKind.Expense);
        var previous = Total(ForMonth(entries, month.AddMonths(-1)), LedgerKind.Expense);
        if (previous <= 0)
            return 0;
        return (double)(current - previous) / previous;
    }

    public static int DaysElapsed(DateTime month)
    {
        var now = DateTime.Now;
        if (now.Year == month.Year && now.Month == month.Month)
            return now.Day;
        if (now > month)
            return DateTime.DaysInMonth(month.Year, month.Month);
        return 0;
    }

    public static string FormatGil(long amount) => amount.ToString("N0");

    public static string FormatSigned(long amount, LedgerKind kind) =>
        $"{(kind == LedgerKind.Expense ? "−" : "+")}{amount:N0}";

    public static string FormatCompact(long amount)
    {
        var value = Math.Abs(amount);
        if (value >= 100_000_000)
            return $"{amount / 100_000_000d:0.##}亿";
        if (value >= 10_000)
            return $"{amount / 10_000d:0.##}万";
        return amount.ToString("N0");
    }
}
