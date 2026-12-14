using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using SGTProductionBox.Crafting;

namespace SGTProductionBox.Services;

/// <summary>制作栏里一项任务的状态。</summary>
public enum SupervisorJobState
{
    /// <summary>排队中，还没交给 Artisan。</summary>
    Pending,

    /// <summary>已提交，Artisan 正在做。</summary>
    Running,

    /// <summary>检测到中途停止，等待重投。</summary>
    Retrying,

    /// <summary>做完了（背包数量到位）。</summary>
    Done,

    /// <summary>重试次数用完，放弃了。</summary>
    Failed,
}

/// <summary>制作栏里的一项：做哪个配方、要做多少个、做到哪了。</summary>
public sealed class SupervisorJob
{
    public uint ItemId { get; init; }
    public uint RecipeId { get; init; }
    public string Name { get; init; } = string.Empty;
    public ushort Icon { get; init; }

    /// <summary>要做的物品数量（已扣掉背包现有）。</summary>
    public int Need { get; set; }

    /// <summary>这张配方一次产出几个。</summary>
    public int OutputPerCraft { get; init; } = 1;

    /// <summary>已经做出来的数量（按背包增量算）。</summary>
    public int Done { get; set; }

    /// <summary>重投次数。</summary>
    public int Retries { get; set; }

    public SupervisorJobState State { get; set; } = SupervisorJobState.Pending;

    /// <summary>开工时背包里该物品的数量，用来算增量。</summary>
    public int Baseline { get; set; }

    /// <summary>最近一次看到进度变化的时刻。</summary>
    public DateTime LastProgressAt { get; set; }

    /// <summary>下次允许重投的时刻。</summary>
    public DateTime RetryAt { get; set; }

    public int Remaining => Math.Max(0, Need - Done);

    /// <summary>还需要制作几次（按每次产出换算）。</summary>
    public int RemainingCrafts => Remaining == 0
        ? 0
        : (int)Math.Ceiling(Remaining / (double)Math.Max(1, OutputPerCraft));
}

/// <summary>
/// Artisan 制作监督器：
/// 把当前清单展开成一串制作任务，按"从深到浅"依次交给 Artisan；
/// 制作过程中每秒读一次 Artisan 状态（IsBusy / 列表状态）和背包增量，
/// 发现"没在做、但活没干完"就等一会儿再重投，直到做完或重试次数用完。
/// </summary>
public sealed class ArtisanSupervisor
{
    private enum RunState
    {
        Idle,
        Running,
        Done,
        Failed,
    }

    private readonly CraftData craftData;
    private readonly InventoryService inventory;
    private readonly ArtisanIpc artisan;
    private readonly IChatGui chat;
    private readonly PushService push;
    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly Func<CraftList?> activeList;
    private readonly Func<bool> automationRunning;

    private readonly List<SupervisorJob> jobs = new();

    private RunState state = RunState.Idle;
    private SupervisorJob? current;
    private DateTime nextTick = DateTime.MinValue;
    private DateTime nextHealthCheck = DateTime.MinValue;
    private string lastHealthMessage = string.Empty;
    private bool lastArtisanBusy;

    public ArtisanSupervisor(
        CraftData craftData,
        InventoryService inventory,
        ArtisanIpc artisan,
        IChatGui chat,
        PushService push,
        Configuration config,
        IPluginLog log,
        Func<CraftList?> activeList,
        Func<bool> automationRunning)
    {
        this.craftData = craftData;
        this.inventory = inventory;
        this.artisan = artisan;
        this.chat = chat;
        this.push = push;
        this.config = config;
        this.log = log;
        this.activeList = activeList;
        this.automationRunning = automationRunning;
    }

    public bool Running => state == RunState.Running;

    public string Status { get; private set; } = "未开始";

    /// <summary>最近一次健康检查的结论（插件是否还在运行）。</summary>
    public bool ArtisanHealthy { get; private set; }

