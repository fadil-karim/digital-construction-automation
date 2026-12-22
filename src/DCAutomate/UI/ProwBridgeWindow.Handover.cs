using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge window - the Hand-over and checks page: where the design
    /// stands, the drawing register, the hatches of the PDFs as fill
    /// patterns, what was redrawn to the model, the checks worth doing. Its
    /// blocks come from the data (ProwBoard.Set.Handover); the register and
    /// the hatches are filled in here. It needs no model.
    /// </summary>
    public partial class ProwBridgeWindow
    {
        private bool _handoverBuilt;
        private Button _btnHatches;
        private TextBlock _txtHatches;
        /// <summary>The swatches still to be drawn: a few at a time, so the page is there at once.</summary>
        private List<KeyValuePair<Image, ProwBoard.Hatch>> _swatches;

        private const double TextWidth = 900;

        /// <summary>Put the page together, the first time it is opened.</summary>
        private void BuildHandover()
        {
            if (_handoverBuilt)
            {
                RefreshHandover();
                return;
            }
            _handoverBuilt = true;
            _swatches = new List<KeyValuePair<Image, ProwBoard.Hatch>>();
            PanelHandover.Children.Clear();
            try
            {
                bool first = true;
                foreach (ProwBoard.HandoverBlock b in _board.Handover)
                {
                    if (b == null) continue;
                    FrameworkElement block;
                    // one part that cannot be shown does not take the rest of the page with it
                    try { block = BlockOf(b, first); }
                    catch (Exception ex) { block = Para(ProwUi.Text("This part of the page could not be shown: " + ProwUi.Why(ex), 12, ProwUi.Red), 12); }
                    if (block == null) continue;
                    PanelHandover.Children.Add(block);
                    first = false;
                }
                if (first) PanelHandover.Children.Add(ProwUi.Note("The set has no hand-over page."));
            }
            catch (Exception ex)
            {
                PanelHandover.Children.Add(ProwUi.Text("The hand-over page could not be read: " + ProwUi.Why(ex), 12.5, ProwUi.Red));
            }
            RefreshHandover();
            if (_swatches.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(SwatchTick));
        }

        private FrameworkElement BlockOf(ProwBoard.HandoverBlock b, bool first)
        {
            switch (b.Type ?? "")
            {
                case "h":
                {
                    TextBlock h = ProwUi.Text(b.Text, first ? 20 : 16, null, true);
                    h.Margin = new Thickness(0, first ? 0 : 26, 0, 8);
                    return h;
                }
                case "p":
                    return Para(ProwUi.Runs(b.Runs, 13), 12);
                case "note":
                    return Para(ProwUi.Runs(b.Runs, 11.5, ProwUi.Grey), 12);
                case "boxes":
                    return BoxesOf(b.Boxes);
                case "table":
                    return TableOf(b.Head, (b.Rows ?? new List<List<string>>()).Select(r => (IList<string>)r).ToList());
                case "register":
                {
                    List<string[]> rows = ProwView.Register(_data, _board);
                    IList<string> head = b.Head != null && b.Head.Count == 5 ? (IList<string>)b.Head : new[] { "No.", "Drawing", "Title (handover)", "Status", "Markups" };
                    return TableOf(head, rows.Select(r => (IList<string>)r).ToList());
                }
                case "hatches":
                    return HatchesOf();
                case "checks":
                    return ChecksOf(b.Checks);
                default:
                    return null;
            }
        }

        private static TextBlock Para(TextBlock t, double below)
        {
            t.Margin = new Thickness(0, 0, 0, below);
            t.MaxWidth = TextWidth;
            t.HorizontalAlignment = HorizontalAlignment.Left;
            return t;
        }

        // ---------------------------------------------------------------- boxes

        /// <summary>Boxes two to a row, each row as tall as its taller box.</summary>
        private static FrameworkElement BoxesOf(List<ProwBoard.HandoverBox> boxes)
        {
            var all = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            if (boxes == null) return all;
            for (int i = 0; i < boxes.Count; i += 2)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                bool two = i + 1 < boxes.Count;
                if (boxes.Count > 1) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Border left = BoxOf(boxes[i]);
                if (boxes.Count > 1) left.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(left);
                if (two)
                {
                    Border right = BoxOf(boxes[i + 1]);
                    right.Margin = new Thickness(6, 0, 0, 0);
                    Grid.SetColumn(right, 1);
                    row.Children.Add(right);
                }
                all.Children.Add(row);
            }
            return all;
        }

        private static Border BoxOf(ProwBoard.HandoverBox box)
        {
            var stack = new StackPanel();
            if (!string.IsNullOrEmpty(box.Title))
            {
                TextBlock title = ProwUi.Text(box.Title, 13.5, null, true);
                title.Margin = new Thickness(0, 0, 0, 6);
                stack.Children.Add(title);
            }
            if (box.Rows.Count > 0)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                foreach (ProwBoard.HandoverRow r in box.Rows)
                {
                    int at = grid.RowDefinitions.Count;
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    TextBlock name = ProwUi.Text(r.Name, 12, ProwUi.Grey);
                    name.MaxWidth = 190;
                    name.Margin = new Thickness(0, 3, 16, 3);
                    Grid.SetRow(name, at);
                    grid.Children.Add(name);
                    TextBlock value = ProwUi.Runs(r.Runs, 12.5);
                    value.Margin = new Thickness(0, 3, 0, 3);
                    Grid.SetRow(value, at);
                    Grid.SetColumn(value, 1);
                    grid.Children.Add(value);
                }
                stack.Children.Add(grid);
            }
            foreach (List<ProwBoard.Run> note in box.Notes)
            {
                TextBlock n = ProwUi.Runs(note, 11.5, ProwUi.Grey);
                n.Margin = new Thickness(0, 7, 0, 0);
                stack.Children.Add(n);
            }
            return new Border
            {
                Child = stack, Background = Brushes.White, BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 11, 14, 12),
            };
        }

        // ---------------------------------------------------------------- tables

        /// <summary>
        /// A table whose cells wrap. Its columns share the width by what they
        /// hold: a column of numbers stays narrow, one of sentences gets room.
        /// </summary>
        private static FrameworkElement TableOf(IList<string> head, List<IList<string>> rows)
        {
            head = head ?? new string[0];
            rows = rows ?? new List<IList<string>>();
            int cols = Math.Max(head.Count, rows.Count > 0 ? rows.Max(r => r != null ? r.Count : 0) : 0);
            var grid = new Grid();
            if (cols == 0) return grid;
            for (int c = 0; c < cols; c++)
            {
                int longest = c < head.Count ? (head[c] ?? "").Length : 0;
                foreach (IList<string> r in rows)
                    if (r != null && c < r.Count) longest = Math.Max(longest, (r[c] ?? "").Length);
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Min(52, longest) + 4, GridUnitType.Star) });
            }
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++)
                grid.Children.Add(Cell(c < head.Count ? head[c] : "", 0, c, true, rows.Count == 0));
            for (int i = 0; i < rows.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                IList<string> r = rows[i];
                for (int c = 0; c < cols; c++)
                    grid.Children.Add(Cell(r != null && c < r.Count ? r[c] : "", i + 1, c, false, i == rows.Count - 1));
            }
            return new Border
            {
                Child = grid, BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(1), Margin = new Thickness(0, 2, 0, 12),
                Background = Brushes.White,
            };
        }

        private static Border Cell(string text, int row, int column, bool head, bool last)
        {
            TextBlock t = ProwUi.Text(text, 12, null, head);
            var cell = new Border
            {
                Child = t, Padding = new Thickness(9, 5, 9, 6),
                BorderBrush = ProwUi.Brush(head ? ProwUi.Line : ProwUi.Soft), BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
            };
            if (head) cell.Background = ProwUi.Brush("#F4F4F4");
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            return cell;
        }

        // ---------------------------------------------------------------- checks

        private static FrameworkElement ChecksOf(List<ProwBoard.HandoverRow> checks)
        {
            var grid = new Grid { MaxWidth = TextWidth + 40, HorizontalAlignment = HorizontalAlignment.Left };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (checks == null) return grid;
            for (int i = 0; i < checks.Count; i++)
            {
                ProwBoard.HandoverRow c = checks[i];
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock n = ProwUi.Text((i + 1) + ".", 12.5, ProwUi.Faint);
                n.TextAlignment = TextAlignment.Right;
                n.Margin = new Thickness(0, 0, 10, 11);
                Grid.SetRow(n, i);
                grid.Children.Add(n);
                var one = new StackPanel { Margin = new Thickness(0, 0, 0, 11) };
                if (!string.IsNullOrEmpty(c.Name)) one.Children.Add(ProwUi.Text(c.Name, 12.5, null, true));
                if (c.Runs.Count > 0) one.Children.Add(ProwUi.Runs(c.Runs, 12.5));
                Grid.SetRow(one, i);
                Grid.SetColumn(one, 1);
                grid.Children.Add(one);
            }
            return grid;
        }

        // ---------------------------------------------------------------- hatches

        private static ProwBoard.Run R(string s, bool bold = false)
        {
            return new ProwBoard.Run { S = s, Bold = bold };
        }

        private FrameworkElement HatchesOf()
        {
            var all = new StackPanel();
            List<ProwBoard.Hatch> hatches = _board.Hatches ?? new List<ProwBoard.Hatch>();
            all.Children.Add(Para(ProwUi.Text("Every hatch on the PDFs as a Revit fill pattern at its size on paper, the ones inside the pasted details included. " +
                                              (hatches.Count == 1 ? "It is" : "All " + hatches.Count + " are") + " in one file.", 13), 12));

            var box = new StackPanel();
            box.Children.Add(Para(ProwUi.Runs(new[]
            {
                R("Make the hatches", true), R(" puts every one of them into the model in front: the fill pattern, and a filled region type of its name, where the model lacks them."),
            }), 6));
            box.Children.Add(Para(ProwUi.Runs(new[]
            {
                R("By hand, from the file: in Revit "), R("Manage > Additional Settings > Fill Patterns", true), R(", pick "), R("Drafting", true), R(" and click "),
                R("New", true), R(", then "), R("Custom", true), R(" and "), R("Browse", true), R(" ("), R("Import", true),
                R(" in some versions) to the file. Revit lists the patterns in it and takes one at a time; leave its scale at 1. A filled region type then picks the pattern by its name."),
            }), 10));
            var buttons = new WrapPanel();
            _btnHatches = ProwUi.Btn("Make the hatches", true);
            _btnHatches.Click += (s, e) => Guard(() => Start(new ProwJob(ProwJobKind.Hatches), "Make the hatches"));
            buttons.Children.Add(_btnHatches);
            Button save = ProwUi.Btn("Save the pattern file\u2026");
            save.Click += (s, e) => Guard(() => SavePat(false));
            buttons.Children.Add(save);
            box.Children.Add(buttons);
            _txtHatches = ProwUi.Hint("");
            _txtHatches.Visibility = Visibility.Collapsed;
            box.Children.Add(_txtHatches);
            all.Children.Add(new Border
            {
                Child = box, Background = ProwUi.Brush("#FAFAFA"), BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 11, 14, 10), Margin = new Thickness(0, 0, 0, 12),
                MaxWidth = TextWidth + 30, HorizontalAlignment = HorizontalAlignment.Left,
            });

            var cards = new WrapPanel();
            foreach (ProwBoard.Hatch h in hatches)
            {
                if (h == null) continue;
                var picture = new Image { Width = SwatchW * SwatchPx, Height = SwatchH * SwatchPx, Stretch = Stretch.Fill };
                _swatches.Add(new KeyValuePair<Image, ProwBoard.Hatch>(picture, h));
                var words = new StackPanel { Margin = new Thickness(9, 6, 9, 8) };
                words.Children.Add(ProwUi.Text(h.Name, 12.5, null, true));
                if (!string.IsNullOrEmpty(h.What)) words.Children.Add(ProwUi.Text(h.What, 11.5));
                if (!string.IsNullOrEmpty(h.Where)) words.Children.Add(ProwUi.Text(h.Where, 11, ProwUi.Grey));
                var card = new StackPanel { Width = SwatchW * SwatchPx };
                card.Children.Add(new Border
                {
                    Child = picture, Background = Brushes.White, BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(0, 0, 0, 1),
                });
                card.Children.Add(words);
                cards.Children.Add(new Border
                {
                    Child = card, Background = Brushes.White, BorderBrush = ProwUi.Brush(ProwUi.Line), BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 12, 12), VerticalAlignment = VerticalAlignment.Top,
                });
            }
            all.Children.Add(cards);
            all.Children.Add(Para(ProwUi.Note("Each box is 40 \u00d7 24 mm on paper."), 4));
            return all;
        }

        /// <summary>"Make the hatches" needs a model, and Revit free.</summary>
        private void RefreshHandover()
        {
            if (_btnHatches == null) return;
            bool model = _scan.HasModel, busy = UiBusy;
            _btnHatches.IsEnabled = model && !busy;
            if (_txtHatches != null)
            {
                _txtHatches.Text = model ? "" : NoModel + " Make the hatches needs one; the file can be saved without.";
                _txtHatches.Visibility = model || !_scanned ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        // ---------------------------------------------------------------- swatches

        /// <summary>A swatch: millimetres on paper, and the pixels a millimetre gets.</summary>
        private const double SwatchW = 40, SwatchH = 24, SwatchPx = 4;

        private void SwatchTick()
        {
            if (_closed || _swatches == null || _swatches.Count == 0) return;
            try { DrawSwatches(2); }
            catch (Exception ex)
            {
                _swatches.Clear();
                Fail(ex);
                return;
            }
            if (_swatches.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(SwatchTick));
        }

        /// <summary>Draw the next swatches that are still empty; one that cannot be drawn stays empty.</summary>
        private void DrawSwatches(int most)
        {
            while (_swatches != null && _swatches.Count > 0 && most-- > 0)
            {
                KeyValuePair<Image, ProwBoard.Hatch> next = _swatches[0];
                _swatches.RemoveAt(0);
                BitmapSource picture = null;
                try { picture = SwatchOf(next.Value); }
                catch (Exception) { }
                if (picture != null) next.Key.Source = picture;
            }
        }

        /// <summary>A hatch in a box of 40 by 24 mm, as the dashboard drew it: its lines at 0.13 mm.</summary>
        private static BitmapSource SwatchOf(ProwBoard.Hatch hatch)
        {
            double k = SwatchPx, w = SwatchW * k, h = SwatchH * k;
            var lines = new StreamGeometry();
            using (StreamGeometryContext c = lines.Open())
                foreach (double[] s in ProwView.Swatch(hatch, SwatchW, SwatchH))
                {
                    c.BeginFigure(new Point(s[0] * k, s[1] * k), false, false);
                    c.LineTo(new Point(s[2] * k, s[3] * k), true, false);
                }
            lines.Freeze();
            var pen = new Pen(Brushes.Black, 0.13 * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                var box = new Rect(0, 0, w, h);
                dc.DrawRectangle(Brushes.White, null, box);
                dc.PushClip(new RectangleGeometry(box));
                dc.DrawGeometry(null, pen, lines);
                dc.Pop();
            }
            // twice the pixels, so that it is sharp on a screen set to 150 or 200 %
            var picture = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
            picture.Render(visual);
            picture.Freeze();
            return picture;
        }
    }
}
