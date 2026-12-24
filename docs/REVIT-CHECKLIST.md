# What still needs a look in Revit

Nobody can run Revit on the build machines. Every tool is verified by
compiling it against the Revit API of each year from 2022 to 2027 and by
unit tests of its pure logic, most of them checked against the original
pyMEP Python run by IronPython 2.7.12; on Windows, a smoke test also loads
the layout of every dialog on each year's runtime. Nothing that touches a
model, a pick, a transaction or a live dialog has been run. This list is
what a person has to do in Revit before trusting a tool; deliberate
differences from pyMEP are in `docs/PORTING.md` section 13.

Use a copy of a real project. Unless a point says otherwise, compare with
what pyMEP does on the same model. Where a point says what pyMEP does in
brackets, DCAutomate differs on purpose: those are the pyMEP bugs fixed in
v1.1 (`docs/PORTING.md` 13.3), none of which has been seen working in
Revit yet.

## General pass

- [ ] Run `DCAutomate-Setup.exe` on a machine with one Revit of 2022-2024 and one of 2025+; both start with no load warning beyond the first "load this add-in?" question.
- [ ] The DCAutomate tab shows the 20 panels in pyMEP's order and then PRoW Bridge and View, the Setup panel titled "DCAutomate v<version>".
- [ ] The name is longer than pyMEP's and nothing was laid out again for it: the Setup panel's title is not cut off, and neither is any window title, group heading or button that carries the name (Settings is the densest: "DCAutomate Settings", "Panels shown on the DCAutomate tab").
- [ ] Every button has its icon in the light theme and, on 2024+, after switching to the dark theme; Angled Kerb, Flat Kerb and Pipes to Conduits have none (as in pyMEP) - check they still look acceptable.
- [ ] The stacked buttons named icon-only (Apply Edits, Network Settings, Create Pipe Sizes, Structure to Pipe, Family at Pipe Top) show as big icons without labels.
- [ ] Settings: every category opens; change a value, Apply, reopen - it is kept in `%APPDATA%\pyRevit\pyMEP_settings.json`; hiding a panel under Ribbon hides it.
- [ ] Settings > Updates: the version list loads; "Install a specific version" installs an older one.
- [ ] Install Update: installs the newest release, the ribbon switches over without a restart (or says it will at the next start); the old version folder is gone after the next start. No update has been watched in Revit yet; the first one from v1.4 on is the first between two versions called DCAutomate.
- [ ] Open one dialog-heavy tool (Merge Pipes, Bulk Change) on 2022-2024 and on 2025+: layout, fonts, Esc closes, the window sits over Revit.
- [ ] A tool's error shows a traceback in the output window and leaves the model unchanged; a cancelled pick ends silently.
- [ ] A German (or other comma-decimal) Windows prints `1.5`, not `1,5`, in an output table.
- [ ] Spot-check a few printed numbers against pyMEP on 2022-2024 and on 2025+ (the Element Coordinates table, a "{:.3f}" value). The number text is checked against IronPython on both runtimes by `tools/pyparity.ps1`; pyMEP itself prints some numbers differently on the two (a `repr` such as `1.115` on 2022-2024 reads `1.1150000000000000` on 2025+), and DCAutomate follows it on each.

## Coming from an earlier name

Up to v1.2 the add-in was called DCForge and v1.3 went out as DCAccelerate;
v1.4 is the first DCAutomate. On every push the build server installs the
real DCForge v1.2 setup and the real DCAccelerate v1.3 setup in turn, lets
that copy's own updater and loader take the new package (the DCForge copy
once more by way of v1.3), and runs the DCAutomate setup over it - but it has
no Revit, so none of the following has been seen. "The old name" below is
DCForge or DCAccelerate, whichever the machine has.

- [ ] On a machine with DCForge v1.2 or DCAccelerate v1.3, Install Update in the old tab offers the newest version and installs it. The message afterwards says the ribbon only takes the new name when Revit starts; the session carries on under the old name and its tools still work.
- [ ] Restart Revit: no "load this add-in?" question, one tab, called DCAutomate, the Setup panel titled "DCAutomate v<version>", every button runs. `%APPDATA%\<old name>\versions` holds only the new version after that start.
- [ ] The same on a machine where DCForge v1.2 took v1.3 with its own Install Update (tab DCAccelerate, files in `%APPDATA%\DCForge`): Install Update installs the newest version, and after a restart there is one tab, DCAutomate.
- [ ] In such a copy, Install Update's report carries the note that it was installed under the old name. When the next version is out, Install Update installs it into `%APPDATA%\<old name>\versions`, the session switches over without a restart, and the next Revit start runs it.
- [ ] In such a copy, Settings > Updates lists v1.4 and later only.
- [ ] Run `DCAutomate-Setup.exe` with Revit closed on a machine with the old name (as installed, or a copy that came across through Install Update): Windows' list of apps shows DCAutomate once and the old name not at all; `%APPDATA%\<old name>` and the old `.addin` manifests are gone; Revit asks once per Revit version whether to load the add-in and then shows one tab, DCAutomate.
- [ ] Run `DCAutomate-Setup.exe` while Revit runs with the old name loaded: the setup asks to close Revit first and names what it replaces. Going on anyway and restarting Revit gives one DCAutomate tab and no "could not start" message; whatever was left in `%APPDATA%\<old name>` goes with the next run of a setup or with the uninstall.
- [ ] `DCAutomate-Setup.exe` on a machine that never had an earlier name installs as before and asks nothing about one.
- [ ] After either way across: settings, hidden panels and per-model exports are as they were. With a repository address saved in Settings > Updates under the old name, Install Update still finds the releases.
- [ ] A keyboard shortcut and a Quick Access Toolbar entry assigned to a button of the old tab. Expected: gone, because Revit files them under the tab's name; assigning them again works. Say so if Revit keeps them after all - the guide says to expect otherwise.
- [ ] Uninstall DCAutomate: no tab in any Revit, `%APPDATA%\DCAutomate`, `%APPDATA%\DCAccelerate` and `%APPDATA%\DCForge` gone, settings and exports still there.

## Setup

### Project Files
- [ ] Set, replace, open and remove the dashboard data file; the status line shows a failure to open.
- [ ] Open and the folder button open the file and the folder on 2022-2024 and on 2025+ (pyMEP only managed on 2022-2024).

### Project Setup
- [ ] Run with the bundled `default.json` on a workshared model: worksets, piping system types (duplicated, abbreviation set), filters, view templates with overrides and workset visibility.
- [ ] Run twice: everything reports Skipped.
- [ ] The four-option TaskDialog, the pre-ticked stage list, the layer assignment window (rows, Assign then refresh).
- [ ] Filters with text rules on 2022 and on 2023+.
- [ ] Force a failure mid-run: the TransactionGroup rolls back.

### Settings
- [ ] See the general pass.

New in v1.17: the Ribbon Panels page has presets, and its ticks stand under titles. The build server opens the real window on made-up settings and its pictures were looked at, every page of it; the tab following a choice has not been seen, and neither has a tooltip.

