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
