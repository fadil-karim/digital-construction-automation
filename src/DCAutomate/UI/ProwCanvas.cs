using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge - the sheet in the middle of the window: the page's
    /// picture with every markup drawn over it from the data, in the colour
    /// of how it stands. The wheel zooms about the pointer, dragging pans, a
    /// click picks a markup or a view. For a job that needs points the clicks
    /// are collected instead, snapping to corners and line ends; for an
    /// export an area is dragged or a base point clicked.
    ///
    /// A control without a layout of its own: one visual for each markup on
    /// each layer, so the 1,271 markups of S-0015 are drawn once and then
    /// only moved. What is on the page is in PDF points, y down
    /// (ProwBoard); what lies over it - frames, the selection, the points
    /// clicked - is drawn in pixels and again whenever the sheet moves.
    /// Nothing here knows of Revit.
    /// </summary>
    internal sealed class ProwCanvas : FrameworkElement
    {
        public enum Tool { Browse, Points, Area, BasePoint }

        /// <summary>By how each markup stands, as the PDF has them, or as an export takes them.</summary>
        public enum Colours { State, Drawn, Export }

        /// <summary>A view's frame on the page.</summary>
        public sealed class Frame
        {
            public string Id = "", Label = "";
            /// <summary>x0, y0, x1, y1, pt.</summary>
            public double[] Rect = null;
            /// <summary>The colour of how far the view is (#rrggbb); null for none.</summary>
            public string Dot = null;
            public bool Part = false;
        }

        // ---------------------------------------------------------------- what it tells the window

        /// <summary>
        /// A markup was clicked: which, where on the page (page points), and -
        /// where the click went for words (WordsFirst) and found some - which
        /// of its lines of text it was on; -1 where it was the markup that was
        /// hit.
        /// </summary>
        public event Action<ProwBoard.Item, double[], int> ItemClicked;
        /// <summary>
        /// A click hit no markup - it was in a view's frame, or on nothing at
        /// all, as ViewClicked or NothingClicked said just before: where on
        /// the page it was (page points).
        /// </summary>
        public event Action<double[]> NoMarkupClicked;
        public event Action<string> ViewClicked;
        public event Action NothingClicked;
        /// <summary>A point was clicked for a job (Tool.Points): all of them so far, in page points.</summary>
        public event Action<List<double[]>> PointsChanged;
        public event Action<double[]> AreaDragged;
        public event Action<double[]> BaseClicked;
        /// <summary>Where the pointer is on the sheet ("412.5, 118.0 mm"); "" off it.</summary>
        public event Action<string> PointerAt;
        public event Action PictureChanged;
        public event Action<Exception> Failed;

        // ---------------------------------------------------------------- constants

        /// <summary>No line is thinner than this on screen, pixels; and how near a click has to be, how far a drag.</summary>
        private const double MinPx = 0.6, PickPx = 6, SnapPx = 12, DragPx = 4;
        /// <summary>How wide a tag by the pointer may get, and how far the pointer may go before the tag does, pixels.</summary>
        private const double TagWidth = 340, TagPx = 90;
        /// <summary>Pixels to a point above which the picture is read at its full size.</summary>
        private const double FullAbove = 1.05;

        private static readonly Color Blue = Color.FromRgb(0x12, 0x40, 0xE0);
        private static readonly Color FrameBlue = Color.FromRgb(0x25, 0x63, 0xEB);
        private static readonly Color Orange = Color.FromRgb(0xD9, 0x77, 0x06);
        private static readonly Color Ghost = Color.FromRgb(0x8A, 0x8F, 0x9C);
        private static readonly double[] GhostDash = { 3, 2 };
        private static readonly double[] DotDash = { 1.2, 1.8 };
        private static readonly Brush Desk = Frozen(new SolidColorBrush(Color.FromRgb(0xE9, 0xEB, 0xEF)));

        private static readonly Typeface Sans = Face("Arial", false), Bold = Face("Arial", true), Black = Face("Arial Black", false),
                                         Serif = Face("Times New Roman", false), Mono = Face("Courier New", false),
                                         Ui = Face("Segoe UI", false),
                                         Slanted = new Typeface(new FontFamily("Arial"), FontStyles.Italic, FontWeights.Normal, FontStretches.Normal);

        private static Typeface Face(string family, bool bold)
        {
            return new Typeface(new FontFamily(family), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        }

        private static T Frozen<T>(T f) where T : Freezable
        {
            if (f.CanFreeze) f.Freeze();
            return f;
        }

        // ---------------------------------------------------------------- what is shown

        private sealed class Part
        {
            public ProwBoard.Item Item;
            public DrawingVisual Visual = new DrawingVisual();
            public List<ProwBoard.Path> Paths = new List<ProwBoard.Path>();
            public List<ProwBoard.Text> Texts = new List<ProwBoard.Text>();
            /// <summary>What it was drawn as last; 0 before it was drawn at all.</summary>
            public long Key;
        }

        private struct How
        {
            public bool Draw, Ghost;
            public double Opacity;
            public Color? Tint;
        }

        private readonly VisualCollection _visuals;
        private readonly ContainerVisual _page = new ContainerVisual();
        private readonly DrawingVisual _paper = new DrawingVisual();
        private readonly DrawingVisual _maskVisual = new DrawingVisual();
        private readonly ContainerVisual _marks = new ContainerVisual();
        private readonly DrawingVisual _over = new DrawingVisual();
        private readonly MatrixTransform _transform = new MatrixTransform();
        private readonly Dictionary<string, ContainerVisual> _layers = new Dictionary<string, ContainerVisual>(StringComparer.Ordinal);

        private ProwBoard.Set _board;
        private ProwBoard.SheetInfo _info;
        private ProwBoard.Sheet _sheet;
        private ProwStatus _status;
        private ProwChoices _choices;
        private ICollection<string> _off;
        private List<Frame> _frames = new List<Frame>();

        private readonly List<Part> _parts = new List<Part>();
        private readonly List<KeyValuePair<ProwBoard.Item, ProwBoard.Path>> _masks = new List<KeyValuePair<ProwBoard.Item, ProwBoard.Path>>();
        private readonly List<ProwBoard.Item> _pictureItems = new List<ProwBoard.Item>();
        private readonly Dictionary<ProwBoard.Path, Geometry> _geometry = new Dictionary<ProwBoard.Path, Geometry>();
        private readonly Dictionary<string, Brush> _patterns = new Dictionary<string, Brush>(StringComparer.Ordinal);
        private readonly Dictionary<string, Pen> _pens = new Dictionary<string, Pen>(StringComparer.Ordinal);
        private readonly Dictionary<string, SolidColorBrush> _brushes = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<Rect, string>> _labels = new List<KeyValuePair<Rect, string>>();
        /// <summary>What the last click said for itself ("Copied: 950 mm"), where it was made (page points), and whether it went well.</summary>
        private double[] _tagAt;
        private string _tagText;
        private bool _tagOk;

        private readonly ProwView.Camera _cam = new ProwView.Camera();
        private bool _fitted = true;
        private double[] _zoomWhenSized;
        private int _bucket = int.MinValue;
        private long _generation = 1;
        private double _dpi = 1;

        private Colours _colours = Colours.State;
        private bool _marked, _onlyLeft, _showNotDrawn, _showFrames = true;
        private ProwBoard.Item _selected;
        private string _selectedView;

        private Tool _tool = Tool.Browse;
        private int _wanted = 1;
        private readonly List<double[]> _points = new List<double[]>();
        private double[] _area, _base, _live, _snap;

        // the mouse
        private bool _down, _dragging, _panning;
        private Point _downAt, _lastAt;
        private double[] _dragFrom;

        // the picture
        private BitmapSource _picture;
        private string _pictureKey, _picturePath;
        private int _pictureToken;
        private Task<BitmapSource> _pending;
        private readonly Dictionary<string, BitmapSource> _cache = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);
        private readonly List<string> _cacheOrder = new List<string>();

        /// <summary>Why the page has no picture; null where it has one, or none is wanted.</summary>
        public string PictureProblem { get; private set; }

        /// <summary>How many paths of the sheet could not be read as outlines.</summary>
        public int BadPaths { get; private set; }

        public ProwCanvas()
        {
            _visuals = new VisualCollection(this);
            _page.Transform = _transform;
            foreach (string layer in ProwBoard.DrawOrder)
            {
                var c = new ContainerVisual();
                _layers[layer] = c;
                _marks.Children.Add(c);
            }
            RenderOptions.SetBitmapScalingMode(_paper, BitmapScalingMode.HighQuality);
            Compose();
            _visuals.Add(_page);
            _visuals.Add(_over);
            ClipToBounds = true;
            Focusable = false;
        }

        protected override int VisualChildrenCount { get { return _visuals.Count; } }

        protected override Visual GetVisualChild(int index) { return _visuals[index]; }

        protected override void OnRender(DrawingContext dc)
        {
            // the desk the page lies on; it also makes the whole control take the mouse
            dc.DrawRectangle(Desk, null, new Rect(0, 0, RenderSize.Width, RenderSize.Height));
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            Safely(() =>
            {
                if (_zoomWhenSized != null)
                {
                    double[] r = _zoomWhenSized;
                    _zoomWhenSized = null;
                    ZoomTo(r);
                }
                else if (_fitted) FitNow();
                else RenderOver();
            });
        }

        /// <summary>The page with the markups over it, or - the PDF as it was marked up - the page alone.</summary>
        private void Compose()
        {
            _page.Children.Clear();
            _page.Children.Add(_paper);
            if (_marked) return;
            _page.Children.Add(_maskVisual);
            _page.Children.Add(_marks);
        }

        private void Safely(Action what)
        {
            try { what(); }
            catch (Exception ex)
            {
                Action<Exception> failed = Failed;
                if (failed != null)
                {
                    try { failed(ex); } catch (Exception) { }
                }
            }
        }

        // ---------------------------------------------------------------- the sheet

        /// <summary>
        /// Another sheet in front. <paramref name="sheet"/> is null where its
        /// markups could not be read: the page's picture is shown alone.
        /// </summary>
        public void Show(ProwBoard.Set board, ProwBoard.SheetInfo info, ProwBoard.Sheet sheet, ProwStatus status, ProwChoices choices)
        {
            _board = board;
            _info = info;
            _sheet = sheet;
            _status = status;
            _choices = choices;
            _selected = null;
            _selectedView = null;
            _frames = new List<Frame>();
            _points.Clear();
            _area = _base = _live = _snap = null;
            _tagAt = null;
            _tagText = null;
            _tool = Tool.Browse;
            Cursor = null;
            _parts.Clear();
            _masks.Clear();
            _pictureItems.Clear();
            _geometry.Clear();
            _patterns.Clear();
            _pens.Clear();
            BadPaths = 0;
            foreach (ContainerVisual c in _layers.Values) c.Children.Clear();
            try { _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch (Exception) { _dpi = 1; }

            if (sheet != null)
            {
                foreach (ProwBoard.Item it in sheet.Items)
                {
                    if (it.Category == "image")
                    {
                        _pictureItems.Add(it);
                        continue;
                    }
                    var mine = new Dictionary<string, Part>(StringComparer.Ordinal);
                    foreach (ProwBoard.Path p in it.Paths)
                    {
                        string group = ProwView.GroupOf(p);
                        if (group == null) continue;
                        if (group == "mask") _masks.Add(new KeyValuePair<ProwBoard.Item, ProwBoard.Path>(it, p));
                        else PartOf(mine, it, group).Paths.Add(p);
                    }
                    foreach (ProwBoard.Text t in it.Texts) PartOf(mine, it, ProwView.GroupOf(t)).Texts.Add(t);
                }
            }

            _generation++;
            _fitted = true;
            _zoomWhenSized = null;
            _bucket = int.MinValue;
            FitNow();
            LoadPicture();
            RenderPaper();
            RenderMarkups();
            RenderOver();
        }

        private Part PartOf(Dictionary<string, Part> mine, ProwBoard.Item it, string group)
        {
            Part part;
            if (mine.TryGetValue(group, out part)) return part;
            part = new Part { Item = it };
            mine[group] = part;
            _parts.Add(part);
            ContainerVisual layer;
            if (!_layers.TryGetValue(group, out layer)) layer = _layers["MK-LINES"];
            layer.Children.Add(part.Visual);
            return part;
        }

        /// <summary>The same sheet, the model another step on: what changed colour is drawn again.</summary>
        public void Update(ProwStatus status, ProwChoices choices)
        {
            // what an export takes follows the ticks alone: nothing is drawn again while they say the same
            bool same = _choices != null && choices != null && _choices.SameAs(choices);
            _status = status;
            _choices = choices;
            if (_colours == Colours.Export && !same) _generation++;
            RenderMarkups();
            RenderOver();
        }

        public bool Marked
        {
            get { return _marked; }
            set
            {
                if (_marked == value) return;
                _marked = value;
                Compose();
                LoadPicture();
                RenderPaper();
                RenderOver();
            }
        }

        public bool OnlyLeft
        {
            get { return _onlyLeft; }
            set
            {
                if (_onlyLeft == value) return;
                _onlyLeft = value;
                Again();
            }
        }

        /// <summary>Show, in grey dashes, what nothing is drawn of: what was replaced, and arrows that are no note's leader.</summary>
        public bool ShowNotDrawn
        {
            get { return _showNotDrawn; }
            set
            {
                if (_showNotDrawn == value) return;
                _showNotDrawn = value;
                Again();
            }
        }

        public bool ShowFrames
        {
            get { return _showFrames; }
            set
            {
                if (_showFrames == value) return;
                _showFrames = value;
                RenderOver();
            }
        }

        public Colours Look
        {
            get { return _colours; }
            set
            {
                if (_colours == value) return;
                _colours = value;
                Again();
            }
        }

        /// <summary>The layers an export leaves out (Colours.Export shows them dimmed).</summary>
        public void SetOff(ICollection<string> off)
        {
            _off = off;
            if (_colours == Colours.Export) Again();
        }

        public void SetFrames(List<Frame> frames)
        {
            _frames = frames ?? new List<Frame>();
            RenderOver();
        }

        public ProwBoard.Item Selected
        {
            get { return _selected; }
            set
            {
                if (_selected == value) return;
                _selected = value;
                RenderOver();
            }
        }

        public string SelectedView
        {
            get { return _selectedView; }
            set
            {
                if (_selectedView == value) return;
                _selectedView = value;
                RenderOver();
            }
        }

        /// <summary>The area an export is cut to, x0, y0, x1, y1 in page points; null for none.</summary>
        public double[] Area
        {
            get { return _area; }
            set
            {
                _area = value;
                RenderOver();
            }
        }

        /// <summary>The page point that is 0,0 in an export; null for the sheet's bottom-left corner.</summary>
        public double[] BasePoint
        {
            get { return _base; }
            set
            {
                _base = value;
                RenderOver();
            }
        }

        private void Again()
        {
            _generation++;
            RenderMarkups();
            RenderOver();
        }

        /// <summary>Whether a markup is there to be seen and clicked.</summary>
        public bool IsShown(ProwBoard.Item it)
        {
            if (it == null) return false;
            if (it.Category == "image") return it.Superseded == null || _showNotDrawn;
            return HowOf(it).Draw;
        }

        // ---------------------------------------------------------------- how a markup is drawn

        private ProwMark MarkOf(ProwBoard.Item it)
        {
            return _status != null ? _status.Of(it.Id) : ProwMark.None;
        }

        private How HowOf(ProwBoard.Item it)
        {
            var h = new How { Draw = true, Opacity = 1 };
            if (_colours == Colours.Export)
            {
                bool? said = _choices != null ? _choices.Of(it.Id, it.ViewId) : null;
                bool included = ProwBoard.Included(it, _choices);
                // what something took the place of, and arrows Revit draws itself: not there unless put in by hand
                if ((it.Superseded != null && said != true) || (it.Category == "arrow" && it.Excluded != null && !included))
                {
                    h.Draw = _showNotDrawn;
                    h.Ghost = true;
                    return h;
                }
                if (!included) h.Opacity = 0.18;
                return h;
            }
            ProwMark m = MarkOf(it);
            if (m == ProwMark.None)
            {
                h.Draw = _showNotDrawn && !_onlyLeft;
                h.Ghost = true;
                return h;
            }
            if (_onlyLeft && !ProwView.IsLeft(m))
            {
                h.Draw = false;
                return h;
            }
            if (_colours == Colours.State) h.Tint = Parse(ProwView.MarkColour(m));
            if (m == ProwMark.Out) h.Opacity = _colours == Colours.State ? 0.5 : 0.3;
            return h;
        }

        /// <summary>The thinnest a line is drawn, in page points: MinPx on screen at the zoom the sheet was last drawn for.</summary>
        private double Floor()
        {
            return _bucket == int.MinValue ? 0.12 : MinPx / Math.Pow(2, _bucket / 2.0);
        }

        private void RenderMarkups()
        {
            double floor = Floor();
            foreach (Part part in _parts)
            {
                How h = HowOf(part.Item);
                long key = !h.Draw ? -1 : _generation * 64 + (long)(int)MarkOf(part.Item) * 4 + (h.Ghost ? 2 : 0) + 1;
                if (part.Key != key)
                {
                    part.Key = key;
                    using (DrawingContext dc = part.Visual.RenderOpen())
                    {
                        if (h.Draw) Draw(dc, part, h, floor);
                    }
                }
                if (h.Draw && Math.Abs(part.Visual.Opacity - h.Opacity) > 1e-6) part.Visual.Opacity = h.Opacity;
            }

            using (DrawingContext dc = _maskVisual.RenderOpen())
            {
                foreach (KeyValuePair<ProwBoard.Item, ProwBoard.Path> mask in _masks)
                {
                    How h = HowOf(mask.Key);
                    if (!h.Draw || h.Ghost) continue;
                    DrawPath(dc, mask.Value, null, false, mask.Key.OnlyMask ? h.Tint : null, floor);
                }
            }
        }

        private void Draw(DrawingContext dc, Part part, How h, double floor)
        {
            ProwBoard.Item it = part.Item;
            bool export = _colours == Colours.Export;
            foreach (ProwBoard.Path p in part.Paths)
            {
                if (export && !h.Ghost)
                {
                    // an export has no leaders: Revit draws those itself (a detail drawn again keeps its own)
                    if (p.Role == "leader" && !it.Redrawn) continue;
                    bool off = _off != null && ((p.Layer != null && _off.Contains(p.Layer)) || (p.RegionLayer != null && _off.Contains(p.RegionLayer)));
                    if (off) dc.PushOpacity(0.28);
                    DrawPath(dc, p, null, false, null, floor);
                    if (off) dc.Pop();
                    continue;
                }
                DrawPath(dc, p, h.Tint, h.Ghost, it.OnlyMask ? h.Tint : null, floor);
            }
            if (h.Ghost) return;                              // what is not drawn shows its lines only
            foreach (ProwBoard.Text t in part.Texts)
            {
                bool off = export && _off != null && t.Layer != null && _off.Contains(t.Layer);
                if (off) dc.PushOpacity(0.28);
                DrawText(dc, t, h.Tint);
                if (off) dc.Pop();
            }
        }

        /// <summary>
        /// One path. <paramref name="tint"/>: the colour everything of the
        /// markup takes (null: as the PDF has it; white stays white, it is
        /// there to hide what is under it). <paramref name="ghost"/>: its
        /// outline alone, in grey dashes. <paramref name="edge"/>: a dotted
        /// edge for a white box, which would not be seen otherwise.
        /// </summary>
        private void DrawPath(DrawingContext dc, ProwBoard.Path p, Color? tint, bool ghost, Color? edge, double floor)
        {
            Geometry g = GeometryOf(p);
            if (g == null) return;
            if (ghost)
            {
                dc.DrawGeometry(null, PenOf(Ghost, Math.Max(0.5, floor), GhostDash, 1), g);
                return;
            }
            Brush fill = null;
            Pen pen = null;
            if (p.PatternFill != null)
            {
                Brush pattern = PatternOf(p.PatternFill);
                if (pattern != null) dc.DrawGeometry(pattern, null, g);
                if (tint.HasValue) fill = BrushOf(tint.Value, 0.2);
                else if (pattern == null) fill = BrushOf(Ghost, 0.25);
            }
            else if (p.Fill != null)
            {
                double a = p.FillOpacity ?? 1;
                if (!tint.HasValue || ProwBoard.NearWhite(p.Fill)) fill = BrushOf(Parse(p.Fill), a);
                else fill = BrushOf(tint.Value, a * (IsSolidMark(p) ? 1 : 0.3));
            }
            if (p.Stroke != null)
            {
                Color c = tint.HasValue && !ProwBoard.NearWhite(p.Stroke) ? tint.Value : Parse(p.Stroke);
                pen = PenOf(c, Math.Max(Math.Max(p.Width, 0.12), floor), p.Dash, p.StrokeOpacity ?? 1);
            }
            else if (edge.HasValue && fill != null)
            {
                pen = PenOf(edge.Value, Math.Max(0.35, floor), DotDash, 0.8);
            }
            if (fill != null || pen != null) dc.DrawGeometry(fill, pen, g);
        }

        /// <summary>A fill that is a mark - an arrowhead, a dimension's tick - and not an area: it takes its colour whole.</summary>
        private static bool IsSolidMark(ProwBoard.Path p)
        {
            if (p.Role == "leader") return true;
            switch (p.Layer)
            {
                case "MK-DIM":
                case "MK-DIMTEXT":
                case "MK-LINES":
                case "MK-INK":
                case "MK-TEXT":
                case "MK-TEXTBOX":
                    return true;
                default:
                    return false;
            }
        }

        private void DrawText(DrawingContext dc, ProwBoard.Text t, Color? tint)
        {
            if (string.IsNullOrEmpty(t.S) || !(t.Size > 0) || t.Size > 3000) return;
            Brush brush = BrushOf(tint ?? Parse(t.Colour), 1);
            var ft = new FormattedText(t.S, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, t.Italic ? Slanted : FaceOf(t.Font), t.Size, brush, _dpi);
            double w = ft.WidthIncludingTrailingWhitespace;
            // the line is as long as it is on the PDF, whatever this machine's font makes of it
            double sx = t.Width > 0 && w > 0.01 ? t.Width / w : 1;
            if (sx < 0.25 || sx > 4) sx = 1;
            double angle = Math.Atan2(t.Dy, t.Dx) * 180 / Math.PI;
            Matrix m = Matrix.Identity;
            m.Scale(sx, 1);
            if (Math.Abs(angle) > 0.01) m.Rotate(angle);
            m.Translate(t.X, t.Y);
            dc.PushTransform(Frozen(new MatrixTransform(m)));
            dc.DrawText(ft, new Point(0, -ft.Baseline));
            dc.Pop();
        }

        private static Typeface FaceOf(string font)
        {
            switch (font)
            {
                case "bold": return Bold;
                case "black": return Black;
                case "serif": return Serif;
                case "mono": return Mono;
                default: return Sans;
            }
        }

        private Geometry GeometryOf(ProwBoard.Path p)
        {
            Geometry g;
            if (_geometry.TryGetValue(p, out g)) return g;
            g = null;
            try
            {
                if (p.Ellipse != null && p.Ellipse.Length >= 4 && p.PatternFill == null)
                    g = new EllipseGeometry(new Point(p.Ellipse[0], p.Ellipse[1]), Math.Abs(p.Ellipse[2]), Math.Abs(p.Ellipse[3]));
                else if (!string.IsNullOrEmpty(p.D))
                    g = Geometry.Parse((p.FillRule == "evenodd" ? "F0 " : "F1 ") + p.D);
                if (g != null && g.CanFreeze) g.Freeze();
            }
            catch (Exception)
            {
                g = null;
                BadPaths++;
            }
            _geometry[p] = g;
            return g;
        }

        /// <summary>A hatch tile as a brush that repeats it; null where the sheet has no such tile, or it cannot be made.</summary>
        private Brush PatternOf(string id)
        {
            Brush b;
            if (_patterns.TryGetValue(id, out b)) return b;
            b = null;
            try
            {
                ProwBoard.Pattern p = _sheet != null ? _sheet.PatternOf(id) : null;
                if (p != null && p.W > 0.01 && p.H > 0.01)
                {
                    var tile = new Rect(p.X, p.Y, p.W, p.H);
                    var drawing = new DrawingGroup();
                    using (DrawingContext dc = drawing.Open())
                    {
                        // the whole tile is painted, so the drawing is as large as the tile whatever its lines reach
                        dc.DrawRectangle(p.Background != null ? (Brush)BrushOf(Parse(p.Background), 1) : Brushes.Transparent, null, tile);
                        dc.PushClip(Frozen(new RectangleGeometry(tile)));
                        foreach (ProwBoard.Path path in p.Paths) DrawPath(dc, path, null, false, null, 0);
                        dc.Pop();
                    }
                    var brush = new DrawingBrush(Frozen(drawing))
                    {
                        TileMode = TileMode.Tile,
                        Stretch = Stretch.Fill,
                        ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = tile,
                        ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = tile,
                    };
                    if (p.Matrix != null && p.Matrix.Length >= 6)
                        brush.Transform = Frozen(new MatrixTransform(p.Matrix[0], p.Matrix[1], p.Matrix[2], p.Matrix[3], p.Matrix[4], p.Matrix[5]));
                    RenderOptions.SetCachingHint(brush, CachingHint.Cache);
                    b = Frozen(brush);
                }
            }
            catch (Exception) { b = null; }
            _patterns[id] = b;
            return b;
        }

        private static Color Parse(string hex)
        {
            if (hex != null && hex.Length == 7 && hex[0] == '#')
            {
                int v;
                if (int.TryParse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                    return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            }
            return Colors.Black;
        }

        private SolidColorBrush BrushOf(Color c, double opacity)
        {
            if (opacity < 0) opacity = 0;
            if (opacity > 1) opacity = 1;
            byte a = (byte)Math.Round(opacity * 255);
            string key = c.R.ToString("X2", CultureInfo.InvariantCulture) + c.G.ToString("X2", CultureInfo.InvariantCulture) +
                         c.B.ToString("X2", CultureInfo.InvariantCulture) + a.ToString("X2", CultureInfo.InvariantCulture);
            SolidColorBrush b;
            if (_brushes.TryGetValue(key, out b)) return b;
            b = Frozen(new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)));
            _brushes[key] = b;
            return b;
        }

        /// <summary>A pen in page points; its dashes are lengths in points too.</summary>
        private Pen PenOf(Color c, double thickness, double[] dash, double opacity)
        {
            string key = c.ToString() + "|" + thickness.ToString("0.####", CultureInfo.InvariantCulture) + "|" +
                         opacity.ToString("0.##", CultureInfo.InvariantCulture) + "|" +
                         (dash == null ? "" : string.Join(",", dash.Select(d => d.ToString("0.##", CultureInfo.InvariantCulture))));
            Pen pen;
            if (_pens.TryGetValue(key, out pen)) return pen;
            pen = NewPen(BrushOf(c, opacity), thickness, dash);
            _pens[key] = pen;
            return pen;
        }

        private static Pen NewPen(Brush brush, double thickness, double[] dash)
        {
            var pen = new Pen(brush, thickness)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Flat,
                EndLineCap = PenLineCap.Flat,
                DashCap = PenLineCap.Flat,
            };
            if (dash != null && dash.Length > 0 && thickness > 1e-6)
                pen.DashStyle = Frozen(new DashStyle(dash.Select(d => Math.Max(Math.Abs(d), 0.05) / thickness), 0));
            return Frozen(pen);
        }

        // ---------------------------------------------------------------- the page and its picture

        private void RenderPaper()
        {
            using (DrawingContext dc = _paper.RenderOpen())
            {
                if (_info == null) return;
                var page = new Rect(0, 0, _info.W, _info.H);
                dc.DrawRectangle(Brushes.White, null, page);
                if (_picture != null) dc.DrawImage(_picture, page);
            }
        }

        private void LoadPicture()
        {
            string rel = _info == null ? null : (_marked ? _info.Marked : _info.Clean);
            if (string.IsNullOrEmpty(rel) && _info != null) rel = _marked ? _info.Clean : _info.Marked;      // the one there is
            string path = string.IsNullOrEmpty(rel) || _board == null ? null : _board.PathOf(rel);
            bool full = _cam.Scale > FullAbove;
            string key = path == null ? null : path + (full ? "|full" : "|page");
            if (key == _pictureKey) return;

            // the same picture, finer or coarser: the one shown stays until the other is there
            bool same = path != null && path == _picturePath && _picture != null;
            _pictureKey = key;
            _picturePath = path;
            int token = ++_pictureToken;
            _pending = null;
            PictureProblem = null;
            if (!same) _picture = null;
            if (path == null)
            {
                RenderPaper();
                Tell(PictureChanged);
                return;
            }
            BitmapSource have;
            if (_cache.TryGetValue(key, out have))
            {
                _picture = have;
                RenderPaper();
                Tell(PictureChanged);
                return;
            }
            if (!same) RenderPaper();
            int width = full ? 0 : (int)Math.Round(_info.W);
            System.Windows.Threading.Dispatcher ui = Dispatcher;
            Task<BitmapSource> task = Task.Run(() => Read(path, width));
            _pending = task;
            task.ContinueWith(t =>
            {
                Exception seen = t.Exception;          // looked at, so that nobody else has to
                try { ui.BeginInvoke(new Action(() => Arrived(token, key, t))); }
                catch (Exception) { }
            });
        }

        private static BitmapSource Read(string path, int width)
        {
            using (System.IO.FileStream f = System.IO.File.OpenRead(path))
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (width > 0) b.DecodePixelWidth = width;
                b.StreamSource = f;
                b.EndInit();
                b.Freeze();
                return b;
            }
        }

        private void Arrived(int token, string key, Task<BitmapSource> t)
        {
            if (token != _pictureToken || _pending != t) return;
            _pending = null;
            Safely(() =>
            {
                if (t.IsFaulted || t.IsCanceled || t.Result == null)
                {
                    Exception ex = t.Exception != null ? t.Exception.GetBaseException() : null;
                    if (_picture == null)
                        PictureProblem = "The picture of this sheet could not be read" + (ex != null ? ": " + ex.Message : ".");
                }
                else
                {
                    Keep(key, t.Result);
                    _picture = t.Result;
                }
                RenderPaper();
                Tell(PictureChanged);
            });
        }

        /// <summary>The pictures read last stay at hand: one at full size, two at the size of the page.</summary>
        private void Keep(string key, BitmapSource picture)
        {
            bool full = key.EndsWith("|full", StringComparison.Ordinal);
            foreach (string old in _cacheOrder.ToList())
            {
                bool oldFull = old.EndsWith("|full", StringComparison.Ordinal);
                if (full && oldFull) Discard(old);
            }
            _cache[key] = picture;
            _cacheOrder.Remove(key);
            _cacheOrder.Add(key);
            while (_cacheOrder.Count(k => !k.EndsWith("|full", StringComparison.Ordinal)) > 2)
                Discard(_cacheOrder.First(k => !k.EndsWith("|full", StringComparison.Ordinal)));
        }

        private void Discard(string key)
        {
            _cache.Remove(key);
            _cacheOrder.Remove(key);
        }

        /// <summary>
        /// Wait for the picture that is being read and show it - for a picture
        /// of the window taken right after a step, and for the first look at it.
        /// </summary>
        public void FinishLoading()
        {
            Task<BitmapSource> t = _pending;
            if (t == null) return;
            try { t.Wait(10000); } catch (Exception) { }
            if (t.IsCompleted) Arrived(_pictureToken, _pictureKey, t);
        }

        private void Tell(Action what)
        {
            if (what == null) return;
            try { what(); } catch (Exception) { }
        }

        // ---------------------------------------------------------------- where the sheet is

        private void FitNow()
        {
            if (_info == null || ActualWidth < 2 || ActualHeight < 2) return;
            _cam.Fit(0, 0, _info.W, _info.H, ActualWidth, ActualHeight, 14);
            Moved();
        }

        public void Fit()
        {
            _fitted = true;
            _zoomWhenSized = null;
            FitNow();
        }

        /// <summary>Show a rectangle of the page (x0, y0, x1, y1, pt) as large as it fits.</summary>
        public void ZoomTo(double[] rect)
        {
            if (rect == null || rect.Length < 4 || _info == null) return;
            if (ActualWidth < 2 || ActualHeight < 2)
            {
                _zoomWhenSized = rect;
                return;
            }
            _cam.Fit(rect[0], rect[1], rect[2], rect[3], ActualWidth, ActualHeight, 10);
            _cam.ZoomAt(ActualWidth / 2, ActualHeight / 2, 1, _info.W, ActualWidth);       // within the limits of the wheel
            _fitted = false;
            Moved();
        }

        /// <summary>Show a markup with room around it: as much again as it is large, 60 by 40 points at least.</summary>
        public void ZoomTo(ProwBoard.Item it)
        {
            double[] b = it == null ? null : (it.Box ?? it.Rect);
            if (b == null || b.Length < 4) return;
            double w = Math.Max(b[2] - b[0], 60), h = Math.Max(b[3] - b[1], 40);
            double cx = (b[0] + b[2]) / 2, cy = (b[1] + b[3]) / 2;
            ZoomTo(new[] { cx - w * 1.5, cy - h * 1.5, cx + w * 1.5, cy + h * 1.5 });
        }

        /// <summary>Zoom by a factor about the middle of what is shown.</summary>
        public void ZoomBy(double factor)
        {
            if (_info == null || ActualWidth < 2) return;
            _cam.ZoomAt(ActualWidth / 2, ActualHeight / 2, factor, _info.W, ActualWidth);
            _fitted = false;
            Moved();
        }

        /// <summary>The page point in the middle of what is shown; null before there is a sheet.</summary>
        public double[] Centre()
        {
            if (_info == null || ActualWidth < 2) return null;
            return _cam.ToPage(ActualWidth / 2, ActualHeight / 2);
        }

        private void Moved()
        {
            _transform.Matrix = new Matrix(_cam.Scale, 0, 0, _cam.Scale, _cam.X, _cam.Y);
            int bucket = (int)Math.Round(Math.Log(Math.Max(_cam.Scale, 1e-6), 2) * 2);
            if (bucket != _bucket)
            {
                double was = Math.Max(Floor(), 0.12);
                bool first = _bucket == int.MinValue;
                _bucket = bucket;
                if (first || Math.Abs(was - Math.Max(Floor(), 0.12)) > 1e-9)
                {
                    // lines keep their least width on screen: drawn again for this zoom
                    _generation++;
                    _pens.Clear();
                    RenderMarkups();
                }
            }
            LoadPicture();
            RenderOver();
        }

        private Rect Screen(double x0, double y0, double x1, double y1)
        {
            double s = _cam.Scale;
            return new Rect(new Point(x0 * s + _cam.X, y0 * s + _cam.Y), new Point(x1 * s + _cam.X, y1 * s + _cam.Y));
        }

        private Rect Screen(double[] r)
        {
            return Screen(r[0], r[1], r[2], r[3]);
        }

        private Point ScreenPoint(double[] p)
        {
            return new Point(p[0] * _cam.Scale + _cam.X, p[1] * _cam.Scale + _cam.Y);
        }

        // ---------------------------------------------------------------- what lies over the sheet, in pixels

        private Pen PenPx(Color c, double px, double[] dashPx, double opacity)
        {
            return NewPen(BrushOf(c, opacity), px, dashPx);
        }

        private void RenderOver()
        {
            _labels.Clear();
            using (DrawingContext dc = _over.RenderOpen())
            {
                if (_info == null) return;
                double s = _cam.Scale;
                dc.DrawRectangle(null, PenPx(Color.FromRgb(0xB4, 0xBA, 0xC4), 1, null, 1), Screen(0, 0, _info.W, _info.H));

                // pasted pictures: nothing of them is drawn, a frame says where they are
                if (!_marked)
                {
                    foreach (ProwBoard.Item it in _pictureItems)
                    {
                        if (!IsShown(it)) continue;
                        double[] r = it.Rect ?? it.Box;
                        if (r == null || r.Length < 4) continue;
                        Rect at = Screen(r);
                        dc.DrawRectangle(null, PenPx(Blue, 1, new double[] { 6, 4 }, 1), at);
                        if (at.Width > 90)
                            Label(dc, it.Superseded != null ? "Pasted picture \u00b7 drawn again" : "Pasted picture \u00b7 nothing to draw", at.X + 5, at.Y + 4,
                                  Math.Max(40, at.Width - 14), Blue, null, null);
                    }
                }

                // the views' frames, then their names over them
                if (_showFrames || _selectedView != null)
                {
                    foreach (Frame f in _frames)
                    {
                        bool on = f.Id == _selectedView;
                        if ((!_showFrames && !on) || f.Rect == null || f.Rect.Length < 4) continue;
                        Rect at = Screen(f.Rect);
                        if (on) dc.DrawRectangle(BrushOf(FrameBlue, 0.05), PenPx(FrameBlue, 2.6, null, 1), at);
                        else dc.DrawRectangle(null, PenPx(FrameBlue, f.Part ? 1 : 1.4, f.Part ? new double[] { 3, 4 } : new double[] { 8, 5 }, f.Part ? 0.7 : 1), at);
                    }
                    foreach (Frame f in _frames)
                    {
                        bool on = f.Id == _selectedView;
                        if ((!_showFrames && !on) || f.Rect == null || f.Rect.Length < 4 || string.IsNullOrEmpty(f.Label)) continue;
                        if (f.Part && !on) continue;
                        Rect at = Screen(f.Rect);
                        if (at.Width < 70 || at.Right < 0 || at.Bottom < 0 || at.Left > ActualWidth || at.Top > ActualHeight) continue;
                        Rect label = Label(dc, f.Label, at.X + 5, at.Y + 4, Math.Max(40, at.Width - 14), FrameBlue, f.Dot, on ? (Color?)FrameBlue : null);
                        _labels.Add(new KeyValuePair<Rect, string>(label, f.Id));
                    }
                }

                // the markup that is selected: its lines, and a box around it
                ProwBoard.Item sel = _selected;
                if (sel != null)
                {
                    Pen along = NewPen(BrushOf(Blue, 0.55), 3 / Math.Max(s, 1e-6), null);
                    dc.PushTransform(_transform);
                    foreach (ProwBoard.Path p in sel.Paths)
                    {
                        if (ProwView.GroupOf(p) == null) continue;
                        Geometry g = GeometryOf(p);
                        if (g != null) dc.DrawGeometry(null, along, g);
                    }
                    dc.Pop();
                    double[] b = sel.Box ?? sel.Rect;
                    if (b != null && b.Length >= 4)
                    {
                        Rect at = Screen(b);
                        at.Inflate(4, 4);
                        dc.DrawRectangle(null, PenPx(Colors.White, 2.4, null, 0.75), at);
                        dc.DrawRectangle(null, PenPx(Blue, 1.4, new double[] { 5, 3 }, 1), at);
                    }
                }

                // an export's area and base point
                if (_colours == Colours.Export || _tool == Tool.Area || _tool == Tool.BasePoint)
                {
                    double[] a = _live ?? _area;
                    if (a != null && a.Length >= 4)
                        dc.DrawRectangle(BrushOf(Orange, 0.08), PenPx(Orange, 1.6, new double[] { 6, 4 }, 1), Screen(a));
                    if (_base != null && _base.Length >= 2) Cross(dc, _base, "0,0", Orange);
                }

                // the points clicked for a job, in their order
                for (int i = 0; i < _points.Count; i++)
                    Cross(dc, _points[i], (i + 1).ToString(CultureInfo.InvariantCulture), Blue);
                if (_snap != null && (_tool == Tool.Points || _tool == Tool.BasePoint))
                {
                    Point c = ScreenPoint(_snap);
                    dc.DrawRectangle(BrushOf(Colors.White, 0.7), PenPx(_tool == Tool.Points ? Blue : Orange, 1.6, null, 1), new Rect(c.X - 4.5, c.Y - 4.5, 9, 9));
                }

                // what the last click said for itself, by the place it was made at: within the window, and not
                // where that place has been moved out of sight
                if (_tagAt != null && !string.IsNullOrEmpty(_tagText))
                {
                    Point c = ScreenPoint(_tagAt);
                    if (c.X >= 0 && c.Y >= 0 && c.X <= ActualWidth && c.Y <= ActualHeight)
                    {
                        Color colour = _tagOk ? Blue : Orange;
                        Label(dc, _tagText, c.X + 12, c.Y - 30 < 6 ? c.Y + 16 : c.Y - 30, Math.Min(TagWidth, Math.Max(60, ActualWidth - 12)), colour, null, colour, ActualWidth);
                    }
                }
            }
        }

        /// <summary>
        /// A short text on a white tag; where it was drawn. <paramref name="dot"/>: a spot of that colour before it.
        /// <paramref name="within"/>: the width it is kept within, moved left as far as that takes (0: where it is put).
        /// </summary>
        private Rect Label(DrawingContext dc, string text, double x, double y, double maxWidth, Color colour, string dot, Color? edge, double within = 0)
        {
            double lead = dot != null ? 13 : 0;
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 11.5, BrushOf(colour, 1), _dpi)
            {
                MaxTextWidth = Math.Max(20, maxWidth - 10 - lead),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            double wide = Math.Min(ft.WidthIncludingTrailingWhitespace, ft.MaxTextWidth) + 10 + lead;
            if (within > 0) x = Math.Max(6, Math.Min(x, within - wide - 6));
            var box = new Rect(x, y, wide, ft.Height + 4);
            dc.DrawRoundedRectangle(BrushOf(Colors.White, 0.9), edge.HasValue ? PenPx(edge.Value, 1, null, 1) : null, box, 3, 3);
            if (dot != null) dc.DrawEllipse(BrushOf(Parse(dot), 1), null, new Point(x + 9, y + box.Height / 2), 4, 4);
            dc.DrawText(ft, new Point(x + 5 + lead, y + 2));
            return box;
        }

        private void Cross(DrawingContext dc, double[] point, string text, Color colour)
        {
            Point c = ScreenPoint(point);
            Pen halo = PenPx(Colors.White, 4, null, 0.85), line = PenPx(colour, 1.6, null, 1);
            foreach (Pen pen in new[] { halo, line })
            {
                dc.DrawLine(pen, new Point(c.X - 12, c.Y), new Point(c.X + 12, c.Y));
                dc.DrawLine(pen, new Point(c.X, c.Y - 12), new Point(c.X, c.Y + 12));
            }
            dc.DrawEllipse(BrushOf(Colors.White, 0.6), line, c, 6, 6);
            Label(dc, text, c.X + 9, c.Y - 24, 80, colour, null, colour);
        }

        // ---------------------------------------------------------------- points, areas

        public Tool Mode { get { return _tool; } }

        /// <summary>The points clicked so far (Tool.Points), in page points.</summary>
        public List<double[]> Points { get { return new List<double[]>(_points); } }

        /// <summary>Clicks are for something else now: points for a job, an area or a base point for an export.</summary>
        public void Begin(Tool tool, int points)
        {
            _tool = tool;
            _wanted = Math.Max(points, 1);
            _points.Clear();
            _live = _snap = null;
            _down = _dragging = _panning = false;
            Cursor = tool == Tool.Browse ? null : Cursors.Cross;
            RenderOver();
        }

        /// <summary>Back to picking markups. The points clicked stay on the sheet where the job they were for is under way.</summary>
        public void End(bool keepPoints)
        {
            _tool = Tool.Browse;
            if (!keepPoints) _points.Clear();
            _live = _snap = null;
            Cursor = null;
            RenderOver();
        }

        public void ClearPoints()
        {
            if (_points.Count == 0) return;
            _points.Clear();
            RenderOver();
        }

        /// <summary>A point for the job, in page points - a click, or a step of a picture taken without anybody clicking.</summary>
        public void AddPoint(double x, double y)
        {
            if (_tool != Tool.Points || _points.Count >= _wanted) return;
            _points.Add(new[] { x, y });
            RenderOver();
            Action<List<double[]>> changed = PointsChanged;
            if (changed != null) changed(new List<double[]>(_points));
        }

        /// <summary>How far from a markup a click still hits it, in page points: less the closer the sheet is looked at.</summary>
        public double Reach { get { return PickPx / Math.Max(_cam.Scale, 1e-9); } }

        /// <summary>
        /// A click is for words: where it is on a line of text, the markup
        /// that line is of is hit, whatever else lies there - a line through
        /// the words, a shape around them (ProwView.PickWords).
        /// </summary>
        public bool WordsFirst { get; set; }

        /// <summary>
        /// A word or two by a place on the page (page points), on a white
        /// tag: what a click there did. It stays until the next click, or
        /// until the pointer has left the place. A null text takes it away.
        /// </summary>
        public void SayAt(double[] at, string text, bool ok)
        {
            bool none = at == null || at.Length < 2 || string.IsNullOrEmpty(text);
            if (none && _tagAt == null) return;
            _tagAt = none ? null : new[] { at[0], at[1] };
            _tagText = none ? null : text;
            _tagOk = ok;
            RenderOver();
        }

        /// <summary>What a click on the sheet at a page point does, without a mouse - a step of a picture taken with nobody clicking.</summary>
        public void Click(double x, double y)
        {
            Safely(() =>
            {
                if (_info == null) return;
                double[] s = _cam.ToScreen(x, y);
                Clicked(new Point(s[0], s[1]));
            });
        }

        // ---------------------------------------------------------------- the mouse

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            Safely(() =>
            {
                if (_info == null || ActualWidth < 2) return;
                Point p = e.GetPosition(this);
                _cam.ZoomAt(p.X, p.Y, Math.Exp(e.Delta * 0.0013), _info.W, ActualWidth);
                _fitted = false;
                Moved();
            });
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Safely(() =>
            {
                if (_info == null) return;
                if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle) return;
                Point p = e.GetPosition(this);
                _down = true;
                _dragging = false;
                // the middle button always moves the sheet; the left one drags an area where one is asked for
                _panning = e.ChangedButton == MouseButton.Middle || _tool != Tool.Area;
                _downAt = _lastAt = p;
                _dragFrom = _cam.ToPage(p.X, p.Y);
                CaptureMouse();
                e.Handled = true;
            });
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Safely(() =>
            {
                if (_info == null) return;
                Point p = e.GetPosition(this);
                double[] at = _cam.ToPage(p.X, p.Y);
                if (_down && IsMouseCaptured)
                {
                    if (!_dragging && (Math.Abs(p.X - _downAt.X) > DragPx || Math.Abs(p.Y - _downAt.Y) > DragPx)) _dragging = true;
                    if (_dragging)
                    {
                        if (_panning)
                        {
                            _cam.Pan(p.X - _lastAt.X, p.Y - _lastAt.Y);
                            _fitted = false;
                            _lastAt = p;
                            Moved();
                        }
                        else
                        {
                            _live = new[] { Math.Min(_dragFrom[0], at[0]), Math.Min(_dragFrom[1], at[1]), Math.Max(_dragFrom[0], at[0]), Math.Max(_dragFrom[1], at[1]) };
                            RenderOver();
                        }
                    }
                }
                else if (_tool == Tool.Points || _tool == Tool.BasePoint)
                {
                    double[] near = _sheet != null ? ProwView.Snap(_sheet, at[0], at[1], SnapPx / _cam.Scale, IsShown) : at;
                    double[] snap = Math.Abs(near[0] - at[0]) > 1e-9 || Math.Abs(near[1] - at[1]) > 1e-9 ? near : null;
                    bool changed = (snap == null) != (_snap == null) ||
                                   (snap != null && (Math.Abs(snap[0] - _snap[0]) > 1e-9 || Math.Abs(snap[1] - _snap[1]) > 1e-9));
                    _snap = snap;
                    if (changed) RenderOver();
                }

                if (_tagAt != null && !_down)
                {
                    Point tag = ScreenPoint(_tagAt);
                    if (Math.Abs(p.X - tag.X) > TagPx || Math.Abs(p.Y - tag.Y) > TagPx) SayAt(null, null, true);
                }

                Action<string> pointer = PointerAt;
                if (pointer != null)
                {
                    bool on = at[0] >= 0 && at[1] >= 0 && at[0] <= _info.W && at[1] <= _info.H;
                    if (!on) pointer("");
                    else
                    {
                        Prow.P mm = ProwBoard.ToPage(_info, at[0], at[1]);
                        pointer(mm.X.ToString("0.0", CultureInfo.InvariantCulture) + ", " + mm.Y.ToString("0.0", CultureInfo.InvariantCulture) + " mm");
                    }
                }
            });
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            Safely(() =>
            {
                if (!_down) return;
                bool wasDragging = _dragging, wasPanning = _panning;
                // taken before the mouse is let go of: letting go ends a drag that was not finished (OnLostMouseCapture)
                double[] a = _live;
                _down = _dragging = false;
                _live = null;
                if (IsMouseCaptured) ReleaseMouseCapture();
                if (_info == null) return;
                Point p = e.GetPosition(this);
                if (!wasDragging)
                {
                    if (e.ChangedButton == MouseButton.Left) Clicked(p);
                    return;
                }
                if (wasPanning) return;
                RenderOver();
                Action<double[]> dragged = AreaDragged;
                if (a != null && (a[2] - a[0]) * _cam.Scale > 4 && (a[3] - a[1]) * _cam.Scale > 4 && dragged != null) dragged(a);
            });
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _down = _dragging = false;
            if (_live != null)
            {
                _live = null;
                Safely(RenderOver);
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            Safely(() =>
            {
                if (_snap != null)
                {
                    _snap = null;
                    RenderOver();
                }
                SayAt(null, null, true);
                Action<string> pointer = PointerAt;
                if (pointer != null) pointer("");
            });
        }

        private void Clicked(Point p)
        {
            double[] at = _cam.ToPage(p.X, p.Y);
            SayAt(null, null, true);
            if (_tool == Tool.Area) return;
            if (_tool == Tool.Points || _tool == Tool.BasePoint)
            {
                if (at[0] < 0 || at[1] < 0 || at[0] > _info.W || at[1] > _info.H) return;         // not on the sheet
                double[] pt = _sheet != null ? ProwView.Snap(_sheet, at[0], at[1], SnapPx / _cam.Scale, IsShown) : at;
                if (_tool == Tool.BasePoint)
                {
                    Action<double[]> picked = BaseClicked;
                    if (picked != null) picked(pt);
                }
                else AddPoint(pt[0], pt[1]);
                return;
            }

            // a view's name; else the markup under the pointer - its words first, where the click is for them;
            // else the view whose frame it is in
            foreach (KeyValuePair<Rect, string> label in _labels)
            {
                if (!label.Key.Contains(p)) continue;
                Action<string> view = ViewClicked;
                if (view != null) view(label.Value);
                return;
            }
            ProwBoard.Item it = null;
            int line = -1;
            if (_sheet != null && WordsFirst) it = ProwView.PickWords(_sheet, at[0], at[1], Reach, IsShown, out line);
            if (it == null && _sheet != null) it = ProwView.Pick(_sheet, at[0], at[1], Reach, IsShown);
            if (it != null)
            {
                Action<ProwBoard.Item, double[], int> item = ItemClicked;
                if (item != null) item(it, at, line);
                return;
            }
            Frame best = null;
            double bestArea = double.MaxValue;
            foreach (Frame f in _frames)
            {
                double[] r = f.Rect;
                if (r == null || r.Length < 4 || at[0] < r[0] || at[0] > r[2] || at[1] < r[1] || at[1] > r[3]) continue;
                double area = (r[2] - r[0]) * (r[3] - r[1]);
                if (area < bestArea)
                {
                    best = f;
                    bestArea = area;
                }
            }
            if (best != null)
            {
                Action<string> view = ViewClicked;
                if (view != null) view(best.Id);
            }
            else
            {
                Action nothing = NothingClicked;
                if (nothing != null) nothing();
            }
            Action<double[]> none = NoMarkupClicked;
            if (none != null) none(at);
        }
    }
}
