using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - the sheets as the window draws them and exports them
    /// (content/prow/dashboard/data): every markup as the paths and texts it
    /// is on the PDF, in PDF points with y down, the page's top-left at 0,0.
    /// This is the data the browser dashboard drew from up to v1.9; the
    /// window (UI/ProwBridgeWindow) and the exports (ProwDxf, ProwExport)
    /// read it here. What Revit builds comes from Prow.DataSet instead
    /// (content/prow/revit, millimetres, y up): item i of sheet S-0031 here
    /// is element "S-0031/i" there.
    /// </summary>
    public static class ProwBoard
    {
        /// <summary>Millimetres in a PDF point.</summary>
        public const double PT = 25.4 / 72;

        /// <summary>
        /// A point of a sheet here (PDF points, y down from the top of the
        /// page) as the Revit data has it (Prow.P: millimetres, y up from the
        /// bottom of the page).
        /// </summary>
        public static Prow.P ToPage(SheetInfo sheet, double xPt, double yPt)
        {
            return new Prow.P(xPt * PT, (sheet.H - yPt) * PT);
        }

        /// <summary>The other way: x and y in PDF points for a point in millimetres.</summary>
        public static double[] FromPage(SheetInfo sheet, Prow.P p)
        {
            return new[] { p.X / PT, sheet.H - p.Y / PT };
        }

        // ---------------------------------------------------------------- layers

        public sealed class Layer
        {
            public string Id, Name, Colour;
            /// <summary>Shown, and exported, unless switched off (the dashboard's defaults).</summary>
            public bool Show, Export;
        }

        /// <summary>The layers the markups are sorted on, as the dashboard listed them.</summary>
        public static readonly Layer[] Layers =
        {
            new Layer { Id = "MK-TEXT", Name = "Text", Colour = "#e11d48", Show = true, Export = true },
            new Layer { Id = "MK-TEXTBOX", Name = "Text frames", Colour = "#f97316", Show = true, Export = true },
            new Layer { Id = "MK-DIM", Name = "Dimension lines", Colour = "#2563eb", Show = true, Export = true },
            new Layer { Id = "MK-DIMTEXT", Name = "Dimension values", Colour = "#0ea5e9", Show = true, Export = true },
            new Layer { Id = "MK-LINES", Name = "Lines", Colour = "#dc2626", Show = true, Export = true },
            new Layer { Id = "MK-SHAPES", Name = "Shapes & symbols", Colour = "#9333ea", Show = true, Export = true },
            new Layer { Id = "MK-HATCH", Name = "Filled regions", Colour = "#64748b", Show = true, Export = true },
            new Layer { Id = "MK-BRIDGE", Name = "Bridge (from the model)", Colour = "#0f766e", Show = true, Export = true },
            new Layer { Id = "MK-SKETCH", Name = "Sketch geometry (bridge/ground)", Colour = "#a3a3a3", Show = true, Export = false },
            new Layer { Id = "MK-INK", Name = "Pen", Colour = "#db2777", Show = true, Export = true },
            new Layer { Id = "MK-SNAPSHOT", Name = "Snapshots (copied content)", Colour = "#78716c", Show = false, Export = false },
        };

        /// <summary>The order the layers are drawn in, bottom first.</summary>
        public static readonly string[] DrawOrder =
        {
            "MK-SNAPSHOT", "MK-HATCH", "MK-SKETCH", "MK-BRIDGE", "MK-SHAPES", "MK-LINES", "MK-INK", "MK-DIM", "MK-DIMTEXT",
            "MK-TEXTBOX", "MK-TEXT",
        };

        /// <summary>The share of a font's size its capitals are tall, by the font family of a text (Text.Font).</summary>
        public static double CapShare(string font)
        {
            switch (font)
            {
                case "serif": return .662;
                case "mono": return .571;
                default: return .716;
            }
        }

        // ---------------------------------------------------------------- records

        /// <summary>One stroke or fill of a markup.</summary>
        public sealed class Path
        {
            /// <summary>The outline: absolute M, L, C and Z only.</summary>
            public string D;
            /// <summary>Colours as #rrggbb; null for none.</summary>
            public string Stroke, Fill;
            /// <summary>The stroke's width, pt.</summary>
            public double Width;
            /// <summary>MK-… layer; null on what is drawn but never exported (a mask, a leader).</summary>
            public string Layer;
            /// <summary>"mask" (a white box under a note), "leader", or null.</summary>
            public string Role;
            /// <summary>On the boundary and fill of a filled region: its MK-REGION-… layer.</summary>
            public string RegionLayer;
            /// <summary>The id of the Pattern it is filled with; null for a plain fill.</summary>
            public string PatternFill;
            /// <summary>"evenodd", or null for nonzero.</summary>
            public string FillRule;
            /// <summary>Dashes and gaps, pt; null for a solid line.</summary>
            public double[] Dash;
            /// <summary>cx, cy, rx, ry where the path is an ellipse; else null.</summary>
            public double[] Ellipse;
            public double? FillOpacity, StrokeOpacity;
            /// <summary>x0, y0, x1, y1.</summary>
            public double[] Box;
        }

        /// <summary>One line of text of a markup.</summary>
        public sealed class Text
        {
            public string S;
            /// <summary>The start of the baseline, and its direction (a unit vector, y down).</summary>
            public double X, Y, Dx, Dy;
            /// <summary>The font's size, pt.</summary>
            public double Size;
            /// <summary>"sans", "bold", "black", "serif" or "mono"; and the font's own name.</summary>
            public string Font, FontName;
            /// <summary>Slanted (the footnotes of a schedule). A DXF file's text has the one upright style.</summary>
            public bool Italic;
            public string Colour;
            /// <summary>The length of the line on the PDF, pt (0 where it is not known), and how much wider than the font it is set.</summary>
            public double Width, WidthFactor;
            public double Ascent, Descent;
            public string Layer;
        }

        /// <summary>One markup of a sheet.</summary>
        public sealed class Item
        {
            public string SheetId;
            /// <summary>Its number on the sheet: element SheetId/I of the Revit data.</summary>
            public int I;
            /// <summary>Its id in both sets of data: "S-0031/23".</summary>
            public string Id { get { return SheetId + "/" + I.ToString(CultureInfo.InvariantCulture); } }
            /// <summary>The markup's own name in the PDF.</summary>
            public string Name;
            /// <summary>What Bluebeam calls it ("Dimension", "Callout", "Pen"), its category (text, dim, line, shape, sketch, snapshot, arrow, image, region, bridge) and its layer.</summary>
            public string Kind, Category, Layer;
            /// <summary>Why it is left out of exports; null where it is not.</summary>
            public string Excluded;
            /// <summary>What took its place (a detail drawn again, the bridge from the model); null where nothing did.</summary>
            public string Superseded;
            /// <summary>The view it lies in; null on the sheet itself.</summary>
            public string ViewId;
            /// <summary>"grid" or "cut" on AK's grid bubbles and section marks.</summary>
            public string Mark;
            public bool ViewTitle, Redrawn;
            /// <summary>Its comment in the PDF (a measurement's figure, a note's words).</summary>
            public string Comment;
            /// <summary>Who made it ("redrawn" for a detail drawn again from a pasted picture) and when ("2026-12-20 22:56"); "" where the PDF does not say.</summary>
            public string Author = "", Date = "";
            /// <summary>The PDF's own words for it: its type ("FreeText"), subject ("Text Box") and intent ("RectangleSketchToScale").</summary>
            public string PdfType = "", Subject = "", Intent = "";
            /// <summary>The scale its measurement was calibrated at (20 for 1:20), and Bluebeam's words for it ("1 mm = 20 mm"); null where it has none.</summary>
            public double? Calibration;
            public string CalibrationText;
            /// <summary>The number of the group it was in on the PDF; null for none.</summary>
            public int? Group;
            /// <summary>It came flattened into the page (S-0015) and was lifted out again.</summary>
            public bool Flattened;
            /// <summary>It was drawn by the generator (the bridge from the model), not by hand.</summary>
            public bool Generated;
            /// <summary>Why it is not where the PDF has it ("P4 B1: follows the model post length"); null where it is.</summary>
            public string Moved;
            /// <summary>On the bridge from the model: the panel (view) it was drawn for.</summary>
            public string Panel;
            /// <summary>A pasted picture: its number among the sheet's pictures; null for anything else.</summary>
            public int? Picture;
            /// <summary>x0, y0, x1, y1 of what it draws; and of the markup's own rectangle.</summary>
            public double[] Box, Rect;
            public List<Path> Paths = new List<Path>();
            public List<Text> Texts = new List<Text>();

            /// <summary>Nothing but white boxes: there to hide what is under a note.</summary>
            public bool OnlyMask;
            /// <summary>What a list calls it: its words, else its measurement, else its size on the sheet.</summary>
            public string Label;
        }

        /// <summary>A hatch tile: what a Path with PatternFill is filled with.</summary>
        public sealed class Pattern
        {
            public string Id, Name;
            /// <summary>The tile, pt.</summary>
            public double X, Y, W, H;
            /// <summary>The colour under its lines; null for none.</summary>
            public string Background;
            /// <summary>The matrix the tile is laid with (a, b, c, d, e, f); null where it is laid as it is.</summary>
            public double[] Matrix;
            public List<Path> Paths = new List<Path>();
            /// <summary>The same hatch for a DXF file.</summary>
            public DxfPattern Dxf;
        }

        public sealed class DxfPattern
        {
            public string Name;
            public double Scale = 1, Angle;
            /// <summary>Each line: its angle, a point on it (x, y), the step to the next line (x, y), its dashes.</summary>
            public List<DxfLine> Lines = new List<DxfLine>();
        }

        public sealed class DxfLine
        {
            public double Angle, X, Y, StepX, StepY;
            public double[] Dashes;
        }

        /// <summary>A view of a sheet, as the exports see it (the views Revit builds are Prow.ViewDef).</summary>
        public sealed class View
        {
            public string Id, Title, Note, Frame, Kind;
            /// <summary>x0, y0, x1, y1 on the page, pt, y down.</summary>
            public double[] Rect;
            /// <summary>The page point that is 0,0 in a file exported for this view; null where it has none.</summary>
            public double[] Base;
            public double? Scale, TitleScale;
        }

        /// <summary>What a sheet is, without its markups (data/sheets.json, and the first record of its own file).</summary>
        public sealed class SheetInfo
        {
            public string Id, File, Number, Title, Status;
            /// <summary>The page, pt; and the pictures' pixels per point.</summary>
            public double W, H, PxPt;
            /// <summary>Pictures, relative to the dashboard folder: the page without its markups, with them, and small.</summary>
            public string Clean, Marked, Thumb;
            /// <summary>How many markups it has.</summary>
            public int N;
            /// <summary>The scale its measurements were calibrated at; null where there is none.</summary>
            public double? Scale;
            /// <summary>The sheet of the Revit set it is an edit of; null for a new drawing.</summary>
            public ExistingSheet Existing;
            /// <summary>The record itself, for what has no field here.</summary>
            public JObj Raw;
        }

        public sealed class ExistingSheet
        {
            public string Number, Title, Revision;
            public bool Empty;
        }

        public sealed class Sheet
        {
            public SheetInfo Info;
            public List<Pattern> Patterns = new List<Pattern>();
            public List<View> Views = new List<View>();
            public List<Item> Items = new List<Item>();
            /// <summary>The MK-REGION-… layers its filled regions are on, sorted.</summary>
            public List<string> Regions = new List<string>();

            public Pattern PatternOf(string id) { return Patterns.FirstOrDefault(p => p.Id == id); }
            public Item ItemOf(int i) { return Items.FirstOrDefault(it => it.I == i); }
        }

        /// <summary>The empty DXF file the exports are written into (data/dxf-template.json).</summary>
        public sealed class DxfTemplate
        {
            /// <summary>The file, and where its ENTITIES section is to be filled.</summary>
            public string Dxf;
            /// <summary>The handle of model space, and the first free handle (hex).</summary>
            public string ModelSpace, Seed;
            /// <summary>Line types by their dashes ("2-2"), text styles by font family, hatch patterns by name.</summary>
            public Dictionary<string, string> LineTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, string> Styles = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, List<DxfLine>> Patterns = new Dictionary<string, List<DxfLine>>(StringComparer.Ordinal);
        }

        /// <summary>One of the hatch patterns of "PRoW hatches.pat" (data/hatches.json).</summary>
        public sealed class Hatch
        {
            public string Id, Name, What, Where;
            /// <summary>Each line as the .pat file has it, mm: angle, x, y, shift, offset, dashes.</summary>
            public List<double[]> Lines = new List<double[]>();
            public List<double[]> Dashes = new List<double[]>();
        }

        // ---------------------------------------------------------------- the hand-over page

        public sealed class Run
        {
            public string S;
            public bool Bold, Sub;
        }

        public sealed class HandoverRow
        {
            public string Name;
            public List<Run> Runs = new List<Run>();
        }

        public sealed class HandoverBox
        {
            public string Title;
            public List<HandoverRow> Rows = new List<HandoverRow>();
            public List<List<Run>> Notes = new List<List<Run>>();
        }

        /// <summary>
        /// One block of the Handover and checks page (tools/prow/handover.py):
        /// "h" a heading (Text), "p" a paragraph and "note" small print (Runs),
        /// "boxes" (Boxes), "table" (Head, Rows), "register" (Head; the window
        /// fills it in), "hatches" (the window draws them), "checks" (Checks:
        /// a row's Name is the check's title).
        /// </summary>
        public sealed class HandoverBlock
        {
            public string Type, Text;
            public List<Run> Runs = new List<Run>();
            public List<HandoverBox> Boxes = new List<HandoverBox>();
            public List<string> Head = new List<string>();
            public List<List<string>> Rows = new List<List<string>>();
            public List<HandoverRow> Checks = new List<HandoverRow>();
        }

        // ---------------------------------------------------------------- the set

        /// <summary>content/prow/dashboard, read as it is asked for: a sheet's markups are loaded the first time it is opened.</summary>
        public sealed class Set
        {
            /// <summary>The dashboard folder: data/ and img/ are in it.</summary>
            public string Folder;
            public List<SheetInfo> Sheets = new List<SheetInfo>();
            private readonly Dictionary<string, Sheet> _loaded = new Dictionary<string, Sheet>(StringComparer.Ordinal);
            private DxfTemplate _template;
            private List<Hatch> _hatches;
            private List<HandoverBlock> _handover;
            private string _pat, _patFile;

            public SheetInfo Info(string id) { return Sheets.FirstOrDefault(s => s.Id == id); }

            /// <summary>The whole path of a picture ("img/S-0031-marked.png").</summary>
            public string PathOf(string relative)
            {
                return System.IO.Path.Combine(Folder, (relative ?? "").Replace('/', System.IO.Path.DirectorySeparatorChar));
            }

            public Sheet Sheet(string id)
            {
                Sheet s;
                if (_loaded.TryGetValue(id, out s)) return s;
                s = ReadSheet((JArr)Json.Parse(PyFile.Read(PathOf("data/" + id + ".json"))));
                _loaded[id] = s;
                return s;
            }

            public DxfTemplate Template
            {
                get { return _template ?? (_template = ReadTemplate(Json.ParseObj(PyFile.Read(PathOf("data/dxf-template.json"))))); }
            }

            /// <summary>The hatch patterns, in the order of the pattern file.</summary>
            public List<Hatch> Hatches
            {
                get { ReadHatches(); return _hatches; }
            }

            /// <summary>The pattern file's name ("PRoW hatches.pat") and its text.</summary>
            public string PatFileName { get { ReadHatches(); return _patFile; } }
            public string PatText { get { ReadHatches(); return _pat; } }

            public List<HandoverBlock> Handover
            {
                get { return _handover ?? (_handover = ReadHandover(Json.ParseObj(PyFile.Read(PathOf("data/handover.json"))))); }
            }

            private void ReadHatches()
            {
                if (_hatches != null) return;
                JObj doc = Json.ParseObj(PyFile.Read(PathOf("data/hatches.json")));
                _patFile = doc.GetStr("file");
                _pat = doc.GetStr("pat");
                _hatches = new List<Hatch>();
                foreach (JObj h in Arr(doc, "hatches"))
                {
                    var one = new Hatch { Id = h.GetStr("id"), Name = h.GetStr("name"), What = h.GetStr("what"), Where = h.GetStr("where") };
                    foreach (JArr l in Arr(h, "lines"))
                    {
                        one.Lines.Add(new[] { Num(l[0]), Num(l[1]), Num(l[2]), Num(l[3]), Num(l[4]) });
                        one.Dashes.Add(((JArr)l[5]).Select(Num).ToArray());
                    }
                    _hatches.Add(one);
                }
            }
        }

        /// <summary>Read content/prow/dashboard: the list of sheets now, the rest when it is asked for.</summary>
        public static Set Load(string folder)
        {
            var set = new Set { Folder = folder };
            foreach (JObj s in ((JArr)Json.Parse(PyFile.Read(set.PathOf("data/sheets.json")))).Cast<JObj>())
                set.Sheets.Add(ReadInfo(s));
            return set;
        }

        // ---------------------------------------------------------------- what counts as in

        /// <summary>
        /// Whether a markup goes into an export before any layer is switched
        /// off - the dashboard's rule: one ticked off by hand never, one
        /// ticked on by hand unless it is a picture, the others unless they
        /// are excluded or something took their place.
        /// </summary>
        public static bool Included(Item it, ProwChoices choices)
        {
            // the page: const o = (S.ovr[id] || {})[it.nm || it.i];
            //           if (o === 'x') return false; if (o === 'i') return it.cat !== 'image'; return !it.ex && !it.sup;
            // S.ovr goes by the markup's name in the PDF, the choices by its number on the sheet: the same
            // thing while no two markups of a sheet share a name (ProwDxfTests holds the data to that).
            bool? say = choices != null ? choices.Of(it.Id, it.ViewId) : null;
            if (say == false) return false;
            if (say == true) return it.Category != "image";
            return it.Excluded == null && it.Superseded == null;
        }

        // ---------------------------------------------------------------- reading

        private static SheetInfo ReadInfo(JObj r)
        {
            var info = new SheetInfo
            {
                Id = r.GetStr("id"), File = r.GetStr("file"), Number = r.GetStr("number"), Title = r.GetStr("title"),
                Status = r.GetStr("status", "new"), W = Num(r.Get("w")), H = Num(r.Get("h")), PxPt = Num(r.Get("pxpt")),
                Clean = r.GetStr("clean"), Marked = r.GetStr("marked"), Thumb = r.GetStr("thumb"), N = r.GetInt("n"),
                Scale = DN(r.Get("scale")), Raw = r,
            };
            JObj ex = r.Get("existing") as JObj;
            if (ex != null)
            {
                info.Existing = new ExistingSheet
                {
                    Number = ex.GetStr("number"), Title = ex.GetStr("title"), Revision = ex.GetStr("rev"), Empty = ex.GetBool("empty"),
                };
            }
            return info;
        }

        /// <summary>One data/S-xxxx.json: the sheet's own record, then its patterns, views and items.</summary>
        public static Sheet ReadSheet(JArr records)
        {
            var sheet = new Sheet();
            foreach (JObj r in records.Cast<JObj>())
            {
                switch (r.GetStr("type"))
                {
                    case "sheet":
                        sheet.Info = ReadInfo(r);
                        break;
                    case "pattern":
                        sheet.Patterns.Add(ReadPattern(r));
                        break;
                    case "view":
                        sheet.Views.Add(new View
                        {
                            Id = r.GetStr("id"), Title = r.GetStr("title"), Note = r.GetStr("note", ""), Frame = r.GetStr("frame"),
                            Kind = r.GetStr("kind", ""), Rect = Nums(r.Get("rect")), Base = Nums(r.Get("base")),
                            Scale = DN(r.Get("scale")), TitleScale = DN(r.Get("title_scale")),
                        });
                        break;
                    case "item":
                        sheet.Items.Add(ReadItem(r, sheet.Info != null ? sheet.Info.Id : null));
                        break;
                }
            }
            sheet.Regions = sheet.Items.SelectMany(it => it.Paths).Select(p => p.RegionLayer).Where(l => !string.IsNullOrEmpty(l))
                                 .Distinct().OrderBy(l => l, StringComparer.Ordinal).ToList();
            return sheet;
        }

        private static Pattern ReadPattern(JObj r)
        {
            var p = new Pattern
            {
                Id = r.GetStr("id"), Name = r.GetStr("name"), X = Num(r.Get("x")), Y = Num(r.Get("y")),
                W = Num(r.Get("w")), H = Num(r.Get("h")), Background = r.GetStr("bg"), Matrix = Nums(r.Get("m")),
            };
            foreach (JObj g in Arr(r, "g")) p.Paths.Add(ReadPath(g));
            JObj dxf = r.Get("dxf") as JObj;
            if (dxf != null)
            {
                p.Dxf = new DxfPattern { Name = dxf.GetStr("name"), Scale = dxf.Get("scale") != null ? Num(dxf.Get("scale")) : 1, Angle = Num(dxf.Get("angle")) };
                foreach (JArr l in Arr(dxf, "lines"))
                {
                    p.Dxf.Lines.Add(new DxfLine
                    {
                        Angle = Num(l[0]), X = Num(l[1]), Y = Num(l[2]), StepX = Num(l[3]), StepY = Num(l[4]),
                        Dashes = ((JArr)l[5]).Select(Num).ToArray(),
                    });
                }
            }
            return p;
        }

        private static Path ReadPath(JObj g)
        {
            return new Path
            {
                D = g.GetStr("d", ""), Stroke = g.GetStr("s"), Fill = g.GetStr("f"), Width = Num(g.Get("w")),
                Layer = g.GetStr("l"), Role = g.GetStr("r"), RegionLayer = g.GetStr("rl"), PatternFill = g.GetStr("pf"),
                FillRule = g.GetStr("fr"), Dash = Nums(g.Get("da")), Ellipse = Nums(g.Get("e")),
                FillOpacity = DN(g.Get("fo")), StrokeOpacity = DN(g.Get("so")), Box = Nums(g.Get("bb")),
            };
        }

        private static readonly Regex WhiteRx = new Regex("^#f[a-f0-9]f[a-f0-9]f[a-f0-9]$", RegexOptions.IgnoreCase);
        // the page's /\d\s*(sq\s*)?(mm|m|cm)$/: its digits, its white space, and the very end of the text
        private const string JsSpace = "[\\t\\n\\v\\f\\r \\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000\\ufeff]";
        private static readonly Regex MeasuredRx = new Regex("[0-9]" + JsSpace + "*(sq" + JsSpace + "*)?(mm|m|cm)\\z", RegexOptions.CultureInvariant);

        /// <summary>A colour so near white that it only hides what is under it (every channel above 249).</summary>
        public static bool NearWhite(string hex)
        {
            if (hex == null || !WhiteRx.IsMatch(hex)) return false;
            return int.Parse(hex.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) > 249 &&
                   int.Parse(hex.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) > 249 &&
                   int.Parse(hex.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) > 249;
        }

        private static Item ReadItem(JObj r, string sheetId)
        {
            var it = new Item
            {
                SheetId = sheetId, I = r.GetInt("i"), Name = r.GetStr("nm"), Kind = r.GetStr("k", ""), Category = r.GetStr("cat", ""),
                Layer = r.GetStr("lay"), Excluded = Reason(r.Get("ex")), Superseded = Reason(r.Get("sup")), ViewId = r.GetStr("v"),
                Mark = r.GetStr("mk"), ViewTitle = Py.Truthy(r.Get("vt")), Redrawn = Py.Truthy(r.Get("rd")),
                Comment = r.GetStr("ct"), Box = Nums(r.Get("bb")), Rect = Nums(r.Get("rect")),
                Author = r.GetStr("au", "") ?? "", Date = r.GetStr("dt", "") ?? "", PdfType = r.GetStr("t", "") ?? "",
                Subject = r.GetStr("sj", "") ?? "", Intent = r.GetStr("it", "") ?? "", Calibration = DN(r.Get("sc")),
                CalibrationText = r.GetStr("rt"), Group = r.Get("grp") != null ? (int?)r.GetInt("grp") : null,
                Flattened = Py.Truthy(r.Get("flat")), Generated = Py.Truthy(r.Get("gen")), Moved = r.GetStr("moved"),
                Panel = r.GetStr("view"), Picture = r.Get("img") != null ? (int?)r.GetInt("img") : null,
            };
            foreach (JObj g in Arr(r, "g")) it.Paths.Add(ReadPath(g));
            foreach (JObj t in Arr(r, "tx"))
            {
                it.Texts.Add(new Text
                {
                    S = t.GetStr("s", ""), X = Num(t.Get("x")), Y = Num(t.Get("y")), Dx = Num(t.Get("dx")), Dy = Num(t.Get("dy")),
                    Size = Num(t.Get("z")), Font = t.GetStr("f", "sans"), FontName = t.GetStr("fn"), Colour = t.GetStr("c"),
                    Italic = Py.Truthy(t.Get("it")),
                    Width = Num(t.Get("w")), WidthFactor = t.Get("wf") != null ? Num(t.Get("wf")) : 1.0,
                    Ascent = Num(t.Get("asc")), Descent = Num(t.Get("desc")), Layer = t.GetStr("l"),
                });
            }
            // the page asks !g.pf, !g.s, !g.f: a colour or a pattern that is "" is none
            it.OnlyMask = it.Texts.Count == 0 && it.Category != "image" &&
                          it.Paths.All(g => g.Role == "mask" || (string.IsNullOrEmpty(g.PatternFill) && (string.IsNullOrEmpty(g.Stroke) || NearWhite(g.Stroke)) &&
                                                                 (string.IsNullOrEmpty(g.Fill) || NearWhite(g.Fill))));
            it.Label = LabelOf(it);
            return it;
        }

        /// <summary>
        /// The dashboard's own label, to the letter (its numbers and its idea
        /// of white space are JavaScript's: Js).
        /// </summary>
        private static string LabelOf(Item it)
        {
            string size = Py.Fmt("{0} × {1} mm on sheet", Js.ToFixed((it.Box[2] - it.Box[0]) * PT, 0), Js.ToFixed((it.Box[3] - it.Box[1]) * PT, 0));
            string words = string.Join(" ", it.Texts.Select(t => Js.Trim(t.S)).Where(s => s.Length > 0));
            string label = words.Length > 0 ? words
                : !string.IsNullOrEmpty(it.Comment) && MeasuredRx.IsMatch(it.Comment) ? size + " · measured " + it.Comment
                : !string.IsNullOrEmpty(it.Comment) ? it.Comment : size;
            var sb = new System.Text.StringBuilder(label.Length);
            bool gap = false;                                           // .replace(/\s+/g, ' ').trim()
            foreach (char c in label)
            {
                if (Js.IsSpace(c)) { gap = sb.Length > 0; continue; }
                if (gap) { sb.Append(' '); gap = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static DxfTemplate ReadTemplate(JObj doc)
        {
            var t = new DxfTemplate { Dxf = doc.GetStr("dxf"), ModelSpace = doc.GetStr("msp"), Seed = doc.GetStr("seed") };
            foreach (KeyValuePair<string, object> kv in doc.GetObj("ltypes")) t.LineTypes[kv.Key] = Py.Str(kv.Value);
            foreach (KeyValuePair<string, object> kv in doc.GetObj("styles")) t.Styles[kv.Key] = Py.Str(kv.Value);
            foreach (KeyValuePair<string, object> kv in doc.GetObj("patterns"))
            {
                var lines = new List<DxfLine>();
                foreach (JArr l in ((JArr)kv.Value).Cast<JArr>())
                {
                    JArr at = (JArr)l[1], step = (JArr)l[2];
                    lines.Add(new DxfLine
                    {
                        Angle = Num(l[0]), X = Num(at[0]), Y = Num(at[1]), StepX = Num(step[0]), StepY = Num(step[1]),
                        Dashes = ((JArr)l[3]).Select(Num).ToArray(),
                    });
                }
                t.Patterns[kv.Key] = lines;
            }
            return t;
        }

        private static List<Run> ReadRuns(object runs)
        {
            var res = new List<Run>();
            JArr a = runs as JArr;
            if (a == null) return res;
            foreach (JObj r in a.Cast<JObj>())
                res.Add(new Run { S = r.GetStr("s", ""), Bold = r.GetBool("b"), Sub = r.GetBool("sub") });
            return res;
        }

        private static List<HandoverBlock> ReadHandover(JObj doc)
        {
            var blocks = new List<HandoverBlock>();
            foreach (JObj b in Arr(doc, "blocks"))
            {
                var block = new HandoverBlock { Type = b.GetStr("t"), Text = b.GetStr("text"), Runs = ReadRuns(b.Get("runs")) };
                foreach (JObj x in Arr(b, "boxes"))
                {
                    var box = new HandoverBox { Title = x.GetStr("title", "") };
                    foreach (JObj row in Arr(x, "rows")) box.Rows.Add(new HandoverRow { Name = row.GetStr("name", ""), Runs = ReadRuns(row.Get("runs")) });
                    foreach (object n in Arr(x, "notes")) box.Notes.Add(ReadRuns(n));
                    block.Boxes.Add(box);
                }
                foreach (object h in Arr(b, "head")) block.Head.Add(Py.Str(h));
                foreach (JArr row in Arr(b, "rows")) block.Rows.Add(row.Select(c => Py.Str(c)).ToList());
                foreach (JObj c in Arr(b, "items")) block.Checks.Add(new HandoverRow { Name = c.GetStr("title", ""), Runs = ReadRuns(c.Get("runs")) });
                blocks.Add(block);
            }
            return blocks;
        }

        // ---------------------------------------------------------------- JSON helpers

        private static IEnumerable<object> Arr(JObj o, string key)
        {
            JArr a = o == null ? null : o.Get(key) as JArr;
            return a != null ? (IEnumerable<object>)a : new object[0];
        }

        /// <summary>
        /// A number of the data. The data's numbers are short decimals, and a
        /// browser reads each as the double nearest to it; .NET Framework's
        /// reader (Revit 2022-2024) is a step off now and then, which
        /// Js.OfDecimal15 puts right. On a runtime that reads exactly this
        /// changes nothing (ProwDxfTests goes through every number of the
        /// data to see that).
        /// </summary>
        private static double Num(object v) { return Js.OfDecimal15(Prow.D(v)); }

        /// <summary>
        /// The words of "ex" and "sup": null for what the page takes as "no"
        /// (nothing, "", 0, false), so that null is the page's !it.ex.
        /// </summary>
        private static string Reason(object v)
        {
            if (v == null) return null;
            string s = v as string;
            if (s != null) return s.Length > 0 ? s : null;
            if (v is bool) return (bool)v ? "true" : null;
            if (v is JObj || v is JArr) return "yes";
            double d = Prow.D(v);
            return d == 0 || double.IsNaN(d) ? null : Js.Str(d);
        }

        private static double? DN(object v) { return v == null ? (double?)null : Num(v); }

        private static double[] Nums(object v)
        {
            JArr a = v as JArr;
            return a == null ? null : a.Select(Num).ToArray();
        }
    }
}