- [ ] Ribbon Panels: the ticks stand under Modelling (MEP, Structure, Arch, General), Project Data, Coordination and Drawings. Every panel of the tab is there exactly once.
- [ ] The page's heading reads "Panels shown on the DCAutomate tab" and its hint speaks of "the DCAutomate tab" and "the DCAutomate setup panel". Up to v1.16 both said pyMEP: the pass that brings the name up to date ended at the first text it changed (`docs/PORTING.md` section 8). The pictures show the new wording; it is the same code in Revit.
- [ ] The page opens with the ticks as they were saved, and the line under the presets names the preset they make up, or says "Your own selection".
- [ ] Click a preset: its panels are ticked and all others unticked, its button stays lit and the line reads "<name> preset: n of 21 panels shown." The tab does not change yet. Apply: the tab shows exactly the ticked panels, at once. Cancel instead of Apply: nothing changed.
- [ ] Change one tick after a preset: no button is lit and the line reads "Your own selection: ...". Tick it back: the preset's button is lit again.
- [ ] *All panels*, then OK: every panel is back on the tab.
- [ ] Hover over a tick: "On this panel: ..." lists that panel's tools, for a hidden panel too. Hover over a preset: what it is for and what it ticks.
- [ ] After Apply, `hidden_panels` in `%APPDATA%\pyRevit\pyMEP_settings.json` lists the unticked panels in the tab's order, as it did before v1.17; pyMEP on the same machine hides the same panels.
- [ ] The window as a whole was taken off Revit so that it can be pictured: its questions, its folder picker and the session switch now go through the Settings command. *Browse...* and *Open* on General, a wrong number on Pipes ("'x' is not a valid number for Easting E0."), and *Load versions* / *Install...* on Updates behave as they did.

### Install Update
- [ ] See the general pass; also with a `DCAutomate.zip` already in Downloads and no network.

## Civil 3D Conversion

### Open Project Data / New Data
- [ ] The dashboard opens in the browser from the installed version's folder, preloaded (Open Project Data) or empty (New Data).

### Place Structures
- [ ] The window: rows per layer, the category > family > parameter cascade (it opens and rolls back a probe transaction while the dialog is up), remembered defaults.
- [ ] Placement with model georeference and with Settings offsets; the "No georeference" alert flow; the selection and zoom at the end.
- [ ] `RBS_PIPING_SYSTEM_TYPE_PARAM` takes the system type on the chamber families used.

### Place Pipes
- [ ] The window and a full placement: transactions, workset parameter, segment and diameter, Marks.
- [ ] The rescue dialog when no survey transform fits; "save offset to Settings".

### Create Pipe Sizes
- [ ] The sizes are added to the segment; the picker opens with every size ticked (pyMEP: unticked). Untick some: only ticked ones count, not highlighted ones.
- [ ] Should Revit refuse a size, its log line reads "FAILED - " and Revit's own reason (pyMEP: a note about a constructor taking five arguments); the same in Place Pipes.

### Structure to Pipe
- [ ] Replace one and several structures with pipes.

### Family at Pipe Top
- [ ] The window's cascade and search; placement on pipes and on structures, the vertical nudge, delete hosts.

## Electrical

### Encasement
- [ ] Export, Compute (in-process analysis; the two HTML views open in the browser), Build ducts, connect elbows and set radii.
- [ ] Re-run: the previous build is found and the delete prompt works; the output window closes itself as set.
- [ ] In the exported fittings CSV, `OD_mm` is filled for fittings whose family has no "Outside Diameter" parameter, from the round connector (pyMEP: empty). Check the duct bank still comes out the size expected.
- [ ] A cover value with a comma or text gives the "Invalid cover value" alert.

## Drainage

### Gully to MH
- [ ] One gully + one manhole, and several gullies to one manhole; the number prompts and their defaults.
- [ ] Detection by name: a gully and a manhole whose only telling word is in the TYPE name are told apart, as in pyMEP (a placed family's own name is its type's name).
- [ ] With "auto-close output" on, the output window closes when the run ends or a prompt is cancelled (pyMEP: it stays open), and the log file is free to delete.
- [ ] Ask for a diameter exactly half-way between two routing sizes (70 mm between 65 and 75): the pipe gets the size pyMEP gives it.

### Merge Pipes
- [ ] Merge a collinear run: reconnection at both ends, workset, diameter, parameters carried over.
- [ ] Pick mode: the modeless window accepts typing while Revit's pick runs; Esc in it, Enter to finish.

### Quick Merge
- [ ] Merge a selection; the report lists the runs.

### Connect Fixtures
- [ ] The dialog; fixtures connected to a main with drop pipe, elbows and tee; invert and main slope options.

## Pipe Networks

### Lines to Pipes
- [ ] The dialog: style and workset filters, the editable diameter keeping its text when the segment changes, the custom-slope window (drawing, clicks).
- [ ] Pipes, tees, elbows and 3-way joins created; invert markers read; the record saved.

### Update Pipes
- [ ] Move some lines, update: pipes updated in place, stale ones deleted, fittings rebuilt, the record merged.

### Connect Inflow to Collector
- [ ] The dialog cascade at start (category > family > type restored), search, "Dia from", enabling rules.
- [ ] Aim mode on a model with several collector worksets; forced main resize and re-grade; tee splitting; network stamping.

### Update Nodes
- [ ] Move a node and run: its branch rebuilt, the main healed, removed nodes cleaned up.

## Networks

### Drainage
- [ ] Scan, stamping of `pyMEP_Network`, the JSON written, the dashboard opens with the data.

### Apply Edits
- [ ] Re-grade a main (also a tee-split one), move to a workset, rebuild branches; the edits file renamed `.applied.json`.
- [ ] A hand-made edits file without a `saved` stamp is applied once; the next run says "These edits were already applied." until the file is saved again (pyMEP: applied on every run).

### Network Settings
- [ ] The window saves its values.

## Topography

### Align to Topo
- [ ] Align families to a toposurface and to a toposolid (2024+); the summary counts.

### Cut Toposolid
- [ ] On 2024+: cut a toposolid with a few elements. The cuts appear and the undo list has one "Cut Toposolid with element N" per element; undoing one takes that element's cut and its `pyMEP_TopoCutVoid_N` family with it. Each family is loaded and its type activated inside its element's transaction - the step to watch (pyMEP does both with no transaction open and is expected to fail every element with "family build failed").
- [ ] On 2022 and on 2023: with elements selected the tool stops with "This version of Revit has no Toposolids." (pyMEP: a traceback on 2022, a pick that can never succeed on 2023).

### Drape Floor to Topo
- [ ] The dialog; ray hits and the geometry fallback; the slab-shape edit on 2022-2023 (DrawPoint), 2024 (DrawPoint + DeletePoint), 2025+ (AddPoint).
- [ ] On Revit 2024.0 (not .1): points that cannot be deleted are counted as "not deleted".

## Fencing

### Fence Configs
- [ ] Both dialogs open; double-click a row to edit; Add new, Move up / down, Delete.
- [ ] The search boxes narrow the post / foundation / panel combos and keep focus.
- [ ] The column-size list follows the picked post family.
- [ ] Picks and terrains that are not in the model are tinted red.
- [ ] Export the settings and import them again (also a file that is not a fence settings export).

