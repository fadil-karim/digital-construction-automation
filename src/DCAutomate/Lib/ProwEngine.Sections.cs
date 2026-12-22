using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    // PRoW Bridge - sections built from AK's marks and from picked cuts.
    //
    // A section is built where its mark is, looking the way its arrows point
    // (or the other way, where the grids on AK's drawing of it say so), at
    // AK's scale and under the name its drafting view would have. Where it
    // sits up and down nobody knows until one point of AK's drawing is
    // clicked and picked in the section: until then it is tall, on no sheet,
    // and nothing is drawn in it. With its height it is cropped to AK's
    // view, put on the sheet where AK drew it, and its markups are drawn.
    //
    // Nothing here was ever run in Revit by whoever wrote it: what Revit
    // makes of the box is read back from the view, and what does not look
    // the way that was asked for is taken away again rather than kept.
    public static partial class ProwEngine
    {
        private const double FT = Prow.MmPerFoot;
        /// <summary>How wide a section from an upright cut is made: half of it either side of the view the cut was drawn in (feet).</summary>
        private const double SPAN = 20000.0 / FT;

        private static void BuildSection(Job j)
        {
            ProwJob q = j.Ask;
            Model m = j.M;
            Prow.SheetDef sd;
            Prow.ViewDef vd = Named(j, q.View, out sd);
            string title = Title(vd);
            if (vd.PartOf != null || vd.Kind == "plan" || !vd.OfModel) throw new Refusal(title + " is no section or elevation.");

            Home h = m.HomeOf(vd.Id);
            Home old = null;
            if (h != null && h.Rec != null)
            {
                if (!h.Rec.Made)
                    throw new Refusal("'" + h.Fact.Name + "' is the Revit view of " + title + ", and a view of your own: 'Forget this view' first, then build the section.");
                if (!q.Again)
                    throw new Refusal("The section is built already: '" + h.Fact.Name + "'. 'Build the section anew' replaces it.");
                old = h;
            }
            Prow.ViewDef markedOn;
            Prow.CutDef cut = ProwStatus.ReadyCut(sd, vd, m.Scan, out markedOn);
            if (cut == null)
            {
                List<KeyValuePair<Prow.ViewDef, Prow.CutDef>> marks = sd.CutsTo(vd.Id);
                throw new Refusal(marks.Count > 0
                    ? "Line up " + Title(marks[0].Key) + " first: its " + marks[0].Value.Letter + "-" + marks[0].Value.Letter + " mark says where this is cut."
                    : "AK drew no section mark for " + title + ": 'Pick the cut…' builds it from a cut you pick.");
            }
            Home host = m.HomeOf(markedOn.Id);
            ProwFit.SectionFrame f = ProwFit.FromCut(host.Rec, cut, markedOn.Kind == "plan" ? "plan" : "section", SPAN);
            if (!f.Ok) throw new Refusal("AK's " + cut.Letter + "-" + cut.Letter + " mark on " + Title(markedOn) + " cannot be built: " + f.Why);
            ProwFit.Record rec = ProwFit.Settle(f, vd, m.Grids);
            rec.By = "AK's " + cut.Letter + "-" + cut.Letter + " mark on " + Title(markedOn);
            rec.Cut = cut.Letter;
            rec.CutOn = markedOn.Id;

            if (old != null) LetGo(j, old.View, host.View);
            Begin(j, "section");
            var says = new List<string>();
            View view = MakeSection(j, vd, f, rec, old != null ? old.View : null, says);
            Built(j, sd, vd, view, rec, f, old != null ? old.Rec : null, says, "from " + rec.By);
        }

        private static void PickCut(Job j)
        {
            Model m = j.M;
            Prow.SheetDef sd;
            Prow.ViewDef vd = Named(j, j.Ask.View, out sd);
            string title = Title(vd);
            if (vd.PartOf != null || vd.Kind == "plan" || !vd.OfModel) throw new Refusal(title + " is no section or elevation.");
            Home h = m.HomeOf(vd.Id);
            if (h != null && h.Rec != null)
                throw new Refusal("'" + h.Fact.Name + "' is the Revit view of " + title + " already: 'Forget this view' first, then pick its cut.");
            View av = null;
            try { av = j.UiDoc.ActiveView; } catch (Exception) { }
            string kind = KindOf(av);
            if (kind != "plan" && kind != "section" && kind != "elevation")
                throw new Refusal("Open the plan (or a section) you want to pick the cut in, in Revit, then press the button again.");
            bool onPlan = kind == "plan";
            ProwFit.Frame frame = FrameOf(av);

            Begin(j, "section");
            ProwFit.V3 a = OnPlane(Pick(j, av, "Pick ONE END of the cut for " + title + (onPlan ? "" : " - an upright line") + " (Esc to cancel)"), frame);
            ProwFit.V3 b = OnPlane(Pick(j, av, "Pick the OTHER END of the cut for " + title + " (Esc to cancel)"), frame);
            ProwFit.V3 side = OnPlane(Pick(j, av, "Click on the SIDE the section looks at (Esc to cancel)", false), frame);
            ProwFit.SectionFrame f = ProwFit.FromEnds(a, b, side - (a + b) * 0.5, onPlan, SPAN);
            if (!f.Ok) throw new Refusal(f.Why);
            ProwFit.Record rec = ProwFit.Settle(f, vd, m.Grids);
            rec.By = "the cut you picked in '" + av.Name + "'";
            if (f.Flipped)
            {
                // there is no mark to look against: it looks the way AK's drawing of it does, and that is all there is to say
                f.Remark = (f.Remark ?? "").Replace("the arrows of AK's mark", "the side you clicked");
                rec.Flipped = false;
            }
            var says = new List<string>();
            View view = MakeSection(j, vd, f, rec, null, says);
            Built(j, sd, vd, view, rec, f, null, says, "at the cut you picked");
        }

        private static void SetHeight(Job j)
        {
            ProwJob q = j.Ask;
            Model m = j.M;
            Prow.SheetDef sd;
            Prow.ViewDef vd = Named(j, q.View, out sd);
            string title = Title(vd);
            Home h = m.HomeOf(vd.Id);
            if (h == null || h.Rec == null) throw new Refusal(title + " has no section in the model yet: build it or line one up first.");
            if (h.Fact.Kind == "plan") throw new Refusal("A plan has no height to set: 'Line it up again by clicking…' moves it.");
            if (q.Points == null || q.Points.Count < 1) throw new Refusal("Click a point on AK's drawing in the window first.");
            View view = h.View;
            MustBeFront(j, view);
            ProwFit.Frame frame = FrameOf(view);
            Begin(j, "height");
            XYZ picked = Pick(j, view, "Pick the point you clicked on AK's drawing of " + title + " (Esc to cancel)");
            ProwFit.Record rec = ProwFit.WithHeight(h.Rec, q.Points[0], OnPlane(picked, frame));
            bool first = !h.Rec.HeightSet;
            var says = new List<string>();
            var w = new Work();
            Finish(j, sd, vd, view, rec, w, says);
            foreach (string s in says) j.Say(s);
            ReportWork(j, w);
            j.Res.Message = "'" + view.Name + "' has its height" + (first ? "" : " anew") + ": " + Count(w.Markups, "markup") + " drawn" +
                            (w.Failed.Count > 0 ? ", " + N(w.Failed.Count) + " Revit would not draw" : "") + ".";
        }

        // ------------------------------------------------------------------ building

        /// <summary>
        /// A section this panel built is about to be deleted: Revit does not
        /// delete the view in front, so another one is brought there first.
        /// </summary>
        private static void LetGo(Job j, View going, View instead)
        {
            bool front = false;
            try
            {
                View now = j.UiDoc.ActiveView;
                front = now != null && now.Id.Equals(going.Id);
            }
            catch (Exception)
            {
            }
            if (front && !Front(j, instead))
                throw new Refusal("'" + going.Name + "' is the view in front: open another view in Revit, then build it anew.");
        }

        /// <summary>
        /// Build the section of a frame: the view as Revit made it, at AK's
        /// scale, named, with its record on it. <paramref name="old"/>: the
        /// section it replaces, which goes first. One step; where Revit will
        /// not build it, or builds it looking another way, the job is
        /// refused and nothing changed.
        /// </summary>
        private static View MakeSection(Job j, Prow.ViewDef vd, ProwFit.SectionFrame f, ProwFit.Record rec, View old, List<string> says)
        {
            Document doc = j.Doc;
            ViewSection made = null;
            Must(j, "section", "Revit would not build the section", () =>
            {
                ElementId type = SectionType(doc);
                if (type == null) throw new Refusal("This model has no section type to build a section with.");
                if (old != null) doc.Delete(old.Id);
                double zLo, zHi;
                Heights(doc, f, out zLo, out zHi);
                double far = Math.Min(Math.Max(f.Width / 2, 1000.0 / FT), 6000.0 / FT);
                // as Revit documents the box; turned round where the view comes out looking the other way
                for (int turn = 0; turn < 2 && made == null; turn++)
                {
                    ProwFit.BoxSpec spec = ProwFit.BoxOf(f, zLo, zHi, far, rec, vd.Rect, turn == 1);
                    ViewSection v = ViewSection.CreateSection(doc, type, BoxOf(spec));
                    doc.Regenerate();
                    int facing = ProwFit.Facing(f, ProwRevit.V3(v.ViewDirection), ProwRevit.V3(v.RightDirection));
                    if (facing == 1)
                    {
                        made = v;
                        break;
                    }
                    doc.Delete(v.Id);
                    if (facing == 0) break;
                }
                if (made == null)
                    throw new Refusal("Revit built the section looking another way than was asked for, so it was taken away again. " +
                                      "Draw the section in Revit yourself and line it up with AK's drawing by clicking.");

                try { made.Scale = vd.RevitScale; } catch (Exception) { }
                int scale = 0;
                try { scale = made.Scale; } catch (Exception) { }
                if (scale > 0 && scale != vd.RevitScale)
                    says.Add("Revit keeps the section at 1:" + N(scale) + " (a view template?): AK drew it at 1:" + N(vd.RevitScale) + ".");
                NameIt(j, made, vd, says);
                ProwStore.SetRecord(made, rec);

                // where it cuts, as Revit tells it back in two ways: a line in the report only where both disagree with the mark
                try
                {
                    double tol = 5.0 / FT;
                    double byOrigin = Math.Abs((ProwRevit.V3(made.Origin) - f.Origin).Dot(f.Look));
                    BoundingBoxXYZ cb = made.CropBox;
                    double byCrop = Math.Abs((ProwRevit.V3(cb.Transform.OfPoint(new XYZ(0, 0, cb.Max.Z))) - f.Origin).Dot(f.Look));
                    if (byOrigin > tol && byCrop > tol)
                        says.Add("Check in the plan that the section line lies on the cut: Revit reports it " + Mm(Math.Min(byOrigin, byCrop)) + " mm from it.");
                }
                catch (Exception)
                {
                }
            });
            return made;
        }

        /// <summary>After a section was built: with the height of the one it replaces it is finished at once; else it waits for its height.</summary>
        private static void Built(Job j, Prow.SheetDef sd, Prow.ViewDef vd, View view, ProwFit.Record rec, ProwFit.SectionFrame f,
                                  ProwFit.Record before, List<string> says, string from)
        {
            if (f.Remark != null) says.Add(f.Remark);
            if (rec.AlongSet && rec.ResidualMm / Math.Max(1.0, rec.Scale) > 0.5)
                says.Add("The grids on AK's drawing of it are " + Math.Round(rec.ResidualMm).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) +
                         " mm from where the model has them along the cut.");
            if (before != null && before.HeightSet)
            {
                // the click of before still says where the drawing sits: one point of it, and the model point it is
                ProwFit.Record high = ProwFit.WithHeight(rec, before.P0, before.M0);
                var w = new Work();
                Finish(j, sd, vd, view, high, w, says);
                foreach (string s in says) j.Say(s);
                ReportWork(j, w);
                j.Res.Message = "Built section '" + view.Name + "' anew " + from + ", at the height it had: " + Count(w.Markups, "markup") + " drawn" +
                                (w.Failed.Count > 0 ? ", " + N(w.Failed.Count) + " Revit would not draw" : "") + ".";
                return;
            }
            foreach (string s in says) j.Say(s);
            j.Say("It is " + Mm(f.Width) + " mm wide and sees " + Mm(Math.Min(Math.Max(f.Width / 2, 1000.0 / FT), 6000.0 / FT)) +
                  " mm behind the cut; it stays tall and off its sheet until it has its height.");
            j.Res.Message = "Built section '" + view.Name + "' " + from + ". Next: 'Set height…' - one click on AK's drawing, the same point in Revit.";
        }

        /// <summary>
        /// A section or an elevation once its height is known: its record is
        /// kept, a section this panel built is cropped to AK's view, it is
        /// put on its sheet where AK drew it (a view of somebody's own is
        /// moved only, and not a pinned one), the drafting view drawn for it
        /// comes off the sheet, and its markups are drawn afresh.
        /// </summary>
        private static void Finish(Job j, Prow.SheetDef sd, Prow.ViewDef vd, View view, ProwFit.Record rec, Work w, List<string> says)
        {
            Document doc = j.Doc;
            HashSet<string> mine = Belonging(sd, vd);
            int gone = 0;
            Must(j, "height", "Revit would not keep the height of '" + view.Name + "'", () =>
            {
                gone = ProwRevit.DeleteDrawn(doc, view, mine);
                ProwStore.SetRecord(view, rec);
            });
            if (rec.Made)
            {
                string why = null;
                Exception ex = Step(j, "crop", () => why = CropTo(view, rec, vd));
                if (ex != null) why = "Revit would not have it" + Says(ex);
                if (why != null) says.Add("'" + view.Name + "' was not cropped to AK's view: " + why + ". Crop it by hand.");
            }
            string put = null, off = null;
            Exception e2 = Step(j, "on its sheet", () =>
            {
                put = PutOnSheet(j, sd, vd, view, rec);
                if (rec.Made) Letter(j, view, rec, says);
            });
            if (e2 != null) put = "'" + view.Name + "' was not put in place on its sheet" + Says(e2) + ".";
            e2 = Step(j, "drafting view", () => off = DraftingOff(j, sd, vd, view));
            if (e2 != null) off = null;
            if (put != null) says.Add(put);
            if (off != null) says.Add(off);
            if (gone > 0) says.Add(Count(gone, "element") + " drawn there before " + (gone == 1 ? "was" : "were") + " taken away and drawn afresh.");

            j.Reread();
            DrawSpot(j, SpotOf(j.M, sd, vd.Id), false, w);
            KeepFailed(j, w);
            Home now = j.M.HomeOf(vd.Id);
            if (now != null && !string.IsNullOrEmpty(now.Fact.Note)) says.Add(now.Fact.Note + ".");
        }

        /// <summary>
        /// Crop a view to AK's view rectangle, in the terms of the view's own
        /// crop box - read from the view, not taken to be the box it was
        /// built from. Null where it worked; else why not. Needs an open
        /// transaction.
        /// </summary>
        private static string CropTo(View view, ProwFit.Record rec, Prow.ViewDef vd)
        {
            BoundingBoxXYZ cb = view.CropBox;
            if (cb == null) return "it has no crop region";
            Transform t = cb.Transform;
            if (t.BasisX.DotProduct(view.RightDirection) < 0.999 || t.BasisY.DotProduct(view.UpDirection) < 0.999)
                return "its crop region does not lie square in the view";
            Prow.Box want = ProwFit.CropOf(rec, vd.Rect, ProwRevit.V3(t.Origin), ProwRevit.V3(t.BasisX), ProwRevit.V3(t.BasisY));
            if (want.Width < 0.01 || want.Height < 0.01) return "AK's view has no size";
            cb.Min = new XYZ(want.X0, want.Y0, cb.Min.Z);
            cb.Max = new XYZ(want.X1, want.Y1, cb.Max.Z);
            view.CropBox = cb;
            try { view.CropBoxActive = true; } catch (Exception) { }
            return null;
        }

        /// <summary>
        /// The number of a built section on its sheet is the letter of AK's
        /// mark, where no other view on the sheet has it: the model's own
        /// section mark then reads as AK's did.
        /// </summary>
        private static void Letter(Job j, View view, ProwFit.Record rec, List<string> says)
        {
            if (string.IsNullOrEmpty(rec.Cut)) return;
            try
            {
                Viewport vp = ProwRevit.ViewportOf(j.Doc, view);
                if (vp == null) return;
                Parameter p = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                if (p == null || p.IsReadOnly || string.Equals(p.AsString(), rec.Cut, StringComparison.OrdinalIgnoreCase)) return;
                foreach (Viewport other in new FilteredElementCollector(j.Doc).OfClass(typeof(Viewport)).Cast<Viewport>())
                {
                    if (!other.SheetId.Equals(vp.SheetId) || other.Id.Equals(vp.Id)) continue;
                    Parameter o = other.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                    if (o != null && string.Equals(o.AsString(), rec.Cut, StringComparison.OrdinalIgnoreCase)) return;
                }
                if (p.Set(rec.Cut)) says.Add("Its number on the sheet is " + rec.Cut + ", as on AK's mark.");
            }
            catch (Exception)
            {
            }
        }

        private static ElementId SectionType(Document doc)
        {
            try
            {
                ElementId id = doc.GetDefaultElementTypeId(ElementTypeGroup.ViewTypeSection);
                var t = id != null && !id.Equals(ElementId.InvalidElementId) ? doc.GetElement(id) as ViewFamilyType : null;
                if (t != null && t.ViewFamily == ViewFamily.Section) return id;
            }
            catch (Exception)
            {
            }
            ViewFamilyType any = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(x => x.ViewFamily == ViewFamily.Section);
            return any != null ? any.Id : null;
        }

        /// <summary>
        /// How tall a section is made before anybody said where its drawing
        /// sits: from well below the lowest level to well above the highest;
        /// from an upright cut, what the cut spans and some more.
        /// </summary>
        private static void Heights(Document doc, ProwFit.SectionFrame f, out double zLo, out double zHi)
        {
            const double metre = 1000.0 / FT;
            if (f.ZLo.HasValue && f.ZHi.HasValue)
            {
                zLo = f.ZLo.Value - 5 * metre;
                zHi = f.ZHi.Value + 5 * metre;
                return;
            }
            double lo = f.Origin.Z, hi = f.Origin.Z;
            try
            {
                foreach (Level l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
                {
                    lo = Math.Min(lo, l.ProjectElevation);
                    hi = Math.Max(hi, l.ProjectElevation);
                }
            }
            catch (Exception)
            {
            }
            zLo = lo - 15 * metre;
            zHi = hi + 15 * metre;
        }

        private static BoundingBoxXYZ BoxOf(ProwFit.BoxSpec b)
        {
            Transform t = Transform.Identity;
            t.Origin = ProwRevit.Xyz(b.Origin);
            t.BasisX = ProwRevit.Xyz(b.BasisX);
            t.BasisY = ProwRevit.Xyz(b.BasisY);
            t.BasisZ = ProwRevit.Xyz(b.BasisZ);
            return new BoundingBoxXYZ { Transform = t, Min = ProwRevit.Xyz(b.Min), Max = ProwRevit.Xyz(b.Max) };
        }

        /// <summary>
        /// The name its drafting view would have. Where Revit says the name
        /// is taken and the drafting view drawn for it is what has it, that
        /// one steps aside (" (PRoW)" after its name, under which it is
        /// still found); else the section gets a name beside it.
        /// </summary>
        private static void NameIt(Job j, View view, Prow.ViewDef vd, List<string> says)
        {
            string want = vd.Name;
            if (TryName(view, want)) return;
            ViewDrafting dv;
            bool known = j.M.Drafting.TryGetValue(vd.Id, out dv) && dv != null;
            try { known = known && dv.IsValidObject && string.Equals(dv.Name, want, StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { known = false; }
            if (known && TryName(dv, want + " (PRoW)"))
            {
                if (TryName(view, want))
                {
                    says.Add("The drafting view of that name is called '" + want + " (PRoW)' now: the section has its name.");
                    return;
                }
                TryName(dv, want);          // that was not what stood in the way: as it was
            }
            foreach (string alt in new[] { want + " (SECTION)", want + " (SECTION 2)", want + " (SECTION 3)" })
            {
                if (!TryName(view, alt)) continue;
                says.Add("Another view is called '" + want + "' already: the section is called '" + alt + "'.");
                return;
            }
            string has = "";
            try { has = view.Name; } catch (Exception) { }
            says.Add("Another view is called '" + want + "' already: the section is called '" + has + "'. Rename it as you like.");
        }

        private static bool TryName(View view, string name)
        {
            try
            {
                view.Name = name;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
