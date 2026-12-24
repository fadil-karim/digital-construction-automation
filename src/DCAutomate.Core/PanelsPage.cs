using System;
using System.Collections.Generic;
using System.Linq;

namespace DCAutomate.Core
{
    /// <summary>
    /// Settings > Ribbon Panels as a page (DCAutomate's own - pyMEP's page is
    /// one list of ticks): the panels under headings, and presets that tick
    /// the panels one kind of job uses.
    ///
    /// Only the page is new. What is saved is still pyMEP's 'hidden_panels'
    /// (<see cref="RibbonPanels"/>), in ribbon order, so a preset is never
    /// stored: the preset in use is simply the one whose panels are the ones
    /// ticked. The headings are the page's layout and nothing else - the tab
    /// keeps its own order.
    /// </summary>
    public static class PanelsPage
    {
        // ------------------------------------------------------------------ the headings

        /// <summary>The panels under one heading of the page: a title, and a subtitle where the title has them.</summary>
        public sealed class Group
        {
            /// <summary>"Modelling", "Project Data" ...</summary>
            public readonly string Title;
            /// <summary>"MEP", "Structure" ... - "" under a title that has no subtitles.</summary>
            public readonly string Sub;
            /// <summary>Entries of <see cref="RibbonPanels.HIDEABLE_PANELS"/>, in the order the page lists them.</summary>
            public readonly string[] Panels;

            public Group(string title, string sub, params string[] panels)
            {
                Title = title ?? "";
                Sub = sub ?? "";
                Panels = panels ?? new string[0];
            }
        }

        /// <summary>The heading a panel that no group names is listed under (<see cref="Layout"/>).</summary>
        public const string OTHER = "Other";

        /// <summary>
        /// The page from top to bottom. Groups of one title follow each other.
        /// A new panel is given its place here; a test fails until it has one.
        /// </summary>
        public static readonly Group[] Groups =
        {
            new Group("Modelling", "MEP", "Civil 3D Conversion", "Electrical", "Drainage", "Pipe Networks", "Networks", "Conduits"),
            new Group("Modelling", "Structure", "Struct", "Bridges"),
            new Group("Modelling", "Arch", "Fencing", "Path"),
            new Group("Modelling", "General", "Topography", "Site"),
            new Group("Project Data", "", "Parameters", "Project Data Transfer", "COBie", "Manhole Plan"),
            new Group("Coordination", "", "CAD Coordination"),
            new Group("Drawings", "", "Chamber Drawing Setup", "Annotate", "View", "PRoW Bridge"),
        };

        /// <summary>
        /// The groups as the page lists them, every hideable panel exactly
        /// once: a name a group has that is no panel is left out, and a panel
        /// no group names - one added to the ribbon and not yet given a place
        /// - comes last under <see cref="OTHER"/>, so that it can be turned
        /// off and on all the same.
        /// </summary>
        public static List<Group> Layout()
        {
            return Layout(Groups, RibbonPanels.HIDEABLE_PANELS);
        }

        /// <summary><see cref="Layout()"/> for any groups and any panels.</summary>
        public static List<Group> Layout(IEnumerable<Group> groups, IList<string> hideable)
        {
            var placed = new HashSet<string>(StringComparer.Ordinal);
            var page = new List<Group>();
            foreach (Group g in groups ?? Enumerable.Empty<Group>())
            {
                List<string> panels = g.Panels.Where(p => hideable.Contains(p) && placed.Add(p)).ToList();
                if (panels.Count > 0) page.Add(new Group(g.Title, g.Sub, panels.ToArray()));
            }
            List<string> left = hideable.Where(p => !placed.Contains(p)).ToList();
            if (left.Count > 0) page.Add(new Group(OTHER, "", left.ToArray()));
            return page;
        }

        // ------------------------------------------------------------------ the presets

        /// <summary>A button of the page: the panels one kind of job uses.</summary>
        public sealed class Preset
        {
            /// <summary>The words on the button.</summary>
            public readonly string Name;
            /// <summary>What it is for, one line - the button's tooltip.</summary>
            public readonly string For;
            /// <summary>The panels it ticks; it unticks every other.</summary>
            public readonly string[] Panels;

