using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
// a run of text; the class below has a Run of its own
using TextRun = System.Windows.Documents.Run;

namespace DCAutomate.UiSmoke
{
    /// <summary>
    /// Opens the PRoW Bridge window of a built add-in without Revit and
    /// saves pictures of it.
    ///
    /// The window talks to the model through an interface, and the add-in
    /// carries a stand-in for it with a made-up model at several stages
    /// (DCAutomate.Lib.ProwPreview). So the real window - the same class,
    /// the same layout, the real markup data - can be opened here, walked
    /// through a few steps (its Go method) and pictured. That is how a
    /// change to the window is looked at on the build server, where nobody
    /// has Revit.
    ///
    /// Each line of the shots file is one picture:
    ///
    ///   name | stage | 1320x860 | step; step; step
    ///
    /// Lines that are empty or start with # are skipped. A size may end in
    /// a factor (1320x860@1.5): the window is as large as it says and the
    /// picture that much finer. Every picture is written twice: name.png,
    /// and name.jpg, which is small enough to go into the build log
    /// (tools\pictures.ps1). A menu or list that is open when the picture
    /// is taken is a window of its own and gets a picture of its own,
    /// name.popup1 and so on.
    ///
    ///   DCAutomate.UiSmoke.exe DCAutomate.1.0.dll --pictures content\prow shots.txt outFolder
    ///
    /// A dialog is pictured the same way when it can be opened without
    /// Revit: its class has a static Preview(stage) that makes it on a
    /// made-up model, and - for steps - a Go method of its own. Each line of
    /// the dialogs file is one picture:
    ///
    ///   name | window | stage | 1240x720 | step; step
    ///
    ///   DCAutomate.UiSmoke.exe DCAutomate.1.0.dll --dialogs dialogs.txt outFolder
    ///
    /// A picture fails - after it has been made, so that it can be looked
    /// at - when the window says something went wrong in its own code (its
    /// Mistake), or when it still names the product the way it was called
    /// first in a text a person reads (OldNames). Before the dialogs are
    /// pictured that check, and the add-in's pass it checks, are tried on a
    /// window made here (ProveOldNames).
    ///
    /// Exit code 0 when every picture was made.
    /// </summary>
    internal static class Pictures
    {
        public static int Run(Assembly addin, string prow, string shotsFile, string outDir)
        {
            Directory.CreateDirectory(outDir);
            Type windowType = addin.GetType("DCAutomate.UI.ProwBridgeWindow", false);
            Type prowType = addin.GetType("DCAutomate.Lib.Prow", false);
            Type boardType = addin.GetType("DCAutomate.Lib.ProwBoard", false);
            Type previewType = addin.GetType("DCAutomate.Lib.ProwPreview", false);
            if (windowType == null || prowType == null || boardType == null)
            {
                Console.Error.WriteLine("the add-in has no PRoW Bridge window (ProwBridgeWindow, Prow or ProwBoard is missing)");
                return 1;
            }

            object data, board;
            try
            {
                data = prowType.GetMethod("Load", new[] { typeof(string) }).Invoke(null, new object[] { Path.Combine(prow, "revit") });
                board = boardType.GetMethod("Load", new[] { typeof(string) }).Invoke(null, new object[] { Path.Combine(prow, "dashboard") });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("the markup data could not be read from " + prow + ": " + Chain(ex));
                return 1;
            }

            int failed = 0, made = 0;
            foreach (string raw in File.ReadAllLines(shotsFile))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] parts = line.Split('|').Select(p => p.Trim()).ToArray();
                string name = parts[0];
                string stage = parts.Length > 1 ? parts[1] : "";
                int width = 1320, height = 860;
                double finer = 1.0;
                if (parts.Length > 2 && parts[2].Length > 0 && !Size(parts[2], out width, out height, out finer))
                {
                    Console.Error.WriteLine("  " + name + ": '" + parts[2] + "' is not a size like 1320x860 or 1320x860@1.5");
                    failed++;
                    continue;
                }
                string[] steps = parts.Length > 3
                    ? parts[3].Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray()
                    : new string[0];
                try
                {
                    ConstructorInfo ctor = windowType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 3);
                    if (ctor == null) throw new InvalidOperationException("ProwBridgeWindow has no constructor (host, data, board)");
                    // the stand-in for Revit; an add-in without one still shows its window, with no model behind it
                    Func<Window> make = () =>
                    {
                        object host = previewType != null ? Activator.CreateInstance(previewType, new object[] { data, stage }) : null;
                        return (Window)ctor.Invoke(new object[] { host, data, board });
                    };
                    Shoot(make, windowType, name, "stage '" + stage + "'" + (previewType == null ? " - no preview host in this build" : ""),
                          width, height, finer, steps, outDir);
                    made++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Failed(name, ex);
                }
            }
            Console.WriteLine("  " + made + " pictures made, " + failed + " failed");
            return failed == 0 && made > 0 ? 0 : 1;
        }

        /// <summary>
        /// The dialogs that open without Revit, each through the static
        /// Preview(stage) of its class, pictured as the dialogs file lists
        /// them.
        /// </summary>
        public static int Dialogs(Assembly addin, string dialogsFile, string outDir)
        {
            Directory.CreateDirectory(outDir);
            int failed = 0, made = 0;
            try { ProveOldNames(addin); }
            catch (Exception ex)
            {
                failed++;
                Failed("the product's name", ex);
            }
            foreach (string raw in File.ReadAllLines(dialogsFile))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] parts = line.Split('|').Select(p => p.Trim()).ToArray();
                string name = parts[0];
                int width, height;
                double finer;
                if (parts.Length != 5 || !Size(parts[3], out width, out height, out finer))
                {
                    Console.Error.WriteLine("  " + name + ": not 'name | window | stage | 1240x720 | steps': " + line);
                    failed++;
                    continue;
                }
                string dialog = parts[1], stage = parts[2];
                string[] steps = parts[4].Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                try
                {
                    Type windowType = addin.GetType("DCAutomate.UI." + dialog, false);
                    if (windowType == null) throw new InvalidOperationException("the add-in has no dialog DCAutomate.UI." + dialog);
                    MethodInfo preview = windowType.GetMethod("Preview", BindingFlags.Public | BindingFlags.Static, null,
                                                              new[] { typeof(string) }, null);
                    if (preview == null || !typeof(Window).IsAssignableFrom(preview.ReturnType))
                        throw new InvalidOperationException(dialog + " has no static Preview(string) that opens it without Revit");
                    Shoot(() => (Window)preview.Invoke(null, new object[] { stage }), windowType, name,
                          dialog + ", stage '" + stage + "'", width, height, finer, steps, outDir);
                    made++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Failed(name, ex);
                }
            }
            Console.WriteLine("  " + made + " pictures made, " + failed + " failed");
            return failed == 0 && made > 0 ? 0 : 1;
        }

        /// <summary>"1320x860" or "1320x860@1.5" as a size and how much finer the picture is.</summary>
        private static bool Size(string text, out int width, out int height, out double finer)
        {
            width = 0;
            height = 0;
            finer = 1.0;
            string[] sized = (text ?? "").ToLowerInvariant().Split('@');
            string[] wh = sized[0].Split('x');
            bool ok = wh.Length == 2 && int.TryParse(wh[0], out width) && int.TryParse(wh[1], out height) && width > 0 && height > 0;
            if (ok && sized.Length > 1)
                ok = sized.Length == 2 && double.TryParse(sized[1], NumberStyles.Float, CultureInfo.InvariantCulture, out finer)
                     && finer >= 0.5 && finer <= 4;
            return ok;
        }

        private static void Failed(string name, Exception ex)
        {
            Console.Error.WriteLine("  " + name + ": FAILED - " + Chain(ex));
            Exception last = ex;
            while (last.InnerException != null) last = last.InnerException;
            Console.Error.WriteLine(last.StackTrace);
        }

        /// <summary>
        /// Make the window, show it at a size, take the steps and save what
        /// it shows - and what is open on top of it - as pictures.
        /// </summary>
        private static void Shoot(Func<Window> make, Type windowType, string name, string what,
                                  int width, int height, double finer, string[] steps, string outDir)
        {
            Window window = make();
            if (window == null) throw new InvalidOperationException(windowType.Name + " was not made");
            try
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = 0;
                window.Top = 0;
                window.Width = width;
                window.Height = height;
                window.ShowInTaskbar = false;
                window.ShowActivated = false;
                // a build server's screen is small (1024 x 768) and Windows keeps a window within it unless told otherwise
                window.SourceInitialized += (s, e) =>
                {
                    HwndSource source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                    if (source != null) source.AddHook(AnySize);
                };
                window.Show();
                Settle(150);
                // the size it was made with was cut to the screen before the hook was in: ask again
                window.Width = width + 2;
                window.Height = height + 2;
                Settle(50);
                window.Width = width;
                window.Height = height;
                Settle(400);

                MethodInfo go = windowType.GetMethod("Go", new[] { typeof(string) });
                foreach (string step in steps)
                {
                    if (go == null) throw new InvalidOperationException(windowType.Name + " has no Go(string) to take the step '" + step + "'");
                    go.Invoke(window, new object[] { step });
                    Settle(250);
                }
                Settle(300);

                var root = window.Content as FrameworkElement;
                if (root == null) throw new InvalidOperationException("the window came up empty");
                int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
                if (w < 50 || h < 50) throw new InvalidOperationException("the window came up " + w + " x " + h);
                if (w < width - 60 || h < height - 80)
                    Console.WriteLine("  " + name + ": asked for " + width + " x " + height + " and the screen gave less");

                long kb = Save(root, window.Background ?? Brushes.White, w, h, finer, Path.Combine(outDir, name));
                Console.WriteLine("  " + name + ": " + w + " x " + h + (finer != 1.0 ? " @" + finer.ToString(CultureInfo.InvariantCulture) : "") +
                                  ", " + what + (steps.Length > 0 ? ", " + string.Join("; ", steps) : "") +
                                  " (" + kb + " KB)");

                // what is open on top of it: a menu, a drop-down list
                int popups = 0;
                foreach (PresentationSource source in PresentationSource.CurrentSources.Cast<PresentationSource>().ToList())
                {
                    var top = source.RootVisual as FrameworkElement;
                    if (top == null || top == window || top.ActualWidth < 8 || top.ActualHeight < 8) continue;
                    popups++;
                    int pw = (int)Math.Ceiling(top.ActualWidth), ph = (int)Math.Ceiling(top.ActualHeight);
                    kb = Save(top, Brushes.White, pw, ph, finer, Path.Combine(outDir, name + ".popup" + popups));
                    Console.WriteLine("  " + name + ".popup" + popups + ": " + pw + " x " + ph + " (" + kb + " KB)");
                }

                // the window keeps its own mistakes to itself and says them in its foot: the picture is made
                // all the same, to be looked at, and the run fails on it
                PropertyInfo mistake = windowType.GetProperty("Mistake");
                string wrong = mistake != null ? mistake.GetValue(window, null) as string : null;
                if (!string.IsNullOrEmpty(wrong))
                    throw new InvalidOperationException("the window says something went wrong in it: " + wrong);

                // the product's name: the add-in brings it up to date in every text of a window (Wpf.Rebrand),
                // and a text that kept the old one is a text that pass never reached
                List<string> old = OldNames(window, windowType);
                if (old.Count > 0)
                    throw new InvalidOperationException("the window still names the product the old way in " + old.Count +
                        (old.Count == 1 ? " text: " : " texts: ") + string.Join(" | ", old.Select(o => OneLine(o, 90))));

                // what a click copied is asked of the clipboard itself, not only of the window: the same
                // words have to be there. Nothing else holds the clipboard here, so a click that could
                // not copy is one that would not have in Revit either.
                var foot = window.FindName("TxtFoot") as TextBlock;
                string said = foot != null ? foot.Text ?? "" : "";
                if (said.Length > 0) Console.WriteLine("  " + name + ": the foot says: " + OneLine(said, 200));
                PropertyInfo copied = windowType.GetProperty("Copied");
                string words = copied != null ? copied.GetValue(window, null) as string : null;
                if (words != null)
                {
                    string held;
                    try { held = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
                    catch (Exception ex) { throw new InvalidOperationException("the clipboard could not be read back: " + Chain(ex)); }
                    Console.WriteLine("  " + name + ": the clipboard holds " + (held == null ? "no text" : held.Length + " characters: " + OneLine(held, 200)));
                    if (held != words)
                        throw new InvalidOperationException("the window says it copied " + words.Length + " characters, and the clipboard does not hold them");
                }
                else if (said.StartsWith("Not copied", StringComparison.Ordinal))
                    throw new InvalidOperationException("a click could not copy: " + said);
            }
            finally
            {
                try { window.Close(); } catch (Exception) { }
                Settle(50);
            }
        }

        /// <summary>
        /// The texts of a window that still name the product the way it was
        /// called first, by the add-in's own rule for it (Brand.Text - the
        /// names of files, folders and parameters are not the product's and
        /// pass). Looked at is what a person reads and the add-in brings up
        /// to date: the caption, labels, buttons, headings, tooltips and
        /// column heads, on the pages that are not showing as well. What is
        /// typed in and what comes of data is left out, as the add-in leaves
        /// it.
        /// </summary>
        private static List<string> OldNames(Window window, Type windowType)
        {
            Type brand = windowType.Assembly.GetType("DCAutomate.Core.Brand", false);
            MethodInfo text = brand != null ? brand.GetMethod("Text", new[] { typeof(string) }) : null;
            if (text == null) throw new InvalidOperationException("the add-in has no Brand.Text(string) to ask about the product's name");
            var found = new List<string>();
            Action<string> look = s =>
            {
                if (string.IsNullOrEmpty(s) || found.Contains(s)) return;
                if (!string.Equals((string)text.Invoke(null, new object[] { s }), s, StringComparison.Ordinal)) found.Add(s);
            };
            OldNames(window, new HashSet<DependencyObject>(), look);
            return found;
        }

        /// <summary>What a part of a text block shows: plain text, a run, or the runs of a span.</summary>
        private static void Shown(object part, Action<string> look)
        {
            var text = part as string;
            if (text != null)
            {
                look(text);
                return;
            }
            var run = part as TextRun;
            if (run != null)
            {
                if (!BindingOperations.IsDataBound(run, TextRun.TextProperty)) look(run.Text);
                return;
            }
            var span = part as Span;
            if (span != null)
                foreach (Inline inline in new List<Inline>(span.Inlines)) Shown(inline, look);
        }

        /// <summary>
        /// The check for old names and the add-in's pass over a window's
        /// texts (Wpf.Rebrand), tried on a window made here before a picture
        /// is trusted to either. The check has to find the name wherever the
        /// add-in would change it and pass what is not the product's; after
        /// the pass it has to find nothing - in every text, not only up to
        /// the first text block the pass changed, where it used to end.
        /// </summary>
        private static void ProveOldNames(Assembly addin)
        {
            Type wpf = addin.GetType("DCAutomate.Framework.Wpf", false);
            MethodInfo rebrand = wpf != null ? wpf.GetMethod("Rebrand", new[] { typeof(DependencyObject) }) : null;
            if (rebrand == null) throw new InvalidOperationException("the add-in has no Wpf.Rebrand(DependencyObject)");

            var fileName = new TextBlock { Text = "Stored in pyMEP_settings.json." };                      // a file's name: stays
            var first = new TextBlock { Text = "Use pyMEP > Install Update in the ribbon." };              // the first text block to change
            var typed = new TextBox { Text = "pyMEP as typed" };                                           // typed in: stays
            var hint = new TextBlock { Text = "Untick a panel to HIDE it from the pyMEP tab." };           // a text block after the first
            var box = new GroupBox { Header = "Panels shown on the pyMEP tab", Content = hint };           // a heading after it
            var button = new Button { Content = "Open pyMEP", ToolTip = "Opens the folder of pyMEP" };     // a button and its tooltip
            var written = new TextBlock();                                                                 // a text block written in runs
            var bold = new TextRun("pyMEP's");
            written.Inlines.Add(new TextRun("Set in "));
            written.Inlines.Add(new Bold(bold));
            written.Inlines.Add(new TextRun(" own window."));
            var page = new StackPanel();
            foreach (UIElement child in new UIElement[] { fileName, first, typed, box, button, written }) page.Children.Add(child);
            var window = new Window { Title = "pyMEP Settings", Content = page };
            const int named = 7;
            try
            {
                List<string> before = OldNames(window, wpf);
                if (before.Count != named)
                    throw new InvalidOperationException("the check for old names finds " + before.Count + " of the " + named +
                                                        " texts that name the product: " + string.Join(" | ", before));
                try { rebrand.Invoke(null, new object[] { window }); }
                catch (TargetInvocationException ex)
                {
                    throw new InvalidOperationException("the add-in's pass over a window's texts threw: " + Chain(ex.InnerException ?? ex));
                }
                List<string> after = OldNames(window, wpf);
                if (after.Count > 0)
                    throw new InvalidOperationException("the add-in's pass over a window's texts left the old name in " + after.Count +
                                                        " of " + named + ": " + string.Join(" | ", after));
                if (fileName.Text != "Stored in pyMEP_settings.json." || typed.Text != "pyMEP as typed")
                    throw new InvalidOperationException("the add-in's pass changed what is not the product's name: '" + fileName.Text + "', '" + typed.Text + "'");
                // each by itself, and a block's Text as well as what it shows: the two have to agree
                var left = new List<string>();
                foreach (string said in new[] { window.Title, first.Text, hint.Text, box.Header as string, button.Content as string,
                                                button.ToolTip as string, bold.Text })
                    if (said == null || said.Contains("pyMEP")) left.Add(said ?? "(no text)");
                if (left.Count > 0)
                    throw new InvalidOperationException("after the add-in's pass " + left.Count + " of " + named +
                                                        " texts still say pyMEP, and the check did not find them: " + string.Join(" | ", left));
                Console.WriteLine("  the product's name: the add-in's pass brings all " + before.Count + " texts of a window up to date (" +
                                  OneLine(first.Text, 60) + " / " + OneLine((string)box.Header, 60) + "), and the check finds one that is not");
            }
            finally
            {
                try { window.Close(); } catch (Exception) { }
            }
        }

        private static void OldNames(DependencyObject node, HashSet<DependencyObject> seen, Action<string> look)
        {
            if (node == null || !seen.Add(node)) return;

            var window = node as Window;
            if (window != null) look(window.Title);
            var element = node as FrameworkElement;
            if (element != null) look(element.ToolTip as string);
            if (node is TextBoxBase || node is PasswordBox) return;

            var block = node as TextBlock;
            if (block != null)
            {
                // what the block shows - its text, or the runs written into it - and not its Text alone,
                // which does not follow a change to a run until the block has been measured once
                if (!BindingOperations.IsDataBound(block, TextBlock.TextProperty))
                    foreach (object part in LogicalTreeHelper.GetChildren(block).Cast<object>().ToList()) Shown(part, look);
                return;
            }
            var headered = node as HeaderedContentControl;
            if (headered != null && !BindingOperations.IsDataBound(headered, HeaderedContentControl.HeaderProperty)) look(headered.Header as string);
            var headeredItems = node as HeaderedItemsControl;
            if (headeredItems != null && !BindingOperations.IsDataBound(headeredItems, HeaderedItemsControl.HeaderProperty)) look(headeredItems.Header as string);
            var content = node as ContentControl;
            if (content != null && !BindingOperations.IsDataBound(content, ContentControl.ContentProperty)) look(content.Content as string);
            var grid = node as DataGrid;
            if (grid != null)
                foreach (DataGridColumn column in grid.Columns) look(column.Header as string);

            foreach (object child in LogicalTreeHelper.GetChildren(node).Cast<object>().ToList())
                OldNames(child as DependencyObject, seen, look);
        }

        /// <summary>A picture of what an element shows, on a background, as a .png and a .jpg; the size of the .jpg in KB.</summary>
        private static long Save(FrameworkElement what, Brush background, int w, int h, double finer, string path)
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(background, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(what) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                                 null, new Rect(0, 0, w, h));
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * finer), (int)Math.Ceiling(h * finer), 96 * finer, 96 * finer, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            using (FileStream f = File.Create(path + ".png"))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bitmap));
                enc.Save(f);
            }
            using (FileStream f = File.Create(path + ".jpg"))
            {
                var enc = new JpegBitmapEncoder { QualityLevel = 82 };
                enc.Frames.Add(BitmapFrame.Create(bitmap));
                enc.Save(f);
            }
            return new FileInfo(path + ".jpg").Length / 1024;
        }

        private const int WM_GETMINMAXINFO = 0x0024;

        /// <summary>Lets the window be larger than the screen: the largest size it may be dragged to (the fifth point of MINMAXINFO) is raised.</summary>
        private static IntPtr AnySize(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_GETMINMAXINFO && lParam != IntPtr.Zero)
            {
                Marshal.WriteInt32(lParam, 32, 16000);     // ptMaxTrackSize.x
                Marshal.WriteInt32(lParam, 36, 16000);     // ptMaxTrackSize.y
            }
            return IntPtr.Zero;
        }

        /// <summary>Let layout, loading and painting finish: run the message loop until it is idle, for at least this long.</summary>
        private static void Settle(int milliseconds)
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(milliseconds);
            do
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                    new DispatcherOperationCallback(f =>
                    {
                        ((DispatcherFrame)f).Continue = false;
                        return null;
                    }), frame);
                Dispatcher.PushFrame(frame);
                Thread.Sleep(15);
            } while (DateTime.UtcNow < until);
        }

        /// <summary>A text on one line, a stroke where its lines ended, and cut where it gets long.</summary>
        private static string OneLine(string text, int most)
        {
            string one = (text ?? "").Replace("\r\n", " / ").Replace('\r', ' ').Replace('\n', ' ');
            return one.Length > most ? one.Substring(0, most) + "..." : one;
        }

        private static string Chain(Exception ex)
        {
            var parts = new List<string>();
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is TargetInvocationException && e.InnerException != null) continue;
                parts.Add(e.GetType().Name + ": " + (e.Message ?? "").Replace("\r", " ").Replace("\n", " "));
            }
            return string.Join(" <- ", parts);
        }
    }
}
