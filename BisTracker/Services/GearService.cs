using System;
using System.Collections.Generic;
using System.Linq;
using BisTracker.Models;
using Dalamud.Game.Inventory;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace BisTracker.Services;

public sealed record ItemInfo(uint Id, string Name, uint ItemLevel, ushort Icon, byte MateriaSlots);

/// <summary>A materia: its item name, full stat name ("Critical Hit"), short stat name ("CRT") and value.</summary>
public sealed record MateriaInfo(uint ItemId, string Name, string StatFull, string StatShort, int Value);

public sealed class EquippedItem
{
    public uint ItemId { get; init; }
    public bool IsHq { get; init; }
    public List<uint> Materia { get; init; } = new();
}

/// <summary>An in-game gear set (from the Gear Set list).</summary>
public sealed record GearsetInfo(int Index, string Name, string Job, int ItemLevel, Dictionary<GearSlot, EquippedItem?> Items)
{
    /// <summary>In-game gear set number (1-based, as shown in the Gear Set list).</summary>
    public int Number => Index + 1;
    public string Label => $"Gear set {Number}: {Name} (i{ItemLevel})";
}

/// <summary>What a BiS set is compared against: a gear set, or what you're wearing right now.</summary>
public sealed class ComparisonSource
{
    public string Label { get; init; } = string.Empty;
    public string ShortLabel { get; init; } = "Equipped";
    public bool IsGearset { get; init; }
    public bool Available { get; init; }
    public IReadOnlyDictionary<GearSlot, EquippedItem?> Items { get; init; } = new Dictionary<GearSlot, EquippedItem?>();

    public EquippedItem? Get(GearSlot slot) => Items.TryGetValue(slot, out var e) ? e : null;
    public bool Contains(uint itemId) => Items.Values.Any(e => e != null && e.ItemId == itemId % 500_000);
}

public enum SlotStatus
{
    /// <summary>Right item, right materia.</summary>
    Match,
    /// <summary>Right item, materia differs.</summary>
    MateriaDiff,
    /// <summary>Wrong item equipped, but the target is in your bags / armoury chest.</summary>
    Owned,
    /// <summary>You have the un-augmented version of the target (equipped or in bags) - needs an upgrade item.</summary>
    Upgrade,
    /// <summary>Wrong item equipped and you don't have the target.</summary>
    Missing,
}

public sealed class SlotComparison
{
    public GearSlot Slot { get; init; }
    public SetItem Target { get; init; } = null!;
    public EquippedItem? Equipped { get; init; }
    public SlotStatus Status { get; init; }
    public List<uint> MateriaToAdd { get; init; } = new();
    public List<uint> MateriaToRemove { get; init; } = new();
    /// <summary>For <see cref="SlotStatus.Upgrade"/>: the item you have that starts the upgrade chain.</summary>
    public uint UpgradeFromItemId { get; init; }
    /// <summary>For <see cref="SlotStatus.Upgrade"/>: true if that item is in this slot of the compared gear.</summary>
    public bool UpgradeFromEquipped { get; init; }
    /// <summary>
    /// The item you have is an upgraded version of the BiS item (e.g. Augmented when the set lists the plain one).
    /// Set together with <see cref="SlotStatus.Match"/> / <see cref="SlotStatus.MateriaDiff"/> (in the slot)
    /// or <see cref="SlotStatus.Owned"/> (in your bags).
    /// </summary>
    public bool HaveUpgraded { get; init; }
    /// <summary>With <see cref="HaveUpgraded"/> + Owned: the upgraded item that's in your bags.</summary>
    public uint OwnedUpgradedItemId { get; init; }
    /// <summary>For <see cref="SlotStatus.Upgrade"/>: the exchanges to do, in order.</summary>
    public List<UpgradeRoute> UpgradeChain { get; init; } = new();
    /// <summary>For <see cref="SlotStatus.Missing"/>: exchanges that produce the item (you just don't have the input yet).</summary>
    public IReadOnlyList<UpgradeRoute> KnownRoutes { get; init; } = Array.Empty<UpgradeRoute>();
    public bool NeedsChange => Status != SlotStatus.Match;
}

