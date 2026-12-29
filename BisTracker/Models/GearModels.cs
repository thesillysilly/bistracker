using System;
using System.Collections.Generic;

namespace BisTracker.Models;

/// <summary>Gear slots as named by xivgear.app.</summary>
public enum GearSlot
{
    Weapon,
    OffHand,
    Head,
    Body,
    Hand,
    Legs,
    Feet,
    Ears,
    Neck,
    Wrist,
    RingLeft,
    RingRight,
}

public static class GearSlotExtensions
{
    /// <summary>Display order for the comparison table.</summary>
    public static readonly GearSlot[] DisplayOrder =
    {
        GearSlot.Weapon, GearSlot.OffHand, GearSlot.Head, GearSlot.Body, GearSlot.Hand,
        GearSlot.Legs, GearSlot.Feet, GearSlot.Ears, GearSlot.Neck, GearSlot.Wrist,
        GearSlot.RingLeft, GearSlot.RingRight,
    };

    /// <summary>Index into the game's EquippedItems container.</summary>
    public static int EquipIndex(this GearSlot slot) => slot switch
    {
        GearSlot.Weapon => 0,
        GearSlot.OffHand => 1,
        GearSlot.Head => 2,
        GearSlot.Body => 3,
        GearSlot.Hand => 4,
        GearSlot.Legs => 6,
        GearSlot.Feet => 7,
        GearSlot.Ears => 8,
        GearSlot.Neck => 9,
        GearSlot.Wrist => 10,
        GearSlot.RingRight => 11,
        GearSlot.RingLeft => 12,
        _ => -1,
    };

    public static string Label(this GearSlot slot) => slot switch
    {
        GearSlot.OffHand => "Off Hand",
        GearSlot.Hand => "Hands",
        GearSlot.Wrist => "Wrists",
        GearSlot.RingLeft => "Ring (L)",
        GearSlot.RingRight => "Ring (R)",
        _ => slot.ToString(),
    };
}

/// <summary>One item of a BiS set.</summary>
[Serializable]
public class SetItem
{
    public uint ItemId { get; set; }

    /// <summary>Materia as item ids (e.g. 41772), in meld order.</summary>
    public List<uint> Materia { get; set; } = new();

    /// <summary>Relic sub-stat allocation, if xivgear supplied it.</summary>
    public Dictionary<string, int>? RelicStats { get; set; }
}

/// <summary>A single BiS gear set (one xivgear "set").</summary>
[Serializable]
public class GearSet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Unnamed set";
    public string Job { get; set; } = string.Empty;
    public int Level { get; set; }
    public uint Food { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTime ImportedAt { get; set; } = DateTime.Now;
    public Dictionary<GearSlot, SetItem> Items { get; set; } = new();
}

/// <summary>A user entry grouping one or more BiS options for a job.</summary>
[Serializable]
public class BisEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New entry";
    public string Job { get; set; } = string.Empty;
    public List<GearSet> Sets { get; set; } = new();
}