    public DateTime LastHealthCheck { get; private set; }

    public IReadOnlyList<SupervisorJob> Jobs => jobs;

    public SupervisorJob? Current => current;

    public int TotalNeed => jobs.Sum(job => job.Need);

    public int TotalDone => jobs.Sum(job => job.Done);

    public int FinishedJobs => jobs.Count(job => job.State == SupervisorJobState.Done);

    /// <summary>
    /// 按当前清单生成制作任务并开始监督。
    /// 只统计"有配方且确实缺料"的节点，材料按背包现有数量抵扣。
    /// </summary>
    public bool Start(CraftList list, out string error) => StartJobs(BuildPreview(list), out error);

    /// <summary>只生成任务、不开始（制作栏里先预览、改数量用）。</summary>
    public List<SupervisorJob> BuildPreview(CraftList list)
    {
        inventory.Refresh();
        return BuildJobs(list);
    }

    /// <summary>用现成的任务开始监督（制作栏里已经改好数量时走这里）。</summary>
    public bool StartJobs(IReadOnlyList<SupervisorJob> prepared, out string error)
    {
        Stop(silent: true);

        if (!artisan.IsLoaded)
        {
            error = "Artisan 没有加载（插件列表里 IsLoaded = false），先启用它。";
            chat.PrintError("[SGT] " + error);
            return false;
        }

        if (!artisan.IsInstalled)
        {
            error = "Artisan 没响应（IPC 探活失败）。";
            chat.PrintError("[SGT] " + error);
            return false;
        }

        if (prepared.Count == 0)
        {
            error = "没有可制作的任务（清单是空的，或者背包已经够了）。";
            chat.PrintError("[SGT] " + error);
            return false;
        }

        jobs.Clear();
        jobs.AddRange(prepared);
        current = null;
        state = RunState.Running;
        Status = $"已开始：{jobs.Count} 项任务，共 {TotalNeed} 个物品";
        nextTick = DateTime.MinValue;
        nextHealthCheck = DateTime.UtcNow.AddMinutes(HealthMinutes);
        ArtisanHealthy = true;
        LastHealthCheck = DateTime.UtcNow;

        chat.Print($"[SGT] 制作监督开始：{jobs.Count} 项，共 {TotalNeed} 个。");
        error = string.Empty;
        return true;
    }

    public void Stop(bool silent = false)
    {
        var wasRunning = state == RunState.Running;
        state = RunState.Idle;
        current = null;
        Status = "已停止";
        if (wasRunning && !silent)
        {
            chat.Print("[SGT] 制作监督已停止。");
        }
    }

    /// <summary>重投当前项（界面上手动点"立即重投"用）。</summary>
    public void ForceRetry()
    {
        if (!Running || current is null)
        {
            return;
        }

        current.State = SupervisorJobState.Retrying;
        current.RetryAt = DateTime.UtcNow;
        Status = $"{current.Name}：手动重投";
    }

    /// <summary>手动提交某一项（界面上点「制作」用）。</summary>
    public void ManualSubmit(SupervisorJob job)
    {
        if (!Running)
        {
            chat.PrintError("[SGT] 先点「按当前清单生成任务并开始」。");
            return;
        }

        if (job.State is SupervisorJobState.Done or SupervisorJobState.Failed)
        {
            return;
        }

        current = job;
        Submit(job, DateTime.UtcNow);
    }

    /// <summary>跳过当前项。</summary>
    public void SkipCurrent()
    {
        if (!Running || current is null)
        {
            return;
        }

        current.State = SupervisorJobState.Failed;
        chat.Print($"[SGT] 跳过：{current.Name}");
        current = null;
    }