public sealed class SetSummary
{
    public GearSet Set { get; init; } = null!;
    public List<SlotComparison> Slots { get; init; } = new();
    public int Total => Slots.Count;
    public int Matched => Slots.Count(s => s.Status == SlotStatus.Match);
    public int ItemsMissing => Slots.Count(s => s.Status == SlotStatus.Missing);
    public int ItemsOwned => Slots.Count(s => s.Status == SlotStatus.Owned);
    public int ItemsToUpgrade => Slots.Count(s => s.Status == SlotStatus.Upgrade);
    public int MateriaToMeld => Slots.Sum(s => s.MateriaToAdd.Count);
    public double TargetAvgIlvl { get; init; }
    public double EquippedAvgIlvl { get; init; }

    /// <summary>Lower = easier. Missing items dominate, then upgrades, then owned swaps, then melds.</summary>
    public int Score(bool ownedIsEasier) =>
        ItemsMissing * 100 + ItemsToUpgrade * 40 + ItemsOwned * (ownedIsEasier ? 10 : 100) + MateriaToMeld;
}

public sealed class GearService
{
    /// <summary>Upgrade routes from the game's exchange shops.</summary>
    public UpgradeIndex Upgrades { get; } = new();

    private readonly Dictionary<uint, ItemInfo?> itemCache = new();
    private Dictionary<uint, MateriaInfo>? materiaByItem;
    private Dictionary<(ushort Type, byte Grade), uint>? materiaItemByTypeGrade;

    private readonly Dictionary<uint, int> ownedCounts = new();
    private readonly Dictionary<GearSlot, EquippedItem?> equipped = new();
    private readonly List<GearsetInfo> gearsets = new();

    /// <summary>Your in-game gear sets (read from the Gear Set list).</summary>
    public IReadOnlyList<GearsetInfo> Gearsets => gearsets;
    private DateTime lastRefresh = DateTime.MinValue;

    private static readonly string[] OwnedContainerPrefixes =
        { "Inventory", "Armory", "SaddleBag", "PremiumSaddleBag" };