### Place New Fence
- [ ] The dialog; pick a line and a terrain; posts, foundations and panels placed on the terrain by ray-cast.
- [ ] End posts / foundations, rotation, marks, survey coordinates and top-of-concrete parameters written.
- [ ] A terrain in a linked model; the record added to `fences.json`.

### Update Fence
- [ ] Move a fence line: posts moved or rebuilt; edit its configuration: rebuilt with the new families.
- [ ] A configuration whose family has been removed from the model: reported failed, and the old posts still stand (pyMEP: already deleted). Load the family and run again: rebuilt.
- [ ] A network whose rebuild stops (a spacing small enough to pass the 2000 cap): reported failed with the same reason, its posts still there (pyMEP: gone). The delete is undone by rolling back a sub-transaction - watch that Revit accepts it.
- [ ] New lines touching a recorded network are adopted; superseded network records are merged; posts deleted by hand drop the fence.
- [ ] The summary table and the closing alert.

### Fence Network
- [ ] Lines in several styles bound to configurations: corners, double posts, in-between stations, marks, panels.
- [ ] The preview / confirmation and the renamed-style hint.
- [ ] On host terrain the network is recorded. On a linked terrain too: the report ends "Recorded as fence network N", and after moving a line Update Fence rebuilds it on the link (pyMEP: "could not record the network for updates", and Update Fence never sees it). Unload the link: Update Fence skips it.
- [ ] Run again over the same lines: the older network record is superseded.

## Path

### Angled Kerb
- [ ] The dialog; pick a line and a terrain; kerbs placed with angle and length parameters, slope fit on.

### Flat Kerb
- [ ] As above, flat kerbs at the set spacing.

## Chamber Drawing Setup

### Sheets Full Pipeline
- [ ] The dialog: the chamber list shows every chamber as it opens (pyMEP: empty until a type is ticked or a Mark is typed); ticking a type narrows it.
- [ ] One full run: plans, sections, two sheets, dimensions; then one Ctrl+Z undoes it all.
- [ ] Cancel during the sheets step: everything rolled back.

### Chamber Plans
- [ ] The live preview; crop-region rotation; scope box copy / move / rotate; template detach and re-attach; `ViewPlan.Create` fallbacks; `View.IsCallout` on 2022 and 2027.

### Create Sections
- [ ] Per-side combos and visibility toggles, the chamber tick list; one run with a linked model; renaming; the links file.

### Sheet Setup
- [ ] The tick list, search, All / None; viewport sizes and positions, templates and scale; the links-file merge.

### Update Section Positions
- [ ] Move and rotate a chamber, run: its sections follow, on 2022-2023 and on 2024+.

### Match Sections
- [ ] The preview; the two-pass rename.

### Dimension Section
- [ ] Dimension strings on a section from rules (reference planes, pipes).
- [ ] A rule with "only planes within the chamber's visible outline", on a chamber with a plane well beyond its visible box: the string is remade without that plane and the row ends ", outside the outline: z5" (pyMEP: never drops one). Check that the right planes go - z rules and x / y rules, and a section looking each way (x1 on the left, x1 on the right).
- [ ] The same rule with fewer than two planes inside: the row reads "NOT created - fewer than two planes left inside the outline".
- [ ] A chamber whose reference planes give no geometry: the extent note says "probe" and the strings sit off the planes, not the box (pyMEP: never "probe").

## Parameters

### Bulk Change
- [ ] The grid, sorting, selection, column filters, writing values, the settings round trip.
- [ ] The type column and an element-id parameter that points at a type read as in pyMEP; one that points at a room, space or area shows its name (pyMEP: empty).
- [ ] A whole number past 32 bits (3000000000) typed for an Integer parameter is refused at the cell with "too large for an Integer parameter" and nothing is written (pyMEP: "Set refused" after trying).

### CSV to Parameter
- [ ] Combo refills, the selection-scope box, Browse, Preview in the browser, Apply.
- [ ] Rooms, spaces, areas and HVAC zones are labelled with their names in the preview (pyMEP: "element").
- [ ] 3000000000 for an Integer parameter is an invalid row in the preview, "too large for an Integer parameter", and is not written.
- [ ] Writing to length (mm) and force (kN) parameters through SetValueString and the unit fallback.

### Replicate Parameter
- [ ] The unit prompts and angle snapping on real parameters.

## Project Data Transfer

### Export Project Data
- [ ] Export templates, filters, levels, patterns, line styles; on 2024+ filters with built-in-parameter rules are in the file, written as 2022 / 2023 write them (pyMEP: skipped there).
- [ ] A filter with a rule whose value is a type ("Type equals ...", "System Type equals ...") or a room is exported (pyMEP: skipped, "id rule target N has no name"); in the JSON a type's reference carries `"family"`.

### Import Project Data
- [ ] The dialog, the picker over it, Topmost; the mapping window, whose "n of m redirected" line follows the combos as they change (pyMEP: counted once).
- [ ] Import a file whose filter rule points at a type: the rule lands on the type of that family and name; a type name that exists in two families goes to the right one; a target the model lacks is listed as missing.
- [ ] A file exported by pyMEP imports as it does in pyMEP (levels, phases, materials as rule targets).
- [ ] Import on 2022 (three-argument string rules) and on 2023+.
- [ ] Force a failure: the group rolls back.

## Annotate

### Annotate
- [ ] Label placement, leader side and end; the dialog's slots, suffixes and preview.
- [ ] Every label has its leader: a label right of its bank from the left of its text; a label left of its bank, and any label on an exactly horizontal run, from the right (pyMEP: those two are bare).
- [ ] Look at a label left of its bank whose text is wider than the offset: the text runs over the bank, as in pyMEP, and the new leader comes back under it. Say if the text should be mirrored instead.
- [ ] Leaders leave the text at mid-height on every label (pyMEP: wherever the text type attaches them).

### Pipe End Elev
- [ ] Spot elevations placed; the value override with metric and with imperial project units.
- [ ] A pipe whose outside-diameter parameter is empty takes its round connector's diameter (pyMEP: no diameter). Check the elevation it gives - the connector's diameter may be the nominal one.

### Pipe Dia+Slope
- [ ] Labels placed; the workset picker on a workshared model.

## Conduits

### Pipes to Conduits
- [ ] The dialog, the pick with Enter to finish; conduits created.
- [ ] With "create the MISSING sizes on the type's conduit standard" ticked: the sizes are added to the standard and each conduit takes its pipe's size (pyMEP: every size "could NOT create", conduits snapped to the nearest existing one). Open the conduit sizes in Electrical Settings: a new size's bend radius is scaled from the nearest existing size - say if another rule is wanted.

## Manhole Plan

### Export Manholes
- [ ] From a project and from a family document: the edit-family loop, the JSON written.

## COBie

### COBie Uniclass
- [ ] The dialog, parameter binding, values written to instances and types.
- [ ] A Uniclass CSV saved as "CSV UTF-8" (it starts with a byte-order mark) loads and its accented titles read right (pyMEP: skipped, or garbled); an older CSV in a Windows code page reads as it did.
- [ ] A parameter named with a letter beyond Latin-1 (a Greek delta, a Polish l with a stroke) gets the same GUID in two projects, each with a fresh `pyMEP_shared_parameters.txt` (pyMEP: a different one every time).
- [ ] A rule value of 3000000000 for an Integer parameter reports "FAILED: '3000000000' is too large for an Integer parameter" (pyMEP: "FAILED: Set refused").

