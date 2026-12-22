using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - a sheet's markups as a DXF file, the file the browser
    /// dashboard saved up to v1.9, byte for byte.
    ///
    /// This is that page's buildDXF, exportOpts and fname, statement for
    /// statement: the same order of entities and of group codes, the same
    /// arithmetic in the same order, the same handles and $HANDSEED, numbers
    /// written the way JavaScript writes them (<see cref="Js"/>). The page as
    /// v1.9 shipped it is the reference; tools/prow/dxf_golden.js asks it, in
    /// Chromium, for the files of some hundred and twenty cases, and
    /// tests/DCAutomate.Tests/ProwDxfTests.cs holds this class to them. Change
    /// nothing here without running both.
    ///
    /// The page's names are kept in the comments so the two can be read side
    /// by side: S.exp are the layer switches (<see cref="Options.Off"/> is
    /// what is switched off), S.ovr the markups ticked on and off by hand
    /// (<see cref="ProwChoices"/>), o the options of one export.
    /// </summary>
    public static class ProwDxf
    {
        /// <summary>
        /// One export's settings - the page's exportOpts(), plus its layer
        /// switches. All places are in the sheet's PDF points, y down from the
        /// top edge, as everywhere in the data.
        /// </summary>
        public sealed class Options
        {
            /// <summary>
            /// The page's o.scale: 1 for "sheet 1:1" - the file is the size of
            /// the paper, in millimetres; a model scale (20 for 1:20) for a
            /// file at full size. The page never goes below 1 (see
            /// <see cref="ProwDxf.Scale"/>). Line type scale and the scale of
            /// the hatch patterns follow it.
            /// </summary>
            public double Scale = 1;
            /// <summary>
            /// The page's o.bx, o.by: the point that becomes 0,0. The page's
            /// "sheet bottom-left" is 0 and the sheet's height; its "picked
            /// point" a base point (<see cref="ProwDxf.BasePoint"/>) or a
            /// view's own.
            /// </summary>
            public double BaseX, BaseY;
            /// <summary>
            /// The page's o.area: x0, y0, x1, y1 - with the scope "area", only
            /// the markups whose outline reaches into this box, each of them
            /// whole (nothing is cut at the edge). Null: the scope "sheet".
            /// </summary>
            public double[] Area;
            /// <summary>
            /// The page's o.th: true is "cap" - a text's height is the height
            /// of its capitals, which is what CAD calls the text height;
            /// false is "em", the font size.
            /// </summary>
            public bool CapHeight = true;
            /// <summary>
            /// The page's o.view: the id of the view picked in the list of
            /// views ("S-0031-V2"), null or "" for none. It only goes into
            /// the file's name; what is exported is decided by
            /// <see cref="Area"/>.
            /// </summary>
            public string View;
            /// <summary>
            /// The layers switched off, all of them: MK-... layers and the
            /// MK-REGION-... layers of the filled regions - every layer of
            /// <see cref="ProwBoard.Layers"/> and of the sheet's
            /// <see cref="ProwBoard.Sheet.Regions"/> that is not named here is
            /// on. Null: the page as it opens - MK-SKETCH and MK-SNAPSHOT off
            /// (<see cref="ProwBoard.Layer.Export"/>), everything else on.
            /// A layer the page does not know is never exported.
            /// </summary>
            public ICollection<string> Off;
        }

        public sealed class Result
        {
            public string Dxf;
            /// <summary>
            /// How many entities the file holds. At 0 the page saves nothing
            /// and says <see cref="ProwDxf.NothingToExport"/>; the file is
            /// then the empty template.
            /// </summary>
            public int Entities;

            /// <summary>The file as the page saved it: UTF-8, no byte order mark.</summary>
            public byte[] ToBytes()
            {
                return new UTF8Encoding(false).GetBytes(Dxf ?? "");
            }
        }

        /// <summary>What the page says instead of saving a file without entities.</summary>
        public const string NothingToExport = "Nothing to export — every layer is switched off or the area is empty.";

        /// <summary>The name of the zip the page's "all sheets" saved its files in.</summary>
        public const string AllSheetsFile = "PRoW-markups_all-sheets_1-1.zip";

        // ---------------------------------------------------------------- the options

        /// <summary>
        /// The page's export of a sheet as it opens, and what its "all
        /// sheets" writes for each sheet: the whole sheet at the size it is on
        /// paper, 0,0 at its bottom-left corner, cap heights.
        /// </summary>
        public static Options ForSheet(ProwBoard.Sheet sheet)
        {
            return new Options { Scale = 1, BaseX = 0, BaseY = sheet.Info.H, Area = null, CapHeight = true, View = null, Off = null };
        }

        /// <summary>
        /// What the page sets when a view is picked in its list of views: the
        /// scope "area" with the view's box, the view's scale as the model
        /// scale - "sheet 1:1" for a view without one - and its base point as
        /// 0,0 - the sheet's bottom-left corner for a view without one. Text
        /// heights stay as they were: cap heights here.
        /// </summary>
        public static Options ForView(ProwBoard.Sheet sheet, ProwBoard.View view)
        {
            var o = new Options { Area = (double[])view.Rect.Clone(), View = view.Id, CapHeight = true };
            double scale = view.Scale ?? 0;                                   // if (v.scale) ... S.scl = 'model'; else S.scl = 'paper'
            o.Scale = scale != 0 && !double.IsNaN(scale) ? Js.Max(1, scale) : 1;
            if (view.Base != null) { o.BaseX = view.Base[0]; o.BaseY = view.Base[1]; }
            else { o.BaseX = 0; o.BaseY = sheet.Info.H; }
            return o;
        }

        /// <summary>
        /// A box dragged on the sheet as the page keeps it: its corners in
        /// order and to two decimals. (The page then also forgets the view
        /// that was picked: <see cref="Options.View"/> is null for it.)
        /// </summary>
        public static double[] Area(double x0, double y0, double x1, double y1)
        {
            return new[] { Kept(Js.Min(x0, x1), 2), Kept(Js.Min(y0, y1), 2), Kept(Js.Max(x0, x1), 2), Kept(Js.Max(y0, y1), 2) };
        }

        /// <summary>
        /// The base point the page takes for a click at x, y: the nearest
        /// corner, line end or centre of a markup within
        /// <paramref name="tolerance"/> (the page: twelve screen pixels), else
        /// the click itself; to three decimals. Only markups with a layer
        /// that is shown on screen count: <paramref name="hidden"/> are the
        /// layers not shown, null for the page as it opens (snapshots).
        /// (The page then also forgets the view that was picked.)
        /// </summary>
        public static double[] BasePoint(ProwBoard.Sheet sheet, double x, double y, double tolerance, ICollection<string> hidden)
        {
            double[] best = null;
            double bd = tolerance;
            var n = new List<double>();
            foreach (ProwBoard.Item it in sheet.Items)
            {
                bool shown = false;                                       // it.layers.some(l => S.show[l])
                foreach (ProwBoard.Path g in it.Paths) if (!string.IsNullOrEmpty(g.Layer) && Shown(sheet, g.Layer, hidden)) { shown = true; break; }
                if (!shown) foreach (ProwBoard.Text t in it.Texts) if (Shown(sheet, t.Layer, hidden)) { shown = true; break; }
                if (!shown) continue;
                double[] b = it.Box;
                if (x < b[0] - tolerance || x > b[2] + tolerance || y < b[1] - tolerance || y > b[3] + tolerance) continue;
                foreach (ProwBoard.Path g in it.Paths)
                {
                    if (string.IsNullOrEmpty(g.Layer)) continue;
                    n.Clear();
                    PlainNumbers(g.D ?? "", n);
                    for (int i = 0; i + 1 < n.Count; i += 2)
                    {
                        double d = Js.Hypot(n[i] - x, n[i + 1] - y);
                        if (d < bd) { bd = d; best = new[] { n[i], n[i + 1] }; }
                    }
                    if (g.Ellipse != null)
                    {
                        double cx = At(g.Ellipse, 0), cy = At(g.Ellipse, 1);
                        double d = Js.Hypot(cx - x, cy - y);
                        if (d < bd) { bd = d; best = new[] { cx, cy }; }
                    }
                }
            }
            if (best == null) best = new[] { x, y };
            return new[] { Kept(best[0], 3), Kept(best[1], 3) };
        }

        /// <summary>
        /// What the page makes of the text typed into "model scale": the
        /// number, never below 1, and 1 where the text is no number. The
        /// page's box is a number box, which hands over nothing for a text
        /// that is not a plain decimal ("20", "2.5", ".5", "2e1") - none for
        /// "20.", "+20", " 20", "0x14" or a number too large to be one.
        /// </summary>
        public static double Scale(string typed)
        {
            return Scale(NumberBox(typed) ? Js.Number(typed) : 0);
        }

        /// <summary>Math.max(1, +scale || 1): the scale the page exports at for a number in its "model scale" box.</summary>
        public static double Scale(double typed)
        {
            if (double.IsNaN(typed) || typed == 0) typed = 1;
            return Js.Max(1, typed);
        }

        /// <summary>
        /// The scale the page's "model scale" starts with for a sheet nobody
        /// typed one for: the scale the sheet's measurements were calibrated
        /// at, 1 where it has none.
        /// </summary>
        public static double ModelScale(ProwBoard.SheetInfo sheet)
        {
            return Scale(sheet != null && sheet.Scale != null ? sheet.Scale.Value : 0);     // S.scaleN[id] = m.scale || 1
        }

        /// <summary>
        /// Whether a number box (input type=number, in Chromium) keeps a
        /// text: a minus, digits, a point and digits, an exponent - digits
        /// before or after the point, nothing after it only where an exponent
        /// follows - and not too large for a double.
        /// </summary>
        private static bool NumberBox(string t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            int i = 0, len = t.Length;
            if (t[i] == '-') i++;
            int before = i;
            while (i < len && IsDigit(t[i])) i++;
            int whole = i - before, frac = 0;
            bool point = i < len && t[i] == '.';
            if (point)
            {
                int first = ++i;
                while (i < len && IsDigit(t[i])) i++;
                frac = i - first;
            }
            if (whole + frac == 0) return false;
            if (i == len) { if (point && frac == 0) return false; }           // "20."
            else
            {
                if (t[i] != 'e' && t[i] != 'E') return false;
                i++;
                if (i < len && (t[i] == '+' || t[i] == '-')) i++;
                int first = i;
                while (i < len && IsDigit(t[i])) i++;
                if (i == first || i != len) return false;
            }
            return !double.IsInfinity(Js.Number(t));
        }

        /// <summary>+v.toFixed(digits): how the page keeps a place it was given by hand.</summary>
        private static double Kept(double v, int digits)
        {
            return Js.Number(Js.ToFixed(v, digits));
        }

        /// <summary>The page's S.show[layer]: as <see cref="On"/>, for what is shown on screen.</summary>
        private static bool Shown(ProwBoard.Sheet sheet, string layer, ICollection<string> hidden)
        {
            if (layer == null) return false;
            foreach (ProwBoard.Layer l in ProwBoard.Layers)
                if (l.Id == layer) return hidden == null ? l.Show : !hidden.Contains(layer);
            if (sheet != null && sheet.Regions.Contains(layer)) return hidden == null || !hidden.Contains(layer);
            return false;
        }

        /// <summary>
        /// Whether a layer is exported - the page's S.exp[layer]: a layer of
        /// <see cref="ProwBoard.Layers"/> or one of the sheet's region layers
        /// that is not switched off (<see cref="Options.Off"/>).
        /// </summary>
        public static bool On(ProwBoard.Sheet sheet, ICollection<string> off, string layer)
        {
            if (layer == null) return false;
            foreach (ProwBoard.Layer l in ProwBoard.Layers)
                if (l.Id == layer) return off == null ? l.Export : !off.Contains(layer);
            if (sheet != null && sheet.Regions.Contains(layer)) return off == null || !off.Contains(layer);
            return false;
        }

        // ---------------------------------------------------------------- the name

        /// <summary>
        /// The page's fname(): "HTR-GHD-PR-BD-DR-S-0031_markups_V2_1-20.dxf"
        /// for a view, "..._markups_sheet-1-1.dxf" for a sheet as it is on
        /// paper, "..._markups_1-20_area.dxf" for a box drawn by hand.
        /// </summary>
        public static string FileName(ProwBoard.SheetInfo sheet, Options o)
        {
            string view = string.IsNullOrEmpty(o.View) ? "" : "_" + ViewTag(o.View);
            string scale = o.Scale == 1 ? "sheet-1-1" : "1-" + Js.Str(Js.Number(Js.ToFixed(o.Scale, 2)));
            string area = o.Area != null && string.IsNullOrEmpty(o.View) ? "_area" : "";
            return (sheet.Number ?? "undefined") + "_markups" + view + "_" + scale + area + ".dxf";
        }

        /// <summary>view.replace(/^S-\d+-/, ''): "S-0031-V2" is "V2".</summary>
        private static string ViewTag(string id)
        {
            if (id.Length < 4 || id[0] != 'S' || id[1] != '-') return id;
            int i = 2;
            while (i < id.Length && id[i] >= '0' && id[i] <= '9') i++;
            return i > 2 && i < id.Length && id[i] == '-' ? id.Substring(i + 1) : id;
        }

        /// <summary>A file by its name.</summary>
        public sealed class Named
        {
            public string Name, Text;
            /// <summary>UTF-8, no byte order mark.</summary>
            public byte[] ToBytes() { return new UTF8Encoding(false).GetBytes(Text ?? ""); }
        }

        /// <summary>
        /// The files of the page's "all sheets": every sheet that has
        /// markups, whole, as it is on paper, 0,0 at its bottom-left corner -
        /// with the text heights, the layers and the ticks that are set. (The
        /// page saved them in one zip, <see cref="AllSheetsFile"/>.)
        /// </summary>
        public static List<Named> AllSheets(ProwBoard.Set set, ProwChoices choices, ICollection<string> off, bool capHeight = true)
        {
            var files = new List<Named>();
            foreach (ProwBoard.SheetInfo s in set.Sheets)
            {
                if (s.N == 0) continue;
                ProwBoard.Sheet sheet = set.Sheet(s.Id);
                Options o = ForSheet(sheet);
                o.CapHeight = capHeight;
                o.Off = off;
                files.Add(new Named { Name = FileName(sheet.Info, o), Text = Build(set, sheet, o, choices).Dxf });
            }
            return files;
        }

        // ---------------------------------------------------------------- numbers and colours

        /// <summary>The page's millimetres to a PDF point.</summary>
        private const double PT = ProwBoard.PT;

        private static readonly int[] LW = { 0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211 };
        private static readonly int[][] ACI =
        {
            new[] { 1, 255, 0, 0 }, new[] { 2, 255, 255, 0 }, new[] { 3, 0, 255, 0 }, new[] { 4, 0, 255, 255 }, new[] { 5, 0, 0, 255 },
            new[] { 6, 255, 0, 255 }, new[] { 7, 0, 0, 0 }, new[] { 8, 128, 128, 128 }, new[] { 9, 192, 192, 192 },
        };

        /// <summary>
        /// The page's n4: four decimals, then the zeros at the end and a
        /// point left bare taken off ("12.5", "0", and "-0" for what rounds
        /// to nothing from below).
        /// </summary>
        public static string N4(double v)
        {
            string s = Js.ToFixed(v, 4);
            if (s.IndexOf('.') < 0) return s;
            int e = s.Length;
            while (e > 0 && s[e - 1] == '0') e--;
            if (e > 0 && s[e - 1] == '.') e--;
            return e == s.Length ? s : s.Substring(0, e);
        }

        /// <summary>parseInt(colour.slice(1), 16).</summary>
        private static double ColourNumber(string hex)
        {
            return Js.ParseHex(hex.Length > 0 ? hex.Substring(1) : "");
        }

        private static void Rgb(string hex, out int r, out int g, out int b)
        {
            int n = Js.ToInt32(ColourNumber(hex));
            r = (n >> 16) & 255; g = (n >> 8) & 255; b = n & 255;
        }

        /// <summary>The page's aci(): the nearest of AutoCAD's first nine colours.</summary>
        private static int Aci(string hex)
        {
            int r, g, b;
            Rgb(hex, out r, out g, out b);
            int best = 7;
            long bd = long.MaxValue;
            foreach (int[] c in ACI)
            {
                long d = (long)(r - c[1]) * (r - c[1]) + (long)(g - c[2]) * (g - c[2]) + (long)(b - c[3]) * (b - c[3]);
                if (d < bd) { bd = d; best = c[0]; }
            }
            return best;
        }

        /// <summary>The page's isWhite(): every channel 250 or more. (Not ProwBoard.NearWhite, which is the page's other test.)</summary>
        private static bool IsWhite(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return false;
            int r, g, b;
            Rgb(hex, out r, out g, out b);
            return r >= 250 && g >= 250 && b >= 250;
        }

        private static double At(double[] a, int i)
        {
            return a != null && i < a.Length ? a[i] : double.NaN;
        }

        // ---------------------------------------------------------------- path data

        private struct P
        {
            public double X, Y;
            public P(double x, double y) { X = x; Y = y; }
        }

        private sealed class Sub
        {
            public readonly List<P> Pts = new List<P>();
            public bool Closed;
        }

        private static bool IsDigit(char c) { return c >= '0' && c <= '9'; }

        /// <summary>
        /// \d*\.?\d+ at <paramref name="q"/>: digits, a point and digits when
        /// digits follow the point; where it ends, -1 when it does not match.
        /// </summary>
        private static int Mantissa(string d, int q, int to)
        {
            int a = q;
            while (a < to && IsDigit(d[a])) a++;
            if (a < to && d[a] == '.')
            {
                int b = a + 1;
                while (b < to && IsDigit(d[b])) b++;
                if (b > a + 1) return b;
            }
            return a > q ? a : -1;
        }

        /// <summary>
        /// The first six numbers between two path commands - the page's
        /// /-?\d*\.?\d+(?:e[-+]?\d+)?/gi, each read as Number() reads it. A
        /// number that is not there is NaN, as undefined is in the page's
        /// sums.
        /// </summary>
        private static void Numbers(string d, int from, int to, double[] n)
        {
            for (int k = 0; k < n.Length; k++) n[k] = double.NaN;
            int count = 0, p = from;
            while (p < to && count < n.Length)
            {
                int q = d[p] == '-' ? p + 1 : p;
                int end = Mantissa(d, q, to);
                if (end < 0) { p++; continue; }
                if (end < to && (d[end] == 'e' || d[end] == 'E'))
                {
                    int x = end + 1;
                    if (x < to && (d[x] == '+' || d[x] == '-')) x++;
                    int first = x;
                    while (x < to && IsDigit(d[x])) x++;
                    if (x > first) end = x;
                }
                int stop;
                double v = Js.Decimal(d, q, end, out stop);
                n[count++] = q > p ? -v : v;
                p = end;
            }
        }

        /// <summary>The page's other list of numbers (snapPoint): /-?\d*\.?\d+/g, no exponents.</summary>
        private static void PlainNumbers(string d, List<double> n)
        {
            int p = 0, to = d.Length;
            while (p < to)
            {
                int q = d[p] == '-' ? p + 1 : p;
                int end = Mantissa(d, q, to);
                if (end < 0) { p++; continue; }
                int stop;
                double v = Js.Decimal(d, q, end, out stop);
                n.Add(q > p ? -v : v);
                p = end;
            }
        }

        /// <summary>
        /// The page's parseD(): the markups' own path format - absolute M, L,
        /// C and Z - as runs of points. A curve becomes 4 to 24 chords, by
        /// its length; a run that ends where it began is closed and loses its
        /// last point.
        /// </summary>
        private static List<Sub> ParseD(string d)
        {
            var subs = new List<Sub>();
            Sub cur = null;
            var n = new double[6];
            int i = 0, len = d.Length;
            while (i < len)
            {
                char c = d[i];
                if (c != 'M' && c != 'L' && c != 'C' && c != 'Z') { i++; continue; }
                int j = i + 1;
                while (j < len && d[j] != 'M' && d[j] != 'L' && d[j] != 'C' && d[j] != 'Z') j++;
                Numbers(d, i + 1, j, n);
                if (c == 'M') { cur = new Sub(); cur.Pts.Add(new P(n[0], n[1])); subs.Add(cur); }
                else if (c == 'L')
                {
                    if (cur == null) throw new FormatException("PRoW path data draws before it moves: " + d);
                    cur.Pts.Add(new P(n[0], n[1]));
                }
                else if (c == 'C')
                {
                    if (cur == null) throw new FormatException("PRoW path data draws before it moves: " + d);
                    P p0 = cur.Pts[cur.Pts.Count - 1];
                    double length = Js.Hypot(n[4] - p0.X, n[5] - p0.Y) + Js.Hypot(n[0] - p0.X, n[1] - p0.Y) + Js.Hypot(n[2] - n[4], n[3] - n[5]);
                    double k = Js.Min(24, Js.Max(4, Math.Ceiling(length / 3)));
                    for (int step = 1; step <= k; step++)
                    {
                        double t = step / k, u = 1 - t;
                        cur.Pts.Add(new P(u * u * u * p0.X + 3 * u * u * t * n[0] + 3 * u * t * t * n[2] + t * t * t * n[4],
                                          u * u * u * p0.Y + 3 * u * u * t * n[1] + 3 * u * t * t * n[3] + t * t * t * n[5]));
                    }
                }
                else if (cur != null) cur.Closed = true;
                i = j;
            }
            foreach (Sub s in subs)
            {
                P a = s.Pts[0], b = s.Pts[s.Pts.Count - 1];
                if (s.Pts.Count > 2 && Js.Hypot(a.X - b.X, a.Y - b.Y) < .02) { s.Pts.RemoveAt(s.Pts.Count - 1); s.Closed = true; }
            }
            return subs;
        }

        // ---------------------------------------------------------------- the file

        /// <summary>The hatch pattern of one HATCH: lines carried by the data, or one of the template's by its name.</summary>
        private sealed class Pat
        {
            public ProwBoard.DxfPattern Def;      // pat.def, with pat.s and pat.org
            public double S, OrgX, OrgY;
            public string Name;                   // pat[0], with pat[1]
            public double Factor;
        }

        private sealed class Writer
        {
            public readonly StringBuilder Out = new StringBuilder(1 << 16);
            public int Count;
            public readonly ProwBoard.DxfTemplate T;
            public readonly Options O;
            public readonly double K, Bx, By;
            private long _h;
            private readonly bool _noSeed;

            public Writer(ProwBoard.DxfTemplate t, Options o)
            {
                T = t; O = o;
                K = PT * o.Scale; Bx = o.BaseX; By = o.BaseY;
                double seed = Js.ParseHex(t.Seed ?? "undefined");        // let h = parseInt(T.seed, 16)
                _noSeed = double.IsNaN(seed);
                _h = _noSeed ? 0 : (long)seed;
            }

            public string X(double x) { return N4((x - Bx) * K); }
            public string Y(double y) { return N4((By - y) * K); }

            public void L(int code, string value)
            {
                if (code < 10) Out.Append("  "); else if (code < 100) Out.Append(' ');
                Out.Append(code.ToString(CultureInfo.InvariantCulture)).Append('\n').Append(value ?? "undefined").Append('\n');
            }

            public void L(int code, int value) { L(code, value.ToString(CultureInfo.InvariantCulture)); }

            private string Handle(long add)
            {
                if (_noSeed) return "NAN";
                long v = _h + add;
                return v < 0 ? "-" + (-v).ToString("X", CultureInfo.InvariantCulture) : v.ToString("X", CultureInfo.InvariantCulture);
            }

            /// <summary>(h + 16).toString(16).toUpperCase(): what $HANDSEED becomes.</summary>
            public string Seed() { return Handle(16); }

            /// <summary>The page's head(): what every entity starts with.</summary>
            public void Head(string type, string layer, string col, string lt = null, int? lw = null, double lts = 0, double? alpha = null)
            {
                L(0, type); L(5, Handle(0)); _h++; L(330, T.ModelSpace); L(100, "AcDbEntity"); L(8, layer);
                bool hasLt = !string.IsNullOrEmpty(lt), hasCol = !string.IsNullOrEmpty(col);
                if (hasLt) L(6, lt);
                if (hasCol) L(62, Aci(col));
                if (lw != null) L(370, lw.Value);
                if (hasLt && lts != 0 && !double.IsNaN(lts) && lts != 1) L(48, N4(lts));
                if (hasCol) L(420, Js.Str(ColourNumber(col)));
                if (alpha != null) L(440, Js.Str(0x02000000 + Js.Round(Js.Max(0, Js.Min(1, alpha.Value)) * 255)));
                Count++;
            }

            /// <summary>The page's lwOf(): a line width in points as the nearest AutoCAD lineweight, none for hairlines.</summary>
            public int? Lineweight(double w)
            {
                if (w == 0 || double.IsNaN(w)) return null;
                double mm = w * PT * 100;
                int best = 0;
                foreach (int v in LW) if (Math.Abs(v - mm) < Math.Abs(best - mm)) best = v;
                return best != 0 ? best : (int?)null;
            }

            /// <summary>The page's hatch(): one HATCH over the loops, solid or with a pattern.</summary>
            public void Hatch(string layer, string col, List<List<P>> loops, double? alpha, Pat pat)
            {
                Head("HATCH", layer, col, alpha: alpha);
                L(100, "AcDbHatch"); L(10, 0); L(20, 0); L(30, 0); L(210, 0); L(220, 0); L(230, 1);
                L(2, pat != null ? (pat.Def != null ? pat.Def.Name : pat.Name) : "SOLID"); L(70, pat != null ? 0 : 1); L(71, 0); L(91, loops.Count);
                foreach (List<P> pts in loops)
                {
                    L(92, 3); L(72, 0); L(73, 1); L(93, pts.Count);
                    foreach (P p in pts) { L(10, X(p.X)); L(20, Y(p.Y)); }
                    L(97, 0);
                }
                L(75, pat != null ? 1 : 0); L(76, 1);
                if (pat != null && pat.Def != null)
                {
                    // pattern lines carried by the data: sheet mm, already rotated; scaled to the export
                    ProwBoard.DxfPattern d = pat.Def;
                    double s = pat.S;
                    L(52, N4(d.Angle)); L(41, N4((d.Scale != 0 && !double.IsNaN(d.Scale) ? d.Scale : 1) * s)); L(77, 0); L(78, d.Lines.Count);
                    foreach (ProwBoard.DxfLine line in d.Lines)
                    {
                        L(53, N4(line.Angle)); L(43, N4(pat.OrgX + line.X * s)); L(44, N4(pat.OrgY + line.Y * s));
                        L(45, N4(line.StepX * s)); L(46, N4(line.StepY * s)); L(79, line.Dashes.Length);
                        foreach (double q in line.Dashes) L(49, N4(q * s));
                    }
                }
                else if (pat != null)
                {
                    List<ProwBoard.DxfLine> def;
                    if (!T.Patterns.TryGetValue(pat.Name, out def)) throw new InvalidOperationException("The DXF template has no hatch pattern " + pat.Name + ".");
                    double s = pat.Factor;
                    L(52, 0); L(41, N4(s)); L(77, 0); L(78, def.Count);
                    foreach (ProwBoard.DxfLine line in def)
                    {
                        L(53, N4(line.Angle)); L(43, N4(line.X * s)); L(44, N4(line.Y * s));
                        L(45, N4(line.StepX * s)); L(46, N4(line.StepY * s)); L(79, line.Dashes.Length);
                        foreach (double q in line.Dashes) L(49, N4(q * s));
                    }
                }
                L(98, 0);
            }
        }

        /// <summary>The page's patFor(): a hatch pattern of the template and its scale, from the name and the tile of a pattern without lines of its own.</summary>
        private static Pat PatFor(ProwBoard.Pattern p, double scale)
        {
            double tw = p.W * PT * scale, th = p.H * PT * scale;
            string n = Js.UpperLetters(p.Name ?? "");                        // (name || '').toUpperCase(), for the two words asked of it
            if (n.Contains("CONC")) return new Pat { Name = "AR-CONC", Factor = tw / 1600 };
            if (n.Contains("INSUL")) return new Pat { Name = "INSUL", Factor = th / 9.525 };
            return new Pat { Name = "ANSI31", Factor = tw / Sqrt2 / 3.175 };
        }

        /// <summary>Math.SQRT2.</summary>
        private static readonly double Sqrt2 = BitConverter.Int64BitsToDouble(0x3FF6A09E667F3BCDL);

        /// <summary>Math.PI.</summary>
        private static readonly double Pi = BitConverter.Int64BitsToDouble(0x400921FB54442D18L);

        private static readonly Regex HandSeed = new Regex(
            "\\$HANDSEED\n[\t\n\u000b\f\r \u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ufeff]*5\n[0-9A-Fa-f]+", RegexOptions.CultureInvariant);

        /// <summary>
        /// The page's buildDXF(): the sheet's markups as entities, written
        /// into the template (<see cref="ProwBoard.Set.Template"/>).
        /// <paramref name="choices"/> are the markups ticked on and off by
        /// hand, null for none.
        ///
        /// What goes in, in the page's order: a markup that is not a picture,
        /// that <see cref="ProwBoard.Included"/> lets through and that reaches
        /// into the area. Of it every path that has a layer and is neither a
        /// leader nor a mask, on its region layer when it has one: its line
        /// - a CIRCLE, an ELLIPSE, LINEs or LWPOLYLINEs - unless the line is
        /// white or its layer is off, then its fill - a solid HATCH, or for a
        /// pattern a solid one in the pattern's background and one with its
        /// lines. Then its texts whose layer is on, as TEXT.
        /// </summary>
        public static Result Build(ProwBoard.Set set, ProwBoard.Sheet sheet, Options o, ProwChoices choices)
        {
            ProwBoard.DxfTemplate T = set.Template;
            var w = new Writer(T, o);
            double k = w.K, bx = w.Bx, by = w.By;
            double[] a = o.Area;
            var pats = new Dictionary<string, ProwBoard.Pattern>(StringComparer.Ordinal);
            foreach (ProwBoard.Pattern p in sheet.Patterns) if (p.Id != null) pats[p.Id] = p;
            var on = new Dictionary<string, bool>(StringComparer.Ordinal);             // S.exp, as far as it has been asked
            Func<string, bool> exp = layer =>
            {
                if (layer == null) return false;
                bool yes;
                if (!on.TryGetValue(layer, out yes)) on[layer] = yes = On(sheet, o.Off, layer);
                return yes;
            };

            foreach (ProwBoard.Item it in sheet.Items)
            {
                if (it.Category == "image" || !ProwBoard.Included(it, choices)) continue;
                if (a != null)
                {
                    double[] b = it.Box;
                    if (At(b, 2) < At(a, 0) || At(b, 0) > At(a, 2) || At(b, 3) < At(a, 1) || At(b, 1) > At(a, 3)) continue;
                }
                foreach (ProwBoard.Path g in it.Paths)
                {
                    if (string.IsNullOrEmpty(g.Layer) || g.Role == "leader" || g.Role == "mask") continue;
                    bool region = !string.IsNullOrEmpty(g.RegionLayer);
                    if (region && !exp(g.RegionLayer)) continue;
                    string lay = region ? g.RegionLayer : g.Layer;                  // a filled region: boundary and hatch on its MK-REGION-* layer
                    bool layerOn = exp(g.Layer);
                    bool hasPf = !string.IsNullOrEmpty(g.PatternFill);
                    bool wantS = !string.IsNullOrEmpty(g.Stroke) && layerOn && !IsWhite(g.Stroke);
                    bool wantF = ((!string.IsNullOrEmpty(g.Fill) && !IsWhite(g.Fill)) || hasPf) && layerOn;
                    if (!wantS && !wantF) continue;
                    List<Sub> subs = ParseD(g.D ?? "");
                    if (wantS)
                    {
                        int? lw = w.Lineweight(g.Width);
                        string lt = null;
                        if (g.Dash != null)
                        {
                            string key = string.Join("-", g.Dash.Select(Js.Str));
                            if (!T.LineTypes.TryGetValue(key, out lt) || string.IsNullOrEmpty(lt)) T.LineTypes.TryGetValue("2-2", out lt);
                        }
                        double? alpha = g.StrokeOpacity;
                        double[] e = g.Ellipse;
                        if (e != null && Math.Abs(At(e, 2) - At(e, 3)) < .005 * Js.Max(At(e, 2), At(e, 3)))
                        {
                            w.Head("CIRCLE", lay, g.Stroke, lt, lw, o.Scale, alpha);
                            w.L(100, "AcDbCircle"); w.L(10, w.X(At(e, 0))); w.L(20, w.Y(At(e, 1))); w.L(30, 0); w.L(40, N4((At(e, 2) + At(e, 3)) / 2 * k));
                        }
                        else if (e != null)
                        {
                            bool maj = At(e, 2) >= At(e, 3);
                            w.Head("ELLIPSE", lay, g.Stroke, lt, lw, o.Scale, alpha);
                            w.L(100, "AcDbEllipse"); w.L(10, w.X(At(e, 0))); w.L(20, w.Y(At(e, 1))); w.L(30, 0);
                            w.L(11, N4(maj ? At(e, 2) * k : 0)); w.L(21, N4(maj ? 0 : At(e, 3) * k)); w.L(31, 0); w.L(210, 0); w.L(220, 0); w.L(230, 1);
                            w.L(40, N4(maj ? At(e, 3) / At(e, 2) : At(e, 2) / At(e, 3))); w.L(41, 0); w.L(42, N4(2 * Pi));
                        }
                        else
                        {
                            foreach (Sub sp in subs)
                            {
                                if (sp.Pts.Count < 2) continue;
                                if (sp.Pts.Count == 2 && !sp.Closed)
                                {
                                    w.Head("LINE", lay, g.Stroke, lt, lw, o.Scale, alpha); w.L(100, "AcDbLine");
                                    w.L(10, w.X(sp.Pts[0].X)); w.L(20, w.Y(sp.Pts[0].Y)); w.L(30, 0);
                                    w.L(11, w.X(sp.Pts[1].X)); w.L(21, w.Y(sp.Pts[1].Y)); w.L(31, 0);
                                }
                                else
                                {
                                    w.Head("LWPOLYLINE", lay, g.Stroke, lt, lw, o.Scale, alpha); w.L(100, "AcDbPolyline");
                                    w.L(90, sp.Pts.Count); w.L(70, sp.Closed ? 1 : 0);
                                    foreach (P p in sp.Pts) { w.L(10, w.X(p.X)); w.L(20, w.Y(p.Y)); }
                                }
                            }
                        }
                    }
                    if (wantF)
                    {
                        var loops = new List<List<P>>();
                        foreach (Sub sp in subs) if (sp.Pts.Count > 2) loops.Add(sp.Pts);
                        if (loops.Count == 0) continue;
                        if (hasPf)
                        {
                            ProwBoard.Pattern p;
                            if (!pats.TryGetValue(g.PatternFill, out p)) continue;
                            if (!string.IsNullOrEmpty(p.Background) && !IsWhite(p.Background)) w.Hatch(lay, p.Background, loops, g.FillOpacity, null);
                            ProwBoard.Path line = p.Paths.FirstOrDefault(t => !string.IsNullOrEmpty(t.Stroke) && !IsWhite(t.Stroke));
                            string col = line != null ? line.Stroke : (!string.IsNullOrEmpty(g.Stroke) ? g.Stroke : "#000000");
                            Pat pat;
                            if (p.Dxf != null)
                            {
                                pat = new Pat { Def = p.Dxf, S = o.Scale };
                                if (p.Matrix != null) { pat.OrgX = (At(p.Matrix, 4) - bx) * k; pat.OrgY = (by - At(p.Matrix, 5)) * k; }
                            }
                            else pat = PatFor(p, o.Scale);
                            w.Hatch(lay, col, loops, null, pat);
                        }
                        else w.Hatch(lay, g.Fill, loops, g.FillOpacity, null);
                    }
                }
                foreach (ProwBoard.Text t in it.Texts)
                {
                    if (!exp(t.Layer)) continue;
                    string s = (t.S ?? "").Replace("^", "^ ").Replace("%%", "%%%");
                    if (Js.Trim(s).Length == 0) continue;
                    double hgt = t.Size * (o.CapHeight ? Cap(t.Font) : 1) * k;
                    double rot = Js.Atan2(-t.Dy, t.Dx) * 180 / Pi;
                    w.Head("TEXT", t.Layer, t.Colour);
                    w.L(100, "AcDbText"); w.L(10, w.X(t.X)); w.L(20, w.Y(t.Y)); w.L(30, 0); w.L(40, N4(hgt)); w.L(1, s);
                    if (Math.Abs(rot) > 1e-4) w.L(50, N4((rot + 360) % 360));
                    if (t.WidthFactor != 0 && !double.IsNaN(t.WidthFactor) && Math.Abs(t.WidthFactor - 1) > .03) w.L(41, N4(Js.Min(4, Js.Max(.2, t.WidthFactor))));
                    string style;
                    if (t.Font == null || !T.Styles.TryGetValue(t.Font, out style) || string.IsNullOrEmpty(style)) T.Styles.TryGetValue("sans", out style);
                    w.L(7, style); w.L(100, "AcDbText");
                }
            }

            string dxf = T.Dxf ?? "";
            const string marker = "\n  0\nSECTION\n  2\nENTITIES\n";
            int at = dxf.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            if (at > dxf.Length) at = dxf.Length;
            var whole = new StringBuilder(dxf.Length + w.Out.Length);
            whole.Append(dxf, 0, at).Append(w.Out.ToString()).Append(dxf, at, dxf.Length - at);
            dxf = whole.ToString();
            Match seed = HandSeed.Match(dxf);
            if (seed.Success)
            {
                int digits = seed.Index + seed.Length;
                while (digits > seed.Index && Uri.IsHexDigit(dxf[digits - 1])) digits--;
                dxf = dxf.Substring(0, digits) + w.Seed() + dxf.Substring(seed.Index + seed.Length);
            }
            return new Result { Dxf = dxf, Entities = w.Count };
        }

        /// <summary>The page's CAP[font] || .716: how much of the font size the capitals take.</summary>
        private static double Cap(string font)
        {
            switch (font)
            {
                case "serif": return .662;
                case "mono": return .571;
                default: return .716;
            }
        }
    }

    /// <summary>PRoW Bridge - the other files the window saves.</summary>
    public static class ProwExport
    {
        public const string TextListFile = "PRoW-markup-text.csv";

        private static readonly double Pi = BitConverter.Int64BitsToDouble(0x400921FB54442D18L);

        /// <summary>
        /// The text of every markup of every sheet as a CSV list - sheet,
        /// item, kind, layer, text, place, rotation, size, colour, whether a
        /// DXF export holds it, author and date - as the dashboard saved it.
        /// <paramref name="off"/> as ProwDxf.Options.Off; it and
        /// <paramref name="choices"/> only decide the column "in_dxf".
        ///
        /// The string returned starts with the byte order mark, U+FEFF, as a
        /// character of its own, and its lines end CR LF; there is none after
        /// the last line. The file the page saved is this string in UTF-8
        /// with nothing put in front of it: write it with
        /// <see cref="Bytes"/>, or with an encoding that adds no mark of its
        /// own (new UTF8Encoding(false)) - Encoding.UTF8 would write a second
        /// one.
        /// </summary>
        public static string TextList(ProwBoard.Set set, ProwChoices choices, ICollection<string> off)
        {
            var sb = new StringBuilder(1 << 17);
            sb.Append('\ufeff');
            sb.Append("sheet,item,kind,layer,text,x_mm,y_mm,rotation_deg,font_pt,colour,in_dxf,author,date");
            var cells = new string[13];
            foreach (ProwBoard.SheetInfo s in set.Sheets)
            {
                if (s.N == 0) continue;
                ProwBoard.Sheet sheet = set.Sheet(s.Id);
                double h = sheet.Info.H;
                foreach (ProwBoard.Item it in sheet.Items)
                {
                    bool included = ProwBoard.Included(it, choices);
                    foreach (ProwBoard.Text t in it.Texts)
                    {
                        cells[0] = s.Id;
                        cells[1] = it.I.ToString(CultureInfo.InvariantCulture);
                        cells[2] = it.Kind;
                        cells[3] = t.Layer;
                        cells[4] = Js.Trim(t.S ?? "");
                        cells[5] = Js.ToFixed(t.X * ProwBoard.PT, 2);
                        cells[6] = Js.ToFixed((h - t.Y) * ProwBoard.PT, 2);
                        cells[7] = Js.ToFixed((Js.Atan2(-t.Dy, t.Dx) * 180 / Pi + 360) % 360, 1);
                        cells[8] = Js.Str(t.Size);
                        cells[9] = t.Colour;
                        cells[10] = included && ProwDxf.On(sheet, off, t.Layer) ? "yes" : "no";
                        cells[11] = it.Author;
                        cells[12] = it.Date;
                        sb.Append("\r\n");
                        for (int i = 0; i < cells.Length; i++)
                        {
                            if (i > 0) sb.Append(',');
                            string v = cells[i] ?? "";
                            if (v.IndexOf('"') >= 0 || v.IndexOf(',') >= 0 || v.IndexOf('\n') >= 0) sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
                            else sb.Append(v);
                        }
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>A text as the page saved it: UTF-8, nothing put in front of it.</summary>
        public static byte[] Bytes(string text)
        {
            return new UTF8Encoding(false).GetBytes(text ?? "");
        }
    }
}
