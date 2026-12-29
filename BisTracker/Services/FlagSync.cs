using System;
using System.Collections.Generic;
using System.Linq;
using BisTracker.Models;
using Dalamud.Plugin.Services;

namespace BisTracker.Services;

/// <summary>
/// Keeps Glamour Snapshot's red dots in step with the BiS sets you flagged: every couple of seconds it works out
/// which items each flagged set still needs ("Need item" slots, plus the base item of an upgraded piece) and sends
/// that list to Glamour Snapshot when it changes. Items drop off as you get them.
/// </summary>
public sealed class FlagSync : IDisposable
{
    private readonly Plugin plugin;
    private readonly GlamourSnapshotIpc ipc;
    private DateTime nextRun = DateTime.MinValue;

    /// <summary>Per flagged set: the source name and the items last sent.</summary>
    private readonly Dictionary<Guid, (string Source, string Key, int Count)> sent = new();
    private bool wasAvailable;

    public FlagSync(Plugin plugin, GlamourSnapshotIpc ipc)
    {
        this.plugin = plugin;
        this.ipc = ipc;
        Plugin.Framework.Update += OnUpdate;
    }

    public bool Available => ipc.Available;

    /// <summary>How many items are flagged for a set right now (0 if not flagged or not sent yet).</summary>
    public int FlaggedCount(Guid setId) => sent.TryGetValue(setId, out var s) ? s.Count : 0;

    public bool IsFlagged(Guid setId) => plugin.Configuration.FlaggedSets.Contains(setId);

    public void SetFlagged(Guid setId, bool on)
    {
        var cfg = plugin.Configuration;
        if (on)
            cfg.FlaggedSets.Add(setId);
        else
            cfg.FlaggedSets.Remove(setId);
        cfg.Save();
        nextRun = DateTime.MinValue; // sync on the next frame
    }

    /// <summary>
    /// The items a set still needs: every "Need item" piece (not Swap or Upgrade). If that piece is an upgraded
    /// version (e.g. "Augmented Bygone Brass Brais"), its base item ("Bygone Brass Brais") is flagged too,
    /// since that's what vendors sell.
    /// </summary>
    public List<uint> NeededItems(GearSet set, string job)
    {
        var cfg = plugin.Configuration;
        int? choice = cfg.CompareSourceByJob.TryGetValue(job, out var c) ? c : null;
        var src = plugin.Gear.SourceFor(job, choice);
        var summary = plugin.Gear.Compare(set, src);

        var items = new List<uint>();
        foreach (var slot in summary.Slots.Where(s => s.Status == SlotStatus.Missing))
        {
            items.Add(slot.Target.ItemId);
            // KnownRoutes: exchanges that turn a base item into this one (from the game's exchange data).
            items.AddRange(slot.KnownRoutes.Select(r => r.BaseItemId));
        }
        return items.Where(id => id != 0).Distinct().ToList();
    }

    private void OnUpdate(IFramework framework)
    {
        if (DateTime.Now < nextRun)
            return;
        nextRun = DateTime.Now.AddSeconds(2);

        try
        {
            Sync();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Syncing flags with Glamour Snapshot failed");
        }
    }

    private void Sync()
    {
        bool available = ipc.Available;
        if (!available)
        {
            wasAvailable = false;
            return;
        }
        // Glamour Snapshot just (re)loaded: send everything again.
        if (!wasAvailable)
        {
            foreach (var key in sent.Keys.ToList())
                sent[key] = (sent[key].Source, string.Empty, sent[key].Count);
            wasAvailable = true;
        }

        var cfg = plugin.Configuration;

        // Sets that were unflagged or deleted: clear their dots.
        var live = cfg.Entries.SelectMany(e => e.Sets.Select(s => (Entry: e, Set: s)))
                              .Where(x => cfg.FlaggedSets.Contains(x.Set.Id))
                              .ToList();
        foreach (var gone in sent.Keys.Where(id => live.All(x => x.Set.Id != id)).ToList())
        {
            ipc.ClearFlags(sent[gone].Source);
            sent.Remove(gone);
        }

        // Without your gear (logged out) every slot looks "needed" - wait instead of flagging everything.
        if (live.Count == 0 || !Plugin.ClientState.IsLoggedIn)
            return;

        plugin.Gear.Refresh();
        foreach (var (entry, set) in live)
        {
            string source = $"BiS Tracker: {entry.Job} - {set.Name}";
            var items = NeededItems(set, entry.Job);
            string key = string.Join(',', items.OrderBy(i => i));

            if (sent.TryGetValue(set.Id, out var prev))
            {
                if (prev.Source == source && prev.Key == key)
                    continue;
                if (prev.Source != source)
                    ipc.ClearFlags(prev.Source); // set was renamed
            }

            int count = ipc.SetFlags(source, items.ToArray());
            if (count >= 0)
                sent[set.Id] = (source, key, count);
        }
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        // Flags stay in Glamour Snapshot on purpose (its Settings tab can clear them).
    }
}
