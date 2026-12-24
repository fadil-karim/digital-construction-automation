using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// Bridge Builder - one of the window's four drawings. The builder
    /// (DCAutomate.Lib.BridgeBuilder) says what is in a drawing in the words
    /// the page's script had for its SVG - lines, rectangles, polygons and
    /// texts with SVG's attribute names - and this draws them the way a
    /// browser draws that SVG: the elevation, plan and section fitted whole
    /// into the room they get, about its middle; the 3D view in the room's
    /// own pixels. It also says what lies under the pointer, which the
    /// window needs for a click, and shows the page's hover: a red glow on
    /// what can be clicked, a line under a blue value, a hand, and the
    /// shape's tip. Nothing here knows of Revit.
    /// </summary>
    internal sealed class BridgeBuilderCanvas : FrameworkElement
    {
        // the page's colours, under the names its style sheet has for them
        private static readonly Dictionary<string, string> Named = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "var(--ink)", "#222222" }, { "var(--muted)", "#666666" }, { "var(--line)", "#DDDDDD" }, { "var(--pane)", "#F4F4F4" },
            { "var(--acc)", "#F2A900" }, { "var(--steel)", "#3A4A5C" }, { "var(--deck)", "#C9B89A" }, { "var(--brace)", "#8A9BB0" },
            { "var(--post)", "#7A7A7A" }, { "var(--stiff)", "#B36B00" }, { "var(--rail)", "#2E7D32" }, { "var(--dim)", "#0B57D0" },
            { "var(--sel)", "#E0003C" },
        };

        public const string Sel = "#E0003C", Dim = "#0B57D0", Label = "#555555", Glow = "#59E0003C", Ground3d = "#FBFBFD";

        /// <summary>How far off a shape a click still counts, in pixels, where it would otherwise hit nothing at all.</summary>
        private const double Reach = 3;

        private static readonly FontFamily Face = new FontFamily("Segoe UI, Arial");
        private static readonly Dictionary<string, Typeface> Faces = new Dictionary<string, Typeface>();
        private static readonly Dictionary<string, Pen> Pens = new Dictionary<string, Pen>();

        private readonly bool _space;
        private BridgeBuilder.Drawing _drawing;
        private readonly Dictionary<BridgeBuilder.Node, Words> _words = new Dictionary<BridgeBuilder.Node, Words>();
        private BridgeBuilder.Node _over;
        private double _dpi = 1;
        private string _pointer;
        private ToolTip _tip;
        private string _tipText;
        private readonly DispatcherTimer _rest;

        /// <summary>A text as it is laid out: where its box is, in the drawing's units.</summary>
        private sealed class Words
        {
            public FormattedText Text;
            public Geometry Halo;
            public double X, Y, W, H;
        }

        /// <param name="space">The 3D view: drawn in the room's own pixels on its pale ground, and the window does its pointing.</param>
        public BridgeBuilderCanvas(bool space)
        {
            _space = space;
            ClipToBounds = true;
            Focusable = false;
            _rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _rest.Tick += (s, e) => ShowTip();
            Unloaded += (s, e) => Quiet();
        }

        // =================================================================
        // what the window asks
        // =================================================================

        /// <summary>Draw this from now on. The builder makes its shapes anew at every change, so what was under the pointer is looked up again.</summary>
        public void Show(BridgeBuilder.Drawing drawing)
        {
            _drawing = drawing;
            _words.Clear();
            _over = null;
            if (!_space && IsMouseOver) Hover(Mouse.GetPosition(this));
            InvalidateVisual();
        }

        /// <summary>The 3D view's pointer, in the page's words: "grab", "grabbing", "move" or "pointer".</summary>
        public string Pointer
        {
            get { return _pointer; }
            set
            {
                if (_pointer == value) return;
                _pointer = value;
                if (!_space) return;
                Cursor = value == "pointer" ? Cursors.Hand : value == "move" ? Cursors.SizeAll : value == "grabbing" ? Cursors.ScrollAll : null;
            }
        }

        /// <summary>
        /// The shape under a point of this control: the topmost one painted
        /// there, as in a browser - whether it takes a click or not. Where
        /// nothing at all is painted there, the nearest shape that takes a
        /// click within three pixels, so that a thin line is not missed by a
        /// hair. Null for none.
        /// </summary>
        public BridgeBuilder.Node At(Point p)
        {
            BridgeBuilder.Drawing d = _drawing;
            if (d == null) return null;
            double s, ox, oy;
            Fit(out s, out ox, out oy);
            if (s <= 0) return null;
            double x = (p.X - ox) / s, y = (p.Y - oy) / s, reach = Reach / s, best = double.MaxValue;
            BridgeBuilder.Node near = null;
            for (int i = d.Nodes.Count - 1; i >= 0; i--)
            {
                BridgeBuilder.Node n = d.Nodes[i];
                if (n.Str("pointer-events") == "none") continue;
                double away = Away(n, x, y);
                if (away <= 0) return n;
                if (away < best && away <= reach && Lit(n))
                {
                    best = away;
                    near = n;
                }
            }
            return near;
        }

        /// <summary>Where a shape is, in this control: the box around it.</summary>
        public Rect BoxOf(BridgeBuilder.Node n)
        {
            double s, ox, oy;
            Fit(out s, out ox, out oy);
            Rect r = Box(n);
            return new Rect(r.X * s + ox, r.Y * s + oy, r.Width * s, r.Height * s);
        }

        /// <summary>Put the tip away: the window is no longer in front, or is closing.</summary>
        public void Quiet()
        {
            _rest.Stop();
            if (_tip != null) _tip.IsOpen = false;
        }

        // =================================================================
        // the fit
        // =================================================================

        /// <summary>
        /// From the drawing's units to pixels: the whole box fitted in and
        /// centred, as an SVG's viewBox is (xMidYMid meet). The 3D view has
        /// no box: its units are the pixels.
        /// </summary>
        private void Fit(out double s, out double ox, out double oy)
        {
            s = 1;
            ox = oy = 0;
            BridgeBuilder.Drawing d = _drawing;
            if (_space || d == null || d.W <= 0 || d.H <= 0) return;
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0)
            {
                s = 0;
                return;
            }
            s = Math.Min(w / d.W, h / d.H);
            ox = (w - d.W * s) / 2;
            oy = (h - d.H * s) / 2;
        }

        // =================================================================
        // drawing
        // =================================================================

        protected override void OnRender(DrawingContext dc)
        {
            try { _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch (Exception) { _dpi = 1; }
            double w = ActualWidth, h = ActualHeight;
            // the ground is painted, so that the whole room takes the pointer
            dc.DrawRectangle(_space ? ProwUi.Brush(Ground3d) : Brushes.White, null, new Rect(0, 0, Math.Max(0, w), Math.Max(0, h)));
            BridgeBuilder.Drawing d = _drawing;
            if (d == null || w <= 0 || h <= 0) return;
            double s, ox, oy;
            Fit(out s, out ox, out oy);
            if (s <= 0) return;
            bool moved = s != 1 || ox != 0 || oy != 0;
            if (moved) dc.PushTransform(new MatrixTransform(s, 0, 0, s, ox, oy));
            foreach (BridgeBuilder.Node n in d.Nodes)
            {
                double opacity = n.D("opacity", 1);
                bool faint = opacity < 1;
                if (faint) dc.PushOpacity(Math.Max(0, opacity));
                Paint(dc, n, ReferenceEquals(n, _over));
                if (faint) dc.Pop();
            }
            if (moved) dc.Pop();
        }

        private void Paint(DrawingContext dc, BridgeBuilder.Node n, bool over)
        {
            bool glow = over && n.Is("hit");
            switch (n.Tag)
            {
                case "line":
                {
                    Pen pen = PenOf(n);
                    if (pen == null) return;
                    var a = new Point(n.D("x1"), n.D("y1"));
                    var b = new Point(n.D("x2"), n.D("y2"));
                    if (glow) dc.DrawLine(GlowPen(pen.Thickness), a, b);
                    dc.DrawLine(pen, a, b);
                    return;
                }
                case "rect":
                {
                    double w = n.D("width"), h = n.D("height"), r = Math.Max(0, n.D("rx"));
                    if (w < 0 || h < 0) return;
                    var box = new Rect(n.D("x"), n.D("y"), w, h);
                    Pen pen = PenOf(n);
                    if (glow) dc.DrawRoundedRectangle(null, GlowPen(pen == null ? 0 : pen.Thickness), box, r, r);
                    dc.DrawRoundedRectangle(Colour(n.Str("fill") ?? "#000000"), pen, box, r, r);
                    return;
                }
                case "polygon":
                {
                    Geometry g = Outline(n.Get("points") as double[]);
                    if (g == null) return;
                    Pen pen = PenOf(n);
                    if (glow) dc.DrawGeometry(null, GlowPen(pen == null ? 0 : pen.Thickness), g);
                    dc.DrawGeometry(Colour(n.Str("fill") ?? "#000000"), pen, g);
                    return;
                }
                case "text":
                {
                    Words t = Layout(n);
                    if (t == null) return;
                    var at = new Point(t.X, t.Y);
                    if (t.Halo != null)
                    {
                        dc.PushTransform(new TranslateTransform(t.X, t.Y));
                        dc.DrawGeometry(null, HaloPen, t.Halo);
                        dc.Pop();
                    }
                    if (over && n.Is("dim"))
                    {
                        // the page underlines a blue value under the pointer
                        FormattedText lined = Make(n);
                        lined.SetTextDecorations(TextDecorations.Underline);
                        dc.DrawText(lined, at);
                    }
                    else dc.DrawText(t.Text, at);
                    return;
                }
            }
        }

        private static readonly Pen HaloPen = MakeHalo();

        private static Pen MakeHalo()
        {
            var p = new Pen(Brushes.White, 3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            p.Freeze();
            return p;
        }

        /// <summary>The page's colour words as a brush: a name of its style sheet, #rgb or #rrggbb; null for "none".</summary>
        internal static Brush Colour(string css)
        {
            if (string.IsNullOrEmpty(css) || css == "none") return null;
            string hex;
            if (!Named.TryGetValue(css, out hex)) hex = css;
            if (hex.Length == 4 && hex[0] == '#') hex = "#" + hex[1] + hex[1] + hex[2] + hex[2] + hex[3] + hex[3];
            return ProwUi.Brush(hex);
        }

        /// <summary>What a shape is stroked with: red when it is the one picked out (the page's .sel), nothing without a stroke.</summary>
        private static Pen PenOf(BridgeBuilder.Node n)
        {
            string stroke = n.Is("sel") ? "var(--sel)" : n.Str("stroke");
            if (string.IsNullOrEmpty(stroke) || stroke == "none") return null;
            double width = n.D("stroke-width", 1);
            if (!(width > 0)) return null;
            string dash = n.Str("stroke-dasharray"), cap = n.Str("stroke-linecap") ?? "butt";
            string key = stroke + "|" + width.ToString("R", CultureInfo.InvariantCulture) + "|" + dash + "|" + cap;
            Pen pen;
            lock (Pens)
            {
                if (Pens.TryGetValue(key, out pen)) return pen;
                if (Pens.Count > 600) Pens.Clear();           // the 3D view's widths follow its zoom
            }
            PenLineCap ends = cap == "round" ? PenLineCap.Round : cap == "square" ? PenLineCap.Square : PenLineCap.Flat;
            pen = new Pen(Colour(stroke), width) { StartLineCap = ends, EndLineCap = ends, DashCap = ends, LineJoin = PenLineJoin.Miter };
            double[] dashes = Dashes(dash);
            if (dashes != null)
            {
                // SVG counts a dash in the drawing's units, a pen in its own widths
                var by = new DoubleCollection();
                foreach (double v in dashes) by.Add(v / width);
                pen.DashStyle = new DashStyle(by, 0);
            }
            pen.Freeze();
            lock (Pens) Pens[key] = pen;
            return pen;
        }

        private static double[] Dashes(string dash)
        {
            if (string.IsNullOrEmpty(dash) || dash == "none") return null;
            string[] parts = dash.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            var res = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out res[i]) || res[i] < 0) return null;
            double sum = 0;
            foreach (double v in res) sum += v;
            return res.Length > 0 && sum > 0 ? res : null;
        }

        /// <summary>The page's red shadow round what the pointer is on and can be clicked, as a soft wider stroke under it.</summary>
        private static Pen GlowPen(double width)
        {
            var p = new Pen(ProwUi.Brush(Glow), width + 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        private static Geometry Outline(double[] pts)
        {
            if (pts == null || pts.Length < 4) return null;
            var g = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(pts[0], pts[1]), true, true);
                for (int i = 2; i + 1 < pts.Length; i += 2) c.LineTo(new Point(pts[i], pts[i + 1]), true, false);
            }
            g.Freeze();
            return g;
        }

        // =================================================================
        // texts
        // =================================================================

        private static Typeface FaceOf(bool italic, int weight)
        {
            string key = (italic ? "i" : "n") + weight;
            Typeface t;
            lock (Faces)
            {
                if (Faces.TryGetValue(key, out t)) return t;
                t = new Typeface(Face, italic ? FontStyles.Italic : FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
                Faces[key] = t;
                return t;
            }
        }

        /// <summary>A text in the page's styles: a blue value is semi-bold and blue, a label grey; its own attributes come after.</summary>
        private FormattedText Make(BridgeBuilder.Node n)
        {
            bool dim = n.Is("dim"), lbl = n.Is("lbl");
            int weight = dim ? 600 : 400;
            double given;
            string w = n.Str("font-weight");
            if (w == "bold") weight = 700;
            else if (w != null && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out given) && given >= 1 && given <= 999) weight = (int)given;
            else if (n.Get("font-weight") is double) weight = (int)Math.Max(1, Math.Min(999, (double)n.Get("font-weight")));
            string fill = dim ? Dim : lbl ? Label : "#000000";
            string style = n.Str("style");
            if (style != null && style.StartsWith("fill:", StringComparison.Ordinal)) fill = style.Substring(5).Trim().TrimEnd(';');
            double size = Math.Max(0.5, n.D("font-size", 13));
            return new FormattedText(BridgeBuilder.Shown(n.Text), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, FaceOf(n.Str("font-style") == "italic", weight),
                                     size, Colour(fill) ?? Brushes.Black, _dpi);
        }

        /// <summary>Where a text's box is: its x is the start, middle or end of the words as its anchor says, its y their baseline.</summary>
        private Words Layout(BridgeBuilder.Node n)
        {
            Words t;
            if (_words.TryGetValue(n, out t)) return t;
            FormattedText ft = Make(n);
            double width = ft.WidthIncludingTrailingWhitespace;
            string anchor = n.Str("text-anchor");
            t = new Words
            {
                Text = ft, W = width, H = ft.Height,
                X = n.D("x") - (anchor == "middle" ? width / 2 : anchor == "end" ? width : 0),
                Y = n.D("y") - ft.Baseline,
            };
            if (n.Is("dim") || n.Is("lbl"))
            {
                // the page's white edge round every value and label, so that a line under it does not run through the words
                Geometry g = ft.BuildGeometry(new Point(0, 0));
                if (g != null && !g.IsEmpty())
                {
                    g.Freeze();
                    t.Halo = g;
                }
            }
            _words[n] = t;
            return t;
        }

        // =================================================================
        // what is where
        // =================================================================

        /// <summary>The box round a shape, in the drawing's units.</summary>
        private Rect Box(BridgeBuilder.Node n)
        {
            switch (n.Tag)
            {
                case "line":
                    return new Rect(new Point(n.D("x1"), n.D("y1")), new Point(n.D("x2"), n.D("y2")));
                case "rect":
                    return new Rect(n.D("x"), n.D("y"), Math.Max(0, n.D("width")), Math.Max(0, n.D("height")));
                case "polygon":
                {
                    double[] p = n.Get("points") as double[];
                    if (p == null || p.Length < 2) return new Rect();
                    double x0 = p[0], x1 = p[0], y0 = p[1], y1 = p[1];
                    for (int i = 2; i + 1 < p.Length; i += 2)
                    {
                        x0 = Math.Min(x0, p[i]);
                        x1 = Math.Max(x1, p[i]);
                        y0 = Math.Min(y0, p[i + 1]);
                        y1 = Math.Max(y1, p[i + 1]);
                    }
                    return new Rect(x0, y0, x1 - x0, y1 - y0);
                }
                case "text":
                {
                    Words t = Layout(n);
                    return t == null ? new Rect() : new Rect(t.X, t.Y, t.W, t.H);
                }
            }
            return new Rect();
        }

        /// <summary>How far a point is from what a shape paints, in the drawing's units; nought or less on it.</summary>
        private double Away(BridgeBuilder.Node n, double x, double y)
        {
            switch (n.Tag)
            {
                case "line":
                {
                    string stroke = n.Str("stroke");
                    if (string.IsNullOrEmpty(stroke) || stroke == "none") return double.MaxValue;
                    return Segment(x, y, n.D("x1"), n.D("y1"), n.D("x2"), n.D("y2")) - Math.Max(0, n.D("stroke-width", 1)) / 2;
                }
                case "rect":
                {
                    double w = n.D("width"), h = n.D("height");
                    if (w < 0 || h < 0) return double.MaxValue;
                    return Outside(x, y, n.D("x"), n.D("y"), w, h) - Edge(n) / 2;
                }
                case "polygon":
                {
                    double[] p = n.Get("points") as double[];
                    if (p == null || p.Length < 6) return double.MaxValue;
                    bool inside = false;
                    double near = double.MaxValue;
                    int count = p.Length / 2;
                    for (int i = 0, j = count - 1; i < count; j = i++)
                    {
                        double xi = p[2 * i], yi = p[2 * i + 1], xj = p[2 * j], yj = p[2 * j + 1];
                        if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
                        near = Math.Min(near, Segment(x, y, xi, yi, xj, yj));
                    }
                    return (inside ? 0 : near) - Edge(n) / 2;
                }
                case "text":
                {
                    Words t = Layout(n);
                    return t == null ? double.MaxValue : Outside(x, y, t.X, t.Y, t.W, t.H);
                }
            }
            return double.MaxValue;
        }

        private static double Edge(BridgeBuilder.Node n)
        {
            string stroke = n.Is("sel") ? "var(--sel)" : n.Str("stroke");
            return string.IsNullOrEmpty(stroke) || stroke == "none" ? 0 : Math.Max(0, n.D("stroke-width", 1));
        }

        private static double Outside(double x, double y, double left, double top, double w, double h)
        {
            double dx = Math.Max(Math.Max(left - x, 0), x - (left + w)), dy = Math.Max(Math.Max(top - y, 0), y - (top + h));
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double Segment(double x, double y, double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1, len = dx * dx + dy * dy;
            double t = len <= 0 ? 0 : Math.Max(0, Math.Min(1, ((x - x1) * dx + (y - y1) * dy) / len));
            double px = x1 + t * dx - x, py = y1 + t * dy - y;
            return Math.Sqrt(px * px + py * py);
        }

        /// <summary>What the page lights up under the pointer: anything to click (.hit) and a blue value (.dim).</summary>
        private static bool Lit(BridgeBuilder.Node n)
        {
            return n != null && (n.Is("hit") || n.Is("dim"));
        }

        // =================================================================
        // the pointer over a drawing
        // =================================================================

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_space) Hover(e.GetPosition(this));
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_space) Hover(null);
            Quiet();
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Quiet();
        }

        private void Hover(Point? p)
        {
            BridgeBuilder.Node n = p == null ? null : At(p.Value);
            if (ReferenceEquals(n, _over)) return;
            bool again = Lit(_over) || Lit(n);
            _over = n;
            Cursor = Lit(n) ? Cursors.Hand : null;
            if (again) InvalidateVisual();
            Quiet();
            _tipText = n == null ? null : n.Title;
            if (!string.IsNullOrEmpty(_tipText)) _rest.Start();
        }

        /// <summary>The pointer has rested on a shape that has something to say: its tip, by the pointer.</summary>
        private void ShowTip()
        {
            _rest.Stop();
            if (string.IsNullOrEmpty(_tipText) || !IsMouseOver || Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed) return;
            Window w = Window.GetWindow(this);
            if (w == null || !w.IsActive) return;
            if (_tip == null) _tip = new ToolTip { PlacementTarget = this, Placement = PlacementMode.Mouse };
            _tip.Content = new TextBlock { Text = _tipText, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
            _tip.IsOpen = true;
        }
    }
}
