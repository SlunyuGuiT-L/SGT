using System.Reflection;
using System.Runtime.Loader;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AE3AutoLoader;

/// <summary>
/// 替换 AEAssistLoader7.5：启动时自动加载 AE3 主程序集，登录角色后自动用已保存卡密走真实验证服务器。
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static IPluginLog Log { get; private set; } = null!;

    [PluginService]
    internal static IFramework Framework { get; private set; } = null!;

    [PluginService]
    internal static IClientState ClientState { get; private set; } = null!;

    [PluginService]
    internal static IObjectTable ObjectTable { get; private set; } = null!;

    private const string DefaultPluginDirectory = @"D:\D01\03\AEAssistCNVersion\AEAssist";
    private const string PluginDirectoryEnvironmentVariable = "AEASSIST3_DIR";

    // AE3 里所有相关成员都是 internal；反射需要把 NonPublic 带上。
    private const BindingFlags AllMembers =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private AssemblyLoadContext? _loadContext;
    private IDisposable? _ae3Plugin;
    private IDalamudPluginInterface? _ae3Interface;

    private Type? _verifyType;
    private Type? _networkType;
    private MethodInfo? _resolveMethod;
    private object? _verifyService;
    private object? _examService;

    private bool _autoVerifyRequested;
    private bool _examUnlocked;
    private bool _autoVerifyErrorLogged;

    public Plugin()
    {
        string pluginDirectory = ResolvePluginDirectory();
        try
        {
            _loadContext = new AE3LoadContext(pluginDirectory);
            Assembly assembly = LoadMainAssembly(_loadContext, pluginDirectory);

            Type entryType = assembly.GetType("AEAssist.Plugin", throwOnError: true)!;
            IDalamudPluginInterface ae3Interface = CreateAe3Interface(assembly, pluginDirectory);
            _ae3Interface = ae3Interface;
            object? instance = Activator.CreateInstance(
                entryType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: new object?[] { pluginDirectory, _loadContext, ae3Interface, Log },
                culture: null);

            _ae3Plugin = instance as IDisposable
                ?? throw new InvalidOperationException("AEAssist.Plugin did not implement IDisposable.");

            Log.Information("[AE3Auto] AEAssist V3 loaded from {Directory}", pluginDirectory);

            try
            {
                PrepareVerification(assembly);
                Framework.Update += OnFrameworkUpdate;
                Log.Information("[AE3Auto] auto verification armed; waiting for a logged-in character.");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[AE3Auto] could not prepare auto verification; manual verification is still available.");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[AE3Auto] failed to load AEAssist V3 from {Directory}", pluginDirectory);
            Dispose();
        }
    }

    private static string ResolvePluginDirectory()
    {
        string? fromEnvironment = Environment.GetEnvironmentVariable(PluginDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment) &&
            File.Exists(Path.Combine(fromEnvironment, "AEAssist.dll")))
        {
            return fromEnvironment;
        }

        return DefaultPluginDirectory;
    }

    /// <summary>
    /// 作为普通 Dalamud 插件运行时直接用 AEAssistV3 的接口；
    /// 被 Omni 模块通过 LegacyPluginHost 托管时，调用方接口属于 OmniToolbox，
    /// 需要换成代理，避免 AE3 把配置写进 OmniToolbox 的配置文件。
    /// </summary>
    private static IDalamudPluginInterface CreateAe3Interface(Assembly assembly, string pluginDirectory)
    {
        if (string.Equals(PluginInterface.InternalName, "AEAssistV3", StringComparison.OrdinalIgnoreCase))
        {
            return PluginInterface;
        }

        Type configType = assembly.GetType("AEAssist.PluginConfig", throwOnError: true)!;
        string configBaseDirectory = Path.GetDirectoryName(PluginInterface.ConfigFile.FullName)
                                     ?? throw new InvalidOperationException("Cannot resolve the config directory.");

        IDalamudPluginInterface proxyInterface =
            DispatchProxy.Create<IDalamudPluginInterface, Ae3PluginInterfaceProxy>();
        var proxy = (Ae3PluginInterfaceProxy)(object)proxyInterface;
        proxy.Target = PluginInterface;
        proxy.ConfigType = configType;
        proxy.ConfigFilePath = Path.Combine(configBaseDirectory, "AEAssistV3.json");
        proxy.ConfigDirectoryPath = Path.Combine(configBaseDirectory, "AEAssistV3");
        proxy.Ae3Assembly = assembly;
        proxy.Ae3AssemblyLocation = Path.Combine(pluginDirectory, "AEAssist.dll");
        return proxyInterface;
    }

    private static Assembly LoadMainAssembly(AssemblyLoadContext loadContext, string pluginDirectory)
    {
        string assemblyPath = Path.Combine(pluginDirectory, "AEAssist.dll");
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException("AEAssist.dll not found.", assemblyPath);
        }

        using FileStream assembly = File.Open(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        string symbolsPath = Path.ChangeExtension(assemblyPath, ".pdb");
        if (File.Exists(symbolsPath))
        {
            using FileStream symbols = File.Open(symbolsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return loadContext.LoadFromStream(assembly, symbols);
        }

        return loadContext.LoadFromStream(assembly);
    }

    /// <summary>
    /// 解析 AE3 的验证服务与评测服务，供后续真实验证调用；这里不改任何验证状态。
    /// </summary>
    private void PrepareVerification(Assembly assembly)
    {
        _verifyType = FindType(
            assembly,
            "AEAssist.Verify",
            type => GetProperty(type, "Verified") is not null && GetField(type, "ActiveKey") is not null);
        Type examType = FindType(
            assembly,
            "AEAssist.Verify",
            type => GetField(type, "ExamCompleted") is not null);

        Type scopeHelperType = assembly.GetType("AEAssist.ScopeHelper", throwOnError: true)!;
        _resolveMethod = scopeHelperType.GetMethod(
                            "Resolve",
                            BindingFlags.Public | BindingFlags.Static,
                            binder: null,
                            types: new[] { typeof(Type) },
                            modifiers: null)
                        ?? throw new MissingMethodException(scopeHelperType.FullName, "Resolve(Type)");

        _verifyService = _resolveMethod.Invoke(null, new object[] { _verifyType })
                         ?? throw new InvalidOperationException("Could not resolve AE3 verify service.");
        _examService = _resolveMethod.Invoke(null, new object[] { examType })
                       ?? throw new InvalidOperationException("Could not resolve AE3 exam service.");

        // 旧版/新版验证入口命名不同时，退回到直接启动验证网络服务（见 InvokeVerification）。
        _networkType = TryFindType(
            assembly,
            "AEAssist.Module.Network",
            type => GetProperty(type, "IsConnected") is not null &&
                    type.GetMethod("Start", AllMembers, binder: null, types: Type.EmptyTypes, modifiers: null) is not null);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            if (_verifyService is null || _verifyType is null)
            {
                return;
            }

            if (GetProperty(_verifyType, "Verified")?.GetValue(_verifyService) is true)
            {
                if (!_examUnlocked)
                {
                    _examUnlocked = true;
                    if (_examService is not null && GetField(_examService.GetType(), "ExamCompleted") is not null)
                    {
                        // 真实验证已经通过；保留“直接进程序”的行为，不让 3 天后的评测题再拦一次。
                        SetMember(_examService, "ExamCompleted", true);
                    }

                    Log.Information("[AE3Auto] server verification succeeded; AE3 is verified and connected.");
                    Framework.Update -= OnFrameworkUpdate;
                }

                return;
            }

            if (_autoVerifyRequested)
            {
                return;
            }

            if (!ClientState.IsLoggedIn || ObjectTable.LocalPlayer is null)
            {
                return;
            }

            string activeKey = GetField(_verifyType, "ActiveKey")?.GetValue(_verifyService) as string
                               ?? string.Empty;
            if (string.IsNullOrWhiteSpace(activeKey))
            {
                _autoVerifyRequested = true;
                Log.Warning("[AE3Auto] no saved AEAssist key; manual verification required.");
                return;
            }

            InvokeVerification(activeKey);
            _autoVerifyRequested = true;
            Log.Information("[AE3Auto] auto verification requested with the saved key.");
        }
        catch (Exception ex)
        {
            if (!_autoVerifyErrorLogged)
            {
                _autoVerifyErrorLogged = true;
                Log.Error(ex, "[AE3Auto] auto verification failed; manual verification is still available.");
            }
        }
    }

    private void InvokeVerification(string activeKey)
    {
        if (_verifyService is null || _verifyType is null)
        {
            throw new InvalidOperationException("Verify service is not ready.");
        }

        // 版本 3.0.x：验证页按钮点击后调用的方法；先按名字找，找不到再走网络服务的 Start()。
        MethodInfo? startVerify =
            _verifyType.GetMethod("vtVgvUWjP6", AllMembers, binder: null, types: Type.EmptyTypes, modifiers: null) ??
            _verifyType.GetMethod("BXnds5nGZb", AllMembers, binder: null, types: Type.EmptyTypes, modifiers: null);

        if (startVerify is not null)
        {
            SetMember(_verifyService, "ActiveKey", activeKey);
            startVerify.Invoke(_verifyService, null);
            return;
        }

        if (_networkType is null || _resolveMethod is null)
        {
            throw new MissingMethodException(_verifyType.FullName, "start verification");
        }

        SetMember(_verifyService, "ActiveKey", activeKey);
        TrySetMember(_verifyService, "Requesting", true);
        object networkService = _resolveMethod.Invoke(null, new object[] { _networkType })
                               ?? throw new InvalidOperationException("Could not resolve AE3 network service.");
        MethodInfo start = _networkType.GetMethod(
                               "Start",
                               AllMembers,
                               binder: null,
                               types: Type.EmptyTypes,
                               modifiers: null)
                           ?? throw new MissingMethodException(_networkType.FullName, "Start");
        start.Invoke(networkService, null);
    }

    private static Type FindType(Assembly assembly, string ns, Func<Type, bool> predicate)
    {
        return TryFindType(assembly, ns, predicate)
               ?? throw new TypeLoadException($"AE3 type not found in namespace {ns}.");
    }

    private static Type? TryFindType(Assembly assembly, string ns, Func<Type, bool> predicate)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(type => type is not null).Cast<Type>().ToArray();
        }

        return types.FirstOrDefault(type => type.Namespace == ns && predicate(type));
    }

    private static PropertyInfo? GetProperty(Type type, string name) =>
        type.GetProperty(name, AllMembers);

    private static FieldInfo? GetField(Type type, string name) =>
        type.GetField(name, AllMembers);

    private static void SetMember(object target, string name, object? value)
    {
        if (!TrySetMember(target, name, value))
        {
            throw new MissingMemberException(target.GetType().FullName, name);
        }
    }

    private static bool TrySetMember(object target, string name, object? value)
    {
        Type type = target.GetType();

        PropertyInfo? property = type.GetProperty(name, AllMembers);
        if (property?.SetMethod is not null)
        {
            property.SetValue(target, value);
            return true;
        }

        FieldInfo? field = type.GetField(name, AllMembers);
        if (field is not null)
        {
            field.SetValue(target, value);
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        try
        {
            Framework.Update -= OnFrameworkUpdate;
        }
        catch
        {
            // Framework 在异常构造路径里可能尚未注入。
        }

        try
        {
            _ae3Plugin?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[AE3Auto] error while disposing AEAssist V3.");
        }
        finally
        {
            _ae3Plugin = null;
            _ae3Interface = null;

            AssemblyLoadContext? loadContext = _loadContext;
            _loadContext = null;
            if (loadContext is not null)
            {
                loadContext.Unload();
            }
        }
    }
}
