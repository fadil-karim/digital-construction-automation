using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Tests
{
    /// <summary>
    /// What the PRoW Bridge window works out without being a window
    /// (Lib/ProwView): states and their words, ticks, the camera, what a
    /// click hits, what an export holds, the register and the hatch swatches.
    /// </summary>
    public class ProwViewTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        private static readonly Lazy<ProwScan> Midway = new Lazy<ProwScan>(() => new ProwPreview(Data.Value, ProwPreview.Midway).Scan);

        private static readonly Lazy<ProwStatus> MidwayStatus = new Lazy<ProwStatus>(() => ProwStatus.Of(Data.Value, Midway.Value));

        private static ProwBoard.Item Item(string id)
        {
            ProwBoard.Sheet s = Board.Value.Sheet(id.Substring(0, 6));
            return s.Items.Single(it => it.Id == id);
        }

        // ------------------------------------------------------------ states

        [Fact]
        public void Every_state_has_a_name_and_a_colour_of_its_own()
        {
            var all = (ProwMark[])Enum.GetValues(typeof(ProwMark));
            Assert.All(all, m => Assert.False(string.IsNullOrEmpty(ProwView.MarkName(m))));
            Assert.All(all, m => Assert.Matches("^#[0-9a-f]{6}$", ProwView.MarkColour(m)));
            Assert.Equal(6, ProwView.Legend.Length);
            Assert.Equal(6, ProwView.Legend.Select(ProwView.MarkColour).Distinct().Count());
            Assert.Equal(6, ProwView.Legend.Select(ProwView.MarkName).Distinct().Count());
            Assert.DoesNotContain(ProwMark.None, ProwView.Legend);
            Assert.Equal(all.Length - 1, ProwView.Legend.Length);                // every state but "nothing to draw" is in the legend
            Assert.True(ProwView.IsLeft(ProwMark.Left) && ProwView.IsLeft(ProwMark.Waiting) && ProwView.IsLeft(ProwMark.Failed));
            Assert.False(ProwView.IsLeft(ProwMark.Done) || ProwView.IsLeft(ProwMark.Already) || ProwView.IsLeft(ProwMark.Out) || ProwView.IsLeft(ProwMark.None));
            Assert.True(ProwView.IsWanted(ProwMark.Done) && ProwView.IsWanted(ProwMark.Already) && ProwView.IsWanted(ProwMark.Failed));
            Assert.False(ProwView.IsWanted(ProwMark.Out) || ProwView.IsWanted(ProwMark.None));
        }

        [Theory]
        [InlineData("empty")]
        [InlineData("sheets")]
        [InlineData("midway")]
        [InlineData("done")]
        public void The_legend_counts_what_the_sheet_counts(string stage)
        {
            ProwScan scan = new ProwPreview(Data.Value, stage).Scan;
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                ProwBoard.Sheet sheet = Board.Value.Sheet(info.Id);
                Dictionary<ProwMark, int> n = ProwView.Counts(sheet, st);
                ProwSheetStatus ss = st.Sheet(info.Id);
                Assert.Equal(ss.Left, n[ProwMark.Left] + n[ProwMark.Waiting]);
                Assert.Equal(ss.Failed, n[ProwMark.Failed]);
                Assert.Equal(ss.Done, n[ProwMark.Done] + n[ProwMark.Already]);
                Assert.Equal(ss.Rows().Sum(r => r.Out), n[ProwMark.Out]);
                Assert.Equal(sheet.Items.Count(it => !st.NoteOf.ContainsKey(it.Id)), n.Values.Sum());
            }
            Assert.Equal(0, ProwView.Counts(null, st).Values.Sum());
            Assert.Equal(0, ProwView.Counts(Board.Value.Sheet("S-0031"), null).Values.Sum());
        }

        [Fact]
        public void The_totals_say_how_far_the_set_is()
        {
            ProwStatus st = MidwayStatus.Value;
            string s = ProwView.Totals(st, true);
            Assert.Equal(st.Done.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " of " +
                         st.Total.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " markups drawn \u00b7 " +
                         st.Left + " to go \u00b7 3 Revit would not draw", s);
            Assert.EndsWith("markups in the set", ProwView.Totals(st, false));
            ProwStatus done = ProwStatus.Of(Data.Value, new ProwPreview(Data.Value, "done").Scan);
            Assert.EndsWith("markups drawn \u00b7 all done", ProwView.Totals(done, true));
            Assert.Equal("", ProwView.Totals(null, true));
            Assert.Equal("Nothing to draw", ProwView.Totals(new ProwStatus(), true));
        }

        [Fact]
        public void A_row_says_what_it_is()
        {
            ProwStatus st = MidwayStatus.Value;
            ProwSheetStatus s = st.Sheet("S-0031");
            Assert.Equal("The sheet itself", ProwView.RowTitle(s.Own));
            Assert.Equal("Notes, lists and tables outside every view", ProwView.RowKind(s.Own));
            ProwViewStatus plan = st.Row("S-0031-V1");
            Assert.Equal("PLAN ON WEST ABUTMENT", ProwView.RowTitle(plan));
            Assert.Equal("Plan \u00b7 1:20 (titled 1:10)", ProwView.RowKind(plan));
            Assert.Equal(plan.Done + " / " + plan.Total, ProwView.Progress(plan));
            Assert.StartsWith("Section \u00b7 1:20", ProwView.RowKind(st.Row("S-0031-V2")));
            Assert.StartsWith("Part of the plan", ProwView.RowKind(st.Row("S-0040-V1W")));
            Assert.Equal("Detail", ProwView.RowKind(st.Row("S-0015-P1")));                 // no scale of its own
            Assert.StartsWith("Schedule", ProwView.RowKind(st.Row("S-0011-V6")));
            Assert.StartsWith("Notes", ProwView.RowKind(st.Row("S-0011-V7")));
            Assert.StartsWith("Elevation", ProwView.RowKind(st.Row("S-0020-V2")));
            Assert.Equal("", ProwView.Progress(st.Sheet("S-0010").Own));
            Assert.Equal("", ProwView.RowTitle(null));
            Assert.Equal("", ProwView.RowKind(null));
            Assert.Equal("", ProwView.Progress(null));
        }

        [Fact]
        public void A_row_has_the_colour_of_how_far_it_is()
        {
            foreach (ProwStep step in (ProwStep[])Enum.GetValues(typeof(ProwStep)))
                Assert.Matches("^#[0-9a-f]{6}$", ProwView.StepColour(step));
            Assert.Equal(ProwView.MarkColour(ProwMark.Done), ProwView.StepColour(ProwStep.Done));
            Assert.Equal(ProwView.MarkColour(ProwMark.Out), ProwView.StepColour(ProwStep.Off));
            Assert.Equal(ProwView.MarkColour(ProwMark.Left), ProwView.StepColour(ProwStep.NeedsDrawing));
            Assert.Equal(ProwView.MarkColour(ProwMark.Left), ProwView.StepColour(ProwStep.CanBuild));
            Assert.Equal(ProwView.MarkColour(ProwMark.Left), ProwView.StepColour(ProwStep.NeedsPlacing));
            Assert.Equal(ProwView.MarkColour(ProwMark.Waiting), ProwView.StepColour(ProwStep.NeedsHeight));
            Assert.Equal(ProwView.MarkColour(ProwMark.Waiting), ProwView.StepColour(ProwStep.NeedsView));
            Assert.Equal(ProwView.MarkColour(ProwMark.Waiting), ProwView.StepColour(ProwStep.NeedsSheet));
        }

        [Fact]
        public void A_views_frame_is_where_the_exports_have_it()
        {
            int n = 0;
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                Prow.SheetDef def = Data.Value.Sheet(info.Id);
                foreach (ProwBoard.View v in Board.Value.Sheet(info.Id).Views)
                {
                    double[] f = ProwView.Frame(info, def.View(v.Id));
                    Assert.NotNull(f);
                    for (int i = 0; i < 4; i++) Assert.True(Math.Abs(f[i] - v.Rect[i]) < 0.05, v.Id + " " + i + ": " + f[i] + " and " + v.Rect[i]);
                    n++;
                }
                // a part lies inside its view
                foreach (Prow.ViewDef whole in def.Views)
                    foreach (Prow.ViewDef part in whole.Parts)
                    {
                        double[] w = ProwView.Frame(info, whole), p = ProwView.Frame(info, part);
                        Assert.True(p[0] >= w[0] - .05 && p[1] >= w[1] - .05 && p[2] <= w[2] + .05 && p[3] <= w[3] + .05, part.Id);
                        Assert.True(p[2] > p[0] && p[3] > p[1], part.Id);
                    }
            }
            Assert.True(n > 40, n.ToString());
            Assert.Null(ProwView.Frame(null, Data.Value.Sheet("S-0031").Views[0]));
            Assert.Null(ProwView.Frame(Board.Value.Info("S-0031"), null));
        }

        [Fact]
        public void A_sheet_says_what_it_is_in_a_line()
        {
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0031 \u00b7 New drawing \u00b7 299 markups \u00b7 calibrated 1:20", ProwView.SheetLine(Board.Value.Info("S-0031")));
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0010 \u00b7 Edit of \u201cGeneral arrangement\u201d P02 \u00b7 no markups", ProwView.SheetLine(Board.Value.Info("S-0010")));
            Assert.Equal("HTR-GHD-PR-BD-DR-S-0021 \u00b7 Edit of \u201cSteelwork GA sheet 2\u201d \u00b7 472 markups \u00b7 calibrated 1:50", ProwView.SheetLine(Board.Value.Info("S-0021")));
            Assert.Equal("", ProwView.SheetLine(null));
        }

        // ------------------------------------------------------------ one markup

        [Theory]
        [InlineData("empty")]
        [InlineData("sheets")]
        [InlineData("midway")]
        [InlineData("done")]
        public void Every_markup_can_be_described(string stage)
        {
            ProwScan scan = new ProwPreview(Data.Value, stage).Scan;
            ProwStatus st = ProwStatus.Of(Data.Value, scan);
            int n = 0;
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                ProwBoard.Sheet sheet = Board.Value.Sheet(info.Id);
                foreach (ProwBoard.Item it in sheet.Items)
                {
                    ProwView.Detail d = ProwView.Describe(Data.Value, sheet, it, scan, st);
                    n++;
                    Assert.Equal(st.Of(it.Id), d.Mark);
                    Assert.Equal(ProwView.MarkName(d.Mark), d.State);
                    Assert.False(string.IsNullOrEmpty(d.Why), it.Id);
                    Assert.EndsWith(".", d.Why);
                    Assert.DoesNotContain("..", d.Why);
                    Assert.EndsWith(it.Id, d.Title);
                    Assert.Equal(ProwView.IsWanted(d.Mark), d.Tick);
                    Assert.Equal(st.NoteOf.ContainsKey(it.Id) ? st.NoteOf[it.Id] : it.Id, d.Id);
                    Assert.NotEmpty(d.Rows);
                    Assert.All(d.Rows, r => Assert.False(string.IsNullOrEmpty(r.Value), it.Id + " " + r.Key));
                    Assert.Equal(d.CanTick, d.NoTick.Length == 0);
                    if (d.Mark == ProwMark.None && !st.NoteOf.ContainsKey(it.Id)) Assert.False(d.CanTick, it.Id);
                    if (d.Tick) Assert.True(d.CanTick, it.Id);
                    Assert.Contains(d.Said, new[] { "As the rules say", "Left out by hand", "Put in by hand" });
                    Assert.Equal(d.Said != "As the rules say", d.ByHand);
                    if (d.CanShow) Assert.Equal(ProwMark.Done, d.Mark);
                }
            }
            Assert.Equal(Board.Value.Sheets.Sum(s => Board.Value.Sheet(s.Id).Items.Count), n);
            Assert.Equal("", ProwView.Describe(Data.Value, null, null, scan, st).Title);
        }

        [Fact]
        public void A_markup_says_why_it_stands_as_it_does()
        {
            ProwScan scan = Midway.Value;
            ProwStatus st = MidwayStatus.Value;
            Func<string, ProwView.Detail> of = id => ProwView.Describe(Data.Value, Board.Value.Sheet(id.Substring(0, 6)), Item(id), scan, st);

            // what Revit would not draw says why
            KeyValuePair<string, string> failed = scan.Failed.First();
            ProwView.Detail d = of(failed.Key);
            Assert.Equal(ProwMark.Failed, d.Mark);
            Assert.Equal("Revit would not draw it: " + failed.Value + ".", d.Why);
            Assert.True(d.Tick && d.CanTick);

            // a note the sheet has already
            d = of(scan.Already.Single());
            Assert.Equal("Already there", d.State);
            Assert.Contains("already", d.Why);

            // ticked off by hand, and ticked on by hand
            d = of(scan.Choices.Out.First());
            Assert.Equal(ProwMark.Out, d.Mark);
            Assert.Equal("Left out by hand.", d.Why);
            Assert.Equal("Left out by hand", d.Said);
            Assert.True(d.ByHand && d.CanTick && !d.Tick);
            d = of(scan.Choices.In.Single());
            Assert.True(d.Tick && d.ByHand);
            Assert.Equal("Put in by hand", d.Said);

            // a markup of the view that is ticked off
            string off = scan.Choices.ViewsOut.Single();
            ProwBoard.Item inOff = Board.Value.Sheet(off.Substring(0, 6)).Items.First(it => it.ViewId == off && st.Of(it.Id) == ProwMark.Out && !st.NoteOf.ContainsKey(it.Id));
            d = of(inOff.Id);
            Assert.Equal("Left out with its view.", d.Why);
            Assert.False(d.CanTick);
            Assert.Contains("view", d.NoTick);

            // drawn, to draw, waiting: each names its place
            ProwViewStatus drawn = st.Sheets.SelectMany(s => s.Views).First(r => r.Done > 0 && r.Home != null);
            ProwBoard.Item one = Board.Value.Sheet(drawn.SheetId).Items.First(it => it.ViewId == drawn.View.Id && st.Of(it.Id) == ProwMark.Done && !st.NoteOf.ContainsKey(it.Id));
            d = of(one.Id);
            Assert.Equal("Drawn in '" + drawn.Home.Name + "'.", d.Why);
            Assert.True(d.CanShow);
            ProwViewStatus waiting = st.Sheets.SelectMany(s => s.Views).First(r => r.Step == ProwStep.NeedsHeight);
            one = Board.Value.Sheet(waiting.SheetId).Items.First(it => it.ViewId == waiting.View.Id && st.Of(it.Id) == ProwMark.Waiting && !st.NoteOf.ContainsKey(it.Id));
            d = of(one.Id);
            Assert.Equal("Waiting. " + waiting.View.Title + ": " + waiting.Say + ".", d.Why);
            Assert.EndsWith("the same point in Revit.", d.Why);
            Assert.False(d.CanShow);

            // a kind that is switched off
            ProwBoard.Item sketch = Board.Value.Sheets.SelectMany(s => Board.Value.Sheet(s.Id).Items)
                .First(it => it.Category == "sketch" && it.Superseded == null && st.Of(it.Id) == ProwMark.Out && !scan.Choices.Out.Contains(it.Id) && !scan.Choices.ViewsOut.Contains(it.ViewId ?? ""));
            d = of(sketch.Id);
            Assert.Equal("Bridge or ground sketched to scale: a view of the model shows the model's own. The kind is switched off.", d.Why);
            Assert.True(d.CanTick && !d.Tick && !d.ByHand);

            // a picture and what was drawn again from it; a sketch the model's bridge replaced
            ProwBoard.Item picture = Board.Value.Sheet("S-0033").Items.First(it => it.Category == "image");
            d = of(picture.Id);
            Assert.Equal(ProwMark.None, d.Mark);
            Assert.StartsWith("A pasted picture.", d.Why);
            Assert.False(d.CanTick);
            ProwBoard.Item replaced = Board.Value.Sheet("S-0015").Items.First(it => it.Superseded != null && it.Category == "sketch");
            d = of(replaced.Id);
            Assert.StartsWith("Replaced: ", d.Why);
            Assert.Contains(d.Rows, r => r.Key == "Replaced");

            // an arrow that is the leader of a note stands as its note does, and its tick is the note's
            string arrow = st.NoteOf.Keys.First();
            d = of(arrow);
            Assert.Equal(st.NoteOf[arrow], d.Id);
            Assert.StartsWith("It is the leader of a note", d.Why);
            Assert.Contains(d.Rows, r => r.Key == "Leader of");
            Assert.Equal(st.Of(st.NoteOf[arrow]), d.Mark);
        }

        [Fact]
        public void A_title_block_field_and_a_grid_in_a_model_view_say_so()
        {
            ProwScan scan = Midway.Value;
            ProwStatus st = MidwayStatus.Value;
            var whys = new HashSet<string>(StringComparer.Ordinal);
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                ProwBoard.Sheet sheet = Board.Value.Sheet(info.Id);
                foreach (ProwBoard.Item it in sheet.Items)
                    if (st.Of(it.Id) == ProwMark.Out) whys.Add(ProwView.Describe(Data.Value, sheet, it, scan, st).Why);
            }
            Assert.Contains("A field of the title block: the sheet's parameters say it.", whys);
            Assert.Contains("A grid AK drew: a view of the model shows the model's own.", whys);
            Assert.Contains("A section mark AK drew: a view of the model shows the model's own.", whys);
            Assert.Contains("A view title AK wrote: the viewport shows its own. The kind is switched off.", whys);
            Assert.Contains("Content copied from another drawing: a view of the model shows the model's own. The kind is switched off.", whys);
            // only a view of the model leaves the bridge AK sketched to its kind: a drafting view draws it whatever the kind says
            Assert.DoesNotContain("Bridge or ground sketched to scale: the kind is switched off.", whys);
            Assert.DoesNotContain("Content copied from another drawing: the kind is switched off.", whys);
            Assert.DoesNotContain("Left out.", whys);                              // every markup that is out has its reason
        }

        [Fact]
        public void A_tick_is_kept_only_where_it_says_something_the_rules_do_not()
        {
            ProwScan scan = ProwPreview.Copy(Midway.Value);
            ProwStatus st = MidwayStatus.Value;
            // a markup the rules want: unticked it is out by hand, ticked again nothing is kept
            string wanted = st.Marks.First(m => m.Value == ProwMark.Left && !st.NoteOf.ContainsKey(m.Key) && !scan.Choices.In.Contains(m.Key)).Key;
            ProwChoices c = ProwView.Tick(Data.Value, scan, wanted, false);
            Assert.Contains(wanted, c.Out);
            Assert.DoesNotContain(wanted, scan.Choices.Out);                       // the scan's own choices are not touched
            scan.Choices = c;
            Assert.Equal(ProwMark.Out, ProwStatus.Of(Data.Value, scan).Of(wanted));
            c = ProwView.Tick(Data.Value, scan, wanted, true);
            Assert.DoesNotContain(wanted, c.Out);
            Assert.DoesNotContain(wanted, c.In);
            Assert.True(c.SameAs(Midway.Value.Choices));

            // a sketch, which the rules leave out: ticked it is in by hand, unticked nothing is kept
            scan = ProwPreview.Copy(Midway.Value);
            string sketch = Data.Value.Sheets.SelectMany(s => s.Elements)
                .First(e => e.Category == "sketch" && !e.Excluded && st.Of(e.Id) == ProwMark.Out && scan.Choices.Of(e.Id, e.ViewId, e.PartId) == null).Id;
            c = ProwView.Tick(Data.Value, scan, sketch, true);
            Assert.Contains(sketch, c.In);
            scan.Choices = c;
            Assert.True(ProwView.IsWanted(ProwStatus.Of(Data.Value, scan).Of(sketch)));
            c = ProwView.Tick(Data.Value, scan, sketch, false);
            Assert.DoesNotContain(sketch, c.In);
            Assert.DoesNotContain(sketch, c.Out);

            // saying what the rules say anyway keeps nothing, and takes back what was said before
            scan = ProwPreview.Copy(Midway.Value);
            string byHand = scan.Choices.Out.First();
            c = ProwView.Tick(Data.Value, scan, byHand, true);
            Assert.DoesNotContain(byHand, c.Out);
            Assert.DoesNotContain(byHand, c.In);
            c = ProwView.Tick(Data.Value, scan, wanted, true);
            Assert.True(c.SameAs(scan.Choices));
            Assert.NotNull(ProwView.Tick(Data.Value, null, wanted, true));
        }

        // ------------------------------------------------------------ the camera

        [Fact]
        public void Fit_shows_a_rectangle_whole_and_centred()
        {
            var cam = new ProwView.Camera();
            cam.Fit(0, 0, 2384, 1684, 800, 600, 10);
            Assert.Equal(780.0 / 2384, cam.Scale, 9);
            double[] c = cam.ToScreen(1192, 842);
            Assert.Equal(400, c[0], 6);
            Assert.Equal(300, c[1], 6);
            double[] tl = cam.ToScreen(0, 0), br = cam.ToScreen(2384, 1684);
            Assert.True(tl[0] >= 10 - 1e-6 && tl[1] >= 10 - 1e-6 && br[0] <= 790 + 1e-6 && br[1] <= 590 + 1e-6);
            // a tall rectangle is limited by its height; the corners may come in any order
            cam.Fit(600, 1100, 500, 100, 800, 600, 0);
            Assert.Equal(0.6, cam.Scale, 9);
            c = cam.ToScreen(550, 600);
            Assert.Equal(400, c[0], 6);
            Assert.Equal(300, c[1], 6);
            double[] back = cam.ToPage(c[0], c[1]);
            Assert.Equal(550, back[0], 6);
            Assert.Equal(600, back[1], 6);
            // a window too small to hold its margins still shows something
            cam.Fit(0, 0, 100, 100, 10, 10, 20);
            Assert.True(cam.Scale > 0 && !double.IsInfinity(cam.Scale));
            cam.Fit(5, 5, 5, 5, 800, 600, 10);                                     // and so does a rectangle of no size
            Assert.True(cam.Scale > 0 && !double.IsInfinity(cam.Scale) && !double.IsNaN(cam.X));
        }

        [Fact]
        public void Zooming_keeps_the_point_under_the_pointer_and_stops_at_its_limits()
        {
            var cam = new ProwView.Camera();
            cam.Fit(0, 0, 2384, 1684, 800, 600, 0);
            double[] before = cam.ToPage(250, 410);
            cam.ZoomAt(250, 410, 1.5, 2384, 800);
            double[] after = cam.ToPage(250, 410);
            Assert.Equal(before[0], after[0], 6);
            Assert.Equal(before[1], after[1], 6);
            Assert.Equal(800.0 / 2384 * 1.5, cam.Scale, 9);
            for (int i = 0; i < 200; i++) cam.ZoomAt(250, 410, 1.5, 2384, 800);
            Assert.Equal(800.0 * 300 / 2384, cam.Scale, 6);                         // a point is 300 pixels at most
            after = cam.ToPage(250, 410);
            Assert.Equal(before[0], after[0], 6);
            for (int i = 0; i < 200; i++) cam.ZoomAt(250, 410, 0.5, 2384, 800);
            Assert.Equal(800.0 / (2384 * 4), cam.Scale, 9);                         // the page is a quarter of the window at least
            double s = cam.Scale;
            cam.ZoomAt(1, 1, 0, 2384, 800);
            cam.ZoomAt(1, 1, double.NaN, 2384, 800);
            cam.ZoomAt(1, 1, 2, 0, 800);
            Assert.Equal(s, cam.Scale);
            double x = cam.X, y = cam.Y;
            cam.Pan(12, -7);
            Assert.Equal(x + 12, cam.X);
            Assert.Equal(y - 7, cam.Y);
        }

        // ------------------------------------------------------------ what a click hits

        [Fact]
        public void A_click_hits_the_smallest_markup_under_it()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0031");
            int hit = 0;
            foreach (ProwBoard.Item it in sheet.Items)
            {
                double x = (it.Box[0] + it.Box[2]) / 2, y = (it.Box[1] + it.Box[3]) / 2;
                ProwBoard.Item got = ProwView.Pick(sheet, x, y, 3, null);
                Assert.NotNull(got);
                double area = Math.Max(got.Box[2] - got.Box[0], 3) * Math.Max(got.Box[3] - got.Box[1], 3);
                Assert.True(area <= Math.Max(it.Box[2] - it.Box[0], 3) * Math.Max(it.Box[3] - it.Box[1], 3) + 1e-9, it.Id);
                Assert.True(x >= got.Box[0] - 3 && x <= got.Box[2] + 3 && y >= got.Box[1] - 3 && y <= got.Box[3] + 3);
                if (got == it) hit++;
                // with the one that was hit hidden, another is hit, or none
                ProwBoard.Item other = ProwView.Pick(sheet, x, y, 3, i => i != got);
                Assert.NotSame(got, other);
            }
            Assert.True(hit > sheet.Items.Count / 2, hit + " of " + sheet.Items.Count);
            Assert.Null(ProwView.Pick(sheet, -500, -500, 3, null));
            Assert.Null(ProwView.Pick(sheet, 100, 100, 3, i => false));
            Assert.Null(ProwView.Pick(null, 100, 100, 3, null));
            // the tolerance reaches a thin markup from beside it
            ProwBoard.Item thin = sheet.Items.OrderBy(i => Math.Min(i.Box[2] - i.Box[0], i.Box[3] - i.Box[1])).First();
            Assert.NotNull(ProwView.Pick(sheet, thin.Box[0] - 2, thin.Box[1] - 2, 3, i => i == thin));
            Assert.Null(ProwView.Pick(sheet, thin.Box[0] - 4, thin.Box[1] - 4, 3, i => i == thin));
        }

        [Fact]
        public void A_click_in_a_frame_finds_its_view()
        {
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
            {
                ProwBoard.Sheet sheet = Board.Value.Sheet(info.Id);
                foreach (ProwBoard.View v in sheet.Views)
                {
                    ProwBoard.View got = ProwView.ViewAt(sheet, (v.Rect[0] + v.Rect[2]) / 2, (v.Rect[1] + v.Rect[3]) / 2);
                    Assert.NotNull(got);
                    // where frames overlap the smaller one is meant
                    Assert.True((got.Rect[2] - got.Rect[0]) * (got.Rect[3] - got.Rect[1]) <= (v.Rect[2] - v.Rect[0]) * (v.Rect[3] - v.Rect[1]) + 1e-9, v.Id);
                }
            }
            ProwBoard.Sheet s31 = Board.Value.Sheet("S-0031");
            Assert.Equal("S-0031-V2", ProwView.ViewAt(s31, 1200, 400).Id);
            Assert.Null(ProwView.ViewAt(s31, 2380, 5));
            Assert.Null(ProwView.ViewAt(null, 1, 1));
        }

        [Fact]
        public void The_corners_of_a_path_are_where_its_lines_start_and_end()
        {
            Func<string, string> of = d => string.Join(" ", ProwView.Vertices(new ProwBoard.Path { D = d }).Select(p => p[0].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + p[1].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal("0,0 10,0 10,5", of("M0 0L10 0L10 5Z"));
            Assert.Equal("0,0 3,3", of("M0 0C1 1 2 2 3 3"));
            Assert.Equal("0,0 3,3 9,9", of("M0 0C1 1 2 2 3 3 7 7 8 8 9 9"));
            Assert.Equal("-1.5,2 0.5,-3", of("M-1.5 2L.5 -3"));
            Assert.Equal("1,2 3,4 5,6", of("M1,2 3,4L5,6"));                       // commas, and a second pair after M
            Assert.Equal("0.001,2 4,5", of("M1e-3 2L4 5"));
            Assert.Equal("", of(""));
            Assert.Equal("", of(null));
            Assert.Empty(ProwView.Vertices(null));
            List<double[]> e = ProwView.Vertices(new ProwBoard.Path { D = "M0 0L1 1", Ellipse = new[] { 5.0, 6.0, 2.0, 1.0 } });
            Assert.Equal(new[] { 5.0, 6.0 }, e[0]);
            Assert.Equal(3, e.Count);

            // every path of the data reads the way the dashboard read it: its numbers in pairs
            var number = new Regex(@"-?\d*\.?\d+", RegexOptions.CultureInvariant);
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
                foreach (ProwBoard.Path p in Board.Value.Sheet(info.Id).Items.SelectMany(i => i.Paths))
                {
                    int numbers = number.Matches(p.D ?? "").Count, curves = (p.D ?? "").Count(ch => ch == 'C');
                    List<double[]> v = ProwView.Vertices(p);
                    Assert.Equal(numbers / 2 - 2 * curves + (p.Ellipse != null ? 1 : 0), v.Count);
                    if (p.Box != null)
                        Assert.All(v, q => Assert.True(q[0] >= p.Box[0] - .6 && q[0] <= p.Box[2] + .6 && q[1] >= p.Box[1] - .6 && q[1] <= p.Box[3] + .6));
                }
        }

        [Fact]
        public void A_click_snaps_to_a_corner_near_it()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0031");
            ProwBoard.Item line = sheet.Items.First(i => i.Category == "line" && i.Paths.Any(p => p.Layer != null));
            double[] corner = ProwView.Vertices(line.Paths.First(p => p.Layer != null))[0];
            double[] got = ProwView.Snap(sheet, corner[0] + 1.5, corner[1] - 1.0, 4, null);
            Assert.True(Math.Abs(got[0] - corner[0]) < 1.81 && Math.Abs(got[1] - corner[1]) < 1.81);
            Assert.True((got[0] - corner[0] - 1.5) * (got[0] - corner[0] - 1.5) + (got[1] - corner[1] + 1) * (got[1] - corner[1] + 1) <= 16.0001);
            // exactly on a corner it is that corner
            got = ProwView.Snap(sheet, corner[0], corner[1], 4, null);
            Assert.Equal(corner[0], got[0], 9);
            Assert.Equal(corner[1], got[1], 9);
            // far from everything it is the point itself
            got = ProwView.Snap(sheet, -900, -900, 4, null);
            Assert.Equal(new[] { -900.0, -900.0 }, got);
            // what is hidden is not snapped to
            got = ProwView.Snap(sheet, corner[0] + 0.01, corner[1], 0.05, i => false);
            Assert.Equal(corner[0] + 0.01, got[0], 9);
            Assert.Equal(new[] { 3.0, 4.0 }, ProwView.Snap(null, 3, 4, 5, null));
            // the answer is the caller's own: changing it changes no path
            got = ProwView.Snap(sheet, corner[0], corner[1], 4, null);
            got[0] = -1;
            Assert.Equal(corner[0], ProwView.Snap(sheet, corner[0], corner[1], 4, null)[0], 9);
        }

        [Fact]
        public void Every_path_and_text_has_a_layer_to_be_drawn_with_or_is_not_drawn()
        {
            var groups = new HashSet<string>(StringComparer.Ordinal);
            int skipped = 0;
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
                foreach (ProwBoard.Item it in Board.Value.Sheet(info.Id).Items)
                {
                    foreach (ProwBoard.Path p in it.Paths)
                    {
                        string g = ProwView.GroupOf(p);
                        if (g == null) { skipped++; Assert.Equal("outline", p.Role); continue; }
                        groups.Add(g);
                        Assert.True(g == "mask" || ProwBoard.DrawOrder.Contains(g), g);
                        if (p.Role == "mask") Assert.Equal("mask", g);
                        if (p.Role == "leader") Assert.Equal("MK-TEXT", g);
                    }
                    foreach (ProwBoard.Text t in it.Texts) Assert.Contains(ProwView.GroupOf(t), ProwBoard.DrawOrder);
                }
            Assert.Equal(71, skipped);                                               // the outlines the flattened regions of S-0015 came with
            Assert.Contains("mask", groups);
            Assert.Null(ProwView.GroupOf((ProwBoard.Path)null));
            Assert.Equal("MK-LINES", ProwView.GroupOf(new ProwBoard.Path { Layer = "MK-SOMETHING-NEW" }));
            Assert.Equal("MK-TEXT", ProwView.GroupOf(new ProwBoard.Text { Layer = "MK-SOMETHING-NEW" }));
            Assert.Equal("MK-TEXT", ProwView.GroupOf((ProwBoard.Text)null));
        }

        // ------------------------------------------------------------ exports

        [Fact]
        public void An_export_is_counted_as_the_dashboard_counted_it()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0031");
            HashSet<string> off = ProwView.DefaultOff();
            Assert.Equal(new[] { "MK-SKETCH", "MK-SNAPSHOT" }, off.OrderBy(x => x, StringComparer.Ordinal));
            ProwView.ExportCount all = ProwView.Count(sheet, new ProwChoices(), off, null);
            Assert.True(all.Any);
            Assert.Equal(170, all.Texts);                                           // the sheet's 170 lines of text
            Assert.True(all.Paths > 300, all.Paths.ToString());
            Assert.True(all.Layers >= 5, all.Layers.ToString());
            ProwView.ExportCount same = ProwView.Count(sheet, null, null, null);  // no choices, the layers left out by default
            Assert.Equal(all.Paths, same.Paths);
            Assert.Equal(all.Texts, same.Texts);

            // with the sketch geometry switched on there is more; with everything off, nothing
            ProwView.ExportCount more = ProwView.Count(sheet, null, new HashSet<string>(), null);
            Assert.True(more.Paths > all.Paths);
            var everything = new HashSet<string>(ProwBoard.Layers.Select(l => l.Id));
            ProwView.ExportCount none = ProwView.Count(sheet, null, everything, null);
            Assert.False(none.Any);
            Assert.Equal(0, none.Layers);
            Assert.StartsWith("Nothing to export", ProwView.ExportSummary(none, 1, false, false));
            Assert.StartsWith("Nothing to export", ProwView.ExportSummary(null, 1, false, false));

            // a view's area holds less than the sheet, and something
            ProwBoard.View v = sheet.Views.First(x => x.Id == "S-0031-V2");
            ProwView.ExportCount inView = ProwView.Count(sheet, null, off, v.Rect);
            Assert.True(inView.Any && inView.Paths < all.Paths && inView.Texts < all.Texts);
            Assert.False(ProwView.Count(sheet, null, off, new[] { -50.0, -50.0, -10.0, -10.0 }).Any);

            // a view that is ticked off is not exported; a region layer switched off takes its regions out
            var c = new ProwChoices();
            c.SetView(v.Id, false);
            ProwView.ExportCount without = ProwView.Count(sheet, c, off, null);
            Assert.True(without.Paths < all.Paths && without.Texts < all.Texts);
            ProwBoard.Sheet s15 = Board.Value.Sheet("S-0015");
            Assert.NotEmpty(s15.Regions);
            ProwView.ExportCount with = ProwView.Count(s15, null, off, null);
            var regionsOff = new HashSet<string>(off);
            regionsOff.Add(s15.Regions[0]);
            Assert.True(ProwView.Count(s15, null, regionsOff, null).Paths < with.Paths);
            Assert.False(ProwView.Count(null, null, null, null).Any);

            string summary = ProwView.ExportSummary(all, 20, true, true);
            Assert.Equal(all.Paths.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " line and region groups and 170 text lines on " + all.Layers +
                         " layers \u00b7 model 1:20 \u00b7 origin at the picked point \u00b7 the drawn area only", summary);
            Assert.EndsWith("sheet 1:1 \u00b7 origin at the sheet's bottom-left", ProwView.ExportSummary(all, 1, false, false));
            Assert.StartsWith("1 line and region group and 1 text line on 1 layer ", ProwView.ExportSummary(new ProwView.ExportCount { Paths = 1, Texts = 1, Layers = 1 }, 1, false, false));

            // a view says so itself: its own base point, what lies in it
            Assert.EndsWith("model 1:20 \u00b7 origin at the view's base point \u00b7 what lies in the view only", ProwView.ExportSummary(inView, 20, true, true, true));
            Assert.EndsWith("sheet 1:1 \u00b7 origin at the sheet's bottom-left \u00b7 what lies in the view only", ProwView.ExportSummary(inView, 1, false, true, true));
            Assert.StartsWith("Nothing to export: nothing of this view", ProwView.ExportSummary(none, 20, true, true, true));
        }

        [Fact]
        public void The_layers_of_a_sheet_are_counted_for_the_list()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0015");
            Dictionary<string, int> n = ProwView.LayerCounts(sheet, null);
            Assert.True(n["MK-HATCH"] > 0);
            Assert.All(sheet.Regions, r => Assert.True(n[r] > 0, r));
            Assert.False(n.ContainsKey("MK-IMAGE"));
            // what took a sketch's place is counted, the sketch it replaced is not
            int sketch = sheet.Items.Where(i => i.Superseded == null).SelectMany(i => i.Paths).Count(p => p.Layer == "MK-SKETCH");
            int have;
            n.TryGetValue("MK-SKETCH", out have);
            Assert.Equal(sketch, have);
            Assert.Empty(ProwView.LayerCounts(null, null));
            Assert.Equal("Cross-hatch", ProwView.RegionName("MK-REGION-CROSS-HATCH"));
            Assert.Equal("Concrete", ProwView.RegionName("MK-REGION-CONCRETE"));
            Assert.Equal("Other", ProwView.RegionName("other"));
            Assert.Equal("", ProwView.RegionName(null));
            Assert.All(sheet.Regions, r => Assert.Matches("^[A-Z0-9][a-z0-9 -]*$", ProwView.RegionName(r)));
        }

        [Fact]
        public void Areas_and_base_points_are_said_in_millimetres()
        {
            ProwBoard.SheetInfo info = Board.Value.Info("S-0031");
            Assert.Equal("Area 100.0 \u00d7 50.0 mm on the sheet.", ProwView.AreaText(new[] { 0, 0, 100 / ProwBoard.PT, 50 / ProwBoard.PT }));
            Assert.Equal("Area 100.0 \u00d7 50.0 mm on the sheet.", ProwView.AreaText(new[] { 100 / ProwBoard.PT, 50 / ProwBoard.PT, 0, 0 }));
            Assert.StartsWith("No area yet", ProwView.AreaText(null));
            Assert.Equal("Base point at 0.0, 0.0 mm from the sheet's bottom-left.", ProwView.BaseText(info, new[] { 0.0, info.H }));
            Assert.Equal("Base point at 841.0, 594.1 mm from the sheet's bottom-left.", ProwView.BaseText(info, new[] { info.W, 0.0 }));
            Assert.Equal("Base point: the sheet's bottom-left corner.", ProwView.BaseText(info, null));
            Assert.Equal(new[] { 95.0, 190.0, 205.0, 410.0 }, ProwView.Around(new[] { 100.0, 200.0, 200.0, 400.0 }, .05));
            Assert.Equal(new[] { 95.0, 190.0, 205.0, 410.0 }, ProwView.Around(new[] { 200.0, 400.0, 100.0, 200.0 }, .05));
            Assert.Null(ProwView.Around(null, .05));
        }

        // ------------------------------------------------------------ the hand-over page

        [Fact]
        public void The_register_lists_every_drawing_of_the_set()
        {
            List<string[]> rows = ProwView.Register(Data.Value, Board.Value);
            Assert.Equal(Data.Value.Register.Count, rows.Count);
            Assert.Equal(11, rows.Count);
            Assert.All(rows, r => Assert.Equal(5, r.Length));
            Assert.All(rows, r => Assert.All(r, cell => Assert.False(string.IsNullOrEmpty(cell))));
            ProwBoard.HandoverBlock block = Board.Value.Handover.Single(b => b.Type == "register");
            Assert.Equal(block.Head.Count, rows[0].Length);                         // a cell for every column the page has
            Assert.Equal(new[] { "1", "HTR-GHD-PR-BD-DR-S-0010", "General arrangement" }, rows[0].Take(3));
            Assert.StartsWith("Edit existing \u2014 Revit sheet \u201c", rows[0][3]);
            Assert.Equal("No markups", rows[0][4]);
            string[] s31 = rows.Single(r => r[1].EndsWith("S-0031", StringComparison.Ordinal));
            Assert.Equal("New drawing", s31[3]);
            Assert.Equal("299 markups", s31[4]);
            string[] last = rows[rows.Count - 1];
            Assert.EndsWith("S-0050", last[1]);
            Assert.Equal("New drawing \u2014 not generated yet", last[3]);
            Assert.Equal("Not generated yet", last[4]);
            // five edits and six new drawings, as the page's heading says
            Assert.Equal(5, rows.Count(r => r[3].StartsWith("Edit existing", StringComparison.Ordinal)));
            Assert.Equal(6, rows.Count(r => r[3].StartsWith("New drawing", StringComparison.Ordinal)));
            Assert.Empty(ProwView.Register(null, Board.Value));
            Assert.All(ProwView.Register(Data.Value, null), r => Assert.Equal("Not generated yet", r[4]));
        }

        [Fact]
        public void Every_hatch_has_a_swatch()
        {
            Assert.NotEmpty(Board.Value.Hatches);
            foreach (ProwBoard.Hatch h in Board.Value.Hatches)
            {
                List<double[]> segs = ProwView.Swatch(h, 40, 24);
                Assert.True(segs.Count > 0, h.Name);
                Assert.True(segs.Count < ProwView.SwatchLimit, h.Name + ": " + segs.Count);      // none is cut short
                Assert.All(segs, s => Assert.All(s, v => Assert.False(double.IsNaN(v) || double.IsInfinity(v))));
                // something of it is inside the swatch
                Assert.Contains(segs, s => Math.Max(s[0], s[2]) >= 0 && Math.Min(s[0], s[2]) <= 40 && Math.Max(s[1], s[3]) >= 0 && Math.Min(s[1], s[3]) <= 24);
            }
            // lines at 45 degrees, 5 mm apart: each runs up to the right, and they are 5 mm from each other
            var plain = new ProwBoard.Hatch();
            plain.Lines.Add(new[] { 45.0, 0, 0, 0, 5.0 });
            plain.Dashes.Add(new double[0]);
            List<double[]> lines = ProwView.Swatch(plain, 40, 24);
            Assert.All(lines, s => Assert.Equal(-(s[2] - s[0]), s[3] - s[1], 9));   // y is down: up to the right
            Assert.InRange(lines.Count, 8, 12);
            List<double> offsets = lines.Select(s => (s[0] + (s[1] - 24)) / Math.Sqrt(2)).OrderBy(v => v).ToList();
            for (int i = 1; i < offsets.Count; i++) Assert.Equal(5.0, offsets[i] - offsets[i - 1], 6);
            // dashes of 4 with gaps of 2 along a level line through the origin
            var dashed = new ProwBoard.Hatch();
            dashed.Lines.Add(new[] { 0.0, 0, 0, 0, 100.0 });
            dashed.Dashes.Add(new[] { 4.0, 2.0 });
            List<double[]> d = ProwView.Swatch(dashed, 40, 24).Where(s => Math.Abs(s[1] - 24) < 1e-9).OrderBy(s => s[0]).ToList();
            Assert.Equal(7, d.Count);
            Assert.All(d, s => Assert.Equal(4.0, s[2] - s[0], 9));
            Assert.Equal(6.0, d[1][0] - d[0][0], 9);
            Assert.Empty(ProwView.Swatch(null, 40, 24));
            Assert.Empty(ProwView.Swatch(plain, 0, 24));
            var flat = new ProwBoard.Hatch();
            flat.Lines.Add(new[] { 0.0, 0, 0, 0, 0.0 });                             // lines no distance apart: none
            flat.Dashes.Add(new double[0]);
            Assert.Empty(ProwView.Swatch(flat, 40, 24));
        }

        // ------------------------------------------------------------ jobs and steps

        [Fact]
        public void The_window_says_what_it_is_waiting_for()
        {
            Assert.Equal("Waiting for you in Revit: pick the two ends of the cut, then the side it looks at - Esc there gives up",
                         ProwView.Waiting(new ProwJob(ProwJobKind.PickCut, "S-0031-V3"), "Pick the cut\u2026"));
            Assert.Equal("Waiting for you in Revit: click the same point in the section - Esc there gives up",
                         ProwView.Waiting(new ProwJob(ProwJobKind.SetHeight, "S-0031-V2"), "Set height\u2026"));
            var two = new ProwJob(ProwJobKind.LineUp, "S-0031-V1") { How = "clicks" };
            two.Points.Add(new P(1, 2));
            two.Points.Add(new P(3, 4));
            Assert.Contains("the same two points in the plan, in the same order", ProwView.Waiting(two, ""));
            var one = new ProwJob(ProwJobKind.LineUp, "S-0031-V2") { How = "clicks" };
            one.Points.Add(new P(1, 2));
            Assert.Contains("the same point in the view", ProwView.Waiting(one, ""));
            Assert.Equal("Revit is at work: Line up 'Section 12'\u2026", ProwView.Waiting(new ProwJob(ProwJobKind.LineUp, "S-0031-V2") { How = "auto" }, "Line up 'Section 12'"));
            Assert.Equal("Waiting for you in Revit: Create Sheets is open there", ProwView.Waiting(new ProwJob { Kind = ProwJobKind.Classic, Which = "sheets" }, "Create Sheets\u2026"));
            Assert.Equal("Revit is at work: Build what's missing on this sheet\u2026", ProwView.Waiting(new ProwJob { Kind = ProwJobKind.BuildMissing }, "Build what's missing on this sheet"));
            Assert.Equal("Revit is at work: Set height\u2026", ProwView.Waiting(new ProwJob(ProwJobKind.Draw, "x"), "Set height\u2026"));
            Assert.Equal("Revit is at work\u2026", ProwView.Waiting(new ProwJob(ProwJobKind.Draw, "x"), null));
            foreach (ProwJobKind k in (ProwJobKind[])Enum.GetValues(typeof(ProwJobKind)))
            {
                string w = ProwView.Waiting(new ProwJob { Kind = k }, "Something");
                Assert.Equal(ProwView.Quiet(k), w.Length == 0);
            }
            Assert.True(ProwView.Quiet(ProwJobKind.Scan) && ProwView.Quiet(ProwJobKind.SaveChoices) && ProwView.Quiet(ProwJobKind.SaveSettings));
            Assert.Equal("", ProwView.Waiting(null, "x"));
            Assert.Equal(new[] { "Create Sheets", "Drafting Views", "Copy Markups", "Place Views", "the dialog" },
                         new[] { "sheets", "drafting", "copy", "place", "?" }.Select(ProwView.ClassicName));
        }

        [Fact]
        public void A_step_is_what_and_which()
        {
            string what, arg;
            Assert.True(ProwView.Step("sheet:S-0031", out what, out arg));
            Assert.Equal("sheet", what);
            Assert.Equal("S-0031", arg);
            Assert.True(ProwView.Step(" Markup : S-0031/23 ", out what, out arg));
            Assert.Equal("markup", what);
            Assert.Equal("S-0031/23", arg);
            Assert.True(ProwView.Step("action:S-0031-V2/height", out what, out arg));
            Assert.Equal("S-0031-V2/height", arg);
            Assert.True(ProwView.Step("click:10.5,20:3", out what, out arg));    // only the first colon parts them
            Assert.Equal("10.5,20:3", arg);
            Assert.True(ProwView.Step("menu:", out what, out arg));
            Assert.Equal("", arg);
            Assert.False(ProwView.Step("nothing", out what, out arg));
            Assert.False(ProwView.Step(":x", out what, out arg));
            Assert.False(ProwView.Step("", out what, out arg));
            Assert.False(ProwView.Step(null, out what, out arg));
        }
    }
}
