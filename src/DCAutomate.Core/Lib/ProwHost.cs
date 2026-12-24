using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    // PRoW Bridge - what passes between the window and whatever holds the model.
    //
    // The window (UI/ProwBridgeWindow) stays open beside Revit, so nothing it
    // does may touch the model directly: it hands a ProwJob to an IProwHost and
    // is called back with a ProwResult. In Revit the host is ProwSession, which
    // does the job from an external event; on the build server it is a preview
    // with a made-up model, so the same window can be opened and looked at
    // without Revit.
    //
    // What the host reports is facts only (ProwScan): which sheets and views the
    // model has, which markups are drawn where. What that means - what is done,
    // what is left, what each view needs next and which buttons it gets - is
    // worked out here (ProwStatus.Of), so it is the same for both hosts and can
    // be tested without either.

    /// <summary>Whatever holds the model for the PRoW Bridge window.</summary>
    public interface IProwHost
    {
        /// <summary>True with Revit behind it; false for the preview, which changes nothing.</summary>
        bool Live { get; }

        /// <summary>
        /// Do a job. Returns at once. <paramref name="done"/> is called on the
        /// window's thread once the job is done or refused, with the model read
        /// afresh. One job at a time: while one is under way the window asks
        /// for no other (Busy).
        /// </summary>
        void Run(ProwJob job, Action<ProwResult> done);

        /// <summary>A job is under way (somebody may be picking points in Revit).</summary>
        bool Busy { get; }

        /// <summary>
        /// Raised on the window's thread when the model changed under the
        /// window without a job of its own: another view came to the front,
        /// another model was opened. The scan is fresh.
        /// </summary>
        event Action<ProwScan> Changed;
    }

    public enum ProwJobKind
    {
        /// <summary>Read the model again; nothing changes.</summary>
        Scan,
        /// <summary>
        /// Everything that needs no click, in one undo step: for the sheets in
        /// scope that the model has (Sheet null: all of them; View set: that
        /// view only) - a drafting view for every view that is not a view of
        /// the model and has no home yet; the section for every section view
        /// whose mark is on a view that is lined up; the fill patterns and
        /// region types the hatches need; every wanted markup that is not
        /// drawn in its home yet; every home that is on no sheet, placed where
        /// AK drew it. What it could not do without a click is in the report.
        /// With View and How "drafting": a drafting view for that view even
        /// though it is a view of the model.
        /// </summary>
        BuildMissing,
        /// <summary>
        /// Draw the wanted markups of View (or, with Sheet alone, of the sheet
        /// itself) that are not in their home yet. With Again: what was drawn
        /// there from the markups goes first, and all of it is drawn afresh.
        /// </summary>
        Draw,
        /// <summary>Take away what was drawn from the markups in the home of View (or on Sheet itself).</summary>
        Erase,
        /// <summary>
        /// Make a view of the model the home of View, lined up with AK's
        /// drawing: the Revit view named by Target, else the one in front.
        /// How: "grids" - by the model's grids of the names AK drew
        /// (plans); "placed" - the view is on the sheet as the PDF shows it,
        /// so through its viewport; "clicks" - Points holds the page points
        /// clicked in the window (two for a plan, one for a section or an
        /// elevation) and the same points are asked for in Revit, in that
        /// order; "auto" - grids where that works, else placed, else it says
        /// that clicks are needed. Then, in the same undo step: the view is
        /// moved on its sheet to where AK drew it (not a pinned one; one that
        /// is on no sheet is put on its sheet), and its wanted markups are
        /// drawn, afresh where they were drawn before. A drafting view that
        /// was its home comes off the sheet and is kept. With Again: the view
        /// that is its home already is lined up afresh (no Target needed).
        /// </summary>
        LineUp,
        /// <summary>
        /// Forget how the home of View was lined up: what was drawn there goes,
        /// and the view is no longer its home. The Revit view itself stays.
        /// </summary>
        Forget,
        /// <summary>
        /// Build the section View shows from the mark AK drew for it, which is
        /// on a view that is lined up (ProwStatus.ReadyCut): a section at that
        /// line, looking the way its arrows point - or the other way where
        /// the grids on AK's drawing of the section show it was drawn from the
        /// other side, so that it matches the drawing - at AK's drawn scale,
        /// named like the drafting view would be. It is made tall and stays
        /// off its sheet: only its height (SetHeight) says where AK's drawing
        /// sits in it, and with that it is cropped, placed where AK drew it,
        /// its markups are drawn, and a drafting view that was its home comes
        /// off the sheet and is kept. With Again a section this panel built
        /// before is built anew, and keeps the height it had - so that one
        /// is finished in the same step.
        /// </summary>
        BuildSection,
        /// <summary>
        /// The same for a section nobody marked: the two ends of the cut and
        /// then the side it looks at are asked for in the view in front (a
        /// plan, or a section or elevation for an upright cut).
        /// </summary>
        PickCut,
        /// <summary>
        /// Points[0] is a point of AK's drawing of View clicked in the window;
        /// the same point is asked for in the section in Revit. That fixes the
        /// height (and the place along the cut where no grid did). A section
        /// this panel built is then cropped to AK's view and put on its sheet
        /// where AK drew it (a view of the drafter's own is moved there, and
        /// neither cropped nor rescaled), a drafting view that was its home
        /// comes off the sheet and is kept, and its wanted markups are drawn.
        /// </summary>
        SetHeight,
        /// <summary>Put the home of View on its sheet where AK drew it.</summary>
        Place,
        /// <summary>
        /// Bring it to the front in Revit: the sheet (Sheet), the home of a
        /// view (View), or what was drawn from a markup (Markup), selected.
        /// </summary>
        Show,
        /// <summary>Keep Choices in the model (one undo step).</summary>
        SaveChoices,
        /// <summary>Keep Settings in the settings file.</summary>
        SaveSettings,
        /// <summary>Make the PRoW fill patterns and a filled region type for each that the model lacks.</summary>
        Hatches,
        /// <summary>Open one of the panel's dialogs of before: Which is "sheets", "drafting", "copy" or "place".</summary>
        Classic,
    }

    public sealed class ProwJob
    {
        public ProwJobKind Kind;
        /// <summary>PRoW ids: a sheet ("S-0031"), a view or a part of one ("S-0031-V2", "S-0040-V1W"), a markup ("S-0031/23").</summary>
        public string Sheet, View, Markup;
        /// <summary>The Revit view a LineUp is about (ProwPlaced.Ref, ProwOpenView.Ref); null for the one in front.</summary>
        public string Target;
        public string How, Which;
        /// <summary>Points clicked in the window: paper millimetres, y up (as Prow.P everywhere).</summary>
        public List<P> Points = new List<P>();
        public bool Again;
        public ProwChoices Choices;
        public ProwSettings Settings;

        public ProwJob() { }
        public ProwJob(ProwJobKind kind, string view = null) { Kind = kind; View = view; }
    }

    public sealed class ProwResult
    {
        /// <summary>False where the job was refused or went wrong; Message says why, in one line.</summary>
        public bool Ok = true;
        /// <summary>One line for the foot of the window: what was done.</summary>
        public string Message = "";
        /// <summary>What was made, what was left out and why, what needs a look - line by line.</summary>
        public List<string> Report = new List<string>();
        /// <summary>The model, read after the job. Null only where it could not be read at all.</summary>
        public ProwScan Scan;
    }

    /// <summary>The kinds of markup that are drawn, and the types they take (pyMEP_settings.json).</summary>
    public sealed class ProwSettings
    {
        /// <summary>Bridge and ground sketched to scale; content copied from other drawings; the view titles AK wrote.</summary>
        public bool Sketch, Snapshots, Titles;
        /// <summary>Every hatch as its own PRoW pattern and region type; off: the one type of HatchType.</summary>
        public bool OwnHatches = true;
        /// <summary>Types by name; "" for PRoW's own.</summary>
        public string TextType = "", HatchType = "", MaskType = "", SolidType = "";

        public ProwSettings Copy() { return (ProwSettings)MemberwiseClone(); }

        public ProwPlan.Options Options(ProwChoices choices)
        {
            return new ProwPlan.Options
            {
                Sketch = Sketch, Snapshots = Snapshots, Titles = Titles, TitleBlock = false,
                Out = choices != null ? choices.AllOut() : null, In = choices != null ? choices.In : null,
            };
        }
    }

    // ------------------------------------------------------------------ what the model holds

    /// <summary>The view in front in Revit.</summary>
    public sealed class ProwOpenView
    {
        /// <summary>What a job names it by (its UniqueId).</summary>
        public string Ref = "";
        public string Name = "";
        /// <summary>"plan", "section", "elevation", "drafting", "sheet", or "other" (3D, schedule, legend: nothing to line up).</summary>
        public string Kind = "other";
        /// <summary>The PRoW sheet it is, or is placed on; null for neither.</summary>
        public string SheetId;
        /// <summary>The PRoW view it is the home of already; null for none.</summary>
        public string HomeOf;
    }

    /// <summary>A plan, section or elevation that is placed on a sheet of the set.</summary>
    public sealed class ProwPlaced
    {
        /// <summary>What a job names it by (its UniqueId).</summary>
        public string Ref = "";
        public string Name = "";
        /// <summary>"plan", "section" or "elevation".</summary>
        public string Kind = "plan";
        /// <summary>The PRoW view it is the home of already; null for none.</summary>
        public string HomeOf;
    }

    public sealed class ProwSheetFact
    {
        public string Number = "", Name = "";
    }

    /// <summary>The Revit view a PRoW view (or a part of one) is drawn in.</summary>
    public sealed class ProwHome
    {
        public string Name = "";
        /// <summary>"drafting" - a drafting view found by its name; "plan", "section", "elevation" - a view of the model that was lined up.</summary>
        public string Kind = "drafting";
        /// <summary>It is on the sheet of its PRoW view.</summary>
        public bool OnSheet;
        /// <summary>The number of another sheet it is on instead; null for none.</summary>
        public string OtherSheet;
        /// <summary>How it was lined up, for a view of the model: "grids B1, B2 and BA", "its place on the sheet", "two clicks".</summary>
        public string By;
        /// <summary>A section whose height nobody clicked yet: its markups cannot be drawn.</summary>
        public bool NeedsHeight;
        /// <summary>A section this panel built from a mark or a picked cut (it may be cropped, and built anew).</summary>
        public bool Made;
        /// <summary>
        /// What does not agree with AK's drawing, to show beside it: "At
        /// 1:25; AK drew this at 1:20", "Turned 37° against AK's drawing",
        /// "The grids are 40 mm from where AK drew them". Null: nothing.
        /// </summary>
        public string Note;

        public bool OfModel { get { return Kind != "drafting"; } }
    }

    /// <summary>What a host found in the model. Facts only; ProwStatus.Of says what they mean.</summary>
    public sealed class ProwScan
    {
        /// <summary>False where no project is open; the rest is empty then.</summary>
        public bool HasModel;
        public string Model = "";
        /// <summary>Null where nothing is in front.</summary>
        public ProwOpenView Open;
        /// <summary>The sheets of the set the model has, by PRoW sheet id.</summary>
        public Dictionary<string, ProwSheetFact> Sheets = new Dictionary<string, ProwSheetFact>(StringComparer.Ordinal);
        /// <summary>The plans, sections and elevations placed on those sheets, by PRoW sheet id.</summary>
        public Dictionary<string, List<ProwPlaced>> Placed = new Dictionary<string, List<ProwPlaced>>(StringComparer.Ordinal);
        /// <summary>The homes found, by PRoW view id; a part that was lined up by itself has its own, by its id.</summary>
        public Dictionary<string, ProwHome> Homes = new Dictionary<string, ProwHome>(StringComparer.Ordinal);
        /// <summary>
        /// The markups drawn, by where (ProwStatus.KeyOf): under a view's or
        /// a part's id those in its home, under a sheet's id those on the
        /// sheet itself.
        /// </summary>
        public Dictionary<string, HashSet<string>> Drawn = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        /// <summary>Notes the sheets have already without this panel (a safety box in the title block, a legend).</summary>
        public HashSet<string> Already = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Markups Revit would not draw, and why (kept in the model until they are drawn, or no longer wanted).</summary>
        public Dictionary<string, string> Failed = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>The names of the model's grids.</summary>
        public HashSet<string> Grids = new HashSet<string>(StringComparer.Ordinal);
        public ProwChoices Choices = new ProwChoices();
        public ProwSettings Settings = new ProwSettings();
        /// <summary>The model's text types and filled region types, by name, for the choice of types.</summary>
        public List<string> TextTypes = new List<string>(), RegionTypes = new List<string>();

        public HashSet<string> DrawnIn(string key)
        {
            HashSet<string> set;
            return key != null && Drawn.TryGetValue(key, out set) ? set : Empty;
        }

        public ProwHome HomeOf(string viewId)
        {
            ProwHome h;
            return viewId != null && Homes.TryGetValue(viewId, out h) ? h : null;
        }

        private static readonly HashSet<string> Empty = new HashSet<string>();
    }

    // ------------------------------------------------------------------ what it means

    /// <summary>Where one markup stands.</summary>
    public enum ProwMark
    {
        /// <summary>Nothing to draw: a pasted picture, something a redrawn detail replaced.</summary>
        None,
        /// <summary>Left out: ticked off, of a kind that is switched off, a field of the title block, a mark the model has its own of.</summary>
        Out,
        /// <summary>To be drawn; the place for it is there.</summary>
        Left,
        /// <summary>To be drawn, but its view has no home yet, its section no height, or its sheet is not in the model.</summary>
        Waiting,
        /// <summary>Drawn.</summary>
        Done,
        /// <summary>On the sheet already without this panel.</summary>
        Already,
        /// <summary>Revit would not draw it.</summary>
        Failed,
    }

    /// <summary>What a row needs next.</summary>
    public enum ProwStep
    {
        /// <summary>Ticked off.</summary>
        Off,
        /// <summary>The sheet's own notes: the sheet is not in the model.</summary>
        NeedsSheet,
        /// <summary>A view of the model with no home: somebody has to line one up, or pick its cut.</summary>
        NeedsView,
        /// <summary>No home yet, and one can be made without a click (a drafting view; a section from its mark).</summary>
        CanBuild,
        /// <summary>A section waiting for the click that says how high it is.</summary>
        NeedsHeight,
        /// <summary>Markups to draw.</summary>
        NeedsDrawing,
        /// <summary>All drawn; not on its sheet.</summary>
        NeedsPlacing,
        Done,
    }

    /// <summary>A button of a row.</summary>
    public sealed class ProwAction
    {
        /// <summary>
        /// What it is, whatever its label says: "sheets", "open", "build",
        /// "draw", "again", "erase", "drafting", "lineup", "clicks",
        /// "section", "cut", "height", "place", "forget", "toggle".
        /// </summary>
        public string Id = "";
        public string Label = "", Tip = "";
        /// <summary>The one to press next: shown as the row's button; the others go in its menu.</summary>
        public bool Primary;
        /// <summary>Null where it can be pressed; else why not.</summary>
        public string Disabled;
        /// <summary>
        /// How many points have to be clicked on the drawing in the window
        /// first (they go into Job.Points, in order); and what to ask for
        /// meanwhile.
        /// </summary>
        public int Clicks;
        public string Ask = "";
        /// <summary>Not a job for the host: tick the view Job.View off or back on in the choices.</summary>
        public bool Toggle;
        public ProwJob Job;
    }

    public sealed class ProwViewStatus
    {
        /// <summary>Null on the row of the sheet's own notes.</summary>
        public Prow.ViewDef View;
        public string SheetId;
        /// <summary>What its markups are drawn under in ProwScan.Drawn: the view's (or part's) id, or the sheet's.</summary>
        public string Key;
        public ProwHome Home;
        public ProwStep Step;
        /// <summary>The place for its markups is there: they can be drawn now.</summary>
        public bool Ready;
        /// <summary>Wanted markups: Total = Done + Left + Failed. Out: left out by choice, by kind, or because the model has its own.</summary>
        public int Total, Done, Left, Failed, Out;
        /// <summary>
        /// Left out now and still drawn in its place - by choice, by kind, or
        /// because the markups have something else in its place since it was
        /// drawn: only "Draw again" and "Take away what was drawn" remove
        /// those. The fields of the title block that Copy Markups wrote on a
        /// sheet are not among them - they are not the window's to redraw.
        /// </summary>
        public int Stale;
        /// <summary>Where it stands, in a line; and what is worth knowing beside (a grid named otherwise, a section drawn from the other side).</summary>
        public string Say = "";
        public List<string> Notes = new List<string>();
        public List<ProwAction> Actions = new List<ProwAction>();
        /// <summary>The parts of a view shown in parts, each with a row of its own.</summary>
        public List<ProwViewStatus> Parts = new List<ProwViewStatus>();
        public bool IsPart { get { return View != null && View.PartOf != null; } }

        public ProwAction Action(string id) { return Actions.FirstOrDefault(a => a.Id == id); }
    }

    public sealed class ProwSheetStatus
    {
        public Prow.SheetDef Sheet;
        /// <summary>Null where the model does not have the sheet.</summary>
        public ProwSheetFact Fact;
        /// <summary>What is drawn on the sheet itself: the notes of its right-hand column and the like.</summary>
        public ProwViewStatus Own;
        public List<ProwViewStatus> Views = new List<ProwViewStatus>();
        public int Total, Done, Left, Failed;
        public string Say = "";
        public List<ProwAction> Actions = new List<ProwAction>();

        /// <summary>Own, every view and every part: all its rows.</summary>
        public IEnumerable<ProwViewStatus> Rows()
        {
            if (Own != null) yield return Own;
            foreach (ProwViewStatus v in Views)
            {
                yield return v;
                foreach (ProwViewStatus p in v.Parts) yield return p;
            }
        }
    }

    /// <summary>Where the whole set stands in a model.</summary>
    public sealed class ProwStatus
    {
        public List<ProwSheetStatus> Sheets = new List<ProwSheetStatus>();
        /// <summary>Every markup of the set, by its id.</summary>
        public Dictionary<string, ProwMark> Marks = new Dictionary<string, ProwMark>(StringComparer.Ordinal);
        /// <summary>The arrows that are drawn as the leader of a note, by their id: the note's id. Ticking one is ticking its note.</summary>
        public Dictionary<string, string> NoteOf = new Dictionary<string, string>(StringComparer.Ordinal);
        public int Total, Done, Left, Failed;
        /// <summary>What only the user can do, most pressing first: "2 sheets to create", "5 views to line up", "3 sections waiting for a height".</summary>
        public List<string> NeedsYou = new List<string>();

        public ProwSheetStatus Sheet(string id) { return Sheets.FirstOrDefault(s => s.Sheet.Id == id); }

        public ProwMark Of(string markupId)
        {
            ProwMark m;
            return Marks.TryGetValue(markupId, out m) ? m : ProwMark.None;
        }

        /// <summary>The row of a view or a part, by its id; null for none.</summary>
        public ProwViewStatus Row(string viewId)
        {
            foreach (ProwSheetStatus s in Sheets)
                foreach (ProwViewStatus v in s.Rows())
                    if (v.View != null && v.View.Id == viewId) return v;
            return null;
        }

        // -------------------------------------------------------------- where a markup goes

        /// <summary>
        /// A view shown in parts is drawn part by part once one of its parts
        /// was lined up with a view of its own; until then it is drawn whole.
        /// </summary>
        public static bool InParts(Prow.ViewDef v, ProwScan scan)
        {
            return v != null && scan != null && v.Parts.Any(p => scan.Homes.ContainsKey(p.Id));
        }

        /// <summary>
        /// Where a markup is drawn, as the key of ProwScan.Drawn: in the home
        /// of its view (the view's id); of a view drawn part by part, in the
        /// home of its part (the part's id), and what lies in none of the
        /// parts - the view's title - on the sheet (the sheet's id); outside
        /// every view, on the sheet.
        /// </summary>
        public static string KeyOf(Prow.Element e, Prow.SheetDef sheet, ProwScan scan)
        {
            if (e.ViewId == null) return sheet.Id;
            if (InParts(sheet.View(e.ViewId), scan)) return e.PartId ?? sheet.Id;
            return e.ViewId;
        }

        /// <summary>
        /// What a place is to the rule (ProwPlan.Place). In a view of the
        /// model AK's grid bubbles and section marks stay out - the model has
        /// its own - and the bridge AK sketched is drawn only where that kind
        /// is switched on. In a drafting view all of it is drawn: nothing
        /// else shows it there. A view with no home yet counts as what it
        /// will be; no view at all is the sheet itself.
        /// </summary>
        public static ProwPlan.Place PlaceOf(ProwHome home, Prow.ViewDef view)
        {
            if (home == null && view == null) return ProwPlan.Place.Sheet;
            bool model = home != null ? home.OfModel : view.OfModel;
            return model ? ProwPlan.Place.Model : ProwPlan.Place.Drafting;
        }

        /// <summary>The options a place draws with (PlaceOf).</summary>
        public static ProwPlan.Options OptionsFor(ProwHome home, Prow.ViewDef view, ProwPlan.Options o)
        {
            return o.At(PlaceOf(home, view));
        }

        /// <summary>Whether a Revit view of this kind can be the home of a PRoW view of that kind.</summary>
        public static bool Fits(string viewKind, string revitKind)
        {
            if (viewKind == "plan") return revitKind == "plan";
            if (viewKind == "section" || viewKind == "elevation") return revitKind == "section" || revitKind == "elevation";
            return false;
        }

        /// <summary>
        /// The mark a section can be built from now: the first of its marks
        /// that is on a view lined up with the model (and, on a section, one
        /// that has its height). Null for none.
        /// </summary>
        public static Prow.CutDef ReadyCut(Prow.SheetDef sheet, Prow.ViewDef v, ProwScan scan, out Prow.ViewDef markedOn)
        {
            foreach (KeyValuePair<Prow.ViewDef, Prow.CutDef> c in sheet.CutsTo(v.Id))
            {
                ProwHome h = scan.HomeOf(c.Key.Id);
                if (h != null && h.OfModel && !h.NeedsHeight) { markedOn = c.Key; return c.Value; }
            }
            markedOn = null;
            return null;
        }

        // -------------------------------------------------------------- working it out

        public static ProwStatus Of(Prow.DataSet data, ProwScan scan)
        {
            scan = scan ?? new ProwScan();
            var st = new ProwStatus();
            ProwPlan.Options o = scan.Settings.Options(scan.Choices);
            int noSheet = 0, toLineUp = 0, heights = 0;
            foreach (Prow.SheetDef sheet in data.Sheets)
            {
                var ss = new ProwSheetStatus { Sheet = sheet };
                scan.Sheets.TryGetValue(sheet.Id, out ss.Fact);
                var rows = new Dictionary<string, ProwViewStatus>(StringComparer.Ordinal);
                ss.Own = new ProwViewStatus { SheetId = sheet.Id, Key = sheet.Id, Ready = ss.Fact != null };
                rows[sheet.Id] = ss.Own;
                foreach (Prow.ViewDef v in sheet.Views)
                {
                    var vs = new ProwViewStatus { View = v, SheetId = sheet.Id, Key = v.Id, Home = scan.HomeOf(v.Id) };
                    vs.Ready = vs.Home != null && !vs.Home.NeedsHeight;
                    rows[v.Id] = vs;
                    ss.Views.Add(vs);
                    foreach (Prow.ViewDef p in v.Parts)
                    {
                        var ps = new ProwViewStatus { View = p, SheetId = sheet.Id, Key = p.Id, Home = scan.HomeOf(p.Id) };
                        ps.Ready = ps.Home != null && !ps.Home.NeedsHeight;
                        rows[p.Id] = ps;
                        vs.Parts.Add(ps);
                    }
                }

                // every markup: where it goes, whether it is wanted there, whether it is there
                var places = new ProwPlan.Places(sheet, o);
                var leaders = new List<KeyValuePair<Prow.Element, Prow.Element>>();
                foreach (Prow.Element e in sheet.Elements)
                {
                    string key = KeyOf(e, sheet, scan);
                    ProwViewStatus row;
                    if (!rows.TryGetValue(key, out row)) { st.Marks[e.Id] = ProwMark.None; continue; }
                    Prow.Element note;
                    ProwPlan.Fate fate = places.FateOf(e, PlaceOf(row.Home, row.View), out note);
                    // drawn in its place though nothing draws it now; the fields of the title block Copy Markups wrote are not the window's
                    bool lingers = scan.DrawnIn(key).Contains(e.Id) && !(e.ViewId == null && Prow.ZoneOf(e) == Prow.Zone.TitleBlock);
                    if (fate == ProwPlan.Fate.Nothing)
                    {
                        // drawn while the markups still had it: something took its place since (the engineer's schedule came for a
                        // table drawn again from its picture), and it is in the way of that until the place is drawn again
                        st.Marks[e.Id] = ProwMark.None;
                        if (lingers) row.Stale++;
                        continue;
                    }
                    if (fate == ProwPlan.Fate.Out)
                    {
                        st.Marks[e.Id] = ProwMark.Out;
                        row.Out++;
                        if (lingers) row.Stale++;
                        continue;
                    }
                    if (fate == ProwPlan.Fate.Leader)
                    {
                        leaders.Add(new KeyValuePair<Prow.Element, Prow.Element>(e, note));
                        st.NoteOf[e.Id] = note.Id;
                        continue;
                    }
                    row.Total++;
                    ProwMark m;
                    if (scan.DrawnIn(key).Contains(e.Id)) { m = ProwMark.Done; row.Done++; }
                    else if (row == ss.Own && scan.Already.Contains(e.Id)) { m = ProwMark.Already; row.Done++; }
                    else if (scan.Failed.ContainsKey(e.Id)) { m = ProwMark.Failed; row.Failed++; }
                    else { m = row.Ready ? ProwMark.Left : ProwMark.Waiting; row.Left++; }
                    st.Marks[e.Id] = m;
                }
                foreach (KeyValuePair<Prow.Element, Prow.Element> l in leaders)     // an arrow that is a note's leader stands as its note does
                    st.Marks[l.Key.Id] = st.Of(l.Value.Id);

                foreach (ProwViewStatus row in ss.Rows()) Settle(row, ss, sheet, scan);
                foreach (ProwViewStatus row in ss.Rows())
                {
                    ss.Total += row.Total; ss.Done += row.Done; ss.Left += row.Left; ss.Failed += row.Failed;
                    if (row.Step == ProwStep.NeedsHeight) heights++;
                    if (row.Step != ProwStep.NeedsView) continue;
                    // a view shown in parts counts once: as itself while it is drawn whole, part by part after
                    if (row.IsPart ? InParts(sheet.View(row.View.PartOf), scan) : true) toLineUp++;
                }
                if (ss.Fact == null)
                {
                    noSheet++;
                    ss.Say = "Not in the model yet";
                    ss.Actions.Add(new ProwAction
                    {
                        Id = "sheets", Label = "Create Sheets…", Primary = true,
                        Tip = "Opens Create Sheets, which makes the sheets of the set the model lacks and brings the others into line.",
                        Job = new ProwJob { Kind = ProwJobKind.Classic, Which = "sheets" },
                    });
                }
                else
                {
                    int toGo = ss.Left + ss.Failed;
                    ss.Say = ss.Total == 0 ? "Nothing to draw" : toGo == 0 ? "All drawn" : Count(toGo, "markup") + " to go";
                    ss.Actions.Add(new ProwAction
                    {
                        Id = "open", Label = "Open in Revit", Tip = "Brings sheet " + ss.Fact.Number + " to the front in Revit.",
                        Job = new ProwJob { Kind = ProwJobKind.Show, Sheet = sheet.Id },
                    });
                    ss.Actions.Add(new ProwAction
                    {
                        Id = "build", Label = "Build what's missing on this sheet", Primary = toGo > 0,
                        Tip = "Everything on this sheet that needs no click from you, as one undo step.",
                        Job = new ProwJob { Kind = ProwJobKind.BuildMissing, Sheet = sheet.Id },
                    });
                }
                st.Sheets.Add(ss);
                st.Total += ss.Total; st.Done += ss.Done; st.Left += ss.Left; st.Failed += ss.Failed;
            }
            if (noSheet > 0) st.NeedsYou.Add(Count(noSheet, "sheet") + " to create");
            if (toLineUp > 0) st.NeedsYou.Add(Count(toLineUp, "view") + " to line up");
            if (heights > 0) st.NeedsYou.Add(Count(heights, "section") + " waiting for a height");
            if (st.Failed > 0) st.NeedsYou.Add(Count(st.Failed, "markup") + " Revit would not draw");
            return st;
        }

        /// <summary>"1 view", "3 views".</summary>
        public static string Count(int n, string what)
        {
            return n.ToString(CultureInfo.InvariantCulture) + " " + what + (n == 1 ? "" : "s");
        }

        private static string N(int n) { return n.ToString(CultureInfo.InvariantCulture); }

        private static string Progress(ProwViewStatus row)
        {
            string s = N(row.Done) + " of " + N(row.Total) + " drawn";
            if (row.Failed > 0) s += ", " + N(row.Failed) + " Revit would not draw";
            return s;
        }

        // -------------------------------------------------------------- one row

        private static void Settle(ProwViewStatus row, ProwSheetStatus ss, Prow.SheetDef sheet, ProwScan scan)
        {
            if (row.View == null) SettleSheet(row, ss, sheet);
            else SettleView(row, ss, sheet, scan);
        }

        /// <summary>"2 markups that are left out now are still drawn: 'Draw again' takes them away".</summary>
        private static string StillDrawn(int n)
        {
            return Count(n, "markup") + " that " + (n == 1 ? "is" : "are") + " left out now " + (n == 1 ? "is" : "are") +
                   " still drawn: 'Draw again' takes " + (n == 1 ? "it" : "them") + " away";
        }

        /// <summary>The sheet's own notes.</summary>
        private static void SettleSheet(ProwViewStatus row, ProwSheetStatus ss, Prow.SheetDef sheet)
        {
            int toDo = row.Left + row.Failed;
            row.Step = row.Total == 0 ? ProwStep.Done : !row.Ready ? ProwStep.NeedsSheet : toDo > 0 ? ProwStep.NeedsDrawing : ProwStep.Done;
            row.Say = row.Total == 0 ? "Nothing of its own" : !row.Ready ? Count(row.Total, "markup") + ", once the sheet is there"
                    : toDo == 0 ? "All " + N(row.Total) + " there" : Progress(row);
            if (!row.Ready) return;
            if (row.Stale > 0) row.Notes.Add(StillDrawn(row.Stale));
            if (toDo > 0)
                row.Actions.Add(new ProwAction
                {
                    Id = "draw", Primary = true, Label = row.Left > 0 ? "Draw " + Count(row.Left, "markup") : "Try " + N(row.Failed) + " again",
                    Tip = "Draws the notes, lists and tables of the sheet itself where they are on the PDF.",
                    Job = new ProwJob { Kind = ProwJobKind.Draw, Sheet = sheet.Id },
                });
            if (row.Done + row.Stale > 0)
            {
                row.Actions.Add(new ProwAction
                {
                    Id = "again", Label = "Draw again", Tip = "Takes away what this panel drew on the sheet itself and draws it afresh.",
                    Job = new ProwJob { Kind = ProwJobKind.Draw, Sheet = sheet.Id, Again = true },
                });
                row.Actions.Add(new ProwAction
                {
                    Id = "erase", Label = "Take away what was drawn",
                    Tip = "Deletes what this panel drew on the sheet itself. The views on it stay.",
                    Job = new ProwJob { Kind = ProwJobKind.Erase, Sheet = sheet.Id },
                });
            }
        }

        private static void SettleView(ProwViewStatus row, ProwSheetStatus ss, Prow.SheetDef sheet, ProwScan scan)
        {
            Prow.ViewDef v = row.View;
            ProwHome h = row.Home;
            bool hasSheet = ss.Fact != null, part = v.PartOf != null;
            Prow.ViewDef parent = part ? sheet.View(v.PartOf) : null;
            int toDo = row.Left + row.Failed;

            bool viewOff = scan.Choices.ViewsOut.Contains(v.Id), parentOff = part && scan.Choices.ViewsOut.Contains(v.PartOf);
            var toggle = new ProwAction
            {
                Id = "toggle", Toggle = true, Label = viewOff ? "Put it back in" : "Leave it out",
                Tip = viewOff ? "Its markups count again, and are built with the rest." : "Nothing of it is built, and it does not count as left to do.",
                Job = new ProwJob { View = v.Id },
            };
            if (viewOff || parentOff)
            {
                row.Step = ProwStep.Off;
                row.Say = (parentOff && !viewOff ? "Left out with its view" : "Left out") +
                          (row.Stale > 0 && h != null ? "; " + Count(row.Stale, "markup") + " of it " + (row.Stale == 1 ? "is" : "are") + " still drawn" : "");
                if (viewOff) row.Actions.Add(toggle);
                if (row.Stale > 0 && h != null)
                    row.Actions.Add(new ProwAction
                    {
                        Id = "erase", Label = "Take away what was drawn",
                        Tip = "Deletes what this panel drew in '" + h.Name + "'. The view stays.",
                        Job = new ProwJob(ProwJobKind.Erase, v.Id),
                    });
                return;
            }

            // what several grids of a view share is said once (S-0030's plan: the PDF draws none of its four)
            foreach (Prow.GridDef g in v.Grids) if (!string.IsNullOrEmpty(g.Note) && !row.Notes.Contains(g.Note)) row.Notes.Add(g.Note);
            foreach (Prow.CutDef c in v.Cuts) if (!string.IsNullOrEmpty(c.Note)) row.Notes.Add("Section " + c.Letter + "-" + c.Letter + ": " + c.Note);
            if (h != null && !string.IsNullOrEmpty(h.Note)) row.Notes.Add(h.Note);

            // a view drawn part by part is only the heading of its parts
            if (InParts(v, scan))
            {
                row.Step = ProwStep.Done;
                row.Say = "Drawn part by part, each part in a plan of its own";
                if (h != null)
                    row.Actions.Add(new ProwAction
                    {
                        Id = "open", Label = "Open its drafting view", Tip = "Brings '" + h.Name + "' to the front in Revit: the view it was drawn in whole.",
                        Job = new ProwJob(ProwJobKind.Show, v.Id),
                    });
                row.Actions.Add(toggle);
                return;
            }

            Prow.ViewDef markedOn = null;
            Prow.CutDef cut = part ? null : ReadyCut(sheet, v, scan, out markedOn);
            List<KeyValuePair<Prow.ViewDef, Prow.CutDef>> marks = part ? new List<KeyValuePair<Prow.ViewDef, Prow.CutDef>>() : sheet.CutsTo(v.Id);
            string a = v.Kind == "plan" ? "a plan" : "a section or an elevation";

            // the views of the model that could be its home: the one in front, and those on its sheet nobody claimed
            var candidates = new List<KeyValuePair<string, string>>();
            if (scan.Open != null && scan.Open.HomeOf == null && Fits(v.Kind, scan.Open.Kind))
                candidates.Add(new KeyValuePair<string, string>(scan.Open.Ref, scan.Open.Name));
            List<ProwPlaced> placed;
            if (scan.Placed.TryGetValue(sheet.Id, out placed))
                foreach (ProwPlaced p in placed)
                    if (p.HomeOf == null && Fits(v.Kind, p.Kind) && !candidates.Any(c => c.Key == p.Ref))
                        candidates.Add(new KeyValuePair<string, string>(p.Ref, p.Name));
            string noCandidate = "Open " + a + " in Revit, or put one on " + (hasSheet ? "sheet " + ss.Fact.Number : "its sheet") + ", then come back.";

            Action<bool, string> lineUps = (primary, instead) =>
            {
                bool first = true;
                foreach (KeyValuePair<string, string> c in candidates)
                {
                    row.Actions.Add(new ProwAction
                    {
                        Id = "lineup", Primary = primary && first, Label = "Line up '" + c.Value + "'" + instead,
                        Tip = "Makes '" + c.Value + "' the Revit view of this one: lined up by the grids AK drew where the model has them, " +
                              "else by its place on the sheet. It is moved to where AK drew it and the markups are drawn in it.",
                        Job = new ProwJob(ProwJobKind.LineUp, v.Id) { How = "auto", Target = c.Key },
                    });
                    first = false;
                }
                if (candidates.Count == 0)
                    row.Actions.Add(new ProwAction
                    {
                        Id = "lineup", Label = "Line up a view" + instead, Disabled = noCandidate,
                        Tip = "Makes a view of the model the Revit view of this one, lined up with AK's drawing.",
                        Job = new ProwJob(ProwJobKind.LineUp, v.Id) { How = "auto" },
                    });
                bool plan = v.Kind == "plan";
                row.Actions.Add(new ProwAction
                {
                    Id = "clicks", Clicks = plan ? 2 : 1,
                    Label = candidates.Count > 0 ? "Line up '" + candidates[0].Value + "' by clicking…" : "Line up by clicking…",
                    Ask = plan ? "Click two points on AK's drawing of this plan that you can find in the model, well apart - two corners of the abutment, say."
                               : "Click a point on AK's drawing of this view that you can find in the model.",
                    Tip = plan ? "For a plan without AK's grids in the model: you click two points here and then the same two in Revit."
                               : "You click one point here and then the same point in Revit.",
                    Disabled = candidates.Count == 0 ? noCandidate : null,
                    Job = new ProwJob(ProwJobKind.LineUp, v.Id) { How = "clicks", Target = candidates.Count > 0 ? candidates[0].Key : null },
                });
            };

            if (h == null)
            {
                if (part)
                {
                    bool whole = !InParts(parent, scan) && scan.HomeOf(v.PartOf) != null;      // drawn with its view, in the view's home
                    row.Step = whole ? ProwStep.Done : ProwStep.NeedsView;
                    row.Say = whole ? "Drawn with its view. Line it up with a plan of its own to draw it there instead"
                            : candidates.Count > 0 ? "Line it up with its plan" : "Needs its plan: " + noCandidate;
                    lineUps(!whole, "");
                    return;
                }
                if (!v.OfModel)
                {
                    row.Step = row.Total == 0 ? ProwStep.Done : ProwStep.CanBuild;
                    row.Say = row.Total == 0 ? "Nothing to draw" : "No drafting view yet: " + Count(row.Total, "markup");
                    if (row.Total > 0)
                        row.Actions.Add(new ProwAction
                        {
                            Id = "drafting", Primary = true, Label = "Make its drafting view",
                            Tip = "A drafting view named " + v.Name + " at " + v.ScaleText + ", its markups drawn in it" +
                                  (hasSheet ? " and placed on the sheet where it is on the PDF." : "."),
                            Job = new ProwJob { Kind = ProwJobKind.BuildMissing, View = v.Id },
                        });
                    row.Actions.Add(toggle);
                    return;
                }
                if (cut != null)
                {
                    row.Step = ProwStep.CanBuild;
                    row.Say = "Ready to build from the " + cut.Letter + "-" + cut.Letter + " mark on " + markedOn.Title;
                    row.Actions.Add(new ProwAction
                    {
                        Id = "section", Primary = true, Label = "Build section",
                        Tip = "A section at AK's " + cut.Letter + "-" + cut.Letter + " mark at " + v.ScaleText +
                              ", named as its drafting view would be. One click then gives it its height, and it goes on the sheet where AK drew it.",
                        Job = new ProwJob(ProwJobKind.BuildSection, v.Id),
                    });
                }
                else
                {
                    row.Step = ProwStep.NeedsView;
                    row.Say = v.Parts.Count > 0 ? "Shown in " + N(v.Parts.Count) + " parts: line each up with a plan of its own, or draw it as one drafting view"
                            : marks.Count > 0 ? "Line up " + marks[0].Key.Title + " first: its " + marks[0].Value.Letter + "-" + marks[0].Value.Letter + " mark says where this is cut"
                            : candidates.Count > 0 ? "Line it up with its Revit view"
                            : v.Kind == "plan" ? "Needs its plan: " + noCandidate
                            : "Needs its Revit view: pick where it is cut, or line one up";
                }
                if (v.Parts.Count == 0) lineUps(cut == null && marks.Count == 0, "");
                if (v.Kind != "plan")
                {
                    string kind = scan.Open != null ? scan.Open.Kind : null;
                    row.Actions.Add(new ProwAction
                    {
                        Id = "cut", Label = "Pick the cut…", Primary = cut == null && marks.Count == 0 && candidates.Count == 0,
                        Tip = "You click the two ends of the cut and then the side it looks at, in the view in front in Revit; the section is built there " +
                              "and named. One click then gives it its height, and it goes on the sheet where AK drew it.",
                        Disabled = kind == "plan" || kind == "section" || kind == "elevation" ? null
                                 : "Open the plan (or a section) you want to pick the cut in, in Revit.",
                        Job = new ProwJob(ProwJobKind.PickCut, v.Id),
                    });
                }
                row.Actions.Add(new ProwAction
                {
                    Id = "drafting", Label = "Draw it as a drafting view instead",
                    Tip = "A drafting view with everything AK drew, the bridge and ground AK sketched included - not cut from the model.",
                    Job = new ProwJob { Kind = ProwJobKind.BuildMissing, View = v.Id, How = "drafting" },
                });
                row.Actions.Add(toggle);
                return;
            }

            // it has a home
            string what = h.OfModel ? "'" + h.Name + "'" : "drafting view '" + h.Name + "'";
            string by = h.OfModel && !string.IsNullOrEmpty(h.By) ? ", lined up by " + h.By : "";
            if (h.NeedsHeight)
            {
                row.Step = ProwStep.NeedsHeight;
                row.Say = "Built as " + what + ". Needs its height: one click here, the same point in Revit";
                row.Actions.Add(new ProwAction
                {
                    Id = "height", Primary = true, Label = "Set height…", Clicks = 1,
                    Ask = "Click a point on AK's drawing of this section that you can find in the model - the top of a wall, a corner of the pile cap.",
                    Tip = "You click one point of AK's drawing here and the same point in the section in Revit. That says where the markups go.",
                    Job = new ProwJob(ProwJobKind.SetHeight, v.Id),
                });
            }
            else if (toDo > 0)
            {
                row.Step = ProwStep.NeedsDrawing;
                row.Say = Progress(row) + " in " + what + by;
                row.Actions.Add(new ProwAction
                {
                    Id = "draw", Primary = true, Label = row.Left > 0 ? "Draw " + Count(row.Left, "markup") : "Try " + N(row.Failed) + " again",
                    Tip = "Draws what is not in " + what + " yet.",
                    Job = new ProwJob(ProwJobKind.Draw, v.Id),
                });
            }
            else if (!h.OnSheet && hasSheet)
            {
                row.Step = ProwStep.NeedsPlacing;
                row.Say = (h.OtherSheet != null ? "On sheet " + h.OtherSheet + ", not on its own" : "Not on its sheet yet") + ": " + what + by;
            }
            else
            {
                row.Step = ProwStep.Done;
                row.Say = (row.Total == 0 ? "Nothing to draw" : "All " + N(row.Total) + " drawn") + " in " + what + by;
            }
            if (!h.OnSheet && hasSheet && h.OtherSheet == null && !h.NeedsHeight)
                row.Actions.Add(new ProwAction
                {
                    Id = "place", Primary = row.Step == ProwStep.NeedsPlacing, Label = "Place on the sheet",
                    Tip = "Puts it on sheet " + ss.Fact.Number + " where AK drew it.",
                    Job = new ProwJob(ProwJobKind.Place, v.Id),
                });
            row.Actions.Add(new ProwAction
            {
                Id = "open", Label = "Open in Revit", Tip = "Brings " + what + " to the front in Revit.", Job = new ProwJob(ProwJobKind.Show, v.Id),
            });
            if (row.Stale > 0) row.Notes.Add(StillDrawn(row.Stale));
            if (!h.NeedsHeight && row.Done + row.Stale > 0)
                row.Actions.Add(new ProwAction
                {
                    Id = "again", Label = "Draw again", Tip = "Takes away what this panel drew there and draws it afresh.",
                    Job = new ProwJob(ProwJobKind.Draw, v.Id) { Again = true },
                });
            if (row.Done + row.Stale > 0)
                row.Actions.Add(new ProwAction
                {
                    Id = "erase", Label = "Take away what was drawn", Tip = "Deletes what this panel drew in " + what + ". The view stays.",
                    Job = new ProwJob(ProwJobKind.Erase, v.Id),
                });
            if (h.OfModel)
            {
                if (h.Made && cut != null)
                    row.Actions.Add(new ProwAction
                    {
                        Id = "section", Label = "Build the section anew",
                        Tip = "Deletes the section this panel built and builds it again from AK's mark - after its plan was lined up afresh, say.",
                        Job = new ProwJob(ProwJobKind.BuildSection, v.Id) { Again = true },
                    });
                if (v.Kind != "plan" && !h.NeedsHeight)
                    row.Actions.Add(new ProwAction
                    {
                        Id = "height", Label = "Set its height again…", Clicks = 1,
                        Ask = "Click a point on AK's drawing of this view that you can find in the model.",
                        Tip = "You click one point here and then the same point in Revit; the markups are drawn afresh where that puts them.",
                        Job = new ProwJob(ProwJobKind.SetHeight, v.Id),
                    });
                if (v.Kind == "plan")
                    row.Actions.Add(new ProwAction
                    {
                        Id = "clicks", Label = "Line it up again by clicking…", Clicks = 2,
                        Ask = "Click two points on AK's drawing of this plan that you can find in the model, well apart.",
                        Tip = "You click two points here and then the same two in Revit; the markups are drawn afresh where that puts them.",
                        Job = new ProwJob(ProwJobKind.LineUp, v.Id) { How = "clicks", Again = true },
                    });
                row.Actions.Add(new ProwAction
                {
                    Id = "forget", Label = "Forget this view",
                    Tip = "What this panel drew in " + what + " goes, and it is no longer the Revit view of this one. The view itself stays.",
                    Job = new ProwJob(ProwJobKind.Forget, v.Id),
                });
            }
            else if (v.OfModel && !part)
            {
                // drawn as a drafting view so far: the real view can still take over
                if (cut != null)
                    row.Actions.Add(new ProwAction
                    {
                        Id = "section", Label = "Build the real section",
                        Tip = "A section at AK's " + cut.Letter + "-" + cut.Letter + " mark takes the drafting view's place on the sheet. The drafting view is kept.",
                        Job = new ProwJob(ProwJobKind.BuildSection, v.Id),
                    });
                if (v.Parts.Count == 0) lineUps(false, " instead");
            }
            if (!part) row.Actions.Add(toggle);
        }
    }
}
