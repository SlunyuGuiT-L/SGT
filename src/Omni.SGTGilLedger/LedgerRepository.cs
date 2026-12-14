using System.Text.Json;
using Dalamud.Plugin.Services;

namespace GilLedger;

public sealed class LedgerRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string dataDirectory;
    private readonly IPluginLog log;
    private DateTime nextSaveAt = DateTime.MinValue;
    private bool dirty;
    private bool errorReported;

    public LedgerRepository(string pluginConfigDirectory, IPluginLog log)
    {
        this.log = log;
        dataDirectory = Path.Combine(pluginConfigDirectory, "ledgers");
        Directory.CreateDirectory(dataDirectory);
    }

    public LedgerDocument Document { get; private set; } = new();
    public string DataDirectory => dataDirectory;
    public string? LastError { get; private set; }
    public string CurrentPath { get; private set; } = string.Empty;

    public void Load(ulong contentId, string characterName, string worldName)
    {
        Flush();
        Document = new LedgerDocument
        {
            ContentId = contentId,
            CharacterName = characterName,
            WorldName = worldName,
        };
        dirty = false;
        LastError = null;
        errorReported = false;
        CurrentPath = contentId == 0
            ? string.Empty
            : Path.Combine(dataDirectory, $"ledger-{contentId}.json");

        if (contentId == 0 || !File.Exists(CurrentPath))
            return;

        try
        {
            var json = File.ReadAllText(CurrentPath);
            var loaded = JsonSerializer.Deserialize<LedgerDocument>(json, JsonOptions);
            if (loaded is null)
                throw new InvalidDataException("账簿文件为空。");

            loaded.Version = Math.Max(1, loaded.Version);
            loaded.ContentId = contentId;
            loaded.CharacterName = string.IsNullOrWhiteSpace(loaded.CharacterName) ? characterName : loaded.CharacterName;
            loaded.WorldName = string.IsNullOrWhiteSpace(loaded.WorldName) ? worldName : loaded.WorldName;
            loaded.Entries ??= [];
            loaded.Entries = loaded.Entries
                .Where(entry => entry is not null)
                .OrderBy(entry => entry.TimeUtc)
                .ToList();

            foreach (var entry in loaded.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.CategoryId))
                    entry.CategoryId = entry.Kind == LedgerKind.Expense ? "other" : "other-income";
            }

            Document = loaded;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            log.Error(ex, "[GilLedger] 无法读取账簿文件 {Path}", CurrentPath);
            TryBackupCorruptFile();
            Document = new LedgerDocument
            {
                ContentId = contentId,
                CharacterName = characterName,
                WorldName = worldName,
            };
        }
    }

    public void Add(LedgerEntry entry)
    {
        Document.Entries.Add(entry);
        MarkDirty();
    }

    public bool Remove(Guid id)
    {
        var index = Document.Entries.FindIndex(entry => entry.Id == id);
        if (index < 0)
            return false;

        Document.Entries.RemoveAt(index);
        MarkDirty();
        return true;
    }

    public void Clear()
    {
        Document.Entries.Clear();
        MarkDirty();
    }

    public void SetStartingGil(long gil)
    {
        Document.StartingGil = gil;
        MarkDirty();
    }

    public void MarkDirty()
    {
        dirty = true;
        nextSaveAt = DateTime.UtcNow.AddMilliseconds(350);
    }

    public void Tick()
    {
        if (dirty && DateTime.UtcNow >= nextSaveAt)
            Flush();
    }

    public void Flush()
    {
        if (!dirty || string.IsNullOrEmpty(CurrentPath))
            return;

        try
        {
            Directory.CreateDirectory(dataDirectory);
            var temp = CurrentPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Document, JsonOptions));
            File.Move(temp, CurrentPath, true);
            dirty = false;
            LastError = null;
            errorReported = false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (!errorReported)
            {
                errorReported = true;
                log.Error(ex, "[GilLedger] 无法保存账簿文件 {Path}", CurrentPath);
            }
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(CurrentPath))
                return;

            var backup = $"{CurrentPath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(CurrentPath, backup, true);
            log.Warning("[GilLedger] 损坏的账簿已备份到 {Path}", backup);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[GilLedger] 备份损坏账簿失败");
        }
    }
}
