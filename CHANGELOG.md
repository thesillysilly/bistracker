# Changelog

## 1.7.0
- New **Settings** tab, next to Jobs and Overview. Everything from the old cog menu moved here, and the cog is gone.
  - **About:** the version, where your data is saved, and this changelog.
  - **Display**, **Ranking** and **Upgrade routes**.
  - **Glamour Snapshot:** whether it's connected, how many sets are flagged, and "Stop flagging all".
- **Your data:** Export JSON and Import JSON, like Glamour Snapshot.
  - Export saves every job, set and setting to one file.
  - Import adds the sets you don't have and skips the ones you already have.
  - "Also replace my settings when importing" brings your settings over too.
- Fixed: a deleted set could still show in the Overview. Saved data from before 1.2.0 could hold more than one entry for the same job. The Jobs page only showed the first, so sets in the others couldn't be seen or deleted there. Those entries are now combined into one per job when the plugin loads.
- Deleting a set removes it wherever it's saved and stops flagging it. Removing a job removes all of its sets.
- The Overview has a delete button on each set (hold Ctrl).

## 1.6.0
- Two tabs at the top of the window: **Jobs** (the per-job view) and a new **Overview**.
- Overview lists every tracked set across all jobs in one table. Each row shows the job icon, the set name, what it's compared with, done slots, Need, Upgrade, melds and average item level, with a flag toggle.
  - The easiest set for each job is marked with ★.
  - Click a set to open it on its job page.
  - "Only flagged sets" shows just the sets you're flagging in Glamour Snapshot.
- Opening the importer switches to the Jobs tab.

## 1.5.2
- Flag items also flags the base item of an upgraded piece you need. If the BiS set wants "Augmented Bygone Brass Brais" and you have neither version, "Bygone Brass Brais" is flagged too, because that's what vendors sell. The base comes from the game's exchange data.

## 1.5.1
- Flag items marks only "Need item" pieces now. Swap (owned) items, Upgrade items and upgrade materials are no longer flagged.

## 1.5.0
- **Flag items** button on every BiS set. Glamour Snapshot (1.8.0 or later) marks the items you still need for that set with its red dot in the loot window, Market board and vendor windows.
  - Flagged: Need item, Swap (owned) and Upgrade slots, plus the upgrade materials for Upgrade slots.
  - The list updates every couple of seconds, so items drop off as you get them.
  - Flags stay in Glamour Snapshot until you unflag the set. Its Settings tab lists them with a Clear button.
  - Without Glamour Snapshot, the button is greyed out and explains why.
- Talks to Glamour Snapshot through local Dalamud IPC only, with no network requests.

## 1.4.6
- Only the BiS item cell is clickable now. Clicking anywhere else in the row, including your gear set's item and the Slot column, does nothing. The mouse cursor turns into a hand over the BiS cell.

## 1.4.5
- Rolled back 1.4.2–1.4.4: the table shows short materia names again ("CRT +54"), as in 1.4.1.
- Gear rows are clickable. Clicking a row opens a page for that slot inside the tracker, with a Back button:
  - the BiS item with a large icon, a larger name, its item level and its status
  - bigger buttons: More information (Allagan Tools), Copy name, Link in chat
  - "Materia needed": each materia with its full name (for example "Critical Hit +54"), how many you need, how many you have in your bags, and its own buttons
  - "Already melded" and "Remove from your current item" lists
  - the upgrade route, when there is one
  - what's in that slot of your gear set now
- Opening the importer or switching job closes the item page.

## 1.4.1
- Fixed: a slot showed "Need item" when you already had an upgraded version of the BiS item. For example, Augmented Bygone Brass Brais equipped while the set lists Bygone Brass Brais.
  - An upgraded version (found from the exchange data, up to 4 trades deep) now counts as having the BiS piece. The slot shows "BiS (upgraded)", or "Re-meld (upgraded)" if the materia differs.
  - If the upgraded version is in your bags instead, the slot shows "Swap (upgraded)".
  - Rings: an upgraded ring also counts when matching rings on either hand.

## 1.4.0
- The importer is no longer a separate floating window. It opens inside the tracker, on the right side in place of the job page, with a Back button.
- After importing, the tracker returns to the job page with the new set's tab selected.
- Clicking a job in the sidebar, or adding one, leaves the import screen.
- `/bis import` opens the tracker on the import screen.

## 1.3.1
- Fixed: importing failed for JSON containing null values (for example `"food": null`, empty materia slots, null relic stats). Numbers are now read null-safely.
- If one set in a sheet can't be read, it's skipped and listed with the reason, and the other sets still import.
- The importer explains why it can't import: every set is already on the page, or no set is ticked.
- Import errors are written to the Dalamud log (/xllog).
- Added samples/test-sheet-with-nulls.json for testing.

## 1.3.0
- Compares against your in-game gear sets instead of what you're wearing. Each job page uses that job's gear set (the highest item level one by default), so it works while you're on another job.
- A "Compare with" dropdown on each job page: auto, a specific gear set for the job, another job's gear set, or what you're currently wearing. The choice is saved per job.
- The gear table's first column is named after what you're comparing with (for example "Gear set 3").
- "+ Add job" at the bottom of the sidebar creates an empty job page (for example SGE) without importing anything. Import into it later.
- Sidebar job rows are simpler: no hover tooltip and no x/11 progress.
- "Delete all sets" is now "Remove <job>" (hold Ctrl) and also removes empty job pages.

## 1.2.1
- Removed the step that merged old same-job entries, and the unused settings it kept (job filter, collapsed job sections). If you have a config from before 1.2.0, delete it and re-import.

## 1.2.0
- One page per job: every set you import for a job shows as a tab on that job's page (for example "2.49 i795 Relic", "2.50 Full savage", …), ranked together in the table above the tabs.
- New imports for a job are added to that job's page as new tabs automatically. A "+" tab at the end opens the importer for that job.
- The sidebar lists jobs (with job icons) grouped by role. Click a job to open its page. "Follow current job" opens your job's page when you change job.
- The importer marks sets that are already on the job's page as "(already imported)" and leaves them unticked.
- Removed: the job filter dropdown and "new empty entry" (the job list replaces them).

## 1.1.1
- "Also bring" is now a table with rows the same size as gear rows: full-size icon, name and item level, item buttons, and a count of how many you have in your bags.

## 1.1.0
- Upgrade routes are now read from the game's exchange shops (SpecialShop data) instead of matching "Augmented" names. Works in every client language, follows multi-step trades (up to 4), and lists the upgrade items needed with how many you have.
- Missing BiS items show "⇄ also via trade from …" when an exchange route exists.
- The settings menu shows how many upgrade routes were found.
- Item buttons (Allagan Tools More Information, copy name, link in chat) are now next to both the equipped item and the BiS item. Right-click menus offer the same options.
- Food is shown in an "Also bring" list under the gear table, with how many you have in your bags. Only items the set specifies are listed (the auto-picked potion was removed).
- Import is JSON paste only; the plugin makes no network requests.
- The sidebar is split into collapsible sections per job, grouped by role, with job icons.
- Item, materia and job icons, with an adjustable icon size and a large hover preview.

## 1.0.0
- First version: xivgear JSON import, several BiS sets per entry, job filter, side-by-side comparison with materia, ranking by easiest to reach.
