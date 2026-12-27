using System;
using System.Numerics;
using ExileCore2.Shared.Nodes;

namespace EssenceHelper;

/// <summary>A settings checkbox that is locked while another plugin hides what it shows, and says which plugin that is.</summary>
internal static class BlockableToggle
{
    private static readonly Vector4 Yellow = new(1f, 0.85f, 0.2f, 1f);

    public static void Draw(string label, string tooltip, ToggleNode node, OverlayBlock block)
    {
        var by = block.By(Environment.TickCount64);
        ImGui.BeginDisabled(by != null);
        var value = node.Value;
        if (ImGui.Checkbox(label, ref value))
            node.Value = value;
        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);

        if (by == null)
            return;
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Yellow);
        ImGui.TextUnformatted($"Blocked by {by}");
        ImGui.PopStyleColor();
    }
}
