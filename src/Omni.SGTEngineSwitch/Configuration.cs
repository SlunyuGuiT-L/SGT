using Dalamud.Configuration;
using System;
using System.IO;
using System.Text.Json;

namespace DpsOutputSwitcher;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public int SelectedEngine { get; set; } = 0;
    public bool ShowDetails { get; set; }
    public float PosX { get; set; } = 40;
    public float PosY { get; set; } = 80;

    private static string ConfigDirectory =>
        Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "SGTEngineSwitch");

    public static Configuration Load()
    {
        try
        {
            var path = Path.Combine(ConfigDirectory, "config.json");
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
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(
                Path.Combine(ConfigDirectory, "config.json"),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }
}
