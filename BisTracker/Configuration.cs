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
