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
            // Bluebeam's, the pasted details drawn again, the schedule of bearings (its rules, and its 439 cells) and the
            // schedule of pile reactions (its rules, its 220 cells, and the nine pieces of the key to its axes)
            Assert.Equal(2521 + 205 + 440 + 230, ds.Sheets.Sum(s => s.Elements.Count));
            var views = ds.Sheets.ToDictionary(s => s.Id, s => s.Views.Count);
            Assert.Equal(0, views["S-0010"]);
            Assert.Equal(11, views["S-0015"]);
            Assert.Equal(7, views["S-0011"]);
            Assert.Equal(4, views["S-0031"]);
            Assert.Equal(51, views.Values.Sum());
            Assert.Equal(83, ds.Styles.Lines.Count);
            // seven came with the schedule of bearings, six with the schedule of pile reactions (its notes and keys are smaller)
            Assert.Equal(90 + 7 + 6, ds.Styles.Texts.Count);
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
                        Assert.True(b.Centre.X >= 697 || e.Notes.Count > 0, e.Id + " has no view");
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
        public void Markups_outside_the_views_go_on_the_sheet_but_the_title_blocks_fields()
        {
            // the right-hand column: notes and lists above the title block, its fields in it
            Assert.Equal(Prow.Zone.Sheet, Prow.ZoneOf(El("S-0015/530")));     // NOTES 1. 2. 3.
            Assert.Equal(Prow.Zone.Sheet, Prow.ZoneOf(El("S-0015/675")));     // TEMPORARY WORKS DESIGN REQUIREMENTS
            Assert.Equal(Prow.Zone.Sheet, Prow.ZoneOf(El("S-0015/1006")));    // REFERENCE DRAWINGS
            Assert.Equal(Prow.Zone.Sheet, Prow.ZoneOf(El("S-0031/9")));       // the safety box
            Assert.Equal(Prow.Zone.Sheet, Prow.ZoneOf(El("S-0040/9")));       // the safety box, moved to the middle
            Assert.Equal(Prow.Zone.Sheet, Prow.ZoneOf(El("S-0015/1060")));    // the steel weights, under the views
            Assert.Equal(Prow.Zone.TitleBlock, Prow.ZoneOf(El("S-0011/1")));  // HTR-GHD-PR-BD-DR-S-0011
            Assert.Equal(Prow.Zone.TitleBlock, Prow.ZoneOf(El("S-0030/3")));  // P02
            Assert.Equal(Prow.Zone.TitleBlock, Prow.ZoneOf(El("S-0015/412"))); // the drawing's title
            Assert.Equal(Prow.Zone.View, Prow.ZoneOf(El("S-0015/218")));
            var zones = Data.Value.Sheets.SelectMany(s => s.Elements).GroupBy(Prow.ZoneOf).ToDictionary(g => g.Key, g => g.Count());
            Assert.Equal(12, zones[Prow.Zone.Sheet]);
            Assert.Equal(85, zones[Prow.Zone.TitleBlock]);
            // every field is in the right-hand column, below every note there
            foreach (Prow.Element e in Data.Value.Sheets.SelectMany(s => s.Elements).Where(x => Prow.ZoneOf(x) == Prow.Zone.TitleBlock))
                Assert.True(Prow.Box.Around(e.Points()).Y1 < 260, e.Id);
            foreach (Prow.Element e in Data.Value.Sheets.SelectMany(s => s.Elements)
                                           .Where(x => Prow.ZoneOf(x) == Prow.Zone.Sheet && Prow.Box.Around(x.Points()).X0 >= Prow.RightColumnX))
                Assert.True(Prow.Box.Around(e.Points()).Y0 > 280, e.Id);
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
            // in capitals, whatever the markup's title has
            Assert.Equal("1 Ground preparation", Sheet("S-0015").View("S-0015-P1").Title);
            Assert.Equal("S-0015 - 1 GROUND PREPARATION", Sheet("S-0015").View("S-0015-P1").Name);
            Assert.All(Data.Value.Sheets.SelectMany(s => s.Views), x => Assert.Equal(x.Name.ToUpperInvariant(), x.Name));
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
        public void A_drafting_view_is_known_by_its_name_whatever_its_case_spaces_and_punctuation()
        {
            string key = Prow.ViewKey(Sheet("S-0031").View("S-0031-V2").Name);
            Assert.Equal("S0031WESTABUTMENTSECTIONAA", key);
            Assert.Equal(key, Prow.ViewKey("S-0031 - West abutment section A-A"));          // as v1.6 named it
            Assert.Equal(key, Prow.ViewKey(" S-0031 West Abutment Section A/A (PRoW) "));   // by hand, or beside another view's name
            Assert.NotEqual(key, Prow.ViewKey("S-0031 - WEST ABUTMENT SECTION B-B"));
            Assert.NotEqual(key, Prow.ViewKey("S-0032 - WEST ABUTMENT SECTION A-A"));
            // no two views of the set are alike that way
            var keys = Data.Value.Sheets.SelectMany(s => s.Views).Select(x => Prow.ViewKey(x.Name)).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }

        [Fact]
        public void The_window_shows_the_same_views()
        {
            string dir = Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard", "data");
            foreach (Prow.SheetDef s in Data.Value.Sheets)
            {
                var recs = ((JArr)Json.Parse(File.ReadAllText(Path.Combine(dir, s.Id + ".json")))).Cast<JObj>().ToList();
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

        // ------------------------------------------------------------ the model's sheets

        /// <summary>
        /// This project's model as the owner's photos show it: the title block
        /// writes Project Number (HTR), SHEET_Number01 to 05 and Sheet Number,
        /// so Sheet Number 0030 with GHD ZZ BD DR S is HTR-GHD-ZZ-BD-DR-S-0030.
        /// </summary>
        private static Prow.Numbering HtrNumbering()
        {
            return new Prow.Numbering
            {
                ProjectNumber = "HTR",
                Parts = Prow.PartParameters(new[]
                {
                    "SHEET_Number05", "Sheet Number", "SHEET_Number02", "SHEET_Number01", "Drawn By", "SHEET_Number04", "SHEET_Number03",
                }),
            };
        }

        private static Prow.ModelSheet Ms(long id, string number, string name, string parts = null, bool placeholder = false)
        {
            return new Prow.ModelSheet
            {
                Id = id, Number = number, Name = name, Placeholder = placeholder,
                Parts = parts == null ? new List<string> { "", "", "", "", "" } : parts.Split('-').ToList(),
            };
        }

        /// <summary>The model of the photos: 0020 and 0030 drawn, S-0011 made by v1.5, and two sheets that are no PRoW drawing.</summary>
        private static List<Prow.ModelSheet> HtrSheets()
        {
            Prow.ModelSheet steel = Ms(1, "0020", "STEELWORK GA SHEET 1", "GHD-ZZ-BD-DR-S");
            Prow.ModelSheet abutment = Ms(2, "0030", "ABUTMENT DETAILS", "GHD-ZZ-BD-DR-S");
            Prow.ModelSheet bearing = Ms(3, "HTR-GHD-PR-BD-DR-S-0011", "Bearing general arrangement and bearing schedule");
            foreach (var kv in new Dictionary<string, string>
            {
                ["Drawn By"] = "MU", ["Checked By"] = "HA", ["Designed By"] = "AK", ["Approved By"] = "Approver",
                ["Status"] = "FOR INFORMATION", ["Status Code"] = "S2", ["Comments"] = "",
            })
            {
                abutment.Values[kv.Key] = kv.Value;
                steel.Values[kv.Key] = kv.Key == "Status Code" ? "" : kv.Value;
            }
            foreach (var kv in new Dictionary<string, string>
            {
                ["Drawn By"] = "Author", ["Checked By"] = "Checker", ["Designed By"] = "Designer", ["Approved By"] = "Approver",
                ["Status"] = "", ["Status Code"] = "", ["Comments"] = "",
            })
                bearing.Values[kv.Key] = kv.Value;
            return new List<Prow.ModelSheet>
            {
                steel, abutment, bearing,
                Ms(4, "0021", "STEELWORK GA SHEET 2"),                 // no parts filled in: its Sheet Number says which drawing
                Ms(5, "0040", "PUMP ROOM", "GHD-ZZ-BD-DR-M"),          // another discipline's drawing 0040
                Ms(6, "A101", "COVER"),
            };
        }

        [Fact]
        public void A_drawing_number_is_written_from_project_number_parts_and_sheet_number()
        {
            Prow.Numbering n = HtrNumbering();
            Assert.Equal(new[] { "SHEET_Number01", "SHEET_Number02", "SHEET_Number03", "SHEET_Number04", "SHEET_Number05" }, n.Parts);
            Assert.Equal("SHEET_Number01\u201305", n.PartsLabel);
            Assert.Equal("HTR-GHD-ZZ-BD-DR-S-0030", Prow.DrawingNumber(Ms(1, "0030", "ABUTMENT DETAILS", "GHD-ZZ-BD-DR-S"), n));
            // the sheet v1.5 made: all of it in Sheet Number, no part filled in
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0011", Prow.DrawingNumber(Ms(2, "HTR-GHD-PR-BD-DR-S-0011", "Bearing"), n));
            // a part left empty is left out
            Assert.Equal("HTR-GHD-BD-DR-S-0030", Prow.DrawingNumber(Ms(3, "0030", "X", "GHD--BD-DR-S"), n));
            // no parts in the model: Sheet Number alone
            Assert.Equal("0030", Prow.DrawingNumber(Ms(1, "0030", "X", "GHD-ZZ-BD-DR-S"), new Prow.Numbering { ProjectNumber = "HTR" }));
            Assert.Equal("GHD-PR-BD-DR-S", Prow.PartsText(new[] { "GHD", "PR", "BD", "DR", "S" }));
            Assert.Equal("GHD-?-BD-DR-S", Prow.PartsText(new[] { "GHD", "", "BD", "DR", "S" }));
            Assert.Equal("(empty)", Prow.PartsText(new[] { "", " " }));
            // in the order of their number, whatever the order they are found in
            Assert.Equal(new[] { "SHEET_Number1", "Sheet_Number_2", "SHEET_Number10" },
                         Prow.PartParameters(new[] { "SHEET_Number10", "Sheet_Number_2", "SHEET_Number1", "Sheet Number", "SHEET_Number10" }));
            Assert.Equal("Sheet_Number_2", new Prow.Numbering { Parts = { "Sheet_Number_2" } }.PartsLabel);
        }

        [Fact]
        public void A_register_number_splits_into_project_code_parts_and_sheet_number()
        {
            Prow.NumberParts p = Prow.SplitNumber("HTR-GHD-PR-BD-DR-S-0031", "HTR", 5);
            Assert.Equal("HTR", p.Project);
            Assert.Equal(new[] { "GHD", "PR", "BD", "DR", "S" }, p.Parts);
            Assert.Equal("0031", p.Sheet);
            // a Project Number with a dash in it
            p = Prow.SplitNumber("HTR-01-GHD-PR-BD-DR-S-0031", "HTR-01", 5);
            Assert.Equal("HTR-01", p.Project);
            Assert.Equal("GHD", p.Parts[0]);
            Assert.Equal("0031", p.Sheet);
            // another project's code is still the first piece
            Assert.Equal("ABC", Prow.SplitNumber("ABC-GHD-PR-BD-DR-S-0031", "HTR", 5).Project);
            // what comes after the parts stays in Sheet Number
            Assert.Equal("0031-A", Prow.SplitNumber("HTR-GHD-PR-BD-DR-S-0031-A", "HTR", 5).Sheet);
            // fewer pieces than parts: as many parts as the number has
            p = Prow.SplitNumber("HTR-GHD-0031", "HTR", 5);
            Assert.Equal(new[] { "GHD" }, p.Parts);
            Assert.Equal("0031", p.Sheet);
            Assert.Empty(Prow.SplitNumber("HTR-0031", "HTR", 5).Parts);
            Assert.Equal(new[] { "GHD", "PR", "BD", "DR", "S" }, Prow.SplitNumber("HTR-GHD-PR-BD-DR-S-0031", "HTR", 12).Parts);
            // an empty piece, or none
            Assert.Null(Prow.SplitNumber("HTR-GHD--BD-DR-S-0031", "HTR", 5));
            Assert.Null(Prow.SplitNumber("HTR-GHD-PR-BD-DR-S-", "HTR", 5));
            Assert.Null(Prow.SplitNumber(" ", "HTR", 5));
            Assert.Null(Prow.SplitNumber("0031", "HTR", 5));
            // every number of the register splits for this project
            Assert.All(Data.Value.Register, r => Assert.Equal("HTR", Prow.SplitNumber(r.Number, "HTR", 5).Project));
        }

        [Fact]
        public void A_drawings_sheet_is_a_real_one_then_the_one_numbered_as_the_register_says()
        {
            var register = new List<Prow.RegisterEntry>
            {
                new Prow.RegisterEntry { Id = "S-0020", Number = "HTR-GHD-PR-BD-DR-S-0020", Title = "Steelwork GA (sheet 1)" },
                new Prow.RegisterEntry { Id = "S-0031", Number = "HTR-GHD-PR-BD-DR-S-0031", Title = "West abutment layout" },
            };
            var sheets = new List<Prow.ModelSheet>
            {
                Ms(1, "HTR-GHD-ZZ-BD-DR-S-0020", "a"), Ms(2, "HTR-GHD-PR-BD-DR-S-0020", "b"), Ms(3, "A101", "c"),
                Ms(4, "HTR-GHD-PR-BD-DR-S-0031", "d", placeholder: true), Ms(5, "OLD-S-0031", "e"),
            };
            var whole = new Prow.Numbering();
            Dictionary<string, Prow.ModelSheet> byDrawing = Prow.SheetsByDrawing(sheets, whole, register);
            Assert.Equal(2, byDrawing.Count);
            Assert.Equal(2, byDrawing["S-0020"].Id);        // the register's number
            Assert.Equal(5, byDrawing["s-0031"].Id);        // a real sheet before a placeholder
            // without the register: real sheets first, then by number
            Assert.Equal(2, Prow.SheetsByDrawing(sheets, whole)["S-0020"].Id);
            var zzFirst = new List<Prow.ModelSheet> { Ms(1, "HTR-GHD-ZZ-BD-DR-S-0020", "a"), Ms(2, "B-S-0020", "b") };
            Assert.Equal(2, Prow.SheetsByDrawing(zzFirst, whole)["S-0020"].Id);
            Assert.Equal(1, Prow.SheetsByDrawing(zzFirst, whole,
                                                 new[] { new Prow.RegisterEntry { Id = "S-0020", Number = "htr-ghd-zz-bd-dr-s-0020" } })["S-0020"].Id);
        }

        /// <summary>
        /// The owner's model, as v1.7 met it: SHEET_Number01 to SHEET_Number12,
        /// of which the title block writes five, and sheets for S-0010, S-0020,
        /// S-0021, S-0030 and S-0040. v1.7 wanted twelve parts in every
        /// register number and so made no sheet for the other six drawings.
        /// </summary>
        [Fact]
        public void A_model_with_more_number_parameters_than_its_title_block_writes_uses_as_many_as_its_sheets_fill_in()
        {
            List<string> names = Enumerable.Range(1, 12).Select(i => "SHEET_Number" + i.ToString("00")).Reverse().ToList();
            var n = new Prow.Numbering { ProjectNumber = "HTR", Parts = Prow.PartParameters(names) };
            Assert.Equal(12, n.Parts.Count);
            Assert.Equal(12, n.InUse);
            Assert.Equal("SHEET_Number01\u201312", n.PartsLabel);
            Func<long, string, string, Prow.ModelSheet> sheet = (id, number, parts) => new Prow.ModelSheet
            {
                Id = id, Number = number, Name = "X",
                Parts = (parts ?? "").Split('-').Concat(Enumerable.Repeat("", 12)).Take(12).ToList(),
            };
            var sheets = new List<Prow.ModelSheet>
            {
                sheet(1, "0010", "GHD-ZZ-BD-DR-S"), sheet(2, "0020", "GHD-ZZ-BD-DR-S"), sheet(3, "0021", "GHD-ZZ-BD-DR-S"),
                sheet(4, "0030", "GHD-ZZ-BD-DR-S"), sheet(5, "0040", "GHD-ZZ-BD-DR-S"),
                sheet(6, "A101", null),                                       // none filled in
            };
            Assert.Equal("GHD-ZZ-BD-DR-S", Prow.PartsText(sheets[3].Parts));   // not GHD-ZZ-BD-DR-S-?-?-?-?-?-?-?
            Assert.Equal("HTR-GHD-ZZ-BD-DR-S-0030", Prow.DrawingNumber(sheets[3], n));

            // the sheets fill in five
            n.Used = Prow.PartsInUse(sheets);
            Assert.Equal(5, n.Used);
            Assert.Equal(5, n.InUse);
            Assert.Equal("SHEET_Number01\u201305", n.PartsLabel);
            Assert.Equal(new[] { "S-0010", "S-0020", "S-0021", "S-0030", "S-0040" },
                         Prow.SheetsByDrawing(sheets, n, Data.Value.Register).Keys.OrderBy(k => k, StringComparer.Ordinal));
            Prow.SheetPlan plan = Prow.PlanSheets(Data.Value.Register, sheets, n, new Prow.SheetOptions { Split = true, Caps = true });
            Assert.Equal(new[] { "S-0011", "S-0015", "S-0031", "S-0032", "S-0033", "S-0050" }, plan.Makeable.Select(d => d.Entry.Id));
            Assert.Equal(plan.Missing.Count(), plan.Makeable.Count());
            Prow.DrawingPlan west = plan.Drawings.Single(d => d.Entry.Id == "S-0031");
            Assert.Equal("0031", west.Number);
            Assert.Equal(new[] { "GHD", "PR", "BD", "DR", "S" }, west.Parts);
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0031", west.DrawingNumber);
            // the sheets in the model: their five parts against the register's, the other seven left alone
            Prow.DrawingPlan abutment = plan.Drawings.Single(d => d.Entry.Id == "S-0030");
            Assert.True(abutment.Reparts && !abutment.Renumber);
            Assert.Equal(5, abutment.Parts.Count);

            // a model whose sheets fill none in: the register's numbers give as many parts as they have
            n.Used = Prow.PartsInUse(new List<Prow.ModelSheet>());
            Assert.Equal(0, n.Used);
            plan = Prow.PlanSheets(Data.Value.Register, new List<Prow.ModelSheet>(), n, new Prow.SheetOptions { Split = true });
            Assert.Equal(Data.Value.Register.Count, plan.Makeable.Count());
            Assert.All(plan.Makeable, d => Assert.Equal(12, d.Parts.Count));
            Assert.All(plan.Makeable, d => Assert.Equal(5, d.Parts.Count(x => x.Length > 0)));
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0031", plan.Drawings.Single(d => d.Entry.Id == "S-0031").DrawingNumber);
        }

        [Fact]
        public void The_parts_in_use_are_what_most_real_sheets_fill_in()
        {
            Func<string, bool, Prow.ModelSheet> sheet = (parts, placeholder) => new Prow.ModelSheet
            {
                Placeholder = placeholder, Parts = parts.Split('-').Concat(Enumerable.Repeat("", 12)).Take(12).ToList(),
            };
            Assert.Equal(0, Prow.PartsInUse(null));
            Assert.Equal(0, Prow.PartsInUse(new[] { sheet("", false), sheet(" ", false) }));
            // by the last part filled in, a gap before it counted
            Assert.Equal(5, Prow.PartsInUse(new[] { sheet("GHD--BD-DR-S", false) }));
            // most sheets win over an odd one, and placeholders do not count
            Assert.Equal(5, Prow.PartsInUse(new[]
            {
                sheet("GHD-ZZ-BD-DR-S", false), sheet("GHD-ZZ-BD-DR-S", false), sheet("A-B-C-D-E-F", false),
                sheet("A-B-C-D-E-F", true), sheet("A-B-C-D-E-F", true),
            }));
            // as many on two counts: the larger
            Assert.Equal(6, Prow.PartsInUse(new[] { sheet("GHD-ZZ-BD-DR-S", false), sheet("A-B-C-D-E-F", false) }));
            // no more than the parameters there are, used or not
            var n = new Prow.Numbering { Parts = { "SHEET_Number01", "SHEET_Number02" }, Used = 5 };
            Assert.Equal(2, n.InUse);
        }

        [Fact]
        public void In_this_projects_model_a_sheet_is_the_drawing_its_title_block_numbers()
        {
            Prow.Numbering n = HtrNumbering();
            List<Prow.ModelSheet> sheets = HtrSheets();
            Dictionary<string, Prow.ModelSheet> by = Prow.SheetsByDrawing(sheets, n, Data.Value.Register);
            Assert.Equal(new[] { "S-0011", "S-0020", "S-0021", "S-0030" }, by.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Equal(2, by["S-0030"].Id);
            Assert.Equal(3, by["S-0011"].Id);                       // all of its number in Sheet Number
            Assert.Equal(4, by["S-0021"].Id);                       // no parts filled in, Sheet Number 0021
            Assert.Equal("S-0030", Prow.DrawingOf(sheets[1], n, Data.Value.Register));
            Assert.Null(Prow.DrawingOf(sheets[4], n, Data.Value.Register));     // HTR-GHD-ZZ-BD-DR-M-0040
            // with no parts in the model, 0021 is no drawing
            Assert.Null(Prow.DrawingOf(sheets[3], new Prow.Numbering { ProjectNumber = "HTR" }, Data.Value.Register));
        }

        [Fact]
        public void Create_sheets_numbers_new_drawings_by_their_parts_and_locks_out_the_ones_the_model_has()
        {
            Prow.Numbering n = HtrNumbering();
            List<Prow.ModelSheet> sheets = HtrSheets();
            var o = new Prow.SheetOptions { Split = true, Caps = true, FillFrom = sheets[1] };
            Prow.SheetPlan plan = Prow.PlanSheets(Data.Value.Register, sheets, n, o);
            Assert.True(plan.Split);
            Assert.Empty(plan.OtherProjects);
            Assert.Equal(new[] { "Checked By", "Designed By", "Drawn By", "Status", "Status Code" }, plan.Fill.Select(kv => kv.Key));
            Assert.Equal("FOR INFORMATION", plan.Fill.Single(kv => kv.Key == "Status").Value);

            // a sheet for each drawing the model lacks, but S-0040, whose Sheet Number another drawing has
            Assert.Equal(new[] { "S-0010", "S-0015", "S-0031", "S-0032", "S-0033", "S-0040", "S-0050" }, plan.Missing.Select(d => d.Entry.Id));
            Assert.Equal(new[] { "S-0010", "S-0015", "S-0031", "S-0032", "S-0033", "S-0050" }, plan.Makeable.Select(d => d.Entry.Id));
            Assert.Equal("Sheet Number 0040 is taken by 0040 - PUMP ROOM", plan.Drawings.Single(d => d.Entry.Id == "S-0040").Locked);
            Prow.DrawingPlan west = plan.Drawings.Single(d => d.Entry.Id == "S-0031");
            Assert.Equal("0031", west.Number);
            Assert.Equal(new[] { "GHD", "PR", "BD", "DR", "S" }, west.Parts);
            Assert.Equal("WEST ABUTMENT LAYOUT", west.Name);
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0031", west.DrawingNumber);
            Assert.Equal(new[] { "Checked By", "Designed By", "Drawn By", "Status", "Status Code" }, west.Fill);

            // and what the sheets in the model are given
            Assert.Equal(new[] { "S-0011", "S-0020", "S-0021", "S-0030" }, plan.Updates.Select(d => d.Entry.Id));
            Prow.DrawingPlan bearing = plan.Drawings.Single(d => d.Entry.Id == "S-0011");
            Assert.True(bearing.Renumber && bearing.Reparts && bearing.Rename);     // 0011, GHD-PR-BD-DR-S, in capitals
            Assert.Null(bearing.RenumberBlocked);
            Assert.Equal("BEARING GENERAL ARRANGEMENT AND BEARING SCHEDULE", bearing.Name);
            Assert.Equal(new[] { "Checked By", "Designed By", "Drawn By", "Status", "Status Code" }, bearing.Fill);   // Revit's "Author" is no name
            Prow.DrawingPlan steel = plan.Drawings.Single(d => d.Entry.Id == "S-0020");
            Assert.False(steel.Renumber);
            Assert.True(steel.Reparts);                                            // ZZ for PR
            Assert.True(steel.Rename);                                             // STEELWORK GA (SHEET 1)
            Assert.Equal(new[] { "Status Code" }, steel.Fill);                      // only what it has not filled in
            Prow.DrawingPlan deck = plan.Drawings.Single(d => d.Entry.Id == "S-0021");
            Assert.False(deck.Renumber);
            Assert.True(deck.Reparts && deck.Rename);
            Assert.Empty(deck.Fill);                                               // the parameters are not on it
            Prow.DrawingPlan abutment = plan.Drawings.Single(d => d.Entry.Id == "S-0030");
            Assert.True(abutment.Reparts && abutment.Rename && !abutment.Renumber);
            Assert.Equal("ABUTMENT GENERAL ARRANGEMENT", abutment.Name);
            Assert.Empty(abutment.Fill);                                           // the sheet they come from
            Assert.Equal(0, plan.InLine);

            // names as the register writes them, without capitals
            o.Caps = false;
            Assert.Equal("West abutment layout", Prow.PlanSheets(Data.Value.Register, sheets, n, o).Drawings.Single(d => d.Entry.Id == "S-0031").Name);
            // a parameter skipped is neither given nor filled in
            o.Skip.Add("Status Code");
            plan = Prow.PlanSheets(Data.Value.Register, sheets, n, o);
            Assert.DoesNotContain("Status Code", plan.Drawings.Single(d => d.Entry.Id == "S-0031").Fill);
            Assert.Empty(plan.Drawings.Single(d => d.Entry.Id == "S-0020").Fill);
        }

        [Fact]
        public void With_sheet_number_holding_the_whole_number_the_sheets_are_offered_as_before()
        {
            // the sheets the markups were made on, as the dashboard records them
            List<Prow.ModelSheet> sheets = Data.Value.Sheets.Where(s => s.ExistingNumber != null)
                .Select((s, i) => new Prow.ModelSheet { Id = i + 1, Number = s.ExistingNumber, Name = s.ExistingTitle }).ToList();
            Prow.SheetPlan plan = Prow.PlanSheets(Data.Value.Register, sheets, new Prow.Numbering { ProjectNumber = "HTR" });
            Assert.False(plan.Split);
            Assert.Equal(new[] { "S-0011", "S-0015", "S-0031", "S-0032", "S-0033", "S-0050" }, plan.Makeable.Select(d => d.Entry.Id));
            Assert.Equal(plan.Missing.Count(), plan.Makeable.Count());
            Assert.Equal(new[] { "S-0020", "S-0021", "S-0030", "S-0040" }, plan.Updates.Select(d => d.Entry.Id));
            Assert.All(plan.Updates, d => Assert.True(d.Renumber && d.Rename && !d.Reparts && d.Parts == null));
            Assert.Equal(1, plan.InLine);                                           // S-0010
            Prow.DrawingPlan deck = plan.Updates.Single(d => d.Entry.Id == "S-0021");
            Assert.Equal("HTR-GHD-ZZ-BD-DR-S-0021", deck.Sheet.Number);
            Assert.Equal("Steelwork GA sheet 2", deck.Sheet.Name);
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0021", deck.Number);
            Assert.Equal("Bridge deck general arrangement", deck.Name);
            // parts in the model but the split turned off: whole numbers, the parts left alone
            Prow.SheetPlan off = Prow.PlanSheets(Data.Value.Register, sheets, HtrNumbering(), new Prow.SheetOptions { Split = false });
            Assert.False(off.Split);
            deck = off.Updates.Single(d => d.Entry.Id == "S-0021");
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0021", deck.Number);
            Assert.Null(deck.Parts);
            Assert.False(deck.Reparts);
        }

        [Fact]
        public void A_sheet_is_renumbered_or_renamed_only_where_it_differs_from_the_register()
        {
            var entry = new Prow.RegisterEntry { Id = "S-0031", Number = "HTR-GHD-PR-BD-DR-S-0031", Title = "West abutment layout" };
            Func<Prow.RegisterEntry, string, string, Prow.SheetPlan> plan = (r, number, name) => Prow.PlanSheets(
                new[] { r }, new List<Prow.ModelSheet> { new Prow.ModelSheet { Id = 1, Number = number, Name = name } }, new Prow.Numbering());
            // spaces at either end are no difference
            Assert.Equal(1, plan(entry, " HTR-GHD-PR-BD-DR-S-0031 ", "West abutment layout ").InLine);
            // case is
            Prow.DrawingPlan u = Assert.Single(plan(entry, "HTR-GHD-PR-BD-DR-S-0031", "West Abutment Layout").Updates);
            Assert.False(u.Renumber);
            Assert.True(u.Rename);
            u = Assert.Single(plan(entry, "htr-ghd-pr-bd-dr-s-0031", "West abutment layout").Updates);
            Assert.True(u.Renumber);
            Assert.Null(u.RenumberBlocked);
            Assert.False(u.Rename);
            // a register entry without a title leaves the name, one without a number the number
            var untitled = new Prow.RegisterEntry { Id = "S-0031", Number = "HTR-GHD-PR-BD-DR-S-0031", Title = " " };
            Assert.Equal(1, plan(untitled, "HTR-GHD-PR-BD-DR-S-0031", "Anything").InLine);
            var unnumbered = new Prow.RegisterEntry { Id = "S-0031", Number = null, Title = "West abutment layout" };
            Assert.Equal(1, plan(unnumbered, "X-S-0031", "West abutment layout").InLine);
            // no sheet: a new one, which needs a number
            Assert.Single(Prow.PlanSheets(new[] { entry }, new List<Prow.ModelSheet>(), new Prow.Numbering()).Makeable);
            Assert.Equal("the register gives it no number",
                         Prow.PlanSheets(new[] { unnumbered }, new List<Prow.ModelSheet>(), new Prow.Numbering()).Drawings.Single().Locked);
            // in capitals, a name in capitals is no difference
            Assert.Equal(1, Prow.PlanSheets(new[] { entry },
                                            new List<Prow.ModelSheet> { new Prow.ModelSheet { Id = 1, Number = entry.Number, Name = "WEST ABUTMENT LAYOUT" } },
                                            new Prow.Numbering(), new Prow.SheetOptions { Caps = true }).InLine);
            // a Sheet Number another sheet has is shown, not offered
            var model = new List<Prow.ModelSheet>
            {
                Ms(1, "HTR-GHD-PR-BD-DR-S-0031", "WEST ABUTMENT LAYOUT"),
                Ms(2, "0031", "PUMP ROOM", "GHD-ZZ-BD-DR-M"),
            };
            Prow.DrawingPlan west = Prow.PlanSheets(new[] { entry }, model, HtrNumbering(), new Prow.SheetOptions { Caps = true }).Drawings.Single();
            Assert.Equal(1, west.Sheet.Id);
            Assert.True(west.Renumber && west.Reparts && !west.Rename);
            Assert.Equal("0031 - PUMP ROOM has it", west.RenumberBlocked);
            // two new drawings wanting one Sheet Number: the first has it
            var twins = new[]
            {
                entry, new Prow.RegisterEntry { Id = "S-0031X", Number = "HTR-GHD-PR-BD-DR-X-0031", Title = "Twin" },
            };
            Prow.SheetPlan both = Prow.PlanSheets(twins, new List<Prow.ModelSheet>(), HtrNumbering());
            Assert.Null(both.Drawings[0].Locked);
            Assert.Equal("Sheet Number 0031 goes to S-0031 already", both.Drawings[1].Locked);
            // a number with fewer parts fills in as many, the title block leaving out the empty ones
            var short1 = new Prow.RegisterEntry { Id = "S-0099", Number = "HTR-S-0099", Title = "Short" };
            Prow.DrawingPlan shortPlan = Prow.PlanSheets(new[] { short1 }, new List<Prow.ModelSheet>(), HtrNumbering()).Drawings.Single();
            Assert.Null(shortPlan.Locked);
            Assert.Equal("0099", shortPlan.Number);
            Assert.Equal(new[] { "S", "", "", "", "" }, shortPlan.Parts);
            Assert.Equal("S", Prow.PartsText(shortPlan.Parts));
            Assert.Equal("HTR-S-0099", shortPlan.DrawingNumber);
            // and a sheet with more parts filled in than that has those left over emptied
            Prow.DrawingPlan shorter = Prow.PlanSheets(new[] { short1 }, new List<Prow.ModelSheet> { Ms(1, "0099", "SHORT", "GHD-ZZ-BD-DR-S") },
                                                       HtrNumbering(), new Prow.SheetOptions { Caps = true }).Drawings.Single();
            Assert.Equal(1, shorter.Sheet.Id);
            Assert.True(shorter.Reparts && !shorter.Renumber && !shorter.Rename);
            Assert.Equal(new[] { "S", "", "", "", "" }, shorter.Parts);
            // a number that does not split into the parts: one with an empty piece
            var gap = new Prow.RegisterEntry { Id = "S-0099", Number = "HTR-GHD--BD-DR-S-0099", Title = "Gap" };
            Assert.Equal("HTR-GHD--BD-DR-S-0099 does not split into Project Number, SHEET_Number01\u201305 and Sheet Number",
                         Prow.PlanSheets(new[] { gap }, new List<Prow.ModelSheet>(), HtrNumbering()).Drawings.Single().Locked);
            // a register of another project
            var other = new Prow.RegisterEntry { Id = "S-0031", Number = "ABC-GHD-PR-BD-DR-S-0031", Title = "West" };
            Assert.Equal(new[] { "ABC" }, Prow.PlanSheets(new[] { other }, new List<Prow.ModelSheet>(), HtrNumbering()).OtherProjects);
        }

        [Fact]
        public void Not_filled_in_is_empty_or_what_revit_gives_every_new_sheet()
        {
            Assert.True(Prow.NotFilledIn("Drawn By", "Author"));
            Assert.True(Prow.NotFilledIn("Approved By", " Approver "));
            Assert.True(Prow.NotFilledIn("Checked By", "Checker"));
            Assert.True(Prow.NotFilledIn("Designed By", "Designer"));
            Assert.True(Prow.NotFilledIn("Status", " "));
            Assert.True(Prow.NotFilledIn("Status", null));
            Assert.False(Prow.NotFilledIn("Drawn By", "MU"));
            Assert.False(Prow.NotFilledIn("Comments", "Author"));       // only where Revit puts it
            var from = new Prow.ModelSheet();
            from.Values["Status"] = "FOR INFORMATION ";
            from.Values["Approved By"] = "Approver";
            from.Values["SHEET_Number02"] = "ZZ";
            from.Values["Comments"] = "";
            List<KeyValuePair<string, string>> give = Prow.FillValues(from, HtrNumbering());
            Assert.Equal(new[] { "Status" }, give.Select(kv => kv.Key));
            Assert.Equal("FOR INFORMATION", give[0].Value);
            Assert.Empty(Prow.FillValues(from, HtrNumbering(), new[] { "Status" }));
            Assert.Empty(Prow.FillValues(null, HtrNumbering()));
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
            Assert.Equal(475.96, d.P1.Y, 6);         // on the model's lines: 476.151 and 523.649 on the PDF
            Assert.Equal(523.46, d.P2.Y, 6);
            Assert.Equal(-1, d.Witness.X, 6);
            Assert.Equal(76.779 - 54.927, d.Offset, 6);
            Assert.Equal(47.5, d.PaperLength, 6);
            Assert.Equal("950 mm", d.Text);
            Assert.Equal(20.0, d.Calibration);
        }

        [Fact]
        public void Every_dimension_is_understood_and_measures_what_it_says()
        {
            int numbers = 0, corrected = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(e => e.Category == "dim"))
                {
                    ProwPlan.DimOp d = ProwPlan.DimensionOf(e);
                    Assert.True(d != null, e.Id);
                    double? n = ProwPlan.DimNumber(d.Text);
                    if (n == null || d.Calibration == null) continue;
                    numbers++;
                    // a figure measures at the calibration Bluebeam had - but on S-0033's joint plans, sketched at 86.6 % of it:
                    // there the figures are the model's, and measure at the scale the sketch really has
                    Prow.ViewDef v = e.ViewId != null ? s.View(e.ViewId) : null;
                    bool own = v != null && v.Rescaled;
                    double at = own ? v.DrawScale : d.Calibration.Value;
                    if (own) corrected++;
                    Assert.True(Math.Abs(n.Value - d.PaperLength * at) <= Math.Max(1.5, 0.006 * n.Value), e.Id + " " + d.Text);
                    // where the view is at that scale, Revit's own figure is right
                    Assert.Null(ProwPlan.DimOverride(d, at, null));
                }
            Assert.Equal(232 + 3, numbers);      // three on S-0033 had no figure: they carry the one AK typed beside them
            Assert.Equal(11 + 8, corrected);     // the west joint plan's and the east one's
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
            Assert.Equal(17 - 3, blanks);        // three on S-0033 carry the figure AK typed beside them now
            Assert.Equal(233 + 3 + 43, numbers); // 232 measured in Bluebeam, those three, S-0020's "500" typed, 43 of the details drawn again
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
            Assert.Equal(303.2, l.Tip.Y, 6);         // on the face of the plinth: 303.096 on the PDF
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

        // ------------------------------------------------------------ lists

        [Fact]
        public void A_list_marker_is_a_number_a_letter_or_a_bullet_before_the_item()
        {
            ProwPlan.Marker m = ProwPlan.MarkerOf("1. THIS OUTLINE CONSTRUCTION SEQUENCE");
            Assert.Equal(ProwPlan.ListKind.Numbers, m.Kind);
            Assert.Equal(1, m.Number);
            Assert.Equal("THIS OUTLINE CONSTRUCTION SEQUENCE", m.Text);
            Assert.Equal(3, m.TextStart);
            m = ProwPlan.MarkerOf("   c) PROPS (ERECTION)");
            Assert.Equal(ProwPlan.ListKind.LowerLetters, m.Kind);
            Assert.Equal(3, m.Number);
            Assert.Equal(3, m.Lead);
            Assert.Equal(ProwPlan.ListKind.LowerLetters, ProwPlan.MarkerOf("b. DYNAMIC LOAD TESTING:").Kind);
            Assert.Equal(12, ProwPlan.MarkerOf("(12) TRESTLES").Number);
            Assert.Equal(ProwPlan.ListKind.UpperLetters, ProwPlan.MarkerOf("B) SECOND").Kind);
            Assert.Equal(ProwPlan.ListKind.Bullet, ProwPlan.MarkerOf("- ALL TRANSITION FIXED").Kind);
            Assert.Equal(ProwPlan.ListKind.Bullet, ProwPlan.MarkerOf("\u2022 ITEM").Kind);
            // not items Revit can list, or not items at all
            foreach (string s in new[] { "a1) TOP CHORD BOLTED SPLICE", "ii. SECOND", "1.5 M", "1:20", "2 No. M20 BOLTS",
                                         "e.g. GRAVEL", "* SEE NOTE 3", "-5.000", "A. N. OTHER", "1.", "NOTES" })
                Assert.Null(ProwPlan.MarkerOf(s));
        }

        private static List<ProwPlan.TextOp> Notes(string id)
        {
            return ProwPlan.Build(El(id), Data.Value.Styles).Texts;
        }

        /// <summary>The notes found in an element's lines, where the data says what they are.</summary>
        private static List<ProwPlan.TextOp> NotesOfItsLines(string id)
        {
            var bare = new Prow.Element { Id = id, Texts = El(id).Texts };
            return ProwPlan.Build(bare, Data.Value.Styles).Texts;
        }

        [Fact]
        public void Numbered_notes_become_a_revit_list_with_each_item_kept_whole()
        {
            // the sheet's NOTES on S-0015: the heading, then three items that run over several lines
            List<ProwPlan.TextOp> notes = Notes("S-0015/530");
            Assert.Equal(2, notes.Count);
            Assert.False(notes[0].IsList);
            Assert.Equal("NOTES", notes[0].Text);
            ProwPlan.TextOp list = notes[1];
            Assert.True(list.IsList);
            Assert.Equal(new[] { 1, 2, 3 }, list.Paras.Select(p => p.Number));
            Assert.All(list.Paras, p => Assert.Equal(ProwPlan.ListKind.Numbers, p.Kind));
            Assert.All(list.Paras, p => Assert.Equal(0, p.Level));
            Assert.Equal("THIS OUTLINE CONSTRUCTION SEQUENCE IS INDICATIVE ONLY AND IS TO BE AGREED\v" +
                         "BETWEEN THE PERMANENT WORKS DESIGNER (GHD), THE MAIN CONTRACTOR (FUW)\v" +
                         "AND ITS SUB-CONTRACTORS, THE CLIENT (PW) AND HAVANT BOROUGH COUNCIL'S\v" +
                         "TECHNICAL APPROVAL AUTHORITY (TAA).", list.Paras[0].Text);
            Assert.Equal("ALL LIFTING WEIGHT ESTIMATES ARE TO BE VALIDATED BY THE STEELWORK\vFABRICATOR.", list.Paras[2].Text);
            // Revit is given the items, "\r" between them; the markup's lines are kept for where Revit will not take a list
            Assert.Equal(string.Join("\r", list.Paras.Select(p => p.Text)), list.Text);
            Assert.StartsWith("1. THIS OUTLINE CONSTRUCTION SEQUENCE IS INDICATIVE ONLY AND IS TO BE AGREED\rBETWEEN", list.Plain);
            Assert.Equal(9 - 1, list.Plain.Split('\r').Length);
        }

        [Fact]
        public void Sub_points_are_a_level_further_in()
        {
            ProwPlan.TextOp list = Notes("S-0015/675")[1];      // TEMPORARY WORKS DESIGN REQUIREMENTS
            Assert.Equal(new[] { "N1/0", "N2/0", "L1/1", "L2/1", "L3/1", "L4/1", "L5/1" }, Shape(list.Paras));
            Assert.Equal("WORKING PLATFORM OR FOUNDATIONS FOR LAYDOWN / WORKING AREA\v(ERECTION)", list.Paras[3].Text);
            Assert.Equal(new[] { 0 }, ProwPlan.ListStarts(list.Paras).Distinct());
        }

        /// <summary>"N1/0": kind (Numbers, Letters, Bullet, - for none), number, level.</summary>
        private static IEnumerable<string> Shape(IEnumerable<ProwPlan.Para> paras)
        {
            return paras.Select(p => (p.Kind == ProwPlan.ListKind.Numbers ? "N" : p.Kind == ProwPlan.ListKind.LowerLetters ? "L"
                                      : p.Kind == ProwPlan.ListKind.Bullet ? "B" : "-") + p.Number + "/" + p.Level);
        }

        [Fact]
        public void An_items_next_lines_under_its_text_stay_in_it()
        {
            // S-0011's bearing replacement notes: each item's next lines start under its text, not its number
            List<ProwPlan.TextOp> notes = NotesOfItsLines("S-0011/98");
            Assert.Equal(2, notes.Count);
            Assert.Equal("BEARING REPLACEMENT NOTES", notes[0].Text);
            ProwPlan.TextOp list = notes[1];
            Assert.Equal(3, list.Paras.Count);
            Assert.Equal("BRIDGE TO BE JACKED AT DESIGNATED JACKING POINTS\vMAXIMUM JACKING FORCE 180KN PER JACK", list.Paras[0].Text);
            Assert.Equal(2, list.Paras[2].Text.Count(c => c == '\v'));
            // the safety box every sheet carries: three numbered risks under CONSTRUCTION
            ProwPlan.TextOp she = NotesOfItsLines("S-0033/9").Single(t => t.IsList);
            Assert.Equal(new[] { 1, 2, 3 }, she.Paras.Select(p => p.Number));
            Assert.StartsWith("CONTRACTOR TO BE AWARE OF TEMPORARY WORKS\vREQUIREMENTS", she.Paras[1].Text);
        }

        [Fact]
        public void Lines_that_are_not_items_stay_paragraphs_of_their_own()
        {
            // a) to g) are a list; a1) to x1) are labels Revit's lists cannot write
            ProwPlan.TextOp list = Notes("S-0015/218")[1];
            Assert.Equal(15, list.Paras.Count);
            Assert.Equal(7, list.Paras.Count(p => p.Kind == ProwPlan.ListKind.LowerLetters));
            Assert.Equal("a1) TOP CHORD BOLTED SPLICE", list.Paras[7].Text);
            Assert.Equal(ProwPlan.ListKind.None, list.Paras[7].Kind);
            Assert.Equal("VERTICAL END POST SHS 200x200x12.5 S355J2H", list.Paras[6].Text);
            // a heading before the items: "COMPLETE WITH" a) b)
            ProwPlan.TextOp withList = Assert.Single(Notes("S-0015/219"));
            Assert.Equal(new[] { ProwPlan.ListKind.None, ProwPlan.ListKind.None, ProwPlan.ListKind.LowerLetters, ProwPlan.ListKind.LowerLetters },
                         withList.Paras.Select(p => p.Kind));
            // a dash is a bullet, and the line it ran on to stays in the item
            ProwPlan.TextOp bullet = Assert.Single(Notes("S-0011/87"));
            Assert.Equal(ProwPlan.ListKind.Bullet, Assert.Single(bullet.Paras).Kind);
            Assert.Equal("ALL TRANSITION FIXED AND ROTATION\vALL ROUND", bullet.Paras[0].Text);
        }

        [Fact]
        public void A_list_broken_by_a_paragraph_goes_on_from_its_number()
        {
            // S-0040's piling notes: 4. has sub-points a. b., then a line under 4.'s text, then 5.
            List<ProwPlan.TextOp> notes = NotesOfItsLines("S-0040/64");
            ProwPlan.TextOp piling = notes.Single(t => t.IsList && t.Paras.Count == 8);
            Assert.Equal(new[] { "N1/0", "N2/0", "N3/0", "N4/0", "L1/1", "L2/1", "-0/1", "N5/0" }, Shape(piling.Paras));
            Assert.Equal("(THE TERM SETTLEMENT INCLUDES ELASTIC SHORTENING OF THE PILE ITSELF)", piling.Paras[6].Text);
            // Revit starts the list again after that line: it is started at 5
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 5 }, ProwPlan.ListStarts(piling.Paras));
            // b. on its own, after a. in a note above it, starts at b
            ProwPlan.TextOp b = notes.Single(t => t.IsList && t.Paras[0].Text.StartsWith("DYNAMIC LOAD TESTING:", StringComparison.Ordinal));
            Assert.Equal(new[] { 2 }, ProwPlan.ListStarts(b.Paras));
        }

        [Fact]
        public void A_list_revit_would_number_otherwise_stays_as_written()
        {
            Func<string, double, Prow.TextLine> line = (text, y) => new Prow.TextLine
            {
                Text = text, Baseline = new P(10, y), CapTopLeft = new P(10, y + 2.5), WidthMm = 1.7 * text.Length,
            };
            var styles = new Prow.Styles();
            Assert.Null(ProwPlan.ListParagraphs(new[] { line("1. ONE", 100), line("2. TWO", 96), line("4. FOUR", 92) }, styles));
            Assert.Null(ProwPlan.ListParagraphs(new[] { line("a) ONE", 100), line("1. TWO", 96) }, styles));
            Assert.Null(ProwPlan.ListParagraphs(new[] { line("NOTES", 100), line("THE END", 96) }, styles));
            List<ProwPlan.Para> ok = ProwPlan.ListParagraphs(new[] { line("3. THREE", 100), line("4. FOUR", 96) }, styles);
            Assert.Equal(new[] { 3, 0 }, ProwPlan.ListStarts(ok));
            // grouped as before where the lines further in are no list Revit can write
            Prow.Element e = new Prow.Element { Id = "X/1" };
            e.Texts.Add(line("1. ONE", 100));
            e.Texts.Add(new Prow.TextLine { Text = "MORE", Baseline = new P(14, 96), CapTopLeft = new P(14, 98.5), WidthMm = 7 });
            e.Texts.Add(line("3. THREE", 92));
            Assert.Equal(3, ProwPlan.Build(e, styles).Texts.Count);
            Assert.All(ProwPlan.Build(e, styles).Texts, t => Assert.False(t.IsList));
        }

        [Fact]
        public void Notes_without_a_list_are_written_as_before()
        {
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(x => x.Notes.Count == 0))
                    foreach (ProwPlan.TextOp t in ProwPlan.Build(e, Data.Value.Styles).Texts.Where(x => !x.IsList))
                    {
                        Assert.Equal(t.Plain, t.Text);
                        Assert.DoesNotContain("\v", t.Text);
                    }
            Func<bool, int> lists = copied => Data.Value.Sheets.SelectMany(s => s.Elements).Where(e => e.Notes.Count > 0 == copied)
                .SelectMany(e => ProwPlan.Build(e, Data.Value.Styles).Texts).Count(t => t.IsList);
            Assert.Equal(10, lists(false));
            Assert.Equal(9, lists(true));      // one in each of the notes copied in from other drawings
        }

        [Fact]
        public void A_line_under_words_as_long_as_they_are_is_their_underline()
        {
            // AK's headings, one of them underlined in three pieces; the titles of the details drawn again; the copied headings
            var headings = new Dictionary<string, string>
            {
                { "S-0011/81", "KEY" }, { "S-0011/90", "TYPE 1.6" }, { "S-0011/91", "TYPE 1.1" }, { "S-0011/92", "TYPE 1.2" },
                { "S-0015/201", "EXPLODED VIEW OF ~\u2153 BRIDGE*" }, { "S-0015/530", "NOTES" },
                { "S-0015/675", "TEMPORARY WORKS DESIGN REQUIREMENTS" }, { "S-0015/1006", "REFERENCE DRAWINGS" },
                { "S-0015/1060", "STEELWORK 7850 kg/m\u00b3" }, { "S-0011/98", "BEARING REPLACEMENT NOTES" },
                { "S-0040/64", "NOTES|FOUNDATIONS|PILING" }, { "S-0011/124", "SECTION A-A BEARING PLINTH" },
                { "S-0033/201", "SECTION A-A" }, { "S-0033/227", "DURBAR FIXING DETAIL - PLAN" }, { "S-0033/241", "DETAIL 2 - ANGLE" },
                { "S-0040/110", "PILE HEAD DETAIL" }, { "S-0011/75", "TYPICAL BEARING PLINTH DETAIL" },     // the last in the snapshot left as an option
            };
            var found = new Dictionary<string, string>();
            foreach (Prow.Element e in Data.Value.Sheets.SelectMany(s => s.Elements).Where(x => !x.Excluded))
            {
                ProwPlan.ElementPlan p = ProwPlan.Build(e, Data.Value.Styles);
                List<ProwPlan.Para> under = p.Texts.Where(t => t.Paras != null).SelectMany(t => t.Paras).Where(x => x.Underline).ToList();
                if (under.Count == 0) continue;
                found[e.Id] = string.Join("|", under.Select(x => x.Text));
                Assert.All(under, x => Assert.False(x.Blank));
                if (e.Category == "snapshot") continue;
                // the underline is not drawn as well
                Assert.Empty(p.Regions);
                foreach (ProwPlan.CurveOp c in p.Curves.Where(c => c.Points.Count == 2))
                    Assert.DoesNotContain(e.Texts, t => Math.Abs((t.Baseline - c.Points[0]).Dot(t.Up)) < 1.5 && c.Points[0].DistanceTo(t.Baseline) < 3);
            }
            Assert.Equal(headings.OrderBy(x => x.Key), found.OrderBy(x => x.Key));
            // the rest of such a note is as it was, and it is no list
            ProwPlan.TextOp key = Notes("S-0011/81").First();
            Assert.False(key.IsList);
            Assert.Equal(key.Plain, key.Text);
            // a line that is longer, or further down, is a line: a table's, a box's
            var styles = new Prow.Styles();
            Func<double, double, double, ProwPlan.ElementPlan> with = (from, to, down) =>
            {
                var e = new Prow.Element { Id = "X/1" };
                e.Texts.Add(new Prow.TextLine { Text = "WORDS", Baseline = new P(10, 50), CapTopLeft = new P(10, 52.5), WidthMm = 10 });
                e.Lines.Add(new Prow.Polyline { Points = new List<P> { new P(from, 50 - down), new P(to, 50 - down) } });
                return ProwPlan.Build(e, styles);
            };
            Assert.Empty(with(10, 20, 0.6).Curves);
            Assert.True(with(10, 20, 0.6).Texts.Single().Paras.Single().Underline);
            foreach (ProwPlan.ElementPlan p in new[] { with(8, 22, 0.6), with(10, 20, 1.6), with(10, 15, 0.6), with(10, 20, -1.2) })
            {
                Assert.Single(p.Curves);
                Assert.Null(p.Texts.Single().Paras);
            }
        }

        // ------------------------------------------------------------ the notes copied in from other drawings

        private static readonly string[] Copied =
            { "S-0011/9", "S-0021/10", "S-0030/20", "S-0031/9", "S-0032/9", "S-0033/9", "S-0040/9", "S-0011/98", "S-0040/64" };

        private static IEnumerable<string> Words(string text)
        {
            return Regex.Split(text, @"\s+").Where(w => w.Length > 0).OrderBy(w => w, StringComparer.Ordinal);
        }

        [Fact]
        public void The_copied_notes_say_what_the_pdf_says_word_for_word()
        {
            // (the cells of the schedule of bearings are notes of another kind, each in its own letters: ProwScheduleTests)
            Assert.Equal(Copied.OrderBy(x => x), Data.Value.Sheets.SelectMany(s => s.Elements).Where(e => e.Notes.Count > 0 && !e.Notes[0].OwnType)
                                                     .Select(e => e.Id).OrderBy(x => x));
            foreach (string id in Copied)
            {
                string pdf = string.Join(" ", El(id).Texts.Select(t => t.Text));
                string notes = string.Join(" ", Notes(id).Select(t => ProwPlan.PlainText(t.Paras)));
                Assert.Equal(Words(pdf), Words(notes));
                Assert.True(ProwPlan.Wanted(El(id), new ProwPlan.Options()), id + " is not drawn");
                Assert.All(Notes(id), t => Assert.True(t.WidthMm > 80 && t.RoomMm > 7, id));
            }
        }

        [Fact]
        public void The_safety_box_is_five_wrapped_notes_in_its_frame()
        {
            ProwPlan.ElementPlan p = ProwPlan.Build(El("S-0040/9"), Data.Value.Styles);
            Assert.Equal(5, p.Texts.Count);
            Assert.True(p.Curves.Count > 0);
            ProwPlan.TextOp head = p.Texts[0];
            Assert.True(head.Centred && !head.IsList && head.Paras.Single().Bold);
            Assert.Equal("SAFETY, HEALTH & ENVIRONMENTAL (SHE)\vINFORMATION", head.Text);
            // its place is the middle of the frame
            Prow.Box frame = Prow.Box.Around(p.Curves.SelectMany(c => c.Points));
            Assert.Equal(frame.Centre.X, head.CapTopLeft.X, 0);
            ProwPlan.TextOp works = p.Texts[2];
            Assert.Equal(new[] { "-0/0", "N1/0", "N2/0", "N3/0" }, Shape(works.Paras));
            Assert.Equal("RISK OF CONTAMINATION OF RIVER HABITAT DURING CONCRETE WORKS", works.Paras[3].Text);
            Assert.Equal("PRoW Arial 2.5 mm x0.85", works.Type.Name);
            foreach (ProwPlan.TextOp t in p.Texts)
            {
                // each note stays between the lines of the box
                Assert.True(t.Box.X0 > frame.X0 && t.Box.X1 < frame.X1 && t.Box.Y1 < frame.Y1 && t.Box.Y0 > frame.Y0, t.Text);
                Assert.DoesNotContain(p.Curves.SelectMany(c => c.Points), q => t.Box.Contains(q));
            }
        }

        [Fact]
        public void Revit_counts_the_copied_lists_as_the_pdf_does()
        {
            foreach (string id in Copied)
                foreach (ProwPlan.TextOp t in Notes(id))
                    // with the empty lines between the paragraphs, and without them where the note has to be shorter
                    foreach (List<ProwPlan.Para> paras in new[] { t.Paras, t.Paras.Where(p => !p.Blank).ToList() })
                        Assert.Equal(paras.Select(p => p.Number), AsRevitCounts(paras));
            // the piling notes break their list with a line under 4., and with empty lines between a. and b.
            List<ProwPlan.Para> piling = Notes("S-0040/64").Single().Paras;
            Assert.Equal(new[] { 5, 2 }, ProwPlan.ListStarts(piling).Where(n => n > 0));
            Assert.Equal(new[] { 5 }, ProwPlan.ListStarts(piling.Where(p => !p.Blank).ToList()).Where(n => n > 0));
        }

        /// <summary>
        /// The numbers Revit gives: a list runs on through its level, a deeper
        /// one between its items or not, and ends at a paragraph that is none
        /// or stands further out; it starts at 1, or where it was told to.
        /// </summary>
        private static IEnumerable<int> AsRevitCounts(List<ProwPlan.Para> paras)
        {
            int[] starts = ProwPlan.ListStarts(paras);
            var at = new Dictionary<int, int>();
            for (int i = 0; i < paras.Count; i++)
            {
                if (paras[i].Kind == ProwPlan.ListKind.None)
                {
                    at.Clear();
                    yield return 0;
                    continue;
                }
                int level = paras[i].Level;
                foreach (int deeper in at.Keys.Where(k => k > level).ToList()) at.Remove(deeper);
                at[level] = at.ContainsKey(level) ? at[level] + 1 : starts[i] > 0 ? starts[i] : 1;
                yield return at[level];
            }
        }

        [Fact]
        public void A_note_taller_than_its_place_is_known_by_what_has_to_fit()
        {
            // 223.7 mm of room: the piling notes at the size of the title block's own notes, with and without empty lines
            ProwPlan.TextOp piling = Notes("S-0040/64").Single();
            Assert.Equal(223.7, piling.RoomMm, 1);
            Assert.Equal(0, ProwPlan.TooTall(piling, 219, 2.5));
            Assert.Equal(261 - 1.5 - 223.7, ProwPlan.TooTall(piling, 261, 2.5), 1);
            Assert.Equal(0, ProwPlan.TooTall(piling, 225.2, 2.5));       // the space over and under the letters may hang over
            Assert.Equal(0, ProwPlan.TooTall(new ProwPlan.TextOp(), 500, 2.5));
        }

        [Fact]
        public void A_sheet_that_has_the_safety_box_is_known_by_its_words()
        {
            Prow.Element box = El("S-0030/20");
            // as one note, or as several, or typed with other breaks and spaces
            Assert.True(ProwPlan.AlreadyThere(box, Notes("S-0030/20").Select(t => t.Text)));
            Assert.True(ProwPlan.AlreadyThere(box, new[]
            {
                "GENERAL NOTES", "Safety, Health & Environmental (SHE)\rInformation",
                "IN ADDITION TO THE HAZARDS / RISKS NORMALLY ASSOCIATED WITH\rTHE TYPES OF WORK DETAILED ON THIS DRAWING, NOTE THE FOLLOWING:",
            }));
            // the box as it stands on the owner's sheet 0030, one note of it
            Assert.True(ProwPlan.AlreadyThere(box, new[]
            {
                "CONSTRUCTION\r1.\tWORKING IN OR NEAR TO WATER (EXCAVATIONS POTENTIALLY IN WATER) OR WORKING ADJACENT TO WATER (OVER WATER WORKING).\r" +
                "2.\tCONTRACTOR TO BE AWARE OF TEMPORARY WORKS REQUIREMENTS INCLUDING BUT NOT LIMITED TO SHEET PILED COFFERDAM (FOUNDATIONS), " +
                "TEMPORARY SUPPORT STRUCTURE (ERECTION) AND CRANE WORKING PLATFORM (LIFTING).\r" +
                "3.\tRISK OF CONTAMINATION OF RIVER HABITAT DURING CONCRETE WORKS",
            }));
            // one sentence alike is not the box; nor is anything else a sheet says
            Assert.False(ProwPlan.AlreadyThere(box, new[] { "NO SIGNIFICANT RISKS IDENTIFIED", "SAFETY", "" }));
            Assert.False(ProwPlan.AlreadyThere(El("S-0040/64"), Notes("S-0030/20").Select(t => t.Text)));
            // markups that are not copied notes are never taken for there
            Assert.False(ProwPlan.AlreadyThere(El("S-0015/530"), Notes("S-0015/530").Select(t => t.Text)));
        }

        // ------------------------------------------------------------ the details that were pasted in as pictures

        /// <summary>The pieces of a detail drawn again carry the picture's name and a number.</summary>
        private static List<Prow.Element> Redrawn(string view)
        {
            return Sheet(view.Substring(0, 6)).Elements.Where(e => e.ViewId == view && e.Markup.Contains(".")).ToList();
        }

        [Fact]
        public void Every_pasted_detail_is_drawn_again_in_its_place()
        {
            var o = new ProwPlan.Options();
            var pieces = new Dictionary<string, int>
            {
                { "S-0033-V4", 46 }, { "S-0033-V5", 26 }, { "S-0033-V6", 14 }, { "S-0033-V2", 29 },
                { "S-0040-V3", 30 }, { "S-0040-V2", 28 }, { "S-0011-V5", 22 },
            };
            // the pasted table of pile loads was drawn again as ten pieces more, until the engineer's schedule came for its
            // place: they are left out now and keep their numbers (ProwPileScheduleTests)
            Assert.Equal(205 - 10, pieces.Values.Sum());
            foreach (KeyValuePair<string, int> v in pieces)
            {
                List<Prow.Element> es = Redrawn(v.Key);
                Assert.Equal(v.Value, es.Count);
                Prow.Box rect = Sheet(v.Key.Substring(0, 6)).View(v.Key).Rect;
                foreach (Prow.Element e in es)
                {
                    Assert.True(ProwPlan.Wanted(e, o) || e.ViewTitle, e.Id + " is not drawn");
                    Assert.All(e.Points(), p => Assert.True(rect.Distance(p) < 0.5, e.Id + " leaves its view"));
                }
                // hatches first: an opaque region type must not cover the lines
                int lastHatch = es.FindLastIndex(e => e.Regions.Count > 0), firstLine = es.FindIndex(e => e.Regions.Count == 0);
                Assert.True(lastHatch < firstLine, v.Key);
            }
            // nothing pasted in is waited for any more, and what the drawings replace is out, with the reason known
            List<Prow.Element> all = Data.Value.Sheets.SelectMany(s => s.Elements).ToList();
            Assert.Equal(5, all.Count(e => e.Category == "image"));
            Assert.All(all.Where(e => e.Category == "image"), e => Assert.True(e.Excluded && e.Replaced, e.Id));
            // and the four marks that kept the place of the schedule of bearings, and the three figures AK typed beside
            // S-0033's joint plate dimensions, which those dimensions carry now
            // and the ten pieces of the table of pile loads, which the schedule of pile reactions took the place of
            Assert.Equal(40 + 4 + 3 + 10, all.Count(e => e.Excluded));
            Assert.All(all.Where(e => e.Excluded), e => Assert.True(e.Replaced && !ProwPlan.Wanted(e, new ProwPlan.Options
                { Sketch = true, Snapshots = true, Titles = true }), e.Id));
            // the only content of other drawings left to choose: the example detail and the deck plan
            Assert.Equal(new[] { "S-0011/75", "S-0021/0" }, all.Where(e => e.Category == "snapshot" && !e.Excluded).Select(e => e.Id));
        }

        [Fact]
        public void The_redrawn_details_measure_true()
        {
            // the angle is 3500 long with a hole every 1000, the wall 300, the stub 275: at the view's scale, on paper
            Func<string, string[]> figures = view => Redrawn(view).Where(e => e.Category == "dim")
                .Select(e => ProwPlan.DimensionOf(e)).Select(d => ProwPlan.DimText(d.Text) + "=" +
                    Math.Round(d.PaperLength * Sheet(view.Substring(0, 6)).View(view).DrawScale)).ToArray();
            Assert.Equal(new[] { "65=65", "85=85", "100=100", "120=120", "75=75", "275=275", "105=105", "195=195", "300=300" }, figures("S-0033-V4"));
            Assert.Equal(new[] { "65=65", "85=85", "50=50", "100=100", "50=50", "400=400", "75=75" }, figures("S-0033-V5"));
            Assert.Equal(new[] { "250=250", "1000=1000", "1000=1000", "1000=1000", "250=250", "3500=3500", "100=100" }, figures("S-0033-V6"));
            Assert.Equal(new[] { "660=660" }, figures("S-0040-V3"));
            Assert.Equal(new[] { "350=350", "350=350" }, figures("S-0011-V5"));
            Assert.Equal(17, figures("S-0033-V2").Length);
        }

        [Fact]
        public void Arcs_run_anticlockwise_and_meet_the_lines_they_round_off()
        {
            var quarter = new Prow.Arc { Centre = new P(10, 20), Radius = 2, FromDeg = 90, ToDeg = 180 };
            List<P> along = quarter.Along(2);
            Assert.Equal(3, along.Count);
            Assert.True(along[0].DistanceTo(new P(10, 22)) < 1e-9 && along[2].DistanceTo(new P(8, 20)) < 1e-9);
            Assert.True(along[1].DistanceTo(new P(10 - Math.Sqrt(2), 20 + Math.Sqrt(2))) < 1e-9);
            int arcs = 0;
            foreach (Prow.Element e in Data.Value.Sheets.SelectMany(s => s.Elements).Where(x => x.Arcs.Count > 0))
            {
                List<ProwPlan.ArcOp> ops = ProwPlan.Build(e, Data.Value.Styles).Arcs;
                Assert.Equal(e.Arcs.Count, ops.Count);
                List<P> ends = e.Lines.SelectMany(l => new[] { l.Points[0], l.Points[l.Points.Count - 1] })
                                .Concat(e.Arcs.SelectMany(a => new[] { a.At(a.FromDeg), a.At(a.ToDeg) })).ToList();
                foreach (Prow.Arc a in e.Arcs)
                {
                    arcs++;
                    Assert.True(a.Radius > 0 && a.ToDeg > a.FromDeg && a.ToDeg - a.FromDeg <= 360, e.Id);
                    foreach (P p in new[] { a.At(a.FromDeg), a.At(a.ToDeg) })
                        Assert.True(ends.Count(q => q.DistanceTo(p) < 0.02) >= 2, e.Id + " has an arc that ends in the open at " + p);
                }
            }
            Assert.Equal(26, arcs);
        }

        [Fact]
        public void Centred_text_stays_on_its_middle_in_any_text_type()
        {
            // the pile schedule: a cell's text is one centred note, its two lines together
            List<ProwPlan.TextOp> cells = Redrawn("S-0040-V2").SelectMany(e => ProwPlan.Build(e, Data.Value.Styles).Texts).ToList();
            Assert.All(cells, c => Assert.True(c.Centred && !c.IsList, c.Text));
            ProwPlan.TextOp level = cells.Single(c => c.Text.StartsWith("CUT OFF Lvl", StringComparison.Ordinal));
            Assert.Equal("CUT OFF Lvl\r(m A.O.D.)", level.Text);
            List<ProwPlan.TextOp> marks = cells.Where(c => Regex.IsMatch(c.Text, "^P[1-4]$")).ToList();
            ProwPlan.TextOp mark = cells.Single(c => c.Text == "MARK");
            Assert.Equal(4, marks.Count);
            Assert.All(marks, m => Assert.Equal(mark.CapTopLeft.X, m.CapTopLeft.X, 2));
            // text that is not centred is placed by its start, as it was
            ProwPlan.TextOp note = Notes("S-0031/234").Single();
            Assert.False(note.Centred);
            Assert.Equal(El("S-0031/234").Texts[0].CapTopLeft.X, note.CapTopLeft.X);
            Assert.Equal(0, note.WidthMm);
        }

        [Fact]
        public void The_lines_of_the_redrawn_details_take_the_standard_styles()
        {
            Func<string, ProwPlan.LineKind> kind = id => ProwPlan.KindOf(Data.Value.Styles.Lines[id]);
            Assert.Equal(ProwPlan.LineKind.Hidden, kind("L80"));
            Assert.Equal(ProwPlan.LineKind.Centre, kind("L81"));
            Assert.Equal(ProwPlan.LineKind.Hidden, kind("L82"));
            Assert.Equal(ProwPlan.LineKind.Wide, kind("L83"));
        }

        [Fact]
        public void The_window_has_the_redrawn_details_under_the_same_numbers()
        {
            foreach (string id in new[] { "S-0033", "S-0040", "S-0011" })
            {
                string json = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard", "data", id + ".json"));
                List<JObj> items = ((JArr)Json.Parse(json)).Cast<JObj>().Where(r => r.GetStr("type") == "item").ToList();
                List<Prow.Element> es = Sheet(id).Elements;
                Assert.Equal(es.Count, items.Count);
                for (int i = 0; i < es.Count; i++)
                {
                    Assert.Equal(es[i].Markup, items[i].GetStr("nm"));
                    Assert.Equal(es[i].Id, id + "/" + items[i].GetInt("i"));
                    Assert.Equal(es[i].Excluded, items[i].Get("sup") != null);
                }
            }
        }

        // ------------------------------------------------------------ the hatches as a Revit pattern file

        [Fact]
        public void The_pattern_file_holds_every_hatch_as_revit_reads_them()
        {
            string folder = Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit");
            string text = File.ReadAllText(Path.Combine(folder, "PRoW hatches.pat"));
            Assert.DoesNotContain(text, c => c > 126);
            Assert.Equal(text.Count(c => c == '\n'), Regex.Matches(text, "\r\n").Count);
            string[] lines = Regex.Split(text.TrimEnd(), "\r\n");
            Assert.StartsWith(";%VERSION=", lines[0]);
            Assert.Equal(";%UNITS=MM", lines[1]);
            var grids = new Dictionary<string, int>();
            string name = null;
            bool typed = false;
            foreach (string l in lines.Skip(2).Where(x => x.Length > 0))
            {
                if (l[0] == '*')
                {
                    Assert.True(name == null || typed && grids[name] > 0, name);
                    name = l.Substring(1).Split(',')[0];
                    Assert.Matches("^PRoW [A-Za-z0-9 ()-]+$", name);
                    grids.Add(name, 0);        // no name twice
                    typed = false;
                    continue;
                }
                if (l == ";%TYPE=DRAFTING")
                {
                    typed = true;
                    continue;
                }
                if (l[0] == ';') continue;
                double[] n = l.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                Assert.True(n.Length >= 5 && typed, name + ": " + l);
                Assert.True(Math.Abs(n[4]) > 0.01, name + " has lines on top of each other");
                Assert.True(n.Length == 5 || n.Length >= 7 && (n.Length - 5) % 2 == 0, name + ": " + l);
                // dash, gap, dash, gap ... none of no length, which Revit skips
                for (int i = 5; i < n.Length; i++) Assert.True(i % 2 == 1 ? n[i] > 0 : n[i] < 0, name + ": " + l);
                grids[name]++;
            }
            // each hatched region type of the drawings has its pattern in the file, under the name the styles give
            JObj styles = Json.ParseObj(File.ReadAllText(Path.Combine(folder, "styles.json")));
            List<string> named = styles.GetArr("fill_patterns").Cast<JObj>().Select(p => p.GetStr("name")).ToList();
            Assert.Equal(25, grids.Count);
            Assert.Equal(named.OrderBy(x => x, StringComparer.Ordinal), grids.Keys.OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void Notes_take_general_notes_and_hatches_and_white_boxes_white_where_the_model_has_them()
        {
            var texts = new[] { "2.5mm Arial", "General Notes - (Opaque)", "General Notes" };
            Assert.Equal("General Notes - (Opaque)", Prow.PickType(null, Prow.PreferredTextType, texts));
            // a model without it: PRoW's own, one per markup text size
            Assert.Equal("", Prow.PickType(null, Prow.PreferredTextType, new[] { "2.5mm Arial" }));
            // what was picked last time, where the model has it - PRoW's own too
            Assert.Equal("2.5mm Arial", Prow.PickType("2.5mm Arial", Prow.PreferredTextType, texts));
            Assert.Equal("", Prow.PickType("", Prow.PreferredTextType, texts));
            // a type picked before that the model no longer has: as if none was
            Assert.Equal("General Notes - (Opaque)", Prow.PickType("Gone", Prow.PreferredTextType, texts));
            // a name is found in any case, and the model's spelling kept
            var regions = new[] { "Diagonal Crosshatch", "Solid Black", "White" };
            Assert.Equal("White", Prow.PickType(null, Prow.PreferredRegionType, regions));
            Assert.Equal("White", Prow.PickType("WHITE", Prow.PreferredRegionType, regions));
            // solid fills stay solid black unless another type was picked
            Assert.Equal("", Prow.PickType(null, null, regions));
            Assert.Equal("Solid Black", Prow.PickType("Solid Black", null, regions));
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
            // one arrow of the set has no text near it: it is not left out, but stays a line with its head
            ProwPlan.ArrowLink far = Data.Value.Sheets.SelectMany(s => ProwPlan.LinkArrows(s, o)).Single(a => a.Text == null);
            Assert.Equal("S-0015/396", far.Arrow.Id);
            Assert.False(far.Arrow.Excluded);
            ProwPlan.ElementPlan line = ProwPlan.Build(far.Arrow, Data.Value.Styles);
            Assert.Equal(2, line.Curves.Count);
            Assert.True(Assert.Single(line.Regions).Solid);
            // one the redrawn details took the place of points at nothing any more
            Assert.DoesNotContain(ProwPlan.LinkArrows(Sheet("S-0033"), o), a => a.Arrow.Id == "S-0033/151");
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
            Assert.Equal(114, outlined);      // every region the markups give an outline style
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
        public void The_dialogs_of_before_choose_what_they_always_chose()
        {
            // Copy Markups and Create Drafting Views draw by the rule the window counts by (ProwPlan.FateOf). With
            // their options - marks in, title block in, nothing ticked by hand - that is what they did up to v1.9:
            // pictures and what a redrawn detail replaced never; an arrow as its note's leader, else as lines;
            // everything else where the options want it. Into a drafting view they say so (Drafting), and the
            // options then want the sketches and the snapshots too.
            int drawn = 0, leaders = 0, left = 0;
            foreach (bool drafting in new[] { false, true })
            foreach (bool sketch in new[] { false, true })
                foreach (bool snapshots in new[] { false, true })
                    foreach (bool titles in new[] { false, true })
                    {
                        var o = new ProwPlan.Options { Sketch = sketch, Snapshots = snapshots, Titles = titles, Drafting = drafting };
                        Assert.True(o.Marks && o.TitleBlock && o.Out == null && o.In == null);
                        foreach (Prow.SheetDef s in Data.Value.Sheets)
                        {
                            List<ProwPlan.ArrowLink> links = ProwPlan.LinkArrows(s, o);
                            var linked = new HashSet<Prow.Element>(links.Where(l => l.Text != null).Select(l => l.Arrow));
                            Dictionary<Prow.Element, Prow.Element> notes = ProwPlan.NotesOfArrows(s, o);
                            foreach (Prow.Element e in s.Elements)
                            {
                                ProwPlan.Fate before =
                                    e.Category == "image" || e.Excluded ? ProwPlan.Fate.Nothing
                                    : e.Category == "arrow" ? (linked.Contains(e) ? ProwPlan.Fate.Leader : ProwPlan.Fate.Draw)
                                    : ProwPlan.Wanted(e, o) ? ProwPlan.Fate.Draw : ProwPlan.Fate.Out;
                                Prow.Element note;
                                Assert.Equal(before, ProwPlan.FateOf(e, o, notes, out note));
                                if (before == ProwPlan.Fate.Leader) Assert.Same(links.First(l => l.Arrow == e).Text, note);
                                if (before == ProwPlan.Fate.Draw) drawn++;
                                else if (before == ProwPlan.Fate.Leader) leaders++;
                                else left++;
                            }
                        }
                    }
            Assert.True(drawn > 0 && leaders > 0 && left > 0, drawn + " / " + leaders + " / " + left);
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
