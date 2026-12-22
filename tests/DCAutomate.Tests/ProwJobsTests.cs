using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The jobs of the PRoW Bridge window (Lib/ProwJobs): one at a time to a
    /// host that answers at once (the made-up model) or later, in the middle
    /// of its own call (Revit); what waits, what is refused, and what was
    /// ticked standing over the scans that come in meanwhile.
    /// </summary>
    public class ProwJobsTests
    {
        /// <summary>A host that answers when it is told to, as Revit does, or at once.</summary>
        private sealed class Host : IProwHost
        {
            public bool Sync, Elsewhere, Throws, Twice, Silent;
            public readonly List<ProwJob> Ran = new List<ProwJob>();
            /// <summary>The choices and settings it has kept, as a model would.</summary>
            public ProwChoices Choices = new ProwChoices();
            public ProwSettings Settings = new ProwSettings();
            public Func<ProwJob, ProwResult> Answer;
            private ProwJob _job;
            private Action<ProwResult> _done;

            public bool Live { get { return false; } }
            public bool Busy { get { return Elsewhere || _job != null; } }
            public bool Holding { get { return _job != null; } }
            public event Action<ProwScan> Changed;

            public ProwScan Scan()
            {
                return new ProwScan { HasModel = true, Model = "Test", Choices = Choices.Copy(), Settings = Settings.Copy() };
            }

            public void Tell() { Action<ProwScan> changed = Changed; if (changed != null) changed(Scan()); }

            private ProwResult Do(ProwJob job)
            {
                if (Answer != null) return Answer(job);
                if (job.Kind == ProwJobKind.SaveChoices) Choices = job.Choices.Copy();
                if (job.Kind == ProwJobKind.SaveSettings) Settings = job.Settings.Copy();
                return new ProwResult { Message = job.Kind.ToString(), Scan = Scan() };
            }

            public void Run(ProwJob job, Action<ProwResult> done)
            {
                if (Throws) throw new InvalidOperationException("the host fell over\r\nsecond line");
                if (Busy)
                {
                    done(new ProwResult { Ok = false, Message = "busy" });
                    return;
                }
                Ran.Add(job);
                if (Silent) return;
                if (Sync)
                {
                    ProwResult r = Do(job);
                    done(r);
                    if (Twice) done(r);
                    return;
                }
                _job = job;
                _done = done;
            }

            /// <summary>The job under way comes back: the host is free before it says so, as ProwSession is.</summary>
            public void Finish()
            {
                Assert.NotNull(_job);
                ProwJob job = _job;
                Action<ProwResult> done = _done;
                _job = null;
                _done = null;
                done(Do(job));
            }
        }

        private sealed class Rig
        {
            public readonly Host Host = new Host();
            public readonly ProwJobs Jobs;
            public readonly List<Action> Later = new List<Action>();
            public readonly List<string> Log = new List<string>();
            public readonly List<ProwResult> Results = new List<ProwResult>();
            public Action<ProwJobs.Pending, ProwResult> OnFinished;

            public Rig(bool sync, bool later = true)
            {
                Host.Sync = sync;
                Jobs = new ProwJobs(Host, later ? (Action<Action>)(a => Later.Add(a)) : null);
                Jobs.Changed += () => Log.Add("changed" + (Jobs.Busy ? " busy" : ""));
                Jobs.Finished += (p, r) =>
                {
                    Log.Add("finished " + p.Job.Kind + (r.Ok ? "" : " failed"));
                    Results.Add(r);
                    if (OnFinished != null) OnFinished(p, r);
                };
                Jobs.Failed += ex => Log.Add("failed: " + ex.Message);
            }

            /// <summary>What the window's dispatcher would do next.</summary>
            public void Drain()
            {
                for (int guard = 0; Later.Count > 0 && guard < 100; guard++)
                {
                    Action a = Later[0];
                    Later.RemoveAt(0);
                    a();
                }
            }

            public List<ProwJobKind> Ran { get { return Host.Ran.Select(j => j.Kind).ToList(); } }
        }

        private static ProwJob Loud(string view = "S-0031-V2") { return new ProwJob(ProwJobKind.BuildMissing, view); }

        private static ProwChoices Out(params string[] ids)
        {
            var c = new ProwChoices();
            foreach (string id in ids) c.Set(id, false);
            return c;
        }

        // ---------------------------------------------------------------- a host that answers at once

        [Fact]
        public void A_host_that_answers_at_once_is_never_busy_afterwards()
        {
            var rig = new Rig(sync: true);
            Assert.Null(rig.Jobs.Start(Loud(), "Build what's missing"));
            Assert.Equal(new[] { "changed busy", "finished BuildMissing" }, rig.Log);
            Assert.False(rig.Jobs.Busy);
            Assert.False(rig.Jobs.Waiting);
            Assert.Null(rig.Jobs.Loud);
            Assert.Null(rig.Jobs.Running);
            Assert.Empty(rig.Later);                                   // nothing was left for later
            Assert.False(rig.Jobs.Tick());
            Assert.Equal("BuildMissing", rig.Results[0].Message);
            Assert.NotNull(rig.Results[0].Scan);
        }

        [Fact]
        public void The_window_sees_the_job_as_under_way_while_it_is_told_of_it()
        {
            var rig = new Rig(sync: true);
            ProwJobs.Pending seen = null;
            bool busy = false, running = true;
            rig.Jobs.Changed += () =>
            {
                seen = rig.Jobs.Loud;
                busy = rig.Jobs.Busy;
            };
            rig.OnFinished = (p, r) => running = rig.Jobs.Running != null || rig.Jobs.Busy;
            var now = new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);
            rig.Jobs.Now = () => now;
            rig.Jobs.Start(Loud(), "Build S-0031-V2");
            Assert.NotNull(seen);
            Assert.True(busy);
            Assert.Equal("Build S-0031-V2", seen.Label);
            Assert.False(seen.Quiet);
            Assert.Equal(now, seen.Asked);
            Assert.False(running);                                     // by the time it is told the result, nothing is under way
        }

        [Fact]
        public void Jobs_asked_for_while_one_is_answered_run_after_it_in_their_order()
        {
            var rig = new Rig(sync: true);
            bool asked = false;
            rig.OnFinished = (p, r) =>
            {
                if (asked) return;
                asked = true;
                // the window reads the model again and keeps a tick from inside the answer
                rig.Jobs.Rescan();
                rig.Jobs.Keep(Out("S-0031/23"));
            };
            rig.Jobs.Start(Loud(), "Build");
            Assert.Equal(new[] { ProwJobKind.BuildMissing, ProwJobKind.Scan, ProwJobKind.SaveChoices }, rig.Ran);
            Assert.False(rig.Jobs.Waiting);
            Assert.Empty(rig.Later);
            Assert.Contains("S-0031/23", rig.Host.Choices.Out);
        }

        [Fact]
        public void A_host_that_answers_twice_is_heard_once()
        {
            var rig = new Rig(sync: true);
            rig.Host.Twice = true;
            rig.Jobs.Start(Loud(), "Build");
            Assert.Single(rig.Results);
            Assert.False(rig.Jobs.Waiting);
        }

        // ---------------------------------------------------------------- a host that answers later

        [Fact]
        public void While_a_loud_job_is_under_way_a_second_one_is_refused()
        {
            var rig = new Rig(sync: false);
            Assert.Null(rig.Jobs.Start(Loud(), "Build"));
            Assert.True(rig.Jobs.Busy);
            Assert.True(rig.Jobs.LoudUnderWay);
            Assert.Same(rig.Jobs.Running, rig.Jobs.Loud);
            Assert.True(rig.Jobs.Tick());                              // the timer goes on

            Assert.Equal(ProwJobs.StillBusy, rig.Jobs.Start(new ProwJob(ProwJobKind.Hatches), "Make the hatches"));
            Assert.Single(rig.Host.Ran);
            Assert.Equal(0, rig.Jobs.Queued);

            rig.Jobs.Rescan();                                         // its answer brings a scan of its own
            Assert.Equal(0, rig.Jobs.Queued);

            rig.Host.Finish();
            Assert.False(rig.Jobs.Busy);
            Assert.False(rig.Jobs.Tick());
            Assert.Null(rig.Jobs.Start(new ProwJob(ProwJobKind.Hatches), "Make the hatches"));
            Assert.Equal(new[] { ProwJobKind.BuildMissing, ProwJobKind.Hatches }, rig.Ran);
        }

        [Fact]
        public void Reading_the_model_is_asked_for_once_however_often_the_window_comes_to_the_front()
        {
            var rig = new Rig(sync: false);
            rig.Jobs.Rescan();
            Assert.True(rig.Jobs.Scanning);
            Assert.False(rig.Jobs.Busy);                               // reading is quiet: the window stays as it is
            Assert.Null(rig.Jobs.Loud);
            rig.Jobs.Rescan();
            rig.Jobs.Rescan();
            Assert.Single(rig.Host.Ran);
            Assert.Equal(0, rig.Jobs.Queued);
            rig.Host.Finish();
            Assert.False(rig.Jobs.Scanning);
            Assert.Equal(new[] { "changed", "finished Scan" }, rig.Log);

            rig.Jobs.Rescan();                                         // and again once that one is back
            Assert.Equal(2, rig.Host.Ran.Count);
        }

        [Fact]
        public void A_click_that_comes_while_the_model_is_read_waits_and_is_handed_on_after_the_answer()
        {
            var rig = new Rig(sync: false);
            rig.Jobs.Rescan();
            Assert.Null(rig.Jobs.Start(Loud(), "Build"));              // taken: reading is no reason to refuse
            Assert.True(rig.Jobs.Busy);
            Assert.Equal("Build", rig.Jobs.Loud.Label);
            Assert.NotSame(rig.Jobs.Running, rig.Jobs.Loud);
            Assert.Single(rig.Host.Ran);

            bool insideAnswer = false;
            rig.OnFinished = (p, r) => insideAnswer = rig.Host.Ran.Count > 1;
            rig.Host.Finish();
            Assert.False(insideAnswer);
            Assert.Single(rig.Host.Ran);                               // Revit is not asked for the next thing from inside its answer
            Assert.Single(rig.Later);
            Assert.True(rig.Jobs.Busy);                                // and the window goes on showing what waits

            rig.Drain();
            Assert.Equal(new[] { ProwJobKind.Scan, ProwJobKind.BuildMissing }, rig.Ran);
            Assert.Same(rig.Jobs.Running, rig.Jobs.Loud);
            rig.Host.Finish();
            Assert.False(rig.Jobs.Busy);
            Assert.False(rig.Jobs.Waiting);
        }

        [Fact]
        public void Without_a_way_to_do_it_later_the_timer_hands_on_what_waits()
        {
            var rig = new Rig(sync: false, later: false);
            rig.Jobs.Rescan();
            rig.Jobs.Start(Loud(), "Build");
            rig.Host.Finish();
            Assert.Single(rig.Host.Ran);
            Assert.True(rig.Jobs.Tick());
            Assert.Equal(new[] { ProwJobKind.Scan, ProwJobKind.BuildMissing }, rig.Ran);
        }

        [Fact]
        public void A_host_busy_with_something_else_gets_nothing_until_it_is_free()
        {
            var rig = new Rig(sync: false);
            rig.Host.Elsewhere = true;
            Assert.True(rig.Jobs.Busy);
            Assert.False(rig.Jobs.LoudUnderWay);
            Assert.Equal(ProwJobs.StillBusy, rig.Jobs.Start(Loud(), "Build"));
            rig.Jobs.Rescan();                                         // not even asked for
            Assert.Equal(0, rig.Jobs.Queued);

            rig.Jobs.Keep(Out("S-0031/23"));                           // a tick is kept as soon as it can be
            Assert.Equal(1, rig.Jobs.Queued);
            Assert.Empty(rig.Host.Ran);
            Assert.True(rig.Jobs.Tick());
            Assert.Empty(rig.Host.Ran);

            rig.Host.Elsewhere = false;
            Assert.True(rig.Jobs.Tick());
            Assert.Equal(new[] { ProwJobKind.SaveChoices }, rig.Ran);
            rig.Host.Finish();
            Assert.False(rig.Jobs.Tick());
            Assert.Contains("S-0031/23", rig.Host.Choices.Out);
        }

        // ---------------------------------------------------------------- what was ticked

        [Fact]
        public void Of_ticks_in_quick_succession_only_the_last_say_waits()
        {
            var rig = new Rig(sync: false);
            rig.Jobs.Keep(Out("a"));
            rig.Jobs.Keep(Out("a", "b"));
            rig.Jobs.Keep(Out("a", "b", "c"));
            Assert.Single(rig.Host.Ran);
            Assert.Equal(1, rig.Jobs.Queued);
            Assert.False(rig.Jobs.Busy);                               // ticking never locks the window

            // the first one is back, with a scan that knows only of the first tick
            ProwScan seen = null;
            rig.OnFinished = (p, r) => seen = rig.Jobs.Over(r.Scan);
            rig.Host.Finish();
            Assert.NotNull(seen);
            Assert.True(seen.Choices.SameAs(Out("a", "b", "c")));      // what was ticked since stands over it
            Assert.True(rig.Host.Choices.SameAs(Out("a")));

            rig.Drain();
            Assert.Equal(2, rig.Host.Ran.Count);
            Assert.True(rig.Host.Ran[1].Choices.SameAs(Out("a", "b", "c")));
            rig.Host.Finish();
            Assert.True(seen.Choices.SameAs(Out("a", "b", "c")));
            Assert.True(rig.Host.Choices.SameAs(Out("a", "b", "c")));
            Assert.False(rig.Jobs.Waiting);

            // nothing stands over a scan any more: it is taken as it comes
            ProwScan plain = rig.Jobs.Over(new ProwScan { HasModel = true, Choices = Out("z") });
            Assert.True(plain.Choices.SameAs(Out("z")));
        }

        [Fact]
        public void A_scan_that_comes_in_while_a_tick_is_being_kept_does_not_take_it_back()
        {
            var rig = new Rig(sync: false);
            var settings = new ProwSettings { Sketch = true, TextType = "2.5mm Arial" };
            rig.Jobs.Keep(Out("S-0031/23"));
            rig.Jobs.Keep(settings);
            settings.TextType = "changed afterwards";                  // what was handed in is the window's own
            Assert.Equal(new[] { ProwJobKind.SaveChoices }, rig.Ran);
            Assert.Equal(1, rig.Jobs.Queued);

            // Revit says another view came to the front: its scan is from before the tick
            ProwScan scan = rig.Jobs.Over(rig.Host.Scan());
            Assert.Contains("S-0031/23", scan.Choices.Out);
            Assert.True(scan.Settings.Sketch);
            Assert.Equal("2.5mm Arial", scan.Settings.TextType);

            rig.Host.Finish();
            rig.Drain();
            rig.Host.Finish();
            Assert.Equal(new[] { ProwJobKind.SaveChoices, ProwJobKind.SaveSettings }, rig.Ran);
            Assert.True(rig.Host.Settings.Sketch);
            Assert.Equal("2.5mm Arial", rig.Host.Settings.TextType);
            scan = rig.Jobs.Over(rig.Host.Scan());
            Assert.Contains("S-0031/23", scan.Choices.Out);            // now the model's own
        }

        [Fact]
        public void A_scan_without_choices_or_settings_gets_empty_ones()
        {
            var rig = new Rig(sync: true);
            ProwScan scan = rig.Jobs.Over(new ProwScan { Choices = null, Settings = null });
            Assert.NotNull(scan.Choices);
            Assert.True(scan.Choices.IsEmpty);
            Assert.NotNull(scan.Settings);
            Assert.Null(rig.Jobs.Over(null));
        }

        [Fact]
        public void A_tick_the_host_would_not_keep_is_not_shown_as_kept()
        {
            var rig = new Rig(sync: false);
            rig.Host.Answer = job => job.Kind == ProwJobKind.Scan
                ? new ProwResult { Scan = rig.Host.Scan() }
                : new ProwResult { Ok = false, Message = "The model is read-only." };
            rig.Jobs.Keep(Out("S-0031/23"));
            rig.Host.Finish();
            Assert.Equal("The model is read-only.", rig.Results[0].Message);
            Assert.False(rig.Results[0].Ok);

            // it brought no scan: the model is read again, and nothing stands over what it says
            rig.Drain();
            Assert.Equal(new[] { ProwJobKind.SaveChoices, ProwJobKind.Scan }, rig.Ran);
            rig.Host.Finish();
            ProwScan scan = rig.Jobs.Over(rig.Results[1].Scan);
            Assert.True(scan.Choices.IsEmpty);
            Assert.False(rig.Jobs.Waiting);
        }

        // ---------------------------------------------------------------- what goes wrong

        [Fact]
        public void A_host_that_throws_is_a_job_that_did_not_work()
        {
            var rig = new Rig(sync: true);
            rig.Host.Throws = true;
            Assert.Null(rig.Jobs.Start(Loud(), "Build"));
            Assert.False(rig.Results[0].Ok);
            Assert.Equal("That did not work: the host fell over  second line", rig.Results[0].Message);
            // the model is read again; that does not work either, and is not tried a third time
            Assert.Equal(new[] { "changed busy", "finished BuildMissing failed", "changed", "finished Scan failed" }, rig.Log);
            Assert.False(rig.Jobs.Waiting);
            Assert.False(rig.Jobs.Busy);
        }

        [Fact]
        public void A_host_that_answers_with_nothing_is_a_job_that_did_not_work()
        {
            var rig = new Rig(sync: true);
            rig.Host.Answer = job => job.Kind == ProwJobKind.Scan ? new ProwResult { Scan = rig.Host.Scan() } : null;
            rig.Jobs.Start(Loud(), "Build");
            Assert.False(rig.Results[0].Ok);
            Assert.Equal("Nothing came back from that.", rig.Results[0].Message);
            Assert.Equal(new[] { ProwJobKind.BuildMissing, ProwJobKind.Scan }, rig.Ran);
            Assert.True(rig.Results[1].Ok);
        }

        [Fact]
        public void A_failure_that_brings_its_scan_asks_for_no_other()
        {
            var rig = new Rig(sync: true);
            rig.Host.Answer = job => new ProwResult { Ok = false, Message = "No view is open.", Scan = rig.Host.Scan() };
            rig.Jobs.Start(Loud(), "Build");
            Assert.Equal(new[] { ProwJobKind.BuildMissing }, rig.Ran);
        }

        [Fact]
        public void What_goes_wrong_in_the_window_does_not_stop_the_jobs()
        {
            var rig = new Rig(sync: false);
            rig.OnFinished = (p, r) => { throw new InvalidOperationException("the window tripped"); };
            rig.Jobs.Rescan();
            rig.Jobs.Start(Loud(), "Build");
            rig.Host.Finish();
            Assert.Contains("failed: the window tripped", rig.Log);
            rig.Drain();
            Assert.Equal(new[] { ProwJobKind.Scan, ProwJobKind.BuildMissing }, rig.Ran);
            rig.Host.Finish();
            Assert.False(rig.Jobs.Waiting);
            Assert.False(rig.Jobs.Busy);
        }

        [Fact]
        public void Without_a_host_nothing_runs_and_only_a_loud_job_says_so()
        {
            var jobs = new ProwJobs(null, null);
            int told = 0;
            jobs.Changed += () => told++;
            Assert.False(jobs.HasHost);
            Assert.Equal(ProwJobs.NoLink, jobs.Start(Loud(), "Build"));
            Assert.Null(jobs.Start(new ProwJob(ProwJobKind.Scan), null));
            jobs.Rescan();
            jobs.Keep(Out("a"));
            jobs.Keep(new ProwSettings { Sketch = true });
            Assert.Equal(0, told);
            Assert.False(jobs.Busy);
            Assert.False(jobs.Waiting);
            Assert.False(jobs.Scanning);
            Assert.False(jobs.Tick());
            ProwScan scan = jobs.Over(new ProwScan());
            Assert.True(scan.Choices.IsEmpty);                         // nothing was kept, so nothing stands over a scan
            Assert.False(scan.Settings.Sketch);
        }

        [Fact]
        public void After_the_window_is_closed_nothing_is_handed_on_and_no_answer_is_heard()
        {
            var rig = new Rig(sync: false);
            rig.Jobs.Rescan();
            rig.Jobs.Start(Loud(), "Build");
            rig.Jobs.Close();
            Assert.False(rig.Jobs.Waiting);
            Assert.False(rig.Jobs.Tick());
            rig.Host.Finish();                                         // Revit answers a window that is gone
            Assert.Empty(rig.Results);
            rig.Drain();
            Assert.Single(rig.Host.Ran);
            Assert.Null(rig.Jobs.Start(Loud(), "Build"));
            Assert.Single(rig.Host.Ran);
        }

        [Fact]
        public void A_host_that_never_answers_keeps_the_window_waiting_and_the_timer_going()
        {
            var rig = new Rig(sync: true);
            rig.Host.Silent = true;
            rig.Jobs.Start(new ProwJob(ProwJobKind.PickCut, "S-0031-V4"), "Pick the cut");
            Assert.True(rig.Jobs.Busy);
            Assert.Equal(ProwJobKind.PickCut, rig.Jobs.Loud.Job.Kind);
            Assert.True(rig.Jobs.Tick());
            Assert.True(rig.Jobs.Tick());
            Assert.Single(rig.Host.Ran);
        }

        // ---------------------------------------------------------------- with the made-up model

        [Fact]
        public void The_made_up_model_holds_a_job_until_it_is_let_go()
        {
            Prow.DataSet data = Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit"));
            var preview = new ProwPreview(data, ProwPreview.Midway);
            var later = new List<Action>();
            var jobs = new ProwJobs(preview, later.Add);
            var results = new List<ProwResult>();
            jobs.Finished += (p, r) => results.Add(r);

            jobs.Rescan();
            Assert.Single(results);                                    // it answers at once
            Assert.True(results[0].Scan.HasModel);

            preview.Hold = true;
            Assert.Null(jobs.Start(new ProwJob(ProwJobKind.BuildMissing), "Build what's missing"));
            Assert.True(jobs.Busy);
            Assert.Single(results);
            Assert.Equal(ProwJobs.StillBusy, jobs.Start(new ProwJob(ProwJobKind.Hatches), "Make the hatches"));
            Assert.True(jobs.Tick());

            preview.Hold = false;
            preview.Release();
            Assert.Equal(2, results.Count);
            Assert.True(results[1].Ok);
            Assert.NotNull(results[1].Scan);
            Assert.False(jobs.Busy);
            Assert.False(jobs.Tick());
            Assert.Empty(later);
        }
    }
}
