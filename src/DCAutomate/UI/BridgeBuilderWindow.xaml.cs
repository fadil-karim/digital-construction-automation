using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;
using Shapes = System.Windows.Shapes;

namespace DCAutomate.UI
{
    /// <summary>
    /// Bridges > Bridge Builder - the builder as a window of the add-in,
    /// where pyMEP opened a page in the browser. It is the same builder: the
    /// page's own workings, moved over line by line (DCAutomate.Lib's
    /// BridgeBuilder, held to the page by its tests), say what is drawn, what
    /// a click does, what a ring offers and what a panel holds; this window
    /// only shows that and hands the mouse and the keyboard on. The four
    /// drawings, the tiles, the ring round a click, the box a value is typed
    /// in, the family and settings panels, undo and the design file are the
    /// page's. What is new is the Build button: the page could only save a
    /// file for Bridges > Build Bridge to read, the window builds.
    ///
    /// It stays open beside Revit and reaches the model only through its
    /// host, so the build server can open it on a made-up model and picture
    /// it (Preview and Go). Nothing in this file knows of Revit.
    /// </summary>
    public partial class BridgeBuilderWindow : Window
    {
        private const string Green = "#2E7D32", Warn = "#B00020", Muted = "#666666", Edge = "#BBBBBB";

        private readonly IBridgeBuilderHost _host;
        private readonly BridgeBuilderCanvas _elev = new BridgeBuilderCanvas(false), _plan = new BridgeBuilderCanvas(false),
                                             _sect = new BridgeBuilderCanvas(false), _v3 = new BridgeBuilderCanvas(true);
        private BridgeBuilder _b;
        private bool _ready, _closed, _syncing, _building, _fitted;
        /// <summary>The design file Save design writes over; null until one was chosen.</summary>
        private string _saveTarget;
        private string _postsSaid, _footStatus, _tilesShown;
        /// <summary>The 3D camera as the last fit left it: while nobody has turned, moved or zoomed the view, it stays fitted when the window is resized.</summary>
        private string _fitCam;
        private bool _footWarn;
        private BridgeBuilder.Drawing _elevShown, _planShown, _sectShown, _v3Shown;

        // what lies over the drawings
        private BridgeBuilder.RingState _ringFor;
        private Canvas _ring;
        private BridgeBuilder.EditState _editFor;
        private FrameworkElement _editHolder;
        private TextBox _edit;
        private object _popFor;
        private Border _pop;
        private TextBlock _current;
        private TextBox _find;
        private ListBox _types;
        private ComboBox _level;
        private List<BridgeBuilder.Option> _typesShown;
        private readonly Dictionary<string, FrameworkElement> _fields = new Dictionary<string, FrameworkElement>();

        // a click is a press and a release on the same shape
        private BridgeBuilder.Node _downOn;
        private BridgeBuilderCanvas _downIn;
        private int _drag3 = -1;