    public void Tick()
    {
        var now = DateTime.UtcNow;
        if (now < nextTick)
        {
            return;
        }

        nextTick = now.AddSeconds(1);
        inventory.RefreshIfDue();

        // 健康检查独立于制作：没在制作的时候也要确认 Artisan 还活着。
        if (now >= nextHealthCheck)
        {
            nextHealthCheck = now.AddMinutes(HealthMinutes);
            HealthCheck();
        }

        // 自动监督：Artisan 从"空闲"变成"在制作"时，按当前清单自动接手。
        var busy = artisan.IsBusy() || artisan.IsListRunning() || artisan.IsCrafting();
        if (config.SupervisorAutoStart
            && !lastArtisanBusy
            && busy
            && !automationRunning()
            && state is RunState.Idle or RunState.Done)
        {
            TryAutoStart();
        }

        lastArtisanBusy = busy;

        if (state != RunState.Running)
        {
            return;
        }

        if (!artisan.IsInstalled)
        {
            Fail("Artisan 停止响应了（被禁用、卸载或游戏正在加载）。");
            return;
        }

        if (current is null)
        {
            var next = jobs.FirstOrDefault(job => job.State == SupervisorJobState.Pending);
            if (next is null)
            {
                Complete();
                return;
            }

            // 别人（或手动）还在制作时先不插队，等 Artisan 空闲再提交第一项。
            if (artisan.IsBusy() || artisan.IsListRunning())
            {
                Status = "等 Artisan 空闲后开始下一项…";
                return;
            }

            current = next;
            Submit(current, now);
            return;
        }

        UpdateProgress(current, now);
        if (current.State == SupervisorJobState.Done)
        {
            current = null;
            return;
        }

        if (current.State == SupervisorJobState.Retrying)
        {
            if (now >= current.RetryAt)
            {
                current.Retries++;
                Submit(current, now);
            }

            return;
        }

        CheckStall(current, now);
    }

    /// <summary>检测到开始制作时，按当前清单自动接手。</summary>
    private void TryAutoStart()
    {
        var list = activeList();
        if (list is null || list.Entries.Count == 0)
        {
            return;
        }

        var prepared = BuildPreview(list);
        if (prepared.Count == 0)
        {
            return;
        }

        if (StartJobs(prepared, out _))
        {
            chat.Print($"[SGT] 检测到开始制作，已自动开始监督（{prepared.Count} 项）。");
        }
    }

    /// <summary>Artisan 没在干活、背包也不涨，超过阈值就判定为"中途停了"。</summary>
    private void CheckStall(SupervisorJob job, DateTime now)
    {
        var stalledFor = now - job.LastProgressAt;
        var stallWindow = TimeSpan.FromSeconds(StallSeconds);
        if (stalledFor < stallWindow)
        {
            return;
        }

        // 耐久模式开着时 IsBusy 恒为 true，所以再加一条兜底：长时间没有任何进度也认为停了。
        var idle = !artisan.IsBusy();
        if (!idle && stalledFor < stallWindow + stallWindow + stallWindow)
        {
            Status = $"{job.Name}：还在忙，继续等";
            return;
        }

        if (job.Retries >= MaxRetries)
        {
            job.State = SupervisorJobState.Failed;
            Fail($"{job.Name} 连续 {MaxRetries} 次中途停止，放弃（检查材料/背包/技能）。");
            return;
        }

        job.State = SupervisorJobState.Retrying;
        job.RetryAt = now.AddSeconds(RetryDelaySeconds);
        Status = $"{job.Name} 似乎停止了，{RetryDelaySeconds} 秒后重投（第 {job.Retries + 1} 次）";
        chat.Print($"[SGT] 检测到「{job.Name}」中途停止，{RetryDelaySeconds} 秒后重投。");
    }

