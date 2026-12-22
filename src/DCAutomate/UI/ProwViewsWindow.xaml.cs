using System;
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
    /// PRoW Bridge > Drafting Views, Copy Markups and Place Views: the PRoW
    /// sheets with their views in a tree to tick (a sheet ticks or unticks
    /// all of its views), the markup options with the types the markups take,
    /// and what is particular to each button - drawing and placing the
    /// drafting views, replacing what was copied into the active view
    /// before, or putting the views and notes on the sheets. A view that
    /// cannot be ticked shows why.
    /// </summary>
    public partial class ProwViewsWindow : Window
    {
        public enum Mode { Draft, Copy, Place }

        /// <summary>A sheet with its views, or one view (or a sheet's notes outside its views).</summary>
        public sealed class Node
        {
            public string Key, Text, Hint;
            public bool Checked;
            /// <summary>Why it cannot be ticked; null where it can.</summary>
            public string Locked;
            public List<Node> Children = new List<Node>();
            internal CheckBox Box;
            internal TreeViewItem Item;
        }

        public sealed class Choice
        {
            public HashSet<string> Keys = new HashSet<string>();
            public bool Titles = true, Sketch, Snapshots, Draw = true, Place, Replace = true;
            /// <summary>
            /// The markups go into a drafting view, which gets every line AK
            /// shows: the two kinds are not asked about. Always so for
            /// Drafting Views; for Copy Markups where the active view is one.
            /// </summary>
            public bool Drafting;
            /// <summary>The types the markups take, by name: "" for PRoW's own.</summary>
            public string TextType = "", HatchType = "", MaskType = "", SolidType = "";
        }

        private readonly List<Node> _tree = new List<Node>();
        private readonly string _unit = "views";
        private readonly bool _whole;

        public Choice Result { get; private set; }

        /// <param name="mode">Drafting Views (draw and place), Copy Markups (into the active view) or Place Views (onto the sheets).</param>
        /// <param name="where">Copy Markups: where the markups will go, in words.</param>
        /// <param name="textTypes">The model's text types, by name.</param>
        /// <param name="regionTypes">The model's filled region types, by name.</param>
        public ProwViewsWindow(Mode mode, string title, string intro, string action, string where,
                               List<Node> tree, Choice init, List<string> textTypes, List<string> regionTypes)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40));
            init = init ?? new Choice();
            if (tree != null) _tree = tree;
            _unit = mode == Mode.Draft ? "views" : "views and sheet notes";
            Title = title;
            TxtTitle.Text = title;
            TxtIntro.Text = intro ?? "";
            BtnGo.Content = action;
            BoxDraft.Visibility = mode == Mode.Draft ? Visibility.Visible : Visibility.Collapsed;
            BoxCopy.Visibility = mode == Mode.Copy ? Visibility.Visible : Visibility.Collapsed;
            BoxPlace.Visibility = mode == Mode.Place ? Visibility.Visible : Visibility.Collapsed;
            PanelWhat.Visibility = mode == Mode.Place ? Visibility.Collapsed : Visibility.Visible;
            // a drafting view draws the sketches and the snapshots whatever was ticked: the two ticks are for a view of the model
            _whole = mode == Mode.Draft || (mode == Mode.Copy && init.Drafting);
            PanelKinds.Visibility = _whole ? Visibility.Collapsed : Visibility.Visible;
            TxtWhole.Visibility = _whole ? Visibility.Visible : Visibility.Collapsed;
            TxtWhere.Text = where ?? "";
            ChkTitles.IsChecked = init.Titles;
            ChkSketch.IsChecked = init.Sketch;
            ChkSnapshots.IsChecked = init.Snapshots;
            ChkDraw.IsChecked = init.Draw;
            ChkPlace.IsChecked = init.Place;
            ChkReplace.IsChecked = init.Replace;
            Types(CmbText, "PRoW's own: one text type per markup text size", textTypes, init.TextType);
            Types(CmbHatch, "The model's default filled region type", regionTypes, init.HatchType);
            Types(CmbMask, "PRoW Mask: white, masking", regionTypes, init.MaskType);
            Types(CmbFill, "Solid black", regionTypes, init.SolidType);
            foreach (Node s in _tree)
            {
                if (s.Children.Count > 0 && s.Children.All(c => c.Locked != null) && s.Locked == null) s.Locked = "";
                s.Item = new TreeViewItem { Header = Header(s, null), IsExpanded = s.Children.Any(c => c.Checked && c.Locked == null) };
                foreach (Node c in s.Children)
                {
                    c.Item = new TreeViewItem { Header = Header(c, s) };
                    s.Item.Items.Add(c.Item);
                }
                Tree.Items.Add(s.Item);
                Show(s);
            }
            UpdateCount();
        }

        /// <summary>A type list: PRoW's own first, then the model's types; the one given chosen.</summary>
        private static void Types(ComboBox box, string own, List<string> names, string chosen)
        {
            box.Items.Add(new ComboBoxItem { Content = own, Tag = "" });
            foreach (string n in names ?? new List<string>()) box.Items.Add(new ComboBoxItem { Content = n, Tag = n });
            int at = 0;
            for (int i = 1; i < box.Items.Count; i++)
                if (string.Equals((string)((ComboBoxItem)box.Items[i]).Tag, chosen ?? "", StringComparison.Ordinal)) at = i;
            box.SelectedIndex = at;
        }

        private static string TypeOf(ComboBox box)
        {
            var item = box.SelectedItem as ComboBoxItem;
            return item != null ? (string)item.Tag ?? "" : "";
        }

        private CheckBox Header(Node n, Node parent)
        {
            if (n.Locked != null) n.Checked = false;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = n.Text ?? "", FontWeight = parent == null ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = n.Locked != null ? Brushes.Gray : Brushes.Black,
            });
            string hint = !string.IsNullOrEmpty(n.Locked) ? n.Locked : n.Hint;
            if (!string.IsNullOrEmpty(hint))
                row.Children.Add(new TextBlock { Text = "   " + hint, Foreground = n.Locked != null ? Brushes.DimGray : Brushes.Gray });
            var box = new CheckBox { Content = row, IsChecked = n.Checked, IsEnabled = n.Locked == null, Margin = new Thickness(0, 1, 0, 1) };
            box.Click += (s, e) => Clicked(n, parent);
            n.Box = box;
            return box;
        }

        /// <summary>A click: a view follows its box; a sheet ticks all of its views, or unticks them when all were ticked.</summary>
        private void Clicked(Node n, Node parent)
        {
            if (parent == null && n.Children.Count > 0)
            {
                List<Node> open = n.Children.Where(c => c.Locked == null).ToList();
                bool all = open.All(c => c.Checked);
                foreach (Node c in open) c.Checked = !all;
                Show(n);
            }
            else
            {
                n.Checked = n.Box.IsChecked == true;
                if (parent != null) Show(parent);
            }
            UpdateCount();
        }

        /// <summary>A sheet's box shows its views: ticked, unticked, or partly.</summary>
        private static void Show(Node sheet)
        {
            foreach (Node c in sheet.Children)
                if (c.Box != null) c.Box.IsChecked = c.Locked == null && c.Checked;
            if (sheet.Box == null) return;
            List<Node> open = sheet.Children.Where(c => c.Locked == null).ToList();
            if (sheet.Children.Count == 0 || open.Count == 0) { sheet.Box.IsChecked = sheet.Locked == null && sheet.Checked; return; }
            int on = open.Count(c => c.Checked);
            sheet.Box.IsChecked = on == open.Count ? true : on == 0 ? (bool?)false : null;
        }

        /// <summary>What can be ticked: the views, and the sheets without any.</summary>
        private IEnumerable<Node> Leaves()
        {
            foreach (Node s in _tree)
            {
                if (s.Children.Count == 0 && s.Locked == null) yield return s;
                foreach (Node c in s.Children)
                    if (c.Locked == null) yield return c;
            }
        }

        private void UpdateCount()
        {
            if (TxtCount == null) return;
            List<Node> all = Leaves().ToList();
            int locked = _tree.Sum(s => s.Children.Count(c => c.Locked != null) + (s.Children.Count == 0 && s.Locked != null ? 1 : 0));
            TxtCount.Text = Py.Fmt("{0} of {1} {2} ticked.", all.Count(n => n.Checked), all.Count, _unit) +
                            (locked > 0 ? Py.Fmt(" {0} cannot be ticked (greyed out, with the reason).", locked) : "");
        }

        private void SetAll(bool on)
        {
            foreach (Node n in Leaves()) n.Checked = on;
            foreach (Node s in _tree) Show(s);
            UpdateCount();
        }

        private void on_all(object sender, RoutedEventArgs e) { SetAll(true); }

        private void on_none(object sender, RoutedEventArgs e) { SetAll(false); }

        private void on_expand(object sender, RoutedEventArgs e)
        {
            foreach (Node s in _tree) if (s.Item != null) s.Item.IsExpanded = true;
        }

        private void on_collapse(object sender, RoutedEventArgs e)
        {
            foreach (Node s in _tree) if (s.Item != null) s.Item.IsExpanded = false;
        }

        private void on_go(object sender, RoutedEventArgs e)
        {
            var keys = new HashSet<string>(Leaves().Where(n => n.Checked).Select(n => n.Key));
            if (keys.Count == 0)
            {
                if (TxtCount != null) TxtCount.Text = "Tick at least one view.";
                return;
            }
            Result = new Choice
            {
                Keys = keys,
                Titles = ChkTitles.IsChecked == true,
                Sketch = ChkSketch.IsChecked == true,
                Snapshots = ChkSnapshots.IsChecked == true,
                Drafting = _whole,
                Draw = ChkDraw.IsChecked == true,
                Place = ChkPlace.IsChecked == true,
                Replace = ChkReplace.IsChecked == true,
                TextType = TypeOf(CmbText),
                HatchType = TypeOf(CmbHatch),
                MaskType = TypeOf(CmbMask),
                SolidType = TypeOf(CmbFill),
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
