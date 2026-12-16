using System.Reflection;
using Dalamud.Plugin;
using Newtonsoft.Json;

namespace AE3AutoLoader;

/// <summary>
/// 在 Omni 模块里托管 AE3 时，替 AE3 把配置读写落到独立文件 AEAssistV3.json；
/// 其它 IDalamudPluginInterface 成员全部转发给宿主（OmniToolbox）的接口。
/// </summary>
public class Ae3PluginInterfaceProxy : DispatchProxy
{
    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
        TypeNameHandling = TypeNameHandling.Objects,
    };

    public IDalamudPluginInterface Target { get; set; } = null!;

    public Type ConfigType { get; set; } = null!;

    public string ConfigFilePath { get; set; } = null!;

    public string ConfigDirectoryPath { get; set; } = null!;

    public Assembly Ae3Assembly { get; set; } = null!;

    public string Ae3AssemblyLocation { get; set; } = null!;

    private object? _config;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            return null;
        }

        switch (targetMethod.Name)
        {
            case "GetPluginConfig":
                if (_config is null && File.Exists(ConfigFilePath))
                {
                    try
                    {
                        _config = JsonConvert.DeserializeObject(File.ReadAllText(ConfigFilePath), ConfigType);
                    }
                    catch
                    {
                        // 旧配置损坏时退回全新配置，不阻断 AE3 启动。
                    }
                }

                return _config ??= Activator.CreateInstance(ConfigType, nonPublic: true);

            case "SavePluginConfig":
                if (args is { Length: > 0 } && args[0] is not null)
                {
                    _config = args[0];
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(ConfigFilePath)!);
                        File.WriteAllText(
                            ConfigFilePath,
                            JsonConvert.SerializeObject(args[0], Formatting.Indented, SerializerSettings));
                    }
                    catch
                    {
                        // 配置保存失败不阻断 AE3 运行。
                    }
                }

                return null;

            case "GetPluginConfigDirectory":
                return ConfigDirectoryPath;

            case "GetPluginLocDirectory":
                return Path.Combine(ConfigDirectoryPath, "loc");

            case "get_ConfigDirectory":
                return new DirectoryInfo(ConfigDirectoryPath);

            case "get_ConfigFile":
                return new FileInfo(ConfigFilePath);

            case "get_InternalName":
                return "AEAssistV3";

            case "get_Assembly":
                return Ae3Assembly;

            case "get_AssemblyLocation":
                return new FileInfo(Ae3AssemblyLocation);
        }

        return targetMethod.Invoke(Target, args);
    }
}
