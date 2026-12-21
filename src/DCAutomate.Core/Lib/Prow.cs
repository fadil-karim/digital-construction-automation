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
    /// PRoW Bridge - the markups of the PRoW foot and cycle bridge drawings
    /// (content/prow/revit, schema prow-markups-revit/1) read into plain
    /// objects. Everything is in millimetres on the A1 sheet, origin at the
    /// bottom-left of the PDF page, y up. The Revit side (Prow.Revit.cs) only
    /// maps these to Revit; what to draw, and how, is worked out here and in
    /// ProwPlan so that it can be tested without Revit.
    /// </summary>
    public static class Prow
    {
        public const double PaperW = 841.022;
        public const double PaperH = 594.078;
        public const double MmPerFoot = 304.8;

        /// <summary>A point on paper (mm).</summary>
        public struct P
        {
            public double X, Y;
            public P(double x, double y) { X = x; Y = y; }
            public static P operator +(P a, P b) { return new P(a.X + b.X, a.Y + b.Y); }
            public static P operator -(P a, P b) { return new P(a.X - b.X, a.Y - b.Y); }
            public static P operator *(P a, double k) { return new P(a.X * k, a.Y * k); }
            public double Dot(P o) { return X * o.X + Y * o.Y; }
            public double Length { get { return Math.Sqrt(X * X + Y * Y); } }
            public P Unit { get { double l = Length; return l > 0 ? new P(X / l, Y / l) : new P(0, 0); } }
            /// <summary>Turned a quarter anticlockwise.</summary>
            public P Perp { get { return new P(-Y, X); } }
            public double DistanceTo(P o) { return (this - o).Length; }
            public override string ToString()
            {
                return string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", X, Y);
            }
        }

        /// <summary>An axis-aligned box on paper.</summary>
        public struct Box
        {
            public double X0, Y0, X1, Y1;
            public Box(double x0, double y0, double x1, double y1) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; }
            public P Centre { get { return new P((X0 + X1) / 2, (Y0 + Y1) / 2); } }
            public double Width { get { return X1 - X0; } }
            public double Height { get { return Y1 - Y0; } }
            public bool Contains(P p) { return p.X >= X0 && p.X <= X1 && p.Y >= Y0 && p.Y <= Y1; }
            public IEnumerable<P> Corners()
            {
                yield return new P(X0, Y0); yield return new P(X1, Y0);
                yield return new P(X1, Y1); yield return new P(X0, Y1);
            }
            /// <summary>Distance from a point to the box (0 inside).</summary>
            public double Distance(P p)
            {
                double dx = Math.Max(Math.Max(X0 - p.X, 0), p.X - X1);
                double dy = Math.Max(Math.Max(Y0 - p.Y, 0), p.Y - Y1);
                return Math.Sqrt(dx * dx + dy * dy);
            }
            public static Box Around(IEnumerable<P> pts)
            {
                bool any = false;
                double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
                foreach (P p in pts)
                {
                    if (!any) { x0 = x1 = p.X; y0 = y1 = p.Y; any = true; continue; }
                    x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y);
                    x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
                }
                return new Box(x0, y0, x1, y1);
            }
        }

        public sealed class TextLine
        {
            public string Layer, Type, Text;
            public P Baseline, CapTopLeft;
            public double RotationDeg, WidthMm;

            /// <summary>Along the text, and across it towards the top of the letters.</summary>
            public P Dir { get { double a = RotationDeg * Math.PI / 180; return new P(Math.Cos(a), Math.Sin(a)); } }
            public P Up { get { return Dir.Perp; } }

            /// <summary>The four corners of the run: baseline start and end, and the cap line above them.</summary>
            public IEnumerable<P> Corners()
            {
                P end = Baseline + Dir * WidthMm;
                P lift = CapTopLeft - Baseline;
                return new[] { Baseline, end, end + lift, CapTopLeft };
            }
        }

        public sealed class Polyline
        {
            public string Layer, Style;
            public bool Closed, Smooth;
            public List<P> Points = new List<P>();
        }

        public sealed class Ellipse
        {
            public string Layer, Style;
            public P Centre;
            public double Rx, Ry;
        }

        public sealed class Region
        {
            public string Type, Layer, BoundaryStyle, FillRule;
            public List<List<P>> Loops = new List<List<P>>();
        }

        /// <summary>A small solid fill (arrowhead, dot) or a white mask: loops and a colour.</summary>
        public sealed class Fill
        {
            public string Layer, Colour;
            public List<List<P>> Loops = new List<List<P>>();
        }

        public sealed class Leader
        {
            public List<P> Points = new List<P>();
            public P Tip;
        }

        public sealed class Element
        {
            public string Id, Markup, Kind, Category, ViewId, Comment;
            public double? Calibration;
            public bool Excluded, DefaultExport = true, ViewTitle;
            public List<TextLine> Texts = new List<TextLine>();
            public List<Polyline> Lines = new List<Polyline>();
            public List<Ellipse> Ellipses = new List<Ellipse>();
            public List<Region> Regions = new List<Region>();
            public List<Fill> Fills = new List<Fill>();
            public List<Fill> Masks = new List<Fill>();
            public List<Leader> Leaders = new List<Leader>();
            public List<P> TextFrame;
            /// <summary>Where a pasted picture sits (pictures are not converted).</summary>
            public Box? Image;

            /// <summary>Every point the element draws (leaders and text included).</summary>
            public IEnumerable<P> Points()
            {
                foreach (TextLine t in Texts) foreach (P p in t.Corners()) yield return p;
                foreach (Polyline l in Lines) foreach (P p in l.Points) yield return p;
                foreach (Ellipse e in Ellipses)
                {
                    yield return new P(e.Centre.X - e.Rx, e.Centre.Y - e.Ry);
                    yield return new P(e.Centre.X + e.Rx, e.Centre.Y + e.Ry);
                }
                foreach (Region r in Regions) foreach (var lp in r.Loops) foreach (P p in lp) yield return p;
                foreach (Fill f in Fills) foreach (var lp in f.Loops) foreach (P p in lp) yield return p;
                foreach (Fill f in Masks) foreach (var lp in f.Loops) foreach (P p in lp) yield return p;
                foreach (Leader l in Leaders) foreach (P p in l.Points) yield return p;
            }
        }

        public sealed class ViewDef
        {
            public string Id, SheetId, Title, Note;
            public Box Rect;
            /// <summary>1:Scale; null where the view has none (S-0015 P1-P3).</summary>
            public double? Scale;
            /// <summary>The scale its title gives, where the view is drawn at another one (S-0031's 1:25 sections are 1:20 on the sheet).</summary>
            public double? TitleScale;
            /// <summary>The scale its dimensions measure true at, where that is not their own calibration.</summary>
            public double? Measure;
            /// <summary>The paper point that is 0,0 in the view.</summary>
            public P Origin;
            public HashSet<string> TitleElements = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>The scale a drafting view of it gets: the view's, rounded; 100 where it has none.</summary>
            public int RevitScale
            {
                get { return Scale.HasValue && Scale.Value >= 1 ? (int)Math.Round(Scale.Value) : 100; }
            }

            /// <summary>Model mm per paper mm in the drafting view: the exact scale (S-0015 keeps 113.32).</summary>
            public double DrawScale { get { return Scale.HasValue && Scale.Value >= 1 ? Scale.Value : RevitScale; } }

            /// <summary>The drafting view's name: "S-0031 - WEST ABUTMENT SECTION A-A".</summary>
            public string Name { get { return ViewName(SheetId, Title); } }

            /// <summary>"1:20", or "1:20 (titled 1:25)" where its title gives another scale.</summary>
            public string ScaleText
            {
                get
                {
                    string s = "1:" + RevitScale.ToString(CultureInfo.InvariantCulture);
                    if (TitleScale.HasValue && Math.Abs(TitleScale.Value - RevitScale) > 1e-9)
                        s += " (titled 1:" + Math.Round(TitleScale.Value).ToString(CultureInfo.InvariantCulture) + ")";
                    return s;
                }
            }
        }

        public sealed class SheetDef
        {
            public string Id, Number, Title, Status, ExistingNumber, ExistingTitle;
            public double? CalibratedScale;
            public List<ViewDef> Views = new List<ViewDef>();
            public List<Element> Elements = new List<Element>();

            public ViewDef View(string id) { return Views.FirstOrDefault(v => v.Id == id); }
        }

        public sealed class TextStyle
        {
            public string Id, Font;
            public bool Bold;
            public double CapHeightMm, FontSizeMm, WidthFactor = 1.0;
        }

        public sealed class LineStyle
        {
            public string Id, Name, Colour;
            public double WeightMm;
            public double[] Dash;
        }

        public sealed class Styles
        {
            public Dictionary<string, TextStyle> Texts = new Dictionary<string, TextStyle>(StringComparer.Ordinal);
            public Dictionary<string, LineStyle> Lines = new Dictionary<string, LineStyle>(StringComparer.Ordinal);
        }

        /// <summary>One drawing of the set, as the dashboard's register lists it.</summary>
        public sealed class RegisterEntry
        {
            public int No;
            public string Id, Number, Title;
            public bool HasData;
        }

        public sealed class DataSet
        {
            public string Folder;
            public Styles Styles = new Styles();
            public List<SheetDef> Sheets = new List<SheetDef>();
            public List<RegisterEntry> Register = new List<RegisterEntry>();

            public SheetDef Sheet(string id) { return Sheets.FirstOrDefault(s => s.Id == id); }
        }

        // ---------------------------------------------------------------- names

        private static readonly Regex SheetIdRx = new Regex(@"(S-\d{4})\s*$", RegexOptions.IgnoreCase);

        /// <summary>
        /// The PRoW drawing a Revit sheet number is, by its last part: both
        /// HTR-GHD-PR-BD-DR-S-0031 and HTR-GHD-ZZ-BD-DR-S-0031 are S-0031.
        /// Null when the number does not end in S-nnnn.
        /// </summary>
        public static string SheetIdOf(string sheetNumber)
        {
            if (string.IsNullOrEmpty(sheetNumber)) return null;
            Match m = SheetIdRx.Match(sheetNumber);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
        }

        // ---------------------------------------------------------------- the model's sheets

        /// <summary>
        /// The model's sheet for each PRoW drawing: the one whose number ends
        /// in the drawing's S-number. Where several do, a real sheet before a
        /// placeholder (views go on real ones), then the one numbered as the
        /// register says, then the first by number.
        /// </summary>
        public static Dictionary<string, T> SheetsByDrawing<T>(IEnumerable<T> sheets, Func<T, string> number,
                                                               Func<T, bool> placeholder,
                                                               IEnumerable<RegisterEntry> register = null)
        {
            var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RegisterEntry r in register ?? Enumerable.Empty<RegisterEntry>())
                if (!string.IsNullOrEmpty(r.Id) && !wanted.ContainsKey(r.Id)) wanted[r.Id] = r.Number;
            var res = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in sheets.Select(s => new { Sheet = s, Id = SheetIdOf(number(s)) })
                                    .Where(x => x.Id != null).GroupBy(x => x.Id))
            {
                string want;
                wanted.TryGetValue(g.Key, out want);
                res[g.Key] = g.OrderBy(x => placeholder(x.Sheet) ? 1 : 0)
                              .ThenBy(x => want != null && string.Equals(Trim(number(x.Sheet)), Trim(want),
                                                                        StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                              .ThenBy(x => number(x.Sheet) ?? "", StringComparer.Ordinal)
                              .First().Sheet;
            }
            return res;
        }

        /// <summary>What Create Sheets would change of a sheet the model has: its number, its name, or both.</summary>
        public sealed class SheetUpdate
        {
            public RegisterEntry Entry;
            /// <summary>The sheet's number and name as the model has them.</summary>
            public string Number, Name;
            public bool Renumber, Rename;
        }

        /// <summary>What Create Sheets offers, in the register's order.</summary>
        public sealed class SheetPlan
        {
            /// <summary>The drawings the model has no sheet for.</summary>
            public List<RegisterEntry> Missing = new List<RegisterEntry>();
            /// <summary>The sheets the register numbers or names otherwise.</summary>
            public List<SheetUpdate> Updates = new List<SheetUpdate>();
            /// <summary>How many sheets are numbered and named as the register says.</summary>
            public int InLine;
        }

        /// <summary>
        /// A new sheet for each drawing the model lacks, and the register's
        /// number and name for each sheet that has another. Numbers and names
        /// are compared as written - a difference in case counts - but for
        /// spaces at either end; a register entry without a number or a title
        /// changes nothing of it.
        /// </summary>
        /// <param name="have">The model's sheets by drawing (SheetsByDrawing): number and name.</param>
        public static SheetPlan PlanSheets(IEnumerable<RegisterEntry> register,
                                           IDictionary<string, (string Number, string Name)> have)
        {
            var plan = new SheetPlan();
            foreach (RegisterEntry r in register)
            {
                (string Number, string Name) s;
                if (!have.TryGetValue(r.Id, out s))
                {
                    plan.Missing.Add(r);
                    continue;
                }
                var u = new SheetUpdate
                {
                    Entry = r, Number = s.Number, Name = s.Name,
                    Renumber = Trim(r.Number).Length > 0 && !string.Equals(Trim(s.Number), Trim(r.Number), StringComparison.Ordinal),
                    Rename = Trim(r.Title).Length > 0 && !string.Equals(Trim(s.Name), Trim(r.Title), StringComparison.Ordinal),
                };
                if (u.Renumber || u.Rename) plan.Updates.Add(u);
                else plan.InLine++;
            }
            return plan;
        }

        private static string Trim(string s) { return (s ?? "").Trim(); }

        /// <summary>A view name Revit accepts: "S-0031 - TITLE", without the characters names may not hold.</summary>
        public static string ViewName(string sheetId, string title)
        {
            string t = Regex.Replace(title ?? "", @"[\\:{}\[\]|;<>?`~]", "");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return sheetId + " - " + t;
        }

        // ---------------------------------------------------------------- where paper goes

        /// <summary>
        /// A paper point in a drafting view made for a PRoW view, in feet:
        /// the view's origin is 0,0 and the drawing is at the view's scale.
        /// </summary>
        public static P ToDrafting(P paper, ViewDef view)
        {
            return (paper - view.Origin) * (view.DrawScale / MmPerFoot);
        }

        /// <summary>
        /// Where the PDF page's bottom-left corner lies on a Revit sheet, in
        /// feet, from the extents of the sheet's title block (feet). The PDF
        /// was printed with the sheet centred on the page, so a title block
        /// the size of the page starts at its corner and a smaller one sits
        /// in the middle of it. No title block: the sheet's own origin.
        /// </summary>
        public static P PageOrigin(double minX, double minY, double maxX, double maxY, bool hasTitleBlock)
        {
            if (!hasTitleBlock) return new P(0, 0);
            double w = PaperW / MmPerFoot, h = PaperH / MmPerFoot;
            double tbW = maxX - minX, tbH = maxY - minY;
            double tol = 3.0 / MmPerFoot;
            if (Math.Abs(tbW - w) <= tol && Math.Abs(tbH - h) <= tol) return new P(minX, minY);
            return new P((minX + maxX) / 2 - w / 2, (minY + maxY) / 2 - h / 2);
        }

        /// <summary>A paper point on a Revit sheet (feet), given where the page's corner lies.</summary>
        public static P ToSheet(P paper, P pageOrigin)
        {
            return pageOrigin + paper * (1.0 / MmPerFoot);
        }

        // ---------------------------------------------------------------- loading

        /// <summary>Read content/prow/revit: the index, styles, register and every sheet.</summary>
        public static DataSet Load(string folder)
        {
            var ds = new DataSet { Folder = folder };
            JObj styles = Json.ParseObj(PyFile.Read(Path.Combine(folder, "styles.json")));
            foreach (JObj t in Arr(styles, "texts"))
            {
                var s = new TextStyle
                {
                    Id = t.GetStr("id"), Font = t.GetStr("font", "Arial"), Bold = t.GetBool("bold"),
                    CapHeightMm = D(t.Get("cap_height_mm")), FontSizeMm = D(t.Get("font_size_mm")),
                    WidthFactor = t.Get("width_factor") != null ? D(t.Get("width_factor")) : 1.0,
                };
                ds.Styles.Texts[s.Id] = s;
            }
            foreach (JObj l in Arr(styles, "lines"))
            {
                JArr dash = l.Get("dash_mm") as JArr;
                var s = new LineStyle
                {
                    Id = l.GetStr("id"), Name = l.GetStr("name"), Colour = l.GetStr("colour"),
                    WeightMm = D(l.Get("weight_mm")),
                    Dash = dash != null && dash.Count > 0 ? dash.Select(D).ToArray() : null,
                };
                ds.Styles.Lines[s.Id] = s;
            }
            JObj index = Json.ParseObj(PyFile.Read(Path.Combine(folder, "index.json")));
            foreach (JObj s in Arr(index, "sheets"))
            {
                string file = Path.Combine(folder, (s.GetStr("file") ?? ("sheets/" + s.GetStr("id") + ".json"))
                                                   .Replace('/', Path.DirectorySeparatorChar));
                ds.Sheets.Add(LoadSheet(Json.ParseObj(PyFile.Read(file))));
            }
            string reg = Path.Combine(folder, "register.json");
            if (File.Exists(reg))
            {
                foreach (JObj r in ((JArr)Json.Parse(PyFile.Read(reg))).Cast<JObj>())
                {
                    ds.Register.Add(new RegisterEntry
                    {
                        No = r.GetInt("no"), Id = r.GetStr("id"), Number = r.GetStr("number"),
                        Title = r.GetStr("title"), HasData = r.GetBool("data"),
                    });
                }
            }
            else
            {
                foreach (SheetDef s in ds.Sheets)
                    ds.Register.Add(new RegisterEntry { Id = s.Id, Number = s.Number, Title = s.Title, HasData = true });
            }
            return ds;
        }

        /// <summary>One sheets/S-xxxx.json document.</summary>
        public static SheetDef LoadSheet(JObj doc)
        {
            JObj sh = doc.GetObj("sheet");
            var sheet = new SheetDef
            {
                Id = sh.GetStr("id"), Number = sh.GetStr("number"), Title = sh.GetStr("title"),
                Status = sh.GetStr("status", "new"), CalibratedScale = DN(sh.Get("calibrated_scale")),
            };
            JObj ex = sh.Get("existing") as JObj;
            if (ex != null)
            {
                sheet.ExistingNumber = ex.GetStr("number");
                sheet.ExistingTitle = ex.GetStr("title");
            }
            foreach (JObj v in Arr(doc, "views"))
            {
                JArr r = v.GetArr("rect_mm");
                var view = new ViewDef
                {
                    Id = v.GetStr("id"), SheetId = sheet.Id, Title = v.GetStr("title"), Note = v.GetStr("note", ""),
                    Rect = new Box(D(r[0]), D(r[1]), D(r[2]), D(r[3])),
                    Scale = DN(v.Get("scale")), TitleScale = DN(v.Get("title_scale")), Measure = DN(v.Get("measure")),
                };
                JArr o = v.Get("origin_mm") as JArr;
                view.Origin = o != null ? Pt(o) : new P(view.Rect.X0, view.Rect.Y0);
                foreach (object t in Arr(v, "title_elements")) view.TitleElements.Add(Convert.ToString(t, CultureInfo.InvariantCulture));
                sheet.Views.Add(view);
            }
            foreach (JObj e in Arr(doc, "elements")) sheet.Elements.Add(LoadElement(e));
            return sheet;
        }

        private static Element LoadElement(JObj e)
        {
            var el = new Element
            {
                Id = e.GetStr("id"), Markup = e.GetStr("markup"), Kind = e.GetStr("kind", ""),
                Category = e.GetStr("category", ""), ViewId = e.GetStr("view"), Comment = e.GetStr("comment"),
                Calibration = DN(e.Get("calibration")), Excluded = Py.Truthy(e.Get("excluded")),
                DefaultExport = e.Get("default_export") == null || e.GetBool("default_export"),
                ViewTitle = e.GetBool("view_title"),
            };
            foreach (JObj t in Arr(e, "texts"))
            {
                el.Texts.Add(new TextLine
                {
                    Layer = t.GetStr("layer"), Type = t.GetStr("type"), Text = t.GetStr("text", ""),
                    Baseline = Pt(t.GetArr("baseline_mm")), CapTopLeft = Pt(t.GetArr("cap_top_left_mm")),
                    RotationDeg = D(t.Get("rotation_deg")), WidthMm = D(t.Get("width_mm")),
                });
            }
            foreach (JObj l in Arr(e, "lines"))
            {
                el.Lines.Add(new Polyline
                {
                    Layer = l.GetStr("layer"), Style = l.GetStr("style"), Closed = l.GetBool("closed"),
                    Smooth = l.GetBool("smooth"), Points = Pts(l.GetArr("points")),
                });
            }
            foreach (JObj c in Arr(e, "ellipses"))
            {
                el.Ellipses.Add(new Ellipse
                {
                    Layer = c.GetStr("layer"), Style = c.GetStr("style"), Centre = Pt(c.GetArr("centre")),
                    Rx = D(c.Get("rx_mm")), Ry = D(c.Get("ry_mm")),
                });
            }
            foreach (JObj r in Arr(e, "regions"))
            {
                el.Regions.Add(new Region
                {
                    Type = r.GetStr("type"), Layer = r.GetStr("layer"), BoundaryStyle = r.GetStr("boundary_style"),
                    FillRule = r.GetStr("fill_rule", "nonzero"), Loops = Loops(r.GetArr("loops")),
                });
            }
            foreach (JObj f in Arr(e, "fills"))
                el.Fills.Add(new Fill { Layer = f.GetStr("layer"), Colour = f.GetStr("colour"), Loops = Loops(f.GetArr("loops")) });
            foreach (JObj m in Arr(e, "masks"))
                el.Masks.Add(new Fill { Layer = "mask", Colour = m.GetStr("colour", "#ffffff"), Loops = Loops(m.GetArr("loops")) });
            foreach (JObj l in Arr(e, "leaders"))
                el.Leaders.Add(new Leader { Points = Pts(l.GetArr("points")), Tip = Pt(l.GetArr("tip")) });
            JArr frame = e.Get("text_frame_mm") as JArr;
            if (frame != null && frame.Count > 0) el.TextFrame = Pts(frame);
            JArr img = e.Get("image_rect_mm") as JArr;
            if (img != null && img.Count == 4) el.Image = new Box(D(img[0]), D(img[1]), D(img[2]), D(img[3]));
            return el;
        }

        // ---------------------------------------------------------------- JSON helpers

        private static IEnumerable<object> Arr(JObj o, string key)
        {
            JArr a = o == null ? null : o.Get(key) as JArr;
            return a != null ? (IEnumerable<object>)a : new object[0];
        }

        /// <summary>A JSON number (whole numbers come back as long).</summary>
        public static double D(object v)
        {
            if (v == null) return 0.0;
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            return Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        private static double? DN(object v) { return v == null ? (double?)null : D(v); }

        private static P Pt(JArr a) { return a == null || a.Count < 2 ? new P(0, 0) : new P(D(a[0]), D(a[1])); }

        private static List<P> Pts(JArr a)
        {
            var res = new List<P>();
            if (a != null) foreach (object p in a) res.Add(Pt(p as JArr));
            return res;
        }

        private static List<List<P>> Loops(JArr a)
        {
            var res = new List<List<P>>();
            if (a != null) foreach (object lp in a) res.Add(Pts(lp as JArr));
            return res;
        }
    }
}