            public Preset(string name, string what, params string[] panels)
            {
                Name = name ?? "";
                For = what ?? "";
                Panels = panels ?? new string[0];
            }
        }

        /// <summary>The preset that ticks every panel.</summary>
        public const string ALL = "All panels";

        /// <summary>
        /// The buttons, in the order the page shows them. The selections are
        /// a first proposal for the owner to correct: change them here, and
        /// the page, its tooltips and the guide's table follow (a test holds
        /// the guide to this list).
        /// </summary>
        public static readonly Preset[] Presets =
        {
            new Preset(ALL, "Every panel on the tab.",
                       RibbonPanels.HIDEABLE_PANELS),
            new Preset("Data centres",
                       "Site utilities for a campus: duct banks, conduits and chambers, drainage, fences and kerbs.",
                       "Civil 3D Conversion", "Electrical", "Drainage", "Pipe Networks", "Networks", "Conduits",
                       "Fencing", "Path", "Topography", "Site",
                       "Parameters", "Project Data Transfer", "COBie", "Manhole Plan",
                       "CAD Coordination",
                       "Chamber Drawing Setup", "Annotate", "View"),
            new Preset("Bridges",
                       "The bridge and piling tools, coordinates and topography, and the drawings that go with them.",
                       "Struct", "Bridges", "Topography", "Site",
                       "Parameters", "Project Data Transfer",
                       "CAD Coordination",
                       "View", "PRoW Bridge"),
            new Preset("Building structures",
                       "Piles and setting out by coordinates, with the model's data and its sheets.",
                       "Struct", "Site",
                       "Parameters", "Project Data Transfer", "COBie",
                       "CAD Coordination",
                       "View"),
            new Preset("Building services",
                       "Pipes, conduits and encasements in a building, with their labels and data.",
                       "Electrical", "Drainage", "Pipe Networks", "Conduits",
                       "Parameters", "Project Data Transfer", "COBie",
                       "CAD Coordination",
                       "Annotate", "View"),
            new Preset("Drainage and utilities",
                       "Below-ground drainage and services: networks, chambers and manholes, and their drawings.",
                       "Civil 3D Conversion", "Electrical", "Drainage", "Pipe Networks", "Networks", "Conduits",
                       "Topography", "Site",
                       "Parameters", "Project Data Transfer", "COBie", "Manhole Plan",
                       "CAD Coordination",
                       "Chamber Drawing Setup", "Annotate", "View"),
            new Preset("External works",
                       "Fences, kerbs, levels on the topography and surface drainage.",
                       "Drainage", "Fencing", "Path", "Topography", "Site",
                       "Parameters", "Project Data Transfer",
                       "CAD Coordination",
                       "View"),
            new Preset("Drawing production",
                       "Sheets, views, labels and CAD lines - no modelling tools.",
                       "Parameters",
                       "CAD Coordination",
                       "Chamber Drawing Setup", "Annotate", "View", "PRoW Bridge"),
            new Preset("Data and coordination",
                       "Parameters, project data, COBie, coordinates and CAD - no modelling tools.",
                       "Site",
                       "Parameters", "Project Data Transfer", "COBie", "Manhole Plan",
                       "CAD Coordination"),
        };

        /// <summary>The preset of that name, or null.</summary>
        public static Preset Find(string name)
        {
            return Presets.FirstOrDefault(p => p.Name == name);
        }

