using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BisTracker.Models;
using BisTracker.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace BisTracker.Windows;

public sealed class MainWindow : Window
{
    private readonly Plugin plugin;
    private Configuration Config => plugin.Configuration;
    private GearService Gear => plugin.Gear;

    private string selectedJob = string.Empty;
    private Guid selectedSet = Guid.Empty;
    private Guid? forceTabSet;
    private string currentJob = string.Empty;
    private string lastFollowedJob = string.Empty;

    public MainWindow(Plugin plugin) : base("BiS Tracker###BisTrackerMain")
    {
        this.plugin = plugin;
        dataExport = new DataExport(plugin);
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(820, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Size = new Vector2(1100, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>Shows a job's page, optionally opening one of its sets as the active tab.</summary>
    /// <summary>Item page currently open (set + slot), or null for the normal job page.</summary>
    private (Guid SetId, GearSlot Slot)? openItem;

    private void OpenItem(Guid setId, GearSlot slot) => openItem = (setId, slot);

    public void CloseItem() => openItem = null;

    public void SelectJob(string job, Guid? setId = null)
    {
        openItem = null;
        selectedJob = job.ToUpperInvariant();
        if (setId.HasValue)
        {
            selectedSet = setId.Value;
            forceTabSet = setId.Value;
        }
    }

    private readonly FileDialogManager dialogs = new();
    private readonly DataExport dataExport;
    private string dataStatus = string.Empty;
    private bool importSettings;
    private string? changelogText;

    public override void Draw()
    {
        dialogs.Draw();
        currentJob = Gear.CurrentJob();
        Gear.Refresh();

        // "Follow current job": jump to your job's page whenever you change job.
        if (Config.FollowCurrentJob && currentJob.Length > 0 && currentJob != lastFollowedJob)
        {
            lastFollowedJob = currentJob;
            if (Config.EntryForJob(currentJob) != null)
                selectedJob = currentJob;
        }

        if (selectedJob.Length == 0)
            selectedJob = Config.Entries.FirstOrDefault(e => e.Sets.Count > 0)?.Job ?? string.Empty;

        DrawToolbar();
        ImGui.Separator();

        // Top tabs: the per-job view, and an overview of every tracked set.
        using var tabs = ImRaii.TabBar("##mainTabs");
        if (!tabs)
            return;

        var jobsFlags = forceJobsTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        forceJobsTab = false;
        if (ImGui.BeginTabItem("Jobs###tabJobs", jobsFlags))
        {
            DrawJobsView();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Overview###tabOverview"))
        {
            DrawOverview();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Settings###tabSettings"))
        {
            using (var child = ImRaii.Child("##settingsScroll", Vector2.Zero, false))
            {
                if (child)
                    DrawSettings();
            }
            ImGui.EndTabItem();
        }
    }

    // ------------------------------------------------------------------ settings

    private static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(Ui.Cyan, title);
        ImGui.Separator();
    }

    private void DrawSettings()
    {
        Section("About");
        ImGui.TextUnformatted($"BiS Tracker {DataExport.Version}");
        ImGui.TextDisabled("Saved data");
        ImGui.TextWrapped(Plugin.PluginInterface.ConfigFile.FullName);
        if (ImGui.CollapsingHeader("Changelog"))
            DrawChangelog();

        Section("Display");
        bool follow = Config.FollowCurrentJob;
        if (ImGui.Checkbox("Follow current job", ref follow)) { Config.FollowCurrentJob = follow; lastFollowedJob = string.Empty; Config.Save(); }
        ImGui.TextDisabled("Opens your current job's page when you change job.");

        bool icons = Config.ShowIcons;
        if (ImGui.Checkbox("Show item icons", ref icons)) { Config.ShowIcons = icons; Config.Save(); }
        using (ImRaii.Disabled(!Config.ShowIcons))
        {
            float size = Config.IconSize;
            ImGui.SetNextItemWidth(Ui.Scale(160));
            if (ImGui.SliderFloat("Item icon size", ref size, 20f, 56f, "%.0f px")) Config.IconSize = size;
            if (ImGui.IsItemDeactivatedAfterEdit()) Config.Save();

            bool mIcons = Config.ShowMateriaIcons;
            if (ImGui.Checkbox("Show materia icons", ref mIcons)) { Config.ShowMateriaIcons = mIcons; Config.Save(); }
        }

        bool onlyChanges = Config.OnlyShowChanges;
        if (ImGui.Checkbox("Only show slots that need changing", ref onlyChanges)) { Config.OnlyShowChanges = onlyChanges; Config.Save(); }

        Section("Ranking");
        bool owned = Config.CountOwnedAsEasier;
        if (ImGui.Checkbox("Items in bags/armoury count as easier", ref owned)) { Config.CountOwnedAsEasier = owned; Config.Save(); }
        ImGui.TextDisabled("A set needing a piece you already own ranks as easier than one needing a piece you don't have.");

        Section("Glamour Snapshot");
        var flags = plugin.Flags;
        ImGui.TextColored(flags.Available ? Ui.Green : Ui.Grey, flags.Available
            ? "Connected. Flag items puts its red dot on the pieces you still need."
            : "Not found. Install and enable Glamour Snapshot 1.8.0 or later to flag items.");
        int flaggedSets = Config.FlaggedSets.Count(id => Config.Entries.Any(e => e.Sets.Any(x => x.Id == id)));
        ImGui.TextUnformatted($"{flaggedSets} set(s) flagged.");
        if (flaggedSets > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Stop flagging all"))
            {
                foreach (var id in Config.FlaggedSets.ToList())
                    flags.SetFlagged(id, false);
            }
        }

        Section("Upgrade routes");
        var up = Gear.Upgrades;
        ImGui.TextColored(Ui.Grey, up.IsReady
            ? $"{up.RouteCount} exchanges found in the game data."
            : up.Failed ? "Couldn't read the exchange data; using name matching instead." : "Reading the exchange data...");

        Section("Your data");
        ImGui.TextDisabled("Every job, set and setting in one plain JSON file.");
        if (ImGui.Button("Export JSON..."))
            dialogs.SaveFileDialog("Export JSON", ".json", "BisTracker-data", ".json", (ok, path) => Transfer(ok, path, dataExport.ExportJson));
        ImGui.SameLine();
        if (ImGui.Button("Import JSON..."))
            dialogs.OpenFileDialog("Import JSON", ".json", (ok, path) => Transfer(ok, path, p => dataExport.ImportJson(p, importSettings)));
        ImGui.Checkbox("Also replace my settings when importing", ref importSettings);
        ImGui.TextDisabled("Importing adds the sets you don't have and skips the ones you already have.");
        if (dataStatus.Length > 0)
            ImGui.TextWrapped(dataStatus);
        ImGui.Spacing();
    }

    private void Transfer(bool ok, string path, Func<string, string> run)
    {
        if (!ok || string.IsNullOrEmpty(path))
            return;
        try
        {
            dataStatus = run(path);
        }
        catch (Exception e)
        {
            dataStatus = "That didn't work: " + e.Message;
            Plugin.Log.Warning(e, "Export/import failed");
        }
    }

    /// <summary>Renders the embedded CHANGELOG.md: "## x" as headings, "- " as bullets.</summary>
    private void DrawChangelog()
    {
        changelogText ??= DataExport.Changelog();
        if (changelogText.Length == 0)
        {
            ImGui.TextDisabled("No changelog in this build.");
            return;
        }

        foreach (var raw in changelogText.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith("# ") || line.Trim().Length == 0)
                continue;
            string text = line.Replace("**", string.Empty).Replace("`", string.Empty);
            if (line.StartsWith("## "))
            {
                ImGui.Spacing();
                ImGui.TextColored(Ui.Cyan, text[3..]);
            }
            else if (line.TrimStart().StartsWith("- "))
            {
                int depth = (line.Length - line.TrimStart().Length) / 2;
                ImGui.Indent(Ui.Scale(12 * (depth + 1)));
                ImGui.Bullet();
                ImGui.SameLine();
                ImGui.TextWrapped(text.TrimStart()[2..]);
                ImGui.Unindent(Ui.Scale(12 * (depth + 1)));
            }
            else
            {
                ImGui.TextWrapped(text);
            }
        }
    }

    private bool forceJobsTab;
    private bool overviewOnlyFlagged;

    /// <summary>Switches to the Jobs tab (opening a set from the overview, or the importer).</summary>
    public void ShowJobsTab() => forceJobsTab = true;

    private void DrawJobsView()
    {
        float listWidth = Ui.Scale(190);
        using (var left = ImRaii.Child("##jobs", new Vector2(listWidth, 0), true))
        {
            if (left)
                DrawJobList();
        }

        ImGui.SameLine();

        using (var right = ImRaii.Child("##detail", Vector2.Zero, false))
        {
            if (right)
            {
                if (plugin.ImportPanel.IsOpen)
                    plugin.ImportPanel.Draw();
                else
                    DrawDetail();
            }
        }
    }

    // ------------------------------------------------------------------ overview

    /// <summary>Every tracked set across all jobs: progress, flag state, and a click to open it.</summary>
    private void DrawOverview()
    {
        var rows = Config.Entries
            .Where(e => e.Sets.Count > 0)
            .OrderBy(e => JobOrder(e.Job))
            .ThenBy(e => e.Job)
            .SelectMany(e => e.Sets.Select(set => (Entry: e, Set: set)))
            .Where(x => !overviewOnlyFlagged || plugin.Flags.IsFlagged(x.Set.Id))
            .ToList();

        ImGui.Checkbox("Only flagged sets", ref overviewOnlyFlagged);
        ImGui.SameLine();
        ImGui.TextColored(Ui.Grey, "   Click a set to open it.");

        if (rows.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Ui.Grey, overviewOnlyFlagged
                ? "No sets are flagged. Use Flag items on a set's tab."
                : "No sets yet. Click Import and paste an xivgear JSON export.");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg
                                    | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY;
        using var table = ImRaii.Table("##overview", 10, flags, ImGui.GetContentRegionAvail());
        if (!table)
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(70));
        ImGui.TableSetupColumn("Set", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Compared with", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Done", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(50));
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(45));
        ImGui.TableSetupColumn("Upgr.", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(45));
        ImGui.TableSetupColumn("Melds", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(45));
        ImGui.TableSetupColumn("Avg iLvl", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(105));
        ImGui.TableSetupColumn("Flag", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(70));
        ImGui.TableSetupColumn("##delete", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(30));
        ImGui.TableHeadersRow();

        Guid? deleteSet = null;

        // Easiest set per job gets the star, like on the job page.
        var easiest = new Dictionary<string, Guid>();
        var summaries = new Dictionary<Guid, (SetSummary Summary, ComparisonSource Source)>();
        foreach (var (entry, set) in rows)
        {
            int? choice = Config.CompareSourceByJob.TryGetValue(entry.Job, out var ch) ? ch : null;
            var src = Gear.SourceFor(entry.Job, choice);
            summaries[set.Id] = (Gear.Compare(set, src), src);
        }
        foreach (var g in rows.GroupBy(r => r.Entry.Job))
        {
            if (g.Count() > 1)
                easiest[g.Key] = g.MinBy(r => summaries[r.Set.Id].Summary.Score(Config.CountOwnedAsEasier)).Set.Id;
        }

        foreach (var (entry, set) in rows)
        {
            var (sum, src) = summaries[set.Id];
            using var rowId = ImRaii.PushId(set.Id.ToString());
            float rowHeight = Ui.Scale(26);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);

            ImGui.TableNextColumn();
            Ui.GameIcon(Gear.JobIcon(entry.Job), 22);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            if (entry.Job.Equals(currentJob, StringComparison.OrdinalIgnoreCase))
                ImGui.TextColored(Ui.Green, entry.Job);
            else
                ImGui.TextUnformatted(entry.Job);

            ImGui.TableNextColumn();
            bool star = easiest.TryGetValue(entry.Job, out var best) && best == set.Id;
            if (ImGui.Selectable($"{(star ? "★ " : string.Empty)}{set.Name}##open", false, ImGuiSelectableFlags.None, new Vector2(0, rowHeight)))
            {
                SelectJob(entry.Job, set.Id);
                ShowJobsTab();
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (star)
                    ImGui.SetTooltip($"Easiest {entry.Job} set to reach from your gear.");
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Ui.Grey, src.Available ? src.ShortLabel : "(not available)");

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(sum.Matched == sum.Total ? Ui.Green : Ui.Grey, $"{sum.Matched}/{sum.Total}");

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(sum.ItemsMissing > 0 ? Ui.Red : Ui.Grey, sum.ItemsMissing.ToString());

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(sum.ItemsToUpgrade > 0 ? Ui.Orange : Ui.Grey, sum.ItemsToUpgrade.ToString());

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(sum.MateriaToMeld > 0 ? Ui.Yellow : Ui.Grey, sum.MateriaToMeld.ToString());

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{sum.EquippedAvgIlvl:0.#} → {sum.TargetAvgIlvl:0.#}");

            ImGui.TableNextColumn();
            DrawFlagToggleSmall(set);

            ImGui.TableNextColumn();
            using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Trash))
                    deleteSet = set.Id;
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Hold Ctrl to delete this set");
        }

