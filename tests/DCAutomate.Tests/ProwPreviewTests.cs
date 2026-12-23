using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The made-up model the PRoW Bridge window is opened with where there is
    /// no Revit (Lib/ProwPreview): every stage is a model ProwStatus can read,
    /// and every job changes it the way the button that asked for it says.
    /// </summary>
    public class ProwPreviewTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwScan> MidwayScan = new Lazy<ProwScan>(() => new ProwPreview(Data.Value, ProwPreview.Midway).Scan);

        private static ProwPreview Midway() { return new ProwPreview(Data.Value, MidwayScan.Value); }

        private static ProwStatus Status(ProwPreview p) { return ProwStatus.Of(Data.Value, p.Scan); }

        private static ProwResult Run(ProwPreview p, ProwJob job)
        {
            ProwResult got = null;
            int calls = 0;
            p.Run(job, r => { got = r; calls++; });
            Assert.Equal(1, calls);                                   // the callback comes at once, and once
            Assert.NotNull(got);
            Assert.NotNull(got.Scan);
            return got;
        }

        /// <summary>The job of an action, with the points a click action waits for.</summary>
        private static ProwJob JobOf(ProwAction a)
        {
            ProwJob j = a.Job;
            var job = new ProwJob
            {
                Kind = j.Kind, Sheet = j.Sheet, View = j.View, Markup = j.Markup, Target = j.Target, How = j.How, Which = j.Which,
                Again = j.Again, Choices = j.Choices, Settings = j.Settings,
            };
            for (int i = 0; i < a.Clicks; i++) job.Points.Add(new P(100 + 50 * i, 200 + 20 * i));
            return job;
        }

        private static void AddsUp(ProwStatus st)
        {
            Assert.Equal(st.Total, st.Done + st.Left + st.Failed);
            Assert.Equal(st.Total, st.Sheets.Sum(s => s.Total));
            Assert.Equal(st.Done, st.Sheets.Sum(s => s.Done));
            Assert.Equal(st.Left, st.Sheets.Sum(s => s.Left));
            Assert.Equal(st.Failed, st.Sheets.Sum(s => s.Failed));
            foreach (ProwSheetStatus s in st.Sheets)
            {
                Assert.Equal(s.Total, s.Done + s.Left + s.Failed);
                Assert.Equal(s.Total, s.Rows().Sum(r => r.Total));
                foreach (ProwViewStatus r in s.Rows())
                {
                    Assert.Equal(r.Total, r.Done + r.Left + r.Failed);
                    Assert.False(string.IsNullOrEmpty(r.Say), s.Sheet.Id + " " + (r.View != null ? r.View.Id : "itself"));
                    Assert.True(r.Actions.Count(a => a.Primary) <= 1, "two primary actions: " + r.Say);
                }
            }
            Assert.Equal(Data.Value.Sheets.Sum(s => s.Elements.Count), st.Marks.Count);
            int counted = st.Marks.Count(m => !st.NoteOf.ContainsKey(m.Key) &&
                                              (m.Value == ProwMark.Left || m.Value == ProwMark.Waiting || m.Value == ProwMark.Done ||
                                               m.Value == ProwMark.Already || m.Value == ProwMark.Failed));
            Assert.Equal(st.Total, counted);
        }

        // ------------------------------------------------------------ the stages

        [Theory]
        [InlineData("empty")]
        [InlineData("sheets")]
        [InlineData("midway")]
        [InlineData("done")]
        [InlineData("no such stage")]
        [InlineData(null)]
        public void Every_stage_is_a_model_the_status_can_read(string stage)
        {
            var p = new ProwPreview(Data.Value, stage);
            Assert.Contains(p.Stage, ProwPreview.Stages);
            Assert.False(p.Live);
            Assert.False(p.Busy);
            ProwStatus st = Status(p);
            Assert.Equal(10, st.Sheets.Count);
            Assert.True(st.Total > 1500, st.Total.ToString());
            AddsUp(st);
        }

        [Fact]
        public void A_stage_is_the_same_every_time()
        {
            foreach (string stage in ProwPreview.Stages)
            {
                ProwStatus a = Status(new ProwPreview(Data.Value, stage)), b = Status(new ProwPreview(Data.Value, stage));
                Assert.Equal(a.Total, b.Total);
                Assert.Equal(a.Done, b.Done);
                Assert.Equal(a.Failed, b.Failed);
                Assert.Equal(a.NeedsYou, b.NeedsYou);
                Assert.Equal(a.Sheets.SelectMany(s => s.Rows()).Select(r => r.Say), b.Sheets.SelectMany(s => s.Rows()).Select(r => r.Say));
            }
        }

        [Fact]
        public void An_unknown_stage_is_midway()
        {
            Assert.Equal(ProwPreview.Midway, new ProwPreview(Data.Value, "somewhere").Stage);
            Assert.Equal(ProwPreview.Done, new ProwPreview(Data.Value, " DONE ").Stage);
        }

        [Fact]
        public void Empty_is_no_project_at_all()
        {
            var p = new ProwPreview(Data.Value, "empty");
            ProwScan scan = p.Scan;
            Assert.False(scan.HasModel);
            Assert.Empty(scan.Sheets);
            ProwStatus st = Status(p);
            Assert.Equal(0, st.Done);
            Assert.All(st.Sheets, s => Assert.Equal("Not in the model yet", s.Say));
            Assert.Equal("10 sheets to create", st.NeedsYou[0]);
            // nothing about a model can be done, and the window is told so
            ProwResult r = Run(p, new ProwJob { Kind = ProwJobKind.Classic, Which = "sheets" });
            Assert.False(r.Ok);
            Assert.Equal("No project is open in Revit.", r.Message);
            Assert.False(r.Scan.HasModel);
            Assert.True(Run(p, new ProwJob { Kind = ProwJobKind.Scan }).Ok);
        }

        [Fact]
        public void Sheets_is_every_sheet_and_nothing_else()
        {
            var p = new ProwPreview(Data.Value, "sheets");
            ProwScan scan = p.Scan;
            Assert.True(scan.HasModel);
            Assert.Equal(ProwPreview.ModelName, scan.Model);
            Assert.Equal(Data.Value.Sheets.Select(s => s.Id), scan.Sheets.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Empty(scan.Homes);
            Assert.Empty(scan.Drawn);
            Assert.Empty(scan.Failed);
            Assert.True(scan.Choices.IsEmpty);
            Assert.Contains(Prow.PreferredTextType, scan.TextTypes);
            Assert.Contains(Prow.PreferredRegionType, scan.RegionTypes);
            ProwStatus st = Status(p);
            Assert.Equal(0, st.Done);
            Assert.DoesNotContain(st.NeedsYou, n => n.Contains("to create"));
            Assert.Contains(st.NeedsYou, n => n.EndsWith("to line up", StringComparison.Ordinal));
            Assert.All(st.Sheets, s => Assert.NotNull(s.Fact));
            Assert.All(st.Sheets.Where(s => s.Total > 0), s => Assert.EndsWith("to go", s.Say));
            // the sheets' own notes can be drawn at once; the views wait for their homes
            Assert.Contains(ProwMark.Left, st.Marks.Values);
            Assert.Contains(ProwMark.Waiting, st.Marks.Values);
        }

        [Fact]
        public void Midway_shows_every_kind_of_thing_the_window_has_to_show()
        {
            var p = new ProwPreview(Data.Value, "midway");
            ProwScan scan = p.Scan;
            ProwStatus st = Status(p);
            AddsUp(st);
            List<ProwViewStatus> rows = st.Sheets.SelectMany(s => s.Rows()).ToList();

            foreach (ProwStep step in new[] { ProwStep.Off, ProwStep.NeedsView, ProwStep.CanBuild, ProwStep.NeedsHeight, ProwStep.NeedsDrawing,
                                              ProwStep.NeedsPlacing, ProwStep.Done })
                Assert.True(rows.Any(r => r.Step == step), "no row at step " + step);
            foreach (ProwMark mark in new[] { ProwMark.None, ProwMark.Out, ProwMark.Left, ProwMark.Waiting, ProwMark.Done, ProwMark.Already, ProwMark.Failed })
                Assert.True(st.Marks.Values.Contains(mark), "no markup stands as " + mark);

            Assert.Equal(3, st.Failed);
            Assert.Equal(3, scan.Failed.Count);
            Assert.Single(scan.Already);
            Assert.Single(scan.Choices.ViewsOut);
            Assert.Equal(2, scan.Choices.Out.Count);
            Assert.Single(scan.Choices.In);
            Assert.True(st.Done > 200, st.Done.ToString());
            Assert.True(st.Left > 200, st.Left.ToString());

            // the plans are lined up, S-0040's pile layout in one of its two parts
            foreach (Prow.ViewDef v in Data.Value.Sheets.SelectMany(s => s.Views).Where(v => v.Kind == "plan" && v.Parts.Count == 0))
            {
                ProwHome h = scan.HomeOf(v.Id);
                Assert.NotNull(h);
                Assert.Equal("plan", h.Kind);
                Assert.True(h.OnSheet);
            }
            ProwViewStatus parts = rows.Single(r => r.Parts.Count > 0);
            Assert.StartsWith("Drawn part by part", parts.Say);
            Assert.NotNull(parts.Parts[0].Home);
            Assert.Null(parts.Parts[1].Home);
            Assert.Equal(ProwStep.NeedsView, parts.Parts[1].Step);
            Assert.StartsWith("Line up '", parts.Parts[1].Actions.First(a => a.Primary).Label);      // a plan on the sheet nobody lined up yet

            // sections: built and drawn, built and waiting, ready to build, needing a view
            Assert.Contains(rows, r => r.Home != null && r.Home.Made && !r.Home.NeedsHeight && r.Done > 0);
            Assert.Contains(rows, r => r.Step == ProwStep.NeedsHeight && r.Home.Made && r.Action("height").Primary && r.Action("height").Clicks == 1);
            Assert.Contains(rows, r => r.Step == ProwStep.CanBuild && r.Action("section") != null && r.Action("section").Primary);
            Assert.Contains(rows, r => r.Step == ProwStep.CanBuild && r.Action("drafting") != null && r.Action("drafting").Primary);
            Assert.Contains(rows, r => r.Step == ProwStep.NeedsPlacing && r.Action("place").Primary);
            Assert.Contains(rows, r => r.Home != null && r.Home.OtherSheet != null && r.Say.StartsWith("On sheet ", StringComparison.Ordinal));
            Assert.Contains(rows, r => r.Notes.Contains("The grids are 40 mm from where AK drew them"));
            // what all the grids of a view share is said once: the PDF draws none of the four on S-0030's plan
            ProwViewStatus layout = rows.Single(r => r.View != null && r.View.Id == "S-0030-V1");
            Assert.Equal(4, layout.View.Grids.Count);
            Assert.Single(layout.Notes, n => n.StartsWith("The PDF draws no grids on this plan.", StringComparison.Ordinal));
            Assert.Contains(rows, r => r.Step == ProwStep.Off && r.Say == "Left out" && r.Action("toggle").Label == "Put it back in");
            // a section is in front: the sections without a view can be lined up with it, and a cut can be picked
            Assert.Equal("section", scan.Open.Kind);
            Assert.Contains(rows, r => r.Step == ProwStep.NeedsView && r.Action("cut") != null && r.Action("cut").Disabled == null);
            Assert.Contains(rows, r => r.Actions.Any(a => a.Id == "lineup" && a.Label == "Line up '" + scan.Open.Name + "'"));

            Assert.Contains(st.NeedsYou, n => n.EndsWith("to line up", StringComparison.Ordinal));
            Assert.Contains(st.NeedsYou, n => n.EndsWith("waiting for a height", StringComparison.Ordinal));
            Assert.Contains("3 markups Revit would not draw", st.NeedsYou);
        }

        [Fact]
        public void Done_has_nothing_left()
        {
            var p = new ProwPreview(Data.Value, "done");
            ProwStatus st = Status(p);
            AddsUp(st);
            Assert.Equal(0, st.Left);
            Assert.Equal(0, st.Failed);
            Assert.Equal(st.Total, st.Done);
            Assert.Empty(st.NeedsYou);
            Assert.All(st.Sheets, s => Assert.True(s.Say == "All drawn" || s.Say == "Nothing to draw", s.Sheet.Id + ": " + s.Say));
            Assert.All(st.Sheets.SelectMany(s => s.Rows()), r => Assert.True(r.Step == ProwStep.Done, (r.View != null ? r.View.Id : r.SheetId) + ": " + r.Step + " " + r.Say));
            Assert.DoesNotContain(ProwMark.Left, st.Marks.Values);
            Assert.DoesNotContain(ProwMark.Waiting, st.Marks.Values);
            Assert.DoesNotContain(ProwMark.Failed, st.Marks.Values);
            ProwScan scan = p.Scan;
            Assert.All(Data.Value.Sheets.SelectMany(s => s.Views).Where(v => v.Parts.Count == 0), v => Assert.NotNull(scan.HomeOf(v.Id)));
            Assert.All(scan.Homes.Values, h => Assert.True(h.OnSheet && !h.NeedsHeight, h.Name));
            Assert.Equal("sheet", scan.Open.Kind);
        }

        // ------------------------------------------------------------ what it hands out

        [Fact]
        public void The_scan_it_hands_out_is_a_copy()
        {
            var p = new ProwPreview(Data.Value, "midway");
            ProwScan a = p.Scan;
            int homes = a.Homes.Count, drawn = a.Drawn.Values.Sum(d => d.Count);
            a.Homes.Clear();
            a.Drawn.Values.First().Clear();
            a.Choices.SetView("S-0031-V1", false);
            a.Settings.Sketch = true;
            a.Sheets.Clear();
            a.Open.Name = "changed";
            a.Placed.Values.First()[0].HomeOf = "changed";
            ProwScan b = p.Scan;
            Assert.Equal(homes, b.Homes.Count);
            Assert.Equal(drawn, b.Drawn.Values.Sum(d => d.Count));
            Assert.DoesNotContain("S-0031-V1", b.Choices.ViewsOut);
            Assert.False(b.Settings.Sketch);
            Assert.Equal(10, b.Sheets.Count);
            Assert.NotEqual("changed", b.Open.Name);
            Assert.DoesNotContain(b.Placed.Values.SelectMany(l => l), x => x.HomeOf == "changed");
            Assert.Null(ProwPreview.Copy(null));
            // and the result of a job is not the scan of the next one
            ProwResult r1 = Run(p, new ProwJob { Kind = ProwJobKind.Scan });
            r1.Scan.Homes.Clear();
            Assert.Equal(homes, Run(p, new ProwJob { Kind = ProwJobKind.Scan }).Scan.Homes.Count);
        }

        [Fact]
        public void A_model_given_is_where_it_starts()
        {
            ProwPreview p = Midway();
            Assert.Equal("", p.Stage);
            Assert.Equal(Status(new ProwPreview(Data.Value, "midway")).Done, Status(p).Done);
            Assert.False(new ProwPreview(Data.Value, (ProwScan)null).Scan.HasModel);
        }

        [Fact]
        public void Choices_and_settings_are_kept()
        {
            ProwPreview p = Midway();
            ProwStatus before = Status(p);
            ProwViewStatus row = before.Sheets.SelectMany(s => s.Rows()).First(r => r.View != null && r.Total > 3 && r.Action("toggle") != null && r.Step != ProwStep.Off);
            ProwChoices c = p.Scan.Choices;
            c.SetView(row.View.Id, false);
            ProwResult r = Run(p, new ProwJob { Kind = ProwJobKind.SaveChoices, Choices = c });
            Assert.True(r.Ok);
            Assert.True(r.Scan.Choices.SameAs(c));
            c.Set("S-0031/1", false);                                // what was handed over is copied, not kept
            Assert.DoesNotContain("S-0031/1", p.Scan.Choices.Out);
            ProwStatus after = Status(p);
            ProwViewStatus off = after.Row(row.View.Id);
            Assert.Equal(ProwStep.Off, off.Step);
            Assert.StartsWith("Left out", off.Say);                  // and, where something of it is drawn, how much still is
            Assert.Equal(row.Done > 0, off.Say.EndsWith("still drawn"));
            Assert.Equal(row.Done > 0, off.Action("erase") != null);
            Assert.Equal(before.Total - row.Total, after.Total);

            ProwSettings s = p.Scan.Settings;
            Assert.False(s.Sketch);
            s.Sketch = true;
            s.TextType = "2.5mm Arial";
            r = Run(p, new ProwJob { Kind = ProwJobKind.SaveSettings, Settings = s });
            Assert.True(r.Scan.Settings.Sketch);
            Assert.Equal("2.5mm Arial", r.Scan.Settings.TextType);
            Assert.True(Status(p).Total > after.Total);              // the sketched bridge and ground count now
        }

        [Fact]
        public void Hold_keeps_a_job_waiting_as_Revit_does_while_points_are_picked()
        {
            ProwPreview p = Midway();
            ProwViewStatus row = Status(p).Sheets.SelectMany(s => s.Rows()).First(r => r.View != null && r.Action("draw") != null);
            p.Hold = true;
            ProwResult got = null;
            p.Run(JobOf(row.Action("draw")), r => got = r);
            Assert.Null(got);
            Assert.True(p.Busy);
            Assert.Equal(row.Left, Status(p).Row(row.View.Id).Left);         // nothing happened yet

            ProwResult refused = null;                                       // one job at a time
            p.Run(new ProwJob { Kind = ProwJobKind.Scan }, r => refused = r);
            Assert.False(refused.Ok);

            p.Release();
            Assert.False(p.Busy);
            Assert.NotNull(got);
            Assert.True(got.Ok);
            Assert.Equal(0, Status(p).Row(row.View.Id).Left);
            p.Release();                                                     // nothing waits: nothing happens

            // reading the model and keeping the ticks do not wait
            Assert.True(Run(p, new ProwJob { Kind = ProwJobKind.Scan }).Ok);
            Assert.True(Run(p, new ProwJob { Kind = ProwJobKind.SaveChoices, Choices = new ProwChoices() }).Ok);
            Assert.False(p.Busy);
        }

        [Fact]
        public void Another_model_in_front_is_told_to_the_window()
        {
            var p = new ProwPreview(Data.Value, "sheets");
            ProwScan told = null;
            p.Changed += s => told = s;
            p.Switch("done");
            Assert.NotNull(told);
            Assert.Equal(ProwPreview.Done, p.Stage);
            Assert.Equal(0, ProwStatus.Of(Data.Value, told).Left);
            p.Switch("empty");
            Assert.False(told.HasModel);
        }

        // ------------------------------------------------------------ what the buttons do

        /// <summary>Every button of every row of a stage, each pressed on a model of its own.</summary>
        private static IEnumerable<KeyValuePair<ProwViewStatus, ProwAction>> Buttons(ProwStatus st)
        {
            foreach (ProwSheetStatus s in st.Sheets)
                foreach (ProwViewStatus row in s.Rows())
                    foreach (ProwAction a in row.Actions)
                        yield return new KeyValuePair<ProwViewStatus, ProwAction>(row, a);
        }

        [Theory]
        [InlineData("sheets")]
        [InlineData("midway")]
        [InlineData("done")]
        public void Every_button_does_what_its_label_says(string stage)
        {
            ProwScan start = stage == "midway" ? MidwayScan.Value : new ProwPreview(Data.Value, stage).Scan;
            ProwStatus st = ProwStatus.Of(Data.Value, start);
            var pressed = new HashSet<string>(StringComparer.Ordinal);
            int refusals = 0, buttons = 0;
            foreach (KeyValuePair<ProwViewStatus, ProwAction> b in Buttons(st))
            {
                ProwViewStatus row = b.Key;
                ProwAction a = b.Value;
                string what = (row.View != null ? row.View.Id : row.SheetId) + " '" + a.Label + "' (" + a.Id + ")";
                Assert.False(string.IsNullOrEmpty(a.Label), what);
                Assert.False(string.IsNullOrEmpty(a.Tip), what);
                if (a.Clicks > 0) Assert.False(string.IsNullOrEmpty(a.Ask), what);
                if (a.Toggle || a.Disabled != null) continue;

                var p = new ProwPreview(Data.Value, start);
                ProwResult r = Run(p, JobOf(a));
                Assert.False(string.IsNullOrEmpty(r.Message), what);
                if (!r.Ok)
                {
                    // the one thing that is refused: a view with none of AK's grids, lined up with a view that is not on
                    // its sheet. It says what to do instead, and that is offered and works
                    Assert.True(a.Id == "lineup" && a.Job.How == "auto", what + ": " + r.Message);
                    Assert.EndsWith("line it up by clicking.", r.Message);
                    Assert.Null(ProwStatus.Of(Data.Value, r.Scan).Row(row.View.Id).Home ?? row.Home);
                    ProwAction clicks = row.Action("clicks");
                    Assert.True(clicks != null && clicks.Disabled == null, what);
                    Assert.True(Run(p, JobOf(clicks)).Ok, what);
                    Assert.NotNull(p.Scan.HomeOf(row.View.Id));
                    refusals++;
                    continue;
                }
                ProwStatus after = ProwStatus.Of(Data.Value, r.Scan);
                AddsUp(after);
                ProwViewStatus now = row.View != null ? after.Row(row.View.Id) : after.Sheet(row.SheetId).Own;
                pressed.Add(a.Id);
                buttons++;
                switch (a.Id)
                {
                    case "draw":
                        if (a.Label.StartsWith("Draw ", StringComparison.Ordinal))
                        {
                            Assert.True(0 == now.Left, what);
                            Assert.True(row.Done + row.Left == now.Done, what);
                            Assert.True(row.Failed == now.Failed, what);
                        }
                        else
                        {
                            Assert.StartsWith("Try ", a.Label);
                            Assert.True(0 == now.Failed, what);
                            Assert.True(row.Done + row.Failed == now.Done, what);
                        }
                        break;
                    case "again":
                        Assert.True(0 == now.Left, what);
                        Assert.True(now.Done >= row.Done, what);
                        break;
                    case "erase":
                        Assert.Empty(r.Scan.DrawnIn(row.Key));
                        Assert.True(now.Done == (row.View == null ? r.Scan.Already.Count(id => id.StartsWith(row.SheetId + "/", StringComparison.Ordinal)) : 0), what);
                        break;
                    case "drafting":
                        Assert.True(now.Home != null && now.Home.Kind == "drafting", what);
                        Assert.True(now.Home.Name == row.View.Name, what);
                        Assert.True(now.Left == 0 && now.Ready, what);
                        break;
                    case "lineup":
                    case "clicks":
                        Assert.True(now.Home != null && now.Home.OfModel && !now.Home.NeedsHeight, what);
                        Assert.True(now.Home.OnSheet, what);
                        Assert.True(now.Left == 0, what);
                        if (a.Id == "clicks") Assert.Contains("click", now.Home.By);
                        if (a.Label.StartsWith("Line up '", StringComparison.Ordinal))
                            Assert.Contains("'" + now.Home.Name + "'", a.Label);
                        break;
                    case "section":
                    case "cut":
                        Assert.True(now.Home != null && now.Home.Made && now.Home.NeedsHeight, what);
                        Assert.True(now.Step == ProwStep.NeedsHeight, what);
                        Assert.True(now.Done == 0, what);
                        break;
                    case "height":
                        Assert.True(now.Home != null && !now.Home.NeedsHeight, what);
                        Assert.True(now.Left == 0, what);
                        break;
                    case "place":
                        Assert.True(now.Home.OnSheet, what);
                        Assert.True(now.Action("place") == null, what);
                        break;
                    case "forget":
                        Assert.True(now.Home == null, what);
                        Assert.True(now.Done == 0, what);
                        break;
                    case "open":
                        if (row.View != null) Assert.True(r.Scan.Open.HomeOf == row.View.Id, what);
                        else Assert.True(r.Scan.Open.Kind == "sheet" && r.Scan.Open.SheetId == row.SheetId, what);
                        break;
                    default:
                        Assert.Fail("a button nobody checks: " + what);
                        break;
                }
            }
            Assert.True(refusals < buttons / 4, refusals + " refusals for " + buttons + " buttons that did their job");
            if (stage == "midway")
                Assert.Equal(new[] { "again", "clicks", "cut", "drafting", "draw", "erase", "forget", "height", "lineup", "open", "place", "section" },
                             pressed.OrderBy(x => x, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData("sheets")]
        [InlineData("midway")]
        [InlineData("done")]
        public void The_buttons_of_a_sheet_do_what_they_say(string stage)
        {
            ProwScan start = stage == "midway" ? MidwayScan.Value : new ProwPreview(Data.Value, stage).Scan;
            ProwStatus st = ProwStatus.Of(Data.Value, start);
            foreach (ProwSheetStatus s in st.Sheets)
            {
                Assert.Equal(new[] { "open", "build" }, s.Actions.Select(a => a.Id));
                var p = new ProwPreview(Data.Value, start);
                ProwResult r = Run(p, JobOf(s.Actions[0]));
                Assert.True(r.Ok, r.Message);
                Assert.Equal(s.Sheet.Id, r.Scan.Open.SheetId);

                p = new ProwPreview(Data.Value, start);
                r = Run(p, JobOf(s.Actions[1]));
                Assert.True(r.Ok, r.Message);
                ProwStatus after = ProwStatus.Of(Data.Value, r.Scan);
                AddsUp(after);
                ProwSheetStatus now = after.Sheet(s.Sheet.Id);
                // what is left on the sheet needs a click, or is what Revit would not draw
                foreach (ProwViewStatus row in now.Rows())
                {
                    string what = s.Sheet.Id + " " + (row.View != null ? row.View.Id : "itself") + ": " + row.Say;
                    Assert.True(row.Step != ProwStep.CanBuild, what);
                    Assert.True(!row.Ready || row.Left == 0, what);
                    Assert.True(row.Step != ProwStep.NeedsPlacing || row.Home.OtherSheet != null, what);
                }
                Assert.True(now.Done >= s.Done, s.Sheet.Id);
                // and no other sheet was touched
                foreach (ProwSheetStatus other in after.Sheets.Where(o => o.Sheet.Id != s.Sheet.Id))
                    Assert.Equal(st.Sheet(other.Sheet.Id).Done, other.Done);
                if (now.Left + now.Failed > 0) Assert.NotEmpty(r.Report);
            }
        }

        [Fact]
        public void Build_whats_missing_for_everything_leaves_only_what_needs_a_click()
        {
            ProwPreview p = Midway();
            ProwStatus before = Status(p);
            ProwResult r = Run(p, new ProwJob { Kind = ProwJobKind.BuildMissing });
            Assert.True(r.Ok, r.Message);
            Assert.Contains("drawn", r.Message);
            ProwStatus after = ProwStatus.Of(Data.Value, r.Scan);
            AddsUp(after);
            Assert.True(after.Done > before.Done);
            Assert.Equal(before.Failed, after.Failed);                       // what would not draw is not tried behind the user's back
            foreach (ProwViewStatus row in after.Sheets.SelectMany(s => s.Rows()))
            {
                Assert.NotEqual(ProwStep.CanBuild, row.Step);
                Assert.True(!row.Ready || row.Left == 0, row.Say);
            }
            Assert.Contains(after.Sheets.SelectMany(s => s.Rows()), row => row.Step == ProwStep.NeedsHeight);      // the sections it built wait for their click
            Assert.NotEmpty(r.Report);
            // a second go finds nothing more
            ProwResult again = Run(p, new ProwJob { Kind = ProwJobKind.BuildMissing });
            Assert.Equal("Nothing was missing that could be built without a click.", again.Message);
            Assert.Equal(after.Done, ProwStatus.Of(Data.Value, again.Scan).Done);
            // a view that is ticked off is left alone
            string off = MidwayScan.Value.Choices.ViewsOut.Single();
            Assert.Null(r.Scan.HomeOf(off));
        }

        [Fact]
        public void From_sheets_alone_the_whole_set_can_be_built_with_the_buttons()
        {
            var p = new ProwPreview(Data.Value, "sheets");
            Run(p, new ProwJob { Kind = ProwJobKind.BuildMissing });
            // press what each row offers first, until nothing offers anything
            for (int round = 0; round < 12; round++)
            {
                ProwStatus st = Status(p);
                List<KeyValuePair<ProwViewStatus, ProwAction>> next = Buttons(st)
                    .Where(b => b.Value.Primary && b.Value.Disabled == null && !b.Value.Toggle).ToList();
                if (next.Count == 0) break;
                foreach (KeyValuePair<ProwViewStatus, ProwAction> b in next)
                {
                    ProwViewStatus row = b.Key;
                    ProwViewStatus now = row.View != null ? Status(p).Row(row.View.Id) : Status(p).Sheet(row.SheetId).Own;
                    ProwAction a = now.Actions.FirstOrDefault(x => x.Primary && x.Disabled == null && !x.Toggle);
                    if (a != null) Assert.True(Run(p, JobOf(a)).Ok, a.Label);
                }
                Run(p, new ProwJob { Kind = ProwJobKind.BuildMissing });
            }
            ProwStatus end = Status(p);
            AddsUp(end);
            // what is left is what only a person in Revit can give: a view to line up
            Assert.Equal(0, end.Failed);
            Assert.All(end.Sheets.SelectMany(s => s.Rows()).Where(r => r.Left > 0), r => Assert.Equal(ProwStep.NeedsView, r.Step));
            Assert.True(end.Done > end.Total / 2, end.Done + " of " + end.Total);
        }

        [Fact]
        public void A_job_that_cannot_be_done_says_why_and_changes_nothing()
        {
            ProwPreview p = Midway();
            int homes = p.Scan.Homes.Count;
            Func<ProwJob, string> refused = job =>
            {
                ProwResult r = Run(p, job);
                Assert.False(r.Ok);
                Assert.False(string.IsNullOrEmpty(r.Message));
                Assert.Equal(homes, r.Scan.Homes.Count);
                return r.Message;
            };
            refused(new ProwJob(ProwJobKind.Draw, "S-9999-V1"));
            refused(new ProwJob { Kind = ProwJobKind.Draw, Sheet = "S-9999" });
            refused(new ProwJob(ProwJobKind.Place, "S-9999-V1"));
            refused(new ProwJob { Kind = ProwJobKind.Classic, Which = "nothing" });
            refused(new ProwJob { Kind = ProwJobKind.Show, Sheet = "S-9999" });
            ProwViewStatus plan = Status(p).Sheets.SelectMany(s => s.Rows()).First(r => r.View != null && r.View.Kind == "plan" && r.Home != null);
            Assert.Contains("2 points", refused(new ProwJob(ProwJobKind.LineUp, plan.View.Id) { How = "clicks", Again = true }));
            ProwViewStatus waiting = Status(p).Sheets.SelectMany(s => s.Rows()).First(r => r.Step == ProwStep.NeedsHeight);
            Assert.Contains("one point", refused(new ProwJob(ProwJobKind.SetHeight, waiting.View.Id)));
            ProwViewStatus detail = Status(p).Sheets.SelectMany(s => s.Rows()).First(r => r.View != null && !r.View.OfModel);
            refused(new ProwJob(ProwJobKind.LineUp, detail.View.Id) { How = "auto" });
            refused(new ProwJob(ProwJobKind.BuildSection, detail.View.Id));
            refused(new ProwJob(ProwJobKind.BuildSection, plan.View.Id));
            // a plan cannot be lined up with the section that is in front
            ProwViewStatus part = Status(p).Sheets.SelectMany(s => s.Rows()).First(r => r.IsPart && r.Home == null);
            Assert.Contains("is not a plan", refused(new ProwJob(ProwJobKind.LineUp, part.View.Id) { How = "auto" }));
        }

        [Fact]
        public void The_classic_dialogs_and_the_hatches_change_the_model_as_they_would()
        {
            var p = new ProwPreview(Data.Value, "sheets");
            ProwResult r = Run(p, new ProwJob { Kind = ProwJobKind.Classic, Which = "sheets" });
            Assert.True(r.Ok);
            Assert.Equal("Create Sheets found every sheet in line.", r.Message);

            r = Run(p, new ProwJob { Kind = ProwJobKind.Classic, Which = "drafting" });
            Assert.True(r.Ok, r.Message);
            ProwStatus st = ProwStatus.Of(Data.Value, r.Scan);
            Assert.All(st.Sheets.SelectMany(s => s.Views).Where(v => v.View.Parts.Count == 0 || v.Home != null), v => Assert.Equal("drafting", v.Home.Kind));
            Assert.Contains(st.Sheets.SelectMany(s => s.Views), v => v.Step == ProwStep.NeedsPlacing);
            Assert.All(st.Sheets, s => Assert.Equal(0, s.Own.Done));                 // Drafting Views draws in the views only

            r = Run(p, new ProwJob { Kind = ProwJobKind.Classic, Which = "place" });
            Assert.True(r.Ok, r.Message);
            st = ProwStatus.Of(Data.Value, r.Scan);
            Assert.DoesNotContain(st.Sheets.SelectMany(s => s.Views), v => v.Step == ProwStep.NeedsPlacing);

            Assert.True(Run(p, new ProwJob { Kind = ProwJobKind.Classic, Which = "copy" }).Ok);

            int types = p.Scan.RegionTypes.Count;
            r = Run(p, new ProwJob { Kind = ProwJobKind.Hatches });
            Assert.True(r.Ok);
            Assert.Equal(Data.Value.Styles.FillPatterns.Count, r.Report.Count);
            Assert.Equal(types + Data.Value.Styles.FillPatterns.Count, r.Scan.RegionTypes.Count);
            r = Run(p, new ProwJob { Kind = ProwJobKind.Hatches });
            Assert.Empty(r.Report);
            Assert.StartsWith("The model has every PRoW fill pattern", r.Message);
        }

        [Fact]
        public void A_part_lined_up_takes_its_markups_out_of_the_whole_view()
        {
            var p = new ProwPreview(Data.Value, "sheets");
            ProwStatus st = Status(p);
            ProwViewStatus whole = st.Sheets.SelectMany(s => s.Views).Single(v => v.Parts.Count > 0);
            Assert.False(ProwStatus.InParts(whole.View, p.Scan));
            // somebody opens a plan and lines the first part up with it by two clicks
            ProwAction clicks = Status(p).Row(whole.Parts[0].View.Id).Action("clicks");
            Assert.Null(clicks.Disabled);                                           // a plan is in front in this stage
            Assert.Equal(2, clicks.Clicks);
            ProwResult r = Run(p, JobOf(clicks));
            Assert.True(r.Ok, r.Message);
            Assert.True(ProwStatus.InParts(whole.View, r.Scan));
            ProwStatus after = ProwStatus.Of(Data.Value, r.Scan);
            Assert.Equal("two clicks", after.Row(whole.Parts[0].View.Id).Home.By);
            Assert.StartsWith("Drawn part by part", after.Row(whole.View.Id).Say);
            Assert.Equal(0, after.Row(whole.Parts[0].View.Id).Left);
            Assert.True(after.Row(whole.Parts[0].View.Id).Done > 0);
            // forgetting it makes the view whole again
            r = Run(p, new ProwJob(ProwJobKind.Forget, whole.Parts[0].View.Id));
            Assert.True(r.Ok, r.Message);
            Assert.False(ProwStatus.InParts(whole.View, r.Scan));
        }
    }
}
