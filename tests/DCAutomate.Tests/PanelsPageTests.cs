using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAutomate.Core;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// Settings > Ribbon Panels as a page (PanelsPage, DCAutomate's own): the
    /// panels under their headings, the presets, and what is saved - which
    /// is still pyMEP's 'hidden_panels', in ribbon order.
    /// </summary>
    public class PanelsPageTests
    {
        private static readonly string[] All = RibbonPanels.HIDEABLE_PANELS;

        private static RibbonManifest Manifest()
        {
            return RibbonManifest.Load(Path.Combine(AppContext.BaseDirectory, "content", "ribbon.json"), Brand.Name, "v0.0.0");
        }

        /// <summary>A preset's panels in the order the page lists them.</summary>
        internal static List<string> InPageOrder(IEnumerable<string> panels)
        {
            var set = new HashSet<string>(panels, StringComparer.Ordinal);
            return PanelsPage.Layout().SelectMany(g => g.Panels).Where(set.Contains).ToList();
        }

        // ------------------------------------------------------------------ the headings

        [Fact]
        public void Every_panel_has_one_place_on_the_page()
        {
            List<string> placed = PanelsPage.Groups.SelectMany(g => g.Panels).ToList();
            Assert.Equal(placed.Count, placed.Distinct().Count());                    // no panel under two headings
            foreach (string panel in placed) Assert.Contains(panel, All);             // no heading with a panel the tab does not have
            foreach (string panel in All) Assert.Contains(panel, placed);             // a new panel is given its place
            foreach (PanelsPage.Group g in PanelsPage.Groups) Assert.NotEmpty(g.Panels);

            // so the page is the groups as they stand, with nothing left over
            List<PanelsPage.Group> page = PanelsPage.Layout();
            Assert.DoesNotContain(page, g => g.Title == PanelsPage.OTHER);
            Assert.Equal(PanelsPage.Groups.Length, page.Count);
            for (int i = 0; i < page.Count; i++)
            {
                Assert.Equal(PanelsPage.Groups[i].Title, page[i].Title);
                Assert.Equal(PanelsPage.Groups[i].Sub, page[i].Sub);
                Assert.Equal(PanelsPage.Groups[i].Panels, page[i].Panels);
            }
        }

        [Fact]
        public void The_titles_and_subtitles_are_the_ones_asked_for()
        {
            Assert.Equal(new[] { "Modelling", "Project Data", "Coordination", "Drawings" },
                         PanelsPage.Groups.Select(g => g.Title).Distinct().ToArray());
            Assert.Equal(new[] { "MEP", "Structure", "Arch", "General" },
                         PanelsPage.Groups.Where(g => g.Title == "Modelling").Select(g => g.Sub).ToArray());
            // the other titles have no subtitles
            Assert.All(PanelsPage.Groups.Where(g => g.Title != "Modelling"), g => Assert.Equal("", g.Sub));
        }

        [Fact]
        public void The_groups_of_a_title_follow_each_other()
        {
            var seen = new List<string>();
            string last = null;
            foreach (PanelsPage.Group g in PanelsPage.Groups)
            {
                if (g.Title != last) Assert.DoesNotContain(g.Title, seen);            // a title is not taken up again further down
                if (g.Title != last) seen.Add(g.Title);
                last = g.Title;
            }
            // a heading is said once: no two groups share title and subtitle
            Assert.Equal(PanelsPage.Groups.Length, PanelsPage.Groups.Select(g => g.Title + "/" + g.Sub).Distinct().Count());
            // a title has subtitles for all of its groups or for none
            foreach (IGrouping<string, PanelsPage.Group> title in PanelsPage.Groups.GroupBy(g => g.Title))
                Assert.True(title.All(g => g.Sub.Length > 0) || title.All(g => g.Sub.Length == 0), title.Key);
        }

        [Fact]
        public void A_panel_no_group_names_comes_last_under_Other()
        {
            var groups = new[]
            {
                new PanelsPage.Group("Modelling", "MEP", "Drainage", "Gone", "Networks"),
                new PanelsPage.Group("Drawings", "", "View", "Drainage"),
                new PanelsPage.Group("Empty", "", "Gone"),
            };
            var hideable = new[] { "Drainage", "Networks", "Brand New", "View", "Newer Still" };
            List<PanelsPage.Group> page = PanelsPage.Layout(groups, hideable);

            Assert.Equal(new[] { "Modelling", "Drawings", PanelsPage.OTHER }, page.Select(g => g.Title).ToArray());
            Assert.Equal(new[] { "Drainage", "Networks" }, page[0].Panels);           // a name that is no panel is left out
            Assert.Equal(new[] { "View" }, page[1].Panels);                           // a panel is listed where it stands first
            Assert.Equal(new[] { "Brand New", "Newer Still" }, page[2].Panels);       // in ribbon order
            Assert.Equal(hideable.OrderBy(p => p), page.SelectMany(g => g.Panels).OrderBy(p => p));

            Assert.Empty(PanelsPage.Layout(null, new string[0]));
        }

        // ------------------------------------------------------------------ the presets

        [Fact]
        public void Every_preset_has_a_name_a_purpose_and_panels_the_tab_has()
        {
            Assert.True(PanelsPage.Presets.Length >= 6, "data centres, bridges, building structures and some more");
            Assert.Equal(PanelsPage.Presets.Length, PanelsPage.Presets.Select(p => p.Name).Distinct().Count());
            foreach (string asked in new[] { "Data centres", "Bridges", "Building structures" })
                Assert.NotNull(PanelsPage.Find(asked));
            foreach (PanelsPage.Preset preset in PanelsPage.Presets)
            {
                Assert.False(string.IsNullOrWhiteSpace(preset.Name));
                Assert.True(preset.For.Length > 10 && preset.For.EndsWith(".", StringComparison.Ordinal), preset.Name);
                Assert.NotEmpty(preset.Panels);
                Assert.Equal(preset.Panels.Length, preset.Panels.Distinct().Count());
                foreach (string panel in preset.Panels) Assert.Contains(panel, All);
                Assert.Same(preset, PanelsPage.Find(preset.Name));
            }
            Assert.Null(PanelsPage.Find("No such preset"));
            Assert.Null(PanelsPage.Find(null));
        }

        [Fact]
        public void The_first_preset_brings_every_panel_back()
        {
            PanelsPage.Preset all = PanelsPage.Presets[0];
            Assert.Equal(PanelsPage.ALL, all.Name);
            Assert.Equal(All, PanelsPage.InRibbonOrder(all.Panels));
            Assert.Empty(PanelsPage.Hidden(all.Panels));
            // and it is the only one that does
            Assert.All(PanelsPage.Presets.Skip(1), p => Assert.NotEmpty(PanelsPage.Hidden(p.Panels)));
        }

        [Fact]
        public void No_two_presets_tick_the_same_panels()
        {
            var sets = PanelsPage.Presets.Select(p => string.Join("|", PanelsPage.InRibbonOrder(p.Panels))).ToList();
            Assert.Equal(sets.Count, sets.Distinct().Count());
            // so the preset in use can be told from the ticks alone
            foreach (PanelsPage.Preset preset in PanelsPage.Presets)
            {
                Assert.Same(preset, PanelsPage.PresetOf(preset.Panels));
                Assert.Same(preset, PanelsPage.PresetOf(preset.Panels.Reverse()));                     // in any order
                Assert.Same(preset, PanelsPage.PresetOf(preset.Panels.Concat(new[] { "No Such Panel" })));
            }
        }

        [Fact]
        public void One_tick_more_or_less_is_a_selection_of_ones_own()
        {
            foreach (PanelsPage.Preset preset in PanelsPage.Presets)
            {
                foreach (string panel in All)
                {
                    List<string> shown = preset.Panels.Contains(panel)
                        ? preset.Panels.Where(p => p != panel).ToList()
                        : preset.Panels.Concat(new[] { panel }).ToList();
                    PanelsPage.Preset now = PanelsPage.PresetOf(shown);
                    Assert.NotSame(preset, now);
                    // it may be another preset - one that differs by this very panel - and then it is exactly that one
                    if (now != null) Assert.Equal(PanelsPage.InRibbonOrder(shown), PanelsPage.InRibbonOrder(now.Panels));
                }
            }
            Assert.Null(PanelsPage.PresetOf(new string[0]));
            Assert.Null(PanelsPage.PresetOf(null));
        }

        // ------------------------------------------------------------------ what is saved

        [Fact]
        public void What_is_saved_is_the_hidden_panels_in_ribbon_order()
        {
            Assert.Empty(PanelsPage.Hidden(All));
            Assert.Equal(All, PanelsPage.Hidden(new string[0]));
            Assert.Equal(All, PanelsPage.Hidden(null));
            // whatever order the page lists the ticks in
            List<string> shown = PanelsPage.Layout().SelectMany(g => g.Panels).Where(p => p != "View" && p != "Electrical" && p != "Site").ToList();
            Assert.Equal(new[] { "Electrical", "Site", "View" }, PanelsPage.Hidden(shown).ToArray());

            foreach (PanelsPage.Preset preset in PanelsPage.Presets)
            {
                List<string> hidden = PanelsPage.Hidden(preset.Panels);
                Assert.Equal(All.Length, hidden.Count + PanelsPage.InRibbonOrder(preset.Panels).Count);
                Assert.Equal(All.Where(p => !preset.Panels.Contains(p)), hidden);

                // saved, read back and ticked again, it is the same preset
                var settings = new JObj();
                settings["hidden_panels"] = JArr.From(hidden);
                HashSet<string> read = RibbonPanels.HiddenFromSettings((JObj)Json.Parse(Json.Dumps(settings)));
                Assert.Same(preset, PanelsPage.PresetOf(All.Where(p => !read.Contains(p))));
            }
        }

        [Fact]
        public void A_hidden_panel_the_tab_no_longer_has_is_not_kept()
        {
            // the page writes the list anew from its ticks, as it always did
            var settings = (JObj)Json.Parse("{\"hidden_panels\": [\"Bridges\", \"A Panel pyMEP Had\"]}");
            HashSet<string> hidden = RibbonPanels.HiddenFromSettings(settings);
            List<string> shown = All.Where(p => !hidden.Contains(p)).ToList();
            Assert.Equal(new[] { "Bridges" }, PanelsPage.Hidden(shown).ToArray());
        }

        // ------------------------------------------------------------------ what the page says

        [Fact]
        public void The_line_under_the_buttons_says_the_preset_and_the_count()
        {
            int all = All.Length;
            Assert.Equal("All " + all + " panels shown.", PanelsPage.Line(All));
            Assert.Equal("Your own selection: none of the " + all + " panels shown.", PanelsPage.Line(new string[0]));
            Assert.Equal("Your own selection: none of the " + all + " panels shown.", PanelsPage.Line(null));
            Assert.Equal("Your own selection: 1 of " + all + " panels shown.", PanelsPage.Line(new[] { "View" }));
            foreach (PanelsPage.Preset preset in PanelsPage.Presets.Skip(1))
                Assert.Equal(preset.Name + " preset: " + preset.Panels.Length + " of " + all + " panels shown.", PanelsPage.Line(preset.Panels));
            // a panel named twice, or one the tab does not have, is not counted
            Assert.Equal("Your own selection: 2 of " + all + " panels shown.", PanelsPage.Line(new[] { "View", "Site", "View", "Nonsense" }));
        }

        [Fact]
        public void A_presets_tooltip_lists_what_it_ticks_under_the_titles()
        {
            var made = new PanelsPage.Preset("Made up", "For a test.", "View", "Struct", "Site", "Parameters", "Bridges");
            Assert.Equal("For a test.\n\n" +
                         "Modelling: Struct, Bridges, Site\n" +
                         "Project Data: Parameters\n" +
                         "Drawings: View\n\n" +
                         "Ticks 5 of " + All.Length + " panels and unticks the rest.",
                         PanelsPage.Tip(made));
            PanelsPage.Preset all = PanelsPage.Find(PanelsPage.ALL);
            Assert.Equal(all.For, PanelsPage.Tip(all));
            Assert.Equal("", PanelsPage.Tip(null));
            foreach (PanelsPage.Preset preset in PanelsPage.Presets.Skip(1))
            {
                string tip = PanelsPage.Tip(preset);
                Assert.StartsWith(preset.For + "\n\n", tip);
                foreach (string panel in preset.Panels) Assert.Contains(panel, tip);
            }
        }

        [Fact]
        public void A_ticks_tooltip_lists_the_tools_on_its_panel()
        {
            RibbonManifest manifest = Manifest();
            Assert.Equal(new[] { "Add to Pile Sequence", "Number Unmarked Piles" }, PanelsPage.Tools(manifest, "Struct").ToArray());
            Assert.Equal(new[] { "Place on Sheet", "Duplicate and Place" }, PanelsPage.Tools(manifest, "View").ToArray());
            Assert.Equal(new[] { "Lines to Pipes", "Update Pipes", "Connect Inflow to Collector", "Update Nodes" },
                         PanelsPage.Tools(manifest, "Pipe Networks").ToArray());
            // 'Networks' is not 'Pipe Networks'
            Assert.Contains("Network Settings", PanelsPage.Tools(manifest, "Networks"));
            Assert.DoesNotContain("Lines to Pipes", PanelsPage.Tools(manifest, "Networks"));

            // every panel says what is on it, and between them they hold every button but the setup panel's
            int listed = 0;
            foreach (string panel in All)
            {
                List<string> tools = PanelsPage.Tools(manifest, panel);
                Assert.NotEmpty(tools);
                Assert.All(tools, t => Assert.DoesNotContain("\n", t));
                listed += tools.Count;
            }
            RibbonPanelDef setup = manifest.Panels.Single(p => p.Setup);
            Assert.Equal(manifest.Buttons().Count(b => !ReferenceEquals(manifest.PanelOf(b), setup)), listed);

            Assert.Empty(PanelsPage.Tools(manifest, "No Such Panel"));
            Assert.Empty(PanelsPage.Tools(manifest, null));
            Assert.Empty(PanelsPage.Tools(null, "View"));
        }

        // ------------------------------------------------------------------ for the pictures

        [Fact]
        public void A_step_is_what_to_do_and_what_with()
        {
            string what, arg;
            Assert.True(PanelsPage.Step("preset:Bridges", out what, out arg));
            Assert.Equal("preset", what);
            Assert.Equal("Bridges", arg);
            Assert.True(PanelsPage.Step("  Page : Ribbon Panels ", out what, out arg));
            Assert.Equal("page", what);
            Assert.Equal("Ribbon Panels", arg);
            Assert.True(PanelsPage.Step("untick:PRoW Bridge", out what, out arg));
            Assert.Equal("PRoW Bridge", arg);

            Assert.False(PanelsPage.Step("open:type:2", out what, out arg));          // another dialog's step
            Assert.False(PanelsPage.Step("tick:", out what, out arg));
            Assert.False(PanelsPage.Step("tick", out what, out arg));
            Assert.False(PanelsPage.Step(":View", out what, out arg));
            Assert.False(PanelsPage.Step("", out what, out arg));
            Assert.False(PanelsPage.Step(null, out what, out arg));
        }

        [Fact]
        public void The_made_up_settings_for_a_picture_hide_panels_the_tab_has()
        {
            Assert.Equal(new[] { "fresh", "saved" }, PanelsPage.PreviewStages);
            Assert.Empty(PanelsPage.PreviewHidden("fresh"));
            Assert.Empty(PanelsPage.PreviewHidden("no such stage"));
            string[] hidden = PanelsPage.PreviewHidden("saved");
            Assert.NotEmpty(hidden);
            Assert.Equal(hidden.Length, hidden.Distinct().Count());
            foreach (string panel in hidden) Assert.Contains(panel, All);
            // a choice of somebody's own, not one a preset makes: the page has to show that it knows the difference
            Assert.Null(PanelsPage.PresetOf(All.Where(p => !hidden.Contains(p))));
        }

        // ------------------------------------------------------------------ the guide

        private static List<string[]> GuideTable(string header)
        {
            string[] lines = File.ReadAllLines(Path.Combine(FrameworkCoreTests.RepoRoot(), "docs", "GUIDE.md"));
            int at = Array.FindIndex(lines, l => l.Trim() == header);
            Assert.True(at >= 0, "docs/GUIDE.md has the table headed '" + header + "'");
            Assert.StartsWith("|--", lines[at + 1].Replace(" ", ""));
            var rows = new List<string[]>();
            for (int i = at + 2; i < lines.Length && lines[i].TrimStart().StartsWith("|", StringComparison.Ordinal); i++)
            {
                string row = lines[i].Trim();
                rows.Add(row.Substring(1, row.Length - 2).Split('|').Select(c => c.Trim()).ToArray());
            }
            return rows;
        }

        [Fact]
        public void The_guide_lists_the_headings_as_the_page_has_them()
        {
            List<string[]> rows = GuideTable("| Title | Subtitle | Panels |");
            Assert.Equal(PanelsPage.Groups.Length, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                PanelsPage.Group g = PanelsPage.Groups[i];
                Assert.Equal(new[] { g.Title, g.Sub, string.Join(", ", g.Panels) }, rows[i]);
            }
        }

        [Fact]
        public void The_guide_lists_the_presets_as_the_page_has_them()
        {
            List<string[]> rows = GuideTable("| Preset | For | Panels it ticks |");
            Assert.Equal(PanelsPage.Presets.Length, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                PanelsPage.Preset preset = PanelsPage.Presets[i];
                string ticks = preset.Name == PanelsPage.ALL ? "Every panel" : string.Join(", ", InPageOrder(preset.Panels));
                Assert.Equal(new[] { preset.Name, preset.For, ticks }, rows[i]);
            }
        }
    }
}