    private void Submit(SupervisorJob job, DateTime now)
    {
        var crafts = job.RemainingCrafts;
        if (crafts <= 0)
        {
            job.State = SupervisorJobState.Done;
            return;
        }

        if (!artisan.TryCraft(job.RecipeId, crafts, out var error))
        {
            job.State = SupervisorJobState.Failed;
            Fail(error);
            return;
        }

        job.Baseline = inventory.Count(job.ItemId) - job.Done;
        job.LastProgressAt = now;
        job.State = SupervisorJobState.Running;
        if (job.Retries > 0)
        {
            log.Information($"[SGT] 重投 {job.Name} ×{job.Remaining}（第 {job.Retries} 次重试）");
        }

        Status = $"制作中：{job.Name}，还需 {job.RemainingCrafts} 次（剩 {job.Remaining} 个）";
    }

    private void UpdateProgress(SupervisorJob job, DateTime now)
    {
        var have = inventory.Count(job.ItemId) - job.Baseline;
        var done = Math.Clamp(have, 0, job.Need);
        if (done <= job.Done)
        {
            return;
        }

        job.Done = done;
        job.LastProgressAt = now;

        if (job.Done >= job.Need)
        {
            job.State = SupervisorJobState.Done;
            Status = $"完成：{job.Name} ×{job.Need}";
            chat.Print($"[SGT] 已完成：{job.Name} ×{job.Need}（{FinishedJobs}/{jobs.Count}）");
            return;
        }

        Status = $"制作中：{job.Name}，{job.Done}/{job.Need}";
    }

    private void Complete()
    {
        var failed = jobs.Count(job => job.State == SupervisorJobState.Failed);
        state = RunState.Done;
        Status = failed == 0
            ? $"全部完成：{jobs.Count} 项，共 {TotalNeed} 个"
            : $"完成：{jobs.Count - failed} 项成功，{failed} 项失败/跳过";

        chat.Print($"[SGT] 制作监督结束：{Status}");
        if (config.PushOnDone)
        {
            push.Notify(
                (PushProvider)config.PushProvider,
                config.PushToken,
                failed == 0 ? "SGT 制作完成" : "SGT 制作部分完成",
                Status);
        }
    }

    private void Fail(string reason)
    {
        state = RunState.Failed;
        Status = "失败：" + reason;
        chat.PrintError("[SGT] 制作监督失败：" + reason);
        if (config.PushOnError)
        {
            push.Notify(
                (PushProvider)config.PushProvider,
                config.PushToken,
                "SGT 制作监督失败",
                reason);
        }
    }

    /// <summary>每隔 N 分钟确认一次 Artisan 插件还活着。</summary>
    private void HealthCheck()
    {
        LastHealthCheck = DateTime.UtcNow;
        var loaded = artisan.IsLoaded;
        ArtisanHealthy = loaded;
        if (loaded)
        {
            lastHealthMessage = string.Empty;
            return;
        }

        var message = "Artisan 不在运行（插件被禁用或卸载了）。";
        if (lastHealthMessage != message)
        {
            lastHealthMessage = message;
            chat.PrintError("[SGT] " + message);
        }
    }

    private int StallSeconds => Math.Clamp(config.SupervisorStallSeconds, 15, 900);

    private int RetryDelaySeconds => Math.Clamp(config.SupervisorRetryDelaySeconds, 5, 600);

    private int MaxRetries => Math.Clamp(config.SupervisorMaxRetries, 0, 20);

    private int HealthMinutes => Math.Clamp(config.SupervisorHealthMinutes, 1, 120);

    /// <summary>
    /// 把清单展开成制作任务：只排半成品（成品不排产），任意层级都排、深的先做。
    /// 全程按背包现有数量抵扣，没有"手工"模式。
    /// </summary>
    private List<SupervisorJob> BuildJobs(CraftList list)
    {
        var plan = CraftPlan.Build(list, craftData, inventory.Count, config.RecipeOverrides);
        return plan.CraftablesInCraftOrder
            .Where(row => row.Gap > 0)
            .Select(row => new SupervisorJob
            {
                ItemId = row.ItemId,
                RecipeId = row.RecipeId,
                Name = row.Name,
                Icon = row.Icon,
                Need = row.Gap,
                OutputPerCraft = row.OutputPerCraft,
            })
            .ToList();
    }
}
