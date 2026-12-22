using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - what to draw for each markup, still on paper: the
    /// engineer's rules from the hand-over (text lands where it sits; no
    /// pointing lines - text gets native leaders, standalone arrows become
    /// leaders of the text they start at; hatches are filled regions;
    /// sketch and snapshot content only when asked for) and the owner's
    /// (no tags; dimensions only on annotation, never on the model;
    /// standard line styles, one black Arial text type per size, any
    /// standard filled region type; a drafting view gets every line AK
    /// shows, the bridge included - Options.Drafting).
    /// </summary>
    public static class ProwPlan
    {
        // ---------------------------------------------------------------- options

        public sealed class Options
        {
            /// <summary>
            /// Bridge and ground sketched to scale (layer MK-SKETCH), off by
            /// default: the drawing they stand for comes from the model. It
            /// speaks for the views of the model and for the sheet; a drafting
            /// view draws them whatever it says (Drafting).
            /// </summary>
            public bool Sketch;
            /// <summary>Content copied from other drawings (MK-SNAPSHOT) that nothing was drawn again from, off by default: as Sketch.</summary>
            public bool Snapshots;
            /// <summary>
            /// Drawn in a drafting view. Nothing but AK's drawing shows the
            /// bridge there, so every line AK shows is drawn: the bridge and
            /// ground sketched to scale and what was copied from other
            /// drawings too, whatever Sketch and Snapshots say. Without them
            /// such a view is dimensions and notes around nothing.
            /// </summary>
            public bool Drafting;
            /// <summary>The view titles written on the markups; the viewport shows its own title.</summary>
            public bool Titles;
            /// <summary>
            /// The grid bubbles and section marks AK drew (Prow.Element.Mark). On
            /// by default: a drafting view has nothing else to show them. Off in a
            /// view of the model, which shows the model's own.
            /// </summary>
            public bool Marks = true;
            /// <summary>
            /// What was ticked off in the PRoW Bridge window, by hand: markups by
            /// their id ("S-0031/23") and whole views by theirs ("S-0031-V3"). Null: nothing.
            /// </summary>
            public ICollection<string> Out;
            /// <summary>
            /// Markups ticked back on by hand: drawn whatever the options above
            /// say of their kind, so long as there is something to draw. Null: none.
            /// </summary>
            public ICollection<string> In;

            /// <summary>
            /// The fields of the title block written on the PDF (Prow.Zone.TitleBlock):
            /// on, as they always were, they are drawn where they are chosen;
            /// off - the PRoW Bridge window - they stay out unless ticked on
            /// by hand, because the sheet's parameters say them.
            /// </summary>
            public bool TitleBlock = true;

            /// <summary>The same options for a place of another kind.</summary>
            public Options At(Place place)
            {
                return new Options
                {
                    Sketch = Sketch, Snapshots = Snapshots, Titles = Titles, TitleBlock = TitleBlock, Out = Out, In = In,
                    Marks = place != Place.Model, Drafting = place == Place.Drafting,
                };
            }
        }

        /// <summary>Where markups are drawn, as far as the rule tells one place from another.</summary>
        public enum Place
        {
            /// <summary>On the sheet itself: AK's marks are drawn; sketches and copied content where their kind is switched on.</summary>
            Sheet = 0,
            /// <summary>In a drafting view: everything AK shows, because nothing else shows any of it there.</summary>
            Drafting = 1,
            /// <summary>
            /// In a view of the model, which shows the bridge, its grids and its
            /// section marks itself: AK's marks stay out, sketches and copied
            /// content are drawn where their kind is switched on.
            /// </summary>
            Model = 2,
        }

        /// <summary>
        /// The options of a sheet's places and the note each arrow is the
        /// leader of there (NotesOfArrows), each worked out when it is first
        /// asked for: what the window's count and a build both go by.
        /// </summary>
        public sealed class Places
        {
            private readonly Prow.SheetDef _sheet;
            private readonly Options _o;
            private readonly Options[] _options = new Options[3];
            private readonly Dictionary<Prow.Element, Prow.Element>[] _notes = new Dictionary<Prow.Element, Prow.Element>[3];

            public Places(Prow.SheetDef sheet, Options o)
            {
                _sheet = sheet;
                _o = o ?? new Options();
            }

            public Options Options(Place place)
            {
                return _options[(int)place] ?? (_options[(int)place] = _o.At(place));
            }

            public Dictionary<Prow.Element, Prow.Element> Notes(Place place)
            {
                return _notes[(int)place] ?? (_notes[(int)place] = NotesOfArrows(_sheet, Options(place)));
            }

            /// <summary>What a build does with a markup that goes in a place of this kind; for a leader, the note it is drawn with.</summary>
            public Fate FateOf(Prow.Element e, Place place, out Prow.Element note)
            {
                return ProwPlan.FateOf(e, Options(place), Notes(place), out note);
            }
        }

        /// <summary>Whether a markup, or the view it is in, was ticked off by hand.</summary>
        public static bool TakenOut(Prow.Element e, Options o)
        {
            if (o == null || o.Out == null) return false;
            return o.Out.Contains(e.Id) || (e.ViewId != null && o.Out.Contains(e.ViewId)) ||
                   (e.PartId != null && o.Out.Contains(e.PartId));
        }

        /// <summary>What a build does with one markup.</summary>
        public enum Fate
        {
            /// <summary>Never drawn: a pasted picture, or something a redrawn detail (or the bridge from the model) replaced.</summary>
            Nothing,
            /// <summary>Not drawn with these options: ticked off, of a kind that is switched off, or a mark the model has its own of.</summary>
            Out,
            /// <summary>Drawn.</summary>
            Draw,
            /// <summary>An arrow that is the leader of a note: drawn with that note, where the note is drawn.</summary>
            Leader,
        }

        /// <summary>The note each arrow is the leader of, for the arrows that are one (LinkArrows).</summary>
        public static Dictionary<Prow.Element, Prow.Element> NotesOfArrows(Prow.SheetDef sheet, Options o)
        {
            var res = new Dictionary<Prow.Element, Prow.Element>();
            foreach (ArrowLink l in LinkArrows(sheet, o))
                if (l.Text != null) res[l.Arrow] = l.Text;
            return res;
        }

        /// <summary>
        /// What a build with these options does with an element - the one
        /// rule the drawing (ProwRevit.Drawer.DrawSheet) and the counting
        /// (ProwStatus) both go by. <paramref name="noteOf"/> is NotesOfArrows
        /// for the same sheet and options.
        /// </summary>
        public static Fate FateOf(Prow.Element e, Options o, IDictionary<Prow.Element, Prow.Element> noteOf, out Prow.Element note)
        {
            note = null;
            if (e.Category == "image" || e.Excluded) return Fate.Nothing;
            if (e.Category == "arrow")
            {
                if (noteOf != null && noteOf.TryGetValue(e, out note)) return Fate.Leader;
                if (TakenOut(e, o)) return Fate.Out;
                if (e.Mark != null && !o.Marks && !(o.In != null && o.In.Contains(e.Id))) return Fate.Out;
                return Fate.Draw;           // an arrow with no note near it: drawn as the lines it is
            }
            return Wanted(e, o) ? Fate.Draw : Fate.Out;
        }

        /// <summary>Whether an element is drawn at all with these options.</summary>
        public static bool Wanted(Prow.Element e, Options o)
        {
            if (e.Excluded || e.Category == "image" || e.Category == "arrow") return false;
            if (TakenOut(e, o)) return false;
            if (o.In != null && o.In.Contains(e.Id)) return true;
            if (e.Mark != null && !o.Marks) return false;
            if (!o.TitleBlock && Prow.ZoneOf(e) == Prow.Zone.TitleBlock) return false;
            if (e.ViewTitle && !o.Titles) return false;
            if (e.DefaultExport) return true;
            if (e.Category == "sketch") return o.Sketch || o.Drafting;
            if (e.Category == "snapshot") return o.Snapshots || o.Drafting;
            return false;
        }

        // ---------------------------------------------------------------- ops

        public enum LineKind { Thin, Medium, Wide, Hidden, Centre }

        public sealed class LeaderOp
        {
            public P Tip;
            /// <summary>Where the leader bends, or null for a straight one.</summary>
            public P? Elbow;
            /// <summary>Off the left of the note, else the right.</summary>
            public bool Left;
        }

        public sealed class TextOp
        {
            /// <summary>
            /// Text is what the note is made with: its lines, "\r" between
            /// them - or, for a list, its paragraphs (Paras) with "\r" between
            /// them and "\v" between the lines of an item. Plain is the lines
            /// as the markup writes them, for where Revit will not take the list.
            /// </summary>
            public string Key, Text, Plain;
            /// <summary>
            /// The note's paragraphs where it holds a list (ListParagraphs),
            /// has words underlined, or the data gives them (Prow.Note); null
            /// where it is lines alone.
            /// </summary>
            public List<Para> Paras;
            /// <summary>Top of the capitals at the start of the first line, or at its middle where the note is centred.</summary>
            public P CapTopLeft;
            public bool Centred;
            /// <summary>Where the text wraps; 0 for lines as long as they are.</summary>
            public double WidthMm;
            /// <summary>How far down from the top of the capitals it may reach; 0 where nothing is under it.</summary>
            public double RoomMm;
            public double RotationDeg, CapHeightMm, WidthFactor = 1.0;
            public bool Bold, Framed, Opaque;
            /// <summary>
            /// The note takes the text type of its own size (Type) even
            /// where one type is chosen for all notes (Prow.Note.OwnType).
            /// </summary>
            public bool OwnType;
            /// <summary>Distance between baselines where the note has more than one line.</summary>
            public double LineSpacingMm;
            public Prow.Box Box;
            public List<LeaderOp> Leaders = new List<LeaderOp>();
            public TextType Type { get { return TextType.For(CapHeightMm, Bold, WidthFactor, Framed, Opaque); } }
            public bool IsList { get { return Paras != null && Paras.Any(p => p.Kind != ListKind.None); } }
        }

        /// <summary>Revit's list types (ListType): how a paragraph of a note is listed.</summary>
        public enum ListKind { None, Bullet, Numbers, LowerLetters, UpperLetters }

        /// <summary>A paragraph of a list note.</summary>
        public sealed class Para
        {
            /// <summary>Its lines, "\v" between them (a line break that does not end the item); without the marker.</summary>
            public string Text;
            public ListKind Kind;
            /// <summary>Tab stops it is indented by: 0 for the items of the list, 1 for their sub-points ...</summary>
            public int Level;
            /// <summary>The number its marker gives (1 for "1." and for "a)"); 0 for a bullet or none.</summary>
            public int Number;
            public bool Bold, Underline, Italic;
            /// <summary>Its letters set low or high, where the data gives them (Prow.Note); else null.</summary>
            public List<Script> Scripts;
            /// <summary>An empty line between paragraphs.</summary>
            public bool Blank { get { return Kind == ListKind.None && string.IsNullOrWhiteSpace(Text); } }
        }

        /// <summary>
        /// Letters of a paragraph set low (a subscript) or high (a
        /// superscript): where they start in its text, and how many.
        /// </summary>
        public sealed class Script
        {
            public int Start, Length;
            public bool High;
        }

        /// <summary>A list item's marker at the start of a line.</summary>
        public sealed class Marker
        {
            public ListKind Kind;
            public int Number;
            /// <summary>Characters before the marker (spaces), and before the item's own text.</summary>
            public int Lead, TextStart;
            /// <summary>The item's own text.</summary>
            public string Text;
        }

        public sealed class CurveOp
        {
            public string Key;
            public List<P> Points = new List<P>();
            public bool Closed, Smooth;
            public LineKind Kind;
        }

        public sealed class EllipseOp
        {
            public string Key;
            public P Centre;
            public double Rx, Ry;
            public LineKind Kind;
        }

        public sealed class ArcOp
        {
            public string Key;
            public Prow.Arc Arc;
            public LineKind Kind;
        }

        public sealed class RegionOp
        {
            public string Key;
            public List<List<P>> Loops = new List<List<P>>();
            /// <summary>A white masking region (it hides what is behind it).</summary>
            public bool Mask;
            /// <summary>A small solid fill (dot, bullet): a solid region type where the model has one.</summary>
            public bool Solid;
            /// <summary>What a hatched or coloured region is filled with: the id of its Prow.RegionType; null on masks and small fills.</summary>
            public string Type;
            /// <summary>The line its outline is drawn with; null for none (masks and fills have none).</summary>
            public LineKind? Boundary;
        }

        public sealed class DimOp
        {
            public string Key, Text;
            /// <summary>The two measured points.</summary>
            public P P1, P2;
            /// <summary>Along the extension lines, from the measured points towards the dimension line.</summary>
            public P Witness;
            /// <summary>How far the dimension line is from P1 along Witness.</summary>
            public double Offset;
            public double? Calibration;
            /// <summary>Measured on paper, perpendicular to the extension lines.</summary>
            public double PaperLength
            {
                get { return Math.Abs((P2 - P1).Dot(Witness.Perp)); }
            }
        }

        /// <summary>Everything one element draws, in the order to draw it.</summary>
        public sealed class ElementPlan
        {
            public Prow.Element Element;
            public List<RegionOp> Masks = new List<RegionOp>();
            public List<RegionOp> Regions = new List<RegionOp>();
            public List<CurveOp> Curves = new List<CurveOp>();
            public List<EllipseOp> Ellipses = new List<EllipseOp>();
            public List<ArcOp> Arcs = new List<ArcOp>();
            public List<TextOp> Texts = new List<TextOp>();
            public List<DimOp> Dims = new List<DimOp>();
            public int Count
            {
                get { return Masks.Count + Regions.Count + Curves.Count + Ellipses.Count + Arcs.Count + Texts.Count + Dims.Count; }
            }
        }

        // ---------------------------------------------------------------- text types

        /// <summary>
        /// One Revit text type per markup text size: black Arial, the height
        /// of the capitals on paper (to 0.1 mm), bold where the markup is,
        /// the markup's width factor (to 0.05), and a border or an opaque
        /// background where the markup's text box has them.
        /// </summary>
        public struct TextType : IEquatable<TextType>
        {
            public double SizeMm, WidthFactor;
            public bool Bold, Framed, Opaque;

            public static TextType For(double capHeightMm, bool bold, double widthFactor, bool framed, bool opaque)
            {
                return new TextType
                {
                    SizeMm = Math.Max(0.5, Math.Round(capHeightMm * 10) / 10),
                    WidthFactor = Math.Max(0.5, Math.Round(widthFactor * 20) / 20),
                    Bold = bold, Framed = framed, Opaque = opaque,
                };
            }

            /// <summary>"PRoW Arial 2.5 mm", "PRoW Arial 1.8 mm Bold x0.80 Framed" ...</summary>
            public string Name
            {
                get
                {
                    string s = "PRoW Arial " + SizeMm.ToString("0.0", CultureInfo.InvariantCulture) + " mm";
                    if (Bold) s += " Bold";
                    if (Math.Abs(WidthFactor - 1.0) > 1e-9) s += " x" + WidthFactor.ToString("0.00", CultureInfo.InvariantCulture);
                    if (Framed) s += " Framed";
                    if (Opaque) s += " Opaque";
                    return s;
                }
            }

            public bool Equals(TextType o) { return Name == o.Name; }
            public override bool Equals(object o) { return o is TextType && Equals((TextType)o); }
            public override int GetHashCode() { return Name.GetHashCode(); }
        }

        // ---------------------------------------------------------------- line kinds

        /// <summary>
        /// The standard line style a markup line style becomes: Hidden or
        /// Centre where it is dashed (a pattern of two dash lengths is a
        /// chain line), else Thin, Medium or Wide by its weight.
        /// </summary>
        public static LineKind KindOf(Prow.LineStyle s)
        {
            if (s == null) return LineKind.Thin;
            if (s.Dash != null && s.Dash.Length >= 2)
            {
                double[] dashes = s.Dash.Where((v, i) => i % 2 == 0).ToArray();
                bool chain = dashes.Length >= 2 && dashes.Max() > 1.8 * dashes.Min();
                return chain ? LineKind.Centre : LineKind.Hidden;
            }
            if (s.WeightMm <= 0.2) return LineKind.Thin;
            if (s.WeightMm <= 0.4) return LineKind.Medium;
            return LineKind.Wide;
        }

        // ---------------------------------------------------------------- arrows

        /// <summary>A standalone arrow and the text it becomes a leader of.</summary>
        public sealed class ArrowLink
        {
            public Prow.Element Arrow;
            public P Tail, Tip;
            public P? Elbow;
            /// <summary>The text element it starts at, or null when no text is near enough.</summary>
            public Prow.Element Text;
            public double Distance;
        }

        /// <summary>How far an arrow's tail may be from a text and still be that text's leader (mm on paper).</summary>
        public const double ARROW_REACH_MM = 25.0;

        /// <summary>Tail and tip of an arrow markup: its shaft, with the tip at the head's point.</summary>
        public static bool ArrowEnds(Prow.Element a, out P tail, out P tip, out P? elbow)
        {
            tail = tip = new P(0, 0);
            elbow = null;
            Prow.Polyline shaft = a.Lines.Where(l => !l.Closed && l.Points.Count >= 2)
                                         .OrderByDescending(l => PathLength(l.Points)).FirstOrDefault();
            if (shaft == null) return false;
            var others = a.Lines.Where(l => l != shaft).SelectMany(l => l.Points)
                          .Concat(a.Fills.SelectMany(f => f.Loops.SelectMany(x => x))).ToList();
            P s0 = shaft.Points[0], s1 = shaft.Points[shaft.Points.Count - 1];
            bool tipAtEnd = true;
            if (others.Count > 0)
            {
                P c = Centroid(others);
                tipAtEnd = s1.DistanceTo(c) <= s0.DistanceTo(c);
            }
            tail = tipAtEnd ? s0 : s1;
            tip = tipAtEnd ? s1 : s0;
            // the head's point: of the head's corners, the one farthest from the tail
            Prow.Polyline head = a.Lines.FirstOrDefault(l => l.Closed && l.Points.Count >= 3);
            if (head != null)
            {
                P from = tail;
                P far = head.Points.OrderByDescending(p => p.DistanceTo(from)).First();
                if (far.DistanceTo(from) > tip.DistanceTo(from)) tip = far;
            }
            if (shaft.Points.Count >= 3)
                elbow = tipAtEnd ? shaft.Points[shaft.Points.Count - 2] : shaft.Points[1];
            return tail.DistanceTo(tip) > 1e-6;
        }

        /// <summary>
        /// The standalone arrows of a sheet, each with the text whose box its
        /// tail is nearest (within ARROW_REACH_MM, in the same view where both
        /// have one). Only texts that will be drawn with these options count,
        /// and an arrow that something else took the place of is left out.
        /// </summary>
        public static List<ArrowLink> LinkArrows(Prow.SheetDef sheet, Options o)
        {
            var texts = sheet.Elements.Where(e => e.Texts.Count > 0 && e.Category != "dim" && Wanted(e, o))
                             .Select(e => new { E = e, Box = TextBox(e) }).ToList();
            var res = new List<ArrowLink>();
            foreach (Prow.Element a in sheet.Elements.Where(e => e.Category == "arrow" && !e.Excluded))
            {
                P tail, tip;
                P? elbow;
                if (!ArrowEnds(a, out tail, out tip, out elbow)) continue;
                var link = new ArrowLink { Arrow = a, Tail = tail, Tip = tip, Elbow = elbow, Distance = double.MaxValue };
                foreach (var t in texts)
                {
                    if (a.ViewId != null && t.E.ViewId != null && a.ViewId != t.E.ViewId) continue;
                    double d = t.Box.Distance(tail);
                    if (d < link.Distance) { link.Distance = d; link.Text = t.E; }
                }
                if (link.Distance > ARROW_REACH_MM) link.Text = null;
                res.Add(link);
            }
            return res;
        }

        /// <summary>The box of an element's text (its frame where it has one).</summary>
        public static Prow.Box TextBox(Prow.Element e)
        {
            var pts = e.Texts.SelectMany(t => t.Corners()).ToList();
            if (e.TextFrame != null) pts.AddRange(e.TextFrame);
            return Prow.Box.Around(pts);
        }

        // ---------------------------------------------------------------- text notes

        /// <summary>
        /// The text lines of an element gathered into notes: lines run
        /// together where they start at the same place along the text and
        /// follow on at an ordinary line spacing; anything else (centred
        /// titles, scattered labels) stays a note of its own, so each line
        /// lands where it sits. Lines the data marks as centred run together
        /// where their middles are in line. In a list (ListParagraphs) a line
        /// may also start further in - a sub-point, or an item's next line
        /// under its text.
        /// </summary>
        public static List<List<Prow.TextLine>> GroupLines(IList<Prow.TextLine> lines, Prow.Styles styles)
        {
            return NotesOf(lines, styles).Select(n => n.Key).ToList();
        }

        /// <summary>The notes of GroupLines, each with its list paragraphs (null where it holds no list).</summary>
        private static List<KeyValuePair<List<Prow.TextLine>, List<Para>>> NotesOf(IList<Prow.TextLine> lines, Prow.Styles styles)
        {
            var res = new List<KeyValuePair<List<Prow.TextLine>, List<Para>>>();
            foreach (List<Prow.TextLine> g in Group(lines, styles, true))
            {
                List<Para> paras = ListParagraphs(g, styles);
                if (paras == null && g.Count > 1 && Staggered(g))
                {
                    // lines further in only belong together as a list Revit can write; as
                    // the markup writes them otherwise, numbers and all
                    foreach (List<Prow.TextLine> piece in Group(g, styles, false))
                        res.Add(new KeyValuePair<List<Prow.TextLine>, List<Para>>(piece, null));
                    continue;
                }
                res.Add(new KeyValuePair<List<Prow.TextLine>, List<Para>>(g, paras));
            }
            return res;
        }

        private static List<List<Prow.TextLine>> Group(IList<Prow.TextLine> lines, Prow.Styles styles, bool lists)
        {
            var groups = new List<List<Prow.TextLine>>();
            List<Prow.TextLine> cur = null;
            foreach (Prow.TextLine t in lines)
            {
                if (string.IsNullOrEmpty(t.Text) || t.Text.Trim().Length == 0) continue;
                if (cur != null && Continues(cur, t, styles, lists))
                {
                    cur.Add(t);
                    continue;
                }
                cur = new List<Prow.TextLine> { t };
                groups.Add(cur);
            }
            return groups;
        }

        /// <summary>Whether the lines do not all start at the same place along the text (centred ones never do).</summary>
        private static bool Staggered(List<Prow.TextLine> g)
        {
            return !g[0].Centred && g.Any(t => Math.Abs((t.Baseline - g[0].Baseline).Dot(g[0].Dir)) > 0.8);
        }

        /// <summary>Where a line sits along the text: its start, or its middle where it is centred.</summary>
        private static P Seat(Prow.TextLine t)
        {
            return t.Centred ? t.Baseline + t.Dir * (t.WidthMm / 2) : t.Baseline;
        }

        private static bool Continues(List<Prow.TextLine> group, Prow.TextLine t, Prow.Styles styles, bool lists)
        {
            Prow.TextLine first = group[0], prev = group[group.Count - 1];
            if (first.Centred != t.Centred) return false;
            if (Math.Abs(Angle(first.RotationDeg - t.RotationDeg)) > 0.5) return false;
            double h0 = Cap(first, styles), h1 = Cap(t, styles);
            if (h0 <= 0 || Math.Abs(h0 - h1) > 0.12 * h0) return false;
            P along = first.Dir, up = first.Up;
            double inset = (Seat(t) - Seat(first)).Dot(along);
            if (Math.Abs(inset) > 0.8)
            {
                // in a list a line may start further in than the first: a
                // sub-point, or the next line of an item, under its text
                if (!lists || t.Centred || inset < -0.8 || inset > 6 * h0 || !group.Any(g => MarkerOf(g.Text) != null)) return false;
            }
            double down = (prev.Baseline - t.Baseline).Dot(up);
            if (down < 0.9 * h0 || down > 3.0 * h0) return false;
            if (group.Count >= 2)
            {
                double step = (group[0].Baseline - group[1].Baseline).Dot(up);
                if (Math.Abs(down - step) > 0.25 * h0) return false;
            }
            return true;
        }

        private static double Cap(Prow.TextLine t, Prow.Styles styles)
        {
            Prow.TextStyle s;
            if (t.Type != null && styles.Texts.TryGetValue(t.Type, out s) && s.CapHeightMm > 0) return s.CapHeightMm;
            return (t.CapTopLeft - t.Baseline).Length;
        }

        private static double Angle(double deg)
        {
            double a = deg % 360.0;
            if (a > 180) a -= 360;
            if (a < -180) a += 360;
            return a;
        }

        // ---------------------------------------------------------------- lists

        // "1." "1)" "(1)", "a." "a)" "(a)", "A)" "(A)", and the dashes and
        // bullets a list is written with - followed by a space and the item.
        // Not "a1)" or "ii.", which Revit's lists cannot write, nor "*",
        // which marks a footnote as often as an item.
        private static readonly Regex MarkerRx = new Regex(
            @"^(?<lead>\s*)(?:(?<num>\d{1,3})[.)]|\((?<num>\d{1,3})\)|(?<low>[a-z])[.)]|\((?<low>[a-z])\)|(?<up>[A-Z])\)|\((?<up>[A-Z])\)|(?<bul>[-\u2013\u2022\u00B7\u25AA\u25CF\u25CB\u25E6]))(?<gap>\s+)(?<text>\S.*)$");

        /// <summary>The list marker a line starts with ("1.", "a)", "-" ...); null where it starts with none.</summary>
        public static Marker MarkerOf(string line)
        {
            Match m = MarkerRx.Match(line ?? "");
            if (!m.Success) return null;
            var res = new Marker
            {
                Lead = m.Groups["lead"].Length, TextStart = m.Groups["text"].Index,
                Text = m.Groups["text"].Value.TrimEnd(),
            };
            if (m.Groups["num"].Success)
            {
                res.Kind = ListKind.Numbers;
                res.Number = int.Parse(m.Groups["num"].Value, CultureInfo.InvariantCulture);
                if (res.Number < 1) return null;
            }
            else if (m.Groups["low"].Success)
            {
                res.Kind = ListKind.LowerLetters;
                res.Number = m.Groups["low"].Value[0] - 'a' + 1;
            }
            else if (m.Groups["up"].Success)
            {
                res.Kind = ListKind.UpperLetters;
                res.Number = m.Groups["up"].Value[0] - 'A' + 1;
            }
            else res.Kind = ListKind.Bullet;
            return res;
        }

        /// <summary>
        /// A note's lines as the paragraphs of Revit lists, where it holds a
        /// list. A line that starts with a number, a letter or a bullet
        /// ("1.", "a)", "(b)", "-", "•") is an item, without its marker -
        /// Revit writes its own ("1.", "a.", "•"); one further in than the
        /// list's items is a sub-point (indented a level). An item's next
        /// lines stay in it, with a line break, where they start under its
        /// text or where the line before is full (the text ran on); any other
        /// line is a paragraph of its own, as without a list, indented to the
        /// item whose text it sits under. Null where there is no list, or one
        /// Revit could not number as the markup does (1, 2, 4; a sub-point
        /// list that starts at b).
        /// </summary>
        public static List<Para> ListParagraphs(IList<Prow.TextLine> lines, Prow.Styles styles)
        {
            if (lines == null || lines.Count == 0 || lines[0].Centred) return null;
            List<Marker> marks = lines.Select(l => MarkerOf(l.Text)).ToList();
            if (marks.All(m => m == null)) return null;
            Prow.TextLine first = lines[0];
            P along = first.Dir;
            double h = Cap(first, styles);
            double tol = Math.Max(1.0, 0.6 * h);
            int n = lines.Count;
            // where each line starts along the text, where its marker stands
            // (spaces before it count) and where an item's own text starts
            var x = new double[n];
            var markX = new double[n];
            var textX = new double[n];
            double right = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                x[i] = (lines[i].Baseline - first.Baseline).Dot(along);
                right = Math.Max(right, x[i] + lines[i].WidthMm);
                if (marks[i] == null) continue;
                markX[i] = x[i] + CharsWidth(lines[i], marks[i].Lead);
                textX[i] = x[i] + CharsWidth(lines[i], marks[i].TextStart);
            }
            // a level for each column the markers stand in, from the left
            var columns = new List<double>();
            foreach (double c in Enumerable.Range(0, n).Where(i => marks[i] != null).Select(i => markX[i]).OrderBy(v => v))
                if (columns.Count == 0 || c - columns[columns.Count - 1] > Math.Max(0.8, 0.5 * h)) columns.Add(c);
            Func<double, int> levelOf = c =>
            {
                int lv = 0;
                for (int k = 0; k < columns.Count; k++)
                    if (columns[k] <= c + Math.Max(0.8, 0.5 * h)) lv = k;
                return lv;
            };

            var paras = new List<Para>();
            var levels = new int[n];
            int item = -1;
            for (int i = 0; i < n; i++)
            {
                string text = lines[i].Text.Trim();
                if (marks[i] != null)
                {
                    levels[i] = levelOf(markX[i]);
                    paras.Add(new Para { Kind = marks[i].Kind, Number = marks[i].Number, Level = levels[i], Text = marks[i].Text.Trim() });
                    item = i;
                    continue;
                }
                if (item >= 0)
                {
                    bool hangs = textX[item] - markX[item] > tol;
                    bool under = hangs && Math.Abs(x[i] - textX[item]) <= tol;
                    bool column = Math.Abs(x[i] - x[item]) <= 0.8 || Math.Abs(x[i] - markX[item]) <= 0.8;
                    if (under || (column && RanOn(lines[i - 1], x[i - 1], lines[i], right)))
                    {
                        paras[paras.Count - 1].Text += "\v" + text;
                        continue;
                    }
                }
                // a paragraph of its own: indented to the item whose text it sits under
                int level = 0;
                for (int j = i - 1; j >= 0; j--)
                {
                    if (marks[j] == null || textX[j] - markX[j] <= tol) continue;
                    if (Math.Abs(x[i] - textX[j]) <= tol) { level = levels[j] + 1; break; }
                }
                paras.Add(new Para { Kind = ListKind.None, Level = level, Text = text });
                item = -1;
            }
            return Numbered(paras) ? paras : null;
        }

        /// <summary>The paragraphs of a list note as Revit makes the note: "\r" between paragraphs.</summary>
        public static string ListText(IEnumerable<Para> paras)
        {
            return string.Join("\r", paras.Select(p => p.Text));
        }

        /// <summary>
        /// Whether a note's paragraphs ask nothing of Revit but their
        /// text: no list and no step in, nothing bold, underlined or
        /// italic, no letters set low or high. Such a note is done once
        /// it is made.
        /// </summary>
        public static bool PlainParagraphs(IEnumerable<Para> paras)
        {
            return paras.All(p => p.Kind == ListKind.None && p.Level == 0 && !p.Bold && !p.Underline && !p.Italic &&
                                  (p.Scripts == null || p.Scripts.Count == 0));
        }

        /// <summary>The same with the items' numbers and letters typed in, for where Revit will not take the list.</summary>
        public static string PlainText(IEnumerable<Para> paras)
        {
            return string.Join("\r", paras.Select(p => MarkerText(p) + p.Text.Replace('\v', '\r')));
        }

        /// <summary>What Revit writes in front of an item ("2. ", "b. "), or "".</summary>
        private static string MarkerText(Para p)
        {
            switch (p.Kind)
            {
                case ListKind.Bullet: return "\u2022 ";
                case ListKind.Numbers: return p.Number.ToString(CultureInfo.InvariantCulture) + ". ";
                case ListKind.LowerLetters: return (char)('a' + p.Number - 1) + ". ";
                case ListKind.UpperLetters: return (char)('A' + p.Number - 1) + ". ";
                default: return "";
            }
        }

        /// <summary>
        /// How much taller a note is than its place (mm); 0 where it fits or
        /// nothing is under it. The height is the whole note's, as Revit
        /// gives it: what lies over the first line's capitals and under the
        /// last line's feet, some 0.6 of a capital, does not have to fit.
        /// </summary>
        public static double TooTall(TextOp op, double heightMm, double capMm)
        {
            if (op.RoomMm <= 0) return 0;
            double over = heightMm - 0.6 * capMm - op.RoomMm;
            return over > 0.2 ? over : 0;
        }

        /// <summary>
        /// For each paragraph, the number its list is to start at where it
        /// starts a list of the first level at another number than 1 ("5."
        /// after a paragraph that broke the list; "b." in a note of its own);
        /// 0 elsewhere - Revit counts on by itself.
        /// </summary>
        public static int[] ListStarts(IList<Para> paras)
        {
            var res = new int[paras == null ? 0 : paras.Count];
            bool running = false;
            for (int i = 0; i < res.Length; i++)
            {
                Para p = paras[i];
                if (p.Kind == ListKind.None)
                {
                    running = false;
                    continue;
                }
                if (p.Level > 0) continue;
                if (!running && p.Kind != ListKind.Bullet && p.Number != 1) res[i] = p.Number;
                running = true;
            }
            return res;
        }

        /// <summary>
        /// Whether Revit numbers the paragraphs as their markers do. Revit
        /// counts on through the items of a level that follow each other (a
        /// sub-list between them does not stop it), and starts again after a
        /// paragraph that is no item; a list of the first level can be
        /// started at any number, a sub-list only at 1. The items of a list
        /// share one kind.
        /// </summary>
        private static bool Numbered(List<Para> paras)
        {
            var runs = new Dictionary<int, Para>();
            foreach (Para p in paras)
            {
                if (p.Kind == ListKind.None)
                {
                    runs.Clear();
                    continue;
                }
                foreach (int deeper in runs.Keys.Where(k => k > p.Level).ToList()) runs.Remove(deeper);
                Para last;
                bool ordered = p.Kind != ListKind.Bullet;
                if (runs.TryGetValue(p.Level, out last))
                {
                    if (last.Kind != p.Kind) return false;
                    if (ordered && p.Number != last.Number + 1) return false;
                }
                else if (ordered && p.Level > 0 && p.Number != 1) return false;
                runs[p.Level] = p;
            }
            return true;
        }

        /// <summary>Whether a line ran on into the next: the next one's first word would not have fitted after it.</summary>
        private static bool RanOn(Prow.TextLine prev, double prevX, Prow.TextLine next, double right)
        {
            string t = next.Text.Trim();
            int sp = t.IndexOf(' ');
            string word = sp > 0 ? t.Substring(0, sp) : t;
            double ch = next.WidthMm / Math.Max(1, next.Text.Length);
            return prevX + prev.WidthMm + ch * (word.Length + 1) > right - 0.25 * ch;
        }

        /// <summary>Roughly how wide the first characters of a line are (a share of its width).</summary>
        private static double CharsWidth(Prow.TextLine t, int chars)
        {
            int len = (t.Text ?? "").Length;
            return len > 0 ? t.WidthMm * Math.Min(chars, len) / len : 0.0;
        }

        // ---------------------------------------------------------------- dimensions

        /// <summary>
        /// A Bluebeam dimension as Revit needs it: the first two lines are
        /// its extension lines, each starting at a measured point; the
        /// dimension line is the open line across them (else where the
        /// extension lines end). Null when the markup is not that shape.
        /// </summary>
        public static DimOp DimensionOf(Prow.Element e)
        {
            if (e.Lines.Count < 2) return null;
            Prow.Polyline a = e.Lines[0], b = e.Lines[1];
            if (a.Closed || b.Closed || a.Points.Count != 2 || b.Points.Count != 2) return null;
            P ea = (a.Points[1] - a.Points[0]).Unit, eb = (b.Points[1] - b.Points[0]).Unit;
            if (ea.Length == 0 || eb.Length == 0 || ea.Dot(eb) < 0.999) return null;
            var dim = new DimOp
            {
                Key = e.Id, P1 = a.Points[0], P2 = b.Points[0], Witness = ea, Calibration = e.Calibration,
                Text = e.Texts.Count > 0 ? e.Texts[0].Text : "",
            };
            if (dim.PaperLength < 0.05) return null;
            // the dimension line: an open line running across the extension lines
            P across = ea.Perp;
            double? offset = null;
            foreach (Prow.Polyline l in e.Lines.Skip(2))
            {
                if (l.Closed || l.Points.Count < 2) continue;
                P d = (l.Points[l.Points.Count - 1] - l.Points[0]).Unit;
                if (Math.Abs(d.Dot(across)) < 0.999) continue;
                offset = (l.Points[0] - dim.P1).Dot(ea);
                break;
            }
            // else the ends of the extension lines (they run on a little past it)
            dim.Offset = offset ?? Math.Min((a.Points[1] - dim.P1).Dot(ea), (b.Points[1] - dim.P2).Dot(ea));
            if (Math.Abs(dim.Offset) < 0.05) dim.Offset = dim.Offset < 0 ? -0.05 : 0.05;
            return dim;
        }

        private static readonly Regex NumberRx = new Regex(@"^\s*([0-9][0-9,]*(?:\.[0-9]+)?)\s*(mm|m)?\s*$",
                                                           RegexOptions.IgnoreCase);

        /// <summary>The value a dimension text gives, in mm ("1,250 mm" -> 1250, "4.5 m" -> 4500); null for "XX", "VARIES".</summary>
        public static double? DimNumber(string text)
        {
            Match m = NumberRx.Match(text ?? "");
            if (!m.Success) return null;
            double v;
            if (!double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return null;
            if (string.Equals(m.Groups[2].Value, "m", StringComparison.OrdinalIgnoreCase)) v *= 1000;
            return v;
        }

        /// <summary>The markup's text as the dimension shows it: without the " mm" Revit does not add.</summary>
        public static string DimText(string text)
        {
            string t = (text ?? "").Trim();
            return Regex.Replace(t, @"\s*mm$", "", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// The text a native dimension must be given in place of the length
        /// Revit measures, or null to let Revit show its own value. Revit
        /// measures the paper length at the view's scale, and that is kept
        /// where it agrees with the markup. Everywhere else the markup's
        /// figure is kept as written - a figure typed by hand, a true
        /// measurement of a sketch drawn at another scale than the view's
        /// (sketches calibrated 1:20 in views titled 1:25), or no number at
        /// all ("XX", "VARIES") - except where the view says its figures are
        /// to be measured at its own scale: there Bluebeam's figures came
        /// from a wrong calibration (S-0011's plan, calibrated 1:10000) and
        /// Revit's are the right ones.
        /// </summary>
        public static string DimOverride(DimOp dim, double viewScale, double? measureScale)
        {
            double? number = DimNumber(dim.Text);
            string text = DimText(dim.Text);
            if (number == null) return text.Length > 0 ? text : null;
            double tol = Math.Max(1.5, 0.006 * Math.Abs(number.Value));
            if (Math.Abs(number.Value - dim.PaperLength * viewScale) <= tol) return null;
            if (MeasuredRight(dim, viewScale, measureScale)) return null;
            return text;
        }

        /// <summary>
        /// The same, once Revit has made the dimension and says what it shows
        /// (<paramref name="shown"/>: its measurement as the project's units
        /// write it, "502" or "502 mm"). A markup's number is kept wherever
        /// the two read differently, however close the measurement is - a
        /// sketch's "500" that measures 501.8 still reads 500 - except where
        /// the view's figures are Revit's to give (S-0011's plan). Without
        /// what Revit shows, as the overload above.
        /// </summary>
        public static string DimOverride(DimOp dim, double viewScale, double? measureScale, string shown)
        {
            double? number = DimNumber(dim.Text);
            if (number == null || string.IsNullOrWhiteSpace(shown)) return DimOverride(dim, viewScale, measureScale);
            if (MeasuredRight(dim, viewScale, measureScale)) return null;
            double? revit = DimNumber(shown);
            if (revit != null && Math.Abs(revit.Value - number.Value) < 1e-6) return null;
            return DimText(dim.Text);
        }

        /// <summary>Whether the view says its figures are measured at its own scale, Bluebeam's calibration being wrong.</summary>
        private static bool MeasuredRight(DimOp dim, double viewScale, double? measureScale)
        {
            return dim.Calibration != null && measureScale != null && Math.Abs(measureScale.Value - viewScale) < 1e-9;
        }

        // ---------------------------------------------------------------- an element

        /// <summary>
        /// What an element draws. Arrow leaders come from LinkArrows (keyed
        /// by the text element's id). Dimensions become native dimensions
        /// (their lines, arrowheads and figure are Revit's) - or, with
        /// <paramref name="dimAsDrawn"/>, the lines and figure the markup
        /// draws, for where Revit cannot show the markup's figure; a text
        /// box's frame and white background become the note's border and
        /// opaque background; callout leaders become native leaders; a line
        /// under words that is as long as they are becomes their underline.
        /// Where the data says what notes an element's text makes up, those
        /// are it.
        /// </summary>
        public static ElementPlan Build(Prow.Element e, Prow.Styles styles, IList<ArrowLink> arrows = null,
                                        bool dimAsDrawn = false)
        {
            var plan = new ElementPlan { Element = e };
            if (e.Category == "dim" && !dimAsDrawn)
            {
                DimOp dim = DimensionOf(e);
                if (dim != null)
                {
                    plan.Dims.Add(dim);
                    return plan;
                }
            }
            Prow.Box? frame = e.TextFrame != null ? Prow.Box.Around(e.TextFrame) : (Prow.Box?)null;
            bool hasText = e.Texts.Any(t => !string.IsNullOrEmpty(t.Text) && t.Text.Trim().Length > 0);
            bool framed = false, opaque = false;
            HashSet<object> rules;                      // the lines that are the underline of words
            HashSet<Prow.TextLine> underlined = Underlined(e, styles, out rules);

            // masks: the text box's own background becomes an opaque note
            foreach (Prow.Fill m in e.Masks)
            {
                if (hasText && frame.HasValue && SameBox(Prow.Box.Around(m.Loops.SelectMany(x => x)), frame.Value, 0.6))
                {
                    opaque = true;
                    continue;
                }
                plan.Masks.Add(new RegionOp { Key = e.Id, Loops = m.Loops, Mask = true });
            }
            foreach (Prow.Region r in e.Regions)
            {
                Prow.LineStyle bs = null;
                if (r.BoundaryStyle != null) styles.Lines.TryGetValue(r.BoundaryStyle, out bs);
                plan.Regions.Add(new RegionOp
                {
                    Key = e.Id, Loops = r.Loops, Boundary = r.BoundaryStyle != null ? KindOf(bs) : (LineKind?)null, Type = r.Type,
                });
            }

            // fills: arrowheads of leaders and arrows are Revit's own
            var heads = new List<List<P>>();
            foreach (Prow.Fill f in e.Fills)
            {
                if (rules.Contains(f)) continue;
                bool head = e.Leaders.Count > 0 && f.Loops.Count == 1 && f.Loops[0].Count <= 4 &&
                            e.Leaders.Any(l => f.Loops[0].Any(p => p.DistanceTo(l.Tip) < 0.75));
                if (head)
                {
                    heads.Add(f.Loops[0]);
                    continue;
                }
                plan.Regions.Add(new RegionOp { Key = e.Id, Loops = f.Loops, Solid = true });
            }
            foreach (Prow.Polyline l in e.Lines)
            {
                if (l.Points.Count < 2 || rules.Contains(l)) continue;
                if (hasText && frame.HasValue && l.Closed && SameBox(Prow.Box.Around(l.Points), frame.Value, 0.6))
                {
                    framed = true;
                    continue;
                }
                if (l.Closed && heads.Any(h => SameLoop(h, l.Points))) continue;
                Prow.LineStyle st;
                styles.Lines.TryGetValue(l.Style ?? "", out st);
                plan.Curves.Add(new CurveOp { Key = e.Id, Points = l.Points, Closed = l.Closed, Smooth = l.Smooth, Kind = KindOf(st) });
            }
            foreach (Prow.Ellipse c in e.Ellipses)
            {
                Prow.LineStyle st;
                styles.Lines.TryGetValue(c.Style ?? "", out st);
                plan.Ellipses.Add(new EllipseOp { Key = e.Id, Centre = c.Centre, Rx = c.Rx, Ry = c.Ry, Kind = KindOf(st) });
            }
            foreach (Prow.Arc a in e.Arcs)
            {
                Prow.LineStyle st;
                styles.Lines.TryGetValue(a.Style ?? "", out st);
                plan.Arcs.Add(new ArcOp { Key = e.Id, Arc = a, Kind = KindOf(st) });
            }

            // text notes, and the leaders they carry
            foreach (Prow.Note n in e.Notes) plan.Texts.Add(RunningNote(e, n, styles));
            foreach (KeyValuePair<List<Prow.TextLine>, List<Para>> n in e.Notes.Count > 0 ? NoNotes : NotesOf(e.Texts, styles))
            {
                List<Prow.TextLine> g = n.Key;
                List<Para> paras = g.Any(underlined.Contains) ? WithUnderlines(g, n.Value, underlined) : n.Value;
                Prow.TextLine first = g[0];
                Prow.TextStyle ts;
                styles.Texts.TryGetValue(first.Type ?? "", out ts);
                string plain = string.Join("\r", g.Select(t => t.Text.TrimEnd()));
                var op = new TextOp
                {
                    Key = e.Id, Plain = plain, Paras = paras, Text = paras != null ? ListText(paras) : plain,
                    CapTopLeft = first.Centred ? first.CapTopLeft + first.Dir * (first.WidthMm / 2) : first.CapTopLeft,
                    Centred = first.Centred, RotationDeg = first.RotationDeg,
                    CapHeightMm = ts != null && ts.CapHeightMm > 0 ? ts.CapHeightMm : (first.CapTopLeft - first.Baseline).Length,
                    Bold = ts != null && (ts.Bold || (ts.Font ?? "").IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0),
                    WidthFactor = ts != null && ts.WidthFactor > 0 ? ts.WidthFactor : 1.0,
                    Framed = framed, Opaque = opaque,
                    LineSpacingMm = g.Count > 1 ? (g[0].Baseline - g[1].Baseline).Dot(first.Up) : 0.0,
                    Box = Prow.Box.Around(g.SelectMany(t => t.Corners())),
                };
                plan.Texts.Add(op);
            }
            if (plan.Texts.Count > 0)
            {
                foreach (Prow.Leader l in e.Leaders)
                {
                    P start = l.Points.Count > 0 ? l.Points[0] : l.Tip;
                    TextOp note = plan.Texts.OrderBy(t => t.Box.Distance(start)).First();
                    P? elbow = l.Points.Count >= 3 ? l.Points[l.Points.Count - 2] : (P?)null;
                    note.Leaders.Add(new LeaderOp { Tip = l.Tip, Elbow = elbow, Left = l.Tip.X < note.Box.Centre.X });
                }
                if (arrows != null)
                {
                    foreach (ArrowLink a in arrows.Where(x => x.Text == e))
                    {
                        TextOp note = plan.Texts.OrderBy(t => t.Box.Distance(a.Tail)).First();
                        note.Leaders.Add(new LeaderOp { Tip = a.Tip, Elbow = a.Elbow ?? a.Tail, Left = a.Tip.X < note.Box.Centre.X });
                    }
                }
            }
            return plan;
        }

        private static readonly List<KeyValuePair<List<Prow.TextLine>, List<Para>>> NoNotes =
            new List<KeyValuePair<List<Prow.TextLine>, List<Para>>>();

        /// <summary>
        /// The lines of an element's text that are underlined, and what
        /// underlines them (<paramref name="rules"/>): a line just under the
        /// words and as long as they are, the pieces of one, or a thin filled
        /// strip. Revit's text has an underline of its own, which fits the
        /// words in whatever type they get and which an opaque note does not
        /// cover.
        /// </summary>
        private static HashSet<Prow.TextLine> Underlined(Prow.Element e, Prow.Styles styles, out HashSet<object> rules)
        {
            var res = new HashSet<Prow.TextLine>();
            rules = new HashSet<object>();
            if (e.Category == "dim") return res;
            List<(object Rule, List<P> Points)> level =
                e.Lines.Where(l => !l.Closed && l.Points.Count == 2).Select(l => ((object)l, l.Points))
                 .Concat(e.Fills.Where(f => f.Loops.Count == 1).Select(f => ((object)f, f.Loops[0]))).ToList();
            if (level.Count == 0) return res;
            foreach (Prow.TextLine t in e.Texts.Where(x => !string.IsNullOrWhiteSpace(x.Text)))
            {
                double cap = Cap(t, styles);
                var under = new List<(object Rule, double From, double To)>();
                foreach (var r in level)
                {
                    List<double> along = r.Points.Select(p => (p - t.Baseline).Dot(t.Dir)).ToList();
                    List<double> down = r.Points.Select(p => (t.Baseline - p).Dot(t.Up)).ToList();
                    if (down.Min() > 0 && down.Max() <= 0.5 * cap && down.Max() - down.Min() <= 0.15 * cap &&
                        along.Min() >= -0.6 && along.Max() <= t.WidthMm + 0.6)
                        under.Add((r.Rule, along.Min(), along.Max()));
                }
                double reach = 0;
                foreach (var u in under.OrderBy(x => x.From))
                    if (u.From <= reach + 0.6) reach = Math.Max(reach, u.To);
                if (reach < t.WidthMm - 0.6 || reach <= 0) continue;
                res.Add(t);
                foreach (var u in under) rules.Add(u.Rule);
            }
            return res;
        }

        /// <summary>A note's paragraphs with the underlined ones marked; one that is no list has a paragraph for each line.</summary>
        private static List<Para> WithUnderlines(List<Prow.TextLine> g, List<Para> paras, ICollection<Prow.TextLine> underlined)
        {
            if (paras == null) paras = g.Select(t => new Para { Text = t.Text.TrimEnd() }).ToList();
            int at = 0;
            foreach (Para p in paras)
            {
                int lines = p.Text.Split('\v').Length;
                p.Underline = g.Skip(at).Take(lines).Any(underlined.Contains);
                at += lines;
            }
            return paras;
        }

        /// <summary>
        /// A note the data gives paragraph by paragraph: wrapped to its
        /// place, or - where it wraps nowhere - its paragraphs as its lines.
        /// Its letters are the text style the note names, bold where that
        /// is; else those of most of the element's lines, a heading's bold
        /// being the paragraph's own.
        /// </summary>
        private static TextOp RunningNote(Prow.Element e, Prow.Note n, Prow.Styles styles)
        {
            Prow.TextStyle ts = null;
            bool named = n.Type != null && styles.Texts.TryGetValue(n.Type, out ts) && ts.CapHeightMm > 0;
            if (!named)
                ts = e.Texts.Select(t => styles.Texts.ContainsKey(t.Type ?? "") ? styles.Texts[t.Type] : null)
                            .Where(s => s != null && !s.Bold && s.CapHeightMm > 0)
                            .GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            Prow.Box box = n.Centred ? new Prow.Box(n.At.X - n.WidthMm / 2, n.At.Y - n.RoomMm, n.At.X + n.WidthMm / 2, n.At.Y)
                                     : new Prow.Box(n.At.X, n.At.Y - n.RoomMm, n.At.X + n.WidthMm, n.At.Y);
            // one that wraps nowhere takes the room its lines take on the PDF
            if (n.WidthMm <= 0 && e.Texts.Count > 0) box = Prow.Box.Around(e.Texts.SelectMany(t => t.Corners()));
            return new TextOp
            {
                Key = e.Id, Paras = n.Paras, Text = ListText(n.Paras), Plain = PlainText(n.Paras),
                CapTopLeft = n.At, Centred = n.Centred, WidthMm = n.WidthMm, RoomMm = n.RoomMm,
                CapHeightMm = ts != null ? ts.CapHeightMm : 2.5, WidthFactor = ts != null && ts.WidthFactor > 0 ? ts.WidthFactor : 1.0,
                Bold = named && ts.Bold, OwnType = n.OwnType, Box = box,
            };
        }

        // ---------------------------------------------------------------- what a sheet has already

        /// <summary>
        /// Whether notes copied in from another drawing (the safety box, the
        /// piling notes) are on a sheet already: two of their longer
        /// paragraphs are in the texts there. Letters and digits count, not
        /// how they are spaced or broken.
        /// </summary>
        public static bool AlreadyThere(Prow.Element e, IEnumerable<string> texts)
        {
            List<string> there = texts.Select(Letters).Where(t => t.Length > 0).ToList();
            return e.Notes.SelectMany(n => n.Paras).Select(p => Letters(p.Text)).Where(w => w.Length >= 20).Distinct()
                          .Count(w => there.Any(t => t.Contains(w))) >= 2;
        }

        private static string Letters(string text)
        {
            return new string((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        }

        // ---------------------------------------------------------------- geometry helpers

        /// <summary>Points closer together than minMm dropped (the ends are kept): Revit refuses very short lines.</summary>
        public static List<P> DropClose(IList<P> pts, double minMm)
        {
            var res = new List<P>();
            for (int i = 0; i < pts.Count; i++)
            {
                if (res.Count == 0 || pts[i].DistanceTo(res[res.Count - 1]) >= minMm)
                {
                    res.Add(pts[i]);
                }
                else if (i == pts.Count - 1 && res.Count > 1)
                {
                    res[res.Count - 1] = pts[i];
                }
            }
            if (res.Count == 1 && pts.Count > 1 && pts[pts.Count - 1].DistanceTo(res[0]) >= minMm) res.Add(pts[pts.Count - 1]);
            return res;
        }

        /// <summary>Douglas-Peucker: the fewest points within tolMm of the polyline (smooth markups were flattened finely).</summary>
        public static List<P> Simplify(IList<P> pts, double tolMm)
        {
            if (pts.Count <= 2) return pts.ToList();
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                double worst = 0;
                int at = -1;
                for (int i = a + 1; i < b; i++)
                {
                    double d = SegmentDistance(pts[i], pts[a], pts[b]);
                    if (d > worst) { worst = d; at = i; }
                }
                if (at >= 0 && worst > tolMm)
                {
                    keep[at] = true;
                    stack.Push((a, at));
                    stack.Push((at, b));
                }
            }
            var res = new List<P>();
            for (int i = 0; i < pts.Count; i++) if (keep[i]) res.Add(pts[i]);
            return res;
        }

        private static double SegmentDistance(P p, P a, P b)
        {
            P ab = b - a;
            double l2 = ab.Dot(ab);
            if (l2 <= 0) return p.DistanceTo(a);
            double t = Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2));
            return p.DistanceTo(a + ab * t);
        }

        private static bool SameBox(Prow.Box a, Prow.Box b, double tol)
        {
            return Math.Abs(a.X0 - b.X0) <= tol && Math.Abs(a.Y0 - b.Y0) <= tol &&
                   Math.Abs(a.X1 - b.X1) <= tol && Math.Abs(a.Y1 - b.Y1) <= tol;
        }

        private static bool SameLoop(IList<P> a, IList<P> b)
        {
            if (a.Count == 0 || b.Count == 0) return false;
            return a.All(p => b.Any(q => q.DistanceTo(p) < 0.05)) && b.All(p => a.Any(q => q.DistanceTo(p) < 0.05));
        }

        private static double PathLength(IList<P> pts)
        {
            double s = 0;
            for (int i = 1; i < pts.Count; i++) s += pts[i].DistanceTo(pts[i - 1]);
            return s;
        }

        private static P Centroid(IList<P> pts)
        {
            double x = 0, y = 0;
            foreach (P p in pts) { x += p.X; y += p.Y; }
            return new P(x / pts.Count, y / pts.Count);
        }
    }
}
