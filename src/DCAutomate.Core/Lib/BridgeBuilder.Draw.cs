using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    // The drawings: render() of the page - the tiles, the elevation, the plan
    // from below and the section, each a list of shapes as the page's SVG had
    // them, with what a click on each does.
    public sealed partial class BridgeBuilder
    {
        /// <summary>
        /// The words of a text as an SVG shows them: a run of blanks is one
        /// blank and there is none at either end. The page writes
        /// "2400  (4 cross beams between)" with two and the browser shows one;
        /// Text keeps what the page wrote, and whoever draws it asks here.
        /// </summary>
        public static string Shown(string words)
        {
            if (string.IsNullOrEmpty(words)) return "";
            var shown = new StringBuilder(words.Length);
            bool gap = false;
            foreach (char c in words)
            {
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
                {
                    gap = shown.Length > 0;
                    continue;
                }
                if (gap) shown.Append(' ');
                gap = false;
                shown.Append(c);
            }
            return shown.ToString();
        }

        /// <summary>
        /// One shape of a drawing, as the page drew it into its SVG: what it is
        /// ("line", "rect", "polygon", "text"), its attributes by the names
        /// SVG has for them and in the page's order (numbers as numbers), the
        /// words of a text, the tip, and what a click does.
        /// </summary>
        public sealed class Node
        {
            public string Tag;
            public readonly List<KeyValuePair<string, object>> Attrs = new List<KeyValuePair<string, object>>();
            /// <summary>The words of a text.</summary>
            public string Text;
            /// <summary>What shows when the pointer rests on it; null for nothing.</summary>
            public string Title;
            /// <summary>
            /// What a click on it does, given where the click was (in the window);
            /// null when it does nothing. A right click does the same, unless
            /// Menu says otherwise.
            /// </summary>
            public Action<double, double> Click;
            /// <summary>What a right click does where that is not what a click does.</summary>
            public Action<double, double> Menu;
            /// <summary>The key of the member it stands for; null for anything else.</summary>
            public string Member;
            /// <summary>Which drawing it is in: "elev", "plan", "sect" or "v3".</summary>
            public string In;

            public object Get(string name)
            {
                foreach (var kv in Attrs)
                    if (kv.Key == name) return kv.Value;
                return null;
            }

            /// <summary>A number of the shape (x, y, width ...); the default when it has no such attribute.</summary>
            public double D(string name, double dflt = 0)
            {
                object v = Get(name);
                return v is double ? (double)v : dflt;
            }

            public string Str(string name) { return Get(name) as string; }

            /// <summary>Whether its class attribute names the class ("hit", "dim", "lbl", "sel").</summary>
            public bool Is(string cls)
            {
                string all = Str("class");
                return all != null && (" " + all + " ").IndexOf(" " + cls + " ", StringComparison.Ordinal) >= 0;
            }

            /// <summary>setAttribute: a new value in the attribute's place, or a new attribute at the end.</summary>
            public Node Set(string name, object value)
            {
                if (value is int) value = (double)(int)value;
                for (int i = 0; i < Attrs.Count; i++)
                {
                    if (Attrs[i].Key != name) continue;
                    Attrs[i] = new KeyValuePair<string, object>(name, value);
                    return this;
                }
                Attrs.Add(new KeyValuePair<string, object>(name, value));
                return this;
            }
        }

        /// <summary>A drawing: its shapes, back to front, in a box of W by H that is fitted into the room it gets.</summary>
        public sealed class Drawing
        {
            public string Id;
            /// <summary>The SVG's viewBox; 0 by 0 for the 3D view, which is drawn in the window's own pixels.</summary>
            public double W, H;
            public readonly List<Node> Nodes = new List<Node>();
        }

        /// <summary>A tile over the drawings: a figure in bold and what it is.</summary>
        public sealed class Tile
        {
            public string B, Text;
        }

        /// <summary>
        /// Whether the drawings show the design as it stands. False while the
        /// design cannot be laid out: the drawings are then those of the last
        /// design that could, and there is nothing to build.
        /// </summary>
        public bool LaidOut { get; private set; }

        public List<Tile> Tiles { get; private set; }
        /// <summary>What is too small to build, after the tiles in red; null for nothing.</summary>
        public string TilesWarn { get; private set; }
        public Drawing Elev { get; private set; }
        public Drawing Plan { get; private set; }
        public Drawing Sect { get; private set; }

        // ---- svg helpers ----

        /// <summary>el(svg, tag, attrs, text): attributes as name, value, name, value ...; a null value is left out.</summary>
        private static Node El(Drawing d, string tag, object[] attrs, string text = null)
        {
            var e = new Node { Tag = tag, In = d.Id, Text = text };
            for (int i = 0; i + 1 < attrs.Length; i += 2)
            {
                object v = attrs[i + 1];
                if (v == null) continue;
                if (v is int) v = (double)(int)v;
                e.Attrs.Add(new KeyValuePair<string, object>((string)attrs[i], v));
            }
            d.Nodes.Add(e);
            return e;
        }

        private static object[] A(params object[] attrs) { return attrs; }

        private static Node Line(Drawing d, double x1, double y1, double x2, double y2, string color, double w, object[] extra = null)
        {
            Node l = El(d, "line", A("x1", x1, "y1", y1, "x2", x2, "y2", y2, "stroke", color, "stroke-width", w != 0 ? w : 2,
                                    "stroke-linecap", "round"));
            if (extra != null)
                for (int i = 0; i + 1 < extra.Length; i += 2)
                    if (extra[i + 1] != null) l.Set((string)extra[i], extra[i + 1]);
            return l;
        }

        private Node DimH(Drawing d, double x1, double x2, double y, string label, EditSpec onEdit, string title)
        {
            Line(d, x1, y, x2, y, "#333", 1);
            Line(d, x1, y - 5, x1, y + 5, "#333", 1);
            Line(d, x2, y - 5, x2, y + 5, "#333", 1);
            Node t = El(d, "text", A("x", (x1 + x2) / 2, "y", y - 4, "text-anchor", "middle", "font-size", 12,
                                     "class", onEdit != null ? "dim" : "lbl"), label);
            t.Title = title;
            if (onEdit != null) t.Click = (x, yy) => InlineEdit(t, x, yy, onEdit);
            return t;
        }

        private Node DimV(Drawing d, double x, double y1, double y2, string label, EditSpec onEdit, string title, bool right = false)
        {
            Line(d, x, y1, x, y2, "#333", 1);
            Line(d, x - 5, y1, x + 5, y1, "#333", 1);
            Line(d, x - 5, y2, x + 5, y2, "#333", 1);
            Node t = El(d, "text", A("x", right ? x + 6 : x - 6, "y", (y1 + y2) / 2 + 4, "text-anchor", right ? "start" : "end",
                                     "font-size", 12, "class", onEdit != null ? "dim" : "lbl"), label);
            t.Title = title;
            if (onEdit != null) t.Click = (xx, yy) => InlineEdit(t, xx, yy, onEdit);
            return t;
        }

        private Node MemberLine(Drawing d, Bridge.Member m, double x1, double y1, double x2, double y2, string color, double w)
        {
            Node l = Line(d, x1, y1, x2, y2, color, w, A("class", "hit" + (Selected == m.Key ? " sel" : "")));
            l.Member = m.Key;
            l.Title = ROLES[TRole(m)] + " - " + TypeName(TRole(m)) + " - " + Fmt(Len3(m), 2) + " m  (click for the family)";
            l.Click = (x, y) =>
            {
                Selected = m.Key;
                MemberRing(TRole(m), x, y);
                Render();
            };
            return l;
        }

        private static EditSpec Spec(double? value, string unit, Action<double?> set, bool allowBlank = false, string blankLabel = null,
                                     double? min = null)
        {
            return new EditSpec { Value = value, Unit = unit, Set = set, AllowBlank = allowBlank, BlankLabel = blankLabel, Min = min };
        }

        /// <summary>A value typed for a design key that may be left blank: the number, or null.</summary>
        private static object Box(double? v) { return v == null ? null : (object)v.Value; }

        // ---- the drawings ----

        /// <summary>
        /// render(): the tiles and the three drawings again from the design as
        /// it stands, then the 3D view. A design that cannot be laid out
        /// leaves the drawings as they were and says why in the status line.
        /// </summary>
        private void Render()
        {
            HistTouch();
            Res res;
            try { res = MembersOf(); }
            catch (Exception e)
            {
                if (!(e is ValueError || e is InvalidCastException || e is KeyError || e is ArithmeticException)) throw;
                SetStatus("Cannot lay out: Error: " + e.Message);
                LaidOut = false;
                return;
            }
            Model = res;
            LaidOut = true;
            _renders++;
            Bridge.Frame ef = res.Ef;
            List<Bridge.Member> mems = res.Members;
            Bridge.SpanLayout lay = res.Layout;
            JObj nd = res.Nd;
            double half = F.PostSize / 2;
            Func<double, double> baseZ = s => ef.Z0 + ef.Gradient * s;
            var warn = new List<string>();
            if (lay.L < 0.5) warn.Add("panels under 0.5 m");
            if (res.Zt < 1.1) warn.Add("truss under 1.1 m");
            if (res.DeckTl - res.DeckTr < 1.0) warn.Add("deck under 1 m wide");
            double steel = 0;
            foreach (Bridge.Member m in mems)
                if (Array.IndexOf(FRAMING, m.Role) >= 0) steel += Len3(m);
            double fall = ef.Z1 - ef.Z0;
            string grad = Math.Abs(fall) > 1e-6 ? "1:" + Num(Js.Round(Math.Abs(F.Span / fall))) : "level";
            string truss = S(Design.Get("truss"));
            double braceAngle = Bridge.BraceAngle(nd, ef);
            Tiles = new List<Tile>
            {
                new Tile { B = Fmt(F.Span, 3) + " m", Text = "between post pairs" },
                new Tile
                {
                    B = Num(lay.N),
                    Text = "panels of " + Fmt(lay.L, 3) + " m" + (truss == "vierendeel" ? "" : ", diagonals at " + Fmt(braceAngle, 1) + "\u00b0"),
                },
                new Tile
                {
                    B = Fmt(res.Zt - res.Zb, 2) + " m",
                    Text = "truss height, chord line to chord line"
                           + (Design.Get("height_m") == null ? " (top chord at the post top)" : " (posts set to the top chord)"),
                },
                new Tile { B = Num(lay.Bays - 1), Text = "cross beams between the posts" },
                new Tile { B = Num(Js.Round(fall * 1000)) + " mm", Text = "rise (" + grad + ")" },
                new Tile { B = Fmt(res.D1 - res.D0, 2) + " x " + Fmt(res.DeckTl - res.DeckTr, 2) + " m", Text = "deck" },
                new Tile { B = Num(mems.Count), Text = "members, " + Fmt(steel, 1) + " m steel" },
            };
            TilesWarn = warn.Count > 0 ? string.Join("; ", warn) : null;

            Elev = RenderElevation(res, baseZ, half, braceAngle);
            double hw = Math.Max(Math.Max(F.TL + HalfT(), Math.Abs(F.TR - HalfT())), res.Tl) + 0.1;
            Plan = RenderPlan(res, half, hw);
            Sect = RenderSection(res, hw);
            Draw3d();
        }

        private Drawing RenderElevation(Res res, Func<double, double> baseZ, double half, double braceAngle)
        {
            var sv = new Drawing { Id = "elev", W = 1000, H = 390 };
            Bridge.Frame ef = res.Ef;
            List<Bridge.Member> mems = res.Members;
            Bridge.SpanLayout lay = res.Layout;
            const double W = 1000, H = 390, padL = 100, padR = 90, padT = 48, padB = 142;
            double zt = res.Zt, zb = res.Zb;
            double zmin = Math.Min(baseZ(lay.S0), baseZ(lay.S1)) + Math.Min(zb, res.Zu) - 0.2,
                   zmax = Math.Max(baseZ(lay.S0), baseZ(lay.S1)) + Math.Max(zt, F.PostHeight) + 0.2;
            double sx = (W - padL - padR) / lay.Total, sz = (H - padT - padB) / (zmax - zmin);
            Func<double, double> X = s => padL + (s - lay.S0) * sx, Y = z => H - padB - (z - zmin) * sz;
            string truss = S(Design.Get("truss"));
            double deckTop = N(Design.Get("deck_top_offset_m"));
            // posts
            Func<double, double> deckTopAt = s => ef.Z0 + ef.Gradient * s + deckTop;
            foreach (var p in new[]
                     {
                         (s: 0.0, which: "start", key: "level_start_m", level: deckTopAt(res.D0)),
                         (s: F.Span, which: "end", key: "level_end_m", level: deckTopAt(res.D1)),
                     })
            {
                var end = p;
                Node g = El(sv, "rect", A("x", X(end.s - half), "y", Y(baseZ(end.s) + zt), "width", Math.Max(3, 2 * half * sx),
                                         "height", zt * sz, "fill", "var(--post)", "class", "hit"));
                g.Title = end.which + " posts - click the edge for the level";
                g.Click = (x, y) => LevelRing(end.key, end.which, x, y);
                // the end edge: a hit line at the post with the level label
                bool typed = Design.Get(end.key) != null;
                double yl = Y(baseZ(end.s));
                string txt = Fmt(end.level + Shared, 3) + (typed ? " *" : "");
                Node t = El(sv, "text", A("x", X(end.s) + (end.s == 0 ? -8 : 8), "y", yl + 16, "text-anchor", end.s == 0 ? "end" : "start",
                                         "font-size", 12, "class", "dim"), txt);
                t.Title = "floor top at the " + end.which + " end of the deck (its end edge) as a survey level (m). "
                          + (typed ? "Typed - the floor comes out at exactly this here; clear it to go back to the post base."
                                   : "From the post base - click to type a level.");
                t.Click = (x, y) => InlineEdit(t, x, y, Spec(end.level + Shared, "level", v => SetDesign(end.key, Box(v)), true, "posts"));
                Line(sv, X(end.s), yl - 6, X(end.s), yl + 6, "#0b57d0", 2);
            }
            // deck
            Node poly = El(sv, "polygon", A("points", new[]
            {
                X(res.D0), Y(baseZ(res.D0) + res.Zd), X(res.D1), Y(baseZ(res.D1) + res.Zd),
                X(res.D1), Y(baseZ(res.D1) + res.Zu), X(res.D0), Y(baseZ(res.D0) + res.Zu),
            }, "fill", "var(--deck)", "opacity", 0.85, "class", "hit"));
            poly.Title = "Deck - " + TypeName("deck") + " (click for the floor type)";
            poly.Click = (x, y) => MemberRing("deck", x, y);
            foreach (Bridge.Member m in mems)
            {
                if (m.Side == "L" && (m.Role == "top_chord" || m.Role == "bottom_chord" || m.Role == "vertical" || m.Role == "diagonal"
                                      || m.Role == "end_post"))
                {
                    var cp = Bridge.CutPoints(m);
                    if (m.EndCuts != null)       // its line, on to the node
                        Line(sv, X(m.P1.Item1), Y(baseZ(m.P1.Item1) + m.P1.Item3), X(m.P2.Item1), Y(baseZ(m.P2.Item1) + m.P2.Item3),
                             "var(--brace)", 1, A("stroke-dasharray", "4 3", "opacity", 0.8));
                    MemberLine(sv, m, X(cp.a.Item1), Y(baseZ(cp.a.Item1) + cp.a.Item3), X(cp.b.Item1), Y(baseZ(cp.b.Item1) + cp.b.Item3),
                               m.Role == "diagonal" ? "var(--brace)" : "var(--steel)",
                               (m.Role == "top_chord" || m.Role == "bottom_chord") ? 4 : 2.5);
                }
                if (m.Role == "crossbeam")
                    El(sv, "rect", A("x", X(m.P1.Item1) - 3, "y", Y(baseZ(m.P1.Item1) + m.P1.Item3), "width", 6,
                                     "height", Math.Max(3, 0.15 * sz), "fill", "var(--steel)"));
                if ((m.Role == "top_chord" || m.Role == "bottom_chord") && m.Side == "L" && m.I > 0)
                    Line(sv, X(m.P1.Item1), Y(baseZ(m.P1.Item1) + m.P1.Item3) - 7, X(m.P1.Item1), Y(baseZ(m.P1.Item1) + m.P1.Item3) + 7,
                         "#b00020", 1.5);
            }
            // dimensions: span (read only), panel, half panel, height, deck top, bottom chord, extension, splits
            double yd = padT - 30;
            DimH(sv, X(0), X(F.Span), yd, Mm(F.Span) + "  (posts)", null, "distance between the post pairs - fixed by the posts");
            double yp = padT - 12;
            {
                double p0 = lay.Points[0], p1 = lay.Points[1];
                if (truss == "warren" || truss == "warren_verticals")
                    DimH(sv, X(p0), X((p0 + p1) / 2), yp, Mm(lay.L / 2), null, "half panel - the first top node");
                DimH(sv, X(p1), X(Math.Min(lay.Points.Count > 2 ? lay.Points[2] : p1, lay.S1)), yp, Mm(lay.L),
                     Spec(lay.L, "mm", v =>
                     {
                         SetDesign("panel_mode", "length");
                         SetDesign("panel_length_m", Box(v));
                     }), "panel length - click to change (the count follows)");
            }
            Bridge.Member dg0 = mems.FirstOrDefault(m => m.Role == "diagonal" && m.Side == "L" && m.I == 0);
            if (dg0 != null)
            {
                double mid = (dg0.P1.Item1 + dg0.P2.Item1) / 2;
                Node tang = El(sv, "text", A("x", X(mid) + 10, "y", Y(baseZ(mid) + (zb + zt) / 2) + 4, "font-size", 12, "class", "lbl"),
                               Fmt(braceAngle, 1) + "\u00b0");
                tang.Title = "the side diagonals' angle to the horizontal, as laid out - it follows the panel length and the truss height "
                             + "(the end panels too: their nodes are on the post centrelines)";
            }
            DimV(sv, padL - 36, Y(baseZ(lay.S0) + zt), Y(baseZ(lay.S0) + zb), Mm(zt - zb),
                 Spec(zt - zb, "mm", v => SetDesign("height_m", Box(v))),
                 "truss height, bottom chord line to top chord line - click to change; the frame builds up from the bottom chords");
            double xe = X(lay.S1) + 14;
            DimV(sv, xe + 44, Y(baseZ(lay.S1) + Math.Max(res.Zd, 0)), Y(baseZ(lay.S1) + Math.Min(res.Zd, 0)),
                 (res.Zd >= 0 ? "+" : "") + Mm(res.Zd), Spec(res.Zd, "mm", v => SetDesign("deck_top_offset_m", Box(v))),
                 "deck top above the post base - click to change");
            Node tb = El(sv, "text", A("x", X(lay.S0) + 6, "y", Y(baseZ(lay.S0) + Math.Min(zb, res.Zu)) + 16, "font-size", 12, "class", "dim"),
                         "bottom chord " + (zb >= 0 ? "+" : "") + Mm(zb)
                         + (Design.Get("bottom_chord_offset_m") == null ? " (centred on the cross beams)" : ""));
            tb.Title = "the bottom chords' top of steel against the post base (0 = at the post base, the deck top) - click to type another; "
                       + "blank sets it so the chords' centre is at the cross beams' centre";
            tb.Click = (x, y) => InlineEdit(tb, x, y, Spec(zb, "mm", v => SetDesign("bottom_chord_offset_m", Box(v)), true, "cross beams"));
            double clearance = N(Design.Get("brace_end_offset_m"));
            if (truss != "vierendeel")
                DimH(sv, X(half), X(half + clearance), Y(baseZ(half) + zb) - 14, Mm(clearance),
                     Spec(clearance, "mm", v => SetDesign("brace_end_offset_m", Math.Max(0, v.Value))),
                     "end clearance - the end diagonals (and the plan braces at the posts) stop this short of the post faces; their lines "
                     + "still run to the node where the chord meets the post centreline, so every triangle is the same - click to change");
            bool extension = Design.Get("chord_extension_m") != null;
            Func<string, string> endText = role =>
            {
                object m = Design.Get(role + "_end");
                string mode = T(m) ? S(m) : "face";
                return ChordEndName(mode) + (mode == "face" ? ", cutback " + Mm(N(Design.Get(role + "_cutback_m"))) : "")
                       + (extension ? " (overridden by the typed chord extension)" : "");
            };
            const string endsTitle = "where the {0} chords stop at the posts - the post face (less the cutback), the post centre or the far "
                                     + "face (the end of the post) - click to change";
            Node ttc = El(sv, "text", A("x", X(lay.S0) + 120, "y", Y(baseZ(lay.S0) + zt) - 8, "font-size", 12, "class", "dim"),
                          "top chord to the " + endText("top_chord"));
            ttc.Title = endsTitle.Replace("{0}", "top");
            ttc.Click = (x, y) => ChordEndRing("top_chord", x, y);
            Node tcb = El(sv, "text", A("x", X(res.D0), "y", Y(baseZ(res.D0) + Math.Min(zb, res.Zu)) + 44, "font-size", 12, "class", "dim"),
                          "bottom chord to the " + endText("bottom_chord") + " at the posts");
            tcb.Title = endsTitle.Replace("{0}", "bottom");
            tcb.Click = (x, y) => ChordEndRing("bottom_chord", x, y);
            Node tde = El(sv, "text", A("x", X(res.D0), "y", Y(baseZ(res.D0) + Math.Min(zb, res.Zu)) + 30, "font-size", 12, "class", "dim"),
                          "deck end " + (res.D0 <= 0 ? "+" : "") + Mm(-res.D0) + (Design.Get("deck_end_m") == null ? " (post face)" : ""));
            tde.Title = "where the deck ends, past the post centrelines (mm; negative = inside) - blank is the outer face of the posts";
            tde.Click = (x, y) => InlineEdit(tde, x, y, Spec(-res.D0, "mm", v => SetDesign("deck_end_m", Box(v)), true, "face"));
            if (extension)
            {
                // an older design's typed chord extension: it sets both chords' ends, over the chord end settings
                bool intoPosts = lay.S0 < half - 1e-6;
                Node te = El(sv, "text", A("x", X(lay.S0), "y", Y(baseZ(lay.S0) + zt) - 22, "font-size", 12, "class", "dim",
                                          "text-anchor", "start", "style", "fill:#b00020"),
                             "chord extension typed: ext " + Mm(-lay.S0) + (intoPosts ? " - runs " + Mm(half - lay.S0) + " into the posts" : "")
                             + " - overrides the chord ends; click, blank = use them");
                te.Title = "an older design typed a chord extension, which sets both chords' ends - clear it to use the top and bottom "
                           + "chord end settings";
                te.Click = (x, y) => InlineEdit(te, x, y, Spec(-lay.S0, "mm", v => SetDesign("chord_extension_m", Box(v)), true, "chord ends"));
            }
            // chord pieces: a strip per chord - typed lengths from the start, the variable piece (dashed) takes the rest
            foreach (string each in new[] { "top_chord", "bottom_chord" })
            {
                string role = each;
                double y = role == "top_chord" ? H - 112 : H - 66;
                List<double?> list = ChordPieces(role);
                List<(double a, double b)> spans;
                bool bad = false;
                var ce = Bridge.ChordExtent(res.Nd, F, role);
                double split = N(Design.Get(role + "_split_m"));
                try { spans = PieceSpans(ce.a, ce.b, list, split); }
                catch (ValueError)
                {
                    spans = new List<(double a, double b)> { (ce.a, ce.b) };
                    bad = true;
                }
                bool legacy = list.Count == 0 && split > 0;
                El(sv, "text", A("x", padL - 10, "y", y + 14, "text-anchor", "end", "font-size", 11, "class", "lbl"),
                   role == "top_chord" ? "top chord" : "bottom chord");
                for (int index = 0; index < spans.Count; index++)
                {
                    int k = index;
                    bool isVar = list.Count > 0 ? list[k] == null : !legacy;
                    double x1 = X(spans[k].a), x2 = X(spans[k].b), length = spans[k].b - spans[k].a;
                    Node r = El(sv, "rect", A("x", x1 + 1, "y", y, "width", Math.Max(2, x2 - x1 - 2), "height", 22, "rx", 3,
                                             "fill", isVar ? "#eef3fa" : "#dde5ef", "stroke", isVar ? "#0b57d0" : "#8a9bb0",
                                             "stroke-width", 1, "stroke-dasharray", isVar ? "4 3" : null, "class", "hit"));
                    r.Title = isVar
                        ? "variable piece - takes what is left of the chord and stretches or shrinks with it; click its length to set it "
                          + "(the pieces either side give or take the difference equally, none below 500 mm), or the bar for options"
                        : "typed piece - click the length to change it, or the bar for options";
                    Action<double, double> ring = (x, yy) => PieceRing(role, k, list, length, x, yy);
                    r.Click = ring;
                    r.Menu = ring;
                    bool varEditable = isVar && list.Count > 1;
                    Node t = El(sv, "text", A("x", (x1 + x2) / 2, "y", y + 15, "text-anchor", "middle", "font-size", 11,
                                             "class", (isVar && !varEditable) ? "lbl" : "dim", "font-style", isVar ? "italic" : null,
                                             "pointer-events", (x2 - x1) < 24 ? "none" : null),
                                (x2 - x1) < 24 ? "" : Mm(length) + (isVar && list.Count > 0 ? " var" : ""));
                    if (!isVar)
                        t.Click = (x, yy) => InlineEdit(t, x, yy, Spec(length, "mm", v =>
                        {
                            List<double?> l = ChordPieces(role);
                            if (l.Count == 0) return;
                            l[k] = Math.Max(0.001, v.Value);
                            SetPieces(role, l);
                        }));
                    else if (varEditable)
                        t.Click = (x, yy) => InlineEdit(t, x, yy, Spec(length, "mm", v => SetVariableLength(role, v.Value)));
                    else t.Click = ring;
                    t.Menu = ring;
                }
                Node plus = El(sv, "text", A("x", X(lay.S1) + 10, "y", y + 16, "font-size", 15, "class", "dim", "font-weight", "700"), "+");
                plus.Title = "add a split: type the length of a new piece; the variable piece takes the rest";
                plus.Click = (x, yy) => InlineEdit(plus, x, yy, Spec(lay.L, "mm", v => AddPiece(role, v.Value)));
                if (bad)
                    El(sv, "text", A("x", X(lay.S1) + 26, "y", y + 15, "font-size", 11, "fill", "#b00020"), "pieces longer than the chord");
            }
            El(sv, "text", A("x", W - 8, "y", H - 8, "text-anchor", "end", "font-size", 10, "class", "lbl"), "vertical scale x" + Fmt(sz / sx, 1));
            return sv;
        }

        private Drawing RenderPlan(Res res, double half, double hw)
        {
            var pl = new Drawing { Id = "plan", W = 1000, H = 250 };
            List<Bridge.Member> mems = res.Members;
            Bridge.SpanLayout lay = res.Layout;
            const double PW = 1000, PH = 250, pp = 56;
            double psx = (PW - 2 * pp) / lay.Total, psy = (PH - 2 * pp) / (2 * hw);
            Func<double, double> PX = s => pp + (s - lay.S0) * psx, PY = t => PH / 2 - t * psy;
            Node dk = El(pl, "rect", A("x", PX(res.D0), "y", PY(res.DeckTl), "width", (res.D1 - res.D0) * psx,
                                      "height", (res.DeckTl - res.DeckTr) * psy, "fill", "var(--deck)", "class", "hit"));
            dk.Title = "Deck - " + TypeName("deck");
            dk.Click = (x, y) => MemberRing("deck", x, y);
            foreach (var p in new[] { (s: 0.0, t: F.TL), (s: 0.0, t: F.TR), (s: F.Span, t: F.TL), (s: F.Span, t: F.TR) })
                El(pl, "rect", A("x", PX(p.s - half), "y", PY(p.t + HalfT()), "width", Math.Max(3, 2 * half * psx),
                                 "height", Math.Max(3, 2 * HalfT() * psy), "fill", "var(--post)"));
            bool ownEnds = T(Types().Get("end_crossbeam"));
            foreach (Bridge.Member m in mems)
            {
                string c = null;
                double w = 2;
                if (m.Role == "bottom_chord")
                {
                    c = "var(--steel)";
                    w = 4;
                }
                else if (m.Role == "crossbeam" || m.Role == "stringer")
                {
                    c = "var(--steel)";
                    w = m.TypeRole == "end_crossbeam" && ownEnds ? 4 : 2.5;
                }
                else if (m.Role == "bracing") c = "var(--brace)";
                else if (m.Role == "stiffener") c = "var(--stiff)";
                else if (m.Role == "railing")
                {
                    c = "var(--rail)";
                    w = 1.5;
                }
                if (c == null) continue;
                var cq = Bridge.CutPoints(m);
                if (m.EndCuts != null)
                    Line(pl, PX(m.P1.Item1), PY(m.P1.Item2), PX(m.P2.Item1), PY(m.P2.Item2), c, 1, A("stroke-dasharray", "4 3", "opacity", 0.8));
                Node l = MemberLine(pl, m, PX(cq.a.Item1), PY(cq.a.Item2), PX(cq.b.Item1), PY(cq.b.Item2), c, w);
                if (m.Role == "stiffener") l.Set("stroke-dasharray", "6 4");
            }
            if (lay.Stations.Count > 1)
            {
                Node tb2 = DimH(pl, PX(lay.Stations[0]), PX(lay.Stations[1]), pp - 14,
                                Mm(lay.B) + "  (" + Num(lay.Bays - 1) + " cross beams between)",
                                Spec(lay.Bays - 1, "n", v => SetDesign("plan_bays", v.Value + 1), min: 0),
                                "cross beams between the end ones, spread equally - click to type how many (blank in Settings follows the "
                                + "truss panels)");
                tb2.Set("text-anchor", "start");
                tb2.Set("x", PX(lay.Stations[0]));
            }
            DimV(pl, pp - 12, PY(res.DeckTl), PY(res.DeckTr), Mm(res.DeckTl - res.DeckTr), null, "deck width - set by the posts and the clearance");
            List<double> sls = Bridge.StiffenerPositions(res.Nd, F);
            string mode = S(Design.Get("stiffener_mode"));
            if (sls.Count > 0)
            {
                double sA = sls.Count > 1 ? sls[0] : res.DeckTl, sB = sls.Count > 1 ? sls[1] : sls[0];
                DimV(pl, PW - pp + 16, PY(sA), PY(sB), Mm(sA - sB) + (mode == "count" ? " (" + Num(sls.Count) + " across)" : ""),
                     Spec(sA - sB, "mm", v =>
                     {
                         Design["stiffener_mode"] = "spacing";
                         SetDesign("stiffener_spacing_m", Math.Max(0, v.Value));
                     }),
                     "stiffener spacing, line to line - click to type it (exact; the set is centred on the floor, as many lines as fit)", true);
            }
            double clearance = N(Design.Get("deck_clearance_m"));
            Node cl = El(pl, "text", A("x", PX(res.D0) + 6, "y", PY(res.DeckTl) + 14, "font-size", 11, "class", "dim"), "clearance " + Mm(clearance));
            cl.Click = (x, y) => InlineEdit(cl, x, y, Spec(clearance, "mm", v => SetDesign("deck_clearance_m", Math.Max(0, v.Value))));
            object bays = Design.Get("brace_bays"), stringers = Design.Get("stringers_across");
            string bracing = S(Design.Get("bracing"));
            El(pl, "text", A("x", PW / 2, "y", PH - 6, "text-anchor", "middle", "font-size", 11, "class", "lbl"),
               Num(mems.Count(m => m.Role == "crossbeam")) + " cross beams - "
               + (bracing == "zigzag" ? "single diagonals over " + (T(bays) ? S(bays) : "1") + (N(bays) == 1 && bays != null && !(bays is bool) && !(bays is string) ? " bay" : " bays")
                                      : bracing + " bracing")
               + " - " + (T(stringers) ? S(stringers) + " beams between per bay - " : "")
               + Num(mems.Count(m => m.Role == "stiffener")) + " stiffeners"
               + (sls.Count > 0 ? " (" + Num(sls.Count) + " across" + (mode == "spacing" ? " at " + Mm(N(Design.Get("stiffener_spacing_m"))) : "") + ")" : "")
               + " - railing " + TypeName("railing"));
            return pl;
        }

        private Drawing RenderSection(Res res, double hw)
        {
            var se = new Drawing { Id = "sect", W = 600, H = 300 };
            List<Bridge.Member> mems = res.Members;
            const double SW = 600, SH = 300, sp = 56;
            double zt = res.Zt, zb = res.Zb;
            double ztop = Math.Max(zt, F.PostHeight) + 0.25, zbot = Math.Min(zb, res.Zu) - 0.3;
            double ss = Math.Min((SW - 2 * sp) / (2 * hw + 0.6), (SH - 2 * sp) / (ztop - zbot));
            Func<double, double> SX = t => SW / 2 - t * ss, SY = z => SH - sp - (z - zbot) * ss;
            double floor = N(Design.Get("floor_thickness_m"));
            foreach (double t in new[] { F.TL, F.TR })
            {
                Node g = El(se, "rect", A("x", SX(t + HalfT()), "y", SY(zt), "width", Math.Max(3, 2 * HalfT() * ss), "height", zt * ss,
                                         "fill", "var(--post)"));
                g.Title = "post - the side frames sit on the post centre points";
            }
            Node dks = El(se, "rect", A("x", SX(res.DeckTl), "y", SY(res.Zd), "width", (res.DeckTl - res.DeckTr) * ss,
                                       "height", Math.Max(2, floor * ss), "fill", "var(--deck)", "stroke", "#a08a60", "class", "hit"));
            dks.Title = "Deck - " + TypeName("deck") + " - " + Mm(floor) + " mm";
            dks.Click = (x, y) => MemberRing("deck", x, y);
            Bridge.Member brc = mems.FirstOrDefault(m => m.Role == "bracing");
            if (brc != null)
            {
                double zbr = brc.P1.Item3;
                Node bl = Line(se, SX(res.Tl), SY(zbr), SX(res.Tr), SY(zbr), "var(--brace)", 2, A("stroke-dasharray", "6 4", "class", "hit"));
                object depth = Design.Get("bottom_chord_depth_m");
                bl.Title = "Plan bracing - its centreline at the bottom chords' centre ("
                           + (T(depth) ? Mm(N(depth)) + " deep) " : "section depth unknown, so at the chord line) ") + "- " + TypeName("bracing");
                bl.Click = (x, y) => MemberRing("bracing", x, y);
            }
            Bridge.Member cbm = mems.FirstOrDefault(m => m.Role == "crossbeam" && string.IsNullOrEmpty(m.TypeRole))
                                ?? mems.FirstOrDefault(m => m.Role == "crossbeam");
            if (cbm != null)
            {
                Node cbr = El(se, "rect", A("x", SX(res.Tl), "y", SY(res.Zu), "width", (res.Tl - res.Tr) * ss, "height", 0.18 * ss,
                                           "fill", "var(--steel)", "class", "hit"));
                cbr.Title = "Cross beam - " + TypeName("crossbeam") + " - top on the floor underside";
                cbr.Click = (x, y) => MemberRing("crossbeam", x, y);
            }
            foreach (Bridge.Member m in mems.Where(m => m.Role == "stringer" && m.I == 0))
            {
                Node r = El(se, "rect", A("x", SX(m.P1.Item2) - 7, "y", SY(res.Zu), "width", 14, "height", 0.18 * ss, "fill", "var(--steel)",
                                         "class", "hit"));
                r.Title = "Beam between cross beams - " + TypeName("stringer");
                r.Click = (x, y) => MemberRing("stringer", x, y);
            }
            foreach (Bridge.Member m in mems.Where(m => m.Role == "stiffener" && m.I == 0))
            {
                Node r = El(se, "rect", A("x", SX(m.P1.Item2) - 3, "y", SY(res.Zu), "width", 6, "height", 0.1 * ss, "fill", "var(--stiff)",
                                         "class", "hit"));
                r.Title = "Deck stiffener - " + TypeName("stiffener");
                r.Click = (x, y) => MemberRing("stiffener", x, y);
            }
            for (int i = 0; i < 2; i++)
            {
                double t = i == 0 ? res.Tl : res.Tr;
                string side = i == 0 ? "L" : "R";
                Bridge.Member vl = mems.FirstOrDefault(m => m.Role == "vertical" && m.Side == side)
                                   ?? mems.FirstOrDefault(m => m.Role == "diagonal" && m.Side == side);
                if (vl != null) MemberLine(se, vl, SX(t), SY(zb), SX(t), SY(zt), "var(--steel)", 4);
                Bridge.Member tc = mems.FirstOrDefault(m => m.Role == "top_chord" && m.Side == side),
                              bc = mems.FirstOrDefault(m => m.Role == "bottom_chord" && m.Side == side);
                if (tc != null)
                {
                    Node r1 = El(se, "rect", A("x", SX(t) - 8, "y", SY(zt) - 8, "width", 16, "height", 16, "fill", "var(--steel)",
                                              "class", "hit" + (Selected == tc.Key ? " sel" : ""),
                                              "stroke", Selected == tc.Key ? "var(--sel)" : "none", "stroke-width", 2));
                    r1.Member = tc.Key;
                    r1.Title = "Top chord - " + TypeName("top_chord");
                    r1.Click = (x, y) =>
                    {
                        Selected = tc.Key;
                        MemberRing("top_chord", x, y);
                        Render();
                    };
                }
                if (bc != null)
                {
                    Node r2 = El(se, "rect", A("x", SX(t) - 8, "y", SY(zb) - 8, "width", 16, "height", 16, "fill", "var(--steel)",
                                              "class", "hit", "stroke", Selected == bc.Key ? "var(--sel)" : "none", "stroke-width", 2));
                    r2.Member = bc.Key;
                    r2.Title = "Bottom chord - " + TypeName("bottom_chord");
                    r2.Click = (x, y) =>
                    {
                        Selected = bc.Key;
                        MemberRing("bottom_chord", x, y);
                        Render();
                    };
                }
            }
            List<Bridge.Member> rails = mems.Where(m => m.Role == "railing").ToList();
            foreach (Bridge.Member m in rails)
            {
                Node rl = Line(se, SX(m.P1.Item2), SY(res.Zd), SX(m.P1.Item2), SY(res.Zd + 1.1), "var(--rail)", 3, A("class", "hit"));
                rl.Title = "Railing - " + TypeName("railing");
                rl.Click = (x, y) => MemberRing("railing", x, y);
            }
            DimV(se, SX(res.Tl) + 26, SY(zt), SY(zb), Mm(zt - zb), Spec(zt - zb, "mm", v => SetDesign("height_m", Box(v))),
                 "truss height - click to change", true);
            DimH(se, SX(res.Tl), SX(res.Tr), SY(zt) - 18, Mm(res.Tl - res.Tr) + " (post centres)", null, "side frames on the post centres");
            DimH(se, SX(res.DeckTl), SX(res.DeckTr), SY(res.Zd) + 48 + Math.Max(2, floor * ss), Mm(res.DeckTl - res.DeckTr) + "  deck", null,
                 "deck width");
            List<double> sls2 = Bridge.StiffenerPositions(res.Nd, F);
            if (sls2.Count > 0)
            {
                double ySd = SY(res.Zu) + 0.1 * ss + 14;
                DimH(se, SX(res.DeckTl), SX(sls2[0]), ySd, Mm(res.DeckTl - sls2[0]), null,
                     "deck edge to the first stiffener (the set is centred on the floor)");
                if (sls2.Count > 1)
                    DimH(se, SX(sls2[0]), SX(sls2[1]), ySd, Mm(sls2[0] - sls2[1]),
                         Spec(sls2[0] - sls2[1], "mm", v =>
                         {
                             Design["stiffener_mode"] = "spacing";
                             SetDesign("stiffener_spacing_m", Math.Max(0, v.Value));
                         }), "stiffener spacing, line to line - click to type it");
            }
            if (rails.Count == 2)
            {
                double a = rails[0].P1.Item2, b = rails[1].P1.Item2, rw = Math.Abs(a - b);
                DimH(se, SX(Math.Max(a, b)), SX(Math.Min(a, b)), SY(res.Zd + 1.1) - 10,
                     Mm(rw) + " railing to railing" + (T(Design.Get("railing_width_m")) ? "" : " (deck less inset)"),
                     Spec(rw, "mm", v => SetDesign("railing_width_m", v == null ? null : (object)Math.Max(0.1, v.Value)), true, "deck"),
                     "railing width, centred on the bridge centreline - click to type it; blank follows the deck edges less the inset");
            }
            else
            {
                var rp0 = Bridge.RailingPositions(res.Nd, F);
                foreach (double tg in new[] { rp0.left, rp0.right })
                {
                    Node gl = Line(se, SX(tg), SY(res.Zd), SX(tg), SY(res.Zd + 1.1), "#9aa", 2, A("stroke-dasharray", "5 4", "class", "hit"));
                    gl.Title = "no railing - click to choose a railing type (hosted on the deck)";
                    gl.Click = (x, y) => FamilyPop("railing", x, y);
                }
                Node gt = El(se, "text", A("x", SX(0), "y", SY(res.Zd + 1.1) - 8, "text-anchor", "middle", "font-size", 11, "class", "dim"),
                             "no railing - click to choose");
                gt.Click = (x, y) => FamilyPop("railing", x, y);
            }
            double inset = N(Design.Get("railing_inset_m"));
            Node rt = El(se, "text", A("x", SW - 8, "y", SH - 8, "text-anchor", "end", "font-size", 11, "class", "dim"), "railing inset " + Mm(inset));
            rt.Click = (x, y) => InlineEdit(rt, x, y, Spec(inset, "mm", v => SetDesign("railing_inset_m", Math.Max(0, v.Value))));
            El(se, "text", A("x", 8, "y", SH - 8, "font-size", 11, "class", "lbl"),
               "floor " + Mm(floor) + " mm - cross beam top at " + (res.Zu >= 0 ? "+" : "") + Mm(res.Zu));
            return se;
        }
    }
}
