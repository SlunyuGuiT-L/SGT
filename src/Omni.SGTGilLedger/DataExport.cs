using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace GilLedger;

public static class DataExport
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public static string ExportCsv(string directory, LedgerDocument document)
    {
        var exportDirectory = Path.Combine(directory, "exports");
        Directory.CreateDirectory(exportDirectory);
        var path = Path.Combine(exportDirectory, $"金币账簿-{NowStamp()}.csv");

        var builder = new StringBuilder();
        builder.AppendLine("时间,类型,分类,金额,备注,地点,场景,来源,计入统计,结算后余额");
        foreach (var entry in document.Entries.OrderBy(entry => entry.TimeUtc))
        {
            var values = new[]
            {
                entry.LocalTime.ToString("yyyy-MM-dd HH:mm:ss"),
                entry.Kind == LedgerKind.Expense ? "支出" : "收入",
                entry.Category.Name,
                entry.Amount.ToString(),
                entry.Note,
                entry.Territory,
                entry.Context,
                entry.IsAuto ? "自动记录" : "手动补记",
                entry.Excluded ? "否" : "是",
                entry.BalanceAfter.ToString(),
            };
            builder.AppendLine(string.Join(',', values.Select(EscapeCsv)));
        }

        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(true));
        return path;
    }

    public static string ExportJson(string directory, LedgerDocument document)
    {
        var exportDirectory = Path.Combine(directory, "exports");
        Directory.CreateDirectory(exportDirectory);
        var path = Path.Combine(exportDirectory, $"金币账簿-备份-{NowStamp()}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(document, JsonOptions), new UTF8Encoding(false));
        return path;
    }

    public static void OpenFolder(string directory)
    {
        Directory.CreateDirectory(directory);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{directory}\"",
            UseShellExecute = true,
        });
    }

    private static string EscapeCsv(string value)
    {
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\n') && !value.Contains('\r'))
            return value;
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static string NowStamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");
}
