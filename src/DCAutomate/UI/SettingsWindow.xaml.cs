using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// Settings - one WPF window for every setting.
    ///
    /// Layout (SettingsWindow.xaml): category sidebar on the left, the
    /// picked category's controls on the right, OK / Cancel / Apply at the
    /// bottom - nothing is written to the settings file until OK or Apply.
    ///
    /// Categories:
    ///   General       - export folder, output window auto-close
    ///   Ducts         - Build Ducts type / system names
    ///   Pipes         - placement names + the LandXML survey origin
    ///   Annotate      - label offset
    ///   Updates       - GitHub repo/token + install any released version
    ///   Ribbon Panels - which panels the tab shows: presets for kinds of
    ///                   job, and the panels under headings (PanelsPage)
    ///
    /// The window knows nothing of Revit. What needs it - a question, a
    /// folder picker, the ribbon, the running session - is asked of its
    /// host (<see cref="ISettingsHost"/>): the Settings command in Revit,
    /// and nothing at all where the build server opens the window to
    /// picture it (<see cref="Preview"/>,
    /// tests/DCAutomate.UiSmoke/dialogs.txt).
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private readonly ISettingsHost _host;
        private List<string> _versions = new List<string>();
        private List<KeyValuePair<CheckBox, string>> _panelBoxes;
        private readonly List<ToggleButton> _presetButtons = new List<ToggleButton>();
        /// <summary>Many ticks are being set at once (a preset, the saved state): the page catches up after the last.</summary>
        private bool _ticking;

        public SettingsWindow(ISettingsHost host)
        {
            InitializeComponent();
            _host = host;
            Wpf.Setup(this, setOwner: host.Live);
            LoadState();
            CatList.SelectedIndex = 0;
        }

        // ------------------------------------------------------------------
        // state <-> controls
        // ------------------------------------------------------------------

        /// <summary>s.get(key, "") or ""</summary>
        private static string Text(JObj s, string key)
        {
            object v = s.Get(key);
            return Py.Truthy(v) ? Py.Str(v) : "";
        }

        private void LoadState()
        {
            JObj s = Config.LoadSettings();

            // General
            TxtExportOverride.Text = Text(s, "export_folder_override");
            ChkAutoClose.IsChecked = Config.GetAutoCloseOutput();
            ChkHideOutput.IsChecked = Config.GetHideOutput();
            RefreshActiveExport();

            // Ducts
            TxtDuctType.Text = Text(s, "duct_type_name");
            HintDuctType.Text = Py.Fmt(
                "Rectangular Revit duct type used by Build Ducts. " +
                "Blank = default: {}", Config.DEFAULT_DUCT_TYPE_NAME);
            TxtDuctSystem.Text = Text(s, "duct_system_type_name");
            HintDuctSystem.Text = Py.Fmt(
                "MEP system type assigned to built ducts. " +
                "Blank = default: {}", Config.DEFAULT_DUCT_SYSTEM_NAME);

            // Pipes
            TxtPipeType.Text = Text(s, "pipe_type_name");
            HintPipeType.Text = Py.Fmt(
                "Revit pipe type used by Place Pipes. " +
                "Blank = default: {}", Config.DEFAULT_PIPE_TYPE_NAME);
            TxtPipeSystem.Text = Text(s, "pipe_system_type_name");
            HintPipeSystem.Text = Py.Fmt(
                "Piping system type assigned to placed pipes. " +
                "Blank = default: {}", Config.DEFAULT_PIPE_SYSTEM_NAME);
            TxtPipeLevel.Text = Text(s, "pipe_host_level");
            HintPipeLevel.Text = Py.Fmt(
                "Level placed pipes are hosted on (elevations still come from " +
                "the export's Z values). Blank = default: {}",
                Config.DEFAULT_PIPE_HOST_LEVEL);
            TxtSegment.Text = Text(s, "landxml_segment_name");
            double[] lx = Config.GetLandXmlSurveyTransform();
            TxtLxE.Text = Py.Fmt("{:.4f}", lx[0]);
            TxtLxN.Text = Py.Fmt("{:.4f}", lx[1]);
            TxtLxZ.Text = Py.Fmt("{:.4f}", lx[2]);
            TxtLxRot.Text = Py.Fmt("{:.4f}", lx[3]);

            // Annotate
            TxtAnnOffset.Text = Py.Fmt("{:g}", Config.GetAnnotatePipeOffsetMm());
            HintAnnOffset.Text = Py.Fmt(
                "Perpendicular distance each auto-placed label sits from its " +
                "pipe's midpoint, in model mm. Default: {:g}",
                Config.DEFAULT_ANNOTATE_PIPE_OFFSET_MM);

            // Updates
            string local = Config.GetLocalVersion();
            TxtInstalledVer.Text = !string.IsNullOrEmpty(local) ? local : "(no version.txt)";
            TxtRepo.Text = Config.GetGitHubRepo();
            HintRepo.Text = Py.Fmt("Default: {}", Config.DEFAULT_GITHUB_REPO);
            PwdToken.Password = Config.GetGitHubToken();

            // Ribbon Panels (ticked = shown)
            HashSet<string> hidden = RibbonPanels.HiddenFromSettings(s);
            _ticking = true;
            try
            {
                foreach (KeyValuePair<CheckBox, string> box in PanelChecks())
                    box.Key.IsChecked = !hidden.Contains(box.Value);
            }
            finally { _ticking = false; }
            RefreshPanels();
        }

        /// <summary>
        /// [(checkbox, panel-title prefix)] - one box per entry of
        /// RibbonPanels.HIDEABLE_PANELS, under the headings of
        /// PanelsPage.Layout(), made the first time the page is read so a
        /// new panel needs no change here. The preset buttons are made with
        /// them.
        /// </summary>
        private List<KeyValuePair<CheckBox, string>> PanelChecks()
        {
            if (_panelBoxes == null)
            {
                var boxes = new List<KeyValuePair<CheckBox, string>>();
                PnlPanelChecks.Children.Clear();
                List<PanelsPage.Group> page = PanelsPage.Layout();
                string title = null;
                bool subs = false;
                foreach (PanelsPage.Group g in page)
                {
                    if (g.Title != title)
                    {
                        title = g.Title;
                        // a title whose groups have subtitles gets a column for them
                        subs = page.Any(o => o.Title == g.Title && o.Sub.Length > 0);
                        PnlPanelChecks.Children.Add(Heading(title, PnlPanelChecks.Children.Count == 0));
                    }
                    var row = new DockPanel { Margin = new Thickness(PANEL_INDENT, 0, 0, 0) };
                    if (subs)
                    {
                        var sub = new TextBlock
                        {
                            Text = g.Sub,
                            Width = SUB_WIDTH,
                            Foreground = SubBrush,
                            Margin = new Thickness(0, PANEL_GAP, 0, 0),
                        };
                        DockPanel.SetDock(sub, Dock.Left);
                        row.Children.Add(sub);
                    }
                    var wrap = new WrapPanel();
                    foreach (string key in g.Panels)
                    {
                        var chk = new CheckBox();
                        chk.Content = key;
                        chk.IsChecked = true;
                        chk.MinWidth = PANEL_WIDTH;
                        chk.Margin = new Thickness(0, PANEL_GAP, 6, 0);
                        IList<string> tools = null;
                        try { tools = _host.ToolsOn(key); }
                        catch (Exception) { }
                        if (tools != null && tools.Count > 0) chk.ToolTip = "On this panel: " + string.Join(", ", tools);
                        chk.Checked += on_panel_ticked;
                        chk.Unchecked += on_panel_ticked;
                        wrap.Children.Add(chk);
                        boxes.Add(new KeyValuePair<CheckBox, string>(chk, key));
                    }
                    row.Children.Add(wrap);
                    PnlPanelChecks.Children.Add(row);
                }
                _panelBoxes = boxes;

                PnlPresets.Children.Clear();
                _presetButtons.Clear();
                foreach (PanelsPage.Preset preset in PanelsPage.Presets)
                {
                    var button = new ToggleButton();
                    button.Content = preset.Name;
                    button.Tag = preset;
                    button.ToolTip = PanelsPage.Tip(preset);
                    button.Padding = new Thickness(10, 3, 10, 3);
                    button.Margin = new Thickness(0, 0, 6, 6);
                    button.Click += on_preset;
                    PnlPresets.Children.Add(button);
                    _presetButtons.Add(button);
                }
            }
            return _panelBoxes;
        }

        // four ticks in a row under a title without subtitles, three beside a subtitle, at the window's own
        // width - and with that the whole page stands in the window at the size it opens with, nothing to scroll
        private const double PANEL_INDENT = 6, PANEL_GAP = 4, PANEL_WIDTH = 140, SUB_WIDTH = 66;
        private static readonly Brush HeadBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
        private static readonly Brush SubBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        private static readonly Brush RuleBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));

        /// <summary>A title of the page: its words, and a rule to the right edge.</summary>
        private static FrameworkElement Heading(string title, bool first)
        {
            var row = new DockPanel { Margin = new Thickness(0, first ? 2 : 8, 0, 1) };
            var words = new TextBlock
            {
                Text = title,
                FontWeight = FontWeights.SemiBold,
                Foreground = HeadBrush,
                Margin = new Thickness(0, 0, 8, 0),
            };
            DockPanel.SetDock(words, Dock.Left);
            row.Children.Add(words);
            row.Children.Add(new Border { Height = 1, Background = RuleBrush, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        /// <summary>The panels ticked, as the page has them.</summary>
        private List<string> PanelsTicked()
        {
            return PanelChecks().Where(box => box.Key.IsChecked == true).Select(box => box.Value).ToList();
        }

        /// <summary>The line under the presets, and the preset the ticks make up shown as the one chosen.</summary>
        private void RefreshPanels()
        {
            if (_panelBoxes == null || TxtPreset == null) return;
            List<string> shown = PanelsTicked();
            PanelsPage.Preset now = PanelsPage.PresetOf(shown);
            foreach (ToggleButton button in _presetButtons)
                button.IsChecked = ReferenceEquals(button.Tag, now);
            TxtPreset.Text = PanelsPage.Line(shown);
        }

        /// <summary>Tick a preset's panels and untick every other - nothing is saved until OK / Apply.</summary>
        private void TickPreset(PanelsPage.Preset preset)
        {
            if (preset != null)
            {
                _ticking = true;
                try
                {
                    foreach (KeyValuePair<CheckBox, string> box in PanelChecks())
                        box.Key.IsChecked = Array.IndexOf(preset.Panels, box.Value) >= 0;
                }
                finally { _ticking = false; }
            }
            RefreshPanels();
        }

        private void on_preset(object sender, RoutedEventArgs args)
        {
            // the click has already turned the button on or off by itself: the ticks decide which one is on
            var button = sender as ToggleButton;
            TickPreset(button != null ? button.Tag as PanelsPage.Preset : null);
        }

        private void on_panel_ticked(object sender, RoutedEventArgs args)
        {
            if (!_ticking) RefreshPanels();
        }

        private void RefreshActiveExport()
        {
            string active;
            try { active = _host.HasModel ? Config.GetExportFolder(_host.ModelTitle) : "(no open document)"; }
            catch (Exception) { active = "(no open document)"; }
            TxtActiveExport.Text = Py.Fmt("Active export folder:  {}", active);
        }

        private double? ParseFloat(TextBox textbox, string what)
        {
            double value;
            if (Py.TryFloat(Py.Strip(textbox.Text ?? ""), out value)) return value;
            _host.Alert(Py.Fmt("'{}' is not a valid number for {}.", textbox.Text, what));
            return null;
        }

        /// <summary>
        /// Validate + write everything to the settings file. Returns true
        /// when saved, false when validation failed (window stays open,
        /// nothing written).
        /// </summary>
        private bool Apply()
        {
            double? lxE = ParseFloat(TxtLxE, "Easting E0");
            if (lxE == null) { CatList.SelectedIndex = 2; return false; }
            double? lxN = ParseFloat(TxtLxN, "Northing N0");
            if (lxN == null) { CatList.SelectedIndex = 2; return false; }
            double? lxZ = ParseFloat(TxtLxZ, "Base elevation Z0");
            if (lxZ == null) { CatList.SelectedIndex = 2; return false; }
            double? lxRot = ParseFloat(TxtLxRot, "Rotation");
            if (lxRot == null) { CatList.SelectedIndex = 2; return false; }
            double? annOff = ParseFloat(TxtAnnOffset, "the label offset");
            if (annOff == null || annOff.Value < 0)
            {
                if (annOff != null) _host.Alert("The label offset must be 0 or more mm.");
                CatList.SelectedIndex = 3;
                return false;
            }

            JObj s = Config.LoadSettings();
            s["export_folder_override"] = Py.Strip(TxtExportOverride.Text);
            s["auto_close_output"] = ChkAutoClose.IsChecked == true;
            s["hide_output"] = ChkHideOutput.IsChecked == true;

            s["duct_type_name"] = Py.Strip(TxtDuctType.Text);
            s["duct_system_type_name"] = Py.Strip(TxtDuctSystem.Text);

            s["pipe_type_name"] = Py.Strip(TxtPipeType.Text);
            s["pipe_system_type_name"] = Py.Strip(TxtPipeSystem.Text);
            s["pipe_host_level"] = Py.Strip(TxtPipeLevel.Text);
            s["landxml_segment_name"] = Py.Strip(TxtSegment.Text);
            s["landxml_off_e_m"] = lxE.Value;
            s["landxml_off_n_m"] = lxN.Value;
            s["landxml_off_z_m"] = lxZ.Value;
            s["landxml_rot_deg"] = lxRot.Value;

            s["annotate_pipe_offset_mm"] = annOff.Value;

            s[Config.GITHUB_REPO_KEY] = Config.NormalizeGitHubRepo(TxtRepo.Text);
            s["github_token"] = Py.Strip(PwdToken.Password);

            // in ribbon order, as the page wrote them before it had headings
            var hidden = new JArr();
            foreach (string panel in PanelsPage.Hidden(PanelsTicked())) hidden.Add(panel);
            s["hidden_panels"] = hidden;
            Config.SaveSettings(s);

            // flip the ribbon right away - startup re-applies the choice on
            // every Revit start
            try { _host.ShowPanels(hidden.OfType<string>()); }
            catch (Exception) { }

            RefreshActiveExport();
            StatusText.Text = "Saved.";
            return true;
        }

        // ------------------------------------------------------------------
        // navigation
        // ------------------------------------------------------------------
        private void on_category_changed(object sender, SelectionChangedEventArgs args)
        {
            // raised while the XAML is still loading (the pages come after the list)
            if (PanelRibbon == null) return;
            var panels = new[] { PanelGeneral, PanelDucts, PanelPipes, PanelAnnotate, PanelUpdates, PanelRibbon };
            int idx = CatList.SelectedIndex;
            for (int i = 0; i < panels.Length; i++)
                panels[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------------
        // General
        // ------------------------------------------------------------------
        private void on_browse_export(object sender, RoutedEventArgs args)
        {
            string folder = _host.PickFolder("Pick an export folder (overrides the default)");
            if (!string.IsNullOrEmpty(folder)) TxtExportOverride.Text = folder;
        }

        private void on_clear_export(object sender, RoutedEventArgs args)
        {
            TxtExportOverride.Text = "";
        }

        private void on_open_export(object sender, RoutedEventArgs args)
        {
            string path;
            try { path = _host.HasModel ? Config.GetExportFolder(_host.ModelTitle) : ""; }
            catch (Exception) { path = ""; }
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                Shell.Open(path);
            else
                _host.Alert(Py.Fmt("Folder does not exist:\n{}", !string.IsNullOrEmpty(path) ? path : "(no open document)"));
        }

        // ------------------------------------------------------------------
        // Updates
        // ------------------------------------------------------------------
        private void on_load_versions(object sender, RoutedEventArgs args)
        {
            string repo = Config.NormalizeGitHubRepo(TxtRepo.Text);
            string token = Py.Strip(PwdToken.Password);
            StatusText.Text = "Contacting GitHub...";
            try
            {
                // where the repository lives now (renamed, moved, or still
                // under the name it had before the product was renamed)
                repo = Updater.ResolveRepo(repo, token);
                _versions = Updater.ListVersions(repo, token);
            }
            catch (Exception ex)
            {
                _versions = new List<string>();
                StatusText.Text = "";
                _host.Alert(Py.Fmt(
                    "Couldn't list versions from GitHub ({}):\n\n{}\n\nIf the " +
                    "repository is private, fill in the access token above.",
                    repo, ex.Message));
                return;
            }
            string cur = Config.GetLocalVersion();
            CmbVersions.Items.Clear();
            foreach (string v in _versions)
                CmbVersions.Items.Add(v + (v == cur ? "   (installed)" : ""));
            if (_versions.Count > 0)
            {
                CmbVersions.SelectedIndex = 0;
                StatusText.Text = Py.Fmt("{} versions found.", _versions.Count);
            }
            else
            {
                StatusText.Text = "";
                _host.Alert(Py.Fmt("No tagged versions found on {}.", repo));
            }
        }

        private void on_install_version(object sender, RoutedEventArgs args)
        {
            int idx = CmbVersions.SelectedIndex;
            if (idx < 0 || idx >= _versions.Count)
            {
                _host.Alert("Click 'Load versions' and pick a version first.");
                return;
            }
            string ver = _versions[idx];
            string repo = Config.NormalizeGitHubRepo(TxtRepo.Text);
            string token = Py.Strip(PwdToken.Password);
            string cur = Config.GetLocalVersion();
            if (_host.Ask(
                    Py.Fmt("Install {} over the live add-in (currently {})?\n\n" +
                           "The current version's folder is removed after a successful " +
                           "install - every version stays reinstallable from here.",
                           ver, !string.IsNullOrEmpty(cur) ? cur : "(no version.txt)"),
                    new[] { "Install", "Cancel" },
                    "Install version") != "Install")
                return;
            StatusText.Text = Py.Fmt("Downloading {}...", ver);
            repo = Updater.ResolveRepo(repo, token);
            string zipPath = Updater.DownloadPackageZip(ver, Updater.ZipUrlFor(repo, ver), repo: repo, token: token);
            if (zipPath == null)
            {
                StatusText.Text = "";
                _host.Alert(Py.Fmt(
                    "Download of {} failed - nothing was changed.\n\nIf the " +
                    "repository is private, fill in the access token above.", ver));
                return;
            }
            Updater.DeployResult deployed;
            try
            {
                deployed = Updater.DeployZip(zipPath, year: _host.RevitYear);
            }
            catch (Exception ex)
            {
                StatusText.Text = "";
                _host.Alert(Py.Fmt("{}", ex.Message));
                return;
            }
            string newVer = !string.IsNullOrEmpty(deployed.Version) ? deployed.Version : ver;
            TxtInstalledVer.Text = newVer;
            StatusText.Text = Py.Fmt("Installed {}.", newVer);
            // accepting the install IS the go-ahead: switch this Revit
            // session over straight away so the picked version is live - no
            // second question
            Close();
            string problem = _host.SwitchTo(Updater.FindAssembly(deployed.Root, _host.RevitYear));
            if (problem != null)
                _host.Alert(Py.Fmt(
                    "Installed {}, but this Revit session could not switch to it ({})." +
                    "\n\nRestart Revit to start using it.", newVer, problem));
        }

        // ------------------------------------------------------------------
        // bottom bar
        // ------------------------------------------------------------------
        private void on_open_settings_file(object sender, RoutedEventArgs args)
        {
            if (!File.Exists(Config.ConfigFile)) Config.SaveSettings(Config.LoadSettings());
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Config.ConfigFile) { UseShellExecute = true };
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                _host.Alert(Py.Fmt("Couldn't open {}:\n{}", Config.ConfigFile, ex.Message));
            }
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            if (Apply()) Close();
        }

        private void on_apply(object sender, RoutedEventArgs args)
        {
            Apply();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Close();
        }

        // ------------------------------------------------------------------
        // a picture of the window, without Revit
        // ------------------------------------------------------------------

        /// <summary>
        /// The window with nothing behind it, for a picture of it
        /// (tests/DCAutomate.UiSmoke/dialogs.txt). The settings it shows are
        /// made up, in a folder of their own that goes when the window is
        /// closed: "fresh" - no settings file yet, every panel shown;
        /// "saved" - a file that hides panels of somebody's own choosing
        /// (PanelsPage.PreviewStages). The real settings file is neither
        /// read nor written.
        /// </summary>
        public static SettingsWindow Preview(string stage)
        {
            string home = Path.Combine(Path.GetTempPath(), "DCAutomate-settings-preview-" + Guid.NewGuid().ToString("N"));
            Config.AppDataOverride = home;
            string[] hidden = PanelsPage.PreviewHidden(stage);
            if (hidden.Length > 0)
            {
                var made = new JObj();
                made["hidden_panels"] = JArr.From(hidden);
                Config.SaveSettings(made);
            }
            var window = new SettingsWindow(new NoHost());
            window.Closed += (s, e) =>
            {
                try { if (Directory.Exists(home)) Directory.Delete(home, true); }
                catch (Exception) { }
            };
            return window;
        }

        /// <summary>
        /// Take one step, as somebody at the window would - for the pictures:
        /// "page:Ribbon Panels" (the page of that name in the list on the
        /// left), "preset:Bridges" (the button of that name), "tick:View" and
        /// "untick:View" (a panel's tick). A step that names nothing the
        /// window has does nothing (PanelsPage.Step; DialogShotsTests holds
        /// the list of pictures to that).
        /// </summary>
        public void Go(string step)
        {
            string what, arg;
            if (!PanelsPage.Step(step, out what, out arg)) return;
            switch (what)
            {
                case "page":
                    for (int i = 0; i < CatList.Items.Count; i++)
                    {
                        var item = CatList.Items[i] as ListBoxItem;
                        if (item != null && (item.Content as string) == arg) CatList.SelectedIndex = i;
                    }
                    break;
                case "preset":
                    TickPreset(PanelsPage.Find(arg));
                    break;
                case "tick":
                case "untick":
                    foreach (KeyValuePair<CheckBox, string> box in PanelChecks())
                        if (box.Value == arg) box.Key.IsChecked = what == "tick";
                    break;
            }
        }

        /// <summary>Nothing behind the window: it is asked nothing, shown nothing and changes nothing.</summary>
        private sealed class NoHost : ISettingsHost
        {
            public bool Live { get { return false; } }
            public bool HasModel { get { return false; } }
            public string ModelTitle { get { return null; } }
            public string RevitYear { get { return ""; } }
            public void Alert(string msg) { }
            public string Ask(string msg, IList<string> options, string title) { return null; }
            public string PickFolder(string title) { return null; }
            public void ShowPanels(IEnumerable<string> hidden) { }
            public IList<string> ToolsOn(string panel) { return new List<string>(); }
            public string SwitchTo(string assembly) { return "no Revit is running"; }
        }
    }
}
