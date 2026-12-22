using System;
using System.Runtime.InteropServices;
using System.Windows;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>
    /// What keeps the PRoW Bridge window open beside Revit, and the window's
    /// only way to the model.
    ///
    /// A window that outlives its command may not touch the model: Revit
    /// allows that from a command or from an external event only. So the
    /// window hands every job to this session (IProwHost.Run), the session
    /// raises its external event, and Revit calls back (Execute) when it is
    /// free - no command running, no dialog open. There the job is done by
    /// ProwEngine, or by one of the dialogs of before, and the window is told
    /// how it went, on its own thread, which is Revit's.
    ///
    /// One window per Revit session: the button brings an open one to the
    /// front. One job at a time: a second one is refused while the first is
    /// under way, which can take as long as somebody takes to pick a point.
    /// </summary>
    public sealed class ProwSession : IProwHost, IExternalEventHandler
    {
        private static ProwSession _current;
        private static bool _hooked;

        private readonly Prow.DataSet _data;
        private ExternalEvent _event;
        private Window _window;
        private ProwJob _job;
        private Action<ProwResult> _done;
        private bool _rescan, _picked, _inRevit, _closed;

        private ProwSession(Prow.DataSet data)
        {
            _data = data;
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The window, where one is open: brought to the front, the model read again. False where none is.</summary>
        public static bool BringForward()
        {
            ProwSession s = _current;
            if (s == null || s._window == null) return false;
            try
            {
                if (s._window.WindowState == WindowState.Minimized) s._window.WindowState = WindowState.Normal;
                s._window.Activate();
            }
            catch (Exception) { return false; }
            s.Quietly();
            return true;
        }

        /// <summary>
        /// Open the window. Called from the button's command, so Revit lets
        /// the external event be made. Whatever goes wrong while the window
        /// is put together is thrown: the command then offers the dialogs of
        /// before instead.
        /// </summary>
        public static void Open(UIApplication app, Prow.DataSet data, ProwBoard.Set board)
        {
            var s = new ProwSession(data);
            s._event = ExternalEvent.Create(s);
            try
            {
                var window = new ProwBridgeWindow(s, data, board);
                window.Closed += (o, e) => s.Closed();
                s._window = window;
                Hook(app);
                ProwEngine.Picking = s.Picking;
                _current = s;
                window.Show();
            }
            catch (Exception)
            {
                s.Closed();
                throw;
            }
        }

        /// <summary>
        /// Revit's own events, asked for once and kept: taking them back is
        /// only allowed from a command too, and the window is closed from
        /// anywhere. They do nothing while no window is open.
        /// </summary>
        private static void Hook(UIApplication app)
        {
            if (_hooked) return;
            _hooked = true;
            try { app.ViewActivated += OnViewActivated; } catch (Exception) { }
            try { app.Application.DocumentClosed += OnDocumentClosed; } catch (Exception) { }
        }

        private static void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            ProwSession s = _current;
            if (s != null) s.Quietly();
        }

        private static void OnDocumentClosed(object sender, DocumentClosedEventArgs e)
        {
            ProwSession s = _current;
            if (s != null) s.Quietly();
        }

        private void Closed()
        {
            _window = null;
            if (_current == this)
            {
                _current = null;
                ProwEngine.Picking = null;
            }
            _job = null;
            _done = null;
            _closed = true;
            // closed while Revit is in the middle of this session's own call (somebody picking, a dialog of
            // before open): the event is let go of when that call comes back
            if (!_inRevit) Release();
        }

        private void Release()
        {
            ExternalEvent e = _event;
            _event = null;
            try { if (e != null) e.Dispose(); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ IProwHost

        public bool Live { get { return true; } }

        public bool Busy { get { return _job != null; } }

        public event Action<ProwScan> Changed;

        public void Run(ProwJob job, Action<ProwResult> done)
        {
            if (job == null) return;
            if (_event == null || _closed)
            {
                Answer(done, Refused("This window has lost its link to Revit. Close it and open PRoW Bridge again."));
                return;
            }
            if (_job != null)
            {
                Answer(done, Refused("Revit is still busy with the last thing asked of it. Finish it there, or press Esc there to give it up."));
                return;
            }
            _job = job;
            _done = done;
            if (Raise()) return;
            _job = null;
            _done = null;
            Answer(done, Refused("Revit would not take that just now. Finish what is going on in Revit and try again."));
        }

        /// <summary>Read the model again when Revit is next free and tell the window (Changed); nothing while a job is under way, whose answer brings a scan of its own.</summary>
        private void Quietly()
        {
            if (_job != null || _event == null || _closed) return;
            _rescan = true;
            Raise();
        }

        private bool Raise()
        {
            try
            {
                ExternalEventRequest r = _event.Raise();
                return r == ExternalEventRequest.Accepted || r == ExternalEventRequest.Pending;
            }
            catch (Exception) { return false; }
        }

        private static ProwResult Refused(string why)
        {
            return new ProwResult { Ok = false, Message = why };
        }

        private static void Answer(Action<ProwResult> done, ProwResult result)
        {
            if (done == null) return;
            try { done(result); }
            catch (Exception) { }       // the window looks after its own mistakes; none of them may reach Revit
        }

        // ------------------------------------------------------------------ in Revit

        public string GetName()
        {
            return Brand.Name + " PRoW Bridge";
        }

        /// <summary>Revit is free: do the job that is waiting, or the quiet look at the model.</summary>
        public void Execute(UIApplication app)
        {
            if (_closed) return;
            _inRevit = true;
            try { Work(app); }
            finally
            {
                _inRevit = false;
                if (_closed) Release();
            }
        }

        private void Work(UIApplication app)
        {
            // what the code of the add-in reads the model through (Session.Doc), as a command sets it
            try
            {
                Session.EnsureInitialized();
                Session.UiApp = app;
            }
            catch (Exception) { }
            ProwJob job = _job;
            Action<ProwResult> done = _done;
            if (job == null)
            {
                if (!_rescan || _window == null) return;
                _rescan = false;
                ProwScan scan = Scan(app);
                Action<ProwScan> changed = Changed;
                if (scan != null && changed != null && _window != null)
                {
                    try { changed(scan); } catch (Exception) { }
                }
                return;
            }

            _rescan = false;
            _picked = false;
            ProwResult result;
            try
            {
                if (job.Kind == ProwJobKind.Classic) result = Classic(app, job);
                else if (job.Kind == ProwJobKind.Scan) result = new ProwResult { Scan = ProwEngine.Scan(app, _data) };
                else result = ProwEngine.Run(app, _data, job);
                if (result == null) result = Refused("Nothing came back from that.");
            }
            catch (Exception ex)
            {
                result = Refused("That did not work: " + FirstLine(ex.Message));
                result.Report.Add(ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                _job = null;
                _done = null;
            }
            if (_window == null) return;          // closed while the job ran: nobody to tell
            if (result.Scan == null) result.Scan = Scan(app);
            if (_picked)
            {
                // the last click was in Revit; what comes next is in the window
                try { _window.Activate(); } catch (Exception) { }
            }
            Answer(done, result);
        }

        private ProwScan Scan(UIApplication app)
        {
            try { return ProwEngine.Scan(app, _data); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Somebody is about to be asked to pick in Revit: Revit comes to the
        /// front so the click and Esc go to it (the window sits on top of it
        /// as before, and can be moved aside).
        /// </summary>
        private void Picking(string prompt)
        {
            _picked = true;
            try
            {
                IntPtr revit = Session.MainWindowHandle;
                if (revit != IntPtr.Zero) SetForegroundWindow(revit);
            }
            catch (Exception) { }
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "no reason given";
            int at = s.IndexOfAny(new[] { '\r', '\n' });
            s = at >= 0 ? s.Substring(0, at) : s;
            return s.Length > 240 ? s.Substring(0, 240) + "..." : s;
        }

        // ------------------------------------------------------------------ the dialogs of before

        /// <summary>What the More menu and the button's fall-back call the four dialogs of before, in their order.</summary>
        public static readonly string[] ClassicTitles = { "Create Sheets", "Drafting Views", "Copy Markups", "Place Views" };

        /// <summary>The dialog of before behind a job's Which ("sheets", "drafting", "copy", "place") or behind its title; null for anything else.</summary>
        public static DcaCommand ClassicTool(string which)
        {
            switch ((which ?? "").Trim().ToLowerInvariant())
            {
                case "sheets": case "create sheets": return new ProwSheetsTool();
                case "drafting": case "drafting views": return new ProwDraftingViewsTool();
                case "copy": case "copy markups": return new ProwCopyMarkupsTool();
                case "place": case "place views": return new ProwPlaceViewsTool();
                default: return null;
            }
        }

        private static string ClassicTitle(string which)
        {
            switch ((which ?? "").Trim().ToLowerInvariant())
            {
                case "sheets": return ClassicTitles[0];
                case "drafting": return ClassicTitles[1];
                case "copy": return ClassicTitles[2];
                case "place": return ClassicTitles[3];
                default: return which ?? "";
            }
        }

        private ProwResult Classic(UIApplication app, ProwJob job)
        {
            DcaCommand tool = ClassicTool(job.Which);
            if (tool == null) return Refused("There is no dialog called '" + job.Which + "'.");
            string title = ClassicTitle(job.Which);
            // its own dialogs, its own alerts and its own report in the output window, exactly as from the ribbon
            Result r = tool.RunFrom(app, "PRoW " + title);
            return new ProwResult
            {
                Ok = r == Result.Succeeded,
                Message = r == Result.Succeeded ? title + " is done." : title + " was closed without finishing.",
            };
        }
    }
}