        /// <summary>The names that are panels, once each, in ribbon order.</summary>
        public static List<string> InRibbonOrder(IEnumerable<string> panels)
        {
            var set = new HashSet<string>(panels ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            return RibbonPanels.HIDEABLE_PANELS.Where(set.Contains).ToList();
        }

        /// <summary>
        /// What goes into 'hidden_panels' for these panels shown: every
        /// other hideable panel, in ribbon order - the order the page wrote
        /// them in before it had headings.
        /// </summary>
        public static List<string> Hidden(IEnumerable<string> shown)
        {
            var set = new HashSet<string>(shown ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            return RibbonPanels.HIDEABLE_PANELS.Where(p => !set.Contains(p)).ToList();
        }

        /// <summary>The preset whose panels are exactly the ones shown; null for a selection of one's own.</summary>
        public static Preset PresetOf(IEnumerable<string> shown)
        {
            List<string> have = InRibbonOrder(shown);
            return Presets.FirstOrDefault(p => InRibbonOrder(p.Panels).SequenceEqual(have));
        }

        /// <summary>
        /// The line under the buttons: "Bridges preset: 9 of 21 panels
        /// shown.", "Your own selection: 12 of 21 panels shown.", "All 21
        /// panels shown."
        /// </summary>
        public static string Line(IEnumerable<string> shown)
        {
            int all = RibbonPanels.HIDEABLE_PANELS.Length, n = InRibbonOrder(shown).Count;
            if (n == all) return Py.Fmt("All {0} panels shown.", all);
            Preset preset = PresetOf(shown);
            string who = preset != null ? preset.Name + " preset" : "Your own selection";
            return n == 0 ? Py.Fmt("{0}: none of the {1} panels shown.", who, all)
                          : Py.Fmt("{0}: {1} of {2} panels shown.", who, n, all);
        }

        /// <summary>A preset's tooltip: what it is for, then the panels it ticks under their titles.</summary>
        public static string Tip(Preset preset)
        {
            if (preset == null) return "";
            int n = InRibbonOrder(preset.Panels).Count, all = RibbonPanels.HIDEABLE_PANELS.Length;
            if (n == all) return preset.For;
            var lines = new List<string> { preset.For, "" };
            var ticks = new HashSet<string>(preset.Panels, StringComparer.Ordinal);
            foreach (IGrouping<string, Group> title in Layout().GroupBy(g => g.Title))
            {
                List<string> panels = title.SelectMany(g => g.Panels).Where(ticks.Contains).ToList();
                if (panels.Count > 0) lines.Add(title.Key + ": " + string.Join(", ", panels));
            }
            lines.Add("");
            lines.Add(Py.Fmt("Ticks {0} of {1} panels and unticks the rest.", n, all));
            return string.Join("\n", lines);
        }

        /// <summary>
        /// The captions of the buttons on a panel, in ribbon order: what the
        /// tooltip of its tick lists, so that a panel that is hidden still
        /// says what is on it. Empty for a panel the ribbon does not have.
        /// </summary>
        public static List<string> Tools(RibbonManifest manifest, string panel)
        {
            var tools = new List<string>();
            if (manifest == null) return tools;
            foreach (RibbonPanelDef p in manifest.Panels)
            {
                if (p.Setup || RibbonPanels.PanelKey(p.Title) != panel) continue;
                tools.AddRange(manifest.Buttons().Where(b => ReferenceEquals(manifest.PanelOf(b), p)).Select(b => b.FlatTitle));
            }
            return tools;
        }

        // ------------------------------------------------------------------ for a picture of the page

        /// <summary>
        /// The settings the window can be opened on without Revit, to be
        /// pictured on the build server (SettingsWindow.Preview): "fresh" - no
        /// settings file, every panel shown; "saved" - a settings file that
        /// hides panels of somebody's own choosing.
        /// </summary>
        public static readonly string[] PreviewStages = { "fresh", "saved" };

        /// <summary>The 'hidden_panels' a stage of <see cref="PreviewStages"/> starts with.</summary>
        public static string[] PreviewHidden(string stage)
        {
            return stage == "saved" ? new[] { "Networks", "Fencing", "Path", "Bridges", "PRoW Bridge" } : new string[0];
        }

        /// <summary>The steps the Settings window takes for a picture (its Go method).</summary>
        public static readonly string[] Steps = { "page", "preset", "tick", "untick" };

        /// <summary>"preset:Bridges" as what to do and what with; false for a step the window does not have.</summary>
        public static bool Step(string step, out string what, out string arg)
        {
            what = "";
            arg = "";
            string s = (step ?? "").Trim();
            int at = s.IndexOf(':');
            if (at <= 0) return false;
            what = s.Substring(0, at).Trim().ToLowerInvariant();
            arg = s.Substring(at + 1).Trim();
            return Steps.Contains(what) && arg.Length > 0;
        }
    }
}
