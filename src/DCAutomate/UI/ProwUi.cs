using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge - the small parts the window is put together from in code:
    /// its lists are built from the data, row by row, with these. They look
    /// like the add-in's other dialogs (grey notes at 11, plain buttons).
    /// </summary>
    internal static class ProwUi
    {
        public const string Ink = "#1F2328", Grey = "#666666", Faint = "#888888", Line = "#DDDDDD", Soft = "#EEEEEE",
                            Red = "#B42318", Blue = "#0B57D0", Tint = "#EAF2FF";

        private static readonly Dictionary<string, SolidColorBrush> Cache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A brush for "#rrggbb" (or "#aarrggbb"); black for anything else.</summary>
        public static SolidColorBrush Brush(string hex)
        {
            hex = hex ?? "";
            SolidColorBrush b;
            lock (Cache)
            {
                if (Cache.TryGetValue(hex, out b)) return b;
            }
            Color c = Colors.Black;
            uint v;
            if (hex.Length == 7 && hex[0] == '#' && uint.TryParse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            else if (hex.Length == 9 && hex[0] == '#' && uint.TryParse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                c = Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            b = new SolidColorBrush(c);
            b.Freeze();
            lock (Cache) Cache[hex] = b;
            return b;
        }

        /// <summary>
        /// Put a text on the clipboard; whether it is there. Another program
        /// can be holding the clipboard just then (a clipboard manager, a
        /// remote session): Windows is asked again another way, and where it
        /// complains although the text did get there, the text is there.
        /// </summary>
        public static bool Copy(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception) { }
            if (Holds(text)) return true;
            try
            {
                System.Windows.Forms.Clipboard.SetDataObject(text, true, 5, 50);
                return true;
            }
            catch (Exception) { }
            return Holds(text);
        }

        /// <summary>Whether the clipboard holds just this text.</summary>
        public static bool Holds(string text)
        {
            try { return Clipboard.ContainsText() && Clipboard.GetText() == text; }
            catch (Exception) { return false; }
        }

        public static TextBlock Text(string s, double size = 12, string colour = null, bool bold = false)
        {
            var t = new TextBlock { Text = s ?? "", FontSize = size, TextWrapping = TextWrapping.Wrap };
            if (colour != null) t.Foreground = Brush(colour);
            if (bold) t.FontWeight = FontWeights.SemiBold;
            return t;
        }

        /// <summary>The grey small print of the dialogs.</summary>
        public static TextBlock Note(string s) { return Text(s, 11, Grey); }

        public static TextBlock Hint(string s) { return Text(s, 11, Faint); }

        /// <summary>
        /// A button. Its label is a text block: a label can hold the name of
        /// a view of the model, where an underscore is a letter and not the
        /// mark of a key to press, and one too long for the column it stands
        /// in ends in an ellipsis instead of running out of the button.
        /// </summary>
        public static Button Btn(string label, bool strong = false)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = label ?? "", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 280 },
                Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4), MinWidth = 60,
            };
            if (strong) b.FontWeight = FontWeights.SemiBold;
            return b;
        }

        /// <summary>A tip that wraps, and that shows on a control that cannot be pressed too.</summary>
        public static void Tip(FrameworkElement on, string tip)
        {
            if (on == null) return;
            if (string.IsNullOrEmpty(tip))
            {
                on.ToolTip = null;
                return;
            }
            on.ToolTip = new ToolTip { Content = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 } };
            ToolTipService.SetShowOnDisabled(on, true);
            ToolTipService.SetShowDuration(on, 30000);
        }

        /// <summary>A round spot of a colour, as the legend and the rows have them.</summary>
        public static Ellipse Dot(string colour, double size = 9)
        {
            return new Ellipse
            {
                Width = size, Height = size, Fill = Brush(colour), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 6, 0),
            };
        }

        /// <summary>A word on a ground of its colour: the state of a markup.</summary>
        public static Border Chip(string text, string colour)
        {
            return new Border
            {
                Background = Brush(colour), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 1, 7, 2),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = text ?? "", Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold },
            };
        }

        /// <summary>How much of something is done, as a thin bar; null where there is nothing to do.</summary>
        public static FrameworkElement Bar(int done, int total, string colour)
        {
            if (total <= 0) return null;
            done = Math.Max(0, Math.Min(done, total));
            var g = new Grid { Height = 4, Margin = new Thickness(0, 5, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(done, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(total - done, GridUnitType.Star) });
            var ground = new Border { Background = Brush("#E3E6EA"), CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(ground, 2);
            g.Children.Add(ground);
            if (done > 0)
            {
                var bar = new Border { Background = Brush(colour), CornerRadius = new CornerRadius(2) };
                if (done == total) Grid.SetColumnSpan(bar, 2);
                g.Children.Add(bar);
            }
            return g;
        }

        /// <summary>Text with its bold words and its subscripts, as the hand-over page writes it.</summary>
        public static TextBlock Runs(IEnumerable<ProwBoard.Run> runs, double size = 12.5, string colour = null)
        {
            var t = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
            if (colour != null) t.Foreground = Brush(colour);
            if (runs == null) return t;
            foreach (ProwBoard.Run r in runs)
            {
                if (r == null || string.IsNullOrEmpty(r.S)) continue;
                var run = new Run(r.S);
                if (r.Bold) run.FontWeight = FontWeights.SemiBold;
                if (r.Sub)
                {
                    run.FontSize = size * 0.75;
                    run.BaselineAlignment = BaselineAlignment.Subscript;
                }
                t.Inlines.Add(run);
            }
            return t;
        }

        /// <summary>A picture from a file, read whole so the file is let go of; null where it cannot be read.</summary>
        public static BitmapSource Picture(string path, int width)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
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
            catch (Exception) { return null; }
        }

        /// <summary>"1,271".</summary>
        public static string N(int n) { return n.ToString("#,##0", CultureInfo.InvariantCulture); }

        /// <summary>One line of what went wrong, for the foot of the window.</summary>
        public static string Why(Exception ex)
        {
            if (ex == null) return "";
            Exception b = ex.GetBaseException() ?? ex;
            string m = (b.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (m.Length > 300) m = m.Substring(0, 300) + "...";
            return m.Length > 0 ? m : b.GetType().Name;
        }
    }
}