        if (deleteSet is { } id)
        {
            Config.RemoveSet(id);
            Config.Save();
        }
    }

    /// <summary>Position in the in-game job order (tanks, healers, DPS, crafters, gatherers); unknown jobs last.</summary>
    private static int JobOrder(string job)
    {
        int i = Array.IndexOf(Ui.Jobs, job.ToUpperInvariant());
        return i >= 0 ? i : int.MaxValue;
    }

    /// <summary>Compact flag on/off for the overview (same as the set tab's Flag items button).</summary>
    private void DrawFlagToggleSmall(GearSet set)
    {
        var flags = plugin.Flags;
        bool on = flags.IsFlagged(set.Id);
        if (!flags.Available)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Ui.Grey, on ? "on" : "-");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Flagging needs the Glamour Snapshot plugin (1.8.0 or later), installed and enabled.");
            return;
        }

        int count = flags.FlaggedCount(set.Id);
        using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.75f, 0.25f, 0.25f, 0.75f), on))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Flag, on ? count.ToString() : "Off"))
                flags.SetFlagged(set.Id, !on);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(on
                ? $"Flagging {count} item(s) in Glamour Snapshot. Click to stop."
                : "Flag this set's Need item pieces in Glamour Snapshot.");
    }

    // ------------------------------------------------------------------ toolbar

    private void DrawToolbar()
    {
        bool follow = Config.FollowCurrentJob;
        if (ImGui.Checkbox("Follow current job", ref follow))
        {
            Config.FollowCurrentJob = follow;
            lastFollowedJob = string.Empty;
            Config.Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Open your current job's page automatically when you change job.");

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, "Import"))
            plugin.ImportPanel.Open(selectedJob);

        ImGui.SameLine();
        if (currentJob.Length > 0)
            ImGui.TextColored(Ui.Grey, $"Playing: {currentJob}");
        else
            ImGui.TextColored(Ui.Grey, "Not logged in - equipped gear unavailable");
    }

    // ------------------------------------------------------------------ job list

    /// <summary>Sidebar: one row per job page (with or without sets), grouped by role.</summary>
    private void DrawJobList()
    {
        var byJob = Config.Entries
            .Where(e => e.Job.Length > 0)
            .GroupBy(e => e.Job.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Sets.Count));

        if (byJob.Count == 0)
            ImGui.TextWrapped("No jobs yet. Add a job below, or click Import and paste an xivgear JSON export.");

        var unknown = byJob.Keys.Where(j => !Ui.Jobs.Contains(j)).OrderBy(j => j).ToArray();
        foreach (var (role, jobs) in Ui.Roles.Append(("Other", unknown)))
        {
            var present = jobs.Where(byJob.ContainsKey).ToList();
            if (present.Count == 0)
                continue;

            ImGui.TextColored(Ui.Grey, role);
            foreach (var job in present)
                DrawJobRow(job, byJob[job]);
            ImGui.Spacing();
        }

        ImGui.Spacing();
        DrawAddJob(byJob.Keys);
    }

    /// <summary>"Add job" dropdown: creates an empty page for a job you haven't added yet.</summary>
    private void DrawAddJob(IEnumerable<string> existing)
    {
        var have = existing.ToHashSet();
        ImGui.SetNextItemWidth(-1);
        using var combo = ImRaii.Combo("##addJob", "+ Add job");
        if (!combo)
            return;

        foreach (var (role, jobs) in Ui.Roles)
        {
            var missing = jobs.Where(j => !have.Contains(j)).ToList();
            if (missing.Count == 0)
                continue;

            ImGui.TextColored(Ui.Grey, role);
            foreach (var job in missing)
            {
                if (ImGui.Selectable($"  {job}##add{job}"))
                {
                    Config.GetOrCreateEntry(job);
                    Config.Save();
                    plugin.ImportPanel.Close();
                    SelectJob(job);
                }
            }
        }
    }

    private void DrawJobRow(string job, int setCount)
    {
        bool isCurrent = job.Equals(currentJob, StringComparison.OrdinalIgnoreCase);

        float rowHeight = Ui.Scale(24);
        float startY = ImGui.GetCursorPosY();
        if (ImGui.Selectable($"##job{job}", job == selectedJob && !plugin.ImportPanel.IsOpen, ImGuiSelectableFlags.None, new Vector2(0, rowHeight)))
        {
            plugin.ImportPanel.Close();
            SelectJob(job);
        }

        // Icon + label on top of the selectable row.
        ImGui.SameLine(Ui.Scale(4));
        ImGui.SetCursorPosY(startY + Ui.Scale(1));
        Ui.GameIcon(Gear.JobIcon(job), 22);
        ImGui.SameLine();
        ImGui.SetCursorPosY(startY + (rowHeight - ImGui.GetTextLineHeight()) / 2);
        string label = setCount > 0 ? $"{job}  ({setCount})" : job;
        if (isCurrent)
            ImGui.TextColored(Ui.Green, label);
        else
            ImGui.TextUnformatted(label);
        ImGui.SetCursorPosY(startY + rowHeight + ImGui.GetStyle().ItemSpacing.Y);
    }

    // ------------------------------------------------------------------ detail

    private void DrawDetail()
    {
        var entry = Config.EntryForJob(selectedJob);
        if (entry == null)
        {
            ImGui.TextColored(Ui.Grey, Config.Entries.Count == 0
                ? "Add a job on the left, or import an xivgear set to get started."
                : "Select a job on the left.");
            return;
        }

        if (openItem is { } open)
        {
            var set = entry.Sets.FirstOrDefault(x => x.Id == open.SetId);
            if (set != null)
            {
                int? choice = Config.CompareSourceByJob.TryGetValue(entry.Job, out var ch) ? ch : null;
                compareSource = Gear.SourceFor(entry.Job, choice);
                var slotCmp = Gear.Compare(set, compareSource).Slots.FirstOrDefault(x => x.Slot == open.Slot);
                if (slotCmp != null)
                {
                    DrawItemPage(entry, set, slotCmp);
                    return;
                }
            }
            openItem = null; // set or slot no longer exists
        }

        DrawJobHeader(entry);
        var src = DrawSourcePicker(entry.Job);

        if (entry.Sets.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped($"No {entry.Job} sets yet. Click \"Import set\" and paste an xivgear JSON export; it will be added here as a tab.");
            return;
        }

        if (!src.IsGearset && currentJob.Length > 0 && !entry.Job.Equals(currentJob, StringComparison.OrdinalIgnoreCase))
            ImGui.TextColored(Ui.Yellow, $"No {entry.Job} gear set found and you're on {currentJob}. Make a gear set for {entry.Job}, or switch job.");

        compareSource = src;
        var summaries = entry.Sets.Select(set => Gear.Compare(set, src)).ToList();
        DrawOptionRanking(entry, summaries);

        ImGui.Spacing();
        DrawSetTabs(entry, summaries);
    }

    private ComparisonSource compareSource = new();

    /// <summary>"Compare with" dropdown: a gear set for this job (default: highest item level) or currently equipped.</summary>
    private ComparisonSource DrawSourcePicker(string job)
    {
        int? choice = Config.CompareSourceByJob.TryGetValue(job, out var c) ? c : null;
        var src = Gear.SourceFor(job, choice);

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Compare with");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Ui.Scale(300));
        string preview = choice == null && src.IsGearset ? $"{src.Label} (auto)" : src.Label;
        using (var combo = ImRaii.Combo("##compareSource", preview))
        {
            if (combo)
            {
                if (ImGui.Selectable("Auto (highest item level gear set)", choice == null))
                {
                    Config.CompareSourceByJob.Remove(job);
                    Config.Save();
                }

                var forJob = Gear.GearsetsForJob(job).ToList();
                if (forJob.Count > 0)
                    ImGui.TextColored(Ui.Grey, $"{job} gear sets");
                foreach (var g in forJob)
                {
                    if (ImGui.Selectable($"{g.Label}##gs{g.Index}", choice == g.Index))
                    {
                        Config.CompareSourceByJob[job] = g.Index;
                        Config.Save();
                    }
                }

                var others = Gear.Gearsets.Where(g => !g.Job.Equals(job, StringComparison.OrdinalIgnoreCase)).ToList();
                if (others.Count > 0 && ImGui.BeginMenu("Other jobs' gear sets"))
                {
                    foreach (var g in others)
                    {
                        if (ImGui.MenuItem($"[{g.Job}] {g.Label}##gso{g.Index}", choice == g.Index))
                        {
                            Config.CompareSourceByJob[job] = g.Index;
                            Config.Save();
                        }
                    }
                    ImGui.EndMenu();
                }

                ImGui.Separator();
                if (ImGui.Selectable("Currently equipped", choice == -1))
                {
                    Config.CompareSourceByJob[job] = -1;
                    Config.Save();
                }
            }
        }

        if (!src.Available)
        {
            ImGui.SameLine();
            ImGui.TextColored(Ui.Grey, "(log in to read your gear)");
        }

        return src;
    }

    private void DrawJobHeader(BisEntry entry)
    {
        Ui.GameIcon(Gear.JobIcon(entry.Job), 28);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(entry.Sets.Count > 0 ? $"{entry.Job}  -  {entry.Sets.Count} BiS set(s)" : entry.Job);

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, "Import set"))
            plugin.ImportPanel.Open(entry.Job);

        ImGui.SameLine();
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, $"Remove {entry.Job}"))
            {
                Config.RemoveJob(entry.Job);
                Config.Save();
                selectedJob = string.Empty;
            }
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Hold Ctrl to remove the {entry.Job} page and all its sets.");
    }

    private void DrawOptionRanking(BisEntry entry, List<SetSummary> summaries)
    {
        ImGui.TextUnformatted("BiS options - easiest to reach first");

        var ranked = summaries.OrderBy(s => s.Score(Config.CountOwnedAsEasier)).ToList();
        var easiest = ranked.FirstOrDefault();

        const ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table("##ranking", 8, flags);
        if (!table)
            return;

        ImGui.TableSetupColumn("Set", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Done", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(55));
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(50));
        ImGui.TableSetupColumn("Owned", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(55));
        ImGui.TableSetupColumn("Upgrade", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(60));
        ImGui.TableSetupColumn("Melds", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(55));
        ImGui.TableSetupColumn("Avg iLvl", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(115));
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(60));
        ImGui.TableHeadersRow();

        GearSet? toDelete = null;
        foreach (var s in ranked)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            string label = s == easiest && ranked.Count > 1 ? $"★ {s.Set.Name}" : s.Set.Name;
            if (ImGui.Selectable($"{label}##rank{s.Set.Id}", s.Set.Id == selectedSet))
            {
                selectedSet = s.Set.Id;
                forceTabSet = s.Set.Id;
            }
            if (ImGui.IsItemHovered() && s == easiest && ranked.Count > 1)
                ImGui.SetTooltip("Fewest items to obtain / materia to meld from what you have now.");

            ImGui.TableNextColumn();
            ImGui.TextColored(s.Matched == s.Total ? Ui.Green : Ui.Grey, $"{s.Matched}/{s.Total}");
            ImGui.TableNextColumn();
            ImGui.TextColored(s.ItemsMissing > 0 ? Ui.Red : Ui.Grey, s.ItemsMissing.ToString());
            ImGui.TableNextColumn();
            ImGui.TextColored(s.ItemsOwned > 0 ? Ui.Cyan : Ui.Grey, s.ItemsOwned.ToString());
            ImGui.TableNextColumn();
            ImGui.TextColored(s.ItemsToUpgrade > 0 ? Ui.Orange : Ui.Grey, s.ItemsToUpgrade.ToString());
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Slots where you have the un-augmented item and only need the upgrade material.");
            ImGui.TableNextColumn();
            ImGui.TextColored(s.MateriaToMeld > 0 ? Ui.Yellow : Ui.Grey, s.MateriaToMeld.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{s.EquippedAvgIlvl:0.#} → {s.TargetAvgIlvl:0.#}");
            ImGui.TableNextColumn();

            int idx = entry.Sets.IndexOf(s.Set);
            using (ImRaii.PushId(s.Set.Id.ToString()))
            {
                using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
                {
                    if (ImGuiComponents.IconButton(FontAwesomeIcon.Trash))
                        toDelete = s.Set;
                }
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Hold Ctrl to remove this set");
                ImGui.SameLine();
                using (ImRaii.Disabled(idx <= 0))
                {
                    if (ImGuiComponents.IconButton(FontAwesomeIcon.ArrowUp))
                    {
                        entry.Sets.RemoveAt(idx);
                        entry.Sets.Insert(idx - 1, s.Set);
                        Config.Save();
                    }
                }
            }
        }

        if (toDelete != null)
        {
            Config.RemoveSet(toDelete.Id);
            Config.Save();
        }
    }

    private void DrawSetTabs(BisEntry entry, List<SetSummary> summaries)
    {
        bool onlyChanges = Config.OnlyShowChanges;
        if (ImGui.Checkbox("Only show slots that need changing", ref onlyChanges))
        {
            Config.OnlyShowChanges = onlyChanges;
            Config.Save();
        }

        ImGui.SameLine();
        ImGui.TextColored(Ui.Green, "BiS");
        ImGui.SameLine(); ImGui.TextColored(Ui.Yellow, "Re-meld");
        ImGui.SameLine(); ImGui.TextColored(Ui.Cyan, "Swap (owned)");
        ImGui.SameLine(); ImGui.TextColored(Ui.Orange, "(Upgrade)");
        ImGui.SameLine(); ImGui.TextColored(Ui.Red, "Need item");
        ImGui.SameLine(); ImGui.TextColored(Ui.Grey, "   Click a BiS item for details.");

        using var tabs = ImRaii.TabBar("##sets", ImGuiTabBarFlags.FittingPolicyScroll);
        if (!tabs)
            return;

        foreach (var s in summaries)
        {
            var flags = forceTabSet == s.Set.Id ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            if (!ImGui.BeginTabItem($"{s.Set.Name} ({s.Matched}/{s.Total})###tab{s.Set.Id}", flags))
                continue;

            selectedSet = s.Set.Id;
            DrawSet(s);
            ImGui.EndTabItem();
        }

        // "+" tab at the end: import another set for this job.
        if (ImGui.TabItemButton("+", ImGuiTabItemFlags.Trailing | ImGuiTabItemFlags.NoTooltip))
            plugin.ImportPanel.Open(entry.Job);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Import another {entry.Job} set");

        forceTabSet = null;
    }

    private void DrawSet(SetSummary s)
    {
        string setName = s.Set.Name;
        ImGui.SetNextItemWidth(Ui.Scale(260));
        if (ImGui.InputText("Set name##setName", ref setName, 128))
            s.Set.Name = setName;
        if (ImGui.IsItemDeactivatedAfterEdit())
            Config.Save();

        ImGui.SameLine();
        DrawFlagButton(s.Set);

        if (!string.IsNullOrWhiteSpace(s.Set.Description))
            ImGui.TextWrapped(s.Set.Description);

        DrawGearTable(s);
        ImGui.Spacing();
        DrawConsumableList(s.Set);
    }

    private void DrawGearTable(SetSummary s)
    {
        const ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table("##compare", 6, flags);
        if (!table)
            return;

        ImGui.TableSetupColumn("Slot", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(70));
        ImGui.TableSetupColumn(compareSource.ShortLabel, ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("##eqActions", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(92));
        ImGui.TableSetupColumn("BiS", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("##bisActions", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(92));
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(95));
        ImGui.TableHeadersRow();

        foreach (var c in s.Slots)
        {
            if (Config.OnlyShowChanges && !c.NeedsChange)
                continue;

            float rowHeight = Math.Max(Ui.Scale(Config.ShowIcons ? Config.IconSize : 0), ImGui.GetTextLineHeightWithSpacing() * 2);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
            using var rowId = ImRaii.PushId(c.Slot.ToString());

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(c.Slot.Label());

            // Equipped
            ImGui.TableNextColumn();
            if (c.Equipped == null)
            {
                ImGui.TextColored(Ui.Grey, compareSource.Available ? "(empty)" : "(not available)");
            }
            else
            {
                var info = Gear.GetItem(c.Equipped.ItemId);
                DrawItemCell(info, c.Equipped.ItemId, c.Equipped.Materia, c.MateriaToRemove, Ui.Red, c.Equipped.IsHq, null, "eq");
            }

            ImGui.TableNextColumn();
            if (c.Equipped != null)
            {
                using (ImRaii.PushId("eqBtns"))
                    DrawItemButtons(c.Equipped.ItemId, Gear.GetItem(c.Equipped.ItemId)?.Name);
            }

            // Target - only this cell is clickable (opens the item page); the icon and materia on top still show tooltips.
            ImGui.TableNextColumn();
            var bisStart = ImGui.GetCursorPos();
            if (ImGui.Selectable("##openItem", false, ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, rowHeight)))
                OpenItem(s.Set.Id, c.Slot);
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetCursorPos(bisStart);
            var targetInfo = Gear.GetItem(c.Target.ItemId);
            string? relicText = c.Target.RelicStats is { Count: > 0 } relic
                ? "Relic stats:\n" + string.Join("\n", relic.Select(kv => $"  {kv.Key}: {kv.Value}"))
                : null;
            DrawItemCell(targetInfo, c.Target.ItemId, c.Target.Materia, c.MateriaToAdd, Ui.Yellow, false, relicText, "bis");
            if (c.Status == SlotStatus.Upgrade)
                DrawUpgradeChain(c.UpgradeChain);
            else if (c.Status == SlotStatus.Missing && c.KnownRoutes.Count > 0)
                DrawKnownRoutes(c.KnownRoutes);

            ImGui.TableNextColumn();
            using (ImRaii.PushId("bisBtns"))
                DrawItemButtons(c.Target.ItemId, targetInfo?.Name);

            // Status
            ImGui.TableNextColumn();
            string statusText = StatusLabel(c);
            ImGui.TextColored(Ui.StatusColor(c.Status), statusText);
            if (c.HaveUpgraded && ImGui.IsItemHovered())
            {
                uint upId = c.Status == SlotStatus.Owned ? c.OwnedUpgradedItemId : c.Equipped?.ItemId ?? 0;
                string upName = Gear.GetItem(upId)?.Name ?? "an upgraded version";
                ImGui.SetTooltip(
                    $"You have {upName}, an upgraded version of {targetInfo?.Name ?? "the BiS item"}.\n" +
                    "It counts as having this BiS piece" +
                    (c.Status == SlotStatus.Owned ? " - it's in your bags, swap it in." :
                     c.Status == SlotStatus.MateriaDiff ? ", but the materia differs:\n" +
                        "Meld:   " + (c.MateriaToAdd.Count > 0 ? string.Join(", ", c.MateriaToAdd.Select(Gear.MateriaLabel)) : "-") + "\n" +
                        "Remove: " + (c.MateriaToRemove.Count > 0 ? string.Join(", ", c.MateriaToRemove.Select(Gear.MateriaLabel)) : "-")
                     : "."));
            }
            else if (c.Status == SlotStatus.MateriaDiff && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(
                    "Meld:   " + (c.MateriaToAdd.Count > 0 ? string.Join(", ", c.MateriaToAdd.Select(Gear.MateriaLabel)) : "-") + "\n" +
                    "Remove: " + (c.MateriaToRemove.Count > 0 ? string.Join(", ", c.MateriaToRemove.Select(Gear.MateriaLabel)) : "-"));
            }
            else if (c.Status == SlotStatus.Owned && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("This item is in your inventory, armoury chest or saddlebag.");
            }
            else if (c.Status == SlotStatus.Upgrade)
            {
                if (ImGui.IsItemHovered())
                {
                    string baseName = Gear.GetItem(c.UpgradeFromItemId)?.Name ?? c.UpgradeFromItemId.ToString();
                    ImGui.SetTooltip(
                        $"You have {baseName} ({(c.UpgradeFromEquipped ? (compareSource.IsGearset ? "in this gear set" : "equipped") : "in your inventory")}).\n" +
                        (c.UpgradeChain.Count > 1 ? $"{c.UpgradeChain.Count} exchanges get you to {targetInfo?.Name}:\n" : "Exchange:\n") +
                        string.Join("\n", c.UpgradeChain.Select((r, i) => $"  {i + 1}. {RouteText(r)}")) +
                        "\nMateria is lost when exchanging - meld again afterwards.");
                }
                ImGui.TextColored(Ui.Grey, c.UpgradeFromEquipped ? (compareSource.IsGearset ? "in gear set" : "equipped") : "in bags");
            }
        }
    }

    /// <summary>
    /// Plain list under the gear table of the non-gear items the set says to carry
    /// (xivgear exports specify food). Hidden when the set lists none.
    /// </summary>
    private void DrawConsumableList(GearSet set)
    {
        if (set.Food == 0)
            return;

        ImGui.Spacing();
        const ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table("##alsoBring", 4, flags);
        if (!table)
            return;

        // Same widths as the gear table's Slot / actions columns so both tables line up.
        ImGui.TableSetupColumn("Also bring", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(70));
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("##bringActions", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(92));
        ImGui.TableSetupColumn("In bags", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(95));
        ImGui.TableHeadersRow();

        DrawConsumableRow("Food", set.Food, "food");
    }

    /// <summary>One row sized like a gear row: icon at the normal item size, name + item level, buttons, bag count.</summary>
    private void DrawConsumableRow(string label, uint itemId, string id)
    {
        using var rowId = ImRaii.PushId(id);
        var info = Gear.GetItem(itemId);
        int count = Gear.OwnedCount(itemId);

        // Match the height of a gear row (icon size or two text lines, whichever is taller).
        float minHeight = Math.Max(Ui.Scale(Config.ShowIcons ? Config.IconSize : 0), ImGui.GetTextLineHeightWithSpacing() * 2);
        ImGui.TableNextRow(ImGuiTableRowFlags.None, minHeight);

        ImGui.TableNextColumn();
        ImGui.TextUnformatted(label);

        ImGui.TableNextColumn();
        DrawItemCell(info, itemId, new List<uint>(), new List<uint>(), Ui.Yellow, true, null, id);

        ImGui.TableNextColumn();
        DrawItemButtons(itemId, info?.Name);

        ImGui.TableNextColumn();
        ImGui.TextColored(count > 0 ? Ui.Green : Ui.Red, count > 0 ? $"x{count}" : "none");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Total in your inventory, armoury chest and saddlebag (NQ + HQ).");
    }

    /// <summary>"Base + token xN -> result" for one exchange.</summary>
    private string RouteText(UpgradeRoute r)
    {
        string text = Gear.GetItem(r.BaseItemId)?.Name ?? $"#{r.BaseItemId}";
        foreach (var (id, count) in r.OtherCosts)
        {
            string costName = id == 0 ? "currency" : Gear.GetItem(id)?.Name ?? $"#{id}";
            text += $" + {costName}" + (count > 1 ? $" x{count}" : string.Empty);
        }
        text += $" -> {Gear.GetItem(r.ResultItemId)?.Name ?? $"#{r.ResultItemId}"}";
        if (!string.IsNullOrWhiteSpace(r.ShopName))
            text += $"  ({r.ShopName})";
        return text;
    }

    /// <summary>Under the BiS item: what you trade and which upgrade items you still need.</summary>
    private void DrawUpgradeChain(List<UpgradeRoute> chain)
    {
        if (chain.Count == 0)
            return;

        string from = Gear.GetItem(chain[0].BaseItemId)?.Name ?? $"#{chain[0].BaseItemId}";
        ImGui.TextColored(Ui.Orange, chain.Count > 1
            ? $"↑ {chain.Count} trades from {from}"
            : $"↑ trade in {from}");

        // Upgrade materials across the chain, with how many you hold.
        var needs = chain.SelectMany(r => r.OtherCosts)
            .Where(c => c.ItemId != 0) // currencies are listed in the tooltip only
            .GroupBy(c => c.ItemId)
            .Select(g => (ItemId: g.Key, Count: g.Sum(x => Math.Max(1, x.Count))));
        foreach (var (id, count) in needs)
        {
            var info = Gear.GetItem(id);
            int have = Gear.OwnedCount(id);
            if (Config.ShowIcons && Config.ShowMateriaIcons && info != null)
            {
                Ui.GameIcon(info.Icon, 18);
                ImGui.SameLine(0, Ui.Scale(3));
            }
            ImGui.TextColored(have >= count ? Ui.Green : Ui.Red,
                $"+ {info?.Name ?? $"#{id}"}  {have}/{count}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(have >= count ? "You have enough of this upgrade item." : "You still need this upgrade item.");
        }
    }

    /// <summary>Under a missing BiS item: the exchanges that would produce it.</summary>
    private void DrawKnownRoutes(IReadOnlyList<UpgradeRoute> routes)
    {
        var r = routes[0];
        string from = Gear.GetItem(r.BaseItemId)?.Name ?? $"#{r.BaseItemId}";
        ImGui.TextColored(Ui.Grey, routes.Count > 1
            ? $"⇄ also via trade ({routes.Count} routes)"
            : $"⇄ also via trade from {from}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("You don't have the item to trade in yet. Known exchanges:\n" +
                             string.Join("\n", routes.Take(6).Select(x => "  " + RouteText(x))));
    }

    /// <summary>
    /// "Flag items" toggle: marks this set's still-needed items with Glamour Snapshot's red dot
    /// in the loot window, Market board and vendors. Lit while flagged.
    /// </summary>
    private void DrawFlagButton(GearSet set)
    {
        var flags = plugin.Flags;
        bool available = flags.Available;
        bool on = flags.IsFlagged(set.Id);

        if (!available)
        {
            using (ImRaii.Disabled())
                ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Flag, on ? "Flagged (waiting for Glamour Snapshot)" : "Flag items");
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Needs the Glamour Snapshot plugin (1.8.0 or later), installed and enabled.\n" +
                                 "It draws the red dots in the loot window, Market board and vendors.");
            return;
        }

        int count = flags.FlaggedCount(set.Id);
        string label = on
            ? (count > 0 ? $"Flagging {count} item{(count == 1 ? "" : "s")}" : "Flagged - nothing needed")
            : "Flag items";

        using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.75f, 0.25f, 0.25f, 0.75f), on))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Flag, label))
                flags.SetFlagged(set.Id, !on);
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(on
                ? "Glamour Snapshot marks the items you still need for this set with a red dot\n" +
                  "in the loot window, Market board and vendors. Items drop off as you get them.\nClick to stop."
                : "Mark this set's \"Need item\" pieces (and the base item of upgraded pieces)\n" +
                  "with Glamour Snapshot's red dot in the loot window, Market board and vendors.");
        }
    }

    private static string StatusLabel(SlotComparison c)
    {
        string text = Ui.StatusText(c.Status);
        if (!c.HaveUpgraded)
            return text;
        return c.Status switch
        {
            SlotStatus.Match => "BiS (upgraded)",
            SlotStatus.MateriaDiff => "Re-meld (upgraded)",
            SlotStatus.Owned => "Swap (upgraded)",
            _ => text,
        };
    }

    // ------------------------------------------------------------------ item page

    /// <summary>
    /// Page for one gear slot: the BiS item large, bigger buttons, and the materia needed
    /// (full names, how many you have in your bags) - plus what's in your gear set now.
    /// </summary>
    private void DrawItemPage(BisEntry entry, GearSet set, SlotComparison c)
    {
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ArrowLeft, "Back"))
        {
            openItem = null;
            return;
        }
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Grey, $"{entry.Job}  /  {set.Name}  /  {c.Slot.Label()}");
        ImGui.Separator();
        ImGui.Spacing();

        // Item header: big icon, larger name, item level, status
        var info = Gear.GetItem(c.Target.ItemId);
        Ui.ItemIcon(info, 64);
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.SetWindowFontScale(1.35f);
            ImGui.TextUnformatted(info?.Name ?? $"Unknown item #{c.Target.ItemId}");
            ImGui.SetWindowFontScale(1f);
            if (info != null)
                ImGui.TextColored(Ui.Grey, $"Item level {info.ItemLevel}  -  {c.Slot.Label()}");
            ImGui.TextColored(Ui.StatusColor(c.Status), StatusLabel(c));
        }

        ImGui.Spacing();
        DrawBigItemButtons(c.Target.ItemId, info?.Name, "target", 34);

        if (c.Status == SlotStatus.Upgrade)
        {
            ImGui.Spacing();
            DrawUpgradeChain(c.UpgradeChain);
        }
        else if (c.Status == SlotStatus.Missing && c.KnownRoutes.Count > 0)
        {
            ImGui.Spacing();
            DrawKnownRoutes(c.KnownRoutes);
        }

        // Materia: what's still needed, what's already melded, what to take off
        var toMeld = c.MateriaToAdd;
        var melded = new List<uint>(c.Target.Materia);
        foreach (var m in toMeld)
            melded.Remove(m);

        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("Materia needed");
        ImGui.Separator();
        if (c.Target.Materia.Count == 0)
            ImGui.TextColored(Ui.Grey, "This BiS item has no materia.");
        else if (toMeld.Count == 0)
            ImGui.TextColored(Ui.Green, "All materia already melded.");
        else
            DrawMateriaTable("toMeld", toMeld, Ui.Yellow);

        if (melded.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Ui.Grey, "Already melded");
            DrawMateriaTable("melded", melded, Ui.Green, showBags: false);
        }

        if (c.MateriaToRemove.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Ui.Grey, "Remove from your current item");
            DrawMateriaTable("remove", c.MateriaToRemove, Ui.Red, showBags: false);
        }

        // What you have now
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted($"In {compareSource.ShortLabel}");
        ImGui.Separator();
        if (c.Equipped == null)
        {
            ImGui.TextColored(Ui.Grey, compareSource.Available ? "(empty slot)" : "(not available)");
        }
        else
        {
            var eqInfo = Gear.GetItem(c.Equipped.ItemId);
            DrawItemCell(eqInfo, c.Equipped.ItemId, c.Equipped.Materia, c.MateriaToRemove, Ui.Red, c.Equipped.IsHq, null, "pageEq");
            ImGui.SameLine();
            using (ImRaii.PushId("pageEqBtns"))
                DrawItemButtons(c.Equipped.ItemId, eqInfo?.Name);
        }
    }

    /// <summary>One row per distinct materia: icon, full stat name, materia name, count, bags, buttons.</summary>
    private void DrawMateriaTable(string id, List<uint> materia, Vector4 color, bool showBags = true)
    {
        var grouped = materia.GroupBy(m => m).Select(g => (Id: g.Key, Count: g.Count())).ToList();

        const ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table($"##materia{id}", showBags ? 5 : 4, flags);
        if (!table)
            return;

        ImGui.TableSetupColumn("Materia", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Stat", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Count", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(50));
        if (showBags)
            ImGui.TableSetupColumn("In bags", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(70));
        ImGui.TableSetupColumn("##materiaButtons", ImGuiTableColumnFlags.WidthFixed, Ui.Scale(120));
        ImGui.TableHeadersRow();

        foreach (var (mId, count) in grouped)
        {
            using var row = ImRaii.PushId((int)mId);
            var mItem = Gear.GetItem(mId);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, Ui.Scale(34));

            ImGui.TableNextColumn();
            Ui.ItemIcon(mItem, 30);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(mItem?.Name ?? $"#{mId}");

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(color, Gear.MateriaLabelFull(mId));

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"x{count}");

            if (showBags)
            {
                int have = Gear.OwnedCount(mId);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(have >= count ? Ui.Green : Ui.Red, $"{have}");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"You have {have} in your inventory, armoury chest and saddlebag.");
            }

            ImGui.TableNextColumn();
            DrawBigItemButtons(mId, mItem?.Name, "m", 30, iconOnly: true);
        }
    }

    /// <summary>Larger Allagan Tools / copy name / link in chat buttons. Height is unscaled (Dalamud scales it).</summary>
    private void DrawBigItemButtons(uint itemId, string? name, string id, float height, bool iconOnly = false)
    {
        using var ids = ImRaii.PushId($"big{id}");
        bool atLoaded = ItemActions.AllaganToolsLoaded;

        using (ImRaii.Disabled(!atLoaded))
        {
            bool clicked = iconOnly
                ? ImGuiComponents.IconButton(FontAwesomeIcon.InfoCircle, new Vector2(height, height))
                : ImGuiComponents.IconButtonWithText(FontAwesomeIcon.InfoCircle, "More information (Allagan Tools)", new Vector2(0, height));
            if (clicked)
                ItemActions.OpenMoreInfo(itemId);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(atLoaded ? "Open in Allagan Tools (More Information)" : "Allagan Tools is not installed or not loaded");

        ImGui.SameLine();
        using (ImRaii.Disabled(string.IsNullOrEmpty(name)))
        {
            bool clicked = iconOnly
                ? ImGuiComponents.IconButton(FontAwesomeIcon.Copy, new Vector2(height, height))
                : ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, "Copy name", new Vector2(0, height));
            if (clicked)
                ItemActions.CopyName(name!);
        }
        if (iconOnly && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Copy name");

        ImGui.SameLine();
        bool linkClicked = iconOnly
            ? ImGuiComponents.IconButton(FontAwesomeIcon.Link, new Vector2(height, height))
            : ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Link, "Link in chat", new Vector2(0, height));
        if (linkClicked)
            ItemActions.LinkInChat(itemId);
        if (iconOnly && ImGui.IsItemHovered())
            ImGui.SetTooltip("Link in chat");
    }

    /// <summary>"More info (Allagan Tools)", "Copy name" and "Link in chat" buttons.</summary>
    private void DrawItemButtons(uint itemId, string? name)
    {
        bool atLoaded = ItemActions.AllaganToolsLoaded;
        using (ImRaii.Disabled(!atLoaded))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.InfoCircle))
                ItemActions.OpenMoreInfo(itemId);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(atLoaded ? "Open in Allagan Tools (More Information)" : "Allagan Tools is not installed or not loaded");

        ImGui.SameLine(0, Ui.Scale(4));
        using (ImRaii.Disabled(string.IsNullOrEmpty(name)))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Copy))
                ItemActions.CopyName(name!);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Copy item name");

        ImGui.SameLine(0, Ui.Scale(4));
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Link))
            ItemActions.LinkInChat(itemId);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Link in chat (puts the item link in your chat box)");
    }

    /// <summary>Right-click menu on an item cell with the same actions.</summary>
    private void ItemContextMenu(string popupId, uint itemId, string? name, Action? extraMenu = null)
    {
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup(popupId);

        using var popup = ImRaii.Popup(popupId);
        if (!popup)
            return;

        if (name != null)
            ImGui.TextColored(Ui.Grey, name);
        using (ImRaii.Disabled(!ItemActions.AllaganToolsLoaded))
        {
            if (ImGui.Selectable("More information (Allagan Tools)"))
                ItemActions.OpenMoreInfo(itemId);
        }
        using (ImRaii.Disabled(string.IsNullOrEmpty(name)))
        {
            if (ImGui.Selectable("Copy name"))
                ItemActions.CopyName(name!);
        }
        if (ImGui.Selectable("Link in chat"))
            ItemActions.LinkInChat(itemId);

        extraMenu?.Invoke();
    }

    private void DrawItemCell(ItemInfo? info, uint itemId, List<uint> materia, List<uint> highlight, Vector4 highlightColor, bool hq, string? extraTooltip, string ctxId, Action? extraMenu = null)
    {
        ImGui.BeginGroup();
        if (Config.ShowIcons)
        {
            Ui.ItemIcon(info, Config.IconSize, hq, extraTooltip);
            ImGui.SameLine();
        }

        using (ImRaii.Group())
        {
            string name = info?.Name ?? $"Unknown item #{itemId}";
            ImGui.TextUnformatted(hq ? $"{name} {SeIconChar.HighQuality.ToIconString()}" : name);
            if (info != null)
            {
                ImGui.SameLine();
                ImGui.TextColored(Ui.Grey, $"i{info.ItemLevel}");
            }

            if (materia.Count > 0)
            {
                // Highlight materia that differ (each listed id highlighted once).
                var pending = new List<uint>(highlight);
                for (int i = 0; i < materia.Count; i++)
                {
                    if (i > 0)
                        ImGui.SameLine(0, Ui.Scale(8));

                    int pi = pending.IndexOf(materia[i]);
                    bool diff = pi >= 0;
                    if (diff)
                        pending.RemoveAt(pi);

                    var mInfo = Gear.GetItem(materia[i]);
                    using (ImRaii.Group())
                    {
                        if (Config.ShowIcons && Config.ShowMateriaIcons && mInfo != null)
                        {
                            Ui.GameIcon(mInfo.Icon, 18);
                            ImGui.SameLine(0, Ui.Scale(2));
                        }
                        ImGui.TextColored(diff ? highlightColor : Ui.Grey, Gear.MateriaLabel(materia[i]));
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(mInfo?.Name ?? materia[i].ToString());
                }
            }
        }

        ImGui.EndGroup();
        ItemContextMenu($"##ctx{ctxId}", itemId, info?.Name, extraMenu);
    }
}
