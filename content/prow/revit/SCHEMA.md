# data/revit: schema `prow-markups-revit/1`

Every length is in **millimetres on paper** unless the field says otherwise. Points are `[x, y]`,
origin at the bottom-left of the PDF page, x to the right, y up. Colours are `#rrggbb`.

## index.json

```json
{"schema": "prow-markups-revit/1",
 "sheets": [{"id": "S-0031", "number": "HTR-GHD-PR-BD-DR-S-0031", "title": "West abutment layout",
             "status": "new", "existing": null, "file": "sheets/S-0031.json",
             "elements": 299, "views": 0, "calibrated_scale": 20.0,
             "counts": {"lines": 498, "texts": 170, "regions": 9, "fills": 135, "masks": 28, "ellipses": 22, "leaders": 15},
             "skipped": {}}]}
```

`status` is `edit` (the sheet exists in the current Revit set; `existing` gives its Revit number,
title, revision and whether it is still blank) or `new`.

## styles.json

Shared by every sheet; elements refer to these by `id`.

* `lines[]`: `{id: "L3", name: "MK red 0.18", colour, weight_mm, dash_mm: [dash, gap, …] | null, layers: [...], uses}`.
  One Revit line style each (a subcategory of Lines with colour, pen weight and line pattern).
  `dash_mm` uses positive numbers, starting with a dash. L80 to L83 came with the redrawn details.
* `texts[]`: `{id: "T17", name, font: "Arial", bold, italic?, size_pt, font_size_mm, cap_height_mm, width_factor, colour, uses}`.
  One `TextNoteType` each. `font_size_mm` is the em size on paper; `cap_height_mm` the height of a
  capital letter. Find out which of the two Revit's Text Size means, by measuring a test note.
  T91 to T97 came with the schedule of bearings, T98 to T103 with the schedule of pile reactions.
  Their slanted ones and the ones of their small letters are there to show the PDF's lines; in
  Revit those are a note's formatting (see Note).
* `region_types[]`: `{id: "MK-REGION-CROSS", layer, name: "CROSS", fill_pattern: "MK-CROSS" | null,
  pattern_colour, background: "#ffffff" | null, solid_colour: "#969696" | null, uses}`.
  One `FilledRegionType` each. A pattern type has `fill_pattern` + `pattern_colour`; `background`
  white means the region is opaque (it hides what is behind it, as on the PDF). A solid type has
  `solid_colour` and no pattern.
* `fill_patterns[]`: `{id: "MK-CROSS", region, dxf_name, dxf_scale, name: "PRoW Fill Crosshatch",
  grids: [FillGrid], pat: ".pat text"}`. Drafting patterns at paper scale, their lines taken from
  the PDF's own tiles (the redrawn details: measured off the pictures). `PRoW hatches.pat` beside
  this file holds all of them under their `name`, ready for Revit's Fill Patterns dialog. Each grid is
  `{angle_deg, origin_mm: [u, v], offset_mm, shift_mm, segments_mm: [dash, gap, …]}`, which maps
  one to one onto Revit's `FillGrid` (`Angle` in radians, `Origin` as UV, `Offset`, `Shift`,
  `SetSegments`, all in feet). An empty `segments_mm` is a continuous line.
* `layers[]`: the DXF layer table: name, colour index and description.

## sheets/S-xxxx.json

```json
{"schema": "prow-markups-revit/1",
 "sheet": {"id", "number", "title", "status", "existing", "paper_mm": [841.022, 594.078],
           "calibrated_scale": 20.0, "scales_used": {"20.0": 120}, "flattened": false, "bridge": {...}},
 "coordinates": "paper millimetres on the sheet: …",
 "views": [View],
 "elements": [Element],
 "skipped": {"replaced sketch": 314}}
```

`calibrated_scale` is the scale the Bluebeam measurements were calibrated at on that sheet (the
sketches measure at 1:20 even where a view title says otherwise). `sheet.bridge` exists on S-0015
only: the model dimensions, scales and the checks behind the redraw.

### View

