using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    // PRoW Bridge - the jobs that are neither drawing one place, nor lining
    // up, nor a section: everything that needs no click in one go, bringing
    // something to the front, the choices, the settings and the hatches.
    public static partial class ProwEngine
    {
        // ------------------------------------------------------------------ everything that needs no click

        private static void BuildMissing(Job j)
        {
            ProwJob q = j.Ask;
            Document doc = j.Doc;
            var sheets = new List<Prow.SheetDef>();
            string only = null;
            bool asDrafting = false;
            if (!string.IsNullOrEmpty(q.View))
            {
                Prow.SheetDef sd;
                Prow.ViewDef vd = Named(j, q.View, out sd);
                if (vd.PartOf != null) vd = sd.View(vd.PartOf) ?? vd;
                if (j.M.Scan.Choices.ViewsOut.Contains(vd.Id)) throw new Refusal(Title(vd) + " is left out: put it back in first.");
                sheets.Add(sd);
                only = vd.Id;
                asDrafting = q.How == "drafting";
            }
            else if (!string.IsNullOrEmpty(q.Sheet))
            {
                Prow.SheetDef sd = j.Data.Sheet(q.Sheet);
                if (sd == null) throw new Refusal("The markup set has no sheet " + q.Sheet + ".");
                if (j.M.SheetOf(sd.Id) == null) throw new Refusal("Sheet " + sd.Id + " is not in the model yet: Create Sheets makes it.");
                sheets.Add(sd);
            }
            else
            {
                sheets.AddRange(j.Data.Sheets);
            }
            Func<Prow.SheetDef, bool> inScope = sd => only != null || j.M.SheetOf(sd.Id) != null;
            Func<Prow.ViewDef, bool> wanted = vd => only == null || vd.Id == only || vd.PartOf == only;

            Begin(j, "build");
            var w = new Work();
            var says = new List<string>();
            int drafting = 0, sections = 0, placed = 0;

            // the views that can be made without a click: drafting views, and sections whose mark is on a view that is lined up
            var toDraft = new List<Prow.ViewDef>();
            var toCut = new List<KeyValuePair<Prow.SheetDef, Prow.ViewDef>>();
            foreach (Prow.SheetDef sd in sheets.Where(inScope))
            {
                var counted = new Counted(sd, j.M.Scan);
                foreach (Prow.ViewDef vd in sd.Views.Where(wanted))
                {
                    if (j.M.Scan.Choices.ViewsOut.Contains(vd.Id) || j.M.HomeOf(vd.Id) != null || ProwStatus.InParts(vd, j.M.Scan)) continue;
                    bool named = asDrafting && vd.Id == only;
                    if (!vd.OfModel || named)
                    {
                        if (named || sd.Elements.Any(e => e.ViewId == vd.Id && counted.Wanted(e))) toDraft.Add(vd);
                        continue;
                    }
                    Prow.ViewDef markedOn;
                    if (vd.Kind != "plan" && ProwStatus.ReadyCut(sd, vd, j.M.Scan, out markedOn) != null)
                        toCut.Add(new KeyValuePair<Prow.SheetDef, Prow.ViewDef>(sd, vd));
                }
            }
            if (toDraft.Count > 0)
            {
                ViewFamilyType type = ProwRevit.DraftingType(doc);
                if (type == null) says.Add("This model has no drafting view type: no drafting views were made.");
                else
                {
                    int made = 0;
                    var notMade = new List<string>();
                    Exception ex = Step(j, "drafting views", () =>
                    {
                        foreach (Prow.ViewDef vd in toDraft)
                        {
                            try
                            {
                                ProwRevit.NewDraftingView(doc, type, vd);
                                made++;
                            }
                            catch (Exception one)
                            {
                                notMade.Add(Title(vd) + " (" + vd.SheetId + ")" + Says(one));
                            }
                        }
                    });
                    if (ex == null)
                    {
                        drafting = made;
                        if (notMade.Count > 0) says.Add("Revit would not make the drafting view of " + Few(notMade) + ".");
                    }
                    else says.Add("Revit would not make the drafting views" + Says(ex) + ".");
                }
            }
            foreach (KeyValuePair<Prow.SheetDef, Prow.ViewDef> kv in toCut)
                if (SectionFromMark(j, kv.Key, kv.Value, says)) sections++;

            // every wanted markup that is not in its place yet, where the place is there
            j.Reread();
            foreach (Prow.SheetDef sd in sheets.Where(inScope))
            {
                var keys = new List<string>();
                if (only == null) keys.Add(sd.Id);
                foreach (Prow.ViewDef vd in sd.Views.Where(wanted))
                {
                    keys.Add(vd.Id);
                    keys.AddRange(vd.Parts.Select(p => p.Id));
                }
                foreach (string key in keys)
                {
                    Spot spot = SpotOf(j.M, sd, key);
                    try
                    {
                        DrawSpot(j, spot, false, w);
                    }
                    catch (Refusal)
                    {
                        throw;
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // one place that will not be drawn in does not lose the others
                        w.Broken++;
                        w.Says.Add("Nothing was drawn " + (spot.Def == null ? "on " : "in ") + spot.What + Says(ex) + ".");
                    }
                }
            }

            // every home that is on no sheet, where AK drew it
            j.Reread();
            ProwChoices ch = j.M.Scan.Choices;
            foreach (Prow.SheetDef sd in sheets)
            {
                ViewSheet sheet = j.M.SheetOf(sd.Id);
                if (sheet == null) continue;
                Counted counted = null;
                foreach (Prow.ViewDef whole in sd.Views.Where(wanted))
                    foreach (Prow.ViewDef vd in new[] { whole }.Concat(whole.Parts))
                    {
                        Home h = j.M.HomeOf(vd.Id);
                        if (h == null || h.Port != null || ch.ViewsOut.Contains(vd.Id) || ch.ViewsOut.Contains(whole.Id)) continue;
                        if (h.Rec != null && !h.Rec.HeightSet) continue;                    // it goes on with its height
                        if (h.Rec == null && ProwStatus.InParts(vd, j.M.Scan)) continue;    // drawn part by part since: its drafting view stays off
                        string said = null;
                        bool on = false, tried = true;
                        if (h.Rec == null && j.M.TagsIn(h.View).Count == 0)
                        {
                            // a drafting view nothing was drawn in by this panel, for a view with nothing to draw: empty, as likely as not
                            counted = counted ?? new Counted(sd, j.M.Scan);
                            Prow.ViewDef one = vd;
                            Counted c = counted;
                            tried = sd.Elements.Any(e => e.ViewId == one.Id && c.Wanted(e));
                        }
                        bool quiet = !tried;
                        Exception ex = Step(j, "place", () =>
                        {
                            if (h.Rec != null)
                            {
                                said = PutOnSheet(j, sd, vd, h.View, h.Rec);
                                on = ProwRevit.ViewportOf(doc, h.View) != null;
                                string off = on ? DraftingOff(j, sd, vd, h.View) : null;
                                if (off != null) says.Add(off);
                            }
                            else
                            {
                                string how = ProwRevit.PlaceView(doc, sheet, h.View, vd);
                                on = how.StartsWith("placed", StringComparison.Ordinal);
                                said = "'" + h.Fact.Name + "': " + how + ".";
                            }
                        });
                        if (ex != null)
                        {
                            if (!quiet) says.Add("'" + h.Fact.Name + "' was not placed on sheet " + sheet.SheetNumber + Says(ex) + ".");
                            continue;
                        }
                        if (on) placed++;
                        else if (quiet) continue;
                        if (said != null && (!on || h.Rec != null || said.IndexOf("centred", StringComparison.Ordinal) >= 0 ||
                                             said.IndexOf("2022", StringComparison.Ordinal) >= 0))
                            says.Add(said);
                    }
            }
            KeepFailed(j, w);

            // what was done, and what is left for a click
            var did = new List<string>();
            if (drafting > 0) did.Add(Count(drafting, "drafting view") + " made");
            if (sections > 0) did.Add(Count(sections, "section") + " built");
            if (w.Markups > 0) did.Add(Count(w.Markups, "markup") + " drawn");
            if (placed > 0) did.Add(Count(placed, "view") + " placed");
            foreach (string s in says) j.Say(s);
            ReportWork(j, w);
            int left = StillToDo(j, sheets, only);
            string rest = w.Failed.Count > 0 ? " Revit would not draw " + Count(w.Failed.Count, "markup") + "." : "";
            bool more = left > 0 || says.Count > 0 || w.Broken > 0;         // something below is worth reading
            j.Res.Message = did.Count > 0 ? Cap(string.Join(", ", did)) + "." + rest + (left > 0 ? " The rest needs you: see below." : "")
                          : more || rest.Length > 0 ? ("Nothing could be built without you." + rest).Trim() + (more ? " See below." : "")
                          : "Nothing was missing.";
        }

        /// <summary>The section of a view from its mark, in a job that goes on where it cannot be built. True where it was.</summary>
        private static bool SectionFromMark(Job j, Prow.SheetDef sd, Prow.ViewDef vd, List<string> says)
        {
            string what = Title(vd) + " (" + sd.Id + ")";
            try
            {
                Prow.ViewDef markedOn;
                Prow.CutDef cut = ProwStatus.ReadyCut(sd, vd, j.M.Scan, out markedOn);
                Home host = cut != null ? j.M.HomeOf(markedOn.Id) : null;
                if (host == null || host.Rec == null) return false;
                ProwFit.SectionFrame f = ProwFit.FromCut(host.Rec, cut, markedOn.Kind == "plan" ? "plan" : "section", SPAN);
                if (!f.Ok)
                {
                    says.Add(what + " was not built from its " + cut.Letter + "-" + cut.Letter + " mark: " + f.Why);
                    return false;
                }
                ProwFit.Record rec = ProwFit.Settle(f, vd, j.M.Grids);
                rec.By = "AK's " + cut.Letter + "-" + cut.Letter + " mark on " + Title(markedOn);
                rec.Cut = cut.Letter;
                rec.CutOn = markedOn.Id;
                var mine = new List<string>();
                View view = MakeSection(j, vd, f, rec, null, mine);
                says.Add("Built section '" + view.Name + "' from " + rec.By + ". It needs its height next: 'Set height…'.");
                if (f.Remark != null) says.Add(f.Remark);
                says.AddRange(mine);
                return true;
            }
            catch (Refusal r)
            {
                says.Add(what + " was not built: " + r.Message);
                return false;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                says.Add(what + " was not built" + Says(ex) + ".");
                return false;
            }
        }

        /// <summary>What a build left for a click, into the report: the count of things that still need somebody.</summary>
        private static int StillToDo(Job j, List<Prow.SheetDef> sheets, string only)
        {
            ProwStatus st;
            try
            {
                st = ProwStatus.Of(j.Data, j.M.Scan);
            }
            catch (Exception)
            {
                return 0;
            }
            var noSheet = new List<string>();
            var lineUp = new List<string>();
            var heights = new List<string>();
            var cuts = new List<string>();
            int waiting = 0;
            foreach (Prow.SheetDef sd in sheets)
            {
                ProwSheetStatus ss = st.Sheet(sd.Id);
                if (ss == null) continue;
                if (ss.Fact == null && only == null)
                {
                    if (ss.Total > 0) noSheet.Add(sd.Id);
                    continue;
                }
                foreach (ProwViewStatus row in ss.Rows())
                {
                    if (row.View == null)
                    {
                        if (only == null && ss.Fact != null) waiting += row.Left;
                        continue;
                    }
                    if (only != null && row.View.Id != only && row.View.PartOf != only) continue;
                    string name = Title(row.View) + " (" + sd.Id + ")";
                    if (row.Step == ProwStep.NeedsHeight) heights.Add(name);
                    else if (row.Step == ProwStep.NeedsView)
                    {
                        if (row.IsPart && !ProwStatus.InParts(sd.View(row.View.PartOf), j.M.Scan)) continue;     // counted as its view
                        if (row.View.Kind != "plan" && row.View.Parts.Count == 0 && row.Action("cut") != null && sd.CutsTo(row.View.Id).Count == 0)
                            cuts.Add(name);
                        else lineUp.Add(name);
                    }
                    else if (row.Ready) waiting += row.Left;
                }
            }
            if (noSheet.Count > 0) j.Say(Cap(Count(noSheet.Count, "sheet")) + " of the set " + (noSheet.Count == 1 ? "is" : "are") +
                                         " not in the model yet (" + Few(noSheet) + "): Create Sheets makes " + (noSheet.Count == 1 ? "it" : "them") + ".");
            if (lineUp.Count > 0) j.Say(Cap(Count(lineUp.Count, "view")) + " to line up with a view of the model: " + Few(lineUp) + ".");
            if (cuts.Count > 0) j.Say(Cap(Count(cuts.Count, "section")) + " nobody marked - pick the cut, or line a view up: " + Few(cuts) + ".");
            if (heights.Count > 0) j.Say(Cap(Count(heights.Count, "section")) + " waiting for " + (heights.Count == 1 ? "its" : "their") +
                                         " height, one click each: " + Few(heights) + ".");
            if (waiting > 0) j.Say(Cap(Count(waiting, "markup")) + " still to draw: 'Build what's missing' again, or 'Draw' on the row.");
            return noSheet.Count + lineUp.Count + cuts.Count + heights.Count + waiting;
        }

        /// <summary>"a, b, c and 4 more".</summary>
        private static string Few(List<string> names)
        {
            const int show = 6;
            if (names.Count <= show) return string.Join(", ", names);
            return string.Join(", ", names.Take(show)) + " and " + N(names.Count - show) + " more";
        }

        // ------------------------------------------------------------------ to the front

        private static void Show(Job j)
        {
            ProwJob q = j.Ask;
            Model m = j.M;
            if (!string.IsNullOrEmpty(q.Markup))
            {
                foreach (Prow.SheetDef sd in j.Data.Sheets)
                {
                    Prow.Element e = sd.Elements.FirstOrDefault(x => x.Id == q.Markup);
                    if (e == null) continue;
                    var counted = new Counted(sd, m.Scan);
                    Prow.Element note;
                    if (counted.FateOf(e, out note) == ProwPlan.Fate.Leader && note != null) e = note;       // an arrow drawn as the leader of its note
                    Spot s = SpotOf(m, sd, counted.KeyOf(e));
                    if (s.View == null)
                        throw new Refusal(q.Markup + " is not drawn yet: " + (s.Def != null ? Title(s.Def) + " has no Revit view." : "its sheet is not in the model."));
                    List<ElementId> ids = ProwRevit.DrawnFrom(j.Doc, s.View, e.Id);
                    if (ids.Count == 0)
                        throw new Refusal(s.Def == null && m.Scan.Already.Contains(e.Id)
                            ? q.Markup + " was on the sheet before this panel drew anything: there is nothing of its own to select."
                            : "Nothing is drawn from " + q.Markup + " " + (s.Def == null ? "on " : "in ") + s.What + " yet.");
                    bool now = BringUp(j, s.View);
                    try { j.UiDoc.Selection.SetElementIds(ids); } catch (Exception) { }
                    if (now)
                    {
                        try { j.UiDoc.ShowElements(ids); } catch (Exception) { }
                    }
                    j.Res.Message = "Selected what was drawn from " + q.Markup + " " + (s.Def == null ? "on " : "in ") + s.What + ".";
                    return;
                }
                throw new Refusal("The markup set has no markup " + q.Markup + ".");
            }
            if (!string.IsNullOrEmpty(q.View))
            {
                Prow.SheetDef sd;
                Prow.ViewDef vd = Named(j, q.View, out sd);
                Home h = m.HomeOf(vd.Id);
                if (h == null) throw new Refusal(Title(vd) + " has no Revit view yet.");
                j.Res.Message = "'" + h.Fact.Name + "' " + (BringUp(j, h.View) ? "is in front in Revit." : "comes to the front in Revit as soon as Revit is free.");
                return;
            }
            Prow.SheetDef sheet = string.IsNullOrEmpty(q.Sheet) ? null : j.Data.Sheet(q.Sheet);
            if (sheet == null) throw new Refusal("The markup set has no sheet " + (string.IsNullOrEmpty(q.Sheet) ? "by that name" : q.Sheet) + ".");
            ViewSheet vs = m.SheetOf(sheet.Id);
            if (vs == null) throw new Refusal("Sheet " + sheet.Id + " is not in the model yet: Create Sheets makes it.");
            j.Res.Message = "Sheet " + vs.SheetNumber + " " + (BringUp(j, vs) ? "is in front in Revit." : "comes to the front in Revit as soon as Revit is free.");
        }

        /// <summary>
        /// Bring a view to the front for looking at: now where Revit lets
        /// it (true), else as soon as the job is over (false).
        /// </summary>
        private static bool BringUp(Job j, View view)
        {
            if (Front(j, view)) return true;
            try
            {
                j.Fresh = false;
                j.UiDoc.RequestViewChange(view);
                return false;
            }
            catch (Exception ex)
            {
                throw new Refusal("Revit would not bring '" + view.Name + "' to the front" + Says(ex) + ". Open it from the Project Browser.");
            }
        }

        // ------------------------------------------------------------------ choices, settings, hatches

        private static void SaveChoices(Job j)
        {
            ProwChoices c = j.Ask.Choices ?? new ProwChoices();
            if (c.SameAs(j.M.Scan.Choices))
            {
                j.Res.Message = "The model has those choices already.";
                return;
            }
            Begin(j, "choices");
            Must(j, "choices", "Revit would not keep the choices in the model", () => ProwStore.SaveChoices(j.Doc, c));
            j.Res.Message = "Kept in the model: what is in and what is left out.";
        }

        /// <summary>The settings go to the settings file, under the keys the dialogs of before use. No project is needed for it.</summary>
        private static void SaveSettings(Job j)
        {
            ProwSettings s = j.Ask.Settings;
            if (s == null) throw new Refusal("There are no settings to keep.");
            try
            {
                JObj st = Config.LoadSettings() ?? new JObj();
                st[ProwRevit.SETTINGS_TITLES] = s.Titles;
                st[ProwRevit.SETTINGS_SKETCH] = s.Sketch;
                st[ProwRevit.SETTINGS_SNAPSHOTS] = s.Snapshots;
                st[ProwRevit.SETTINGS_OWN_HATCHES] = s.OwnHatches;
                ProwRevit.SavePicks(st, new ProwRevit.TypePicks
                {
                    Text = s.TextType ?? "", Hatch = s.HatchType ?? "", Mask = s.MaskType ?? "", Solid = s.SolidType ?? "",
                });
                Config.SaveSettings(st);
            }
            catch (Exception ex)
            {
                throw new Refusal("The settings could not be written to the settings file (" + (ex.Message ?? "").Trim().TrimEnd('.') + ").");
            }
            j.Res.Message = "Settings kept.";
        }

        private static void Hatches(Job j)
        {
            Begin(j, "hatches");
            ProwHatches hatches = null;
            ProwRevit.Kit kit = null;
            int wanted = 0, there = 0;
            Must(j, "hatches", "Revit would not make the hatches", () =>
            {
                kit = new ProwRevit.Kit(j.Doc);
                hatches = new ProwHatches(j.Doc, j.Data.Styles, kit);
                hatches.MakeAll(out wanted, out there);
            });
            var types = new List<string>(hatches.TypesMade);
            foreach (string t in kit.TypesMade) if (!types.Contains(t)) types.Add(t);
            if (hatches.PatternsMade.Count > 0) j.Say("New fill patterns: " + string.Join(", ", hatches.PatternsMade) + ".");
            if (types.Count > 0) j.Say("New filled region types: " + string.Join(", ", types) + ".");
            foreach (string n in hatches.Notes) j.Say(n);
            if (there < wanted)
                j.Say(N(wanted - there) + " of the " + N(wanted) + " region types of the markups could not be made: " +
                      (wanted - there == 1 ? "its" : "their") + " regions take the type picked for hatches.");
            j.Res.Message = hatches.PatternsMade.Count == 0 && types.Count == 0
                ? (there >= wanted ? "The model has every PRoW fill pattern and filled region type already." : "Nothing could be made: see below.")
                : "Made " + Count(hatches.PatternsMade.Count, "fill pattern") + " and " + Count(types.Count, "filled region type") + ".";
        }
    }
}
