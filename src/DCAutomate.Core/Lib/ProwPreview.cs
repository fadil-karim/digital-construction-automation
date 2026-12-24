using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - a made-up model for the window (UI/ProwBridgeWindow), so
    /// that it can be opened, looked at and tried without Revit: on the build
    /// server, which pictures it, and in the tests.
    ///
    /// The model is nothing but a ProwScan, made up for one of four stages:
    ///
    ///   "empty"   no project is open: nothing about a model can be done;
    ///   "sheets"  every sheet of the set is there and nothing else;
    ///   "midway"  the plans are lined up (S-0040's pile layout in one of its
    ///             two parts), of the sections that have a mark some are built
    ///             and drawn, some built and waiting for their height, some
    ///             not built; of the details some have their drafting view,
    ///             one of them not on its sheet; part of the markups are
    ///             drawn, three would not draw, one view and two markups are
    ///             ticked off and one sketch is ticked on; and the table of
    ///             pile loads an earlier build drew from its picture is still
    ///             in its view, beside the schedule that has its place now;
    ///   "done"    everything is built, drawn and on its sheet.
    ///
    /// A job changes that scan the way Revit would change the model - a
    /// drafting view appears, a section waits for its height, markups count as
    /// drawn - and the callback comes at once, with the scan as it is then.
    /// Nothing is checked that only Revit could check: every line-up fits,
    /// every markup that is tried draws.
    /// </summary>
    public sealed class ProwPreview : IProwHost
    {
        public const string Empty = "empty", SheetsOnly = "sheets", Midway = "midway", Done = "done";

        /// <summary>The stages, least built first.</summary>
        public static readonly string[] Stages = { Empty, SheetsOnly, Midway, Done };

        /// <summary>What the made-up model calls itself, so that nobody takes a picture of it for a real one.</summary>
        public const string ModelName = "Made-up model (preview)";

        private readonly Prow.DataSet _data;
        private ProwScan _scan = new ProwScan();
        private Action _held;
        private int _refs;

        public ProwPreview(Prow.DataSet data, string stage)
        {
            if (data == null) throw new ArgumentNullException("data");
            _data = data;
            Stage = Known(stage);
            Build(Stage);
        }

        /// <summary>A made-up model that starts as the scan given (which is copied), whatever stage that is.</summary>
        public ProwPreview(Prow.DataSet data, ProwScan model)
        {
            if (data == null) throw new ArgumentNullException("data");
            _data = data;
            Stage = "";
            _scan = Copy(model) ?? new ProwScan();
            _refs = 100000;
        }

        /// <summary>The stage it was made for (an unknown name counts as "midway"); "" where it was given its model.</summary>
        public string Stage { get; private set; }

        public bool Live { get { return false; } }

        public bool Busy { get; private set; }

        public event Action<ProwScan> Changed;

        /// <summary>
        /// Keep the next job that changes the model waiting, as Revit does
        /// while somebody picks points there: Busy stays true and the callback
        /// comes with Release(). Reading the model and keeping choices and
        /// settings never wait.
        /// </summary>
        public bool Hold;

        /// <summary>The made-up model as it is now (a copy: changing it changes nothing here).</summary>
        public ProwScan Scan { get { return Copy(_scan); } }

        /// <summary>Let the job go that Hold kept waiting.</summary>
        public void Release()
        {
            Action go = _held;
            _held = null;
            if (go != null) go();
        }

        /// <summary>Another model comes to the front: the made-up model of another stage. Raises Changed.</summary>
        public void Switch(string stage)
        {
            Stage = Known(stage);
            Build(Stage);
            Action<ProwScan> changed = Changed;
            if (changed != null) changed(Copy(_scan));
        }

        public void Run(ProwJob job, Action<ProwResult> done)
        {
            if (job == null) throw new ArgumentNullException("job");
            if (Busy)
            {
                if (done != null) done(new ProwResult { Ok = false, Message = "Another job is under way.", Scan = Copy(_scan) });
                return;
            }
            bool reads = job.Kind == ProwJobKind.Scan || job.Kind == ProwJobKind.SaveChoices || job.Kind == ProwJobKind.SaveSettings;
            if (Hold && !reads)
            {
                Busy = true;
                _held = () =>
                {
                    Busy = false;
                    ProwResult late = Do(job);
                    if (done != null) done(late);
                };
                return;
            }
            ProwResult r = Do(job);
            if (done != null) done(r);
        }

        // ------------------------------------------------------------------ the stages

        private static string Known(string stage)
        {
            string s = (stage ?? "").Trim().ToLowerInvariant();
            return Stages.Contains(s) ? s : Midway;
        }

        private void Build(string stage)
        {
            _scan = new ProwScan();
            _refs = 0;
            if (stage == Empty) return;                              // no project open

            _scan.HasModel = true;
            _scan.Model = ModelName;
            foreach (Prow.SheetDef s in _data.Sheets) AddSheet(s);
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.ViewDef v in s.Views)
                {
                    foreach (Prow.GridDef g in v.Grids) _scan.Grids.Add(g.Name);
                    foreach (Prow.ViewDef p in v.Parts)
                        foreach (Prow.GridDef g in p.Grids) _scan.Grids.Add(g.Name);
                }
            _scan.TextTypes.AddRange(new[] { Prow.PreferredTextType, "General Notes", "2.5mm Arial", "3.5mm Arial", "5mm Arial Bold" });
            _scan.RegionTypes.AddRange(new[] { Prow.PreferredRegionType, "Solid Black", "Diagonal Up", "Concrete", "Earth" });
            _scan.Open = new ProwOpenView { Ref = NewRef("open"), Name = "00 - General Arrangement", Kind = "plan" };
            if (stage == SheetsOnly) return;

            if (stage == Midway) BuildMidway();
            else BuildDone();
        }

        private void AddSheet(Prow.SheetDef s)
        {
            _scan.Sheets[s.Id] = new ProwSheetFact
            {
                Number = !string.IsNullOrEmpty(s.Number) ? s.Number : "HTR-GHD-PR-BD-DR-" + s.Id,
                Name = (s.Title ?? "").ToUpperInvariant(),
            };
        }

        private void BuildMidway()
        {
            // the plans first: a section's mark counts once its plan is lined up
            int plans = 0;
            var share = new Dictionary<string, int>(StringComparer.Ordinal);           // what is drawn of a row: every n-th markup left out
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.ViewDef v in s.Views)
                {
                    if (v.Kind != "plan") continue;
                    if (v.Parts.Count > 0)
                    {
                        Prow.ViewDef first = v.Parts[0];
                        LineUpHome(s, first, null, "grids");
                        share[first.Id] = 1;
                        foreach (Prow.ViewDef p in v.Parts.Skip(1))                     // a plan on the sheet nobody lined up yet
                            Place(s, new ProwPlaced { Ref = NewRef("spare"), Name = Title(p.Title) + " (working)", Kind = "plan" });
                        continue;
                    }
                    LineUpHome(s, v, null, "grids");
                    share[v.Id] = plans % 2 == 0 ? 1 : 3;
                    plans++;
                }

            int cuts = 0, loose = 0, details = 0;
            ProwHome noted = null, elsewhere = null;
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.ViewDef v in s.Views)
                {
                    if (v.Kind == "plan") continue;
                    if (v.OfModel)
                    {
                        Prow.ViewDef on;
                        if (ProwStatus.ReadyCut(s, v, _scan, out on) != null)
                        {
                            int k = cuts++ % 3;
                            if (k == 2) continue;                                       // ready to build, not built
                            ProwHome h = SectionHome(s, v);
                            if (k == 1) continue;                                       // built, waiting for its height
                            h.NeedsHeight = false;
                            share[v.Id] = noted == null ? 1 : 2;
                            if (noted == null) { noted = h; h.Note = "The grids are 40 mm from where AK drew them"; }
                        }
                        else if (loose++ % 4 == 1)
                        {
                            // lined up by a click with a section somebody made by hand
                            var made = new ProwPlaced { Ref = NewRef("view"), Name = Title(v.Title), Kind = v.Kind == "elevation" ? "elevation" : "section" };
                            LineUpHome(s, v, made, "clicks");
                            share[v.Id] = 2;
                        }
                        continue;
                    }
                    int j = details++ % 4;
                    if (j == 3) continue;                                               // no drafting view yet
                    ProwHome d = DraftingHome(s, v);
                    share[v.Id] = j == 1 ? 2 : 1;
                    if (j == 2)
                    {
                        d.OnSheet = false;                                              // all drawn, not on its sheet
                        if (elsewhere == null && details > 8) { elsewhere = d; d.OtherSheet = "HTR-GHD-PR-BD-DR-S-0099"; }
                    }
                }

            int sheets = 0;
            foreach (Prow.SheetDef s in _data.Sheets)
            {
                int k = sheets++ % 3;
                if (k != 2) share[s.Id] = k == 0 ? 1 : 2;
            }

            // what is ticked: before anything is drawn, so that nothing ticked off counts as drawn
            Prow.ViewDef off = _data.Sheets.SelectMany(s => s.Views).LastOrDefault(v => !v.OfModel && _scan.HomeOf(v.Id) == null);
            if (off != null) _scan.Choices.SetView(off.Id, false);
            ProwStatus st = ProwStatus.Of(_data, _scan);
            List<string> left = Ids(st, ProwMark.Left);
            foreach (string id in left.Where((x, i) => i % 97 == 40).Take(2)) _scan.Choices.Set(id, false);
            Prow.Element sketch = _data.Sheets.SelectMany(s => s.Elements)
                                       .FirstOrDefault(e => e.Category == "sketch" && !e.Excluded && st.Of(e.Id) == ProwMark.Out && _scan.Choices.Of(e.Id, e.ViewId, e.PartId) == null);
            if (sketch != null) _scan.Choices.Set(sketch.Id, true);

            // what Revit would not draw: three markups, each in a place that is ready
            st = ProwStatus.Of(_data, _scan);
            string[] why =
            {
                "Revit would not make a filled region of this outline: it crosses itself",
                "The line is shorter than Revit draws (under 0.8 mm)",
                "The dimension's two ends are the same point in the view",
            };
            int f = 0;
            foreach (Prow.SheetDef s in _data.Sheets)
            {
                if (f >= why.Length) break;
                string id = s.Elements.Where(e => st.Of(e.Id) == ProwMark.Left && !st.NoteOf.ContainsKey(e.Id) && share.ContainsKey(ProwStatus.KeyOf(e, s, _scan)))
                             .Select(e => e.Id).Skip(5).FirstOrDefault();
                if (id == null) continue;
                _scan.Failed[id] = why[f++];
            }

            // a note the sheet has already, without this panel
            st = ProwStatus.Of(_data, _scan);
            foreach (Prow.SheetDef s in _data.Sheets)
            {
                Prow.Element own = s.Elements.FirstOrDefault(e => e.ViewId == null && st.Of(e.Id) == ProwMark.Left && !st.NoteOf.ContainsKey(e.Id) &&
                                                                  !share.ContainsKey(s.Id) && e.Texts.Count > 0);
                if (own == null) continue;
                _scan.Already.Add(own.Id);
                break;
            }

            // and what is drawn
            st = ProwStatus.Of(_data, _scan);
            foreach (ProwSheetStatus ss in st.Sheets)
                foreach (ProwViewStatus row in ss.Rows())
                {
                    int every;
                    if (!row.Ready || !share.TryGetValue(row.Key, out every)) continue;
                    List<string> ids = Of(st, ss.Sheet, row.Key, ProwMark.Left);
                    DrawIds(row.Key, every <= 1 ? ids : ids.Where((x, i) => i % every != every - 1).ToList());
                }

            // and what an earlier build left behind: the pieces of a detail drawn again that something has the place of
            // since (S-0040's table of pile loads, which made way for the engineer's schedule) are still in their view
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.Element e in s.Elements)
                    if (e.Excluded && e.Replaced && e.ViewId != null && e.Markup != null && e.Markup.IndexOf('.') >= 0 && _scan.HomeOf(e.ViewId) != null)
                        DrawIds(e.ViewId, new[] { e.Id });

            // a section is in front: something to line up, somewhere to pick a cut
            _scan.Open = new ProwOpenView { Ref = NewRef("open"), Name = "Section 12", Kind = "section" };
        }

        private void BuildDone()
        {
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.ViewDef v in s.Views)
                {
                    if (v.Kind != "plan") continue;
                    if (v.Parts.Count > 0) foreach (Prow.ViewDef p in v.Parts) LineUpHome(s, p, null, "grids");
                    else LineUpHome(s, v, null, "grids");
                }
            // sections from their marks, as far as that goes: a mark may be on a section that was built just before
            for (int round = 0; round < 4; round++)
                foreach (Prow.SheetDef s in _data.Sheets)
                    foreach (Prow.ViewDef v in s.Views)
                    {
                        Prow.ViewDef on;
                        if (v.Kind == "plan" || !v.OfModel || _scan.HomeOf(v.Id) != null) continue;
                        if (ProwStatus.ReadyCut(s, v, _scan, out on) == null) continue;
                        SectionHome(s, v).NeedsHeight = false;
                    }
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.ViewDef v in s.Views)
                {
                    if (_scan.HomeOf(v.Id) != null || v.Kind == "plan") continue;
                    if (v.OfModel)
                    {
                        var made = new ProwPlaced { Ref = NewRef("view"), Name = Title(v.Title), Kind = v.Kind == "elevation" ? "elevation" : "section" };
                        LineUpHome(s, v, made, "clicks");
                    }
                    else DraftingHome(s, v);
                }
            DrawAll(null);
            Prow.SheetDef front = _data.Sheets.FirstOrDefault();
            if (front != null)
                _scan.Open = new ProwOpenView { Ref = NewRef("open"), Name = _scan.Sheets[front.Id].Number + " - " + _scan.Sheets[front.Id].Name, Kind = "sheet", SheetId = front.Id };
        }

        // ------------------------------------------------------------------ what a job does

        private ProwResult Do(ProwJob job)
        {
            var r = new ProwResult();
            try
            {
                if (!_scan.HasModel && job.Kind != ProwJobKind.Scan)
                {
                    r.Ok = false;
                    r.Message = "No project is open in Revit.";
                }
                else Do(job, r);
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Message = ex.Message;
            }
            r.Scan = Copy(_scan);
            return r;
        }

        private void Do(ProwJob job, ProwResult r)
        {
            switch (job.Kind)
            {
                case ProwJobKind.Scan:
                    r.Message = "";
                    return;
                case ProwJobKind.SaveChoices:
                    _scan.Choices = job.Choices != null ? job.Choices.Copy() : new ProwChoices();
                    r.Message = "";
                    return;
                case ProwJobKind.SaveSettings:
                    _scan.Settings = job.Settings != null ? job.Settings.Copy() : new ProwSettings();
                    r.Message = "";
                    return;
                case ProwJobKind.BuildMissing: BuildMissing(job, r); return;
                case ProwJobKind.Draw: Draw(job, r); return;
                case ProwJobKind.Erase: Erase(job, r); return;
                case ProwJobKind.LineUp: LineUp(job, r); return;
                case ProwJobKind.Forget: Forget(job, r); return;
                case ProwJobKind.BuildSection: BuildSection(job, r, false); return;
                case ProwJobKind.PickCut: BuildSection(job, r, true); return;
                case ProwJobKind.SetHeight: SetHeight(job, r); return;
                case ProwJobKind.Place: PlaceHome(job, r); return;
                case ProwJobKind.Show: Show(job, r); return;
                case ProwJobKind.Hatches: Hatches(r); return;
                case ProwJobKind.Classic: Classic(job, r); return;
            }
            Refuse(r, "The preview does not know this job.");
        }

        private static void Refuse(ProwResult r, string why)
        {
            r.Ok = false;
            r.Message = why;
        }

        /// <summary>The sheet a view or a part is on, and the view itself; false for an id nothing has.</summary>
        private bool Find(string viewId, out Prow.SheetDef sheet, out Prow.ViewDef view)
        {
            sheet = null;
            view = null;
            if (viewId == null) return false;
            foreach (Prow.SheetDef s in _data.Sheets)
            {
                Prow.ViewDef v = s.ViewOrPart(viewId);
                if (v == null) continue;
                sheet = s;
                view = v;
                return true;
            }
            return false;
        }

        private void BuildMissing(ProwJob job, ProwResult r)
        {
            Prow.SheetDef only = null;
            Prow.ViewDef view = null;
            if (job.View != null && !Find(job.View, out only, out view)) { Refuse(r, "There is no view " + job.View + "."); return; }
            if (view == null && job.Sheet != null)
            {
                only = _data.Sheet(job.Sheet);
                if (only == null) { Refuse(r, "There is no sheet " + job.Sheet + "."); return; }
            }
            if (only != null && !_scan.Sheets.ContainsKey(only.Id)) { Refuse(r, "Sheet " + only.Id + " is not in the model yet: Create Sheets makes it."); return; }

            int drafting = 0, sections = 0, placed = 0;
            foreach (Prow.SheetDef s in _data.Sheets)
            {
                if ((only != null && s != only) || !_scan.Sheets.ContainsKey(s.Id)) continue;
                for (int round = 0; round < 3; round++)
                    foreach (Prow.ViewDef v in s.Views)
                    {
                        if (view != null && v != view) continue;
                        if (_scan.Choices.ViewsOut.Contains(v.Id) || _scan.HomeOf(v.Id) != null || ProwStatus.InParts(v, _scan)) continue;
                        Prow.ViewDef on;
                        if (!v.OfModel || (view != null && job.How == "drafting"))
                        {
                            if (round > 0) continue;
                            DraftingHome(s, v);
                            drafting++;
                        }
                        else if (v.Kind != "plan" && ProwStatus.ReadyCut(s, v, _scan, out on) != null)
                        {
                            SectionHome(s, v);
                            sections++;
                        }
                    }
                foreach (Prow.ViewDef v in s.Views)
                {
                    if (view != null && v != view) continue;
                    foreach (Prow.ViewDef p in new[] { v }.Concat(v.Parts))
                    {
                        ProwHome h = _scan.HomeOf(p.Id);
                        if (h == null || h.OnSheet || h.OtherSheet != null || h.NeedsHeight) continue;
                        h.OnSheet = true;
                        placed++;
                    }
                }
            }
            int drawn = DrawAll(s => (only == null || s == only), view);

            var did = new List<string>();
            if (drafting > 0) did.Add(ProwStatus.Count(drafting, "drafting view") + " made");
            if (sections > 0) did.Add(ProwStatus.Count(sections, "section") + " built");
            if (drawn > 0) did.Add(ProwStatus.Count(drawn, "markup") + " drawn");
            if (placed > 0) did.Add(ProwStatus.Count(placed, "view") + " placed");
            r.Message = did.Count > 0 ? Sentence(did) + "." : "Nothing was missing that could be built without a click.";

            // what is still open, and why
            ProwStatus st = ProwStatus.Of(_data, _scan);
            foreach (ProwSheetStatus ss in st.Sheets)
            {
                if (only != null && ss.Sheet != only) continue;
                if (ss.Fact == null) { r.Report.Add(ss.Sheet.Id + ": " + ss.Say); continue; }
                foreach (ProwViewStatus row in ss.Rows())
                {
                    if (view != null && row.View != view) continue;
                    if (row.Step == ProwStep.NeedsView || row.Step == ProwStep.NeedsHeight || row.Step == ProwStep.CanBuild || row.Failed > 0)
                        r.Report.Add(ss.Sheet.Id + " · " + (row.View != null ? row.View.Title : "the sheet itself") + ": " + row.Say);
                }
            }
            if (did.Count > 0) r.Report.Insert(0, r.Message);
        }

        private void Draw(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            string key, where;
            if (!Row(job, r, out sheet, out key, out where)) return;
            ProwStatus st = ProwStatus.Of(_data, _scan);
            ProwViewStatus row = RowOf(st, sheet, key);
            if (row == null || !row.Ready) { Refuse(r, where + " has no place to draw in yet."); return; }
            if (job.Again)
            {
                _scan.Drawn.Remove(key);
                st = ProwStatus.Of(_data, _scan);
            }
            List<string> left = Of(st, sheet, key, ProwMark.Left);
            if (left.Count == 0)
            {
                // nothing but what Revit would not draw: tried again, and in a made-up model it draws
                left = Of(st, sheet, key, ProwMark.Failed);
                foreach (string id in left) _scan.Failed.Remove(id);
            }
            DrawIds(key, left);
            r.Message = left.Count == 0 ? "Nothing was left to draw in " + where + "." : ProwStatus.Count(left.Count, "markup") + " drawn in " + where + ".";
        }

        private void Erase(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            string key, where;
            if (!Row(job, r, out sheet, out key, out where)) return;
            int n = _scan.DrawnIn(key).Count;
            _scan.Drawn.Remove(key);
            r.Message = n == 0 ? "Nothing was drawn in " + where + "." : "What was drawn in " + where + " is gone: " + ProwStatus.Count(n, "markup") + ".";
        }

        private void LineUp(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            Prow.ViewDef v;
            if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return; }
            if (!v.OfModel) { Refuse(r, v.Title + " is not a view of the model: it is drawn in a drafting view."); return; }
            int clicks = v.Kind == "plan" ? 2 : 1;
            if (job.How == "clicks" && (job.Points == null || job.Points.Count < clicks))
            {
                Refuse(r, "Lining up by clicking takes " + ProwStatus.Count(clicks, "point") + " on AK's drawing first.");
                return;
            }
            ProwHome old = _scan.HomeOf(v.Id);
            ProwPlaced target = null;
            if (job.Again)
            {
                if (old == null || !old.OfModel) { Refuse(r, v.Title + " has no Revit view to line up again."); return; }
            }
            else
            {
                target = Target(job.Target);
                if (target == null) { Refuse(r, "Open " + (v.Kind == "plan" ? "a plan" : "a section or an elevation") + " in Revit first."); return; }
                if (!ProwStatus.Fits(v.Kind, target.Kind)) { Refuse(r, "'" + target.Name + "' is not " + (v.Kind == "plan" ? "a plan" : "a section or an elevation") + "."); return; }
                if (target.HomeOf != null && target.HomeOf != v.Id) { Refuse(r, "'" + target.Name + "' is the Revit view of " + target.HomeOf + " already."); return; }
            }
            string how = job.How ?? "auto";
            if (how == "auto")
            {
                bool onSheet = target != null && Placed(sheet.Id).Any(p => p.Ref == target.Ref);
                how = GridsOf(v).Count >= 2 ? "grids" : onSheet ? "placed" : null;
                if (how == null)
                {
                    Refuse(r, "The model has none of the grids AK drew on " + v.Title + ", and '" + target.Name + "' is not on its sheet: line it up by clicking.");
                    return;
                }
            }
            else if (how == "grids" && GridsOf(v).Count < 2) { Refuse(r, "The model has fewer than two of the grids AK drew on " + v.Title + "."); return; }

            ProwHome h;
            if (job.Again)
            {
                h = old;
                h.By = By(v, how);
            }
            else h = LineUpHome(sheet, v, target, how);
            _scan.Drawn.Remove(v.Id);
            int n = DrawAll(s => s == sheet, v);
            r.Message = "'" + h.Name + "' is the Revit view of " + v.Title + ", lined up by " + h.By + ": " + ProwStatus.Count(n, "markup") + " drawn.";
        }

        private void Forget(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            Prow.ViewDef v;
            if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return; }
            ProwHome h = _scan.HomeOf(v.Id);
            if (h == null) { Refuse(r, v.Title + " has no Revit view."); return; }
            _scan.Homes.Remove(v.Id);
            _scan.Drawn.Remove(v.Id);
            foreach (List<ProwPlaced> list in _scan.Placed.Values)
                foreach (ProwPlaced p in list)
                    if (p.HomeOf == v.Id) p.HomeOf = null;
            if (_scan.Open != null && _scan.Open.HomeOf == v.Id) _scan.Open.HomeOf = null;
            r.Message = "'" + h.Name + "' is no longer the Revit view of " + v.Title + "; what was drawn in it is gone.";
        }

        private void BuildSection(ProwJob job, ProwResult r, bool picked)
        {
            Prow.SheetDef sheet;
            Prow.ViewDef v;
            if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return; }
            if (v.Kind == "plan" || !v.OfModel) { Refuse(r, v.Title + " is not a section or an elevation."); return; }
            ProwHome old = _scan.HomeOf(v.Id);
            if (picked)
            {
                string kind = _scan.Open != null ? _scan.Open.Kind : null;
                if (kind != "plan" && kind != "section" && kind != "elevation")
                {
                    Refuse(r, "Open the plan (or a section) you want to pick the cut in, in Revit.");
                    return;
                }
            }
            else
            {
                Prow.ViewDef on;
                if (ProwStatus.ReadyCut(sheet, v, _scan, out on) == null) { Refuse(r, "No mark of " + v.Title + " is on a view that is lined up yet."); return; }
                if (old != null && old.OfModel && !(job.Again && old.Made)) { Refuse(r, v.Title + " has its Revit view already: '" + old.Name + "'."); return; }
            }
            if (old != null) Unclaim(v.Id);
            _scan.Drawn.Remove(v.Id);
            ProwHome h = SectionHome(sheet, v);
            r.Message = "Section '" + h.Name + "' is built" + (h.OnSheet ? " and on its sheet" : "") + ". It needs its height before its markups can be drawn.";
        }

        private void SetHeight(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            Prow.ViewDef v;
            if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return; }
            ProwHome h = _scan.HomeOf(v.Id);
            if (h == null || !h.OfModel || h.Kind == "plan") { Refuse(r, v.Title + " has no section to set the height of."); return; }
            if (job.Points == null || job.Points.Count < 1) { Refuse(r, "Setting the height takes one point on AK's drawing first."); return; }
            h.NeedsHeight = false;
            _scan.Drawn.Remove(v.Id);
            int n = DrawAll(s => s == sheet, v);
            r.Message = "'" + h.Name + "' has its height: " + ProwStatus.Count(n, "markup") + " drawn.";
        }

        private void PlaceHome(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            Prow.ViewDef v;
            if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return; }
            ProwHome h = _scan.HomeOf(v.Id);
            if (h == null) { Refuse(r, v.Title + " has no Revit view to place."); return; }
            if (!_scan.Sheets.ContainsKey(sheet.Id)) { Refuse(r, "Sheet " + sheet.Id + " is not in the model yet."); return; }
            if (h.OtherSheet != null) { Refuse(r, "'" + h.Name + "' is on sheet " + h.OtherSheet + ": a view can be on one sheet only."); return; }
            h.OnSheet = true;
            r.Message = "'" + h.Name + "' is on sheet " + _scan.Sheets[sheet.Id].Number + ", where AK drew it.";
        }

        private void Show(ProwJob job, ProwResult r)
        {
            Prow.SheetDef sheet;
            Prow.ViewDef v;
            if (job.Markup != null)
            {
                r.Message = "In Revit, what was drawn from " + job.Markup + " would be selected now.";
                return;
            }
            if (job.View != null)
            {
                if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return; }
                ProwHome h = _scan.HomeOf(v.Id);
                if (h == null) { Refuse(r, v.Title + " has no Revit view to open."); return; }
                ProwPlaced p = _scan.Placed.Values.SelectMany(l => l).FirstOrDefault(x => x.HomeOf == v.Id);
                _scan.Open = new ProwOpenView
                {
                    Ref = p != null ? p.Ref : NewRef("open"), Name = h.Name, Kind = h.Kind,
                    SheetId = h.OnSheet ? sheet.Id : null, HomeOf = v.Id,
                };
                r.Message = "'" + h.Name + "' is in front in Revit.";
                return;
            }
            ProwSheetFact fact;
            if (job.Sheet == null || !_scan.Sheets.TryGetValue(job.Sheet, out fact)) { Refuse(r, "Sheet " + job.Sheet + " is not in the model."); return; }
            _scan.Open = new ProwOpenView { Ref = NewRef("open"), Name = fact.Number + " - " + fact.Name, Kind = "sheet", SheetId = job.Sheet };
            r.Message = "Sheet " + fact.Number + " is in front in Revit.";
        }

        private void Hatches(ProwResult r)
        {
            int made = 0;
            foreach (Prow.FillPattern p in _data.Styles.FillPatterns)
            {
                if (string.IsNullOrEmpty(p.Name) || _scan.RegionTypes.Contains(p.Name)) continue;
                _scan.RegionTypes.Add(p.Name);
                r.Report.Add(p.Name);
                made++;
            }
            r.Message = made > 0 ? ProwStatus.Count(made, "fill pattern") + " made, each with its filled region type."
                                 : "The model has every PRoW fill pattern and region type already.";
        }

        private void Classic(ProwJob job, ProwResult r)
        {
            switch (job.Which)
            {
                case "sheets":
                {
                    int made = 0;
                    foreach (Prow.SheetDef s in _data.Sheets)
                    {
                        if (_scan.Sheets.ContainsKey(s.Id)) continue;
                        AddSheet(s);
                        made++;
                    }
                    r.Message = made > 0 ? "Create Sheets made " + ProwStatus.Count(made, "sheet") + "." : "Create Sheets found every sheet in line.";
                    return;
                }
                case "drafting":
                {
                    int made = 0;
                    foreach (Prow.SheetDef s in _data.Sheets)
                        foreach (Prow.ViewDef v in s.Views)
                        {
                            if (_scan.HomeOf(v.Id) != null || ProwStatus.InParts(v, _scan) || _scan.Choices.ViewsOut.Contains(v.Id)) continue;
                            DraftingHome(s, v).OnSheet = false;
                            made++;
                        }
                    int n = DrawAll(null, null, false);
                    r.Message = "Drafting Views made " + ProwStatus.Count(made, "view") + " and drew " + ProwStatus.Count(n, "markup") + ".";
                    return;
                }
                case "place":
                {
                    int n = 0;
                    foreach (KeyValuePair<string, ProwHome> h in _scan.Homes)
                    {
                        Prow.SheetDef s;
                        Prow.ViewDef v;
                        if (h.Value.OnSheet || h.Value.OtherSheet != null || !Find(h.Key, out s, out v) || !_scan.Sheets.ContainsKey(s.Id)) continue;
                        h.Value.OnSheet = true;
                        n++;
                    }
                    r.Message = "Place Views put " + ProwStatus.Count(n, "view") + " on " + (n == 1 ? "its sheet" : "their sheets") + ".";
                    return;
                }
                case "copy":
                    r.Message = "Copy Markups would open in Revit here; the made-up model is as it was.";
                    return;
            }
            Refuse(r, "There is no dialog called '" + job.Which + "'.");
        }

        // ------------------------------------------------------------------ the pieces

        private string NewRef(string what)
        {
            _refs++;
            return "preview:" + what + ":" + _refs.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"WEST ABUTMENT SECTION A-A" as somebody would name a view by hand: "West Abutment Section A-A".</summary>
        private static string Title(string title)
        {
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase((title ?? "").ToLowerInvariant());
        }

        private List<ProwPlaced> Placed(string sheetId)
        {
            List<ProwPlaced> list;
            if (!_scan.Placed.TryGetValue(sheetId, out list)) _scan.Placed[sheetId] = list = new List<ProwPlaced>();
            return list;
        }

        private void Place(Prow.SheetDef s, ProwPlaced p)
        {
            List<ProwPlaced> list = Placed(s.Id);
            if (!list.Any(x => x.Ref == p.Ref)) list.Add(p);
        }

        /// <summary>The view a line-up is about: one placed on a sheet, the one in front, or - for null - the one in front.</summary>
        private ProwPlaced Target(string reference)
        {
            ProwOpenView o = _scan.Open;
            if (reference != null)
            {
                ProwPlaced p = _scan.Placed.Values.SelectMany(l => l).FirstOrDefault(x => x.Ref == reference);
                if (p != null) return p;
                if (o == null || o.Ref != reference) return null;
            }
            if (o == null) return null;
            return new ProwPlaced { Ref = o.Ref, Name = o.Name, Kind = o.Kind, HomeOf = o.HomeOf };
        }

        /// <summary>The grids AK drew on a view that the made-up model has.</summary>
        private List<string> GridsOf(Prow.ViewDef v)
        {
            return v.Grids.Select(g => g.Name).Where(n => !string.IsNullOrEmpty(n) && _scan.Grids.Contains(n)).Distinct().ToList();
        }

        private string By(Prow.ViewDef v, string how)
        {
            if (how == "grids")
            {
                List<string> g = GridsOf(v);
                if (g.Count >= 2) return "grids " + Sentence(g.Take(3).ToList());
                how = "placed";
            }
            if (how == "clicks") return v.Kind == "plan" ? "two clicks" : "one click";
            return "its place on the sheet";
        }

        /// <summary>"a", "a and b", "a, b and c".</summary>
        private static string Sentence(IList<string> parts)
        {
            if (parts.Count == 0) return "";
            if (parts.Count == 1) return parts[0];
            return string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[parts.Count - 1];
        }

        /// <summary>A view of the model becomes the home of a view (or a part), lined up, on its sheet.</summary>
        private ProwHome LineUpHome(Prow.SheetDef s, Prow.ViewDef v, ProwPlaced target, string how)
        {
            Unclaim(v.Id);
            if (target == null) target = new ProwPlaced { Ref = NewRef("view"), Name = Title(v.Title), Kind = v.Kind };
            bool hasSheet = _scan.Sheets.ContainsKey(s.Id);
            var h = new ProwHome { Name = target.Name, Kind = target.Kind, By = By(v, how), OnSheet = hasSheet };
            _scan.Homes[v.Id] = h;
            if (hasSheet)
            {
                List<ProwPlaced> list = Placed(s.Id);
                ProwPlaced there = list.FirstOrDefault(p => p.Ref == target.Ref);
                if (there == null) list.Add(there = new ProwPlaced { Ref = target.Ref, Name = target.Name, Kind = target.Kind });
                there.HomeOf = v.Id;
            }
            if (_scan.Open != null && _scan.Open.Ref == target.Ref)
            {
                _scan.Open.HomeOf = v.Id;
                if (hasSheet) _scan.Open.SheetId = s.Id;
            }
            return h;
        }

        /// <summary>A section this panel builds: named like the drafting view would be, on its sheet, waiting for its height.</summary>
        private ProwHome SectionHome(Prow.SheetDef s, Prow.ViewDef v)
        {
            Unclaim(v.Id);
            bool hasSheet = _scan.Sheets.ContainsKey(s.Id);
            var h = new ProwHome
            {
                Name = v.Name, Kind = v.Kind == "elevation" ? "elevation" : "section", By = "AK's section mark",
                Made = true, NeedsHeight = true, OnSheet = hasSheet,
            };
            _scan.Homes[v.Id] = h;
            if (hasSheet) Placed(s.Id).Add(new ProwPlaced { Ref = NewRef("view"), Name = h.Name, Kind = h.Kind, HomeOf = v.Id });
            return h;
        }

        private ProwHome DraftingHome(Prow.SheetDef s, Prow.ViewDef v)
        {
            Unclaim(v.Id);
            var h = new ProwHome { Name = v.Name, Kind = "drafting", OnSheet = _scan.Sheets.ContainsKey(s.Id) };
            _scan.Homes[v.Id] = h;
            return h;
        }

        /// <summary>Whatever was the home of a view is that no longer (the Revit view itself stays where it is).</summary>
        private void Unclaim(string viewId)
        {
            foreach (List<ProwPlaced> list in _scan.Placed.Values)
                foreach (ProwPlaced p in list)
                    if (p.HomeOf == viewId) p.HomeOf = null;
            if (_scan.Open != null && _scan.Open.HomeOf == viewId) _scan.Open.HomeOf = null;
        }

        /// <summary>The row a Draw or an Erase is about: of a view, or of the sheet itself.</summary>
        private bool Row(ProwJob job, ProwResult r, out Prow.SheetDef sheet, out string key, out string where)
        {
            sheet = null;
            key = where = null;
            if (job.View != null)
            {
                Prow.ViewDef v;
                if (!Find(job.View, out sheet, out v)) { Refuse(r, "There is no view " + job.View + "."); return false; }
                ProwHome h = _scan.HomeOf(v.Id);
                key = v.Id;
                where = h != null ? "'" + h.Name + "'" : v.Title;
                return true;
            }
            sheet = job.Sheet != null ? _data.Sheet(job.Sheet) : null;
            if (sheet == null) { Refuse(r, "There is no sheet " + job.Sheet + "."); return false; }
            if (!_scan.Sheets.ContainsKey(sheet.Id)) { Refuse(r, "Sheet " + sheet.Id + " is not in the model yet."); return false; }
            key = sheet.Id;
            where = "sheet " + _scan.Sheets[sheet.Id].Number;
            return true;
        }

        private static ProwViewStatus RowOf(ProwStatus st, Prow.SheetDef sheet, string key)
        {
            ProwSheetStatus ss = st.Sheet(sheet.Id);
            return ss == null ? null : ss.Rows().FirstOrDefault(row => row.Key == key);
        }

        /// <summary>The markups of one place that stand as given (an arrow that is a note's leader goes with its note).</summary>
        private List<string> Of(ProwStatus st, Prow.SheetDef sheet, string key, ProwMark mark)
        {
            var ids = new List<string>();
            foreach (Prow.Element e in sheet.Elements)
                if (st.Of(e.Id) == mark && !st.NoteOf.ContainsKey(e.Id) && ProwStatus.KeyOf(e, sheet, _scan) == key) ids.Add(e.Id);
            return ids;
        }

        private List<string> Ids(ProwStatus st, ProwMark mark)
        {
            var ids = new List<string>();
            foreach (Prow.SheetDef s in _data.Sheets)
                foreach (Prow.Element e in s.Elements)
                    if (st.Of(e.Id) == mark && !st.NoteOf.ContainsKey(e.Id)) ids.Add(e.Id);
            return ids;
        }

        private void DrawIds(string key, IEnumerable<string> ids)
        {
            HashSet<string> set;
            if (!_scan.Drawn.TryGetValue(key, out set)) _scan.Drawn[key] = set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids) set.Add(id);
        }

        /// <summary>
        /// Draw every wanted markup whose place is ready, on the sheets asked
        /// for (null: all) and in the view asked for (null: every row). What
        /// Revit would not draw stays as it is. With <paramref name="own"/>
        /// false the sheets' own notes are left alone.
        /// </summary>
        private int DrawAll(Func<Prow.SheetDef, bool> sheets, Prow.ViewDef view = null, bool own = true)
        {
            ProwStatus st = ProwStatus.Of(_data, _scan);
            int n = 0;
            foreach (ProwSheetStatus ss in st.Sheets)
            {
                if (sheets != null && !sheets(ss.Sheet)) continue;
                foreach (ProwViewStatus row in ss.Rows())
                {
                    if (!row.Ready) continue;
                    if (row.View == null && (!own || view != null)) continue;
                    if (view != null && row.View != view && row.View.PartOf != view.Id) continue;
                    List<string> ids = Of(st, ss.Sheet, row.Key, ProwMark.Left);
                    if (ids.Count == 0) continue;
                    DrawIds(row.Key, ids);
                    n += ids.Count;
                }
            }
            return n;
        }

        // ------------------------------------------------------------------ copying

        /// <summary>A scan nothing shares with the one it was copied from.</summary>
        public static ProwScan Copy(ProwScan s)
        {
            if (s == null) return null;
            var c = new ProwScan { HasModel = s.HasModel, Model = s.Model };
            if (s.Open != null)
                c.Open = new ProwOpenView { Ref = s.Open.Ref, Name = s.Open.Name, Kind = s.Open.Kind, SheetId = s.Open.SheetId, HomeOf = s.Open.HomeOf };
            foreach (KeyValuePair<string, ProwSheetFact> f in s.Sheets)
                c.Sheets[f.Key] = new ProwSheetFact { Number = f.Value.Number, Name = f.Value.Name };
            foreach (KeyValuePair<string, List<ProwPlaced>> p in s.Placed)
                c.Placed[p.Key] = p.Value.Select(x => new ProwPlaced { Ref = x.Ref, Name = x.Name, Kind = x.Kind, HomeOf = x.HomeOf }).ToList();
            foreach (KeyValuePair<string, ProwHome> h in s.Homes)
                c.Homes[h.Key] = new ProwHome
                {
                    Name = h.Value.Name, Kind = h.Value.Kind, OnSheet = h.Value.OnSheet, OtherSheet = h.Value.OtherSheet, By = h.Value.By,
                    NeedsHeight = h.Value.NeedsHeight, Made = h.Value.Made, Note = h.Value.Note,
                };
            foreach (KeyValuePair<string, HashSet<string>> d in s.Drawn)
                c.Drawn[d.Key] = new HashSet<string>(d.Value, StringComparer.Ordinal);
            c.Already.UnionWith(s.Already);
            foreach (KeyValuePair<string, string> f in s.Failed) c.Failed[f.Key] = f.Value;
            c.Grids.UnionWith(s.Grids);
            c.Choices = s.Choices != null ? s.Choices.Copy() : new ProwChoices();
            c.Settings = s.Settings != null ? s.Settings.Copy() : new ProwSettings();
            c.TextTypes.AddRange(s.TextTypes);
            c.RegionTypes.AddRange(s.RegionTypes);
            return c;
        }
    }
}
