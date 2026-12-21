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
    /// standard filled region type).
    /// </summary>
    public static class ProwPlan
    {
        // ---------------------------------------------------------------- options

        public sealed class Options
        {
            /// <summary>Bridge and ground sketched to scale (layer MK-SKETCH), off by default.</summary>
            public bool Sketch;
            /// <summary>Content copied from other drawings (MK-SNAPSHOT), off by default.</summary>
            public bool Snapshots;
            /// <summary>The view titles written on the markups; the viewport shows its own title.</summary>
            public bool Titles;
        }

        /// <summary>Whether an element is drawn at all with these options.</summary>
        public static bool Wanted(Prow.Element e, Options o)
        {
            if (e.Excluded || e.Category == "image" || e.Category == "arrow") return false;
            if (e.ViewTitle && !o.Titles) return false;
            if (e.DefaultExport) return true;
            if (e.Category == "sketch") return o.Sketch;
            if (e.Category == "snapshot") return o.Snapshots;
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
            public string Key, Text;
            /// <summary>Top of the capitals at the start of the first line.</summary>
            public P CapTopLeft;
            public double RotationDeg, CapHeightMm, WidthFactor = 1.0;
            public bool Bold, Framed, Opaque;
            /// <summary>Distance between baselines where the note has more than one line.</summary>
            public double LineSpacingMm;
            public Prow.Box Box;
            public List<LeaderOp> Leaders = new List<LeaderOp>();
            public TextType Type { get { return TextType.For(CapHeightMm, Bold, WidthFactor, Framed, Opaque); } }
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

        public sealed class RegionOp
        {
            public string Key;
            public List<List<P>> Loops = new List<List<P>>();
            /// <summary>A white masking region (it hides what is behind it).</summary>
            public bool Mask;
            /// <summary>A small solid fill (dot, bullet): a solid region type where the model has one.</summary>
            public bool Solid;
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
            public List<TextOp> Texts = new List<TextOp>();
            public List<DimOp> Dims = new List<DimOp>();
            public int Count { get { return Masks.Count + Regions.Count + Curves.Count + Ellipses.Count + Texts.Count + Dims.Count; } }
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
        /// have one). Only texts that will be drawn with these options count.
        /// </summary>
        public static List<ArrowLink> LinkArrows(Prow.SheetDef sheet, Options o)
        {
            var texts = sheet.Elements.Where(e => e.Texts.Count > 0 && e.Category != "dim" && Wanted(e, o))
                             .Select(e => new { E = e, Box = TextBox(e) }).ToList();
            var res = new List<ArrowLink>();
            foreach (Prow.Element a in sheet.Elements.Where(e => e.Category == "arrow"))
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
        /// lands where it sits.
        /// </summary>
        public static List<List<Prow.TextLine>> GroupLines(IList<Prow.TextLine> lines, Prow.Styles styles)
        {
            var groups = new List<List<Prow.TextLine>>();
            List<Prow.TextLine> cur = null;
            foreach (Prow.TextLine t in lines)
            {
                if (string.IsNullOrEmpty(t.Text) || t.Text.Trim().Length == 0) continue;
                if (cur != null && Continues(cur, t, styles))
                {
                    cur.Add(t);
                    continue;
                }
                cur = new List<Prow.TextLine> { t };
                groups.Add(cur);
            }
            return groups;
        }

        private static bool Continues(List<Prow.TextLine> group, Prow.TextLine t, Prow.Styles styles)
        {
            Prow.TextLine first = group[0], prev = group[group.Count - 1];
            if (Math.Abs(Angle(first.RotationDeg - t.RotationDeg)) > 0.5) return false;
            double h0 = Cap(first, styles), h1 = Cap(t, styles);
            if (h0 <= 0 || Math.Abs(h0 - h1) > 0.12 * h0) return false;
            P along = first.Dir, up = first.Up;
            if (Math.Abs((t.Baseline - first.Baseline).Dot(along)) > 0.8) return false;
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
        /// opaque background; callout leaders become native leaders.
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
                    Key = e.Id, Loops = r.Loops, Boundary = r.BoundaryStyle != null ? KindOf(bs) : (LineKind?)null,
                });
            }

            // fills: arrowheads of leaders and arrows are Revit's own
            var heads = new List<List<P>>();
            foreach (Prow.Fill f in e.Fills)
            {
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
                if (l.Points.Count < 2) continue;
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

            // text notes, and the leaders they carry
            foreach (List<Prow.TextLine> g in GroupLines(e.Texts, styles))
            {
                Prow.TextLine first = g[0];
                Prow.TextStyle ts;
                styles.Texts.TryGetValue(first.Type ?? "", out ts);
                var op = new TextOp
                {
                    Key = e.Id, Text = string.Join("\r", g.Select(t => t.Text.TrimEnd())),
                    CapTopLeft = first.CapTopLeft, RotationDeg = first.RotationDeg,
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
