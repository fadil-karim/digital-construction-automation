using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// View > Place on Sheet and View > Duplicate and Place - the Revit
    /// half (the pure half is ViewPlace, in Core): from a section mark to
    /// its view and back, the sheet a view is on, what stands on a sheet
    /// already, and a viewport put where there is room for it.
    ///
    /// A section mark is an element of the category Views (OST_Viewers)
    /// with no class of its own and no property that names its view. Revit
    /// deletes the view with the mark and the mark with the view, so each
    /// is asked for what goes with it (GetDependentElements); where that
    /// tells nothing, the view of the mark's name and type is taken.
    /// </summary>
    public static class ViewPlaceRevit
    {
        public const double MM_PER_FOOT = 304.8;

        // ------------------------------------------------------------------ marks and their views

        /// <summary>Whether an element is the mark of a section, callout or elevation in a view.</summary>
        public static bool IsMark(Element e)
        {
            if (e == null || e is View) return false;
            try
            {
                return e.Category != null &&
                       RevitUtil.IdValue(e.Category.Id) == RevitUtil.CatValue(BuiltInCategory.OST_Viewers);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Whether a view can stand in a viewport at all: no template, no sheet, no schedule.</summary>
        public static bool Placeable(View v)
        {
            if (v == null) return false;
            try
            {
                return !v.IsTemplate && !(v is ViewSheet) && !(v is ViewSchedule);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool SameName(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(a.Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameId(ElementId a, ElementId b)
        {
            return a != null && b != null && a != ElementId.InvalidElementId && a.Equals(b);
        }

        private static ElementId TypeOf(Element e)
        {
            try { return e.GetTypeId(); }
            catch (Exception) { return ElementId.InvalidElementId; }
        }

        /// <summary>The name a mark goes by, which is its view's.</summary>
        public static string NameOfMark(Element mark)
        {
            string name = "";
            try { name = mark.Name ?? ""; }
            catch (Exception) { }
            if (name.Trim().Length > 0) return name;
            try
            {
                Parameter p = mark.get_Parameter(BuiltInParameter.VIEW_NAME);
                if (p != null && p.HasValue) name = p.AsString() ?? "";
            }
            catch (Exception) { }
            return name;
        }

        /// <summary>The view a mark stands for, or null when it cannot be told.</summary>
        public static View ViewOfMark(Document doc, Element mark)
        {
            if (doc == null || mark == null) return null;
            string name = NameOfMark(mark);
            ElementId typeId = TypeOf(mark);
            long at = RevitUtil.IdValue(mark.Id);
            Func<List<View>, View> nearest = vs => vs.OrderBy(v => Math.Abs(RevitUtil.IdValue(v.Id) - at)).First();

            // 1. what Revit deletes with the mark: its view (and the views that hang on that one)
            try
            {
                List<View> mine = mark.GetDependentElements(new ElementClassFilter(typeof(View)))
                    .Select(id => doc.GetElement(id)).OfType<View>().Where(Placeable).ToList();
                if (mine.Count == 1) return mine[0];
                if (mine.Count > 1)
                {
                    List<View> named = mine.Where(v => SameName(v.Name, name)).ToList();
                    return named.Count > 0 ? nearest(named) : nearest(mine);
                }
            }
            catch (Exception)
            {
            }

            // 2. the view of its name, and of its type where several share the name
            if (name.Trim().Length > 0)
            {
                try
                {
                    List<View> named = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                        .Where(v => Placeable(v) && SameName(v.Name, name)).ToList();
                    List<View> typed = named.Where(v => SameId(TypeOf(v), typeId)).ToList();
                    if (typed.Count > 0) return nearest(typed);
                    if (named.Count > 0) return nearest(named);
                }
                catch (Exception)
                {
                }
            }

            // 3. the view made with it: the element next to it, when it is of the mark's type
            foreach (long step in new long[] { 1, -1 })
            {
                try
                {
                    var v = doc.GetElement(RevitUtil.MakeId(at + step)) as View;
                    if (Placeable(v) && SameId(TypeOf(v), typeId)) return v;
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        /// <summary>The marks that stand for a view (one, as a rule; none for a view that has no mark).</summary>
        public static List<Element> MarksOf(Document doc, View view)
        {
            var marks = new List<Element>();
            if (doc == null || view == null) return marks;
            try
            {
                marks = view.GetDependentElements(new ElementCategoryFilter(BuiltInCategory.OST_Viewers))
                    .Select(id => doc.GetElement(id)).Where(IsMark).ToList();
            }
            catch (Exception)
            {
            }
            if (marks.Count > 1)
            {
                // the marks of callouts cut inside it go with the view as well: its own has its name
                List<Element> own = marks.Where(m => SameName(NameOfMark(m), view.Name)).ToList();
                if (own.Count > 0) marks = own;
            }
            if (marks.Count > 0) return marks;
            try
            {
                ElementId typeId = TypeOf(view);
                marks = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers)
                    .WhereElementIsNotElementType()
                    .Where(e => IsMark(e) && SameName(NameOfMark(e), view.Name) && SameId(TypeOf(e), typeId)).ToList();
            }
            catch (Exception)
            {
            }
            return marks;
        }

        /// <summary>
        /// The views a selection stands for, each once and in the order
        /// selected: the view of every section mark, and every view picked
        /// in the Project Browser. <paramref name="unknown"/> counts the
        /// marks whose view could not be told.
        /// </summary>
        public static List<View> ViewsOf(Document doc, IEnumerable<ElementId> ids, out int unknown)
        {
            unknown = 0;
            var views = new List<View>();
            var seen = new HashSet<long>();
            foreach (ElementId id in ids ?? new List<ElementId>())
            {
                Element e;
                try { e = doc.GetElement(id); }
                catch (Exception) { continue; }
                if (e == null) continue;
                var view = e as View;
                if (view == null)
                {
                    if (!IsMark(e)) continue;
                    view = ViewOfMark(doc, e);
                    if (view == null)
                    {
                        unknown++;
                        continue;
                    }
                }
                if (!Placeable(view)) continue;
                if (seen.Add(RevitUtil.IdValue(view.Id))) views.Add(view);
            }
            return views;
        }

        // ------------------------------------------------------------------ sheets

        /// <summary>The viewport that shows a view on a sheet, or null. (A legend may have several: the first.)</summary>
        public static Viewport ViewportOf(Document doc, View view)
        {
            if (doc == null || view == null || view is ViewSheet) return null;
            try
            {
                return new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>()
                    .FirstOrDefault(vp => vp.ViewId.Equals(view.Id));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The sheet a viewport is on, or null.</summary>
        public static ViewSheet SheetOf(Document doc, Viewport vp)
        {
            if (doc == null || vp == null) return null;
            try { return doc.GetElement(vp.SheetId) as ViewSheet; }
            catch (Exception) { return null; }
        }

        /// <summary>The sheets views can be placed on, by number.</summary>
        public static List<ViewSheet> Sheets(Document doc)
        {
            var sheets = new List<ViewSheet>();
            try
            {
                sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .Where(s => !s.IsTemplate && !s.IsPlaceholder).ToList();
            }
            catch (Exception)
            {
            }
            return sheets.OrderBy(s => s.SheetNumber ?? "", StringComparer.OrdinalIgnoreCase)
                         .ThenBy(s => s.Name ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>"S-0031 - GENERAL ARRANGEMENT".</summary>
        public static string Label(ViewSheet sheet)
        {
            if (sheet == null) return "";
            return AsSheet(sheet).Label;
        }

        /// <summary>A sheet as the pure half knows it.</summary>
        public static ViewPlace.Sheet AsSheet(ViewSheet sheet)
        {
            string number = "", name = "";
            try { number = sheet.SheetNumber ?? ""; } catch (Exception) { }
            try { name = sheet.Name ?? ""; } catch (Exception) { }
            return new ViewPlace.Sheet { Key = RevitUtil.IdValue(sheet.Id).ToString(), Number = number, Name = name };
        }

        /// <summary>The sheet itself, in feet: its title block, else its own outline, else an A1.</summary>
        public static ViewPlace.Box Area(Document doc, ViewSheet sheet)
        {
            try
            {
                ViewPlace.Box? best = null;
                foreach (Element tb in new FilteredElementCollector(doc, sheet.Id)
                             .OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                {
                    BoundingBoxXYZ bb = tb.get_BoundingBox(sheet);
                    if (bb == null) continue;
                    var b = new ViewPlace.Box(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y);
                    if (best == null || b.W * b.H > best.Value.W * best.Value.H) best = b;
                }
                if (best != null && best.Value.W > 0 && best.Value.H > 0) return best.Value;
            }
            catch (Exception)
            {
            }
            try
            {
                BoundingBoxUV o = sheet.Outline;
                if (o != null && o.Max.U > o.Min.U && o.Max.V > o.Min.V)
                    return new ViewPlace.Box(o.Min.U, o.Min.V, o.Max.U, o.Max.V);
            }
            catch (Exception)
            {
            }
            return new ViewPlace.Box(0, 0, 841.0 / MM_PER_FOOT, 594.0 / MM_PER_FOOT);
        }

        /// <summary>The box of a viewport on its sheet, in feet, with its title where asked; null when Revit gives none.</summary>
        public static ViewPlace.Box? BoxOf(Viewport vp, bool withTitle)
        {
            if (vp == null) return null;
            ViewPlace.Box? box = null;
            try
            {
                Outline o = vp.GetBoxOutline();
                box = new ViewPlace.Box(o.MinimumPoint.X, o.MinimumPoint.Y, o.MaximumPoint.X, o.MaximumPoint.Y);
            }
            catch (Exception)
            {
            }
            if (box == null || !withTitle) return box;
            try
            {
                Outline l = vp.GetLabelOutline();
                var title = new ViewPlace.Box(l.MinimumPoint.X, l.MinimumPoint.Y, l.MaximumPoint.X, l.MaximumPoint.Y);
                // a viewport type without a title gives an outline of no size somewhere else
                if (title.W > 1e-6 && title.H > 1e-6) box = ViewPlace.Box.Around(box.Value, title);
            }
            catch (Exception)
            {
            }
            return box;
        }

        /// <summary>
        /// What stands on a sheet already, in feet - a new viewport keeps
        /// clear of all of it: the viewports with their titles, and what is
        /// drawn and written on the sheet itself - schedules, text, lines,
        /// filled regions, symbols and pictures - with what touches drawn
        /// together (<see cref="ViewPlace.Drawn"/>), so that a table made
        /// of lines and text is one thing, while a frame drawn around the
        /// sheet stays four lines. The title block is the sheet, not
        /// something on it - but for its lines in and around the sheet's
        /// room (<paramref name="titleBlock"/>, as <see cref="Room"/>
        /// gives them): its border, and a title panel that stands in a
        /// corner of the drawing area. <paramref name="except"/> is left
        /// out.
        /// </summary>
        public static List<ViewPlace.Box> Taken(Document doc, ViewSheet sheet, ElementId except = null,
                                                IList<ViewPlace.Box> titleBlock = null)
        {
            var boxes = new List<ViewPlace.Box>();
            try
            {
                foreach (ElementId id in sheet.GetAllViewports())
                {
                    if (except != null && id.Equals(except)) continue;
                    ViewPlace.Box? b = BoxOf(doc.GetElement(id) as Viewport, true);
                    if (b != null) boxes.Add(b.Value);
                }
            }
            catch (Exception)
            {
            }

            var drawn = new List<ViewPlace.Box>();
            long titleBlocks = RevitUtil.CatValue(BuiltInCategory.OST_TitleBlocks);
            foreach (Type kind in new[]
                     {
                         typeof(ScheduleSheetInstance), typeof(TextNote), typeof(CurveElement), typeof(FilledRegion),
                         typeof(FamilyInstance), typeof(ImageInstance),
                     })
            {
                try
                {
                    foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OfClass(kind))
                    {
                        if (e.Category != null && RevitUtil.IdValue(e.Category.Id) == titleBlocks) continue;
                        BoundingBoxXYZ bb = e.get_BoundingBox(sheet);
                        if (bb == null) continue;
                        var b = new ViewPlace.Box(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y);
                        // a line has a length and no width: it counts all the same
                        if (b.W > 0 || b.H > 0) drawn.Add(b);
                    }
                }
                catch (Exception)
                {
                }
            }
            if (titleBlock != null) drawn.AddRange(titleBlock);
            boxes.AddRange(ViewPlace.Drawn(drawn, Area(doc, sheet), ViewPlace.JOIN_MM / MM_PER_FOOT,
                                           ViewPlace.LINE_MM / MM_PER_FOOT));
            return boxes;
        }

        /// <summary>
        /// The room a sheet has for views, in feet: the drawing area inside
        /// its title block's border, without the strip of notes and titles
        /// (<see cref="ViewPlace.Room"/>, from the lines the title block is
        /// drawn of) - and the sheet itself (<see cref="Area"/>) where
        /// Revit gives no lines or they tell nothing.
        /// <paramref name="titleBlock"/> comes back as the lines a view in
        /// that room has to keep clear of.
        /// </summary>
        public static ViewPlace.Box Room(Document doc, ViewSheet sheet, out List<ViewPlace.Box> titleBlock)
        {
            ViewPlace.Box area = Area(doc, sheet);
            double thin = ViewPlace.LINE_MM / MM_PER_FOOT;
            List<ViewPlace.Box> lines = TitleBlockLines(doc, sheet);
            ViewPlace.Box room = ViewPlace.Room(area, lines, thin);
            titleBlock = ViewPlace.Inside(room, lines, thin);
            return room;
        }

        /// <summary>No more lines than this are read from a title block: one drawn of more has a picture in it.</summary>
        private const int MOST_LINES = 3000;

        /// <summary>
        /// The lines the title blocks of a sheet are drawn of, each as its
        /// box on the sheet in feet: the family's lines as the sheet shows
        /// them, those of the families nested in it included. Empty when
        /// Revit gives no geometry for a title block.
        /// </summary>
        private static List<ViewPlace.Box> TitleBlockLines(Document doc, ViewSheet sheet)
        {
            var lines = new List<ViewPlace.Box>();
            try
            {
                var options = new Options { View = sheet };
                foreach (Element tb in new FilteredElementCollector(doc, sheet.Id)
                             .OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                {
                    try
                    {
                        GeometryElement geometry = tb.get_Geometry(options);
                        if (geometry != null) Lines(geometry, lines, 0);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            catch (Exception)
            {
            }
            return lines;
        }

        private static void Lines(GeometryElement geometry, List<ViewPlace.Box> into, int depth)
        {
            foreach (GeometryObject g in geometry)
            {
                if (into.Count >= MOST_LINES) return;
                try
                {
                    var nested = g as GeometryInstance;
                    if (nested != null)
                    {
                        GeometryElement inner = depth < 4 ? nested.GetInstanceGeometry() : null;
                        if (inner != null) Lines(inner, into, depth + 1);
                        continue;
                    }
                    IList<XYZ> points = null;
                    var curve = g as Curve;
                    var poly = g as PolyLine;
                    if (curve != null && curve.IsBound)
                        points = curve is Line ? new List<XYZ> { curve.GetEndPoint(0), curve.GetEndPoint(1) } : curve.Tessellate();
                    else if (poly != null)
                        points = poly.GetCoordinates();
                    if (points == null || points.Count < 2) continue;
                    if (curve != null)
                    {
                        // a straight line is itself; a curve is the box around it
                        into.Add(new ViewPlace.Box(points.Min(q => q.X), points.Min(q => q.Y), points.Max(q => q.X), points.Max(q => q.Y)));
                        continue;
                    }
                    for (int i = 0; i + 1 < points.Count && into.Count < MOST_LINES; i++)
                        into.Add(new ViewPlace.Box(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y));
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>Where a viewport is on its sheet: the middle of its box from the sheet's bottom left corner, in feet; null when it cannot be told.</summary>
        public static double[] PlaceOf(Document doc, Viewport vp)
        {
            ViewPlace.Box? box = BoxOf(vp, false);
            ViewSheet sheet = SheetOf(doc, vp);
            if (box == null || sheet == null) return null;
            ViewPlace.Box area = Area(doc, sheet);
            return new[] { box.Value.Cx - area.X0, box.Value.Cy - area.Y0 };
        }

        // ------------------------------------------------------------------ a viewport's looks

        /// <summary>What a viewport is dressed in, to be given to another: its type, its rotation, where its title is.</summary>
        public sealed class Looks
        {
            public ElementId TypeId = ElementId.InvalidElementId;
            public ViewportRotation? Rotation;
            public XYZ LabelOffset;
            public double? LabelLineLength;

            public static Looks Of(Viewport vp)
            {
                if (vp == null) return null;
                var l = new Looks();
                try { l.TypeId = vp.GetTypeId(); } catch (Exception) { }
                try { l.Rotation = vp.Rotation; } catch (Exception) { }
                try { l.LabelOffset = vp.LabelOffset; } catch (Exception) { }
                try { l.LabelLineLength = vp.LabelLineLength; } catch (Exception) { }
                return l;
            }

            /// <summary>Dress another viewport the same; what could not be given is left as Revit made it.</summary>
            public void Onto(Viewport vp)
            {
                if (vp == null) return;
                try
                {
                    if (TypeId != null && TypeId != ElementId.InvalidElementId && !vp.GetTypeId().Equals(TypeId))
                        vp.ChangeTypeId(TypeId);
                }
                catch (Exception) { }
                try
                {
                    if (Rotation != null && vp.Rotation != Rotation.Value) vp.Rotation = Rotation.Value;
                }
                catch (Exception) { }
                try
                {
                    if (LabelOffset != null) vp.LabelOffset = LabelOffset;
                }
                catch (Exception) { }
                try
                {
                    if (LabelLineLength != null && LabelLineLength.Value > 0) vp.LabelLineLength = LabelLineLength.Value;
                }
                catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ placing

        /// <summary>
        /// Put a view on a sheet where there is room for it
        /// (<see cref="ViewPlace.FindSpot"/>): the viewport is made, dressed
        /// like <paramref name="looks"/>, measured with its title, and moved
        /// to the spot. <paramref name="beside"/> is the viewport of the
        /// view being worked in, when that is on this sheet;
        /// <paramref name="prefer"/> a place asked for, as
        /// <see cref="PlaceOf"/> gives it. Needs an open transaction, and
        /// throws what Revit throws when it will not make the viewport.
        /// </summary>
        public static Viewport Place(Document doc, ViewSheet sheet, View view, out ViewPlace.Spot spot,
                                     Viewport beside = null, string besideName = null, double[] prefer = null, Looks looks = null)
        {
            spot = null;
            ViewPlace.Box area = Area(doc, sheet);
            List<ViewPlace.Box> titleBlock;
            ViewPlace.Box room = Room(doc, sheet, out titleBlock);
            Viewport vp = Viewport.Create(doc, sheet.Id, view.Id, new XYZ(room.Cx, room.Cy, 0));
            if (vp == null) return null;
            if (looks != null) looks.Onto(vp);
            try { doc.Regenerate(); }
            catch (Exception) { }

            ViewPlace.Box? box = BoxOf(vp, false);
            if (box == null) return vp;                                   // where Revit put it: the middle of the sheet
            ViewPlace.Box whole = BoxOf(vp, true) ?? box.Value;
            // the spot is found for the box with its title; the viewport is set by the middle of the box alone
            double dx = whole.Cx - box.Value.Cx, dy = whole.Cy - box.Value.Cy;
            double[] want = prefer != null && prefer.Length == 2
                ? new[] { area.X0 + prefer[0] + dx, area.Y0 + prefer[1] + dy }
                : null;
            ViewPlace.Box? next = beside != null && beside.SheetId.Equals(sheet.Id) ? BoxOf(beside, true) : null;
            // in the sheet's room and the margin in from the sheet's edge; the room's walls are kept clear of as things taken
            ViewPlace.Box within = ViewPlace.Within(area, room, ViewPlace.MARGIN_MM / MM_PER_FOOT, whole.W, whole.H);
            spot = ViewPlace.FindSpot(within, Taken(doc, sheet, vp.Id, titleBlock), whole.W, whole.H,
                                      ViewPlace.GAP_MM / MM_PER_FOOT, 0.0, next, want, besideName);
            try
            {
                vp.SetBoxCenter(new XYZ(spot.Cx - dx, spot.Cy - dy, 0));
            }
            catch (Exception ex)
            {
                spot = new ViewPlace.Spot
                {
                    Cx = box.Value.Cx, Cy = box.Value.Cy, Free = false,
                    How = "in the middle of the sheet: Revit would not move it (" + ex.Message.Trim() + ")",
                };
            }
            return vp;
        }

        /// <summary>
        /// Place one view on a sheet and say what happened, in words that
        /// follow the view's name ("placed to the right of PLAN ON DECK.",
        /// "was not placed: ..."). False when the view is not on the sheet
        /// afterwards. Needs an open transaction; throws nothing.
        /// </summary>
        public static bool PutOn(Document doc, ViewSheet sheet, View view, out string said, Viewport beside = null,
                                 string besideName = null, double[] prefer = null, Looks looks = null)
        {
            bool can;
            try
            {
                can = Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id);
            }
            catch (Exception)
            {
                can = true;
            }
            if (!can)
            {
                said = "was not placed: Revit will not put this view on this sheet (an empty view, or one that is on a sheet).";
                return false;
            }
            try
            {
                ViewPlace.Spot spot;
                Viewport vp = Place(doc, sheet, view, out spot, beside, besideName, prefer, looks);
                if (vp == null)
                {
                    said = "was not placed: Revit made no viewport.";
                    return false;
                }
                said = spot != null ? "placed " + spot.How + "." : "placed in the middle of the sheet.";
                return true;
            }
            catch (Exception ex)
            {
                said = "was not placed: " + ex.Message.Trim();
                return false;
            }
        }

        /// <summary>A view's name, and "" where Revit gives none.</summary>
        public static string NameOf(View v)
        {
            try { return v != null ? v.Name ?? "" : ""; }
            catch (Exception) { return ""; }
        }

        // ------------------------------------------------------------------ the mark of a duplicate

        /// <summary>What <see cref="HideMark"/> notes when no view shows the mark to begin with.</summary>
        public const string SHOWN_NOWHERE = "shown in no view as it is";

        private static readonly ViewType[] SHOWS_MARKS =
        {
            ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan,
            ViewType.Section, ViewType.Elevation, ViewType.Detail,
        };

        /// <summary>
        /// Take the mark of a view out of sight in every view, the view
        /// itself staying as it is. Revit makes a mark for every section and
        /// deletes the section with it, so a duplicate "without a mark" is
        /// one whose mark is hidden: by the view's own property 'Hide at
        /// scales coarser than', set to 1 : 1, which no view is finer than;
        /// where the view has no such property (a callout), the mark is
        /// hidden in each view that shows it now. Needs an open transaction.
        /// True when the mark is hidden; <paramref name="note"/> says how,
        /// or why not.
        /// </summary>
        public static bool HideMark(Document doc, View view, out string note)
        {
            foreach (BuiltInParameter bip in new[]
                     {
                         BuiltInParameter.SECTION_COARSER_SCALE_PULLDOWN_METRIC,
                         BuiltInParameter.SECTION_COARSER_SCALE_PULLDOWN_IMPERIAL,
                     })
            {
                try
                {
                    Parameter p = view.get_Parameter(bip);
                    if (p == null || p.StorageType != StorageType.Integer) continue;
                    if (p.AsInteger() == 1 || (!p.IsReadOnly && p.Set(1) && p.AsInteger() == 1))
                    {
                        note = "hidden in every view ('Hide at scales coarser than' is 1 : 1)";
                        return true;
                    }
                }
                catch (Exception)
                {
                }
            }

            List<Element> marks = MarksOf(doc, view);
            if (marks.Count == 0)
            {
                note = "left showing: its mark was not found";
                return false;
            }
            List<ElementId> ids = marks.Select(m => m.Id).ToList();
            int hidden = 0, shown = 0;
            List<View> all;
            try
            {
                all = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().ToList();
            }
            catch (Exception)
            {
                all = new List<View>();
            }
            foreach (View v in all)
            {
                try
                {
                    if (v.IsTemplate || v.Id.Equals(view.Id) || !SHOWS_MARKS.Contains(v.ViewType)) continue;
                    List<ElementId> there = new FilteredElementCollector(doc, v.Id)
                        .WherePasses(new ElementIdSetFilter(ids)).ToElementIds().ToList();
                    if (there.Count == 0) continue;
                    shown++;
                    List<ElementId> hide = there.Where(id =>
                    {
                        Element m = doc.GetElement(id);
                        return m != null && m.CanBeHidden(v);
                    }).ToList();
                    if (hide.Count == 0) continue;
                    v.HideElements(hide);
                    hidden++;
                }
                catch (Exception)
                {
                }
            }
            if (shown == 0)
            {
                note = SHOWN_NOWHERE;
                return true;
            }
            if (hidden == shown)
            {
                note = Py.Fmt("hidden in the {0} that showed it (a view made later shows it again)",
                              ViewPlace.Count(hidden, "view"));
                return true;
            }
            note = Py.Fmt("hidden in {0} of the {1} views that show it: Revit would not hide it in the others", hidden, shown);
            return false;
        }
    }
}
