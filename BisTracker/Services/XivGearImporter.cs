using System;
using System.Collections.Generic;
using System.Text.Json;
using BisTracker.Models;

namespace BisTracker.Services;

public sealed class ImportResult
{
    public string SheetName { get; init; } = string.Empty;
    public string Job { get; init; } = string.Empty;
    public List<GearSet> Sets { get; init; } = new();

    /// <summary>Sets that couldn't be read (name + reason); the rest still import.</summary>
    public List<string> Skipped { get; init; } = new();
}

/// <summary>
/// Parses xivgear.app exports. Accepts:
///  - a single set export   { "name": ..., "items": { "Weapon": {...}, ... }, "job": "RPR" }
///  - a whole sheet export  { "name": ..., "job": "RPR", "sets": [ {set}, {set}, ... ] }
///  - a plain JSON array of sets
/// </summary>
public static class XivGearImporter
{
    public static ImportResult Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new FormatException("Nothing to import - paste xivgear JSON first.");

        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
        var root = doc.RootElement;

        var sets = new List<GearSet>();
        var skipped = new List<string>();
        string sheetName = string.Empty;
        string sheetJob = string.Empty;

        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in root.EnumerateArray())
                TryAddSet(el, string.Empty, sets, skipped);
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            sheetName = GetString(root, "name");
            sheetJob = GetString(root, "job");

            if (root.TryGetProperty("sets", out var setsEl) && setsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in setsEl.EnumerateArray())
                    TryAddSet(el, sheetJob, sets, skipped);
            }
            else if (root.TryGetProperty("items", out _))
            {
                TryAddSet(root, sheetJob, sets, skipped);
            }
            else
            {
                throw new FormatException("JSON has neither \"items\" nor \"sets\" - is this an xivgear export?");
            }
        }
        else
        {
            throw new FormatException("Expected a JSON object or array.");
        }

        if (sets.Count == 0)
        {
            throw new FormatException(skipped.Count > 0
                ? "No set could be read: " + string.Join("; ", skipped)
                : "No gear sets were found in the JSON.");
        }

        if (string.IsNullOrEmpty(sheetJob))
            sheetJob = sets[0].Job;
        if (string.IsNullOrEmpty(sheetName))
            sheetName = sets.Count == 1 ? sets[0].Name : $"{sheetJob} BiS";

        return new ImportResult { SheetName = sheetName, Job = sheetJob, Sets = sets, Skipped = skipped };
    }

    /// <summary>Reads one set; a broken set is skipped and reported instead of failing the whole import.</summary>
    private static void TryAddSet(JsonElement el, string fallbackJob, List<GearSet> into, List<string> skipped)
    {
        try
        {
            AddSet(el, fallbackJob, into);
        }
        catch (Exception ex)
        {
            string name = el.ValueKind == JsonValueKind.Object ? GetString(el, "name") : string.Empty;
            skipped.Add($"{(name.Length > 0 ? name : "unnamed set")}: {ex.Message}");
            Plugin.Log.Warning(ex, $"Skipped set \"{name}\" while importing xivgear JSON");
        }
    }

    private static void AddSet(JsonElement el, string fallbackJob, List<GearSet> into)
    {
        if (el.ValueKind != JsonValueKind.Object)
            return;
        if (el.TryGetProperty("isSeparator", out var sep) && sep.ValueKind == JsonValueKind.True)
            return;
        if (!el.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Object)
            return;

        var set = new GearSet
        {
            Name = GetString(el, "name") is { Length: > 0 } n ? n : "Unnamed set",
            Job = (GetString(el, "job") is { Length: > 0 } j ? j : fallbackJob).ToUpperInvariant(),
            Description = GetString(el, "description"),
            Level = (int)(GetNumber(el, "level") ?? 0),
            Food = (uint)Math.Max(0, GetNumber(el, "food") ?? 0),
        };

        foreach (var prop in items.EnumerateObject())
        {
            if (!Enum.TryParse<GearSlot>(prop.Name, true, out var slot))
                continue; // unknown slot names are ignored
            if (prop.Value.ValueKind != JsonValueKind.Object)
                continue;
            long rawId = GetNumber(prop.Value, "id") ?? 0;
            if (rawId <= 0)
                continue; // empty slot ("id": null / -1 / missing)
            uint itemId = (uint)rawId;

            var item = new SetItem { ItemId = itemId };

            if (prop.Value.TryGetProperty("materia", out var mats) && mats.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in mats.EnumerateArray())
                {
                    if (m.ValueKind != JsonValueKind.Object)
                        continue; // null = empty materia slot
                    long materiaId = GetNumber(m, "id") ?? 0;
                    if (materiaId > 0)
                        item.Materia.Add((uint)materiaId);
                }
            }

            if (prop.Value.TryGetProperty("relicStats", out var relic) && relic.ValueKind == JsonValueKind.Object)
            {
                item.RelicStats = new Dictionary<string, int>();
                foreach (var stat in relic.EnumerateObject())
                {
                    long v = AsNumber(stat.Value) ?? 0;
                    if (v > 0)
                        item.RelicStats[stat.Name] = (int)v;
                }
            }

            set.Items[slot] = item;
        }

        if (set.Items.Count > 0)
            into.Add(set);
    }

    /// <summary>
    /// Null-safe number read. JsonElement.TryGetInt32 etc. THROW on null/strings instead of returning false,
    /// and xivgear exports contain nulls (e.g. "food": null, empty materia slots), so always go through this.
    /// </summary>
    private static long? GetNumber(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) ? AsNumber(v) : null;

    private static long? AsNumber(JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                if (v.TryGetInt64(out var l))
                    return l;
                if (v.TryGetDouble(out var d))
                    return (long)Math.Round(d);
                return null;
            case JsonValueKind.String:
                return long.TryParse(v.GetString(), out var p) ? p : null;
            default:
                return null; // null, true/false, objects, arrays
        }
    }

    private static string GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
}
