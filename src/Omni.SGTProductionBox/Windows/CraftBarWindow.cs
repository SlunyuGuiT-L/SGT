using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SGTProductionBox.Services;

namespace SGTProductionBox.Windows;

/// <summary>
/// 制作栏：把当前清单展开成任务，先在这里看/改数量，再交给 Artisan 做，并盯着它别中途停下。
/// </summary>
public sealed class CraftBarWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    /// <summary>还没开始时的任务草稿（改数量用）。</summary>
    private readonly List<SupervisorJob> draft = new();

    private bool pendingDraft;
    private bool cachedLoaded;
    private DateTime loadedCheckedAt = DateTime.MinValue;

    public CraftBarWindow(Plugin plugin)
        : base("SGT · 制作栏###SGTProductionBoxCraftBar")
    {
        this.plugin = plugin;

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 380),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        Size = new Vector2(900, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
    }

    public override void OnOpen()
    {
        // 打开窗口时按当前清单自动生成一次草稿，打开就看到数量。
        pendingDraft = true;
    }

    /// <summary>InstalledPlugins 每次访问都会构建列表，这里按秒缓存，别每帧查。</summary>
    private bool IsArtisanLoaded()
    {
        var now = DateTime.UtcNow;
        if (now - loadedCheckedAt < TimeSpan.FromSeconds(1))
        {
            return cachedLoaded;
        }

        loadedCheckedAt = now;
        cachedLoaded = plugin.Artisan.IsLoaded;
        return cachedLoaded;
    }

    public override void Draw()
    {
        var supervisor = plugin.Supervisor;

        if (pendingDraft)
        {
            pendingDraft = false;
            if (!supervisor.Running)
            {
                RebuildDraft();
            }
        }

        DrawArtisanStatus(supervisor);
        ImGui.Separator();
        DrawControls(supervisor);
        ImGui.Separator();
        DrawSettings();
        ImGui.Separator();

        if (ScaleEditor.Draw(plugin))
        {
            RebuildDraft();
        }

        DrawJobs(supervisor);
    }

    private void RebuildDraft()
    {
        draft.Clear();
        draft.AddRange(plugin.Supervisor.BuildPreview(plugin.ActiveCraftList()));
    }

    /// <summary>表格里要显示的任务：运行中看监督器，否则看草稿。</summary>
    private IReadOnlyList<SupervisorJob> VisibleJobs(ArtisanSupervisor supervisor)
        => !supervisor.Running && draft.Count > 0 ? draft : supervisor.Jobs;

    private void DrawArtisanStatus(ArtisanSupervisor supervisor)
    {
        var loaded = IsArtisanLoaded();
        var busy = loaded && plugin.Artisan.IsBusy();
        var endurance = loaded && plugin.Artisan.IsCrafting();
        var listRunning = loaded && plugin.Artisan.IsListRunning();

        ImGui.Text("Artisan：");
        ImGui.SameLine();
        ImGui.TextColored(
            loaded ? new Vector4(0.55f, 0.90f, 0.60f, 1f) : new Vector4(0.95f, 0.45f, 0.40f, 1f),
            loaded ? "已加载" : "未加载");

        ImGui.SameLine();
        ImGui.TextDisabled("|");
        ImGui.SameLine();
        ImGui.TextColored(
            busy ? new Vector4(0.55f, 0.75f, 1f, 1f) : new Vector4(0.65f, 0.68f, 0.72f, 1f),
            busy ? "忙（正在做）" : "空闲");

        if (endurance)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("| 耐久模式");
        }

        if (listRunning)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"| 列表{(plugin.Artisan.IsListPaused() ? "已暂停" : "运行中")}");
        }

        if (supervisor.LastHealthCheck != default)
        {
            var ago = (int)(DateTime.UtcNow - supervisor.LastHealthCheck).TotalSeconds;
            ImGui.SameLine();
            ImGui.TextDisabled($"| 健康检查 {ago}s 前{(supervisor.ArtisanHealthy ? "" : "（不健康）")}");
        }

        ImGui.TextColored(
            supervisor.Running ? new Vector4(0.75f, 0.85f, 1f, 1f) : new Vector4(0.70f, 0.72f, 0.76f, 1f),
            "监督：" + supervisor.Status);

        if (supervisor.Jobs.Count > 0)
        {
            var total = supervisor.TotalNeed;
            var done = supervisor.TotalDone;
            var ratio = total == 0 ? 0f : Math.Clamp(done / (float)total, 0f, 1f);
            ImGui.ProgressBar(ratio, new Vector2(-1f, 12f * ImGuiHelpers.GlobalScale), $"{done} / {total}");
        }
    }

    private void DrawControls(ArtisanSupervisor supervisor)
    {
        using (var disabled = ImRaii.Disabled(supervisor.Running))
        {
            if (ImGui.Button(draft.Count > 0 ? "按当前清单刷新任务" : "按当前清单生成任务"))
            {
                RebuildDraft();
            }

            ImGui.SameLine();
            using (var startDisabled = ImRaii.Disabled(draft.Count == 0 || supervisor.Running))
            {
                if (ImGui.Button($"开始监督{(draft.Count > 0 ? $"（{draft.Count} 项）" : string.Empty)}"))
                {
                    var prepared = new List<SupervisorJob>(draft);
                    if (plugin.Supervisor.StartJobs(prepared, out _))
                    {
                        draft.Clear();
                    }
                }
            }
        }

        ImGui.SameLine();
        using (var disabled = ImRaii.Disabled(!supervisor.Running))
        {
            if (ImGui.Button("停止监督"))
            {
                supervisor.Stop();
            }

            ImGui.SameLine();
            using (var retryDisabled = ImRaii.Disabled(supervisor.Current is null))
            {
                if (ImGui.Button("立即重投"))
                {
                    supervisor.ForceRetry();
                }

                ImGui.SameLine();
                if (ImGui.Button("跳过当前"))
                {
                    supervisor.SkipCurrent();
                }
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("刷新背包"))
        {
            plugin.Inventory.Refresh();
            if (!supervisor.Running)
            {
                RebuildDraft();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("打开清单窗口"))
        {
            plugin.ToggleMainUi();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("任务来自主窗口的当前清单");
    }

    private void DrawSettings()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("监督参数");

        ImGui.SetNextItemWidth(110f * scale);
        var stall = config.SupervisorStallSeconds;
        if (ImGui.InputInt("判停秒数", ref stall, 5, 30))
        {
            config.SupervisorStallSeconds = Math.Clamp(stall, 15, 900);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            config.Save();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(110f * scale);
        var delay = config.SupervisorRetryDelaySeconds;
        if (ImGui.InputInt("重投等待秒", ref delay, 5, 10))
        {
            config.SupervisorRetryDelaySeconds = Math.Clamp(delay, 5, 600);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            config.Save();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(90f * scale);
        var retries = config.SupervisorMaxRetries;
        if (ImGui.InputInt("重试次数", ref retries, 1, 2))
        {
            config.SupervisorMaxRetries = Math.Clamp(retries, 0, 20);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            config.Save();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(100f * scale);
        var health = config.SupervisorHealthMinutes;
        if (ImGui.InputInt("健康检查分钟", ref health, 1, 5))
        {
            config.SupervisorHealthMinutes = Math.Clamp(health, 1, 120);
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("每隔这么久确认一次 Artisan 插件还在加载（不是制作进度检查）。");
        }

        var autoStart = config.SupervisorAutoStart;
        if (ImGui.Checkbox("开始制作就自动监督", ref autoStart))
        {
            config.SupervisorAutoStart = autoStart;
            config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("检测到 Artisan 从空闲变成在制作时，按当前清单自动接手。");
        }
    }

    private void DrawJobs(ArtisanSupervisor supervisor)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var jobs = VisibleJobs(supervisor);

        if (jobs.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled("这里还没有任务。先在主窗口左边搜索物品、填好数量，再回这里点「按当前清单生成任务」。");
            ImGui.TextDisabled("成品只显示需求、不排产；这里排的是半成品。");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.Borders
                                      | ImGuiTableFlags.RowBg
                                      | ImGuiTableFlags.ScrollY
                                      | ImGuiTableFlags.SizingStretchProp
                                      | ImGuiTableFlags.NoSavedSettings;

        var height = Math.Max(120f * scale, ImGui.GetContentRegionAvail().Y);
        if (!ImGui.BeginTable("##craftbar-jobs", 7, flags, new Vector2(0f, height)))
        {
            return;
        }

        ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch, 2.6f);
        ImGui.TableSetupColumn("需要", ImGuiTableColumnFlags.WidthFixed, 78f * scale);
        ImGui.TableSetupColumn("已完成", ImGuiTableColumnFlags.WidthFixed, 62f * scale);
        ImGui.TableSetupColumn("剩余", ImGuiTableColumnFlags.WidthFixed, 56f * scale);
        ImGui.TableSetupColumn("制作次数", ImGuiTableColumnFlags.WidthFixed, 70f * scale);
        ImGui.TableSetupColumn("状态", ImGuiTableColumnFlags.WidthFixed, 96f * scale);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 92f * scale);
        ImGui.TableHeadersRow();

        var editable = !supervisor.Running;

        foreach (var job in jobs.ToList())
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);

            if (job.Icon != 0)
            {
                var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(job.Icon)).GetWrapOrEmpty();
                ImGui.Image(texture.Handle, new Vector2(18f, 18f) * scale);
                ImGui.SameLine();
            }

            var isCurrent = ReferenceEquals(job, supervisor.Current);
            ImGui.TextUnformatted(isCurrent ? "▶ " + job.Name : job.Name);

            ImGui.TableSetColumnIndex(1);
            ImGui.TextUnformatted(job.Need.ToString());
            if (editable)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"改##edit{job.ItemId}"))
                {
                    ScaleEditor.Open(job.ItemId, job.Name, job.Need, 0);
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip("改这个材料的数量，整张清单按比例缩放");
                }
            }

            ImGui.TableSetColumnIndex(2);
            ImGui.TextUnformatted(job.Done.ToString());

            ImGui.TableSetColumnIndex(3);
            ImGui.TextUnformatted(job.Remaining.ToString());

            ImGui.TableSetColumnIndex(4);
            ImGui.TextDisabled(job.RemainingCrafts.ToString());

            ImGui.TableSetColumnIndex(5);
            var state = supervisor.Running
                ? job.State
                : SupervisorJobState.Pending;
            var (label, color) = state switch
            {
                SupervisorJobState.Pending => ("待开始", new Vector4(0.62f, 0.65f, 0.70f, 1f)),
                SupervisorJobState.Running => ("制作中", new Vector4(0.55f, 0.75f, 1f, 1f)),
                SupervisorJobState.Retrying => ($"待重投 {job.Retries}", new Vector4(1f, 0.70f, 0.40f, 1f)),
                SupervisorJobState.Done => ("完成", new Vector4(0.55f, 0.90f, 0.60f, 1f)),
                _ => ("失败", new Vector4(0.95f, 0.45f, 0.40f, 1f)),
            };
            ImGui.TextColored(color, label);

            ImGui.TableSetColumnIndex(6);
            using (var disabled = ImRaii.Disabled(!supervisor.Running
                                                   || job.State is SupervisorJobState.Done or SupervisorJobState.Failed))
            {
                if (ImGui.SmallButton($"制作##craft{job.ItemId}"))
                {
                    plugin.Supervisor.ManualSubmit(job);
                }

                ImGui.SameLine();
                if (ImGui.SmallButton($"×##skip{job.ItemId}"))
                {
                    if (ReferenceEquals(job, supervisor.Current))
                    {
                        supervisor.SkipCurrent();
                    }
                    else
                    {
                        job.State = SupervisorJobState.Failed;
                    }
                }
            }
        }

        ImGui.EndTable();
    }
}