S-0015's come with the data; the others' are from `tools/prow/views.json` (`title_elements`: the
elements that are the view's own title). Those also say, where it is so:

* `title_scale`: the scale in the view's title, where the view is sketched at another one.
* `build_scale`: the scale the view is to be made at in Revit, where its `scale` is no drawing
  scale: S-0033's joint plans are S-0031's and S-0032's at 86.6 % (`scale` 23.094, built 1:20) and
  S-0030's section is sketched at 1:54.25 (built 1:100). `scale` stays what turns the page's
  millimetres into the model's, so what is built is true to size and larger or smaller than on the
  page; its notes keep their paper size.
* `kind`: `"plan"`, `"section"` or `"elevation"` for a view of the model, `"schedule"` or `"notes"`
  for a table or a block of notes. A view without one is a detail, a key or a sketch: drawn, not cut
  from the model.
* `grids[]`: `{"name": "B1", "line_mm": [[x, y], [x, y]], "note"?}`: a grid AK drew on the view, by
  the name it has in the model. Where the bubble on the PDF says another (the plans have B1 and B2
  the other way round than the model), `note` says so and the bubble's text is the model's name.
  S-0030's plan, which is drawn again, lists the model's grids where they run through it although
  none is drawn there (`note`).
* `cuts[]`: `{"letter": "A", "line_mm": [[x, y], [x, y]], "look": [dx, dy], "to": "S-0031-V2" | null,
  "note"?}`: a section marked on the view. Its line runs from the head of the mark to its tail,
  `look` is the way its arrows point (a unit vector, y up) and `to` the view on the same sheet
  that shows it (null where it is on another sheet).
* `parts[]`: `{"id": "S-0040-V1W", "title", "rect_mm", "grids": [Grid]}`: where one view shows two
  places side by side, nearer to each other than they are, each place with its own grids.

```json
{"id": "S-0015-P7", "panel": 7, "title": "7 Truss installation",
 "rect_mm": [20.814, 138.642, 387.703, 288.219],
 "scale": 113.32, "origin_mm": [86.219, 215.84], "axes": {"x": [1, 0], "y": [0, 1]},
 "frame": "X along the span from BA (end-post centreline); Z up from the underside of the bottom chord at BA, bridge levelled",
 "note": "…"}
```

* `rect_mm`: the panel on the sheet `[x0, y0, x1, y1]`.
* `origin_mm`, `scale`, `axes`: where the drawn objects' 0,0 lies on paper, the scale (1:scale) and
  the paper directions of the view's two axes. A drawn coordinate is
  `((p − origin_mm) · axes.x, (p − origin_mm) · axes.y) × scale`.
  P4–P7 and P11 are elevations in (X along the span, Z up); P8 is an end section (Y across, Z up);
  P9–P10 are plans (X, Y). P1–P3 have no bridge and no scale (`scale: null`).
* `mirrored` (P4): the lower truss is drawn upside down, with its own `origin_mm` and `axes`.
* `lifts_mm` (P5): `{"2": 2.815}`: sub-assembly 2 is drawn 2.8 mm higher on paper, being lifted in.

### Element

One per Bluebeam markup, per generated bridge part on S-0015, or per piece of a detail drawn again
(`author` "redrawn"; `markup` is the picture's name with a number: `FOXLFDEBQQBFDMGO.12`). The
details that sat on the PDFs as pictures are drawn by `tools/prow/details.py`: hatches first, then
linework, dimensions and notes, measured to read right at their view's scale.

The two schedules are the engineer's own (`author` "schedule"; `markup` is the name of the markup
that kept the schedule's place, with a number): `tools/prow/read_schedule.py` reads a schedule's
PDF into a file beside it, and `tools/prow/schedule.py` sets that out on the sheet: one element
with every rule of the table, then one per cell. A cell's `texts` are its words where the PDF has
them, its `comment` the words in one line, and its `notes` the one Revit note it makes.

* The schedule of bearings on S-0011 (`bearing_schedule.json`) stands in the empty box AK kept for
  it, a little smaller than on the PDF so that it fits.
* The schedule of pile reactions on S-0040 (`pile_reactions.json`) stands where the pasted table of
  pile loads was: its two pages side by side, in the letters of the schedule of bearings. Its key
  to the axes, a picture on the PDF, is drawn again after the cells: one element with the three
  arrows (lines, and `fills` for their heads), then one for each of its words. The pile head
  detail stands 60 mm to the right of its pasted picture to make room.

```json
{"id": "S-0015/21", "markup": "BBA21", "kind": "Callout", "category": "text",
 "author": "akhurshid", "date": "2026-12-18 15:06", "comment": "APPROXIMATE PROFILE OF RIVER BED",
 "calibration": 20.0, "view": "S-0015-P1",
 "texts": [Text], "lines": [Line], "arcs": [Arc], "ellipses": [Ellipse], "regions": [Region], "fills": [Fill],
 "masks": [Mask], "leaders": [Leader], "text_frame_mm": [[x, y], …], "notes": [Note],
 "excluded": "…", "default_export": false, "view_frame": true, "moved": "…"}
```

* `markup`: the Bluebeam annotation or flattened-object name; stable between data runs, so use
  it (with the sheet) as the key for "already placed" checks. Generated S-0015 bridge parts are
  named `MODEL-P7`, `MODEL-P5-1` …
* `category`: `text`, `dim`, `line`, `shape`, `region`, `ink`, `sketch`, `snapshot`, `bridge`,
  `arrow`, `image`.
* `excluded`: the reason an element is left out. "Arrow - pointing line, …" stands on arrows: they
  become leaders in Revit, or stay a line where no note is near. "Pasted image …" is a picture
  nobody has drawn again. Any other reason means something else took its place: a picture or
  snapshot that is drawn again now, a correction that is worked into the drawing, the table of
  pile loads drawn again from its picture until the engineer's schedule came (its ten pieces keep
  their numbers, so that a model they were built in still knows them). Don't draw those.
* `default_export: false`: sketch-to-scale and snapshot content (MK-SKETCH, MK-SNAPSHOT). In a view
  of the model skip it unless the user switches it on: the model shows the bridge itself. In a
  drafting view draw it: nothing else shows the bridge there, and the view's dimensions and notes
  would stand around nothing.
* `view`: the view (S-0015: the panel) the element belongs to; `view_frame: true` marks the panel's
  own border rectangle, `view_title: true` the title of the view.
* `part`: the part of its view it lies in, where the view has parts.
* `mark`: `"grid"` on the bubble, line and name of a grid, `"cut"` on the head, tail, arrows and
  letters of a section mark. In a view of the model these are the model's own grids and
  sections, so they are not drawn again there.
* `moved`: what the bridge redraw on S-0015 did to this markup (moved under a post, snapped to
  the 1,250 grid, …), that a note of S-0033 went along with the detail drawn again, or what
  putting the plans on the model's lines did to it (below).

**Text**: one line of text. Multi-line notes are several Text entries in reading order; joining
them into one Revit note (`\r` between lines) is fine where they share x and line spacing.

```json
{"layer": "MK-TEXT", "type": "T17", "text": "APPROXIMATE PROFILE",
 "baseline_mm": [28.088, 483.545], "rotation_deg": 0.0, "width_mm": 33.207,
 "cap_top_left_mm": [28.088, 485.566], "centred": true?}
```

`centred` (redrawn details): the text is centred on its place, in a table's cell or as a title, and
has to stay so whatever the size of the text type it gets.

`baseline_mm` is the start of the baseline (left end for unrotated text); `rotation_deg` is
anticlockwise; `width_mm` is the run width on the PDF; `cap_top_left_mm` is the top of the capitals
above the baseline start.

**Line**: `{"layer", "style": "L3", "closed": bool, "points": [[x, y], …], "smooth": true?}`.
A polyline. `smooth` means it was a Bézier curve, flattened here: fit a spline or arcs, or simplify,
before making curves in Revit.

**Ellipse**: `{"layer", "style", "centre": [x, y], "rx_mm", "ry_mm"}` (axis-aligned; a circle when
`rx_mm == ry_mm`).

**Arc** (redrawn details): `{"layer", "style", "centre": [x, y], "radius_mm", "from_deg", "to_deg"}`,
anticlockwise from the first angle to the second.

**Region** (a filled region):

```json
{"type": "MK-REGION-CROSS", "layer": "MK-REGION-CROSS",
 "loops": [[[x, y], …], …], "fill_rule": "nonzero" | "evenodd",
 "boundary_style": "L3" | null, "opacity": 0.4?}
```

The first loop is usually the outline and any others are holes. Check the winding rather than
relying on the order, and treat `evenodd` loops as alternating outline and hole.
`boundary_style: null` means invisible boundary lines.

**Fill**: `{"layer", "colour", "loops"}`. A small solid fill, such as an arrowhead, dot or
bullet: a solid filled region in that colour, or nothing where Revit draws the arrowhead itself.

**Mask**: `{"loops", "colour": "#ffffff", "fill_rule"?}`. An opaque white area that hides what is
behind it. Build it as a masking region drawn before the element's own lines.

**Leader**: `{"points": [[x, y], …], "tip": [x, y]}`. A callout leader from Bluebeam: the
polyline from the text box to the arrow tip. **Never draw it.** Use it to add a native leader to the
element's text note (`End` = `tip`, `Elbow` = the point before the tip).

**The plans and the model.** AK sketched the plans by eye and over prints, and some of their
dimensions were indicative. `tools/prow/to_model.py` puts them on the lines of the model
(`tools/prow/model.json`, which `read_model.py` reads from the model's IFC file; its `from` says
which file and which save) and, where the model has nothing, of AK's own figures
(`tools/prow/plans.json` lists the lines and the plans). A corner within 15 mm of a line is on it,
the ends of a dimension are on the lines they were clicked beside and its figure says what it
measures there, a grid's bubble, line and name are the model's. S-0033's joint plates and the three
dimensions beside them are where AK's typed 1550, 1550 and 3300 put them (the typed figures are
`excluded`: their dimensions carry them now), and S-0030's plan is drawn again to the model at
1:100. A markup that went 5 mm or more, or reads differently, says so in `moved`. What the model
has otherwise than AK is listed in the hand-over's checks, not changed.

