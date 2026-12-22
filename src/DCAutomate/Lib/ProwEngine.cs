using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - the jobs of the window, done in Revit.
    ///
    /// Both calls are made in API context: from the external event of the
    /// session that keeps the window open
    /// (Commands/ProwBridge/ProwSession), or from a command. A job opens its
    /// own transactions - one undo step per job - and asks for its own
    /// picks. What it refuses or cannot do comes back in the result, never
    /// as an exception: the window has no command around it to catch one.
    ///
    /// The parts: this file - the two calls, and how a job is begun and
    /// ended; ProwEngine.Scan - reading the model; ProwEngine.Draw - drawing
    /// markups where they belong; ProwEngine.LineUp - views of the model
    /// lined up and put on their sheets; ProwEngine.Sections - sections from
    /// marks and picked cuts; ProwEngine.Jobs - the rest.
    /// </summary>
    public static partial class ProwEngine
    {
        /// <summary>
        /// Called right before somebody is asked to pick in Revit, with the
        /// words of the prompt: the session brings Revit to the front and
        /// tells the window what is being waited for. May be null.
        /// </summary>
        public static Action<string> Picking;

        /// <summary>
        /// Read the model: which PRoW sheets and views it has, what is drawn
        /// where. Changes nothing. With no project open the scan says so
        /// (HasModel false); it is never null.
        /// </summary>
        public static ProwScan Scan(UIApplication app, Prow.DataSet data)
        {
            try
            {
                return Read(app, data).Scan;
            }
            catch (Exception)
            {
                return new ProwScan();
            }
        }

        /// <summary>
        /// Do a job (every kind but Classic, which is the session's) and read
        /// the model again. A pick that was given up with Esc ends the job
        /// with Ok false and nothing changed.
        /// </summary>
        public static ProwResult Run(UIApplication app, Prow.DataSet data, ProwJob job)
        {
            var res = new ProwResult();
            var j = new Job { App = app, Data = data, Ask = job ?? new ProwJob { Kind = ProwJobKind.Scan }, Res = res };
            bool kept = false;
            try
            {
                Do(j);
                kept = End(j, true);
                if (!kept)
                {
                    res.Ok = false;
                    res.Message = "Revit would not keep the changes: nothing was changed.";
                    res.Report.Clear();
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                End(j, false);
                res.Ok = false;
                res.Message = "Cancelled: nothing was changed.";
                res.Report.Clear();
            }
            catch (Refusal r)
            {
                End(j, false);
                res.Ok = false;
                res.Message = r.Message;
                res.Report.Clear();
                res.Report.AddRange(r.Lines);
            }
            catch (Exception ex)
            {
                End(j, false);
                res.Ok = false;
                res.Message = "That did not work, and nothing was changed" + Says(ex) + ".";
                res.Report.Clear();
            }
            // the model as the job left it: read once more, unless the job's last reading is of exactly that
            try
            {
                res.Scan = kept && j.Fresh && j.M != null ? j.M.Scan : Scan(app, data);
            }
            catch (Exception)
            {
                res.Scan = new ProwScan();
            }
            return res;
        }

        // ------------------------------------------------------------------ a job

        /// <summary>A job says no: nothing was changed, and the message is the reason, in words for whoever draws.</summary>
        private sealed class Refusal : Exception
        {
            public readonly List<string> Lines = new List<string>();
            public Refusal(string message) : base(message) { }
        }

        /// <summary>A job under way.</summary>
        private sealed class Job
        {
            public UIApplication App;
            public UIDocument UiDoc;
            public Document Doc;
            public Prow.DataSet Data;
            public ProwJob Ask;
            public ProwResult Res;
            /// <summary>The model as it was last read: read again (Reread) after every step that changes what a later one goes by.</summary>
            public Model M;
            public TransactionGroup Group;
            /// <summary>How many steps Revit kept: none means there is nothing to undo.</summary>
            public int Kept;
            /// <summary>Nothing was changed, and no other view brought to the front, since the model was last read.</summary>
            public bool Fresh;

            public void Say(string line)
            {
                if (!string.IsNullOrEmpty(line)) Res.Report.Add(line);
            }

            public void Reread()
            {
                M = Read(App, Data);
                Fresh = true;
            }
        }

        private static void Do(Job j)
        {
            ProwJob q = j.Ask;
            if (q.Kind == ProwJobKind.Classic) throw new Refusal("That dialog is opened by the panel itself.");
            if (q.Kind == ProwJobKind.SaveSettings)
            {
                SaveSettings(j);
                return;
            }
            if (j.Data == null) throw new Refusal("The PRoW markup set could not be read.");
            j.Reread();
            if (!j.M.Scan.HasModel)
            {
                if (q.Kind == ProwJobKind.Scan) return;
                throw new Refusal("Open a project in Revit first.");
            }
            j.Doc = j.M.Doc;
            j.UiDoc = j.M.UiDoc;
            switch (q.Kind)
            {
                case ProwJobKind.Scan: return;
                case ProwJobKind.Show: Show(j); return;
            }
            if (j.Doc.IsReadOnly) throw new Refusal("This model is read-only: nothing can be changed in it.");
            if (j.Doc.IsModifiable) throw new Refusal("Revit is in the middle of something else. Finish that, then try again.");
            switch (q.Kind)
            {
                case ProwJobKind.BuildMissing: BuildMissing(j); break;
                case ProwJobKind.Draw: Draw(j); break;
                case ProwJobKind.Erase: Erase(j); break;
                case ProwJobKind.LineUp: LineUp(j); break;
                case ProwJobKind.Forget: Forget(j); break;
                case ProwJobKind.BuildSection: BuildSection(j); break;
                case ProwJobKind.PickCut: PickCut(j); break;
                case ProwJobKind.SetHeight: SetHeight(j); break;
                case ProwJobKind.Place: Place(j); break;
                case ProwJobKind.SaveChoices: SaveChoices(j); break;
                case ProwJobKind.Hatches: Hatches(j); break;
                default: throw new Refusal("That is not something this panel does in Revit.");
            }
        }

        /// <summary>Begin the job's one undo step. Everything a job changes is changed after this.</summary>
        private static void Begin(Job j, string what)
        {
            j.Group = new TransactionGroup(j.Doc, Brand.Text("pyMEP: PRoW Bridge - " + what));
            j.Group.Start();
        }

        /// <summary>
        /// End it: kept as one undo step, or undone as if the job had never
        /// run. False where it was to be kept and Revit would not.
        /// </summary>
        private static bool End(Job j, bool keep)
        {
            TransactionGroup g = j.Group;
            j.Group = null;
            if (g == null) return true;
            bool ok = true;
            try
            {
                if (g.HasStarted() && !g.HasEnded())
                {
                    if (keep && j.Kept > 0)
                    {
                        try
                        {
                            ok = g.Assimilate() == TransactionStatus.Committed;
                        }
                        catch (Exception)
                        {
                            ok = false;
                        }
                        if (!ok && !g.HasEnded()) g.RollBack();
                    }
                    else g.RollBack();
                }
            }
            catch (Exception)
            {
                ok = !keep;
            }
            try { g.Dispose(); } catch (Exception) { }
            return ok;
        }

        /// <summary>
        /// One step of a job, in a transaction of its own inside the job's
        /// undo step. Null where Revit kept it; else what went wrong - the
        /// step is undone, and the caller says what that means. A refusal
        /// and a pick given up pass through: they end the whole job.
        /// </summary>
        private static Exception Step(Job j, string what, Action work)
        {
            var t = new Transaction(j.Doc, Brand.Text("pyMEP: PRoW Bridge - " + what));
            RevitUtil.Quiet(t);
            try
            {
                t.Start();
                j.Fresh = false;
                work();
                if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("");       // Revit undid it, and said why itself
                j.Kept++;
                return null;
            }
            catch (Refusal)
            {
                Undo(t);
                throw;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                Undo(t);
                throw;
            }
            catch (Exception ex)
            {
                Undo(t);
                return ex;
            }
            finally
            {
                try { t.Dispose(); } catch (Exception) { }
            }
        }

        /// <summary>A step the job cannot do without: where Revit will not keep it, the job is refused.</summary>
        private static void Must(Job j, string what, string elseSay, Action work)
        {
            Exception ex = Step(j, what, work);
            if (ex != null) throw new Refusal(elseSay + Says(ex) + ".");
        }

        private static void Undo(Transaction t)
        {
            try
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------ words

        /// <summary>" (Revit says: …)" - for where nothing better is known than what Revit said.</summary>
        private static string Says(Exception ex)
        {
            string s = ex != null ? (ex.Message ?? "").Trim() : "";
            int nl = s.IndexOfAny(new[] { '\r', '\n' });
            if (nl >= 0) s = s.Substring(0, nl).Trim();
            if (s.Length > 180) s = s.Substring(0, 180).TrimEnd() + "…";
            s = s.TrimEnd('.');
            return s.Length == 0 ? "" : " (Revit says: " + s + ")";
        }

        private static string N(int n) { return n.ToString(CultureInfo.InvariantCulture); }

        /// <summary>"1 view", "3 views".</summary>
        private static string Count(int n, string what) { return ProwStatus.Count(n, what); }

        private static string Mm(double feet)
        {
            return Math.Round(Math.Abs(feet) * Prow.MmPerFoot).ToString("#,0", CultureInfo.InvariantCulture);
        }

        /// <summary>"A-A" for the title of a section; the view's title for anything else.</summary>
        private static string Title(Prow.ViewDef vd)
        {
            return vd == null ? "" : string.IsNullOrEmpty(vd.Title) ? vd.Id : vd.Title;
        }

        /// <summary>The view or part a job names, with its sheet. Refuses a name the set does not have.</summary>
        private static Prow.ViewDef Named(Job j, string id, out Prow.SheetDef sheet)
        {
            sheet = null;
            if (!string.IsNullOrEmpty(id))
                foreach (Prow.SheetDef s in j.Data.Sheets)
                {
                    Prow.ViewDef v = s.ViewOrPart(id);
                    if (v == null) continue;
                    sheet = s;
                    return v;
                }
            throw new Refusal("The markup set has no view " + (string.IsNullOrEmpty(id) ? "by that name" : id) + ".");
        }
    }
}
