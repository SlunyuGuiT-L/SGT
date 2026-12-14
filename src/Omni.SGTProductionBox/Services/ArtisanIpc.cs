using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;

namespace SGTProductionBox.Services;

/// <summary>
/// Artisan 的 IPC 封装。
/// 制作：Artisan.CraftItem(ushort recipeId, int quantity)
/// 状态：Artisan.IsBusy / IsListRunning / IsListPaused / GetEnduranceStatus
/// 注意：IPC 在 Artisan 没加载时会抛 <see cref="IpcError"/>，这里全部转成可读结果。
/// </summary>
public sealed class ArtisanIpc : IDisposable
{
    private const string InternalName = "Artisan";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICallGateSubscriber<ushort, int, object> craftItem;
    private readonly ICallGateSubscriber<bool> enduranceStatus;
    private readonly ICallGateSubscriber<bool> isBusy;
    private readonly ICallGateSubscriber<bool> isListRunning;
    private readonly ICallGateSubscriber<bool> isListPaused;
    private readonly ICallGateSubscriber<bool> getStopRequest;
    private readonly ICallGateSubscriber<bool, object> setStopRequest;

    public ArtisanIpc(IDalamudPluginInterface pluginInterface)
    {
        this.pluginInterface = pluginInterface;
        craftItem = pluginInterface.GetIpcSubscriber<ushort, int, object>("Artisan.CraftItem");
        enduranceStatus = pluginInterface.GetIpcSubscriber<bool>("Artisan.GetEnduranceStatus");
        isBusy = pluginInterface.GetIpcSubscriber<bool>("Artisan.IsBusy");
        isListRunning = pluginInterface.GetIpcSubscriber<bool>("Artisan.IsListRunning");
        isListPaused = pluginInterface.GetIpcSubscriber<bool>("Artisan.IsListPaused");
        getStopRequest = pluginInterface.GetIpcSubscriber<bool>("Artisan.GetStopRequest");
        setStopRequest = pluginInterface.GetIpcSubscriber<bool, object>("Artisan.SetStopRequest");
    }

    /// <summary>
    /// 插件是否已加载。看 Dalamud 的插件列表，比 IPC 探活更早、更准：
    /// Artisan 被禁用/卸载时插件仍在列表里，只是 IsLoaded = false。
    /// </summary>
    public bool IsLoaded
    {
        get
        {
            try
            {
                foreach (var plugin in pluginInterface.InstalledPlugins)
                {
                    if (string.Equals(plugin.InternalName, InternalName, StringComparison.OrdinalIgnoreCase))
                    {
                        return plugin.IsLoaded;
                    }
                }
            }
            catch
            {
                // 插件管理器还没就绪时忽略。
            }

            return false;
        }
    }

    /// <summary>Artisan 是否已安装并加载（IPC 探活，能确认对端真的在响应）。</summary>
    public bool IsInstalled
    {
        get
        {
            try
            {
                enduranceStatus.InvokeFunc();
                return true;
            }
            catch (IpcError)
            {
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Artisan 是否正在制作（兼容旧调用：耐久模式开着也算忙）。</summary>
    public bool IsCrafting()
    {
        try
        {
            return enduranceStatus.InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 总忙闲：耐久模式开 / 列表在跑 / 任务队列非空 / 不在 Idle 状态。
    /// 注意：耐久模式开着时它恒为 true，判定"卡住"要配合背包增量。
    /// </summary>
    public bool IsBusy()
    {
        try
        {
            return isBusy.InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>制作列表是否在运行。</summary>
    public bool IsListRunning()
    {
        try
        {
            return isListRunning.InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>制作列表是否暂停。</summary>
    public bool IsListPaused()
    {
        try
        {
            return isListPaused.InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>外部停止请求状态（true = 已请求停止）。</summary>
    public bool GetStopRequest()
    {
        try
        {
            return getStopRequest.InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>请求 Artisan 停止（true）或继续（false）。</summary>
    public bool TrySetStopRequest(bool stop, out string error)
    {
        try
        {
            setStopRequest.InvokeAction(stop);
            error = string.Empty;
            return true;
        }
        catch (Exception e)
        {
            error = "Artisan 停止接口不可用：" + e.Message;
            return false;
        }
    }

    /// <summary>让 Artisan 按配方制作指定次数。</summary>
    public bool TryCraft(uint recipeId, int amount, out string error)
    {
        if (amount <= 0)
        {
            error = "数量必须大于 0。";
            return false;
        }

        try
        {
            craftItem.InvokeAction((ushort)recipeId, amount);
            error = string.Empty;
            return true;
        }
        catch (IpcError e)
        {
            error = "Artisan 未安装或接口不可用（需要安装并启用 Artisan）。" + e.Message;
            return false;
        }
        catch (Exception e)
        {
            error = "Artisan 制作调用失败：" + e.Message;
            return false;
        }
    }

    public void Dispose()
    {
    }
}
