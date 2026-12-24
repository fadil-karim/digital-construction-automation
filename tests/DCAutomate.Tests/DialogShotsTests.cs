using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The pictures the build server takes of the dialogs that open without
    /// Revit (tests/DCAutomate.UiSmoke/dialogs.txt). A dialog ignores a step
    /// it does not know, and one that names something its made-up model does
    /// not have: right for a dialog, and a picture of nothing in particular
    /// for a list of pictures. So the list is read here - the window is one
    /// that can be opened so, the stage is one it has, and every step does
    /// something.
    /// </summary>
    public class DialogShotsTests
    {
        private sealed class Shot
        {
            public string Name, Window, Stage, Size;
            public List<string> Steps = new List<string>();
        }

        private static string Root(params string[] parts)
        {
            return Path.Combine(new[] { FrameworkCoreTests.RepoRoot() }.Concat(parts).ToArray());
        }

        private static List<Shot> Shots()
        {
            var shots = new List<Shot>();
            foreach (string raw in File.ReadAllLines(Root("tests", "DCAutomate.UiSmoke", "dialogs.txt")))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] parts = line.Split('|').Select(p => p.Trim()).ToArray();
                Assert.True(parts.Length == 5, "five fields, the steps may be empty: " + line);
                var shot = new Shot { Name = parts[0], Window = parts[1], Stage = parts[2], Size = parts[3] };
                shot.Steps.AddRange(parts[4].Split(';').Select(s => s.Trim()).Where(s => s.Length > 0));
                shots.Add(shot);
            }
            return shots;
        }

        /// <summary>The names of the pictures of the PRoW Bridge window: they land in the same folder.</summary>
        private static List<string> ProwNames()
        {
            return File.ReadAllLines(Root("tests", "DCAutomate.UiSmoke", "shots.txt"))
                       .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal))
                       .Select(l => l.Split('|')[0].Trim()).ToList();
        }

        [Fact]
        public void Every_picture_has_a_name_of_its_own_and_a_size_its_dialog_can_take()
        {
            List<Shot> shots = Shots();
            Assert.NotEmpty(shots);
            Assert.Equal(shots.Count, shots.Select(s => s.Name).Distinct().Count());
            List<string> prow = ProwNames();
            foreach (Shot s in shots)
            {
                Assert.Matches("^[a-z0-9]+$", s.Name);                       // a file name, and a group in the job's log
                Assert.DoesNotContain(s.Name, prow);
                // a menu or list open on a picture is saved as name.popup1: no name may read as another's
                Assert.DoesNotContain(shots, o => o != s && o.Name.StartsWith(s.Name + ".", StringComparison.Ordinal));

                string xaml = File.ReadAllText(Root("src", "DCAutomate", "UI", s.Window + ".xaml"));
                Match least = Regex.Match(xaml, "MinWidth=\"(\\d+)\" MinHeight=\"(\\d+)\"");
                Assert.True(least.Success, s.Window + " says how small it may get");
                Match m = Regex.Match(s.Size, "^(\\d+)x(\\d+)(@(\\d+(\\.\\d+)?))?$");
                Assert.True(m.Success, s.Name + ": " + s.Size);
                Assert.True(int.Parse(m.Groups[1].Value) >= int.Parse(least.Groups[1].Value) &&
                            int.Parse(m.Groups[2].Value) >= int.Parse(least.Groups[2].Value), s.Name + " is smaller than the dialog gets");
            }
        }

        [Fact]
        public void Every_dialog_pictured_can_be_opened_without_Revit()
        {
            foreach (string window in Shots().Select(s => s.Window).Distinct())
            {
                string code = File.ReadAllText(Root("src", "DCAutomate", "UI", window + ".xaml.cs"));
                Assert.Contains("public static " + window + " Preview(string stage)", code);
                // nothing of Revit, and none of the helpers that ask it something, in the class the build server opens
                Assert.DoesNotContain("Autodesk.", code);
                Assert.DoesNotContain("Forms.", code);
                Assert.DoesNotContain("Script.", code);
                Assert.DoesNotContain("Session.", code);
                if (Shots().Any(s => s.Window == window && s.Steps.Count > 0))
                    Assert.Contains("public void Go(string step)", code);
            }
        }

        [Fact]
        public void The_dialog_of_Duplicate_and_Place_is_pictured_at_every_stage_and_every_step_does_something()
        {
            List<Shot> shots = Shots().Where(s => s.Window == "DuplicatePlaceWindow").ToList();
            Assert.True(shots.Count >= 6, "the dialog is pictured in every state worth a look");
            foreach (string stage in ViewPlace.PreviewStages) Assert.Contains(shots, s => s.Stage == stage);
            string code = File.ReadAllText(Root("src", "DCAutomate", "UI", "DuplicatePlaceWindow.xaml.cs"));
            foreach (string verb in ViewPlace.Steps) Assert.Contains("case \"" + verb + "\":", code);

            var taken = new HashSet<string>();                               // the steps the pictures take between them
            foreach (Shot shot in shots)
            {
                Assert.Contains(shot.Stage, ViewPlace.PreviewStages);
                List<ViewPlace.Source> sources;
                List<ViewPlace.Sheet> sheets;
                List<string> names;
                ViewPlace.Preview(shot.Stage, out sources, out sheets, out names);
                var plan = new ViewPlace.Plan(sources, names);
                var on = new HashSet<string>();
                Func<List<ViewPlace.Row>> rows = () => plan.Rows(sheets.Where(s => on.Contains(s.Number)));

                foreach (string step in shot.Steps)
                {
                    string at = shot.Name + ": " + step, what, arg;
                    Assert.True(ViewPlace.Step(step, out what, out arg), at);
                    taken.Add(what);
                    int row;
                    string value;
                    switch (what)
                    {
                        case "tick":
                            Assert.True(sheets.Any(s => s.Number == arg), at + " - no such sheet");
                            Assert.True(on.Add(arg), at + " - ticked already");
                            break;
                        case "untick":
                            Assert.True(on.Remove(arg), at + " - not ticked");
                            break;
                        case "detailing":
                        case "marker":
                            Assert.True(arg == "on" || arg == "off", at);
                            break;
                        case "find":
                            Assert.True(arg.Length > 0, at);
                            Assert.True(sheets.Any(s => arg.ToLowerInvariant().Split(' ').All(w => s.Label.ToLowerInvariant().Contains(w))),
                                        at + " - finds no sheet");
                            break;
                        case "name":
                        case "title":
                            Assert.True(ViewPlace.RowStep(arg, out row, out value), at);
                            Assert.True(row <= rows().Count, at + " - no such row");
                            if (what == "name") rows()[row - 1].Name = value;
                            break;
                        case "type":
                        case "template":
                        {
                            Assert.True(ViewPlace.RowStep(arg, out row, out value), at);
                            Assert.True(row <= rows().Count, at + " - no such row");
                            int n;
                            Assert.True(int.TryParse(value, out n) && n >= 1, at);
                            ViewPlace.Row r = rows()[row - 1];
                            List<string> among = what == "type" ? r.Of.Types : r.Of.TemplateChoices;
                            Assert.True(n <= among.Count, at + " - no such choice");
                            Assert.True(among[n - 1] != (what == "type" ? r.Type : r.Template), at + " - chosen already");
                            if (what == "type") r.Type = among[n - 1];
                            else r.Template = among[n - 1];
                            break;
                        }
                        case "open":
                        {
                            Match m = Regex.Match(arg, "^(type|template):(\\d+)$");
                            Assert.True(m.Success, at);
                            Assert.True(int.Parse(m.Groups[2].Value) >= 1 && int.Parse(m.Groups[2].Value) <= rows().Count, at + " - no such row");
                            break;
                        }
                        default:
                            Assert.Fail(at + " - a step this test does not know how to check");
                            break;
                    }
                }

                // what the pictures are named for is what they show
                List<string> problems = plan.Problems(rows());
                if (shot.Name == "dupclash")
                    Assert.Equal(new[] { "Two duplicates are called SECTION A-A - S-0031: every view needs a name of its own." }, problems.ToArray());
                else if (shot.Name == "dupbadname")
                    Assert.Equal(new[] { "The duplicate for S-0031 has characters Revit does not take in a view's name: \":\" and \"?\"." }, problems.ToArray());
                else Assert.Empty(problems);
                if (shot.Name == "dupstart") Assert.Empty(on);
                if (shot.Name == "dupthree") Assert.Equal("3 sheets ticked: 3 duplicates of SECTION A-A will be made, one on each.", plan.CountLine(on.Count));
                if (shot.Name == "duptwo") Assert.Equal("2 views on 2 sheets: 4 duplicates will be made, one of each view on each sheet.", plan.CountLine(on.Count));
            }
            // every step the dialog has is taken by a picture, but the one that only undoes another
            foreach (string verb in ViewPlace.Steps.Where(v => v != "untick")) Assert.Contains(verb, taken);
        }

        [Fact]
        public void The_Bridge_Builder_window_is_pictured_at_every_stage_and_every_step_does_something()
        {
            List<Shot> shots = Shots().Where(s => s.Window == "BridgeBuilderWindow").ToList();
            Assert.True(shots.Count >= 24, "the window is pictured in every state worth a look");
            foreach (string stage in BridgeBuilder.PreviewStages) Assert.Contains(shots, s => s.Stage == stage);
            // the window hands a step on to the builder behind it, which is what takes the steps here
            string code = File.ReadAllText(Root("src", "DCAutomate", "UI", "BridgeBuilderWindow.xaml.cs"));
            Assert.Contains("_b.Go(step, new Place(this));", code);
            Assert.Contains("return new BridgeBuilderWindow(null, BridgeBuilder.PreviewData(stage));", code);
            // and it can be made as small as the smallest picture of it
            Assert.Contains(shots, s => s.Size == "1000x640");

            var taken = new HashSet<string>();                               // the steps the pictures take between them
            foreach (Shot shot in shots)
            {
                Assert.Contains(shot.Stage, BridgeBuilder.PreviewStages);
                var b = new BridgeBuilder(BridgeBuilder.PreviewData(shot.Stage));
                foreach (string step in shot.Steps)
                {
                    string at = shot.Name + ": " + step, what, arg;
                    Assert.True(BridgeBuilder.Step(step, out what, out arg), at);
                    taken.Add(what);
                    Assert.True(b.Go(step), at + " - nothing there to do that with");
                    b.Settle();
                }
                bool open = b.Ring != null || b.Edit != null || b.Family != null || b.Settings != null;

                // what the pictures are named for is what they show
                switch (shot.Name)
                {
                    case "bbnew":
                    case "bbsmall":
                        Assert.False(open);
                        Assert.Equal("", b.Status);
                        Assert.False(b.CanUndo || b.CanRedo);
                        Assert.Equal("warren", b.Truss);
                        break;
                    case "bbsaved":
                    case "bbwide":
                    case "bbfine":
                        Assert.False(open);
                        Assert.Equal("North footbridge", b.Name);
                        Assert.Equal("Parapet 1400mm", b.TypeName("railing"));
                        break;
                    case "bbring":
                        Assert.StartsWith("Top chord - ", b.Ring.Hub);
                        Assert.Equal(4, b.Ring.Items.Count);
                        break;
                    case "bbplanring":
                        Assert.StartsWith("Cross beam - ", b.Ring.Hub);
                        Assert.True(b.Ring.Items.Count > 6, "the ring with the most choices");
                        break;
                    case "bbpiece":
                        Assert.Equal("Top chord piece 1", b.Ring.Hub);
                        break;
                    case "bbmenu3d":
                        Assert.StartsWith("Cross beam - ", b.Ring.Hub);
                        break;
                    case "bbfamily":
                        Assert.Equal("Top chord family", b.Family.Heading);
                        Assert.Equal(5, b.Family.Options.Count);
                        Assert.Null(b.Family.Levels);
                        break;
                    case "bbfind":
                        Assert.Equal(new[] { "CHS : 60.3x5" }, b.Family.Options.Select(o => o.Text).ToArray());
                        Assert.Equal("chs", b.Family.Find);                                // what the search box shows
                        Assert.Equal("UB : 203x133x25", b.TypeName("diagonal"));
                        break;
                    case "bbpicked":
                        Assert.Equal("CHS : 60.3x5", b.TypeName("diagonal"));
                        Assert.Equal("CHS : 60.3x5", b.Family.Current);
                        break;
                    case "bbdeck":
                        Assert.Equal("Deck family", b.Family.Heading);
                        Assert.Equal(2, b.Family.Level);
                        Assert.StartsWith("Level 2", b.Family.Levels[b.Family.Level].Text);
                        break;
                    case "bbedit":
                        Assert.Equal("2400", b.Edit.Text);
                        Assert.NotNull(b.Edit.Anchor);               // over the dimension it is for
                        break;
                    case "bbtyped":
                        Assert.False(open);
                        Assert.Equal("6", b.Tiles[1].B);
                        Assert.StartsWith("panels of 2.000 m", b.Tiles[1].Text);
                        break;
                    case "bbsplitbox":
                        Assert.Equal("metres", b.Edit.Title);
                        Assert.Null(b.Edit.Anchor);                  // where the ring was
                        break;
                    case "bbsplit":
                        Assert.Equal("Undo top chord pieces (Ctrl+Z)", b.UndoTitle);
                        Assert.Equal("", b.Status);
                        break;
                    case "bbtoolong":
                        Assert.StartsWith("Those top chord pieces add up to 30.000 m of a 11.780 m chord", b.Status);
                        Assert.False(b.CanUndo);
                        break;
                    case "bbsettings":
                    case "bbsmallset":
                        Assert.Equal(21, b.Settings.Fields.Count);
                        Assert.False(b.CanUndo);
                        break;
                    case "bbset":
                        Assert.Equal("9", b.Tiles[1].B);
                        Assert.Equal("6", b.Tiles[3].B);
                        Assert.Equal("Handrail 1100mm", b.TypeName("railing"));
                        Assert.True(b.Settings.Fields.First(f => f.Id == "sp_posts").Checked);
                        Assert.False(b.Settings.Fields.First(f => f.Id == "sp_splitx").Checked);
                        break;
                    case "bbtruss":
                        Assert.Equal("howe", b.Truss);
                        Assert.Equal("Footbridge 7", b.Name);
                        break;
                    case "bbundo":
                        Assert.Equal("pratt", b.Truss);
                        Assert.Equal("Undone: truss type.", b.Status);
                        Assert.True(b.CanUndo && b.CanRedo);
                        break;
                    case "bbredo":
                        Assert.Equal("Redone: truss type.", b.Status);
                        Assert.True(b.CanUndo && !b.CanRedo);
                        break;
                    case "bbdefaults":
                        Assert.Equal("pratt", b.Truss);                // the design it was opened on, not pyMEP's defaults
                        break;
                    case "bbmirror":
                        Assert.True(b.MirrorSpanOn && b.MirrorAcrossOn);
                        break;
                    case "bbunder":
                        Assert.Equal(-30.0, b.Cam.El);
                        break;
                    case "bbside":
                        Assert.Equal(0.0, b.Cam.El);
                        Assert.Equal(0.0, b.Cam.Az);
                        break;
                    case "bborbit":
                        Assert.NotEqual(-35.0, b.Cam.Az);
                        Assert.False(open);
                        break;
                    case "bbhover":
                        Assert.StartsWith("Top chord ", b.Info3d);
                        Assert.Equal("pointer", b.Cursor3d);
                        break;
                    case "bbselect":
                        Assert.StartsWith("diagonal:", b.Selected);
                        Assert.Null(b.Ring);
                        break;
                    case "bbtidy":
                        Assert.False(open);
                        Assert.False(b.CanUndo);
                        break;
                    case "bbempty":
                        Assert.True(b.StatusWarn);
                        Assert.StartsWith("The model gave no structural framing types or floor types", b.Status);
                        Assert.True(b.LaidOut);
                        break;
                    case "bbbroken":
                        Assert.False(b.LaidOut);
                        Assert.StartsWith("Cannot lay out: ", b.Status);
                        Assert.Empty(b.Elev.Nodes);
                        break;
                    default:
                        Assert.Fail(shot.Name + " - a picture this test does not know what to look for in");
                        break;
                }
            }
            // every step the builder has is taken by a picture
            foreach (string verb in BridgeBuilder.Steps) Assert.Contains(verb, taken);
        }

        [Fact]
        public void The_Settings_window_is_pictured_on_every_page_and_every_step_does_something()
        {
            List<Shot> shots = Shots().Where(s => s.Window == "SettingsWindow").ToList();
            Assert.True(shots.Count >= 8, "the panels page in every state worth a look, and the other pages once");
            foreach (string stage in PanelsPage.PreviewStages) Assert.Contains(shots, s => s.Stage == stage);
            string code = File.ReadAllText(Root("src", "DCAutomate", "UI", "SettingsWindow.xaml.cs"));
            foreach (string verb in PanelsPage.Steps) Assert.Contains("case \"" + verb + "\":", code);

            // the pages, as the list on the window's left names them
            string xaml = File.ReadAllText(Root("src", "DCAutomate", "UI", "SettingsWindow.xaml"));
            List<string> pages = Regex.Matches(xaml, "<ListBoxItem Content=\"([^\"]+)\"/>").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(6, pages.Count);
            const string panelsPage = "Ribbon Panels";
            Assert.Equal(panelsPage, pages.Last());

            var taken = new HashSet<string>();                               // the steps the pictures take between them
            var looked = new HashSet<string>();                              // the pages they end on
            var chosen = new HashSet<string>();                              // the presets they end on
            foreach (Shot shot in shots)
            {
                Assert.Contains(shot.Stage, PanelsPage.PreviewStages);
                var shown = new HashSet<string>(RibbonPanels.HIDEABLE_PANELS.Except(PanelsPage.PreviewHidden(shot.Stage)));
                string page = pages[0];                                      // the window opens on its first page
                foreach (string step in shot.Steps)
                {
                    string at = shot.Name + ": " + step, what, arg;
                    Assert.True(PanelsPage.Step(step, out what, out arg), at);
                    taken.Add(what);
                    switch (what)
                    {
                        case "page":
                            Assert.True(pages.Contains(arg), at + " - no such page");
                            Assert.True(arg != page, at + " - on that page already");
                            page = arg;
                            break;
                        case "preset":
                        {
                            PanelsPage.Preset preset = PanelsPage.Find(arg);
                            Assert.True(preset != null, at + " - no such preset");
                            Assert.True(page == panelsPage, at + " - the presets are on another page");
                            Assert.False(ReferenceEquals(PanelsPage.PresetOf(shown), preset), at + " - chosen already");
                            shown = new HashSet<string>(preset.Panels);
                            break;
                        }
                        case "tick":
                            Assert.True(RibbonPanels.HIDEABLE_PANELS.Contains(arg), at + " - no such panel");
                            Assert.True(page == panelsPage, at + " - the ticks are on another page");
                            Assert.True(shown.Add(arg), at + " - ticked already");
                            break;
                        case "untick":
                            Assert.True(page == panelsPage, at + " - the ticks are on another page");
                            Assert.True(shown.Remove(arg), at + " - not ticked");
                            break;
                        default:
                            Assert.Fail(at + " - a step this test does not know how to check");
                            break;
                    }
                }
                looked.Add(page);
                PanelsPage.Preset ends = PanelsPage.PresetOf(shown);
                if (ends != null && page == panelsPage) chosen.Add(ends.Name);

                // what the pictures are named for is what they show
                if (shot.Name == "setpanels") Assert.Equal("All " + RibbonPanels.HIDEABLE_PANELS.Length + " panels shown.", PanelsPage.Line(shown));
                if (shot.Name == "setbridges") Assert.StartsWith("Bridges preset: ", PanelsPage.Line(shown));
                if (shot.Name == "setown" || shot.Name == "setsaved") Assert.StartsWith("Your own selection: ", PanelsPage.Line(shown));
                if (shot.Name == "setsaved") Assert.Equal(new[] { "page:" + panelsPage }, shot.Steps.ToArray());
            }
            // every step the window has is taken by a picture, and every page is looked at: the window
            // was taken off Revit as a whole, not only the page that changed
            foreach (string verb in PanelsPage.Steps) Assert.Contains(verb, taken);
            foreach (string page in pages) Assert.Contains(page, looked);
            // the presets asked for by name are each seen chosen, with every panel back as well
            foreach (string preset in new[] { PanelsPage.ALL, "Data centres", "Bridges", "Building structures" }) Assert.Contains(preset, chosen);
        }

        // ------------------------------------------------------------------
        // the product's name in a window's own text
        // ------------------------------------------------------------------
        //
        // A layout keeps pyMEP's wording and Wpf.Setup brings the name up to
        // date in one pass over the window. Up to v1.16 that pass ended at
        // the first text block it changed: the change threw in the loop it
        // was made in, and Setup swallows what the pass throws. The Settings
        // window was the one layout with more to change after that point, so
        // its Ribbon Panels page said "the pyMEP tab" - found on the first
        // picture ever taken of it. No window can be opened here; these read
        // the code, and the picture run holds the pictured windows to it.

        [Fact]
        public void The_pass_that_brings_the_name_up_to_date_does_not_end_at_the_first_text_it_changes()
        {
            string code = File.ReadAllText(Root("src", "DCAutomate", "Framework", "Wpf.cs"));
            // a run's new text changes the collection it stands in, and a loop over that collection throws at its next step
            foreach (string live in new[] { "in inlines)", "in tb.Inlines)", "in span.Inlines)", ".Inlines.Count" }) Assert.DoesNotContain(live, code);
            Assert.Contains("var copy = new List<Inline>(tb.Inlines);", code);
            Assert.Contains("RebrandInlines(new List<Inline>(span.Inlines));", code);
            // a block given its text as Text="..." is changed through Text: the property then agrees with what is shown
            Assert.Contains("if (Stale(tb.Text)) tb.Text = Brand.Text(tb.Text);", code);
            Assert.DoesNotContain("foreach (object child in LogicalTreeHelper.GetChildren(node))", code);
            Assert.Contains("foreach (object child in LogicalTreeHelper.GetChildren(node).Cast<object>().ToList())", code);

            // a picture is failed by a window that still names the product the old way, by the add-in's own rule
            string pictures = File.ReadAllText(Root("tests", "DCAutomate.UiSmoke", "Pictures.cs"));
            Assert.Contains("List<string> old = OldNames(window, windowType);", pictures);
            Assert.Contains("windowType.Assembly.GetType(\"DCAutomate.Core.Brand\", false)", pictures);
            // and before that, the check and the pass are tried on a window the run makes itself
            Assert.Contains("try { ProveOldNames(addin); }", pictures);
            Assert.Contains("addin.GetType(\"DCAutomate.Framework.Wpf\", false)", pictures);
            Assert.Contains("public static void Rebrand(DependencyObject root)", code);
            Assert.NotNull(typeof(Brand).GetMethod("Text", new[] { typeof(string) }));
            Assert.Equal("DCAutomate.Core.Brand", typeof(Brand).FullName);
        }

        [Fact]
        public void Every_text_of_a_layout_that_names_the_product_stands_where_the_pass_looks()
        {
            // what Wpf.Rebrand reads: a window's caption, a text block's text and its runs, the content of a
            // control, a heading, a tooltip. A text box is left alone - what stands in it is the user's.
            int layouts = 0, named = 0;
            var settings = new List<string>();
            foreach (string path in Directory.GetFiles(Root("src", "DCAutomate", "UI"), "*.xaml").OrderBy(f => f, StringComparer.Ordinal))
            {
                layouts++;
                string xaml = File.ReadAllText(path);
                foreach (Match element in Regex.Matches(xaml, @"<([A-Za-z][\w:.]*)((?:\s+[\w:.]+=""[^""]*"")*)\s*/?>"))
                {
                    string tag = element.Groups[1].Value;
                    foreach (Match attribute in Regex.Matches(element.Groups[2].Value, @"([\w:.]+)=""([^""]*)"""))
                    {
                        string name = attribute.Groups[1].Value;
                        string value = System.Net.WebUtility.HtmlDecode(attribute.Groups[2].Value);
                        if (Brand.Text(value) == value) continue;
                        named++;
                        bool looked = name == "Title" ? tag == "Window"
                                    : name == "Text" ? tag == "TextBlock" || tag == "Run"
                                    : name == "Content" || name == "Header" || name == "ToolTip";
                        Assert.True(looked, Path.GetFileName(path) + ": <" + tag + " " + name + "=\"" + value + "\"> names the product where the pass does not look");
                        if (Path.GetFileName(path) == "SettingsWindow.xaml") settings.Add(Brand.Text(value));
                    }
                }
                // text between tags would be a run of its own: none of the layouts has the name there
                foreach (Match between in Regex.Matches(xaml, @">([^<>]+)<"))
                {
                    string value = System.Net.WebUtility.HtmlDecode(between.Groups[1].Value);
                    Assert.True(Brand.Text(value) == value, Path.GetFileName(path) + ": the text '" + value.Trim() + "' names the product between tags");
                }
            }
            Assert.True(layouts >= 41, layouts + " layouts");
            Assert.True(named >= 11, named + " texts name the product");
            // the window with the most of them, and the two the pass never reached
            Assert.Contains("DCAutomate Settings", settings);
            Assert.Contains("Panels shown on the DCAutomate tab", settings);
            Assert.Contains(settings, t => t.StartsWith("Untick a panel to HIDE it from the DCAutomate tab.", StringComparison.Ordinal) &&
                                           t.Contains("pyMEP_settings.json") && t.EndsWith("The DCAutomate setup panel itself cannot be hidden.", StringComparison.Ordinal));
        }
    }
}
