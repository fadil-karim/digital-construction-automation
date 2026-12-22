using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shapes;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge window - the Export page: the markups of the sheet in
    /// front as a DXF file (the whole sheet, one view at its own scale, an
    /// area dragged on the sheet) or of every sheet into a folder, their
    /// words as a list, the hatches as a pattern file. None of it needs a
    /// model; ProwDxf and ProwExport write the files.
    /// </summary>
    public partial class ProwBridgeWindow
    {
        /// <summary>The layers and region layers left out of an export; kept from sheet to sheet.</summary>
        private HashSet<string> _exOff;
        /// <summary>"sheet", "view", "area" or "all".</summary>
        private string _exScope = "sheet";
        private string _exView;
        /// <summary>The area dragged and the base point picked for it, in page points; null for none.</summary>
        private double[] _exArea, _exBase;
        private double _exScale = 1;
        private string _lastFolder;

        private string _layersSig, _offGiven;
        private Dictionary<string, CheckBox> _layerTicks;

        // ---------------------------------------------------------------- what the page shows

        /// <summary>Another sheet in front: its views to choose from, no area, its own scale.</summary>
        private void ResetExport()
        {
            _exArea = null;
            _exBase = null;
            _exView = null;
            _layersSig = null;
            _filling = true;
            try
            {
                CmbView.Items.Clear();
                if (_sheet != null)
                    foreach (ProwBoard.View v in _sheet.Views)
                        CmbView.Items.Add(new ComboBoxItem { Content = v.Title + ScaleOf(v.Scale), Tag = v.Id });
                _exScale = _info != null && _info.Scale.HasValue && _info.Scale.Value >= 1 ? _info.Scale.Value : 1;
                TxtScale.Text = _exScale.ToString("0.##", CultureInfo.InvariantCulture);
                if (TxtExportMsg != null)
                {
                    TxtExportMsg.Text = "";
                    TxtExportMsg.Visibility = Visibility.Collapsed;
                }
            }
            finally { _filling = false; }
            if (_exScope == "view")
            {
                ProwBoard.View first = _sheet != null ? _sheet.Views.FirstOrDefault() : null;
                if (first == null) _exScope = "sheet";
                else SelectExportView(first.Id);
            }
        }

        private static string ScaleOf(double? scale)
        {
            return scale.HasValue && scale.Value >= 1 ? "  \u00b7  1:" + scale.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";
        }

        private ProwBoard.View ExportView()
        {
            return _sheet != null && _exView != null ? _sheet.Views.FirstOrDefault(v => v.Id == _exView) : null;
        }

        private void SelectExportView(string id)
        {
            _exView = id;
            _filling = true;
            try
            {
                foreach (object o in CmbView.Items)
                {
                    var item = o as ComboBoxItem;
                    if (item != null && (item.Tag as string) == id) CmbView.SelectedItem = item;
                }
            }
            finally { _filling = false; }
        }

        /// <summary>A view to export: what lies in it, at its own scale, from its base point.</summary>
        private void ChooseExportView(string id, bool zoom)
        {
            ProwBoard.View v = _sheet != null ? _sheet.Views.FirstOrDefault(x => x.Id == id) : null;
            if (v == null) return;
            EndModes();
            _exScope = "view";
            SelectExportView(id);
            if (zoom && v.Rect != null) _canvas.ZoomTo(ProwView.Around(v.Rect, 0.05));
            RefreshExport();
        }

        private void SetScope(string scope)
        {
            EndModes();
            if (scope == "view")
            {
                ProwBoard.View v = ExportView() ?? (_sheet != null ? _sheet.Views.FirstOrDefault() : null);
                if (v == null)
                {
                    _exScope = "sheet";
                    RefreshExport();
                    return;
                }
                ChooseExportView(v.Id, true);
                return;
            }
            _exScope = scope == "area" || scope == "all" ? scope : "sheet";
            if (_exScope == "area" && _exArea == null && _sheet != null) BeginArea();
            RefreshExport();
        }

        private void BeginArea()
        {
            if (_info == null) return;
            EndModes();
            _exScope = "area";
            _mode = "area";
            _canvas.Begin(ProwCanvas.Tool.Area, 1);
            ShowModeBar();
        }

        private void BeginBase()
        {
            if (_info == null) return;
            EndModes();
            _exScope = "area";
            _mode = "base";
            _canvas.Begin(ProwCanvas.Tool.BasePoint, 1);
            ShowModeBar();
        }

        /// <summary>A box was dragged on the sheet: the area of the export.</summary>
        private void AreaDragged(double[] rect)
        {
            if (_mode != "area" || rect == null || rect.Length < 4) return;
            _exArea = new[] { Math.Min(rect[0], rect[2]), Math.Min(rect[1], rect[3]), Math.Max(rect[0], rect[2]), Math.Max(rect[1], rect[3]) };
            _exScope = "area";
            EndModes();
            RefreshExport();
        }

        /// <summary>A point was clicked on the sheet: 0,0 of the export.</summary>
        private void BaseClicked(double[] point)
        {
            if (_mode != "base" || point == null || point.Length < 2) return;
            _exBase = new[] { point[0], point[1] };
            EndModes();
            RefreshExport();
        }

        private void RefreshExport()
        {
            if (_page != "export" || _info == null) return;
            string scope = _exScope ?? "sheet";
            int views = _sheet != null ? _sheet.Views.Count : 0;
            ProwBoard.View v = scope == "view" ? ExportView() : null;
            if (scope == "view" && v == null) scope = _exScope = "sheet";

            TxtExportSheet.Text = _info.Id + "  \u00b7  " + _info.Title;
            (scope == "view" ? RadView : scope == "area" ? RadArea : scope == "all" ? RadAll : RadSheet).IsChecked = true;
            RadView.IsEnabled = views > 0;
            CmbView.IsEnabled = views > 0;
            RadArea.IsEnabled = _sheet != null;
            PanelArea.IsEnabled = _sheet != null;
            TxtViewInfo.Text = views == 0 ? "This sheet has no views of its own."
                             : v == null ? "Pick a view to export it at its own scale, with 0,0 at its base point."
                             : ((v.Note ?? "") + (string.IsNullOrEmpty(v.Frame) ? "" : " Origin: " + v.Frame + ".")).Trim();
            TxtAreaInfo.Text = ProwView.AreaText(_exArea);
            TxtBaseInfo.Text = ProwView.BaseText(_info, _exBase);
            BtnBaseClear.IsEnabled = _exBase != null;
            RefreshLayers();

            string sum;
            bool can;
            if (scope == "all")
            {
                int n = _board.Sheets.Count(s => s.N > 0);
                sum = ProwStatus.Count(n, "sheet") + " with markups, a file each: the size it is on paper, 0,0 at the sheet's bottom-left corner.";
                can = n > 0;
            }
            else if (_sheet == null)
            {
                sum = _sheetProblem ?? "The markups of this sheet could not be read.";
                can = false;
            }
            else if (scope == "area" && _exArea == null)
            {
                sum = ProwView.AreaText(null);
                can = false;
            }
            else
            {
                double[] area = v != null ? v.Rect : scope == "area" ? _exArea : null;
                double scale = v != null ? (v.Scale ?? 1) : scope == "area" ? _exScale : 1;
                bool picked = v != null ? v.Base != null : scope == "area" && _exBase != null;
                ProwView.ExportCount c = ProwView.Count(_sheet, _scan.Choices, _exOff, area);
                sum = ProwView.ExportSummary(c, scale, picked, area != null, v != null);
                can = c.Any;
            }
            TxtExportSum.Text = sum;
            BtnExportDxf.IsEnabled = can;
            BtnExportDxf.Content = scope == "all" ? "Save every sheet into a folder\u2026" : "Save the DXF file\u2026";
            ExportToCanvas();
        }

        /// <summary>What the sheet shows of the export: the layers left out dimmed, the area, the base point.</summary>
        private void ExportToCanvas()
        {
            if (_exOff == null) return;
            string scope = _exScope ?? "sheet";
            ProwBoard.View v = scope == "view" ? ExportView() : null;
            double[] area = v != null ? v.Rect : scope == "area" ? _exArea : null;
            double[] point = v != null ? v.Base : scope == "area" ? _exBase : null;
            string off = string.Join("|", _exOff.OrderBy(x => x, StringComparer.Ordinal));
            if (off != _offGiven)
            {
                _offGiven = off;
                _canvas.SetOff(new HashSet<string>(_exOff, StringComparer.Ordinal));
            }
            if (!ReferenceEquals(_canvas.Area, area)) _canvas.Area = area;
            if (!ReferenceEquals(_canvas.BasePoint, point)) _canvas.BasePoint = point;
        }

        // ---------------------------------------------------------------- layers

        private void RefreshLayers()
        {
            Dictionary<string, int> counts = ProwView.LayerCounts(_sheet, _scan.Choices);
            var sig = new StringBuilder(_sheetId ?? "");
            foreach (KeyValuePair<string, int> c in counts.OrderBy(x => x.Key, StringComparer.Ordinal)) sig.Append('|').Append(c.Key).Append('=').Append(c.Value);
            if (sig.ToString() != _layersSig)
            {
                _layersSig = sig.ToString();
                _layerTicks = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
                PanelLayers.Children.Clear();
                foreach (ProwBoard.Layer layer in ProwBoard.Layers)
                {
                    int n;
                    counts.TryGetValue(layer.Id, out n);
                    PanelLayers.Children.Add(LayerTick(layer.Id, layer.Name, layer.Colour, n, 0));
                    if (layer.Id != "MK-HATCH" || _sheet == null) continue;
                    foreach (string region in _sheet.Regions)
                    {
                        counts.TryGetValue(region, out n);
                        PanelLayers.Children.Add(LayerTick(region, ProwView.RegionName(region), null, n, 22));
                    }
                }
            }
            if (_layerTicks == null) return;
            bool regions = !_exOff.Contains("MK-HATCH");
            foreach (KeyValuePair<string, CheckBox> tick in _layerTicks)
            {
                tick.Value.IsChecked = !_exOff.Contains(tick.Key);
                if (tick.Key.StartsWith("MK-REGION-", StringComparison.Ordinal)) tick.Value.IsEnabled = regions;
            }
        }

        private CheckBox LayerTick(string id, string name, string colour, int count, double indent)
        {
            var line = new DockPanel { LastChildFill = true };
            TextBlock n = ProwUi.Text(ProwUi.N(count), 11, ProwUi.Faint);
            n.TextWrapping = TextWrapping.NoWrap;
            n.Margin = new Thickness(8, 1, 0, 0);
            DockPanel.SetDock(n, Dock.Right);
            line.Children.Add(n);
            if (colour != null)
            {
                var swatch = new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = ProwUi.Brush(colour), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(swatch, Dock.Left);
                line.Children.Add(swatch);
            }
            line.Children.Add(ProwUi.Text(name, 12));
            var tick = new CheckBox
            {
                Content = line, Margin = new Thickness(indent, 3, 0, 0), Opacity = count == 0 ? 0.55 : 1,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ProwUi.Tip(tick, id);
            tick.Click += (s, e) => Guard(() =>
            {
                if (tick.IsChecked == true) _exOff.Remove(id);
                else _exOff.Add(id);
                RefreshExport();
            });
            _layerTicks[id] = tick;
            return tick;
        }

        // ---------------------------------------------------------------- the page's controls

        private void on_scope(object sender, RoutedEventArgs e)
        {
            Guard(() => SetScope(RadView.IsChecked == true ? "view" : RadArea.IsChecked == true ? "area" : RadAll.IsChecked == true ? "all" : "sheet"));
        }

        private void on_export_view(object sender, SelectionChangedEventArgs e)
        {
            if (_filling) return;
            Guard(() =>
            {
                var item = CmbView.SelectedItem as ComboBoxItem;
                string id = item != null ? item.Tag as string : null;
                if (id != null) ChooseExportView(id, true);
            });
        }

        private void on_area(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                BeginArea();
                RefreshExport();
            });
        }

        private void on_base(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                BeginBase();
                RefreshExport();
            });
        }

        private void on_base_clear(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                EndModes();
                _exBase = null;
                RefreshExport();
            });
        }

        private void on_scale(object sender, TextChangedEventArgs e)
        {
            if (_filling) return;
            Guard(() =>
            {
                double n;
                string text = (TxtScale.Text ?? "").Trim().Replace(',', '.');
                _exScale = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && n >= 1 && n < 1e6 ? n : 1;
                RefreshExport();
            });
        }

        private void on_export_option(object sender, RoutedEventArgs e)
        {
            Guard(RefreshExport);
        }

        private void on_layers_all(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                _exOff.Clear();
                RefreshExport();
            });
        }

        private void on_layers_usual(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                _exOff = ProwView.DefaultOff();
                RefreshExport();
            });
        }

        /// <summary>The steps of Go that are about the export page.</summary>
        private void StepExport(string what, string arg)
        {
            string low = arg.ToLowerInvariant();
            if (_page != "export") ShowPage("export");
            if (_info == null) return;
            switch (what)
            {
                case "scope":
                    if (low == "sheet" || low == "view" || low == "area" || low == "all") SetScope(low);
                    break;
                case "exportview":
                    ChooseExportView(arg, true);
                    break;
                case "area":
                {
                    double[] n = Numbers(arg, 4);
                    if (n == null || _sheet == null) return;
                    double[] a = ProwBoard.FromPage(_info, new Prow.P(n[0], n[1])), b = ProwBoard.FromPage(_info, new Prow.P(n[2], n[3]));
                    EndModes();
                    _exArea = new[] { Math.Min(a[0], b[0]), Math.Min(a[1], b[1]), Math.Max(a[0], b[0]), Math.Max(a[1], b[1]) };
                    _exScope = "area";
                    RefreshExport();
                    break;
                }
                case "base":
                {
                    double[] n = Numbers(arg, 2);
                    if (n == null && low != "corner") return;
                    EndModes();
                    _exBase = n == null ? null : ProwBoard.FromPage(_info, new Prow.P(n[0], n[1]));
                    RefreshExport();
                    break;
                }
                case "scale":
                {
                    double n;
                    if (!double.TryParse(low, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || n < 1 || n >= 1e6) return;
                    _exScale = n;
                    _filling = true;
                    try { TxtScale.Text = n.ToString("0.##", CultureInfo.InvariantCulture); }
                    finally { _filling = false; }
                    RefreshExport();
                    break;
                }
                case "layer":
                {
                    int eq = arg.LastIndexOf('=');
                    if (eq <= 0) return;
                    string id = arg.Substring(0, eq).Trim().ToUpperInvariant(), say = arg.Substring(eq + 1).Trim().ToLowerInvariant();
                    if (!id.StartsWith("MK-", StringComparison.Ordinal) || (say != "on" && say != "off")) return;
                    if (say == "on") _exOff.Remove(id);
                    else _exOff.Add(id);
                    RefreshExport();
                    break;
                }
            }
        }

        // ---------------------------------------------------------------- saving

        private void ExportSay(string text, bool ok = true, List<string> report = null)
        {
            TxtExportMsg.Text = text ?? "";
            TxtExportMsg.Foreground = ProwUi.Brush(ok ? ProwUi.Ink : ProwUi.Red);
            TxtExportMsg.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;      // it takes no room under the buttons while it says nothing
            Say(text, ok, report, "the export");
        }

        /// <summary>Where a save dialog opens: where the last file went, else the model's exports folder, else Documents.</summary>
        private string StartFolder()
        {
            try
            {
                if (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) return _lastFolder;
            }
            catch (Exception) { }
            try
            {
                // the folder every other tool of the add-in exports to; a made-up model has none
                if (_host != null && _host.Live && _scan.HasModel && !string.IsNullOrEmpty(_scan.Model))
                {
                    string folder = Config.GetExportFolder(_scan.Model);
                    if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) return folder;
                }
            }
            catch (Exception) { }
            try { return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }
            catch (Exception) { return null; }
        }

        /// <summary>Ask where a file is to go; null where nobody said.</summary>
        private string AskFile(string name, string what, string extension)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "PRoW Bridge - " + what,
                FileName = name,
                DefaultExt = "." + extension,
                AddExtension = true,
                OverwritePrompt = true,
                Filter = what + " (*." + extension + ")|*." + extension + "|All files (*.*)|*.*",
            };
            string folder = StartFolder();
            if (!string.IsNullOrEmpty(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(this) != true) return null;
            try { _lastFolder = System.IO.Path.GetDirectoryName(dialog.FileName); } catch (Exception) { }
            return dialog.FileName;
        }

        private sealed class OwnerHandle : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; set; }
        }

        private string AskFolder(string title)
        {
            IntPtr handle = IntPtr.Zero;
            try { handle = new WindowInteropHelper(this).Handle; } catch (Exception) { }
            string folder;
            try
            {
                folder = FolderPicker.Show(handle, title);
            }
            catch (Exception)
            {
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dialog.Description = title;
                    string start = StartFolder();
                    if (!string.IsNullOrEmpty(start)) dialog.SelectedPath = start;
                    folder = dialog.ShowDialog(new OwnerHandle { Handle = handle }) == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
                }
            }
            if (!string.IsNullOrEmpty(folder)) _lastFolder = folder;
            return string.IsNullOrEmpty(folder) ? null : folder;
        }

        private static void Write(string path, string text)
        {
            // as the dashboard saved them: UTF-8, no mark of its own (the text list brings the one it wants)
            File.WriteAllText(path, text ?? "", new UTF8Encoding(false));
        }

        /// <summary>The options of the export as the page has them now; null, with why, where there is nothing to export yet.</summary>
        private ProwDxf.Options OptionsNow(out string problem)
        {
            problem = null;
            if (_sheet == null)
            {
                problem = _sheetProblem ?? "The markups of this sheet could not be read.";
                return null;
            }
            ProwDxf.Options o;
            string scope = _exScope ?? "sheet";
            if (scope == "view")
            {
                ProwBoard.View v = ExportView();
                if (v == null)
                {
                    problem = "Pick the view to export first.";
                    return null;
                }
                o = ProwDxf.ForView(_sheet, v);
            }
            else if (scope == "area")
            {
                if (_exArea == null)
                {
                    problem = ProwView.AreaText(null);
                    return null;
                }
                // a box and a point given by hand are kept as the dashboard kept them: to two and three decimals
                o = ProwDxf.ForSheet(_sheet);
                o.Area = ProwDxf.Area(_exArea[0], _exArea[1], _exArea[2], _exArea[3]);
                o.Scale = ProwDxf.Scale(_exScale);
                if (_exBase != null)
                {
                    double[] at = ProwDxf.BasePoint(_sheet, _exBase[0], _exBase[1], 0, null);       // the window has snapped it already
                    o.BaseX = at[0];
                    o.BaseY = at[1];
                }
            }
            else o = ProwDxf.ForSheet(_sheet);
            o.CapHeight = RadEm.IsChecked != true;
            o.Off = new HashSet<string>(_exOff, StringComparer.Ordinal);
            return o;
        }

        private const string NotYet = "This build cannot write that file yet.";

        private void on_export_dxf(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                EndModes();
                try
                {
                    if ((_exScope ?? "sheet") == "all") SaveAll();
                    else SaveOne();
                }
                catch (NotImplementedException) { ExportSay(NotYet, false); }
                catch (Exception ex) { ExportSay("That could not be saved: " + ProwUi.Why(ex), false); }
            });
        }

        private void SaveOne()
        {
            string problem;
            ProwDxf.Options o = OptionsNow(out problem);
            if (o == null)
            {
                ExportSay(problem, false);
                return;
            }
            ProwDxf.Result r = ProwDxf.Build(_board, _sheet, o, _scan.Choices);
            if (r == null || r.Entities == 0 || string.IsNullOrEmpty(r.Dxf))
            {
                ExportSay("Nothing to export: every layer is switched off, or the area is empty.", false);
                return;
            }
            string path = AskFile(ProwDxf.FileName(_info, o), "DXF files", "dxf");
            if (path == null) return;
            Write(path, r.Dxf);
            ExportSay("Saved " + System.IO.Path.GetFileName(path) + ": " + ProwUi.N(r.Entities) + (r.Entities == 1 ? " entity" : " entities") + ".  " + path);
        }

        /// <summary>Every sheet with markups, each the size it is on paper, into a folder.</summary>
        private void SaveAll()
        {
            List<ProwBoard.SheetInfo> sheets = _board.Sheets.Where(s => s.N > 0).ToList();
            if (sheets.Count == 0)
            {
                ExportSay("No sheet has markups.", false);
                return;
            }
            string folder = AskFolder("Folder for the DXF files of every sheet");
            if (folder == null) return;

            var files = new List<KeyValuePair<string, ProwDxf.Result>>();
            var report = new List<string>();
            System.Windows.Input.Cursor before = System.Windows.Input.Mouse.OverrideCursor;
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            try
            {
                foreach (ProwBoard.SheetInfo info in sheets)
                {
                    ProwBoard.Sheet sheet;
                    try { sheet = _board.Sheet(info.Id); }
                    catch (Exception ex)
                    {
                        report.Add(info.Id + ": not saved, its markups could not be read (" + ProwUi.Why(ex) + ")");
                        continue;
                    }
                    ProwDxf.Options o = ProwDxf.ForSheet(sheet);
                    o.CapHeight = RadEm.IsChecked != true;
                    o.Off = new HashSet<string>(_exOff, StringComparer.Ordinal);
                    ProwDxf.Result r = ProwDxf.Build(_board, sheet, o, _scan.Choices);
                    if (r == null || r.Entities == 0 || string.IsNullOrEmpty(r.Dxf))
                    {
                        report.Add(info.Id + ": nothing to export on the layers that are on");
                        continue;
                    }
                    files.Add(new KeyValuePair<string, ProwDxf.Result>(ProwDxf.FileName(info, o), r));
                }
            }
            finally { System.Windows.Input.Mouse.OverrideCursor = before; }

            int there = files.Count(f => File.Exists(System.IO.Path.Combine(folder, f.Key)));
            if (there > 0 &&
                MessageBox.Show(this, (there == 1 ? "One of these files is" : there + " of these files are") + " in the folder already.\n\nReplace " + (there == 1 ? "it" : "them") + "?",
                                "PRoW Bridge", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            {
                ExportSay("Nothing was saved.");
                return;
            }
            int saved = 0;
            foreach (KeyValuePair<string, ProwDxf.Result> f in files)
            {
                try
                {
                    Write(System.IO.Path.Combine(folder, f.Key), f.Value.Dxf);
                    saved++;
                    report.Add(f.Key + ": " + ProwUi.N(f.Value.Entities) + (f.Value.Entities == 1 ? " entity" : " entities"));
                }
                catch (Exception ex)
                {
                    report.Add(f.Key + ": not saved (" + ProwUi.Why(ex) + ")");
                }
            }
            ExportSay("Saved " + ProwStatus.Count(saved, "DXF file") + " of " + ProwStatus.Count(sheets.Count, "sheet") + " into " + folder + ".", saved == sheets.Count, report);
        }

        private void on_export_csv(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                EndModes();
                try
                {
                    string text = ProwExport.TextList(_board, _scan.Choices, new HashSet<string>(_exOff, StringComparer.Ordinal));
                    string path = AskFile(ProwExport.TextListFile, "CSV files", "csv");
                    if (path == null) return;
                    Write(path, text);
                    ExportSay("Saved " + System.IO.Path.GetFileName(path) + ": the words of every markup of every sheet.  " + path);
                }
                catch (NotImplementedException) { ExportSay(NotYet, false); }
                catch (Exception ex) { ExportSay("That could not be saved: " + ProwUi.Why(ex), false); }
            });
        }

        private void on_export_pat(object sender, RoutedEventArgs e)
        {
            Guard(() =>
            {
                EndModes();
                SavePat(true);
            });
        }

        /// <summary>The hatches of the PDFs as a pattern file for Revit - from the export page, and from the hand-over page.</summary>
        private void SavePat(bool onExportPage)
        {
            try
            {
                string name = _board.PatFileName, text = _board.PatText;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(text))
                {
                    Told(onExportPage, "The set has no hatch patterns.", false);
                    return;
                }
                string path = AskFile(name, "Pattern files", "pat");
                if (path == null) return;
                Write(path, text);
                Told(onExportPage, "Saved " + System.IO.Path.GetFileName(path) + ": " + ProwStatus.Count(_board.Hatches.Count, "fill pattern") + " for Revit.  " + path, true);
            }
            catch (NotImplementedException) { Told(onExportPage, NotYet, false); }
            catch (Exception ex) { Told(onExportPage, "That could not be saved: " + ProwUi.Why(ex), false); }
        }

        private void Told(bool onExportPage, string text, bool ok)
        {
            if (onExportPage) ExportSay(text, ok);
            else Say(text, ok);
        }
    }
}
