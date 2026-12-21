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
    /// PRoW Bridge > Drafting Views and Copy Markups: the PRoW sheets with
    /// their views in a tree to tick (a sheet ticks or unticks all of its
    /// views), the markup options, and what is particular to each button -
    /// drawing and placing the drafting views, or replacing what was copied
    /// into the active view before.
    /// </summary>
    public partial class ProwViewsWindow : Window
    {
        /// <summary>A sheet with its views, or one view (or a sheet's notes outside its views).</summary>
        public sealed class Node
        {
            public string Key, Text, Hint;
            public bool Checked;
            public List<Node> Children = new List<Node>();
            internal CheckBox Box;
            internal TreeViewItem Item;
        }

        public sealed class Choice
        {
            public HashSet<string> Keys = new HashSet<string>();
            public bool Titles = true, Sketch, Snapshots, Draw = true, Place, Replace = true;
        }

        private readonly List<Node> _tree = new List<Node>();
        private readonly string _unit = "views";

        public Choice Result { get; private set; }

        /// <param name="draft">Drafting Views (draw and place) rather than Copy Markups (into the active view).</param>
        /// <param name="where">Copy Markups: where the markups will go, in words.</param>
        public ProwViewsWindow(bool draft, string title, string intro, string action, string where,
                               List<Node> tree, Choice init)
        {
            InitializeComponent();
            Wpf.Setup(this);
            init = init ?? new Choice();
            if (tree != null) _tree = tree;
            _unit = draft ? "views" : "views and sheet notes";
            Title = title;
            TxtTitle.Text = title;
            TxtIntro.Text = intro ?? "";
            BtnGo.Content = action;
            BoxDraft.Visibility = draft ? Visibility.Visible : Visibility.Collapsed;
            BoxCopy.Visibility = draft ? Visibility.Collapsed : Visibility.Visible;
            TxtWhere.Text = where ?? "";
            ChkTitles.IsChecked = init.Titles;
            ChkSketch.IsChecked = init.Sketch;
            ChkSnapshots.IsChecked = init.Snapshots;
            ChkDraw.IsChecked = init.Draw;
            ChkPlace.IsChecked = init.Place;
            ChkReplace.IsChecked = init.Replace;
            foreach (Node s in _tree)
            {
                s.Item = new TreeViewItem { Header = Header(s, null), IsExpanded = s.Children.Any(c => c.Checked) };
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

        private CheckBox Header(Node n, Node parent)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = n.Text ?? "", FontWeight = parent == null ? FontWeights.SemiBold : FontWeights.Normal });
            if (!string.IsNullOrEmpty(n.Hint))
                row.Children.Add(new TextBlock { Text = "   " + n.Hint, Foreground = Brushes.Gray });
            var box = new CheckBox { Content = row, IsChecked = n.Checked, Margin = new Thickness(0, 1, 0, 1) };
            box.Click += (s, e) => Clicked(n, parent);
            n.Box = box;
            return box;
        }

        /// <summary>A click: a view follows its box; a sheet ticks all of its views, or unticks them when all were ticked.</summary>
        private void Clicked(Node n, Node parent)
        {
            if (parent == null && n.Children.Count > 0)
            {
                bool all = n.Children.All(c => c.Checked);
                foreach (Node c in n.Children) c.Checked = !all;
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
                if (c.Box != null) c.Box.IsChecked = c.Checked;
            if (sheet.Box == null) return;
            if (sheet.Children.Count == 0) { sheet.Box.IsChecked = sheet.Checked; return; }
            int on = sheet.Children.Count(c => c.Checked);
            sheet.Box.IsChecked = on == sheet.Children.Count ? true : on == 0 ? (bool?)false : null;
        }

        private IEnumerable<Node> Leaves()
        {
            foreach (Node s in _tree)
            {
                if (s.Children.Count == 0) yield return s;
                foreach (Node c in s.Children) yield return c;
            }
        }

        private void UpdateCount()
        {
            if (TxtCount == null) return;
            List<Node> all = Leaves().ToList();
            TxtCount.Text = Py.Fmt("{0} of {1} {2} ticked.", all.Count(n => n.Checked), all.Count, _unit);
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
                Draw = ChkDraw.IsChecked == true,
                Place = ChkPlace.IsChecked == true,
                Replace = ChkReplace.IsChecked == true,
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
