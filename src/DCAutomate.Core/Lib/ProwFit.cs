using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - AK's drawings laid on the model, as geometry and no more:
    /// nothing in here knows Revit, so all of it is tested on the build server.
    ///
    /// A drawing is laid on a view of the model by a lining-up record
    /// (Record): a point of the page, the model point it is, the model
    /// directions the page's x and y run in, and the scale. A plan gets its
    /// record from the model's grids of the names AK drew (ByGrids), from two
    /// points clicked on both (ByClicks) or from where the view sits on its
    /// sheet (ByPlaced). A section is built from the mark AK drew on a view
    /// that is lined up (FromCut, Settle, BoxOf), and gets its height from one
    /// click (WithHeight).
    ///
    /// Lengths of the model are feet, as Revit keeps them; lengths of the
    /// page are millimetres, y up, as everywhere in Prow.
    /// </summary>
    public static class ProwFit
    {
        private const double FT = Prow.MmPerFoot;

        /// <summary>Lines that meet at less than this are side by side: they give no crossing to go by (sin 10°).</summary>
        private const double SIDE_BY_SIDE = 0.17364817766693033;

        // ------------------------------------------------------------------ vectors

        /// <summary>A point or a direction of the model (feet).</summary>
        public struct V3
        {
            public double X, Y, Z;
            public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
            public static readonly V3 Zero = new V3(0, 0, 0);
            public static readonly V3 Up = new V3(0, 0, 1);
            public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
            public static V3 operator -(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
            public static V3 operator -(V3 a) { return new V3(-a.X, -a.Y, -a.Z); }
            public static V3 operator *(V3 a, double k) { return new V3(a.X * k, a.Y * k, a.Z * k); }
            public double Dot(V3 o) { return X * o.X + Y * o.Y + Z * o.Z; }
            public V3 Cross(V3 o) { return new V3(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X); }
            public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }
            public V3 Unit { get { double l = Length; return l > 0 ? new V3(X / l, Y / l, Z / l) : Zero; } }
            public double DistanceTo(V3 o) { return (this - o).Length; }
            public override string ToString()
            {
                return string.Format(CultureInfo.InvariantCulture, "({0:0.####}, {1:0.####}, {2:0.####})", X, Y, Z);
            }
        }

        /// <summary>The plane a view looks at: a point of it, the way right and the way up on the screen.</summary>
        public sealed class Frame
        {
            public V3 O, R = new V3(1, 0, 0), U = new V3(0, 1, 0);
            public Frame() { }
            public Frame(V3 o, V3 r, V3 u) { O = o; R = r.Unit; U = u.Unit; }
            /// <summary>Towards whoever looks at the view.</summary>
            public V3 N { get { return R.Cross(U); } }
            public P To2(V3 p) { V3 d = p - O; return new P(d.Dot(R), d.Dot(U)); }
            public V3 To3(P q) { return O + R * q.X + U * q.Y; }
            public V3 Dir(P d) { return R * d.X + U * d.Y; }
        }

        /// <summary>A grid of the model: a straight line by its name.</summary>
        public sealed class GridLine
        {
            public string Name;
            public V3 A, B;
            public GridLine() { }
            public GridLine(string name, V3 a, V3 b) { Name = name; A = a; B = b; }
        }

        // ------------------------------------------------------------------ the record

        /// <summary>
        /// How one of AK's views lies on a view of the model. It is kept on
        /// the Revit view (ProwRevit.SetRecord), so the view stays lined up
        /// from one session to the next and for everybody who opens the model.
        /// </summary>
        public sealed class Record
        {
            /// <summary>The PRoW view, or the part of one, this Revit view is the home of ("S-0031-V1", "S-0040-V1W").</summary>
            public string View = "";
            /// <summary>A point of the page (mm) and the model point it is (feet).</summary>
            public P P0;
            public V3 M0;
            /// <summary>Where the page's x and y run in the model: unit vectors.</summary>
            public V3 X = new V3(1, 0, 0), Y = new V3(0, 1, 0);
            /// <summary>Model millimetres to a millimetre of the page.</summary>
            public double Scale = 1.0;
            /// <summary>How it was lined up, for the row in the window: "grids B1, B2 and BA", "its place on the sheet", "two clicks".</summary>
            public string By = "";
            /// <summary>False on a section nobody clicked the height of yet: where its drawing sits up and down is not known.</summary>
            public bool HeightSet = true;
            /// <summary>A section this panel built (it may be cropped, placed and built anew).</summary>
            public bool Made;
            /// <summary>Built looking against the arrows of its mark, because AK's drawing of it is seen from the other side.</summary>
            public bool Flipped;
            /// <summary>The letter of the mark it was built from, and the PRoW view that mark is on; null for a picked cut or a view lined up.</summary>
            public string Cut, CutOn;
            /// <summary>A grid on AK's drawing of the section says where along the cut it lies: a click for the height moves it up and down only.</summary>
            public bool AlongSet;
            /// <summary>How far what it was lined up by is from where AK drew it, at worst (model mm); 0 where it fits.</summary>
            public double ResidualMm;

            /// <summary>Model feet to a millimetre of the page.</summary>
            public double K { get { return Scale / FT; } }

            /// <summary>The model point of a point of the page.</summary>
            public V3 At(P p) { return M0 + X * ((p.X - P0.X) * K) + Y * ((p.Y - P0.Y) * K); }

            /// <summary>The model direction of a direction on the page.</summary>
            public V3 Dir(P d) { return X * d.X + Y * d.Y; }

            /// <summary>The point of the page a model point is drawn at (what lies off the drawing's plane is dropped onto it).</summary>
            public P PageOf(V3 m)
            {
                V3 d = m - M0;
                return new P(P0.X + d.Dot(X) / K, P0.Y + d.Dot(Y) / K);
            }

            /// <summary>
            /// How far the drawing is turned in a view, anticlockwise for
            /// whoever looks at it (radians): what a text along the page's x
            /// has to be turned by to run along it in that view.
            /// </summary>
            public double Turn(V3 right, V3 up) { return Math.Atan2(X.Dot(up), X.Dot(right)); }

            public Record Copy() { return (Record)MemberwiseClone(); }

            public string ToJson()
            {
                var o = new JObj();
                o["view"] = View ?? "";
                o["p0"] = new JArr { P0.X, P0.Y };
                o["m0"] = Arr(M0);
                o["x"] = Arr(X);
                o["y"] = Arr(Y);
                o["scale"] = Scale;
                o["by"] = By ?? "";
                o["height"] = HeightSet;
                o["made"] = Made;
                o["flipped"] = Flipped;
                o["cut"] = Cut;
                o["cut_on"] = CutOn;
                o["along"] = AlongSet;
                o["residual_mm"] = ResidualMm;
                return Json.Dumps(o);
            }

            /// <summary>The record a text holds; null where it is empty, not what ToJson writes, or no use (no view, no scale, no directions).</summary>
            public static Record Parse(string json)
            {
                if (string.IsNullOrWhiteSpace(json)) return null;
                try
                {
                    JObj o = Json.ParseObj(json);
                    if (o == null) return null;
                    JArr p0 = o.Get("p0") as JArr;
                    V3? m0 = Vec(o.Get("m0")), x = Vec(o.Get("x")), y = Vec(o.Get("y"));
                    string view = o.GetStr("view", "");
                    if (string.IsNullOrEmpty(view) || p0 == null || p0.Count < 2 || m0 == null || x == null || y == null) return null;
                    var r = new Record
                    {
                        View = view, P0 = new P(Prow.D(p0[0]), Prow.D(p0[1])), M0 = m0.Value, X = x.Value.Unit, Y = y.Value.Unit,
                        Scale = o.GetDouble("scale", 0), By = o.GetStr("by", "") ?? "", HeightSet = o.GetBool("height", true),
                        Made = o.GetBool("made", false), Flipped = o.GetBool("flipped", false), Cut = o.GetStr("cut"),
                        CutOn = o.GetStr("cut_on"), AlongSet = o.GetBool("along", false), ResidualMm = o.GetDouble("residual_mm", 0),
                    };
                    if (!(r.Scale > 0) || r.X.Length < 0.5 || r.Y.Length < 0.5) return null;
                    return r;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            private static JArr Arr(V3 v) { return new JArr { v.X, v.Y, v.Z }; }

            private static V3? Vec(object o)
            {
                var a = o as JArr;
                if (a == null || a.Count < 3) return null;
                return new V3(Prow.D(a[0]), Prow.D(a[1]), Prow.D(a[2]));
            }
        }

        // ------------------------------------------------------------------ a plan on its grids

        /// <summary>A page laid on the plane of a view: where, turned how far, and how well it fits.</summary>
        public sealed class PlanFit
        {
            public bool Ok;
            /// <summary>Why not, in words for whoever draws.</summary>
            public string Why = "";
            /// <summary>A point of the page (mm) and the point of the view's plane it is (feet along the view's right and up).</summary>
            public P P0, M0;
            /// <summary>How far the page is turned in the view, anticlockwise (radians).</summary>
            public double Angle;
            public double Scale = 1.0;
            /// <summary>How far the crossings are from where the fit puts them, at worst (model mm).</summary>
            public double ResidualMm;
            /// <summary>The grids it went by, in AK's order.</summary>
            public List<string> Names = new List<string>();
            public int Crossings;
            /// <summary>"grids B1, B2 and BA", "two clicks".</summary>
            public string By = "";
            /// <summary>Worth a line in the report; null for nothing.</summary>
            public string Remark;

            /// <summary>The point of the view's plane a point of the page lands on.</summary>
            public P At(P page)
            {
                double k = Scale / FT, c = Math.Cos(Angle), s = Math.Sin(Angle);
                double x = (page.X - P0.X) * k, y = (page.Y - P0.Y) * k;
                return new P(M0.X + x * c - y * s, M0.Y + x * s + y * c);
            }

            /// <summary>The same as a record for a view with this plane.</summary>
            public Record ToRecord(Frame view, string viewId)
            {
                double c = Math.Cos(Angle), s = Math.Sin(Angle);
                return new Record
                {
                    View = viewId, P0 = P0, M0 = view.To3(M0), X = view.Dir(new P(c, s)).Unit, Y = view.Dir(new P(-s, c)).Unit,
                    Scale = Scale, By = By, HeightSet = true, ResidualMm = ResidualMm,
                };
            }
        }

        private sealed class Pair
        {
            public string Name;
            public P Pa, Pb, Ma, Mb;
        }

        private sealed class Crossing
        {
            public Pair One, Other;
            public P Page, Model;
        }

        /// <summary>
        /// A plan laid on a view of the model by its grids: where two grids
        /// AK drew cross on the page is where the model's grids of the same
        /// names cross. The scale is AK's; two crossings or more give the
        /// place and the turn (as near as all of them allow), one gives the
        /// place, and the turn is then the way the grid lines run - of the two
        /// ways round that leaves, the one nearer the view's own right. Grids
        /// that only run side by side are not enough.
        /// <paramref name="crop"/>: what the view shows, in its own plane
        /// (feet along its right and up from Frame.O); a crossing outside it
        /// means this is not the view AK drew, and the fit is refused.
        /// <paramref name="rect"/>: AK's view on the page, which settles the
        /// way round where the view's right cannot.
        /// </summary>
        public static PlanFit ByGrids(IList<Prow.GridDef> drawn, IList<GridLine> model, Frame view, double scale,
                                      Prow.Box? crop = null, Prow.Box? rect = null)
        {
            var fit = new PlanFit { Scale = scale };
            view = view ?? new Frame();
            var byName = new Dictionary<string, GridLine>(StringComparer.OrdinalIgnoreCase);
            foreach (GridLine g in model ?? new List<GridLine>())
            {
                string n = NameKey(g.Name);
                if (n.Length > 0 && !byName.ContainsKey(n)) byName[n] = g;
            }
            var pairs = new List<Pair>();
            var names = new List<string>();
            foreach (Prow.GridDef g in drawn ?? new List<Prow.GridDef>())
            {
                string n = NameKey(g.Name);
                if (n.Length == 0 || names.Contains(n, StringComparer.OrdinalIgnoreCase)) continue;
                names.Add(n);
                GridLine m;
                if (g.A.DistanceTo(g.B) < 1e-6 || !byName.TryGetValue(n, out m)) continue;
                P a = view.To2(m.A), b = view.To2(m.B);
                if (a.DistanceTo(b) < 1e-9) continue;               // it runs straight at whoever looks
                pairs.Add(new Pair { Name = n, Pa = g.A, Pb = g.B, Ma = a, Mb = b });
            }
            if (pairs.Count == 0)
            {
                fit.Why = names.Count == 0 ? "AK drew no grids on this view."
                        : "The model has " + (names.Count == 1 ? "no grid " + names[0] : "none of the grids AK drew here (" + Words(names) + ")") + ".";
                return fit;
            }

            var crossings = new List<Crossing>();
            for (int i = 0; i < pairs.Count; i++)
                for (int j = i + 1; j < pairs.Count; j++)
                {
                    P page, at;
                    if (!Meet(pairs[i].Pa, pairs[i].Pb, pairs[j].Pa, pairs[j].Pb, out page)) continue;
                    if (!Meet(pairs[i].Ma, pairs[i].Mb, pairs[j].Ma, pairs[j].Mb, out at)) continue;
                    crossings.Add(new Crossing { One = pairs[i], Other = pairs[j], Page = page, Model = at });
                }
            if (crossings.Count == 0)
            {
                fit.Names = pairs.Select(p => p.Name).ToList();
                fit.Why = pairs.Count == 1
                    ? "Only grid " + pairs[0].Name + " is on both AK's drawing and the model: one grid does not say where along it the view lies."
                    : "Grids " + Words(fit.Names) + " are on both AK's drawing and the model, but they run side by side: it takes one that crosses them.";
                return fit;
            }
            fit.Crossings = crossings.Count;
            fit.Names = pairs.Where(p => crossings.Any(c => c.One == p || c.Other == p)).Select(p => p.Name).ToList();
            fit.By = "grids " + Words(fit.Names);

            // what the view shows has to hold every crossing: the other abutment has grids of the same names
            if (crop.HasValue)
            {
                Prow.Box c = crop.Value;
                double margin = 0.25 * Math.Max(c.Width, c.Height);
                var shown = new Prow.Box(c.X0 - margin, c.Y0 - margin, c.X1 + margin, c.Y1 + margin);
                Crossing outside = crossings.FirstOrDefault(x => !shown.Contains(x.Model));
                if (outside != null)
                {
                    fit.Why = "Grids " + outside.One.Name + " and " + outside.Other.Name +
                              " cross outside what this view shows. Is it the plan of the other abutment?";
                    return fit;
                }
            }

            double k = scale / FT;
            P pc = Mean(crossings.Select(c => c.Page)), mc = Mean(crossings.Select(c => c.Model));
            double spread = crossings.Max(c => c.Page.DistanceTo(pc));
            if (crossings.Count >= 2 && spread >= 1.0)
            {
                double sc = 0, ss = 0;
                foreach (Crossing c in crossings)
                {
                    P a = (c.Page - pc) * k, b = c.Model - mc;
                    sc += a.Dot(b);
                    ss += a.X * b.Y - a.Y * b.X;
                }
                fit.Angle = Math.Atan2(ss, sc);
                fit.P0 = pc;
                fit.M0 = mc;
                double worst = crossings.Max(c => fit.At(c.Page).DistanceTo(c.Model));
                fit.ResidualMm = worst * FT;
                if (worst > 0.25 * spread * k)
                {
                    fit.Why = "Grids " + Words(fit.Names) + " do not lie in the model as they do on AK's drawing: at 1:" + Whole(scale) +
                              " they are up to " + Mm(fit.ResidualMm) + " mm out. Line it up by clicking instead.";
                    return fit;
                }
                fit.Ok = true;
                return fit;
            }

            // one crossing: the place from it, the turn from the way the grid lines run
            fit.P0 = pc;
            fit.M0 = mc;
            double c2 = 0, s2 = 0;
            var turns = new List<double>();
            foreach (Pair p in pairs)
            {
                double t = AngleOf(p.Mb - p.Ma) - AngleOf(p.Pb - p.Pa);
                turns.Add(t);
                c2 += Math.Cos(2 * t);
                s2 += Math.Sin(2 * t);
            }
            double turn = Math.Atan2(s2, c2) / 2;                   // this, or half a turn on from it: lines do not say which
            bool eitherWay = Math.Abs(Math.Cos(turn)) < 0.0175;     // within a degree of a quarter turn: the view's right does not say either
            if (eitherWay)
            {
                double other = turn > 0 ? turn - Math.PI : turn + Math.PI;
                double anti = Math.Sin(turn) > 0 ? turn : other, clock = Math.Sin(turn) > 0 ? other : turn;
                turn = anti;
                if (crop.HasValue && rect.HasValue)
                {
                    fit.Angle = anti;
                    int a = Inside(fit, rect.Value, crop.Value);
                    fit.Angle = clock;
                    int b = Inside(fit, rect.Value, crop.Value);
                    if (b > a) turn = clock;
                    if (a != b) eitherWay = false;                  // what the view shows says which
                }
            }
            fit.Angle = turn;
            fit.Crossings = 1;
            fit.Remark = eitherWay
                ? "Grids " + Words(fit.Names) + " cross once, and the view is a quarter turn from AK's drawing: it may have come out upside down. " +
                  "If it has, line it up by clicking instead."
                : "Grids " + Words(fit.Names) + " cross once: the place is from the crossing, the turn from the way the grids run.";
            if (turns.Any(t => Math.Abs(Math.Sin(t - turn)) > 0.035))
                fit.Remark += " The grids meet at another angle in the model than on AK's drawing.";
            fit.Ok = true;
            return fit;
        }

        /// <summary>How many of the corners and the middle of AK's view a fit puts inside what the view shows.</summary>
        private static int Inside(PlanFit fit, Prow.Box rect, Prow.Box crop)
        {
            int n = rect.Corners().Count(c => crop.Contains(fit.At(c)));
            return n + (crop.Contains(fit.At(rect.Centre)) ? 1 : 0);
        }

        /// <summary>
        /// A plan laid on a view by two points clicked on AK's drawing and
        /// picked in the model, in the same order. The scale stays AK's: the
        /// points give the place and the turn, and two that are not as far
        /// apart in the model as on the drawing are not the same two points.
        /// </summary>
        public static PlanFit ByClicks(P p1, P p2, V3 m1, V3 m2, Frame view, double scale)
        {
            var fit = new PlanFit { Scale = scale, By = "two clicks" };
            view = view ?? new Frame();
            P a = view.To2(m1), b = view.To2(m2);
            double onPaper = p1.DistanceTo(p2), inModel = a.DistanceTo(b) * FT, drawn = onPaper * scale;
            if (onPaper < 5.0)
            {
                fit.Why = "The two points clicked on AK's drawing are too close together: click two that are well apart.";
                return fit;
            }
            if (inModel < 1.0)
            {
                fit.Why = "The two points picked in Revit are the same point.";
                return fit;
            }
            double ratio = inModel / drawn;
            if (ratio < 0.85 || ratio > 1.15)
            {
                fit.Why = "The two points are " + Mm(inModel) + " mm apart in the model and " + Mm(drawn) + " mm on AK's drawing at 1:" +
                          Whole(scale) + ": they are not the same two points.";
                return fit;
            }
            fit.P0 = (p1 + p2) * 0.5;
            fit.M0 = (a + b) * 0.5;
            fit.Angle = Wrap(AngleOf(b - a) - AngleOf(p2 - p1));
            fit.ResidualMm = Math.Abs(inModel - drawn) / 2;
            if (Math.Abs(ratio - 1) > 0.02)
                fit.Remark = "The two points are " + Mm(Math.Abs(inModel - drawn)) + " mm " + (inModel > drawn ? "further apart" : "closer together") +
                             " in the model than on AK's drawing at 1:" + Whole(scale) + ".";
            fit.Ok = true;
            return fit;
        }

        /// <summary>
        /// A section or an elevation laid on a view of the model by one point
        /// clicked on AK's drawing and picked in the view: it is drawn
        /// upright, so the point says all there is to say.
        /// </summary>
        public static Record ByClick(string viewId, P page, V3 picked, Frame view, double scale)
        {
            return new Record { View = viewId, P0 = page, M0 = picked, X = view.R, Y = view.U, Scale = scale, By = "one click", HeightSet = true };
        }

        /// <summary>
        /// A view that is on its sheet as the PDF shows it: the model points
        /// that a point of the page, the point one foot of paper to its right
        /// and the point one foot above it fall on through the viewport. Null
        /// where they do not say (a view seen edge on). A view built at
        /// another scale than it is sketched at is not on its sheet as the
        /// PDF shows it: with <paramref name="trueScale"/> the page lies on the
        /// model at that scale about the point given, true to the model.
        /// </summary>
        public static Record ByPlaced(string viewId, P page, V3 at, V3 right, V3 up, double trueScale = 0)
        {
            V3 dx = right - at, dy = up - at;
            double sx = dx.Length, sy = dy.Length;
            if (sx < 1e-9 || sy < 1e-9) return null;
            return new Record
            {
                View = viewId, P0 = page, M0 = at, X = dx.Unit, Y = dy.Unit, Scale = trueScale > 0 ? trueScale : (sx + sy) / 2,
                By = "its place on the sheet", HeightSet = true,
            };
        }

        // ------------------------------------------------------------------ a section from its mark

        /// <summary>Where a section cuts and which way it looks.</summary>
        public sealed class SectionFrame
        {
            public bool Ok;
            public string Why = "";
            /// <summary>The middle of the cut, on its plane.</summary>
            public V3 Origin;
            /// <summary>Right and up as the section shows them, and the way it looks (away from whoever looks at it).</summary>
            public V3 Right, Up = V3.Up, Look;
            /// <summary>How wide it is, the origin in the middle (feet).</summary>
            public double Width;
            /// <summary>From an upright line on a section or an elevation: the heights the line spans. Null from a line on a plan, which says none.</summary>
            public double? ZLo, ZHi;
            public bool Upright;
            /// <summary>Turned round to match AK's drawing of it (Settle).</summary>
            public bool Flipped;
            public string Remark;
        }

        /// <summary>
        /// The section a mark stands for: the ends of its line and the way its
        /// arrows point, taken through the record of the view the mark is
        /// drawn on. On a plan the line is the cut; on a section or an
        /// elevation only an upright line is one, and the section it gives is
        /// <paramref name="span"/> wide, half of that either side of the view
        /// it was marked on.
        /// </summary>
        public static SectionFrame FromCut(Record host, Prow.CutDef cut, string hostKind, double span)
        {
            return FromEnds(host.At(cut.A), host.At(cut.B), host.Dir(cut.Look), hostKind == "plan", span);
        }

        /// <summary>The same from two ends and a way to look that were picked in the model.</summary>
        public static SectionFrame FromEnds(V3 a, V3 b, V3 look, bool onPlan, double span)
        {
            var f = new SectionFrame();
            V3 d = b - a;
            var flatWay = new V3(d.X, d.Y, 0);
            var lookFlat = new V3(look.X, look.Y, 0);
            double flat = flatWay.Length, tall = Math.Abs(d.Z);
            if (flat < 1e-6 && tall < 1e-6)
            {
                f.Why = "The two ends of the cut are the same point.";
                return f;
            }
            if (flat >= tall)
            {
                if (!onPlan)
                {
                    f.Why = "The cut lies flat on that section: only an upright cut can be built from a section or an elevation.";
                    return f;
                }
                V3 side = V3.Up.Cross(flatWay.Unit);
                double s = lookFlat.Dot(side);
                if (lookFlat.Length < 1e-9 || Math.Abs(s) < 0.2 * lookFlat.Length)
                {
                    f.Why = "Nothing says which side of the cut it looks at.";
                    return f;
                }
                f.Look = s > 0 ? side : -side;
                f.Width = flat;
                f.Origin = (a + b) * 0.5;
            }
            else
            {
                if (onPlan)
                {
                    f.Why = "The cut stands upright: that is no cut on a plan.";
                    return f;
                }
                if (lookFlat.Length < 1e-9 || lookFlat.Length < 0.2 * look.Length)
                {
                    f.Why = "It would look up or down: only a section that looks sideways can be built.";
                    return f;
                }
                f.Look = lookFlat.Unit;
                f.Upright = true;
                f.Width = span;
                f.ZLo = Math.Min(a.Z, b.Z);
                f.ZHi = Math.Max(a.Z, b.Z);
                f.Origin = new V3((a.X + b.X) / 2, (a.Y + b.Y) / 2, f.ZLo.Value);
            }
            f.Right = f.Look.Cross(V3.Up);
            f.Ok = true;
            return f;
        }

        /// <summary>
        /// The record of a section that is about to be built, from AK's
        /// drawing of it. Two grids or more on that drawing say which side it
        /// is seen from: where they stand the other way round than the arrows
        /// of the mark have them, the frame is turned round, so that what is
        /// built matches the drawing (Flipped). One grid or more say where
        /// along the cut the drawing lies; with none it is put mid-cut until
        /// the click for the height says better. Up and down nothing is known
        /// yet (HeightSet false).
        /// </summary>
        public static Record Settle(SectionFrame f, Prow.ViewDef drawing, IList<GridLine> model)
        {
            double k = drawing.DrawScale / FT;
            var byName = new Dictionary<string, GridLine>(StringComparer.OrdinalIgnoreCase);
            foreach (GridLine g in model ?? new List<GridLine>())
            {
                string n = NameKey(g.Name);
                if (n.Length > 0 && !byName.ContainsKey(n)) byName[n] = g;
            }
            var xs = new List<double>();
            var rs = new List<double>();
            var names = new List<string>();
            foreach (Prow.GridDef g in drawing.Grids)
            {
                GridLine m;
                string n = NameKey(g.Name);
                double len = g.A.DistanceTo(g.B);
                if (names.Contains(n, StringComparer.OrdinalIgnoreCase) || len < 1e-6 || Math.Abs(g.B.X - g.A.X) > 0.35 * len) continue;   // not upright on the drawing
                if (!byName.TryGetValue(n, out m)) continue;
                V3 way = m.B - m.A;
                double through = way.Dot(f.Look);
                if (Math.Abs(through) < SIDE_BY_SIDE * way.Length || way.Length < 1e-9) continue;       // it runs along the cut
                V3 at = m.A + way * ((f.Origin - m.A).Dot(f.Look) / through);
                names.Add(n);
                xs.Add((g.A.X + g.B.X) / 2);
                rs.Add((at - f.Origin).Dot(f.Right));
            }
            if (xs.Count >= 2)
            {
                double xm = xs.Average(), rm = rs.Average(), with = 0;
                for (int i = 0; i < xs.Count; i++) with += (xs[i] - xm) * (rs[i] - rm);
                if (with < 0)
                {
                    f.Look = -f.Look;
                    f.Right = -f.Right;
                    f.Flipped = true;
                    for (int i = 0; i < rs.Count; i++) rs[i] = -rs[i];
                }
            }
            var rec = new Record
            {
                View = drawing.Id, X = f.Right, Y = f.Up, Scale = drawing.DrawScale, HeightSet = false, Made = true, Flipped = f.Flipped,
            };
            double along = 0;
            if (xs.Count > 0)
            {
                double xm = xs.Average();
                along = rs.Average();
                rec.P0 = new P(xm, drawing.Rect.Y0);
                rec.AlongSet = true;
                double worst = 0;
                for (int i = 0; i < xs.Count; i++) worst = Math.Max(worst, Math.Abs((xs[i] - xm) * k - (rs[i] - along)));
                rec.ResidualMm = worst * FT;
            }
            else
            {
                rec.P0 = new P(drawing.Rect.Centre.X, drawing.Rect.Y0);
            }
            V3 at0 = f.Origin + f.Right * along;
            rec.M0 = new V3(at0.X, at0.Y, f.ZLo ?? f.Origin.Z);
            if (f.Flipped)
                f.Remark = "It looks the other way from the arrows of AK's mark: grids " + Words(names) +
                           " stand that way round on AK's drawing of it.";
            return rec;
        }

        /// <summary>The box Revit builds a section from (ViewSection.CreateSection): a frame, and two corners in it.</summary>
        public sealed class BoxSpec
        {
            public V3 Origin, BasisX, BasisY, BasisZ, Min, Max;
        }

        /// <summary>
        /// The box of a section: as wide as its cut - and as AK's view of it,
        /// where a record says where that lies along the cut - from
        /// <paramref name="zLo"/> to <paramref name="zHi"/>, and seeing
        /// <paramref name="far"/> behind its plane.
        ///
        /// Revit looks along BasisZ with BasisY up, cuts at Min.Z and sees as
        /// far as Max.Z; the right of the section it works out for itself,
        /// and that is the other way from BasisX, which has to make a
        /// right-handed frame with the other two. So BasisX is the section's
        /// left, and the box runs from minus its right end to minus its left.
        /// <paramref name="other"/>: the frame the other way round - BasisZ
        /// at the viewer, BasisX the section's right, the cut at Max.Z - for
        /// a Revit that turns out to read the box that way.
        /// </summary>
        public static BoxSpec BoxOf(SectionFrame f, double zLo, double zHi, double far, Record rec = null, Prow.Box? rect = null,
                                    bool other = false)
        {
            double x0 = -f.Width / 2, x1 = f.Width / 2;               // along the section's right
            if (rec != null && rect.HasValue)
            {
                double a = (rec.At(new P(rect.Value.X0, rec.P0.Y)) - f.Origin).Dot(f.Right);
                double b = (rec.At(new P(rect.Value.X1, rec.P0.Y)) - f.Origin).Dot(f.Right);
                x0 = Math.Min(x0, Math.Min(a, b));
                x1 = Math.Max(x1, Math.Max(a, b));
            }
            double y0 = zLo - f.Origin.Z, y1 = zHi - f.Origin.Z, deep = Math.Abs(far);
            if (other)
                return new BoxSpec
                {
                    Origin = f.Origin, BasisX = f.Right, BasisY = f.Up, BasisZ = -f.Look,
                    Min = new V3(x0, y0, -deep), Max = new V3(x1, y1, 0),
                };
            return new BoxSpec
            {
                Origin = f.Origin, BasisX = -f.Right, BasisY = f.Up, BasisZ = f.Look,
                Min = new V3(-x1, y0, 0), Max = new V3(-x0, y1, deep),
            };
        }

        /// <summary>
        /// What Revit made of a frame, from the view it built: 1 - it looks
        /// the way the frame says, with the frame's right on the right; -1 -
        /// the other way round; 0 - neither.
        /// </summary>
        public static int Facing(SectionFrame f, V3 viewDirection, V3 rightDirection)
        {
            double towards = viewDirection.Unit.Dot(-f.Look), right = rightDirection.Unit.Dot(f.Right);
            if (towards > 0.999 && right > 0.999) return 1;
            if (towards < -0.999 && right < -0.999) return -1;
            return 0;
        }

        /// <summary>
        /// A record once somebody clicked a point of AK's drawing and picked
        /// the same point in the view: the drawing moves so that the two are
        /// one. Where a grid says where along the cut it lies, it moves up
        /// and down only.
        /// </summary>
        public static Record WithHeight(Record r, P page, V3 picked)
        {
            Record n = r.Copy();
            V3 was = r.At(page), d = picked - was;
            n.P0 = page;
            n.M0 = was + r.Y * d.Dot(r.Y) + (r.AlongSet ? V3.Zero : r.X * d.Dot(r.X));
            n.HeightSet = true;
            return n;
        }

        /// <summary>AK's view rectangle in a view's own terms: feet from a point of it along its right and its up.</summary>
        public static Prow.Box CropOf(Record r, Prow.Box rect, V3 origin, V3 right, V3 up)
        {
            return Prow.Box.Around(rect.Corners().Select(c =>
            {
                V3 m = r.At(c) - origin;
                return new P(m.Dot(right), m.Dot(up));
            }));
        }

        /// <summary>
        /// What does not agree with AK's drawing in a view that is lined up,
        /// to show beside it: another scale, a turn (as it is seen on the
        /// sheet, in degrees), grids or clicks that do not quite fit, a
        /// section seen from the other side. Null: nothing.
        /// </summary>
        public static string NoteOf(Record r, int drawnScale, int viewScale, double turnedDeg)
        {
            var says = new List<string>();
            if (viewScale > 0 && drawnScale > 0 && viewScale != drawnScale)
                says.Add("At 1:" + Whole(viewScale) + "; AK drew this at 1:" + Whole(drawnScale));
            double t = Math.Abs(Wrap(turnedDeg * Math.PI / 180) * 180 / Math.PI);
            if (t > 0.5) says.Add("Turned " + Whole(Math.Max(1, Math.Round(t))) + "° against AK's drawing");
            if (r != null && r.Scale > 0 && r.ResidualMm / r.Scale > 0.5)
                says.Add((r.By ?? "").StartsWith("two clicks", StringComparison.Ordinal)
                    ? "The two points clicked are " + Mm(r.ResidualMm) + " mm out against AK's drawing"
                    : "The grids are " + Mm(r.ResidualMm) + " mm from where AK drew them");
            if (r != null && r.Flipped) says.Add("Seen from the other side than the arrows of AK's mark, as AK's drawing of it is");
            return says.Count == 0 ? null : string.Join(". ", says);
        }

        // ------------------------------------------------------------------ hatches

        /// <summary>One family of lines of a hatch as Revit's FillGrid takes it: radians, and feet of paper.</summary>
        public sealed class PatternGrid
        {
            public double Angle, U, V, Offset, Shift;
            /// <summary>Dash, gap, dash, gap …; empty for a continuous line.</summary>
            public double[] Segments = new double[0];
        }

        /// <summary>
        /// The lines of a hatch for a Revit drafting pattern. A family with
        /// no distance between its lines is left out (Revit takes none), and
        /// a list of dashes that does not end on a gap is written twice, so
        /// that it does.
        /// </summary>
        public static List<PatternGrid> RevitGrids(Prow.FillPattern pattern)
        {
            var res = new List<PatternGrid>();
            if (pattern == null) return res;
            foreach (Prow.FillGrid g in pattern.Grids)
            {
                if (Math.Abs(g.OffsetMm) < 1e-9) continue;
                List<double> seg = (g.SegmentsMm ?? new double[0]).Select(s => Math.Abs(s) / FT).ToList();
                if (seg.Count % 2 == 1) seg.AddRange(seg.ToList());
                res.Add(new PatternGrid
                {
                    Angle = g.AngleDeg * Math.PI / 180.0, U = g.U / FT, V = g.V / FT, Offset = g.OffsetMm / FT, Shift = g.ShiftMm / FT,
                    Segments = seg.ToArray(),
                });
            }
            return res;
        }

        /// <summary>The filled region type a region type of the markups becomes in Revit.</summary>
        public sealed class RegionSpec
        {
            /// <summary>"PRoW Fill Crosshatch", "PRoW Fill Crosshatch - Opaque", "PRoW Solid Grey 150".</summary>
            public string Name;
            /// <summary>The hatch (Prow.FillPattern.Id) and the name of its Revit pattern; null for one colour all over.</summary>
            public string Pattern, PatternName;
            /// <summary>It hides what is behind it, as on the PDF.</summary>
            public bool Opaque;
            /// <summary>The colour of its lines - black, whatever colour AK marked up in - or of a solid one.</summary>
            public int[] Colour = { 0, 0, 0 };
            /// <summary>A background that is not white (the grey behind S-0031's diagonal hatch); null for white, or none.</summary>
            public int[] Background;
        }

        /// <summary>
        /// A region type of the markups as a Revit type: a hatch becomes a
        /// type named after its pattern, drawn black, with " - Opaque" after
        /// it where AK used it over a background; a colour becomes a solid
        /// type named after the colour. Null where the data names no pattern
        /// it has.
        /// </summary>
        public static RegionSpec SpecOf(Prow.RegionType t, Prow.Styles styles)
        {
            if (t == null || styles == null) return null;
            if (t.FillPattern != null)
            {
                Prow.FillPattern fp = styles.FillPatternOf(t.FillPattern);
                if (fp == null || string.IsNullOrEmpty(fp.Name)) return null;
                int[] bg = Rgb(t.Background);
                bool white = bg == null || (bg[0] == 255 && bg[1] == 255 && bg[2] == 255);
                return new RegionSpec
                {
                    Name = fp.Name + (t.Opaque ? " - Opaque" : ""), Pattern = fp.Id, PatternName = fp.Name, Opaque = t.Opaque,
                    Background = white ? null : bg,
                };
            }
            int[] c = Rgb(t.SolidColour);
            if (c == null) return null;
            return new RegionSpec { Name = "PRoW Solid " + ColourName(c), Colour = c };
        }

        /// <summary>Every Revit type the markups' region types come to, once each, by name.</summary>
        public static List<RegionSpec> Specs(Prow.Styles styles)
        {
            var res = new Dictionary<string, RegionSpec>(StringComparer.OrdinalIgnoreCase);
            if (styles != null)
                foreach (Prow.RegionType t in styles.RegionTypes.Values)
                {
                    RegionSpec s = SpecOf(t, styles);
                    if (s != null && !res.ContainsKey(s.Name)) res[s.Name] = s;
                }
            return res.Values.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>"#c8c8c8" as red, green and blue; null where it is not a colour.</summary>
        public static int[] Rgb(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;
            string h = hex.Trim().TrimStart('#');
            int v;
            if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return null;
            return new[] { (v >> 16) & 255, (v >> 8) & 255, v & 255 };
        }

        private static string ColourName(int[] c)
        {
            if (c[0] == c[1] && c[1] == c[2])
                return c[0] == 0 ? "Black" : c[0] == 255 ? "White" : "Grey " + c[0].ToString(CultureInfo.InvariantCulture);
            return string.Format(CultureInfo.InvariantCulture, "{0:X2}{1:X2}{2:X2}", c[0], c[1], c[2]);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>"B1", "B1 and B2", "B1, B2 and BA".</summary>
        public static string Words(IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            if (names.Count == 1) return names[0];
            return string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
        }

        private static string NameKey(string name) { return (name ?? "").Trim(); }

        private static string Mm(double mm) { return Math.Round(mm).ToString("#,0", CultureInfo.InvariantCulture); }

        private static string Whole(double n) { return Math.Round(n).ToString("0", CultureInfo.InvariantCulture); }

        private static double AngleOf(P d) { return Math.Atan2(d.Y, d.X); }

        /// <summary>An angle between a half turn back and a half turn on.</summary>
        private static double Wrap(double a)
        {
            while (a > Math.PI) a -= 2 * Math.PI;
            while (a <= -Math.PI) a += 2 * Math.PI;
            return a;
        }

        private static P Mean(IEnumerable<P> pts)
        {
            double x = 0, y = 0;
            int n = 0;
            foreach (P p in pts) { x += p.X; y += p.Y; n++; }
            return n == 0 ? new P(0, 0) : new P(x / n, y / n);
        }

        /// <summary>Where two lines cross, each given by two of its points; false where they run side by side.</summary>
        private static bool Meet(P a1, P a2, P b1, P b2, out P at)
        {
            at = new P(0, 0);
            P da = (a2 - a1).Unit, db = (b2 - b1).Unit;
            double cross = da.X * db.Y - da.Y * db.X;
            if (Math.Abs(cross) < SIDE_BY_SIDE) return false;
            P w = b1 - a1;
            double t = (w.X * db.Y - w.Y * db.X) / cross;
            at = a1 + da * t;
            return true;
        }
    }
}
