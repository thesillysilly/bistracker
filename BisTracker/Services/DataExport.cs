using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BisTracker.Models;

namespace BisTracker.Services;

/// <summary>
/// Moves your BiS data in and out of one plain JSON file, on this computer only (like Glamour Snapshot's
/// "Your data"). Importing adds what you don't have and skips what is already there; settings are only
/// replaced when you ask for it.
/// </summary>
public sealed class DataExport
{
    private readonly Plugin plugin;

    public DataExport(Plugin plugin)
    {
        this.plugin = plugin;
    }

    private sealed class Bundle
    {
        public string Plugin { get; set; } = "BisTracker";
        public int Version { get; set; } = 1;
        public string PluginVersion { get; set; } = string.Empty;
        public DateTime ExportedAt { get; set; } = DateTime.Now;
        public List<BisEntry> Entries { get; set; } = new();
        public SettingsBundle? Settings { get; set; }
    }

    private sealed class SettingsBundle
    {
        public bool FollowCurrentJob { get; set; }
        public bool OnlyShowChanges { get; set; }
        public bool ShowIcons { get; set; }
        public float IconSize { get; set; }
        public bool ShowMateriaIcons { get; set; }
        public bool CountOwnedAsEasier { get; set; }
        public Dictionary<string, int> CompareSourceByJob { get; set; } = new();
        public List<Guid> FlaggedSets { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

    /// <summary>Writes every job, set and setting to <paramref name="path"/>. Returns a summary line.</summary>
    public string ExportJson(string path)
    {
        var cfg = plugin.Configuration;
        var bundle = new Bundle
        {
            PluginVersion = Version,
            Entries = cfg.Entries,
            Settings = new SettingsBundle
            {
                FollowCurrentJob = cfg.FollowCurrentJob,
                OnlyShowChanges = cfg.OnlyShowChanges,
                ShowIcons = cfg.ShowIcons,
                IconSize = cfg.IconSize,
                ShowMateriaIcons = cfg.ShowMateriaIcons,
                CountOwnedAsEasier = cfg.CountOwnedAsEasier,
                CompareSourceByJob = cfg.CompareSourceByJob,
                FlaggedSets = cfg.FlaggedSets.ToList(),
            },
        };

        File.WriteAllText(path, JsonSerializer.Serialize(bundle, Json));
        int sets = bundle.Entries.Sum(e => e.Sets.Count);
        return $"Saved {bundle.Entries.Count} job(s) and {sets} set(s), with your settings.";
    }

    /// <summary>
    /// Adds the jobs and sets from <paramref name="path"/> that you don't have yet. A set counts as already there
    /// if it has the same id, or the same name and items on the same job. Settings are replaced only if asked.
    /// </summary>
    public string ImportJson(string path, bool includeSettings)
    {
        var bundle = JsonSerializer.Deserialize<Bundle>(File.ReadAllText(path), Json)
                     ?? throw new InvalidDataException("The file is empty.");
        if (!string.Equals(bundle.Plugin, "BisTracker", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This isn't a BiS Tracker export.");

        var cfg = plugin.Configuration;
        var allIds = cfg.Entries.SelectMany(e => e.Sets).Select(s => s.Id).ToHashSet();
        int added = 0, skipped = 0, newJobs = 0;

        foreach (var entry in bundle.Entries.Where(e => e.Job.Length > 0))
        {
            bool existed = cfg.EntryForJob(entry.Job) != null;
            var target = cfg.GetOrCreateEntry(entry.Job);
            if (!existed)
                newJobs++;

            foreach (var set in entry.Sets)
            {
                bool duplicate = allIds.Contains(set.Id) || target.Sets.Any(s => SameSet(s, set));
                if (duplicate)
                {
                    skipped++;
                    continue;
                }
                set.Job = target.Job;
                target.Sets.Add(set);
                allIds.Add(set.Id);
                added++;
            }
        }

        string settingsText = string.Empty;
        if (includeSettings && bundle.Settings is { } st)
        {
            cfg.FollowCurrentJob = st.FollowCurrentJob;
            cfg.OnlyShowChanges = st.OnlyShowChanges;
            cfg.ShowIcons = st.ShowIcons;
            cfg.IconSize = st.IconSize > 0 ? st.IconSize : cfg.IconSize;
            cfg.ShowMateriaIcons = st.ShowMateriaIcons;
            cfg.CountOwnedAsEasier = st.CountOwnedAsEasier;
            cfg.CompareSourceByJob = st.CompareSourceByJob ?? new();
            cfg.FlaggedSets = (st.FlaggedSets ?? new()).Where(allIds.Contains).ToHashSet();
            settingsText = " Settings replaced.";
        }

        cfg.Save();
        return $"Added {added} set(s)" + (newJobs > 0 ? $" and {newJobs} new job(s)" : string.Empty)
               + (skipped > 0 ? $", skipped {skipped} you already had" : string.Empty) + "." + settingsText;
    }

    private static bool SameSet(GearSet a, GearSet b) =>
        a.Name == b.Name
        && a.Items.Count == b.Items.Count
        && a.Items.All(kv => b.Items.TryGetValue(kv.Key, out var o) && o.ItemId == kv.Value.ItemId);

    /// <summary>The changelog that ships inside the plugin (CHANGELOG.md, embedded at build time).</summary>
    public static string Changelog()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BisTracker.CHANGELOG.md");
        if (stream == null)
            return string.Empty;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
