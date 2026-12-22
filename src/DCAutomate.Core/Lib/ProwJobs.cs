using System;
using System.Collections.Generic;
using System.Linq;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - the jobs of the window, handed to its host one at a time.
    ///
    /// A host does one job at a time, and Revit answers when it is free:
    /// after somebody picked a point, closed a dialog, finished a command.
    /// So what the window wants done waits here for its turn, and the window
    /// asks this what to show meanwhile.
    ///
    /// Two kinds of job. A loud one changes the model, or has somebody do
    /// something in Revit: while one is under way or waiting, nothing else
    /// that needs the model is offered (Busy), and a second one is refused.
    /// A quiet one reads the model or keeps what was ticked: it waits its
    /// turn behind whatever is under way, nothing is shown meanwhile, and
    /// the same thing is never asked for twice - a second look at the model
    /// is dropped while one is asked for, and of the ticks only the last say
    /// is kept.
    ///
    /// What was ticked in the window shows at once and reaches the model a
    /// moment later. Until the host has kept it, it stands over every scan
    /// that comes in (Over), so that a scan made before the tick does not
    /// take it back on the screen.
    ///
    /// Nothing here knows of windows or of Revit: the window hands in how to
    /// do something a moment later (its dispatcher), and its timer calls Tick.
    /// </summary>
    public sealed class ProwJobs
    {
        public const string StillBusy = "Revit is still busy with the last thing asked of it. Finish it there, or press Esc there to give it up.";
        public const string NoLink = "This window has no link to Revit.";

        /// <summary>A job that was asked for and is waiting or under way.</summary>
        public sealed class Pending
        {
            public ProwJob Job;
            /// <summary>What the button said that asked for it; null for a quiet one.</summary>
            public string Label;
            public bool Quiet;
            /// <summary>When it was asked for (UTC).</summary>
            public DateTime Asked;
        }

        private readonly IProwHost _host;
        private readonly Action<Action> _later;
        private readonly List<Pending> _queue = new List<Pending>();
        private Pending _running;
        private bool _pumping, _answering, _closed;
        private ProwChoices _choices;
        private ProwSettings _settings;
        private int _choicesSaves, _settingsSaves;

        /// <summary>The time, for Pending.Asked.</summary>
        public Func<DateTime> Now = () => DateTime.UtcNow;

        /// <summary>
        /// <paramref name="later"/> does what it is given a moment later, on
        /// the same thread, once whatever is going on now has returned. The
        /// job that waits behind one that just came back is handed on through
        /// it: Revit answers in the middle of its own call, and is not asked
        /// for the next thing from in there. Null: Tick hands it on.
        /// </summary>
        public ProwJobs(IProwHost host, Action<Action> later)
        {
            _host = host;
            _later = later;
        }

        /// <summary>A job was taken and waits its turn: the window shows it (Busy, Loud, Scanning) and keeps its timer going.</summary>
        public event Action Changed;

        /// <summary>
        /// A job came back - done, refused or gone wrong (never null; a host
        /// that answered with nothing is a job that went wrong).
        /// </summary>
        public event Action<Pending, ProwResult> Finished;

        /// <summary>Something went wrong in whoever listens to Changed or Finished; the jobs go on.</summary>
        public event Action<Exception> Failed;

        public bool HasHost { get { return _host != null; } }

        /// <summary>The job the host has now; null for none.</summary>
        public Pending Running { get { return _running; } }

        /// <summary>The loud job that is under way, or next in turn; null for none.</summary>
        public Pending Loud
        {
            get { return _running != null && !_running.Quiet ? _running : _queue.FirstOrDefault(p => !p.Quiet); }
        }

        /// <summary>A job that changes the model is under way, or waiting its turn.</summary>
        public bool LoudUnderWay { get { return Loud != null; } }

        /// <summary>
        /// Nothing that needs the model can be asked for just now: a loud job
        /// of the window's is under way, or the host is busy with something
        /// that is not the window's.
        /// </summary>
        public bool Busy
        {
            get { return LoudUnderWay || (_host != null && _running == null && _host.Busy); }
        }

        /// <summary>The model is being read, or about to be.</summary>
        public bool Scanning
        {
            get
            {
                return (_running != null && _running.Job.Kind == ProwJobKind.Scan) || _queue.Any(p => p.Job.Kind == ProwJobKind.Scan);
            }
        }

        /// <summary>Something is under way or waits its turn.</summary>
        public bool Waiting { get { return _running != null || _queue.Count > 0; } }

        /// <summary>How many jobs wait their turn (the one under way is not one of them).</summary>
        public int Queued { get { return _queue.Count; } }

        // ---------------------------------------------------------------- asking

        /// <summary>
        /// Ask for a job. Null where it was taken - or was a quiet one there
        /// is no need for - else why not, to be said in the window: a loud
        /// one while Revit is busy, anything loud without a host.
        /// </summary>
        public string Start(ProwJob job, string label)
        {
            if (job == null || _closed) return null;
            bool quiet = ProwView.Quiet(job.Kind);
            if (_host == null) return quiet ? null : NoLink;
            if (!quiet && Busy) return StillBusy;
            if (quiet)
            {
                Pending same = _queue.FirstOrDefault(p => p.Job.Kind == job.Kind);
                if (job.Kind == ProwJobKind.Scan)
                {
                    // one look at the model answers every question asked before it starts
                    if (same != null || (_running != null && _running.Job.Kind == ProwJobKind.Scan)) return null;
                }
                else if (same != null)
                {
                    // the newer say takes the place of the one that was still waiting
                    same.Job = job;
                    return null;
                }
                else if (job.Kind == ProwJobKind.SaveChoices) _choicesSaves++;
                else if (job.Kind == ProwJobKind.SaveSettings) _settingsSaves++;
            }
            _queue.Add(new Pending { Job = job, Label = label, Quiet = quiet, Asked = Now() });
            Tell(Changed);
            Pump();
            return null;
        }

        /// <summary>Ask for the model to be read again, unless something loud is under way: its answer brings a scan of its own.</summary>
        public void Rescan()
        {
            if (_host == null || Busy) return;
            Start(new ProwJob(ProwJobKind.Scan), null);
        }

        /// <summary>Choices said in the window: kept by the host in their turn, and standing over every scan until they are.</summary>
        public void Keep(ProwChoices choices)
        {
            if (choices == null) return;
            if (_host != null && !_closed) _choices = choices.Copy();
            Start(new ProwJob(ProwJobKind.SaveChoices) { Choices = choices.Copy() }, null);
        }

        /// <summary>Settings said in the window, likewise.</summary>
        public void Keep(ProwSettings settings)
        {
            if (settings == null) return;
            if (_host != null && !_closed) _settings = settings.Copy();
            Start(new ProwJob(ProwJobKind.SaveSettings) { Settings = settings.Copy() }, null);
        }

        /// <summary>
        /// Put what was said in the window, and is not kept by the host yet,
        /// over a scan that came in; a scan without choices or settings gets
        /// empty ones. The scan itself is changed, and returned.
        /// </summary>
        public ProwScan Over(ProwScan scan)
        {
            if (scan == null) return null;
            if (_choices != null) scan.Choices = _choices.Copy();
            if (_settings != null) scan.Settings = _settings.Copy();
            if (scan.Choices == null) scan.Choices = new ProwChoices();
            if (scan.Settings == null) scan.Settings = new ProwSettings();
            return scan;
        }

        // ---------------------------------------------------------------- handing on

        /// <summary>
        /// The window's timer: hand on what waits where the host was not free
        /// before. True while there is something to come back for - a job
        /// under way or waiting, or a host that is busy.
        /// </summary>
        public bool Tick()
        {
            if (_closed) return false;
            if (_running == null && _queue.Count > 0) Pump();
            return Waiting || Busy;
        }

        /// <summary>The window is closed: nothing more is handed on, and whatever comes back is dropped.</summary>
        public void Close()
        {
            _closed = true;
            _queue.Clear();
            _running = null;
        }

        /// <summary>
        /// Hand the host what waits its turn - never from inside its answer
        /// (see the constructor), and not while it is busy with something
        /// that is not ours: Tick tries again.
        /// </summary>
        private void Pump()
        {
            if (_pumping || _answering || _closed) return;
            _pumping = true;
            try
            {
                while (!_closed && _running == null && _queue.Count > 0)
                {
                    if (_host.Busy) break;
                    Pending p = _queue[0];
                    _queue.RemoveAt(0);
                    _running = p;
                    try
                    {
                        _host.Run(p.Job, r => Done(p, r));
                    }
                    catch (Exception ex)
                    {
                        Done(p, new ProwResult { Ok = false, Message = "That did not work: " + Why(ex) });
                    }
                }
            }
            finally { _pumping = false; }
        }

        /// <summary>The host's answer: at once from a made-up model, later - on the same thread - from Revit.</summary>
        private void Done(Pending p, ProwResult r)
        {
            if (_closed || p == null || !ReferenceEquals(_running, p)) return;        // closed meanwhile, or answered twice
            _running = null;
            if (r == null) r = new ProwResult { Ok = false, Message = "Nothing came back from that." };
            ProwJobKind kind = p.Job.Kind;
            if (kind == ProwJobKind.SaveChoices)
            {
                _choicesSaves = Math.Max(0, _choicesSaves - 1);
                if (_choicesSaves == 0) _choices = null;
            }
            else if (kind == ProwJobKind.SaveSettings)
            {
                _settingsSaves = Math.Max(0, _settingsSaves - 1);
                if (_settingsSaves == 0) _settings = null;
            }

            _answering = true;
            try
            {
                Action<Pending, ProwResult> finished = Finished;
                if (finished != null)
                {
                    try { finished(p, r); }
                    catch (Exception ex) { Say(ex); }
                }
                // what the host did not do is not shown as if it had: where it brought no scan, the model is read again
                if (!_closed && !r.Ok && r.Scan == null && kind != ProwJobKind.Scan && !_host.Busy) Start(new ProwJob(ProwJobKind.Scan), null);
            }
            finally { _answering = false; }

            if (_closed || _queue.Count == 0 || _pumping) return;        // nothing waits, or the loop that asked goes on with it
            if (_later == null) return;                                   // Tick hands it on
            try { _later(Pump); }
            catch (Exception) { }                                         // likewise
        }

        private void Tell(Action what)
        {
            if (what == null) return;
            try { what(); }
            catch (Exception ex) { Say(ex); }
        }

        private void Say(Exception ex)
        {
            Action<Exception> failed = Failed;
            if (failed == null) return;
            try { failed(ex); }
            catch (Exception) { }
        }

        private static string Why(Exception ex)
        {
            Exception b = ex.GetBaseException() ?? ex;
            string m = (b.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (m.Length > 300) m = m.Substring(0, 300) + "...";
            return m.Length > 0 ? m : b.GetType().Name;
        }
    }
}
