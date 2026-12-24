using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// Bridges > Bridge Builder - pick the four posts, then open the builder
    /// (port of 14_Bridges.panel/01_BridgeBuilder.pushbutton/script.py).
    ///
    /// The two posts at the start and the two at the end are vertical
    /// structural framing (or columns) already in the model. Their midpoints
    /// give the deck centreline and the direction, their spacing the width,
    /// their bases the deck level at each end and their length the default
    /// truss height. The builder gets all of that plus the model's framing,
    /// floor, stiffener and railing types and levels.
    ///
    /// pyMEP opened the builder as a page in the browser, which saved a
    /// design file for Build Bridge to read. Here it is a window of the
    /// add-in that stays open beside Revit and builds the bridge itself
    /// (BridgeBuilderWindow, BridgeBuilderSession). The start is pyMEP's:
    /// the list of bridges built in the model, the four posts, the bridge a
    /// post already carries. Should the window not open on somebody's
    /// machine, the page and the build from a saved file are still there.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class BridgeBuilderCommand : DcaCommand
    {
        private const string BACK = "Back to '{0}'";
        private const string ANOTHER = "Another bridge";
        private const string WINDOW = "Try the window again";
        private const string BROWSER = "Open the builder in the browser";
        private const string FROM_FILE = "Build from a saved design file";

        /// <summary>Why the window could not be opened the last time it was tried in this session of Revit; null while it opens.</summary>
        private static string _broken;

        private Output output;
        private string registryFile;
        private JObj registry;

        protected override void Run()
        {
            Document doc = Doc;

            // the builder is open: back to it, or on to another bridge
            if (BridgeBuilderSession.IsOpen)
            {
                string on = BridgeBuilderSession.OpenOn;
                string back = Py.Fmt(BACK, on);
                string ans = Forms.Alert(
                    Py.Fmt("The builder is open on '{0}'.{1}", on,
                           BridgeBuilderSession.Unsaved
                               ? " It has changes that are neither built nor saved to a design file - they are lost when " +
                                 "the builder moves on to another bridge."
                               : ""),
                    new[] { back, ANOTHER, "Cancel" }, title: "Bridge Builder");
                if (ans == back)
                {
                    BridgeBuilderSession.BringForward();
                    return;
                }
                if (ans != ANOTHER)
                    throw Script.Exit();
            }

            // the window would not open last time: it can be tried again, and what it replaced is still there
            bool browser = false;
            if (_broken != null && !BridgeBuilderSession.IsOpen)
            {
                string pick = Forms.CommandSwitch(
                    new[] { WINDOW, BROWSER, FROM_FILE },
                    "The Bridge Builder window could not be opened last time" + (_broken.Length > 0 ? " (" + _broken + ")" : "") +
                    ". The page it replaced still works: open the builder in the browser, save the design there, and " +
                    "build from the saved file.");
                if (pick == FROM_FILE)
                {
                    RunStep(new BuildBridgeTool());
                    return;
                }
                if (pick == BROWSER)
                    browser = true;
                else if (pick != WINDOW)
                    throw Script.Exit();
            }

            output = Script.GetOutput();

            registryFile = BridgeRevit.RegistryPath(doc);
            registry = Bridge.LoadRegistry(registryFile);
            var cands = BridgeSync.DesignCandidates(BridgeSync.DesignFolders(registry));

            // edit a bridge already built here, delete one, or build a new one on four posts
            string editing = null;
            while (true)
            {
                List<BridgeRevit.BridgeRow> rows = BridgeSync.BridgeRows(doc, registry, cands);
                if (rows.Count == 0)
                    break;
                BridgeDialog.Choice choice = BridgeDialog.Choose(
                    rows, "edit",
                    // pyMEP: "the page opens on its posts"; the builder is a window here
                    intro: "Bridges built in this model. Edit one - the builder opens on its posts with its saved " +
                           "design - delete one, or build a new bridge on four other posts.",
                    hint: "A post carries one bridge. 'posts moved': the posts are not where the bridge was built - " +
                          "editing lays its design out on them as they are now, or run Update Bridges to move the " +
                          "bridge. 'post ... gone': edit it to pick its posts again (it keeps its element ids), or " +
                          "delete it.");
                if (choice == null)
                    throw Script.Exit();
                if (choice.Action == "delete")
                {
                    DeleteBridges(choice.Names);
                    continue;
                }
                if (choice.Action == "edit")
                    editing = choice.Name;
                break;
            }

            IList<Element> startEls, endEls;
            (string name, long id)? taken;
            if (!string.IsNullOrEmpty(editing))
            {
                JObj rec = (JObj)((JObj)registry["bridges"])[editing];
                string problem = BridgeRevit.PostsProblem(doc, rec);
                if (problem.Length > 0)
                {
                    string again = "Pick its posts again";
                    string drop = Py.Fmt("Delete '{0}'", editing);
                    string ans = Forms.Alert(
                        Py.Fmt("{0}: {1}.\n\nPick its four posts again - the bridge keeps its design and, when you build " +
                               "it, its element ids, so dimensions and tags on it stay. Or delete it.", editing, problem),
                        new[] { again, drop, "Cancel" }, title: "Bridge Builder");
                    if (ans == drop)
                    {
                        DeleteBridges(new List<string> { editing });
                        throw Script.Exit();
                    }
                    if (ans != again)
                        throw Script.Exit();
                    var four = PickFour(editing);
                    taken = four.taken;
                    var oriented = BridgeRevit.OrientLike(rec, four.start, four.end);   // its start stays its start
                    startEls = oriented.start;
                    endEls = oriented.end;
                }
                else
                {
                    JObj src = rec.Get("source", new JObj()) as JObj;
                    startEls = IdsOf(src, "start_ids").Select(i => doc.GetElement(RevitUtil.MakeId(i))).ToList();
                    endEls = IdsOf(src, "end_ids").Select(i => doc.GetElement(RevitUtil.MakeId(i))).ToList();
                    taken = null;
                }
            }
            else
            {
                var four = PickFour(null);
                startEls = four.start;
                endEls = four.end;
                taken = four.taken;
            }

            // a post carries one bridge: edit that bridge on these posts, or delete it and build here
            if (taken != null)
            {
                string other = taken.Value.name;
                string otherProblem = BridgeRevit.PostsProblem(doc, (JObj)((JObj)registry["bridges"])[other]);
                string use = Py.Fmt("Edit '{0}' on these posts", other);
                string drop = Py.Fmt("Delete '{0}', then build here", other);
                string ans = Forms.Alert(
                    Py.Fmt("Post {1} already carries '{0}'{2}. A post carries one bridge.\n\n" +
                           "Edit '{0}' on these four posts - it keeps its design and, when you build it, its element " +
                           "ids - or delete '{0}' and build {3} here.",
                           other, taken.Value.id, otherProblem.Length > 0 ? Py.Fmt(" ({0})", otherProblem) : "",
                           !string.IsNullOrEmpty(editing) ? Py.Fmt("'{0}'", editing) : "a new bridge"),
                    new[] { use, drop, "Cancel" }, title: "Bridge Builder");
                if (ans == use)
                {
                    editing = other;
                    var oriented = BridgeRevit.OrientLike((JObj)((JObj)registry["bridges"])[other], startEls, endEls);
                    startEls = oriented.start;
                    endEls = oriented.end;
                }
                else if (ans == drop)
                {
                    if (!DeleteBridges(new List<string> { other }))
                        throw Script.Exit();
                }
                else
                {
                    throw Script.Exit();
                }
            }

            List<JObj> startPosts = null, endPosts = null;
            Bridge.Frame frame = null;
            try
            {
                startPosts = startEls.Select(BridgeRevit.PostInfo).ToList();
                endPosts = endEls.Select(BridgeRevit.PostInfo).ToList();
                frame = Bridge.FrameFromPosts(startPosts, endPosts);
            }
            catch (ValueError ex)
            {
                Forms.Alert(Py.Fmt("{0}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            JObj source = BridgeBuilderSession.SourceOf(startPosts, endPosts);
            string existingName = editing;
            JObj existing = !string.IsNullOrEmpty(existingName)
                ? ((JObj)registry["bridges"]).Get(existingName) as JObj : null;
            // a design saved for this bridge since it was built opens instead of the built one
            var newer = Py.Truthy(existing) ? BridgeSync.NewerDesign(existing, cands) : null;
            object design;
            if (Py.Truthy(existing))
                design = newer != null ? newer.Value.parsed["design"] : existing["design"];
            else
                design = Bridge.LatestDesign(registry);
            JObj data = BridgeBuilderSession.Data(
                doc, !string.IsNullOrEmpty(existingName) ? existingName : Bridge.NextName(registry),
                frame, startPosts, endPosts, source, design);

            // what the script printed about the posts, and about the bridge whose design is loaded
            string posts = Py.Fmt("{0}: start posts {1}, end posts {2}; span {3:.3f} m between the pair " +
                                  "midpoints, posts {4:.3f} m apart, {5:.0f} mm along x {6:.0f} mm across ({10}), " +
                                  "{7:.3f} m tall; bases {8:.3f} -> {9:.3f} m (rise {11:+.0f} mm).",
                                  data["name"], string.Join(", ", ((JArr)source["start_ids"]).Select(i => Py.Str(i))),
                                  string.Join(", ", ((JArr)source["end_ids"]).Select(i => Py.Str(i))), frame.Span,
                                  frame.TL - frame.TR, frame.PostSize * 1000.0,
                                  Bridge.PostHalfT(frame) * 2000.0, frame.PostHeight,
                                  frame.Z0, frame.Z1,
                                  startPosts.Concat(endPosts).All(p => Py.Truthy(p.Get("section")))
                                      ? "measured from the posts' geometry"
                                      : "from the post type's size parameters - the posts' geometry could not be read",
                                  (frame.Z1 - frame.Z0) * 1000.0);
            string loaded = "";
            if (!string.IsNullOrEmpty(existingName))
            {
                List<long> now = Py.Sorted(Bridge.PostIds(source));
                List<long> was = Py.Sorted(Bridge.PostIds(existing));
                bool movedTo = !now.SequenceEqual(was);
                loaded = Py.Fmt("its design is loaded{0}", movedTo
                                    ? Py.Fmt(" onto these posts (it was on {0})",
                                             string.Join(", ", Bridge.PostIds(existing).Select(i => Py.Str(i))))
                                    : "");
            }

            if (!browser)
            {
                try
                {
                    // the window says in its foot what the script printed: nothing goes to the output window
                    BridgeBuilderSession.Open(UiApp, doc, data,
                                              posts + (loaded.Length > 0
                                                  ? Py.Fmt(" Its {0}; Build updates it in place (element ids kept).",
                                                           loaded.Substring("its ".Length))
                                                  : ""));
                    _broken = null;
                    return;
                }
                catch (Exception ex)
                {
                    Exception why = ex;
                    while (why.InnerException != null) why = why.InnerException;
                    string reason = (why.Message ?? "").Trim();
                    int line = reason.IndexOfAny(new[] { '\r', '\n' });
                    if (line >= 0) reason = reason.Substring(0, line);
                    if (reason.Length > 200) reason = reason.Substring(0, 200) + "...";
                    _broken = reason;

                    string pick = Forms.CommandSwitch(
                        new[] { BROWSER, FROM_FILE },
                        "The Bridge Builder window could not be opened" + (reason.Length > 0 ? " (" + reason + ")" : "") +
                        ". The page it replaced still works: open the builder in the browser, save the design there, " +
                        "and build from the saved file. Please pass the reason on.");
                    if (pick == FROM_FILE)
                    {
                        RunStep(new BuildBridgeTool());
                        return;
                    }
                    if (pick != BROWSER)
                        throw Script.Exit();
                }
            }

            // the builder as pyMEP opens it: a page in the browser, written beside the model's exports
            string htmlPath = Script.ContentFile("bridge", "bridge_builder.html");
            string template = BridgeSync.ReadText(htmlPath);
            string folder = Config.GetExportFolder(doc.Title);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            string page = Path.Combine(folder, Py.Fmt("bridge_builder_{0}.html",
                                                      DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv)));
            // io.open(page, "w", encoding="utf-8", newline="\n")
            File.WriteAllBytes(page, new UTF8Encoding(false).GetBytes(Bridge.FillPage(template, data)));
            DashboardLaunch.LaunchHtml(page);

            output.PrintMd("### Bridge Builder");
            output.PrintMd(Py.Fmt("**{0}**: start posts {1}, end posts {2}; span **{3:.3f} m** between the pair " +
                                  "midpoints, posts {4:.3f} m apart, {5:.0f} mm along x {6:.0f} mm across ({10}), " +
                                  "{7:.3f} m tall; bases {8:.3f} -> {9:.3f} m (rise {11:+.0f} mm).",
                                  data["name"], string.Join(", ", ((JArr)source["start_ids"]).Select(i => Py.Str(i))),
                                  string.Join(", ", ((JArr)source["end_ids"]).Select(i => Py.Str(i))), frame.Span,
                                  frame.TL - frame.TR, frame.PostSize * 1000.0,
                                  Bridge.PostHalfT(frame) * 2000.0, frame.PostHeight,
                                  frame.Z0, frame.Z1,
                                  startPosts.Concat(endPosts).All(p => Py.Truthy(p.Get("section")))
                                      ? "measured from the posts' geometry"
                                      : "from the post type's size parameters - the posts' geometry could not be read",
                                  (frame.Z1 - frame.Z0) * 1000.0));
            if (!string.IsNullOrEmpty(existingName))
                output.PrintMd(Py.Fmt("**{0}** - {1}; saving and building updates it in place (element ids kept).",
                                      existingName, loaded));
            output.PrintMd(Py.Fmt("Builder page: `{0}`. Save the design there, then press **Bridge Builder** again " +
                                  "and choose **{1}**.", page, FROM_FILE));
        }

        /// <summary>[int(i) for i in src.get(key, [])]</summary>
        private static List<long> IdsOf(JObj src, string key)
        {
            var ids = new List<long>();
            object v = src.Get(key, new JArr());
            foreach (object i in (System.Collections.IEnumerable)v)
                ids.Add(BridgeSync.PyInt(i));
            return ids;
        }

        /// <summary>Confirm, then delete the bridges' elements and records. True when deleted.</summary>
        private bool DeleteBridges(List<string> names)
        {
            string text = BridgeSync.RemovalText(Doc, registry, names);
            if (Forms.Alert(text, new[] { "Delete", "Cancel" }, title: "Delete bridge") != "Delete")
                return false;
            var notes = BridgeSync.Remove(Doc, registry, names, true,
                                          DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv), BridgeSync.TimeNow());
            Bridge.SaveRegistry(registryFile, registry);
            output.PrintMd("### Deleted");
            output.PrintTable(notes.Select(n => new object[] { n.name, n.note }), new[] { "Bridge", "Result" });
            return true;
        }

        /// <summary>
        /// (start posts, end posts, (bridge, post) when one of them already
        /// carries a bridge other than skip) - the four posts selected before
        /// the click, else picked pair by pair.
        /// </summary>
        private (IList<Element> start, IList<Element> end, (string name, long id)? taken) PickFour(string skip)
        {
            (List<Element> start, List<Element> end)? pair = null;
            try
            {
                pair = BridgeRevit.PickPosts(Doc, UiDoc, msg => Forms.Alert(msg));
            }
            catch (ValueError ex)
            {
                Forms.Alert(Py.Fmt("{0}", ex.Message), exitscript: true);
            }
            if (pair == null)
                throw Script.Exit();
            var ids = pair.Value.start.Concat(pair.Value.end).Select(e => RevitUtil.IdValue(e.Id)).ToList();
            return (pair.Value.start, pair.Value.end, Bridge.BridgeOnPosts(registry, ids, skip: skip));
        }
    }
}
