using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Tests
{
    /// <summary>
    /// PRoW Bridge: what the window stands on - the grids, section marks and
    /// parts in the data, the sheets as they are shown, the choices made by
    /// hand, and what a model's state means for every markup and every view.
    /// </summary>
    public class ProwWindowTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        private static Prow.SheetDef Sheet(string id) { return Data.Value.Sheet(id); }

        private static Prow.Element El(string id)
        {
            return Sheet(id.Substring(0, 6)).Elements.Single(e => e.Id == id);
        }

        // ------------------------------------------------------------ grids, section marks, parts

        [Fact]
        public void Every_view_says_what_kind_it_is()
        {
            var kinds = Data.Value.Sheets.SelectMany(s => s.Views).GroupBy(v => v.Kind).ToDictionary(g => g.Key, g => g.Count());
            Assert.Equal(new[] { "", "elevation", "notes", "plan", "schedule", "section" }, kinds.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Equal(10, kinds["plan"]);
            Assert.Equal(13, kinds["section"]);
            Assert.Equal(1, kinds["elevation"]);
            Assert.Equal(3, kinds["schedule"]);
            Assert.Equal(1, kinds["notes"]);
            Assert.Equal(23, kinds[""]);
            Assert.True(Sheet("S-0031").View("S-0031-V1").OfModel);
            Assert.True(Sheet("S-0020").View("S-0020-V2").OfModel);                 // the elevation
            Assert.False(Sheet("S-0015").Views[0].OfModel);
            Assert.False(Sheet("S-0040").View("S-0040-V2").OfModel);                // a schedule
        }

        [Fact]
        public void The_west_abutment_plan_has_its_grids_and_its_three_section_marks()
        {
            Prow.ViewDef plan = Sheet("S-0031").View("S-0031-V1");
            Assert.Equal(new[] { "B1", "B2", "BA" }, plan.Grids.Select(g => g.Name));
            Prow.GridDef b1 = plan.Grids[0], ba = plan.Grids[2];
            Assert.Equal(b1.A.Y, b1.B.Y, 6);                                         // B1 runs across the page
            Assert.Equal(ba.A.X, ba.B.X, 6);                                         // BA up it
            Assert.Equal(new[] { "A>S-0031-V2", "B>S-0031-V4", "C>S-0031-V3" }, plan.Cuts.Select(c => c.Letter + ">" + c.To));
            foreach (Prow.CutDef c in plan.Cuts)
            {
                P along = new P(c.B.X - c.A.X, c.B.Y - c.A.Y);
                Assert.Equal(0, along.X * c.Look.X + along.Y * c.Look.Y, 6);         // it looks square to its line
                Assert.Equal(1, Math.Sqrt(c.Look.X * c.Look.X + c.Look.Y * c.Look.Y), 6);
                Assert.True(plan.Rect.Contains(c.A) || plan.Rect.Contains(c.B));
            }
            // the bubbles of B1 and B2 stand the other way round on the PDF: the names are the model's, and it is said once
            Assert.Contains("the other way round than the model", b1.Note);
            Assert.True(string.IsNullOrEmpty(plan.Grids[1].Note));
            Assert.True(b1.A.Y < plan.Grids[1].A.Y);                                 // B1 is the south line, B2 the north one
            Assert.True(string.IsNullOrEmpty(plan.Cuts[0].Note));                    // section A-A is drawn the way its arrows point
        }

        [Fact]
        public void A_section_knows_the_marks_it_can_be_built_from()
        {
            Prow.SheetDef s31 = Sheet("S-0031");
            List<KeyValuePair<Prow.ViewDef, Prow.CutDef>> aa = s31.CutsTo("S-0031-V2");
            Assert.Single(aa);
            Assert.Equal("S-0031-V1", aa[0].Key.Id);
            Assert.Equal("A", aa[0].Value.Letter);
            Assert.Empty(s31.CutsTo("S-0031-V1"));
            // section A-A of S-0033 is marked on both abutments' plans; B-B and C-C there are on other sheets
            Prow.SheetDef s33 = Sheet("S-0033");
            Assert.Equal(new[] { "S-0033-V1", "S-0033-V3" }, s33.CutsTo("S-0033-V4").Select(c => c.Key.Id));
            Assert.Equal(4, s33.Views.SelectMany(v => v.Cuts).Count(c => c.To == null));
            // every mark that names a view names a section of its own sheet
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.CutDef c in s.Views.SelectMany(v => v.Cuts).Where(c => c.To != null))
                    Assert.Equal("section", s.View(c.To).Kind);
        }

        [Fact]
        public void The_pile_layout_is_two_parts_each_with_its_own_grids()
        {
            Prow.SheetDef s40 = Sheet("S-0040");
            Prow.ViewDef v = s40.View("S-0040-V1");
            Assert.Equal(new[] { "S-0040-V1W", "S-0040-V1N" }, v.Parts.Select(p => p.Id));
            Assert.Empty(v.Grids);
            Prow.ViewDef west = v.Parts[0], north = v.Parts[1];
            Assert.Equal("S-0040-V1", west.PartOf);
            Assert.Equal("plan", west.Kind);
            Assert.Equal(v.Scale, west.Scale);
            Assert.Equal(new[] { "B1", "B2", "BA" }, west.Grids.Select(g => g.Name));
            Assert.Equal(new[] { "B1", "B2", "BB" }, north.Grids.Select(g => g.Name));
            Assert.Contains("BB", north.Grids[2].Note);                               // the bubble says BA
            Assert.True(west.Rect.X1 <= north.Rect.X0);                               // side by side
            Assert.Same(west, s40.ViewOrPart("S-0040-V1W"));
            Assert.Same(v, s40.ViewOrPart("S-0040-V1"));
            Assert.Null(s40.View("S-0040-V1W"));
            // every markup of the view lies in one of the parts, but its title
            List<Prow.Element> inView = s40.Elements.Where(e => e.ViewId == v.Id).ToList();
            Assert.Equal(27, inView.Count(e => e.PartId == "S-0040-V1W"));
            Assert.Equal(23, inView.Count(e => e.PartId == "S-0040-V1N"));
            Prow.Element title = Assert.Single(inView, e => e.PartId == null);
            Assert.True(title.ViewTitle);
            Assert.All(s40.Elements.Where(e => e.ViewId != v.Id), e => Assert.Null(e.PartId));
        }

        [Fact]
        public void The_grid_bubbles_and_section_marks_AK_drew_are_marked_as_such()
        {
            List<Prow.Element> all = Data.Value.Sheets.SelectMany(s => s.Elements).ToList();
            Assert.Equal(92, all.Count(e => e.Mark == "grid"));
            Assert.Equal(99, all.Count(e => e.Mark == "cut"));
            Assert.All(all.Where(e => e.Mark != null), e => Assert.NotNull(e.ViewId));
            // a mark is in a view that has grids, cuts or parts of that kind
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(e => e.Mark != null))
                {
                    Prow.ViewDef v = s.View(e.ViewId);
                    if (e.Mark == "cut") Assert.NotEmpty(v.Cuts);
                    else Assert.True(v.Grids.Count > 0 || v.Parts.Any(p => p.Grids.Count > 0), e.Id);
                }
        }

        [Fact]
        public void Every_hatch_is_a_fill_pattern_with_its_lines()
        {
            Prow.Styles st = Data.Value.Styles;
            Assert.Equal(35, st.RegionTypes.Count);
            Assert.Equal(25, st.FillPatterns.Count);
            Assert.All(st.FillPatterns, p => Assert.StartsWith("PRoW ", p.Name));
            Assert.Equal(25, st.FillPatterns.Select(p => p.Name).Distinct().Count());
            Assert.All(st.FillPatterns, p => Assert.NotEmpty(p.Grids));
            Assert.All(st.FillPatterns.SelectMany(p => p.Grids), g => Assert.True(g.OffsetMm > 0.05));
            Prow.FillPattern cross = st.FillPatternOf("MK-CROSS");
            Assert.Equal("PRoW Fill Crosshatch", cross.Name);
            Assert.Equal(new[] { 45.0, 135.0 }, cross.Grids.Select(g => g.AngleDeg));
            Assert.Empty(cross.Grids[0].SegmentsMm);                                  // continuous lines
            Assert.Contains(st.FillPatterns.SelectMany(p => p.Grids), g => g.SegmentsMm.Length >= 2);
            foreach (Prow.RegionType t in st.RegionTypes.Values)
            {
                if (t.FillPattern != null) Assert.NotNull(st.FillPatternOf(t.FillPattern));
                else Assert.NotNull(t.SolidColour);
            }
            Assert.False(st.RegionTypes["MK-REGION-CROSS"].Opaque);
            Assert.True(st.RegionTypes["MK-REGION-CROSS-2"].Opaque);
            // every region drawn names one of them, and its plan carries it to the drawing
            List<Prow.Element> withRegions = Data.Value.Sheets.SelectMany(s => s.Elements).Where(e => e.Regions.Count > 0).ToList();
            Assert.NotEmpty(withRegions);
            Assert.All(withRegions.SelectMany(e => e.Regions), r => Assert.True(st.RegionTypes.ContainsKey(r.Type), r.Type));
            Prow.Element hatched = withRegions.First(e => !e.Excluded);
            ProwPlan.ElementPlan plan = ProwPlan.Build(hatched, st);
            Assert.Equal(hatched.Regions.Select(r => r.Type), plan.Regions.Where(r => !r.Solid).Select(r => r.Type));
        }

        // ------------------------------------------------------------ the sheets as they are shown

        [Fact]
        public void The_window_has_every_sheet_with_its_pictures()
        {
            ProwBoard.Set set = Board.Value;
            Assert.Equal(Data.Value.Sheets.Select(s => s.Id), set.Sheets.Select(s => s.Id));
            foreach (ProwBoard.SheetInfo s in set.Sheets)
            {
                Assert.Equal(2384.0, s.W);
                Assert.Equal(1684.0, s.H);
                Assert.Equal(Prow.PaperW, s.W * ProwBoard.PT, 3);
                Assert.Equal(Prow.PaperH, s.H * ProwBoard.PT, 3);
                foreach (string pic in new[] { s.Clean, s.Marked, s.Thumb })
                {
                    Assert.EndsWith(".png", pic);
                    Assert.True(File.Exists(set.PathOf(pic)), pic);
                }
            }
            Assert.Equal("edit", set.Info("S-0020").Status);
            Assert.NotNull(set.Info("S-0020").Existing);
            Assert.Equal("new", set.Info("S-0031").Status);
            Assert.Null(set.Info("S-0031").Existing);
            // nothing of the browser page is left beside it
            string dir = Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard");
            Assert.False(File.Exists(Path.Combine(dir, "index.html")));
            Assert.Empty(Directory.GetFiles(dir, "*.js", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(dir, "*.webp", SearchOption.AllDirectories));
        }

        [Fact]
        public void A_markup_is_the_same_one_in_what_is_shown_and_in_what_is_built()
        {
            int texts = 0, paths = 0;
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                ProwBoard.Sheet b = Board.Value.Sheet(info.Id);
                Prow.SheetDef s = Sheet(info.Id);
                Assert.Same(b, Board.Value.Sheet(info.Id));                           // read once
                Dictionary<string, ProwBoard.Item> items = b.Items.ToDictionary(it => it.Id);
                foreach (Prow.Element e in s.Elements)
                {
                    ProwBoard.Item it = items[e.Id];                                   // the same number in both
                    Assert.Equal(e.Markup, it.Name);
                    Assert.Equal(e.ViewId, it.ViewId);
                    Assert.Equal(e.Mark, it.Mark);
                    Assert.Equal(e.Category, it.Category);
                    Assert.Equal(e.ViewTitle, it.ViewTitle);
                }
                // who drew it and what the PDF calls it, for the list of texts and the details of a markup
                Assert.All(b.Items, it => Assert.NotNull(it.Author));
                Assert.All(b.Items.Where(it => it.Calibration != null && !it.Generated), it => Assert.False(string.IsNullOrEmpty(it.CalibrationText), it.Id));
                // what is shown and never built: the sketched bridge of S-0015, which the bridge from the model replaced
                var built = new HashSet<string>(s.Elements.Select(e => e.Id));
                List<ProwBoard.Item> shownOnly = b.Items.Where(it => !built.Contains(it.Id)).ToList();
                Assert.Equal(info.Id == "S-0015" ? 314 : 0, shownOnly.Count);
                Assert.All(shownOnly, it => Assert.NotNull(it.Superseded));
                Assert.All(shownOnly, it => Assert.False(ProwBoard.Included(it, null)));
                foreach (ProwBoard.Item it in b.Items)
                {
                    Assert.False(string.IsNullOrEmpty(it.Label), it.Id);
                    Assert.Same(it, b.ItemOf(it.I));
                    texts += it.Texts.Count;
                    paths += it.Paths.Count;
                }
                // the views: the same ones, in the same places
                Assert.Equal(s.Views.Select(v => v.Id), b.Views.Select(v => v.Id));
                foreach (ProwBoard.View bv in b.Views)
                {
                    Prow.ViewDef v = s.View(bv.Id);
                    Assert.Equal(v.Kind, bv.Kind);
                    P lowLeft = ProwBoard.ToPage(info, bv.Rect[0], bv.Rect[3]), topRight = ProwBoard.ToPage(info, bv.Rect[2], bv.Rect[1]);
                    Assert.Equal(v.Rect.X0, lowLeft.X, 1);
                    Assert.Equal(v.Rect.Y0, lowLeft.Y, 1);
                    Assert.Equal(v.Rect.X1, topRight.X, 1);
                    Assert.Equal(v.Rect.Y1, topRight.Y, 1);
                    double[] back = ProwBoard.FromPage(info, lowLeft);
                    Assert.Equal(bv.Rect[0], back[0], 6);
                    Assert.Equal(bv.Rect[3], back[1], 6);
                }
            }
            // the schedule of bearings has 551 pieces of text, the schedule of pile reactions 298; three dimensions on S-0033
            // carry the figure AK typed beside them
            Assert.Equal(1531 + 551 + 3 + 298, texts);
            // and 184 rules; the schedule of pile reactions has 82, and seven paths in the key to its axes
            Assert.Equal(14396 + 184 + 82 + 7, paths);
            ProwBoard.Sheet s15 = Board.Value.Sheet("S-0015");
            Assert.Equal(1262, s15.Items.Count(it => it.Flattened));
            Assert.Equal(9, s15.Items.Count(it => it.Generated));
            Assert.Contains(s15.Items, it => it.Moved != null && it.Panel != null);
            Assert.All(s15.Items.Where(it => it.Generated), it => Assert.Equal("model", it.Author));
            Assert.Contains(Board.Value.Sheet("S-0033").Items, it => it.Redrawn && it.Author == "redrawn");
            Assert.Contains(Board.Value.Sheet("S-0031").Items, it => it.Author == "akhurshid" && it.Date.StartsWith("2026-") && it.PdfType == "FreeText");
            Assert.Contains(Board.Value.Sheet("S-0031").Items, it => it.Calibration == 20.0 && it.CalibrationText == "1 mm = 20 mm");
        }

        [Fact]
        public void The_window_reads_the_hatches_the_dxf_template_and_the_hand_over_page()
        {
            ProwBoard.Set set = Board.Value;
            Assert.Equal("PRoW hatches.pat", set.PatFileName);
            Assert.Equal(25, set.Hatches.Count);
            Assert.Equal(Data.Value.Styles.FillPatterns.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal),
                         set.Hatches.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.All(set.Hatches, h => Assert.Equal(h.Lines.Count, h.Dashes.Count));
            Assert.Contains("*PRoW Water", set.PatText);
            ProwBoard.DxfTemplate t = set.Template;
            Assert.Contains("ENTITIES", t.Dxf);
            Assert.Equal("17", t.ModelSpace);
            Assert.Equal("MK-ARIAL", t.Styles["sans"]);
            Assert.NotEmpty(t.LineTypes);
            Assert.NotEmpty(t.Patterns["ANSI31"]);
            List<ProwBoard.HandoverBlock> page = set.Handover;
            Assert.Equal("h", page[0].Type);
            Assert.Single(page, b => b.Type == "register");
            Assert.Single(page, b => b.Type == "hatches");
            ProwBoard.HandoverBlock checks = Assert.Single(page, b => b.Type == "checks");
            // the sixteenth came with the schedule of bearings: the cell its PDF cuts off (ProwScheduleTests);
            // two more with the plans put on the model's lines - what was corrected, and what was left as AK drew it;
            // and one with the schedule of pile reactions (ProwPileScheduleTests)
            Assert.Equal(15 + 1 + 2 + 1, checks.Checks.Count);
            Assert.Contains(checks.Checks, c => c.Name == "Schedule of pile reactions on S-0040");
            Assert.Contains(checks.Checks, c => c.Name == "Plans put on the model's lines");
            Assert.Contains(checks.Checks, c => c.Name == "Left as AK drew it, where the model has something else");
            Assert.Contains(checks.Checks, c => c.Name == "B1 and B2 change places on the plans");
            Assert.DoesNotContain(checks.Checks, c => c.Name == "Section A-A is drawn from the other side");
            Assert.All(checks.Checks, c => Assert.NotEmpty(c.Runs));
            ProwBoard.HandoverBlock table = Assert.Single(page, b => b.Type == "table");
            Assert.Equal(5, table.Rows.Count);
            Assert.All(table.Rows, r => Assert.Equal(table.Head.Count, r.Count));
            // the old page's words about the browser and the DXF route are gone
            string all = string.Join(" ", page.SelectMany(b => b.Boxes).SelectMany(x => x.Rows).Select(r => r.Name));
            Assert.DoesNotContain("Drawing tool", all);
            Assert.Contains("Revit build", all);
        }

        [Fact]
        public void A_sheets_patterns_and_layers_are_read_for_drawing()
        {
            ProwBoard.Sheet s15 = Board.Value.Sheet("S-0015");
            Assert.NotEmpty(s15.Patterns);
            Assert.All(s15.Patterns, p => Assert.True(p.W > 0 && p.H > 0 && p.Paths.Count > 0));
            Assert.Contains(s15.Patterns, p => p.Dxf != null && p.Dxf.Lines.Count > 0);
            Assert.NotEmpty(s15.Regions);
            Assert.All(s15.Regions, r => Assert.StartsWith("MK-REGION-", r));
            List<ProwBoard.Path> filled = s15.Items.SelectMany(i => i.Paths).Where(p => p.PatternFill != null).ToList();
            Assert.NotEmpty(filled);
            Assert.All(filled, p => Assert.NotNull(s15.PatternOf(p.PatternFill)));
            // every layer a path or a text is on is one of the eleven
            var layers = new HashSet<string>(ProwBoard.Layers.Select(l => l.Id));
            Assert.Equal(11, layers.Count);
            Assert.Equal(layers.OrderBy(l => l), ProwBoard.DrawOrder.OrderBy(l => l));
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                ProwBoard.Sheet b = Board.Value.Sheet(info.Id);
                Assert.All(b.Items.SelectMany(i => i.Paths).Where(p => p.Layer != null), p => Assert.Contains(p.Layer, layers));
                Assert.All(b.Items.SelectMany(i => i.Texts), t => Assert.Contains(t.Layer, layers));
            }
            Assert.Equal(.716, ProwBoard.CapShare("sans"));
            Assert.Equal(.662, ProwBoard.CapShare("serif"));
            Assert.True(ProwBoard.NearWhite("#ffffff") && ProwBoard.NearWhite("#FAFBFF"));
            Assert.False(ProwBoard.NearWhite("#f0f0f0") || ProwBoard.NearWhite(null));
        }

        // ------------------------------------------------------------ choices made by hand

        [Fact]
        public void Choices_say_what_was_ticked_and_survive_being_written_down()
        {
            var c = new ProwChoices();
            Assert.True(c.IsEmpty);
            Assert.Null(c.Of("S-0031/23", "S-0031-V1"));
            c.Set("S-0031/23", false);
            c.Set("S-0031/5", true);
            c.SetView("S-0031-V3", false);
            Assert.False(c.Of("S-0031/23", "S-0031-V1"));
            Assert.True(c.Of("S-0031/5", "S-0031-V1"));
            Assert.False(c.Of("S-0031/5", "S-0031-V3"));                              // the view has the last word
            Assert.False(c.Of("S-0040/30", "S-0040-V1", "S-0031-V3"));
            Assert.Equal(new[] { "S-0031-V3", "S-0031/23" }, c.AllOut().OrderBy(x => x, StringComparer.Ordinal));
            string json = c.ToJson();
            Assert.Equal("{\"out\": [\"S-0031/23\"], \"in\": [\"S-0031/5\"], \"views_out\": [\"S-0031-V3\"]}", json);
            ProwChoices back = ProwChoices.Parse(json);
            Assert.True(back.SameAs(c));
            Assert.True(c.Copy().SameAs(c));
            c.Set("S-0031/23", null);
            c.SetView("S-0031-V3", true);
            Assert.False(back.SameAs(c));
            Assert.Null(c.Of("S-0031/23", "S-0031-V3"));
            Assert.True(ProwChoices.Parse("").IsEmpty);
            Assert.True(ProwChoices.Parse("not json").IsEmpty);
            Assert.True(ProwChoices.Parse("[1, 2]").IsEmpty);
        }

        [Fact]
        public void What_is_ticked_decides_what_a_build_wants()
        {
            Prow.SheetDef s31 = Sheet("S-0031");
            Prow.Element line = s31.Elements.First(e => e.ViewId == "S-0031-V1" && e.Mark == null && e.Category != "arrow" &&
                                                        ProwPlan.Wanted(e, new ProwPlan.Options()));
            Prow.Element bubble = s31.Elements.First(e => e.Mark == "grid" && e.Category != "arrow");
            var o = new ProwPlan.Options();
            Assert.True(ProwPlan.Wanted(bubble, o));                                  // a drafting view shows AK's marks
            Assert.False(ProwPlan.Wanted(bubble, o.At(ProwPlan.Place.Model)));        // a view of the model has its own
            o.Out = new HashSet<string> { line.Id };
            Assert.False(ProwPlan.Wanted(line, o));
            o.Out = new HashSet<string> { "S-0031-V1" };
            Assert.False(ProwPlan.Wanted(line, o));                                   // its view is off
            Assert.True(ProwPlan.TakenOut(line, o));
            // ticked back on by hand: whatever its kind
            Prow.Element sketch = Data.Value.Sheets.SelectMany(s => s.Elements).First(e => e.Category == "sketch" && !e.Excluded && !e.ViewTitle);
            var kinds = new ProwPlan.Options();
            Assert.False(ProwPlan.Wanted(sketch, kinds));
            kinds.In = new HashSet<string> { sketch.Id, bubble.Id };
            Assert.True(ProwPlan.Wanted(sketch, kinds));
            Assert.True(ProwPlan.Wanted(bubble, kinds.At(ProwPlan.Place.Model)));
            // a pasted picture stays out whatever is ticked
            Prow.Element picture = Data.Value.Sheets.SelectMany(s => s.Elements).First(e => e.Category == "image");
            kinds.In.Add(picture.Id);
            Assert.False(ProwPlan.Wanted(picture, kinds));
            Prow.Element none;
            Assert.Equal(ProwPlan.Fate.Nothing, ProwPlan.FateOf(picture, kinds, null, out none));
        }

        [Fact]
        public void The_title_block_fields_stay_out_of_the_window_unless_ticked_on()
        {
            List<Prow.Element> fields = Data.Value.Sheets.SelectMany(s => s.Elements)
                .Where(e => Prow.ZoneOf(e) == Prow.Zone.TitleBlock && !e.Excluded && e.Category != "image" && e.Category != "arrow").ToList();
            Assert.NotEmpty(fields);
            ProwPlan.Options asBefore = new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true };
            ProwPlan.Options window = new ProwSettings { Sketch = true, Snapshots = true, Titles = true }.Options(new ProwChoices());
            Assert.False(window.TitleBlock);
            Assert.All(fields, e => Assert.True(ProwPlan.Wanted(e, asBefore)));
            Assert.All(fields, e => Assert.False(ProwPlan.Wanted(e, window)));
            var choices = new ProwChoices();
            choices.Set(fields[0].Id, true);
            Assert.True(ProwPlan.Wanted(fields[0], new ProwSettings().Options(choices)));
        }

        [Fact]
        public void An_arrow_is_its_notes_leader_or_drawn_as_the_lines_it_is()
        {
            var o = new ProwPlan.Options();
            int leaders = 0, alone = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
            {
                Dictionary<Prow.Element, Prow.Element> notes = ProwPlan.NotesOfArrows(s, o);
                foreach (Prow.Element e in s.Elements.Where(e => e.Category == "arrow" && !e.Excluded))
                {
                    Prow.Element note;
                    ProwPlan.Fate f = ProwPlan.FateOf(e, o, notes, out note);
                    if (f == ProwPlan.Fate.Leader)
                    {
                        leaders++;
                        Assert.NotNull(note);
                        Assert.True(ProwPlan.Wanted(note, o));
                    }
                    else
                    {
                        alone++;
                        Assert.Equal(ProwPlan.Fate.Draw, f);
                        Assert.Null(note);
                    }
                }
            }
            Assert.True(leaders > 0 && alone > 0, leaders + " / " + alone);
            // an arrow that is part of a section mark stays out of a view of the model
            Prow.Element head = Data.Value.Sheets.SelectMany(s => s.Elements).FirstOrDefault(e => e.Category == "arrow" && e.Mark == "cut" && !e.Excluded);
            if (head != null)
            {
                Prow.Element n;
                Assert.Equal(ProwPlan.Fate.Out, ProwPlan.FateOf(head, o.At(ProwPlan.Place.Model), new Dictionary<Prow.Element, Prow.Element>(), out n));
                Assert.Equal(ProwPlan.Fate.Draw, ProwPlan.FateOf(head, o, new Dictionary<Prow.Element, Prow.Element>(), out n));
            }
        }

        // ------------------------------------------------------------ what a model's state means

        private static ProwScan ModelWith(params string[] sheets)
        {
            var scan = new ProwScan { HasModel = true, Model = "Bridge.rvt" };
            foreach (string id in sheets.Length > 0 ? sheets : Data.Value.Sheets.Select(s => s.Id).ToArray())
                scan.Sheets[id] = new ProwSheetFact { Number = "HTR-GHD-PR-BD-DR-" + id, Name = Sheet(id).Title };
            return scan;
        }

        /// <summary>Everything a build would have drawn by now: what is wanted in every place that is ready.</summary>
        private static void DrawAll(ProwScan scan)
        {
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements)
                {
                    if (st.Of(e.Id) != ProwMark.Left || st.NoteOf.ContainsKey(e.Id)) continue;
                    string key = ProwStatus.KeyOf(e, s, scan);
                    if (!scan.Drawn.ContainsKey(key)) scan.Drawn[key] = new HashSet<string>(StringComparer.Ordinal);
                    scan.Drawn[key].Add(e.Id);
                }
        }

        [Fact]
        public void With_no_model_nothing_is_ready_and_every_sheet_is_to_create()
        {
            ProwStatus st = ProwStatus.Of(Data.Value, null);
            Assert.Equal(10, st.Sheets.Count);
            Assert.Equal(0, st.Done);
            Assert.True(st.Total > 1500, st.Total.ToString());
            Assert.Equal(st.Total, st.Left);
            Assert.Equal("10 sheets to create", st.NeedsYou[0]);
            Assert.All(st.Sheets, s => Assert.Equal("Not in the model yet", s.Say));
            Assert.All(st.Sheets, s => Assert.Equal("sheets", s.Actions.Single().Id));
            Assert.DoesNotContain(ProwMark.Left, st.Marks.Values);                    // nowhere to draw anything yet
            Assert.Contains(ProwMark.Waiting, st.Marks.Values);
            Assert.Equal(Data.Value.Sheets.Sum(s => s.Elements.Count), st.Marks.Count);
            Assert.Equal(ProwStep.NeedsSheet, st.Sheet("S-0031").Own.Step);
        }

        [Fact]
        public void The_counts_of_a_sheet_are_the_counts_of_its_markups()
        {
            ProwScan scan = ModelWith();
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            int total = 0;
            foreach (ProwSheetStatus ss in st.Sheets)
            {
                var counted = new[] { ProwMark.Left, ProwMark.Waiting, ProwMark.Done, ProwMark.Already, ProwMark.Failed };
                int own = ss.Sheet.Elements.Count(e => !st.NoteOf.ContainsKey(e.Id) && counted.Contains(st.Of(e.Id)));
                Assert.Equal(own, ss.Total);
                Assert.Equal(ss.Total, ss.Rows().Sum(r => r.Total));
                Assert.Equal(ss.Total, ss.Done + ss.Left + ss.Failed);
                Assert.All(ss.Rows(), r => Assert.Equal(r.Total, r.Done + r.Left + r.Failed));
                total += ss.Total;
            }
            Assert.Equal(total, st.Total);
            // an arrow that is a note's leader stands as its note does, and is not counted twice
            Assert.NotEmpty(st.NoteOf);
            Assert.All(st.NoteOf, kv => Assert.Equal(st.Of(kv.Value), st.Of(kv.Key)));
        }

        [Fact]
        public void With_its_sheets_there_the_details_can_be_built_and_the_plans_wait_for_their_views()
        {
            ProwStatus st = ProwStatus.Of(Data.Value, ModelWith());
            Assert.DoesNotContain(st.NeedsYou, n => n.Contains("to create"));
            // a detail: a drafting view, without a click
            ProwViewStatus detail = st.Row("S-0015-P1");
            Assert.Equal(ProwStep.CanBuild, detail.Step);
            Assert.Equal("drafting", detail.Actions.Single(a => a.Primary).Id);
            Assert.Equal(ProwJobKind.BuildMissing, detail.Action("drafting").Job.Kind);
            // the sheet's own notes can go on at once
            ProwViewStatus own = st.Sheet("S-0031").Own;
            Assert.True(own.Ready);
            if (own.Total > 0)
            {
                Assert.Equal(ProwStep.NeedsDrawing, own.Step);
                Assert.Equal(ProwJobKind.Draw, own.Action("draw").Job.Kind);
                Assert.Equal("S-0031", own.Action("draw").Job.Sheet);
            }
            // the plan needs the user's view; nothing is in front, so there is nothing to line up yet
            ProwViewStatus plan = st.Row("S-0031-V1");
            Assert.Equal(ProwStep.NeedsView, plan.Step);
            Assert.NotNull(plan.Action("lineup").Disabled);
            Assert.Contains("sheet HTR-GHD-PR-BD-DR-S-0031", plan.Action("lineup").Disabled);
            Assert.Null(plan.Action("cut"));                                          // nobody cuts a plan
            Assert.Equal(ProwJobKind.BuildMissing, plan.Action("drafting").Job.Kind);
            Assert.Equal("drafting", plan.Action("drafting").Job.How);
            Assert.DoesNotContain(plan.Actions, a => a.Primary);
            Assert.Equal(2, plan.Notes.Count);                                         // what is odd about A-A and C-C
            // a section whose mark is on that plan waits for it
            ProwViewStatus aa = st.Row("S-0031-V2");
            Assert.Equal(ProwStep.NeedsView, aa.Step);
            Assert.Equal("Line up PLAN ON WEST ABUTMENT first: its A-A mark says where this is cut", aa.Say);
            Assert.Null(aa.Action("section"));
            Assert.NotNull(aa.Action("cut").Disabled);
            // a section nobody marked
            ProwViewStatus s30 = st.Row("S-0030-V2");
            Assert.Equal(ProwStep.NeedsView, s30.Step);
            Assert.Contains("pick where it is cut", s30.Say);
            Assert.Contains(st.NeedsYou, n => n.EndsWith("views to line up"));
        }

        [Fact]
        public void The_plan_in_front_or_on_the_sheet_is_offered_by_name()
        {
            ProwScan scan = ModelWith();
            scan.Open = new ProwOpenView { Ref = "u-1", Name = "West abutment", Kind = "plan" };
            scan.Placed["S-0031"] = new List<ProwPlaced>
            {
                new ProwPlaced { Ref = "u-1", Name = "West abutment", Kind = "plan" },
                new ProwPlaced { Ref = "u-2", Name = "Level 0", Kind = "plan" },
                new ProwPlaced { Ref = "u-3", Name = "Long section", Kind = "section" },
                new ProwPlaced { Ref = "u-4", Name = "Taken", Kind = "plan", HomeOf = "S-0033-V1" },
            };
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus plan = st.Row("S-0031-V1");
            List<ProwAction> lineUps = plan.Actions.Where(a => a.Id == "lineup").ToList();
            Assert.Equal(new[] { "Line up 'West abutment'", "Line up 'Level 0'" }, lineUps.Select(a => a.Label));
            Assert.Equal(new[] { "u-1", "u-2" }, lineUps.Select(a => a.Job.Target));
            Assert.True(lineUps[0].Primary && !lineUps[1].Primary);
            Assert.All(lineUps, a => Assert.Equal("auto", a.Job.How));
            Assert.All(lineUps, a => Assert.Null(a.Disabled));
            ProwAction clicks = plan.Action("clicks");
            Assert.Equal(2, clicks.Clicks);
            Assert.Equal("u-1", clicks.Job.Target);
            Assert.Equal("clicks", clicks.Job.How);
            Assert.False(string.IsNullOrEmpty(clicks.Ask));
            // a section is offered the section on the sheet, not the plans
            ProwViewStatus aa = st.Row("S-0031-V2");
            Assert.Equal(new[] { "u-3" }, aa.Actions.Where(a => a.Id == "lineup").Select(a => a.Job.Target));
            Assert.Equal(1, aa.Action("clicks").Clicks);
            Assert.Null(aa.Action("cut").Disabled);                                   // a plan is in front to pick the cut in
            // on another sheet only the view in front is offered
            Assert.Equal(new[] { "u-1" }, st.Row("S-0032-V1").Actions.Where(a => a.Id == "lineup").Select(a => a.Job.Target));
            // a detail is never lined up with a view of the model
            Assert.Null(st.Row("S-0015-P1").Action("lineup"));
            Assert.True(ProwStatus.Fits("section", "elevation") && ProwStatus.Fits("elevation", "section"));
            Assert.False(ProwStatus.Fits("plan", "section") || ProwStatus.Fits("", "drafting") || ProwStatus.Fits("schedule", "plan"));
        }

        [Fact]
        public void Once_the_plan_is_lined_up_its_sections_can_be_built_and_its_marks_stay_out()
        {
            ProwScan scan = ModelWith();
            ProwStatus before = ProwStatus.Of(Data.Value, scan);
            scan.Homes["S-0031-V1"] = new ProwHome { Name = "West abutment", Kind = "plan", OnSheet = true, By = "grids B1, B2 and BA" };
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus plan = st.Row("S-0031-V1");
            Assert.Equal(ProwStep.NeedsDrawing, plan.Step);
            Assert.True(plan.Ready);
            Assert.EndsWith("in 'West abutment', lined up by grids B1, B2 and BA", plan.Say);
            Assert.Equal("draw", plan.Actions.Single(a => a.Primary).Id);
            Assert.NotNull(plan.Action("forget"));
            Assert.Equal(2, plan.Action("clicks").Clicks);
            Assert.True(plan.Action("clicks").Job.Again);
            Assert.Null(plan.Action("lineup"));
            // AK's bubbles and section marks are the model's own there: counted while it was to be a drafting view? no - never
            Assert.Equal(before.Row("S-0031-V1").Total, plan.Total);
            Assert.All(Sheet("S-0031").Elements.Where(e => e.ViewId == "S-0031-V1" && e.Mark != null), e => Assert.Equal(ProwMark.Out, st.Of(e.Id)));
            Assert.Contains(Sheet("S-0031").Elements.Where(e => e.ViewId == "S-0031-V1" && e.Mark == null), e => st.Of(e.Id) == ProwMark.Left);
            // the three sections are ready to build, their own marks left in (they will be views of the model too: out)
            foreach (string id in new[] { "S-0031-V2", "S-0031-V3", "S-0031-V4" })
            {
                ProwViewStatus sec = st.Row(id);
                Assert.Equal(ProwStep.CanBuild, sec.Step);
                ProwAction build = sec.Actions.Single(a => a.Primary);
                Assert.Equal("section", build.Id);
                Assert.Equal(ProwJobKind.BuildSection, build.Job.Kind);
                Assert.Equal(id, build.Job.View);
                Assert.StartsWith("Ready to build from the ", sec.Say);
            }
            Assert.Equal("Ready to build from the A-A mark on PLAN ON WEST ABUTMENT", st.Row("S-0031-V2").Say);
            Prow.ViewDef on;
            Assert.Equal("C", ProwStatus.ReadyCut(Sheet("S-0031"), Sheet("S-0031").View("S-0031-V3"), scan, out on).Letter);
            Assert.Equal("S-0031-V1", on.Id);
            // S-0032 is as it was
            Assert.Equal(ProwStep.NeedsView, st.Row("S-0032-V2").Step);
        }

        [Fact]
        public void A_built_section_waits_for_its_height_and_then_for_its_markups()
        {
            ProwScan scan = ModelWith();
            scan.Homes["S-0031-V1"] = new ProwHome { Name = "West abutment", Kind = "plan", OnSheet = true, By = "grids B1, B2 and BA" };
            scan.Homes["S-0031-V2"] = new ProwHome
            {
                Name = "S-0031 - WEST ABUTMENT SECTION A-A", Kind = "section", OnSheet = true, Made = true, NeedsHeight = true, By = "grids B1 and B2",
            };
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus sec = st.Row("S-0031-V2");
            Assert.Equal(ProwStep.NeedsHeight, sec.Step);
            Assert.False(sec.Ready);
            ProwAction height = sec.Actions.Single(a => a.Primary);
            Assert.Equal("height", height.Id);
            Assert.Equal(1, height.Clicks);
            Assert.Equal(ProwJobKind.SetHeight, height.Job.Kind);
            Assert.Null(sec.Action("draw"));
            Assert.Null(sec.Action("again"));
            Assert.Contains(st.NeedsYou, n => n == "1 section waiting for a height");
            Assert.All(Sheet("S-0031").Elements.Where(e => e.ViewId == "S-0031-V2"),
                       e => Assert.NotEqual(ProwMark.Left, st.Of(e.Id)));
            // a section on that section could not be built from it yet
            scan.Homes["S-0031-V2"].NeedsHeight = false;
            st = ProwStatus.Of(Data.Value, scan);
            sec = st.Row("S-0031-V2");
            Assert.Equal(ProwStep.NeedsDrawing, sec.Step);
            Assert.Equal("draw", sec.Actions.Single(a => a.Primary).Id);
            Assert.StartsWith("Draw ", sec.Action("draw").Label);
            Assert.Equal("Build the section anew", sec.Actions.Single(a => a.Id == "section").Label);
            Assert.True(sec.Action("section").Job.Again);
            Assert.Equal("Set its height again…", sec.Action("height").Label);
        }

        [Fact]
        public void What_is_drawn_counts_as_done_and_a_finished_view_only_needs_its_place()
        {
            ProwScan scan = ModelWith();
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.ViewDef v in s.Views.Where(v => !v.OfModel))
                    scan.Homes[v.Id] = new ProwHome { Name = v.Name, Kind = "drafting", OnSheet = v.Id != "S-0015-P1" };
            DrawAll(scan);
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            Assert.True(st.Done > 1000, st.Done.ToString());
            ProwViewStatus placed = st.Row("S-0015-P2"), loose = st.Row("S-0015-P1");
            Assert.Equal(ProwStep.Done, placed.Step);
            Assert.StartsWith("All " + placed.Total + " drawn in drafting view '", placed.Say);
            Assert.DoesNotContain(placed.Actions, a => a.Primary);
            Assert.Equal(new[] { "open", "again", "erase", "toggle" }, placed.Actions.Select(a => a.Id));
            Assert.Equal(ProwStep.NeedsPlacing, loose.Step);
            Assert.Equal("place", loose.Actions.Single(a => a.Primary).Id);
            Assert.StartsWith("Not on its sheet yet: ", loose.Say);
            // S-0015 has no view of the model: everything on it is drawn
            ProwSheetStatus s15 = st.Sheet("S-0015");
            Assert.Equal(0, s15.Left);
            Assert.Equal("All drawn", s15.Say);
            Assert.False(s15.Actions.Single(a => a.Id == "build").Primary);
            // S-0031 still has its plan and sections to go
            Assert.True(st.Sheet("S-0031").Left > 0);
            Assert.True(st.Sheet("S-0031").Actions.Single(a => a.Id == "build").Primary);
            // what Revit would not draw is its own kind of left
            string failed = Sheet("S-0015").Elements.First(e => st.Of(e.Id) == ProwMark.Done && e.ViewId == "S-0015-P2").Id;
            scan.Drawn["S-0015-P2"].Remove(failed);
            scan.Failed[failed] = "A boundary that does not close";
            st = ProwStatus.Of(Data.Value, scan);
            Assert.Equal(ProwMark.Failed, st.Of(failed));
            Assert.Equal(1, st.Row("S-0015-P2").Failed);
            Assert.Equal("Try 1 again", st.Row("S-0015-P2").Action("draw").Label);
            Assert.Contains("1 markup Revit would not draw", st.NeedsYou);
            // and a note the sheet has already counts as there
            Prow.Element note = Data.Value.Sheets.SelectMany(s => s.Elements)
                .First(e => e.Notes.Count > 0 && Prow.ZoneOf(e) == Prow.Zone.Sheet && st.Of(e.Id) == ProwMark.Done);
            scan.Drawn[note.Id.Substring(0, 6)].Remove(note.Id);
            scan.Already.Add(note.Id);
            Assert.Equal(ProwMark.Already, ProwStatus.Of(Data.Value, scan).Of(note.Id));
        }

        [Fact]
        public void A_view_ticked_off_is_left_out_with_everything_in_it()
        {
            ProwScan scan = ModelWith();
            int before = ProwStatus.Of(Data.Value, scan).Sheet("S-0031").Total;
            scan.Choices.SetView("S-0031-V3", false);
            Prow.Element one = Sheet("S-0031").Elements.First(e => e.ViewId == "S-0031-V2" && ProwPlan.Wanted(e, new ProwPlan.Options().At(ProwPlan.Place.Model)));
            scan.Choices.Set(one.Id, false);
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus off = st.Row("S-0031-V3");
            Assert.Equal(ProwStep.Off, off.Step);
            Assert.Equal(0, off.Total);
            Assert.True(off.Out > 0);
            ProwAction toggle = off.Actions.Single();
            Assert.True(toggle.Toggle);
            Assert.Equal("Put it back in", toggle.Label);
            Assert.Equal("S-0031-V3", toggle.Job.View);
            Assert.All(Sheet("S-0031").Elements.Where(e => e.ViewId == "S-0031-V3"),
                       e => Assert.Contains(st.Of(e.Id), new[] { ProwMark.Out, ProwMark.None }));
            Assert.Equal(ProwMark.Out, st.Of(one.Id));
            Assert.Equal(before - 1 - ProwStatus.Of(Data.Value, ModelWith()).Row("S-0031-V3").Total, st.Sheet("S-0031").Total);
            Assert.Equal("Leave it out", st.Row("S-0031-V2").Action("toggle").Label);
        }

        [Fact]
        public void What_was_drawn_and_is_left_out_since_can_still_be_taken_away()
        {
            // a detail drawn in its drafting view, and the sheet's own notes
            ProwScan scan = ModelWith();
            Prow.ViewDef v = Sheet("S-0015").View("S-0015-P2");
            scan.Homes[v.Id] = new ProwHome { Name = v.Name, Kind = "drafting", OnSheet = true };
            DrawAll(scan);
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus row = st.Row(v.Id);
            Assert.True(row.Done > 2 && row.Stale == 0, row.Done + " / " + row.Stale);
            Assert.DoesNotContain(row.Notes, n => n.Contains("still drawn"));

            // one of its markups is ticked off: it is out, still drawn, and the row says how to be rid of it
            string one = scan.Drawn[v.Id].First();
            scan.Choices.Set(one, false);
            row = ProwStatus.Of(Data.Value, scan).Row(v.Id);
            Assert.Equal(1, row.Stale);
            Assert.Contains("1 markup that is left out now is still drawn: 'Draw again' takes it away", row.Notes);
            Assert.NotNull(row.Action("again"));
            Assert.NotNull(row.Action("erase"));

            // all of them ticked off one by one: nothing is wanted, nothing counts as drawn - and both are still offered
            foreach (string id in scan.Drawn[v.Id]) scan.Choices.Set(id, false);
            row = ProwStatus.Of(Data.Value, scan).Row(v.Id);
            Assert.Equal(0, row.Done);
            Assert.Equal(scan.Drawn[v.Id].Count, row.Stale);
            Assert.Equal("again", row.Action("again").Id);
            Assert.True(row.Action("again").Job.Again);
            Assert.Equal(ProwJobKind.Erase, row.Action("erase").Job.Kind);

            // the whole view left out instead: it says what is still drawn, and offers to take it away
            scan.Choices = new ProwChoices();
            scan.Choices.SetView(v.Id, false);
            row = ProwStatus.Of(Data.Value, scan).Row(v.Id);
            Assert.Equal(ProwStep.Off, row.Step);
            Assert.Equal("Left out; " + scan.Drawn[v.Id].Count + " markups of it are still drawn", row.Say);
            Assert.Equal(new[] { "toggle", "erase" }, row.Actions.Select(a => a.Id));
            Assert.Equal(v.Id, row.Action("erase").Job.View);

            // a field of the title block that Copy Markups wrote is not the window's: it never counts as still drawn
            Prow.Element field = Sheet("S-0015").Elements.First(e => e.ViewId == null && Prow.ZoneOf(e) == Prow.Zone.TitleBlock &&
                                                                    ProwStatus.Of(Data.Value, scan).Of(e.Id) == ProwMark.Out);
            scan.Drawn["S-0015"].Add(field.Id);
            Assert.Equal(0, ProwStatus.Of(Data.Value, scan).Sheet("S-0015").Own.Stale);
        }

        [Fact]
        public void The_pile_layout_is_drawn_whole_until_one_of_its_parts_has_a_plan_of_its_own()
        {
            Prow.SheetDef s40 = Sheet("S-0040");
            Prow.Element title = s40.Elements.Single(e => e.ViewId == "S-0040-V1" && e.PartId == null);
            Prow.Element west = s40.Elements.First(e => e.PartId == "S-0040-V1W" && e.Mark == null && e.Category != "arrow");
            Prow.Element north = s40.Elements.First(e => e.PartId == "S-0040-V1N" && e.Mark == null && e.Category != "arrow");

            // whole: everything goes with the view, which needs a home
            ProwScan scan = ModelWith();
            Assert.Equal("S-0040-V1", ProwStatus.KeyOf(west, s40, scan));
            Assert.Equal("S-0040-V1", ProwStatus.KeyOf(title, s40, scan));
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus whole = st.Row("S-0040-V1");
            Assert.Equal(ProwStep.NeedsView, whole.Step);
            Assert.StartsWith("Shown in 2 parts", whole.Say);
            Assert.Null(whole.Action("lineup"));                                      // its parts are what is lined up
            Assert.NotNull(whole.Action("drafting"));
            Assert.Equal(2, whole.Parts.Count);
            Assert.All(whole.Parts, p => Assert.Equal(0, p.Total));
            Assert.All(whole.Parts, p => Assert.Equal(ProwStep.NeedsView, p.Step));
            Assert.All(whole.Parts, p => Assert.NotNull(p.Action("lineup")));
            Assert.All(whole.Parts, p => Assert.Null(p.Action("toggle")));
            Assert.Single(st.NeedsYou, n => n.EndsWith("to line up"));
            int toLineUp = int.Parse(st.NeedsYou.Single(n => n.EndsWith("to line up")).Split(' ')[0]);

            // drawn whole as a drafting view: the parts need nothing, but can still take over
            scan.Homes["S-0040-V1"] = new ProwHome { Name = "S-0040 - ABUTMENT PILE LAYOUT", Kind = "drafting", OnSheet = true };
            st = ProwStatus.Of(Data.Value, scan);
            Assert.Equal(ProwStep.NeedsDrawing, st.Row("S-0040-V1").Step);
            Assert.All(st.Row("S-0040-V1").Parts, p => Assert.Equal(ProwStep.Done, p.Step));
            Assert.Equal(ProwMark.Left, st.Of(west.Id));
            Assert.Equal(toLineUp - 1, int.Parse(st.NeedsYou.Single(n => n.EndsWith("to line up")).Split(' ')[0]));

            // one part lined up: now it is drawn part by part, the title on the sheet
            scan.Homes["S-0040-V1W"] = new ProwHome { Name = "Piles west", Kind = "plan", OnSheet = true, By = "grids B1, B2 and BA" };
            Assert.True(ProwStatus.InParts(s40.View("S-0040-V1"), scan));
            Assert.Equal("S-0040-V1W", ProwStatus.KeyOf(west, s40, scan));
            Assert.Equal("S-0040-V1N", ProwStatus.KeyOf(north, s40, scan));
            Assert.Equal("S-0040", ProwStatus.KeyOf(title, s40, scan));
            st = ProwStatus.Of(Data.Value, scan);
            whole = st.Row("S-0040-V1");
            Assert.Equal(ProwStep.Done, whole.Step);
            Assert.Equal(0, whole.Total);
            Assert.StartsWith("Drawn part by part", whole.Say);
            ProwViewStatus w = st.Row("S-0040-V1W"), n2 = st.Row("S-0040-V1N");
            Assert.Equal(ProwStep.NeedsDrawing, w.Step);
            Assert.True(w.Total > 0);
            Assert.Equal(ProwMark.Left, st.Of(west.Id));
            Assert.Equal(ProwStep.NeedsView, n2.Step);
            Assert.Equal(ProwMark.Waiting, st.Of(north.Id));
            Assert.True(n2.Total > 0);
            Assert.NotNull(w.Action("forget"));
            // the bubbles AK drew on that part are the model's own in its plan
            Assert.All(s40.Elements.Where(e => e.PartId == "S-0040-V1W" && e.Mark == "grid"), e => Assert.Equal(ProwMark.Out, st.Of(e.Id)));
            Assert.Equal(toLineUp, int.Parse(st.NeedsYou.Single(n => n.EndsWith("to line up")).Split(' ')[0]));
        }

        [Fact]
        public void A_section_drawn_as_a_drafting_view_can_still_become_the_real_one()
        {
            ProwScan scan = ModelWith();
            scan.Homes["S-0031-V1"] = new ProwHome { Name = "West abutment", Kind = "plan", OnSheet = true, By = "two clicks" };
            scan.Homes["S-0031-V4"] = new ProwHome { Name = "S-0031 - WEST ABUTMENT SECTION B-B", Kind = "drafting", OnSheet = true };
            scan.Open = new ProwOpenView { Ref = "u-9", Name = "Section 4", Kind = "section" };
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            ProwViewStatus bb = st.Row("S-0031-V4");
            Assert.Equal(ProwStep.NeedsDrawing, bb.Step);
            Assert.Equal("Build the real section", bb.Action("section").Label);
            Assert.False(bb.Action("section").Job.Again);
            Assert.Equal("Line up 'Section 4' instead", bb.Action("lineup").Label);
            Assert.Null(bb.Action("forget"));
            // in a drafting view AK's own marks are drawn: there is nothing else to show them
            Assert.Contains(Sheet("S-0031").Elements.Where(e => e.ViewId == "S-0031-V4" && e.Mark == "grid" && e.Category != "arrow"),
                            e => st.Of(e.Id) == ProwMark.Left);
            Assert.True(ProwStatus.OptionsFor(scan.Homes["S-0031-V4"], bb.View, new ProwPlan.Options()).Marks);
            Assert.False(ProwStatus.OptionsFor(scan.Homes["S-0031-V1"], st.Row("S-0031-V1").View, new ProwPlan.Options()).Marks);
            Assert.False(ProwStatus.OptionsFor(null, st.Row("S-0031-V2").View, new ProwPlan.Options()).Marks);
            Assert.True(ProwStatus.OptionsFor(null, null, new ProwPlan.Options()).Marks);          // the sheet itself
        }

        /// <summary>A model in which every view has a home: a view of the model where it is one (or a drafting view all round).</summary>
        private static ProwScan Homed(bool ofModel, bool parts = false)
        {
            ProwScan scan = ModelWith();
            scan.Settings = new ProwSettings { Sketch = true, Snapshots = true, Titles = true };
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.ViewDef v in s.Views)
                {
                    bool model = ofModel && v.OfModel;
                    scan.Homes[v.Id] = new ProwHome { Name = v.Name, Kind = model ? v.Kind : "drafting", OnSheet = true };
                    if (parts && model)
                        foreach (Prow.ViewDef part in v.Parts) scan.Homes[part.Id] = new ProwHome { Name = part.Name, Kind = "plan", OnSheet = true };
                }
            return scan;
        }

        [Fact]
        public void Every_markup_a_build_is_asked_for_gives_Revit_something_to_draw()
        {
            // a build draws what the window counts as left, each markup by its own plan: none of them may come to nothing
            foreach (ProwScan scan in new[] { Homed(false), Homed(true), Homed(true, parts: true) })
            {
                ProwPlan.Options all = scan.Settings.Options(scan.Choices);
                ProwStatus st = ProwStatus.Of(Data.Value, scan);
                int asked = 0;
                foreach (Prow.SheetDef s in Data.Value.Sheets)
                {
                    var links = new Dictionary<ProwPlan.Place, List<ProwPlan.ArrowLink>>();
                    var notes = new Dictionary<ProwPlan.Place, Dictionary<Prow.Element, Prow.Element>>();
                    foreach (ProwPlan.Place at in new[] { ProwPlan.Place.Sheet, ProwPlan.Place.Drafting, ProwPlan.Place.Model })
                    {
                        links[at] = ProwPlan.LinkArrows(s, all.At(at));
                        notes[at] = ProwPlan.NotesOfArrows(s, all.At(at));
                    }
                    foreach (Prow.Element e in s.Elements)
                    {
                        string key = ProwStatus.KeyOf(e, s, scan);
                        ProwPlan.Place place = key == s.Id ? ProwPlan.Place.Sheet : ProwStatus.PlaceOf(scan.HomeOf(key), s.ViewOrPart(key));
                        ProwPlan.Options o = all.At(place);
                        Prow.Element note;
                        ProwPlan.Fate fate = ProwPlan.FateOf(e, o, notes[place], out note);
                        // the window and the build agree on what is asked for
                        bool counted = st.Of(e.Id) == ProwMark.Left && !st.NoteOf.ContainsKey(e.Id);
                        Assert.True(counted == (fate == ProwPlan.Fate.Draw), e.Id + ": " + st.Of(e.Id) + " but " + fate);
                        if (fate != ProwPlan.Fate.Draw) continue;
                        asked++;
                        ProwPlan.ElementPlan plan = ProwPlan.Build(e, Data.Value.Styles, e.Category == "arrow" ? null : links[place]);
                        Assert.True(plan.Count > 0, e.Id + " is asked for and has nothing to draw");
                    }
                }
                Assert.True(asked > 2000, asked.ToString());
            }
        }

        [Fact]
        public void A_notes_leader_is_drawn_where_its_note_is()
        {
            // a leader is part of its note in Revit: the two must go in the same place, parts and all
            foreach (ProwScan scan in new[] { ModelWith(), Homed(false), Homed(true), Homed(true, parts: true) })
            {
                ProwStatus st = ProwStatus.Of(Data.Value, scan);
                Assert.NotEmpty(st.NoteOf);
                foreach (Prow.SheetDef s in Data.Value.Sheets)
                {
                    Dictionary<string, Prow.Element> byId = s.Elements.Where(e => e.Id != null).ToDictionary(e => e.Id, StringComparer.Ordinal);
                    foreach (KeyValuePair<string, string> kv in st.NoteOf)
                    {
                        Prow.Element arrow, note;
                        if (!byId.TryGetValue(kv.Key, out arrow)) continue;
                        Assert.True(byId.TryGetValue(kv.Value, out note), kv.Key + ": its note is on another sheet");
                        Assert.Equal(ProwStatus.KeyOf(note, s, scan), ProwStatus.KeyOf(arrow, s, scan));
                    }
                }
            }
            // and with a part lined up there is something that goes in it, and something of the view left for the sheet
            ProwScan parts = Homed(true, parts: true);
            Prow.SheetDef piles = Sheet("S-0040");
            Assert.Contains(piles.Elements, e => ProwStatus.KeyOf(e, piles, parts) == "S-0040-V1W");
            Assert.Contains(piles.Elements, e => ProwStatus.KeyOf(e, piles, parts) == "S-0040-V1N");
            Assert.Contains(piles.Elements, e => e.ViewId == "S-0040-V1" && ProwStatus.KeyOf(e, piles, parts) == "S-0040");
            Assert.DoesNotContain(piles.Elements, e => ProwStatus.KeyOf(e, piles, parts) == "S-0040-V1");
        }

        // ------------------------------------------------------------ a drafting view gets every line AK shows

        private static readonly ProwPlan.Place[] AllPlaces = { ProwPlan.Place.Sheet, ProwPlan.Place.Drafting, ProwPlan.Place.Model };

        /// <summary>A model with the kinds as a first scan finds them: AK's view titles on, sketches and copied content off.</summary>
        private static ProwScan AsItComes()
        {
            ProwScan scan = ModelWith();
            scan.Settings = new ProwSettings { Titles = true };
            return scan;
        }

        /// <summary>The model with every view of the set drawn as a drafting view, the kinds as they come.</summary>
        private static ProwScan AllDrafting()
        {
            ProwScan scan = AsItComes();
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.ViewDef v in s.Views) scan.Homes[v.Id] = new ProwHome { Name = v.Name, OnSheet = true };
            return scan;
        }

        /// <summary>It has lines, hatches or fills of its own, and nothing else took its place.</summary>
        private static bool HasLineWork(Prow.Element e)
        {
            if (e.Excluded || e.Category == "image" || e.Category == "arrow") return false;
            return e.Lines.Count + e.Regions.Count + e.Fills.Count + e.Ellipses.Count + e.Arcs.Count > 0;
        }

        [Fact]
        public void The_two_kinds_speak_for_a_view_of_the_model_and_a_drafting_view_draws_them_anyway()
        {
            Prow.SheetDef s11 = Sheet("S-0011");
            Prow.Element sketch = s11.Elements.First(e => e.ViewId == "S-0011-V4" && e.Category == "sketch" && !e.Excluded && !e.DefaultExport);
            Prow.Element copied = s11.Elements.Single(e => e.Category == "snapshot" && !e.Excluded);
            Assert.False(copied.DefaultExport);
            var o = new ProwPlan.Options();
            Assert.False(o.Drafting);
            foreach (Prow.Element e in new[] { sketch, copied })
            {
                Assert.False(ProwPlan.Wanted(e, o));
                Assert.False(ProwPlan.Wanted(e, o.At(ProwPlan.Place.Sheet)));            // as its kind says
                Assert.False(ProwPlan.Wanted(e, o.At(ProwPlan.Place.Model)));            // the model shows the bridge itself
                Assert.True(ProwPlan.Wanted(e, o.At(ProwPlan.Place.Drafting)));          // nothing else shows it there
            }
            // a kind that is switched on is drawn everywhere, and each kind speaks for itself
            var sketches = new ProwPlan.Options { Sketch = true };
            var copies = new ProwPlan.Options { Snapshots = true };
            foreach (ProwPlan.Place place in AllPlaces)
            {
                Assert.True(ProwPlan.Wanted(sketch, sketches.At(place)));
                Assert.True(ProwPlan.Wanted(copied, copies.At(place)));
                Assert.Equal(place == ProwPlan.Place.Drafting, ProwPlan.Wanted(copied, sketches.At(place)));
                Assert.Equal(place == ProwPlan.Place.Drafting, ProwPlan.Wanted(sketch, copies.At(place)));
            }

            // left out by hand or with its view, it stays out of a drafting view too
            var byHand = new ProwPlan.Options { Out = new HashSet<string> { sketch.Id } }.At(ProwPlan.Place.Drafting);
            Assert.False(ProwPlan.Wanted(sketch, byHand));
            Assert.True(ProwPlan.TakenOut(sketch, byHand));
            Assert.True(ProwPlan.Wanted(copied, byHand));
            var viewOff = new ProwPlan.Options { Out = new HashSet<string> { "S-0011-V4" } }.At(ProwPlan.Place.Drafting);
            Assert.False(ProwPlan.Wanted(sketch, viewOff));
            // and what is never drawn is not drawn there either: a picture, a copied detail that was drawn again, an arrow
            Prow.Element picture = Data.Value.Sheets.SelectMany(s => s.Elements).First(e => e.Category == "image");
            Prow.Element replaced = Data.Value.Sheets.SelectMany(s => s.Elements).First(e => e.Category == "snapshot" && e.Excluded);
            Prow.Element arrow = Data.Value.Sheets.SelectMany(s => s.Elements).First(e => e.Category == "arrow");
            foreach (Prow.Element e in new[] { picture, replaced, arrow })
                Assert.False(ProwPlan.Wanted(e, new ProwPlan.Options { Sketch = true, Snapshots = true }.At(ProwPlan.Place.Drafting)));
            // a view title AK wrote is a kind of its own, in a drafting view as anywhere
            Prow.Element title = s11.Elements.First(e => e.ViewTitle && e.ViewId == "S-0011-V4");
            Assert.False(ProwPlan.Wanted(title, new ProwPlan.Options().At(ProwPlan.Place.Drafting)));
            Assert.True(ProwPlan.Wanted(title, new ProwPlan.Options { Titles = true }.At(ProwPlan.Place.Drafting)));
        }

        [Fact]
        public void The_options_of_a_place_keep_everything_else_as_it_was()
        {
            var o = new ProwPlan.Options
            {
                Sketch = true, Snapshots = true, Titles = true, TitleBlock = false,
                Out = new HashSet<string> { "S-0031/1" }, In = new HashSet<string> { "S-0031/2" },
            };
            foreach (ProwPlan.Place place in AllPlaces)
            {
                ProwPlan.Options at = o.At(place);
                Assert.NotSame(o, at);
                Assert.True(at.Sketch && at.Snapshots && at.Titles && !at.TitleBlock);
                Assert.Same(o.Out, at.Out);
                Assert.Same(o.In, at.In);
                Assert.Equal(place != ProwPlan.Place.Model, at.Marks);                    // AK's grids and section marks
                Assert.Equal(place == ProwPlan.Place.Drafting, at.Drafting);              // the bridge AK sketched, whatever its kind
                // and going on from one place to another forgets the first
                foreach (ProwPlan.Place next in AllPlaces)
                {
                    Assert.Equal(next != ProwPlan.Place.Model, at.At(next).Marks);
                    Assert.Equal(next == ProwPlan.Place.Drafting, at.At(next).Drafting);
                }
            }
            var plain = new ProwPlan.Options().At(ProwPlan.Place.Sheet);
            Assert.True(!plain.Sketch && !plain.Snapshots && !plain.Titles && plain.TitleBlock && plain.Marks && !plain.Drafting);
            Assert.Null(plain.Out);
            Assert.Null(plain.In);
        }

        [Fact]
        public void A_place_is_the_sheet_a_drafting_view_or_a_view_of_the_model()
        {
            Prow.ViewDef plan = Sheet("S-0011").Views.Single(v => v.Id == "S-0011-V4");   // TYPICAL BEARING PLINTH DETAIL: a plan
            Prow.ViewDef detail = Sheet("S-0011").Views.Single(v => v.Id == "S-0011-V3"); // EXAMPLE OF DETAIL: never cut from the model
            Assert.True(plan.OfModel);
            Assert.False(detail.OfModel);
            Assert.Equal(ProwPlan.Place.Sheet, ProwStatus.PlaceOf(null, null));
            // no home yet: what it will be
            Assert.Equal(ProwPlan.Place.Model, ProwStatus.PlaceOf(null, plan));
            Assert.Equal(ProwPlan.Place.Drafting, ProwStatus.PlaceOf(null, detail));
            // with a home: what the home is, whatever the view could have been
            Assert.Equal(ProwPlan.Place.Drafting, ProwStatus.PlaceOf(new ProwHome { Name = "S-0011 - TYPICAL BEARING PLINTH DETAIL" }, plan));
            Assert.Equal(ProwPlan.Place.Model, ProwStatus.PlaceOf(new ProwHome { Name = "Level 1", Kind = "plan" }, plan));
            Assert.Equal(ProwPlan.Place.Model, ProwStatus.PlaceOf(new ProwHome { Name = "Section 1", Kind = "section" }, detail));
            Assert.Equal(ProwPlan.Place.Model, ProwStatus.PlaceOf(new ProwHome { Name = "North", Kind = "elevation" }, null));
            Assert.Equal(ProwPlan.Place.Drafting, ProwStatus.PlaceOf(new ProwHome(), null));

            ProwPlan.Options o = ProwStatus.OptionsFor(new ProwHome(), plan, new ProwPlan.Options());
            Assert.True(o.Marks && o.Drafting);
            o = ProwStatus.OptionsFor(new ProwHome { Kind = "plan" }, plan, new ProwPlan.Options());
            Assert.True(!o.Marks && !o.Drafting);
            o = ProwStatus.OptionsFor(null, null, new ProwPlan.Options());
            Assert.True(o.Marks && !o.Drafting);
        }

        [Fact]
        public void The_places_of_a_sheet_are_worked_out_once_and_as_the_rule_says()
        {
            foreach (string id in new[] { "S-0011", "S-0031" })
            {
                Prow.SheetDef s = Sheet(id);
                var o = new ProwPlan.Options { Titles = true, TitleBlock = false };
                var places = new ProwPlan.Places(s, o);
                foreach (ProwPlan.Place place in AllPlaces)
                {
                    Assert.Same(places.Options(place), places.Options(place));
                    Assert.Same(places.Notes(place), places.Notes(place));
                    Assert.Equal(place != ProwPlan.Place.Model, places.Options(place).Marks);
                    Assert.Equal(place == ProwPlan.Place.Drafting, places.Options(place).Drafting);
                    Dictionary<Prow.Element, Prow.Element> notes = ProwPlan.NotesOfArrows(s, o.At(place));
                    Assert.Equal(notes.Count, places.Notes(place).Count);
                    foreach (Prow.Element e in s.Elements)
                    {
                        Prow.Element a, b;
                        Assert.Equal(ProwPlan.FateOf(e, o.At(place), notes, out a), places.FateOf(e, place, out b));
                        Assert.Same(a, b);
                    }
                }
                // no options at all: the plain ones
                Assert.False(new ProwPlan.Places(s, null).Options(ProwPlan.Place.Sheet).Sketch);
            }
        }

        [Fact]
        public void The_plinth_detail_gets_its_outline_in_a_drafting_view()
        {
            // the drawing that came back as dimensions, a note, grids and section marks around nothing: the plinth, the
            // bearing and the abutment under them are sketched to scale, and that kind is off as it comes
            Prow.SheetDef s11 = Sheet("S-0011");
            List<Prow.Element> outline = s11.Elements.Where(e => e.ViewId == "S-0011-V4" && e.Category == "sketch" && !e.Excluded).ToList();
            Assert.Equal(5, outline.Count);
            Assert.All(outline, e => Assert.False(e.DefaultExport));
            Assert.All(outline, e => Assert.True(e.Lines.Count > 0, e.Id));

            ProwScan scan = AsItComes();
            Assert.False(scan.Settings.Sketch);
            scan.Homes["S-0011-V4"] = new ProwHome { Name = "S-0011 - TYPICAL BEARING PLINTH DETAIL", OnSheet = true };
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            Assert.All(outline, e => Assert.Equal(ProwMark.Left, st.Of(e.Id)));
            // each of them is lines Revit can draw, and the build asks for them
            ProwPlan.Options o = ProwStatus.OptionsFor(scan.Homes["S-0011-V4"], st.Row("S-0011-V4").View, scan.Settings.Options(scan.Choices));
            foreach (Prow.Element e in outline)
            {
                Prow.Element note;
                Assert.Equal(ProwPlan.Fate.Draw, ProwPlan.FateOf(e, o, ProwPlan.NotesOfArrows(s11, o), out note));
                ProwPlan.ElementPlan plan = ProwPlan.Build(e, Data.Value.Styles);
                Assert.True(plan.Curves.Count > 0, e.Id);
            }
            // and nothing of the view that can be drawn is left out
            foreach (Prow.Element e in s11.Elements.Where(e => e.ViewId == "S-0011-V4" && !e.Excluded && e.Category != "image" && e.Category != "arrow"))
                Assert.True(st.Of(e.Id) == ProwMark.Left, e.Id + " is " + st.Of(e.Id));

            // lined up with a plan of the model instead, the model shows the plinth: the sketch waits for its kind
            scan.Homes["S-0011-V4"] = new ProwHome { Name = "Bearing plinths", Kind = "plan", OnSheet = true, By = "grids B1 and BB" };
            st = ProwStatus.Of(Data.Value, scan);
            Assert.All(outline, e => Assert.Equal(ProwMark.Out, st.Of(e.Id)));
            scan.Settings.Sketch = true;
            st = ProwStatus.Of(Data.Value, scan);
            Assert.All(outline, e => Assert.Equal(ProwMark.Left, st.Of(e.Id)));
            // and one ticked on by hand is drawn there with the kind off
            scan.Settings.Sketch = false;
            scan.Choices.Set(outline[0].Id, true);
            st = ProwStatus.Of(Data.Value, scan);
            Assert.Equal(ProwMark.Left, st.Of(outline[0].Id));
            Assert.Equal(ProwMark.Out, st.Of(outline[1].Id));
        }

        [Fact]
        public void A_drafting_view_drawn_before_counts_its_missing_lines_as_to_draw()
        {
            // what was drawn in a drafting view up to now: everything but the bridge AK sketched to scale
            Prow.SheetDef s11 = Sheet("S-0011");
            ProwScan scan = AsItComes();
            scan.Homes["S-0011-V4"] = new ProwHome { Name = "S-0011 - TYPICAL BEARING PLINTH DETAIL", OnSheet = true };
            ProwPlan.Options before = scan.Settings.Options(scan.Choices).At(ProwPlan.Place.Sheet);
            Assert.True(before.Marks && !before.Drafting);
            Dictionary<Prow.Element, Prow.Element> notes = ProwPlan.NotesOfArrows(s11, before);
            var drawn = new HashSet<string>(StringComparer.Ordinal);
            foreach (Prow.Element e in s11.Elements.Where(e => e.ViewId == "S-0011-V4"))
            {
                Prow.Element note;
                if (ProwPlan.FateOf(e, before, notes, out note) == ProwPlan.Fate.Draw) drawn.Add(e.Id);
            }
            // sixteen dimensions, the notes and the title, AK's two grids and the section marks: what the drawing showed
            int had = drawn.Count;
            Assert.Equal(31, had);
            Assert.Equal(16, s11.Elements.Count(e => drawn.Contains(e.Id) && e.Category == "dim"));
            Assert.DoesNotContain(s11.Elements.Where(e => drawn.Contains(e.Id)), e => e.Category == "sketch");
            scan.Drawn["S-0011-V4"] = new HashSet<string>(drawn, StringComparer.Ordinal);

            ProwViewStatus row = ProwStatus.Of(Data.Value, scan).Row("S-0011-V4");
            Assert.Equal(ProwStep.NeedsDrawing, row.Step);
            Assert.Equal(5, row.Left);
            Assert.Equal(had, row.Done);
            Assert.Equal("Draw 5 markups", row.Action("draw").Label);
            Assert.Equal(ProwJobKind.Draw, row.Action("draw").Job.Kind);
            Assert.StartsWith(had + " of " + (had + 5) + " drawn", row.Say);
            // the build that follows asks for those five and nothing that is there already
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            List<Prow.Element> asked = s11.Elements.Where(e => e.ViewId == "S-0011-V4" && st.Of(e.Id) == ProwMark.Left && !st.NoteOf.ContainsKey(e.Id)).ToList();
            Assert.Equal(5, asked.Count);
            Assert.All(asked, e => Assert.Equal("sketch", e.Category));
            Assert.All(asked, e => Assert.DoesNotContain(e.Id, drawn));

            DrawAll(scan);
            row = ProwStatus.Of(Data.Value, scan).Row("S-0011-V4");
            Assert.Equal(ProwStep.Done, row.Step);
            Assert.Equal(0, row.Left);
            Assert.Equal(had + 5, row.Done);
            Assert.StartsWith("All " + (had + 5) + " drawn in drafting view", row.Say);
        }

        [Fact]
        public void In_drafting_views_no_line_AK_shows_is_left_out()
        {
            // every view of the set as a drafting view, with the kinds off as they come: whatever has lines, hatches or
            // fills of its own, and was not replaced by something else, is drawn
            ProwScan scan = AllDrafting();
            Assert.False(scan.Settings.Sketch || scan.Settings.Snapshots);
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            int sketched = 0, copied = 0, lines = 0;
            var views = new HashSet<string>(StringComparer.Ordinal);
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements)
                {
                    if (!HasLineWork(e)) continue;
                    string key = ProwStatus.KeyOf(e, s, scan);
                    if (key == s.Id)
                    {
                        // on the sheet itself there is no bridge: notes, tables and the title block's entries
                        Assert.False(e.Category == "sketch" || e.Category == "snapshot", e.Id + " is drawn on the sheet itself");
                        continue;
                    }
                    Assert.True(st.Of(e.Id) == ProwMark.Left, e.Id + " (" + e.Category + ") in " + key + " is " + st.Of(e.Id));
                    lines++;
                    if (e.DefaultExport) continue;
                    views.Add(key);
                    if (e.Category == "sketch") sketched++; else copied++;
                }
            // what the kinds held back before: the bridge and ground sketched to scale, and two copied drawings
            Assert.Equal(470, sketched);
            Assert.Equal(2, copied);
            Assert.Equal(23, views.Count);
            Assert.True(lines > 1500, lines.ToString());
            // the details that are never cut from the model were always drafting views: they are among them
            foreach (string id in new[] { "S-0011-V3", "S-0021-V2", "S-0021-V3", "S-0021-V4", "S-0021-V7", "S-0021-V8", "S-0021-V9" })
            {
                Assert.Contains(id, views);
                Assert.False(Data.Value.Sheets.SelectMany(s => s.Views).Single(v => v.Id == id).OfModel, id);
            }
            // and nothing that has a view is held back for its kind at all
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(e => e.ViewId != null && !e.Excluded && e.Category != "image" && e.Category != "arrow"))
                    Assert.True(st.Of(e.Id) != ProwMark.Out, e.Id + " is left out of " + e.ViewId);
        }

        [Fact]
        public void In_views_of_the_model_the_bridge_AK_sketched_waits_for_its_kind()
        {
            // the plans, sections and elevations lined up with views of the model; the details in drafting views
            ProwScan scan = Homed(true);
            scan.Settings = new ProwSettings();
            Assert.False(scan.Settings.Sketch || scan.Settings.Snapshots);
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            int waits = 0, drawn = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(e => !e.Excluded && !e.DefaultExport && (e.Category == "sketch" || e.Category == "snapshot")))
                {
                    Prow.ViewDef v = s.Views.Single(x => x.Id == e.ViewId);
                    Assert.Equal(v.OfModel ? ProwMark.Out : ProwMark.Left, st.Of(e.Id));
                    if (v.OfModel) waits++; else drawn++;
                }
            // seven details are never cut from the model (EXAMPLE OF DETAIL, the deck plates and the stiffener details)
            Assert.Equal(89, drawn);
            Assert.Equal(383, waits);
            // the kind switched on draws them in the views of the model too
            scan.Settings.Sketch = true;
            scan.Settings.Snapshots = true;
            st = ProwStatus.Of(Data.Value, scan);
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.Element e in s.Elements.Where(e => !e.Excluded && (e.Category == "sketch" || e.Category == "snapshot")))
                    Assert.True(st.Of(e.Id) == ProwMark.Left, e.Id + " is " + st.Of(e.Id));
        }

        [Fact]
        public void A_job_carries_what_the_window_clicked()
        {
            var job = new ProwJob(ProwJobKind.SetHeight, "S-0031-V2");
            job.Points.Add(new P(400.5, 380.25));
            Assert.Equal(ProwJobKind.SetHeight, job.Kind);
            Assert.Equal("S-0031-V2", job.View);
            Assert.Single(job.Points);
            var settings = new ProwSettings { Sketch = true, TextType = "General Notes - (Opaque)" };
            ProwSettings copy = settings.Copy();
            copy.Sketch = false;
            Assert.True(settings.Sketch);
            Assert.Equal("General Notes - (Opaque)", copy.TextType);
            Assert.True(settings.OwnHatches);
            var choices = new ProwChoices();
            choices.Set("S-0031/1", false);
            choices.Set("S-0031/2", true);
            ProwPlan.Options o = settings.Options(choices);
            Assert.True(o.Sketch && !o.Snapshots && !o.Titles && o.Marks && !o.TitleBlock);
            Assert.Contains("S-0031/1", o.Out);
            Assert.Contains("S-0031/2", o.In);
            Assert.Equal("3 views", ProwStatus.Count(3, "view"));
            Assert.Equal("1 view", ProwStatus.Count(1, "view"));
        }
    }
}