### COBie Check
- [ ] The report.

## Struct

### Add to Pile Sequence
- [ ] The dialog's cascades; plan points from location points and bounding boxes; Mark writes; the preview page.

### Number Unmarked Piles
- [ ] As above, numbering unmarked piles.

## Site

### Place at Coordinates
- [ ] Each placement kind: view-based, line-based, beams, adaptive, hosted, work plane, columns; the offset write-back.

### Element Coordinates
- [ ] The table and the clipboard copy.
- [ ] A picked room, space or area is labelled with its category and name, "Rooms - Office 101" (pyMEP: the category alone).

### Move to Coordinates
- [ ] Picking and the move; rooms, spaces and areas are labelled as in Element Coordinates.

## Bridges

### Bridge Builder
The builder is a window of the add-in from v1.18 (pyMEP: a page in the browser, and a second button, Build Bridge, that read the file the page saved). The window was held to the page step by step by its tests and pictured on the build server; what only Revit can show is below.
- [ ] Pick posts; the Bridge Builder window opens beside Revit with the posts, types and levels, and its foot names the posts and how they were measured. No browser opens and nothing is printed to the output window.
- [ ] The window stays open while you work in Revit, sits on top of Revit only (not of other programs), and Revit's own shortcuts do not fire while a value is typed in it.
- [ ] The drawings: a click on a blue value opens the box over it, Enter takes it, Escape gives it up; a click on a member opens the ring and its choices work; right click does the same; hover shows the red glow and the tip. On a high-DPI screen and on a second monitor the lines and words are sharp and the ring, the box and the panels open where the click was.
- [ ] The 3D view: drag orbits, right drag pans, the wheel zooms about the pointer, Fit / Iso / Under; it stays fitted while the window is resized until it is turned.
- [ ] Settings: lists, number boxes (typing, the little arrows, the arrow keys), ticks; the panel scrolls when the window is low.
- [ ] Undo and Redo (buttons, Ctrl+Z, Ctrl+Y) step through the design and never undo anything in Revit.
- [ ] **Build in Revit** on a new bridge: members, end cuts, joins, stiffeners, railings and the deck created in one undo step; the registry written; the elements selected; the report in the output window; the closing message; then the window's foot says what was built.
- [ ] Should the deck fail, its result gives Revit's own reason (pyMEP: "'Document' object has no attribute 'NewSlopedFloor'"), and the window's foot says so in red.
- [ ] Change something and build again: **Update in place** is offered and element ids are kept. Change the name and build: the rename is offered as before.
- [ ] Delete a post, come back to the window: its foot says which post is gone; Build offers to pick the four posts, Revit comes to the front for the picking, Esc there gives it up and the window says nothing was built.
- [ ] Move a post or load a framing family in Revit, click back into the window: the drawings stand on the posts as they are now and the family is in the lists.
- [ ] Build while another model is in front: refused with a line in the foot. Close the bridge's model: the window stays and says so; Save design still works.
- [ ] Save design / Save as... / Load...: the file dialog opens in Downloads, the file is the one the page wrote (a file saved by pyMEP's page loads, and a file saved here builds in pyMEP's Build Bridge).
- [ ] Bridge Builder pressed while the window is open: "Back to ..." brings it forward, "Another bridge" moves it on and warns of unsaved changes first. Closing the window with unsaved changes asks.
- [ ] Update Bridges after a build from the window: "unchanged"; after saving a changed design without building: "newer design saved".

### Update Bridges
- [ ] After moving posts or saving a newer design: re-curving, retyping, deck kept / moved / rebuilt, hosted elements, post tops; the "layout updated" status.

### Delete Bridges
- [ ] Delete with and without the elements.

## CAD Coordination

### Copy CAD Lines
- [ ] The layer grid's tick boxes update the count; lines drawn at the detail plane; the probe line.

## PRoW Bridge

DCAutomate's own panel, so there is no pyMEP to compare with: compare with
the PDFs, in a copy of the PRoW bridge model.

The window of v1.10 has not been run in Revit at all. It builds for every
Revit year, its rules are tested without Revit, and the window itself was
opened and pictured on a made-up model on the build server. Everything
under *The window* to *If the window does not open* is a first look, and
each line names what to compare.

### The window
- [ ] The panel has one button. It opens the window, Revit stays usable beside it, and the button again brings the window to the front. The window stays in front of Revit, not behind it, and its head names the model and the view in front.
- [ ] The head fills in by itself once the window is open (the first reading of the model comes after the command has ended); the model is read again each time the window comes to the front, and on F5.
- [ ] With no project open, then with a family open: the window says to open a project in Revit first, and nothing that needs one can be pressed.
- [ ] Before Create Sheets, and with a placeholder sheet for one drawing: those sheets say `Not in the model yet` and *Create Sheets…* is their button.
- [ ] Speed: S-0015 (1,271 markups) in front, zoomed and moved about; the reading of a big model when the window comes forward. Say if either drags.
- [ ] The sheet: the wheel zooms about the pointer, dragging moves, *Fit*, *Zoom to view*, the five ticks above it for what is shown; the picture of the page sits exactly under the markups; hatches, text and line weights look like the PDF; a click picks the markup under the pointer.
- [ ] *More* opens under its button. The four dialogs open in Revit while the window waits ("Waiting for you in Revit: Create Sheets is open there") and the model is read again when they close. Text, Hatches, White boxes and Solid fills list the model's types and keep the pick; the dialogs then open with the same picks.
- [ ] While Revit is at work or waiting for a pick the yellow bar says so, the buttons wait and the pointer shows it; a job asked for while Revit has a dialog of its own open starts once that closes.
- [ ] A read-only model: refused in words, nothing changed.

### Click copies text
New in v1.12, and the clipboard inside Revit is what no test here can stand in for.
- [ ] Ticked: a click on a note puts its words on the clipboard, and Ctrl+V in Revit pastes them into a text note being edited. A note wrapped over several lines on the PDF arrives as one line per paragraph and wraps to the text note's own width; the line breaks AK typed are there.
- [ ] The tag by the pointer and the foot say what was copied (`Copied: 950 mm`, `Copied 4 lines: CONSTRUCTION …`), the markup is selected as before, and nothing shows in Revit's Undo.
- [ ] Pasted into a field of one line - a view's name, a sheet's parameter: say what Revit makes of a note of several lines (the first line only is what Windows usually keeps).
- [ ] The safety box on a sheet, and a detail copied in with its labels: the note or the label clicked is the one that arrives. The safety box's list comes with its heading and `1.`, `2.`, `3.` typed in. A dimension gives its figure.
- [ ] Text with a line or a hatch across it (the dimension figures on S-0011): the words are copied, not the line.
- [ ] A line, a hatch, blank paper: `No words here`, and the clipboard keeps what it had.
- [ ] Unticked, and each time the window is opened again: a click copies nothing. Copy an element in Revit, click about in the window, and Paste > Aligned to Current View still has the element.
- [ ] With a clipboard manager running, or over Remote Desktop: the words still arrive; if the foot says `Not copied` in red, a second click works.