    private static readonly Dictionary<string, string> StatShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Critical Hit"] = "CRT", ["Determination"] = "DET", ["Direct Hit Rate"] = "DH",
        ["Skill Speed"] = "SKS", ["Spell Speed"] = "SPS", ["Tenacity"] = "TEN", ["Piety"] = "PIE",
        ["Craftsmanship"] = "CMS", ["Control"] = "CTRL", ["CP"] = "CP",
        ["Gathering"] = "GATH", ["Perception"] = "PERC", ["GP"] = "GP",
    };

    // ---------------------------------------------------------------- game data

    public ItemInfo? GetItem(uint id)
    {
        id %= 500_000; // strip HQ (1,000,000) / collectable (500,000) offsets
        if (id == 0)
            return null;
        if (itemCache.TryGetValue(id, out var cached))
            return cached;

        ItemInfo? info = null;
        if (Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(id, out var row))
            info = new ItemInfo(id, row.Name.ExtractText(), row.LevelItem.RowId, row.Icon, row.MateriaSlotCount);

        itemCache[id] = info;
        return info;
    }

    public MateriaInfo? GetMateria(uint itemId)
    {
        EnsureMateriaTables();
        return materiaByItem!.TryGetValue(itemId, out var m) ? m : null;
    }

    /// <summary>Short materia label for the table, e.g. "CRT +54".</summary>
    public string MateriaLabel(uint itemId)
    {
        var m = GetMateria(itemId);
        if (m == null)
            return GetItem(itemId)?.Name ?? $"#{itemId}";
        return m.Value > 0 ? $"{m.StatShort} +{m.Value}" : m.StatShort;
    }

    /// <summary>Full materia label for the item page, e.g. "Critical Hit +54" (client language).</summary>
    public string MateriaLabelFull(uint itemId)
    {
        var m = GetMateria(itemId);
        if (m == null)
            return GetItem(itemId)?.Name ?? $"#{itemId}";
        string stat = m.StatFull.Length > 0 ? m.StatFull : m.StatShort;
        return m.Value > 0 ? $"{stat} +{m.Value}" : stat;
    }

    private void EnsureMateriaTables()
    {
        if (materiaByItem != null)
            return;

        materiaByItem = new Dictionary<uint, MateriaInfo>();
        materiaItemByTypeGrade = new Dictionary<(ushort, byte), uint>();

        foreach (var row in Plugin.DataManager.GetExcelSheet<Materia>())
        {
            string stat = row.BaseParam.ValueNullable?.Name.ExtractText() ?? string.Empty;
            string shortStat = StatShortNames.TryGetValue(stat, out var s) ? s : stat;

            for (int grade = 0; grade < row.Item.Count; grade++)
            {
                uint itemId = row.Item[grade].RowId;
                if (itemId == 0)
                    continue;

                int value = grade < row.Value.Count ? row.Value[grade] : 0;
                string name = GetItem(itemId)?.Name ?? $"#{itemId}";
                materiaByItem[itemId] = new MateriaInfo(itemId, name, stat, shortStat, value);
                materiaItemByTypeGrade[((ushort)row.RowId, (byte)grade)] = itemId;
            }
        }
    }

    private uint MateriaItemId(ushort type, byte grade)
    {
        EnsureMateriaTables();
        return materiaItemByTypeGrade!.TryGetValue((type, grade), out var id) ? id : 0;
    }

    private const string AugmentedPrefix = "Augmented ";
    private Dictionary<string, uint>? equipItemByName;
    private readonly Dictionary<uint, uint> unaugmentedCache = new();

    /// <summary>
    /// For an "Augmented X" item returns the item id of "X" (the version you upgrade from), otherwise 0.
    /// e.g. "Augmented Bygone Brass Choker of Slaying" -> "Bygone Brass Choker of Slaying".
    /// </summary>
    public uint UnaugmentedVersion(uint augmentedId)
    {
        if (unaugmentedCache.TryGetValue(augmentedId, out var cached))
            return cached;

        uint result = 0;
        var info = GetItem(augmentedId);
        if (info != null && info.Name.StartsWith(AugmentedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (equipItemByName == null)
            {
                equipItemByName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in Plugin.DataManager.GetExcelSheet<Item>())
                {
                    if (row.EquipSlotCategory.RowId == 0)
                        continue;
                    string name = row.Name.ExtractText();
                    if (name.Length > 0)
                        equipItemByName.TryAdd(name, row.RowId);
                }
            }

            equipItemByName.TryGetValue(info.Name[AugmentedPrefix.Length..], out result);
        }

        unaugmentedCache[augmentedId] = result;
        return result;
    }

    private Dictionary<string, uint>? jobIdByAbbr;

    /// <summary>Framed job icon (062100 + ClassJob row id) for an abbreviation like "RPR".</summary>
    public uint JobIcon(string abbr)
    {
        if (jobIdByAbbr == null)
        {
            jobIdByAbbr = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in Plugin.DataManager.GetExcelSheet<ClassJob>())
            {
                string a = row.Abbreviation.ExtractText();
                if (a.Length > 0 && !jobIdByAbbr.ContainsKey(a))
                    jobIdByAbbr[a] = row.RowId;
            }
        }

        return jobIdByAbbr.TryGetValue(abbr, out var id) ? 62100 + id : 0;
    }

    /// <summary>Abbreviation of the job you are currently on, e.g. "RPR". Empty when not logged in.</summary>
    public unsafe string CurrentJob()
    {
        if (!Plugin.ClientState.IsLoggedIn)
            return string.Empty;

        var ps = PlayerState.Instance();
        if (ps == null)
            return string.Empty;

        uint jobId = ps->CurrentClassJobId;
        return Plugin.DataManager.GetExcelSheet<ClassJob>().TryGetRow(jobId, out var job)
            ? job.Abbreviation.ExtractText()
            : string.Empty;
    }

    // ---------------------------------------------------------------- live state

    /// <summary>Re-reads equipped gear and owned items, at most every <paramref name="minIntervalMs"/> ms.</summary>
    public void Refresh(int minIntervalMs = 500)
    {
        if ((DateTime.Now - lastRefresh).TotalMilliseconds < minIntervalMs)
            return;
        lastRefresh = DateTime.Now;

        equipped.Clear();
        gearsets.Clear();
        ownedCounts.Clear();
        if (!Plugin.ClientState.IsLoggedIn)
            return;

        var equippedItems = Plugin.GameInventory.GetInventoryItems(GameInventoryType.EquippedItems);
        foreach (var slot in GearSlotExtensions.DisplayOrder)
        {
            int idx = slot.EquipIndex();
            if (idx < 0 || idx >= equippedItems.Length)
                continue;

            var it = equippedItems[idx];
            if (it.IsEmpty || it.ItemId == 0)
            {
                equipped[slot] = null;
                continue;
            }

            var materia = new List<uint>();
            var types = it.Materia;
            var grades = it.MateriaGrade;
            for (int i = 0; i < types.Length && i < grades.Length; i++)
            {
                if (types[i] == 0)
                    continue;
                uint mid = MateriaItemId(types[i], grades[i]);
                if (mid != 0)
                    materia.Add(mid);
            }

            equipped[slot] = new EquippedItem
            {
                ItemId = it.ItemId % 500_000,
                IsHq = it.IsHq,
                Materia = materia,
            };
        }

        ReadGearsets();

        foreach (var type in Enum.GetValues<GameInventoryType>())
        {
            string name = type.ToString();
            if (!OwnedContainerPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                continue;

            foreach (var it in Plugin.GameInventory.GetInventoryItems(type))
            {
                if (it.IsEmpty || it.ItemId == 0)
                    continue;
                uint baseId = it.ItemId % 500_000;
                ownedCounts[baseId] = ownedCounts.GetValueOrDefault(baseId) + Math.Max(1, it.Quantity);
            }
        }
    }

    private unsafe void ReadGearsets()
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return;

        var jobSheet = Plugin.DataManager.GetExcelSheet<ClassJob>();
        var entries = module->Entries;
        for (int i = 0; i < entries.Length; i++)
        {
            ref var g = ref entries[i];
            if (!g.Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists))
                continue;

            string job = jobSheet.TryGetRow(g.ClassJob, out var cj) ? cj.Abbreviation.ExtractText() : string.Empty;
            var items = new Dictionary<GearSlot, EquippedItem?>();

            foreach (var slot in GearSlotExtensions.DisplayOrder)
            {
                int idx = slot.EquipIndex();
                if (idx < 0 || idx >= g.Items.Length)
                    continue;

                ref var gi = ref g.Items[idx];
                uint itemId = gi.ItemId % 500_000;
                if (itemId == 0)
                {
                    items[slot] = null;
                    continue;
                }

                var materia = new List<uint>();
                for (int m = 0; m < gi.Materia.Length && m < gi.MateriaGrades.Length; m++)
                {
                    if (gi.Materia[m] == 0)
                        continue;
                    uint mid = MateriaItemId(gi.Materia[m], gi.MateriaGrades[m]);
                    if (mid != 0)
                        materia.Add(mid);
                }

                items[slot] = new EquippedItem
                {
                    ItemId = itemId,
                    IsHq = gi.ItemId >= 1_000_000,
                    Materia = materia,
                };
            }

            gearsets.Add(new GearsetInfo(i, g.NameString, job, g.ItemLevel, items));
        }
    }

    /// <summary>Gear sets for a job, highest item level first.</summary>
    public IEnumerable<GearsetInfo> GearsetsForJob(string job) =>
        gearsets.Where(g => g.Job.Equals(job, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(g => g.ItemLevel).ThenBy(g => g.Index);

    /// <summary>Currently equipped gear as a comparison source.</summary>
    public ComparisonSource EquippedSource() => new()
    {
        Label = "Currently equipped",
        ShortLabel = "Equipped",
        IsGearset = false,
        Available = equipped.Count > 0,
        Items = equipped,
    };

    /// <summary>
    /// What to compare a job's sets against.
    /// <paramref name="choice"/>: null = auto (highest item level gear set for the job),
    /// -1 = currently equipped, otherwise a gear set index.
    /// Falls back to currently equipped if the job has no gear set.
    /// </summary>
    public ComparisonSource SourceFor(string job, int? choice)
    {
        if (choice == -1)
            return EquippedSource();

        var gs = choice.HasValue
            ? gearsets.FirstOrDefault(g => g.Index == choice.Value) ?? GearsetsForJob(job).FirstOrDefault()
            : GearsetsForJob(job).FirstOrDefault();

        if (gs == null)
            return EquippedSource();

        return new ComparisonSource
        {
            Label = gs.Label,
            ShortLabel = $"Gear set {gs.Number}",
            IsGearset = true,
            Available = true,
            Items = gs.Items,
        };
    }

    public bool HasEquippedData => equipped.Count > 0;

    public EquippedItem? Equipped(GearSlot slot) => equipped.TryGetValue(slot, out var e) ? e : null;

    public bool IsOwned(uint itemId) => ownedCounts.ContainsKey(itemId % 500_000);

    /// <summary>How many of this item (NQ + HQ) are in your bags / armoury / saddlebag.</summary>
    public int OwnedCount(uint itemId) => ownedCounts.GetValueOrDefault(itemId % 500_000);

    /// <summary>
    /// True if <paramref name="haveId"/> is the BiS item itself or an upgraded version of it
    /// (from the exchange data, or "Augmented X" for X while that data is still loading).
    /// </summary>
    public bool Satisfies(uint haveId, uint targetId)
    {
        haveId %= 500_000;
        targetId %= 500_000;
        if (haveId == targetId)
            return true;
        if (Upgrades.IsReady)
            return Upgrades.UpgradesOf(targetId).Contains(haveId);

        var have = GetItem(haveId);
        var target = GetItem(targetId);
        return have != null && target != null
               && have.Name.Equals(AugmentedPrefix + target.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An upgraded version of the BiS item that's in your bags / armoury, or 0.</summary>
    public uint OwnedUpgradeOf(uint targetId)
    {
        if (!Upgrades.IsReady)
            return 0;
        foreach (var id in Upgrades.UpgradesOf(targetId))
        {
            if (IsOwned(id))
                return id;
        }
        return 0;
    }

    /// <summary>True if the item is equipped in any slot (e.g. a ring on the other hand).</summary>
    public bool IsEquippedAnywhere(uint itemId) => equipped.Values.Any(e => e != null && e.ItemId == itemId % 500_000);

    // ---------------------------------------------------------------- comparison

    public SetSummary Compare(GearSet set, ComparisonSource src)
    {
        var slots = new List<SlotComparison>();

        // Rings are interchangeable: pair target rings with the compared rings to maximise matches.
        var ringPairing = PairRings(set, src);

        foreach (var slot in GearSlotExtensions.DisplayOrder)
        {
            if (!set.Items.TryGetValue(slot, out var target))
                continue;

            var eq = ringPairing.TryGetValue(slot, out var paired) ? paired : src.Get(slot);
            slots.Add(CompareSlot(slot, target, eq, src));
        }

        var targetIlvls = slots.Select(s => (double)(GetItem(s.Target.ItemId)?.ItemLevel ?? 0)).ToList();
        var eqIlvls = slots.Select(s => (double)(s.Equipped != null ? GetItem(s.Equipped.ItemId)?.ItemLevel ?? 0 : 0)).ToList();

        return new SetSummary
        {
            Set = set,
            Slots = slots,
            TargetAvgIlvl = targetIlvls.Count > 0 ? targetIlvls.Average() : 0,
            EquippedAvgIlvl = eqIlvls.Count > 0 ? eqIlvls.Average() : 0,
        };
    }

    private Dictionary<GearSlot, EquippedItem?> PairRings(GearSet set, ComparisonSource src)
    {
        var result = new Dictionary<GearSlot, EquippedItem?>();
        var eqL = src.Get(GearSlot.RingLeft);
        var eqR = src.Get(GearSlot.RingRight);
        set.Items.TryGetValue(GearSlot.RingLeft, out var tL);
        set.Items.TryGetValue(GearSlot.RingRight, out var tR);

        int straight = (Same(tL, eqL) ? 1 : 0) + (Same(tR, eqR) ? 1 : 0);
        int swapped = (Same(tL, eqR) ? 1 : 0) + (Same(tR, eqL) ? 1 : 0);

        if (swapped > straight)
        {
            result[GearSlot.RingLeft] = eqR;
            result[GearSlot.RingRight] = eqL;
        }
        else
        {
            result[GearSlot.RingLeft] = eqL;
            result[GearSlot.RingRight] = eqR;
        }

        return result;

        bool Same(SetItem? t, EquippedItem? e) => t != null && e != null && Satisfies(e.ItemId, t.ItemId);
    }

    private SlotComparison CompareSlot(GearSlot slot, SetItem target, EquippedItem? eq, ComparisonSource src)
    {
        // The exact item, or an upgraded version of it (Augmented etc.), both count as "having" the BiS piece.
        bool sameItem = eq != null && Satisfies(eq.ItemId, target.ItemId);
        bool haveUpgraded = sameItem && eq!.ItemId != target.ItemId % 500_000;
        uint ownedUpgraded = 0;

        // Multiset difference of materia (order doesn't matter for stats).
        var have = sameItem ? new List<uint>(eq!.Materia) : new List<uint>();
        var toAdd = new List<uint>();
        foreach (var m in target.Materia)
        {
            int idx = have.IndexOf(m);
            if (idx >= 0)
                have.RemoveAt(idx);
            else
                toAdd.Add(m);
        }

        SlotStatus status;
        uint upgradeFrom = 0;
        bool upgradeFromEquipped = false;
        List<UpgradeRoute> chain = new();
        IReadOnlyList<UpgradeRoute> knownRoutes = Array.Empty<UpgradeRoute>();
        if (sameItem)
        {
            status = toAdd.Count == 0 ? SlotStatus.Match : SlotStatus.MateriaDiff;
        }
        else if (IsOwned(target.ItemId))
        {
            status = SlotStatus.Owned;
        }
        else if ((ownedUpgraded = OwnedUpgradeOf(target.ItemId)) != 0)
        {
            // Not in this slot, but an upgraded version is in your bags - just swap it in.
            status = SlotStatus.Owned;
            haveUpgraded = true;
        }
        else if (Upgrades.IsReady)
        {
            // Exchange data: is there a trade (or chain of trades) from something you have?
            // Prefer the item equipped in this slot as the starting point.
            List<UpgradeRoute>? found = null;
            if (eq != null)
                found = Upgrades.FindChainFromOwned(target.ItemId, id => id == eq.ItemId);
            found ??= Upgrades.FindChainFromOwned(target.ItemId, id => IsOwned(id) || IsEquippedAnywhere(id) || src.Contains(id));

            if (found != null)
            {
                status = SlotStatus.Upgrade;
                chain = found;
                upgradeFrom = found[0].BaseItemId;
                upgradeFromEquipped = eq != null && eq.ItemId == upgradeFrom;
            }
            else
            {
                status = SlotStatus.Missing;
                knownRoutes = Upgrades.RoutesTo(target.ItemId);
            }
        }
        else
        {
            // Index still building (first seconds after load) or failed: fall back to the "Augmented X" name rule.
            uint baseId = UnaugmentedVersion(target.ItemId);
            bool haveBase = baseId != 0 && (IsOwned(baseId) || IsEquippedAnywhere(baseId) || src.Contains(baseId));
            if (haveBase)
            {
                status = SlotStatus.Upgrade;
                upgradeFrom = baseId;
                upgradeFromEquipped = eq != null && eq.ItemId == baseId;
                chain.Add(new UpgradeRoute(target.ItemId, baseId, Array.Empty<(uint, int)>(), string.Empty));
            }
            else
            {
                status = SlotStatus.Missing;
            }
        }

        return new SlotComparison
        {
            Slot = slot,
            Target = target,
            Equipped = eq,
            Status = status,
            MateriaToAdd = toAdd,
            MateriaToRemove = sameItem ? have : new List<uint>(),
            UpgradeFromItemId = upgradeFrom,
            UpgradeFromEquipped = upgradeFromEquipped,
            UpgradeChain = chain,
            HaveUpgraded = haveUpgraded,
            OwnedUpgradedItemId = ownedUpgraded,
            KnownRoutes = knownRoutes,
        };
    }
}
