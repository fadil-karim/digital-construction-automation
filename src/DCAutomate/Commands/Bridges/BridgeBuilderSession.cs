using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>
    /// What keeps the Bridge Builder window open beside Revit, and the
    /// window's only way to the model.
    ///
    /// The window outlives the command that opened it, and may not touch the
    /// model from where it is: Revit allows that from a command or from an
    /// external event only. So the window asks this session for the two
    /// things that need the model - Build, and a fresh look at the posts, the
    /// types and the levels - the session raises its external event, and
    /// Revit calls back (Execute) when it is free. There the bridge is built
    /// by BuildBridgeTool, with its questions and its report as from the
    /// ribbon, and the window is told how it went, on its own thread, which
    /// is Revit's.
    ///
    /// One window per Revit session, on one bridge of one model. The button
    /// brings it to the front, or moves it on to another bridge.
    /// </summary>
    public sealed class BridgeBuilderSession : IBridgeBuilderHost, IExternalEventHandler
    {
        private static BridgeBuilderSession _current;
        private static bool _hooked;

        private Document _doc;
        private JObj _source;
        private ExternalEvent _event;
        private BridgeBuilderWindow _window;
        private BridgeBuildRequest _request;
        private Action<BridgeBuildResult> _done;
        private bool _rescan, _inRevit, _closed;

        private BridgeBuilderSession(Document doc, JObj source)
        {
            _doc = doc;
            _source = source;
        }

        // ------------------------------------------------------------------ opening

        /// <summary>A window is open.</summary>
        public static bool IsOpen
        {
            get
            {
                BridgeBuilderSession s = _current;
                return s != null && s._window != null;
            }
        }

        /// <summary>The bridge the open window is on, as its name box has it; "" where no window is open.</summary>
        public static string OpenOn
        {
            get
            {
                BridgeBuilderSession s = _current;
                try { return s != null && s._window != null ? s._window.BridgeName : ""; }
                catch (Exception) { return ""; }
            }
        }

        /// <summary>The open window's design has changes that are neither built nor saved to a file.</summary>
        public static bool Unsaved
        {
            get
            {
                BridgeBuilderSession s = _current;
                try { return s != null && s._window != null && s._window.Unsaved; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>The open window, brought to the front. False where none is open.</summary>
        public static bool BringForward()
        {
            BridgeBuilderSession s = _current;
            if (s == null || s._window == null) return false;
            try { s._window.Forward(); }
            catch (Exception) { return false; }
            return true;
        }

        /// <summary>
        /// Open the window on a bridge, or move the open one on to it. Called
        /// from the button's command, so Revit lets the external event be
        /// made. <paramref name="data"/> is what pyMEP's script gave its page
        /// (see <see cref="Data"/>); <paramref name="opening"/> the first
        /// line of the window's status. Whatever goes wrong while the window
        /// is put together is thrown: the command then offers the page in the
        /// browser instead.
        /// </summary>
        public static void Open(UIApplication app, Document doc, JObj data, string opening)
        {
            JObj source = data.Get("source") as JObj ?? new JObj();
            BridgeBuilderSession s = _current;
            if (s != null && s._window != null && !s._closed)
            {
                s._doc = doc;
                s._source = source;
                s._window.Reopen(data, opening);
                return;
            }
            s = new BridgeBuilderSession(doc, source);
            s._event = ExternalEvent.Create(s);
            try
            {
                var window = new BridgeBuilderWindow(s, data, opening);
                window.Closed += (o, e) => s.Closed();
                s._window = window;
                Hook(app);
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
        /// Revit's own event, asked for once and kept: taking it back is only
        /// allowed from a command too, and the window is closed from
        /// anywhere. It does nothing while no window is open.
        /// </summary>
        private static void Hook(UIApplication app)
        {
            if (_hooked) return;
            _hooked = true;
            try { app.Application.DocumentClosed += OnDocumentClosed; } catch (Exception) { }
        }

        /// <summary>
        /// A model was closed. If it is the one the bridge is in, the window
        /// stays - the design in it can still be saved to a file - and says
        /// that there is nothing to build in any more.
        /// </summary>
        private static void OnDocumentClosed(object sender, DocumentClosedEventArgs e)
        {
            BridgeBuilderSession s = _current;
            if (s == null || s._window == null || s.ModelOpen()) return;
            s.Tell(null, GoneText);
        }

        private const string GoneText = "The model this bridge is in has been closed. The design can still be saved to a file; " +
                                        "to build it, open the model and press Bridge Builder again.";

        private bool ModelOpen()
        {
            try { return _doc != null && _doc.IsValidObject; }
            catch (Exception) { return false; }
        }

        private void Closed()
        {
            _window = null;
            if (_current == this) _current = null;
            _request = null;
            _done = null;
            _closed = true;
            // closed while Revit is in the middle of this session's own call (a question of Build's open,
            // somebody picking posts): the event is let go of when that call comes back
            if (!_inRevit) Release();
        }

        private void Release()
        {
            ExternalEvent e = _event;
            _event = null;
            try { if (e != null) e.Dispose(); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ IBridgeBuilderHost

        public bool Live { get { return true; } }

        public bool Busy { get { return _request != null; } }

        public string DesignFolder
        {
            get
            {
                try { return Config.GetDownloadsFolder(); }
                catch (Exception) { return null; }
            }
        }

        public event Action<JObj, string> Changed;

        public void Build(BridgeBuildRequest request, Action<BridgeBuildResult> done)
        {
            if (request == null) return;
            if (_event == null || _closed)
            {
                Answer(done, Refused("This window has lost its link to Revit. Save the design, close the window and open Bridge Builder again."));
                return;
            }
            if (_request != null)
            {
                Answer(done, Refused("Revit is still busy with the last build. Finish it there, or press Esc there to give it up."));
                return;
            }
            _request = request;
            _done = done;
            if (Raise()) return;
            _request = null;
            _done = null;
            Answer(done, Refused("Revit would not take that just now. Finish what is going on in Revit and press Build again."));
        }

        public void Rescan()
        {
            if (_request != null || _event == null || _closed) return;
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

        private static BridgeBuildResult Refused(string why)
        {
            return new BridgeBuildResult { Ok = false, Message = why };
        }

        private static void Answer(Action<BridgeBuildResult> done, BridgeBuildResult result)
        {
            if (done == null) return;
            try { done(result); }
            catch (Exception) { }       // the window looks after its own mistakes; none of them may reach Revit
        }

        private void Tell(JObj data, string posts)
        {
            Action<JObj, string> changed = Changed;
            if (changed == null || _window == null) return;
            try { changed(data, posts); }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ in Revit

        public string GetName()
        {
            return Brand.Name + " Bridge Builder";
        }

        /// <summary>Revit is free: build what is waiting to be built, or take the fresh look at the model.</summary>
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
            BridgeBuildRequest request = _request;
            Action<BridgeBuildResult> done = _done;
            string posts;
            if (request == null)
            {
                if (!_rescan || _window == null) return;
                _rescan = false;
                JObj seen = Scan(out posts);
                if (seen != null || posts != null) Tell(seen, posts);
                return;
            }

            _rescan = false;
            BridgeBuildResult result;
            try
            {
                result = DoBuild(app, request) ?? Refused("Nothing came back from that.");
            }
            catch (Exception ex)
            {
                result = Refused("That did not work: " + FirstLine(ex.Message));
            }
            finally
            {
                _request = null;
                _done = null;
            }
            if (_window == null) return;          // closed while it was being built: nobody to tell
            result.Data = Scan(out posts);
            if (posts != result.Message) result.Posts = posts;
            Answer(done, result);
        }

        /// <summary>
        /// Build: the design as the window has it, through the tool that was
        /// the Build Bridge button - its questions (update in place or
        /// rebuild, posts to pick again), its one transaction, its record for
        /// Update Bridges, its report in the output window and its last word.
        /// </summary>
        private BridgeBuildResult DoBuild(UIApplication app, BridgeBuildRequest request)
        {
            if (!ModelOpen()) return Refused(GoneText);
            UIDocument front = app.ActiveUIDocument;
            if (front == null || !front.Document.Equals(_doc))
                return Refused("'" + Title() + "' is not the model in front in Revit. Bring it to the front and press Build again.");
            var tool = new BuildBridgeTool
            {
                From = new BuildBridgeTool.Handed { Text = request.Text, File = request.DesignFile },
                Picking = Picking,
            };
            Result r = tool.RunFrom(app, "Build Bridge");
            if (r != Result.Succeeded || tool.Outcome == null)
                return Refused("Nothing was built" + (string.IsNullOrEmpty(request.Name) ? "." : ": '" + request.Name + "' is in the model as it was."));
            if (tool.Source != null) _source = tool.Source;       // the four picked again where a post was gone
            return new BridgeBuildResult
            {
                Ok = true,
                // something in it failed: the line says what, and is shown as a warning although the bridge is built
                Warn = tool.OutcomeWarns,
                Message = tool.Outcome + (tool.OutcomeWarns ? " See the output window." : " One undo step in Revit reverses it."),
            };
        }

        private string Title()
        {
            try { return _doc.Title; }
            catch (Exception) { return "The bridge's model"; }
        }

        /// <summary>
        /// Somebody is about to be asked to pick posts in Revit: Revit comes
        /// to the front so the clicks and Esc go to it (the window sits on
        /// top of it as before, and can be moved aside).
        /// </summary>
        private void Picking()
        {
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

        // ------------------------------------------------------------------ the model, for the builder

        /// <summary>
        /// The model as it is now, for the window: the types and the levels,
        /// and the posts where they stand - the keys of <see cref="Data"/>
        /// that come from the model. With a post gone, or the posts no longer
        /// fit to carry a bridge, the frame is left out (the window keeps the
        /// one it has) and <paramref name="posts"/> says what is wrong. Null
        /// when the model could not be read at all.
        /// </summary>
        private JObj Scan(out string posts)
        {
            posts = null;
            if (!ModelOpen())
            {
                posts = GoneText;
                return null;
            }
            try
            {
                Document doc = _doc;
                JObj source = _source ?? new JObj();
                string wrong = BridgeRevit.PostsProblem(doc, new JObj { { "source", source } });
                if (wrong.Length > 0)
                {
                    posts = Capital(wrong) + ". Build will ask for the four posts to build on.";
                    return Data(doc, null, null, null, null, null, null, false);
                }
                try
                {
                    List<JObj> start = BridgeRevit.PostsFromIds(doc, (IEnumerable)source["start_ids"]);
                    List<JObj> end = BridgeRevit.PostsFromIds(doc, (IEnumerable)source["end_ids"]);
                    Bridge.Frame frame = Bridge.FrameFromPosts(start, end);
                    return Data(doc, null, frame, start, end, SourceOf(start, end), null, false);
                }
                catch (ValueError ex)
                {
                    posts = "The posts cannot carry a bridge as they stand: " + FirstLine(ex.Message);
                    return Data(doc, null, null, null, null, null, null, false);
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>Which posts a bridge goes on, as the design file names them: the ids of the pair at the start, of the pair at the end, and what the four are.</summary>
        internal static JObj SourceOf(List<JObj> startPosts, List<JObj> endPosts)
        {
            return new JObj
            {
                { "start_ids", new JArr(startPosts.Select(p => p["id"])) },
                { "end_ids", new JArr(endPosts.Select(p => p["id"])) },
                { "labels", new JArr(startPosts.Concat(endPosts).Select(p => p["label"])) },
            };
        }

        private static string Capital(string s)
        {
            return string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        /// <summary>
        /// What the builder is given - key for key what pyMEP's script gave
        /// its page as DATA: the name, the model's title, the frame the four
        /// posts make (with its origin and gradient), the posts, the level
        /// the model's zero stands at, which posts they are, the model's
        /// framing, floor, stiffener and railing types and its levels, and
        /// the design to open on. For a fresh look at the model
        /// (<paramref name="opening"/> false) the name and the design are
        /// left out - they are the window's by then - and so is whatever of
        /// the posts was not read.
        /// </summary>
        internal static JObj Data(Document doc, object name, Bridge.Frame frame, List<JObj> startPosts, List<JObj> endPosts,
                                  JObj source, object design, bool opening = true)
        {
            var data = new JObj();
            if (opening) data["name"] = name;
            data["model"] = doc.Title;
            if (frame != null)
            {
                var frameOut = new JObj();
                foreach (string k in Bridge.FRAME_KEYS)
                    frameOut[k] = frame[k];
                frameOut["origin"] = new JArr { frame.Origin.x, frame.Origin.y };
                frameOut["gradient"] = frame.Gradient;
                data["frame"] = frameOut;
            }
            if (startPosts != null && endPosts != null)
                data["posts"] = new JObj { { "start", new JArr(startPosts) }, { "end", new JArr(endPosts) } };
            data["shared_elev_m"] = BridgeRevit.ProjectPosition(doc)["elev_m"];
            if (source != null) data["source"] = source;
            data["framing_types"] = new JArr(BridgeRevit.FramingTypes(doc));
            data["floor_types"] = new JArr(BridgeRevit.FloorTypes(doc));
            data["stiffener_types"] = new JArr(BridgeRevit.StiffenerTypes(doc));
            data["railing_types"] = new JArr(BridgeRevit.RailingTypes(doc));
            data["levels"] = new JArr(BridgeRevit.Levels(doc));
            if (opening) data["design"] = design;
            return data;
        }
    }
}
