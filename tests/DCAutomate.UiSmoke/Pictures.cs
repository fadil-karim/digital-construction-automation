using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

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
    /// Lines that are empty or start with # are skipped. Every picture is
    /// written twice: name.png, and name.jpg, which is small enough to go
    /// into the build log (tools\pictures.ps1).
    ///
    ///   DCAutomate.UiSmoke.exe DCAutomate.1.0.dll --pictures content\prow shots.txt outFolder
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
                if (parts.Length > 2 && parts[2].Length > 0)
                {
                    string[] wh = parts[2].ToLowerInvariant().Split('x');
                    if (wh.Length != 2 || !int.TryParse(wh[0], out width) || !int.TryParse(wh[1], out height))
                    {
                        Console.Error.WriteLine("  " + name + ": '" + parts[2] + "' is not a size like 1320x860");
                        failed++;
                        continue;
                    }
                }
                string[] steps = parts.Length > 3
                    ? parts[3].Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray()
                    : new string[0];
                try
                {
                    Shoot(windowType, previewType, data, board, name, stage, width, height, steps, outDir);
                    made++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.Error.WriteLine("  " + name + ": FAILED - " + Chain(ex));
                    Exception last = ex;
                    while (last.InnerException != null) last = last.InnerException;
                    Console.Error.WriteLine(last.StackTrace);
                }
            }
            Console.WriteLine("  " + made + " pictures made, " + failed + " failed");
            return failed == 0 && made > 0 ? 0 : 1;
        }

        private static void Shoot(Type windowType, Type previewType, object data, object board,
                                  string name, string stage, int width, int height, string[] steps, string outDir)
        {
            // the stand-in for Revit; an add-in without one still shows its window, with no model behind it
            object host = null;
            if (previewType != null)
                host = Activator.CreateInstance(previewType, new object[] { data, stage });

            ConstructorInfo ctor = windowType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 3);
            if (ctor == null) throw new InvalidOperationException("ProwBridgeWindow has no constructor (host, data, board)");
            var window = (Window)ctor.Invoke(new object[] { host, data, board });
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
                    if (go == null) throw new InvalidOperationException("ProwBridgeWindow has no Go(string) to take the step '" + step + "'");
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

                // the window's own background under its content, as on screen
                var visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, w, h));
                    dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                                     null, new Rect(0, 0, w, h));
                }
                var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.Freeze();

                string png = Path.Combine(outDir, name + ".png");
                using (FileStream f = File.Create(png))
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bitmap));
                    enc.Save(f);
                }
                string jpg = Path.Combine(outDir, name + ".jpg");
                using (FileStream f = File.Create(jpg))
                {
                    var enc = new JpegBitmapEncoder { QualityLevel = 82 };
                    enc.Frames.Add(BitmapFrame.Create(bitmap));
                    enc.Save(f);
                }
                Console.WriteLine("  " + name + ": " + w + " x " + h + ", stage '" + stage + "'" +
                                  (steps.Length > 0 ? ", " + string.Join("; ", steps) : "") +
                                  " (" + new FileInfo(jpg).Length / 1024 + " KB)" + (host == null ? " - no preview host in this build" : ""));
            }
            finally
            {
                try { window.Close(); } catch (Exception) { }
                Settle(50);
            }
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
