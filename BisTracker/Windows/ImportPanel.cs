using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BisTracker.Models;
using BisTracker.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace BisTracker.Windows;

/// <summary>
/// Import screen shown inside the tracker's right-hand side (not a separate window).
/// </summary>
public sealed class ImportPanel
{
    private readonly Plugin plugin;

    private string json = string.Empty;
    private string status = string.Empty;
    private bool statusIsError;

    private ImportResult? preview;
    private readonly List<bool> includeSet = new();

    /// <summary>Job the sets will be added to. Defaults to the job in the JSON.</summary>
    private string targetJob = string.Empty;
    /// <summary>Job page the window was opened from (used when the JSON has no job).</summary>
    private string openedFromJob = string.Empty;
    private readonly List<bool> alreadyImported = new();

    /// <summary>True while the import screen is showing in the tracker.</summary>
    public bool IsOpen { get; set; }

    public ImportPanel(Plugin plugin)
    {
        this.plugin = plugin;
    }

    /// <summary>Shows the import screen in the tracker; sets with no job in the JSON go to <paramref name="job"/>.</summary>
    public void Open(string job)
    {
        openedFromJob = job ?? string.Empty;
        status = string.Empty;
        IsOpen = true;
        plugin.MainWindow.IsOpen = true;
        plugin.MainWindow.CloseItem();
        plugin.MainWindow.ShowJobsTab();
    }

    public void Close()
    {
        IsOpen = false;
        preview = null;
        json = string.Empty;
        status = string.Empty;
    }

