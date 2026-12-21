using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DCAutomate.Core;
using DCAutomate.Framework;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge > Create Sheets: what it will do, shown before anything
    /// changes. The new sheets, each with a tick; and every sheet already in
    /// the model that the register numbers or names otherwise, its number and
    /// name as they are and as they will be, with a tick for the number and
    /// one for the name - the sheet's own tick takes both.
    /// </summary>
    public partial class ProwSheetsWindow : Window
    {
        /// <summary>A drawing the model has no sheet for.</summary>
        public sealed class NewSheet
        {
            public string Key, Number, Name, Hint;
            public bool Checked = true;
            internal CheckBox Box;
        }

        /// <summary>
        /// A sheet in the model that the register numbers or names otherwise.
        /// NumberNew or NameNew is null where the sheet already has the
        /// register's.
        /// </summary>
        public sealed class Change
        {
            public string Key, Label;
            public string NumberNow, NumberNew, NameNow, NameNew;
            public bool Renumber = true, Rename = true;
            internal CheckBox Box, NumberBox, NameBox;
        }

        public sealed class Choice
        {
            public HashSet<string> Make = new HashSet<string>();
            public HashSet<string> Renumber = new HashSet<string>();
            public HashSet<string> Rename = new HashSet<string>();
        }

        private readonly List<NewSheet> _new = new List<NewSheet>();
        private readonly List<Change> _changes = new List<Change>();

        public Choice Result { get; private set; }

        public ProwSheetsWindow(string intro, List<NewSheet> newSheets, List<Change> changes)
        {
            InitializeComponent();
            Wpf.Setup(this);
            if (newSheets != null) _new = newSheets;
            if (changes != null) _changes = changes.Where(c => c.NumberNew != null || c.NameNew != null).ToList();
            TxtIntro.Text = intro ?? "";
            BoxNew.Visibility = _new.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            BoxChange.Visibility = _changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (NewSheet n in _new)
            {
                var row = Row(new[] { "NewNumber", "NewName", null });
                Cell(row, 0, n.Number, Brushes.Black, FontWeights.Normal);
                Cell(row, 1, n.Name, Brushes.Black, FontWeights.Normal);
                if (!string.IsNullOrEmpty(n.Hint)) Cell(row, 2, n.Hint, Brushes.Gray, FontWeights.Normal);
                NewSheet sheet = n;
                n.Box = new CheckBox { Content = row, IsChecked = n.Checked, Margin = new Thickness(0, 2, 0, 2) };
                n.Box.Click += (s, e) => { sheet.Checked = sheet.Box.IsChecked == true; UpdateCount(); };
                ListNew.Children.Add(n.Box);
            }

            foreach (Change c in _changes)
            {
                Change change = c;
                if (c.NumberNew == null) c.Renumber = false;
                if (c.NameNew == null) c.Rename = false;
                c.Box = new CheckBox
                {
                    Content = new TextBlock { Text = c.Label ?? "", FontWeight = FontWeights.SemiBold },
                    Margin = new Thickness(0, 10, 0, 2),
                };
                c.Box.Click += (s, e) => SheetClicked(change);
                ListChange.Children.Add(c.Box);
                c.NumberBox = Field(c, "Number", c.NumberNow, c.NumberNew);
                c.NameBox = Field(c, "Name", c.NameNow, c.NameNew);
                Show(c);
            }
            UpdateCount();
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

        /// <summary>
        /// A number or a name: as the model has it, then as the register has
        /// it, with a tick - or, where the two agree, as it is with no tick.
        /// </summary>
        private CheckBox Field(Change c, string what, string now, string becomes)
        {
            var row = Row(new[] { "Field", "Now", "Arrow", "New" });
            Cell(row, 0, what, Brushes.Gray, FontWeights.Normal);
            Cell(row, 1, now, becomes != null ? Brushes.DimGray : Brushes.Gray, FontWeights.Normal);
            if (becomes == null)
            {
                Cell(row, 3, "as the register has it", Brushes.Gray, FontWeights.Normal);
                row.Margin = new Thickness(40, 2, 0, 2);       // in line with the ticked rows' text
                ListChange.Children.Add(row);
                return null;
            }
            Cell(row, 2, "\u2192", Brushes.Gray, FontWeights.Normal);
            Cell(row, 3, becomes, Brushes.Black, FontWeights.SemiBold);
            var box = new CheckBox { Content = row, Margin = new Thickness(22, 2, 0, 2) };
            box.Click += (s, e) => FieldClicked(c);
            ListChange.Children.Add(box);
            return box;
        }

        // ------------------------------------------------------------------ ticks

        /// <summary>A sheet's own tick: both of its changes, or neither when both were ticked.</summary>
        private void SheetClicked(Change c)
        {
            bool all = (c.NumberBox == null || c.Renumber) && (c.NameBox == null || c.Rename);
            if (c.NumberBox != null) c.Renumber = !all;
            if (c.NameBox != null) c.Rename = !all;
            Show(c);
            UpdateCount();
        }

        private void FieldClicked(Change c)
        {
            if (c.NumberBox != null) c.Renumber = c.NumberBox.IsChecked == true;
            if (c.NameBox != null) c.Rename = c.NameBox.IsChecked == true;
            Show(c);
            UpdateCount();
        }

        /// <summary>A sheet's tick shows its changes: all ticked, none, or some.</summary>
        private static void Show(Change c)
        {
            if (c.NumberBox != null) c.NumberBox.IsChecked = c.Renumber;
            if (c.NameBox != null) c.NameBox.IsChecked = c.Rename;
            int of = (c.NumberBox != null ? 1 : 0) + (c.NameBox != null ? 1 : 0);
            int on = (c.NumberBox != null && c.Renumber ? 1 : 0) + (c.NameBox != null && c.Rename ? 1 : 0);
            if (c.Box != null) c.Box.IsChecked = on == of ? true : on == 0 ? (bool?)false : null;
        }

        private static string Plural(int n, string one, string many) { return Py.Fmt("{0} {1}", n, n == 1 ? one : many); }

        private int ChangesOf() { return _changes.Sum(c => (c.NumberBox != null ? 1 : 0) + (c.NameBox != null ? 1 : 0)); }

        private int ChangesTicked()
        {
            return _changes.Sum(c => (c.NumberBox != null && c.Renumber ? 1 : 0) + (c.NameBox != null && c.Rename ? 1 : 0));
        }

        private void UpdateCount()
        {
            if (TxtCount == null) return;
            var parts = new List<string>();
            if (_new.Count > 0)
                parts.Add(Py.Fmt("{0} of {1} ticked", _new.Count(n => n.Checked), Plural(_new.Count, "new sheet", "new sheets")));
            if (_changes.Count > 0)
                parts.Add(Py.Fmt("{0} of {1} to sheets in the model ticked", ChangesTicked(), Plural(ChangesOf(), "change", "changes")));
            TxtCount.Text = string.Join("; ", parts) + ".";
        }

        private void SetNew(bool on)
        {
            foreach (NewSheet n in _new)
            {
                n.Checked = on;
                if (n.Box != null) n.Box.IsChecked = on;
            }
            UpdateCount();
        }

        private void SetChanges(bool on)
        {
            foreach (Change c in _changes)
            {
                if (c.NumberBox != null) c.Renumber = on;
                if (c.NameBox != null) c.Rename = on;
                Show(c);
            }
            UpdateCount();
        }

        private void on_new_all(object sender, RoutedEventArgs e) { SetNew(true); }

        private void on_new_none(object sender, RoutedEventArgs e) { SetNew(false); }

        private void on_change_all(object sender, RoutedEventArgs e) { SetChanges(true); }

        private void on_change_none(object sender, RoutedEventArgs e) { SetChanges(false); }

        private void on_go(object sender, RoutedEventArgs e)
        {
            var choice = new Choice
            {
                Make = new HashSet<string>(_new.Where(n => n.Checked).Select(n => n.Key)),
                Renumber = new HashSet<string>(_changes.Where(c => c.NumberBox != null && c.Renumber).Select(c => c.Key)),
                Rename = new HashSet<string>(_changes.Where(c => c.NameBox != null && c.Rename).Select(c => c.Key)),
            };
            if (choice.Make.Count + choice.Renumber.Count + choice.Rename.Count == 0)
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
