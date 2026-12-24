using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// Bridge Builder - the script of pyMEP's builder page
    /// (content/bridge/bridge_builder.html) as a class, for the window that
    /// took the page's place (DCAutomate.UI.BridgeBuilderWindow). Everything
    /// the page did is here and nothing of how a window shows it: the design
    /// and what changes it, the drawings as lists of shapes with what a
    /// click on each does, the ring of choices, the box a value is typed in,
    /// the family and settings panels, the 3D view's camera, undo and redo,
    /// and the design file.
    ///
    /// It follows the page statement for statement, and says so in the page's
    /// own names (render, setDesign, memberRing ...), so the two can be read
    /// side by side; tests/DCAutomate.Tests/BridgeBuilderTests.cs holds it to
    /// what the page itself answers in a browser (tools/bridge/builder_golden.js).
    /// One thing is not the page's: the geometry. The page carried a copy of
    /// lib/pymep_bridge.py's maths in JavaScript; here the drawings stand on
    /// Bridge itself, so what is drawn is what Build makes.
    ///
    /// Numbers are written the way the page wrote them (Js), not the way
    /// Python does: the page ran in a browser.
    /// </summary>
    public sealed partial class BridgeBuilder
    {
        // =================================================================
        // the page's constants
        // =================================================================

        /// <summary>DEFAULTS, in the page's order: a design file lists its values in it.</summary>
        public static JObj Defaults()
        {
            return new JObj
            {
                { "truss", "warren" }, { "panel_mode", "length" }, { "brace_angle_deg", 55L }, { "panel_length_m", 2.5 },
                { "panels", 9L }, { "height_m", null }, { "level_start_m", null }, { "level_end_m", null },
                { "truss_plane", "centre" }, { "bottom_chord_offset_m", null }, { "bottom_chord_cutback_m", 0.01 },
                { "top_chord_cutback_m", 0.01 }, { "top_chord_end", "face" }, { "bottom_chord_end", "face" },
                { "crossbeam_depth_m", 0L }, { "top_chord_split_m", 0L }, { "bottom_chord_split_m", 0L },
                { "top_chord_pieces", new JArr() }, { "bottom_chord_pieces", new JArr() }, { "chord_extension_m", null },
                { "brace_end_offset_m", 0.15 }, { "end_posts", false }, { "deck_top_offset_m", 0L }, { "deck_end_m", null },
                { "deck_clearance_m", 0.01 }, { "floor_thickness_m", 0.006 }, { "bottom_chord_depth_m", 0L },
                { "plan_bays", null }, { "bracing", "zigzag" }, { "brace_bays", 2L }, { "split_x", true },
                { "brace_mirror_span", false }, { "brace_mirror_across", false }, { "stringers_across", 0L },
                { "stiffener_mode", "spacing" }, { "stiffener_spacing_m", 0.5 }, { "stiffeners_across", 1L },
                { "stiffener_gap_m", 0.1 }, { "railing_inset_m", 0.1 }, { "railing_width_m", null },
                { "types", new JObj() }, { "level", null },
            };
        }

        /// <summary>TRUSSES: the truss types, as the list in the header names them.</summary>
        public static readonly string[][] TRUSSES =
        {
            new[] { "warren", "Warren - top nodes at mid-panel (as the drawing)" },
            new[] { "warren_verticals", "Warren with verticals" },
            new[] { "pratt", "Pratt" }, new[] { "howe", "Howe" }, new[] { "x", "X braced" }, new[] { "vierendeel", "Vierendeel" },
        };

        /// <summary>ROLES: what each kind of member is called.</summary>
        public static readonly Dictionary<string, string> ROLES = new Dictionary<string, string>
        {
            { "top_chord", "Top chord" }, { "bottom_chord", "Bottom chord" }, { "end_post", "End post" },
            { "vertical", "Vertical" }, { "diagonal", "Diagonal" }, { "crossbeam", "Cross beam" },
            { "end_crossbeam", "End cross beam" }, { "bracing", "Plan bracing" },
            { "stringer", "Beam between cross beams" }, { "stiffener", "Deck stiffener" }, { "railing", "Railing" },
            { "deck", "Deck" }, { "post", "Post" },
        };

        /// <summary>FRAMING: the roles that take a structural framing type.</summary>
        public static readonly string[] FRAMING =
        {
            "top_chord", "bottom_chord", "end_post", "vertical", "diagonal", "crossbeam", "bracing", "stringer",
        };

        /// <summary>CHORD_ENDS: where a chord can stop at the posts.</summary>
        public static readonly string[][] CHORD_ENDS =
        {
            new[] { "face", "post face" }, new[] { "centre", "post centre" }, new[] { "outer", "far face (end of the post)" },
        };

        /// <summary>MIN_PIECE: the shortest a neighbour is cut to when the variable piece is resized.</summary>
        public const double MIN_PIECE = 0.5;

        // =================================================================
        // JavaScript's values
        // =================================================================

        /// <summary>Whether JavaScript takes the value for true: not null, false, 0, NaN or "".</summary>
        internal static bool T(object v)
        {
            if (v == null) return false;
            if (v is bool) return (bool)v;
            var s = v as string;
            if (s != null) return s.Length > 0;
            if (v is long) return (long)v != 0;
            if (v is int) return (int)v != 0;
            if (v is double) { double d = (double)v; return d != 0 && !double.IsNaN(d); }
            return true;
        }

        /// <summary>The value as JavaScript's number: null is 0, a text is read, anything else is not a number.</summary>
        internal static double N(object v)
        {
            if (v == null) return 0;
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1 : 0;
            var s = v as string;
            if (s != null) return Js.Trim(s).Length == 0 ? 0 : Js.Number(s);
            return double.NaN;
        }

        /// <summary>String(value).</summary>
        internal static string S(object v)
        {
            if (v == null) return "null";
            var s = v as string;
            if (s != null) return s;
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is long) return ((long)v).ToString(CultureInfo.InvariantCulture);
            if (v is int) return ((int)v).ToString(CultureInfo.InvariantCulture);
            if (v is double) return Js.Str((double)v);
            var a = v as JArr;
            if (a != null) return string.Join(",", a.Select(x => x == null ? "" : S(x)));
            return "[object Object]";
        }

        /// <summary>String(object[key]): "undefined" where the object has no such key.</summary>
        private static string SU(JObj o, string key)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) ? S(v) : "undefined";
        }

        /// <summary>A number as JavaScript writes it into a text ("9", "2.5").</summary>
        internal static string Num(double v) { return Js.Str(v); }

        /// <summary>fmt(v, dp): the value rounded to so many decimals, with all of them written.</summary>
        public static string Fmt(double v, int dp)
        {
            double p = Math.Pow(10, dp);
            return Js.ToFixed(Js.Round(v * p) / p, dp);
        }

        /// <summary>mm(v): metres as whole millimetres.</summary>
        public static string Mm(double v) { return Js.Str(Js.Round(v * 1000)); }

        /// <summary>parseFloat: the number a text starts with; NaN when it starts with none.</summary>
        internal static double ParseFloat(string text)
        {
            string t = text ?? "";
            int i = 0, n = t.Length;
            while (i < n && Js.IsSpace(t[i])) i++;
            int start = i;
            if (i < n && (t[i] == '+' || t[i] == '-')) i++;
            if (string.CompareOrdinal(t, i, "Infinity", 0, 8) == 0)
                return t[start] == '-' ? double.NegativeInfinity : double.PositiveInfinity;
            int digits = 0;
            while (i < n && t[i] >= '0' && t[i] <= '9') { i++; digits++; }
            if (i < n && t[i] == '.')
            {
                int j = i + 1, frac = 0;
                while (j < n && t[j] >= '0' && t[j] <= '9') { j++; frac++; }
                if (digits + frac > 0) { i = j; digits += frac; }
            }
            if (digits == 0) return double.NaN;
            if (i < n && (t[i] == 'e' || t[i] == 'E'))
            {
                int j = i + 1;
                if (j < n && (t[j] == '+' || t[j] == '-')) j++;
                int exp = 0;
                while (j < n && t[j] >= '0' && t[j] <= '9') { j++; exp++; }
                if (exp > 0) i = j;
            }
            return Js.Number(t.Substring(start, i - start));
        }

        /// <summary>parseInt(text, 10): the whole number a text starts with; NaN when it starts with none.</summary>
        internal static double ParseInt(string text)
        {
            string t = text ?? "";
            int i = 0, n = t.Length;
            while (i < n && Js.IsSpace(t[i])) i++;
            bool neg = false;
            if (i < n && (t[i] == '+' || t[i] == '-')) { neg = t[i] == '-'; i++; }
            int start = i;
            double v = 0;
            while (i < n && t[i] >= '0' && t[i] <= '9') { v = v * 10 + (t[i] - '0'); i++; }
            if (i == start) return double.NaN;
            return neg ? -v : v;
        }

        /// <summary>
        /// What a number box of the page hands its script: the text when the
        /// browser takes it for a number, else nothing at all. Chromium's rule,
        /// which is not quite HTML's: it starts with a digit, a minus or a
        /// point, does not end in a point, and reads as a finite number from
        /// end to end ("1.e2" does, "5." and "+3" do not). Spaces around it are
        /// dropped first - a browser's number box cannot hold any, a text box
        /// of the window can.
        /// </summary>
        public static string NumberBox(string typed)
        {
            string t = (typed ?? "").Trim();
            int i = 0, n = t.Length;
            if (n == 0) return "";
            char first = t[0];
            if (first != '-' && first != '.' && !(first >= '0' && first <= '9')) return "";
            if (t[n - 1] == '.') return "";
            if (t[i] == '-') i++;
            int digits = 0;
            while (i < n && t[i] >= '0' && t[i] <= '9') { i++; digits++; }
            if (i < n && t[i] == '.')
            {
                i++;
                while (i < n && t[i] >= '0' && t[i] <= '9') { i++; digits++; }
            }
            if (digits == 0) return "";
            if (i < n && (t[i] == 'e' || t[i] == 'E'))
            {
                i++;
                if (i < n && (t[i] == '+' || t[i] == '-')) i++;
                int exp = 0;
                while (i < n && t[i] >= '0' && t[i] <= '9') { i++; exp++; }
                if (exp == 0) return "";
            }
            if (i != n) return "";
            double v = ParseFloat(t);
            return double.IsNaN(v) || double.IsInfinity(v) ? "" : t;
        }

        /// <summary>JSON.parse(JSON.stringify(value)): a copy all the way down.</summary>
        internal static object Clone(object v)
        {
            var o = v as JObj;
            if (o != null)
            {
                var c = new JObj();
                foreach (var kv in o) c[kv.Key] = Clone(kv.Value);
                return c;
            }
            var a = v as JArr;
            if (a != null)
            {
                var c = new JArr();
                foreach (object x in a) c.Add(Clone(x));
                return c;
            }
            return v;
        }

        /// <summary>
        /// JSON.stringify(value, null, indent): the keys in their own order,
        /// numbers as JavaScript writes them, text with only what JSON must
        /// escape escaped. indent 0 is the one-line form.
        /// </summary>
        public static string JsJson(object value, int indent = 0)
        {
            var sb = new StringBuilder();
            WriteJson(sb, value, indent, 0);
            return sb.ToString();
        }

        private static void WriteJson(StringBuilder sb, object v, int indent, int level)
        {
            if (v == null) { sb.Append("null"); return; }
            var s = v as string;
            if (s != null) { WriteJsonText(sb, s); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is long || v is int) { sb.Append(S(v)); return; }
            if (v is double)
            {
                double d = (double)v;
                sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : Js.Str(d));
                return;
            }
            var a = v as JArr;
            if (a != null)
            {
                if (a.Count == 0) { sb.Append("[]"); return; }
                sb.Append('[');
                for (int i = 0; i < a.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Break(sb, indent, level + 1);
                    WriteJson(sb, a[i], indent, level + 1);
                }
                Break(sb, indent, level);
                sb.Append(']');
                return;
            }
            var o = v as JObj;
            if (o != null)
            {
                if (o.Count == 0) { sb.Append("{}"); return; }
                sb.Append('{');
                bool first = true;
                foreach (var kv in o)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Break(sb, indent, level + 1);
                    WriteJsonText(sb, kv.Key);
                    sb.Append(indent > 0 ? ": " : ":");
                    WriteJson(sb, kv.Value, indent, level + 1);
                }
                Break(sb, indent, level);
                sb.Append('}');
                return;
            }
            sb.Append("null");
        }

        private static void Break(StringBuilder sb, int indent, int level)
        {
            if (indent <= 0) return;
            sb.Append('\n').Append(' ', indent * level);
        }

        private static void WriteJsonText(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        bool lone = (char.IsHighSurrogate(c) && !(i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])))
                                    || (char.IsLowSurrogate(c) && !(i > 0 && char.IsHighSurrogate(s[i - 1])));
                        if (c < ' ' || lone) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // =================================================================
        // state
        // =================================================================

        /// <summary>DATA: what the model gave - the frame, the types, the levels, the design to start from.</summary>
        public JObj Data { get; private set; }
        /// <summary>F: the frame from the posts.</summary>
        public Bridge.Frame F { get; private set; }
        /// <summary>SHARED: internal z + SHARED = survey level.</summary>
        public double Shared { get; private set; }
        /// <summary>design: every value of the bridge, by its key in the design file.</summary>
        public JObj Design { get; private set; }
        /// <summary>selected: the key of the member picked out in red; null for none.</summary>
        public string Selected { get; private set; }
        /// <summary>model: members(design) of the last render that could be laid out.</summary>
        public Res Model { get; private set; }
        /// <summary>The name in the header's box.</summary>
        public string Name { get; set; }
        /// <summary>The line at the right of the header, and whether it is a warning (red).</summary>
        public string Status { get; private set; }
        public bool StatusWarn { get; private set; }

        /// <summary>
        /// Something changed that a window shows - raised once after each
        /// thing done to the builder, however much it changed.
        /// </summary>
        public event Action Changed;
        /// <summary>"Truss type..." was chosen in a ring: the list in the header takes the keyboard.</summary>
        public event Action TrussWanted;

        /// <summary>
        /// Runs something after so many milliseconds and gives back what calls
        /// it off - the window's timer. Without one a change waits for Settle
        /// to become a step of undo.
        /// </summary>
        public Func<int, Action, Action> Later;

        private int _depth;
        /// <summary>How often the drawings were drawn again.</summary>
        private int _renders;

        /// <summary>
        /// Everything done to the builder from outside goes through here: a
        /// design that cannot be laid out says so in the status line and is
        /// never thrown at the window, and Changed is raised once at the end.
        /// </summary>
        private void Do(Action what)
        {
            _depth++;
            try { what(); }
            catch (ValueError ex) { SetStatus("Cannot lay out: Error: " + ex.Message); }
            finally
            {
                _depth--;
                if (_depth == 0)
                {
                    Action changed = Changed;
                    if (changed != null) changed();
                }
            }
        }

        private void SetStatus(string text, bool warn = false)
        {
            Status = text ?? "";
            StatusWarn = warn;
        }

        // =================================================================
        // the frame from the posts
        // =================================================================

        private static double FrameNumber(JObj f, string key)
        {
            object v;
            return f != null && f.TryGetValue(key, out v) ? N(v) : 0.0;
        }

        /// <summary>F: DATA.frame, or the page's own made-up one when there is no data.</summary>
        private static Bridge.Frame FrameOf(JObj data)
        {
            JObj f = data != null ? data.Get("frame") as JObj : null;
            var res = new Bridge.Frame();
            if (f == null)
            {
                res.Span = 22.5; res.TL = 1.5; res.TR = -1.5; res.PostSize = 0.2; res.PostHeight = 1.8;
                res.Z0 = 0; res.Z1 = 0; res.Gradient = 0; res.Origin = (0, 0);
            }
            else
            {
                res.Span = FrameNumber(f, "span"); res.TL = FrameNumber(f, "tL"); res.TR = FrameNumber(f, "tR");
                res.PostSize = FrameNumber(f, "post_size"); res.PostSizeT = FrameNumber(f, "post_size_t");
                res.PostHeight = FrameNumber(f, "post_height"); res.Z0 = FrameNumber(f, "z0"); res.Z1 = FrameNumber(f, "z1");
                res.Angle = FrameNumber(f, "angle"); res.Gradient = FrameNumber(f, "gradient");
                res.PostFrom = f.Get("post_from") as string;
                var origin = f.Get("origin") as JArr;
                if (origin != null && origin.Count >= 2) res.Origin = (N(origin[0]), N(origin[1]));
            }
            res.U = (Math.Cos(res.Angle), Math.Sin(res.Angle));
            res.V = (-Math.Sin(res.Angle), Math.Cos(res.Angle));
            return res;
        }

        /// <summary>halfT(): the posts' half size across the bridge.</summary>
        private double HalfT() { return Bridge.PostHalfT(F); }

        // =================================================================
        // the members of a design
        // =================================================================

        /// <summary>What members(design) gives: the members, and the measures the drawings stand on.</summary>
        public sealed class Res
        {
            /// <summary>The design as Build reads it (Bridge.NormalizeDesign), and the frame with its typed levels in.</summary>
            public JObj Nd;
            public Bridge.Frame Ef;
            public List<Bridge.Member> Members;
            public Bridge.SpanLayout Layout;
            /// <summary>planes: t of the left and of the right side frame.</summary>
            public double Tl, Tr;
            /// <summary>deck: d0, d1 along the span, tr and tl across.</summary>
            public double D0, D1, DeckTr, DeckTl;
            /// <summary>zt top chord, zb bottom chord, zd deck top, zu floor underside - against the post-base line.</summary>
            public double Zt, Zb, Zd, Zu;
        }

        private static List<double?> PieceList(object value)
        {
            var list = new List<double?>();
            var a = value as JArr;
            if (a == null) return list;
            foreach (object v in a) list.Add(v == null ? (double?)null : N(v));
            return list;
        }

        /// <summary>
        /// pieceSpans: typed lengths from the start, the null piece takes the
        /// rest (it stretches and shrinks with the chord) - in the page's words
        /// when they do not fit.
        /// </summary>
        private static List<(double a, double b)> PieceSpans(double s0, double s1, List<double?> list, double maxLen)
        {
            if (list == null || list.Count == 0) return Bridge.Pieces(s0, s1, maxLen);
            double total = s1 - s0, fixedLen = 0;
            foreach (double? v in list) if (v != null) fixedLen += v.Value;
            double rest = total - fixedLen;
            if (rest <= 1e-6)
                throw new ValueError("the typed chord pieces (" + Fmt(fixedLen, 3) + " m) leave nothing for the variable piece of a "
                                     + Fmt(total, 3) + " m chord");
            var res = new List<(double a, double b)>();
            double s = s0;
            foreach (double? v in list)
            {
                double step = v == null ? rest : v.Value;
                res.Add((s, s + step));
                s += step;
            }
            res[res.Count - 1] = (res[res.Count - 1].a, s1);
            return res;
        }

        /// <summary>The design as Build will read it; ValueError where a value cannot work.</summary>
        private JObj Nd() { return Bridge.NormalizeDesign(Design); }

        /// <summary>chordExtent(design, role): where a chord runs from and to.</summary>
        private (double a, double b) ChordExtent(string role) { return Bridge.ChordExtent(Nd(), F, role); }

        /// <summary>
        /// members(design). The stiffeners are left out while no stiffener type
        /// is chosen, as the page left them out (Build skips them the same way,
        /// for want of a type to place).
        /// </summary>
        private Res MembersOf()
        {
            JObj nd = Nd();
            foreach (string role in new[] { "top_chord", "bottom_chord" })
            {
                var ce = Bridge.ChordExtent(nd, F, role);
                PieceSpans(ce.a, ce.b, PieceList(Design.Get(role + "_pieces")), N(Design.Get(role + "_split_m")));
            }
            Bridge.Frame ef = Bridge.EffectiveFrame(nd, F, Shared);
            var res = new Res { Nd = nd, Ef = ef };
            res.Members = Bridge.Members(nd, ef);
            object stiffener = Types().Get("stiffener");
            if (!T(stiffener) || S(stiffener) == "none") res.Members.RemoveAll(m => m.Role == "stiffener");
            res.Layout = Bridge.Layout(nd, ef);
            var planes = Bridge.Planes(nd, ef);
            res.Tl = planes.tl;
            res.Tr = planes.tr;
            var deck = Bridge.DeckExtent(nd, ef);
            res.D0 = deck.d0; res.D1 = deck.d1; res.DeckTr = deck.tRight; res.DeckTl = deck.tLeft;
            res.Zt = Bridge.Height(nd, ef);
            res.Zb = Bridge.BottomChordLevel(nd);
            res.Zd = N(nd["deck_top_offset_m"]);
            res.Zu = res.Zd - N(nd["floor_thickness_m"]);
            return res;
        }

        /// <summary>tRole(m): the role whose family type the member takes.</summary>
        private static string TRole(Bridge.Member m) { return Bridge.TypeRole(m); }

        /// <summary>len3(m): the length of the member's line, node to node.</summary>
        private static double Len3(Bridge.Member m)
        {
            double dx = m.P1.Item1 - m.P2.Item1, dy = m.P1.Item2 - m.P2.Item2, dz = m.P1.Item3 - m.P2.Item3;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // =================================================================
        // the types the model has
        // =================================================================

        /// <summary>design.types: which family type each role takes.</summary>
        private JObj Types()
        {
            return Design.Get("types") as JObj ?? new JObj();
        }

        private List<JObj> DataList(string key)
        {
            var res = new List<JObj>();
            var a = Data.Get(key) as JArr;
            if (a == null) return res;
            foreach (object x in a)
            {
                var o = x as JObj;
                if (o != null) res.Add(o);
            }
            return res;
        }

        /// <summary>typeList(role): the types of the model a role can take.</summary>
        public List<JObj> TypeList(string role)
        {
            if (role == "deck") return DataList("floor_types");
            if (role == "stiffener") return DataList("stiffener_types");
            if (role == "railing") return DataList("railing_types");
            return DataList("framing_types");
        }

        private static string TypeKey(string role) { return role == "deck" ? "floor" : role; }

        private static JObj Known(List<JObj> list, object id)
        {
            string want = S(id);
            foreach (JObj t in list)
                if (SU(t, "id") == want) return t;
            return null;
        }

        /// <summary>typeName(role): the name of the type a role is set to.</summary>
        public string TypeName(string role)
        {
            object id = Types().Get(TypeKey(role));
            bool none = !T(id) || S(id) == "none";
            if (role == "end_crossbeam" && none) return "same as the cross beams - " + TypeName("crossbeam");
            if (none) return role == "stiffener" || role == "railing" ? "(none)" : "(first type)";
            JObj t = Known(TypeList(role), id);
            return t != null ? S(t.Get("name")) : "(type " + S(id) + ")";
        }

        private object FloorThickness()
        {
            JObj t = Known(DataList("floor_types"), Types().Get("floor"));
            return t != null && T(t.Get("thickness_m")) ? t.Get("thickness_m") : 0.006;
        }

        private object TypeDepth(string role)
        {
            JObj t = Known(DataList("framing_types"), Types().Get(role));
            return t != null && T(t.Get("depth_m")) ? t.Get("depth_m") : 0L;
        }

        /// <summary>The three values a design takes from its types: they follow the types, whatever a file says.</summary>
        private void FollowTypes()
        {
            Design["floor_thickness_m"] = FloorThickness();
            Design["bottom_chord_depth_m"] = TypeDepth("bottom_chord");
            Design["crossbeam_depth_m"] = TypeDepth("crossbeam");
        }

        /// <summary>setDesign(k, v).</summary>
        private void SetDesign(string k, object v)
        {
            Design[k] = v;
            if (k == "types") FollowTypes();
            Render();
        }

        private static string ChordEndName(object v)
        {
            string key = T(v) ? S(v) : "";
            foreach (string[] c in CHORD_ENDS)
                if (c[0] == key) return c[1];
            return CHORD_ENDS[0][1];
        }

        // =================================================================
        // chord pieces: typed lengths from the start, one variable piece takes the rest
        // =================================================================

        private List<double?> ChordPieces(string role) { return PieceList(Design.Get(role + "_pieces")); }

        private static JArr PieceArr(List<double?> list)
        {
            var a = new JArr();
            foreach (double? v in list) a.Add(v == null ? null : (object)v.Value);
            return a;
        }

        private bool SetPieces(string role, List<double?> list)
        {
            if (list.Count > 0 && list.IndexOf(null) < 0) list.Add(null);
            if (list.Count == 1) list = new List<double?>();
            var ce = ChordExtent(role);
            double total = ce.b - ce.a, fixedLen = 0;
            foreach (double? v in list) if (v != null) fixedLen += v.Value;
            if (list.Count > 0 && total - fixedLen <= 0.05)
            {
                SetStatus("Those " + ROLES[role].ToLowerInvariant() + " pieces add up to " + Fmt(fixedLen, 3) + " m of a "
                          + Fmt(total, 3) + " m chord - nothing left for the variable piece, so not applied.");
                return false;
            }
            SetStatus("");
            Design[role + "_split_m"] = 0L;
            SetDesign(role + "_pieces", PieceArr(list));
            return true;
        }

        /// <summary>
        /// resizeVariable: the variable piece at newLen - the change comes
        /// equally from the pieces either side (one at a chord end); a side
        /// that would drop below MIN_PIECE stops there and the other side
        /// takes the rest.
        /// </summary>
        private static List<double?> ResizeVariable(List<double?> list, double total, double newLen)
        {
            var l = new List<double?>(list);
            int v = l.IndexOf(null);
            if (l.Count < 2 || v < 0) throw new InvalidOperationException("this chord has no variable piece to resize");
            if (newLen < MIN_PIECE - 1e-6)
                throw new InvalidOperationException("the variable piece cannot be shorter than " + Mm(MIN_PIECE) + " mm");
            double fixedLen = 0;
            foreach (double? x in l) if (x != null) fixedLen += x.Value;
            double delta = newLen - (total - fixedLen);
            var nb = new List<int>();
            foreach (int i in new[] { v - 1, v + 1 })
                if (i >= 0 && i < l.Count) nb.Add(i);
            if (delta <= 1e-6)
            {
                foreach (int i in nb) l[i] = l[i].Value + -delta / nb.Count;
                return l;
            }
            Func<int, double> cap = i => Math.Max(0, l[i].Value - MIN_PIECE);
            double capSum = 0;
            foreach (int i in nb) capSum += cap(i);
            if (capSum < delta - 1e-6)
                throw new InvalidOperationException("the pieces next to it can give " + Mm(capSum) + " mm at most (each kept to "
                                                    + Mm(MIN_PIECE) + " mm), not " + Mm(delta) + " mm");
            if (nb.Count == 1)
            {
                l[nb[0]] = l[nb[0]].Value - delta;
                return l;
            }
            int a = nb[0], b = nb[1];
            double ta = Math.Min(delta / 2, cap(a)), tb = delta - ta;
            if (tb > cap(b) + 1e-6)
            {
                tb = cap(b);
                ta = delta - tb;
            }
            l[a] = l[a].Value - ta;
            l[b] = l[b].Value - tb;
            return l;
        }

        private void SetVariableLength(string role, double newLen)
        {
            var ce = ChordExtent(role);
            try { SetPieces(role, ResizeVariable(ChordPieces(role), ce.b - ce.a, newLen)); }
            catch (InvalidOperationException e) { SetStatus(ROLES[role] + ": " + e.Message + " - not applied."); }
        }

        private void EqualPieces(string role, double maxLen)
        {
            var ce = ChordExtent(role);
            var sp = Bridge.Pieces(ce.a, ce.b, maxLen);
            if (sp.Count < 2)
            {
                SetPieces(role, new List<double?>());
                return;
            }
            var list = new List<double?>();
            for (int i = 0; i < sp.Count - 1; i++) list.Add(sp[i].b - sp[i].a);
            list.Add(null);
            SetPieces(role, list);
        }

        /// <summary>addPiece(role, L, after): a new piece of that length - after one, or before the variable piece at the end.</summary>
        private void AddPiece(string role, double length, int? after = null)
        {
            List<double?> list = ChordPieces(role);
            if (list.Count == 0) list.Add(null);
            int vi = list.IndexOf(null);
            if (after == null)
            {
                if (vi == list.Count - 1) list.Insert(vi, length);
                else list.Add(length);
            }
            else list.Insert(after.Value + 1, length);
            SetPieces(role, list);
        }

        // =================================================================
        // the box a value is typed in
        // =================================================================

        /// <summary>What a value typed over a dimension is, and what takes it.</summary>
        public sealed class EditSpec
        {
            /// <summary>The value now; null shows an empty box.</summary>
            public double? Value;
            /// <summary>"mm", "m", "n" (a count), "level" (a survey level, m) or "deg".</summary>
            public string Unit = "m";
            /// <summary>Takes the number typed (metres, or the count); null when the box was left empty and that is allowed.</summary>
            public Action<double?> Set;
            public bool AllowBlank;
            /// <summary>What an empty box stands for, shown in it in grey.</summary>
            public string BlankLabel;
            /// <summary>The least a count may be (1 when not said).</summary>
            public double? Min;
        }

        /// <summary>The box while it is open.</summary>
        public sealed class EditState
        {
            public EditSpec Spec;
            /// <summary>The text it opens over (its place is the window's to work out); null when it opens at a point.</summary>
            public Node Anchor;
            /// <summary>Where it opens when at a point: the click that asked for it.</summary>
            public double X, Y;
            /// <summary>The text in the box to start with, the grey text of an empty box, the tip.</summary>
            public string Text, Placeholder, Title;
        }

        /// <summary>The box a value is being typed in; null while there is none.</summary>
        public EditState Edit { get; private set; }

        private void InlineEdit(Node anchor, double x, double y, EditSpec spec)
        {
            var e = new EditState { Spec = spec, Anchor = anchor, X = x, Y = y };
            double? v = spec.Value;
            e.Text = v == null ? ""
                : spec.Unit == "mm" ? Mm(v.Value)
                : spec.Unit == "n" ? Num(v.Value)
                : spec.Unit == "deg" ? Fmt(v.Value, 1) : Fmt(v.Value, 3);
            e.Placeholder = spec.BlankLabel ?? "";
            e.Title = spec.Unit == "mm" ? "millimetres" : spec.Unit == "level" ? "survey level, metres"
                    : spec.Unit == "n" ? "count" : spec.Unit == "deg" ? "degrees to the horizontal" : "metres";
            Edit = e;
        }

        /// <summary>inlineEditAt(x, y, spec).</summary>
        private void InlineEditAt(double x, double y, EditSpec spec) { InlineEdit(null, x, y, spec); }

        /// <summary>
        /// The box is done with: Enter or a click elsewhere takes what was
        /// typed, Escape leaves it. A comma is read as the decimal point.
        /// True when that drew the drawings again - the click that took the
        /// keyboard from the box then did its work and does nothing else, as
        /// on the page, where the shape under the pointer was a new one.
        /// </summary>
        public bool EditDone(bool commit, string typed)
        {
            int before = _renders;
            Do(() =>
            {
                EditState e = Edit;
                Edit = null;
                if (!commit || e == null) return;
                EditSpec spec = e.Spec;
                string raw = Js.Trim(typed ?? "");
                if (raw.Length == 0 && spec.AllowBlank)
                {
                    spec.Set(null);
                    return;
                }
                int comma = raw.IndexOf(',');
                if (comma >= 0) raw = raw.Substring(0, comma) + "." + raw.Substring(comma + 1);
                double v = ParseFloat(raw);
                if (double.IsNaN(v)) return;
                if (spec.Unit == "mm") v = v / 1000;
                if (spec.Unit == "n") v = Math.Max(spec.Min ?? 1, Js.Round(v));
                spec.Set(v);
            });
            return _renders != before;
        }

        // =================================================================
        // undo and redo: every change to the design is a step - one click, or
        // typing in a box within half a second of the last key; loading a
        // file and Defaults are steps too
        // =================================================================

        private readonly List<string> _undo = new List<string>(), _redo = new List<string>();
        private string _committed;
        private bool _restoring, _waiting;
        private Action _cancel;
        private const int HistLimit = 200;

        private static readonly Dictionary<string, string> HistNames = new Dictionary<string, string>
        {
            { "truss", "truss type" }, { "panel_length_m", "panel length" }, { "panels", "panel count" },
            { "panel_mode", "panels by" }, { "height_m", "truss height" }, { "level_start_m", "start level" },
            { "level_end_m", "end level" }, { "bottom_chord_offset_m", "bottom chord level" },
            { "bottom_chord_cutback_m", "bottom chord cutback" }, { "top_chord_cutback_m", "top chord cutback" },
            { "top_chord_pieces", "top chord pieces" }, { "bottom_chord_pieces", "bottom chord pieces" },
            { "top_chord_end", "top chord ends" }, { "bottom_chord_end", "bottom chord ends" },
            { "chord_extension_m", "chord extension" }, { "brace_end_offset_m", "end clearance" },
            { "deck_top_offset_m", "deck top" }, { "deck_end_m", "deck ends" }, { "deck_clearance_m", "deck clearance" },
            { "plan_bays", "cross beams between" }, { "bracing", "plan bracing" }, { "brace_bays", "bays per diagonal" },
            { "split_x", "X split" }, { "brace_mirror_span", "mirror along" }, { "brace_mirror_across", "mirror across" },
            { "stringers_across", "beams between" }, { "stiffener_mode", "stiffeners by" },
            { "stiffener_spacing_m", "stiffener spacing" }, { "stiffeners_across", "stiffener count" },
            { "stiffener_gap_m", "stiffener end gap" }, { "railing_width_m", "railing width" },
            { "railing_inset_m", "railing inset" }, { "level", "Revit level" }, { "end_posts", "end posts" },
        };

        private string HistSnap() { return JsJson(Design); }

        private void HistCommit()
        {
            if (_cancel != null)
            {
                _cancel();
                _cancel = null;
            }
            _waiting = false;
            string now = HistSnap();
            if (_committed == null)
            {
                _committed = now;
                return;
            }
            if (now == _committed) return;
            _undo.Add(_committed);
            if (_undo.Count > HistLimit) _undo.RemoveAt(0);
            _redo.Clear();
            _committed = now;
        }

        private void HistTouch()
        {
            if (_restoring || _committed == null) return;
            if (_cancel != null)
            {
                _cancel();
                _cancel = null;
            }
            _waiting = true;
            if (Later != null) _cancel = Later(500, () => Do(HistCommit));
        }

        /// <summary>
        /// Half a second has gone by: a change still waiting becomes a step of
        /// undo. For whoever has no timer - the tests, and the pictures.
        /// </summary>
        public void Settle()
        {
            if (_waiting) Do(HistCommit);
        }

        private static List<string> KeysOf(JObj x, JObj y)
        {
            var keys = new List<string>(x.Keys);
            foreach (string k in y.Keys)
                if (!x.ContainsKey(k)) keys.Add(k);
            return keys;
        }

        /// <summary>The text JSON.stringify gives a value of an object; null where the object has no such key.</summary>
        private static string JsonOf(JObj o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? JsJson(v) : null;
        }

        /// <summary>histWhat(a, b): what differs between two snapshots, in words.</summary>
        private static string HistWhat(string a, string b)
        {
            JObj x = Json.Parse(a) as JObj ?? new JObj(), y = Json.Parse(b) as JObj ?? new JObj();
            var res = new List<string>();
            foreach (string k in KeysOf(x, y))
            {
                if (k.EndsWith("_depth_m", StringComparison.Ordinal) || k == "floor_thickness_m") continue;      // follow the types
                if (k == "types")
                {
                    JObj tx = x.Get("types") as JObj ?? new JObj(), ty = y.Get("types") as JObj ?? new JObj();
                    foreach (string r in KeysOf(tx, ty))
                    {
                        if (SU(tx, r) == SU(ty, r)) continue;
                        string role;
                        if (!ROLES.TryGetValue(r == "floor" ? "deck" : r, out role)) role = r;
                        res.Add(role.ToLowerInvariant() + " family");
                    }
                    continue;
                }
                if (JsonOf(x, k) == JsonOf(y, k)) continue;
                string name;
                if (!HistNames.TryGetValue(k, out name))
                    name = (k.EndsWith("_m", StringComparison.Ordinal) ? k.Substring(0, k.Length - 2) : k).Replace('_', ' ');
                res.Add(name);
            }
            if (res.Count == 0) return "a change";
            if (res.Count > 3) return string.Join(", ", res.Take(3)) + " and " + Num(res.Count - 3) + " more";
            return string.Join(", ", res);
        }

        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }

        /// <summary>The tip of the Undo button: what the step back would undo.</summary>
        public string UndoTitle
        {
            get { return _undo.Count > 0 ? "Undo " + HistWhat(_undo[_undo.Count - 1], _committed) + " (Ctrl+Z)" : "Nothing to undo"; }
        }

        /// <summary>The tip of the Redo button.</summary>
        public string RedoTitle
        {
            get { return _redo.Count > 0 ? "Redo " + HistWhat(_committed, _redo[_redo.Count - 1]) + " (Ctrl+Y)" : "Nothing to redo"; }
        }

        private void HistStep(bool back)
        {
            HistCommit();                                   // a change still waiting becomes its own step first
            List<string> from = back ? _undo : _redo, to = back ? _redo : _undo;
            if (from.Count == 0)
            {
                SetStatus(back ? "Nothing to undo." : "Nothing to redo.");
                return;
            }
            string target = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            string what = HistWhat(_committed, target);
            to.Add(_committed);
            _committed = target;
            _restoring = true;
            try
            {
                Design = Json.Parse(target) as JObj ?? Defaults();
                CloseRadial();
                ClosePop();
                Render();
            }
            finally { _restoring = false; }
            SetStatus((back ? "Undone: " : "Redone: ") + what + ".");
        }

        /// <summary>Undo (Ctrl+Z).</summary>
        public void Undo() { Do(() => HistStep(true)); }

        /// <summary>Redo (Ctrl+Y, Ctrl+Shift+Z).</summary>
        public void Redo() { Do(() => HistStep(false)); }

        // =================================================================
        // the header, saving and loading
        // =================================================================

        /// <summary>write(): the name back to the one the data has, and the drawings again.</summary>
        private void Write()
        {
            object name = Data.Get("name");
            Name = T(name) ? S(name) : "Bridge 1";
            Render();
        }

        /// <summary>The truss type in the header's list.</summary>
        public string Truss { get { return S(Design.Get("truss")); } }

        /// <summary>Another truss type was chosen in the header's list.</summary>
        public void SetTruss(string key) { Do(() => SetDesign("truss", key)); }

        /// <summary>The two buttons over the plan: the bracing mirrored along the span, and across.</summary>
        public void MirrorSpan() { Do(() => SetDesign("brace_mirror_span", !T(Design.Get("brace_mirror_span")))); }
        public void MirrorAcross() { Do(() => SetDesign("brace_mirror_across", !T(Design.Get("brace_mirror_across")))); }
        public bool MirrorSpanOn { get { return T(Design.Get("brace_mirror_span")); } }
        public bool MirrorAcrossOn { get { return T(Design.Get("brace_mirror_across")); } }

        /// <summary>safeName(s): a name as part of a file's name.</summary>
        public static string SafeName(string s)
        {
            string name = string.IsNullOrEmpty(s) ? "bridge" : s;
            var sb = new StringBuilder();
            bool run = false;
            foreach (char c in name)
            {
                bool keep = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (keep)
                {
                    sb.Append(c);
                    run = false;
                }
                else if (!run)
                {
                    sb.Append('_');
                    run = true;
                }
            }
            return sb.ToString();
        }

        /// <summary>The name the bridge is built and saved under: what the box holds, or "Bridge 1" while it is empty.</summary>
        public string BridgeName
        {
            get
            {
                string name = Js.Trim(Name ?? "");
                return name.Length > 0 ? name : "Bridge 1";
            }
        }

        /// <summary>
        /// designText(): the design file - its name, and its text exactly as
        /// the page wrote it ("kind": "pymep-bridge"; pyMEP's Build Bridge
        /// reads it, and so does Load here).
        /// </summary>
        public (string name, string text) DesignText(DateTime utcNow)
        {
            string name = BridgeName;
            var res = new JObj { { "kind", "pymep-bridge" }, { "name", name }, { "design", Design } };
            object source;
            if (Data.TryGetValue("source", out source)) res["source"] = source;
            res["saved"] = utcNow.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            object model;
            if (Data.TryGetValue("model", out model)) res["model"] = model;
            res["span_m"] = F.Span;
            return ("bridge_" + SafeName(name) + ".json", JsJson(res, 2));
        }

        /// <summary>The design as it stands, for Build: a copy, so that what is built is what was on show.</summary>
        public JObj BuildDesign() { return (JObj)Clone(Design); }

        /// <summary>
        /// A design file was chosen in Load...: its values over the defaults,
        /// its name into the box. A file that is no bridge design changes
        /// nothing and says so.
        /// </summary>
        public void Load(string fileName, string text)
        {
            Do(() =>
            {
                JObj d;
                try
                {
                    object parsed;
                    try { parsed = Json.Parse(text ?? ""); }
                    catch (ValueError e) { throw new InvalidOperationException("not a JSON file (" + e.Message + ")"); }
                    d = parsed as JObj;
                    if (d == null || !(d.Get("kind") is string) || (string)d.Get("kind") != "pymep-bridge")
                        throw new InvalidOperationException("not a bridge design");
                    object types = (d.Get("design") as JObj ?? new JObj()).Get("types");
                    if (types != null && !(types is JObj))
                        throw new InvalidOperationException("not a bridge design (its types are no list of families)");
                }
                catch (InvalidOperationException e)
                {
                    SetStatus("Could not load: Error: " + e.Message);
                    return;
                }
                Design = Defaults();
                var given = d.Get("design") as JObj;
                if (given != null)
                    foreach (var kv in given) Design[kv.Key] = Clone(kv.Value);
                if (!(Design.Get("types") is JObj)) Design["types"] = new JObj();
                FollowTypes();
                if (T(d.Get("name"))) Data["name"] = d.Get("name");
                Write();
                Fit3d();
                SetStatus("Loaded " + fileName + ".");
            });
        }

        /// <summary>Defaults: the design the builder opened with.</summary>
        public void Reset()
        {
            Do(() =>
            {
                Design = Defaults();
                ApplyModelDefaults();
                Write();
                Fit3d();
            });
        }

        private void ApplyModelDefaults()
        {
            // The page hands its design the very list of types the model gave, not a copy of it. So
            // what FillTypes does to the list - a floor type the model lost taken out, the first
            // framing type filled in - is still in it the next time Defaults is pressed, and a
            // design that lost its floor type gets the model's first one then (docs/PORTING.md 13.3).
            var given = Data.Get("design") as JObj;
            if (given != null)
                foreach (var kv in given) Design[kv.Key] = kv.Key == "types" && kv.Value is JObj ? kv.Value : Clone(kv.Value);
            if (!(Design.Get("types") is JObj)) Design["types"] = new JObj();
            FillTypes();
        }

        /// <summary>
        /// The types and the level a design needs and does not have, or has
        /// and the model does not: the first type of the model, the highest
        /// level at or below the post bases.
        /// </summary>
        private void FillTypes()
        {
            JObj types = (JObj)Design["types"];
            List<JObj> levels = DataList("levels"), floors = DataList("floor_types"), framing = DataList("framing_types"),
                       stiffeners = DataList("stiffener_types"), railings = DataList("railing_types");
            if (!T(Design.Get("level")) && levels.Count > 0)
            {
                List<JObj> below = levels.Where(l => N(l.Get("elevation_m")) <= F.Z0).ToList();
                Design["level"] = SU(below.Count > 0 ? below[below.Count - 1] : levels[0], "id");
            }
            if (!T(types.Get("floor")) && floors.Count > 0) types["floor"] = SU(floors[0], "id");
            if (T(types.Get("floor")) && Known(floors, types.Get("floor")) == null) types.Remove("floor");
            if (framing.Count > 0)
                foreach (string r in FRAMING)
                    if (!T(types.Get(r)) || Known(framing, types.Get(r)) == null) types[r] = SU(framing[0], "id");
            if (T(types.Get("stiffener")) && S(types.Get("stiffener")) != "none" && Known(stiffeners, types.Get("stiffener")) == null)
                types.Remove("stiffener");
            if (T(types.Get("railing")) && S(types.Get("railing")) != "none" && Known(railings, types.Get("railing")) == null)
                types["railing"] = "none";
            if (!T(types.Get("stiffener"))) types["stiffener"] = stiffeners.Count > 0 ? SU(stiffeners[0], "id") : "none";
            if (!T(types.Get("railing"))) types["railing"] = "none";
            FollowTypes();
        }

        private string MissingTypes()
        {
            var missing = new List<string>();
            if (DataList("framing_types").Count == 0) missing.Add("structural framing types");
            if (DataList("floor_types").Count == 0) missing.Add("floor types");
            return missing.Count > 0 ? "The model gave no " + string.Join(" or ", missing) + " - load the families and open the builder again." : null;
        }

        /// <summary>
        /// The builder on what the model gave (the DATA of the page): the
        /// frame from the posts, the types and levels, the bridge's name and
        /// the design to start from. null is the page opened by hand. The
        /// width and height are the room the 3D view has, in pixels, when
        /// that is known already (V3Size says so later).
        /// </summary>
        public BridgeBuilder(JObj data, double v3Width = 480, double v3Height = 600)
        {
            Status = "";
            Info3d = "Hover a member to see what it is.";
            _v3w = Math.Max(10, v3Width);
            _v3h = Math.Max(10, v3Height);
            if (data == null) SetStatus("No data - open this page from Revit (Bridges > Bridge Builder).");
            F = FrameOf(data);
            Data = data != null ? (JObj)Clone(data) : new JObj();      // the builder's own: it writes into it
            Shared = T(Data.Get("shared_elev_m")) ? N(Data.Get("shared_elev_m")) : 0;
            Design = Defaults();
            // until a design can be laid out there is nothing to show - a saved design may be one that cannot
            Tiles = new List<Tile>();
            Elev = new Drawing { Id = "elev", W = 1000, H = 390 };
            Plan = new Drawing { Id = "plan", W = 1000, H = 250 };
            Sect = new Drawing { Id = "sect", W = 600, H = 300 };
            string missing = MissingTypes();
            if (missing != null) SetStatus(missing, true);
            ApplyModelDefaults();
            Write();
            Fit3d();
            HistCommit();                                   // the opening design is where undo stops
            MarkClean();
        }

        // =================================================================
        // what the window adds to the page
        // =================================================================

        private string _clean;

        private string Standing() { return JsJson(Design) + "\n" + BridgeName; }

        /// <summary>The design as it stands is built, or in a file: closing the window loses nothing.</summary>
        public void MarkClean() { _clean = Standing(); }

        /// <summary>
        /// The design and the name as they stand, as one text - to hold on
        /// to while Revit builds, since the window stays open meanwhile and
        /// the design may have moved on by the time the build is done.
        /// </summary>
        public string Stamp { get { return Standing(); } }

        /// <summary>What stood at that stamp is built: only if nothing was changed since does closing lose nothing.</summary>
        public void MarkClean(string stamp) { _clean = stamp; }

        /// <summary>Whether the design has changes that are neither built nor saved.</summary>
        public bool Dirty { get { return _clean != Standing(); } }

        private static readonly string[] FromModel =
        {
            "frame", "posts", "shared_elev_m", "source", "model", "framing_types", "floor_types", "stiffener_types", "railing_types", "levels",
        };

        /// <summary>A design of the history on the model as it is now: what FillTypes makes of it.</summary>
        private string Refit(string snap)
        {
            JObj keep = Design;
            try
            {
                Design = Json.Parse(snap) as JObj ?? Defaults();
                if (!(Design.Get("types") is JObj)) Design["types"] = new JObj();
                FillTypes();
                return HistSnap();
            }
            finally { Design = keep; }
        }

        /// <summary>
        /// The model was read again while the window was open: the frame of
        /// the posts, the types and the levels follow it. The design stays as
        /// it is - only a type the model no longer has falls back, as it would
        /// in a builder opened afresh, and it does so in every step undo and
        /// redo still hold, so that neither brings it back. A model that says
        /// what it said before changes nothing and tells nobody.
        /// </summary>
        public void Refresh(JObj data)
        {
            if (data == null) return;
            bool same = true;
            foreach (string k in FromModel)
            {
                object v;
                if (data.TryGetValue(k, out v) && JsJson(v) != JsonOf(Data, k)) same = false;
            }
            if (same) return;
            Do(() =>
            {
                string before = MissingTypes();
                foreach (string k in FromModel)
                {
                    object v;
                    if (data.TryGetValue(k, out v)) Data[k] = Clone(v);
                }
                F = FrameOf(Data);
                Shared = T(Data.Get("shared_elev_m")) ? N(Data.Get("shared_elev_m")) : 0;
                bool clean = _clean != null && !Dirty;
                FillTypes();
                string missing = MissingTypes();
                if (missing != null) SetStatus(missing, true);
                else if (before != null && Status == before) SetStatus("");
                _restoring = true;                          // a type the model took away is no step of undo
                try { Render(); }
                finally { _restoring = false; }
                // a ring or a panel that is open shows the model as it was: the ring closes, the panel opens again on the model as it is
                CloseRadial();
                if (Family != null) FamilyPop(Family.Role, Family.X, Family.Y);
                else if (Settings != null) SettingsPop(Settings.X, Settings.Y);
                if (_committed != null)
                {
                    for (int i = 0; i < _undo.Count; i++) _undo[i] = Refit(_undo[i]);
                    for (int i = 0; i < _redo.Count; i++) _redo[i] = Refit(_redo[i]);
                    _committed = _waiting ? Refit(_committed) : HistSnap();
                    // a step that did nothing but choose the type that is gone is no step any more
                    string next = _committed;
                    for (int i = _undo.Count - 1; i >= 0; i--)
                    {
                        if (_undo[i] == next) _undo.RemoveAt(i);
                        else next = _undo[i];
                    }
                    next = _committed;
                    for (int i = _redo.Count - 1; i >= 0; i--)
                    {
                        if (_redo[i] == next) _redo.RemoveAt(i);
                        else next = _redo[i];
                    }
                }
                if (clean) MarkClean();
            });
        }

        /// <summary>A line for the status from the window itself (a build's outcome, a file saved).</summary>
        public void Say(string text, bool warn = false)
        {
            Do(() => SetStatus(text, warn));
        }
    }
}
