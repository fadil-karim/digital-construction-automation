using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    // PRoW Bridge - views of the model as the homes of AK's views.
    //
    // A view of the model becomes the home of one of AK's views by a record
    // that says how AK's drawing lies on it (ProwFit.Record, kept on the view
    // by ProwStore). The record comes from the grids AK drew, from where the
    // view is on its sheet, or from points clicked on the drawing and picked
    // in Revit. The view is then put on its sheet where AK drew it - a view
    // of somebody's own is moved, never rescaled or cropped, and never when
    // it is pinned - and its markups are drawn in it.
    public static partial class ProwEngine
    {
        // ------------------------------------------------------------------ picking

        /// <summary>
        /// Bring a view to the front. Done before a job's undo step begins:
        /// Revit changes the view in front only while nothing is open.
        /// False where it would not.
        /// </summary>
        private static bool Front(Job j, View view)
        {
            try
            {
                View now = j.UiDoc.ActiveView;
                if (now != null && now.Id.Equals(view.Id)) return true;
            }
            catch (Exception)
            {
            }
            try
            {
                j.Fresh = false;
                j.UiDoc.ActiveView = view;
                View now = j.UiDoc.ActiveView;
                return now != null && now.Id.Equals(view.Id);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// For a pick: the view has to be in front before the job begins.
        /// Where Revit will not change it now it is asked to once the job is
        /// over, and the job says to press the button again.
        /// </summary>
        private static void MustBeFront(Job j, View view)
        {
            if (Front(j, view)) return;
            bool asked = false;
            try
            {
                j.UiDoc.RequestViewChange(view);
                asked = true;
            }
            catch (Exception)
            {
            }
            throw new Refusal(asked ? "'" + view.Name + "' is coming to the front in Revit: press the button again to pick in it."
                                    : "Open '" + view.Name + "' in Revit first, then press the button again.");
        }

        /// <summary>
        /// A point picked in the view in front. Sections and elevations have
        /// no work plane to pick on until somebody gives them one: where
        /// there is none it is set to the view's own plane first, in a step
        /// of its own that Revit has kept by the time the pick begins. Esc
        /// ends the job (an exception that Run turns into "cancelled").
        /// </summary>
        private static XYZ Pick(Job j, View view, string prompt, bool snaps = true)
        {
            bool has = true;
            try { has = view.SketchPlane != null; } catch (Exception) { }
            if (!has) GivePlane(j, view);
            ObjectSnapTypes snap = snaps
                ? ObjectSnapTypes.Endpoints | ObjectSnapTypes.Intersections | ObjectSnapTypes.Midpoints | ObjectSnapTypes.Centers |
                  ObjectSnapTypes.Nearest | ObjectSnapTypes.Perpendicular
                : ObjectSnapTypes.None;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (Picking != null) Picking(prompt);
                }
                catch (Exception)
                {
                }
                try
                {
                    return j.UiDoc.Selection.PickPoint(snap, prompt);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    throw;
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    // no work plane in the view, whatever it said of one: give it its own, once
                    if (attempt > 0 || !GivePlane(j, view))
                        throw new Refusal("Revit takes no picked point in '" + view.Name + "': set a work plane in it (Set Work Plane), then try again.");
                }
            }
        }

        /// <summary>The plane a view lies in as its work plane, kept by Revit before anything is picked on it.</summary>
        private static bool GivePlane(Job j, View view)
        {
            Exception ex = Step(j, "work plane", () =>
            {
                ProwFit.Frame f = FrameOf(view);
                Plane plane = Plane.CreateByNormalAndOrigin(ProwRevit.Xyz(f.N), ProwRevit.Xyz(f.O));
                view.SketchPlane = SketchPlane.Create(j.Doc, plane);
            });
            return ex == null;
        }

        /// <summary>A picked point dropped onto the plane of the view it was picked in, along the way the view looks.</summary>
        private static ProwFit.V3 OnPlane(XYZ picked, ProwFit.Frame frame)
        {
            ProwFit.V3 p = ProwRevit.V3(picked), n = frame.N;
            return p - n * (p - frame.O).Dot(n);
        }

        // ------------------------------------------------------------------ on the sheet

        /// <summary>
        /// Put a view of the model on its sheet where AK drew it; what
        /// happened, in words, or null where it is there already. A view on
        /// another sheet is left there, and so is a pinned one. Turned by a
        /// quarter where AK's drawing lies that way in it; any other turn is
        /// left to whoever draws. Needs an open transaction.
        /// </summary>
        private static string PutOnSheet(Job j, Prow.SheetDef sd, Prow.ViewDef vd, View view, ProwFit.Record rec)
        {
            Document doc = j.Doc;
            string name = "'" + view.Name + "'";
            ViewSheet sheet = j.M.SheetOf(sd.Id);
            if (sheet == null)
                return name + " is on no sheet: sheet " + sd.Id + " is not in the model yet. Create Sheets makes it; 'Place on the sheet' then puts the view on.";
            Viewport vp = ProwRevit.ViewportOf(doc, view);
            if (vp != null && !vp.SheetId.Equals(sheet.Id))
            {
                var other = doc.GetElement(vp.SheetId) as ViewSheet;
                return name + " is on " + (other != null ? "sheet " + other.SheetNumber : "another sheet") + ", not on " + sheet.SheetNumber +
                       ": it was left there.";
            }
            bool isNew = vp == null;
            P page = ProwRevit.PageOrigin(doc, sheet);
            if (isNew)
            {
                doc.Regenerate();
                if (!Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id))
                    return "Revit will not put " + name + " on sheet " + sheet.SheetNumber + ": put it there by hand, then 'Place on the sheet' moves it.";
                P c = Prow.ToSheet(vd.Rect.Centre, page);
                vp = Viewport.Create(doc, sheet.Id, view.Id, new XYZ(c.X, c.Y, 0));
            }
            else
            {
                bool pinned = false;
                try { pinned = vp.Pinned; } catch (Exception) { }
                if (pinned) return name + " is pinned on sheet " + sheet.SheetNumber + ": it was not moved.";
            }

            string turned = Turn(doc, view, vp, rec);
            double moved = 0;
            try
            {
                doc.Regenerate();
                // a view that is not the size it has on the PDF stays about the middle of its place there
                P anchor = vd.Rescaled ? vd.Rect.Centre : rec.P0;
                XYZ at = ProwRevit.ProjectionOf(doc, view, vp).ToSheet(ProwRevit.Xyz(rec.At(anchor)));
                P want = Prow.ToSheet(anchor, page);
                var move = new XYZ(want.X - at.X, want.Y - at.Y, 0);
                moved = move.GetLength() * Prow.MmPerFoot;
                if (!move.IsZeroLength()) ElementTransformUtils.MoveElement(doc, vp.Id, move);
            }
            catch (Exception ex)
            {
                return name + (isNew ? " is on sheet " + sheet.SheetNumber + ", centred where AK drew it: " : " was not moved on sheet " + sheet.SheetNumber + ": ") +
                       "Revit would not say where it lies on the sheet" + Says(ex) + "." + (turned ?? "");
            }
            string nearly = ProwRevit.SheetProjection.Exact ? "" : " (as near as Revit 2022 tells: check it against the PDF)";
            if (isNew) return name + " put on sheet " + sheet.SheetNumber + " where AK drew it" + nearly + "." + (turned ?? "");
            if (moved > 0.5) return name + " moved " + Math.Round(moved).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) +
                                    " mm on sheet " + sheet.SheetNumber + ", to where AK drew it" + nearly + "." + (turned ?? "");
            return turned == null ? null : name + " is where AK drew it on sheet " + sheet.SheetNumber + "." + turned;
        }

        /// <summary>
        /// Turn a viewport so that AK's drawing lies on the sheet as on the
        /// PDF, where a quarter turn does it; words for the report where
        /// something is worth saying (they begin with a space), else null.
        /// </summary>
        private static string Turn(Document doc, View view, Viewport vp, ProwFit.Record rec)
        {
            double inView;
            try
            {
                inView = rec.Turn(ProwRevit.V3(view.RightDirection), ProwRevit.V3(view.UpDirection)) * 180.0 / Math.PI;
            }
            catch (Exception)
            {
                return null;
            }
            // AK's drawing lies turned anticlockwise by this much in the view: the viewport has to turn it back
            ViewportRotation want;
            if (Math.Abs(inView) <= 1.0) want = ViewportRotation.None;
            else if (Math.Abs(inView - 90) <= 1.0) want = ViewportRotation.Clockwise;
            else if (Math.Abs(inView + 90) <= 1.0) want = ViewportRotation.Counterclockwise;
            else
            {
                double now = inView;
                try { now = TurnOnSheet(doc, view, rec, vp); } catch (Exception) { }
                if (Math.Abs(Wrap180(now)) <= 1.0) return null;       // somebody turned it already
                return " AK's drawing lies turned " + Math.Round(Math.Abs(inView)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) +
                       "° in this view, which no viewport can turn back: on the sheet it reads turned. Rotate the view itself to match " +
                       "(select its crop region, Rotate), then 'Place on the sheet' again.";
            }
            if (!ProwRevit.SheetProjection.Exact)
            {
                // Revit 2022 does not say how a turned viewport lies on its sheet: nothing is turned there
                return want == ViewportRotation.None ? null
                     : " AK's drawing lies a quarter turn round in this view: turn its viewport on the sheet (Rotation on Sheet), then 'Place on the sheet' again.";
            }
            try
            {
                if (vp.Rotation != want) vp.Rotation = want;
                if (want == ViewportRotation.None) return null;
                doc.Regenerate();
                if (Math.Abs(Wrap180(TurnOnSheet(doc, view, rec, vp))) > 90)
                {
                    // the other quarter turn was the right one
                    vp.Rotation = want == ViewportRotation.Clockwise ? ViewportRotation.Counterclockwise : ViewportRotation.Clockwise;
                    doc.Regenerate();
                }
                return Math.Abs(Wrap180(TurnOnSheet(doc, view, rec, vp))) <= 1.0
                    ? " Its viewport is turned a quarter, so that it reads as AK drew it."
                    : " Its viewport would not turn to how AK drew it: check Rotation on Sheet.";
            }
            catch (Exception)
            {
                return want == ViewportRotation.None ? null
                     : " AK's drawing lies a quarter turn round in this view, and Revit would not turn its viewport: set Rotation on Sheet by hand.";
            }
        }

        private static double Wrap180(double deg)
        {
            while (deg > 180) deg -= 360;
            while (deg <= -180) deg += 360;
            return deg;
        }

        /// <summary>
        /// The drafting view that was drawn for a view comes off the sheet
        /// once the view of the model is on it - the sheet never shows a
        /// hole, and never the same view twice. The drafting view itself is
        /// kept. Words for the report, or null. Needs an open transaction.
        /// </summary>
        private static string DraftingOff(Job j, Prow.SheetDef sd, Prow.ViewDef vd, View modelView)
        {
            Document doc = j.Doc;
            ViewDrafting dv;
            if (!j.M.Drafting.TryGetValue(vd.PartOf ?? vd.Id, out dv) || dv == null) return null;
            ViewSheet sheet = j.M.SheetOf(sd.Id);
            if (sheet == null) return null;
            Viewport mine = ProwRevit.ViewportOf(doc, modelView), old = ProwRevit.ViewportOf(doc, dv);
            if (mine == null || !mine.SheetId.Equals(sheet.Id) || old == null || !old.SheetId.Equals(sheet.Id)) return null;
            string name = "'" + dv.Name + "'";
            bool pinned = false;
            try { pinned = old.Pinned; } catch (Exception) { }
            if (pinned) return "Drafting view " + name + " is pinned on sheet " + sheet.SheetNumber + ": it was left there. Take it off by hand.";
            try
            {
                sheet.DeleteViewport(old);
            }
            catch (Exception)
            {
                doc.Delete(old.Id);
            }
            return "Drafting view " + name + " came off sheet " + sheet.SheetNumber + "; the view itself is kept.";
        }

        // ------------------------------------------------------------------ lining up

        /// <summary>A view lined up through its viewport: it is on the sheet as the PDF shows it.</summary>
        private static ProwFit.Record ByPlaced(Job j, Prow.SheetDef sd, Prow.ViewDef vd, View view, ProwFit.Frame frame, out string whyNot)
        {
            whyNot = null;
            ViewSheet sheet = j.M.SheetOf(sd.Id);
            Viewport vp = j.M.PortOf(view);
            if (sheet == null)
            {
                whyNot = "sheet " + sd.Id + " is not in the model";
                return null;
            }
            if (vp == null || !vp.SheetId.Equals(sheet.Id))
            {
                whyNot = "'" + view.Name + "' is not on sheet " + sheet.SheetNumber;
                return null;
            }
            try
            {
                ProwRevit.SheetProjection proj = ProwRevit.ProjectionOf(j.Doc, view, vp);
                P page = vd.Rect.Centre, s = Prow.ToSheet(page, ProwRevit.PageOrigin(j.Doc, sheet));
                XYZ at = proj.ToModel(new XYZ(s.X, s.Y, 0)), right = proj.ToModel(new XYZ(s.X + 1, s.Y, 0)), up = proj.ToModel(new XYZ(s.X, s.Y + 1, 0));
                ProwFit.Record rec = ProwFit.ByPlaced(vd.Id, page, OnPlane(at, frame), OnPlane(right, frame), OnPlane(up, frame),
                                                      vd.Rescaled ? vd.DrawScale : 0);
                if (rec == null) whyNot = "Revit does not say how '" + view.Name + "' lies on the sheet";
                return rec;
            }
            catch (Exception)
            {
                whyNot = "Revit does not say how '" + view.Name + "' lies on the sheet";
                return null;
            }
        }

        private static string AKind(string kind)
        {
            switch (kind)
            {
                case "plan": return "a plan";
                case "section": return "a section";
                case "elevation": return "an elevation";
                case "drafting": return "a drafting view";
                case "sheet": return "a sheet";
                default: return "not a view markups go in";
            }
        }

        private static void LineUp(Job j)
        {
            ProwJob q = j.Ask;
            Model m = j.M;
            Document doc = j.Doc;
            Prow.SheetDef sd;
            Prow.ViewDef vd = Named(j, q.View, out sd);
            string title = Title(vd);
            bool plan = vd.Kind == "plan";
            if (!vd.OfModel) throw new Refusal(title + " is no view of the model: it is drawn in a drafting view.");
            if (vd.PartOf == null && vd.Parts.Count > 0)
                throw new Refusal(title + " is shown in " + N(vd.Parts.Count) + " parts: line each part up with a plan of its own.");

            Home was = m.HomeOf(vd.Id);
            if (was != null && was.Rec == null) was = null;         // a drafting view: the view of the model takes over from it
            View view = null;
            if (q.Again)
            {
                if (was == null) throw new Refusal(title + " is not lined up with a view of the model yet.");
                view = was.View;
            }
            else if (!string.IsNullOrEmpty(q.Target))
            {
                try { view = doc.GetElement(q.Target) as View; } catch (Exception) { }
                if (view == null) throw new Refusal("That view is no longer in the model.");
            }
            else
            {
                try { view = j.UiDoc.ActiveView; } catch (Exception) { }
                if (view == null) throw new Refusal("Open " + (plan ? "the plan" : "the section or elevation") + " in Revit first.");
            }
            string kind = KindOf(view);
            if (!ProwStatus.Fits(vd.Kind, kind))
                throw new Refusal("'" + view.Name + "' is " + AKind(kind) + ": " + title + " needs " + (plan ? "a plan" : "a section or an elevation") + ".");
            string taken;
            if (m.HomeOfView.TryGetValue(RevitUtil.IdValue(view.Id), out taken) && taken != vd.Id)
            {
                KeyValuePair<Prow.SheetDef, Prow.ViewDef> other;
                throw new Refusal("'" + view.Name + "' is the Revit view of " + (m.Defs.TryGetValue(taken, out other) ? Title(other.Value) + " (" + other.Key.Id + ")" : taken) +
                                  " already: a view can be lined up with one of AK's views only.");
            }
            ProwFit.Record old = was != null && was.View.Id.Equals(view.Id) ? was.Rec : null;

            string how = string.IsNullOrEmpty(q.How) ? "auto" : q.How;
            ProwFit.Frame frame = FrameOf(view);
            ProwFit.Record rec = null;
            var says = new List<string>();
            if (how == "clicks")
            {
                int need = plan ? 2 : 1;
                if (q.Points == null || q.Points.Count < need)
                    throw new Refusal(plan ? "Click two points on AK's drawing in the window first." : "Click a point on AK's drawing in the window first.");
                MustBeFront(j, view);
                Begin(j, "line up");
                if (plan)
                {
                    XYZ a = Pick(j, view, "Pick the FIRST point you clicked on AK's drawing of " + title + " (Esc to cancel)");
                    XYZ b = Pick(j, view, "Pick the SECOND point you clicked on AK's drawing of " + title + " (Esc to cancel)");
                    ProwFit.PlanFit fit = ProwFit.ByClicks(q.Points[0], q.Points[1], ProwRevit.V3(a), ProwRevit.V3(b), frame, vd.DrawScale);
                    if (!fit.Ok) throw new Refusal(fit.Why);
                    rec = fit.ToRecord(frame, vd.Id);
                    if (fit.Remark != null) says.Add(fit.Remark);
                }
                else
                {
                    XYZ a = Pick(j, view, "Pick the point you clicked on AK's drawing of " + title + " (Esc to cancel)");
                    rec = ProwFit.ByClick(vd.Id, q.Points[0], OnPlane(a, frame), frame, vd.DrawScale);
                }
            }
            else if (how == "auto" || how == "grids" || how == "placed")
            {
                string noGrids = null, notPlaced = null;
                if (how != "placed")
                {
                    if (plan)
                    {
                        ProwFit.PlanFit fit = ProwFit.ByGrids(vd.Grids, m.Grids, frame, vd.DrawScale, CropIn(view, frame), vd.Rect);
                        if (fit.Ok)
                        {
                            rec = fit.ToRecord(frame, vd.Id);
                            if (fit.Remark != null) says.Add(fit.Remark);
                        }
                        else noGrids = fit.Why;
                    }
                    else if (how == "grids") noGrids = "Only a plan can be lined up by its grids.";
                }
                if (rec == null && how != "grids")
                {
                    rec = ByPlaced(j, sd, vd, view, frame, out notPlaced);
                    if (rec != null)
                        says.Add((vd.Rescaled
                                     ? "It was lined up by where it is on the sheet: the middle of AK's drawing is taken to lie on the middle of its " +
                                       "place on the PDF, and the markups are drawn true to the model, not at the size AK sketched them. " +
                                       "If they do not lie on the model, line it up by clicking instead."
                                     : "It was lined up by where it is on the sheet: the markups land where they are on the PDF. " +
                                       "If the view is not where AK drew it, line it up by clicking instead.") +
                                 (ProwRevit.SheetProjection.Exact ? "" : " Revit 2022 tells its place only roughly: check it against the PDF."));
                }
                if (rec == null)
                {
                    var r = new Refusal("'" + view.Name + "' could not be lined up by itself: line it up by clicking.");
                    if (noGrids != null) r.Lines.Add(noGrids);
                    if (notPlaced != null) r.Lines.Add("By its place on the sheet: " + notPlaced + ".");
                    throw r;
                }
                Begin(j, "line up");
            }
            else
            {
                throw new Refusal("That is not a way to line a view up.");
            }
            if (old != null)
            {
                rec.Made = old.Made;
                rec.Flipped = old.Flipped;
                rec.Cut = old.Cut;
                rec.CutOn = old.CutOn;
            }

            HashSet<string> mine = Belonging(sd, vd);
            int gone = 0, left = 0;
            string before = null;
            Must(j, "line up", "Revit would not keep how '" + view.Name + "' is lined up", () =>
            {
                // one view of AK's, one view of the model: every other view that carried the record lets go of it, and
                // the one that was its home until now is emptied of what was drawn in it (a copy somebody made keeps its own)
                foreach (KeyValuePair<View, ProwFit.Record> kv in ProwStore.Records(doc))
                {
                    if (kv.Value.View != vd.Id || kv.Key.Id.Equals(view.Id)) continue;
                    if (was != null && kv.Key.Id.Equals(was.View.Id))
                    {
                        left = ProwRevit.DeleteDrawn(doc, kv.Key, mine);
                        before = kv.Key.Name;
                    }
                    ProwStore.ClearRecord(kv.Key);
                }
                gone = ProwRevit.DeleteDrawn(doc, view, mine);
                ProwStore.SetRecord(view, rec);
            });

            string put = null, off = null;
            Exception ex = Step(j, "on its sheet", () => put = PutOnSheet(j, sd, vd, view, rec));
            if (ex != null) put = "'" + view.Name + "' was not put in place on its sheet" + Says(ex) + ".";
            ex = Step(j, "drafting view", () => off = DraftingOff(j, sd, vd, view));
            if (ex != null) off = null;

            j.Reread();
            var w = new Work();
            DrawSpot(j, SpotOf(j.M, sd, vd.Id), false, w);
            KeepFailed(j, w);

            j.Say("AK's " + title + " is '" + view.Name + "' now, lined up by " + rec.By + ".");
            foreach (string s in says) j.Say(s);
            j.Say(put);
            j.Say(off);
            Home now = j.M.HomeOf(vd.Id);
            if (now != null && !string.IsNullOrEmpty(now.Fact.Note)) j.Say(now.Fact.Note + ".");
            if (gone > 0) j.Say(Count(gone, "element") + " drawn there before " + (gone == 1 ? "was" : "were") + " taken away and drawn afresh.");
            if (before != null)
                j.Say("'" + before + "' was its Revit view until now" + (left > 0 ? ": what was drawn in it (" + Count(left, "element") + ") was taken away" : "") +
                      ". The view itself stays, where it is.");
            ReportWork(j, w);
            OnTheSheet(j, sd, vd);
            j.Res.Message = "Lined up '" + view.Name + "' by " + rec.By + ": " + Count(w.Markups, "markup") + " drawn" +
                            (w.Failed.Count > 0 ? ", " + N(w.Failed.Count) + " Revit would not draw" : "") + ".";
        }

        /// <summary>
        /// A view drawn part by part: what lies in none of its parts - its
        /// title - goes on the sheet itself. Said where that is still to do.
        /// </summary>
        private static void OnTheSheet(Job j, Prow.SheetDef sd, Prow.ViewDef vd)
        {
            if (vd.PartOf == null) return;
            var counted = new Counted(sd, j.M.Scan);
            int n = sd.Elements.Count(e => e.ViewId == vd.PartOf && counted.KeyOf(e) == sd.Id && counted.Wanted(e) &&
                                           !j.M.Scan.DrawnIn(sd.Id).Contains(e.Id) && !j.M.Scan.Already.Contains(e.Id));
            if (n > 0)
                j.Say(Count(n, "markup") + " of the view that " + (n == 1 ? "lies" : "lie") + " in none of its parts " + (n == 1 ? "goes" : "go") +
                      " on the sheet itself: 'Draw' on the sheet's own row draws " + (n == 1 ? "it" : "them") + ".");
        }

        private static void Forget(Job j)
        {
            Model m = j.M;
            Prow.SheetDef sd;
            Prow.ViewDef vd = Named(j, j.Ask.View, out sd);
            string title = Title(vd);
            Home h = m.HomeOf(vd.Id);
            if (h == null) throw new Refusal(title + " has no Revit view to forget.");
            if (h.Rec == null)
                throw new Refusal("'" + h.Fact.Name + "' is its drafting view, found by its name: there is nothing to forget. " +
                                  "'Take away what was drawn' empties it.");
            HashSet<string> mine = Belonging(sd, vd);
            mine.UnionWith(MineIn(m, SpotOf(m, sd, vd.Id)));
            Begin(j, "forget");
            int gone = 0;
            Must(j, "forget", "Revit would not let go of '" + h.Fact.Name + "'", () =>
            {
                gone = ProwRevit.DeleteDrawn(j.Doc, h.View, mine);
                foreach (KeyValuePair<View, ProwFit.Record> kv in ProwStore.Records(j.Doc))
                    if (kv.Value.View == vd.Id) ProwStore.ClearRecord(kv.Key);
            });
            j.Res.Message = "'" + h.Fact.Name + "' is no longer the Revit view of " + title + (gone > 0 ? ": " + Count(gone, "element") + " drawn in it " +
                            (gone == 1 ? "was" : "were") + " taken away" : "") + ". The view itself stays.";
        }

        private static void Place(Job j)
        {
            Model m = j.M;
            Prow.SheetDef sd;
            Prow.ViewDef vd = Named(j, j.Ask.View, out sd);
            string title = Title(vd);
            Home h = m.HomeOf(vd.Id);
            if (h == null) throw new Refusal(title + " has no Revit view yet.");
            if (h.Rec != null && !h.Rec.HeightSet)
                throw new Refusal("'" + h.Fact.Name + "' needs its height first: it goes on the sheet with that click.");
            ViewSheet sheet = m.SheetOf(sd.Id);
            if (sheet == null) throw new Refusal("Sheet " + sd.Id + " is not in the model yet: Create Sheets makes it.");
            if (h.Rec != null && h.Port != null && h.Port.SheetId.Equals(sheet.Id))
            {
                bool pinned = false;
                try { pinned = h.Port.Pinned; } catch (Exception) { }
                if (pinned)
                    throw new Refusal("'" + h.Fact.Name + "' is pinned on sheet " + sheet.SheetNumber + ", so it was not moved. Unpin it, then place it again.");
            }
            Begin(j, "place");
            string said = null, off = null;
            Must(j, "place", "Revit would not place '" + h.Fact.Name + "'", () =>
            {
                if (h.Rec != null)
                {
                    said = PutOnSheet(j, sd, vd, h.View, h.Rec) ?? "'" + h.Fact.Name + "' is where AK drew it on sheet " + sheet.SheetNumber + " already.";
                    Viewport on = ProwRevit.ViewportOf(j.Doc, h.View);
                    if (on == null || !on.SheetId.Equals(sheet.Id)) throw new Refusal(said);
                    return;
                }
                string placed = ProwRevit.PlaceView(j.Doc, sheet, h.View, vd);
                if (!placed.StartsWith("placed", StringComparison.Ordinal))
                    throw new Refusal("'" + h.Fact.Name + "' was not placed: " +
                                      (placed.StartsWith("not placed: ", StringComparison.Ordinal) ? placed.Substring(12) : placed).TrimEnd('.') + ".");
                said = "'" + h.Fact.Name + "' " + placed + ".";
            });
            if (h.Rec != null)
            {
                Exception ex = Step(j, "drafting view", () => off = DraftingOff(j, sd, vd, h.View));
                if (ex != null) off = null;
            }
            j.Res.Message = said;
            j.Say(off);
        }
    }
}