    public void Draw()
    {
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ArrowLeft, "Back"))
        {
            Close();
            return;
        }
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(openedFromJob.Length > 0 ? $"Import sets ({openedFromJob})" : "Import sets");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextWrapped("Paste an xivgear.app JSON export (a single set or a whole sheet). In xivgear use Export -> JSON and copy it.");
        ImGui.Spacing();

        // --- raw JSON
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Clipboard, "Paste from clipboard"))
        {
            json = ImGui.GetClipboardText() ?? string.Empty;
            TryParse();
        }
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Eraser, "Clear"))
        {
            json = string.Empty;
            preview = null;
            status = string.Empty;
        }

        if (ImGui.InputTextMultiline("##json", ref json, 1_000_000, new Vector2(-1, Ui.Scale(140))))
            TryParse();

        if (status.Length > 0)
            ImGui.TextColored(statusIsError ? Ui.Red : Ui.Green, status);

        if (preview == null)
            return;

        ImGui.Separator();
        DrawPreview();
        ImGui.Separator();
        DrawTargetAndImport();
    }

    private void DrawPreview()
    {
        ImGui.TextUnformatted($"Found {preview!.Sets.Count} set(s) for {(preview.Job.Length > 0 ? preview.Job : "unknown job")}:");
        if (preview.Skipped.Count > 0)
        {
            ImGui.TextColored(Ui.Yellow, $"{preview.Skipped.Count} set(s) couldn't be read and will be skipped:");
            foreach (var reason in preview.Skipped)
                ImGui.TextWrapped("  - " + reason);
        }

        using var child = ImRaii.Child("##preview", new Vector2(-1, Ui.Scale(220)), true);
        if (!child)
            return;

        for (int i = 0; i < preview.Sets.Count; i++)
        {
            var set = preview.Sets[i];
            bool inc = includeSet[i];
            if (ImGui.Checkbox($"{set.Name}##inc{i}", ref inc))
                includeSet[i] = inc;

            if (alreadyImported[i])
            {
                ImGui.SameLine();
                ImGui.TextColored(Ui.Yellow, "(already imported)");
            }

            ImGui.SameLine();
            double ilvl = set.Items.Values
                .Select(it => (double)(plugin.Gear.GetItem(it.ItemId)?.ItemLevel ?? 0))
                .DefaultIfEmpty(0).Average();
            ImGui.TextColored(Ui.Grey, $"[{set.Job}] {set.Items.Count} items, avg i{ilvl:0.#}");

            // Icon strip of the set's gear, in slot order; hover for name / item level.
            if (plugin.Configuration.ShowIcons)
            {
                ImGui.Indent(Ui.Scale(28));
                bool first = true;
                foreach (var slot in GearSlotExtensions.DisplayOrder)
                {
                    if (!set.Items.TryGetValue(slot, out var it))
                        continue;
                    if (!first)
                        ImGui.SameLine(0, Ui.Scale(3));
                    first = false;
                    Ui.ItemIcon(plugin.Gear.GetItem(it.ItemId), 28, false, slot.Label());
                }
                ImGui.Unindent(Ui.Scale(28));
                ImGui.Spacing();
            }
        }
    }

    private void DrawTargetAndImport()
    {
        ImGui.SetNextItemWidth(Ui.Scale(120));
        using (var combo = ImRaii.Combo("Add to job", targetJob.Length > 0 ? targetJob : "Choose job"))
        {
            if (combo)
            {
                foreach (var job in Ui.Jobs)
                {
                    if (ImGui.Selectable(job, targetJob == job))
                    {
                        targetJob = job;
                        MarkDuplicates();
                    }
                }
            }
        }

        var existing = plugin.Configuration.EntryForJob(targetJob);
        ImGui.SameLine();
        ImGui.TextColored(Ui.Grey, existing != null
            ? $"added as new tabs next to the {existing.Sets.Count} {targetJob} set(s) you have"
            : targetJob.Length > 0 ? $"creates the {targetJob} page" : string.Empty);

        if (preview!.Job.Length > 0 && targetJob.Length > 0 && !preview.Job.Equals(targetJob, StringComparison.OrdinalIgnoreCase))
            ImGui.TextColored(Ui.Yellow, $"Warning: these sets are {preview.Job} but you're adding them to {targetJob}.");

        int count = includeSet.Count(b => b);
        if (count == 0 && alreadyImported.Count > 0 && alreadyImported.All(d => d))
            ImGui.TextColored(Ui.Yellow, $"Every set here is already on the {targetJob} page. Tick a set above to import it again anyway.");
        else if (count == 0)
            ImGui.TextColored(Ui.Yellow, "Tick at least one set above to import.");

        using (ImRaii.Disabled(count == 0 || targetJob.Length == 0))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, $"Import {count} set(s)"))
                DoImport();
        }
    }

    private void DoImport()
    {
        try
        {
            DoImportInner();
        }
        catch (Exception ex)
        {
            status = $"Import failed: {ex.Message} (details in /xllog)";
            statusIsError = true;
            Plugin.Log.Error(ex, "Importing sets failed");
        }
    }

    private void DoImportInner()
    {
        var cfg = plugin.Configuration;
        var target = cfg.GetOrCreateEntry(targetJob);

        GearSet? first = null;
        int added = 0;
        for (int i = 0; i < preview!.Sets.Count; i++)
        {
            if (!includeSet[i])
                continue;
            var set = preview.Sets[i];
            set.Id = Guid.NewGuid();
            set.Job = target.Job;
            set.ImportedAt = DateTime.Now;
            target.Sets.Add(set);
            first ??= set;
            added++;
        }

        cfg.Save();
        plugin.MainWindow.SelectJob(target.Job, first?.Id);
        Close(); // back to the job page, new set's tab selected
    }

    /// <summary>Flags (and unticks) sets already on the target job's page: same name and same items.</summary>
    private void MarkDuplicates()
    {
        alreadyImported.Clear();
        if (preview == null)
            return;

        var existing = plugin.Configuration.EntryForJob(targetJob)?.Sets ?? new List<GearSet>();
        for (int i = 0; i < preview.Sets.Count; i++)
        {
            var set = preview.Sets[i];
            bool dup = existing.Any(e => e.Name == set.Name
                                         && e.Items.Count == set.Items.Count
                                         && e.Items.All(kv => set.Items.TryGetValue(kv.Key, out var o) && o.ItemId == kv.Value.ItemId));
            alreadyImported.Add(dup);
            if (dup && i < includeSet.Count)
                includeSet[i] = false;
        }
    }

    private void TryParse()
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            preview = null;
            status = string.Empty;
            return;
        }

        try
        {
            preview = XivGearImporter.Parse(json);
            includeSet.Clear();
            includeSet.AddRange(preview.Sets.Select(_ => true));
            targetJob = (preview.Job.Length > 0 ? preview.Job : openedFromJob).ToUpperInvariant();
            MarkDuplicates();
            status = string.Empty;
        }
        catch (Exception ex)
        {
            preview = null;
            status = $"Could not read JSON: {ex.Message}";
            statusIsError = true;
            Plugin.Log.Warning(ex, "xivgear JSON import failed");
        }
    }
}
