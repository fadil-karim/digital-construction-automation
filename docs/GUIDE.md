# DCAutomate - tool guide

A native Revit add-in for MEP BIM workflows: Civil 3D LandXML conversion
(3D dashboard review, chamber + pipe placement), duct-encasement analysis
and rebuild, gully connections, toposolid cutting, annotation and chamber
detailing.

DCAutomate - Digital Construction Automation in full - is
[pyMEP](https://github.com/fadil-karim/pyMEP) rebuilt in C#: the
same ribbon tab, the same tools, the same dialogs and messages, with nothing
to install first - no pyRevit, no Python. It reads and writes the same
settings and project data as pyMEP, so the two can be used side by side and
a model started with one carries on in the other.

## Install

Download `DCAutomate-Setup.exe` from the newest
[GitHub Release](../../../releases) (the
version > Assets) and run it. Per user, no admin rights, nothing else
needed - no pyRevit, no Python. Works with Revit 2022, 2023, 2024, 2025,
2026 and 2027. The setup:

1. copies the build to `%APPDATA%\DCAutomate\versions\v<version>` - the folder
   **Install Update** installs into as well. A version that is already
   there is replaced; one that a running Revit has loaded is left alone and
   the install lands beside it (`v<version>_<date>_<time>`);
2. writes `%APPDATA%\DCAutomate\current.txt`: one line, the name of the
   version folder Revit starts from now on;
3. registers DCAutomate with every supported Revit year: `DCAutomate.addin` and
   the small loader it names go to `%APPDATA%\Autodesk\Revit\Addins\<year>\`
   (the loader in a `DCAutomate` subfolder);
4. takes out a copy installed under an earlier name (DCForge, DCAccelerate)
   if there is one (see [Coming from an earlier name](#coming-from-an-earlier-name)).

Restart Revit afterwards: DCAutomate appears as its own ribbon tab. Revit asks
once per Revit version whether to load the add-in - choose **Always Load**.
Nothing is signed, so Windows SmartScreen may also warn about the setup the
first time it is run ("More info" > "Run anyway").

Silent install, for an IT rollout:
`DCAutomate-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES`.

Uninstall (Windows Settings > Apps > DCAutomate) removes every installed
version, the pointer and DCAutomate's manifest and loader from every Revit.

Settings and project data are not the installer's: they stay where pyMEP
keeps them (`%APPDATA%\pyRevit\pyMEP_settings.json`,
`%APPDATA%\pyRevit\pyMEP_exports\`), so DCAutomate and pyMEP read the same
settings and the same data, and an uninstall leaves both alone. Coming from
pyMEP there is nothing to migrate, and both can be installed at the same
time.

## Layout

```
version.txt                  the one version ("v1.0")
content/                     shipped next to the DLLs in every version folder
  ribbon.json                the whole ribbon: tab, panels in order, buttons, tooltips, classes
  icons/<PanelKey>/          button icons (<Name>.png + <Name>.dark.png)
  dashboard/                 the utilities and drainage 3D dashboards (self-contained HTML apps)
  bridge/                    the Bridge Builder page the window took over from (kept for a machine where the window cannot open)
  prow/                      PRoW Bridge: the markup set (revit/) and what the window shows of it (dashboard/data, dashboard/img)
  ProjectSetup/configs/      Project Setup's bundled default.json
src/DCAutomate/              the add-in (one assembly per Revit year): ribbon, commands, dialogs
  Framework/                 commands, dialogs, output window, ribbon building
  Commands/<PanelKey>/       one <Name>Command.cs per ribbon button
  UI/                        dialogs: <Name>Window.xaml + <Name>Window.xaml.cs
  Lib/                       the Revit-facing halves of the shared modules (<Class>.Revit.cs)
src/DCAutomate.Core/         the logic that needs no Revit (geometry, parsing, file formats)
  Lib/                       the pure halves of the shared modules (<Class>.cs)
src/DCAutomate.Loader/       the small DLL Revit starts; it starts the installed DCAutomate version
src/DCAutomate.Handover/     what lets a copy installed under an earlier name start DCAutomate (see Updating)
installer/                   the setup: DCAutomate.iss, build.ps1, trial.ps1, Revit's manifest
tests/DCAutomate.Tests/      unit tests of the pure logic
tools/                       check.sh (build every Revit year + run the tests), dev-install.ps1
```

A tool lives in three places: its ribbon entry in `content/ribbon.json`
(caption, tooltip, icon and the command class it runs), its command in
`src/DCAutomate/Commands/<PanelKey>/<Name>Command.cs`, and - when it has one -
its dialog in `src/DCAutomate/UI/<Name>Window.xaml(.cs)`. Logic shared between
tools sits in the `DCAutomate.Lib` classes listed under [Lib modules](#lib-modules):
the part that needs no Revit in `src/DCAutomate.Core/Lib/<Class>.cs` (unit
tested), the part that talks to Revit in `src/DCAutomate/Lib/<Class>.Revit.cs`.
[`docs/PORTING.md`](PORTING.md) maps every pyMEP script and module onto
these files.

The tab, in ribbon order:

| panel | buttons |
| --- | --- |
| DCAutomate v<x> (setup) | Project Files, Project Setup; stacked: Settings + Install Update |
| Civil 3D Conversion | Civil 3D LandXML Dashboard (split: Open Project Data / New Data), Place Structures, Place Pipes; big icon-only: Create Pipe Sizes + Structure to Pipe (stack) and Family at Pipe Top (own slot) |
| Electrical | Encasement (shown before Drainage on the ribbon) |
| Drainage | Gully to MH, Merge Pipes, Quick Merge, Connect Fixtures |
| Pipe Networks | Lines to Pipes, Update Pipes, Connect Inflow to Collector, Update Nodes (Sync Input Nodes) |
| Networks | Drainage dashboard launch; stacked icons: Apply Edits + Network Settings |
| Topography | Align to Topo, Cut Toposolid, Drape Floor to Topo |
| Fencing | Fence Configs, Place New Fence, Update Fence, Fence Network |
| Path | Angled Kerb, Flat Kerb |
| Chamber Drawing Setup | Sheets Full Pipeline, Chamber Plans, Create Sections, Sheet Setup, Update Section Positions, Match Sections, Dimension Section |
| Parameters | Bulk Change, CSV to Parameter, Replicate Parameter |
| Project Data Transfer | Export Project Data, Import Project Data |
| Annotate | Annotate, Pipe End Elev, Pipe Dia+Slope |
| Conduits | Pipes to Conduits |
| Manhole Plan | Export Manholes |
| COBie | COBie Uniclass, COBie Check |
| Struct | Add to Pile Sequence, Number Unmarked Piles |
| Site | Place at Coordinates, Element Coordinates, Move to Coordinates |
| Bridges | Bridge Builder, Update Bridges, Delete Bridges |
| CAD Coordination | Copy CAD Lines |
| PRoW Bridge | PRoW Bridge - the window that builds the PRoW markups; Create Sheets, Drafting Views, Copy Markups and Place Views are in its More menu |
| View | Place on Sheet, Duplicate and Place |

## Panels

### DCAutomate (setup)

The panel title carries the installed version (e.g. `DCAutomate v1.0`), read
from the installed version's `version.txt`.

**Settings** - central configuration for every other button, in one
window: category sidebar on the left (General / Ducts / Pipes / Annotate /
Updates / Ribbon Panels), real controls on the right, OK / Cancel / Apply
at the bottom, with *Open settings file* beside them. Nothing is written to
`%APPDATA%\pyRevit\pyMEP_settings.json` until OK or Apply; blank fields
fall back to the defaults shown in each field's hint. General holds the
export folder override, *Open* for the active export folder and the
output-window toggles (close each command's window when it finishes;
never show it at all); Updates shows the installed version and holds the
GitHub repo/token and the install-any-version picker. Ribbon Panels has a
checkbox per DCAutomate panel - untick one to HIDE it from the tab: applied
the moment you hit OK / Apply (no restart), re-applied on every Revit
start, and - because the settings file lives outside the add-in's install
folder - the choice SURVIVES update installations. The checkboxes are
built from the ribbon's own panel list, so every panel - the newest
included - can be turned off and on; a test keeps the list and the
ribbon's panels in step. The DCAutomate setup panel itself cannot be hidden.

**Settings > Ribbon Panels** lists the panels under titles, so that the
one you are after is found by what it is for. The titles are the layout of
this page and nothing else: the tab keeps its own order. Hover over a tick
and it says which tools are on that panel - a panel that is hidden still
tells you what it holds.

| Title | Subtitle | Panels |
|---|---|---|
| Modelling | MEP | Civil 3D Conversion, Electrical, Drainage, Pipe Networks, Networks, Conduits |
| Modelling | Structure | Struct, Bridges |
| Modelling | Arch | Fencing, Path |
| Modelling | General | Topography, Site |
| Project Data |  | Parameters, Project Data Transfer, COBie, Manhole Plan |
| Coordination |  | CAD Coordination |
| Drawings |  | Chamber Drawing Setup, Annotate, View, PRoW Bridge |

Above the ticks, *Start from a preset* has a button for each kind of job.
A click ticks that preset's panels and unticks every other; change any
tick afterwards. Like every other change in the window it is saved, and
the tab follows, only on OK / Apply. The line under the buttons says how
many panels are ticked and which preset that makes ("Bridges preset: 9 of
21 panels shown."), or "Your own selection" when the ticks are no
preset's. The preset is not stored: it is told from the ticks, so a
settings file written before the presets existed - or by pyMEP - opens
with the right button lit if its ticks happen to be a preset's. Hover over
a button for what it is for and what it ticks.

| Preset | For | Panels it ticks |
|---|---|---|
| All panels | Every panel on the tab. | Every panel |
| Data centres | Site utilities for a campus: duct banks, conduits and chambers, drainage, fences and kerbs. | Civil 3D Conversion, Electrical, Drainage, Pipe Networks, Networks, Conduits, Fencing, Path, Topography, Site, Parameters, Project Data Transfer, COBie, Manhole Plan, CAD Coordination, Chamber Drawing Setup, Annotate, View |
| Bridges | The bridge and piling tools, coordinates and topography, and the drawings that go with them. | Struct, Bridges, Topography, Site, Parameters, Project Data Transfer, CAD Coordination, View, PRoW Bridge |
| Building structures | Piles and setting out by coordinates, with the model's data and its sheets. | Struct, Site, Parameters, Project Data Transfer, COBie, CAD Coordination, View |
| Building services | Pipes, conduits and encasements in a building, with their labels and data. | Electrical, Drainage, Pipe Networks, Conduits, Parameters, Project Data Transfer, COBie, CAD Coordination, Annotate, View |
| Drainage and utilities | Below-ground drainage and services: networks, chambers and manholes, and their drawings. | Civil 3D Conversion, Electrical, Drainage, Pipe Networks, Networks, Conduits, Topography, Site, Parameters, Project Data Transfer, COBie, Manhole Plan, CAD Coordination, Chamber Drawing Setup, Annotate, View |
| External works | Fences, kerbs, levels on the topography and surface drainage. | Drainage, Fencing, Path, Topography, Site, Parameters, Project Data Transfer, CAD Coordination, View |
| Drawing production | Sheets, views, labels and CAD lines - no modelling tools. | Parameters, CAD Coordination, Chamber Drawing Setup, Annotate, View, PRoW Bridge |
| Data and coordination | Parameters, project data, COBie, coordinates and CAD - no modelling tools. | Site, Parameters, Project Data Transfer, COBie, Manhole Plan, CAD Coordination |

The selections are a first proposal; they live in one list
(`PanelsPage.Presets`) and a test keeps this table in step with it.

**Install Update** - downloads the newest published DCAutomate release from
GitHub and installs it in one go. The newest release that carries the
`DCAutomate.zip` build is taken (a release made by hand has no build until
the release workflow has attached it), else the newest version tag;
a repository renamed or moved on GitHub is followed to its new address.
When the installed version is already the newest it asks before
reinstalling it. The build is downloaded into `Downloads\DCAutomate.zip`
(staged write - a failed download never leaves a truncated zip; if the
download fails an existing `DCAutomate.zip` in Downloads is offered instead,
and the output window lists every address tried with its error). After one
confirmation the zip is unpacked into a version folder of its own,
`%APPDATA%\DCAutomate\versions\<version>`, checked to be a DCAutomate build with
something in it for the running Revit, and
`%APPDATA%\DCAutomate\current.txt` is pointed at it - the version Revit starts
from now on. The running version's folder is never touched (Revit has its
DLL open), so reinstalling the same version lands beside it. Any failure
changes nothing. On success the zip is deleted and the previous version's
folder is removed at the next Revit start (never one a running Revit still
has loaded) - there is no superseded archive; any version stays one click
away in *Settings > Updates*. After a successful install the running Revit
session SWITCHES OVER AUTOMATICALLY - every ribbon button is re-pointed at
the new version, so it is live straight away; accepting the upgrade is the
go-ahead, no second question. When the session cannot switch it says why,
and the new version starts with the next Revit start. A button added to an
existing stacked column only appears after a full Revit restart - Install
Update says so in its report. Revit's add-in manifest and the loader are
never touched by an update. A copy that was installed under an earlier name
keeps its versions in that name's folder instead (`%APPDATA%\DCForge`,
`%APPDATA%\DCAccelerate`) and says so in the report (see
[Coming from an earlier name](#coming-from-an-earlier-name)). Uses the
`dcautomate_github_repo` / `github_token` / `update_downloads_folder` settings
keys.

The Settings window's Updates section holds the **install a specific
version** picker: *Load versions* lists every released version from GitHub
(newest first, installed one marked) - pick one and *Install...*
downloads and installs it exactly like Install Update, older versions
included.

**Project Setup** - sets up an MEP model from a JSON config in one run,
four stages in order: worksets, piping system types (donor-duplicated
per classification), view filters, view templates with filter overrides
and workset visibility. Feed it the bundled `configs/default.json`, a
per-project config, or a dashboard MODEL export (one piping system per
layer, worksets from its workset map, one isolation template per
workset plus the full-model *Civil 3D XML Import* template). Run it
twice and everything reports Skipped.

**Project Files** - the file-management window for THIS project: the
files its workflows depend on live together in one managed folder
(`%APPDATA%\pyRevit\pyMEP_exports\<model>\project_files\` with a
small registry - OUTSIDE the add-in's install folder, so version updates
can't touch it), copied in and
addressed by role. First resident: the project's Civil 3D LandXML - the
Civil 3D LandXML Dashboard opens it by default. Set/replace (file
picker; the original stays put), open the file, open the folder, or
remove; other roles slot in as workflows grow. The stored copy FOLLOWS
its original: where the file was stored from is remembered, and when
that original has changed since (the XML re-exported with new levels),
the dashboard launch re-copies it first - so the dashboard always
shows the file's CURRENT content, no manual re-store. The window
flags such a file as 'Stored (source newer)'. A file stored by an
older pyMEP has no recorded original - re-store it once and it
refreshes itself from then on.

### Civil 3D Conversion

**Civil 3D LandXML Dashboard** (split button) - opens the utilities 3D
dashboard in the default browser. The MAIN click opens it **with this
project's stored data file** (Setup > Project Files): a launch copy of
the viewer is written with the file injected, so the browser goes
straight into the 3D view with no browsing (empty, with a pointer, when
nothing is stored yet). The dropdown's **New Data** opens it EMPTY with
a Browse button (or drag & drop) asking for a fresh
Civil 3D LandXML pipe-network export; the file is parsed right in the
browser (Center = "northing easting", inverts by flowDir) and the buried-utilities networks are rendered in 3D.
The landing screen also asks how the XML's pipe diameters are stored - mm
(default, the Civil 3D convention) or m - and whether null structures
start hidden (default yes; they load as their own NULL STRUCTURES layer
you can toggle back on in the Networks list). Hidden nulls start OFF
in the Schedule tab too; turning the layer back on (its eye, All on,
or Isolate Net from a popup) re-ticks their schedule row in the same
click. The footer flags a network named like '... (3)' as a Civil 3D
COPY - if levels were edited on the live network, such an export
carries the copy's OLD levels, which is the usual reason the dashboard
'does not show the new heights'. Chamber solids span cover level down
to the UNDERSIDE of the floor slab when the style desc names one
('... wall 150 floor' = 150 mm below the sump) - matching the DWG's
3D body, which reads floor-thickness deeper than the Sump Level
parameter; the popup shows both ('Sump level' and 'Floor u/s'), and
the model export carries `floor_m` alongside the unchanged hydraulic
`sump_m`. One export button -
**Export model** - writes the `MODEL-*.json` the placement buttons
below consume: everything currently turned ON in the dashboard,
structures AND pipes in one file (turn layers off first to export a
subset). Place Structures and Place Pipes both read it; the older
single-kind `STRUCTS-*` / `PIPES-*` files stay readable too.

**Workset settings** (button on the landing screen and in the sidebar
bar) - list your Revit worksets and give each one the layer names that
belong on it; after a model is loaded the layers appear as clickable
chips. The map is saved in the browser and embedded in every model
export as `workset_map` - the placement buttons read it and pre-fill
their layer -> workset mapping (it wins over the locally saved map;
anything unmapped still gets the usual pickers).
Fully offline (three.js is inlined). The dashboard is a self-contained
HTML app bundled in the installed version's `content\dashboard\`; the
button launches the newest `.html` in that folder (`dashboard_html_path`
in settings overrides it).

**Place Structures** - places every box AND cylindrical chamber from a
dashboard export (`MODEL-*.json` or `STRUCTS-*.json`) in one run,
driven from a single setup window: browse to the export, highlight the
layers to place, assign each a workset (pre-filled from the export's
workset map / previous runs), pick the family per shape present -
CATEGORY first (Generic Models, Plumbing Fixtures, ...), then the type
- and optionally give every instance the piping system type named
exactly like its layer (same automation as the pipes; created by
Project Setup). Then map each family's L/W/H/DIA
instance parameters. Each family's vertical origin is auto-detected
(base / top / mid-height, probe instance in a rolled-back transaction)
so the chamber lands with its sump, rim or centre at the right level.
One type per layer is duplicated from each picked type; dimensions and
rim/sump/depth go to instance parameters, the structure name to Mark,
the description to Comments, the derived rotation to the instance.

**Place Pipes** - places Revit pipes from a dashboard export
(`MODEL-*.json` or `PIPES-*.json`): pick layers, map each layer to a workset (remembered between
runs), pipe type / system type / host level from Settings with pickers as
fallback, then pick the pipe Segment for the placed pipes (configured
one offered first; or leave it to the type's routing preferences) - the
export's sizes are ensured on that segment, it is written to every
pipe's 'Pipe Segment' instance parameter, and diameters snap to its
size list. Marks come from the pipe names. Survey transform:
the Settings offsets first, then the model's own survey position; if
neither fits, it offers to place at the internal origin using the
export's own origin (optionally saving it to Settings). Rectangular duct-bank
rows are skipped - only circular runs become pipes.

Both placement windows ask for the VERTICAL DATUM - the level the
export's site levels are measured ABOVE: a 47.85 m invert lands
47.85 m over the picked level, so the placed elements' displayed
elevations read the site values (the same convention as the Lines to
Pipes work-plane datum). A level named like 'Datum' is preselected
when the model has one; the pick is remembered and SHARED between
Place Pipes and Place Structures so chambers and pipes always land on
one vertical. Choose the '(numeric Z offset from Settings)' option to
keep the old absolute-Z behaviour.

**Create Pipe Sizes** (stacked, big icon-only - the name lives in the tooltip) - reads a dashboard pipes
export, lists the distinct circular diameters and adds the missing ones
to the pipe Segment configured in Settings > Pipes (Place Pipes already
does this automatically; keep for adding sizes without placing pipes).

**Structure to Pipe** (small, stacked under Create Pipe Sizes) -
selection-driven one-off: replaces a cylinder structure (a Generic
Cylinder Plumbing Fixture carrying `DIA` + `H`, the placeholder used
for vertical risers) with a real vertical Revit pipe of the same
diameter and length. Each pipe stands on the cylinder's base at its
EXACT XY (base Z from the instance bounding box, so the family's
vertical origin doesn't matter), runs one `H` up, and takes the
cylinder's System Type, Mark and Comments; the pipe type is the
Settings default (else the first in the model). The original cylinders
are deleted. Select one or more and confirm - the whole selection is
converted in ONE transaction (one undo step) and Revit's warning
dialogs are dismissed as they arrive, so a big batch never stops to
ask. A cylinder that cannot be read is reported and skipped; the rest
still convert.

**Family at Pipe Top** (its own column, big icon with no label - the
name lives in the tooltip) - the inverse of Structure to Pipe: select what the family
should sit on, pick a family type (category > family > type, with a
search box that matches all three at once) and one instance is placed
on the top of each. Anything drawn as a line - pipe, conduit, duct,
cable tray - gives the higher of its two ends (the head of a riser, the
upstream end of a graded run; ties go to the start end); a placed
family gives its own XY at the top of its bounding box. The instance
lands on the host's own reference level and is then nudged vertically
onto the point, so the family's vertical origin does not matter. Tick
*Delete the original once the family is placed* to have each host
removed after its family lands (a host whose family did not place is
always kept). All in one transaction - one undo step - and the choice
of family + checkbox is remembered between runs.

### Pipe Networks

**Lines to Pipes** - draw the layout in plan as model lines, then turn
the lot into a graded pipe network in one run. Filter the lines by line
style and workset - the default filter '(styles starting
with the prefix)' takes every line whose style name starts with the
Style prefix box ('Pipe' by default), so one run covers the whole network; a zero count says WHY (wrong
workset vs. style not in use); pick the system type, the PIPE SEGMENT (the
material/schedule choice from the pipe properties - e.g. 'Plastic -
Schedule 40') with the diameter list showing that segment's catalogued
sizes, optionally a pipe type ('(automatic)' uses the first), a DEFAULT
gradient 1:n and the invert level at the outfall; then click a line near its
outfall end. Every line becomes a pipe falling toward that point AT
ITS OWN gradient, read from its line style name: 'Pipe 1-80' runs at
1:80, 'Pipe 1-150' at 1:150 ('1:80'-style names work too). A style
with no number uses the dialog's default gradient. Lines on a 'Slope
Custom' style open a clickable plan of the whole network first: custom
lines show orange, click one, type its 1:n, Apply - it turns green and
the next pending one is selected; OK needs every custom line answered (invert convention as everywhere in DCAutomate: centreline =
invert + dia/2). Where a line crosses or ends on another, the branch
is teed into the through run at that run's level; where two lines meet
end to end they are elbowed. The solver is built for real drawings: a
lateral drawn crossing its main with up to ~2 m of overshoot is
trimmed at the junction; the same run drawn twice keeps only the
longer copy; a line that touches nothing on the way to the outfall is
reported and skipped, never guessed at. Everything happens in one
transaction with Revit's warning dialogs dismissed as they come.
Placed 'Node - Invert Level' marker families (any family whose name
contains 'invert') are the network's HEADS: each pins the level typed
into its 'Invert Level' parameter (measured above the LINES' work
plane) at its spot, and ONE click marks the LOW (outfall) end - which
needs no node. ONLY markers with a real value typed pin anything: a
marker whose 'Invert Level' is empty (or zero) is listed and ignored
- it used to pin at its own placement height (the terrain it was
dropped on) and silently steepen that branch. A marker more than 2 m
from every line end is ignored too (listed with its distance) instead
of snapping across the site onto whichever node happens to be
nearest. The network FALLS from every head toward that click at
each line's own gradient, so it works with SEVERAL heads at once:
where two feeds MERGE the lower one governs and the run continues
falling from it (the higher feed's last stretch lands steeper - it
still drains); where two feeds and the outfall run all END at one
point a 3-way TEE joins them. Branches with no head above them are
upstream inlets - they RISE off the mains at their grade so they
drain into the network. Segments that close a LOOP have no single
flow direction and are left for hand-modelling; a feed arriving
below a pinned head is reported, not fudged. A head pinned ABOVE
where its line's grade meets the network makes its run connect
STEEPER than the line's slope (the junction is fixed by the lower
feed) - the report says so, with the node's plan position, so a
'wrong ratio' pipe always has its head named.
Lines to Pipes ALWAYS CREATES NEW pipes; every build is RECORDED
(project_files/lines_network.json), merged per line with what other
runs recorded, so several networks (one per workset, say) live in one
record. Custom-line gradients are remembered per line between runs.

**Update Pipes** - updates the RECORDED network for the lines and
worksets YOU CHOOSE: the same dialog's filters (style prefix / line
style / workset) pick the scope, the lines are re-read as they are
now and solved exactly like Lines to Pipes (per-style gradients,
Invert Level heads + one outfall click), and every recorded pipe in
scope is RE-GRADED by re-setting its curve - element ids survive, so
TAGS IN DRAWINGS KEEP THEIR HOSTS. Only fittings belonging entirely
to the scope are deleted and rebuilt (ones bridging out of it stay;
a pipe they block is replaced fresh and noted); pipes whose line is
gone or now splits differently are swept; scoped lines new to the
record are created fresh and start tracking. Everything outside the
scope is left alone.

Connecting node families into the built network is Connect Inflow
to Collector's job (this panel) - its aim mode finds each node's
collector along the node's rotation, filtered to the workset you
pick.

**Sync Input Nodes** (the ribbon button reads *Update Nodes*) - adapts the tracked branches to the nodes as they
are NOW: untouched nodes are left alone; nodes that moved, TURNED
(rotation re-aims the branch) or had their family's Drop Pipe yes/no
toggled (drop-first vs grade-first) get their old branch deleted, the
main healed across the old tee (the two open halves stretched back
into one pipe), and the branch rebuilt with the same settings against
the main as it now lies; deleted nodes get their branch removed. One
undo step.

### Drainage

**Gully to MH** - selection-driven: connects gully outlets to a manhole with
downpipe + bend + falling run. Modes are inferred from the selection
(gully+MH, many gullies + one MH, gully only, MH to picked point). Numeric
prompts (downpipe length, invert offset, slope) are remembered between runs.

**Merge Pipes** - selection-driven: collapses straight runs of pipe into
single pipes. The dialog also picks the merged pipe's WORKSET:
'(my active workset)' (the default) puts every merged pipe on YOUR
current workset, '(keep from the merged pipes)' keeps their shared
one (mixed runs land on the active workset, reported), or choose a
named workset - remembered between runs. Select the pipes that make up a run (the couplings between
them can be left unselected) and click - or click with NOTHING selected
and pick the pipes in the view, finishing on the options bar under the
ribbon; every set of pipes that line up
end-to-end - the turn between them can be any angle, offset to the side
up to one pipe diameter, any gaps along the line allowed - is replaced
by ONE pipe spanning the run's
two extreme endpoints at their EXACT XYZ (nothing re-projected or
rounded). The originals and the couplings that sat entirely inside the
run are deleted; fittings where the run meets the rest of the model
(elbows, tees) are kept and reconnected to the new pipe's matching end.
The new pipe inherits the run's longest segment - pipe type, system
type, pipe segment (the material + schedule, which drives
Material/Schedule/Roughness), level, Mark, comments - and the run's
diameter (the largest when a run mixes sizes, reported). The workset is kept when every merged
pipe shares one; when they differ the new pipe lands on the ACTIVE
workset and the report says so. A settings dialog opens first: re-grade
each merged pipe at `1 : n` (remembered), choosing whether the TOP or
BOTTOM end's level stays exactly as it is (the other end's Z derives
over the plan run; XY never moves) - or untick to keep both extreme
endpoints exactly. Runs with a gap larger than a
coupling are flagged in the report; selected pipes that line up
with nothing are left untouched. Everything is reported in the DCAutomate
output window - no popup at the end.

**Quick Merge** - Merge Pipes without the dialog and without any
popups: merges the selected pipes using whatever the Merge Pipes
dialog last remembered (slope on/off + ratio, which end's level to
keep, workset), writing the outcome to the output report only. With
nothing selected it drops into pick mode (pick the pipes, then Finish
on the options bar). Change the settings by running Merge Pipes
itself.

**Connect Fixtures** - selection-driven: pick ONE pipe (the main run)
and any number of plumbing fixtures; each fixture gets a vertical
downpipe from its outlet connector, an elbow, a sloped branch falling
at 1:n toward the main, and a TEE JUNCTION where it meets it - the
main is split at the branch point and the two halves + branch joined
with a tee (a takeoff only as a reported fallback). Successive tees
keep splitting the main; each fixture ties into whichever piece spans
its position. One proper dialog drives it: branch diameter in mm
(default: the fixture outlet size, snapped to the main type's routing
sizes), the branch slope ratio `1 : n`, optionally re-grading the MAIN
at its own `1 : n` before anything is drawn (its low end stays put,
the field is prefilled with the main's current gradient), and the
upstream invert - by default it stays where the model currently puts
it (each branch meets the main's centreline as it lies and the elbow
level derives back up the slope; the dialog shows the first fixture's
resulting invert), or untick and type an absolute level to fix the
elbow invert for every fixture instead. Branches take the main's pipe
type, system type and level; diameter and slope are remembered between
runs. A fitting that can't be placed never fails the branch - the
pipes stay and the miss is reported.

**Connect Inflow to Collector** (Pipe Networks panel) - the
node-driven sibling of Connect Fixtures. THE COLLECTOR FINDS ITSELF: a candidate pipe DIRECTLY UNDER
the node takes the drop straight down; otherwise THE single ray along
the node's drawn ARROW (the wire, 180 degrees off the API facing - no
other direction is ever tried, so a miss can never veer 90 degrees
onto the hand axis or behind the arrow) picks the first CANDIDATE
pipe it meets. A node whose arrow hits NO candidate is SKIPPED and
listed in the report - there is no nearest-pipe last resort any more:
blind-nearest let mis-rotated nodes chain into each other's fresh
branches and build a star of criss-crossing runs at one point. Every
aimed pipe keeps - or is given - its own collector network
name. The dialog's 'Pipes workset' picks WHICH workset's pipes are
candidates ('(any workset)' to open it up, remembered between runs) -
so rays never latch onto random pipes from other systems. With
NOTHING selected the dialog opens straight away (no picking): the
family cascade plus the 'Node workset' filter choose the nodes to
run on, both remembered between runs. Pre-select ONE pipe together with the nodes to FORCE it
as every branch's collector instead; only then do the main resize /
re-grade options apply. Choose the nodes BY SELECTION - pre-select
them (with or without the forced collector pipe), or pick them when
prompted (any mix of types) - or
finish the pick empty and drive it by family type:
Each branch LEAVES ALONG THE NODE'S ROTATION - the facing ray decides
where it tees into the collector (a miss skips the node) -
and the family's **Drop Pipe** yes/no picks the geometry: ticked (or
absent), the classic drop-under-the-outlet then graded run; unticked,
the 1:n run starts straight AT the outlet and a vertical drop lands it
on the collector (the typed invert doesn't apply there - the outlet
pins the run). Tee fittings only place at right angles, so a branch
arriving at an angle SQUARES its last bit: it elbows just short of the
collector into a short perpendicular stub (2 x diameter, min 300 mm)
and tees in square - angled branches connect properly instead of
stopping at the pipe. Sync Input Nodes and Apply Edits re-read rotation and the
toggle on every rebuild, so turning a node re-aims its branch.
select (or pick) ONE main pipe, then choose the node family -
CATEGORY, then FAMILY, then TYPE (EVERY placed point-placed family is
offered, all categories - a pipe connector is not required, families
without one such as Generic Model chambers use their location/bounding-
box bottom as the outlet and their DIA parameter as the size - types
listed with placed/unconnected counts), or
type in the SEARCH box to match across all three at once - a 'Dia from'
picker choosing WHICH family parameter carries the pipe diameter (the
type's numeric parameters with sample values, or the outlet connector),
a branch gradient, a FIXED branch diameter override, the branch pipe
type and system (defaulting to the main's own), and the upstream invert
(keep it where it currently is, or pin an absolute level). The MAIN gets
options too: set its DIAMETER (prefilled with the current bore; changing
it resizes the main before anything connects) and optionally re-grade it
at its own 1:n, keeping the UPPER or LOWER end where it is. Everything
models in ONE go - a single undo step. Every still-unconnected node of that type gets a
drop pipe from its outlet - diameter taken from THE NODE's own connector,
snapped to the main type's routing sizes - a bend, a run falling at 1:n
to meet the main as it lies, and a TEE JUNCTION into the main (segment
tracking across the splits, same engine as Connect Fixtures).
Already-connected nodes are left alone; family type and gradient are
remembered between runs. Every branch it builds is TRACKED in the
project's file store (node, pipes, fittings, settings, the main's
line).

### Networks

Networks are COLLECTOR runs. Node type names carry just system and
flow (`STORMWATER - IN` - no network numbers to keep unique), and
every collector pipe a series of branches feeds into gets its own
automatic identity: `STORMWATER - IN - C1`, `C2`, ... (reused from
what's already stamped or tracked, so numbers stay stable). Everything
a collector owns - nodes, branch pipes, fittings (including the
couplings Revit inserts by itself) and the collector's pieces -
carries that name in a **`pyMEP_Network`** instance parameter (a
shared parameter DCAutomate binds automatically, under Identity Data). Nodes to
Main, Sync Input Nodes and Apply Edits stamp it on everything they build;
the dashboard launch backfills older models from the tracking
registry. The parameter IS the network map: schedule it, filter views
by it, and ADD any manually drawn pipe to a network by just typing the
value in its Properties - it shows up in the dashboard as a stamped
extra. A value with no nodes at all becomes its own dashboard network.

**Drainage** (the big launch button) - opens the drainage networks 3D dashboard. It scans
every placed family whose FAMILY name contains the Network Settings
filter word (default `node`), groups the instances into networks by
their TYPE name (`STORMWATER - IN - N1` reads as system STORMWATER,
flow IN, network N1), joins them with the tracked branches and the
mains they tee into, and opens the lot in a browser 3D viewer (same
design as the LandXML dashboard, fully offline). The dashboard is
REBUILT from the model + registry on every launch, so running Nodes to
Main populates it automatically. Click a network in the viewer to edit
it: branch diameter / gradient / pipe + system type, main diameter /
gradient (upper or lower end kept), the INVERT LEVEL of the main's
upper or lower end, and the workset - Preview redraws the network in
3D, and **Undo** steps the dashboard's pending edits back one change
at a time (field edits, previews, reverts - the 3D view, the edit card
and the documented file all follow). **Save changes for Revit**
documents everything into ONE
`pymep_network_edits.json`: the first save asks where the file lives
(Chrome/Edge - the browser then keeps writing to that same file on
every further change, automatically), so the model update is a single
click on Apply Edits. Browsers without that support download a fresh
copy per save instead. Every save carries a timestamp.

**Apply Edits** (stacked, big icon) - picks the newest edits file out of
the configured folder (default: Downloads) and adapts the model to it:
mains resized, re-graded and set to the typed end invert, worksets
moved, and every tracked branch teeing into a touched main
delete-healed-rebuilt against the main as it now lies (the same
machinery as Sync Input Nodes) - one undo step. The applied save's
timestamp is remembered, so the same save never applies twice - while
the edits file itself stays in place for the dashboard to keep
writing to. Asks first unless the confirm toggle is off.

**Network Settings** (stacked, big icon) - the dialog behind both buttons:
the INPUT-NODE filter word (families whose family name contains it),
the folder the dashboard's saved edits land in (blank = Downloads), and
whether Apply Edits asks before changing the model. Saved per user.


### Parameters

**Bulk Change** - a spreadsheet of parameter values where a block of
cells takes a new value. The main way in is an existing schedule: its
elements become the rows and its parameter fields the columns, in
schedule order and under the schedule's headings (count, formula and
room fields are left out; hidden fields can be ticked back in). The
open schedule is picked when the button runs from a schedule view, and
rows selected there limit the table to them. Filtering by category,
then family and type (or all of them) is the alternative, picked
automatically when the run starts from a selection in a model view.
Tick more parameters (a search box narrows the list) to add columns
beside Element Id and Family : Type. Select cells in one column
the Excel way - click, Shift+click, drag, Ctrl+click, or "Select whole
column" - type the new value and press "Change selected cells" or
Enter. The status line says how many will change before you press it;
the values are written in one transaction, read back into the grid, and
the dialog stays open for the next change. Schedule fields are read by
their parameter id, so built-in and shared parameters are found whatever
the heading says. Type parameters (marked
`[type]`) are written once per type, which changes every instance of
it; read-only and element-reference parameters show but cannot be
changed; numbers are read in the parameter's project units, text keeps
exactly what you type so letter case can be fixed. Click a column
header to sort - numbers by value whatever their unit, text with numbers
in it naturally (P2 before P10), blanks last; again to reverse,
Shift+click for a second column. Column filters narrow the rows:
contains, does not contain, equals, does not equal, starts with,
greater / less than, at least / at most, is blank / not blank, with
`;` between alternatives (`contains 16;17`); "Filter to selected
values" keeps the rows whose cells match the ones selected. Filters
stack, show above the table and go with a click; "Select whole column"
then picks only the rows still shown. The chosen parameters are
remembered per category.
Each Change is one undo step, and the output window lists every value
changed when the dialog closes.

**Replicate Parameter** - generic utility: pick a placed family type, a
source parameter and a writable target parameter; the value is copied onto
every placed instance of that type, with a preview table and safe type
coercion.

**CSV to Parameter** - set one instance parameter on the elements of a
category from a CSV file. Pick the category (or keep to the current
selection), the CSV, the element parameter and CSV column that identify
each element - Mark against the file's Mark column - then the parameter
to set and the column with its new values - Peak Load from a "Peak Load"
column. The dialog counts the matches as you choose; "Preview in
browser" lists every element with its current and new value, the CSV
rows no element claimed and keys that sit on more than one row (the last
row wins); Apply writes in one undo step and reports what changed, with
a results CSV in the export folder. Matching ignores case and
surrounding spaces and reads Excel's 1604.0 as 1604. Text parameters
take the cell as it is, whole-number and yes/no parameters check the
cell first, and measured parameters read it in the parameter's project
units (1250 into a kN parameter is 1250 kN; a unit suffix Revit
understands is accepted). A blank cell leaves the parameter alone unless
you untick that.

### Project Data Transfer

Both buttons drive ONE sectioned dialog. Sections: VIEW TEMPLATES,
FILTERS, LEVELS, FILL PATTERNS, LINE PATTERNS and LINE STYLES
(Lines subcategories: projection weight, color, line pattern by
name) - each section carries its OWN include tick (above its
Select... button; an emptied selection unticks it automatically) and
a grouped picker (the template picker groups by view family, so
Floor Plan / 3D / Section works as a filter; the fill pattern picker
by Drafting / Model; ticks survive group and search changes). The
export's auto tick DRIVES the filters section: with it on, the
filters pick is exactly the filters the picked templates use -
live, 0 templates = 0 filters - and its Select button rests; untick
auto for manual control (Tick EVERYTHING switches it off so
everything really means everything), and Go re-asserts it so
templates can never export without their filters. The import flavour also carries the
update-or-skip choice for existing same-name items, a 'Tick
EVERYTHING' button (all sections, all items in one click), and a
DRY pre-flight box listing what CANNOT import cleanly right now -
missing shared/project parameters, unresolvable rule targets,
templates with no donor view, patterns / levels / phase filters
that are neither in the file nor the model - before anything runs
(the full list also lands in the report). It imports in
the order that kills the degrade causes: patterns and line styles
first, then levels. Before the run, a NAME MAPPING window lists
every picked file name with no exact match in this model - levels,
filters, fill patterns, line patterns and phase filters - each with
a dropdown of this model's names: pick one and every reference
redirects to it (the file's own copy is reported 'mapped', not
imported), or leave '(import as is)' to bring it in as new. Names
that match exactly map to themselves and are not listed. It then
imports levels
(names + elevations; with update chosen an existing level MOVES to
the file's elevation - reported), then filters, then templates - so
overrides and view ranges resolve against what was just brought in.
Fill patterns serialize their full grid definitions (angle, origin,
offset, shift, dash segments), line patterns their dash/space/dot
segments; the built-in Solid and solid fill are never exported (they
exist everywhere).

**Export Project Data** - write the picked view templates (plus
standalone rule-based filters) to ONE version-agnostic JSON file;
filters referenced by the picked templates ride along automatically
while the filters section is ticked.
Everything serializes by NAME, never by element id: filter rules
(nested AND/OR logic, inverted rules, string / double / integer /
element-id rules, built-in / shared-GUID / project parameters),
category visibility and graphic overrides (line weights, colors, fill
and line patterns by name, `<Solid fill>` and Solid special-cased),
per-filter overrides, view range (plan families, levels by name),
phase filter and the controlled-parameter scope
(`GetNonControlledTemplateParameterIds`). The JSON crosses Revit
versions (export from 2025, import into 2022 - API drift lives in a
compat shim), diffs cleanly in git (`sort_keys`, 2-space indent) and
can be hand-edited or generated. Selection filters cannot cross
models - reported skipped. Every item exports in its own try/except;
the report tables exported / skipped / degraded per row.

**Import View Templates** - pick a JSON written by the exporter,
choose which templates / filters to bring in (grouped list), and pick
the clash rule up front: update existing or skip existing. Filters
import first, then templates; a same-name filter is updated IN PLACE
(`SetCategories` + `SetElementFilter`) and a same-name template of
the same view family is updated in place too - views keep their
template assignment, nothing is deleted and recreated, and importing
the same file twice is idempotent (no "Name 1" duplicates). New
templates are minted from a throwaway view of the right family
(plan / 3D / drafting) or, for sections and elevations, from an
existing view of that family as donor - the full serialized state is
applied after creation so the donor's state never bleeds through,
and the uncontrolled-parameter list is set last. A filter whose rules
cannot be resolved here (missing shared parameter, category, or named
element) is skipped whole - its logic is never silently altered.
Missing fill / line patterns, unmatched levels, unknown phase
filters and absent subcategories degrade that one entry with a note.
One transaction group = one undo step; the summary table shows
created / updated / skipped / degraded with a reason per row.

**Replicate Parameter** - generic utility: pick a placed family type, a
source parameter and a writable target parameter; the value is copied onto
every placed instance of that type, with a preview table and safe type
coercion.

### Topography

**Align to Topo** - drops family instances onto a surface: pick the
family types (searchable checkbox list of every placed Family : Type),
pick Toposolids / Topography / Floors (a pre-selection is used when you
have one), and every instance of the chosen types gets its Elevation
from Level set so it sits on the TOP of the chosen surfaces at its own
X,Y (vertical projection, nearest hit - so stacked surfaces resolve to
the top one). Instances not above any chosen surface, or already on it
(within 0.5 mm), are reported and left untouched.

**Cut Toposolid** - excavates a Toposolid using the bottom outlines of the
selected MEP elements (vertical cut, +50 mm above the top so it always breaks
the surface). Cutter instances stay in the model tagged with the comment
`pyMEP_TopoCut`; deleting a cutter removes its cut.

**Drape Floor to Topo** - drape the selected floors onto the
Toposolid / Topography below them (host model or links). One dialog
drives it: the floor's sketch boundary is sampled at the spacing you
type - or tick **Existing corners ONLY** to drape just the sketch's
own corner points, nothing else - plus an optional interior grid
with its OWN X and Y spacings ('match edges' ties the X spacing to
the edge spacing, 'match X' ties Y to X - tick both and one number
drives everything). Each
sample is ray-cast straight down onto terrain, and every hit is
added as a slab-shape point so the floor follows the ground - up or
down, whichever way the terrain lies. The dialog also chooses WHICH
terrain catches the rays: '(all terrain)' uses every toposolid /
topography in the host model and links, or pick ONE surface from the
list and only it counts; and where surfaces stack at the same plan
position, a TOPMOST / LOWEST switch decides which one wins. Complex footpath-style floors work: curved and full-circle sketch
edges are sampled at the same typed spacing along their length (a
point every 5000 mm along a curved kerb, say), and a boundary point
the slab rejects - shape editing approximates arcs with straight
segments, so a point on the true arc can sit just outside - is
retried ~50 mm inward with a fresh ray and counted in the report.
Floors with openings are handled (hole loops are respected when the
grid is generated and stay empty). Select the floors first, or click with nothing selected
and pick them ONE BY ONE in the view - a single ESC (or right-click)
continues with what you picked, no options-bar Finish click (Revit
never routes the Enter key to a command in pick mode, so ESC is the
keyboard's 'done'). Every choice is remembered between runs.
Rays that miss (no terrain at that plan position) are counted per
floor in the report. Revit 2022-2026.

### Chamber Drawing Setup

**Chamber Sections** (four buttons) - the chamber detailing workflow in ribbon
order:

* *Create Sections* - creates four named section views (`{Mark} SIDE A..D`)
  around each chosen chamber, aligned to its rotation, and **auto-writes the
  chamber-section association records** - so the normal workflow is just
  Create Sections, then Update Positions later. No separate Associate run
  needed for sections made here.
* *Update Positions* - re-finds each associated chamber (Mark first,
  ElementId fallback) and moves/rotates its section views back into position
  after chambers have moved. Preview + one confirm. This is the recurring
  button.
* *Match Sections* - for manually-drawn sections only: matches sections to
  their nearest chamber (one dialog pass), then renames them
  (`{Mark} SIDE A/B`) and/or stores associations - the old Rename and
  Associate buttons merged into one matching run.
* *Dimension Section* - with a chamber section view active, one click creates
  the column/row chained dimensions, chamber width/height dimensions (between
  the reference-plane pairs configured in Settings), and a spot elevation on
  every duct centreline.

**Chamber Plans** - creates a scope box per chamber (copied from a seed box,
preferring one named `sample_scope_box`), then creates a cropped plan view for
every chamber scope box that doesn't have one yet - including boxes from
earlier runs. Idempotent: existing boxes/views are skipped, and a preview
confirm lists what will be created.

Associations are stored per model in
`pyMEP_exports/<model>/chamber_section_links.json` (in %APPDATA%\pyRevit).

### Annotate

**Annotate** (three buttons) - annotation tools, all working on a
pre-selection in the active plan view:

* *Annotate* - one TextNote per BANK of parallel pipes, conduits or
  ducts (one kind at a time), built from ordered parts - prefix,
  combination (`2x2`, swappable to up-x-across), size (`150Ø`,
  `400x250` for rectangular ducts) and slope (pipes only) - each with
  its own suffix and optional line breaks, all set in a dialog with a
  live preview and remembered between runs. Banks are read from the
  geometry (parallel, within the bank gap, overlapping); labels sit
  at the bank's mid-run at the configured offset with a leader back.
* *Pipe End Elev* - invert-level spot elevations at both ends of every
  selected pipe.
* *Pipe Dia+Slope* - writes `160mm @ 1:100` into the project parameter
  `MEP_pipe_dia_slope_label` on the selected pipes (or all pipes), for
  tag/schedule-driven labelling. Requires that instance text parameter on the
  Pipes category.

### Electrical

**Encasement** - the old Initialize / Build Ducts / Build Connections trio in
one button:

1. *With a selection* (pipes/conduits + fittings): prompts for concrete cover,
   exports the pipework CSVs, runs the offline conduit analysis (built into
   DCAutomate - no Python needed), and opens the 3D / plan HTML views
   for review. Then one confirm - "Build ducts + connections now?" - places the
   rectangular ducts from the fresh `duct_centrelines_<TS>.csv` and inserts the
   elbow fittings from `plan_bend_outlines_<TS>.csv` (exact same-run timestamp,
   not just "newest file").
2. *With nothing selected*: offers to rebuild ducts + connections from the
   latest analysis CSVs (post-review / repair path).

If the model already contains ducts or elbows with `C#-O#` style Marks from a
previous run, the button warns and offers to delete them first, so re-runs no
longer cross-connect old and new geometry. The report window stays open
whenever anything failed.

Duct type and MEP system type come from `Settings > Ducts`.

### COBie

**COBie / Uniclass** - populate COBie and Uniclass parameters from a rule
set. A rule names the elements it is for (categories, a family / type /
system pattern - contains, or a regular expression) and what to write:
Uniclass Pr / Ss / EF codes and a table of parameter -> value, with tokens
(`{family}` `{type}` `{category}` `{mark}` `{system}` `{level}` `{id}`
`{pr}` `{pr_title}` `{ss}` `{ss_title}` `{ef}` `{ef_title}` `{uniclass}`).
A new rule starts from the conventional set (the `COBie` flag,
`COBie.Type.Category`, `COBie.Type.Name`, `COBie.Type.AssetType`,
`COBie.Component.Name`, `COBie.Component.Description` and the six
`Classification.Uniclass.*` parameters). Rules apply top to bottom, a
later one overriding an earlier one per parameter. Missing parameters
can be created as shared parameters (group `pyMEP COBie`, GUIDs derived
from the names, bound to the rules' categories); an existing one is used
as it is. Uniclass codes are searched in CSV exports of the official
tables (a folder you point at - nothing is bundled). **Dry run** reports
every change without touching the model; **Apply** writes them in one
undo step. Both save a CSV report to the model's export folder. The rule
set lives in `project_files/cobie_rules.json` there and can be exported /
imported.

**COBie Check** - read-only report: elements per category flagged yes /
no / unset, flagged elements without a Mark, Pr or Ss code, and Marks
shared by several flagged elements. Two CSVs.

### Struct

**Add to Pile Sequence** - close missing numbers in a pile mark sequence.
Marks are
read as a letter prefix plus a number (P1604 -> P, 1604), grouped by
prefix; the number alone is the order and the prefix and zero padding are
kept when a mark is rewritten. Each set of foundations is one leading digit
(1000-1999, 2000-2999, 6000-6999) and the tool works on one set at a time:
only that set's piles move, and a move that would run past the set's last
number is refused. Type the missing numbers (`1605, 1606`, `P1605 P1606`
or `1605-1608`): every pile above them moves
down by one for each typed number below it - with 1605 and 1606 missing,
P1607 becomes P1605, P1608 becomes P1606, P1609 becomes P1607 - and the
old top numbers come free for new piles. A tick can widen the typed list to every other gap in the set, but
an empty box always fills nothing - the tool never closes gaps on
its own. A typed number that is in use or
above the last pile is refused. Marks with a suffix such as `P1604-1`, and marks without a number,
are left alone and listed. **Preview in browser** opens a page with two
tabs: the Table of the whole sequence with renames (yellow), freed numbers
(green), duplicate marks (red) and gaps (grey), and the Plan - every pile
drawn where it stands, north up, coloured by what happens to it, with the
old and new mark and the change on hover, wheel zoom, drag pan and optional
labels, changes and suffixes highlighted. A tick gives every duplicate a suffix -
`P1608-1`, `P1608-2`, ... in element id order, the first one included,
skipping a suffix already in use there - and can run on its own with no
numbers typed. **Apply** renames in one undo step, lowest new number
first, and writes a CSV and an as-applied page to the model's export
folder.

**Number Unmarked Piles** - give every pile with an empty Mark a
number. Pick the category (Structural Foundations by default), the
prefix and the set (one leading digit, as above), or type any number in
a set nobody is numbered in yet, such as `3001` - it starts at x001. By
default the new numbers go above the highest number in the set; the
other option uses the gaps in the sequence first - the unused numbers
between the set's lowest and highest pile, lowest first - and then goes
above the highest. A set that runs out of numbers is refused rather than
spilling into the next one, and marks with a suffix such as `P1608-1`
hold their number. The piles take their numbers in the order they were
placed (element id), west to east or north to south, and a tick limits
it to the piles selected in the model. The prefix and zero padding are
the set's. **Preview in browser** shows the same table and plan as Add
to Pile Sequence with the newly numbered piles in blue; **Apply** writes
the marks in one undo step, selects the piles and writes a CSV to the
model's export folder. The mode and order are remembered.

### Site

**Place at Coordinates** - place a family type at typed coordinates on
a level. Search the loaded families by any words of the family or type
name ("pile 600" finds "Pile Cap : 600 dia"), with a category filter;
pick the level; say what the coordinates are relative to (internal
origin, project base point, or shared easting / northing) and their
unit (metres, millimetres, feet); then type one point per line as
`x, y` or `x, y, z` - z is the offset above the level and 0 when left
out. Lines paste straight from a spreadsheet, or from AutoCAD's ID
command as it writes them (`X = 47289.0     Y = 47289.0     Z = 0.0`,
the labels and spaces as they come; the Z is the offset above the level
like a typed third number), and one extra word on a
line (`P1605, 12.5, 8.0`) is written to the instance's Mark. Every
loaded family is offered and placed by its own rule: level based
families take the offset through the placement, columns and work-plane
based families get it written to their offset parameter, wall / floor /
ceiling / roof hosted families go on the nearest host at the point (a
wall within 1 m, a floor within 5 m vertically), 2D families and detail
items go in the active view, line based families and beams run along
`x1, y1, x2, y2` (a fifth number is z) or 1 m east when only a point is
given, and adaptive components have their placement points spread along
that line. All instances go in with one undo step, are left selected,
and the output window lists each with its element id, how it was placed,
and its typed and internal coordinates. There is no closing dialog -
one appears only when a point failed.

**Element Coordinates** - the coordinates of the selected elements
(pick them if nothing is selected): the location point of a family
instance, the start and end of a pipe, wall or line, else the centre of
the bounding box. A dialog shows them as internal, project-base-point or
shared easting / northing / elevation, in metres, millimetres or feet,
with the element's level and offset above it. "Copy table" puts a
tab-separated table on the clipboard for a spreadsheet; "Copy as x, y
lines" gives `name, x, y` per element in the format Place at Coordinates
reads, in the same system and unit. The output window keeps a copy in
all three systems.

**Move to Coordinates** - move the selected elements to typed x, y
coordinates: families, filled regions, annotations, pipes, anything
Revit lets move (pick them if nothing is selected). Each element is
measured at a reference point - the location point of a family
instance, the start of a curve, else the centre of its box - and that
point lands on the typed coordinates. One typed line moves the whole
selection together, the element highlighted in the list landing on it
and the rest keeping their spacing; one line per element pairs them in
list order; lines starting with a Mark (`P1605, 12.5, 8.0`) move the
element with that Mark. Lines in AutoCAD's ID format
(`X = 47289.0     Y = 47289.0     Z = 0.0`) are read too. An optional z
- AutoCAD's Z included - is the new offset above the element's level;
without it the height stays, and view-specific
elements only ever move in x, y. The preview lists every move with the
distance before anything happens; pinned elements are refused unless
the unpin tick is on; one undo step. The moved elements stay selected
and the output window has the details - there is no closing dialog
unless an element could not be moved.

### Bridges

Steel truss footbridges between two pairs of posts, designed in a
window that stays open beside Revit and modelled from it as a sloped
deck floor, structural framing, deck stiffeners and railings. Up to
v1.17 the builder was a page in the browser that saved a design file,
and a second button, Build Bridge, read the file back; from v1.18 the
builder is a window of the add-in with its own **Build in Revit**
button, and nothing has to be saved or read back to build.

**Bridge Builder** - once a bridge has been built in the model it is
kept as a bridge, so the button first opens the Bridges dialog (the
same window style as the other DCAutomate dialogs): a grid of the
bridges built here with their posts, member count, last build and a
status against the posts as they are now (unchanged, posts moved,
posts moved / levels changed, or which post is gone and how many of
the bridge's elements are left - or the real reason a post cannot be
read), with **Edit this bridge**, **Delete this bridge...** and
**Build a new bridge** buttons. Editing opens the builder on that
bridge's own posts with its saved design, and building it again
updates it in place (under a new name too, if the name was changed in
the builder). When one of its posts is no longer in the model, editing
offers to pick its four posts again - the bridge keeps its design and,
when built, its element ids - or to delete it. For a new bridge, pick
the two posts at the start and the two at the end: vertical structural
framing or columns already in the model (four posts selected
beforehand are taken as the two pairs). A post carries one bridge: if
one of them already carries one, you can edit that bridge on these
four posts (it moves onto them, keeping its element ids when built) or
delete it and build here. The midpoint of
each pair is the deck centreline at that end and the line between the
midpoints is the bridge direction; the post spacing gives the width,
the post bases the deck level at each end (so the deck slopes between
them) and the post length the default truss height. Each post's centre and faces come from its solid
geometry, read through the middle half of its height (so a base plate,
a cap or a bracket does not count, and a framing post whose location
line sits off its steel with its justification is still measured on its
steel): the size along the span sets where the chords stop and the end
diagonals' clearance is measured from, the size across sets the deck
edges and the end cross beams. When the geometry cannot be read the
type's size parameters (b, d, h ...) are used, as before; the line at
the foot of the builder says which. After every build and update the steel of
every member meeting a post (the chord ends, the end diagonals, the
plan braces there) is measured against the post faces by its full
extent (a member wider than the post, or running right through it,
counts), and any that still reaches into a post is named in the result
("INTO THE POSTS", with how far). The result also gives the posts'
size along and across and whether it was measured; when the posts'
geometry could not be read it says the steel was not checked rather
than reporting it clear. A typed chord extension (the "ext" value on
the elevation) that runs the chords into the posts is reported from the
design itself, and shows in red on the elevation. The builder then
opens with all of that and the model's framing, floor, stiffener and
railing types and levels.

The builder is a window of its own that stays open beside Revit: work
in the model, come back to it, build, change something, build again.
Its foot says what was done last - which posts the bridge is on and
how they were measured when it opens, what a build made, what went
wrong (in red). Whenever the window comes back to the front it reads
the model again, so a family loaded meanwhile is in the lists, a type
that was deleted falls back to the first of its kind, and posts that
were moved are measured anew and the drawings follow them. One builder
is open at a time: pressing **Bridge Builder** while it is open offers
to go back to it or to move it on to another bridge, and says so first
when the design has changes that are neither built nor saved. Closing
the window with such changes asks too. If the bridge's model is
closed, the window stays - the design can still be saved to a file -
and says that there is nothing to build in.

The builder has no settings form: the drawings are the inputs. **Undo** and
**Redo** in the toolbar (Ctrl+Z, and Ctrl+Y or Ctrl+Shift+Z) step back
and forth through the design's changes - each click is a step, typing
in a box is one step once you pause for half a second, and loading a
file or Defaults is a step too; the status line and the buttons' tips
say what is undone or redone. Inside a text box Ctrl+Z is the box's
own. The history lasts while the builder is open on the bridge (up to 200 steps); a
new change after an undo drops the steps that could be redone. Blue
values on the elevation, plan and section are clicked and typed over
(panel length, truss height, deck top, bottom chord level, chord
extension, how many cross beams sit between the posts, clearance,
railing inset); the level figure at
each end edge is clicked to type a survey level for that end - the
floor top at that end of the deck, where the floor stops at the post
faces, so the floor comes out at exactly the typed figures there
(blank goes back to the post base; a typed level is marked with `*`
and the deck, chords and gradient follow it); clicking a member, the deck or a
post opens a ring menu for its family, chord piece length, truss
planes, truss type, bracing, stiffeners or railing, with a right-click
doing the same. The family menu is a wide list with a search box:
type part of a name to filter it, Enter takes the first match. A 3D
view alongside draws the whole bridge (left-drag orbits freely, over
the top and underneath; right-drag pans; the wheel zooms about the
cursor; Fit, Iso and Under buttons); seen from above the deck hides
what is under it, so the cross beams, bracing and stiffeners show from
below. A right-click on any member there gives the same family menu.
The 3D view stays fitted to its room while the window is resized,
until you turn, move or zoom it; Fit, Iso and Under fit it again. The
ring's label sits just under the clicked spot (a dot marks it) so the
member stays visible. Escape closes a ring, a box or a panel, never
the window. The rest lives under
**Settings**: panels by target length or count (the diagonals' angle is
reported by the first diagonal and in the panel tile; it follows the
panel length and the truss height), the end
clearance, the cross beams between
the posts (blank follows the truss panels), the Revit level, end posts,
splitting braces where they cross, beams between the cross beams per
bay, the deck stiffeners (set out by spacing or by count) and their end
gap, railing inset.

A new bridge starts from the design last built in the model, so the
family types and settings carry over (the survey levels do not). The
Defaults button goes back to the design the builder opened with -
that last built design, the bridge's own saved one when it is being
edited, or the built-in defaults in a model that has no bridge yet.
Types that are not in the model fall back to the first type of their
kind.

Deck stiffeners are set out across the deck at an exact spacing from
each other, the set centred on the floor, with as many lines as fit
in the deck width keeping at least half a spacing to each edge: at
500 mm on the 3.28 m deck between 3.5 m side beam centres that is six
lines 500 apart, 500 in from the side beams, as the reference drawing.
The spacing is the dimension on the plan's
right edge and under the section, clicked to retype; a stiffener's
ring offers the spacing, one more or fewer (which switches to a count
across), the end gap and none.

The default truss is the Warren of the reference drawing: top nodes at
mid-panel, no verticals, so a 22.5 m chord in 2.5 m panels puts the
first top node 1.25 m in; Warren with verticals, Pratt, Howe, X and
Vierendeel are the other choices. On a sloping bridge the side frames
are true to the slope: each top node is where the line perpendicular
to the chords from its bottom node meets the top chord, not plumb
above it, so the Warren triangles are isosceles to the chord (verticals
lean with it); the chords themselves still end at the plumb posts.
The panels run from post centreline to post centreline: the end nodes
are where the chords meet the posts (as on the drawing, where the first
diagonal starts in the corner), so the end panels are the same as the
rest and every triangle has the same angles. The end clearance (150 mm
by default) no longer moves the nodes: the end diagonals - and the plan
braces that end at a post - stop that far short of the post faces,
their lines still running to the node (in Revit a negative start / end
extension; where Revit has none to set, the line itself is pulled back
along itself, so the angle is the same; 0 stops them at the post
face). The builder draws the cut-back member and its line on to the node
dashed. On Pratt, Howe and X trusses the end top nodes are on the post
centrelines too (the slope shift of the other top nodes is not applied
there). The truss height is to the top of steel of the top chord
(top chords are top justified), and the build sets the tops of the
four original posts to it - lengthening or shortening them - and
Update Bridges keeps them there. There is no top-plan bracing; the
plan bracing (by default one diagonal at a time from side beam to
side beam over two bays, alternating, as the drawing - the bays per
diagonal can be changed, and an X in every bay or none are the other
choices; a diagonal is always cut at every cross beam it crosses, and
"split each X at its centre" does the same for an X; the two buttons on
the plan, "Mirror bracing along" and "Mirror bracing across", mirror
the layout end for end and side for side - each is its own setting,
also on a brace's ring and in Settings), the cross beams
(on the side frames' bottom nodes, so they meet the brace connection
points - the end ones on the post centrelines, between the posts'
inner faces, with a family type of their own: click an end cross beam
on the plan, or "End cross beams..." on any cross beam's ring, and pick
a type, or "(same as the cross beams)" - the default - to follow the
cross beam type; changing it re-types the two in place on the next
build or update, and the build's report lists them as their own row; with a typed count they are spread equally between the
end nodes) and the optional beams between the cross
beams (a count per bay, spread evenly between the truss planes, tops
on the floor underside) sit under the deck. The deck runs to the outer faces of the posts along the span
(click its "deck end" value to type another offset from the post
centrelines) and sits inside the posts across, less the clearance.
Top and bottom chords are split separately on the two piece strips
under the elevation: click **+** to add a split and type the piece
length, click a length to retype it, and the dashed piece is the
variable one - it takes whatever is left of the chord and stretches
or shrinks as the span changes, so the typed pieces keep their
lengths when the posts move. The variable piece's length can be typed
too: the difference is taken equally from the pieces either side of
it (all from the one neighbour at a chord end), a neighbour that would
drop below 500 mm stops there and the other side takes the rest, and
a change the neighbours cannot cover is refused with a note. The last piece is the variable one
unless another is marked "Make this variable" on its ring, which also
offers "Add split after", "Remove piece", "Equal pieces" (fills the
strip with equal typed pieces) and "One piece". Pieces that add up to
more than the chord are refused with a note. Each chord has its own
framing type, as does every other role. Chord splices show as red
ticks. **Save design** writes `bridge_<name>.json`, the same file the
page wrote: the first save asks where (Downloads is offered) and every
later save overwrites that same file in place; **Save as...** picks
another file, and a save that cannot be written says why. **Load...**
reads one back - one the page saved as well. A design file is there to
keep a design or to pass it on; building does not need one.

**Build in Revit** - the amber button in the builder. It takes the
design as it stands in the window - nothing has to be saved first -
reads the four posts again (when
one of the design's posts is no longer in the model it says which and
offers to pick the four posts to build it on - an already built bridge
is then updated in place on them; posts that carry another bridge
offer to replace that bridge with this design) and
places everything in one undo step: the deck as a floor from post
face to post face along the span and inside the posts across (less the
clearance) with a slope arrow from start to end;
both trusses on the posts' centre points, so the side frames line up
with the original four posts (there is no other setting; older design
files that say otherwise are read as the centres), the chords butting
against the posts' inner faces (chords in their pieces, verticals,
diagonals as braces; the floor and the cross beams stay where they
are - the cross beams hang from the floor underside - and the bottom
chords sit so their centre is at the cross beams' centre, the rest of
the frame building up from there: the truss height is the bottom chord
line to the top chord line, so typing it moves the top chord and the
post tops with the chords; a typed "bottom chord" value on the
elevation fixes the chord level instead; the top and bottom chords each
have their own end at the posts - the post face (the near side of the
steel, the default), the post centre (the middle), or the far face (the
end of the post) - set from the "top chord to the ..." and "bottom chord
to the ..." values on the elevation, "Ends..." on a chord's ring, or
Settings; at the face a chord stops its cutback short - 10 mm by
default, "Cutback at the face..." / "Cutback at posts..." or Settings -
as a fit-up gap (a chord extension typed in an older design still sets
both chords' ends and shows in red on the elevation until it is
cleared). Revit is told not to auto-join the chord ends at the posts so
a join cannot pull a chord into or back from a post, and after the
post tops are set every member is checked against its line once more
(moving a post's top could drag a chord end joined to it) - the steel
check at the posts then skips a chord set to run into them; the end diagonals and
the plan braces at the posts are treated the same way - Revit is not
allowed to join their ends at the posts, the line is put back on its
node after placing, and each build or update checks it: an end
diagonal's line ends on the chord / post intersection like every other
diagonal on its node, and the result line names any end Revit still
moved off its node); the cross beams between the truss planes, the
end ones on the post centrelines and running between the posts' inner
faces, and any beams between the cross beams, with z justification Top
so their top sits on the floor underside; the plan bracing cut at
every cross beam it crosses with its centreline at the bottom chords'
centre (the chord line is its top of steel, and the chord type's
section depth is read for the half-depth) - and the cross beams, which run across
the fall, get a cross-section rotation equal to the slope so their top
face lies on the sloping underside (the sign is checked against the
placed instance and flipped if Revit turned it the other way); the deck
stiffeners hosted on the floor's underside, running along the span
between the cross beams - after placing one, its geometry is checked
against its line and a family that comes out above the underside is
flipped to the other side of its face, or moved down, so it hangs
below a thin plate deck rather than through it; and the railings,
chosen on the deck's ring, in Settings or by clicking the dashed
railing in the section, hosted on the deck floor (the host is set and
checked, and the report says how many took) at a typed
railing-to-railing width centred on the bridge centreline, or along
both edges less the inset when no width is typed. Members carry the bridge name in Comments and every element id
is recorded against the bridge name in `bridges.json` in the model's
export folder, with the design file the builder last saved it to, if
it saved one. Building a bridge
that is already built - by name or by its posts - offers **Update in
place** (the default) or a rebuild with new elements. The build asks
its questions in Revit, selects what it built, writes its report to
the output window and ends with a message there, as Build Bridge did;
the foot of the builder then says in one line what was built, and the
drawings stand on the posts as they are after it. Building is refused
while another model is in front in Revit, and while the design cannot
be laid out. What is built counts as saved: the builder only asks
about changes made since.

If the window cannot be opened on a machine, **Bridge Builder** says
why and offers what it replaced instead: the builder as a page in the
browser, which saves a design file, and **Build from a saved design
file**, which reads one back as the Build Bridge button did (it lists
the designs in Downloads, can browse for one saved elsewhere, offers
another file when a post is gone, and asks before it builds a design
that was saved before its bridge was deleted). The choice is offered
again at the next press in that session of Revit, with "Try the
window again" beside it.

Updates are tracked: Build in Revit on a built bridge and Update Bridges
take the same path, which keeps element ids so dimensions and tags on
the bridge survive. Members still in the design are put on their new
lines, re-typed and re-justified in place; members the design no
longer has are removed and new ones added. The deck floor is kept
(re-typed in place if its type changed) when its outline and fall are
unchanged, moved with its stiffeners and railings when it has only
slid or turned, and rebuilt only when its outline, fall or level
changed - then its stiffeners and railings are made again on it, and
tags on those are lost; otherwise stiffeners and railings are kept and
moved onto their new lines.

**Update Bridges** - after the posts move or the design changes: opens
the same Bridges dialog with a tick box per bridge and its status
(including "newer design saved" when Bridge Builder saved changes that
are not built yet, and "layout updated in DCAutomate" when the bridge was
built by an older pyMEP whose layout gives different members for the
same design - updating redraws it with the current one), then for the ticked ones reads the posts again and
takes the newest design file saved for that bridge, then brings the
model to it in place as described above - element ids kept, so tags
and dimensions survive. A bridge whose posts have not moved, that
has no newer design and that was built by the current layout is left
alone. A bridge one of whose posts is gone is not ticked; its row and
the report say which post, and Bridge Builder > Edit picks its posts
again or Delete Bridges removes it. One undo step per bridge, and a
table says what happened to each.

**Delete Bridges** - the same dialog with a tick per bridge and two
buttons. **Delete ticked bridges** deletes their elements - only those
still in the model and still marked with the bridge's name in Comments
(every build and update re-marks them, so a renamed bridge's elements
carry its current name); anything else recorded for it, and its posts,
are left alone and listed - the deck first, its stiffeners and railings
going with it, one undo step per bridge. **Forget ticked (keep
elements)** only stops tracking them. Either way the posts are free for
a new bridge, and the record is kept under "deleted" in the tracking
file, so a design file saved before the deletion is not built again
from the file without asking (pressing Build in Revit in a builder
that is still open on the bridge is asking: it builds it anew). Undo brings deleted elements back but not the
tracking.

Revit drags the ends joined to a member along when the member moves,
so on an update moving one member could pull a neighbour that was
already in place off its node. Every member that stays is therefore
unjoined at both ends before anything moves; once all are on their new
lines every member is checked against its line and any that is off is
put back (a few passes), the joins are given back (except at the ends
that meet the posts) and everything is checked once more - a member a
join moves again is put back and left unjoined, and the result names
it; any member still off is listed as "STILL OFF THEIR LINES". Posts
picked again for a built bridge (before the builder opens, or when it
builds) keep the bridge's start at the same end whatever order they are picked
in, so its typed end levels, chord pieces and members stay where they
were. Bridges built before this show "layout updated in DCAutomate" in
Update Bridges, which redraws them with the check.

Build, Update and Delete all touch only a bridge's own elements: a
recorded id that is no longer in the model is made again, and one that
now points at some other element - a post, or anything not marked with
the bridge's name (its current name, the names it was renamed from, or
for a bridge renamed by an older pyMEP the one name most of its
elements carry, unless another tracked bridge has that name) - is never
moved, re-marked or deleted; the member is made new and the report
counts them. "Rebuild with new elements" deletes by the same rule. A
design file that names a gone post, for a bridge that has since been
moved onto other posts, is built on the bridge's current posts. After a
bridge is deleted, Bridge Builder still starts a new one from its
design.

Railing infill panels are whatever the chosen railing type draws; the
trusses are the structure above the deck.

### CAD Coordination

**Copy CAD Lines** - copy the lines of a linked or imported CAD (DWG,
DXF, DGN ...) into Revit. The CAD is the one selected before the click,
else the only one in the active view, else picked. A dialog lists the
CAD's layers with how many lines each holds (blocks included; a search
box finds layers by any words of their name, and "Tick shown" /
"Untick shown" act on the layers the search shows), the model's line
styles (the ones a detail or model line can take - <Thin Lines> or the
one used last time first), and where to make them: **detail lines** in
the active view (a plan or drafting view) or **model lines** on a level
picked from the list (the active view's level first). Every line is
laid flat on the view's plane or the level: lines, arcs, circles and
splines drawn flat keep their shape, a polyline becomes its segments,
and a curve with heights becomes straight segments in plan; anything
shorter than Revit's shortest line is skipped. Everything goes in with
one undo step, the new lines are left selected, and the output window
lists them by layer (made, failed, too short) - there is no closing
dialog unless nothing could be made. The ticked layers, the line style,
the choice of detail or model lines and the level are remembered for
next time.

### PRoW Bridge

DCAutomate's own panel: pyMEP has nothing like it. It works from the PRoW
markup set installed with DCAutomate in `content\prow` - the Bluebeam
markups of the PRoW bridge drawings, read off the PDFs as geometry in
millimetres on the page, with the drawing register and the engineer's
notes. Every marked-up sheet is bundled into views, one for each drawing
on it (a plan, a section, a detail), each with its title, its scale and
its rectangle on the page. Those views are what the panel builds: each
becomes a view in Revit with the engineer's (AK's) markups drawn in it,
on its sheet where it is on the PDF. Markups that belong to no view are
the sheet's own notes.

The set also knows what AK drew to say where things are: the grid bubbles
on the plans and the section marks (A-A, B-B, C-C) with the way their
arrows point. Plans are lined up by the first and sections are cut from
the second.

What the PDFs only hold as a picture, or as a piece copied in from
another drawing, is in the set drawn again, so it is built like the rest:

* Seven details, as lines, hatches, notes and dimensions at true size, to
  the engineer's figures: on S-0033 Section A-A, the durbar plan, Detail 2
  and the plan of the joint; on S-0040 the pile head detail and the pile
  schedule; on S-0011 the bearing plinth section. Each is in the view the
  picture was in. The picture, and the marks drawn over it, are shown in
  the window in grey dashes with *Never drawn* ticked.
* The notes copied in - the safety box on seven sheets, S-0040's
  foundation and piling notes, S-0011's bearing replacement notes - as
  notes and lists, word for word.
* The schedule of bearings on S-0011. The PDFs only keep its place, a
  crossed box marked BEARING SCHEDULE; the set has the engineer's own
  schedule (TBC-1 revision P01) set out in that box: the rules of its
  table as lines and a note in every cell, in the view BEARING SCHEDULE.
  It is as tall as the box, which makes it a little smaller than on the
  engineer's A4 pages (96 %, the letters 1.8 mm). The logo, the black band
  behind the column headings and the grey shading of some rows are not
  drawn - the headings are bold between their rules. The crossed box and
  its words are shown in grey dashes with *Never drawn* ticked; in a
  model where they were drawn before, *Draw again* on the view's row
  takes them away.

  The PDF cuts bearing C's special requirements (item 64) off at the foot
  of their cell, after "not less than 6 kN (PD". The set finishes the
  sentence with "6703 cl. 4.4.2).", the words bearing B's ends with, and
  the row is one line taller for it. Have the engineer confirm it; it is
  on the list of checks under *Hand-over and checks*.
* The schedule of pile reactions on S-0040. The PDFs have a pasted table
  of pile loads there, three rows with nothing in them; the set has the
  engineer's own schedule (TBC-3 revision P01) in its place, in the view
  PILE LOADS: both tables of reactions, the key to the actions, the key
  to the axes, the twelve notes and the list of revisions, its two pages
  side by side. Its letters are the size of the bearing schedule's
  (1.8 mm, the notes 1.7 mm), which makes it 78 % of the engineer's A4
  pages and 288 mm wide - far wider than the pasted table. The pile head
  detail beside it therefore stands 60 mm further right than its pasted
  picture. The key to the axes is a coloured picture on the PDF and is
  drawn again in black: three arrows from one point, with their names.
  The logo, the black bands behind the headings and the grey shading are
  not drawn. The engineer's file is named a draft and its notes call the
  pile actions preliminary; that, too, is on the list of checks.

  In a model where the pasted table was drawn before, its ten markups are
  still in the view PILE LOADS. The row says so, and *Draw again* on it
  takes them away and draws the schedule. A PILE HEAD DETAIL view that is
  on its sheet already stays where it was put: move its viewport 60 mm to
  the right, or delete the viewport and use *Place on the sheet*.

Two copied pieces are drawn as they were copied: the example detail on
S-0011 and the steelwork plan on S-0021. A drafting view gets them with
everything else in it; a view of the model waits for *Content copied from
other drawings* to be ticked.

The plans are held to the Revit model. AK sketched them by eye and over
prints, and wrote some of their dimensions as a guide. In the set they
stand on the lines of the model - as its IFC export of 21 December 2026
has it, the file that came with the markups (save 230) - and on AK's own
figures where the model has nothing: the bearings, their plinths and
plates, the joint plates.

* The plans of the abutments on S-0031 and S-0032, the pile layout on
  S-0040 and the plinth detail on S-0011 were to scale within a few
  millimetres. Their corners and the ends of their dimensions are on
  their lines, so every dimension measures what it says, and four that
  did not are put right: on S-0040 the 435 from a truss line to the
  middle of a pile is 450, on S-0032 a 945 is 950, and two dimensions on
  S-0011 that carry no figure measure 250 and 350.
* S-0033's two joint plans are the plans of S-0031 and S-0032 copied in
  at 86.6 % and measured in Bluebeam as if they were 1:20, so that 950
  read 823 and 5,400 read 4,676. Their dimensions read what the model
  has, and the plans are built true at 1:20: 15 % larger than on the
  PDF, grown from the middle of where the view is. The three joint
  plates stand where AK's 1550, 1550 and 3300 put them, and those
  figures, typed beside dimensions that measured something else, are on
  the dimensions themselves.
* S-0030's layout plan was sketched to no one scale: each abutment about
  1:32, the two of them half as far apart as that makes them. It is
  drawn again from the model at 1:100, with the model's grids and its
  three gabion walls. The section under it, sketched at about 1:54 under
  a title that says 1:100, is built true at 1:100 - a little over half
  the size it is sketched, shrunk towards its middle, which brings each
  abutment under its own on the plan. Its notes keep their size.
* The bubbles of B1 and B2 stood the other way round on the plans than
  in the model and in AK's own sections. They carry the model's names.

A markup that went 5 mm or more, or reads otherwise than on the PDF, says
so in the panel at the bottom when it is clicked (*Moved*: what the PDF
had, and what it is now); *PDF as marked up* shows the page as it came.
What looks meant was left as AK drew it and is listed under *Hand-over
and checks*: the deck 3,300 wide where the model has 3,280, the wall
south of the east abutment that the model does not have, the levels on
the abutment sections. The sections themselves were not put on the
model. The window shows the views that are built at another scale as
they are sketched, with the scale they are built at on their rows
("1:20 (titled 1:50)"). In a model where these views were drawn before,
*Draw again* on a view's row brings it up to date; and where the model
has moved on since that export, the set wants holding to a new one
(`docs/PORTING.md`, section 13.2).

**PRoW Bridge** - the panel's one button. It opens the PRoW Bridge window,
which stays open beside Revit while you work: click in Revit, click in
the window, in any order. Pressing the button again brings the window
back to the front. The window reads the model each time you come back to
it (F5 reads it again), and whatever it does there is one undo step in
Revit, named `DCAutomate: PRoW Bridge - ...`. What the browser dashboard
and the four buttons of earlier versions did is in it, and three things
they could not do: it knows what is left, it lines AK's drawings up with
the views of the model, and it builds the sections AK marked.

*The window.*

* *At the top:* how far the set is - `1,151 of 1,943 markups drawn · 789
  to go · 3 Revit would not draw` - and under it **Needs you**: what only
  you can do, most pressing first (`2 sheets to create`, `5 views to line
  up`, `3 sections waiting for a height`, `4 markups Revit would not
  draw`). On the right the three pages - *Sheets*, *Export*, *Hand-over
  and checks* - then *Build what's missing* and *More*.
* *On the left:* every sheet of the set with a small picture of it and
  where it stands - `Not in the model yet`, `12 markups to go`, `All
  drawn`, `Nothing to draw` - and drawn of wanted beside it. Click one to
  bring it to the front of the window. Under the list, *Also draw*: three
  kinds of markup that are drawn only while ticked (see *Leaving things
  out*).
* *In the middle:* the sheet, drawn from the markups themselves on the
  PDF's page. The wheel zooms about the pointer, dragging moves the
  sheet, *Fit* shows all of it and *Zoom to view* the view selected.
  Every markup is in the colour of where it stands - to draw, waiting for
  its view, refused by Revit, drawn, on the sheet already, left out - and
  the line under the sheet counts each. Above the sheet: *PDF as marked
  up* shows the page as it came instead, *Only what's left* hides what is
  done, *Colour by state* off shows the markups as the PDF has them,
  *View frames* the outline and name of each view, *Never drawn* what a
  redrawn detail replaced and the arrows Revit draws as the leaders of
  their notes. The sixth tick, *Click copies text*, changes what a click
  does (see *Copying AK's words*). The pointer's place on the page, in
  millimetres, is at the bottom right.
* *On the right:* the sheet's number, title and progress with *Build
  what's missing on this sheet* and *Open in Revit*; then a row for *The
  sheet itself* - its notes, lists and tables outside every view - and a
  row for each view. A row says where its view stands and what it needs
  next, has that as its button, and everything else it can do under
  *More*. Click a row, a view's frame or a markup and the panel at the
  bottom says what it is.
* *At the foot:* what the last job said. *Show the report* opens what was
  made, what was left and why, line by line; *Copy* copies it. The window
  writes nothing to the output window.

While Revit is at work, or waiting for you to click there, a yellow bar
says so (`Waiting for you in Revit: click the same point in the section -
Esc there gives up`) and the buttons wait.

*What a view needs.* A view of the markup set is drawn in one Revit view,
its home:

* A detail, a schedule, a key or a block of notes has nothing of the
  model in it: its home is a drafting view, made for it and named in
  capitals after its sheet and title (`S-0033 - DURBAR FIXING DETAIL -
  PLAN`), at the scale AK drew at. *Make its drafting view* makes it,
  draws its markups in it and places it on the sheet where it is on the
  PDF.
* A plan, a section or an elevation shows the model, so its home is a
  view of the model, lined up with AK's drawing. AK's notes, lines,
  hatches and dimensions are then drawn on top of the model, and what the
  model shows itself is left out: AK's own grid bubbles and section
  marks, and the bridge and ground AK sketched to scale.
  *Draw it as a drafting view instead* is always under *More* for a view
  you do not want cut from the model, and a drafting view made by an
  earlier version counts as its home until a view of the model takes
  over.

A drafting view gets every line AK shows in it - the bridge and ground
sketched to scale and what AK copied in from other drawings too, since
nothing else shows them there. Up to v1.10 those two kinds were left out
of drafting views as well unless ticked, which left 23 views as
dimensions and notes around nothing; a drafting view drawn then counts
its outlines as still to draw, and *Build what's missing* adds them to
what is there.

A markup counts as drawn only in the home its view has now. When a view
of the model takes over from a drafting view, the drafting view comes off
the sheet and is kept in the model; nothing is drawn twice.

*Lining a plan up.* Open your plan in Revit, or put it on the sheet, and
its row offers *Line up '<its name>'*. The window tries, in this order:

1. The grids AK drew. Where two of them cross on AK's drawing is where
   the model's grids of the same names cross, so two crossings settle
   place and turn, and one crossing settles the place with the turn taken
   from the way the grids run. The scale stays AK's. Crossings that fall
   outside what your plan shows mean it is the plan of the other
   abutment: it is refused, and says so. The names are the model's: AK's
   plans have the bubbles of B1 and B2 the other way round, and the set
   names them as the model does.
2. Its place on the sheet, where the plan sits on the sheet as it does on
   the PDF.
3. Else *Line up '<its name>' by clicking…*: click two points on AK's
   drawing in the window, well apart - two corners of the abutment, say -
   and then the same two in Revit. A click in the window snaps to the
   ends and corners of the markups. Two points that are more than 15 %
   further apart or closer together in the model than on the drawing are
   not the same two points, and are refused.

Once it is lined up, in the same undo step, the plan is moved on its
sheet to where AK drew it - never a pinned one - and AK's markups are
drawn in it. Your plan's scale and crop region are never changed: where
they differ from AK's drawing the row says so (`At 1:25; AK drew this at
1:20`, `Turned 37° against AK's drawing`, `The grids are 40 mm from
where AK drew them`). A plan turned a quarter turn is turned on the
sheet; any other turn is reported and left to you. How a view was lined
up is kept in the model, so it stays lined up for everybody who opens
it. *Forget this view* takes away what was drawn there and frees the
view; the view itself stays.

A plan lined up by its grids before v1.14 went by the bubbles as the PDF
has them and lies turned half round - its row says `Turned 180° against
AK's drawing`. *Forget this view*, then line it up again.

A section or an elevation you cut yourself is lined up the same way: by
its place on the sheet, or by one click on AK's drawing and the same
point in Revit. It is moved, not cropped or rescaled.

S-0040's pile layout is shown in two parts, one for each abutment. It is
drawn whole in one drafting view until one of the parts is lined up with
a plan of its own; from then on each part's markups go into its plan and
the title, which lies in neither, goes on the sheet.

*Sections from AK's marks.* A section whose mark (A-A, B-B, C-C) is on a
view that is lined up says `Ready to build from the A-A mark on PLAN ON
WEST ABUTMENT`. *Build section* cuts the model along AK's line, looking
the way the arrows point, at the scale AK drew at - 1:20 for the abutment
sections, whatever their titles say - and names it in capitals as its
drafting view would be named. Two things about it:

* Where AK's drawing of the section shows two grids the other way round
  than the arrows would have them, AK drew it from the other side: the
  section is built that way, to match the drawing, and the row says so.
  No section of the set needs it now: sections A-A looked like that only
  while the plans had B1 and B2 by the PDF's bubbles, and are cut where
  their marks are, looking the way the arrows point.
* It cannot know how high AK's drawing sits, so it stays off its sheet
  with nothing drawn in it until you say. *Set height…* asks for one
  point on AK's drawing in the window - the top of a wall, a corner of
  the pile cap - and then for the same point in the section in Revit.
  The section is then cropped to AK's view, placed on the sheet where AK
  drew it, and everything AK drew is drawn on top: lines, hatches, notes
  and dimensions. The drafting view that stood there before comes off
  the sheet and is kept. The height is remembered when the section is
  built anew.

A section AK gave no mark for (Section A on S-0030) has *Pick the cut…*:
with a plan in front in Revit you click the two ends of the cut and then
the side it looks at. The same works on a section or an elevation, for an
upright cut. A mark AK drew on a section is built from that section once
it is lined up and has its height - sections off a section.

*Build what's missing* - on a sheet's head for that sheet, at the top for
everything - does all of the above that needs no click from you, as one
undo step: the drafting views that are missing, the sections whose marks
are on views that are lined up, the hatch patterns, every markup that is
wanted and not drawn yet, and every view that is not on its sheet. What
it could not do without you is in the report and in the line at the top.
Sheets are made by *Create Sheets…* (the button of a sheet that is not in
the model, and under *More*).

A row's other buttons: *Draw N markups* draws what is missing in that
view and *Try N again* what Revit refused; *Draw again* takes away what
the panel drew there and draws it afresh; *Take away what was drawn*
only takes away; *Place on the sheet* puts the view where AK drew it;
*Open in Revit* brings the view or the sheet to the front there, and
*Show in Revit*, on a markup that is drawn, selects what was drawn from
it.

*Leaving things out.* Click a markup on the sheet to see what it is - its
kind, layer, view, author and date, where it stands and why - and untick
*Draw this* to leave it out; *Back to the rules* forgets the tick. A
view's row has *Draw this view* for the whole view. Three kinds are off
or on as a whole, under the list of sheets: *Bridge and ground sketched
to scale*, *Content copied from other drawings* and *The view titles AK
wrote* - the titles ticked to begin with, the other two not, as in the
dialogs. The first two speak for your plans and sections, where the model
shows the bridge itself: a drafting view gets both whatever they say. A
markup ticked by hand is drawn whatever its kind; the fields of
the title block stay out unless ticked on, since the sheet's parameters
write those. What is left out does not count as left to do, is not built
and is not exported. The ticks on markups and views are kept in the
model, so they are the same for everybody who opens it; the three kinds
are your own setting, the one the dialogs use. Something left out after
it was drawn stays until *Draw again* or *Take away what was drawn*; its
row says how many there are. That goes for what the set itself has put
something else in the place of since it was drawn, too - the pasted table
of pile loads, the crossed box of the bearing schedule.

*Copying AK's words.* Tick *Click copies text* above the sheet, and a
click on a note, a callout, a title or a dimension puts its words on the
clipboard, ready for Ctrl+V in Revit. The markup is selected as before, a
tag by the pointer and the foot of the window say what was taken (`Copied
4 lines: CONSTRUCTION …`), and nothing in the model is touched. What you
get:

* A note comes as AK typed it, not as the PDF wrapped it in its box: a
  sentence that runs over three lines on the sheet is one line, and wraps
  anew wherever you paste it. The line breaks and the empty lines AK
  typed are kept.
* A box that holds several notes - the safety box, a detail copied in
  with its labels - gives the one you clicked. A list comes with its
  heading and the numbers of its items typed in front of them (`1.`,
  `a.`).
* A dimension gives its figure (`950 mm`), also where the PDF measured it
  and the sheet shows no caption.
* The click goes for the words under the pointer first, so a line or a
  hatch across them is not in the way. A markup that shows no words - a
  line, a region, a rectangle AK sketched, whose measured area is all the
  PDF has for it - copies nothing, and the tag says `No words here`; so
  does blank paper.

The tick is off each time the window opens. A click that copies replaces
whatever was on the clipboard, an element copied in Revit included, so it
never does that unasked. While the window is asking for points or an
area, a click is for that and copies nothing.

*Hatches.* The first build makes the 25 PRoW fill patterns and a filled
region type for each way AK used one (named after its pattern, black,
with ` - Opaque` after it where AK had it hide what is behind), so every
hatch comes out as AK drew it. A type the model has under the name
already is used as it is. *More > Make the hatches* does only that.
*More > Hatches* chooses between *Each hatch its own PRoW pattern and
region type* and one type of the model's for all of them, as earlier
versions drew them. *More > Text*, *White boxes* and *Solid fills* pick
the types for those; the white boxes stay `White` where the model has
it.

*Export* - the second page. The sheet stays in the middle; on the right:

* *What goes into the DXF file*: this sheet at the size it is on paper;
  one view at its own scale with its base point at 0,0; an area you drag
  on the sheet, with a base point you pick (it snaps to the markups) and
  a scale you type; or every sheet, each into a file of its own in a
  folder you choose.
* *Text heights in the file*: the height of the capitals, which is what
  CAD calls the text height, or the font size.
* *Layers*: each with what it holds on this sheet, the filled regions
  pattern by pattern; the sketch geometry and the snapshots start off.
* What will be written is counted before you save, and *Save the DXF
  file…* writes it. The files are the ones the dashboard of earlier
  versions saved, byte for byte, for the same choices.
* *Save the text list…* saves the words of every markup of every sheet
  as a CSV file for a spreadsheet; *Save the hatch pattern file…* saves
  `PRoW hatches.pat`.

What is left out of the drawing is left out of the files.

*Hand-over and checks* - the third page: where the design stands, the
drawing register with what is edited and what is new, the hatch patterns
drawn out with *Make the hatches* and *Save the pattern file…*, the
construction sequence on S-0015, the checks worth doing before drawing
up - where the redrawn details do not agree with each other or with
another sheet among them - and the notes for the hand-over. To load the
patterns by hand instead: Manage > Additional Settings > Fill Patterns,
pick Drafting and click New, then Custom and Browse (Import in some
versions) to the file; Revit lists its patterns and takes one at a time -
leave its scale at 1.

*The dialogs of before.* *More > Create Sheets…*, *Drafting Views…*,
*Copy Markups…* and *Place Views…* open the four dialogs the panel had up
to v1.9. They work as they did, on the same markups, with the same types
and ticks, and report in the output window; the window waits while one
is open and reads the model again when it closes. Should the window not
open on a machine, the button offers these four instead and gives the
reason.

**Create Sheets** - brings the model's sheets in line with the register:
it makes the sheets of the drawings the model does not have, and gives
the sheets it has the register's number and name.

Which sheet is which drawing goes by the drawing number as the title
block writes it. Where the title block writes it from several parameters
- this project's writes Project Number (`HTR`), `SHEET_Number01` to
`SHEET_Number05` (`GHD`, `ZZ`, `BD`, `DR`, `S`) and Sheet Number (`0030`)
as `HTR-GHD-ZZ-BD-DR-S-0030` - Create Sheets reads it the same way: the
sheet parameters named `SHEET_Number` and a number are the parts, in
their number's order, and the drawing number is Project Number, the parts
and Sheet Number with dashes between them, the empty ones left out. A
model may have more of these parameters than its title block writes -
this one has `SHEET_Number01` to `SHEET_Number12` and writes five - so
the parts in use are as many as most of the model's sheets fill in, and
a register number fills in as many of them as it has pieces between
Project Number and Sheet Number. A
drawing's sheet is the one whose drawing number ends in its S-number
(`S-0030`); a sheet with none of the parts filled in is also the drawing
its Sheet Number is the last part of (`0030`). Where the model has no
such parameters, Sheet Number is the whole drawing number. Placeholder
sheets count, a real sheet before a placeholder where both do, then the
one already numbered as the register says.

The options at the top of the dialog are remembered:

* *Sheet Number takes only the last part of the drawing number* (on, and
  there only where the model has the parts) - `HTR-GHD-PR-BD-DR-S-0031`
  becomes Sheet Number `0031` and `SHEET_Number01`-`05` `GHD`, `PR`, `BD`,
  `DR`, `S`. Off, Sheet Number takes the whole number and the parts are
  left as they are.
* *Sheet names in capitals* (on) - "West abutment layout" is named
  `WEST ABUTMENT LAYOUT`.
* *Fill in the sheets' other parameters as on* a sheet chosen from a list
  (on) - the values filled in on that sheet, each with a tick: Drawn By,
  Checked By, Designed By, status and the like, the title block's own
  included, but not its number, name, issue date or the parts. New sheets
  take every value ticked; the sheets already in the model only those
  they have not filled in - empty, or Revit's own `Author`, `Checker`,
  `Designer` or `Approver`. The list offers the PRoW drawings' sheets
  first, the one with most filled in at the top.

Below them two lists, everything ticked; changing an option works them
out again and keeps the ticks given:

* *The register's drawings* - a new sheet for each drawing the model has
  no sheet for, with its drawing number, name and Sheet Number; those the
  set has no markups for yet say so. A drawing that has its sheet is
  locked out, greyed with the sheet it has ("already in the model: 0030 -
  ABUTMENT DETAILS"), and so is one whose Sheet Number another sheet has
  ("Sheet Number 0040 is taken by 0040 - PUMP ROOM") or another new
  drawing takes first.
* *Sheets already in the model* - each sheet that differs from the
  register, every difference as it is and as it will be: Sheet Number
  (`HTR-GHD-PR-BD-DR-S-0011` -> `0011`), the parts (`ZZ` -> `PR`), the name,
  the values to fill in. Each has a tick and the sheet's own tick takes
  all of them, so the changes go all at once (*Tick all*), a sheet at a
  time or one by one. Case counts as a difference; spaces at either end
  do not. A Sheet Number another sheet has is shown without a tick.

The new sheets take the title block most of the model's PRoW sheets use -
else the one on the sheet filled in from, else the only one loaded, else
the one picked from a list. One undo step takes everything back. The
output lists the new sheets and the sheets changed, with their drawing
numbers and what they were, then what was left unticked and what was
locked out; a value Revit will not take is reported and the rest goes
ahead.

**Drafting Views** - a drafting view for each ticked view. The dialog
shows the sheets with their views in a tree - ticking a sheet ticks all of
its views, and *Tick all*, *Untick all*, *Expand* and *Collapse* act on
the whole tree - each view with its scale, how many markups it holds and
whether its drafting view is in the model already. A view is named in
capitals after its sheet and title (`S-0031 - WEST ABUTMENT SECTION A-A`;
" (PRoW)" is added where a view of another kind has that name) and gets
the view's scale. Two options:

* *Draw each view's markups in it* - the view's markups, its bottom-left
  corner at the drafting view's origin: every line AK shows in it, the
  bridge and ground sketched to scale and the content copied in from
  other drawings included. The dialog does not ask about those two kinds.
* *Place each view on its sheet, where it is on the PDF* - as Place Views
  does it.

It makes a drafting view for any view ticked, a plan or a section too:
the window then counts that drafting view as the view's home until a
view of the model takes over.

A drafting view made before is used again - found by its name in any case,
else by its name with spaces and punctuation set aside, else by the
markups drawn in it - its scale stays, and what was drawn in it from the
same markups is replaced. A name that differs only in case goes into
capitals ("S-0015 - 1 Ground preparation", as earlier versions named it,
becomes `S-0015 - 1 GROUND PREPARATION`); the output lists the views
renamed. The ticks and options are remembered. One undo step.

**Copy Markups** - draws the markups of the ticked views in the active
view (a sheet, a drafting view, a plan, a section or elevation, a legend),
where they are on the PDF:

* on a sheet, at their place on the page: the title block gives the
  page's corner (on a sheet without one, the sheet's origin);
* in a view placed on a sheet, through its viewport, so they land where
  they are on the PDF;
* in a view on no sheet, with the corner of the PRoW view the view is
  named after (or of the one view ticked) at the view's origin and at the
  view's scale - else the page's corner.

A sheet's markups outside its views come as two: *Notes outside the
views* - the notes and lists on the sheet, the general notes in the
border's right-hand column among them - and *Title block entries*, the
number, title and status written into the title block, never ticked to
begin with: the title block writes those from the sheet's parameters.
The tree opens with what the active view stands for ticked: its PRoW
view, the whole sheet with its notes, or the views the viewport covers.
*Replace what was copied here from the same markups before* deletes that
first, so copying twice does not double anything. *Sketches to scale* and
*Snapshots* are asked about where the active view is a sheet or a view of
the model; a drafting view gets both, and the dialog says so in their
place. One undo step.

**Place Views** - finds the drafting views of the PRoW drawings, made by
Drafting Views or by hand, and puts them on their sheets where they sit
on the PDF. A view is found as Drafting Views finds it - by its name in
any case or with spaces and punctuation aside, or by the markups drawn in
it - and its sheet is its drawing's, found as Create Sheets finds it. The
tree by sheet ticks what can be placed and greys out the rest with the
reason: no drafting view found (with the name to give it), no sheet yet
(Create Sheets makes it), already on a sheet, or empty (Revit places no
empty view). A view the markups were drawn in is placed by its corner, so
they land exactly where they are on the PDF; one drawn by hand is centred
on where the view is on the PDF. *The sheet's notes*, under each sheet,
draws the notes and lists outside its views on the sheet - in place of
those drawn there before - in the types chosen. A copied note the sheet
has already, typed on it or in a legend placed on it - the safety box,
most often - is known by its words and left alone; Copy Markups does the
same on a sheet, and the output counts them. A name that differs from
Drafting Views' only in case goes into capitals. What was left unticked is
remembered; a view found later starts ticked. One undo step.

How the markups are drawn, by the window and the dialogs alike:

* Text is a text note per paragraph in the type chosen for all of them:
  `General Notes - (Opaque)` where the model has it, else - or with
  *PRoW's own* picked - black Arial with one text type per markup text
  size ("PRoW Arial 2.5 mm", "PRoW Arial 1.8 mm Bold") made the first time
  and left alone after that, so restyle them freely. With PRoW's own, a
  text box's frame becomes the note's border, its white background an
  opaque one.
* Notes that number, letter or bullet their lines (`1.`, `2)`, `(3)`,
  `a)`, `-`, `•`) become Revit lists: each item one paragraph with its
  next lines kept in it, sub-points (`a)` under `1.`) a level in, a list
  broken by a paragraph going on from its number. Markers Revit does not
  write (`a1)`, `ii.`, `1.5`) are kept as text, and so is a list Revit
  would number otherwise; where Revit will not take a list the note keeps
  the markup's text and the output says so.
* The notes copied in from other drawings wrap to the width they have on
  the PDF. In a text type that makes one taller than its place the empty
  lines between its paragraphs go; if it is still too tall, the output
  says by how much.
* The engineer's two schedules - of bearings on S-0011, of pile reactions
  on S-0040 - are the one place that does not take the type chosen for
  all text. Each cell is one note in PRoW's own type of the cell's size
  ("PRoW Arial 1.8 mm", the headings "… Bold", the title "PRoW Arial
  2.6 mm Bold"), with no background: a cell has no room for larger
  letters, and an opaque note would hide the rules around it. The small
  letters of a symbol - the `Ed,ser` after an N, the 2 of N/mm2, the `k`
  of Gk - are subscripts and superscripts of the note itself. The
  footnotes of the bearings are in italics and wrap at the table's width;
  the twelve notes of the pile reactions are in italics too and keep the
  lines the PDF sets them in, since they fill the width of their page.
  Should Revit not take that formatting, the notes are in ordinary
  letters and the output says once how many. To have a table in another
  type, select its notes in the view and change their type.
* Words underlined on the PDF are underlined text. A redrawn detail's
  title and the text in a redrawn table's cells are centred where they
  sit, whatever size the type is.
* A callout's leader, and a standalone arrow that starts at a note,
  become Revit leaders of that note, ending where the markup points. An
  arrow with no note near its tail stays a line.
* Dimensions are Revit dimensions between two short invisible lines at
  the points the markup measures - never on the model - and nothing is
  tagged. Where Revit writes the same number as the markup, the
  dimension shows Revit's measurement: at a view's own scale that is
  every dimension of the set but one. A markup with no figure shows
  Revit's measurement too, one with a word for a figure ("VARIES") shows
  the word. Where Revit would write another number - S-0020's "500",
  which measures 501.8; markups copied onto a sheet, or into a view at
  another scale - the dimension is given the markup's figure, and if
  Revit will not take a number in place of its measurement it is drawn
  as the markup draws it (lines, arrowheads, text). The output says
  which. The three views built true to the model (*Scales*, below) are
  true at any scale, so there Revit's measurement always stands.
* Lines are detail lines in Thin, Medium or Wide Lines by their weight,
  Hidden or Centre lines where they are dashed; curves stay smooth.
* Hatched regions keep their outline and are filled with AK's pattern,
  as a PRoW fill pattern and region type of its own (*Hatches*, above);
  with one type picked for all of them they are drawn in that - `White`
  where the model has it, as earlier versions drew them. The white boxes
  that hide things on the PDF are drawn over them in `White` where the
  model has it; small solid fills are solid black. Each has a list of the
  model's filled region types; PRoW's own gives the model's default type
  for hatches, a white masking type for the boxes ("PRoW Mask") and a
  solid black one for the fills.
* The types picked are the same for the window and the dialogs, and are
  remembered.
* Left out: the pictures and marks the redrawn details replace, view
  titles written on the markups unless *The view titles AK wrote* is
  ticked, the fields of the title block, what was ticked out by hand -
  and, in a view of the model, AK's grid bubbles and section marks, and
  the sketches and snapshots unless ticked. A drafting view gets the
  sketches and the snapshots always.
* Everything drawn carries the markup it came from (Extensible Storage,
  schema `PRoWMarkup`); that is how drawing again replaces instead of
  doubling, and how the window knows what is drawn. A view of the model
  carries how it was lined up (schema `PRoWView`), and the model carries
  the ticks and what Revit refused (schema `PRoWBridge`).

The window's report, and the output window for the dialogs, list what was
made, what Revit refused and why, and the new types. What Revit refused
is marked on the sheet in the window until it is drawn.

Scales: the sketches on five drawings were measured in Bluebeam at 1:20
while their titles say 1:10, 1:25 or 1:50 (S-0031, S-0032, S-0033's V1
and V3, S-0040's V1; the hand-over page says so). Their views are made
at 1:20, the scale they are drawn at on the sheet, so every dimension
reads as written; the window and the dialogs' trees show the title's
scale beside it ("1:20 (titled 1:25)").

Three views are sketched at no drawing scale, and are built true to the
model instead of as sketched: S-0033's two joint plans (sketched at
1:23.094, built at 1:20) and S-0030's section A (sketched at 1:54.25,
built at 1:100). Their lines, hatches and dimension ends are drawn at
the size the model has, whatever scale the Revit view stands at - change
the scale and they stay true, as a drawing of the model does - while
notes keep their size on paper. So they do not lie on the sheet as on
the PDF: each grows or shrinks about the middle of where its view is,
and is placed by that middle, not by its corner. S-0033's plans come out
15 % larger and reach about 25 mm further up the sheet, where the head
of a section mark comes within 5 mm of the paper's edge: move them down
a little, or give the views a smaller scale. Markups copied into another
view of them through its viewport (*Copy Markups*) are drawn the same
way, about the middle of where the view is on the PDF. A plan or a
section of the model lined up with one of them *by its place on the
sheet* is taken to have the middle of AK's drawing on the middle of that
place, and its row says so; if the markups then miss the model, line it
up by its grids or by clicking.

Revit 2022 cannot say exactly where a view lands on its sheet: there a
viewport is placed, and markups are copied through it, by the middle of
the view's crop region or of what it shows, and the report says to check
them against the PDF. Nor can it turn a viewport by a quarter turn: a
plan that lies turned is reported there and left to you.

### View

DCAutomate's own panel: pyMEP has nothing like it. Both buttons work on
the section whose **mark** is selected in a view - the head, the tail and
the line between them. The mark of a callout and the arrow of an
elevation count as well, so do views selected in the Project Browser, and
several can be selected at once. With nothing selected, the tool asks for
one mark to be picked.

**Place on Sheet** - put the section on the sheet of the view you are
working in. The sheet is the one the active view sits on, or the active
view itself when that is a sheet; when the active view is on no sheet,
the sheets are listed to choose from. Hold **Shift** as you click the
button and the list comes up whatever the view is on - for a section
that belongs on another sheet than the plan it was cut in. The section
gets a viewport where there is room for it: to the right of the view you
are in, else below it, to its left or above it, else in the clear place
nearest to it - and with no view to go beside, in the first clear place
from the top left. Clear means 10 mm away from every viewport and its
title and from what is drawn and written on the sheet itself (schedules,
text, lines, filled regions, symbols, pictures), and 20 mm in from the
edge of the title block. What touches on the sheet counts as one thing -
a table drawn of lines and text is kept clear of as a whole - but a line
that runs across more than half the sheet is a frame or a divider, kept
clear of by itself.

The title block's own lines are read the same way. Its long lines - the
border, and the line that sets off a strip of notes and titles beside or
under the drawing - are walls, and views go in the largest box that no
wall runs through: the drawing area, never the strip. A title panel that
stands in a corner of the drawing area is kept clear of as one thing.
What a title block shows without lines around it - a logo, loose text -
is not known to the tool, and a title block Revit gives no lines for
leaves the whole sheet as room, as before. When no place is clear the
view is placed all the same, beside the view you are in and over what is
there, and the closing dialog says so.

A section that is on this sheet already stays where it is. One that is
on **another** sheet is moved only after a question ("SECTION A-A is
already on sheet S-0030 - GENERAL ARRANGEMENT. Move it to S-0031 - DECK
PLAN AND SECTIONS?"); with several selected the question lists them and
offers to move them, or to leave them and place only the others. Moving
deletes the viewport on the other sheet and makes a new one here with the
same viewport type, rotation and title position - Revit cannot carry a
viewport from one sheet to another. A legend may be on any number of
sheets: it is placed, never moved. Everything is one undo step, and the
closing dialog says where each view went and offers to open the sheet.

**Duplicate and Place** - duplicate the section once for every sheet
ticked, and place each duplicate on its sheet. The dialog asks for:

- **Duplicate with detailing** - ticked, each duplicate takes the view's
  dimensions, text, tags and detail lines with it (Revit's Duplicate
  with Detailing); unticked, it shows the model alone (Duplicate).
- **New section marker for each duplicate** - Revit gives every section
  a mark and deletes the section with it, so a duplicate always has one.
  Ticked, the duplicates' marks show, on top of the original's.
  Unticked, which is how the dialog starts the first time, each
  duplicate's mark is hidden in every view: its *Hide at scales coarser
  than* is set to 1 : 1, and setting that back in the duplicate's
  properties shows the mark again. A view without that property has its
  mark hidden in each view that shows it now.
- **Sheets to place on** - every sheet of the model by number, with a box
  that finds sheets by any words of their number or name, *Tick shown*
  and *Untick all*. One duplicate is made for each sheet ticked - one of
  each view, when several were selected - and the foot of the dialog says
  how many that comes to ("3 sheets ticked: 3 duplicates of SECTION A-A
  will be made, one on each.").
- **The duplicates** - a table with a row for each: its sheet's number,
  its **view name** (the original's with the sheet's number, "SECTION
  A-A - S-0031", counted on while a view of that name exists), its
  **title on sheet** (what the original reads on its sheet, so the
  copies read alike), its **section type** (the types Revit offers for
  the view) and its **view template**: the original's own comes first,
  marked "(as the original)", then "<None>", then every other template
  the view can take. A row keeps what was chosen in it while its sheet
  is unticked and ticked again. A name Revit would refuse - empty, used
  twice, a view's already, or holding one of
  ``\ : { } [ ] | ; < > ? ` ~`` - is said in red, and the button waits
  until it is put right. A sheet that a view to be duplicated is on
  already says so under its name; it can be ticked like any other.

Each duplicate is placed where the original is on its own sheet when
that place is clear on the new one, else in the first clear place from
the top left, in a viewport of the original's type, rotation and title
position. Everything is one undo step. The output window lists every
duplicate with its sheet, type, template, whether its mark shows, and
where it was placed. The two ticks are remembered for next time.

## Settings keys

Written by the Settings dialog to `%APPDATA%\pyRevit\pyMEP_settings.json`
(the same file pyMEP uses - the keys are pyMEP's unless noted):

| key | purpose |
| --- | --- |
| `export_folder_override` | override the default per-file export folder |
| `duct_type_name` / `duct_system_type_name` | rectangular duct type + MEP system type used by Encasement |
| `pipe_type_name` / `pipe_system_type_name` | default pipe type + piping system type (Place Pipes) |
| `pipe_host_level` | Revit Level to host placed pipes on |
| `landxml_off_e_m` / `landxml_off_n_m` / `landxml_off_z_m` / `landxml_rot_deg` | survey transform for the placement buttons |
| `landxml_segment_name` | pipe Segment that receives LandXML pipe sizes |
| `dashboard_layer_workset_map` | saved layer-to-workset assignments (Dashboard > Place Pipes) |
| `dashboard_html_path` | override the dashboard HTML that Open Dashboard launches |
| `annotate_pipe_offset_mm` | perpendicular offset for pipe labels / spot elevations |
| `chamber_dim_pairs` | reference-plane name pairs dimensioned by Dimension Section |
| `gully_downpipe_length_mm` / `gully_invert_offset_mm` / `gully_slope_ratio` | remembered by the Gully to MH prompts (not in the Settings dialog) |
| `networks_filter` / `networks_edits_folder` / `networks_confirm_apply` | Networks dashboard: input-node filter word, edits-file folder (blank = Downloads), ask-before-apply |
| `dcautomate_github_repo` | DCAutomate's own key: `owner/repo` Install Update and Settings > Updates talk to (default `fadil-karim/digital-construction-automation`). A blank value, one of pyMEP's repositories (`fadil-karim/pyMEP`, `OttomanLabsAI/pyMEP`) or one of the repository's earlier addresses (`fadil-karim/DCForge`, `fadil-karim/Accelerated-Digital-Construction`) reads as the default, and a repository moved on GitHub is followed to its new address and a saved setting updated. A value saved under one of the key's earlier names, `dcaccelerate_github_repo` or `dcforge_github_repo`, is still read while this key is not set |
| `github_token` | optional GitHub personal-access token (private repo / rate limits; Settings > Updates) |
| `update_downloads_folder` | override the Downloads folder used by Install Update |
| `auto_close_output` | close each command's output window when it finishes (error reports stay open) - ON by default |
| `hide_output` | never show the output window: it is hidden while the command runs and closed at the end (an error or traceback pops it open) |
| `hidden_panels` | DCAutomate ribbon panels hidden from the tab (display-title prefixes; Settings > Ribbon Panels; applied live + on every start) |
| `topfam_label` / `topfam_delete` | Family at Pipe Top: last family type used, and whether the original is deleted afterwards |
| `lines_*` | Lines to Pipes dialog memory (style, workset, segment, dia, default gradient, invert, types) |
| `prow_draft_views` / `prow_draft_markups` / `prow_draft_place` | DCAutomate's own: PRoW Bridge > Drafting Views - the views ticked, and whether to draw their markups and place them on their sheets |
| `prow_titles` / `prow_sketch` / `prow_snapshots` / `prow_copy_replace` | DCAutomate's own: PRoW Bridge - the kinds of markup the window (*Also draw*), Drafting Views and Copy Markups draw or leave out (the sketches and the snapshots in a view of the model only: a drafting view gets both), and Copy Markups' "replace what was copied before" |
| `prow_text_type` / `prow_region_type` / `prow_mask_type` / `prow_fill_type` | DCAutomate's own: PRoW Bridge - the types picked for text, hatched regions, white boxes and solid fills, by name (blank: PRoW's own). Not set: `General Notes - (Opaque)` and `White` where the model has them |
| `prow_own_hatches` | DCAutomate's own: PRoW Bridge - each hatch drawn in a PRoW fill pattern and region type of its own (on unless turned off); off, every hatch in the type picked for hatched regions |
| `prow_sheet_split` / `prow_sheet_caps` / `prow_sheet_fill` | DCAutomate's own: PRoW Bridge > Create Sheets - Sheet Number takes only the last part of the number, names in capitals, the other parameters filled in (all on unless turned off) |
| `prow_place_skip` | DCAutomate's own: PRoW Bridge > Place Views - the views and sheet notes left unticked |
| `view_duplicate_detailing` / `view_duplicate_marker` | DCAutomate's own: View > Duplicate and Place - the two ticks: duplicate with detailing (on unless turned off) and a new section marker for each duplicate (off unless turned on) |

DCAutomate does not read pyMEP's `github_repo` key: the settings file is
shared with a pyMEP install, and the two products update from different
repositories. pyMEP's `script_folder` and `python_exe` keys are not used
either: DCAutomate needs no external Python.

## Ribbon order

DCAutomate builds its tab at every Revit start from `content\ribbon.json` in
the installed version: the panels in the file's order, each with its
buttons, stacks and split button, captions, tooltips and icons. Every
icon has a light and a dark version; from Revit 2024 on the set follows
Revit's theme, also when it is switched while Revit runs. Panels and
buttons are found by internal names that never change, so a caption that
changes between versions - the Setup panel's title carries the version -
is simply updated in place.

The same startup pass turns the icon-only buttons (the two-high stacks AND
the standalone Family at Pipe Top) into big unlabelled icons, leaves a
column of three or more alone, and hides the panels unticked in Settings >
Ribbon Panels. It runs once more on the first idle moment, when Revit has
finished laying out the ribbon.

When Install Update (or Settings > Updates) switches a running session to
a new version, the new version re-points every existing button at itself,
adds what is new and hides what it no longer has (nothing can be removed
from a running ribbon - it is gone after the next restart), then re-sorts
the tab's panels back into the file's order, since Revit appends a panel
added during a session at the end of the tab.

Revit builds each panel's layout ONCE per session, so a button added to an
existing stacked column has nowhere to go until Revit itself is restarted:
until then it sits on its panel on its own. Install Update says so in its
report.

## Lib modules

The shared modules of pyMEP became static classes in namespace
`DCAutomate.Lib` (or the framework, where noted): the part that needs no
Revit in `src/DCAutomate.Core/Lib/<Class>.cs`, the part that talks to Revit
in `src/DCAutomate/Lib/<Class>.Revit.cs`.

| pyMEP module | DCAutomate class | purpose |
| --- | --- | --- |
| `pymep_config.py` | `DCAutomate.Core.Config` | settings, paths, defaults |
| `pymep_cad_lines.py` | `CadLines` | Copy CAD Lines: layer list and search, line styles, laying lines flat, report |
| `pymep_csv.py` | `DCAutomate.Core.Csv` | CSV read/write helpers |
| `pymep_revit.py` | `RevitUtil` | unit conversions, element/connector helpers |
| `pymep_log.py` | `DCAutomate.Framework.Logger` | tee logging to the output window + log file (`%APPDATA%\pyRevit\Logs`) |
| `pymep_export.py` | `Export` | export pipework data from the active document |
| `pymep_build.py` | `Build` | build ducts from a centrelines CSV |
| `pymep_connect.py` | `Connect` | build elbow connections between ducts |
| `pymep_landxml_place2.py` | `LandXmlPlace2` | pipe placement engine (survey transform) |
| `pymep_structures_place.py` | `StructuresPlace` | structure placement helpers |
| `pymep_pipesizes.py` | `PipeSizes` | add pipe sizes to a segment |
| `pymep_gully_connect.py` | `GullyConnect` | gully-to-manhole pipe modelling |
| `pymep_chamber_links.py` | `ChamberLinks` | chamber-section association records |
| `pymep_topo_cut.py` | `TopoCut` | cut a Toposolid with MEP bottom outlines |
| `pymep_topo_align.py` | `TopoAlign` | align family instances to a surface top |
| `pymep_dashboard.py` | `Dashboard` | place chambers from a utilities-dashboard JSON export |
| `pymep_dashboard_pipes.py` | `DashboardPipes` | read dashboard pipes exports for the LandXML pipe placer |
| `pymep_ribbon.py` | `DCAutomate.Core.RibbonPanels` + `DCAutomate.Framework.RibbonBuilder` | hideable panels, panel visibility |
| `pymep_update.py` | `Updater` | GitHub download + deploy for Install Update and Settings > Updates |
| - | `DCAutomate.Core.PanelsPage` | DCAutomate's own, for Settings > Ribbon Panels: the panels under their titles, the presets, which preset the ticks make up, the tools on a panel |
| - | `Prow`, `ProwPlan`, `ProwRevit` | DCAutomate's own, for PRoW Bridge: the markup set, what each markup is drawn as, the drawing in Revit |
| - | `ProwStatus`, `ProwFit`, `ProwChoices`, `ProwEngine`, `ProwStore`, `ProwHatches` | PRoW Bridge: where every sheet, view and markup stands and what it needs next; lining a view up and framing a section; what was ticked out; the window's jobs in Revit; what is kept in the model; AK's hatches as fill patterns and region types |
| - | `ProwBoard`, `ProwView`, `ProwJobs`, `ProwDxf`, `ProwExport`, `ProwPreview` | PRoW Bridge: the sheets as the window shows them, the window's wording and counts, its queue of jobs, the DXF file and the text list, and the made-up model the window is pictured on |
| - | `ViewPlace`, `ViewPlaceRevit` | DCAutomate's own, for the View panel: room for a viewport on a sheet, the names and the plan of the duplicates, the made-up model the dialog is pictured on; marks and their views, placing, moving and hiding a mark in Revit |

[`docs/PORTING.md`](PORTING.md) has the full module -> class table.

## Updating

Installed copies are updated from the GitHub releases of
`fadil-karim/digital-construction-automation` (or the repository in
`dcautomate_github_repo`). A repository GitHub has moved is followed to its new
address, and when the built-in address does not answer the repository is
looked up under the name it had first, `fadil-karim/DCForge`, which GitHub
keeps answering for. Every release carries four files:
`DCAutomate-Setup.exe`, the installer; `DCAutomate.zip`, the same build as a
package; and `DCAccelerate.zip` and `DCForge.zip`, that package twice more
for copies installed under those names (below).

**Install Update** (DCAutomate setup panel) downloads the newest release's
`DCAutomate.zip`, installs it as a version folder of its own and switches the
running session over to it (see the setup panel above). Any released
version - an older one too - can be put back from *Settings > Updates >
Install a specific version*. Running a newer `DCAutomate-Setup.exe` updates
as well.

Versions sit side by side, and an update is one new folder and one changed
line:

```
%APPDATA%\Autodesk\Revit\Addins\<year>\DCAutomate.addin                   never changes
%APPDATA%\Autodesk\Revit\Addins\<year>\DCAutomate\DCAutomate.Loader.dll   never changes
%APPDATA%\DCAutomate\current.txt                                          "v1.7"
%APPDATA%\DCAutomate\versions\v1.7\                                       version.txt, LICENSE.txt,
                                                                          THIRD-PARTY-NOTICES.txt, content\,
                                                                          bin\R<year>\DCAutomate.1.7.dll
                                                                          bin\R<year>\DCAccelerate.1.7.dll and
                                                                          bin\R<year>\DCForge.1.7.dll (below)
```

Revit's manifest names the small loader, never a DCAutomate DLL, because
Revit asks "load this add-in?" again for every add-in DLL it has not seen
before. The loader reads `current.txt` and starts the DCAutomate build for
the running Revit from that version folder. If that version cannot start,
the loader starts the newest installed version that can and says which one
is running, so a bad update never leaves Revit without DCAutomate. Old
version folders are cleared out at the next Revit start, never one a
running Revit still has loaded.

The installed version is recorded in its folder's `version.txt` (matches
the release tag) and shown in the setup panel's title and in Settings >
Updates.

### Coming from an earlier name

Up to v1.2 the add-in was called DCForge, and v1.3 went out as DCAccelerate.
Nothing has to be done by hand to come across from either, and settings and
project data are untouched either way:

- **Install Update** in the old tab installs DCAutomate like any other
  update. The running Revit keeps its old tab and says why - a ribbon tab
  cannot change its name while Revit runs - and from the next Revit start
  the tab is DCAutomate. Such a copy stays where it was installed
  (`%APPDATA%\DCForge` or `%APPDATA%\DCAccelerate`), started by that name's
  loader through the small `DCForge.<version>.dll` or
  `DCAccelerate.<version>.dll` that sits beside every DCAutomate build, and
  keeps updating itself there; Install Update says so in its report. A copy
  that was installed as DCForge and took v1.3 on the way is still in
  DCForge's folder and comes across the same way.
- **`DCAutomate-Setup.exe`** installs DCAutomate in its own folders
  (`%APPDATA%\DCAutomate`) and removes the earlier names: their versions,
  their entry in Windows' list of apps, and their manifests and loaders from
  every Revit. Close Revit first - the setup asks. Revit then asks once more
  per Revit version whether to load the add-in, because the loader has a new
  name.

Either way the tab is a new one as far as Revit is concerned. Revit files
a button's keyboard shortcut and its Quick Access Toolbar entry under the
tab's name, so expect the ones that were assigned to the old tab's buttons
to need assigning again.

Releases v1.0 to v1.3 carry no `DCAutomate.zip`, so *Settings > Updates >
Install a specific version* does not list them. Going back that far means
uninstalling DCAutomate first and then running that version's own setup
(`DCForge-Setup.exe` up to v1.2, `DCAccelerate-Setup.exe` for v1.3) - not the
old setup on top of DCAutomate: they all register with Revit under one
add-in id.
