using System.Numerics;
using BisTracker.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace BisTracker.Windows;

/// <summary>Shared colours, job lists and icon drawing helpers.</summary>
internal static class Ui
{
    public static readonly Vector4 Green = new(0.45f, 0.85f, 0.45f, 1f);
    public static readonly Vector4 Yellow = new(0.95f, 0.80f, 0.30f, 1f);
    public static readonly Vector4 Cyan = new(0.40f, 0.80f, 0.95f, 1f);
    public static readonly Vector4 Red = new(0.95f, 0.45f, 0.40f, 1f);
    public static readonly Vector4 Orange = new(1.00f, 0.60f, 0.25f, 1f);
    public static readonly Vector4 Grey = new(0.60f, 0.60f, 0.60f, 1f);

    /// <summary>Jobs grouped by role, in in-game order.</summary>
    public static readonly (string Role, string[] Jobs)[] Roles =
    {
        ("Tanks", new[] { "PLD", "WAR", "DRK", "GNB" }),
        ("Healers", new[] { "WHM", "SCH", "AST", "SGE" }),
        ("Melee DPS", new[] { "MNK", "DRG", "NIN", "SAM", "RPR", "VPR" }),
        ("Physical Ranged", new[] { "BRD", "MCH", "DNC" }),
        ("Magical Ranged", new[] { "BLM", "SMN", "RDM", "PCT", "BLU" }),
        ("Crafters", new[] { "CRP", "BSM", "ARM", "GSM", "LTW", "WVR", "ALC", "CUL" }),
        ("Gatherers", new[] { "MIN", "BTN", "FSH" }),
    };

    public static readonly string[] Jobs = System.Linq.Enumerable.ToArray(
        System.Linq.Enumerable.SelectMany(Roles, r => r.Jobs));

    public static Vector4 StatusColor(SlotStatus s) => s switch
    {
        SlotStatus.Match => Green,
        SlotStatus.MateriaDiff => Yellow,
        SlotStatus.Owned => Cyan,
        SlotStatus.Upgrade => Orange,
        _ => Red,
    };

    public static string StatusText(SlotStatus s) => s switch
    {
        SlotStatus.Match => "BiS",
        SlotStatus.MateriaDiff => "Re-meld",
        SlotStatus.Owned => "Swap (owned)",
        SlotStatus.Upgrade => "(Upgrade)",
        _ => "Need item",
    };

    public static float Scale(float v) => v * ImGuiHelpers.GlobalScale;

    /// <summary>Draws a game icon at the given (unscaled) size. Returns true if hovered.</summary>
    public static bool GameIcon(uint icon, float size, bool hq = false)
    {
        var px = new Vector2(Scale(size), Scale(size));
        if (icon == 0)
        {
            ImGui.Dummy(px);
            return false;
        }

        var wrap = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(icon, hq)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, px);
        return ImGui.IsItemHovered();
    }

    /// <summary>Item icon with a large preview tooltip (icon, name, item level).</summary>
    public static void ItemIcon(ItemInfo? info, float size, bool hq = false, string? extraTooltip = null)
    {
        if (info == null)
        {
            GameIcon(0, size);
            return;
        }

        if (!GameIcon(info.Icon, size, hq))
            return;

        using var tt = ImRaii.Tooltip();
        GameIcon(info.Icon, 64, hq);
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.TextUnformatted(info.Name);
            ImGui.TextColored(Grey, $"Item level {info.ItemLevel}");
            if (info.MateriaSlots > 0)
                ImGui.TextColored(Grey, $"{info.MateriaSlots} materia slot(s)");
        }

        if (!string.IsNullOrEmpty(extraTooltip))
        {
            ImGui.Separator();
            ImGui.TextUnformatted(extraTooltip);
        }
    }
}
