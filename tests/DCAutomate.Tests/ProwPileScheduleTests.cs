using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;
using Block = DCAutomate.Tests.ScheduleReading.Block;
using Line = DCAutomate.Tests.ScheduleReading.Line;
using P = DCAutomate.Lib.Prow.P;
using Piece = DCAutomate.Tests.ScheduleReading.Piece;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The schedule of pile reactions on S-0040: the engineer's own two
    /// tables, their keys and their notes, where a pasted table of three empty
    /// rows kept the place. tools/prow/read_schedule.py reads its PDF into
    /// tools/prow/pile_reactions.json, tools/prow/schedule.py sets that out
    /// on the sheet - its two pages side by side, in the letters of the
    /// schedule of bearings (ProwScheduleTests), its notes line for line as
    /// the PDF sets them. Held the same three ways:
    /// the figures of both tables to the PDF, typed in below; the data to
    /// the reading of the PDF, rule for rule and cell for cell; and what the
    /// tools make of it. And held to its neighbours: the pile head detail,
    /// which made room, and the pasted table drawn again, which made way.
    /// </summary>
    public class ProwPileScheduleTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        /// <summary>What read_schedule.py read from the PDF: sizes in points, from the table's top left corner, y down, page under page.</summary>
        private static readonly Lazy<ScheduleReading> Reading = new Lazy<ScheduleReading>(() => ScheduleReading.Load("pile_reactions.json"));

        /// <summary>The schedule whose letters this one has.</summary>
        private static readonly Lazy<ScheduleReading> Bearings = new Lazy<ScheduleReading>(() => ScheduleReading.Load("bearing_schedule.json"));

        private const string Place = "S-0040/62", View = "S-0040-V4", Detail = "S-0040-V3";
        private const string Stood = "Kept the place of the schedule of pile reactions, which stands here now";
        private const string Gone = "Drawn again from the pasted table until the schedule of pile reactions came, which stands here now";
        private const string File = "Bedhampton_PRoW_Piling_Schedule_DRAFT_ForDrawingP01.pdf";

        /// <summary>Its room on the sheet: from the sheet's frame to the pile head detail, under the plan.</summary>
        private static readonly Prow.Box Room = new Prow.Box(23, 23, 312, 180);

        /// <summary>What the two pages stand apart, in points of the PDF.</summary>
        private const double Gap = 10.0;

        /// <summary>How many pieces the pasted table was drawn again in, before the schedule came.</summary>
        private const int Before = 10;

        private static Prow.SheetDef Sheet() { return Data.Value.Sheet("S-0040"); }

        private static Prow.Element El(string id) { return Sheet().Elements.Single(e => e.Id == id); }

        private static ProwBoard.Item Item(string id)
        {
            ProwBoard.Item it = Board.Value.Sheet("S-0040").ItemOf(int.Parse(id.Substring(id.IndexOf('/') + 1)));
            Assert.True(it != null, id);
            return it;
        }

        /// <summary>Everything made of the markup that kept the place, in the order it was made.</summary>
        private static readonly Lazy<List<Prow.Element>> Made = new Lazy<List<Prow.Element>>(() =>
        {
            string name = El(Place).Markup + ".";
            return Sheet().Elements.Where(e => e.Markup != null && e.Markup.StartsWith(name, StringComparison.Ordinal))
                          .OrderBy(e => int.Parse(e.Markup.Substring(name.Length))).ToList();
        });

        /// <summary>The pasted table drawn again: ten pieces, left out since the schedule came.</summary>
        private static List<Prow.Element> Old() { return Made.Value.Take(Before).ToList(); }

        /// <summary>The schedule's pieces in the order they are set out: its rules, cell by cell as the table reads, then the key to the axes.</summary>
        internal static List<Prow.Element> Pieces() { return Made.Value.Skip(Before).ToList(); }

        private static Prow.Element Rules() { return Pieces()[0]; }

        private static List<Prow.Element> Cells() { return Pieces().Skip(1).Take(Reading.Value.Blocks.Count).ToList(); }

        /// <summary>The key to the axes: the arrows, then their eight words.</summary>
        private static List<Prow.Element> Key() { return Pieces().Skip(1 + Reading.Value.Blocks.Count).ToList(); }

        private static List<Block> Blocks { get { return Reading.Value.Blocks; } }

        private static double Wide { get { return Reading.Value.Wide; } }

        // ---------------------------------------------------------------- where a point of the table is

        /// <summary>
        /// Millimetres on the sheet for a point of the PDF. The letters of most
        /// cells are as high as those of the schedule of bearings, which is as
        /// tall as the box AK kept for it.
        /// </summary>
        private static double Mm
        {
            get
            {
                Prow.Box kept = Prow.Box.Around(Data.Value.Sheet("S-0011").Elements.Single(e => e.Id == "S-0011/99").Lines.SelectMany(l => l.Points));
                return kept.Height / Bearings.Value.Tall * Bearings.Value.MainSize / Reading.Value.MainSize;
            }
        }

        /// <summary>What stands beside each other: each page's own part of the table, from and to, down the table.</summary>
        private static List<double[]> Parts()
        {
            List<double> starts = Reading.Value.Pages;
            return starts.Select((s, i) => new[] { s, i + 1 < starts.Count ? starts[i + 1] : Reading.Value.Tall }).ToList();
        }

        /// <summary>The part a height of the table is in; a height two parts share is the lower part's.</summary>
        private static int Part(double y)
        {
            List<double[]> parts = Parts();
            int k = 0;
            for (int i = 1; i < parts.Count; i++) if (y >= parts[i][0] - 0.01) k = i;
            return k;
        }

        private static double Across { get { return Parts().Count * Wide + (Parts().Count - 1) * Gap; } }

        /// <summary>Where a point of the table is on the sheet: the pages stand side by side in the middle of the room, their tops level.</summary>
        private static P At(double x, double y, int k)
        {
            double left = (Room.X0 + Room.X1) / 2 - Across * Mm / 2, top = (Room.Y0 + Room.Y1) / 2 + Parts().Max(p => p[1] - p[0]) * Mm / 2;
            return new P(left + (x + k * (Wide + Gap)) * Mm, top - (y - Parts()[k][0]) * Mm);
        }

        private static P At(double x, double y) { return At(x, y, Part(y)); }

        private static void Near(P want, P got, string what)
        {
            // the data is written to a thousandth of a millimetre
            Assert.True(Math.Abs(want.X - got.X) < 0.0011 && Math.Abs(want.Y - got.Y) < 0.0011,
                        what + ": " + got.X.ToString("0.###") + ", " + got.Y.ToString("0.###") + " for " + want.X.ToString("0.###") + ", " + want.Y.ToString("0.###"));
        }

        private static void Near(double want, double got, string what)
        {
            Assert.True(Math.Abs(want - got) < 0.0011, what + ": " + got.ToString("0.####") + " for " + want.ToString("0.####"));
        }

        /// <summary>
        /// The height of a text style's capitals for letters of a size on the
        /// PDF. A style is named by its letters' size to a hundredth of a
        /// millimetre, and the two schedules share the ones of a name: the
        /// heading here is in the style the heading of the schedule of
        /// bearings made, whose letters are a thousandth smaller.
        /// </summary>
        private static void Capitals(double sizePt, Prow.TextStyle style, string what)
        {
            double want = 0.716 * sizePt * Mm;
            Assert.True(Math.Abs(want - style.CapHeightMm) < 0.716 * 0.005 + 0.0006, what + ": " + style.CapHeightMm.ToString("0.####") + " for " + want.ToString("0.####"));
        }

        // ---------------------------------------------------------------- its place

        [Fact]
        public void The_schedule_stands_where_the_pasted_table_of_pile_loads_was()
        {
            // the pasted table made way
            Prow.Element pasted = El(Place);
            Assert.True(pasted.Excluded && pasted.Replaced && pasted.ViewId == View && pasted.Category == "image");
            ProwBoard.Item was = Item(Place);
            Assert.True(was.Excluded == Stood || was.Superseded == Stood, was.Excluded + " / " + was.Superseded);

            // the view is the one the pasted table had, under the name it had: a view built then is the same view now
            Prow.ViewDef v = Sheet().View(View);
            Assert.Equal("PILE LOADS", v.Title);
            Assert.Equal("schedule", v.Kind);
            Assert.False(v.OfModel);
            Assert.Equal(20.0, v.Scale);
            Assert.Empty(v.TitleElements);

            List<Prow.Element> pieces = Pieces();
            Assert.Equal(230, pieces.Count);
            Assert.All(pieces, e => Assert.True(e.ViewId == View && !e.Excluded && !e.ViewTitle && e.Mark == null && ProwPlan.Wanted(e, new ProwPlan.Options()), e.Id));
            // numbered on from the ten pieces of the pasted table, on the sheet and in the markup's own name
            Assert.Equal(Enumerable.Range(149, 230).Select(i => "S-0040/" + i), pieces.Select(e => e.Id));
            Assert.Equal(Enumerable.Range(Before + 1, 230).Select(i => pasted.Markup + "." + i), pieces.Select(e => e.Markup));
            Assert.Equal(1 + 220 + 9, pieces.Count);
            Assert.Equal(220, Cells().Count);
            Assert.Equal(9, Key().Count);

            // in the letters of the schedule of bearings: the cells of both are written in the same text style
            Assert.Equal(9.12, Reading.Value.MainSize);
            Assert.Equal(7.44, Bearings.Value.MainSize);
            Func<Prow.Element, string> letters = e => e.Notes[0].Type;
            string usual = Cells().GroupBy(letters).OrderByDescending(g => g.Count()).First().Key;
            Assert.Equal(usual, ProwScheduleTestsLetters());
            Near(0.716 * 7.44 * Mm * 9.12 / 7.44, Data.Value.Styles.Texts[usual].CapHeightMm, "the height of its capitals");
            Assert.Equal(1.799, Data.Value.Styles.Texts[usual].CapHeightMm);
            // nearly a fifth smaller than on the PDF's A4 pages
            Assert.InRange(Mm * 72 / 25.4, 0.78, 0.785);

            // its two pages side by side, ten points apart, tops level, in the middle of the room
            Assert.Equal(new[] { 0.0, 564.0 }, Reading.Value.Pages);
            Prow.Box rules = Prow.Box.Around(Rules().Points()), all = Prow.Box.Around(pieces.SelectMany(e => e.Points()));
            Near((Room.X0 + Room.X1) / 2, (rules.X0 + rules.X1) / 2, "the middle of the two pages");
            Near((Room.Y0 + Room.Y1) / 2, (rules.Y0 + rules.Y1) / 2, "the middle of the taller page");
            Near((2 * Wide + Gap) * Mm, rules.Width, "the width of the two pages");
            Near(564.0 * Mm, rules.Height, "the height of the first page");
            Assert.InRange(rules.Width, 288.4, 288.5);
            Assert.InRange(rules.Height, 155.3, 155.4);
            Assert.True(rules.X0 >= Room.X0 && rules.X1 <= Room.X1 && rules.Y0 >= Room.Y0 && rules.Y1 <= Room.Y1, "it fits its room");
            Near(At(0, 0), new P(rules.X0, rules.Y1), "the first page's top left corner");
            Near(At(Wide, Reading.Value.Tall, 1), new P(rules.X1, At(0, Reading.Value.Tall, 1).Y), "the second page's right edge");
            Near(At(Wide, 0).X + Gap * Mm, At(0, 564.0).X, "the second page starts ten points right of the first");
            Near(At(0, 0).Y, At(0, 564.0).Y, "the pages' tops are level");
            // the second page is the shorter one, by a hair
            Assert.InRange(At(0, Reading.Value.Tall).Y - rules.Y0, 0.16, 0.17);
            // no word stands outside the rules
            Assert.True(all.X0 >= rules.X0 - 0.01 && all.X1 <= rules.X1 + 0.01 && all.Y0 >= rules.Y0 - 0.01 && all.Y1 <= rules.Y1 + 0.01);

            // within its view, which reaches from the sheet's frame to the pile head detail and up to the plan
            Assert.True(v.Rect.X0 == 21 && v.Rect.Y0 == 22 && v.Rect.X1 == 314 && v.Rect.Y1 == 182);
            Assert.True(all.X0 > v.Rect.X0 && all.X1 < v.Rect.X1 && all.Y0 > v.Rect.Y0 && all.Y1 < v.Rect.Y1);
            Assert.True(Sheet().View("S-0040-V1").Rect.Y0 >= v.Rect.Y1, "the plan is above it");
            Assert.True(Sheet().View(Detail).Rect.X0 >= v.Rect.X1, "the pile head detail is right of it");
        }

        /// <summary>The text style most cells of the schedule of bearings are written in.</summary>
        private static string ProwScheduleTestsLetters()
        {
            Prow.SheetDef s = Data.Value.Sheet("S-0011");
            string name = s.Elements.Single(e => e.Id == "S-0011/99").Markup + ".";
            return s.Elements.Where(e => e.Markup != null && e.Markup.StartsWith(name, StringComparison.Ordinal) && e.Notes.Count == 1)
                    .GroupBy(e => e.Notes[0].Type).OrderByDescending(g => g.Count()).First().Key;
        }

        [Fact]
        public void A_view_built_for_the_pasted_table_shows_the_schedule_in_its_place()
        {
            // 0,0 of a drafting view is the view's origin on paper. The pasted table's view began at 30, 90; the view is far
            // larger now, and keeps that origin, so that what is drawn into a view built and placed before lands where it belongs
            Prow.ViewDef v = Sheet().View(View);
            Assert.Equal(new P(30, 90), v.Origin);
            Assert.Equal(v.Origin, v.DraftingOrigin);
            Assert.True(v.Rect.Contains(v.Origin) && v.Origin.X > v.Rect.X0 && v.Origin.Y > v.Rect.Y0);
            Prow.Box old = Prow.Box.Around(Old().SelectMany(e => e.Points()));
            Assert.True(old.X0 > v.Origin.X && old.Y0 > v.Origin.Y, "the pasted table stood right of and above the origin");
            // so the schedule reaches left of and below 0,0 in its view
            Prow.Box rules = Prow.Box.Around(Rules().Points());
            P foot = Prow.ToDrafting(new P(rules.X0, rules.Y0), v), head = Prow.ToDrafting(new P(rules.X1, rules.Y1), v);
            Assert.True(foot.X < 0 && foot.Y < 0 && head.X > 0 && head.Y > 0);
            Near((rules.X0 - 30) * 20 / 304.8, foot.X, "the schedule's left edge in the view, feet");
            Near((rules.Y1 - 90) * 20 / 304.8, head.Y, "the schedule's top in the view, feet");
            // every other view of the sheet begins at its bottom-left corner, as views do
            foreach (Prow.ViewDef o in Sheet().Views.Where(o => o.Id != View))
                Assert.True(o.Origin.X == o.Rect.X0 && o.Origin.Y == o.Rect.Y0, o.Id);
        }

        [Fact]
        public void The_pasted_table_drawn_again_is_left_out_and_keeps_its_numbers()
        {
            // a markup's number is what a model knows a drawn element by: the ten pieces a build drew before the schedule came
            // are still S-0040/139 to 148, left out, and the schedule's pieces have numbers no model has seen
            List<Prow.Element> old = Old();
            Assert.Equal(Enumerable.Range(139, 10).Select(i => "S-0040/" + i), old.Select(e => e.Id));
            Assert.Equal(Enumerable.Range(1, 10).Select(i => El(Place).Markup + "." + i), old.Select(e => e.Markup));
            var every = new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true, Drafting = true };
            Assert.All(old, e => Assert.True(e.Excluded && e.Replaced && e.ViewId == View && !ProwPlan.Wanted(e, every), e.Id));
            Assert.Equal("Polyline", old[0].Kind);
            Assert.Equal(new[] { "Pile loads", "ACTION NATURE", "FX (kN)", "FY (kN)", "FZ (kN)", "MX (kN)", "MY (kN)", "MZ (kN)", "PERMANENT", "VARIABLE" },
                         old.Select(e => e.Comment));
            foreach (Prow.Element e in old)
            {
                ProwBoard.Item it = Item(e.Id);
                Assert.True(it.Redrawn && it.Author == "redrawn" && it.Superseded == Gone && it.ViewId == View, e.Id);
                Assert.False(ProwBoard.Included(it, new ProwChoices()), e.Id);
            }
            // nothing on the sheet has a number twice, and none is missing
            Assert.Equal(Enumerable.Range(0, Sheet().Elements.Count).Select(i => "S-0040/" + i), Sheet().Elements.Select(e => e.Id));
            Assert.Equal(379, Sheet().Elements.Count);
            // and no two markups of the set share a name
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                Assert.Equal(s.Elements.Count, s.Elements.Select(e => e.Markup).Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void A_model_the_pasted_table_was_built_in_is_told_to_draw_the_view_again()
        {
            var scan = new ProwScan { HasModel = true, Model = "Bridge.rvt" };
            scan.Sheets["S-0040"] = new ProwSheetFact { Number = "HTR-GHD-PR-BD-DR-S-0040", Name = Sheet().Title };
            scan.Homes[View] = new ProwHome { Name = "S-0040 - PILE LOADS", Kind = "drafting", OnSheet = true };

            // the view as v1.14 built it: the ten pieces of the pasted table
            scan.Drawn[View] = new HashSet<string>(Old().Select(e => e.Id), StringComparer.Ordinal);
            ProwViewStatus row = ProwStatus.Of(Data.Value, scan).Row(View);
            Assert.True(row.Ready);
            Assert.Equal(ProwStep.NeedsDrawing, row.Step);
            Assert.Equal(new[] { 230, 0, 230, 10 }, new[] { row.Total, row.Done, row.Left, row.Stale });
            Assert.Contains("10 markups that are left out now are still drawn: 'Draw again' takes them away", row.Notes);
            Assert.NotNull(row.Action("again"));
            Assert.True(row.Action("again").Job.Again);
            Assert.Null(row.Action("place"));                                         // it is on its sheet, and stays where it is

            // "Build what's missing" draws the schedule beside the old table, which is still there
            foreach (Prow.Element e in Pieces()) scan.Drawn[View].Add(e.Id);
            row = ProwStatus.Of(Data.Value, scan).Row(View);
            Assert.Equal(ProwStep.Done, row.Step);
            Assert.Equal(new[] { 230, 230, 0, 10 }, new[] { row.Total, row.Done, row.Left, row.Stale });
            Assert.Contains("10 markups that are left out now are still drawn: 'Draw again' takes them away", row.Notes);
            Assert.NotNull(row.Action("again"));

            // "Draw again" leaves the schedule alone
            scan.Drawn[View] = new HashSet<string>(Pieces().Select(e => e.Id), StringComparer.Ordinal);
            row = ProwStatus.Of(Data.Value, scan).Row(View);
            Assert.Equal(new[] { 230, 230, 0, 0 }, new[] { row.Total, row.Done, row.Left, row.Stale });
            Assert.DoesNotContain(row.Notes, n => n.Contains("still drawn"));
            Assert.StartsWith("All 230 drawn", row.Say);
        }

        [Fact]
        public void The_pile_head_detail_stands_sixty_millimetres_further_right()
        {
            // the pasted table was 204 mm wide and the schedule is 288: the detail beside it made room
            Prow.ViewDef v = Sheet().View(Detail);
            Assert.Equal("PILE HEAD DETAIL", v.Title);
            Assert.True(v.Rect.X0 == 255 + 60 && v.Rect.Y0 == 22 && v.Rect.X1 == 447 + 60 && v.Rect.Y1 == 170);
            Assert.Equal(new P(315, 22), v.Origin);                                   // with its view: what is drawn in the view is where it was
            List<Prow.Element> drawn = Enumerable.Range(81, 30).Select(i => El("S-0040/" + i)).ToList();
            Assert.All(drawn, e => Assert.True(e.ViewId == Detail && !e.Excluded, e.Id));
            Assert.Equal(drawn.Select(e => e.Id), Sheet().Elements.Where(e => e.ViewId == Detail && !e.Excluded).Select(e => e.Id));
            Prow.Box box = Prow.Box.Around(drawn.SelectMany(e => e.Points()));
            Assert.True(box.X0 >= v.Rect.X0 && box.X1 <= v.Rect.X1 && box.Y0 >= v.Rect.Y0 && box.Y1 <= v.Rect.Y1);
            // the pile cap is 1100 wide at 1:10, about the centre line: 337.5 on the pasted picture, 397.5 now
            Prow.Box cap = Prow.Box.Around(drawn.First(e => e.Comment == "Pile cap").Points());
            Assert.Equal(new[] { 342.5, 452.5 }, new[] { cap.X0, cap.X1 });
            Assert.Equal(337.5 + 60, (cap.X0 + cap.X1) / 2);
            Assert.Equal("S-0040/110", Assert.Single(v.TitleElements));
            Prow.Box title = Prow.Box.Around(El("S-0040/110").Points());
            Assert.Equal(397.5, (title.X0 + title.X1) / 2, 2);

            // clear of the schedule: its callouts on the left are the nearest thing to it on the sheet
            Prow.Box sched = Prow.Box.Around(Pieces().SelectMany(e => e.Points()));
            var mine = new HashSet<string>(Pieces().Select(e => e.Id), StringComparer.Ordinal);
            var o = new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true, Drafting = true, Marks = true, TitleBlock = true };
            var near = Sheet().Elements.Where(e => !mine.Contains(e.Id) && ProwPlan.Wanted(e, o) && e.Points().Any())
                              .Select(e => new { e.Id, e.ViewId, Away = e.Points().Min(p => sched.Distance(p)) }).OrderBy(x => x.Away).ToList();
            Assert.Equal(Detail, near[0].ViewId);
            Assert.InRange(near[0].Away, 5.2, 5.3);
            Assert.All(near.Where(x => x.ViewId != Detail), x => Assert.True(x.Away > 20, x.Id + " " + x.Away.ToString("0.#")));
            Assert.True(box.X0 - sched.X1 > 5, "the detail is right of the schedule");

            // the pasted picture of the detail is where the PDF has it, and is no more drawn than before
            Prow.Element picture = El("S-0040/61");
            Assert.True(picture.Excluded && picture.ViewId == Detail && !ProwPlan.Wanted(picture, o));
        }

        // ---------------------------------------------------------------- held to the reading of the PDF

        [Fact]
        public void Its_rules_are_the_pdf_s_rule_for_rule()
        {
            List<JArr> rules = Reading.Value.Json.GetArr("rules").Cast<JArr>().ToList();
            JArr edges = (JArr)Reading.Value.Json.GetArr("edges")[0];
            Prow.Element e = Rules();
            Assert.Equal("Schedule of pile reactions: the rules of the table", e.Comment);
            Assert.Equal(79, rules.Count);
            Assert.Equal(45, rules.Count(r => (string)r[0] == "h"));
            Assert.Equal(34, rules.Count(r => (string)r[0] == "v"));
            Assert.Empty(e.Texts);

            // where the two pages met in the one table, the rule between them is the foot of the first and the top of the
            // second, each as thick as the PDF has it at the edge of its page; a rule down both pages is one on each
            List<double[]> parts = Parts();
            var want = new List<Tuple<P, P, double>>();
            int twice = 0, cut = 0;
            foreach (JArr r in rules)
            {
                double a = Prow.D(r[1]), b = Prow.D(r[2]), where = Prow.D(r[3]), thick = Prow.D(r[4]);
                if ((string)r[0] == "h")
                {
                    int k = Part(where);
                    if (k > 0 && Math.Abs(where - parts[k][0]) <= 0.01)
                    {
                        twice++;
                        want.Add(Tuple.Create(At(a, where, k - 1), At(b, where, k - 1), Prow.D(edges[0])));
                        thick = Prow.D(edges[1]);
                    }
                    want.Add(Tuple.Create(At(a, where, k), At(b, where, k), thick));
                    continue;
                }
                int pieces = 0;
                for (int k = 0; k < parts.Count; k++)
                {
                    double lo = Math.Max(a, parts[k][0]), hi = Math.Min(b, parts[k][1]);
                    if (hi - lo <= 0.01) continue;
                    pieces++;
                    want.Add(Tuple.Create(At(where, lo, k), At(where, hi, k), thick));
                }
                Assert.InRange(pieces, 1, 2);
                if (pieces == 2) cut++;
            }
            Assert.Equal(1, twice);
            Assert.Equal(2, cut);                                                     // the two sides of the box the notes stand in
            Assert.Equal(79 + 1 + 2, want.Count);
            Assert.Equal(want.Count, e.Lines.Count);

            Prow.Styles styles = Data.Value.Styles;
            int heavy = 0;
            for (int i = 0; i < want.Count; i++)
            {
                Prow.Polyline l = e.Lines[i];
                Assert.True(l.Points.Count == 2 && !l.Closed, "rule " + i);
                Near(want[i].Item1, l.Points[0], "rule " + i);
                Near(want[i].Item2, l.Points[1], "rule " + i);
                // the heavy rules of the PDF (1.44 pt) are wide lines, the others (0.72 pt, and the 0.96 pt along the top) thin ones
                Assert.Equal(want[i].Item3 > 1.1 ? ProwPlan.LineKind.Wide : ProwPlan.LineKind.Thin, ProwPlan.KindOf(styles.Lines[l.Style]));
                if (want[i].Item3 > 1.1) heavy++;
                // every rule is level or upright, and lies on one page
                Assert.True(Math.Abs(l.Points[0].X - l.Points[1].X) < 0.0011 || Math.Abs(l.Points[0].Y - l.Points[1].Y) < 0.0011, "rule " + i);
            }
            Assert.Equal(18, heavy);
            double between = (At(Wide, 0).X + At(0, 564.0).X) / 2;
            Assert.All(e.Lines, l => Assert.True(l.Points.All(p => p.X < between) || l.Points.All(p => p.X > between)));
            Assert.Equal(new[] { 1.44, 1.44 }, edges.Select(Prow.D));

            ProwPlan.ElementPlan plan = ProwPlan.Build(e, styles);
            Assert.Equal(82, plan.Count);
            Assert.Equal(82, plan.Curves.Count);
            Assert.Equal(18, plan.Curves.Count(c => c.Kind == ProwPlan.LineKind.Wide));
            Assert.Equal(64, plan.Curves.Count(c => c.Kind == ProwPlan.LineKind.Thin));
        }

        [Fact]
        public void Every_cell_holds_the_words_the_pdf_has_there()
        {
            List<Block> blocks = Blocks;
            List<Prow.Element> cells = Cells();
            Assert.Equal(220, blocks.Count);
            Assert.Equal(220, cells.Count);
            Prow.Styles styles = Data.Value.Styles;
            int low = 0, high = 0, free = 0, lines = 0, inPieces = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                Block b = blocks[i];
                Prow.Element e = cells[i];
                string id = e.Id + " (" + b.Words + ")";
                int k = Part((b.Y0 + b.Y1) / 2);
                double middle = At((b.X0 + b.X1) / 2, 0, k).X;
                Assert.Equal("Text", e.Kind);
                Assert.Equal(b.Words, e.Comment);
                Assert.True(e.Lines.Count == 0 && e.Regions.Count == 0 && e.Leaders.Count == 0 && e.Fills.Count == 0, id);

                // its words piece by piece, where the PDF has them: what the window, the DXF files and the list of texts show
                List<Piece> pieces = b.Lines.SelectMany(l => l.Pieces).ToList();
                Assert.Equal(pieces.Select(p => p.Text), e.Texts.Select(t => t.Text));
                int n = 0;
                foreach (Line l in b.Lines)
                {
                    double start = l.Pieces[0].X, end = l.Pieces[l.Pieces.Count - 1].X + l.Pieces[l.Pieces.Count - 1].W;
                    if (l.Pieces.Count > 1) inPieces++;
                    foreach (Piece p in l.Pieces)
                    {
                        Prow.TextLine t = e.Texts[n++];
                        Prow.TextStyle ts = styles.Texts[t.Type];
                        Near(p.W * Mm, t.WidthMm, id);
                        Capitals(p.Size, ts, id);
                        Assert.Equal(p.Bold, ts.Bold);
                        Assert.Equal(0.0, t.RotationDeg);
                        Assert.Equal(b.Centred, t.Centred);
                        // a centred line stands on the middle of its cell - as a whole, where a letter set low makes pieces of
                        // it - another where the PDF starts it
                        P where = At(p.X, p.Base, k);
                        double x = !b.Centred ? where.X : l.Pieces.Count == 1 ? middle - p.W * Mm / 2 : middle + (p.X - (start + end) / 2) * Mm;
                        Near(new P(x, where.Y), t.Baseline, id);
                        Near(new P(x, where.Y + ts.CapHeightMm), t.CapTopLeft, id);
                        // the small letters are small pieces set lower than their line; this schedule sets none higher
                        if (p.Script == null) Assert.True(p.Base == l.Base && p.Size == b.Size, id);
                        else Assert.True(p.Script == "sub" && p.Size < 0.8 * b.Size && p.Base > l.Base, id);
                    }
                    if (b.Centred)
                    {
                        Prow.TextLine first = e.Texts[n - l.Pieces.Count], last = e.Texts[n - 1];
                        Assert.True(Math.Abs((first.Baseline.X + last.Baseline.X + last.WidthMm) / 2 - middle) < 0.002, id);
                    }
                }

                // and the one note Revit makes of it
                Prow.Note note = Assert.Single(e.Notes);
                Assert.True(note.OwnType, id);
                Assert.Equal(e.Texts[0].Type, note.Type);
                Assert.Equal(b.Centred, note.Centred);
                Prow.TextStyle main = styles.Texts[note.Type];
                P head = At(b.Lines.Min(l => l.Pieces[0].X), b.Lines[0].Base, k);
                Near(new P(b.Centred ? middle : head.X, head.Y + main.CapHeightMm), note.At, id);
                Assert.All(note.Paras, p => Assert.True(p.Kind == ProwPlan.ListKind.None && p.Level == 0 && !p.Bold && !p.Underline, id));
                bool slanted = b.Lines[0].Pieces[0].Italic;
                Assert.All(pieces, p => Assert.Equal(slanted, p.Italic));
                // text no rules hold - a table's title, the heading NOTES, a note - keeps the lines the PDF sets it in, as a cell
                // does. The notes fill the width of their page to a hair: one paragraph that wraps anew, as the footnotes of the
                // schedule of bearings are, could come out a line longer in Revit's letters and stand on the note under it
                if (b.Flow)
                {
                    free++;
                    Assert.True(!b.Centred && pieces.All(p => p.Script == null), id);
                }
                else Assert.False(slanted, id);
                Assert.True(note.WidthMm == 0 && note.RoomMm == 0, id);
                Assert.Equal(b.Lines.Select(l => l.Words), note.Paras.Select(p => p.Text));
                for (int j = 0; j < b.Lines.Count; j++)
                {
                    lines++;
                    var want = new List<string>();
                    int at = 0;
                    foreach (Piece p in b.Lines[j].Pieces)
                    {
                        if (p.Script != null) want.Add(at + "+" + p.Text.Length + (p.Script == "sup" ? " high" : " low"));
                        at += p.Text.Length;
                    }
                    ProwPlan.Para para = note.Paras[j];
                    Assert.Equal(slanted, para.Italic);
                    Assert.Equal(want, (para.Scripts ?? new List<ProwPlan.Script>()).Select(x => x.Start + "+" + x.Length + (x.High ? " high" : " low")));
                    Assert.Equal(want.Count == 0, para.Scripts == null);
                    low += want.Count(w => w.EndsWith(" low", StringComparison.Ordinal));
                    high += want.Count(w => w.EndsWith(" high", StringComparison.Ordinal));
                }
            }
            Assert.Equal(30, low);
            Assert.Equal(0, high);
            Assert.Equal(15, free);
            Assert.Equal(221 + 27, lines);               // 27 of them in the two titles, the heading NOTES and the twelve notes
            // the notes' lines end short of their page's right rule, the longest by little more than a millimetre - and that
            // one is wider than a note may be that keeps a millimetre and a half clear of the rule
            List<Line> slant = blocks.Where(b => b.Flow && b.Lines[0].Pieces[0].Italic).SelectMany(b => b.Lines).ToList();
            Assert.Equal(24, slant.Count);
            Func<Line, double> reach = l => l.Pieces[l.Pieces.Count - 1].X + l.Pieces[l.Pieces.Count - 1].W;
            Assert.InRange((Wide - slant.Max(reach)) * Mm, 1.1, 1.2);
            Assert.True(slant.Max(l => reach(l) - l.Pieces[0].X) * Mm > (Wide - slant.Min(l => l.Pieces[0].X)) * Mm - 1.5);
            Assert.Equal(27, inPieces);
            Assert.Equal(173, blocks.Count(b => b.Centred));
            // every line of every cell stands on its own page
            Assert.All(blocks, b => Assert.Equal(Part(b.Y0 + 0.5), Part(b.Y1 - 0.5)));
        }

        [Fact]
        public void The_reading_says_what_it_changed_and_what_it_left_out()
        {
            JObj read = Reading.Value.Json;
            Assert.Equal(File, read.GetStr("file"));
            Assert.Equal(new[] { 518.52, 1127.4 }, read.GetArr("size_pt").Select(Prow.D));

            // the second page repeats the head of the first: the reading has it once, and says so
            Assert.Equal(new[] { "Page 2 follows page 1 without its repeated head (9 lines of text)." }, read.GetArr("changes").Cast<string>());
            Assert.Single(Blocks, b => b.Words == "CHARACTERISTIC PILE REACTIONS (SLS)");
            Assert.Single(Blocks, b => b.Words == "Sheet 3 of 3");
            // nothing of the table was touched: every line stands in its cell, above the rule under it
            Assert.All(Blocks, b => Assert.True(b.Lines.Last().Base <= b.Y1 - 0.9 && b.Lines[0].Base - 0.716 * b.Size >= b.Y0, b.Words));

            List<string> left = read.GetArr("left_out").Cast<string>().ToList();
            Assert.Equal(3, left.Count);
            Assert.Equal("outside the table: Bedhampton_PRoW_Piling_Schedule_DRAFT.xlsx Sch_Char Page 1 of 2", left[0]);
            Assert.StartsWith("a picture (the logo)", left[1]);
            Assert.Equal("a picture on page 2, 194.2 x 84 pt: listed in \"pictures\"", left[2]);

            // that picture is the key to the axes: on the second page, under its heading and above the notes
            JArr picture = (JArr)Assert.Single(read.GetArr("pictures"));
            double x0 = Prow.D(picture[0]), y0 = Prow.D(picture[1]), x1 = Prow.D(picture[2]), y1 = Prow.D(picture[3]);
            Assert.Equal(1, Part(y0));
            Block heading = Blocks.Single(b => b.Words == "KEY - GLOBAL AXES USED FOR FX, FY, FZ, MX, MY"), notes = Blocks.Single(b => b.Words == "NOTES");
            Assert.True(heading.Y0 < y0 && heading.Lines[0].Base < y0 && y1 < heading.Y1 && x0 > 0 && x1 < Wide, "it stands in the heading's cell, under the heading");
            Assert.Equal(heading.Y1, notes.Y0);
            Assert.True(heading.Centred && heading.X0 == 0 && heading.X1 == Wide && heading.Y0 == Reading.Value.Pages[1]);
            Assert.Equal(Wide / 2, (x0 + x1) / 2, 0);                                // in the middle of its page
        }

        // ---------------------------------------------------------------- held to the PDF

        /// <summary>
        /// Table 1 of the PDF, characteristic reactions by action: nature,
        /// action, FX, FY, FZ (kN), MX, MY (kNm). Read off it by eye and by a
        /// second reader (poppler's words by their place on the page), like
        /// the two lists under it.
        /// </summary>
        private static readonly string[] ByAction =
        {
            "PERMANENT|MIN Gk|0.0|0.0|168.0|0.0|4.0", "PERMANENT|MAX Gk|0.0|0.0|168.0|0.0|4.0",
            "PERMANENT|MIN Gk,earth|27.0|0.0|0.0|0.0|9.1", "PERMANENT|MAX Gk,earth|27.0|0.0|0.0|0.0|9.1",
            "VARIABLE|MIN Qk,gw|54.0|0.0|0.0|0.0|18.2", "VARIABLE|MAX Qk,gw|54.0|0.0|0.0|0.0|18.2",
            "VARIABLE|MIN Qk,sur|27.0|0.0|0.0|0.0|18.1", "VARIABLE|MAX Qk,sur|27.0|0.0|0.0|0.0|18.1",
            "VARIABLE|MIN Qk,v|0.0|0.0|145.0|0.0|21.7", "VARIABLE|MAX Qk,v|0.0|0.0|145.0|0.0|21.8",
            "VARIABLE|MIN Qk,h|-173.1|-45.0|-10.2|0.0|-85.0", "VARIABLE|MAX Qk,h|173.1|45.0|10.2|0.0|85.0",
        };

        /// <summary>The key to the actions: nature, symbol, what it stands for.</summary>
        private static readonly string[] Actions =
        {
            "PERMANENT|Gk|= permanent characteristic: self-weight and permanent bearing load",
            "PERMANENT|Gk,earth|= permanent characteristic: ground (earth) pressure",
            "VARIABLE|Qk,gw|= variable characteristic: groundwater pressure",
            "VARIABLE|Qk,sur|= variable characteristic: surcharge pressure",
            "VARIABLE|Qk,v|= variable characteristic: vertical bridge load through bearings",
            "VARIABLE|Qk,h|= variable characteristic: horizontal bridge load through bearings",
        };

        /// <summary>Table 2 of the PDF, maximum characteristic pile reactions: case, part, FX, FY, FZ (kN), MX, MY (kNm), FH (kN), M (kNm).</summary>
        private static readonly string[] Maximum =
        {
            "FZ MAX|PERMANENT (Gk)|27.0|0.0|168.0|0.0|13.1|27.0|13.1",
            "FZ MAX|VARIABLE (Qk)|-92.1|-45.0|155.2|0.0|-26.9|102.5|26.9",
            "FZ MAX|TOTAL (Gk + Qk)|-65.1|-45.0|323.2|0.0|-13.8|79.1|13.8",
            "FH MAX|PERMANENT (Gk)|27.0|0.0|168.0|0.0|13.1|27.0|13.1",
            "FH MAX|VARIABLE (Qk)|254.1|45.0|134.8|0.0|143.1|258.1|143.1",
            "FH MAX|TOTAL (Gk + Qk)|281.1|45.0|302.8|0.0|156.2|284.7|156.2",
            "M MAX|PERMANENT (Gk)|27.0|0.0|168.0|0.0|13.1|27.0|13.1",
            "M MAX|VARIABLE (Qk)|251.0|35.8|145.0|0.0|143.1|253.5|143.1",
            "M MAX|TOTAL (Gk + Qk)|278.0|35.8|313.0|0.0|156.2|280.3|156.2",
        };

        /// <summary>The twelve notes of the PDF, each a paragraph.</summary>
        private static readonly string[] Notes =
        {
            "FX, FY and FZ are forces (kN) and MX and MY are moments (kNm) about the global axes of the analysis model (see key): " +
                "X = longitudinal (along the bridge), Y = transverse (along the abutment beam), Z = vertical. FZ positive = compression " +
                "in the pile, negative = tension (uplift).",
            "Forces and moments are the support reactions from the analysis, i.e. the action exerted by the pile on the supported " +
                "structure; the actions on the pile head are equal and opposite.",
            "Reactions are reported at the pile cap beam centroid level (analysis support node, Z = 0); no allowance is made for the " +
                "level of the pile head.",
            "Self-weight of the piles is not included and self-weight of the supported structure is included in the reactions. " +
                "Pile self-weight is to be allowed for by the piling designer.",
            "Table 1: unfactored (characteristic) reactions for each action, as the minimum and maximum over all piles. Where an " +
                "action is made up of several load cases the cases are added at each pile; alternative cases (for example reversible " +
                "loads) are enveloped.",
            "Table 2: the SLS combination giving the maximum FZ, the maximum resultant horizontal force FH = sqrt(FX\u00b2 + FY\u00b2) and " +
                "the maximum resultant moment M = sqrt(MX\u00b2 + MY\u00b2) on any pile, split into permanent and variable parts. For each " +
                "force and moment component permanent + variable = total before rounding; the resultants FH and M are vector " +
                "magnitudes and are not additive.",
            "PERMANENT ACTIONS: Actions that act throughout the design life with negligible variation in magnitude, or whose " +
                "variation is always in one direction until a limit value is reached (BS EN 1990 cl. 1.5.3.3).",
            "VARIABLE ACTIONS: Actions whose variation in magnitude with time is neither negligible nor always in one direction " +
                "(BS EN 1990 cl. 1.5.3.4).",
            "Basis of design: the pile supports were modelled as rigid supports in the analysis: UX, UY, UZ fixed; RY (about the beam " +
                "axis) fixed; RX and RZ free. Elastic translational springs (KX = KY = 12,000 kN/m, KZ = 60,000 kN/m) gave the same " +
                "pile reactions as the rigid supports.",
            "Pile head fixity, pile stiffness and the ground response are to be confirmed by the piling designer against the actions given.",
            "PRELIMINARY - pile actions subject to confirmation of the design basis. Pile capacity (axial, shear, bending, torsion) " +
                "has not yet been verified.",
            "Pile reactions are given at the pile cap beam centroid level; the vertical offset to the pile head is not included " +
                "(see basis of design).",
        };

        /// <summary>The cell a point of the table is in, as the data has it; null for an empty one.</summary>
        private static Prow.Element CellAt(double x, double y)
        {
            List<int> hit = Enumerable.Range(0, Blocks.Count).Where(i => !Blocks[i].Flow && Blocks[i].Holds(x, y)).ToList();
            Assert.True(hit.Count <= 1, "more than one cell at " + x + ", " + y);
            return hit.Count == 0 ? null : Cells()[hit[0]];
        }

        private static string Said(Block column, Block row)
        {
            Prow.Element e = CellAt((column.X0 + column.X1) / 2, (row.Y0 + row.Y1) / 2);
            return e == null ? "" : e.Comment;
        }

        /// <summary>The cells of a table's head: the ones that start and end at the height of the first.</summary>
        private static List<Block> Head(string first)
        {
            Block b = Blocks.Single(o => o.Words == first);
            return Blocks.Where(o => !o.Flow && o.Y0 == b.Y0 && o.Y1 == b.Y1).OrderBy(o => o.X0).ToList();
        }

        /// <summary>The rows of a table: the cells under a column's head, down to a height.</summary>
        private static List<Block> Rows(Block column, double to)
        {
            return Blocks.Where(o => !o.Flow && o.X0 == column.X0 && o.X1 == column.X1 && o.Y0 >= column.Y1 - 0.01 && o.Y1 <= to + 0.01).OrderBy(o => o.Y0).ToList();
        }

        private static double Number(string figure)
        {
            return double.Parse(figure, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        [Fact]
        public void The_figures_of_both_tables_are_the_ones_on_the_pdf()
        {
            List<string> words = Cells().Select(e => e.Comment).ToList();
            Block title1 = Blocks.Single(b => b.Words == "TABLE 1 - CHARACTERISTIC REACTIONS BY ACTION (SLS, UNFACTORED)");
            Block key = Blocks.Single(b => b.Words.StartsWith("KEY TO ACTIONS", StringComparison.Ordinal));
            Block title2 = Blocks.Single(b => b.Words == "TABLE 2 - MAXIMUM CHARACTERISTIC PILE REACTIONS (SLS)");
            Assert.True(title1.Flow && title2.Flow && !key.Flow);
            Assert.True(title1.Y1 <= key.Y0 && key.Y1 <= title2.Y0 && title2.Y1 <= Reading.Value.Pages[1], "both tables are on the first page");

            // table 1: a row for the least and the most of each action, the nature written once across the two
            List<Block> head = Head("ACTION NATURE");
            Assert.Equal(new[] { "ACTION NATURE", "ACTION", "FX (kN)", "FY (kN)", "FZ (kN)", "MX (kNm)", "MY (kNm)" }, head.Select(b => b.Words));
            Assert.Equal(title1.Y1, head[0].Y0);
            Assert.Equal(0.0, head[0].X0);
            Assert.Equal(Wide, head[6].X1);
            List<Block> rows = Rows(head[1], key.Y0);
            Assert.Equal(ByAction.Length, rows.Count);
            for (int i = 0; i < rows.Count; i++)
                Assert.Equal(ByAction[i].Split('|'), head.Select(c => Said(c, rows[i])));
            Assert.Equal(6, Rows(head[0], key.Y0).Count);
            Assert.All(Rows(head[0], key.Y0), b => Assert.Equal(2, rows.Count(r => r.Y0 >= b.Y0 - 0.01 && r.Y1 <= b.Y1 + 0.01)));
            // the most of an action is no less than its least, and an action that pushes either way has the same figure both ways
            for (int i = 0; i < ByAction.Length; i += 2)
            {
                string[] least = ByAction[i].Split('|'), most = ByAction[i + 1].Split('|');
                Assert.Equal(least[0], most[0]);
                Assert.Equal(least[1].Replace("MIN ", "MAX "), most[1]);
                for (int c = 2; c < 7; c++) Assert.True(Number(most[c]) >= Number(least[c]), most[1] + " column " + c);
            }
            Assert.Equal(ByAction[10].Split('|').Skip(2).Select(f => -Number(f)), ByAction[11].Split('|').Skip(2).Select(Number));

            // the key to the actions, under table 1
            List<Block> named = Blocks.Where(b => !b.Flow && b.X0 == 0 && b.Y0 >= key.Y1 - 0.01 && b.Y1 <= title2.Y0 + 0.01).OrderBy(b => b.Y0).ToList();
            Assert.Equal(Actions.Length, named.Count);
            for (int i = 0; i < named.Count; i++)
            {
                List<Block> row = Blocks.Where(b => !b.Flow && b.Y0 == named[i].Y0 && b.Y1 == named[i].Y1).OrderBy(b => b.X0).ToList();
                Assert.Equal(Actions[i].Split('|'), row.Select(b => b.Words));
                Assert.Equal(Wide, row[2].X1);
            }
            // each action of the key has its two rows in table 1, in the same order, under the same nature
            Assert.Equal(Actions.SelectMany(a => new[] { a.Split('|')[0] + "|MIN " + a.Split('|')[1], a.Split('|')[0] + "|MAX " + a.Split('|')[1] }),
                         ByAction.Select(r => string.Join("|", r.Split('|').Take(2))));

            // table 2: three cases, each as its permanent part, its variable part and their total
            head = Head("CASE");
            Assert.Equal(new[] { "CASE", "PART", "FX (kN)", "FY (kN)", "FZ (kN)", "MX (kNm)", "MY (kNm)", "FH (kN)", "M (kNm)" }, head.Select(b => b.Words));
            Assert.Equal(title2.Y1, head[0].Y0);
            Assert.Equal(Wide, head[8].X1);
            rows = Rows(head[1], Reading.Value.Pages[1]);
            Assert.Equal(Maximum.Length, rows.Count);
            for (int i = 0; i < rows.Count; i++)
                Assert.Equal(Maximum[i].Split('|'), head.Select(c => Said(c, rows[i])));
            Assert.Equal(new[] { "FZ MAX", "FH MAX", "M MAX" }, Rows(head[0], Reading.Value.Pages[1]).Select(b => b.Words));
            Assert.Equal(rows[rows.Count - 1].Y1, Reading.Value.Pages[1]);              // the table ends the page
            for (int i = 0; i < Maximum.Length; i += 3)
            {
                double[] permanent = Maximum[i].Split('|').Skip(2).Select(Number).ToArray(), variable = Maximum[i + 1].Split('|').Skip(2).Select(Number).ToArray(),
                         total = Maximum[i + 2].Split('|').Skip(2).Select(Number).ToArray();
                // as its notes say: component for component permanent + variable = total (before rounding to a tenth)...
                for (int c = 0; c < 5; c++) Assert.True(Math.Abs(permanent[c] + variable[c] - total[c]) < 0.16, Maximum[i + 2] + " column " + c);
                // ... and FH = sqrt(FX2 + FY2), M = sqrt(MX2 + MY2), which are not additive
                foreach (double[] r in new[] { permanent, variable, total })
                {
                    Assert.True(Math.Abs(Math.Sqrt(r[0] * r[0] + r[1] * r[1]) - r[5]) < 0.13, Maximum[i] + ": FH " + r[5]);
                    Assert.True(Math.Abs(Math.Sqrt(r[3] * r[3] + r[4] * r[4]) - r[6]) < 0.13, Maximum[i] + ": M " + r[6]);
                }
            }
            // the case is the one its total is the greatest in: FZ, FH, M
            double[][] totals = Enumerable.Range(0, 3).Select(i => Maximum[3 * i + 2].Split('|').Skip(2).Select(Number).ToArray()).ToArray();
            Assert.Equal(totals.Max(t => t[2]), totals[0][2]);
            Assert.Equal(totals.Max(t => t[5]), totals[1][5]);
            Assert.Equal(totals.Max(t => t[6]), totals[2][6]);
            // the totals are in bold letters, as on the PDF; the parts are not
            Prow.Styles styles = Data.Value.Styles;
            for (int i = 0; i < rows.Count; i++)
                foreach (Block c in head.Skip(1))
                {
                    Prow.Element e = CellAt((c.X0 + c.X1) / 2, (rows[i].Y0 + rows[i].Y1) / 2);
                    Assert.All(e.Texts, t => Assert.True(styles.Texts[t.Type].Bold == (i % 3 == 2), e.Id + " " + e.Comment));
                }

            // the head of the schedule
            Assert.Equal(new[]
            {
                "CHARACTERISTIC PILE REACTIONS (SLS)", "Abutment pile cap  -  Unfactored reactions and maximum reactions",
                "Structure name or reference", "Bedhampton PRoW Foot & Cycle Bridge - Piled Abutment", "Project no.: 12547181",
                "Document / revision / date", "TBC-3   Rev P01", "Sheet 3 of 3",
            }, words.Take(8));
            // the second page: the heading of the key to the axes, the notes, the list of revisions with its one entry
            Assert.Equal("KEY TO ACTIONS   (G = permanent action, Q = variable action, subscript k = characteristic value)", key.Words);
            int notes = words.IndexOf("NOTES");
            Assert.Equal("KEY - GLOBAL AXES USED FOR FX, FY, FZ, MX, MY", words[notes - 1]);
            Assert.Equal(Notes, words.Skip(notes + 1).Take(12));
            Assert.Equal(Notes, Enumerable.Range(0, Blocks.Count).Where(i => Blocks[i].Flow && Blocks[i].Lines[0].Pieces[0].Italic).Select(i => words[i]));
            Assert.Equal(new[] { "Rev", "Date", "Originator", "Checker", "Approver", "Brief description of changes", "P01", "First issue" },
                         words.Skip(notes + 13));
            Assert.All(Blocks.Skip(notes - 1), b => Assert.Equal(1, Part((b.Y0 + b.Y1) / 2)));
            Assert.All(Blocks.Take(notes - 1), b => Assert.Equal(0, Part((b.Y0 + b.Y1) / 2)));
            // the squares of the notes are the PDF's own sign, not a letter set high
            Assert.Equal(4, words.Sum(w => w.Count(ch => ch == '\u00b2')));
        }

        // ---------------------------------------------------------------- the key to the axes

        [Fact]
        public void The_key_to_the_axes_is_drawn_again_as_three_arrows_and_their_words()
        {
            // a coloured picture on the PDF; on the drawing three black arrows from one point, as wide as the heavy rules
            List<Prow.Element> key = Key();
            Prow.Element arrows = key[0];
            Assert.Equal("Polyline", arrows.Kind);
            Assert.Equal("Key to the axes: X longitudinal, Y transverse, Z vertical", arrows.Comment);
            Assert.True(arrows.Texts.Count == 0 && arrows.Notes.Count == 0 && arrows.Regions.Count == 0);
            Prow.Styles styles = Data.Value.Styles;
            Assert.Equal(3, arrows.Lines.Count);
            Assert.All(arrows.Lines, l => Assert.True(l.Points.Count == 2 && !l.Closed && ProwPlan.KindOf(styles.Lines[l.Style]) == ProwPlan.LineKind.Wide));
            Assert.Equal(4, arrows.Fills.Count);
            Assert.All(arrows.Fills, f => Assert.True(f.Colour == "#000000" && f.Loops.Count == 1));

            // the picture's place on the second page
            JArr picture = (JArr)Reading.Value.Json.GetArr("pictures")[0];
            P a = At(Prow.D(picture[0]), Prow.D(picture[3]), 1), b = At(Prow.D(picture[2]), Prow.D(picture[1]), 1);
            var box = new Prow.Box(a.X, a.Y, b.X, b.Y);
            Assert.All(key.SelectMany(e => e.Points()), p => Assert.True(box.Contains(p), p.ToString()));

            // Z straight up, X to the right, Y between them, away into the page
            P origin = arrows.Lines[0].Points[0];
            Assert.All(arrows.Lines, l => Near(origin, l.Points[0], "the arrows start at one point"));
            P z = arrows.Lines[0].Points[1] - origin, x = arrows.Lines[1].Points[1] - origin, y = arrows.Lines[2].Points[1] - origin;
            Assert.True(Math.Abs(z.X) < 0.002 && z.Y > 10, "Z " + z);
            Assert.True(Math.Abs(x.Y) < 0.002 && x.X > 14, "X " + x);
            Assert.True(y.X > 0 && y.Y > 0 && y.Length < z.Length && y.Length < x.Length, "Y " + y);
            Assert.InRange(Math.Atan2(y.Y, y.X) * 180 / Math.PI, 34.0, 38.0);
            // each arrow ends in a solid head: its tip on the line of the shaft, its back square across the shaft's end
            double head = 6.0 * Mm;
            for (int i = 0; i < 3; i++)
            {
                List<P> loop = arrows.Fills[i].Loops[0];
                Assert.Equal(3, loop.Count);
                P end = arrows.Lines[i].Points[1], along = (end - origin).Unit;
                Near(end + along * head, loop[0], "the tip of arrow " + i);
                Near(end, new P((loop[1].X + loop[2].X) / 2, (loop[1].Y + loop[2].Y) / 2), "the back of the head of arrow " + i);
                Assert.True(Math.Abs((loop[1] - loop[2]).Dot(along)) < 0.002, "the head of arrow " + i + " is square to its shaft");
                Assert.InRange((loop[1] - loop[2]).Length, 0.95 * head, 1.0 * head);
            }
            // and a dot where they start
            List<P> dot = arrows.Fills[3].Loops[0];
            Assert.Equal(12, dot.Count);
            Assert.All(dot, p => Assert.InRange(p.DistanceTo(origin), 1.98 * Mm - 0.002, 1.98 * Mm + 0.002));

            ProwPlan.ElementPlan plan = ProwPlan.Build(arrows, styles);
            Assert.Equal(7, plan.Count);
            Assert.Equal(3, plan.Curves.Count(c => c.Kind == ProwPlan.LineKind.Wide));
            Assert.Equal(4, plan.Regions.Count);
            Assert.All(plan.Regions, r => Assert.True(r.Solid && !r.Mask && r.Type == null && r.Boundary == null && r.Loops.Count == 1));

            // its words: the axes' letters in the bold capitals of the schedule's heading, the rest in the letters of the notes, upright
            List<Prow.Element> labels = key.Skip(1).ToList();
            Assert.Equal(new[] { "Z", "vertical", "+ve = compression", "-ve = tension (uplift)", "Y", "transverse", "X", "longitudinal" }, labels.Select(e => e.Comment));
            string capitals = Cells()[0].Notes[0].Type, small = Cells().First(e => e.Comment == Actions[0].Split('|')[2]).Notes[0].Type;
            Assert.True(styles.Texts[capitals].Bold && !styles.Texts[small].Bold);
            Capitals(12.96, styles.Texts[capitals], "the capitals");
            Capitals(8.4, styles.Texts[small], "the words");
            var at = new Dictionary<string, Prow.Box>(StringComparer.Ordinal);
            foreach (Prow.Element e in labels)
            {
                Assert.Equal("Text", e.Kind);
                Prow.TextLine t = Assert.Single(e.Texts);
                Prow.Note n = Assert.Single(e.Notes);
                Assert.Equal(e.Comment, t.Text);
                Assert.Equal(e.Comment.Length == 1 ? capitals : small, t.Type);
                Assert.True(n.OwnType && n.Type == t.Type && n.WidthMm == 0 && n.RoomMm == 0 && n.Centred == t.Centred && t.RotationDeg == 0, e.Id);
                ProwPlan.Para para = Assert.Single(n.Paras);
                Assert.True(para.Text == e.Comment && !para.Italic && !para.Bold && para.Scripts == null, e.Id);
                Near(new P(t.Centred ? t.Baseline.X + t.WidthMm / 2 : t.Baseline.X, t.CapTopLeft.Y), n.At, e.Id);
                Near(t.Baseline.Y + styles.Texts[t.Type].CapHeightMm, t.CapTopLeft.Y, e.Id);
                at[e.Comment] = Prow.Box.Around(t.Corners());
                Assert.True(at[e.Comment].Width > 2 && at[e.Comment].Height > 1.6, e.Id);
            }
            P tipZ = arrows.Fills[0].Loops[0][0], tipX = arrows.Fills[1].Loops[0][0], tipY = arrows.Fills[2].Loops[0][0];
            // Z over its arrow, X beyond its arrow, Y beyond its
            Assert.True(at["Z"].Y0 > tipZ.Y && Math.Abs(at["Z"].Centre.X - tipZ.X) < 0.2, "Z");
            Assert.True(at["X"].X0 > tipX.X && Math.Abs(at["X"].Centre.Y - tipX.Y) < 0.5, "X");
            Assert.True(at["Y"].X0 > tipY.X && at["Y"].Y0 < tipY.Y + 1 && at["Y"].Y1 > tipY.Y, "Y");
            // what Z means stands left of it, held to the right; what X means under its arrow; what Y means beside its letter
            string[] left = { "vertical", "+ve = compression", "-ve = tension (uplift)" };
            Assert.All(left, w => Assert.True(at[w].X1 < origin.X - 1 && Math.Abs(at[w].X1 - at[left[0]].X1) < 0.002, w));
            Assert.True(at[left[0]].Y0 > at[left[1]].Y1 && at[left[1]].Y0 > at[left[2]].Y1 && at[left[2]].Y0 > origin.Y, "one under the other, above the X axis");
            Assert.True(at["longitudinal"].Y1 < origin.Y - 1 && at["longitudinal"].X0 > origin.X && at["longitudinal"].X1 < tipX.X, "longitudinal");
            Assert.True(at["transverse"].X0 > at["Y"].X1 && at["transverse"].X0 - at["Y"].X1 < 1 && at["transverse"].Y0 < at["Y"].Y1 && at["transverse"].Y1 > at["Y"].Y0, "transverse");
            // no word stands on an arrow or on another word
            List<P> ink = arrows.Lines.SelectMany(l => Enumerable.Range(0, 21).Select(i => l.Points[0] + (l.Points[1] - l.Points[0]) * (i / 20.0)))
                                .Concat(arrows.Fills.SelectMany(f => f.Loops[0])).ToList();
            foreach (KeyValuePair<string, Prow.Box> w in at)
            {
                Assert.All(ink, p => Assert.True(w.Value.Distance(p) > 0.15, w.Key + " at " + p));
                foreach (KeyValuePair<string, Prow.Box> o in at.Where(o => o.Key != w.Key))
                    Assert.True(w.Value.X1 < o.Value.X0 || o.Value.X1 < w.Value.X0 || w.Value.Y1 < o.Value.Y0 || o.Value.Y1 < w.Value.Y0, w.Key + " and " + o.Key);
            }
        }

        // ---------------------------------------------------------------- what the tools make of it

        [Fact]
        public void A_cell_is_one_note_in_letters_of_its_own_size()
        {
            Prow.Styles styles = Data.Value.Styles;
            var types = new Dictionary<string, int>(StringComparer.Ordinal);
            int formatted = 0;
            foreach (Prow.Element e in Cells().Concat(Key().Skip(1)))
            {
                ProwPlan.ElementPlan plan = ProwPlan.Build(e, styles);
                Assert.Equal(1, plan.Count);
                ProwPlan.TextOp op = Assert.Single(plan.Texts);
                Prow.Note n = e.Notes[0];
                Assert.Equal(e.Id, op.Key);
                // its own size whatever is chosen for all notes: a cell has no room for other letters, and an opaque note would hide the rules
                Assert.True(op.OwnType && !op.Framed && !op.Opaque && op.WidthFactor == 1.0 && op.RotationDeg == 0, e.Id);
                Prow.TextStyle ts = styles.Texts[n.Type];
                Assert.Equal(ts.CapHeightMm, op.CapHeightMm);
                Assert.Equal(ts.Bold, op.Bold);
                Assert.Same(n.Paras, op.Paras);
                Assert.Equal(string.Join("\r", n.Paras.Select(p => p.Text)), op.Text);
                Assert.Equal(op.Text, op.Plain);
                Assert.True(!op.IsList && op.Leaders.Count == 0, e.Id);
                Assert.Equal(n.At, op.CapTopLeft);
                Assert.Equal(n.Centred, op.Centred);
                Assert.Equal(n.WidthMm, op.WidthMm);
                Assert.Equal(n.RoomMm, op.RoomMm);
                // a note that wraps nowhere takes the room its lines take on the PDF
                if (n.WidthMm == 0)
                {
                    Prow.Box lines = Prow.Box.Around(e.Texts.SelectMany(t => t.Corners()));
                    Assert.True(op.Box.X0 == lines.X0 && op.Box.Y0 == lines.Y0 && op.Box.X1 == lines.X1 && op.Box.Y1 == lines.Y1, e.Id);
                    Assert.True(op.Box.X1 > op.Box.X0 && op.Box.Y1 > op.Box.Y0, e.Id);
                }
                int had;
                types[op.Type.Name] = (types.TryGetValue(op.Type.Name, out had) ? had : 0) + 1;
                if (!ProwPlan.PlainParagraphs(op.Paras)) formatted++;
            }
            // two sizes the schedule of bearings has not: the notes and the keys are a little smaller than the tables
            Assert.Equal(new[]
            {
                "PRoW Arial 1.7 mm: 29", "PRoW Arial 1.7 mm Bold: 4", "PRoW Arial 1.8 mm: 142", "PRoW Arial 1.8 mm Bold: 49", "PRoW Arial 2.6 mm Bold: 4",
            }, types.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ": " + kv.Value));
            // Revit is asked for more than the words in the 27 cells with a small letter and the twelve slanted notes
            Assert.Equal(27 + 12, formatted);
        }

        [Fact]
        public void The_small_k_of_an_action_is_set_low_in_the_note()
        {
            Func<string, ProwPlan.TextOp> note = words => ProwPlan.Build(Cells().First(e => e.Comment == words), Data.Value.Styles).Texts.Single();
            Func<ProwPlan.TextOp, string> small = op => string.Join("; ", op.Paras.SelectMany(p => (p.Scripts ?? new List<ProwPlan.Script>())
                .Select(s => p.Text.Substring(s.Start, s.Length) + (s.High ? " high" : " low") + " at " + s.Start + " in " + p.Text)));

            ProwPlan.TextOp n = note("MIN Gk");
            Assert.Equal("MIN Gk", n.Text);
            Assert.Equal("k low at 5 in MIN Gk", small(n));
            Assert.False(n.Centred);
            Assert.Equal("PRoW Arial 1.8 mm", n.Type.Name);

            Assert.Equal("k,sur low at 5 in MAX Qk,sur", small(note("MAX Qk,sur")));
            Assert.Equal("k,earth low at 1 in Gk,earth", small(note("Gk,earth")));
            Assert.Equal("k low at 12 in PERMANENT (Gk)", small(note("PERMANENT (Gk)")));
            Assert.Equal("k low at 11 in VARIABLE (Qk)", small(note("VARIABLE (Qk)")));
            ProwPlan.TextOp total = note("TOTAL (Gk + Qk)");
            Assert.Equal("k low at 8 in TOTAL (Gk + Qk); k low at 13 in TOTAL (Gk + Qk)", small(total));
            Assert.True(total.Centred && total.Bold);
            Assert.Equal("PRoW Arial 1.8 mm Bold", total.Type.Name);
            // the capitals of FX and MY are letters like the others on this schedule: nothing is set low in a heading or a figure
            Assert.Equal("", small(note("FX (kN)")));
            Assert.Equal("FX\r(kN)", note("FX (kN)").Text);
            Assert.Equal("", small(note("-173.1")));
            // every action of table 1 and of the key, every part of table 2: 12 + 6 + 3 x 4
            Assert.Equal(30, Cells().Sum(e => e.Notes[0].Paras.Sum(p => p.Scripts == null ? 0 : p.Scripts.Count)));
            Assert.All(Cells().SelectMany(e => e.Notes[0].Paras).Where(p => p.Scripts != null).SelectMany(p => p.Scripts.Select(s => p.Text.Substring(s.Start, s.Length))),
                       s => Assert.StartsWith("k", s));
        }

        // ---------------------------------------------------------------- the window

        [Fact]
        public void The_window_shows_the_schedule_and_says_where_it_is_from()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0040");
            List<ProwBoard.Item> items = sheet.Items.Where(it => it.Author == "schedule").ToList();
            Assert.Equal(Pieces().Select(e => e.Id), items.Select(it => it.Id));
            Assert.All(items, it => Assert.True(it.Redrawn && it.ViewId == View && it.Excluded == null && it.Superseded == null && it.Date == "2026-12-24 12:00", it.Id));
            Assert.All(items, it => Assert.True(ProwBoard.Included(it, new ProwChoices()), it.Id));
            Assert.Empty(items[0].Texts);
            Assert.Equal("Polyline", items[0].Kind);
            // the same pieces of text as in the data for Revit, the notes slanted as on the PDF
            Assert.Equal(Pieces().SelectMany(e => e.Texts).Select(t => t.Text), items.SelectMany(it => it.Texts).Select(t => t.S));
            Assert.Equal(298, items.Sum(it => it.Texts.Count));
            List<ProwBoard.Text> slanted = items.SelectMany(it => it.Texts).Where(t => t.Italic).ToList();
            Assert.Equal(24, slanted.Count);
            Assert.All(slanted, t => Assert.True(t.FontName == "Arial-ItalicMT" && t.Font == "sans", t.S));
            Assert.StartsWith("FX, FY and FZ are forces (kN)", slanted[0].S);
            Assert.Equal(Notes, items.Where(it => it.Texts.Count > 0 && it.Texts[0].Italic).Select(it => string.Join(" ", it.Texts.Select(t => t.S))));
            // the view the window shows it in begins where the pasted table's did
            Assert.Equal(1, sheet.Views.Count(v => v.Id == View));

            ProwView.Detail d = ProwView.Describe(Data.Value, sheet, items[1], null, null);
            Assert.Equal("Text S-0040/150", d.Title);
            Assert.Equal("CHARACTERISTIC PILE REACTIONS (SLS)", d.Words);
            Dictionary<string, string> rows = d.Rows.ToDictionary(kv => kv.Key, kv => kv.Value);
            Assert.Equal("Set out from the engineer's schedule \u00b7 2026-12-24 12:00", rows["By"]);
            Assert.Equal("Schedule of pile reactions, from " + File + " (in the place of #62)", rows["In the PDF"]);
            Assert.Equal("PILE LOADS", rows["View"]);
            // the pasted table drawn again still says what it was, and what took its place
            ProwView.Detail old = ProwView.Describe(Data.Value, sheet, Item("S-0040/140"), null, null);
            Assert.StartsWith("Drawn again from a pasted picture", old.Rows.Single(kv => kv.Key == "By").Value);
            Assert.Contains(old.Rows, kv => kv.Value == Gone);
        }

        [Fact]
        public void One_click_copies_a_cell_s_words_in_one_line()
        {
            ProwBoard.SheetInfo info = Board.Value.Info("S-0040");
            foreach (Prow.Element e in Cells().Concat(Key().Skip(1)))
            {
                ProwView.Words w = ProwView.WordsOf(Data.Value, info, Item(e.Id), null, 0);
                Assert.Equal(e.Comment.Trim(), w.Text);
            }
            Func<string, string> copied = words => ProwView.WordsOf(Data.Value, info, Item(Cells().First(e => e.Comment == words).Id), null, 0).Text;
            Assert.Equal("MIN Gk,earth", copied("MIN Gk,earth"));
            Assert.Equal("TOTAL (Gk + Qk)", copied("TOTAL (Gk + Qk)"));
            Assert.Equal("FX (kN)", copied("FX (kN)"));
            Assert.Equal(Notes[5], copied(Notes[5]));
            foreach (Prow.Element e in new[] { Rules(), Key()[0] })
            {
                ProwView.Words none = ProwView.WordsOf(Data.Value, info, Item(e.Id), null, 0);
                Assert.Null(none.Text);
                Assert.Equal("Nothing copied: Polyline " + e.Id + " has no words on the sheet.", none.Say);
            }
        }

        [Fact]
        public void What_is_new_about_the_schedule_is_on_the_window_s_list_of_checks()
        {
            ProwBoard.HandoverBlock checks = Board.Value.Handover.Single(b => b.Type == "checks");
            ProwBoard.HandoverRow check = Assert.Single(checks.Checks, c => c.Name == "Schedule of pile reactions on S-0040");
            string says = string.Concat(check.Runs.Select(r => r.S));
            // what it is and what its own words say of it
            Assert.Contains("TBC-3 P01", says);
            Assert.Contains("its file is named a draft and its notes call the pile actions preliminary", says);
            Assert.Contains("DRAFT", File);
            Assert.StartsWith("PRELIMINARY - pile actions subject to confirmation", Notes[10]);
            // what moved for it, and what of it is not the PDF's own
            Assert.Contains("the pile head detail stands 60 mm further right than its pasted picture", says);
            Assert.Contains("Its key to the axes is a coloured picture on the PDF and is drawn again here in black", says);
            // what the pasted table had and the schedule has not
            Assert.Contains("The pasted table had a column MZ", says);
            Assert.Contains(Old(), e => e.Comment == "MZ (kN)");
            Assert.DoesNotContain(Cells(), e => e.Comment.Contains("MZ"));
            // and what is still open beside it: the pile schedule's coordinates and cut off level are the engineer's blanks
            Assert.Contains("still has the engineer's blanks", says);
            Assert.Contains(Sheet().Elements, e => e.ViewId == "S-0040-V2" && !e.Excluded && e.Comment != null && e.Comment.StartsWith("XXXXX", StringComparison.Ordinal));
        }
    }
}
