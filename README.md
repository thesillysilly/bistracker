# BiS Tracker (Dalamud plugin)

Import best-in-slot gear sets from [xivgear.app](https://xivgear.app) and see, side by side, what you have equipped versus what each BiS set wants, including materia.

## Features

- **Import xivgear JSON.** Paste a single-set export or a whole-sheet export (every set comes in at once, separators skipped), then pick which sets to keep. The plugin makes no network requests; you copy the JSON from xivgear yourself.
- **Overview tab.** Next to the Jobs tab, one table lists every tracked set across all your jobs. It shows progress, what still needs doing and whether the set is flagged. Click a set to open it, or tick "Only flagged sets".
- **One page per job.** Every set you import for a job (relic, non-relic, 2.50 vs. 2.49 GCD, prog vs. reclear, and so on) appears as a tab on that job's page. New imports for the job are added as more tabs, and the "+" tab imports another set.
- **Compares against your gear sets.** Each job page compares the BiS sets against that job's in-game gear set (the highest item level one by default), so you don't need to be on that job. The "Compare with" dropdown lets you choose a different gear set, or what you're wearing right now.
- **Add a job without importing.** "+ Add job" at the bottom of the sidebar creates an empty page for a job (for example SGE). You can import sets into it later.
- **Ranking by ease.** On each job page, the sets are sorted by how easy they are to reach from your current gear, and the easiest one is marked with ★:
  - **Need**: items you don't own anywhere (weighted heaviest)
  - **Owned**: the right item is already in your bags, armoury chest or saddlebag, so you only need to swap it in
  - **Melds**: materia still to meld
- **Side-by-side comparison.** For each slot, the table shows Equipped and BiS with item names, item levels and materia (short, for example `CRT +54`; hover an item for the full list, such as `Critical Hit +54`). Materia that differs is highlighted, and hovering shows exactly what to meld and what to remove.
  - Rings are matched in either order, so having your rings on the "wrong" finger doesn't count as a change.
  - Materia is compared as a set, so the meld order doesn't matter.
- **Job list sidebar.** Jobs are grouped by role, each shown with its job icon and number of sets. Click a job to open its page.
- **Follow current job.** When this is on, the window opens your current job's page whenever you change gearset.
- **Item images.** Game icons appear for every equipped and BiS item (20 to 56 px, adjustable in settings), plus materia icons. Hovering an item shows a large preview with its name, item level and materia slots, and the import preview shows an icon strip of each set.
- An option to show only the slots that still need changing.
- **Item page.** Click the BiS item in a row to open a page for that slot. It shows the BiS item larger, bigger Allagan Tools, copy-name and link-in-chat buttons, and the materia you still need with full names, counts and how many you have in your bags.
- **Upgrade routes from the game's exchange data.** When the plugin loads, it reads every exchange shop in the game data (the SpecialShop sheet) and records each trade that takes in a piece of gear and gives back a piece of gear. "Bygone Brass Choker of Slaying + upgrade item → Augmented Bygone Brass Choker of Slaying" is one example.
  - If you have the input item (equipped or in your bags), the slot shows **(Upgrade)** in orange, along with "↑ trade in …". Each upgrade item is listed with how many you have against how many you need (for example `+ Twine 0/1` in red).
  - It follows routes up to 4 trades deep, so multi-step exchanges are found too.
  - If you don't have the input yet, a grey "⇄ also via trade from …" line shows that the route exists.
  - This works in every client language and doesn't rely on the word "Augmented". In the first second after loading, before the data is read, it falls back to matching names. The settings menu shows how many routes were found.
- **Also bring.** Below the gear table, a table with rows the same size as gear rows lists the non-gear items the set says to carry. xivgear exports specify food. Each line shows the item's icon, its name, how many you have in your bags, and the item buttons. The list is hidden when the set has none.
- **Item buttons next to both the equipped item and the BiS item (and on food).**
  - ⓘ opens the item in Allagan Tools' More Information window. It runs Allagan Tools' `/moreinfo <id>` command and is greyed out if Allagan Tools isn't loaded.
  - The copy button copies the item name.
  - The link button puts the item link into your chat box, the same as the game's own "Link" option.
  - Right-clicking any equipped item, BiS item or food gives the same options.

## Flag items (with Glamour Snapshot)

If you also use the **Glamour Snapshot** plugin (version 1.8.0 or later), each BiS set has a **Flag items** button.
While a set is flagged, Glamour Snapshot puts its red dot on the items you still need for it in the loot window,
the Market board and vendor and exchange windows.

- **What's flagged:** Need item pieces. If a piece is an upgraded version (Augmented), its base item is flagged too, because vendors sell the base. Swap (owned) and Upgrade slots aren't flagged.
- **Kept current:** the list is updated every couple of seconds, so pieces drop off as you get them.
- **Turning it off:** click the button again. Glamour Snapshot's Settings tab also lists every flagged set with a Clear button.
- **Privacy:** the two plugins talk through local Dalamud IPC on your computer. Nothing goes online.

## Settings and your data

The **Settings** tab holds the display and ranking options, the Glamour Snapshot status and the changelog.

- **Export JSON...** saves every job, set and setting to one file.
- **Import JSON...** adds the sets from such a file that you don't have yet and skips the rest. Tick "Also replace my settings when importing" to bring the settings over too.
- Everything stays on your computer. Your data is saved in `%APPDATA%\XIVLauncher\pluginConfigs\BisTracker.json`, and the Settings tab shows the exact path.

## Commands

| Command | Action |
|---|---|
| `/bis` | Toggle main window |
| `/bis import` | Open the tracker on the import screen |

## Getting the JSON from xivgear

In xivgear, open your sheet, then choose **Export → JSON** for a single set or for the entire sheet, and copy it. In the plugin, click **Import** (the import screen opens inside the tracker), then **Paste from clipboard**.

## Building

Requirements: the .NET SDK version that current Dalamud targets (see the Dalamud plugin docs) and XIVLauncher with Dalamud installed (the SDK finds Dalamud's assemblies from your XIVLauncher install). If the SDK version complains, check the `Dalamud.NET.Sdk` version on NuGet and update the `Sdk="Dalamud.NET.Sdk/x.y.z"` line in `BisTracker.csproj` to match the current API level.

```
dotnet build -c Release
```

Output: `BisTracker/bin/x64/Release/BisTracker/latest.zip` and `BisTracker.dll`.

### Load as a dev plugin
1. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add the full path to `BisTracker/bin/x64/Release/BisTracker.dll`, then save.
2. `/xlplugins` → **Dev Tools → Installed Dev Plugins** → enable **BiS Tracker**.

## Project layout

```
BisTracker/
  Plugin.cs                 entry point, services, /bis command
  Configuration.cs          saved entries + UI settings
  Models/GearModels.cs      BisEntry → GearSet → SetItem, slot mapping
  Services/XivGearImporter  xivgear JSON parsing (no network access)
  Services/GearService      equipped gear, owned items, materia lookup, comparison, upgrades & scoring
  Services/UpgradeIndex     upgrade routes built from the exchange (SpecialShop) data
  Services/FlagSync         keeps Glamour Snapshot's flags in step with the sets you flagged
  Services/GlamourSnapshotIpc  calls Glamour Snapshot's flag API
  Services/DataExport       export / import JSON, embedded changelog
  Services/ItemActions      Allagan Tools /moreinfo, copy item name, link in chat
  Windows/MainWindow        filter, entry list, ranking, comparison table
  Windows/ImportPanel       import screen inside the tracker (paste JSON, choose job)
samples/                    the example RPR set
```

## Notes

- Relic weapons are matched by item ID only. The relic stat allocation from xivgear is shown in a tooltip but isn't checked against your weapon.
- Food is displayed but isn't compared.
- Retainer inventories aren't scanned for the "Owned" check.