### Build what's missing
- [ ] On a sheet of details (S-0033): the drafting views are made, named in capitals, drawn and placed where they are on the PDF. One Undo takes it all back; a second run says nothing was missing.
- [ ] At the top, for everything: what needs you stays in the line at the top and in the report; nothing of a plan or a section is drawn before it is lined up or built.
- [ ] *Draw N markups* on *The sheet itself*: notes the sheet has already (the safety box) are not doubled.
- [ ] Anything the report lists as not drawn is purple on the sheet, counts under `Would not draw`, has *Try N again*, and clears once drawn.
- [ ] A model that has the drafting views of v1.9: they count as their views' homes, drawn as far as they were, with nothing drawn twice.
- [ ] A model whose drafting views v1.10 drew: the views AK sketched the bridge in count those lines as still to draw (`S-0011 - TYPICAL BEARING PLINTH DETAIL` says *Draw 5 markups*), and *Build what's missing* adds them to what is there - the plinth, the bearing and the abutment under the plinth detail's sixteen dimensions. Nothing that was there moves or is drawn twice, the view stays where it is on its sheet, and one Undo takes the lines away again.
- [ ] The lines added lie where they do on the PDF against the dimensions and notes that were there: the dimensions' ends meet the outline, and an opaque note still hides what is behind it.
- [ ] A drafting view made new: every line AK shows in it is there, the bridge and ground sketched to scale included. Compare S-0021's details (V2 to V9) and S-0031's sections, drawn as drafting views, with the PDF.
- [ ] The two drawings AK copied in - S-0011's EXAMPLE OF DETAIL (452 lines) and the steelwork under S-0021's DECK PLAN (3,058 lines) - are drawn in their drafting views with their white patches behind their text. Say how long the deck plan takes.

### The schedule of bearings
New in v1.13. The tests hold every figure to the engineer's PDF and the window is pictured; how Revit lays the notes out in their cells is what only Revit shows.
- [ ] *Build what's missing* on S-0011, or *Draw N markups* on the row BEARING SCHEDULE: the view gets the table where the crossed box is on the PDF - its rules, and a note in every cell. Say how long it takes (440 markups: 184 lines and 439 notes).
- [ ] No words touch or cross a rule. Look at the two tall cells of item 64, the cells of two and three lines (`1.6 EB with / securing device / for two axes`), the line under the title (`The bearings should be designed …`), `Maximum rate (100 × radians / kN)`, and the figures, which stand in the middle of their columns.
- [ ] The small letters: `N` with `Ed,ser` set low, `(N/mm2)` with the 2 set high, `Material` and `T, S, C` with their `1)` and `2)` set high. The five footnotes under the table are in italics and wrap inside the table's width, none of them onto the list of revisions. If the report says some notes are in ordinary letters, pass its reason on.
- [ ] The notes are `PRoW Arial 1.8 mm` (headings `PRoW Arial 1.8 mm Bold`, the title `PRoW Arial 2.6 mm Bold`, `PRoW Arial 1.5 mm` for the register numbers), with no background - also with `General Notes - (Opaque)` chosen for all text, and nothing else on the sheet changed type. Selecting the table's notes and giving them another type restyles the table.
- [ ] The heavy rules are Wide Lines, all others Thin Lines: heavy are the top and the foot of the head, of the table and of the list of revisions, the left side of each, the table's right side, and the rule above *Acceptance testing* (eleven lines, as on the PDF).
- [ ] A model whose BEARING SCHEDULE view was drawn before v1.13: the row says *Draw 440 markups* and, since v1.15, in its own line that 4 markups that are left out now are still drawn. *Draw again* on the row takes the box, its diagonals and its words away and draws the schedule.
- [ ] On the sheet the schedule stands where the box did, clear of the plan beside it and of the sheet's notes.
- [ ] *Click copies text* on a cell: its words in one line (`Vertical NEd,ser`, the whole of an item-64 cell).
- [ ] Bearing C's item 64 ends `… not less than 6 kN (PD 6703 cl. 4.4.2).` The last three words are not on the PDF, which cuts the cell off there: confirmed by the engineer, or corrected. *Hand-over and checks* lists it.

