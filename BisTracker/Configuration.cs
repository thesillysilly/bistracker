using System;
using System.Collections.Generic;
using System.Linq;
using BisTracker.Models;
using Dalamud.Configuration;

namespace BisTracker;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public List<BisEntry> Entries { get; set; } = new();

    /// <summary>When true, the window opens your current job's page when you change job.</summary>
    public bool FollowCurrentJob { get; set; } = true;

    public bool OnlyShowChanges { get; set; } = false;
    public bool ShowIcons { get; set; } = true;
    public float IconSize { get; set; } = 32f;
    public bool ShowMateriaIcons { get; set; } = true;
    public bool CountOwnedAsEasier { get; set; } = true;

    /// <summary>Per job: which gear set to compare against (gear set index, or -1 = currently equipped). Missing = auto.</summary>
    public Dictionary<string, int> CompareSourceByJob { get; set; } = new();

    /// <summary>BiS sets whose still-needed items are flagged in Glamour Snapshot (red dots at vendors etc.).</summary>
    public HashSet<Guid> FlaggedSets { get; set; } = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);

    /// <summary>The page (entry) holding every set for a job, or null.</summary>
    public BisEntry? EntryForJob(string job) =>
        Entries.FirstOrDefault(e => e.Job.Equals(job, StringComparison.OrdinalIgnoreCase));

    /// <summary>Removes a set wherever it is saved (and stops flagging it). Returns true if anything was removed.</summary>
    public bool RemoveSet(Guid setId)
    {
        int removed = 0;
        foreach (var e in Entries)
            removed += e.Sets.RemoveAll(s => s.Id == setId);
        FlaggedSets.Remove(setId);
        return removed > 0;
    }

    /// <summary>Removes a job page and all its sets (every saved entry for that job).</summary>
    public void RemoveJob(string job)
    {
        foreach (var e in Entries.Where(e => e.Job.Equals(job, StringComparison.OrdinalIgnoreCase)))
            foreach (var s in e.Sets)
                FlaggedSets.Remove(s.Id);
        Entries.RemoveAll(e => e.Job.Equals(job, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Saved data from before 1.2.0 can hold several entries for the same job. The Jobs page only shows one of them,
    /// so sets in the others could neither be seen nor deleted there. Combine them into one entry per job
    /// (sets kept in order, duplicate ids dropped). Returns true if anything changed.
    /// </summary>
    public bool CombineDuplicateJobs()
    {
        bool changed = false;
        var combined = new List<BisEntry>();
        foreach (var group in Entries.GroupBy(e => e.Job.ToUpperInvariant()))
        {
            var keep = group.First();
            foreach (var other in group.Skip(1))
            {
                keep.Sets.AddRange(other.Sets.Where(s => keep.Sets.All(k => k.Id != s.Id)));
                changed = true;
            }
            combined.Add(keep);
        }

        if (changed)
            Entries = combined;
        return changed;
    }

    public BisEntry GetOrCreateEntry(string job)
    {
        job = job.ToUpperInvariant();
        var entry = EntryForJob(job);
        if (entry == null)
        {
            entry = new BisEntry { Name = job, Job = job };
            Entries.Add(entry);
        }
        return entry;
    }
}