        /// <summary>
        /// The window on a bridge. <paramref name="host"/> is its way to the
        /// model (null for a picture of the window), <paramref name="data"/>
        /// what the model gave - the page's DATA - and
        /// <paramref name="opening"/> a first line for the foot: which posts
        /// the bridge is on and how they were measured.
        /// </summary>
        public BridgeBuilderWindow(IBridgeBuilderHost host, JObj data, string opening = null)
        {
            InitializeComponent();
            _host = host;
            Wpf.Setup(this, handleEsc: false, setOwner: host != null && host.Live, track: false);
            // on a small screen the window is as large as the screen lets it be
            Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width));
            Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));
            Root.Focusable = true;
            Root.FocusVisualStyle = null;
            HostElev.Child = _elev;
            HostPlan.Child = _plan;
            HostSect.Child = _sect;
            Host3d.Child = _v3;
            foreach (string[] t in BridgeBuilder.TRUSSES) CmbTruss.Items.Add(new ComboBoxItem { Content = t[1], Tag = t[0] });
            foreach (BridgeBuilderCanvas c in new[] { _elev, _plan, _sect })
            {
                BridgeBuilderCanvas canvas = c;
                canvas.MouseLeftButtonUp += (s, e) => Guard(() => Released(canvas, e, false));
                canvas.MouseRightButtonUp += (s, e) => Guard(() => Released(canvas, e, true));
            }
            _v3.MouseDown += on_v3_down;
            _v3.MouseMove += on_v3_move;
            _v3.MouseUp += on_v3_up;
            _v3.MouseWheel += on_v3_wheel;
            _v3.LostMouseCapture += on_v3_lost;
            _v3.SizeChanged += on_v3_size;
            PreviewMouseDown += on_press;
            PreviewKeyDown += on_key;
            Activated += on_activated;
            Deactivated += (s, e) => Hush();
            Closing += on_closing;
            Closed += on_closed;
            Dispatcher.UnhandledException += on_unhandled;
            if (_host != null) _host.Changed += on_host;
            Open(data, opening);
            _ready = true;
        }

        // =================================================================
        // the build server's pictures
        // =================================================================

        /// <summary>
        /// The window on a made-up model, without Revit, for a picture of it:
        /// a "new" bridge, one "saved" before, a model with no families
        /// ("empty") and a saved design that cannot be laid out ("broken") -
        /// BridgeBuilder.PreviewStages.
        /// </summary>
        public static BridgeBuilderWindow Preview(string stage)
        {
            return new BridgeBuilderWindow(null, BridgeBuilder.PreviewData(stage));
        }

        /// <summary>
        /// Take one step, as somebody at the window would - for the pictures:
        /// "click:elev/Top chord", "ring:Family", "type:3000", "settings",
        /// "set:sp_mode=count", "truss:pratt", "orbit:60,-30" and the rest of
        /// BridgeBuilder.Steps. A step there is nothing to do with does
        /// nothing (DialogShotsTests holds the list of pictures to that).
        /// </summary>
        public void Go(string step)
        {
            Guard(() =>
            {
                UpdateLayout();
                _b.Go(step, new Place(this));
                _b.Settle();
                UpdateLayout();
            });
        }

        /// <summary>Where things are in the window, for a step of a picture: a ring and a box open at a point of it.</summary>
        private sealed class Place : BridgeBuilder.IPlace
        {
            private readonly BridgeBuilderWindow _w;

            public Place(BridgeBuilderWindow w) { _w = w; }

            public double[] Of(BridgeBuilder.Node node)
            {
                BridgeBuilderCanvas c = _w.CanvasOf(node == null ? null : node.In);
                if (c == null) return new[] { 0.0, 0.0 };
                Rect r = c.BoxOf(node);
                Point p = c.TranslatePoint(new Point(r.X + r.Width / 2, r.Y + r.Height / 2), _w.Over);
                return new[] { Math.Round(p.X), Math.Round(p.Y) };
            }

            public double[] SettingsButton()
            {
                Point p = _w.BtnSettings.TranslatePoint(new Point(0, _w.BtnSettings.ActualHeight), _w.Over);
                return new[] { p.X, p.Y };
            }

            public double[] View3D()
            {
                Point p = _w._v3.TranslatePoint(new Point(0, 0), _w.Over);
                return new[] { p.X, p.Y };
            }
        }

        // =================================================================
        // what the add-in asks of the window
        // =================================================================

        /// <summary>The name of the bridge the window is on, as a design file would carry it.</summary>
        public string BridgeName { get { return _b == null ? "" : _b.BridgeName; } }

        /// <summary>Whether the design has changes that are neither built nor saved to a file.</summary>
        public bool Unsaved { get { return _b != null && _b.Dirty; } }

        /// <summary>The button on the ribbon was pressed again, for another bridge: the window moves on to it.</summary>
        public void Reopen(JObj data, string opening = null)
        {
            if (_closed) return;
            try
            {
                Mistake = null;
                Open(data, opening);
                Forward();
            }
            catch (Exception ex) { Fail(ex); }
        }

        /// <summary>Bring the window to the front, out of the taskbar if it is there.</summary>
        public void Forward()
        {
            if (_closed) return;
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
            }
            catch (Exception) { }
        }

        // =================================================================
        // the guards
        // =================================================================

        private void Guard(Action what)
        {
            if (!_ready || _closed || what == null) return;
            try { what(); }
            catch (Exception ex) { Fail(ex); }
        }

        private void Fail(Exception ex)
        {
            try
            {
                Mistake = ProwUi.Why(ex);
                if (TxtFoot == null) return;
                TxtFoot.Text = "That went wrong in this window: " + Mistake;
                TxtFoot.Foreground = ProwUi.Brush(ProwUi.Red);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// What last went wrong in this window's own code, as its foot said
        /// it; null while nothing has. The pictures of the window fail on it,
        /// so a mistake in any of the states they go through shows on the
        /// build server and not in Revit.
        /// </summary>
        public string Mistake { get; private set; }

        /// <summary>
        /// The last net, under all the guards: a mistake in this window's own
        /// code that none of them caught would go up into Revit's message
        /// loop, and could take the work in the model with it. Only what was
        /// thrown from this window's code is held back.
        /// </summary>
        private void on_unhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                if (_closed || e == null || e.Handled || !Mine(e.Exception)) return;
                e.Handled = true;
                Fail(e.Exception);
            }
            catch (Exception) { }
        }

        private static bool Mine(Exception ex)
        {
            for (int deep = 0; ex != null && deep < 8; ex = ex.InnerException, deep++)
            {
                string trace = ex.StackTrace;
                if (trace == null) continue;
                if (trace.IndexOf("DCAutomate.UI.BridgeBuilderWindow", StringComparison.Ordinal) >= 0 ||
                    trace.IndexOf("DCAutomate.UI.BridgeBuilderCanvas", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private void on_closing(object sender, CancelEventArgs e)
        {
            if (_closed || !_ready || e == null) return;
            try
            {
                // a picture of the window is closed without a word
                if (_b == null || !_b.Dirty || _host == null || !_host.Live) return;
                MessageBoxResult answer = MessageBox.Show(this,
                    "'" + _b.BridgeName + "' has changes that are neither built in Revit nor saved to a design file.\n\nClose the builder without them?",
                    "Bridge Builder", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
                if (answer != MessageBoxResult.OK) e.Cancel = true;
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void on_closed(object sender, EventArgs e)
        {
            _closed = true;
            try { Dispatcher.UnhandledException -= on_unhandled; } catch (Exception) { }
            try { if (_host != null) _host.Changed -= on_host; } catch (Exception) { }
            try { Hush(); } catch (Exception) { }
        }

        private void Hush()
        {
            _elev.Quiet();
            _plan.Quiet();
            _sect.Quiet();
            _v3.Quiet();
        }

        // =================================================================
        // the builder and what it shows
        // =================================================================

        /// <summary>The window on a bridge: the page opened on what the model gave.</summary>
        private void Open(JObj data, string opening)
        {
            if (_b != null)
            {
                _b.Changed -= on_changed;
                _b.TrussWanted -= on_truss_wanted;
            }
            bool sized = _v3.ActualWidth > 0 && _v3.ActualHeight > 0;
            _b = sized ? new BridgeBuilder(data, _v3.ActualWidth, _v3.ActualHeight) : new BridgeBuilder(data);
            _fitted = sized;
            _fitCam = sized ? CamNow() : null;
            _b.Later = Later;
            _b.Changed += on_changed;
            _b.TrussWanted += on_truss_wanted;
            _saveTarget = null;
            _postsSaid = null;
            _footStatus = null;
            _downOn = null;
            _downIn = null;
            _building = false;
            // what the model had to say about the bridge's posts - unless the builder has a warning of its own up
            if (!string.IsNullOrEmpty(opening) && string.IsNullOrEmpty(_b.Status)) _b.Say(opening);
            Sync();
        }

        /// <summary>The builder's clock: a ring's choice runs when the click is over, a change becomes a step of undo half a second on.</summary>
        private Action Later(int ms, Action what)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(Math.Max(0, ms)) };
            EventHandler tick = null;
            tick = (s, e) =>
            {
                timer.Stop();
                timer.Tick -= tick;
                Guard(what);
            };
            timer.Tick += tick;
            timer.Start();
            return () =>
            {
                timer.Stop();
                timer.Tick -= tick;
            };
        }

        private void on_changed()
        {
            if (_closed) return;
            try { Sync(); }
            catch (Exception ex) { Fail(ex); }
        }

        private void on_truss_wanted()
        {
            Guard(() => CmbTruss.Focus());
        }

        private BridgeBuilderCanvas CanvasOf(string id)
        {
            return id == "elev" ? _elev : id == "plan" ? _plan : id == "sect" ? _sect : id == "v3" ? _v3 : null;
        }

        /// <summary>Everything the window shows, from the builder as it stands. Cheap where nothing moved: the pointer over the 3D view comes through here.</summary>
        private void Sync()
        {
            if (_syncing || _b == null) return;
            _syncing = true;
            try
            {
                string name = _b.Name ?? "";
                if (TxtName.Text != name) TxtName.Text = name;
                string truss = _b.Truss;
                int at = -1;
                for (int i = 0; i < CmbTruss.Items.Count; i++)
                    if ((string)((ComboBoxItem)CmbTruss.Items[i]).Tag == truss) at = i;
                if (CmbTruss.SelectedIndex != at) CmbTruss.SelectedIndex = at;
                BtnUndo.IsEnabled = _b.CanUndo;
                BtnRedo.IsEnabled = _b.CanRedo;
                Tip(BtnUndo, _b.UndoTitle);
                Tip(BtnRedo, _b.RedoTitle);
                BtnMirrorSpan.IsChecked = _b.MirrorSpanOn;
                BtnMirrorAcross.IsChecked = _b.MirrorAcrossOn;
                BtnBuild.IsEnabled = !_building;

                ShowTiles();
                if (!ReferenceEquals(_elevShown, _b.Elev)) _elev.Show(_elevShown = _b.Elev);
                if (!ReferenceEquals(_planShown, _b.Plan)) _plan.Show(_planShown = _b.Plan);
                if (!ReferenceEquals(_sectShown, _b.Sect)) _sect.Show(_sectShown = _b.Sect);
                if (!ReferenceEquals(_v3Shown, _b.V3)) _v3.Show(_v3Shown = _b.V3);
                _v3.Pointer = _b.Cursor3d;
                string info = _b.Info3d ?? "";
                if (TxtInfo3d.Text != info) TxtInfo3d.Text = info;

                string status = _b.Status ?? "";
                if (status != _footStatus || _b.StatusWarn != _footWarn)
                {
                    _footStatus = status;
                    _footWarn = _b.StatusWarn;
                    TxtFoot.Text = status;
                    TxtFoot.Foreground = ProwUi.Brush(_footWarn ? Warn : Green);
                }

                ShowRing();
                ShowPop();
                ShowEdit();
            }
            finally { _syncing = false; }
        }

        private static void Tip(FrameworkElement on, string tip)
        {
            if (!Equals(on.ToolTip, tip)) on.ToolTip = tip;
        }

        /// <summary>The tiles over the drawings: a figure in bold and what it is; what is too small to build after them, in red.</summary>
        private void ShowTiles()
        {
            var all = new StringBuilder();
            foreach (BridgeBuilder.Tile t in _b.Tiles) all.Append(t.B).Append('\u0001').Append(t.Text).Append('\u0002');
            all.Append(_b.TilesWarn);
            string now = all.ToString();
            if (now == _tilesShown) return;
            _tilesShown = now;
            PnlTiles.Children.Clear();
            foreach (BridgeBuilder.Tile t in _b.Tiles)
            {
                var words = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                words.Inlines.Add(new Run(t.B ?? "") { FontSize = 14, FontWeight = FontWeights.Bold });
                words.Inlines.Add(new Run(" " + (t.Text ?? "")));
                PnlTiles.Children.Add(new Border
                {
                    BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 8), Background = Brushes.White, Child = words,
                });
            }
            if (!string.IsNullOrEmpty(_b.TilesWarn))
                PnlTiles.Children.Add(new TextBlock
                {
                    Text = _b.TilesWarn, FontSize = 12, Foreground = ProwUi.Brush(Warn), VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 8),
                });
        }

        // =================================================================
        // the header
        // =================================================================

        private void on_name(object sender, TextChangedEventArgs e)
        {
            if (_syncing) return;
            Guard(() => _b.Name = TxtName.Text);
        }

        private void on_truss(object sender, SelectionChangedEventArgs e)
        {
            if (_syncing) return;
            Guard(() =>
            {
                var item = CmbTruss.SelectedItem as ComboBoxItem;
                if (item != null && (string)item.Tag != _b.Truss) _b.SetTruss((string)item.Tag);
            });
        }

        private void on_undo(object sender, RoutedEventArgs e) { Guard(() => _b.Undo()); }

        private void on_redo(object sender, RoutedEventArgs e) { Guard(() => _b.Redo()); }

        private void on_settings(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                Point p = BtnSettings.TranslatePoint(new Point(0, BtnSettings.ActualHeight), Over);
                _b.OpenSettings(p.X, p.Y);
            });
        }

        private void on_defaults(object sender, RoutedEventArgs e) { Guard(() => _b.Reset()); }

        private void on_mirror_span(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            Guard(() => _b.MirrorSpan());
        }

        private void on_mirror_across(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            Guard(() => _b.MirrorAcross());
        }

        private void on_fit(object sender, RoutedEventArgs e) { Guard(() => Look(_b.Fit)); }

        private void on_iso(object sender, RoutedEventArgs e) { Guard(() => Look(_b.Iso)); }

        private void on_under(object sender, RoutedEventArgs e) { Guard(() => Look(_b.Under)); }

        /// <summary>One of the looks that fit the bridge into the 3D view: it stays fitted from here on.</summary>
        private void Look(Action look)
        {
            look();
            _fitCam = CamNow();
        }

        private string CamNow()
        {
            BridgeBuilder.Camera c = _b == null ? null : _b.Cam;
            if (c == null) return "";
            var all = new StringBuilder();
            foreach (double v in new[] { c.Az, c.El, c.S, c.Px, c.Py, c.Cx, c.Cy, c.Cz }) all.Append(v.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            return all.ToString();
        }

        // =================================================================
        // building, and the design file
        // =================================================================

        /// <summary>
        /// Build in Revit: the design as it stands goes to the add-in, which
        /// builds the bridge on its posts or brings the one built from it up
        /// to date, asking what Bridges > Build Bridge asked. The window
        /// stays as it is meanwhile; what was built is told in the foot.
        /// </summary>
        private void on_build(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                if (_host == null || !_host.Live)
                {
                    _b.Say("This is a picture of the builder: there is no model behind it to build in.", true);
                    return;
                }
                if (_building || _host.Busy)
                {
                    _b.Say("Revit is still busy with the last thing asked of it. Try again when it is done.", true);
                    return;
                }
                if (!_b.LaidOut)
                {
                    _b.Say("Nothing to build: this design cannot be laid out as it stands.", true);
                    return;
                }
                string stamp = _b.Stamp;
                var request = new BridgeBuildRequest { Name = _b.BridgeName, Text = _b.DesignText(DateTime.UtcNow).text, DesignFile = _saveTarget };
                _building = true;
                _b.Say("Building '" + request.Name + "' in Revit...");
                try
                {
                    _host.Build(request, result => Built(result, stamp));
                }
                catch (Exception)
                {
                    _building = false;
                    Sync();
                    throw;
                }
            });
        }

        private void Built(BridgeBuildResult result, string stamp)
        {
            _building = false;
            if (_closed) return;
            try
            {
                if (result == null) result = new BridgeBuildResult { Message = "Revit gave no answer - nothing was built." };
                if (result.Data != null) _b.Refresh(result.Data);
                _postsSaid = result.Posts;
                if (result.Ok) _b.MarkClean(stamp);
                string said = result.Message ?? "";
                if (!string.IsNullOrEmpty(result.Posts)) said = (said.Length > 0 ? said + " " : "") + result.Posts;
                _b.Say(said, !result.Ok || result.Warn || !string.IsNullOrEmpty(result.Posts));
                Sync();
            }
            catch (Exception ex) { Fail(ex); }
        }

        private string Folder()
        {
            try
            {
                string folder = _saveTarget != null ? Path.GetDirectoryName(_saveTarget) : _host != null ? _host.DesignFolder : null;
                return !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Save design writes over the file it has; Save as... asks which,
        /// and so does the first save. The file is the page's: the same text,
        /// under the same name, in Downloads unless another folder is chosen.
        /// </summary>
        private void Save(bool pickAgain)
        {
            (string name, string text) d = _b.DesignText(DateTime.UtcNow);
            string path = _saveTarget;
            if (pickAgain || path == null)
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Save design", FileName = d.name, DefaultExt = ".json", AddExtension = true, OverwritePrompt = true,
                    Filter = Brand.Name + " bridge design (*.json)|*.json",
                };
                string folder = Folder();
                if (folder != null) dialog.InitialDirectory = folder;
                if (dialog.ShowDialog(this) != true)
                {
                    _b.SaveCancelled();
                    return;
                }
                path = dialog.FileName;
            }
            try
            {
                File.WriteAllText(path, d.text, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                // the file could not be written (open elsewhere, a folder that is gone): the next save asks where to
                if (path == _saveTarget) _saveTarget = null;
                _b.Say("Could not save " + Path.GetFileName(path) + ": " + ProwUi.Why(ex), true);
                return;
            }
            _saveTarget = path;
            _b.Saved(Path.GetFileName(path), pickAgain);
        }

        private void on_save(object sender, RoutedEventArgs e) { Guard(() => Save(false)); }

        private void on_save_as(object sender, RoutedEventArgs e) { Guard(() => Save(true)); }

        private void on_load(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Load a design", Filter = Brand.Name + " bridge design (*.json)|*.json|All files (*.*)|*.*", CheckFileExists = true,
                };
                string folder = Folder();
                if (folder != null) dialog.InitialDirectory = folder;
                if (dialog.ShowDialog(this) != true) return;
                string text;
                try { text = File.ReadAllText(dialog.FileName); }
                catch (Exception ex)
                {
                    _b.Say("Could not load: " + ProwUi.Why(ex), true);
                    return;
                }
                _b.Load(Path.GetFileName(dialog.FileName), text);
            });
        }

        // =================================================================
        // Revit behind the window
        // =================================================================

        /// <summary>Back in front: the model may have changed meanwhile - a family loaded, a post moved - and is read again.</summary>
        private void on_activated(object sender, EventArgs e)
        {
            Guard(() =>
            {
                if (_host != null && _host.Live && !_building && !_host.Busy) _host.Rescan();
            });
        }

        private void on_host(JObj data, string posts)
        {
            Guard(() =>
            {
                if (data != null) _b.Refresh(data);
                if (posts == _postsSaid) return;
                _postsSaid = posts;
                if (!string.IsNullOrEmpty(posts)) _b.Say(posts, true);
            });
        }

        // =================================================================
        // the mouse
        // =================================================================

        /// <summary>One step up the tree: a popup's content goes on to what opened it, a run of text to its block.</summary>
        private static DependencyObject Up(DependencyObject d)
        {
            if (d == null) return null;
            if (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
            {
                DependencyObject v = VisualTreeHelper.GetParent(d);
                if (v != null) return v;
            }
            return LogicalTreeHelper.GetParent(d);
        }

        private static bool Within(DependencyObject d, DependencyObject within)
        {
            if (within == null) return false;
            for (int deep = 0; d != null && deep < 200; d = Up(d), deep++)
                if (ReferenceEquals(d, within)) return true;
            return false;
        }

        private static T Above<T>(DependencyObject d) where T : DependencyObject
        {
            for (int deep = 0; d != null && deep < 200; d = Up(d), deep++)
            {
                var t = d as T;
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>
        /// The pointer went down somewhere in the window. As on the page: a
        /// ring closes for a press outside it, a panel for a press outside
        /// it and the box, and a press anywhere but in the box takes the
        /// box's value - except in the 3D view and on a choice of the ring,
        /// which leave the keyboard where it is. What is under the pointer
        /// on a drawing is noted first: the box's value may draw it again.
        /// </summary>
        private void on_press(object sender, MouseButtonEventArgs e)
        {
            Guard(() =>
            {
                var src = e.OriginalSource as DependencyObject;
                _downOn = null;
                _downIn = null;
                foreach (BridgeBuilderCanvas c in new[] { _elev, _plan, _sect })
                {
                    if (!Within(src, c)) continue;
                    _downIn = c;
                    _downOn = c.At(e.GetPosition(c));
                }
                if (_editHolder != null && Within(src, _editHolder))
                {
                    _b.Press("edit");
                    return;
                }
                bool ring = _ring != null && Within(src, _ring), pop = _pop != null && Within(src, _pop), space = Within(src, _v3);
                bool choice = ring && Above<ButtonBase>(src) != null;
                _b.Press(ring ? "ring" : pop ? "pop" : "other");
                if (space || choice) return;
                if (_edit != null && _b.Edit != null) EndEdit(true, false);
                // a press on what takes no keyboard takes it from whatever had it, as a page does
                if (Above<TextBoxBase>(src) == null && Above<ButtonBase>(src) == null && Above<Selector>(src) == null) Keyboard.Focus(Root);
            });
        }

        /// <summary>The button came up over a drawing: a click, if it went down on the same shape; a right click on whatever is there now.</summary>
        private void Released(BridgeBuilderCanvas c, MouseButtonEventArgs e, bool right)
        {
            BridgeBuilder.Node was = _downOn, now = c.At(e.GetPosition(c));
            BridgeBuilderCanvas wasIn = _downIn;
            Point at = e.GetPosition(Over);
            double x = Math.Round(at.X), y = Math.Round(at.Y);
            if (right)
            {
                if (now != null) _b.RightClick(now, x, y);
                return;
            }
            _downOn = null;
            _downIn = null;
            // drawn again under the pointer since the press - by a value the box gave up - and there is no click, as on the page
            if (now == null || !ReferenceEquals(wasIn, c) || !ReferenceEquals(was, now)) return;
            _b.Click(now, x, y);
        }

        private static int Button(MouseButton b)
        {
            return b == MouseButton.Left ? 0 : b == MouseButton.Middle ? 1 : b == MouseButton.Right ? 2 : -1;
        }

        private void on_v3_down(object sender, MouseButtonEventArgs e)
        {
            Guard(() =>
            {
                int button = Button(e.ChangedButton);
                if (button < 0 || _drag3 >= 0) return;
                Point p = e.GetPosition(_v3);
                _drag3 = button;
                _v3.CaptureMouse();
                _b.V3Down(p.X, p.Y, button, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
                e.Handled = true;
            });
        }

        private void on_v3_move(object sender, MouseEventArgs e)
        {
            Guard(() =>
            {
                Point p = e.GetPosition(_v3);
                _b.V3Move(p.X, p.Y);
            });
        }

        private void on_v3_up(object sender, MouseButtonEventArgs e)
        {
            Guard(() =>
            {
                if (_drag3 < 0 || Button(e.ChangedButton) != _drag3) return;
                Point p = e.GetPosition(_v3), w = e.GetPosition(Over);
                _drag3 = -1;
                _v3.ReleaseMouseCapture();
                _b.V3Up(p.X, p.Y, Math.Round(w.X), Math.Round(w.Y), (Keyboard.Modifiers & ModifierKeys.Control) != 0);
                e.Handled = true;
            });
        }

        /// <summary>The drag was taken away - another window came to the front: it ends where it is.</summary>
        private void on_v3_lost(object sender, MouseEventArgs e)
        {
            Guard(() =>
            {
                if (_drag3 < 0) return;
                _drag3 = -1;
                _b.V3Cancel();
            });
        }

        private void on_v3_wheel(object sender, MouseWheelEventArgs e)
        {
            Guard(() =>
            {
                Point p = e.GetPosition(_v3);
                // a notch of the wheel is 120 here and 100 on the page, and down is the other way about
                _b.V3Wheel(p.X, p.Y, -e.Delta / 120.0 * 100);
                e.Handled = true;
            });
        }

        /// <summary>
        /// The plan's heading holds its name, its legend and its two buttons
        /// in one line when it has the width for them (745 or so); in a
        /// narrower window the buttons go under the legend, which then keeps
        /// its line whole down to the smallest window.
        /// </summary>
        private void on_plan_head(object sender, SizeChangedEventArgs e)
        {
            Guard(() =>
            {
                if (PlanHead == null || PlanButtons == null || PlanName == null) return;
                bool narrow = PlanHead.ActualWidth < 760;
                if ((DockPanel.GetDock(PlanButtons) == Dock.Bottom) == narrow) return;
                DockPanel.SetDock(PlanButtons, narrow ? Dock.Bottom : Dock.Right);
                PlanButtons.Margin = narrow ? new Thickness(0, 4, 0, 0) : new Thickness(0);
                PlanName.VerticalAlignment = narrow ? VerticalAlignment.Top : VerticalAlignment.Center;
            });
        }

        private void on_v3_size(object sender, SizeChangedEventArgs e)
        {
            Guard(() =>
            {
                double w = _v3.ActualWidth, h = _v3.ActualHeight;
                if (w <= 0 || h <= 0) return;
                // the first time the view has its room the bridge is fitted into it, as the page did when it opened;
                // after that for as long as the view is as a fit left it. A view somebody has turned, moved or
                // zoomed is theirs: it is drawn again where it was, as the page drew it
                bool fit = !_fitted || (_fitCam != null && CamNow() == _fitCam);
                _b.V3Size(w, h);
                if (!fit) return;
                _fitted = true;
                _b.Fit();
                _fitCam = CamNow();
            });
        }

        // =================================================================
        // the keyboard
        // =================================================================

        /// <summary>
        /// Escape gives up the box and closes the ring and the panel - never
        /// the window. Ctrl+Z and Ctrl+Y (or Ctrl+Shift+Z) step through the
        /// design, unless a box or a list has the keyboard: a box keeps its
        /// own undo.
        /// </summary>
        private void on_key(object sender, KeyEventArgs e)
        {
            if (e == null) return;
            Guard(() =>
            {
                var src = e.OriginalSource as DependencyObject;
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Escape)
                {
                    var list = Above<ComboBox>(src);
                    if (list != null && list.IsDropDownOpen) return;            // the list closes itself
                    bool open = _b.Edit != null || _b.Ring != null || _b.Family != null || _b.Settings != null;
                    if (_edit != null && _b.Edit != null && _edit.IsKeyboardFocusWithin) EndEdit(false, true);
                    _b.Escape();
                    if (open) e.Handled = true;
                    return;
                }
                ModifierKeys mod = Keyboard.Modifiers;
                if ((mod & ModifierKeys.Control) == 0 || (mod & ModifierKeys.Alt) != 0) return;
                if (Above<TextBoxBase>(src) != null || Above<Selector>(src) != null) return;
                bool shift = (mod & ModifierKeys.Shift) != 0;
                if (key == Key.Z && !shift)
                {
                    e.Handled = true;
                    _b.Undo();
                }
                else if (key == Key.Y || (key == Key.Z && shift))
                {
                    e.Handled = true;
                    _b.Redo();
                }
            });
        }

        // =================================================================
        // the ring round a click
        // =================================================================

        private void ShowRing()
        {
            BridgeBuilder.RingState ring = _b.Ring;
            if (ReferenceEquals(ring, _ringFor)) return;
            _ringFor = ring;
            if (_ring != null)
            {
                Over.Children.Remove(_ring);
                _ring = null;
            }
            if (ring == null) return;
            var all = new Canvas { Width = 0, Height = 0 };
            Canvas.SetLeft(all, ring.X);
            Canvas.SetTop(all, ring.Y);
            var circle = new Shapes.Ellipse
            {
                Width = 2 * ring.R, Height = 2 * ring.R, Fill = ProwUi.Brush("#0A3A4A5C"), Stroke = ProwUi.Brush("#663A4A5C"), StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 3, 3 }, IsHitTestVisible = false,
            };
            Canvas.SetLeft(circle, -ring.R);
            Canvas.SetTop(circle, -ring.R);
            all.Children.Add(circle);
            var style = (Style)FindResource("RingItem");
            for (int i = 0; i < ring.Items.Count; i++)
            {
                int index = i;
                BridgeBuilder.RingItem item = ring.Items[i];
                // three lines, as the page's box holds; a longer label ends in dots and is whole in the tip
                var choice = new Button
                {
                    Style = style, ToolTip = item.Label,
                    Content = new TextBlock
                    {
                        Text = item.Label ?? "", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, LineHeight = 12,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                };
                choice.Click += (s, e) => Guard(() => _b.RingPick(index));
                Canvas.SetLeft(choice, item.X - 38);
                Canvas.SetTop(choice, item.Y - 22);
                all.Children.Add(choice);
            }
            var dot = new Shapes.Ellipse { Width = 6, Height = 6, Fill = ProwUi.Brush(BridgeBuilderCanvas.Sel), IsHitTestVisible = false };
            Canvas.SetLeft(dot, -3);
            Canvas.SetTop(dot, -3);
            all.Children.Add(dot);
            var hub = new Border
            {
                Background = ProwUi.Brush("#E63A4A5C"), CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 2, 8, 2), Cursor = Cursors.Hand,
                MaxWidth = 150, ToolTip = "click to close",
                Child = new TextBlock { Text = ring.Hub ?? "", Foreground = Brushes.White, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            hub.MouseLeftButtonUp += (s, e) => Guard(() => _b.RingClose());
            hub.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(hub, -hub.DesiredSize.Width / 2);
            Canvas.SetTop(hub, ring.HubTop);
            all.Children.Add(hub);
            _ring = all;
            Over.Children.Add(all);
        }

        // =================================================================
        // the box a value is typed in
        // =================================================================

        private void ShowEdit()
        {
            BridgeBuilder.EditState edit = _b.Edit;
            if (ReferenceEquals(edit, _editFor)) return;
            _editFor = edit;
            bool had = _edit != null && _edit.IsKeyboardFocusWithin;
            if (_editHolder != null)
            {
                FrameworkElement old = _editHolder;
                _editHolder = null;
                _edit = null;
                Over.Children.Remove(old);
            }
            if (edit == null)
            {
                if (had) Keyboard.Focus(Root);
                return;
            }
            double left = edit.X - 10, top = edit.Y - 4, width = 110;
            BridgeBuilderCanvas c = edit.Anchor == null ? null : CanvasOf(edit.Anchor.In);
            if (c != null)
            {
                // over the value it is for, a little wider than it
                Rect r = c.BoxOf(edit.Anchor);
                Point p = c.TranslatePoint(new Point(r.X, r.Y), Over);
                left = p.X - 10;
                top = p.Y - 4;
                width = Math.Max(92, r.Width + 30);
            }
            var box = new TextBox
            {
                Text = edit.Text ?? "", Width = width, Height = 24, BorderThickness = new Thickness(2), BorderBrush = ProwUi.Brush(BridgeBuilderCanvas.Dim),
                FontWeight = FontWeights.SemiBold, Padding = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.White, ToolTip = string.IsNullOrEmpty(edit.Title) ? null : edit.Title,
            };
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Return) return;
                e.Handled = true;
                Guard(() =>
                {
                    if (ReferenceEquals(_edit, box)) EndEdit(true, true);
                });
            };
            // the keyboard went elsewhere - a tab, another window: the value typed is taken, as a page takes it
            box.LostKeyboardFocus += (s, e) => Guard(() =>
            {
                if (ReferenceEquals(_edit, box) && _b.Edit != null && !_syncing) EndEdit(true, false);
            });
            FrameworkElement holder = Hinted(box, edit.Placeholder);
            Canvas.SetLeft(holder, left);
            Canvas.SetTop(holder, top);
            _edit = box;
            _editHolder = holder;
            Over.Children.Add(holder);
            box.Focus();
            box.SelectAll();
        }

        /// <summary>The box gives its value up (or gives up). The builder closes it; if it had the keyboard, the window takes it back.</summary>
        private void EndEdit(bool commit, bool refocus)
        {
            TextBox box = _edit;
            if (box == null || _b.Edit == null) return;
            _b.EditDone(commit, box.Text);
            if (refocus && _edit == null) Keyboard.Focus(Root);
        }

        /// <summary>A box with grey words in it while it is empty.</summary>
        private static FrameworkElement Hinted(TextBox box, string hint)
        {
            if (string.IsNullOrEmpty(hint)) return box;
            var words = new TextBlock
            {
                Text = hint, Foreground = ProwUi.Brush(ProwUi.Faint), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(box.Padding.Left + box.BorderThickness.Left + 3, 0, 6, 0), FontWeight = FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
            };
            box.TextChanged += (s, e) => words.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var g = new Grid();
            g.Children.Add(box);
            g.Children.Add(words);
            return g;
        }

        // =================================================================
        // the family and settings panels
        // =================================================================

        private void ShowPop()
        {
            object now = (object)_b.Family ?? _b.Settings;
            if (!ReferenceEquals(now, _popFor))
            {
                _popFor = now;
                if (_pop != null)
                {
                    bool had = _pop.IsKeyboardFocusWithin;
                    Over.Children.Remove(_pop);
                    _pop = null;
                    if (had && now == null) Keyboard.Focus(Root);
                }
                _current = null;
                _find = null;
                _types = null;
                _level = null;
                _typesShown = null;
                _fields.Clear();
                if (now == null) return;
                FrameworkElement body = _b.Family != null ? FamilyBody(_b.Family) : SettingsBody(_b.Settings);
                var close = new Button
                {
                    Content = "\u00d7", FontSize = 14, Padding = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -4, 0),
                    Cursor = Cursors.Hand, ToolTip = "close", Focusable = false,
                };
                close.Click += (s, e) => Guard(() => _b.ClosePopup());
                var inner = new Grid();
                inner.Children.Add(body);
                inner.Children.Add(close);
                _pop = new Border
                {
                    Background = Brushes.White, BorderBrush = ProwUi.Brush("#999999"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 8, 10, 8), MinWidth = 220, Child = inner,
                    Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Direction = 270, Color = Colors.Black, Opacity = 0.18 },
                };
                TextElement.SetFontSize(_pop, 12.5);
                Over.Children.Add(_pop);
                // as the page placed it: a little left of and under the click, and inside the window
                double x = _b.Family != null ? _b.Family.X : _b.Settings.X, y = _b.Family != null ? _b.Family.Y : _b.Settings.Y;
                _pop.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double w = _pop.DesiredSize.Width, h = _pop.DesiredSize.Height;
                Canvas.SetLeft(_pop, Math.Max(6, Math.Min(Over.ActualWidth - w - 6, x - 20)));
                Canvas.SetTop(_pop, Math.Max(6, Math.Min(Over.ActualHeight - h - 6, y + 12)));
                if (_find != null) _find.Focus();
            }
            if (_b.Family != null) FamilySync(_b.Family);
            else if (_b.Settings != null) SettingsSync(_b.Settings);
        }

        private FrameworkElement FamilyBody(BridgeBuilder.FamilyState f)
        {
            var all = new StackPanel { MinWidth = 480, MaxWidth = 720 };
            all.Children.Add(new TextBlock { Text = f.Heading ?? "", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 20, 6) });
            _current = new TextBlock
            {
                FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 6), ToolTip = "current",
            };
            all.Children.Add(_current);
            _find = new TextBox { Height = 26, Padding = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center, BorderBrush = ProwUi.Brush(Edge) };
            TextBox find = _find;
            find.TextChanged += (s, e) =>
            {
                if (_syncing) return;
                Guard(() => _b.FamilyFind(find.Text));
            };
            find.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Return)
                {
                    e.Handled = true;
                    Guard(() => _b.FamilyEnter());
                }
                else if (e.Key == Key.Down)
                {
                    e.Handled = true;
                    Guard(() =>
                    {
                        if (_types != null) _types.Focus();
                    });
                }
            };
            FrameworkElement holder = Hinted(find, f.FindPlaceholder);
            holder.Margin = new Thickness(0, 0, 0, 6);
            all.Children.Add(holder);
            _types = new ListBox
            {
                Height = Math.Max(1, f.Size) * 20 + 4, BorderBrush = ProwUi.Brush(Edge), Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(0),
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_types, ScrollBarVisibility.Disabled);
            ListBox types = _types;
            types.SelectionChanged += (s, e) =>
            {
                if (_syncing) return;
                Guard(() =>
                {
                    if (types.SelectedIndex >= 0) _b.FamilyPick(types.SelectedIndex);
                });
            };
            all.Children.Add(types);
            if (f.Levels != null)
            {
                _level = new ComboBox { Height = 24, VerticalContentAlignment = VerticalAlignment.Center };
                foreach (BridgeBuilder.Option o in f.Levels) _level.Items.Add(new ComboBoxItem { Content = o.Text, Tag = o.Value });
                ComboBox level = _level;
                level.SelectionChanged += (s, e) =>
                {
                    if (_syncing) return;
                    Guard(() =>
                    {
                        if (level.SelectedIndex >= 0) _b.FamilyLevel(level.SelectedIndex);
                    });
                };
                all.Children.Add(Row("Revit level", null, level));
            }
            if (!string.IsNullOrEmpty(f.Hint)) all.Children.Add(Small(f.Hint));
            if (!string.IsNullOrEmpty(f.Hint2)) all.Children.Add(Small(f.Hint2));
            return all;
        }

        private static TextBlock Small(string text)
        {
            return new TextBlock { Text = text, Foreground = ProwUi.Brush(Muted), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        }

        private void FamilySync(BridgeBuilder.FamilyState f)
        {
            if (_types == null) return;
            if (_current.Text != (f.Current ?? "")) _current.Text = f.Current ?? "";
            if (_find != null && _find.Text != (f.Find ?? "")) _find.Text = f.Find ?? "";
            if (!ReferenceEquals(_typesShown, f.Options))
            {
                _typesShown = f.Options;
                _types.Items.Clear();
                foreach (BridgeBuilder.Option o in f.Options)
                    _types.Items.Add(new ListBoxItem
                    {
                        Content = new TextBlock { Text = o.Text ?? "", TextTrimming = TextTrimming.CharacterEllipsis }, IsEnabled = !o.Disabled,
                        Height = 20, Padding = new Thickness(5, 0, 5, 0), VerticalContentAlignment = VerticalAlignment.Center,
                    });
            }
            int at = f.Selected >= 0 && f.Selected < _types.Items.Count ? f.Selected : -1;
            if (_types.SelectedIndex != at)
            {
                _types.SelectedIndex = at;
                if (at >= 0) _types.ScrollIntoView(_types.Items[at]);
            }
            if (_level != null)
            {
                int level = f.Level >= 0 && f.Level < _level.Items.Count ? f.Level : -1;
                if (_level.SelectedIndex != level) _level.SelectedIndex = level;
            }
        }

        /// <summary>A line of a panel: what it is (and in grey what to know about it) and the control for it, 130 wide. A click on the words goes to the control, as a page's label does.</summary>
        private static Grid Row(string label, string hint, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            var words = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            words.Inlines.Add(new Run(label ?? ""));
            if (!string.IsNullOrEmpty(hint)) words.Inlines.Add(new Run(" " + hint) { Foreground = ProwUi.Brush(Muted) });
            words.MouseLeftButtonUp += (s, e) =>
            {
                var tick = control as CheckBox;
                if (tick != null && tick.IsEnabled)
                {
                    tick.IsChecked = tick.IsChecked != true;
                    return;
                }
                var number = control.Tag as TextBox;
                if (number != null) number.Focus();
                else control.Focus();
            };
            Grid.SetColumn(control, 1);
            row.Children.Add(words);
            row.Children.Add(control);
            return row;
        }

        private FrameworkElement SettingsBody(BridgeBuilder.SettingsState st)
        {
            var all = new StackPanel { Width = 470 };
            foreach (BridgeBuilder.Field field in st.Fields)
            {
                BridgeBuilder.Field f = field;
                FrameworkElement control;
                if (f.Kind == "select")
                {
                    var list = new ComboBox { Height = 24, VerticalContentAlignment = VerticalAlignment.Center };
                    foreach (BridgeBuilder.Option o in f.Options ?? new List<BridgeBuilder.Option>())
                        list.Items.Add(new ComboBoxItem { Content = o.Text, Tag = o.Value });
                    list.SelectionChanged += (s, e) =>
                    {
                        if (_syncing) return;
                        Guard(() =>
                        {
                            var item = list.SelectedItem as ComboBoxItem;
                            if (item != null) _b.SettingsSet(f.Id, (string)item.Tag);
                        });
                    };
                    control = list;
                }
                else if (f.Kind == "check")
                {
                    var tick = new CheckBox { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
                    RoutedEventHandler set = (s, e) =>
                    {
                        if (_syncing) return;
                        Guard(() => _b.SettingsCheck(f.Id, tick.IsChecked == true));
                    };
                    tick.Checked += set;
                    tick.Unchecked += set;
                    control = tick;
                }
                else control = NumberBox(f);
                _fields[f.Id] = control;
                all.Children.Add(Row(f.Label, f.Hint, control));
            }
            // a low window still reaches every line: they scroll under the heading, which stays with the cross that closes the panel
            var head = new TextBlock { Text = "Settings", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 20, 6) };
            var lines = new ScrollViewer
            {
                Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(160, Over.ActualHeight - 70), Padding = new Thickness(0, 0, 4, 0),
            };
            var panel = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            panel.Children.Add(lines);
            return panel;
        }

        /// <summary>
        /// A box for a number, with the two little arrows a page's number box
        /// has: they, and the arrow keys, step the number as a browser steps
        /// it. What is typed is taken at once, key by key.
        /// </summary>
        private FrameworkElement NumberBox(BridgeBuilder.Field f)
        {
            var box = new TextBox
            {
                Text = f.Value ?? "", Height = 24, Padding = new Thickness(4, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center,
                BorderBrush = ProwUi.Brush(Edge),
            };
            Action<bool> step = up => Guard(() =>
            {
                string next = _b.SettingsStep(f.Id, box.Text, up);
                if (next == null) return;
                box.Text = next;
                box.CaretIndex = next.Length;
            });
            box.TextChanged += (s, e) =>
            {
                if (_syncing) return;
                Guard(() => _b.SettingsSet(f.Id, box.Text));
            };
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Up && e.Key != Key.Down) return;
                e.Handled = true;
                step(e.Key == Key.Up);
            };
            var arrows = new Grid { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 1, 1, 1), Visibility = f.Step > 0 ? Visibility.Visible : Visibility.Collapsed };
            arrows.RowDefinitions.Add(new RowDefinition());
            arrows.RowDefinitions.Add(new RowDefinition());
            var style = (Style)FindResource("Spin");
            for (int i = 0; i < 2; i++)
            {
                bool up = i == 0;
                var arrow = new RepeatButton
                {
                    Style = style,
                    Content = new Shapes.Path { Data = Geometry.Parse(up ? "M0,4 L3.5,0 L7,4 Z" : "M0,0 L3.5,4 L7,0 Z"), Fill = ProwUi.Brush("#555555") },
                };
                arrow.Click += (s, e) =>
                {
                    if (!box.IsKeyboardFocusWithin) box.Focus();
                    step(up);
                };
                Grid.SetRow(arrow, i);
                arrows.Children.Add(arrow);
            }
            // as high as the box, not as its line: the arrows stay inside it beside words that take three lines
            var g = new Grid { Tag = box, VerticalAlignment = VerticalAlignment.Center };
            FrameworkElement holder = Hinted(box, f.Placeholder);
            g.Children.Add(holder);
            g.Children.Add(arrows);
            return g;
        }

        private void SettingsSync(BridgeBuilder.SettingsState st)
        {
            foreach (BridgeBuilder.Field f in st.Fields)
            {
                FrameworkElement control;
                if (!_fields.TryGetValue(f.Id, out control)) continue;
                var list = control as ComboBox;
                var tick = control as CheckBox;
                var box = control.Tag as TextBox;
                if (list != null)
                {
                    int at = -1;
                    for (int i = 0; i < list.Items.Count; i++)
                        if ((string)((ComboBoxItem)list.Items[i]).Tag == f.Value) at = i;
                    if (list.SelectedIndex != at) list.SelectedIndex = at;
                }
                else if (tick != null)
                {
                    if ((tick.IsChecked == true) != f.Checked) tick.IsChecked = f.Checked;
                }
                else if (box != null && box.Text != (f.Value ?? "")) box.Text = f.Value ?? "";
            }
        }
    }
}