### The plans and the model
New in v1.14. The tests hold the plans to the model's IFC export of 21 December 2026 and the lining up to its grids; what Revit makes of the three views that are built at another scale than they are sketched at is what only Revit shows.
- [ ] S-0033, *Build what's missing* (in a model that has the two joint plans already, *Draw again* on their rows): each is a drafting view at 1:20, 15 % larger than on the PDF, grown from the middle of where it is there. Its dimensions read 950, 950, 5400, 1000, 300, 700, 650 and 350 as Revit's own measurements - none is a number put in place of one - and on the west plan 1550, 1550 and 3300 over the three joint plates. Notes, leaders and bubbles are the size they are elsewhere on the sheet, and the leaders end on what they name.
- [ ] The same two views on the sheet: say what they touch or cross. The head of the section mark at the top comes within about 5 mm of the paper's edge; say whether moving them down, or 1:25, is what you would do.
- [ ] One of them set to 1:25 or 1:50 by hand, then *Draw again*: the dimensions still read 950 and 5400, and the plan is smaller on the sheet. (Every other view keeps its size on paper at another scale and takes the markup's figures, as before.)
- [ ] S-0030: the plan is the model's at 1:100 - the two abutments 27.5 m apart, three gabion walls, the wall south of the east abutment as AK sketched it - with AK's notes and leaders on what they name. Section A under it is at 1:100, a little over half the size it is on the PDF, each abutment under its own on the plan within a millimetre or two on paper, and its three notes clear of each other.
- [ ] A plan of the model lined up with S-0030's plan, by grids BA, BB, B1 and B2: AK's abutments and gabion walls lie on the model's, and the wall south of the east abutment has nothing under it.
- [ ] S-0031's plan lined up by its grids lies the right way round: AK's back wall on the model's, the bearing plinths towards the span. A plan lined up by its grids with v1.13 lies turned half round, and its row says `Turned 180° against AK's drawing`: *Forget this view*, then *Line up*, puts it right.
- [ ] S-0033's joint plan, or S-0030's section, as a view of the model lined up by its place on the sheet: the row says the middle of AK's drawing is taken to lie on the middle of its place on the PDF. Say whether the markups lie on the model; by clicking they do.
- [ ] In the window a markup that was put right says so when clicked - *Moved*, with what the PDF had (`Measured 435 mm on the PDF. …`, `The bubble on the PDF says B1. …`) - and each of the three figures typed beside S-0033's joint plates says `Replaced: Its figure is on the dimension beside it, which measures it now.`
- [ ] S-0040's pile layout: 450 from each truss line to the middle of the pile beyond it (four dimensions), where the PDF has 435.
- [ ] Where the model has moved on since that export - an abutment, a wall, a grid - say so: the set is then held to a new IFC export.

### The schedule of pile reactions
New in v1.15. The tests hold every figure and every word to the engineer's PDF and the window is pictured; how Revit sets the notes in their cells, and the solid arrow heads of the key to the axes, are what only Revit shows.
- [ ] *Build what's missing* on S-0040, or *Draw N markups* on the row PILE LOADS, in a model that has no such view yet: the view gets the engineer's schedule - the head, Table 1 with its key to the actions, Table 2, and beside them the key to the axes, the twelve notes and the list of revisions. Say how long it takes (230 markups: 85 lines, 228 notes and 4 solid fills).
- [ ] A model in which PILE LOADS was built before v1.15: the row says *Draw 230 markups* and that 10 markups that are left out now are still drawn. *Draw again* takes the pasted table of three rows away and draws the schedule; after it the row says all 230 are drawn and nothing about markups left out.
- [ ] The same view was on the sheet already: after *Draw again* the schedule stands where the window shows it, its left edge about 23 mm from the sheet's left edge and its foot about 24 mm from the sheet's foot. If it stands elsewhere, say by how much and which way.
- [ ] PILE HEAD DETAIL in a model built before v1.15: nothing in the view changed and its row still says all 29 are drawn, but its viewport lies under the right-hand page of the schedule. Moved 60 mm to the right - or its viewport deleted and *Place on the sheet* used - it stands clear of the schedule (some 5 mm between the schedule and the detail's nearest notes) and inside the sheet's border.
- [ ] No words touch or cross a rule. Look at the head (`Bedhampton PRoW Foot & Cycle Bridge -` over `Piled Abutment` in its cell), the two-line headings of both tables (`FX` over `(kN)`), the key to the actions and the figures, which stand in the middle of their columns.
- [ ] The small letters: what follows a `G` or a `Q` - `k`, `k,earth`, `k,gw`, `k,sur`, `k,v`, `k,h` - is set low, as on the PDF (30 places: the actions of Table 1, the key to the actions, and `(Gk)`, `(Qk)` and `(Gk + Qk)` in Table 2). If the report says some notes are in ordinary letters, pass its reason on.
- [ ] The twelve notes are in italics, each line ending where it does on the PDF, none running over the table's right rule or onto the note under it. Say which line, if any, is too long or wraps.
- [ ] The key to the axes: three heavy arrows from one dot - Z straight up, X to the right, Y up to the right - with solid black heads, `Z`, `X` and `Y` in bold beside their tips and `vertical`, `+ve = compression`, `-ve = tension (uplift)`, `transverse` and `longitudinal` where the picture has them. Compare it with page 2 of the PDF.
- [ ] The notes are `PRoW Arial 1.8 mm` (headings `PRoW Arial 1.8 mm Bold`, the title `PRoW Arial 2.6 mm Bold`, `PRoW Arial 1.7 mm` and `… Bold` for the notes and the list of revisions), with no background - also with `General Notes - (Opaque)` chosen for all text.
- [ ] The heavy rules are Wide Lines, all others Thin Lines. Heavy, as on the PDF, are eighteen lines: the left side and the foot of the head; the two sides and the foot of Table 1, of the key to the actions and of Table 2; the frame of the key to the axes; the top, the left side and the foot of the list of revisions.
- [ ] *Click copies text* on a cell: its words in one line (`MAX Qk,h`, a whole note).
- [ ] *Hand-over and checks* lists the schedule: the engineer's file is named a draft and calls the pile actions preliminary, the pasted table had a column MZ that the schedule does not have, and the pile schedule beside it still has the engineer's blanks.

### Lining up
- [ ] S-0031's plan, open in Revit or on its sheet: *Line up '<name>'* goes by grids B1, B2 and BA. The markups land on the model, AK's grid bubbles and section marks are left out, the plan is moved on its sheet to where AK drew it, its crop and scale are untouched, and the drafting view that stood there comes off the sheet and is kept.
- [ ] The other abutment's plan offered for it: refused ("... cross outside what this view shows. Is it the plan of the other abutment?").
- [ ] A plan a quarter turn round: its viewport is turned so it reads as on the PDF (2023 and later). A plan at another angle: reported and left alone.
- [ ] A plan at another scale than AK's: the row says `At 1:25; AK drew this at 1:20` and the markups still land on the model.
- [ ] *Line up ... by clicking…*: two clicks in the window (they snap to line ends), the same two in Revit with no complaint about a work plane; Esc at the second pick leaves nothing in Undo; two points that do not match are refused with the two distances.
- [ ] A pinned plan: lined up and drawn, not moved, and said.
- [ ] Lined up again with another view, then with a duplicate of the first: the markups move with the home, nothing is drawn twice.
- [ ] *Forget this view*: what was drawn goes, the view stays, the row needs lining up again.
- [ ] S-0040: each part lined up with a plan of its own, the title on the sheet's own row, the whole view refused once it is in parts.
- [ ] A section you cut yourself, lined up by its place on the sheet and by one click: moved, not cropped or rescaled.
- [ ] After saving, closing and opening the model the views are still lined up; in a workshared model, for a second user too.

### Sections
- [ ] *Build section* for A-A on S-0031: it cuts where AK's mark is and looks at BA, the way the arrows point, with no word about the other side on its row; its name in capitals, 1:20, off the sheet, nothing drawn in it yet. One Undo removes it.
- [ ] C-C on S-0031 and its mirror on S-0032: which way they look, and the row's note where one was built from the other side to match AK's drawing.
- [ ] *Set height…*: one click in the window, the same point in the section in Revit. The section is cropped to AK's view, placed where AK drew it and numbered A where that is free; everything AK drew is on top - lines, hatches, notes, dimensions - with B1 and B2 on the model's grids. The drafting view comes off the sheet and is kept.
- [ ] *Set its height again…* moves the drawing; *Build the section anew*, with the section itself in front, keeps the height.
- [ ] A mark AK drew on a section: built once that section is lined up and has its height.
- [ ] *Pick the cut…* for Section A on S-0030, in a plan: two ends, then the side. In a section: an upright cut is built, a slanted one refused.
- [ ] A view template that fixes a section's scale: reported.

### Leaving out, hatches, the rest
- [ ] *Draw this* unticked on a markup, then a build: it is not drawn. Unticked on one that is drawn: it stays, its row says so, *Draw again* removes it. *Draw this view* off: the view is grey and nothing of it is built. Close and open the model: the ticks are kept.
- [ ] The three kinds under *Also draw* are the dialogs' ticks: changed in the window, the dialog opens with it, and the other way round.
- [ ] *Bridge and ground sketched to scale* and *Content copied from other drawings* unticked: a drafting view gets both all the same; a plan or a section lined up with the model gets neither, and the markup's note says the model shows its own. Ticked: the view of the model gets them too. *Draw it as a drafting view instead* on a plan: the bridge AK sketched is in it.
- [ ] Hatches: the first build makes the fill patterns and the region types, named after the patterns. Compare two or three with the PDF; an ` - Opaque` one hides what is behind it; the stipples ("PRoW Abutment Stipple", the concretes, the grout) show their dots, on screen and printed; a second *Make the hatches* finds nothing to make; a type restyled by hand stays as it is. With one type for all of them, hatches are drawn as v1.9 drew them.
- [ ] *Place on the sheet*: a view off its sheet, a pinned one, one on another sheet.
- [ ] *Open in Revit* on a sheet and on a view; *Show in Revit* on a markup, and on a leader's arrow (its note is selected).
- [ ] *Take away what was drawn* on a view and on a sheet.

### Export, hand-over
- [ ] The save dialogs, the folder picker and the "replace?" question open in front of the window.
- [ ] A sheet, a view, a dragged area with a picked base point and a scale, every sheet into a folder: the files open in CAD at the sizes said, text at the heights picked, layers as ticked, and hold what the page counted before saving.
- [ ] *Save the text list…* opens in a spreadsheet with its accents right; *Save the hatch pattern file…* saves `PRoW hatches.pat`.
- [ ] *Hand-over and checks*: the page reads from top to end and the swatches draw; *Make the hatches* there does what the one under *More* does. By hand, from the file: Manage > Additional Settings > Fill Patterns, Drafting, New, Custom, Browse - Revit lists the 25 patterns and takes each without an error, at the size the page shows (a filled region 40 x 24 mm on paper beside its swatch).

### If the window does not open
- [ ] The button says why and offers Create Sheets, Drafting Views, Copy Markups and Place Views; each opens and works as below. Please pass the reason on.

The four dialogs of before, from *More* in the window:

### Create Sheets
In the HTR model (title block writing Project Number, `SHEET_Number01`-`05` and Sheet Number; the model has `SHEET_Number01`-`12`):
- [ ] The dialog says `SHEET_Number01–05`, not `01–12`, and offers S-0011, S-0015, S-0031, S-0032, S-0033 and S-0050 as new sheets (v1.7 locked them out: "does not split into Project Number, SHEET_Number01–12 and Sheet Number"); `SHEET_Number06`-`12` stay empty on the new sheets.
- [ ] 0020 and 0030 (parts GHD ZZ BD DR S) and the sheet v1.5 made (`HTR-GHD-PR-BD-DR-S-0011`, no parts) are their drawings: S-0011, S-0020 and S-0030 are greyed out in *The register's drawings*, "already in the model" with their sheet.
- [ ] The split example reads `HTR-GHD-PR-BD-DR-S-0031: Sheet Number 0031, SHEET_Number01–05 GHD, PR, BD, DR, S`; the new sheets' title blocks write `HTR-GHD-PR-BD-DR-S-0031` and the like, with Sheet Number `0031`.
- [ ] *Sheets already in the model*: S-0011 `HTR-GHD-PR-BD-DR-S-0011` -> `0011`, its parts `(empty)` -> `GHD-PR-BD-DR-S`, its name in capitals, its Author/Checker/Designer values to fill in; S-0020 and S-0030 their parts `ZZ` -> `PR` and their names as the register has them.
- [ ] Capitals off and on, split off and on, another sheet to fill in from, a value unticked: the lists are worked out again, the ticks given stay, the count follows.
- [ ] *Fill in*: the list offers 0030 first with its values (Drawn By MU, Checked By HA, Designed By AK, Status, Status Code ...), not its issue date or number; a new sheet gets all the ticked ones; a sheet in the model only those it has empty or as Revit's Author/Checker/Designer/Approver.
- [ ] A drawing whose Sheet Number another sheet has (make a sheet `0031` of another discipline): locked out with the reason, and shown without a tick where a sheet in the model would be renumbered to it.
- [ ] Untick some changes: only the ticked ones happen; the output lists the new sheets and the changed ones with their drawing numbers and what they were, the unticked and the locked-out ones; one undo takes it all back.
- [ ] A second run with the same options says every drawing in the register has a sheet, numbered and named as the register says (11 drawings); where some cannot have one, it says how many have one and lists the others with the reason.
- [ ] In a model without `SHEET_Number` parameters the split option is not shown and Sheet Number takes the whole number, as in v1.6.

### Drafting Views
- [ ] The tree: a sheet's box ticks its views, a second click unticks them, a partly ticked sheet shows the in-between box, the count follows; ticks and options are remembered.
- [ ] The dialog has no ticks for the sketches and the snapshots; it says a drafting view gets every line AK shows, and the views it draws have them.
- [ ] Views are named in capitals `S-0031 - WEST ABUTMENT SECTION A-A`, at 1:20 where the tree says "1:20 (titled 1:25)". A second run uses them again, replaces their markups (nothing doubled) and keeps a scale changed by hand; a view v1.6 made ("S-0015 - 1 Ground preparation") is found, put into capitals and listed in the output, and so is one renamed with other spacing or punctuation.
- [ ] Type lists: Text starts at `General Notes - (Opaque)`, Hatched regions and White boxes at `White`, Solid fills at "Solid black"; a model without them starts at PRoW's own; the picks are remembered, and are the window's too.
- [ ] Every note takes the type picked and its capitals sit where the markup's do; with PRoW's own, the PRoW Arial types as before.
- [ ] Lists: S-0015's NOTES (1.-3.) and its 1./2. with a)-e) are Revit lists, sub-points a level in; S-0040's 1.-4., a)/b), a paragraph, then 5. carries on from 5; an item's second line stays in its item. S-0015's a1)... stay plain text. Say whether the numbers line up with the PDF's.
- [ ] The redrawn details - S-0033 V2, V4, V5 and V6, S-0040 V2 and V3, S-0011 V5 - look as in the window: hatches under the lines, notes with leaders ending on what they name (the straight ones straight), dashed and centre lines, the arcs at the plate's bends and the angle's root, all 43 dimensions with the figures the window shows. In a view made with v1.8 or before, running Drafting Views again replaces the old marks.
- [ ] The redrawn pile schedule (S-0040 V2): the cells' text is centred in its cell, and the type's opaque background hides none of the table's lines.
- [ ] Underlined words are underlined text and no line is left under them: S-0015's NOTES, S-0011's TYPE 1.1, 1.2 and 1.6, the redrawn details' titles, S-0040's NOTES, FOUNDATIONS and PILING.
- [ ] Text: Revit's Text Size is taken to be the capitals' height and the note is set 0.26 of it above them (`ProwRevit.TEXT_TOP_GAP`). Check that a note's capitals sit on the markup's, in a drafting view and copied onto a sheet. Multi-line notes keep Revit's own line spacing: say how far it is from the PDF's.
- [ ] Framed notes: the border sits about where Bluebeam's box does (offset 1.5 mm, `BORDER_OFFSET_MM`); opaque notes hide what is behind them.
- [ ] Leaders end where the markup's arrows point, bend where they bend, with a filled arrowhead; an arrow with no note near it is a line.
- [ ] Dimensions: the two short reference lines do not show or print; the witness lines start at the measured points; every figure reads as on the PDF (S-0031's 1:20 sketches; S-0020's "500", which measures 501.8: a dimension reading 500, or drawn as lines where Revit refuses the number, and the output says which); a markup with no figure shows Revit's measurement.
- [ ] Lines: Thin, Medium, Wide, Hidden and Centre where expected; smooth curves are smooth (a spline through the points); circles and ellipses.
- [ ] Regions: hatches and the white boxes take `White` (or the types picked) and hatches keep their outline; with the first items picked, hatches take the default type and "PRoW Mask" hides what is behind it on every year from 2022; solid dots are solid black.
- [ ] Place on sheets: each view sits on its sheet where it is on the PDF (2023 and later exactly; on 2022 by the view's middle - say how far off); a view already placed stays; an empty view is reported, not placed.
- [ ] One undo step takes all of it away.

### Copy Markups
- [ ] On a sheet: the markups land where they are on the PDF, measured from the title block (one of the PDF's size; another size is centred on it).
- [ ] In a plan and in a section placed on a sheet: through the viewport, they land in the same place on the sheet; in the section they lie in its plane.
- [ ] In a drafting view named after a PRoW view: as Drafting Views draws them; in another view on no sheet, at its origin.
- [ ] *Replace*: copying twice leaves one set; unticked, two.
- [ ] With a drafting view in front the two ticks for the sketches and the snapshots give way to the line that says a drafting view gets both, and it does; with a sheet, a plan or a section in front they are asked as before and kept.
- [ ] Onto a sheet, the dimensions carry the markup's figure, or are drawn as lines where Revit refuses a number (the output says which).
- [ ] On a sheet: *Notes outside the views* ticked, *Title block entries* unticked; the notes in the border's right-hand column land in it, the title block's own fields are not drawn unless ticked.
- [ ] The sheet's number read as the title block writes it: on 0030 (parts GHD ZZ BD DR S) the tree opens with S-0030 ticked.

### Place Views
- [ ] The tree by sheet: views found ticked with their drafting view's name and scale; greyed out with the reason - not found (with the name to give it), no sheet yet, on its sheet already, on another sheet, empty.
- [ ] A view Drafting Views drew is placed by its corner: its markups land on the PDF's places (2023 and later exactly; on 2022 by the view's middle - say how far off). A view drawn by hand is centred where the view is on the PDF.
- [ ] A view named in mixed case is put into capitals and listed.
- [ ] *The sheet's notes*: the notes and lists outside the views drawn on the sheet in the types picked, the right-hand column's general notes in it; a second run replaces them, nothing doubled.
- [ ] The safety box: its frame with five wrapped notes in it, the heading centred and bold, CONSTRUCTION's three risks a Revit list. On a sheet that has it already (0030) it is not drawn: the tree greys *The sheet's notes* where nothing else is to draw ("on its sheet already") and else counts one less, and the output says "1 notes the sheet has already".
- [ ] S-0040's foundation and piling notes: one note wrapped to the right-hand column, lists running 1.-4. and 1.-5. with a. and b. under 4., then a. and b. again further down, above the title block; in `General Notes - (Opaque)` the output says whether the empty lines between the paragraphs were left out. Say how far down it reaches.
- [ ] Unticked views stay unticked next time; a view made since starts ticked. One undo step takes all of it away.

## View

New in v1.16. Both tools are DCAutomate's own and were written without Revit at hand: none of what they do in the model has been seen. Each line below is something to watch the first time; where it goes wrong, the dialog's or the output's own words say most.

### Place on Sheet
- [ ] In a plan that is on a sheet, with one section mark selected: the section lands on that sheet, to the right of the plan, tops in line, 10 mm between them, its title clear of the plan. The closing dialog says "placed to the right of <plan>" and *Open sheet* opens it.
- [ ] The mark is found by clicking its head, its tail or its line; a callout's bubble and the arrow of an elevation work the same way. If the tool says "The view of the selected mark could not be found", select the section in the Project Browser and say which kind of mark it was.
- [ ] Nothing selected: the tool asks for a mark and only marks can be picked; Esc ends it quietly.
- [ ] No room to the right: below the plan, then left, then above, then the clear place nearest to it. On a full sheet the view goes beside the plan over what is there and the dialog says the sheet has no clear place of its size.
- [ ] A sheet with tables drawn of lines and text (S-0011's bearing schedule, S-0040's pile reactions) and notes: the view keeps clear of them.
- [ ] **The title block.** A plan that reaches to within a view's width of the title strip, a section placed beside it: the section goes below or beside the plan inside the drawing area, never across the strip's line or onto the title panel, and stays 10 mm off the border. If it lands on the strip all the same, Revit gave the tool no lines for this title block - say which title block family it is.
- [ ] On an empty sheet, from the sheet itself: the view lands in the top left of the drawing area, 10 mm inside the border's lines - not 20 mm from the paper's edge where the border is further in than that.
- [ ] From a sheet (the sheet is the active view, the section picked in the Project Browser): first clear place from the top left, 20 mm in from the edge.
- [ ] In a view that is on no sheet: the list of sheets comes up, by number; the pick gets the view.
- [ ] Shift held as the button is clicked, in a plan that is on a sheet: the list comes up all the same, and the section goes on the sheet picked, in the first clear place from the top left (beside the plan when the plan's own sheet is picked).
- [ ] A sheet with a frame drawn of four detail lines: the view still finds room inside the frame, 10 mm off its lines.
- [ ] A section that is on this sheet already: said, nothing changes.
- [ ] A section on another sheet: "<name> is already on sheet <its sheet>. Move it to <this sheet>?" - *No* changes nothing; *Yes* takes it off the other sheet and puts it here with the same viewport type, the title where it was against the view, and a turned viewport still turned.
- [ ] Several marks, some on other sheets: the question lists them; *Move them* and *Leave them where they are and place only the others* do what they say.
- [ ] One undo step takes all of it back, the moved views included.

### Duplicate and Place
- [ ] The dialog opens with the section's name, type and sheet at the top; ticking sheets adds rows in the order of the list and the foot counts ("3 sheets ticked: 3 duplicates of SECTION A-A will be made, one on each."); unticking takes a row away and ticking again brings it back as it was left.
- [ ] *Section type* lists the model's section types and *View template* the templates a section can take, the original's own first and marked "(as the original)"; the lists drop down in the table and the pick stays after scrolling.
- [ ] Typing in a *View name* or *Title on sheet* cell: the caret stays put while typing and on a second click in the same row; Tab goes on to the next cell; the wheel over a closed list scrolls the table and does not change the list.
- [ ] Names: a name another view has, the same name twice, an empty one, one with `:` or `?` - said in red, the button greyed out.
- [ ] *Duplicate with detailing* ticked: the duplicates carry the dimensions, text and detail lines; unticked: the model alone.
- [ ] Each duplicate has its row's name, reads its row's title on the sheet (Title on Sheet), and has its type and template. A type or template Revit refuses is said in the output and the duplicate keeps the original's.
- [ ] Each duplicate is on its sheet: where the original is on its own sheet when that place is clear, else in the first clear place from the top left; the viewport has the original's type and title position.
- [ ] *New section marker* unticked: no second mark in the plan; the duplicate's *Hide at scales coarser than* reads 1 : 1 and the output says "hidden in every view". Ticked: a second mark lies on the original's and reads the duplicate's sheet.
- [ ] A callout or an elevation duplicated without a new marker: the output says how its mark was hidden (by the scale, or in the views that showed it) - or that it was left showing.
- [ ] Two marks selected: a row for each view on each sheet, a *Duplicate of* column, and the foot counts both ("2 views on 3 sheets: 6 duplicates ...").
- [ ] The output lists every duplicate with its sheet, type, template, mark and place; the links select the views. One undo step takes all of it back. The two ticks come back as they were left.
