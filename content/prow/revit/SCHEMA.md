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
  `dash_mm` uses positive numbers, starting with a dash.
* `texts[]`: `{id: "T17", name, font: "Arial", bold, size_pt, font_size_mm, cap_height_mm, width_factor, colour, uses}`.
  One `TextNoteType` each. `font_size_mm` is the em size on paper; `cap_height_mm` the height of a
  capital letter. Find out which of the two Revit's Text Size means, by measuring a test note.
* `region_types[]`: `{id: "MK-REGION-CROSS", layer, name: "CROSS", fill_pattern: "MK-CROSS" | null,
  pattern_colour, background: "#ffffff" | null, solid_colour: "#969696" | null, uses}`.
  One `FilledRegionType` each. A pattern type has `fill_pattern` + `pattern_colour`; `background`
  white means the region is opaque (it hides what is behind it, as on the PDF). A solid type has
  `solid_colour` and no pattern.
* `fill_patterns[]`: `{id: "MK-CROSS", region, dxf_name, grids: [FillGrid], pat: ".pat text"}`.
  Drafting patterns at paper scale. Each grid is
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

### View (S-0015 only)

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

One per Bluebeam markup, or per generated bridge part on S-0015.

```json
{"id": "S-0015/21", "markup": "BBA21", "kind": "Callout", "category": "text",
 "author": "akhurshid", "date": "2026-12-18 15:06", "comment": "APPROXIMATE PROFILE OF RIVER BED",
 "calibration": 20.0, "view": "S-0015-P1",
 "texts": [Text], "lines": [Line], "ellipses": [Ellipse], "regions": [Region], "fills": [Fill],
 "masks": [Mask], "leaders": [Leader], "text_frame_mm": [[x, y], …],
 "excluded": "…", "default_export": false, "view_frame": true, "moved": "…"}
```

* `markup`: the Bluebeam annotation or flattened-object name; stable between data runs, so use
  it (with the sheet) as the key for "already placed" checks. Generated S-0015 bridge parts are
  named `MODEL-P7`, `MODEL-P5-1` …
* `category`: `text`, `dim`, `line`, `shape`, `region`, `ink`, `sketch`, `snapshot`, `bridge`,
  `arrow`, `image`.
* `excluded`: present on arrows (pointing lines, drawn natively in Revit) and pasted images. Don't
  draw these.
* `default_export: false`: sketch-to-scale and snapshot content (MK-SKETCH, MK-SNAPSHOT). Skip it
  unless the user switches it on.
* `view` (S-0015): the panel the element belongs to; `view_frame: true` marks the panel's own
  border rectangle.
* `moved` (S-0015): what the bridge redraw did to this markup (moved under a post, snapped to
  the 1,250 grid, …).

**Text**: one line of text. Multi-line notes are several Text entries in reading order; joining
them into one Revit note (`\r` between lines) is fine where they share x and line spacing.

```json
{"layer": "MK-TEXT", "type": "T17", "text": "APPROXIMATE PROFILE",
 "baseline_mm": [28.088, 483.545], "rotation_deg": 0.0, "width_mm": 33.207,
 "cap_top_left_mm": [28.088, 485.566]}
```

`baseline_mm` is the start of the baseline (left end for unrotated text); `rotation_deg` is
anticlockwise; `width_mm` is the run width on the PDF; `cap_top_left_mm` is the top of the capitals
above the baseline start.

**Line**: `{"layer", "style": "L3", "closed": bool, "points": [[x, y], …], "smooth": true?}`.
A polyline. `smooth` means it was a Bézier curve, flattened here: fit a spline or arcs, or simplify,
before making curves in Revit.

**Ellipse**: `{"layer", "style", "centre": [x, y], "rx_mm", "ry_mm"}` (axis-aligned; a circle when
`rx_mm == ry_mm`).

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

## Fidelity notes

* Coordinates are rounded to 0.001 mm.
* Text positions come from the PDF's own text runs, so they match the PDF to well under 0.1 mm;
  font substitution is the only source of difference (Helvetica on the PDF → Arial).
* S-0015's markups were flattened in Bluebeam. Its hatches have been rebuilt from the original
  fill paths, and the outline strokes Bluebeam drew over them were dropped in favour of the region
  boundary.
