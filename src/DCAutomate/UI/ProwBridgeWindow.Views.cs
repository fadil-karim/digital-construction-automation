using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge window - the sheet in front: what the canvas is given, the
    /// legend, the rows of its views with their buttons, what is selected,
    /// and what the window asks for on the sheet before a job (points to
    /// click, a yes).
    /// </summary>
    public partial class ProwBridgeWindow
    {
        // what is selected
        private ProwBoard.Item _selItem;
        private string _selView;
        private List<ProwCanvas.Frame> _frames;

        // what was built last, so that nothing is built again while it says the same
        private string _rowsSig, _headSig, _selSig;
        private Dictionary<string, Border> _rowBoxes;
        private Dictionary<string, Button> _rowMenus;

        /// <summary>What the window is asking for on the sheet: "" nothing, "points", "confirm", "area", "base".</summary>
        private string _mode = "";
        private ProwAction _modeAction;
        private string _modeTitle;

        // ---------------------------------------------------------------- the sheet

        private void ShowSheet(string id, bool byHand)
        {
            ProwBoard.SheetInfo info = _board.Info(id);
            if (info == null) return;
            if (byHand) _sheetByHand = true;
            EndModes();
            _sheetId = id;
            _info = info;
            _sheet = null;
            _sheetProblem = null;
            try { _sheet = _board.Sheet(id); }
            catch (Exception ex) { _sheetProblem = "The markups of this sheet could not be read: " + ProwUi.Why(ex); }
            _selItem = null;
            _selView = null;
            _rowsSig = _headSig = _selSig = null;
            _canvas.Show(_board, info, _sheet, _status, _scan.Choices);

            ListBoxItem item;
            if (_sheetItems != null && _sheetItems.TryGetValue(id, out item) && !ReferenceEquals(ListSheets.SelectedItem, item))
            {
                _filling = true;
                try
                {
                    ListSheets.SelectedItem = item;
                    ListSheets.ScrollIntoView(item);
                }
                finally { _filling = false; }
            }
            ResetExport();
            ApplyLook();
            RefreshSheet();
        }

        /// <summary>Everything that is about the sheet in front.</summary>
        private void RefreshSheet()
        {
            if (_info == null) return;
            RefreshFrames();
            RefreshLegend();
            RefreshCanvasNote();
            RefreshHead();
            RefreshRows();
            RefreshSelection();
            RefreshExport();
        }

        /// <summary>How the sheet is drawn: by the page in front, the switches over it, and whether there is a model to have a state in.</summary>
        private void ApplyLook()
        {
            bool export = _page == "export", model = _scan.HasModel;
            if (export) ExportToCanvas();               // first, so that the sheet is drawn once for the export, not twice
            _canvas.Look = export ? ProwCanvas.Colours.Export
                         : ChkState.IsChecked == true && model ? ProwCanvas.Colours.State : ProwCanvas.Colours.Drawn;
            _canvas.Marked = ChkMarked.IsChecked == true;
            _canvas.OnlyLeft = ChkLeft.IsChecked == true && !export;
            _canvas.ShowFrames = ChkFrames.IsChecked == true;
            _canvas.ShowNotDrawn = ChkNotDrawn.IsChecked == true;
            ChkState.IsEnabled = model && !export;
            ChkLeft.IsEnabled = !export;
        }

        private void RefreshFrames()
        {
            var frames = new List<ProwCanvas.Frame>();
            Prow.SheetDef def = _data.Sheet(_sheetId);
            if (def != null)
                foreach (Prow.ViewDef v in def.Views)
                {
                    frames.Add(FrameOf(v, false));
                    foreach (Prow.ViewDef part in v.Parts) frames.Add(FrameOf(part, true));
                }
            _frames = frames;
            _canvas.SetFrames(frames);
        }

        private ProwCanvas.Frame FrameOf(Prow.ViewDef v, bool part)
        {
            ProwViewStatus row = _status != null && _scan.HasModel ? _status.Row(v.Id) : null;
            return new ProwCanvas.Frame
            {
                Id = v.Id, Rect = ProwView.Frame(_info, v), Part = part,
                Label = v.Title + (v.Scale.HasValue && v.Scale.Value >= 1 ? "  \u00b7  " + v.ScaleText : ""),
                Dot = row != null ? ProwView.StepColour(row.Step) : null,
            };
        }

        /// <summary>A view's or a part's frame on the page (x0, y0, x1, y1, pt); null for none.</summary>
        private double[] RectOf(string viewId)
        {
            if (viewId == null || _frames == null) return null;
            ProwCanvas.Frame f = _frames.FirstOrDefault(x => x.Id == viewId);
            return f != null ? f.Rect : null;
        }

        /// <summary>The colours of the sheet and how many markups have each.</summary>
        private void RefreshLegend()
        {
            PanelLegend.Children.Clear();
            if (_page == "export")
            {
                PanelLegend.Children.Add(ProwUi.Note("As an export takes them: what it leaves out is faint, what is on a layer switched off is dimmed."));
                return;
            }
            if (!_scan.HasModel)
            {
                if (_scanned) PanelLegend.Children.Add(ProwUi.Note("No project is open in Revit: the markups are shown as the PDF has them."));
                return;
            }
            if (_sheet == null) return;
            Dictionary<ProwMark, int> counts = ProwView.Counts(_sheet, _status);
            bool state = ChkState.IsChecked == true;
            foreach (ProwMark m in ProwView.Legend)
            {
                int n;
                counts.TryGetValue(m, out n);
                var one = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 16, 1), Opacity = n == 0 ? 0.45 : 1 };
                if (state) one.Children.Add(ProwUi.Dot(ProwView.MarkColour(m)));
                one.Children.Add(ProwUi.Text(ProwView.MarkName(m), 11.5, ProwUi.Grey));
                TextBlock count = ProwUi.Text(ProwUi.N(n), 11.5, null, true);
                count.Margin = new Thickness(5, 0, 0, 0);
                one.Children.Add(count);
                PanelLegend.Children.Add(one);
            }
        }

        private void RefreshCanvasNote()
        {
            string note = _sheetProblem ?? _canvas.PictureProblem;
            if (note == null && _canvas.BadPaths > 0) note = ProwUi.N(_canvas.BadPaths) + " outlines of this sheet could not be read and are not shown.";
            TxtCanvasNote.Text = note ?? "";
            BoxCanvasNote.Visibility = note != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void on_fit(object sender, RoutedEventArgs e)
        {
            Guard(() => _canvas.Fit());
        }

        private void on_zoom_view(object sender, RoutedEventArgs e)
        {
            Guard(ZoomToView);
        }

        private void on_look(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                ApplyLook();
                RefreshLegend();
            });
        }

        /// <summary>The view that is selected - or the one the selected markup lies in - as large as it fits.</summary>
        private void ZoomToView()
        {
            string id = _selView ?? (_selItem != null ? _selItem.ViewId : null);
            double[] r = RectOf(id);
            if (r == null)
            {
                Say("Select a view first: click in its frame on the sheet, or on its row.");
                return;
            }
            _canvas.ZoomTo(ProwView.Around(r, 0.05));
        }

        // ---------------------------------------------------------------- what is selected

        private void SelectItem(ProwBoard.Item it, bool reveal)
        {
            if (it == null)
            {
                ClearSelection();
                return;
            }
            // an arrow that is drawn as the leader of a note stands for its note
            string noteId;
            if (_status != null && _sheet != null && _status.NoteOf.TryGetValue(it.Id, out noteId))
            {
                ProwBoard.Item note = _sheet.Items.FirstOrDefault(x => x.Id == noteId);
                if (note != null) it = note;
            }
            _selItem = it;
            _selView = it.ViewId;
            _canvas.Selected = it;
            _canvas.SelectedView = null;
            TintRows();
            if (reveal) RevealRow(_selView);
            RefreshSelection();
        }

        // ---------------------------------------------------------------- a click that copies

        /// <summary>
        /// What the last click put on the clipboard; null where it put
        /// nothing there. The pictures of the window ask the clipboard for
        /// just that (tests/DCAutomate.UiSmoke).
        /// </summary>
        public string Copied { get; private set; }

        /// <summary>
        /// A click on a markup of the sheet: it is selected, and with "Click
        /// copies text" ticked its words go to the clipboard - of a markup
        /// that holds several notes, the one clicked (ProwView.WordsOf).
        /// <paramref name="at"/> is where the click was, page points;
        /// <paramref name="line"/> the line of its text the click was on,
        /// -1 where it hit the markup and not its words.
        /// </summary>
        private void ItemClicked(ProwBoard.Item it, double[] at, int line)
        {
            SelectItem(it, true);
            if (ChkCopy.IsChecked != true || _selItem == null) return;
            // a leader stands for its note: the line clicked is none of the note's
            ProwView.Words w = ProwView.WordsOf(_data, _info, _selItem, at, _canvas.Reach, _selItem == it ? line : -1);
            Copied = null;
            if (w.Text == null)
            {
                Say(w.Say);
                _canvas.SayAt(at, w.Tag, false);
            }
            else if (ProwUi.Copy(w.Text))
            {
                Copied = w.Text;
                Say(w.Say);
                _canvas.SayAt(at, w.Tag, true);
            }
            else
            {
                // not this window's doing, and nothing to mend in it: said in red, and not kept as a mistake of its own
                Say("Not copied: another program is holding the clipboard just now. Click the words again.", false);
                _canvas.SayAt(at, "Not copied", false);
            }
        }

        /// <summary>A click on the sheet that hit no markup: with "Click copies text" ticked, that is said too, so that no click leaves it open whether it copied.</summary>
        private void NoWordsAt(double[] at)
        {
            if (ChkCopy.IsChecked != true) return;
            Copied = null;
            Say("Nothing copied: there are no words where you clicked.");
            _canvas.SayAt(at, "No words here", false);
        }

        private void ApplyCopy()
        {
            bool on = ChkCopy.IsChecked == true;
            _canvas.WordsFirst = on;
            _canvas.SayAt(null, null, true);
            Copied = null;
            Say(on ? "Click copies text: click a note, a callout, a title or a dimension on the sheet, then paste it in Revit."
                   : "Click copies text is off: a click selects, as before.");
        }

        private void on_copy(object sender, RoutedEventArgs e)
        {
            Guard(ApplyCopy);
        }

        /// <summary>A click in a view's frame on the sheet: that view selected - or, where a view is being chosen for an export, chosen.</summary>
        private void ViewClicked(string viewId)
        {
            if (_page == "export" && _exScope == "view" && _sheet != null && _sheet.Views.Any(v => v.Id == viewId))
            {
                ChooseExportView(viewId, false);
                return;
            }
            SelectView(viewId, true);
        }

        private void SelectView(string viewId, bool reveal)
        {
            if (string.IsNullOrEmpty(viewId))
            {
                ClearSelection();
                return;
            }
            _selItem = null;
            _selView = viewId;
            _canvas.Selected = null;
            _canvas.SelectedView = viewId;
            TintRows();
            if (reveal) RevealRow(viewId);
            RefreshSelection();
        }

        private void ClearSelection()
        {
            _selItem = null;
            _selView = null;
            _canvas.Selected = null;
            _canvas.SelectedView = null;
            TintRows();
            RefreshSelection();
        }

        private void TintRows()
        {
            if (_rowBoxes == null) return;
            foreach (KeyValuePair<string, Border> row in _rowBoxes)
                row.Value.Background = _selView != null && row.Key == _selView ? ProwUi.Brush(ProwUi.Tint) : System.Windows.Media.Brushes.White;
        }

        private void RevealRow(string viewId)
        {
            Border box;
            if (viewId == null || _rowBoxes == null || !_rowBoxes.TryGetValue(viewId, out box)) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try { box.BringIntoView(); } catch (Exception) { }
            }));
        }

        /// <summary>What the selected markup or view is, where it stands and why, and the tick that leaves it out or puts it in.</summary>
        private void RefreshSelection()
        {
            bool busy = UiBusy, model = _scan.HasModel;
            if (_page == "export" || (_selItem == null && _selView == null))
            {
                _selSig = null;
                PanelSelection.Children.Clear();
                BoxSelection.Visibility = Visibility.Collapsed;
                return;
            }
            if (_selItem != null)
            {
                ProwView.Detail d = ProwView.Describe(_data, _sheet, _selItem, _scan, _status);
                var sig = new StringBuilder("item|").Append(d.Id).Append('|').Append(d.Title).Append('|').Append(d.Words).Append('|')
                    .Append(d.State).Append('|').Append(d.Why).Append('|').Append(d.Tick).Append(d.CanTick).Append(d.ByHand).Append(d.CanShow)
                    .Append('|').Append(d.NoTick).Append('|').Append(d.Said).Append('|').Append(busy).Append(model);
                foreach (KeyValuePair<string, string> row in d.Rows) sig.Append('|').Append(row.Key).Append('=').Append(row.Value);
                if (sig.ToString() == _selSig) return;
                _selSig = sig.ToString();
                BuildItemPanel(d, busy, model);
            }
            else
            {
                ProwViewStatus row = _status != null ? _status.Row(_selView) : null;
                Prow.SheetDef def = _data.Sheet(_sheetId);
                Prow.ViewDef v = def != null ? def.ViewOrPart(_selView) : null;
                if (v == null)
                {
                    ClearSelection();
                    return;
                }
                string sig = "view|" + v.Id + "|" + (row != null ? row.Say + "|" + (int)row.Step : "") + "|" + model;
                if (sig == _selSig) return;
                _selSig = sig;
                BuildViewPanel(v, row, model);
            }
            BoxSelection.Visibility = Visibility.Visible;
        }

        private FrameworkElement SelectionHead(string title)
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            Button close = ProwUi.Btn("Clear");
            close.Margin = new Thickness(8, 0, 0, 0);
            close.Padding = new Thickness(8, 1, 8, 1);
            close.MinWidth = 0;
            close.VerticalAlignment = VerticalAlignment.Top;
            ProwUi.Tip(close, "Nothing selected.");
            close.Click += (s, e) => Guard(ClearSelection);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(ProwUi.Text(title, 13, null, true));
            return head;
        }

        private void BuildItemPanel(ProwView.Detail d, bool busy, bool model)
        {
            PanelSelection.Children.Clear();
            PanelSelection.Children.Add(SelectionHead(d.Title));
            if (!string.IsNullOrEmpty(d.Words))
            {
                TextBlock words = ProwUi.Text(d.Words, 12);
                words.MaxHeight = 66;
                words.TextTrimming = TextTrimming.CharacterEllipsis;
                words.Margin = new Thickness(0, 0, 0, 6);
                ProwUi.Tip(words, d.Words.Length > 120 ? d.Words : null);
                PanelSelection.Children.Add(words);
            }

            // where it stands, and why
            if (model)
            {
                var state = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                state.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                state.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                state.Children.Add(ProwUi.Chip(d.State, ProwView.MarkColour(d.Mark)));
                TextBlock why = ProwUi.Text(d.Why, 12);
                why.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(why, 1);
                state.Children.Add(why);
                PanelSelection.Children.Add(state);
            }

            var rows = new Grid();
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 76 });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foreach (KeyValuePair<string, string> row in d.Rows)
            {
                int at = rows.RowDefinitions.Count;
                rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock name = ProwUi.Text(row.Key, 11, ProwUi.Faint);
                name.Margin = new Thickness(0, 1, 10, 1);
                Grid.SetRow(name, at);
                rows.Children.Add(name);
                TextBlock value = ProwUi.Text(row.Value, 11.5);
                value.Margin = new Thickness(0, 1, 0, 1);
                Grid.SetRow(value, at);
                Grid.SetColumn(value, 1);
                rows.Children.Add(value);
            }
            PanelSelection.Children.Add(rows);

            // the tick: as the rules say, out, or in
            if (model)
            {
                var line = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
                var tick = new CheckBox
                {
                    Content = "Draw this", IsChecked = d.Tick, IsEnabled = d.CanTick && !busy, FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                };
                ProwUi.Tip(tick, d.CanTick ? "Ticked: it is drawn with the rest. Not ticked: it is left out, and does not count as left to do." : d.NoTick);
                tick.Click += (s, e) => Guard(() => TickItem(tick.IsChecked == true));
                line.Children.Add(tick);
                TextBlock said = ProwUi.Text(d.CanTick ? d.Said : d.NoTick, 11, ProwUi.Grey);
                said.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(said);
                if (d.ByHand && d.CanTick)
                {
                    Button rules = ProwUi.Btn("Back to the rules");
                    rules.Margin = new Thickness(10, 0, 0, 0);
                    rules.Padding = new Thickness(8, 1, 8, 1);
                    rules.IsEnabled = !busy;
                    ProwUi.Tip(rules, "Takes back what was said of it by hand: it is drawn, or not, as its kind is.");
                    rules.Click += (s, e) => Guard(RulesItem);
                    line.Children.Add(rules);
                }
                PanelSelection.Children.Add(line);
            }

            var buttons = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            Button zoom = ProwUi.Btn("Zoom to it");
            zoom.Click += (s, e) => Guard(() =>
            {
                if (_selItem != null) _canvas.ZoomTo(_selItem);
            });
            buttons.Children.Add(zoom);
            if (d.CanShow)
            {
                Button show = ProwUi.Btn("Show in Revit");
                show.IsEnabled = !busy;
                ProwUi.Tip(show, "Brings what was drawn from it to the front in Revit, selected.");
                string markup = d.Id;
                show.Click += (s, e) => Guard(() => Start(new ProwJob(ProwJobKind.Show) { Markup = markup }, "Show in Revit"));
                buttons.Children.Add(show);
            }
            PanelSelection.Children.Add(buttons);
        }

        private void BuildViewPanel(Prow.ViewDef v, ProwViewStatus row, bool model)
        {
            PanelSelection.Children.Clear();
            PanelSelection.Children.Add(SelectionHead(v.Title));
            PanelSelection.Children.Add(ProwUi.Hint(row != null ? ProwView.RowKind(row) : ProwView.KindName(v.Kind)));
            if (!string.IsNullOrEmpty(v.Note))
            {
                TextBlock note = ProwUi.Text(v.Note, 11.5);
                note.Margin = new Thickness(0, 6, 0, 0);
                PanelSelection.Children.Add(note);
            }
            if (model && row != null && !string.IsNullOrEmpty(row.Say))
            {
                // where it stands, as its row says it: the dot carries the colour, the words stay to be read
                var stands = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
                Ellipse dot = ProwUi.Dot(ProwView.StepColour(row.Step));
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, 4, 7, 0);
                DockPanel.SetDock(dot, Dock.Left);
                stands.Children.Add(dot);
                stands.Children.Add(ProwUi.Text(row.Say, 12));
                PanelSelection.Children.Add(stands);
            }
            var buttons = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            Button zoom = ProwUi.Btn("Zoom to it");
            zoom.Click += (s, e) => Guard(ZoomToView);
            buttons.Children.Add(zoom);
            PanelSelection.Children.Add(buttons);
            PanelSelection.Children.Add(ProwUi.Hint("What it needs next is on its row above."));
        }

        private void TickItem(bool on)
        {
            if (_selItem == null || !_scan.HasModel) return;
            ProwView.Detail d = ProwView.Describe(_data, _sheet, _selItem, _scan, _status);
            if (!d.CanTick)
            {
                _selSig = null;
                RefreshSelection();
                Say(d.NoTick, false);
                return;
            }
            SayChoices(ProwView.Tick(_data, _scan, d.Id, on));
        }

        private void RulesItem()
        {
            if (_selItem == null || !_scan.HasModel) return;
            ProwView.Detail d = ProwView.Describe(_data, _sheet, _selItem, _scan, _status);
            ProwChoices c = _scan.Choices.Copy();
            c.Set(d.Id, null);
            SayChoices(c);
        }

        /// <summary>A whole view left out, or put back in.</summary>
        private void ToggleView(string viewId)
        {
            if (string.IsNullOrEmpty(viewId) || !_scan.HasModel) return;
            ProwChoices c = _scan.Choices.Copy();
            c.SetView(viewId, c.ViewsOut.Contains(viewId));
            SayChoices(c);
        }

        // ---------------------------------------------------------------- the sheet's line and its buttons

        private void RefreshHead()
        {
            ProwSheetStatus ss = _status != null ? _status.Sheet(_sheetId) : null;
            bool busy = UiBusy, model = _scan.HasModel;
            var sig = new StringBuilder(_sheetId).Append('|').Append(_scanned).Append(model).Append(busy).Append('|').Append(_sheetProblem);
            if (ss != null && model)
            {
                sig.Append('|').Append(ss.Say).Append('|').Append(ss.Total).Append('/').Append(ss.Done).Append('/').Append(ss.Left).Append('/').Append(ss.Failed);
                foreach (ProwAction a in ss.Actions) sig.Append('|').Append(a.Id).Append(':').Append(a.Label).Append(':').Append(a.Disabled).Append(':').Append(a.Primary);
            }
            if (sig.ToString() == _headSig) return;
            _headSig = sig.ToString();

            PanelSheetHead.Children.Clear();
            PanelSheetHead.Children.Add(ProwUi.Text(_info.Id + "  \u00b7  " + _info.Title, 13.5, null, true));
            TextBlock line = ProwUi.Note(ProwView.SheetLine(_info));
            line.Margin = new Thickness(0, 2, 0, 0);
            PanelSheetHead.Children.Add(line);
            if (!_scanned || ss == null) return;
            if (!model)
            {
                TextBlock none = ProwUi.Note(NoModel);
                none.Margin = new Thickness(0, 6, 0, 0);
                PanelSheetHead.Children.Add(none);
                return;
            }

            var say = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
            if (ss.Total > 0 && ss.Fact != null)
            {
                TextBlock progress = ProwUi.Text(ProwUi.N(ss.Done) + " / " + ProwUi.N(ss.Total), 11.5, ProwUi.Grey);
                progress.Margin = new Thickness(8, 1, 0, 0);
                DockPanel.SetDock(progress, Dock.Right);
                say.Children.Add(progress);
            }
            say.Children.Add(ProwUi.Text(ss.Say, 12.5, SheetColour(ss), true));
            PanelSheetHead.Children.Add(say);
            if (ss.Fact != null)
            {
                FrameworkElement bar = ProwUi.Bar(ss.Done, ss.Total, ProwView.MarkColour(ProwMark.Done));
                if (bar != null) PanelSheetHead.Children.Add(bar);
            }

            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, -4) };
            // the one to press next first
            foreach (ProwAction a in ss.Actions.OrderBy(x => x.Primary ? 0 : 1))
                buttons.Children.Add(ActionButton("#sheet", ss.Actions.IndexOf(a), a, a.Primary, busy));
            PanelSheetHead.Children.Add(buttons);
        }

        // ---------------------------------------------------------------- the rows of its views

        private static void RowSig(StringBuilder b, ProwViewStatus r)
        {
            b.Append(r.View != null ? r.View.Id : "-").Append('|').Append((int)r.Step).Append('|').Append(r.Say).Append('|')
             .Append(r.Total).Append('/').Append(r.Done).Append('/').Append(r.Left).Append('/').Append(r.Failed).Append('/').Append(r.Out).Append('|');
            foreach (string n in r.Notes) b.Append(n).Append(';');
            foreach (ProwAction a in r.Actions)
                b.Append(a.Id).Append(':').Append(a.Label).Append(':').Append(a.Disabled).Append(':').Append(a.Primary ? '1' : '0').Append(':').Append(a.Tip).Append(';');
            b.Append('\n');
        }

        private void RefreshRows()
        {
            ProwSheetStatus ss = _status != null ? _status.Sheet(_sheetId) : null;
            bool busy = UiBusy, model = _scan.HasModel;
            var sig = new StringBuilder(_sheetId).Append('|').Append(model).Append(busy).Append('\n');
            if (ss != null) foreach (ProwViewStatus r in ss.Rows()) RowSig(sig, r);
            if (sig.ToString() == _rowsSig)
            {
                TintRows();
                return;
            }
            _rowsSig = sig.ToString();

            _rowBoxes = new Dictionary<string, Border>(StringComparer.Ordinal);
            _rowMenus = new Dictionary<string, Button>(StringComparer.Ordinal);
            PanelViews.Children.Clear();
            if (ss == null)
            {
                TextBlock none = ProwUi.Note("This sheet has no views in the data.");
                none.Margin = new Thickness(12, 10, 12, 0);
                PanelViews.Children.Add(none);
                return;
            }
            if (ss.Own != null) AddRow(ss.Own, false, busy, model);
            foreach (ProwViewStatus v in ss.Views)
            {
                AddRow(v, false, busy, model);
                foreach (ProwViewStatus part in v.Parts) AddRow(part, true, busy, model);
            }
            TintRows();
        }

        /// <summary>The action a row shows as its button: the one to press next, else "Open in Revit".</summary>
        private static ProwAction LeadOf(ProwViewStatus row)
        {
            return row.Actions.FirstOrDefault(a => a.Primary && !a.Toggle) ?? row.Actions.FirstOrDefault(a => !a.Toggle && a.Id == "open");
        }

        private void AddRow(ProwViewStatus row, bool part, bool busy, bool model)
        {
            string id = row.View != null ? row.View.Id : "";
            bool off = row.Step == ProwStep.Off;
            var stack = new StackPanel();

            // how far it is, its title, drawn of wanted
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (model)
            {
                Ellipse dot = ProwUi.Dot(ProwView.StepColour(row.Step));
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, 5, 7, 0);
                head.Children.Add(dot);
            }
            TextBlock title = ProwUi.Text(ProwView.RowTitle(row), 12.5, off ? ProwUi.Faint : null, true);
            Grid.SetColumn(title, 1);
            head.Children.Add(title);
            string progress = model ? ProwView.Progress(row) : "";
            if (progress.Length > 0)
            {
                TextBlock p = ProwUi.Text(progress, 11.5, ProwUi.Grey);
                p.TextWrapping = TextWrapping.NoWrap;
                p.Margin = new Thickness(8, 1, 0, 0);
                Grid.SetColumn(p, 2);
                head.Children.Add(p);
            }
            stack.Children.Add(head);
            stack.Children.Add(ProwUi.Hint(ProwView.RowKind(row)));

            if (!model)
            {
                TextBlock n = ProwUi.Note(row.Total > 0 ? ProwStatus.Count(row.Total, "markup") + " to draw" : "Nothing of its own to draw");
                n.Margin = new Thickness(0, 3, 0, 0);
                stack.Children.Add(n);
            }
            else
            {
                FrameworkElement bar = ProwUi.Bar(row.Done, row.Total, ProwView.MarkColour(ProwMark.Done));
                if (bar != null) stack.Children.Add(bar);
                if (!string.IsNullOrEmpty(row.Say))
                {
                    TextBlock say = ProwUi.Text(row.Say, 12, off ? ProwUi.Faint : null);
                    say.Margin = new Thickness(0, 4, 0, 0);
                    stack.Children.Add(say);
                }
                foreach (string note in row.Notes)
                {
                    TextBlock n = ProwUi.Note(note);
                    n.Margin = new Thickness(0, 3, 0, 0);
                    stack.Children.Add(n);
                }

                ProwAction lead = LeadOf(row);
                ProwAction toggle = row.Actions.FirstOrDefault(a => a.Toggle);
                int others = row.Actions.Count(a => !a.Toggle && a != lead);
                if (lead != null || others > 0 || toggle != null)
                {
                    var acts = new WrapPanel { Margin = new Thickness(0, 8, 0, -4) };
                    if (lead != null) acts.Children.Add(ActionButton(id, row.Actions.IndexOf(lead), lead, lead.Primary, busy));
                    if (others > 0)
                    {
                        Button more = ProwUi.Btn(lead != null ? "More \u25be" : "Actions \u25be");
                        more.IsEnabled = !busy;
                        more.Click += (s, e) => Guard(() => OpenRowMenu(id, false));
                        _rowMenus[id] = more;
                        acts.Children.Add(more);
                    }
                    if (toggle != null)
                    {
                        string viewId = toggle.Job != null && toggle.Job.View != null ? toggle.Job.View : id;
                        var tick = new CheckBox
                        {
                            Content = "Draw this view", IsChecked = !off, IsEnabled = !busy,
                            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 4),
                        };
                        ProwUi.Tip(tick, off ? "Ticked: its markups count again, and are built with the rest."
                                             : "Not ticked: nothing of it is built, and it does not count as left to do.");
                        tick.Click += (s, e) => Guard(() => ToggleView(viewId));
                        acts.Children.Add(tick);
                    }
                    stack.Children.Add(acts);
                    if (lead != null && lead.Disabled != null)
                    {
                        TextBlock why = ProwUi.Hint(lead.Disabled);
                        why.Margin = new Thickness(0, 6, 0, 0);
                        stack.Children.Add(why);
                    }
                }
            }

            var box = new Border
            {
                Child = stack, Tag = id, Background = System.Windows.Media.Brushes.White,
                Padding = new Thickness(part ? 30 : 12, 9, 12, 11),
                BorderBrush = ProwUi.Brush(ProwUi.Soft), BorderThickness = new Thickness(0, 0, 0, 1),
            };
            if (id.Length > 0)
            {
                box.Cursor = Cursors.Hand;
                box.MouseLeftButtonUp += (s, e) => Guard(() => SelectView(id, false));
                _rowBoxes[id] = box;
            }
            PanelViews.Children.Add(box);
        }

        private Button ActionButton(string rowId, int index, ProwAction a, bool strong, bool busy)
        {
            Button b = ProwUi.Btn(a.Label, strong);
            b.IsEnabled = a.Disabled == null && _scan.HasModel && !busy;
            // a long label - the name of a view is in it - is cut short on the button and whole in its tip
            string tip = a.Disabled != null ? ((a.Tip ?? "") + "\n\n" + a.Disabled).Trim() : a.Tip;
            if ((a.Label ?? "").Length > 34) tip = (a.Label + "\n\n" + (tip ?? "")).Trim();
            ProwUi.Tip(b, tip);
            string actionId = a.Id;
            b.Click += (s, e) => Guard(() => RunAt(rowId, index, actionId));
            return b;
        }

        /// <summary>
        /// The action a button or a menu line was made for, looked up in the
        /// status as it is now: the model may have moved on since the row
        /// was drawn. <paramref name="rowId"/>: a view's or a part's id, ""
        /// for the sheet's own row, "#sheet" for the sheet's buttons.
        /// </summary>
        private void RunAt(string rowId, int index, string actionId)
        {
            ProwSheetStatus ss = _status != null ? _status.Sheet(_sheetId) : null;
            if (ss == null) return;
            ProwViewStatus row = rowId == "#sheet" ? null : rowId.Length == 0 ? ss.Own : ss.Rows().FirstOrDefault(r => r.View != null && r.View.Id == rowId);
            List<ProwAction> actions = rowId == "#sheet" ? ss.Actions : row != null ? row.Actions : null;
            if (actions == null || index < 0 || index >= actions.Count || actions[index].Id != actionId)
            {
                Say("That is no longer on offer: the model has changed since. Look at the row again.", false);
                _rowsSig = _headSig = null;
                RefreshSheet();
                return;
            }
            RunAction(actions[index], row != null ? ProwView.RowTitle(row) : _sheetId, row != null && row.View != null ? row.View.Id : null);
        }

        private void RunAction(ProwAction a, string title, string viewId)
        {
            if (a == null) return;
            EndModes();
            if (a.Toggle)
            {
                if (a.Job != null) ToggleView(a.Job.View);
                return;
            }
            if (!_scan.HasModel)
            {
                Say(NoModel, false);
                return;
            }
            if (a.Disabled != null)
            {
                Say(a.Disabled, false);
                return;
            }
            if (a.Job == null) return;
            if (UiBusy)
            {
                Say(ProwJobs.StillBusy, false);
                return;
            }
            if (a.Clicks > 0) BeginPoints(a, title, viewId);
            else if (!string.IsNullOrEmpty(a.Ask)) BeginConfirm(a, title);
            else Start(Clone(a.Job), a.Label);
        }

        // ---------------------------------------------------------------- a row's other actions

        private void OpenMenu(ContextMenu menu, UIElement under, bool stay)
        {
            menu.PlacementTarget = under;
            menu.Placement = PlacementMode.Bottom;
            menu.StaysOpen = stay;
            menu.Closed += (s, e) =>
            {
                if (ReferenceEquals(_openMenu, menu)) _openMenu = null;
            };
            _openMenu = menu;
            menu.IsOpen = true;
        }

        private static TextBlock MenuText(string text)
        {
            // a text block, so that an underscore in a view's name is not taken for a key to press
            return new TextBlock { Text = text ?? "" };
        }

        private MenuItem ActionItem(string rowId, int index, ProwAction a, bool busy)
        {
            var item = new MenuItem();
            if (a.Disabled != null)
            {
                var two = new StackPanel();
                two.Children.Add(MenuText(a.Label));
                two.Children.Add(new TextBlock { Text = a.Disabled, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
                item.Header = two;
            }
            else item.Header = MenuText(a.Label);
            item.IsEnabled = a.Disabled == null && _scan.HasModel && !busy;
            ProwUi.Tip(item, a.Tip);
            string actionId = a.Id;
            item.Click += (s, e) => Guard(() => RunAt(rowId, index, actionId));
            return item;
        }

        /// <summary>The menu of a row: every action but the one that is its button. <paramref name="stay"/>: it stays open until it is closed by name (Go).</summary>
        private void OpenRowMenu(string rowId, bool stay)
        {
            ProwSheetStatus ss = _status != null ? _status.Sheet(_sheetId) : null;
            if (ss == null || rowId == null) return;
            if (rowId == _sheetId) rowId = "";
            ProwViewStatus row = rowId.Length == 0 ? ss.Own : ss.Rows().FirstOrDefault(r => r.View != null && r.View.Id == rowId);
            Button under;
            if (row == null || _rowMenus == null || !_rowMenus.TryGetValue(rowId, out under)) return;
            if (stay)
            {
                under.BringIntoView();
                UpdateLayout();
            }
            bool busy = UiBusy;
            ProwAction lead = LeadOf(row);
            var menu = new ContextMenu();
            for (int i = 0; i < row.Actions.Count; i++)
            {
                ProwAction a = row.Actions[i];
                if (a.Toggle || a == lead) continue;
                menu.Items.Add(ActionItem(rowId, i, a, busy));
            }
            if (menu.Items.Count > 0) OpenMenu(menu, under, stay);
        }

        // ---------------------------------------------------------------- what the window asks for on the sheet

        /// <summary>The points an action needs, clicked on the sheet before its job goes to Revit.</summary>
        private void BeginPoints(ProwAction a, string title, string viewId)
        {
            if (_info == null) return;
            if (_page != "sheets") ShowPage("sheets");
            if (viewId != null)
            {
                SelectView(viewId, true);
                double[] r = RectOf(viewId);
                if (r != null) _canvas.ZoomTo(ProwView.Around(r, 0.05));
            }
            _mode = "points";
            _modeAction = a;
            _modeTitle = title;
            _canvas.Begin(ProwCanvas.Tool.Points, a.Clicks);
            ShowModeBar();
        }

        /// <summary>An action that asks before it runs.</summary>
        private void BeginConfirm(ProwAction a, string title)
        {
            _mode = "confirm";
            _modeAction = a;
            _modeTitle = title;
            ShowModeBar();
        }

        private static string Plain(string label)
        {
            return (label ?? "").TrimEnd('\u2026', '.', ' ');
        }

        private void ShowModeBar()
        {
            string title = "", text = "";
            bool go = false, again = false;
            ProwAction a = _modeAction;
            switch (_mode)
            {
                case "points":
                {
                    if (a == null) break;
                    int have = _canvas.Points.Count;
                    title = Plain(a.Label) + (string.IsNullOrEmpty(_modeTitle) ? "" : "  \u2014  " + _modeTitle);
                    text = (string.IsNullOrEmpty(a.Ask) ? "" : a.Ask.TrimEnd() + " ") +
                           (a.Clicks > 1 && have > 0 ? have + " of " + a.Clicks + " clicked. " : "") +
                           "A click snaps to corners and line ends; Esc gives up.";
                    again = have > 0;
                    break;
                }
                case "confirm":
                    if (a == null) break;
                    title = Plain(a.Label) + (string.IsNullOrEmpty(_modeTitle) ? "" : "  \u2014  " + _modeTitle);
                    text = a.Ask;
                    go = true;
                    break;
                case "area":
                    title = "Drag the area";
                    text = "Drag a box around what the file is to hold. The wheel zooms and the middle button moves the sheet meanwhile. Esc gives up.";
                    break;
                case "base":
                    title = "Pick the base point";
                    text = "Click the point that is to be 0,0 in the file. It snaps to corners and line ends. Esc gives up.";
                    break;
            }
            TxtClicksTitle.Text = title;
            TxtClicks.Text = text;
            BtnClicksGo.Visibility = go ? Visibility.Visible : Visibility.Collapsed;
            BtnClicksUndo.Visibility = again ? Visibility.Visible : Visibility.Collapsed;
            BarClicks.Visibility = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>A point was clicked for the action: with the last one its job goes to Revit, the points in page millimetres.</summary>
        private void PointsClicked(List<double[]> points)
        {
            ProwAction a = _modeAction;
            if (_mode != "points" || a == null || a.Job == null || _info == null || points == null) return;
            if (points.Count < a.Clicks)
            {
                ShowModeBar();
                return;
            }
            ProwJob job = Clone(a.Job);
            job.Points.Clear();
            foreach (double[] p in points) job.Points.Add(ProwBoard.ToPage(_info, p[0], p[1]));
            _mode = "";
            _modeAction = null;
            BarClicks.Visibility = Visibility.Collapsed;
            _canvas.End(true);                       // they stay on the sheet while the same points are clicked in Revit
            Start(job, a.Label);
            if (!LoudUnderWay) _canvas.ClearPoints();
        }

        private void ConfirmGo()
        {
            ProwAction a = _modeAction;
            if (_mode != "confirm" || a == null || a.Job == null) return;
            EndModes();
            Start(Clone(a.Job), a.Label);
        }

        /// <summary>Whatever the window was asking for on the sheet is given up.</summary>
        private void EndModes()
        {
            if (string.IsNullOrEmpty(_mode)) return;
            _mode = "";
            _modeAction = null;
            if (BarClicks != null) BarClicks.Visibility = Visibility.Collapsed;
            if (_canvas != null) _canvas.End(false);
        }

        private void on_clicks_go(object sender, RoutedEventArgs e)
        {
            Guard(ConfirmGo);
        }

        private void on_clicks_undo(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                if (_mode != "points") return;
                _canvas.ClearPoints();
                ShowModeBar();
            });
        }

        private void on_clicks_cancel(object sender, RoutedEventArgs e)
        {
            Guard(EndModes);
        }
    }
}
