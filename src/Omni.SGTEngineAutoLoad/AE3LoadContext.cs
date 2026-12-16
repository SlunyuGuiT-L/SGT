using System.Reflection;
using System.Runtime.Loader;

namespace AE3AutoLoader;

/// <summary>
/// 给 AEAssist V3 的独立可回收程序集上下文：共享 Dalamud 程序集走宿主，其余从 AE3 目录解析。
/// </summary>
internal sealed class AE3LoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly AssemblyLoadContext _host;

    public AE3LoadContext(string pluginDirectory)
        : base("AEAssistV3Auto", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(Path.Combine(pluginDirectory, "AEAssist.deps.json"));
        _host = GetLoadContext(Assembly.GetExecutingAssembly()) ?? Default;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        try
        {
            // Dalamud / Lumina / FFXIVClientStructs 等宿主共享程序集交给宿主上下文解析。
            return _host.LoadFromAssemblyName(assemblyName);
        }
        catch
        {
            // 宿主里没有的（ECommons、Autofac、AE3 自身依赖）回落到 AE3 目录。
        }

        string? path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        using FileStream assembly = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        string symbolsPath = Path.ChangeExtension(path, ".pdb");
        if (File.Exists(symbolsPath))
        {
            using FileStream symbols = File.Open(symbolsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return LoadFromStream(assembly, symbols);
        }

        return LoadFromStream(assembly);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? nint.Zero : LoadUnmanagedDllFromPath(path);
    }
}
