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
            /// <summary>Centred on its place (a table's cell, a title): it stays so whatever size of text type it gets.</summary>
            public bool Centred;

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

        /// <summary>An arc, anticlockwise from the first angle to the second.</summary>
        public sealed class Arc
        {
            public string Layer, Style;
            public P Centre;
            public double Radius, FromDeg, ToDeg;

            public P At(double deg)
            {
                double a = deg * Math.PI / 180;
                return Centre + new P(Math.Cos(a), Math.Sin(a)) * Radius;
            }

            /// <summary>Points along it, both ends included, for where straight pieces have to do.</summary>
            public List<P> Along(int pieces)
            {
                return Enumerable.Range(0, pieces + 1).Select(i => At(FromDeg + (ToDeg - FromDeg) * i / pieces)).ToList();
            }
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

        /// <summary>
        /// A note of the ones copied in from another drawing, as Revit is to
        /// make it: its paragraphs and lists, wrapped at a width, in the room
        /// its place has. The element's texts are its lines on the PDF.
        /// </summary>
        public sealed class Note
        {
            /// <summary>The top of the first line's capitals: at their start, or their middle where the note is centred.</summary>
            public P At;
            /// <summary>
            /// Where the text wraps (0: nowhere - its paragraphs are its
            /// lines, as in a table's cell), and how far down from At it may
            /// reach (0: nothing is under it).
            /// </summary>
            public double WidthMm, RoomMm;
            public bool Centred;
            /// <summary>The text style its letters have; null for the one most of the element's lines have.</summary>
            public string Type;
            /// <summary>
            /// The note keeps to the size of its own letters whatever text
            /// type is chosen for all notes: a table's cell has no room for
            /// letters of another size, and an opaque note would hide its rules.
            /// </summary>
            public bool OwnType;
            public List<ProwPlan.Para> Paras = new List<ProwPlan.Para>();
        }

        public sealed class Element
        {
            public string Id, Markup, Kind, Category, ViewId, Comment;
            public double? Calibration;
            /// <summary>
            /// Not drawn: a pasted picture, or a mark that something else took
            /// the place of. An arrow is not excluded for being one (LoadElement).
            /// </summary>
            public bool Excluded;
            /// <summary>Excluded because a detail drawn again has it, or stands where it stood.</summary>
            public bool Replaced;
            public bool DefaultExport = true, ViewTitle;
            /// <summary>
            /// "grid" on the bubble, line and name of a grid AK drew, "cut" on the
            /// head, tail, arrows and letters of a section mark; null on anything
            /// else. In a view of the model these are the model's own grids and
            /// sections, so they are not drawn again there (ProwPlan.Options.Marks).
            /// </summary>
            public string Mark;
            /// <summary>The part of its view it lies in, where the view is shown in parts (S-0040's two abutments).</summary>
            public string PartId;
            public List<TextLine> Texts = new List<TextLine>();
            public List<Polyline> Lines = new List<Polyline>();
            public List<Ellipse> Ellipses = new List<Ellipse>();
            public List<Arc> Arcs = new List<Arc>();
            public List<Region> Regions = new List<Region>();
            public List<Fill> Fills = new List<Fill>();
            public List<Fill> Masks = new List<Fill>();
            public List<Leader> Leaders = new List<Leader>();
            /// <summary>The notes its text makes up, where the data says so; empty where they are to be found from its lines.</summary>
            public List<Note> Notes = new List<Note>();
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
                foreach (Arc a in Arcs) foreach (P p in a.Along(8)) yield return p;
                foreach (Region r in Regions) foreach (var lp in r.Loops) foreach (P p in lp) yield return p;
                foreach (Fill f in Fills) foreach (var lp in f.Loops) foreach (P p in lp) yield return p;
                foreach (Fill f in Masks) foreach (var lp in f.Loops) foreach (P p in lp) yield return p;
                foreach (Leader l in Leaders) foreach (P p in l.Points) yield return p;
            }
        }

        /// <summary>A grid AK drew on a view, under the name it has in the model.</summary>
        public sealed class GridDef
        {
            public string Name;
            /// <summary>Where the bubble on the PDF says another name than the model's.</summary>
            public string Note;
            public P A, B;
        }

        /// <summary>A section AK marked on a view.</summary>
        public sealed class CutDef
        {
            public string Letter;
            /// <summary>The view on the same sheet that shows it; null where it is on another sheet.</summary>
            public string To;
            public string Note;
            /// <summary>The section line, from the head of the mark to its tail.</summary>
            public P A, B;
            /// <summary>The way its arrows point: a unit vector on paper, y up.</summary>
            public P Look;
        }

        public sealed class ViewDef
        {
            public string Id, SheetId, Title, Note;
            /// <summary>
            /// "plan", "section" or "elevation" for a view of the model;
            /// "schedule" or "notes" for a table or a block of notes; "" for a
            /// detail, a key or a sketch, which is drawn and not cut from the model.
            /// </summary>
            public string Kind = "";
            public List<GridDef> Grids = new List<GridDef>();
            public List<CutDef> Cuts = new List<CutDef>();
            /// <summary>
            /// Where one view shows two places side by side, nearer to each other
            /// than they are: each place as a view of its own, with its grids.
            /// </summary>
            public List<ViewDef> Parts = new List<ViewDef>();
            /// <summary>On a part: the view it is a part of.</summary>
            public string PartOf;
            public Box Rect;
            /// <summary>1:Scale; null where the view has none (S-0015 P1-P3).</summary>
            public double? Scale;
            /// <summary>The scale its title gives, where the view is drawn at another one (S-0031's 1:25 sections are 1:20 on the sheet).</summary>
            public double? TitleScale;
            /// <summary>
            /// The scale a drafting view or a section of it is made at, where it is
            /// sketched at no drawing scale: S-0033's joint plans are S-0031's at
            /// 86.6 % (Scale 23.094, built 1:20) and S-0030's section is sketched
            /// 1:54.25 under a title that says 1:100. Scale stays what turns the
            /// page's millimetres into the model's.
            /// </summary>
            public double? BuildScale;
            /// <summary>The scale its dimensions measure true at, where that is not their own calibration.</summary>
            public double? Measure;
            /// <summary>The paper point that is 0,0 in the view.</summary>
            public P Origin;
            public HashSet<string> TitleElements = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// Built at another scale than it is sketched at (<see cref="BuildScale"/>):
            /// true to the model whatever scale its Revit view stands at, so larger
            /// or smaller than on the PDF, about the middle of the view.
            /// </summary>
            public bool Rescaled { get { return BuildScale.HasValue && BuildScale.Value >= 1; } }

            /// <summary>
            /// The scale a drafting view of it gets: the one it is to be built at
            /// where the data gives one, else the view's, rounded; 100 where it has none.
            /// </summary>
            public int RevitScale
            {
                get
                {
                    if (Rescaled) return (int)Math.Round(BuildScale.Value);
                    return Scale.HasValue && Scale.Value >= 1 ? (int)Math.Round(Scale.Value) : 100;
                }
            }

            /// <summary>Model mm per paper mm in the drafting view: the exact scale (S-0015 keeps 113.32).</summary>
            public double DrawScale { get { return Scale.HasValue && Scale.Value >= 1 ? Scale.Value : RevitScale; } }

            /// <summary>
            /// Model mm per paper mm for a drafting view of it that stands at
            /// 1:<paramref name="viewScale"/>: the exact scale of the sketch while
            /// the view keeps the scale it was made with; at another scale the
            /// markups keep their place on paper. A view built at another scale
            /// than it is sketched at has no place on paper to keep and is true to
            /// the model at any scale.
            /// </summary>
            public double MapScale(int viewScale)
            {
                return Rescaled || viewScale == RevitScale ? DrawScale : viewScale;
            }

            /// <summary>
            /// The paper point that is 0,0 in a drafting view of it: the view's
            /// origin. A view built at another scale than it is sketched at comes
            /// out larger or smaller than on the PDF about the middle of the view,
            /// which stays where a view drawn at the size of the PDF has it - so
            /// such a view keeps its place on a sheet it is on already.
            /// </summary>
            public P DraftingOrigin
            {
                get
                {
                    if (!Rescaled) return Origin;
                    P c = Rect.Centre;
                    return c - (c - Origin) * (RevitScale / DrawScale);
                }
            }

            /// <summary>
            /// The paper point by which a drafting view of it is put on its sheet:
            /// the view's corner, or the middle of a view that is not the size it
            /// has on the PDF.
            /// </summary>
            public P SheetAnchor { get { return Rescaled ? Rect.Centre : Origin; } }

            /// <summary>The drafting view's name, in capitals: "S-0031 - WEST ABUTMENT SECTION A-A".</summary>
            public string Name { get { return ViewName(SheetId, Title); } }

            /// <summary>A plan, a section or an elevation: a view Revit cuts from the model.</summary>
            public bool OfModel { get { return Kind == "plan" || Kind == "section" || Kind == "elevation"; } }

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

            /// <summary>A view of the sheet, or a part of one, by its id.</summary>
            public ViewDef ViewOrPart(string id)
            {
                foreach (ViewDef v in Views)
                {
                    if (v.Id == id) return v;
                    foreach (ViewDef p in v.Parts) if (p.Id == id) return p;
                }
                return null;
            }

            /// <summary>
            /// The marks of the section a view shows, each with the view it is
            /// drawn on; empty where nothing on the sheet marks it. Section A-A
            /// of S-0033 is marked on both abutments' plans.
            /// </summary>
            public List<KeyValuePair<ViewDef, CutDef>> CutsTo(string viewId)
            {
                var res = new List<KeyValuePair<ViewDef, CutDef>>();
                foreach (ViewDef v in Views)
                    foreach (CutDef c in v.Cuts)
                        if (c.To == viewId) res.Add(new KeyValuePair<ViewDef, CutDef>(v, c));
                return res;
            }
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

        /// <summary>
        /// What a Region is filled with (Region.Type): a hatch (FillPattern, in
        /// PatternColour, over a Background that hides what is behind it or
        /// over none) or one colour all over (SolidColour).
        /// </summary>
        public sealed class RegionType
        {
            public string Id, Layer, Name, FillPattern, PatternColour, Background, SolidColour;
            /// <summary>It hides what is behind it, as on the PDF.</summary>
            public bool Opaque { get { return Background != null; } }
        }

        /// <summary>One family of lines of a hatch: Revit's FillGrid, in millimetres on paper.</summary>
        public sealed class FillGrid
        {
            public double AngleDeg, U, V, OffsetMm, ShiftMm;
            /// <summary>Dash, gap, dash, …; empty for a continuous line.</summary>
            public double[] SegmentsMm = new double[0];
        }

        /// <summary>A hatch of the markups as a Revit drafting pattern: "PRoW Fill Crosshatch".</summary>
        public sealed class FillPattern
        {
            public string Id, Name, Region;
            public List<FillGrid> Grids = new List<FillGrid>();
        }

        public sealed class Styles
        {
            public Dictionary<string, TextStyle> Texts = new Dictionary<string, TextStyle>(StringComparer.Ordinal);
            public Dictionary<string, LineStyle> Lines = new Dictionary<string, LineStyle>(StringComparer.Ordinal);
            public Dictionary<string, RegionType> RegionTypes = new Dictionary<string, RegionType>(StringComparer.Ordinal);
            /// <summary>The 25 hatches, in the order of the pattern file.</summary>
            public List<FillPattern> FillPatterns = new List<FillPattern>();

            public FillPattern FillPatternOf(string id) { return FillPatterns.FirstOrDefault(p => p.Id == id); }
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

        // ---------------------------------------------------------------- the types the markups take

        /// <summary>The text type every note takes where the model has it and none other was picked.</summary>
        public const string PreferredTextType = "General Notes - (Opaque)";

        /// <summary>The filled region type the hatches and the white boxes take where the model has it and none other was picked.</summary>
        public const string PreferredRegionType = "White";

        /// <summary>
        /// The type a dropdown starts at: the one picked last time where the
        /// model has it ("" - PRoW's own - where that was picked); else the
        /// preferred one where the model has it; else PRoW's own ("").
        /// <paramref name="remembered"/> is null where nothing was picked yet.
        /// </summary>
        public static string PickType(string remembered, string preferred, IEnumerable<string> names)
        {
            List<string> have = (names ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)).ToList();
            Func<string, string> find = n =>
                have.FirstOrDefault(x => string.Equals(x, n, StringComparison.Ordinal)) ??
                have.FirstOrDefault(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
            if (remembered != null)
            {
                if (remembered.Length == 0) return "";
                string r = find(remembered);
                if (r != null) return r;
            }
            return string.IsNullOrEmpty(preferred) ? "" : find(preferred) ?? "";
        }

        // ---------------------------------------------------------------- where a markup sits

        /// <summary>The left of the page's right-hand border column, where the title block and the sheet's own notes are (mm).</summary>
        public const double RightColumnX = 697.0;

        /// <summary>The top of the title block in that column: revisions, initials, status, title and number are below it.</summary>
        public const double TitleBlockTop = 272.0;

        public enum Zone
        {
            /// <summary>In one of the sheet's views: it goes in that view.</summary>
            View,
            /// <summary>Outside the views - the notes, lists and tables of the right-hand column and the like: it goes on the sheet.</summary>
            Sheet,
            /// <summary>A field of the title block written on the PDF (number, title, revision, initials, date): the sheet's parameters say it.</summary>
            TitleBlock,
        }

        /// <summary>Where a markup belongs: its view, the sheet, or the title block's fields.</summary>
        public static Zone ZoneOf(Element e)
        {
            if (e.ViewId != null) return Zone.View;
            List<P> pts = e.Points().ToList();
            if (e.Image != null) pts.AddRange(e.Image.Value.Corners());
            if (pts.Count == 0) return Zone.Sheet;
            Box b = Box.Around(pts);
            return b.X0 >= RightColumnX && b.Y1 <= TitleBlockTop ? Zone.TitleBlock : Zone.Sheet;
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

        // ---------------------------------------------------------------- the model's drawing numbers

        /// <summary>
        /// How the model writes its drawing numbers. Some models keep all of
        /// it in Sheet Number; others keep only the last part there and the
        /// rest in sheet parameters that the title block strings together.
        /// This project's title block writes Project Number, SHEET_Number01
        /// to SHEET_Number05 and Sheet Number with dashes between them, so
        /// Sheet Number 0030 is drawing HTR-GHD-ZZ-BD-DR-S-0030.
        /// </summary>
        public sealed class Numbering
        {
            /// <summary>Project Information's Project Number.</summary>
            public string ProjectNumber = "";

            /// <summary>The parameters holding the middle of the number, in order; none where Sheet Number holds all of it.</summary>
            public List<string> Parts = new List<string>();

            /// <summary>
            /// How many of them the title block writes, as the model's sheets
            /// show it (PartsInUse): a model may have SHEET_Number01–12 and its
            /// title block write five. 0 where no sheet has any filled in.
            /// </summary>
            public int Used;

            public bool HasParts { get { return Parts.Count > 0; } }

            /// <summary>The most parts a drawing number fills in: Used where the sheets show it, else all the parameters.</summary>
            public int InUse { get { return Used > 0 && Used < Parts.Count ? Used : Parts.Count; } }

            /// <summary>A drawing number split the way the title block writes it, into InUse parts at most.</summary>
            public NumberParts Split(string number)
            {
                return SplitNumber(number, ProjectNumber, InUse);
            }

            /// <summary>"SHEET_Number01–05" (the parts in use), or the one parameter's name.</summary>
            public string PartsLabel
            {
                get
                {
                    List<string> parts = Parts.Take(InUse).ToList();
                    if (parts.Count == 0) return "";
                    if (parts.Count == 1) return parts[0];
                    string first = parts[0], last = parts[parts.Count - 1];
                    Match a = PartRx.Match(first), b = PartRx.Match(last);
                    if (a.Success && b.Success &&
                        string.Equals(first.Substring(0, a.Groups[1].Index), last.Substring(0, b.Groups[1].Index), StringComparison.Ordinal))
                        return first + "\u2013" + b.Groups[1].Value;
                    return first + " to " + last;
                }
            }
        }

        private static readonly Regex PartRx = new Regex(@"^SHEET[ _]?NUMBER[ _]?(\d{1,6})$", RegexOptions.IgnoreCase);

        /// <summary>The parameters among these that hold parts of the drawing number (SHEET_Number01 ...), in their number's order.</summary>
        public static List<string> PartParameters(IEnumerable<string> names)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var res = new List<string>();
            foreach (string n in names ?? Enumerable.Empty<string>())
                if (n != null && PartRx.IsMatch(n) && seen.Add(n)) res.Add(n);
            return res.OrderBy(n => int.Parse(PartRx.Match(n).Groups[1].Value, CultureInfo.InvariantCulture))
                      .ThenBy(n => n, StringComparer.Ordinal).ToList();
        }

        /// <summary>A sheet of the model, as Create Sheets reads it.</summary>
        public sealed class ModelSheet
        {
            public long Id;
            public string Number = "", Name = "";
            public bool Placeholder;

            /// <summary>The parts of its number (Numbering.Parts), in order: "" where not filled in.</summary>
            public List<string> Parts = new List<string>();

            /// <summary>Its other parameters that can be filled in, as text by name: "" where they are not.</summary>
            public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal);

            public string Part(int i) { return i >= 0 && i < Parts.Count ? Parts[i] ?? "" : ""; }

            /// <summary>"0030 - ABUTMENT DETAILS".</summary>
            public string Label { get { return Trim(Number) + " - " + Trim(Name); } }
        }

        /// <summary>
        /// A sheet's drawing number as its title block writes it: Project
        /// Number, the parts and Sheet Number with dashes between them, the
        /// empty ones left out. Sheet Number alone where the model has no
        /// parts, or the sheet has none filled in.
        /// </summary>
        public static string DrawingNumber(ModelSheet s, Numbering n)
        {
            if (s == null) return "";
            if (n == null || !n.HasParts || s.Parts.All(p => Trim(p).Length == 0)) return Trim(s.Number);
            return JoinNumber(n.ProjectNumber, s.Parts, s.Number);
        }

        /// <summary>Project code, parts and Sheet Number with dashes between them, the empty ones left out.</summary>
        public static string JoinNumber(string project, IEnumerable<string> parts, string number)
        {
            var bits = new List<string> { Trim(project) };
            if (parts != null) bits.AddRange(parts.Select(Trim));
            bits.Add(Trim(number));
            return string.Join("-", bits.Where(b => b.Length > 0));
        }

        /// <summary>
        /// The parts as the number has them: GHD-PR-BD-DR-S; "?" for one left
        /// empty before the last filled in, the empty ones after it left out;
        /// "(empty)" for none filled in.
        /// </summary>
        public static string PartsText(IEnumerable<string> parts)
        {
            List<string> p = (parts ?? Enumerable.Empty<string>()).Select(Trim).ToList();
            int last = p.FindLastIndex(x => x.Length > 0);
            if (last < 0) return "(empty)";
            return string.Join("-", p.Take(last + 1).Select(x => x.Length > 0 ? x : "?"));
        }

        /// <summary>
        /// How many parts the model's drawing numbers have, by the last part
        /// each real sheet has filled in: the count most sheets agree on, the
        /// larger where as many agree on two; 0 where no sheet has any filled
        /// in. The model may hold more SHEET_Number parameters than its title
        /// block writes.
        /// </summary>
        public static int PartsInUse(IEnumerable<ModelSheet> sheets)
        {
            var counts = new Dictionary<int, int>();
            foreach (ModelSheet s in sheets ?? Enumerable.Empty<ModelSheet>())
            {
                if (s == null || s.Placeholder) continue;
                int last = s.Parts.FindLastIndex(x => Trim(x).Length > 0);
                if (last < 0) continue;
                int c;
                counts.TryGetValue(last + 1, out c);
                counts[last + 1] = c + 1;
            }
            return counts.Count == 0 ? 0 : counts.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key).First().Key;
        }

        /// <summary>A drawing number split the way the title block writes it.</summary>
        public sealed class NumberParts
        {
            public string Project = "", Sheet = "";
            public List<string> Parts = new List<string>();
        }

        /// <summary>
        /// A drawing number split into the project code, the parts and Sheet
        /// Number: HTR-GHD-PR-BD-DR-S-0031 is HTR, GHD PR BD DR S, and 0031. The
        /// project code is the model's Project Number where the number starts
        /// with it (it may hold a dash). The parts are the pieces between, as
        /// many as there are up to <paramref name="most"/>; whatever comes
        /// after them stays in Sheet Number. Null where the number is blank or
        /// a piece of it empty.
        /// </summary>
        public static NumberParts SplitNumber(string number, string projectNumber, int most)
        {
            string n = Trim(number), pn = Trim(projectNumber);
            if (n.Length == 0 || most < 0) return null;
            string project, rest;
            if (pn.Length > 0 && n.Length > pn.Length + 1 && n.StartsWith(pn + "-", StringComparison.OrdinalIgnoreCase))
            {
                project = n.Substring(0, pn.Length);
                rest = n.Substring(pn.Length + 1);
            }
            else
            {
                int dash = n.IndexOf('-');
                if (dash <= 0) return null;
                project = n.Substring(0, dash);
                rest = n.Substring(dash + 1);
            }
            string[] pieces = rest.Split('-');
            int take = Math.Min(most, pieces.Length - 1);
            var res = new NumberParts
            {
                Project = project, Parts = pieces.Take(take).Select(Trim).ToList(),
                Sheet = Trim(string.Join("-", pieces.Skip(take))),
            };
            if (res.Sheet.Length == 0 || res.Parts.Any(p => p.Length == 0)) return null;
            return res;
        }

        /// <summary>
        /// The PRoW drawing a sheet is: the S-number its drawing number ends
        /// in (HTR-GHD-ZZ-BD-DR-S-0030 is S-0030). Where the model keeps parts
        /// of the number in parameters and the sheet has none filled in, it is
        /// also the drawing whose last part its Sheet Number is (0030).
        /// </summary>
        public static string DrawingOf(ModelSheet s, Numbering n, IEnumerable<RegisterEntry> register)
        {
            return DrawingOf(s, n ?? new Numbering(), ByLastPart(register, n ?? new Numbering()));
        }

        private static string DrawingOf(ModelSheet s, Numbering n, Dictionary<string, string> byLast)
        {
            string id = SheetIdOf(DrawingNumber(s, n));
            if (id != null) return id;
            if (n.HasParts && s.Parts.All(p => Trim(p).Length == 0))
            {
                string r;
                if (byLast.TryGetValue(Trim(s.Number), out r)) return r;
            }
            return null;
        }

        /// <summary>With parts in the model: the drawings by the Sheet Number the register's numbers end in (0030: S-0030).</summary>
        private static Dictionary<string, string> ByLastPart(IEnumerable<RegisterEntry> register, Numbering n)
        {
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!n.HasParts) return res;
            foreach (RegisterEntry r in register ?? Enumerable.Empty<RegisterEntry>())
            {
                if (r == null || string.IsNullOrEmpty(r.Id)) continue;
                NumberParts sp = n.Split(r.Number);
                if (sp != null && !res.ContainsKey(sp.Sheet)) res[sp.Sheet] = r.Id;
            }
            return res;
        }

        // ---------------------------------------------------------------- the model's sheets

        /// <summary>
        /// The model's sheet for each PRoW drawing (DrawingOf). Where several
        /// sheets are one drawing: a real sheet before a placeholder (views go
        /// on real ones), then the one numbered as the register says, then the
        /// first by number.
        /// </summary>
        public static Dictionary<string, ModelSheet> SheetsByDrawing(IEnumerable<ModelSheet> sheets, Numbering n,
                                                                     IEnumerable<RegisterEntry> register = null)
        {
            n = n ?? new Numbering();
            List<RegisterEntry> reg = (register ?? Enumerable.Empty<RegisterEntry>()).Where(r => r != null).ToList();
            var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RegisterEntry r in reg)
                if (!string.IsNullOrEmpty(r.Id) && !wanted.ContainsKey(r.Id)) wanted[r.Id] = r.Number;
            Dictionary<string, string> byLast = ByLastPart(reg, n);
            var res = new Dictionary<string, ModelSheet>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in sheets.Select(s => new { Sheet = s, Id = DrawingOf(s, n, byLast) })
                                    .Where(x => x.Id != null).GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
            {
                string want;
                wanted.TryGetValue(g.Key, out want);
                res[g.Key] = g.OrderBy(x => x.Sheet.Placeholder ? 1 : 0)
                              .ThenBy(x => want != null && string.Equals(DrawingNumber(x.Sheet, n), Trim(want),
                                                                        StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                              .ThenBy(x => DrawingNumber(x.Sheet, n), StringComparer.Ordinal)
                              .First().Sheet;
            }
            return res;
        }

        private static readonly Dictionary<string, string> RevitsOwnValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Drawn By", "Author" }, { "Checked By", "Checker" }, { "Designed By", "Designer" }, { "Approved By", "Approver" },
        };

        /// <summary>
        /// Whether a parameter is not filled in: empty, or holding the word
        /// Revit gives every new sheet - Drawn By "Author", Checked By
        /// "Checker", Designed By "Designer", Approved By "Approver".
        /// </summary>
        public static bool NotFilledIn(string name, string value)
        {
            string v = Trim(value);
            if (v.Length == 0) return true;
            string own;
            return name != null && RevitsOwnValues.TryGetValue(name.Trim(), out own) && string.Equals(v, own, StringComparison.Ordinal);
        }

        /// <summary>
        /// What a sheet has to pass on to others: its parameters that are
        /// filled in, by name, but for the parts of the number and those
        /// skipped.
        /// </summary>
        public static List<KeyValuePair<string, string>> FillValues(ModelSheet from, Numbering n, ICollection<string> skip = null)
        {
            var res = new List<KeyValuePair<string, string>>();
            if (from == null) return res;
            var parts = new HashSet<string>(n != null ? n.Parts : new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> kv in from.Values.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                                                                    .ThenBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (parts.Contains(kv.Key) || (skip != null && skip.Contains(kv.Key)) || NotFilledIn(kv.Key, kv.Value)) continue;
                res.Add(new KeyValuePair<string, string>(kv.Key, Trim(kv.Value)));
            }
            return res;
        }

        /// <summary>How Create Sheets numbers, names and fills in the sheets.</summary>
        public sealed class SheetOptions
        {
            /// <summary>Where the model has parts: Sheet Number takes only the last part of the number, the parts parameters the rest.</summary>
            public bool Split = true;

            /// <summary>Names in capitals.</summary>
            public bool Caps;

            /// <summary>The sheet whose other parameters the sheets take; null for none.</summary>
            public ModelSheet FillFrom;

            /// <summary>Its parameters to leave alone.</summary>
            public HashSet<string> Skip = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>What Create Sheets does for one drawing of the register.</summary>
        public sealed class DrawingPlan
        {
            public RegisterEntry Entry;

            /// <summary>The model's sheet for it; null where it has none.</summary>
            public ModelSheet Sheet;

            /// <summary>
            /// The Sheet Number, parts and name the register gives it. Number
            /// is null where the register's number does not split into the
            /// model's parts; Parts is null where Sheet Number takes all of it,
            /// else the parts in use, "" for those the number has no piece for.
            /// </summary>
            public string Number, Name;
            public List<string> Parts;

            /// <summary>Its drawing number as the title block will write it.</summary>
            public string DrawingNumber;

            /// <summary>A drawing without a sheet that cannot have one made: why. Null where it can.</summary>
            public string Locked;

            /// <summary>What the register numbers or names otherwise on the sheet it has.</summary>
            public bool Renumber, Reparts, Rename;

            /// <summary>Why its sheet cannot take the register's Sheet Number; null where it can.</summary>
            public string RenumberBlocked;

            /// <summary>The parameters to fill in: all those taken, for a new sheet; for one in the model, those it has not filled in.</summary>
            public List<string> Fill = new List<string>();

            public bool Changes { get { return Sheet != null && (Renumber || Reparts || Rename || Fill.Count > 0); } }
        }

        /// <summary>What Create Sheets offers, in the register's order.</summary>
        public sealed class SheetPlan
        {
            public Numbering Numbering;

            /// <summary>Whether Sheet Number takes only the last part (the model has parts and the option is on).</summary>
            public bool Split;

            public List<DrawingPlan> Drawings = new List<DrawingPlan>();

            /// <summary>The parameters the sheets take from SheetOptions.FillFrom, with their values.</summary>
            public List<KeyValuePair<string, string>> Fill = new List<KeyValuePair<string, string>>();

            /// <summary>Project codes the register's numbers start with that are not the model's Project Number.</summary>
            public List<string> OtherProjects = new List<string>();

            public IEnumerable<DrawingPlan> Missing { get { return Drawings.Where(d => d.Sheet == null); } }
            public IEnumerable<DrawingPlan> Makeable { get { return Missing.Where(d => d.Locked == null); } }
            public IEnumerable<DrawingPlan> Updates { get { return Drawings.Where(d => d.Changes); } }
            public int InLine { get { return Drawings.Count(d => d.Sheet != null && !d.Changes); } }
        }

        /// <summary>
        /// For each drawing of the register: a new sheet where the model has
        /// none - locked where it cannot have one, its Sheet Number being
        /// another sheet's - or what differs on the sheet it has. Numbers and
        /// names are compared as written - a difference in case counts - but
        /// for spaces at either end; a register entry without a number or a
        /// title changes nothing of it.
        /// </summary>
        public static SheetPlan PlanSheets(IEnumerable<RegisterEntry> register, IList<ModelSheet> sheets, Numbering n,
                                           SheetOptions o = null)
        {
            n = n ?? new Numbering();
            o = o ?? new SheetOptions();
            sheets = sheets ?? new List<ModelSheet>();
            List<RegisterEntry> reg = register.Where(r => r != null).ToList();
            var plan = new SheetPlan { Numbering = n, Split = o.Split && n.HasParts };
            Dictionary<string, ModelSheet> have = SheetsByDrawing(sheets, n, reg);
            var numbers = new Dictionary<string, ModelSheet>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelSheet s in sheets)
            {
                string k = Trim(s.Number);
                if (k.Length > 0 && !numbers.ContainsKey(k)) numbers[k] = s;
            }
            plan.Fill = FillValues(o.FillFrom, n, o.Skip);
            var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RegisterEntry r in reg)
            {
                ModelSheet s;
                have.TryGetValue(r.Id ?? "", out s);
                var d = new DrawingPlan { Entry = r, Sheet = s };
                d.Name = o.Caps ? Trim(r.Title).ToUpperInvariant() : Trim(r.Title);
                if (plan.Split)
                {
                    NumberParts sp = n.Split(r.Number);
                    if (sp != null)
                    {
                        d.Number = sp.Sheet;
                        // the parts in use, those the number has none for left empty: the title block leaves them out
                        d.Parts = sp.Parts.Concat(Enumerable.Repeat("", Math.Max(0, n.InUse - sp.Parts.Count))).ToList();
                        d.DrawingNumber = JoinNumber(n.ProjectNumber, sp.Parts, sp.Sheet);
                        if (!string.Equals(sp.Project, Trim(n.ProjectNumber), StringComparison.OrdinalIgnoreCase) &&
                            !plan.OtherProjects.Contains(sp.Project, StringComparer.OrdinalIgnoreCase))
                            plan.OtherProjects.Add(sp.Project);
                    }
                    else
                    {
                        d.DrawingNumber = Trim(r.Number);
                    }
                }
                else
                {
                    d.Number = Trim(r.Number);
                    d.DrawingNumber = d.Number;
                }

                if (s == null)
                {
                    ModelSheet taken;
                    string other;
                    if (d.Number == null)
                        d.Locked = Py.Fmt("{0} does not split into Project Number, {1} and Sheet Number", Trim(r.Number), n.PartsLabel);
                    else if (d.Number.Length == 0)
                        d.Locked = "the register gives it no number";
                    else if (numbers.TryGetValue(d.Number, out taken))
                        d.Locked = Py.Fmt("Sheet Number {0} is taken by {1}", d.Number, taken.Label);
                    else if (claimed.TryGetValue(d.Number, out other))
                        d.Locked = Py.Fmt("Sheet Number {0} goes to {1} already", d.Number, other);
                    else
                    {
                        claimed[d.Number] = r.Id;
                        d.Fill = plan.Fill.Select(kv => kv.Key).ToList();
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(d.Number) && !string.Equals(Trim(s.Number), d.Number, StringComparison.Ordinal))
                    {
                        d.Renumber = true;
                        ModelSheet taken;
                        if (numbers.TryGetValue(d.Number, out taken) && taken.Id != s.Id)
                            d.RenumberBlocked = Py.Fmt("{0} has it", taken.Label);
                    }
                    if (d.Parts != null)
                        for (int i = 0; i < d.Parts.Count; i++)
                            if (!string.Equals(Trim(s.Part(i)), d.Parts[i], StringComparison.Ordinal)) d.Reparts = true;
                    d.Rename = d.Name.Length > 0 && !string.Equals(Trim(s.Name), d.Name, StringComparison.Ordinal);
                    if (o.FillFrom == null || o.FillFrom.Id != s.Id)
                        d.Fill = plan.Fill.Where(kv =>
                        {
                            string v;
                            return s.Values.TryGetValue(kv.Key, out v) && NotFilledIn(kv.Key, v);
                        }).Select(kv => kv.Key).ToList();
                }
                plan.Drawings.Add(d);
            }
            return plan;
        }

        private static string Trim(string s) { return (s ?? "").Trim(); }

        /// <summary>
        /// A view name Revit accepts, in capitals: "S-0015 - 1 GROUND
        /// PREPARATION", without the characters names may not hold.
        /// </summary>
        public static string ViewName(string sheetId, string title)
        {
            string t = Regex.Replace(title ?? "", @"[\\:{}\[\]|;<>?`~]", "");
            t = Regex.Replace(t, @"\s+", " ").Trim().ToUpperInvariant();
            return sheetId + " - " + t;
        }

        /// <summary>
        /// A view name with case, spaces and punctuation set aside, and " (PRoW)"
        /// left off: "S-0031 West abutment - section A/A" is the view named
        /// "S-0031 - WEST ABUTMENT SECTION A-A".
        /// </summary>
        public static string ViewKey(string name)
        {
            string n = (name ?? "").Trim();
            if (n.EndsWith("(PRoW)", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 6);
            return Regex.Replace(n.ToUpperInvariant(), @"[^A-Z0-9]", "");
        }

        // ---------------------------------------------------------------- where paper goes

        /// <summary>
        /// A paper point in a drafting view made for a PRoW view, in feet:
        /// the view's origin is 0,0 and the drawing is at the view's scale.
        /// </summary>
        public static P ToDrafting(P paper, ViewDef view)
        {
            return (paper - view.DraftingOrigin) * (view.DrawScale / MmPerFoot);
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
            foreach (JObj r in Arr(styles, "region_types"))
            {
                var t = new RegionType
                {
                    Id = r.GetStr("id"), Layer = r.GetStr("layer"), Name = r.GetStr("name"), FillPattern = r.GetStr("fill_pattern"),
                    PatternColour = r.GetStr("pattern_colour"), Background = r.GetStr("background"), SolidColour = r.GetStr("solid_colour"),
                };
                ds.Styles.RegionTypes[t.Id] = t;
            }
            foreach (JObj f in Arr(styles, "fill_patterns"))
            {
                var fp = new FillPattern { Id = f.GetStr("id"), Name = f.GetStr("name"), Region = f.GetStr("region") };
                foreach (JObj g in Arr(f, "grids"))
                {
                    JArr at = g.GetArr("origin_mm"), seg = g.Get("segments_mm") as JArr;
                    fp.Grids.Add(new FillGrid
                    {
                        AngleDeg = D(g.Get("angle_deg")), U = D(at[0]), V = D(at[1]), OffsetMm = D(g.Get("offset_mm")),
                        ShiftMm = D(g.Get("shift_mm")), SegmentsMm = seg != null ? seg.Select(D).ToArray() : new double[0],
                    });
                }
                ds.Styles.FillPatterns.Add(fp);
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
                    BuildScale = DN(v.Get("build_scale")),
                };
                JArr o = v.Get("origin_mm") as JArr;
                view.Origin = o != null ? Pt(o) : new P(view.Rect.X0, view.Rect.Y0);
                foreach (object t in Arr(v, "title_elements")) view.TitleElements.Add(Convert.ToString(t, CultureInfo.InvariantCulture));
                view.Kind = v.GetStr("kind", "") ?? "";
                view.Grids = LoadGrids(v);
                foreach (JObj c in Arr(v, "cuts"))
                {
                    JArr line = c.GetArr("line_mm");
                    view.Cuts.Add(new CutDef
                    {
                        Letter = c.GetStr("letter"), To = c.GetStr("to"), Note = c.GetStr("note"),
                        A = Pt((JArr)line[0]), B = Pt((JArr)line[1]), Look = Pt(c.GetArr("look")),
                    });
                }
                foreach (JObj p in Arr(v, "parts"))
                {
                    JArr pr = p.GetArr("rect_mm");
                    var part = new ViewDef
                    {
                        Id = p.GetStr("id"), SheetId = sheet.Id, Title = p.GetStr("title"), Note = "", PartOf = view.Id,
                        Kind = view.Kind, Rect = new Box(D(pr[0]), D(pr[1]), D(pr[2]), D(pr[3])),
                        Scale = view.Scale, TitleScale = view.TitleScale, Measure = view.Measure,
                        BuildScale = view.BuildScale,
                    };
                    part.Origin = new P(part.Rect.X0, part.Rect.Y0);
                    part.Grids = LoadGrids(p);
                    view.Parts.Add(part);
                }
                sheet.Views.Add(view);
            }
            foreach (JObj e in Arr(doc, "elements")) sheet.Elements.Add(LoadElement(e));
            return sheet;
        }

        private static List<GridDef> LoadGrids(JObj of)
        {
            var grids = new List<GridDef>();
            foreach (JObj g in Arr(of, "grids"))
            {
                JArr line = g.GetArr("line_mm");
                grids.Add(new GridDef { Name = g.GetStr("name"), Note = g.GetStr("note"), A = Pt((JArr)line[0]), B = Pt((JArr)line[1]) });
            }
            return grids;
        }

        /// <summary>
        /// Why arrows are marked "excluded": they are to be leaders of the
        /// notes they start at. That is how they are drawn (ProwPlan.LinkArrows),
        /// and one no note is near stays a line, so it does not count.
        /// </summary>
        private const string PointingLine = "pointing line, to be drawn natively in Revit";

        /// <summary>The reason on a pasted picture nothing took the place of.</summary>
        private const string PastedPicture = "Pasted image";

        private static Element LoadElement(JObj e)
        {
            string why = Py.Truthy(e.Get("excluded")) ? Convert.ToString(e.Get("excluded"), CultureInfo.InvariantCulture) : null;
            if (why != null && why.IndexOf(PointingLine, StringComparison.Ordinal) >= 0) why = null;
            var el = new Element
            {
                Id = e.GetStr("id"), Markup = e.GetStr("markup"), Kind = e.GetStr("kind", ""),
                Category = e.GetStr("category", ""), ViewId = e.GetStr("view"), Comment = e.GetStr("comment"),
                Calibration = DN(e.Get("calibration")), Excluded = why != null,
                Replaced = why != null && !why.StartsWith(PastedPicture, StringComparison.Ordinal),
                DefaultExport = e.Get("default_export") == null || e.GetBool("default_export"),
                ViewTitle = e.GetBool("view_title"), Mark = e.GetStr("mark"), PartId = e.GetStr("part"),
            };
            foreach (JObj t in Arr(e, "texts"))
            {
                el.Texts.Add(new TextLine
                {
                    Layer = t.GetStr("layer"), Type = t.GetStr("type"), Text = t.GetStr("text", ""),
                    Baseline = Pt(t.GetArr("baseline_mm")), CapTopLeft = Pt(t.GetArr("cap_top_left_mm")),
                    RotationDeg = D(t.Get("rotation_deg")), WidthMm = D(t.Get("width_mm")), Centred = t.GetBool("centred"),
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
            foreach (JObj a in Arr(e, "arcs"))
            {
                el.Arcs.Add(new Arc
                {
                    Layer = a.GetStr("layer"), Style = a.GetStr("style"), Centre = Pt(a.GetArr("centre")),
                    Radius = D(a.Get("radius_mm")), FromDeg = D(a.Get("from_deg")), ToDeg = D(a.Get("to_deg")),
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
            foreach (JObj n in Arr(e, "notes")) el.Notes.Add(LoadNote(n));
            JArr frame = e.Get("text_frame_mm") as JArr;
            if (frame != null && frame.Count > 0) el.TextFrame = Pts(frame);
            JArr img = e.Get("image_rect_mm") as JArr;
            if (img != null && img.Count == 4) el.Image = new Box(D(img[0]), D(img[1]), D(img[2]), D(img[3]));
            return el;
        }

        private static Note LoadNote(JObj n)
        {
            var note = new Note
            {
                At = Pt(n.GetArr("at_mm")), WidthMm = D(n.Get("width_mm")), RoomMm = D(n.Get("room_mm")),
                Centred = n.GetStr("align") == "centre", Type = n.GetStr("type"), OwnType = n.GetBool("own_type"),
            };
            foreach (JObj p in Arr(n, "paragraphs"))
            {
                string list = p.GetStr("list");
                var para = new ProwPlan.Para
                {
                    Text = p.GetStr("text", "").Replace('\n', '\v'), Level = p.GetInt("level"), Number = p.GetInt("number"),
                    Kind = list == "1" ? ProwPlan.ListKind.Numbers : list == "a" ? ProwPlan.ListKind.LowerLetters : ProwPlan.ListKind.None,
                    Bold = p.GetBool("bold"), Underline = p.GetBool("underline"), Italic = p.GetBool("italic"),
                };
                para.Scripts = Scripts(p, para.Text.Length);
                note.Paras.Add(para);
            }
            return note;
        }

        /// <summary>
        /// A paragraph's letters set low ("sub") and high ("sup"), each
        /// [where they start in its text, how many]; null where it has
        /// none. One that does not lie in the text is not taken.
        /// </summary>
        private static List<ProwPlan.Script> Scripts(JObj p, int length)
        {
            List<ProwPlan.Script> res = null;
            foreach (string key in new[] { "sub", "sup" })
            {
                foreach (object o in Arr(p, key))
                {
                    JArr a = o as JArr;
                    if (a == null || a.Count != 2) continue;
                    double start = D(a[0]), count = D(a[1]);
                    if (start < 0 || count < 1 || start + count > length || start != Math.Floor(start) || count != Math.Floor(count)) continue;
                    (res = res ?? new List<ProwPlan.Script>()).Add(new ProwPlan.Script { Start = (int)start, Length = (int)count, High = key == "sup" });
                }
            }
            return res;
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
