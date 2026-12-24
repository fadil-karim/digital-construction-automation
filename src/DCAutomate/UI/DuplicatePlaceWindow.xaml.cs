using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// The dialog of View > Duplicate and Place (DCAutomate's own): whether
    /// to duplicate with detailing, whether each duplicate keeps a section
    /// mark of its own, the sheets to place on - one duplicate is made for
    /// every sheet ticked, and the foot says how many that comes to - and a
    /// table with a row for each duplicate, in which its name, its title on
    /// the sheet, its type and its view template are chosen.
    ///
    /// The dialog knows nothing of Revit: it is given the views, sheets and
    /// names as plain words (ViewPlace, in Core) and hands back the rows.
    /// So it also opens on a made-up model (<see cref="Preview"/>), which
    /// is how the build server pictures it
    /// (tests/DCAutomate.UiSmoke/dialogs.txt).
    /// </summary>
    public partial class DuplicatePlaceWindow : Window
    {
        /// <summary>What was chosen; null when the dialog was cancelled.</summary>
        public sealed class Choice
        {
            public bool Detailing;
            public bool Marker;
            public List<ViewPlace.Row> Rows = new List<ViewPlace.Row>();
        }

        /// <summary>A sheet in the list, with its tick.</summary>
        public sealed class SheetTick : INotifyPropertyChanged
        {
            private bool _on;

            public ViewPlace.Sheet Sheet { get; set; }
            public string Label { get { return Sheet.Label; } }

            /// <summary>What stands under the label in grey: that a view to be duplicated is on this sheet.</summary>
            public string Note { get; set; }

            public Visibility NoteShown
            {
                get { return string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible; }
            }

            public bool On
            {
                get { return _on; }
                set
                {
                    if (_on == value) return;
                    _on = value;
                    PropertyChangedEventHandler h = PropertyChanged;
                    if (h != null) h(this, new PropertyChangedEventArgs("On"));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        /// <summary>A row of the table: one duplicate, as the grid's cells read and write it.</summary>
        public sealed class Line : INotifyPropertyChanged
        {
            public Line(ViewPlace.Row row) { Row = row; }

            public ViewPlace.Row Row { get; private set; }
            /// <summary>The sheet's number: the list beside the table has its name, and so has the cell's tooltip.</summary>
            public string Sheet { get { return Row.On.Number; } }
            public string SheetLabel { get { return Row.On.Label; } }
            public string Of { get { return Row.Of.Name; } }
            public List<string> Types { get { return Row.Of.Types; } }
            public List<string> Templates { get { return Row.Of.TemplateChoices; } }

            public string Name
            {
                get { return Row.Name; }
                set { Row.Name = value ?? ""; Changed("Name"); }
            }

            public string Title
            {
                get { return Row.Title; }
                set { Row.Title = value ?? ""; Changed("Title"); }
            }

            public string Type
            {
                get { return Row.Type; }
                // a list that is being filled again asks for no choice for a moment: the row keeps the one it has
                set { if (value != null) { Row.Type = value; Changed("Type"); } }
            }

            public string Template
            {
                get { return Row.Template; }
                set { if (value != null) { Row.Template = value; Changed("Template"); } }
            }

            private void Changed(string what)
            {
                PropertyChangedEventHandler h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(what));
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private readonly ViewPlace.Plan _plan;
        private readonly List<SheetTick> _sheets = new List<SheetTick>();
        private readonly ObservableCollection<Line> _lines = new ObservableCollection<Line>();
        private readonly Dictionary<ViewPlace.Row, Line> _lineOf = new Dictionary<ViewPlace.Row, Line>();

        /// <summary>The choice made; null when the dialog was cancelled.</summary>
        public Choice Result { get; private set; }

        /// <param name="sources">The views to duplicate.</param>
        /// <param name="sheets">The sheets a duplicate may go on, in the order to list them.</param>
        /// <param name="viewNames">The names of the views the model has.</param>
        /// <param name="detailing">The tick "Duplicate with detailing" as it starts.</param>
        /// <param name="marker">The tick "New section marker for each duplicate" as it starts.</param>
        /// <param name="sections">Whether the views are all sections: the type column is headed for them.</param>
        /// <param name="live">False when no Revit is behind the dialog (a picture of it).</param>
        public DuplicatePlaceWindow(IList<ViewPlace.Source> sources, IList<ViewPlace.Sheet> sheets, IEnumerable<string> viewNames,
                                    bool detailing, bool marker, bool sections = true, bool live = true)
        {
            InitializeComponent();
            Wpf.Setup(this, setOwner: live);
            // on a small screen the dialog is no larger than the screen
            try
            {
                Width = Math.Min(Width, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 40));
                Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40));
            }
            catch (Exception) { }
            Result = null;
            _plan = new ViewPlace.Plan(sources, viewNames);

            IList<ViewPlace.Source> views = _plan.Sources;
            if (views.Count == 1)
            {
                ViewPlace.Source s = views[0];
                TxtWhat.Text = Py.Fmt("{0}  ({1}){2}", s.Name, s.Type,
                                      string.IsNullOrEmpty(s.OnSheet) ? "  -  on no sheet yet" : "  -  on sheet " + s.OnSheet);
            }
            else
            {
                TxtWhat.Text = Py.Fmt("{0} views: {1}", views.Count, string.Join(", ", views.Select(v => v.Name)));
            }
            ColOf.Visibility = views.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            ColType.Header = sections ? "Section type" : "View type";
            GrpRows.Header = views.Count > 1
                ? "The duplicates: one of each view for each sheet ticked"
                : "The duplicates: one for each sheet ticked";
            ChkDetailing.IsChecked = detailing;
            ChkMarker.IsChecked = marker;

            foreach (ViewPlace.Sheet sheet in sheets ?? new List<ViewPlace.Sheet>())
            {
                string label = sheet.Label;
                var tick = new SheetTick
                {
                    Sheet = sheet,
                    Note = ViewPlace.OnThisSheet(views.Where(v => v.OnSheet == label).Select(v => v.Name)),
                };
                tick.PropertyChanged += (s, e) => Refresh();
                _sheets.Add(tick);
            }
            ListSheets.ItemsSource = _sheets;
            GridRows.ItemsSource = _lines;
            Refresh();
        }

        /// <summary>
        /// The dialog on a made-up model, without Revit, for a picture of it:
        /// "one" section selected, or "two" (ViewPlace.PreviewStages).
        /// </summary>
        public static DuplicatePlaceWindow Preview(string stage)
        {
            List<ViewPlace.Source> sources;
            List<ViewPlace.Sheet> sheets;
            List<string> names;
            ViewPlace.Preview(stage, out sources, out sheets, out names);
            return new DuplicatePlaceWindow(sources, sheets, names, true, false, true, false);
        }

        /// <summary>
        /// Take one step, as somebody at the dialog would - for the pictures:
        /// "tick:S-0031", "untick:S-0031", "detailing:on", "marker:off",
        /// "find:S-003", "name:2=SECTION A-A (RC)", "title:2=...",
        /// "type:2=3" and "template:2=4" (row, then the choice counted from
        /// 1), "open:type:2" and "open:template:2" (the list of a row,
        /// dropped down). A step that names nothing the dialog has does
        /// nothing (ViewPlace.Step; DialogShotsTests holds the list of
        /// pictures to that).
        /// </summary>
        public void Go(string step)
        {
            string what, arg;
            if (!ViewPlace.Step(step, out what, out arg)) return;
            switch (what)
            {
                case "tick":
                case "untick":
                    foreach (SheetTick t in _sheets)
                        if (t.Sheet.Number == arg) t.On = what == "tick";
                    break;
                case "detailing":
                    ChkDetailing.IsChecked = arg == "on";
                    break;
                case "marker":
                    ChkMarker.IsChecked = arg == "on";
                    break;
                case "find":
                    TxtFind.Text = arg;
                    break;
                case "name":
                case "title":
                case "type":
                case "template":
                {
                    int row;
                    string value;
                    if (!ViewPlace.RowStep(arg, out row, out value) || row > _lines.Count) break;
                    Line line = _lines[row - 1];
                    int n;
                    if (what == "name") line.Name = value;
                    else if (what == "title") line.Title = value;
                    else if (int.TryParse(value, out n) && n >= 1)
                    {
                        if (what == "type" && n <= line.Types.Count) line.Type = line.Types[n - 1];
                        if (what == "template" && n <= line.Templates.Count) line.Template = line.Templates[n - 1];
                    }
                    break;
                }
                case "open":
                {
                    string[] parts = arg.Split(':');
                    int row;
                    if (parts.Length != 2 || !int.TryParse(parts[1], out row) || row < 1 || row > _lines.Count) break;
                    GridRows.UpdateLayout();
                    GridRows.ScrollIntoView(_lines[row - 1]);
                    GridRows.UpdateLayout();
                    var container = GridRows.ItemContainerGenerator.ContainerFromIndex(row - 1) as DependencyObject;
                    ComboBox list = Below(container).OfType<ComboBox>().FirstOrDefault(c => (c.Tag as string) == parts[0]);
                    if (list != null) list.IsDropDownOpen = true;
                    break;
                }
            }
        }

        private static IEnumerable<DependencyObject> Below(DependencyObject root)
        {
            if (root == null) yield break;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (DependencyObject deeper in Below(child)) yield return deeper;
            }
        }

        // ------------------------------------------------------------------ the rows follow the ticks

        private void Refresh()
        {
            List<ViewPlace.Sheet> ticked = _sheets.Where(s => s.On).Select(s => s.Sheet).ToList();
            List<ViewPlace.Row> rows = _plan.Rows(ticked);
            // the lines that stay are kept as they are: a cell being typed in keeps its caret
            for (int i = 0; i < rows.Count; i++)
            {
                Line line;
                if (!_lineOf.TryGetValue(rows[i], out line))
                {
                    line = new Line(rows[i]);
                    line.PropertyChanged += (s, e) => { if (e.PropertyName == "Name") Check(); };
                    _lineOf[rows[i]] = line;
                }
                if (i < _lines.Count && ReferenceEquals(_lines[i], line)) continue;
                int at = _lines.IndexOf(line);
                if (at >= 0) _lines.Move(at, i);
                else _lines.Insert(i, line);
            }
            while (_lines.Count > rows.Count) _lines.RemoveAt(_lines.Count - 1);

            TxtCount.Text = _plan.CountLine(ticked.Count);
            TxtTicked.Text = Py.Fmt("{0} of {1} ticked", ticked.Count, ViewPlace.Count(_sheets.Count, "sheet"));
            Check();
        }

        private void Check()
        {
            List<string> problems = _plan.Problems(_lines.Select(l => l.Row).ToList());
            TxtProblem.Text = problems.Count == 0
                ? ""
                : problems[0] + (problems.Count > 1 ? Py.Fmt("  (and {0} more)", problems.Count - 1) : "");
            TxtProblem.Visibility = problems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            BtnOk.IsEnabled = _lines.Count > 0 && problems.Count == 0;
        }

        // ------------------------------------------------------------------ handlers

        private void on_find(object sender, TextChangedEventArgs e)
        {
            string[] words = (TxtFind.Text ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            ICollectionView view = CollectionViewSource.GetDefaultView(_sheets);
            if (view == null) return;
            if (words.Length == 0) view.Filter = null;
            else view.Filter = o => Shown((SheetTick)o, words);
        }

        private static bool Shown(SheetTick tick, string[] words)
        {
            string label = tick.Label.ToLowerInvariant();
            return words.All(w => label.Contains(w));
        }

        /// <summary>
        /// The wheel over a closed list scrolls the table: it does not
        /// change the type or template of the row it happens to be over.
        /// </summary>
        private void on_choice_wheel(object sender, MouseWheelEventArgs e)
        {
            var list = sender as ComboBox;
            if (list == null || list.IsDropDownOpen) return;
            e.Handled = true;
            var parent = VisualTreeHelper.GetParent(list) as UIElement;
            if (parent == null) return;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = list,
            });
        }

        private void on_all(object sender, RoutedEventArgs e)
        {
            string[] words = (TxtFind.Text ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (SheetTick t in _sheets)
                if (Shown(t, words)) t.On = true;
        }

        private void on_none(object sender, RoutedEventArgs e)
        {
            foreach (SheetTick t in _sheets) t.On = false;
        }

        private void on_ok(object sender, RoutedEventArgs e)
        {
            List<ViewPlace.Row> rows = _lines.Select(l => l.Row).ToList();
            if (rows.Count == 0 || _plan.Problems(rows).Count > 0) return;
            Result = new Choice
            {
                Detailing = ChkDetailing.IsChecked == true,
                Marker = ChkMarker.IsChecked == true,
                Rows = rows,
            };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs e)
        {
            Result = null;
            Close();
        }
    }
}
