using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Tests
{
    /// <summary>
    /// PRoW Bridge: the bundled markup data (content/prow) and what the
    /// buttons make of it, checked against the data itself.
    /// </summary>
    public class ProwTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static Prow.SheetDef Sheet(string id) { return Data.Value.Sheet(id); }

        private static Prow.Element El(string id)
        {
            return Sheet(id.Substring(0, 6)).Elements.Single(e => e.Id == id);
        }

        // ------------------------------------------------------------ the data

        [Fact]
        public void Every_sheet_of_the_set_loads_with_its_views()
        {
            Prow.DataSet ds = Data.Value;
            Assert.Equal(10, ds.Sheets.Count);
            Assert.Equal(2521, ds.Sheets.Sum(s => s.Elements.Count));
            var views = ds.Sheets.ToDictionary(s => s.Id, s => s.Views.Count);
            Assert.Equal(0, views["S-0010"]);
            Assert.Equal(11, views["S-0015"]);
            Assert.Equal(7, views["S-0011"]);
            Assert.Equal(4, views["S-0031"]);
            Assert.Equal(51, views.Values.Sum());
            Assert.Equal(79, ds.Styles.Lines.Count);
            Assert.Equal(90, ds.Styles.Texts.Count);
        }

        [Fact]
        public void The_register_lists_every_drawing_with_its_number_and_title()
        {
            List<Prow.RegisterEntry> reg = Data.Value.Register;
            Assert.Equal(11, reg.Count);
            Assert.All(reg, r => Assert.Equal("HTR-GHD-PR-BD-DR-" + r.Id, r.Number));
            Prow.RegisterEntry s31 = reg.Single(r => r.Id == "S-0031");
            Assert.Equal("West abutment layout", s31.Title);
            Assert.True(s31.HasData);
            Prow.RegisterEntry s50 = reg.Single(r => r.Id == "S-0050");
            Assert.Equal("Gabion basket detail", s50.Title);
            Assert.False(s50.HasData);
        }

        [Fact]
        public void Every_markup_inside_a_view_belongs_to_it_and_the_title_block_to_none()
        {
            foreach (Prow.SheetDef s in Data.Value.Sheets.Where(x => x.Views.Count > 0))
            {
                var ids = new HashSet<string>(s.Views.Select(v => v.Id));
                foreach (Prow.Element e in s.Elements)
                {
                    var pts = e.Points().ToList();
                    if (e.Image != null) pts.AddRange(e.Image.Value.Corners());
                    Prow.Box b = Prow.Box.Around(pts);
                    if (e.ViewId != null)
                    {
                        Assert.Contains(e.ViewId, ids);
                        Prow.ViewDef v = s.View(e.ViewId);
                        Assert.True(v.Rect.Distance(b.Centre) <= 12.0, e.Id + " is far from " + v.Id);
                    }
                    else if (s.Id != "S-0015")
                    {
                        // only the title block column, and the safety box where a sheet moved it
                        Assert.True(b.Centre.X >= 697 || e.Category == "snapshot", e.Id + " has no view");
                    }
                }
                foreach (Prow.ViewDef v in s.Views)
                {
                    Assert.True(s.Elements.Any(e => e.ViewId == v.Id), v.Id + " is empty");
                    foreach (string t in v.TitleElements)
                    {
                        Prow.Element te = s.Elements.Single(e => e.Id == t);
                        Assert.Equal(v.Id, te.ViewId);
                        Assert.True(te.ViewTitle);
                    }
                }
            }
        }

        [Fact]
        public void View_names_carry_the_sheet_and_the_title()
        {
            Prow.ViewDef v = Sheet("S-0031").View("S-0031-V2");
            Assert.Equal("S-0031 - WEST ABUTMENT SECTION A-A", v.Name);
            Assert.Equal(20, v.RevitScale);      // drawn 1:20 on the sheet, as its dimensions were measured
            Assert.Equal(25, v.TitleScale);      // though its title says 1:25
            Assert.Equal("1:20 (titled 1:25)", v.ScaleText);
            Assert.Equal("1:50", Sheet("S-0021").View("S-0021-V5").ScaleText);
            Assert.Equal("S-0021 - SECTION THRO' ALL PLATES", Sheet("S-0021").View("S-0021-V5").Name);
            Assert.Equal("S-0099 - A B", Prow.ViewName("S-0099", " A {[ B ]} "));
            // S-0015 keeps its exact scale for the drawing, Revit gets it rounded
            Prow.ViewDef p7 = Sheet("S-0015").View("S-0015-P7");
            Assert.Equal(113, p7.RevitScale);
            Assert.Equal(113.32, p7.DrawScale, 6);
            Prow.ViewDef p1 = Sheet("S-0015").View("S-0015-P1");
            Assert.Null(p1.Scale);
            Assert.Equal(100, p1.RevitScale);
            Assert.Equal("1:113", p7.ScaleText);
            // every name is unique, so every view can have its drafting view
            var names = Data.Value.Sheets.SelectMany(s => s.Views).Select(x => x.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
        }

        [Fact]
        public void The_dashboard_shows_the_same_views()
        {
            string dir = Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard", "data");
            foreach (Prow.SheetDef s in Data.Value.Sheets)
            {
                string js = File.ReadAllText(Path.Combine(dir, s.Id + ".js"));
                Match m = Regex.Match(js, @"^\(window\.PROW_DATA = window\.PROW_DATA \|\| \{\}\)\[""data/" + s.Id + @"\.json""\] =\n(.*);\n$",
                                      RegexOptions.Singleline);
                Assert.True(m.Success, s.Id + ".js is not a data script");
                var recs = ((JArr)Json.Parse(m.Groups[1].Value)).Cast<JObj>().ToList();
                var views = recs.Where(r => r.GetStr("type") == "view").Select(r => r.GetStr("id")).ToList();
                Assert.Equal(s.Views.Select(v => v.Id).ToList(), views);
                var byName = s.Elements.ToDictionary(e => e.Markup, e => e.ViewId);
                foreach (JObj it in recs.Where(r => r.GetStr("type") == "item"))
                {
                    string view;
                    if (byName.TryGetValue(it.GetStr("nm"), out view)) Assert.Equal(view, it.GetStr("v"));
                }
            }
        }

        [Fact]
        public void Sheets_are_matched_on_the_last_part_of_their_number()
        {
            Assert.Equal("S-0020", Prow.SheetIdOf("HTR-GHD-ZZ-BD-DR-S-0020"));
            Assert.Equal("S-0031", Prow.SheetIdOf("HTR-GHD-PR-BD-DR-S-0031"));
            Assert.Equal("S-0031", Prow.SheetIdOf("htr-ghd-pr-bd-dr-s-0031 "));
            Assert.Null(Prow.SheetIdOf("A101"));
            Assert.Null(Prow.SheetIdOf("S-0031-A"));
            Assert.Null(Prow.SheetIdOf(null));
        }

        [Fact]
        public void A_drawings_sheet_is_a_real_one_then_the_one_numbered_as_the_register_says()
        {
            var register = new List<Prow.RegisterEntry>
            {
                new Prow.RegisterEntry { Id = "S-0020", Number = "HTR-GHD-PR-BD-DR-S-0020", Title = "Steelwork GA (sheet 1)" },
                new Prow.RegisterEntry { Id = "S-0031", Number = "HTR-GHD-PR-BD-DR-S-0031", Title = "West abutment layout" },
            };
            var sheets = new[]
            {
                (Number: "HTR-GHD-ZZ-BD-DR-S-0020", Placeholder: false),
                (Number: "HTR-GHD-PR-BD-DR-S-0020", Placeholder: false),
                (Number: "A101", Placeholder: false),
                (Number: "HTR-GHD-PR-BD-DR-S-0031", Placeholder: true),
                (Number: "OLD-S-0031", Placeholder: false),
            };
            var byDrawing = Prow.SheetsByDrawing(sheets, s => s.Number, s => s.Placeholder, register);
            Assert.Equal(2, byDrawing.Count);
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0020", byDrawing["S-0020"].Number);    // the register's number
            Assert.Equal("OLD-S-0031", byDrawing["s-0031"].Number);                 // a real sheet before a placeholder
            // without the register: real sheets first, then by number
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0020", Prow.SheetsByDrawing(sheets, s => s.Number, s => s.Placeholder)["S-0020"].Number);
            var zzFirst = new[] { (Number: "HTR-GHD-ZZ-BD-DR-S-0020", Placeholder: false), (Number: "B-S-0020", Placeholder: false) };
            Assert.Equal("B-S-0020", Prow.SheetsByDrawing(zzFirst, s => s.Number, s => s.Placeholder)["S-0020"].Number);
            Assert.Equal("HTR-GHD-ZZ-BD-DR-S-0020",
                         Prow.SheetsByDrawing(zzFirst, s => s.Number, s => s.Placeholder,
                                              new[] { new Prow.RegisterEntry { Id = "S-0020", Number = "htr-ghd-zz-bd-dr-s-0020" } })["S-0020"].Number);
        }

        [Fact]
        public void Create_sheets_offers_the_missing_drawings_and_the_sheets_the_register_numbers_or_names_otherwise()
        {
            // the sheets the markups were made on, as the dashboard records them
            var have = new Dictionary<string, (string Number, string Name)>(StringComparer.OrdinalIgnoreCase);
            foreach (Prow.SheetDef s in Data.Value.Sheets.Where(s => s.ExistingNumber != null))
                have[s.Id] = (s.ExistingNumber, s.ExistingTitle);
            Prow.SheetPlan plan = Prow.PlanSheets(Data.Value.Register, have);
            Assert.Equal(new[] { "S-0011", "S-0015", "S-0031", "S-0032", "S-0033", "S-0050" }, plan.Missing.Select(r => r.Id));
            Assert.Equal(new[] { "S-0020", "S-0021", "S-0030", "S-0040" }, plan.Updates.Select(u => u.Entry.Id));
            Assert.All(plan.Updates, u => Assert.True(u.Renumber && u.Rename));
            Assert.Equal(1, plan.InLine);                                           // S-0010
            Prow.SheetUpdate deck = plan.Updates.Single(u => u.Entry.Id == "S-0021");
            Assert.Equal("HTR-GHD-ZZ-BD-DR-S-0021", deck.Number);
            Assert.Equal("Steelwork GA sheet 2", deck.Name);
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0021", deck.Entry.Number);
            Assert.Equal("Bridge deck general arrangement", deck.Entry.Title);
        }

        [Fact]
        public void A_sheet_is_renumbered_or_renamed_only_where_it_differs_from_the_register()
        {
            var entry = new Prow.RegisterEntry { Id = "S-0031", Number = "HTR-GHD-PR-BD-DR-S-0031", Title = "West abutment layout" };
            Func<Prow.RegisterEntry, string, string, Prow.SheetPlan> plan = (r, number, name) => Prow.PlanSheets(
                new[] { r }, new Dictionary<string, (string Number, string Name)>(StringComparer.OrdinalIgnoreCase) { ["S-0031"] = (number, name) });
            // spaces at either end are no difference
            Assert.Equal(1, plan(entry, " HTR-GHD-PR-BD-DR-S-0031 ", "West abutment layout ").InLine);
            // case is
            Prow.SheetUpdate u = Assert.Single(plan(entry, "HTR-GHD-PR-BD-DR-S-0031", "West Abutment Layout").Updates);
            Assert.False(u.Renumber);
            Assert.True(u.Rename);
            u = Assert.Single(plan(entry, "htr-ghd-pr-bd-dr-s-0031", "West abutment layout").Updates);
            Assert.True(u.Renumber);
            Assert.False(u.Rename);
            // a register entry without a title leaves the name, one without a number the number
            var untitled = new Prow.RegisterEntry { Id = "S-0031", Number = "HTR-GHD-PR-BD-DR-S-0031", Title = " " };
            Assert.Equal(1, plan(untitled, "HTR-GHD-PR-BD-DR-S-0031", "Anything").InLine);
            var unnumbered = new Prow.RegisterEntry { Id = "S-0031", Number = null, Title = "West abutment layout" };
            Assert.Equal(1, plan(unnumbered, "X-S-0031", "West abutment layout").InLine);
            // no sheet: a new one
            Assert.Single(Prow.PlanSheets(new[] { entry }, new Dictionary<string, (string Number, string Name)>()).Missing);
        }

        // ------------------------------------------------------------ placing on paper

        [Fact]
        public void The_page_corner_is_found_from_the_title_block()
        {
            double ft = Prow.MmPerFoot;
            // a title block the size of the page: its corner
            P o = Prow.PageOrigin(1 / ft, 2 / ft, (1 + 841) / ft, (2 + 594) / ft, true);
            Assert.Equal(1 / ft, o.X, 9);
            Assert.Equal(2 / ft, o.Y, 9);
            // a smaller one (a border without the trim): centred on the page
            o = Prow.PageOrigin(20 / ft, 10 / ft, 831 / ft, 584 / ft, true);
            Assert.Equal((425.5 - 841.022 / 2) / ft, o.X, 9);
            Assert.Equal((297 - 594.078 / 2) / ft, o.Y, 9);
            Assert.Equal(0, Prow.PageOrigin(0, 0, 0, 0, false).X);
            P s = Prow.ToSheet(new P(304.8, 0), new P(1, 1));
            Assert.Equal(2, s.X, 9);
            Assert.Equal(1, s.Y, 9);
        }

        [Fact]
        public void A_drafting_view_has_the_views_corner_at_zero_and_its_scale()
        {
            Prow.ViewDef v = Sheet("S-0031").View("S-0031-V2");
            Assert.Equal(200, v.Origin.X);
            Assert.Equal(300, v.Origin.Y);
            P m = Prow.ToDrafting(new P(212.192, 304.8), v);
            Assert.Equal(12.192 * 20 / 304.8, m.X, 9);
            Assert.Equal(4.8 * 20 / 304.8, m.Y, 9);
        }

        // ------------------------------------------------------------ dimensions

        [Fact]
        public void A_bluebeam_dimension_becomes_two_points_and_a_dimension_line()
        {
            ProwPlan.DimOp d = ProwPlan.DimensionOf(El("S-0031/16"));
            Assert.NotNull(d);
            Assert.Equal(76.779, d.P1.X, 6);
            Assert.Equal(476.151, d.P1.Y, 6);
            Assert.Equal(523.649, d.P2.Y, 6);
            Assert.Equal(-1, d.Witness.X, 6);
            Assert.Equal(76.779 - 54.927, d.Offset, 6);
            Assert.Equal(47.498, d.PaperLength, 6);
            Assert.Equal("950 mm", d.Text);
            Assert.Equal(20.0, d.Calibration);
        }

        [Fact]
        public void Every_dimension_is_understood_and_measures_what_it_says()
        {
            int numbers = 0;
            foreach (Prow.Element e in Data.Value.Sheets.SelectMany(s => s.Elements).Where(e => e.Category == "dim"))
            {
                ProwPlan.DimOp d = ProwPlan.DimensionOf(e);
                Assert.True(d != null, e.Id);
                double? n = ProwPlan.DimNumber(d.Text);
                if (n == null || d.Calibration == null) continue;
                numbers++;
                Assert.True(Math.Abs(n.Value - d.PaperLength * d.Calibration.Value) <= Math.Max(1.5, 0.006 * n.Value),
                            e.Id + " " + d.Text);
                // where the view is at the calibration, Revit's own figure is right
                Assert.Null(ProwPlan.DimOverride(d, d.Calibration.Value, null));
            }
            Assert.Equal(232, numbers);
        }

        [Fact]
        public void Every_figure_in_a_view_reads_as_written_without_putting_a_number_in()
        {
            // Revit will not show a typed number in place of its own measurement,
            // so each view is drawn at the scale its dimensions were measured at
            int blanks = 0, numbers = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(x => x.Category == "dim" && x.ViewId != null))
                {
                    ProwPlan.DimOp d = ProwPlan.DimensionOf(e);
                    if (d == null) continue;
                    Prow.ViewDef v = s.View(e.ViewId);
                    string put = ProwPlan.DimOverride(d, v.DrawScale, v.Measure);
                    if (ProwPlan.DimNumber(d.Text) == null)
                    {
                        // no figure on the markup: Revit shows the length it measures
                        Assert.Equal("", ProwPlan.DimText(d.Text));
                        Assert.Null(put);
                        blanks++;
                        continue;
                    }
                    numbers++;
                    Assert.True(put == null, e.Id + " would need " + put + " in place of " +
                                             Math.Round(d.PaperLength * v.DrawScale) + " at 1:" + v.DrawScale);
                }
            Assert.Equal(17, blanks);
            Assert.Equal(233, numbers);     // 232 measured in Bluebeam, S-0020's "500" typed
        }

        [Fact]
        public void A_dimension_keeps_the_markups_figure_where_the_view_scale_differs()
        {
            ProwPlan.DimOp d = ProwPlan.DimensionOf(El("S-0031/16"));   // 950 mm, calibrated 1:20
            Assert.Null(ProwPlan.DimOverride(d, 20, null));
            Assert.Equal("950", ProwPlan.DimOverride(d, 25, null));
            // S-0011's plan: calibrated 1:10000 by mistake; at 1:100 the geometry is right
            Prow.ViewDef plan = Sheet("S-0011").View("S-0011-V1");
            Assert.Equal(100, plan.Measure);
            foreach (Prow.Element e in Sheet("S-0011").Elements.Where(x => x.Category == "dim" && x.ViewId == plan.Id))
            {
                ProwPlan.DimOp pd = ProwPlan.DimensionOf(e);
                Assert.Equal(10000.0, pd.Calibration);
                Assert.Null(ProwPlan.DimOverride(pd, plan.RevitScale, plan.Measure));
            }
            ProwPlan.DimOp w = ProwPlan.DimensionOf(El("S-0011/24"));
            Assert.Equal(27500, w.PaperLength * 100, 0);
        }

        [Fact]
        public void A_dimension_reads_the_markups_figure_where_revit_would_show_another()
        {
            // what Revit shows decides: S-0020's typed 500 measures 501.8 at 1:50
            ProwPlan.DimOp typed = ProwPlan.DimensionOf(El("S-0020/93"));
            Assert.Equal(501.8, typed.PaperLength * 50, 1);
            Assert.Null(ProwPlan.DimOverride(typed, 50, null));              // close enough, untold
            Assert.Equal("500", ProwPlan.DimOverride(typed, 50, null, "502"));
            Assert.Null(ProwPlan.DimOverride(typed, 50, null, "500"));
            Assert.Null(ProwPlan.DimOverride(typed, 50, null, "500 mm"));
            // a figure Revit shows the same, with or without its unit
            ProwPlan.DimOp d = ProwPlan.DimensionOf(El("S-0031/16"));        // 950 mm
            Assert.Null(ProwPlan.DimOverride(d, 20, null, "950"));
            Assert.Equal("950", ProwPlan.DimOverride(d, 1, null, "48"));    // copied onto a sheet, 1:1
            // S-0011's plan: Revit's 27500 is right, Bluebeam's 2,750,000 was not
            Prow.ViewDef plan = Sheet("S-0011").View("S-0011-V1");
            Assert.Null(ProwPlan.DimOverride(ProwPlan.DimensionOf(El("S-0011/24")), plan.RevitScale, plan.Measure, "27500"));
            // no figure, or nothing known of what Revit shows: as before
            var blank = new ProwPlan.DimOp { Text = "", P1 = new Prow.P(0, 0), P2 = new Prow.P(10, 0), Witness = new Prow.P(0, 1) };
            Assert.Null(ProwPlan.DimOverride(blank, 20, null, "200"));
            var words = new ProwPlan.DimOp { Text = "VARIES", P1 = new Prow.P(0, 0), P2 = new Prow.P(10, 0), Witness = new Prow.P(0, 1) };
            Assert.Equal("VARIES", ProwPlan.DimOverride(words, 20, null, "200"));
            Assert.Equal("950", ProwPlan.DimOverride(d, 25, null, null));
        }

        [Fact]
        public void Only_one_figure_of_the_set_would_read_otherwise_in_revit()
        {
            // rounded to the millimetre as Revit shows lengths: S-0020's 500 alone
            var differ = new List<string>();
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(x => x.Category == "dim" && x.ViewId != null))
                {
                    ProwPlan.DimOp d = ProwPlan.DimensionOf(e);
                    if (d == null || ProwPlan.DimNumber(d.Text) == null) continue;
                    Prow.ViewDef v = s.View(e.ViewId);
                    string shown = Math.Round(d.PaperLength * v.DrawScale, MidpointRounding.AwayFromZero)
                        .ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (ProwPlan.DimOverride(d, v.DrawScale, v.Measure, shown) != null) differ.Add(e.Id);
                }
            Assert.Equal(new[] { "S-0020/93" }, differ);
        }

        [Fact]
        public void Dimension_figures_are_read_like_the_markups_write_them()
        {
            Assert.Equal(1250, ProwPlan.DimNumber("1,250 mm"));
            Assert.Equal(950, ProwPlan.DimNumber("950.00 mm"));
            Assert.Equal(3500, ProwPlan.DimNumber("3,500"));
            Assert.Equal(4500, ProwPlan.DimNumber("4.5 m"));
            Assert.Null(ProwPlan.DimNumber("XX"));
            Assert.Null(ProwPlan.DimNumber("VARIES"));
            Assert.Equal("1,250", ProwPlan.DimText(" 1,250 mm "));
            Assert.Equal("VARIES", ProwPlan.DimText("VARIES"));
            var d = new ProwPlan.DimOp { P1 = new P(0, 0), P2 = new P(10, 0), Witness = new P(0, 1), Text = "VARIES" };
            Assert.Equal("VARIES", ProwPlan.DimOverride(d, 20, null));
            d.Text = "12.5";     // typed, no calibration: kept where Revit would show another figure
            Assert.Equal("12.5", ProwPlan.DimOverride(d, 20, null));
            d.Text = "200";
            Assert.Null(ProwPlan.DimOverride(d, 20, null));
        }

        [Fact]
        public void A_dimension_plan_draws_only_the_native_dimension()
        {
            ProwPlan.ElementPlan p = ProwPlan.Build(El("S-0031/16"), Data.Value.Styles);
            Assert.Single(p.Dims);
            Assert.Equal(1, p.Count);
        }

        // ------------------------------------------------------------ text

        [Fact]
        public void A_note_keeps_its_lines_together_and_a_centred_title_stays_apart()
        {
            ProwPlan.ElementPlan p = ProwPlan.Build(El("S-0031/234"), Data.Value.Styles);
            ProwPlan.TextOp note = Assert.Single(p.Texts);
            Assert.Equal("SURFACE PROTECTION REQUIRED FOR ALL\rCONCRETE IN CONTACT WITH GROUND.\rSIKA PROOFING OR SIMILAR REQUIRED",
                         note.Text);
            Assert.Equal(4.87, note.LineSpacingMm, 1);
            Prow.Element title = El("S-0033/20");    // PLAN - EXPANSION JOINT AT WEST / ABUTMENT / 1:50, centred
            Assert.Equal(3, ProwPlan.Build(title, Data.Value.Styles).Texts.Count);
        }

        [Fact]
        public void A_callout_is_a_framed_note_with_a_native_leader()
        {
            ProwPlan.ElementPlan p = ProwPlan.Build(El("S-0011/71"), Data.Value.Styles);
            ProwPlan.TextOp note = Assert.Single(p.Texts);
            Assert.Equal("400x300x35", note.Text);
            Assert.True(note.Framed);
            Assert.Empty(p.Curves);                  // the frame is the note's border
            ProwPlan.LeaderOp l = Assert.Single(note.Leaders);
            Assert.Equal(544.23, l.Tip.X, 6);
            Assert.Equal(303.096, l.Tip.Y, 6);
            Assert.True(l.Elbow.HasValue);
            Assert.Equal(572.382, l.Elbow.Value.X, 6);
            Assert.True(l.Left);
            Assert.StartsWith("PRoW Arial 2.5 mm", note.Type.Name);
            Assert.EndsWith("Framed Opaque", note.Type.Name);   // the frame is its border, the white box its background
        }

        [Fact]
        public void A_text_box_on_a_white_background_is_an_opaque_note()
        {
            ProwPlan.ElementPlan p = ProwPlan.Build(El("S-0011/1"), Data.Value.Styles);
            ProwPlan.TextOp note = Assert.Single(p.Texts);
            Assert.True(note.Opaque);
            Assert.False(note.Framed);
            Assert.Empty(p.Masks);
        }

        [Fact]
        public void Text_types_go_by_size_weight_width_and_box()
        {
            Assert.Equal("PRoW Arial 2.5 mm", ProwPlan.TextType.For(2.526, false, 1.0, false, false).Name);
            Assert.Equal("PRoW Arial 1.8 mm Bold x0.80 Framed Opaque", ProwPlan.TextType.For(1.76, true, 0.81, true, true).Name);
            Assert.Equal(ProwPlan.TextType.For(2.51, false, 1.01, false, false), ProwPlan.TextType.For(2.54, false, 0.99, false, false));
            int types = Data.Value.Sheets.SelectMany(s => s.Elements)
                            .Where(e => ProwPlan.Wanted(e, new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true }))
                            .SelectMany(e => ProwPlan.Build(e, Data.Value.Styles).Texts).Select(t => t.Type.Name).Distinct().Count();
            Assert.InRange(types, 20, 80);
        }

        // ------------------------------------------------------------ arrows

        [Fact]
        public void A_standalone_arrow_becomes_a_leader_of_the_text_it_starts_at()
        {
            var o = new ProwPlan.Options();
            List<ProwPlan.ArrowLink> links = ProwPlan.LinkArrows(Sheet("S-0031"), o);
            Assert.Equal(18, links.Count);
            Assert.All(links, a => Assert.NotNull(a.Text));
            ProwPlan.ArrowLink a88 = links.Single(a => a.Arrow.Id == "S-0031/88");
            Assert.Equal("S-0031/110", a88.Text.Id);
            ProwPlan.ElementPlan p = ProwPlan.Build(a88.Text, Data.Value.Styles, links);
            Assert.Equal(2, p.Texts.Sum(t => t.Leaders.Count));   // arrows 88 and 109 both start at it
            // the long arrow on the photo of the joint has no text near it
            ProwPlan.ArrowLink far = ProwPlan.LinkArrows(Sheet("S-0033"), o).Single(a => a.Arrow.Id == "S-0033/151");
            Assert.Null(far.Text);
        }

        [Fact]
        public void Arrow_ends_put_the_tip_at_the_point_of_the_head()
        {
            P tail, tip;
            P? elbow;
            Assert.True(ProwPlan.ArrowEnds(El("S-0031/88"), out tail, out tip, out elbow));
            Assert.Equal(498.7, tail.X, 1);
            Assert.Equal(190.9, tail.Y, 1);
            Assert.True(tail.DistanceTo(tip) > 2);
        }

        // ------------------------------------------------------------ what is drawn

        [Fact]
        public void Sketches_snapshots_images_arrows_and_view_titles_are_left_out_by_default()
        {
            var off = new ProwPlan.Options();
            var on = new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true };
            var all = Data.Value.Sheets.SelectMany(s => s.Elements).ToList();
            Assert.DoesNotContain(all.Where(e => ProwPlan.Wanted(e, on)), e => e.Category == "image" || e.Category == "arrow");
            Assert.Contains(all.Where(e => ProwPlan.Wanted(e, on)), e => e.Category == "snapshot");
            Assert.DoesNotContain(all.Where(e => ProwPlan.Wanted(e, off)), e => e.Category == "snapshot" || e.ViewTitle);
            Assert.DoesNotContain(all.Where(e => ProwPlan.Wanted(e, off)), e => e.Category == "sketch" && !e.DefaultExport);
            Assert.True(ProwPlan.Wanted(El("S-0031/42"), on));          // WEST ABUTMENT SECTION A-A 1:25
            Assert.False(ProwPlan.Wanted(El("S-0031/42"), off));
        }

        [Fact]
        public void Line_styles_become_the_standard_ones()
        {
            Assert.Equal(ProwPlan.LineKind.Thin, ProwPlan.KindOf(new Prow.LineStyle { WeightMm = 0.08 }));
            Assert.Equal(ProwPlan.LineKind.Medium, ProwPlan.KindOf(new Prow.LineStyle { WeightMm = 0.35 }));
            Assert.Equal(ProwPlan.LineKind.Wide, ProwPlan.KindOf(new Prow.LineStyle { WeightMm = 1.06 }));
            Assert.Equal(ProwPlan.LineKind.Hidden, ProwPlan.KindOf(new Prow.LineStyle { WeightMm = 0.53, Dash = new[] { 0.71, 0.71 } }));
            Assert.Equal(ProwPlan.LineKind.Centre, ProwPlan.KindOf(new Prow.LineStyle { WeightMm = 0.09, Dash = new[] { 1.41, 1.06, 5.64, 1.06 } }));
            Assert.Equal(ProwPlan.LineKind.Centre, ProwPlan.KindOf(new Prow.LineStyle { WeightMm = 0.53, Dash = new[] { 2.82, 1.41, 1.41, 1.41 } }));
            Assert.Equal(ProwPlan.LineKind.Thin, ProwPlan.KindOf(null));
        }

        [Fact]
        public void Every_element_of_every_sheet_can_be_planned()
        {
            var on = new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true };
            int ops = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
            {
                List<ProwPlan.ArrowLink> links = ProwPlan.LinkArrows(s, on);
                foreach (Prow.Element e in s.Elements.Where(x => ProwPlan.Wanted(x, on)))
                {
                    ProwPlan.ElementPlan p = ProwPlan.Build(e, Data.Value.Styles, links);
                    ops += p.Count;
                    Assert.True(p.Count > 0 || e.Texts.All(t => t.Text.Trim().Length == 0), e.Id + " draws nothing");
                    foreach (ProwPlan.TextOp t in p.Texts) Assert.False(string.IsNullOrWhiteSpace(t.Text), e.Id);
                }
            }
            Assert.True(ops > 3000, ops.ToString());
        }

        [Fact]
        public void Hatched_regions_keep_their_outline_and_masks_have_none()
        {
            int outlined = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements)
                {
                    ProwPlan.ElementPlan p = ProwPlan.Build(e, Data.Value.Styles);
                    foreach (ProwPlan.RegionOp r in p.Regions.Where(x => !x.Solid))
                        if (r.Boundary != null) outlined++;
                    Assert.True(p.Masks.All(m => m.Boundary == null && m.Mask), e.Id);
                    Assert.True(p.Regions.Where(x => x.Solid).All(m => m.Boundary == null), e.Id);
                }
            Assert.Equal(112, outlined);      // every region the markups give an outline style (6 of 118 have none)
        }

        [Fact]
        public void A_dimension_can_be_drawn_as_the_markup_draws_it()
        {
            Prow.Element e = El("S-0031/16");
            ProwPlan.ElementPlan native = ProwPlan.Build(e, Data.Value.Styles);
            Assert.Single(native.Dims);
            Assert.Equal(1, native.Count);
            ProwPlan.ElementPlan drawn = ProwPlan.Build(e, Data.Value.Styles, null, dimAsDrawn: true);
            Assert.Empty(drawn.Dims);
            Assert.Contains(drawn.Texts, t => t.Text.Contains("950"));
            Assert.True(drawn.Curves.Count >= 3, drawn.Curves.Count.ToString());   // two extension lines and the dimension line
        }

        [Fact]
        public void Short_steps_are_dropped_and_fine_curves_thinned()
        {
            var pts = new List<P> { new P(0, 0), new P(0.01, 0), new P(1, 0), new P(1.005, 0) };
            List<P> d = ProwPlan.DropClose(pts, 0.1);
            Assert.Equal(2, d.Count);
            Assert.Equal(1.005, d[1].X, 9);
            var arc = Enumerable.Range(0, 91).Select(i => new P(Math.Cos(i * Math.PI / 180) * 10, Math.Sin(i * Math.PI / 180) * 10)).ToList();
            List<P> s = ProwPlan.Simplify(arc, 0.05);
            Assert.InRange(s.Count, 5, 20);
            Assert.Equal(arc[0].X, s[0].X);
            Assert.Equal(arc[90].Y, s[s.Count - 1].Y);
        }
    }
}
