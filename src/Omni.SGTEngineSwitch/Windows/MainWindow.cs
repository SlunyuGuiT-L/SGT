using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace DpsOutputSwitcher.Windows;

public sealed class MainWindow : Window
{
    private const string EnginePopup = "##CombatEngineList";
    private readonly EngineManager manager;
    private readonly Plugin plugin;

    public MainWindow(Plugin plugin, EngineManager manager)
        : base("战斗引擎切换条##DpsOutputSwitcher", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize |
              ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.plugin = plugin;
        this.manager = manager;
        Size = new Vector2(390, 52);
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(350, 48), MaximumSize = new Vector2(430, 56) };
        Position = new Vector2(plugin.Configuration.PosX, plugin.Configuration.PosY);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        manager.UpdatePendingUi();
        var config = plugin.Configuration;
        var selected = manager.Selected;
        var status = manager.Status(selected);
        var enabled = status.StartsWith("已启用", StringComparison.Ordinal);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.055f, 0.065f, 0.09f, 0.97f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 26f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 16f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 9));

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(enabled ? new Vector4(0.2f, 0.86f, 0.48f, 1) : new Vector4(0.95f, 0.63f, 0.22f, 1), "●");
        ImGui.SameLine();
        ImGui.Text($"{status}  {selected.Name}");
        ImGui.SameLine();
        if (ImGui.Button("切换")) manager.Cycle();
        ImGui.SameLine();
        if (ImGui.Button(enabled ? "停用" : "启用")) manager.ToggleSelected();
        ImGui.SameLine();
        if (ImGui.Button("插件 ▾")) ImGui.OpenPopup(EnginePopup);

        if (ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            manager.Cycle();

        if (ImGui.BeginPopup(EnginePopup))
        {
            ImGui.TextDisabled("选择自动战斗插件");
            ImGui.Separator();
            foreach (var engine in manager.All)
            {
                var index = Array.IndexOf(manager.All, engine);
                var current = engine == selected;
                if (ImGui.Selectable($"{(current ? "●" : "○")}  {engine.Name}##engine{index}", current))
                    manager.SwitchTo(index);
                ImGui.SameLine(120);
                ImGui.TextDisabled(manager.Status(engine));
            }
            ImGui.Separator();
            ImGui.TextWrapped(manager.Message);
            if (selected.Kind == EngineKind.Aea3)
            {
                ImGui.TextWrapped("AEA3 的验证和“加载 AEAssist”需要在 Loader 中手动完成。");
                if (!manager.Aea3Ready && ImGui.Button("验证及加载完成后确认"))
                    manager.ConfirmAea3Ready();
            }
            ImGui.EndPopup();
        }

        var position = Position.GetValueOrDefault();
        if (MathF.Abs(position.X - config.PosX) > 1 || MathF.Abs(position.Y - config.PosY) > 1)
        {
            config.PosX = position.X;
            config.PosY = position.Y;
            config.Save();
        }
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor();
    }
}
