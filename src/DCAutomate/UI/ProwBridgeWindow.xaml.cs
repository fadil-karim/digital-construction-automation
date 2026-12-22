using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge - the window that stays open beside Revit: the sheets of
    /// the set and what is left on each, the sheet in front drawn from the
    /// data with every markup in the colour of how it stands, its views with
    /// what each needs next, and pages for the exports and the hand-over.
    ///
    /// It knows nothing of Revit. What it shows of the model is a ProwScan,
    /// what that means is ProwStatus.Of, and everything it wants done is a
    /// ProwJob handed to its host (IProwHost) - Revit behind ProwSession, or
    /// the made-up model of ProwPreview, with which the window opens without
    /// Revit. One job at a time, in their turn (ProwJobs): while one is under
    /// way the window says what it is waiting for and offers nothing else
    /// that needs the model.
    ///
    /// The parts: this file - the state, the jobs, the foot, the steps of Go;
    /// ProwBridgeWindow.Views.cs - the sheet in front, its rows and what is
    /// selected; .Export.cs, .Handover.cs, .Menus.cs - the pages and the
    /// menus; ProwCanvas - the sheet itself; ProwView and ProwJobs (Core) -
    /// what is worked out without a window, and tested there.
    /// </summary>
    public partial class ProwBridgeWindow : Window
    {
        private const string NoModel = "No project is open in Revit.";
        /// <summary>Under the three kinds: which of them a drafting view does not wait for.</summary>
        private const string KindsHint = "A drafting view gets the first two anyway. Everything else is drawn unless you leave it out.";
        private const string NoModelLine =
            "No project is open in Revit: nothing can be built or drawn. The sheets can be read, and the exports and the hand-over page work.";

        private readonly IProwHost _host;
        private readonly Prow.DataSet _data;
        private readonly ProwBoard.Set _board;

        private ProwCanvas _canvas;
        /// <summary>
        /// False until the constructor is through. Every handler returns while
        /// it is: the layout can be loaded without the constructor (the dialog
        /// check does), and controls raise events while they are being set up.
        /// </summary>
        private bool _ready;
        private bool _closed, _filling;

        // what the model holds, and what that means
        private ProwScan _scan;
        private ProwStatus _status;
        private bool _scanned;

        // the sheet in front
        private string _sheetId;
        private ProwBoard.SheetInfo _info;
        private ProwBoard.Sheet _sheet;
        private string _sheetProblem;
        private bool _sheetByHand;
        private string _page = "sheets";

        // jobs: handed to the host one at a time, in their turn (ProwJobs)
        private ProwJobs _jobs;
        /// <summary>The job the hint under the banner was shown for.</summary>
        private ProwJobs.Pending _hinted;
        /// <summary>The window shows Revit as busy.</summary>
        private bool _shownBusy;
        private DispatcherTimer _timer;
        /// <summary>The report of the last job that had one, what it is of, and the line that came with it.</summary>
        private List<string> _report;
        private string _reportOf, _reportSaid;
        private ContextMenu _openMenu;

        public ProwBridgeWindow(IProwHost host, Prow.DataSet data, ProwBoard.Set board)
        {
            _host = host;
            _data = data;
            _board = board;
            InitializeComponent();
            Wpf.Setup(this, handleEsc: false, setOwner: host != null && host.Live, track: false);

            if (data == null) throw new ArgumentNullException("data");
            if (board == null) throw new ArgumentNullException("board");
            _jobs = new ProwJobs(host, Later);
            _jobs.Changed += () => Guard(JobsChanged);
            _jobs.Finished += (p, r) => Guard(() => Finish(p, r));
            _jobs.Failed += Fail;
            _scan = new ProwScan();
            _status = ProwStatus.Of(_data, _scan);
            _exOff = ProwView.DefaultOff();

            _canvas = new ProwCanvas();
            CanvasHost.Child = _canvas;
            _canvas.ItemClicked += (it, at, line) => Guard(() => ItemClicked(it, at, line));
            _canvas.ViewClicked += id => Guard(() => ViewClicked(id));
            _canvas.NothingClicked += () => Guard(ClearSelection);
            _canvas.NoMarkupClicked += at => Guard(() => NoWordsAt(at));
            _canvas.PointsChanged += points => Guard(() => PointsClicked(points));
            _canvas.AreaDragged += rect => Guard(() => AreaDragged(rect));
            _canvas.BaseClicked += point => Guard(() => BaseClicked(point));
            _canvas.PointerAt += text => Guard(() => TxtPointer.Text = text ?? "");
            _canvas.PictureChanged += () => Guard(RefreshCanvasNote);
            _canvas.Failed += Fail;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _timer.Tick += (s, e) => Guard(Tick);

            _ready = true;
            FillSheets();
            // from here on nothing is thrown: what goes wrong with one sheet is said in the foot of a window that is there
            Guard(() =>
            {
                ProwBoard.SheetInfo first = _board.Sheets.FirstOrDefault(s => s.N > 0) ?? _board.Sheets.FirstOrDefault();
                if (first != null) ShowSheet(first.Id, false);
                RefreshAll();
            });

            Loaded += (s, e) => Guard(() =>
            {
                FitPanes();
                _canvas.FinishLoading();
            });
            SizeChanged += (s, e) => Guard(FitPanes);
            Activated += (s, e) => Guard(Rescan);
            PreviewKeyDown += on_key;
            Closed += on_closed;
            Dispatcher.UnhandledException += on_unhandled;
            if (_host != null) _host.Changed += on_host_changed;
            Guard(Rescan);
        }

        // ---------------------------------------------------------------- never into Revit

        /// <summary>
        /// Every handler goes through here: nothing happens before the window
        /// is put together or after it is closed, and whatever goes wrong
        /// ends in the foot of the window, never in Revit.
        /// </summary>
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
                if (!_ready || TxtFoot == null) return;
                TxtFoot.Text = "That went wrong in this window: " + Mistake;
                TxtFoot.Foreground = ProwUi.Brush(ProwUi.Red);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// What last went wrong in this window's own code, as its foot said
        /// it; null while nothing has. The pictures of the window
        /// (tools\pictures.ps1) fail on it, so a mistake in any of the states
        /// they go through shows on the build server and not in Revit.
        /// </summary>
        public string Mistake { get; private set; }

        /// <summary>
        /// The last net, under all the guards. A mistake in this window's
        /// own code that none of them caught - in a handler somebody forgot
        /// to guard, in a pass of the layout - would go up into Revit's
        /// message loop, and could take the session and its unsaved work
        /// with it. It ends in the foot like the others. Only what was
        /// thrown from this window's code is held back: everything else
        /// that goes wrong in Revit is left to whoever it belongs to.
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
                if (trace.IndexOf("DCAutomate.UI.ProwBridgeWindow", StringComparison.Ordinal) >= 0 ||
                    trace.IndexOf("DCAutomate.UI.ProwCanvas", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>What is selected never takes more than its share of the right-hand side: the rows of the views keep theirs in a low window.</summary>
        private void FitPanes()
        {
            double room = PaneMain.ActualHeight;
            if (room > 0) ScrollSelection.MaxHeight = Math.Max(150, Math.Min(330, room * 0.42));
        }

        private void on_closed(object sender, EventArgs e)
        {
            _closed = true;
            try { Dispatcher.UnhandledException -= on_unhandled; } catch (Exception) { }
            try { if (_timer != null) _timer.Stop(); } catch (Exception) { }
            try { if (_jobs != null) _jobs.Close(); } catch (Exception) { }
            try { if (_host != null) _host.Changed -= on_host_changed; } catch (Exception) { }
            try { if (_openMenu != null) _openMenu.IsOpen = false; } catch (Exception) { }
        }

        private void on_host_changed(ProwScan scan)
        {
            Guard(() =>
            {
                if (scan != null) Take(scan);
            });
        }

        /// <summary>Esc gives up what the window is asking for - points, an area - and never closes it; F5 reads the model again.</summary>
        private void on_key(object sender, KeyEventArgs e)
        {
            if (e == null) return;
            Key key = e.Key;
            if (key == Key.Escape && _ready && _mode != null && _mode.Length > 0)
            {
                e.Handled = true;
                Guard(() =>
                {
                    EndModes();
                    Say("Given up.");
                });
            }
            else if (key == Key.F5)
            {
                e.Handled = true;
                Guard(Rescan);
            }
        }

        // ---------------------------------------------------------------- what the model holds

        /// <summary>A scan from the host takes the place of the window's; what was ticked here and is not kept yet stands over it.</summary>
        private void Take(ProwScan scan)
        {
            if (scan == null) return;
            _jobs.Over(scan);
            bool first = !_scanned;
            _scan = scan;
            _scanned = true;
            _status = ProwStatus.Of(_data, _scan);
            if (!scan.HasModel) EndModes();

            // the first look at the model: the sheet in front in Revit - or the sheet of the view in front -
            // is the sheet in front here, where it has markups
            string view = null;
            if (first && !_sheetByHand && scan.Open != null)
            {
                string sheet = scan.Open.SheetId;
                if (!string.IsNullOrEmpty(scan.Open.HomeOf))
                {
                    Prow.SheetDef on = _data.Sheets.FirstOrDefault(s => s.ViewOrPart(scan.Open.HomeOf) != null);
                    if (on != null)
                    {
                        sheet = on.Id;
                        view = scan.Open.HomeOf;
                    }
                }
                ProwBoard.SheetInfo there = string.IsNullOrEmpty(sheet) ? null : _board.Info(sheet);
                if (there == null || there.N == 0) view = null;
                else if (there.Id != _sheetId) ShowSheet(there.Id, false);
            }
            RefreshAll();
            if (view != null) SelectView(view, true);
        }

        /// <summary>Choices said in the window: shown at once, then kept in the model.</summary>
        private void SayChoices(ProwChoices choices)
        {
            _scan.Choices = choices.Copy();
            _status = ProwStatus.Of(_data, _scan);
            RefreshAll();
            _jobs.Keep(choices);
        }

        private void SaySettings(ProwSettings settings)
        {
            _scan.Settings = settings.Copy();
            _status = ProwStatus.Of(_data, _scan);
            RefreshAll();
            _jobs.Keep(settings);
        }

        private void RefreshAll()
        {
            RefreshHeader();
            RefreshSheets();
            RefreshBusy();
            _canvas.Update(_status, _scan.Choices);
            ApplyLook();
            RefreshSheet();
        }

        private void RefreshHeader()
        {
            ProwOpenView open = _scan.Open;
            TxtModel.Text = !_scan.HasModel ? "" : (_scan.Model ?? "") + (open != null && !string.IsNullOrEmpty(open.Name) ? "  \u00b7  in front in Revit: " + open.Name : "");
            TxtTotals.Text = _scanned ? ProwView.Totals(_status, _scan.HasModel)
                           : _host == null ? "This window has no link to Revit: the sheets can be read, and the exports and the hand-over page work."
                           : Scanning ? "Reading the model\u2026"
                           : "The model has not been read yet: F5 tries again.";
            string lead = "", needs;
            if (!_scanned) needs = "";
            else if (!_scan.HasModel) needs = NoModelLine;
            else if (_status.NeedsYou.Count > 0)
            {
                lead = "Needs you:  ";
                needs = string.Join("  \u00b7  ", _status.NeedsYou);
            }
            else if (_status.Left + _status.Failed > 0) needs = "Nothing needs a click from you: Build what's missing does the rest.";
            else needs = "";
            TxtNeeds.Inlines.Clear();
            if (lead.Length > 0) TxtNeeds.Inlines.Add(new System.Windows.Documents.Run(lead) { FontWeight = FontWeights.SemiBold });
            TxtNeeds.Inlines.Add(new System.Windows.Documents.Run(needs));
            TxtNeeds.Visibility = needs.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------------------------------------------------------------- the sheets on the left

        private Dictionary<string, TextBlock> _sheetSays;
        private Dictionary<string, ListBoxItem> _sheetItems;

        private void FillSheets()
        {
            _sheetSays = new Dictionary<string, TextBlock>(StringComparer.Ordinal);
            _sheetItems = new Dictionary<string, ListBoxItem>(StringComparer.Ordinal);
            _filling = true;
            try
            {
                ListSheets.Items.Clear();
                foreach (ProwBoard.SheetInfo info in _board.Sheets)
                {
                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var thumb = new Border
                    {
                        Width = 58, Height = 41, BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(1),
                        Background = System.Windows.Media.Brushes.White, Margin = new Thickness(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Top,
                    };
                    System.Windows.Media.Imaging.BitmapSource picture = null;
                    try { picture = string.IsNullOrEmpty(info.Thumb) ? null : ProwUi.Picture(_board.PathOf(info.Thumb), 0); }
                    catch (Exception) { }                        // a sheet without its small picture is still a sheet
                    if (picture != null) thumb.Child = new Image { Source = picture, Stretch = System.Windows.Media.Stretch.Uniform };
                    grid.Children.Add(thumb);

                    var words = new StackPanel();
                    words.Children.Add(ProwUi.Text(info.Id, 12.5, null, true));
                    TextBlock title = ProwUi.Text(info.Title, 11.5, "#444444");
                    title.TextTrimming = TextTrimming.CharacterEllipsis;
                    title.MaxHeight = 32;
                    words.Children.Add(title);
                    TextBlock say = ProwUi.Text("", 11, ProwUi.Faint);
                    say.Margin = new Thickness(0, 1, 0, 0);
                    words.Children.Add(say);
                    Grid.SetColumn(words, 1);
                    grid.Children.Add(words);

                    var item = new ListBoxItem
                    {
                        Content = grid, Tag = info.Id, Padding = new Thickness(8, 6, 8, 6),
                        BorderBrush = ProwUi.Brush(ProwUi.Soft), BorderThickness = new Thickness(0, 0, 0, 1),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    };
                    ProwUi.Tip(item, ProwView.SheetLine(info));
                    ListSheets.Items.Add(item);
                    _sheetSays[info.Id] = say;
                    _sheetItems[info.Id] = item;
                }
            }
            finally { _filling = false; }
        }

        /// <summary>What is left on each sheet: "Not in the model yet", "12 markups to go", "All drawn".</summary>
        private void RefreshSheets()
        {
            if (_sheetSays == null) return;
            foreach (ProwBoard.SheetInfo info in _board.Sheets)
            {
                TextBlock say;
                if (!_sheetSays.TryGetValue(info.Id, out say)) continue;
                ProwSheetStatus ss = _status != null ? _status.Sheet(info.Id) : null;
                string text, colour;
                if (!_scan.HasModel || ss == null)
                {
                    text = info.N > 0 ? ProwUi.N(info.N) + (info.N == 1 ? " markup" : " markups") : "No markups";
                    colour = ProwUi.Faint;
                }
                else
                {
                    text = ss.Say + (ss.Total > 0 && ss.Fact != null ? "  \u00b7  " + ProwUi.N(ss.Done) + " / " + ProwUi.N(ss.Total) : "");
                    colour = SheetColour(ss);
                }
                say.Text = text;
                say.Foreground = ProwUi.Brush(colour);
            }
        }

        private static string SheetColour(ProwSheetStatus ss)
        {
            if (ss.Fact == null) return ProwView.MarkColour(ProwMark.Waiting);
            if (ss.Total == 0) return ProwUi.Faint;
            return ss.Left + ss.Failed == 0 ? ProwView.MarkColour(ProwMark.Done) : ProwView.MarkColour(ProwMark.Left);
        }

        private void on_sheet(object sender, SelectionChangedEventArgs e)
        {
            if (_filling) return;
            Guard(() =>
            {
                var item = ListSheets.SelectedItem as ListBoxItem;
                string id = item != null ? item.Tag as string : null;
                if (id != null && id != _sheetId) ShowSheet(id, true);
            });
        }

        // ---------------------------------------------------------------- pages

        private void on_page(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                ShowPage(ReferenceEquals(sender, BtnPageExport) ? "export" : ReferenceEquals(sender, BtnPageHandover) ? "handover" : "sheets");
            });
        }

        /// <summary>"sheets", "export" or "handover" in front.</summary>
        private void ShowPage(string page)
        {
            if (page != "export" && page != "handover") page = "sheets";
            if (page != _page) EndModes();
            _page = page;
            BtnPageSheets.IsChecked = page == "sheets";
            BtnPageExport.IsChecked = page == "export";
            BtnPageHandover.IsChecked = page == "handover";
            bool handover = page == "handover";
            PaneHandover.Visibility = handover ? Visibility.Visible : Visibility.Collapsed;
            PaneMain.Visibility = handover ? Visibility.Hidden : Visibility.Visible;
            PaneExport.Visibility = page == "export" ? Visibility.Visible : Visibility.Collapsed;
            PaneViews.Visibility = page == "export" ? Visibility.Collapsed : Visibility.Visible;
            if (handover) BuildHandover();
            ApplyLook();
            RefreshSheet();
        }

        // ---------------------------------------------------------------- jobs

        /// <summary>A job that changes the model is under way, or waiting its turn.</summary>
        private bool LoudUnderWay { get { return _jobs.LoudUnderWay; } }

        /// <summary>The model is being read, or about to be.</summary>
        private bool Scanning { get { return _jobs.Scanning; } }

        /// <summary>Nothing that needs the model can be asked for just now.</summary>
        private bool UiBusy { get { return _jobs.Busy; } }

        /// <summary>Ask for the model to be read again, unless something is under way already (its answer brings a scan).</summary>
        private void Rescan()
        {
            _jobs.Rescan();
        }

        /// <summary>
        /// Hand a job to the host, in its turn (ProwJobs). Reading the model
        /// and keeping ticks are quiet: nothing is shown meanwhile. Anything
        /// else is said in the banner until it is done, and nothing else is
        /// offered meanwhile; what cannot be taken is said in the foot.
        /// </summary>
        private void Start(ProwJob job, string label)
        {
            string no = _jobs.Start(job, label);
            if (no != null) Say(no, false);
        }

        /// <summary>A job was taken and waits its turn: the window shows it, and its timer looks after it.</summary>
        private void JobsChanged()
        {
            if (_jobs.Busy != _shownBusy) RefreshAll();
            else if (!_scanned) RefreshHeader();
            StartTimer();
        }

        /// <summary>
        /// What ProwJobs hands on a moment later: Revit answers in the middle
        /// of its own call, and is asked for the next job once that is back.
        /// </summary>
        private void Later(Action what)
        {
            StartTimer();                                  // the timer hands it on too, should the dispatcher not
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (_closed || what == null) return;
                try { what(); }
                catch (Exception ex) { Fail(ex); }
            }));
        }

        /// <summary>A job came back: what it says goes into the foot, the model as it is now into the window.</summary>
        private void Finish(ProwJobs.Pending p, ProwResult r)
        {
            ProwJobKind kind = p.Job.Kind;
            if (!p.Quiet)
            {
                _canvas.ClearPoints();
                Say(string.IsNullOrEmpty(r.Message) ? (r.Ok ? "Done." : "That did not work.") : r.Message, r.Ok, r.Report, p.Label);
            }
            else if (!r.Ok)
            {
                string what = kind == ProwJobKind.Scan ? "The model could not be read" : "That could not be kept";
                Say(what + (string.IsNullOrEmpty(r.Message) ? "." : ": " + r.Message), false, r.Report, kind == ProwJobKind.Scan ? "reading the model" : "keeping that");
            }
            if (r.Scan != null) Take(r.Scan);
            else RefreshAll();
        }

        private void StartTimer()
        {
            if (_timer != null && !_timer.IsEnabled) _timer.Start();
        }

        private void Tick()
        {
            if (!_jobs.Tick())
            {
                _timer.Stop();
                if (_shownBusy) RefreshAll();           // Revit was busy with something that was not this window's, and is free again
                return;
            }
            // a job that needs nobody in Revit and still has not come back: Revit is not free. (While Revit
            // works on it this window stands still with it, and no time passes here.)
            ProwJobs.Pending loud = _jobs.Loud;
            if (loud != null && loud != _hinted && !InRevit(loud.Job) && (DateTime.UtcNow - loud.Asked).TotalSeconds > 4)
            {
                _hinted = loud;
                TxtWaitingHint.Text = "Revit takes this up as soon as it is free: finish or cancel what is going on there - a command, a dialog, a text being typed.";
                TxtWaitingHint.Visibility = Visibility.Visible;
            }
        }

        /// <summary>A job somebody has to do something for in Revit: the banner says so itself.</summary>
        private static bool InRevit(ProwJob job)
        {
            return job.Kind == ProwJobKind.PickCut || job.Kind == ProwJobKind.SetHeight || job.Kind == ProwJobKind.Classic ||
                   (job.Kind == ProwJobKind.LineUp && job.How == "clicks");
        }

        /// <summary>The banner while a job is under way, and what cannot be pressed meanwhile.</summary>
        private void RefreshBusy()
        {
            bool busy = UiBusy;
            _shownBusy = busy;
            ProwJobs.Pending loud = _jobs.Loud;
            string text = loud != null ? ProwView.Waiting(loud.Job, loud.Label)
                        : busy ? "Revit is busy with something that was asked of it earlier. Finish it there, or press Esc there to give it up."
                        : "";
            TxtWaiting.Text = text;
            BarWaiting.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (loud == null || loud != _hinted)
            {
                TxtWaitingHint.Visibility = Visibility.Collapsed;
                if (loud == null) _hinted = null;
            }

            bool model = _scan.HasModel;
            BtnBuildAll.IsEnabled = model && !busy;
            ProwUi.Tip(BtnBuildAll, model || !_scanned ? "Everything in the set that needs no click from you, as one undo step. What it could not do without you is in its report."
                                                       : NoModel);
            BtnMore.IsEnabled = !busy;
            foreach (CheckBox kind in new[] { ChkSketch, ChkSnapshots, ChkTitles }) kind.IsEnabled = model && !busy;
            ChkSketch.IsChecked = _scan.Settings.Sketch;
            ChkSnapshots.IsChecked = _scan.Settings.Snapshots;
            ChkTitles.IsChecked = _scan.Settings.Titles;
            TxtKinds.Text = model || !_scanned ? KindsHint : NoModel;
            RefreshHandover();
            if (busy) StartTimer();
        }

        private void on_build_all(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                EndModes();
                Start(new ProwJob(ProwJobKind.BuildMissing), "Build what's missing");
            });
        }

        private void on_kind(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                ProwSettings s = _scan.Settings.Copy();
                s.Sketch = ChkSketch.IsChecked == true;
                s.Snapshots = ChkSnapshots.IsChecked == true;
                s.Titles = ChkTitles.IsChecked == true;
                SaySettings(s);
            });
        }

        private static ProwJob Clone(ProwJob j)
        {
            var c = new ProwJob
            {
                Kind = j.Kind, Sheet = j.Sheet, View = j.View, Markup = j.Markup, Target = j.Target, How = j.How, Which = j.Which, Again = j.Again,
                Choices = j.Choices != null ? j.Choices.Copy() : null, Settings = j.Settings != null ? j.Settings.Copy() : null,
            };
            if (j.Points != null) c.Points.AddRange(j.Points);
            return c;
        }

        // ---------------------------------------------------------------- the foot

        /// <summary>
        /// A line in the foot of the window. A report that comes with it
        /// takes the place of the last one; without one, the last report
        /// stays behind its button to be read (<paramref name="of"/>: what
        /// the report is of, for the button).
        /// </summary>
        private void Say(string message, bool ok = true, List<string> report = null, string of = null)
        {
            TxtFoot.Text = message ?? "";
            TxtFoot.Foreground = ProwUi.Brush(ok ? ProwUi.Ink : ProwUi.Red);
            if (report == null || report.Count == 0) return;
            _report = new List<string>(report);
            _reportOf = (of ?? "").TrimEnd('\u2026', '.', ' ');
            _reportSaid = message ?? "";
            ListReport.Items.Clear();
            ListReport.Visibility = Visibility.Collapsed;
            BtnReport.Visibility = Visibility.Visible;
            BtnReportCopy.Visibility = Visibility.Visible;
            BtnReportCopy.Content = "Copy";
            BtnReport.Content = ReportLabel();
        }

        private string ReportLabel()
        {
            return "Show the report" + (string.IsNullOrEmpty(_reportOf) ? "" : " of " + _reportOf) +
                   " (" + ProwUi.N(_report.Count) + (_report.Count == 1 ? " line)" : " lines)");
        }

        private void OpenReport(bool open)
        {
            if (_report == null) return;
            if (!open)
            {
                ListReport.Visibility = Visibility.Collapsed;
                BtnReport.Content = ReportLabel();
                return;
            }
            if (ListReport.Items.Count == 0)
                foreach (string line in _report)
                    ListReport.Items.Add(new ListBoxItem { Content = new TextBlock { Text = line ?? "", TextWrapping = TextWrapping.Wrap }, Padding = new Thickness(6, 2, 6, 2) });
            ListReport.Visibility = Visibility.Visible;
            BtnReport.Content = "Hide the report";
        }

        private void on_report(object sender, RoutedEventArgs e)
        {
            Guard(() => OpenReport(ListReport.Visibility != Visibility.Visible));
        }

        private void on_report_copy(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                if (_report == null) return;
                var lines = new List<string>();
                foreach (object o in ListReport.SelectedItems)
                {
                    var item = o as ListBoxItem;
                    var text = item != null ? item.Content as TextBlock : null;
                    if (text != null) lines.Add(text.Text);
                }
                // the lines selected, in the order of the report; all of it where none is
                if (lines.Count == 0) lines = _report;
                else lines = _report.Where(lines.Contains).ToList();
                bool there = ProwUi.Copy((string.IsNullOrEmpty(_reportSaid) ? "" : _reportSaid + "\r\n") + string.Join("\r\n", lines));
                BtnReportCopy.Content = there ? "Copied" : "Not copied";
            });
        }

        // ---------------------------------------------------------------- one step at a time, without a hand

        /// <summary>
        /// Do what a click would do, by name - for the pictures the build
        /// server takes of the window (tests/DCAutomate.UiSmoke), and for
        /// trying the window out. A text that is no step is ignored; so is a
        /// step that names something the data does not have.
        ///
        ///   sheet:S-0031            that sheet in front
        ///   view:S-0031-V2          that view (or part) selected, its sheet in front
        ///   markup:S-0031/23        that markup selected, its sheet in front
        ///   page:sheets | page:export | page:handover
        ///   zoom:fit | zoom:view | zoom:markup | zoom:in | zoom:out
        ///   marked:on | marked:off  the PDF as it was marked up
        ///   filter:left | filter:all
        ///   look:state | look:drawn        colour by state, or as the PDF has them
        ///   frames:on | frames:off         the views' frames
        ///   notdrawn:on | notdrawn:off     what is never drawn, in grey dashes
        ///   copy:on | copy:off             "Click copies text"
        ///   menu:more | menu:S-0031-V2 | menu:close      the More menu, a row's menu (they stay open)
        ///   action:S-0031-V2/height        a row's action by its id (ProwAction.Id); the sheet's with its
        ///                                  id (action:S-0031/build), the whole set's with action:all/build
        ///   click:412.5,118            a click on the sheet at a point, in page millimetres, y up: a point for
        ///                              the action that asks for points, else what a click there does
        ///   go:ahead | go:cancel       answer what the window is asking, or give it up (as Esc does)
        ///   tick:on | tick:off | tick:rules      "Draw this" for the markup that is selected
        ///   kind:sketch=on | kind:snapshots=off | kind:titles=on
        ///   scope:sheet | scope:view | scope:area | scope:all      the export page's choice
        ///   exportview:S-0031-V2       the view to export (and scope:view)
        ///   area:100,50,300,200        the area to export, page millimetres, y up (and scope:area)
        ///   base:100,50 | base:corner  the base point of an area export
        ///   scale:20                   the scale of an area export
        ///   layer:MK-SKETCH=on | layer:MK-DIM=off      a layer of the export
        ///   report:open | report:close
        ///   scroll:400 | scroll:end | scroll:top       the list of the page in front
        ///   hold:on | hold:off         the made-up model only: keep the next job waiting, let it go
        ///   stage:midway               the made-up model only: another stage
        ///
        /// After a step nothing is left half done: the sheet's picture is in,
        /// and on the hand-over page every hatch is drawn.
        /// </summary>
        public void Go(string step)
        {
            if (!_ready || _closed) return;
            try
            {
                string what, arg;
                if (!ProwView.Step(step, out what, out arg)) return;
                if (what != "menu" && _openMenu != null)
                {
                    _openMenu.IsOpen = false;
                    _openMenu = null;
                }
                Step(what, arg);
                UpdateLayout();
                _canvas.FinishLoading();
                if (_page == "handover") DrawSwatches(int.MaxValue);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void Step(string what, string arg)
        {
            string low = arg.ToLowerInvariant();
            switch (what)
            {
                case "sheet":
                    if (_board.Info(arg) == null) return;
                    if (_page == "handover") ShowPage("sheets");
                    ShowSheet(arg, true);
                    break;
                case "view":
                {
                    Prow.SheetDef on = _data.Sheets.FirstOrDefault(s => s.ViewOrPart(arg) != null);
                    if (on == null || _board.Info(on.Id) == null) return;
                    if (_page == "handover") ShowPage("sheets");
                    if (on.Id != _sheetId) ShowSheet(on.Id, true);
                    SelectView(arg, true);
                    break;
                }
                case "markup":
                {
                    int slash = arg.IndexOf('/');
                    int n;
                    if (slash <= 0 || !int.TryParse(arg.Substring(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return;
                    string sheet = arg.Substring(0, slash);
                    if (_board.Info(sheet) == null) return;
                    if (_page == "handover") ShowPage("sheets");
                    if (sheet != _sheetId) ShowSheet(sheet, true);
                    ProwBoard.Item it = _sheet != null ? _sheet.ItemOf(n) : null;
                    if (it != null) SelectItem(it, true);
                    break;
                }
                case "page":
                    if (low == "sheets" || low == "export" || low == "handover") ShowPage(low);
                    break;
                case "zoom":
                    if (low == "fit") _canvas.Fit();
                    else if (low == "view") ZoomToView();
                    else if (low == "markup") { if (_selItem != null) _canvas.ZoomTo(_selItem); }
                    else if (low == "in") _canvas.ZoomBy(1.6);
                    else if (low == "out") _canvas.ZoomBy(1 / 1.6);
                    break;
                case "marked":
                    if (!OnOff(low, ChkMarked)) return;
                    ApplyLook();
                    break;
                case "filter":
                    if (low != "left" && low != "all") return;
                    ChkLeft.IsChecked = low == "left";
                    ApplyLook();
                    break;
                case "look":
                    if (low != "state" && low != "drawn") return;
                    ChkState.IsChecked = low == "state";
                    ApplyLook();
                    RefreshLegend();
                    break;
                case "frames":
                    if (!OnOff(low, ChkFrames)) return;
                    ApplyLook();
                    break;
                case "notdrawn":
                    if (!OnOff(low, ChkNotDrawn)) return;
                    ApplyLook();
                    break;
                case "copy":
                    if (!OnOff(low, ChkCopy)) return;
                    ApplyCopy();
                    break;
                case "menu":
                    if (_openMenu != null)
                    {
                        _openMenu.IsOpen = false;
                        _openMenu = null;
                    }
                    if (low == "more") OpenMore(true);
                    else if (low != "close") OpenRowMenu(arg, true);
                    break;
                case "action":
                    StepAction(arg);
                    break;
                case "click":
                {
                    double[] xy = Numbers(arg, 2);
                    if (xy == null || _info == null || _page == "handover") return;
                    double[] pt = ProwBoard.FromPage(_info, new Prow.P(xy[0], xy[1]));
                    if (_mode == "points") _canvas.AddPoint(pt[0], pt[1]);
                    else if (_mode == "") _canvas.Click(pt[0], pt[1]);
                    break;
                }
                case "go":
                    if (low == "ahead") ConfirmGo();
                    else if (low == "cancel") EndModes();
                    break;
                case "tick":
                    if (_selItem == null) return;
                    if (low == "rules") RulesItem();
                    else if (low == "on" || low == "off") TickItem(low == "on");
                    break;
                case "kind":
                {
                    int eq = low.IndexOf('=');
                    if (eq <= 0 || !_scan.HasModel) return;
                    string name = low.Substring(0, eq), say = low.Substring(eq + 1);
                    if (say != "on" && say != "off") return;
                    ProwSettings s = _scan.Settings.Copy();
                    if (name == "sketch") s.Sketch = say == "on";
                    else if (name == "snapshots") s.Snapshots = say == "on";
                    else if (name == "titles") s.Titles = say == "on";
                    else return;
                    SaySettings(s);
                    break;
                }
                case "scope":
                case "exportview":
                case "area":
                case "base":
                case "scale":
                case "layer":
                    StepExport(what, arg);
                    break;
                case "report":
                    if (low == "open") OpenReport(true);
                    else if (low == "close") OpenReport(false);
                    break;
                case "scroll":
                {
                    ScrollViewer list = _page == "handover" ? PaneHandover : _page == "export" ? ScrollExport : ScrollViews;
                    list.UpdateLayout();
                    double to;
                    if (low == "end") list.ScrollToEnd();
                    else if (low == "top") list.ScrollToTop();
                    else if (double.TryParse(low, NumberStyles.Float, CultureInfo.InvariantCulture, out to)) list.ScrollToVerticalOffset(Math.Max(0, to));
                    break;
                }
                case "hold":
                {
                    var preview = _host as ProwPreview;
                    if (preview == null || (low != "on" && low != "off")) return;
                    preview.Hold = low == "on";
                    if (low == "off") preview.Release();
                    break;
                }
                case "stage":
                {
                    var preview = _host as ProwPreview;
                    if (preview != null && ProwPreview.Stages.Contains(low)) preview.Switch(low);
                    break;
                }
            }
        }

        private static bool OnOff(string say, ToggleButton tick)
        {
            if (say != "on" && say != "off") return false;
            tick.IsChecked = say == "on";
            return true;
        }

        /// <summary>"412.5,118" as numbers; null where it is not that many.</summary>
        private static double[] Numbers(string text, int count)
        {
            string[] parts = (text ?? "").Split(',');
            if (parts.Length != count) return null;
            var n = new double[count];
            for (int i = 0; i < count; i++)
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) return null;
            return n;
        }

        private void StepAction(string arg)
        {
            int slash = arg.LastIndexOf('/');
            if (slash <= 0 || _status == null) return;
            string rowId = arg.Substring(0, slash), actionId = arg.Substring(slash + 1).Trim().ToLowerInvariant();
            if (rowId.ToLowerInvariant() == "all")
            {
                if (actionId == "build" && _scan.HasModel)
                {
                    EndModes();
                    Start(new ProwJob(ProwJobKind.BuildMissing), "Build what's missing");
                }
                return;
            }
            ProwSheetStatus ss = _status.Sheet(rowId);
            ProwViewStatus row = ss != null ? ss.Own : _status.Row(rowId);
            ProwAction a = null;
            string title = "";
            if (ss != null)
            {
                a = ss.Actions.FirstOrDefault(x => x.Id == actionId);
                title = rowId;
            }
            if (a == null && row != null)
            {
                a = row.Actions.FirstOrDefault(x => x.Id == actionId);
                title = ProwView.RowTitle(row);
            }
            if (a == null) return;
            string sheet = ss != null ? rowId : row.SheetId;
            if (_board.Info(sheet) == null) return;
            if (_page == "handover") ShowPage("sheets");
            if (sheet != _sheetId) ShowSheet(sheet, true);
            RunAction(a, title, row != null && row.View != null && ss == null ? row.View.Id : null);
        }
    }
}
