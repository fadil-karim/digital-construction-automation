using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// Build Bridge - model the bridge a Bridge Builder design describes
    /// (port of 14_Bridges.panel/02_BuildBridge.pushbutton/script.py).
    ///
    /// Reads the design file the builder saved (newest bridge_*.json in
    /// Downloads, or a pick), reads the four posts it names, and in one
    /// transaction places the deck floor inside the posts (sloped from the
    /// start bases to the end bases), both trusses, the cross beams and plan
    /// bracing with their tops on the floor underside, the deck stiffeners
    /// hosted on the floor and the railings along the deck edges. Every element
    /// is recorded against the bridge name for Update Bridges.
    /// </summary>
    /// <remarks>
    /// Not a ribbon button any more. The Bridge Builder window builds with it:
    /// BridgeBuilderSession hands it the design as it stands in the window
    /// (<see cref="From"/>) where the button read a file, and everything after
    /// that - the checks, the questions, the transaction, the record, the
    /// report - is the one path. The Bridge Builder button also falls back on
    /// it, reading a saved design file as before, if the window cannot be
    /// opened.
    /// </remarks>
    public sealed class BuildBridgeTool : DcaCommand
    {
        private const string BROWSE = "Browse for a design file saved elsewhere...";
        private const string OTHER = "Choose another design file";

        /// <summary>A design handed over by the Bridge Builder window, in place of a file to choose.</summary>
        public sealed class Handed
        {
            /// <summary>The design file as the window would save it now ("kind": "pymep-bridge").</summary>
            public string Text;
            /// <summary>The file the window last saved the design to, recorded as the bridge's design file; null when it saved none.</summary>
            public string File;
        }

        /// <summary>The window's design; null to read a saved design file, as the button did.</summary>
        public Handed From;

        /// <summary>Called before somebody is asked to pick the posts in Revit (the window lets Revit come to the front).</summary>
        public Action Picking;

        /// <summary>After a build that went through: one line saying what was built. Null while nothing was.</summary>
        public string Outcome { get; private set; }

        /// <summary>What was built has something that failed - a member, or the deck.</summary>
        public bool OutcomeWarns { get; private set; }

        /// <summary>The posts the bridge was built on: the design's, or the four picked again where one of those was gone.</summary>
        public JObj Source { get; private set; }

        private static List<string> DesignFiles()
        {
            List<string> files = BridgeSync.Glob(Config.GetDownloadsFolder(), "bridge_*.json");
            return Py.Sorted(files, p => -BridgeSync.GetMtime(p));
        }

        /// <summary>
        /// The design file: the only one in Downloads, else (or when asked
        /// for another) one picked from the newest twelve or browsed for.
        /// </summary>
        private static string ChooseFile(bool forceList)
        {
            List<string> files = DesignFiles();
            if (files.Count == 1 && !forceList)
                return files[0];
            List<string> recent = files.Take(12).ToList();
            var labels = recent.Select(p => Py.Fmt("{0}   ({1})", BridgeSync.Basename(p),
                                                   File.GetLastWriteTime(p).ToString("yyyy-MM-dd HH:mm", Py.Inv)))
                               .ToList();
            labels.Add(BROWSE);
            string pick = Forms.SelectFromList(labels, title: "Which design?", buttonName: "Build");
            if (string.IsNullOrEmpty(pick))
                throw Script.Exit();
            if (pick == BROWSE)
            {
                string path = Forms.PickFile("json", title: "Bridge design file (bridge_<name>.json)");
                if (string.IsNullOrEmpty(path))
                    throw Script.Exit();
                return path;
            }
            return recent[labels.IndexOf(pick)];
        }

        private static string IdsJoined(IEnumerable<long> ids)
        {
            return string.Join(", ", ids.Select(i => Py.Fmt("{0}", i)));
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            string registryFile = BridgeRevit.RegistryPath(doc);
            JObj registry = Bridge.LoadRegistry(registryFile);
            var bridges = (JObj)registry["bridges"];
            bool forceList = false;
            bool handed = From != null;         // the design comes from the window, not from a file
            string path;
            string label;                       // what the messages call the design: its file, or the window
            double saved;                       // when the design was saved
            string name;
            JObj design;
            JObj source;
            JObj built;
            while (true)
            {
                string text;
                if (handed)
                {
                    path = string.IsNullOrEmpty(From.File) ? null : From.File;
                    label = "The design in the builder";
                    text = From.Text;
                    saved = BridgeSync.TimeNow();   // it is the design as it stands: newer than anything done to the bridge
                }
                else
                {
                    path = ChooseFile(forceList);
                    forceList = true;
                    label = BridgeSync.Basename(path);
                    text = BridgeSync.ReadText(path);
                    saved = BridgeSync.GetMtime(path);
                }
                JObj designFile = null;
                try
                {
                    designFile = Bridge.ParseDesignFile(text);
                }
                catch (ValueError ex)
                {
                    Forms.Alert(Py.Fmt("{0}:\n\n{1}", label, ex.Message), exitscript: true);
                }
                name = (string)designFile["name"];
                design = (JObj)designFile["design"];
                source = (JObj)designFile["source"];
                // a design saved before its bridge was deleted is not built again unasked
                JObj dead = bridges.ContainsKey(name) ? null
                    : Bridge.DeletedBridge(registry, name, saved);
                if (Py.Truthy(dead))
                {
                    string again = "Build it again";
                    string ans = Forms.Alert(
                        Py.Fmt("{0} is a design for '{1}', which was {2} on {3} - this file is from before that.\n\n" +
                               "Build it again as a new bridge?",
                               label, name,
                               Py.Truthy(dead.Get("elements_deleted")) ? "deleted" : "forgotten",
                               dead.Get("when", "?")),
                        new[] { again, OTHER, "Cancel" }, title: "Build Bridge");
                    if (ans == OTHER)
                        continue;
                    if (ans != again)
                        throw Script.Exit();
                }
                // the posts as they are now; when one is gone, pick the four the bridge goes on
                string problem = BridgeRevit.PostsProblem(doc, new JObj { { "source", source } });
                built = bridges.Get(name) as JObj;
                if (problem.Length > 0 && Py.Truthy(built) &&
                    !Bridge.PostIds(built).SequenceEqual(Bridge.PostIds(source)) &&
                    BridgeRevit.PostsProblem(doc, built).Length == 0)
                {
                    // an older file for a bridge that has been moved onto other posts since: build on those
                    output.PrintMd(Py.Fmt("{0} names posts {1}, but '{2}' is on posts {3} now ({4}) - built on those.",
                                          label, IdsJoined(Bridge.PostIds(source)), name,
                                          IdsJoined(Bridge.PostIds(built)), problem));
                    source = new JObj((JObj)built["source"]);
                    problem = "";
                }
                if (problem.Length > 0)
                {
                    string repick = "Pick the four posts";
                    // the window has one design, and no other file to choose
                    string ans = handed
                        ? Forms.Alert(
                            Py.Fmt("{0} is for '{1}' on posts {2}, but {3}.\n\nPick the four posts to build it on - if it is " +
                                   "already built it is updated in place and keeps its element ids.", label, name,
                                   IdsJoined(Bridge.PostIds(source)), problem),
                            new[] { repick, "Cancel" }, title: "Build Bridge")
                        : Forms.Alert(
                        Py.Fmt("{0} is for '{1}' on posts {2}, but {3}.\n\nPick the four posts to build it on - if it is " +
                               "already built it is updated in place and keeps its element ids - or choose another " +
                               "design file.", label, name,
                               IdsJoined(Bridge.PostIds(source)), problem),
                        new[] { repick, OTHER, "Cancel" }, title: "Build Bridge");
                    if (ans == OTHER)
                        continue;
                    if (ans != repick)
                        throw Script.Exit();
                    (List<Element> start, List<Element> end)? pair = null;
                    if (Picking != null)
                        Picking();
                    try
                    {
                        pair = BridgeRevit.PickPosts(doc, UiDoc, msg => Forms.Alert(msg), useSelection: false);
                    }
                    catch (ValueError ex)
                    {
                        Forms.Alert(Py.Fmt("{0}", ex.Message), exitscript: true);
                    }
                    if (pair == null)
                        throw Script.Exit();
                    // a built bridge keeps its start at the same end
                    var oriented = BridgeRevit.OrientLike(built, pair.Value.start, pair.Value.end);
                    source = new JObj
                    {
                        { "start_ids", new JArr(oriented.start.Select(e => (object)RevitUtil.IdValue(e.Id))) },
                        { "end_ids", new JArr(oriented.end.Select(e => (object)RevitUtil.IdValue(e.Id))) },
                        { "labels", new JArr(oriented.start.Concat(oriented.end).Select(e => (object)BridgeRevit.ElementLabel(e))) },
                    };
                }
                break;
            }

            List<JObj> startPosts, endPosts;
            Bridge.Frame frame = null;
            try
            {
                startPosts = BridgeRevit.PostsFromIds(doc, (System.Collections.IEnumerable)source["start_ids"]);
                endPosts = BridgeRevit.PostsFromIds(doc, (System.Collections.IEnumerable)source["end_ids"]);
                frame = Bridge.FrameFromPosts(startPosts, endPosts);
            }
            catch (ValueError ex)
            {
                Forms.Alert(Py.Fmt("The posts cannot carry a bridge: {0}", ex.Message), exitscript: true);
            }

            // types and level (the values read from the types go into the design)
            BridgeSync.Types types = null;
            try
            {
                types = BridgeSync.Resolve(doc, design, frame);
            }
            catch (ValueError ex)
            {
                Forms.Alert(Py.Fmt("{0}", ex.Message), exitscript: true);
            }
            Dictionary<string, Element> symbols = types.Symbols;
            Element stiffenerSym = types.Stiffener;
            Element railingType = types.Railing;
            Level level = types.Level;

            JObj old = bridges.Get(name) as JObj;
            string renamedFrom = null;
            if (old == null)
            {
                // the same posts under another name: that bridge is the one being changed (renamed)
                string other = Bridge.BridgeWithSource(registry, source);
                if (!string.IsNullOrEmpty(other))
                {
                    old = (JObj)bridges[other];
                    renamedFrom = other;
                }
            }
            // a post carries one bridge: one of these posts already carries another
            var taken = Bridge.BridgeOnPosts(registry, Bridge.PostIds(source),
                                             skip: !string.IsNullOrEmpty(renamedFrom) ? renamedFrom : name);
            if (taken != null && old != null && renamedFrom == null)
            {
                Forms.Alert(Py.Fmt("'{0}' is built, and post {2} of this design carries '{1}'. A post carries one bridge - " +
                                   "delete one of them (Delete Bridges), or pick other posts for '{0}' in Bridge Builder.",
                                   name, taken.Value.name, taken.Value.id), exitscript: true);
            }
            if (taken != null)
            {
                string replace = Py.Fmt("Replace '{0}' with this design", taken.Value.name);
                string ans = Forms.Alert(
                    Py.Fmt("Post {1} already carries '{0}'. A post carries one bridge.\n\nReplace '{0}' with this design - " +
                           "it is updated in place on these posts{2}, keeping its element ids - or cancel.",
                           taken.Value.name, taken.Value.id,
                           taken.Value.name != name ? Py.Fmt(" and renamed '{0}'", name) : ""),
                    new[] { replace, "Cancel" }, title: "Build Bridge");
                if (ans != replace)
                    throw Script.Exit();
                old = (JObj)bridges[taken.Value.name];
                renamedFrom = taken.Value.name;
            }
            bool rebuild = false;
            if (Py.Truthy(old))
            {
                string pick = Forms.Alert(
                    Py.Fmt("'{0}' is already built ({1}){2}.\n\nUpdate it in place: its elements keep their ids, so " +
                           "dimensions and tags on it stay - members the design no longer has are removed and new " +
                           "ones added. Or rebuild it with all-new elements.",
                           !string.IsNullOrEmpty(renamedFrom) ? renamedFrom : name, old.Get("updated", "?"),
                           !string.IsNullOrEmpty(renamedFrom) ? Py.Fmt(" - it becomes '{0}'", name) : ""),
                    new[] { "Update in place", "Rebuild with new elements", "Cancel" }, title: "Build Bridge");
                if (pick == "Rebuild with new elements")
                    rebuild = true;
                else if (pick != "Update in place")
                    throw Script.Exit();
            }
            bool inPlace = Py.Truthy(old) && !rebuild;

            double sharedElev = Py.Float(BridgeRevit.ProjectPosition(doc)["elev_m"]);
            BridgeSync.SyncResult res = null;
            using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: {0} bridge '{1}'", inPlace ? "Update" : "Build", name))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    JObj baseRec = old;
                    var others = bridges.Keys.Where(n => n != name && n != renamedFrom).Cast<object>().ToList();
                    if (Py.Truthy(old) && rebuild)
                    {
                        // only the bridge's own elements (marked with its name), never its posts
                        BridgeRevit.DeleteBridge(doc, old, !string.IsNullOrEmpty(renamedFrom) ? renamedFrom : name, others);
                        baseRec = null;
                    }
                    res = BridgeSync.Sync(doc, name, design, source, frame, baseRec, types, sharedElev, others);
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Failed, nothing changed:\n\n{0}", ex.Message), exitscript: true);
                }
            }
            Dictionary<string, long> memberIds = res.MemberIds;
            long? floorId = res.FloorId;
            var failed = res.Failed;
            List<Bridge.Member> mems = res.Members;
            int railsMade = res.RailsMade, railsHosted = res.RailsHosted;
            string postsNote = res.Posts;
            // the posts as they are now, for the tracking record
            try
            {
                frame = Bridge.FrameFromPosts(BridgeRevit.PostsFromIds(doc, (System.Collections.IEnumerable)source["start_ids"]),
                                              BridgeRevit.PostsFromIds(doc, (System.Collections.IEnumerable)source["end_ids"]));
            }
            catch (Exception)
            {
            }

            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv);
            if (!string.IsNullOrEmpty(renamedFrom) && renamedFrom != name)
                bridges.Pop(renamedFrom);
            var deleted = registry.Get("deleted", new JObj()) as JObj;
            if (deleted != null)
                deleted.Pop(name);       // built again: no longer a deleted bridge
            object oldAliases = (old ?? new JObj()).Get("aliases");
            var aliases = Py.Truthy(oldAliases) ? JArr.From((System.Collections.IEnumerable)oldAliases) : new JArr();
            if (!string.IsNullOrEmpty(renamedFrom) && renamedFrom != name && !aliases.Contains(renamedFrom))
                aliases.Add(renamedFrom);
            bridges[name] = Bridge.Record(name, design, source, frame, memberIds, floorId, stamp,
                                          extra: new JObj
                                          {
                                              // the window's design is of the moment it was built; the file's of when it was saved
                                              { "design_file", path }, { "design_mtime", (long)saved },   // an int, as IronPython's getmtime
                                              { "aliases", aliases },
                                          });
            try
            {
                Bridge.SaveRegistry(registryFile, registry);
            }
            catch (Exception ex)
            {
                output.PrintMd(Py.Fmt("**Could not save the tracking file** ({0}) - Update Bridges will not " +
                                      "know this bridge.", ex.Message));
            }

            try
            {
                var ids = new List<ElementId>();
                foreach (long i in memberIds.Values)
                    ids.Add(RevitUtil.MakeId(i));
                if (floorId != null && floorId.Value != 0)
                    ids.Add(RevitUtil.MakeId(floorId.Value));
                UiDoc.Selection.SetElementIds(ids);
            }
            catch (Exception)
            {
            }
            Bridge.SummaryInfo summ = Bridge.Summary(design, frame, mems);
            Bridge.Frame eff = Bridge.EffectiveFrame(design, frame, sharedElev);
            bool floorMade = floorId != null && floorId.Value != 0;
            output.PrintMd(Py.Fmt("### Build Bridge - {0}", name));
            if (inPlace)
                output.PrintMd(Py.Fmt("**Updated in place** - element ids kept: {0}", BridgeSync.SummaryLine(res)));
            output.PrintMd(Py.Fmt("**Posts:** {0}; {1}", postsNote, BridgeSync.PostLine(res)));
            if (railsMade != 0)
                output.PrintMd(Py.Fmt("**Railings:** {0} placed, {1} hosted on the deck{2}",
                                      railsMade, railsHosted,
                                      railsHosted == railsMade ? "" : " - Revit would not host the rest; check the railing path lies inside the deck"));
            output.PrintMd(Py.Fmt("**Span:** {0:.3f} m  |  **Rise:** {1:+.0f} mm  |  **Height:** {2:.3f} m  |  " +
                                  "**Panels:** {3} x {4:.3f} m  |  **Plan bays:** {5}  |  **Placed:** {6}  |  " +
                                  "**Failed:** {7}  |  **Deck:** {8}  |  **Level:** {9}",
                                  frame.Span, (eff.Z1 - eff.Z0) * 1000.0, summ.HeightM,
                                  summ.Panels, summ.PanelLengthM, summ.Bays, memberIds.Count,
                                  failed.Count, floorMade ? output.Linkify(RevitUtil.MakeId(floorId.Value)) : "not made",
                                  level.Name));
            var rows = new List<object[]>();
            foreach (string role in Bridge.TABLE_ROLES)
            {
                Bridge.RoleTotal r;
                if (!summ.ByType.TryGetValue(role, out r) || r == null)
                    continue;
                string tname;
                if (role == "stiffener")
                {
                    tname = stiffenerSym != null ? BridgeRevit.ElementLabel(stiffenerSym) : "(none)";
                }
                else if (role == "railing")
                {
                    tname = railingType != null ? BridgeRevit.ElementLabel(railingType) : "(none)";
                }
                else
                {
                    Element sym;
                    symbols.TryGetValue(role, out sym);
                    tname = sym != null ? BridgeRevit.ElementLabel(sym) : "-";
                }
                rows.Add(new object[] { Bridge.ROLE_LABELS[role], r.Count, Py.Fmt("{0:.2f}", r.LengthM), tname });
            }
            output.PrintTable(rows, new[] { "Role", "Count", "Length (m)", "Type" }, title: "Members");
            if (failed.Count > 0)
                output.PrintTable(failed.Select(f => new object[] { f.m.Key, f.why }), new[] { "Member", "Why" },
                                  title: Py.Fmt("Failed ({0})", failed.Count));
            output.PrintMd(Py.Fmt("Tracked in `{0}` - move the posts and run **Update Bridges**.", registryFile));
            string problemLine = BridgeSync.ProblemLine(res);
            // what was built, for whoever asked for it without a click on the ribbon (the builder's window)
            Source = source;
            OutcomeWarns = failed.Count > 0 || !floorMade;
            Outcome = Py.Fmt("'{0}' {1}: {2} element(s){3} and the deck{4}.",
                             name, inPlace ? "updated in place" : "built", memberIds.Count,
                             failed.Count > 0 ? Py.Fmt(", {0} failed", failed.Count) : "",
                             floorMade ? "" : " (deck FAILED - see the output window)");
            Forms.Alert(Py.Fmt("'{0}' {1}: {2} element(s){3} and the deck{4}.{5}\n\nThe elements are selected; one " +
                               "undo step reverses it.",
                               name, inPlace ? "updated in place" : "built", memberIds.Count,
                               failed.Count > 0 ? Py.Fmt(", {0} failed", failed.Count) : "",
                               floorMade ? "" : " (deck FAILED - see the output window)",
                               inPlace ? "\n\n" + BridgeSync.SummaryLine(res)
                                       : (problemLine.Length > 0 ? "\n\n" + problemLine : "")),
                        title: "Build Bridge");
        }
    }
}
