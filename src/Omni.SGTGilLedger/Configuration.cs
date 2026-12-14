using Dalamud.Configuration;
using System.IO;
using System.Text.Json;

namespace GilLedger;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

    public bool TrackAutomatically { get; set; } = true;
    public bool Paused { get; set; }
    public bool TrackIncome { get; set; } = true;
    public bool NotifyInChat { get; set; } = true;
    public bool ShowDtr { get; set; } = true;
    public bool OpenOnStartup { get; set; } = true;
    public bool ShowFloatingWindow { get; set; } = true;
    public bool FloatingCollapsed { get; set; }
    public int PollIntervalMs { get; set; } = 400;
    public long MonthlyBudget { get; set; }

    public static Configuration Load()
    {
        try
        {
            var path = Path.Combine(Plugin.DataDirectory, "config.json");
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Configuration>(File.ReadAllText(path)) ?? new Configuration();
        }
        catch
        {
        }

        return new Configuration();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Plugin.DataDirectory);
            File.WriteAllText(
                Path.Combine(Plugin.DataDirectory, "config.json"),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }
}