**Note** (the notes copied in from other drawings, and the cells of the engineer's schedules): the
Revit notes the element's text makes up, so that nobody has to guess from the lines. `texts` still
holds the lines as they are on the PDF.

```json
{"at_mm": [595.905, 120.487], "width_mm": 87.381, "room_mm": 48.189, "align": "centre"?,
 "paragraphs": [{"text": "CONSTRUCTION", "bold": true},
                {"text": "WORKING IN OR NEAR TO WATER (…", "list": "1", "number": 1}]}

{"at_mm": [109.652, 454.954], "width_mm": 0, "room_mm": 0, "type": "T92", "own_type": true,
 "paragraphs": [{"text": "Vertical"}, {"text": "NEd,ser", "sub": [[1, 6]]}]}
```

* `at_mm`: the top left of the first line's capitals (the top middle with `align: "centre"`).
  `width_mm`: where the text wraps; 0: nowhere, each paragraph is a line of its own (a cell, and
  a note of the schedule of pile reactions, whose lines fill the width of their page).
  `room_mm`: how far down it may reach; 0: nothing is said about that.
* `list`: `"1"` numbered, `"a"` lettered; `number`: the item's place in its list; `level: 1`: one
  step in (a list under a list, or a line in with an item's text). `"\n"` in a text starts a new
  line of the same paragraph; an empty text is an empty line.
* `type`: the text style of its letters, bold where that is; without it they are those of most of
  the element's lines. `own_type: true`: the note keeps to that size whatever text type the user
  chose for all notes - a cell has no room for larger letters, and an opaque note would hide the
  rules around it.
* `italic: true`: the paragraph is slanted. `sub`, `sup`: the letters of the paragraph set low and
  high, each `[where they start in its text, how many]`.

## Fidelity notes

* Coordinates are rounded to 0.001 mm.
* Text positions come from the PDF's own text runs, so they match the PDF to well under 0.1 mm;
  font substitution is the only source of difference (Helvetica on the PDF → Arial).
* S-0015's markups were flattened in Bluebeam. Its hatches have been rebuilt from the original
  fill paths, and the outline strokes Bluebeam drew over them were dropped in favour of the region
  boundary.
