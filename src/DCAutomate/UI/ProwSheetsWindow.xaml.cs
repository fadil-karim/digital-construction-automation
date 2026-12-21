using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge > Create Sheets: what it will do, shown before anything
    /// changes. How the sheets are numbered (Sheet Number alone, or with the
    /// parameters that hold the rest of the drawing number), named (in
    /// capitals or as the register writes them) and filled in (from a sheet
    /// already done). Then every drawing of the register: a new sheet to
    /// tick, or locked out where the model has its sheet already or its Sheet
    /// Number is taken. Then every sheet already in the model that differs
    /// from the register, each difference with a tick - the sheet's own tick
    /// takes all of them. Changing an option works the list out again; the
    /// ticks given stay.
    /// </summary>
    public partial class ProwSheetsWindow : Window
    {
        /// <summary>A sheet whose other parameters the sheets can take, as the list names it.</summary>
        public sealed class Source
        {
            public Prow.ModelSheet Sheet;
            public string Label;
            public override string ToString() { return Label ?? ""; }
        }

        /// <summary>The options set and the drawings and changes ticked, all of the plan they are of.</summary>
        public sealed class Choice
        {
            public Prow.SheetPlan Plan;
            public Prow.SheetOptions Options;
            public bool Split, Caps, Fill;
            public HashSet<string> Make = Ids(), Renumber = Ids(), Reparts = Ids(), Rename = Ids(), FillIn = Ids();

            private static HashSet<string> Ids() { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        }

        private sealed class Field
        {
            public string Kind;
            public CheckBox Box;
        }

        private sealed class SheetRow
        {
            public Prow.DrawingPlan Drawing;
            public CheckBox Box;
            public List<Field> Fields = new List<Field>();
        }

        private readonly Func<Prow.SheetOptions, Prow.SheetPlan> _planner;
        private readonly Prow.Numbering _numbering = new Prow.Numbering();
        private readonly List<Source> _sources = new List<Source>();
        private Prow.SheetPlan _plan = new Prow.SheetPlan();

        // what was ticked, by kind and drawing ("make|S-0031", "name|S-0030"): kept while the list is worked out again
        private readonly Dictionary<string, bool> _ticks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // the values of the sheet filled in from that are not passed on
        private readonly HashSet<string> _skip = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, CheckBox> _new = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        private readonly List<SheetRow> _changes = new List<SheetRow>();

        public Choice Result { get; private set; }

        /// <param name="numbering">How the model writes its drawing numbers.</param>
        /// <param name="sources">The sheets that can be filled in from, the one to start with first.</param>
        /// <param name="planner">What Create Sheets would do with these options.</param>
        public ProwSheetsWindow(string intro, Prow.Numbering numbering, List<Source> sources, bool split, bool caps, bool fill,
                                Func<Prow.SheetOptions, Prow.SheetPlan> planner)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40));
            _planner = planner;
            if (numbering != null) _numbering = numbering;
            if (sources != null) _sources = sources;
            TxtIntro.Text = intro ?? "";

            PanelSplit.Visibility = _numbering.HasParts ? Visibility.Visible : Visibility.Collapsed;
            ChkSplit.IsChecked = split && _numbering.HasParts;
            if (_numbering.HasParts)
                ChkSplit.Content = Py.Fmt("Sheet Number takes only the last part of the drawing number; Project Number and {0} take the rest",
                                          _numbering.PartsLabel);
            ChkCaps.IsChecked = caps;
            bool canFill = _sources.Count > 0;
            PanelFill.Visibility = canFill ? Visibility.Visible : Visibility.Collapsed;
            TxtNoFill.Visibility = canFill ? Visibility.Collapsed : Visibility.Visible;
            ChkFill.IsChecked = fill && canFill;
            foreach (Source s in _sources) CmbSource.Items.Add(s);
            if (canFill) CmbSource.SelectedIndex = 0;
            CmbSource.SelectionChanged += (s, e) => { _skip.Clear(); Plan(); };
            Plan();
        }

        // ------------------------------------------------------------------ the plan

        private Source Chosen { get { return CmbSource.SelectedItem as Source; } }

        private Prow.SheetOptions Options()
        {
            var o = new Prow.SheetOptions { Split = ChkSplit.IsChecked == true, Caps = ChkCaps.IsChecked == true };
            if (ChkFill.IsChecked == true && Chosen != null)
            {
                o.FillFrom = Chosen.Sheet;
                o.Skip = new HashSet<string>(_skip, StringComparer.Ordinal);
            }
            return o;
        }

        /// <summary>Work out the list again with the options as they are set; the ticks given stay.</summary>
        private void Plan()
        {
            if (_planner == null) return;
            Remember();
            _plan = _planner(Options()) ?? new Prow.SheetPlan();
            CmbSource.IsEnabled = ChkFill.IsChecked == true;
            Examples();
            Values();
            NewSheets();
            Changes();
            UpdateCount();
        }

        /// <summary>The ticks as they are, so the list worked out again keeps them.</summary>
        private void Remember()
        {
            foreach (KeyValuePair<string, CheckBox> kv in _new) _ticks["make|" + kv.Key] = kv.Value.IsChecked == true;
            foreach (SheetRow r in _changes)
                foreach (Field f in r.Fields)
                    if (f.Box != null) _ticks[f.Kind + "|" + r.Drawing.Entry.Id] = f.Box.IsChecked == true;
        }

        private bool Ticked(string kind, string id)
        {
            bool on;
            return !_ticks.TryGetValue(kind + "|" + id, out on) || on;
        }

        /// <summary>What the options do, shown with the register's first drawing.</summary>
        private void Examples()
        {
            Prow.DrawingPlan first = _plan.Drawings.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.Entry.Number));
            if (_numbering.HasParts && first != null)
            {
                Prow.NumberParts sp = Prow.SplitNumber(first.Entry.Number, _numbering.ProjectNumber, _numbering.Parts.Count);
                if (ChkSplit.IsChecked != true)
                    TxtSplit.Text = Py.Fmt("Off: Sheet Number takes all of {0} and {1} are left as they are.",
                                           first.Entry.Number.Trim(), _numbering.PartsLabel);
                else if (sp != null)
                    TxtSplit.Text = Py.Fmt("{0}: Sheet Number {1}, {2} {3}; the title block writes Project Number ({4}) before them.",
                                           first.Entry.Number.Trim(), sp.Sheet, _numbering.PartsLabel, string.Join(", ", sp.Parts),
                                           _numbering.ProjectNumber.Length > 0 ? _numbering.ProjectNumber : "empty");
                else
                    TxtSplit.Text = Py.Fmt("{0} does not split into Project Number, {1} and Sheet Number.",
                                           first.Entry.Number.Trim(), _numbering.PartsLabel);
                if (_plan.OtherProjects.Count > 0)
                    TxtSplit.Text += Py.Fmt(" The register's numbers start with {0}, not this model's Project Number.",
                                            string.Join(", ", _plan.OtherProjects));
            }
            Prow.DrawingPlan named = _plan.Drawings.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.Entry.Title));
            TxtCaps.Text = named == null ? ""
                : ChkCaps.IsChecked == true ? Py.Fmt("\"{0}\" is named {1}.", named.Entry.Title.Trim(), named.Name)
                : Py.Fmt("Off: names as the register writes them, \"{0}\".", named.Entry.Title.Trim());
        }

        /// <summary>The values the chosen sheet passes on, each with a tick.</summary>
        private void Values()
        {
            PanelValues.Children.Clear();
            if (Chosen == null) return;
            bool on = ChkFill.IsChecked == true;
            foreach (KeyValuePair<string, string> kv in Prow.FillValues(Chosen.Sheet, _numbering))
            {
                string name = kv.Key;
                var box = new CheckBox
                {
                    Content = new TextBlock { Text = Py.Fmt("{0}: {1}", name, kv.Value), Foreground = on ? Brushes.Black : Brushes.Gray },
                    IsChecked = !_skip.Contains(name),
                    IsEnabled = on,
                    Margin = new Thickness(0, 2, 18, 2),
                };
                box.Click += (s, e) =>
                {
                    if (((CheckBox)s).IsChecked == true) _skip.Remove(name); else _skip.Add(name);
                    Plan();
                };
                PanelValues.Children.Add(box);
            }
        }

        // ------------------------------------------------------------------ rows

        /// <summary>A row's columns, each as wide as the widest of its group in the list.</summary>
        private static Grid Row(string[] groups)
        {
            var g = new Grid();
            foreach (string group in groups)
            {
                var col = new ColumnDefinition { Width = GridLength.Auto };
                if (group != null) col.SharedSizeGroup = group;
                g.ColumnDefinitions.Add(col);
            }
            return g;
        }

        private static void Cell(Grid row, int column, string text, Brush colour, FontWeight weight)
        {
            var t = new TextBlock { Text = text ?? "", Foreground = colour, FontWeight = weight, Margin = new Thickness(0, 0, 18, 0) };
            Grid.SetColumn(t, column);
            row.Children.Add(t);
        }

        /// <summary>Every drawing of the register: a new sheet to tick, or locked out and why.</summary>
        private void NewSheets()
        {
            ListNew.Children.Clear();
            _new.Clear();
            foreach (Prow.DrawingPlan d in _plan.Drawings)
            {
                string why = d.Sheet != null ? "already in the model: " + d.Sheet.Label : d.Locked;
                bool open = why == null;
                var row = Row(new[] { "Id", "Number", "Name", null });
                Brush ink = open ? Brushes.Black : Brushes.Gray;
                Cell(row, 0, d.Entry.Id, ink, FontWeights.SemiBold);
                Cell(row, 1, d.DrawingNumber, ink, FontWeights.Normal);
                Cell(row, 2, d.Name, ink, FontWeights.Normal);
                string hint = open ? (d.Entry.HasData ? "" : "no markups yet") : why;
                if (open && _plan.Split && d.Number != null) hint = Py.Fmt("Sheet Number {0}", d.Number) + (hint.Length > 0 ? "; " + hint : "");
                if (!string.IsNullOrEmpty(hint)) Cell(row, 3, hint, open ? Brushes.Gray : Brushes.DimGray, FontWeights.Normal);
                var box = new CheckBox
                {
                    Content = row, IsEnabled = open, IsChecked = open && Ticked("make", d.Entry.Id), Margin = new Thickness(0, 2, 0, 2),
                };
                box.Click += (s, e) => UpdateCount();
                if (open) _new[d.Entry.Id] = box;
                ListNew.Children.Add(box);
            }
            BoxNew.Visibility = _plan.Drawings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Each sheet in the model that differs from the register: what differs, as it is and as it will be.</summary>
        private void Changes()
        {
            ListChange.Children.Clear();
            _changes.Clear();
            foreach (Prow.DrawingPlan d in _plan.Updates)
            {
                var r = new SheetRow { Drawing = d };
                var head = Row(new[] { "SheetId", null });
                Cell(head, 0, d.Entry.Id, Brushes.Black, FontWeights.SemiBold);
                Cell(head, 1, d.Sheet.Label, Brushes.Black, FontWeights.Normal);
                r.Box = new CheckBox { Content = head, Margin = new Thickness(0, 10, 0, 2) };
                r.Box.Click += (s, e) => SheetClicked(r);
                ListChange.Children.Add(r.Box);
                if (d.Renumber)
                {
                    if (d.RenumberBlocked == null) Add(r, "number", "Sheet Number", d.Sheet.Number.Trim(), d.Number);
                    else Blocked("Sheet Number", d.Sheet.Number.Trim(), d.Number, "cannot be given: " + d.RenumberBlocked);
                }
                if (d.Reparts)
                    Add(r, "parts", _numbering.PartsLabel, Prow.PartsText(d.Sheet.Parts), Prow.PartsText(d.Parts));
                if (d.Rename) Add(r, "name", "Name", d.Sheet.Name.Trim(), d.Name);
                if (d.Fill.Count > 0)
                {
                    Dictionary<string, string> give = _plan.Fill.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                    Add(r, "fill", "Fill in", "not filled in",
                        string.Join(", ", d.Fill.Select(k => Py.Fmt("{0} {1}", k, Py.Get(give, k, "")))));
                }
                _changes.Add(r);
                Show(r);
            }
            BoxChange.Visibility = _changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>One difference: as the sheet has it, then as it will be, with a tick.</summary>
        private void Add(SheetRow r, string kind, string what, string now, string becomes)
        {
            var row = Row(new[] { "Field", "Now", "Arrow", null });
            Cell(row, 0, what, Brushes.Gray, FontWeights.Normal);
            Cell(row, 1, now, Brushes.DimGray, FontWeights.Normal);
            Cell(row, 2, "\u2192", Brushes.Gray, FontWeights.Normal);
            var to = new TextBlock { Text = becomes ?? "", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
            Grid.SetColumn(to, 3);
            row.Children.Add(to);
            var box = new CheckBox { Content = row, IsChecked = Ticked(kind, r.Drawing.Entry.Id), Margin = new Thickness(22, 2, 0, 2) };
            box.Click += (s, e) => { Show(r); UpdateCount(); };
            r.Fields.Add(new Field { Kind = kind, Box = box });
            ListChange.Children.Add(box);
        }

        /// <summary>A difference that cannot be put right here: shown, without a tick.</summary>
        private void Blocked(string what, string now, string becomes, string why)
        {
            var row = Row(new[] { "Field", "Now", "Arrow", null });
            Cell(row, 0, what, Brushes.Gray, FontWeights.Normal);
            Cell(row, 1, now, Brushes.Gray, FontWeights.Normal);
            Cell(row, 2, "\u2192", Brushes.Gray, FontWeights.Normal);
            Cell(row, 3, becomes + "  " + why, Brushes.Gray, FontWeights.Normal);
            row.Margin = new Thickness(40, 2, 0, 2);       // in line with the ticked rows' text
            ListChange.Children.Add(row);
        }

        // ------------------------------------------------------------------ ticks

        /// <summary>A sheet's own tick: all of its changes, or none when all were ticked.</summary>
        private void SheetClicked(SheetRow r)
        {
            bool all = r.Fields.All(f => f.Box.IsChecked == true);
            foreach (Field f in r.Fields) f.Box.IsChecked = !all;
            Show(r);
            UpdateCount();
        }

        /// <summary>A sheet's tick shows its changes: all ticked, none, or some.</summary>
        private static void Show(SheetRow r)
        {
            int on = r.Fields.Count(f => f.Box.IsChecked == true);
            r.Box.IsEnabled = r.Fields.Count > 0;
            r.Box.IsChecked = r.Fields.Count > 0 && on == r.Fields.Count ? true : on == 0 ? (bool?)false : null;
        }

        private static string Plural(int n, string one, string many) { return Py.Fmt("{0} {1}", n, n == 1 ? one : many); }

        private void UpdateCount()
        {
            if (TxtCount == null) return;
            var parts = new List<string>();
            if (_new.Count > 0)
                parts.Add(Py.Fmt("{0} of {1} ticked", _new.Values.Count(b => b.IsChecked == true), Plural(_new.Count, "new sheet", "new sheets")));
            int fields = _changes.Sum(r => r.Fields.Count);
            if (fields > 0)
                parts.Add(Py.Fmt("{0} of {1} to sheets in the model ticked",
                                 _changes.Sum(r => r.Fields.Count(f => f.Box.IsChecked == true)), Plural(fields, "change", "changes")));
            int have = _plan.Drawings.Count(d => d.Sheet != null), locked = _plan.Drawings.Count(d => d.Sheet == null && d.Locked != null);
            if (have > 0) parts.Add(Py.Fmt("{0} already in the model", Plural(have, "drawing", "drawings")));
            if (locked > 0) parts.Add(Py.Fmt("{0} locked out", Plural(locked, "new sheet", "new sheets")));
            if (_plan.InLine > 0) parts.Add(Py.Fmt("{0} as the register has {1}", Plural(_plan.InLine, "sheet", "sheets"), _plan.InLine == 1 ? "it" : "them"));
            TxtCount.Text = parts.Count > 0 ? string.Join("; ", parts) + "." : "Nothing to do with these options.";
        }

        private void SetNew(bool on)
        {
            foreach (CheckBox b in _new.Values) b.IsChecked = on;
            UpdateCount();
        }

        private void SetChanges(bool on)
        {
            foreach (SheetRow r in _changes)
            {
                foreach (Field f in r.Fields) f.Box.IsChecked = on;
                Show(r);
            }
            UpdateCount();
        }

        private void on_option(object sender, RoutedEventArgs e) { Plan(); }

        private void on_new_all(object sender, RoutedEventArgs e) { SetNew(true); }

        private void on_new_none(object sender, RoutedEventArgs e) { SetNew(false); }

        private void on_change_all(object sender, RoutedEventArgs e) { SetChanges(true); }

        private void on_change_none(object sender, RoutedEventArgs e) { SetChanges(false); }

        private void on_go(object sender, RoutedEventArgs e)
        {
            var choice = new Choice
            {
                Plan = _plan, Options = Options(),
                Split = ChkSplit.IsChecked == true, Caps = ChkCaps.IsChecked == true, Fill = ChkFill.IsChecked == true,
            };
            foreach (KeyValuePair<string, CheckBox> kv in _new)
                if (kv.Value.IsChecked == true) choice.Make.Add(kv.Key);
            foreach (SheetRow r in _changes)
                foreach (Field f in r.Fields.Where(x => x.Box.IsChecked == true))
                {
                    string id = r.Drawing.Entry.Id;
                    switch (f.Kind)
                    {
                        case "number": choice.Renumber.Add(id); break;
                        case "parts": choice.Reparts.Add(id); break;
                        case "name": choice.Rename.Add(id); break;
                        case "fill": choice.FillIn.Add(id); break;
                    }
                }
            if (choice.Make.Count + choice.Renumber.Count + choice.Reparts.Count + choice.Rename.Count + choice.FillIn.Count == 0)
            {
                if (TxtCount != null) TxtCount.Text = "Tick at least one new sheet or change.";
                return;
            }
            Result = choice;
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs e)
        {
            Result = null;
            Close();
        }
    }
}
