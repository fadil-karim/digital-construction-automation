using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using DCAutomate.Core;
using DCAutomate.Framework;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge in Revit: the markup set of content/prow/revit drawn as
    /// native annotation - text notes with leaders, dimensions, detail lines,
    /// filled and masking regions - in a drafting view, a view on a sheet or
    /// the sheet itself, where the markup sits on the PDF.
    ///
    /// Every element it draws is tagged with the markup it came from
    /// (Extensible Storage, schema PRoWMarkup), so drawing the same markups
    /// again replaces them instead of doubling them.
    ///
    /// What comes out is plain Revit: one text type per markup text size,
    /// the standard Thin/Medium/Wide/Hidden/Centre line styles, the model's
    /// default filled region type - all of it there to be restyled.
    /// </summary>
    public static class ProwRevit
    {
        // settings (pyMEP_settings.json); this panel's own keys
        public const string SETTINGS_SKETCH = "prow_sketch";
        public const string SETTINGS_SNAPSHOTS = "prow_snapshots";
        public const string SETTINGS_TITLES = "prow_titles";
        public const string SETTINGS_DRAW = "prow_draft_markups";
        public const string SETTINGS_PLACE = "prow_draft_place";
        public const string SETTINGS_REPLACE = "prow_copy_replace";
        public const string SETTINGS_DRAFT_VIEWS = "prow_draft_views";
        public const string SETTINGS_SHEET_SPLIT = "prow_sheet_split";
        public const string SETTINGS_SHEET_CAPS = "prow_sheet_caps";
        public const string SETTINGS_SHEET_FILL = "prow_sheet_fill";
        public const string SETTINGS_PLACE_SKIP = "prow_place_skip";
        /// <summary>The PRoW Bridge window: every hatch as its own pattern and region type (on unless switched off).</summary>
        public const string SETTINGS_OWN_HATCHES = "prow_own_hatches";

        /// <summary>
        /// How far above its capitals a text note's box starts, in cap
        /// heights: Arial's ascent over its cap height. The note is placed
        /// so its capitals land where the markup's do.
        /// </summary>
        public const double TEXT_TOP_GAP = 0.26;

        /// <summary>The gap between a note and its border or leader, mm on paper (Bluebeam's text boxes leave about 1.6).</summary>
        public const double BORDER_OFFSET_MM = 1.5;

        // ------------------------------------------------------------------ data

        /// <summary>content/prow/revit, read. Stops the command (after saying so) when it is not installed.</summary>
        public static Prow.DataSet LoadData()
        {
            string folder = Script.ContentFile("prow", "revit");
            if (!File.Exists(Path.Combine(folder, "index.json")))
            {
                Forms.Alert(Brand.Text(Py.Fmt("The PRoW markup set is not installed with pyMEP ({0} is missing). " +
                                              "Install the latest release again.", folder)), exitscript: true);
                throw Script.Exit();
            }
            return Prow.Load(folder);
        }

        // ------------------------------------------------------------------ sheets and views of the model

        /// <summary>The model's sheets as Create Sheets reads them, and how the model writes its drawing numbers.</summary>
        public sealed class ModelSheets
        {
            public Prow.Numbering Numbering = new Prow.Numbering();
            public List<Prow.ModelSheet> Sheets = new List<Prow.ModelSheet>();
            public Dictionary<long, ViewSheet> ById = new Dictionary<long, ViewSheet>();

            public ViewSheet Of(Prow.ModelSheet s)
            {
                ViewSheet v;
                return s != null && ById.TryGetValue(s.Id, out v) ? v : null;
            }
        }

        // what a sheet's other parameters are not: its number, name and date, and what Revit keeps for itself
        private static readonly HashSet<BuiltInParameter> NotFilled = new HashSet<BuiltInParameter>
        {
            BuiltInParameter.SHEET_NUMBER, BuiltInParameter.SHEET_NAME, BuiltInParameter.VIEW_NAME,
            BuiltInParameter.SHEET_ISSUE_DATE, BuiltInParameter.SHEET_SCHEDULED, BuiltInParameter.ALL_MODEL_MARK,
            BuiltInParameter.ELEM_PARTITION_PARAM, BuiltInParameter.IFC_GUID, BuiltInParameter.IFC_TYPE_GUID,
            BuiltInParameter.SHEET_WIDTH, BuiltInParameter.SHEET_HEIGHT,
        };

        /// <summary>
        /// The model's sheets: number, name, placeholder, the parts of the
        /// drawing number kept in sheet parameters (SHEET_Number01 ...) and,
        /// with <paramref name="values"/>, the other parameters that can be
        /// filled in - the sheet's own, then its title block's.
        /// </summary>
        public static ModelSheets ReadSheets(Document doc, bool values = false)
        {
            var res = new ModelSheets();
            List<ViewSheet> sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
            var tbs = new Dictionary<long, FamilyInstance>();
            foreach (FamilyInstance tb in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks)
                                             .WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                long owner = RevitUtil.IdValue(tb.OwnerViewId);
                if (!tbs.ContainsKey(owner)) tbs[owner] = tb;
            }
            try { res.Numbering.ProjectNumber = (doc.ProjectInformation.Number ?? "").Trim(); } catch (Exception) { }

            // the parts: sheet parameters by name, from the sheets, their title blocks and what is bound to sheets
            var names = new List<string>();
            foreach (ViewSheet s in sheets.Take(50))
                foreach (Parameter p in s.Parameters) names.Add(p.Definition.Name);
            foreach (FamilyInstance tb in tbs.Values.Take(50))
                foreach (Parameter p in tb.Parameters) names.Add(p.Definition.Name);
            try
            {
                Category cat = Category.GetCategory(doc, BuiltInCategory.OST_Sheets);
                DefinitionBindingMapIterator it = doc.ParameterBindings.ForwardIterator();
                while (it.MoveNext())
                {
                    var b = it.Current as ElementBinding;
                    if (b != null && cat != null && b.Categories.Contains(cat) && it.Key != null) names.Add(it.Key.Name);
                }
            }
            catch (Exception)
            {
            }
            res.Numbering.Parts = Prow.PartParameters(names);
            var parts = new HashSet<string>(res.Numbering.Parts, StringComparer.OrdinalIgnoreCase);

            foreach (ViewSheet s in sheets)
            {
                FamilyInstance tb;
                tbs.TryGetValue(RevitUtil.IdValue(s.Id), out tb);
                var ms = new Prow.ModelSheet
                {
                    Id = RevitUtil.IdValue(s.Id), Number = s.SheetNumber ?? "", Name = s.Name ?? "", Placeholder = s.IsPlaceholder,
                };
                foreach (string part in res.Numbering.Parts) ms.Parts.Add(Text(SheetParameter(s, tb, part)));
                if (values)
                {
                    foreach (Element owner in new Element[] { s, tb })
                    {
                        if (owner == null) continue;
                        foreach (Parameter p in owner.Parameters)
                        {
                            string name = p.Definition.Name;
                            if (string.IsNullOrEmpty(name) || parts.Contains(name) || ms.Values.ContainsKey(name) || !Fillable(p)) continue;
                            ms.Values[name] = Text(p);
                        }
                    }
                }
                res.Sheets.Add(ms);
                res.ById[ms.Id] = s;
            }
            // as many parts as the sheets fill in: the model may have more of the parameters than its title block writes
            res.Numbering.Used = Prow.PartsInUse(res.Sheets);
            return res;
        }

        /// <summary>A parameter a sheet can take from another: writable text or a whole number, not Revit's own bookkeeping.</summary>
        private static bool Fillable(Parameter p)
        {
            if (p == null || p.IsReadOnly) return false;
            if (p.StorageType != StorageType.String && p.StorageType != StorageType.Integer) return false;
            var idef = p.Definition as InternalDefinition;
            if (idef != null && NotFilled.Contains(idef.BuiltInParameter)) return false;
            string n = p.Definition.Name ?? "";
            return n.IndexOf("GUID", StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>A sheet's parameter by name, else its title block's.</summary>
        public static Parameter SheetParameter(ViewSheet sheet, FamilyInstance tb, string name)
        {
            Parameter p = sheet != null ? sheet.LookupParameter(name) : null;
            if (p == null && tb != null) p = tb.LookupParameter(name);
            return p;
        }

        /// <summary>A parameter's value as text: "" where it has none.</summary>
        public static string Text(Parameter p)
        {
            if (p == null) return "";
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String: return p.AsString() ?? "";
                    case StorageType.Integer: return p.HasValue ? p.AsInteger().ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
                    default: return p.AsValueString() ?? "";
                }
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>Set a text or whole-number parameter from text; false where Revit refuses it.</summary>
        public static bool SetText(Parameter p, string value)
        {
            if (p == null || p.IsReadOnly) return false;
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String:
                        return p.Set(value ?? "");
                    case StorageType.Integer:
                        int i;
                        return int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out i) && p.Set(i);
                    default:
                        return false;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The model's sheets by the PRoW drawing they are (Prow.DrawingOf:
        /// the S-number their drawing number ends in - Project Number, the
        /// parts and Sheet Number where the model keeps the number in parts).
        /// Where several are one drawing, a real sheet before a placeholder,
        /// then the one numbered as the register says.
        /// </summary>
        public static Dictionary<string, ViewSheet> SheetsByDrawing(Document doc, IEnumerable<Prow.RegisterEntry> register)
        {
            ModelSheets ms = ReadSheets(doc);
            var res = new Dictionary<string, ViewSheet>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, Prow.ModelSheet> kv in Prow.SheetsByDrawing(ms.Sheets, ms.Numbering, register))
            {
                ViewSheet v = ms.Of(kv.Value);
                if (v != null) res[kv.Key] = v;
            }
            return res;
        }

        /// <summary>The PRoW drawing a sheet is (S-0031), or null.</summary>
        public static string DrawingOf(Document doc, ViewSheet sheet, IEnumerable<Prow.RegisterEntry> register)
        {
            if (sheet == null) return null;
            ModelSheets ms = ReadSheets(doc);
            Prow.ModelSheet s = ms.Sheets.FirstOrDefault(x => x.Id == RevitUtil.IdValue(sheet.Id));
            return s != null ? Prow.DrawingOf(s, ms.Numbering, register) : Prow.SheetIdOf(sheet.SheetNumber);
        }

        /// <summary>The model's drafting views by name (any case).</summary>
        public static Dictionary<string, ViewDrafting> DraftingViewsByName(Document doc)
        {
            var res = new Dictionary<string, ViewDrafting>(StringComparer.OrdinalIgnoreCase);
            foreach (ViewDrafting v in new FilteredElementCollector(doc).OfClass(typeof(ViewDrafting)).Cast<ViewDrafting>())
            {
                if (v.IsTemplate) continue;
                if (!res.ContainsKey(v.Name)) res[v.Name] = v;
            }
            return res;
        }

        /// <summary>
        /// The model's drafting view for each PRoW view: the one named as
        /// Drafting Views names it, in any case (with " (PRoW)" after it where
        /// another kind of view had the name), else the one its name is with
        /// spaces and punctuation aside, else the one most of the view's
        /// markups were drawn in - a view renamed since keeps them.
        /// <paramref name="tagged"/>: what the panel drew (Tagged), where the
        /// caller has it already.
        /// </summary>
        public static Dictionary<string, ViewDrafting> FindDraftingViews(Document doc, Prow.DataSet data, IList<Element> tagged = null)
        {
            var res = new Dictionary<string, ViewDrafting>(StringComparer.Ordinal);
            List<ViewDrafting> all = new FilteredElementCollector(doc).OfClass(typeof(ViewDrafting)).Cast<ViewDrafting>()
                .Where(v => !v.IsTemplate).ToList();
            var byName = new Dictionary<string, ViewDrafting>(StringComparer.OrdinalIgnoreCase);
            var byKey = new Dictionary<string, List<ViewDrafting>>(StringComparer.Ordinal);
            foreach (ViewDrafting v in all)
            {
                if (!byName.ContainsKey(v.Name)) byName[v.Name] = v;
                string k = Prow.ViewKey(v.Name);
                List<ViewDrafting> l;
                if (!byKey.TryGetValue(k, out l)) byKey[k] = l = new List<ViewDrafting>();
                l.Add(v);
            }
            var taken = new HashSet<long>();
            List<Prow.ViewDef> views = data.Sheets.SelectMany(s => s.Views).ToList();
            foreach (Prow.ViewDef vd in views)
            {
                ViewDrafting v;
                if (byName.TryGetValue(vd.Name, out v) || byName.TryGetValue(vd.Name + " (PRoW)", out v))
                {
                    res[vd.Id] = v;
                    taken.Add(RevitUtil.IdValue(v.Id));
                }
            }
            foreach (Prow.ViewDef vd in views.Where(x => !res.ContainsKey(x.Id)))
            {
                List<ViewDrafting> l;
                if (byKey.TryGetValue(Prow.ViewKey(vd.Name), out l))
                {
                    List<ViewDrafting> free = l.Where(v => !taken.Contains(RevitUtil.IdValue(v.Id))).ToList();
                    if (free.Count == 1)
                    {
                        res[vd.Id] = free[0];
                        taken.Add(RevitUtil.IdValue(free[0].Id));
                    }
                }
            }
            if (views.Any(x => !res.ContainsKey(x.Id)))
            {
                // the markups drawn in each drafting view, by the PRoW view they belong to
                var viewOf = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (Prow.Element e in data.Sheets.SelectMany(s => s.Elements))
                    if (e.ViewId != null && e.Id != null) viewOf[e.Id] = e.ViewId;
                var drafting = new Dictionary<long, ViewDrafting>();
                foreach (ViewDrafting v in all) drafting[RevitUtil.IdValue(v.Id)] = v;
                var counts = new Dictionary<string, Dictionary<long, int>>(StringComparer.Ordinal);
                try
                {
                    IEnumerable<Element> drawn = tagged;
                    if (drawn == null) drawn = new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(SchemaGuid));
                    foreach (Element el in drawn)
                    {
                        long owner = RevitUtil.IdValue(el.OwnerViewId);
                        string tag, pv;
                        if (!drafting.ContainsKey(owner) || (tag = TagOf(el)) == null || !viewOf.TryGetValue(tag, out pv)) continue;
                        Dictionary<long, int> c;
                        if (!counts.TryGetValue(pv, out c)) counts[pv] = c = new Dictionary<long, int>();
                        c[owner] = Py.Get(c, owner, 0) + 1;
                    }
                }
                catch (Exception)
                {
                }
                foreach (Prow.ViewDef vd in views.Where(x => !res.ContainsKey(x.Id)))
                {
                    Dictionary<long, int> c;
                    if (!counts.TryGetValue(vd.Id, out c)) continue;
                    var best = c.Where(kv => !taken.Contains(kv.Key)).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
                                .Select(kv => (long?)kv.Key).FirstOrDefault();
                    if (best == null) continue;
                    res[vd.Id] = drafting[best.Value];
                    taken.Add(best.Value);
                }
            }
            return res;
        }

        /// <summary>
        /// A drafting view found for a PRoW view, named in capitals where its
        /// name differs from Drafting Views' only in case. The name it had
        /// before, where it changed; null where it did not. Needs an open
        /// transaction.
        /// </summary>
        public static string NameInCaps(View view, Prow.ViewDef vd)
        {
            string was = view.Name, want = null;
            if (string.Equals(was, vd.Name, StringComparison.OrdinalIgnoreCase)) want = vd.Name;
            else if (string.Equals(was, vd.Name + " (PRoW)", StringComparison.OrdinalIgnoreCase)) want = vd.Name + " (PRoW)";
            if (want == null || string.Equals(was, want, StringComparison.Ordinal)) return null;
            try
            {
                view.Name = want;
                return was;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The viewport that shows a view on a sheet, or null.</summary>
        public static Viewport ViewportOf(Document doc, View view)
        {
            if (view == null || view is ViewSheet) return null;
            return new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>()
                .FirstOrDefault(vp => vp.ViewId.Equals(view.Id));
        }

        /// <summary>The title block on a sheet, or null.</summary>
        public static FamilyInstance TitleBlockOn(Document doc, ViewSheet sheet)
        {
            return new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
        }

        /// <summary>Where the PDF page's bottom-left corner lies on a sheet (feet), from its title block.</summary>
        public static P PageOrigin(Document doc, ViewSheet sheet)
        {
            FamilyInstance tb = TitleBlockOn(doc, sheet);
            BoundingBoxXYZ bb = null;
            try { bb = tb != null ? tb.get_BoundingBox(sheet) : null; }
            catch (Exception) { }
            if (bb == null) return Prow.PageOrigin(0, 0, 0, 0, false);
            return Prow.PageOrigin(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y, true);
        }

        /// <summary>Whether markups can be drawn in a view: a sheet, a drafting view, a plan, a section or elevation, a legend.</summary>
        public static bool TakesMarkups(View view)
        {
            if (view == null || view.IsTemplate) return false;
            switch (view.ViewType)
            {
                case ViewType.DrawingSheet:
                case ViewType.DraftingView:
                case ViewType.FloorPlan:
                case ViewType.CeilingPlan:
                case ViewType.EngineeringPlan:
                case ViewType.AreaPlan:
                case ViewType.Section:
                case ViewType.Elevation:
                case ViewType.Detail:
                case ViewType.Legend:
                    return true;
                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------ where paper goes

        /// <summary>Where paper points (mm, the PDF page's corner at 0,0) go in a Revit view.</summary>
        public sealed class Mapper
        {
            private readonly Func<P, XYZ> _raw;
            private XYZ _planeOrigin = XYZ.Zero;
            private XYZ _normal = XYZ.BasisZ;

            /// <summary>Model mm per paper mm: what Revit's dimensions measure a paper length as.</summary>
            public double Scale { get; private set; }

            /// <summary>For the report: how the markups were placed.</summary>
            public string How { get; private set; }

            /// <summary>
            /// How far the drawing is turned in the view, anticlockwise
            /// (radians): what every text is turned by on top of its own
            /// angle. 0 everywhere but in a view of the model that was lined
            /// up with a drawing turned against it (ForRecord).
            /// </summary>
            public double Turn { get; private set; }

            private Mapper(Func<P, XYZ> raw, double scale, string how)
            {
                _raw = raw;
                Scale = scale;
                How = how;
            }

            public XYZ At(P p)
            {
                XYZ q = _raw(p);
                return q - _normal * (q - _planeOrigin).DotProduct(_normal);
            }

            /// <summary>The model direction of a paper direction at a paper point.</summary>
            public XYZ Dir(P at, P dir)
            {
                XYZ d = At(at + dir) - At(at);
                return d.IsZeroLength() ? XYZ.BasisX : d.Normalize();
            }

            /// <summary>On a sheet: the page's corner where the title block puts it, 1:1.</summary>
            public static Mapper ForSheet(Document doc, ViewSheet sheet)
            {
                P o = PageOrigin(doc, sheet);
                return new Mapper(p =>
                {
                    P s = Prow.ToSheet(p, o);
                    return new XYZ(s.X, s.Y, 0);
                }, 1.0, Py.Fmt("on sheet {0} where they are on the PDF", sheet.SheetNumber));
            }

            /// <summary>
            /// In a view on a sheet: through its viewport, so the markups land
            /// where they are on the PDF. The markups of a view built at another
            /// scale than it is sketched at (<paramref name="of"/>) are true to
            /// the model instead, about the middle of where that view is on the PDF.
            /// </summary>
            public static Mapper ForViewport(Document doc, View view, Viewport vp, ViewSheet sheet, Prow.ViewDef of = null)
            {
                P o = PageOrigin(doc, sheet);
                SheetProjection proj = ProjectionOf(doc, view, vp);
                string nearly = SheetProjection.Exact ? "" : " (as near as Revit 2022 tells: check them against the PDF)";
                if (of != null && of.Rescaled && view.Scale > 0)
                {
                    P c = of.Rect.Centre;
                    double k = of.DrawScale / view.Scale;
                    return new Mapper(p =>
                    {
                        P s = Prow.ToSheet(c + (p - c) * k, o);
                        return proj.ToModel(new XYZ(s.X, s.Y, 0));
                    }, of.DrawScale, Py.Fmt("through the view's viewport on sheet {0}, true to the model about the middle of where {1} is on the PDF{2}",
                                            sheet.SheetNumber, of.Id, nearly));
                }
                return new Mapper(p =>
                {
                    P s = Prow.ToSheet(p, o);
                    return proj.ToModel(new XYZ(s.X, s.Y, 0));
                }, view.Scale, Py.Fmt("through the view's viewport on sheet {0}, where they are on the PDF{1}", sheet.SheetNumber, nearly));
            }

            /// <summary>In a view of its own: a paper point at the view's origin, the drawing at a scale.</summary>
            public static Mapper Local(View view, P origin, double scale, string how)
            {
                XYZ o = view.Origin, r = view.RightDirection, u = view.UpDirection;
                double k = scale / Prow.MmPerFoot;
                return new Mapper(p => o + r * ((p.X - origin.X) * k) + u * ((p.Y - origin.Y) * k), scale, how);
            }

            /// <summary>
            /// In a view of the model that was lined up with AK's drawing
            /// (PRoW Bridge window): the page lies on the model as the view's
            /// record says. Call FindPlane before drawing with it.
            /// </summary>
            public static Mapper ForRecord(View view, ProwFit.Record rec)
            {
                XYZ m0 = Xyz(rec.M0), x = Xyz(rec.X), y = Xyz(rec.Y);
                P p0 = rec.P0;
                double k = rec.K;
                var map = new Mapper(p => m0 + x * ((p.X - p0.X) * k) + y * ((p.Y - p0.Y) * k), rec.Scale,
                                     Py.Fmt("in '{0}', lined up by {1}", view.Name, rec.By));
                map.Turn = Math.Atan2(x.DotProduct(view.UpDirection), x.DotProduct(view.RightDirection));
                return map;
            }

            /// <summary>
            /// The plane the view takes detail lines in: the first of its
            /// sketch plane, its level, its origin and the model's origin that
            /// Revit accepts a probe line in. Needs an open transaction.
            /// </summary>
            public void FindPlane(Document doc, View view, P sample)
            {
                XYZ n = view.ViewDirection.Normalize();
                var cands = new List<XYZ>();
                try { cands.Add(_raw(sample)); } catch (Exception) { }
                try { if (view.SketchPlane != null) cands.Add(view.SketchPlane.GetPlane().Origin); } catch (Exception) { }
                try { if (view.GenLevel != null) cands.Add(new XYZ(0, 0, view.GenLevel.ProjectElevation)); } catch (Exception) { }
                try { if (view.GenLevel != null) cands.Add(new XYZ(0, 0, view.GenLevel.Elevation)); } catch (Exception) { }
                try { cands.Add(view.Origin); } catch (Exception) { }
                cands.Add(XYZ.Zero);
                XYZ r = view.RightDirection;
                foreach (XYZ c in cands)
                {
                    try
                    {
                        DetailCurve probe = doc.Create.NewDetailCurve(view, Line.CreateBound(c, c + r));
                        doc.Delete(probe.Id);
                        _planeOrigin = c;
                        _normal = n;
                        return;
                    }
                    catch (Exception)
                    {
                    }
                }
                throw new InvalidOperationException(Py.Fmt("'{0}' does not take detail lines", view.Name));
            }
        }

        public static XYZ Xyz(ProwFit.V3 v) { return new XYZ(v.X, v.Y, v.Z); }

        public static ProwFit.V3 V3(XYZ p) { return new ProwFit.V3(p.X, p.Y, p.Z); }

        /// <summary>Where a view's model points land on the sheet its viewport is on, and back.</summary>
        public sealed class SheetProjection
        {
            public Func<XYZ, XYZ> ToSheet, ToModel;

            /// <summary>
            /// Whether Revit gives the transforms (2023 and later). Revit 2022
            /// has none: there the viewport's box is taken to be centred on the
            /// view's crop region, or on what a view without one shows.
            /// </summary>
#if REVIT2023_OR_GREATER
            public static readonly bool Exact = true;
#else
            public static readonly bool Exact = false;
#endif
        }

        /// <summary>The projection of a view onto its sheet, through its viewport.</summary>
        public static SheetProjection ProjectionOf(Document doc, View view, Viewport vp)
        {
#if REVIT2023_OR_GREATER
            IList<TransformWithBoundary> tbs = view.GetModelToProjectionTransforms();
            if (tbs == null || tbs.Count == 0) throw new InvalidOperationException("the view has no projection");
            Transform toSheet = vp.GetProjectionToSheetTransform().Multiply(tbs[0].GetModelToProjectionTransform());
            Transform toModel = toSheet.Inverse;
            return new SheetProjection { ToSheet = toSheet.OfPoint, ToModel = toModel.OfPoint };
#else
            XYZ c = ViewCentre(doc, view);
            if (c == null) throw new InvalidOperationException("the view shows nothing to place by");
            XYZ b = vp.GetBoxCenter();
            XYZ r = view.RightDirection, u = view.UpDirection;
            double k = view.Scale;
            return new SheetProjection
            {
                ToSheet = p => new XYZ(b.X + (p - c).DotProduct(r) / k, b.Y + (p - c).DotProduct(u) / k, 0),
                ToModel = q => c + r * ((q.X - b.X) * k) + u * ((q.Y - b.Y) * k),
            };
#endif
        }

#if !REVIT2023_OR_GREATER
        /// <summary>
        /// The model point a viewport's box is centred on: the middle of the
        /// view's crop region, else of the extents of what the view shows.
        /// Null when it shows nothing.
        /// </summary>
        private static XYZ ViewCentre(Document doc, View view)
        {
            XYZ r = view.RightDirection, u = view.UpDirection, o = view.Origin;
            if (view.CropBoxActive)
            {
                BoundingBoxXYZ cb = view.CropBox;
                return cb.Transform.OfPoint((cb.Min + cb.Max) / 2);
            }
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (Element el in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
            {
                BoundingBoxXYZ bb;
                try { bb = el.get_BoundingBox(view); }
                catch (Exception) { continue; }
                if (bb == null) continue;
                foreach (double x in new[] { bb.Min.X, bb.Max.X })
                    foreach (double y in new[] { bb.Min.Y, bb.Max.Y })
                        foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
                        {
                            XYZ q = bb.Transform.OfPoint(new XYZ(x, y, z)) - o;
                            double a = q.DotProduct(r), v = q.DotProduct(u);
                            x0 = Math.Min(x0, a); x1 = Math.Max(x1, a);
                            y0 = Math.Min(y0, v); y1 = Math.Max(y1, v);
                        }
            }
            if (x0 > x1) return null;
            return o + r * ((x0 + x1) / 2) + u * ((y0 + y1) / 2);
        }
#endif

        // ------------------------------------------------------------------ the tag on what is drawn

        private static readonly Guid SchemaGuid = new Guid("cd36836e-5d1b-4a6c-8d4c-52410dd50252");
        private const string TagField = "Markup";

        private static Schema MarkupSchema()
        {
            Schema s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("PRoWMarkup");
            b.SetDocumentation("The PRoW markup (S-0031/16) a PRoW Bridge element was drawn from.");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetVendorId("GLNT");
            b.AddSimpleField(TagField, typeof(string));
            return b.Finish();
        }

        public static void Tag(Element el, string markup)
        {
            if (el == null) return;
            try
            {
                var en = new Entity(MarkupSchema());
                en.Set<string>(TagField, markup ?? "");
                el.SetEntity(en);
            }
            catch (Exception)
            {
            }
        }

        public static string TagOf(Element el)
        {
            try
            {
                Entity en = el.GetEntity(MarkupSchema());
                return en != null && en.IsValid() ? en.Get<string>(TagField) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Everything this panel drew, anywhere in the model: the elements
        /// that carry a markup's tag. Only what the drawer tags is looked at
        /// - detail lines, filled regions, text notes, dimensions - so that
        /// a large model is read quickly; whatever else gets a tag one day
        /// has to be named here too.
        /// </summary>
        public static List<Element> Tagged(Document doc)
        {
            try
            {
                if (Schema.Lookup(SchemaGuid) == null) return new List<Element>();        // nothing was ever drawn in a model open here
                var tagged = new ExtensibleStorageFilter(SchemaGuid);
                try
                {
                    var kinds = new ElementMulticlassFilter(new List<Type>
                    {
                        typeof(CurveElement), typeof(FilledRegion), typeof(TextNote), typeof(Dimension),
                    });
                    return new FilteredElementCollector(doc).WherePasses(kinds).WherePasses(tagged).ToElements().ToList();
                }
                catch (Exception)
                {
                    return new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(tagged).ToElements().ToList();
                }
            }
            catch (Exception)
            {
                return new List<Element>();
            }
        }

        /// <summary>What was drawn in a view from one markup.</summary>
        public static List<ElementId> DrawnFrom(Document doc, View view, string markup)
        {
            var res = new List<ElementId>();
            try
            {
                if (Schema.Lookup(SchemaGuid) == null || view == null) return res;
                foreach (Element el in new FilteredElementCollector(doc).OwnedByView(view.Id).WherePasses(new ExtensibleStorageFilter(SchemaGuid)))
                    if (TagOf(el) == markup) res.Add(el.Id);
            }
            catch (Exception)
            {
            }
            return res;
        }

        /// <summary>The markups something is drawn from in a view.</summary>
        public static HashSet<string> TagsIn(Document doc, View view)
        {
            var res = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (Schema.Lookup(SchemaGuid) == null) return res;
                foreach (Element el in new FilteredElementCollector(doc).OwnedByView(view.Id).WherePasses(new ExtensibleStorageFilter(SchemaGuid)))
                {
                    string t = TagOf(el);
                    if (!string.IsNullOrEmpty(t)) res.Add(t);
                }
            }
            catch (Exception)
            {
            }
            return res;
        }

        /// <summary>
        /// The notes copied in from other drawings (the safety box, the piling
        /// notes) a sheet has already without this panel: their words are in
        /// a text on the sheet that it did not draw, or in a view placed on
        /// the sheet - a legend, a drafting view. The markups' ids.
        /// </summary>
        public static HashSet<string> OnSheetAlready(Document doc, ViewSheet sheet, IEnumerable<Prow.Element> elements)
        {
            var res = new HashSet<string>(StringComparer.Ordinal);
            List<Prow.Element> notes = elements.Where(e => e.Notes.Count > 0 && Prow.ZoneOf(e) == Prow.Zone.Sheet).ToList();
            if (sheet == null || sheet.IsPlaceholder || notes.Count == 0) return res;
            var texts = new List<string>();
            try
            {
                texts.AddRange(TextNotesIn(doc, sheet).Where(t => TagOf(t) == null).Select(t => t.Text));
                foreach (ElementId id in sheet.GetAllPlacedViews())
                {
                    var placed = doc.GetElement(id) as View;
                    if (placed != null) texts.AddRange(TextNotesIn(doc, placed).Select(t => t.Text));
                }
            }
            catch (Exception)
            {
            }
            foreach (Prow.Element e in notes)
                if (ProwPlan.AlreadyThere(e, texts)) res.Add(e.Id);
            return res;
        }

        private static List<TextNote> TextNotesIn(Document doc, View view)
        {
            return new FilteredElementCollector(doc).OwnedByView(view.Id).OfClass(typeof(TextNote)).Cast<TextNote>().ToList();
        }

        /// <summary>Delete what was drawn in a view from these markups before; how many elements went.</summary>
        public static int DeleteDrawn(Document doc, View view, ICollection<string> markups)
        {
            var ids = new List<ElementId>();
            IEnumerable<Element> tagged;
            try
            {
                tagged = new FilteredElementCollector(doc).OwnedByView(view.Id)
                    .WherePasses(new ExtensibleStorageFilter(SchemaGuid)).ToElements();
            }
            catch (Exception)
            {
                return 0;
            }
            foreach (Element el in tagged)
            {
                string t = TagOf(el);
                if (t != null && markups.Contains(t)) ids.Add(el.Id);
            }
            if (ids.Count == 0) return 0;
            int n = 0;
            foreach (ElementId id in ids)
            {
                try
                {
                    if (doc.GetElement(id) == null) continue;     // a dimension goes with its lines
                    doc.Delete(id);
                    n++;
                }
                catch (Exception)
                {
                }
            }
            return n;
        }

        // ------------------------------------------------------------------ the types picked

        public const string SETTINGS_TEXT_TYPE = "prow_text_type";
        public const string SETTINGS_HATCH_TYPE = "prow_region_type";
        public const string SETTINGS_MASK_TYPE = "prow_mask_type";
        public const string SETTINGS_FILL_TYPE = "prow_fill_type";

        /// <summary>The types the markups take, by name: "" for PRoW's own.</summary>
        public sealed class TypePicks
        {
            /// <summary>Every note's text type; "" for one of PRoW's own per markup text size.</summary>
            public string Text = "";
            /// <summary>Filled region types: the hatches ("" the model's default), the white boxes ("" PRoW Mask), the small solid fills ("" solid black).</summary>
            public string Hatch = "", Mask = "", Solid = "";
        }

        /// <summary>The model's text types, by name.</summary>
        public static List<string> TextTypeNames(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                .Select(t => t.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The model's filled region types, by name.</summary>
        public static List<string> RegionTypeNames(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>()
                .Select(t => t.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// The types to start the dialog at: those picked last time, else
        /// "General Notes - (Opaque)" for the text and "White" for the hatches
        /// and white boxes where the model has them, else PRoW's own.
        /// </summary>
        public static TypePicks LoadPicks(JObj settings, List<string> texts, List<string> regions)
        {
            Func<string, string> remembered = key => settings != null && settings.ContainsKey(key) ? Py.Str(settings.Get(key) ?? "") : null;
            return new TypePicks
            {
                Text = Prow.PickType(remembered(SETTINGS_TEXT_TYPE), Prow.PreferredTextType, texts),
                Hatch = Prow.PickType(remembered(SETTINGS_HATCH_TYPE), Prow.PreferredRegionType, regions),
                Mask = Prow.PickType(remembered(SETTINGS_MASK_TYPE), Prow.PreferredRegionType, regions),
                Solid = Prow.PickType(remembered(SETTINGS_FILL_TYPE), null, regions),
            };
        }

        public static void SavePicks(JObj settings, TypePicks p)
        {
            if (settings == null || p == null) return;
            settings[SETTINGS_TEXT_TYPE] = p.Text ?? "";
            settings[SETTINGS_HATCH_TYPE] = p.Hatch ?? "";
            settings[SETTINGS_MASK_TYPE] = p.Mask ?? "";
            settings[SETTINGS_FILL_TYPE] = p.Solid ?? "";
        }

        // ------------------------------------------------------------------ styles and types

        /// <summary>The line styles, text types and region types the markups are drawn with.</summary>
        public sealed class Kit
        {
            public readonly Document Doc;
            public readonly double ShortCurve;
            private readonly Dictionary<ProwPlan.LineKind, GraphicsStyle> _lines = new Dictionary<ProwPlan.LineKind, GraphicsStyle>();
            public GraphicsStyle Invisible { get; private set; }
            private readonly Dictionary<string, ElementId> _textTypes = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            private ElementId _regionType, _solidType, _maskType, _arrowhead;
            public readonly List<string> TypesMade = new List<string>();

            /// <summary>The text type every note takes; null for one of PRoW's own per markup text size.</summary>
            public ElementId FixedText;

            /// <summary>The filled region types chosen for hatches, the white boxes and the small solid fills; null for PRoW's own.</summary>
            public ElementId HatchChoice, MaskChoice, SolidChoice;

            /// <summary>
            /// The filled region type of a region type of the markups
            /// (Prow.RegionType.Id), where every hatch has a type of its own
            /// (ProwHatches, the PRoW Bridge window). Null, as it always was:
            /// every hatch takes the one type of RegionType. Where it answers
            /// null for a type, that one does too.
            /// </summary>
            public Func<string, ElementId> OwnHatch;

            /// <summary>The filled region type a hatched or coloured region takes.</summary>
            public ElementId HatchFor(string regionType)
            {
                if (OwnHatch != null && regionType != null)
                {
                    try
                    {
                        ElementId own = OwnHatch(regionType);
                        if (own != null && !own.Equals(ElementId.InvalidElementId)) return own;
                    }
                    catch (Exception)
                    {
                    }
                }
                return RegionType;
            }

            private readonly Dictionary<long, double> _sizes = new Dictionary<long, double>();

            /// <summary>The types picked in a dialog, by name ("" or a name the model lacks: PRoW's own).</summary>
            public void Choose(TypePicks picks)
            {
                if (picks == null) return;
                FixedText = TypeId<TextNoteType>(picks.Text);
                HatchChoice = TypeId<FilledRegionType>(picks.Hatch);
                MaskChoice = TypeId<FilledRegionType>(picks.Mask);
                SolidChoice = TypeId<FilledRegionType>(picks.Solid);
            }

            private ElementId TypeId<T>(string name) where T : ElementType
            {
                if (string.IsNullOrEmpty(name)) return null;
                T t = new FilteredElementCollector(Doc).OfClass(typeof(T)).Cast<T>().FirstOrDefault(x => x.Name == name);
                return t != null ? t.Id : null;
            }

            /// <summary>How tall a text type's letters are on paper (mm): its Text Size; the fallback where it has none.</summary>
            public double SizeMm(ElementId type, double fallback)
            {
                long k = RevitUtil.IdValue(type);
                double mm;
                if (_sizes.TryGetValue(k, out mm)) return mm;
                mm = fallback;
                try
                {
                    Parameter p = Doc.GetElement(type).get_Parameter(BuiltInParameter.TEXT_SIZE);
                    if (p != null && p.AsDouble() > 0) mm = p.AsDouble() * Prow.MmPerFoot;
                }
                catch (Exception)
                {
                }
                _sizes[k] = mm;
                return mm;
            }

            public Kit(Document doc)
            {
                Doc = doc;
                double tol = 0.0026;
                try { tol = doc.Application.ShortCurveTolerance; } catch (Exception) { }
                ShortCurve = tol;
                ReadLineStyles();
            }

            private void ReadLineStyles()
            {
                var subs = new List<Category>();
                try
                {
                    foreach (Category c in Doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines).SubCategories) subs.Add(c);
                }
                catch (Exception)
                {
                }
                Func<BuiltInCategory, string[], GraphicsStyle> find = (bic, names) =>
                {
                    var id = new ElementId(bic);
                    Category c = subs.FirstOrDefault(x => x.Id.Equals(id));
                    foreach (string n in names)
                        if (c == null) c = subs.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
                    try { return c != null ? c.GetGraphicsStyle(GraphicsStyleType.Projection) : null; }
                    catch (Exception) { return null; }
                };
                GraphicsStyle thin = find(BuiltInCategory.OST_CurvesThinLines, new[] { "Thin Lines" });
                GraphicsStyle lines = find(BuiltInCategory.OST_GenericLines, new[] { "Lines" });
                thin = thin ?? lines;
                _lines[ProwPlan.LineKind.Thin] = thin;
                _lines[ProwPlan.LineKind.Medium] = find(BuiltInCategory.OST_CurvesMediumLines, new[] { "Medium Lines" }) ?? thin;
                _lines[ProwPlan.LineKind.Wide] = find(BuiltInCategory.OST_CurvesWideLines, new[] { "Wide Lines" }) ?? thin;
                _lines[ProwPlan.LineKind.Hidden] = find(BuiltInCategory.OST_LinesHiddenLines, new[] { "Hidden Lines", "<Hidden>" }) ?? thin;
                _lines[ProwPlan.LineKind.Centre] = find(BuiltInCategory.OST_CenterLines, new[] { "<Centerline>", "Center Lines", "Centre Lines" }) ?? thin;
                Invisible = find(BuiltInCategory.OST_InvisibleLines, new[] { "<Invisible lines>" });
            }

            public GraphicsStyle Line(ProwPlan.LineKind kind)
            {
                GraphicsStyle gs;
                return _lines.TryGetValue(kind, out gs) ? gs : null;
            }

            public GraphicsStyle Thin { get { return Line(ProwPlan.LineKind.Thin); } }

            // ---------------------------------------------------- text

            /// <summary>
            /// The text type for a markup text size: the one chosen for every
            /// note, else PRoW's own for the size - found by its name, else
            /// made black Arial from the default type. <paramref name="own"/>:
            /// PRoW's own for the size even where one is chosen for every
            /// note (the cells of a table, ProwPlan.TextOp.OwnType).
            /// </summary>
            public ElementId TextType(ProwPlan.TextType t, bool own = false)
            {
                if (FixedText != null && !own) return FixedText;
                string name = t.Name;
                ElementId id;
                if (_textTypes.TryGetValue(name, out id)) return id;
                TextNoteType have = new FilteredElementCollector(Doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                    .FirstOrDefault(x => x.Name == name);
                if (have != null)
                {
                    _textTypes[name] = have.Id;        // made before: left as the user styled it
                    return have.Id;
                }
                TextNoteType baseType = Doc.GetElement(Doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType
                                        ?? new FilteredElementCollector(Doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().First();
                var nt = (TextNoteType)baseType.Duplicate(name);
                Set(nt, BuiltInParameter.TEXT_FONT, "Arial");
                Set(nt, BuiltInParameter.TEXT_SIZE, t.SizeMm / Prow.MmPerFoot);
                Set(nt, BuiltInParameter.TEXT_WIDTH_SCALE, t.WidthFactor);
                Set(nt, BuiltInParameter.TEXT_STYLE_BOLD, t.Bold ? 1 : 0);
                Set(nt, BuiltInParameter.TEXT_STYLE_ITALIC, 0);
                Set(nt, BuiltInParameter.TEXT_STYLE_UNDERLINE, 0);
                Set(nt, BuiltInParameter.LINE_COLOR, 0);
                Set(nt, BuiltInParameter.TEXT_BACKGROUND, t.Opaque ? 0 : 1);
                Set(nt, BuiltInParameter.TEXT_BOX_VISIBILITY, t.Framed ? 1 : 0);
                Set(nt, BuiltInParameter.LEADER_OFFSET_SHEET, BORDER_OFFSET_MM / Prow.MmPerFoot);
                try
                {
                    Parameter head = nt.get_Parameter(BuiltInParameter.LEADER_ARROWHEAD);
                    if (head != null && !head.IsReadOnly &&
                        (head.AsElementId() == null || head.AsElementId().Equals(ElementId.InvalidElementId)))
                    {
                        ElementId a = Arrowhead();
                        if (!a.Equals(ElementId.InvalidElementId)) head.Set(a);
                    }
                }
                catch (Exception)
                {
                }
                _textTypes[name] = nt.Id;
                TypesMade.Add(name);
                return nt.Id;
            }

            /// <summary>A filled arrowhead type for leaders that have none.</summary>
            private ElementId Arrowhead()
            {
                if (_arrowhead != null) return _arrowhead;
                _arrowhead = ElementId.InvalidElementId;
                try
                {
                    List<ElementType> heads = new FilteredElementCollector(Doc).OfClass(typeof(ElementType)).Cast<ElementType>()
                        .Where(t => t.get_Parameter(BuiltInParameter.ARROW_TYPE) != null).ToList();
                    Func<ElementType, int> rank = t =>
                    {
                        string n = t.Name ?? "";
                        bool arrow = n.IndexOf("Arrow", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool filled = n.IndexOf("Filled", StringComparison.OrdinalIgnoreCase) >= 0;
                        return arrow && filled ? 0 : arrow ? 1 : 2;
                    };
                    ElementType best = heads.OrderBy(rank).ThenBy(t => t.Name, StringComparer.Ordinal).FirstOrDefault();
                    if (best != null) _arrowhead = best.Id;
                }
                catch (Exception)
                {
                }
                return _arrowhead;
            }

            // ---------------------------------------------------- regions

            /// <summary>The filled region type the hatches take: the one chosen, else the model's default.</summary>
            public ElementId RegionType { get { return HatchChoice ?? DefaultRegionType; } }

            /// <summary>The model's default filled region type.</summary>
            public ElementId DefaultRegionType
            {
                get
                {
                    if (_regionType != null) return _regionType;
                    ElementId id = Doc.GetDefaultElementTypeId(ElementTypeGroup.FilledRegionType);
                    if (id == null || id.Equals(ElementId.InvalidElementId) || !(Doc.GetElement(id) is FilledRegionType))
                    {
                        FilledRegionType any = new FilteredElementCollector(Doc).OfClass(typeof(FilledRegionType))
                            .Cast<FilledRegionType>().FirstOrDefault(t => !t.IsMasking);
                        id = any != null ? any.Id : ElementId.InvalidElementId;
                    }
                    _regionType = id;
                    return id;
                }
            }

            /// <summary>The small solid fills (dots, bullets): the type chosen, else solid black - the model's own where it has one.</summary>
            public ElementId SolidType { get { return SolidChoice ?? BlackSolid; } }

            /// <summary>Solid black: the model's own type where it has one, else "PRoW Solid Black", made on first use.</summary>
            public ElementId BlackSolid
            {
                get
                {
                    if (_solidType != null) return _solidType;
                    ElementId solid = SolidPattern();
                    FilledRegionType have = new FilteredElementCollector(Doc).OfClass(typeof(FilledRegionType))
                        .Cast<FilledRegionType>()
                        .Where(t => !t.IsMasking && solid != null && t.ForegroundPatternId.Equals(solid) && IsBlack(t.ForegroundPatternColor))
                        .OrderBy(t => t.Name.IndexOf("Solid", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1)
                        .FirstOrDefault();
                    _solidType = have != null ? have.Id : MakeRegionType("PRoW Solid Black", solid, new Color(0, 0, 0), false);
                    return _solidType;
                }
            }

            /// <summary>The white boxes the markups hide things behind: the type chosen, else white and masking ("PRoW Mask").</summary>
            public ElementId MaskType
            {
                get
                {
                    if (MaskChoice != null) return MaskChoice;
                    if (_maskType != null) return _maskType;
                    FilledRegionType have = new FilteredElementCollector(Doc).OfClass(typeof(FilledRegionType))
                        .Cast<FilledRegionType>().FirstOrDefault(t => t.Name == "PRoW Mask");
                    _maskType = have != null ? have.Id : MakeRegionType("PRoW Mask", SolidPattern(), new Color(255, 255, 255), true);
                    return _maskType;
                }
            }

            private static bool IsBlack(Color c)
            {
                try { return c != null && c.IsValid && c.Red == 0 && c.Green == 0 && c.Blue == 0; }
                catch (Exception) { return false; }
            }

            /// <summary>The model's solid drafting fill pattern; null where it has none.</summary>
            public ElementId SolidFill { get { return SolidPattern(); } }

            private ElementId SolidPattern()
            {
                FillPatternElement fp = new FilteredElementCollector(Doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                    .FirstOrDefault(f =>
                    {
                        try
                        {
                            FillPattern p = f.GetFillPattern();
                            return p.IsSolidFill && p.Target == FillPatternTarget.Drafting;
                        }
                        catch (Exception)
                        {
                            return false;
                        }
                    });
                return fp != null ? fp.Id : null;
            }

            private ElementId MakeRegionType(string name, ElementId solid, Color colour, bool masking)
            {
                var baseType = Doc.GetElement(DefaultRegionType) as FilledRegionType;
                if (baseType == null || solid == null) return DefaultRegionType;
                try
                {
                    var t = (FilledRegionType)baseType.Duplicate(name);
                    t.ForegroundPatternId = solid;
                    t.ForegroundPatternColor = colour;
                    try { t.BackgroundPatternId = ElementId.InvalidElementId; } catch (Exception) { }
                    if (masking)
                    {
                        try { t.IsMasking = true; } catch (Exception) { }
                    }
                    TypesMade.Add(name);
                    return t.Id;
                }
                catch (Exception)
                {
                    return DefaultRegionType;
                }
            }

            private static void Set(Element el, BuiltInParameter bip, object value)
            {
                try
                {
                    Parameter p = el.get_Parameter(bip);
                    if (p == null || p.IsReadOnly) return;
                    switch (p.StorageType)
                    {
                        case StorageType.String: p.Set(Convert.ToString(value)); break;
                        case StorageType.Double: p.Set(Convert.ToDouble(value)); break;
                        case StorageType.Integer: p.Set(Convert.ToInt32(value)); break;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>What was drawn, what was not and why.</summary>
        public sealed class Tally
        {
            public readonly Dictionary<string, int> Made = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> Failed = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> LeftOut = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly List<string> Problems = new List<string>();
            public int Replaced;

            /// <summary>For the PRoW Bridge window: the first thing that went wrong with a markup, by its id, in words.</summary>
            public readonly Dictionary<string, string> Reasons = new Dictionary<string, string>(StringComparer.Ordinal);

            /// <summary>For the window as well: what came out otherwise than on the markups and is worth a look.</summary>
            public readonly List<string> Remarks = new List<string>();

            public void Add(Dictionary<string, int> d, string what, int n = 1) { d[what] = Py.Get(d, what, 0) + n; }

            public void Fail(string what, string markup, Exception ex)
            {
                Add(Failed, what);
                if (Problems.Count < 40)
                    Problems.Add(Py.Fmt("{0} {1}: {2}", markup, what.ToLowerInvariant(), ex != null ? ex.Message.Trim() : "not drawn"));
                Note(markup, Why(what, ex));
            }

            /// <summary>Keep why a markup did not come out (the first reason stands).</summary>
            public void Note(string markup, string why)
            {
                if (markup != null && !string.IsNullOrEmpty(why) && !Reasons.ContainsKey(markup)) Reasons[markup] = why;
            }

            /// <summary>"Revit would not make its hatch", with Revit's own words after it where it gave any.</summary>
            private static string Why(string what, Exception ex)
            {
                string piece;
                switch (what)
                {
                    case "Text notes": piece = "make its text"; break;
                    case "Lists": piece = "write its text as a list"; break;
                    case "Leaders": piece = "make a leader of it"; break;
                    case "Dimensions": piece = "make its dimension"; break;
                    case "Regions": piece = "make its hatch"; break;
                    case "Solid fills": piece = "make a solid fill of it"; break;
                    case "Masks": piece = "make the white box behind it"; break;
                    case "Arcs": piece = "draw an arc of it"; break;
                    case "Ellipses": piece = "draw a circle of it"; break;
                    default: piece = "draw its lines"; break;
                }
                string says = ex != null ? (ex.Message ?? "").Trim().Split('\n')[0].Trim() : "";
                if (says.Length > 160) says = says.Substring(0, 160).TrimEnd() + "…";
                return "Revit would not " + piece + (says.Length > 0 ? " (Revit says: " + says.TrimEnd('.') + ")" : "");
            }

            public int Count(string what) { return Py.Get(Made, what, 0); }

            public static readonly string[] Order =
            {
                "Text notes", "Lists", "Leaders", "Dimensions", "Dimensions drawn as lines", "Lines", "Arcs", "Ellipses", "Regions",
                "Solid fills", "Masks",
            };
        }

        /// <summary>Draws planned markups into one view.</summary>
        public sealed class Drawer
        {
            private readonly Document _doc;
            private readonly View _view;
            private readonly Mapper _map;
            private readonly Kit _kit;
            private readonly Prow.Styles _styles;
            public readonly Tally Tally;
            private readonly List<(TextNote Note, ProwPlan.TextOp Op, string Key)> _leaders = new List<(TextNote, ProwPlan.TextOp, string)>();
            private int _plainLetters;
            private string _plainWhy;
            private readonly List<PendingDim> _dims = new List<PendingDim>();
            private readonly List<(TextNote Note, ProwPlan.TextOp Op, double CapMm, string Key)> _roomy =
                new List<(TextNote, ProwPlan.TextOp, double, string)>();

            /// <summary>A dimension with a number on the markup, settled once Revit has measured it.</summary>
            private sealed class PendingDim
            {
                public Dimension Dim;
                public ProwPlan.DimOp Op;
                public Prow.Element Element;
                public Prow.ViewDef View;
                public string Key;
                public List<ElementId> Made;
            }

            public Drawer(Document doc, View view, Mapper map, Kit kit, Prow.Styles styles, Tally tally)
            {
                _doc = doc;
                _view = view;
                _map = map;
                _kit = kit;
                _styles = styles;
                Tally = tally ?? new Tally();
            }

            /// <summary>The markups handed to Revit by DrawSheet, in order: their ids.</summary>
            public readonly List<string> Tried = new List<string>();

            /// <summary>
            /// The chosen markups of one sheet: every element the options
            /// want (ProwPlan.FateOf - the rule the PRoW Bridge window counts
            /// by as well), standalone arrows as leaders of the text they
            /// start at (or as lines where no text is near), in the markups'
            /// own order. <paramref name="there"/>: markups that are drawn
            /// already and are passed over without a word; null for none.
            /// </summary>
            public void DrawSheet(Prow.SheetDef sheet, Func<Prow.Element, bool> chosen, ProwPlan.Options o,
                                  Func<Prow.Element, bool> there = null)
            {
                List<ProwPlan.ArrowLink> links = ProwPlan.LinkArrows(sheet, o);
                var noteOf = new Dictionary<Prow.Element, Prow.Element>();
                foreach (ProwPlan.ArrowLink l in links)
                    if (l.Text != null) noteOf[l.Arrow] = l.Text;
                foreach (Prow.Element e in sheet.Elements)
                {
                    if (!chosen(e)) continue;
                    Prow.Element note;
                    switch (ProwPlan.FateOf(e, o, noteOf, out note))
                    {
                        case ProwPlan.Fate.Nothing:
                            Tally.Add(Tally.LeftOut, e.Replaced ? "Pictures and marks the redrawn details replace" : "Pasted pictures");
                            break;
                        case ProwPlan.Fate.Leader:      // drawn with its note
                            if (!chosen(note) || !ProwPlan.Wanted(note, o)) Tally.Add(Tally.LeftOut, "Arrows of notes not drawn");
                            break;
                        case ProwPlan.Fate.Out:
                            Tally.Add(Tally.LeftOut, e.ViewTitle ? "View titles" : e.Category == "sketch" ? "Sketches" :
                                                     e.Category == "snapshot" ? "Snapshots" : "Markups the set leaves out");
                            break;
                        default:
                            if (there != null && there(e)) break;
                            Tried.Add(e.Id);
                            Draw(ProwPlan.Build(e, _styles, e.Category == "arrow" ? null : links), sheet.View(e.ViewId));
                            break;
                    }
                }
            }

            /// <summary>One element's plan: masks, regions, lines, ellipses, arcs, notes, dimensions.</summary>
            public void Draw(ProwPlan.ElementPlan plan, Prow.ViewDef pview)
            {
                string key = plan.Element.Id;
                foreach (ProwPlan.RegionOp r in plan.Masks) Region(r, key);
                foreach (ProwPlan.RegionOp r in plan.Regions) Region(r, key);
                foreach (ProwPlan.CurveOp c in plan.Curves) Curve(c, key);
                foreach (ProwPlan.EllipseOp el in plan.Ellipses) Ellipse(el, key);
                foreach (ProwPlan.ArcOp a in plan.Arcs) Arc(a, key);
                foreach (ProwPlan.TextOp t in plan.Texts) Text(t, key);
                foreach (ProwPlan.DimOp d in plan.Dims) Dim(d, plan.Element, pview, key);
            }

            /// <summary>
            /// What needs Revit to have placed and measured what was drawn:
            /// the figures of the dimensions, whether the wrapped notes fit
            /// their places, then the leaders of the notes.
            /// </summary>
            public void Finish()
            {
                FinishDimensions();
                FinishRoom();
                FinishLeaders();
                FinishLetters();
            }

            /// <summary>
            /// The notes Revit would not give their italics or their letters
            /// set low or high (the footnotes and symbols of a schedule):
            /// they read the same in ordinary letters, so it is said once.
            /// </summary>
            private void FinishLetters()
            {
                if (_plainLetters == 0) return;
                Remark(Py.Fmt("{0} in ordinary letters, without {1} italics or {1} small letters set low or high - {2}",
                              _plainLetters == 1 ? "1 note is" : _plainLetters.ToString(System.Globalization.CultureInfo.InvariantCulture) + " notes are",
                              _plainLetters == 1 ? "its" : "their", _plainWhy));
                _plainLetters = 0;
                _plainWhy = null;
            }

            /// <summary>
            /// The wrapped notes that came out taller than their place in the
            /// text type they got: without the empty lines between their
            /// paragraphs; and what is too tall even so is reported.
            /// </summary>
            private void FinishRoom()
            {
                if (_roomy.Count == 0) return;
                try { _doc.Regenerate(); } catch (Exception) { }
                foreach (var item in _roomy)
                {
                    try
                    {
                        double over = Over(item.Note, item.Op, item.CapMm);
                        if (over <= 0) continue;
                        List<ProwPlan.Para> close = item.Op.Paras.Where(p => !p.Blank).ToList();
                        if (close.Count < item.Op.Paras.Count)
                        {
                            string why = Format(item.Note, close, new FormattedText(ProwPlan.ListText(close)));
                            if (why != null) item.Note.Text = ProwPlan.PlainText(close);
                            _doc.Regenerate();
                            over = Over(item.Note, item.Op, item.CapMm);
                            if (over <= 0)
                            {
                                Remark(Py.Fmt("{0}: the empty lines between its paragraphs were left out, so that it fits its place", item.Key));
                                continue;
                            }
                        }
                        Remark(Py.Fmt("{0}: {1} mm taller than its place in this text type - a smaller type, or a wider note, fits it",
                                      item.Key, Math.Ceiling(over)));
                    }
                    catch (Exception ex)
                    {
                        Tally.Fail("Text notes", item.Key, ex);
                    }
                }
                _roomy.Clear();
            }

            private static double Over(TextNote note, ProwPlan.TextOp op, double capMm)
            {
                return ProwPlan.TooTall(op, note.Height * Prow.MmPerFoot, capMm);
            }

            private void Remark(string what)
            {
                if (Tally.Problems.Count < 40) Tally.Problems.Add(what);
                if (Tally.Remarks.Count < 200) Tally.Remarks.Add(what);
            }

            /// <summary>
            /// A dimension with a number on the markup shows Revit's measurement
            /// where Revit writes the same number, else the markup's figure;
            /// where Revit takes no number in its place, the dimension is drawn
            /// as the markup draws it.
            /// </summary>
            private void FinishDimensions()
            {
                if (_dims.Count == 0) return;
                try { _doc.Regenerate(); } catch (Exception) { }
                List<PendingDim> dims = _dims.ToList();
                _dims.Clear();
                foreach (PendingDim p in dims)
                {
                    string shown = null;
                    try { shown = p.Dim.ValueString; } catch (Exception) { }
                    string figure = ProwPlan.DimOverride(p.Op, _map.Scale, p.View != null ? p.View.Measure : null, shown);
                    if (figure == null) continue;
                    try
                    {
                        p.Dim.ValueOverride = figure;
                    }
                    catch (Exception ex)
                    {
                        try { _doc.Delete(p.Made); } catch (Exception) { }
                        Tally.Add(Tally.Made, "Dimensions", -1);
                        DrawnInstead(p.Element, p.View, p.Key, ex);
                    }
                }
            }

            /// <summary>The leaders, once the notes they hang from are in place.</summary>
            private void FinishLeaders()
            {
                if (_leaders.Count == 0) return;
                try { _doc.Regenerate(); } catch (Exception) { }
                foreach (var item in _leaders)
                {
                    foreach (ProwPlan.LeaderOp l in item.Op.Leaders)
                    {
                        try
                        {
                            Leader ld = item.Note.AddLeader(l.Left ? TextNoteLeaderTypes.TNLT_STRAIGHT_L : TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                            ld.End = _map.At(l.Tip);
                            // a straight one: Revit gives every leader a bend, which goes where it leaves the note
                            try { ld.Elbow = l.Elbow.HasValue ? _map.At(l.Elbow.Value) : ld.Anchor; }
                            catch (Exception) { }
                            Tally.Add(Tally.Made, "Leaders");
                        }
                        catch (Exception ex)
                        {
                            Tally.Fail("Leaders", item.Key, ex);
                        }
                    }
                }
                _leaders.Clear();
            }

            // ---------------------------------------------------- pieces

            private const string TooSmall = "It is too small for Revit to draw at this scale";

            /// <summary>Paper points in the view, without the steps Revit finds too short.</summary>
            private List<XYZ> Model(IEnumerable<P> pts, bool closed)
            {
                double min = _kit.ShortCurve * 1.05;
                var res = new List<XYZ>();
                foreach (P p in pts)
                {
                    XYZ q = _map.At(p);
                    if (res.Count == 0 || q.DistanceTo(res[res.Count - 1]) >= min) res.Add(q);
                }
                if (closed)
                    while (res.Count > 2 && res[res.Count - 1].DistanceTo(res[0]) < min) res.RemoveAt(res.Count - 1);
                return res;
            }

            private DetailCurve NewCurve(Curve c, GraphicsStyle gs, string key)
            {
                DetailCurve dc = _doc.Create.NewDetailCurve(_view, c);
                if (gs != null)
                {
                    try { dc.LineStyle = gs; }
                    catch (Exception)
                    {
                        try { if (_kit.Thin != null) dc.LineStyle = _kit.Thin; } catch (Exception) { }
                    }
                }
                Tag(dc, key);
                return dc;
            }

            private void Curve(ProwPlan.CurveOp op, string key)
            {
                try
                {
                    List<XYZ> pts = Model(op.Points, op.Closed);
                    if (pts.Count < 2)
                    {
                        Tally.Add(Tally.LeftOut, "Lines too short for Revit");
                        Tally.Note(key, TooSmall);
                        return;
                    }
                    GraphicsStyle gs = _kit.Line(op.Kind);
                    if (op.Smooth && pts.Count >= 3)
                    {
                        try
                        {
                            Curve spline = NurbSpline.CreateCurve(HermiteSpline.Create(pts, op.Closed && pts.Count >= 3));
                            NewCurve(spline, gs, key);
                            Tally.Add(Tally.Made, "Lines");
                            return;
                        }
                        catch (Exception)
                        {
                            // straight pieces below
                        }
                    }
                    int n = pts.Count;
                    int segs = op.Closed && n >= 3 ? n : n - 1;
                    for (int i = 0; i < segs; i++)
                        NewCurve(Line.CreateBound(pts[i], pts[(i + 1) % n]), gs, key);
                    Tally.Add(Tally.Made, "Lines");
                }
                catch (Exception ex)
                {
                    Tally.Fail("Lines", key, ex);
                }
            }

            private void Ellipse(ProwPlan.EllipseOp op, string key)
            {
                try
                {
                    XYZ c = _map.At(op.Centre);
                    XYZ r = _map.Dir(op.Centre, new P(1, 0)), u = _map.Dir(op.Centre, new P(0, 1));
                    double k = _map.Scale / Prow.MmPerFoot;
                    double rx = op.Rx * k, ry = op.Ry * k;
                    if (Math.Min(rx, ry) < _kit.ShortCurve)
                    {
                        Tally.Add(Tally.LeftOut, "Lines too short for Revit");
                        Tally.Note(key, TooSmall);
                        return;
                    }
                    GraphicsStyle gs = _kit.Line(op.Kind);
                    if (Math.Abs(rx - ry) <= 1e-6 * Math.Max(rx, ry))
                    {
                        NewCurve(Autodesk.Revit.DB.Arc.Create(c, rx, 0, Math.PI, r, u), gs, key);
                        NewCurve(Autodesk.Revit.DB.Arc.Create(c, rx, Math.PI, 2 * Math.PI, r, u), gs, key);
                    }
                    else
                    {
                        NewCurve(Autodesk.Revit.DB.Ellipse.CreateCurve(c, rx, ry, r, u, 0, Math.PI), gs, key);
                        NewCurve(Autodesk.Revit.DB.Ellipse.CreateCurve(c, rx, ry, r, u, Math.PI, 2 * Math.PI), gs, key);
                    }
                    Tally.Add(Tally.Made, "Ellipses");
                }
                catch (Exception ex)
                {
                    Tally.Fail("Ellipses", key, ex);
                }
            }

            private void Arc(ProwPlan.ArcOp op, string key)
            {
                try
                {
                    Prow.Arc a = op.Arc;
                    double r = a.Radius * _map.Scale / Prow.MmPerFoot;
                    double from = a.FromDeg * Math.PI / 180, to = a.ToDeg * Math.PI / 180;
                    while (to <= from) to += 2 * Math.PI;
                    if (r * (to - from) < _kit.ShortCurve * 1.05)
                    {
                        Tally.Add(Tally.LeftOut, "Lines too short for Revit");
                        Tally.Note(key, TooSmall);
                        return;
                    }
                    GraphicsStyle gs = _kit.Line(op.Kind);
                    try
                    {
                        NewCurve(Autodesk.Revit.DB.Arc.Create(_map.At(a.Centre), r, from, to, _map.Dir(a.Centre, new P(1, 0)),
                                                              _map.Dir(a.Centre, new P(0, 1))), gs, key);
                    }
                    catch (Exception)
                    {
                        List<XYZ> pts = Model(a.Along(12), false);
                        if (pts.Count < 2) throw;
                        for (int i = 1; i < pts.Count; i++) NewCurve(Line.CreateBound(pts[i - 1], pts[i]), gs, key);
                    }
                    Tally.Add(Tally.Made, "Arcs");
                }
                catch (Exception ex)
                {
                    Tally.Fail("Arcs", key, ex);
                }
            }

            private CurveLoop Loop(IList<P> pts)
            {
                List<XYZ> m = Model(pts, true);
                if (m.Count < 3) return null;
                var cl = new CurveLoop();
                for (int i = 0; i < m.Count; i++) cl.Append(Line.CreateBound(m[i], m[(i + 1) % m.Count]));
                return cl;
            }

            private void Region(ProwPlan.RegionOp op, string key)
            {
                string what = op.Mask ? "Masks" : op.Solid ? "Solid fills" : "Regions";
                try
                {
                    var loops = new List<CurveLoop>();
                    foreach (List<P> lp in op.Loops)
                    {
                        CurveLoop cl = null;
                        try { cl = Loop(lp); } catch (Exception) { }
                        if (cl != null) loops.Add(cl);
                    }
                    if (loops.Count == 0)
                    {
                        Tally.Add(Tally.LeftOut, "Regions too small for Revit");
                        Tally.Note(key, TooSmall);
                        return;
                    }
                    ElementId type = op.Mask ? _kit.MaskType : op.Solid ? _kit.SolidType : _kit.HatchFor(op.Type);
                    var made = new List<FilledRegion>();
                    try
                    {
                        made.Add(FilledRegion.Create(_doc, type, _view.Id, loops));
                    }
                    catch (Exception)
                    {
                        if (loops.Count == 1) throw;
                        // loops that do not make one region (overlapping outlines): one region each
                        foreach (CurveLoop cl in loops)
                        {
                            try { made.Add(FilledRegion.Create(_doc, type, _view.Id, new List<CurveLoop> { cl })); }
                            catch (Exception) { }
                        }
                        if (made.Count == 0) throw;
                    }
                    GraphicsStyle edge = op.Boundary.HasValue ? _kit.Line(op.Boundary.Value) : _kit.Invisible;
                    foreach (FilledRegion fr in made)
                    {
                        if (edge != null)
                        {
                            try { fr.SetLineStyleId(edge.Id); } catch (Exception) { }
                        }
                        Tag(fr, key);
                    }
                    Tally.Add(Tally.Made, what);
                }
                catch (Exception ex)
                {
                    Tally.Fail(what, key, ex);
                }
            }

            private void Text(ProwPlan.TextOp op, string key)
            {
                try
                {
                    ElementId type = _kit.TextType(op.Type, op.OwnType);
                    // the note's capitals are as tall as its type's Text Size: the markup's, or the type chosen for all
                    double cap = _kit.FixedText != null && !op.OwnType ? _kit.SizeMm(type, op.CapHeightMm) : op.CapHeightMm;
                    double rot = op.RotationDeg * Math.PI / 180.0;
                    while (rot > Math.PI) rot -= 2 * Math.PI;
                    while (rot < -Math.PI) rot += 2 * Math.PI;
                    var up = new P(-Math.Sin(rot), Math.Cos(rot));
                    P anchor = op.CapTopLeft + up * (TEXT_TOP_GAP * cap);
                    var o = new TextNoteOptions(type)
                    {
                        HorizontalAlignment = op.Centred ? HorizontalTextAlignment.Center : HorizontalTextAlignment.Left,
                        VerticalAlignment = VerticalTextAlignment.Top,
                        Rotation = Turned(rot),
                        KeepRotatedTextReadable = false,
                    };
                    TextNote tn = op.WidthMm > 0
                        ? TextNote.Create(_doc, _view.Id, _map.At(anchor), WrapWidth(type, op.WidthMm), op.Text, o)
                        : TextNote.Create(_doc, _view.Id, _map.At(anchor), op.Text, o);
                    Tag(tn, key);
                    Tally.Add(Tally.Made, "Text notes");
                    // a table's cell in plain letters - its paragraphs its lines, wrapped nowhere - is done as it is made
                    bool asMade = op.Paras != null && op.WidthMm <= 0 && ProwPlan.PlainParagraphs(op.Paras);
                    if (op.Paras != null && !asMade)
                    {
                        string why = Format(tn, op.Paras, null);
                        if (why == null)
                        {
                            if (op.IsList) Tally.Add(Tally.Made, "Lists");
                        }
                        else
                        {
                            try { tn.Text = op.Plain; } catch (Exception) { }
                            if (op.IsList) Tally.Fail("Lists", key, new InvalidOperationException(why + "; kept as the markup writes it"));
                            else if (op.Paras.Any(p => p.Italic || p.Scripts != null))
                            {
                                // a table has many of these: counted here, said once (FinishLetters)
                                _plainLetters++;
                                _plainWhy = _plainWhy ?? why;
                            }
                            else Remark(Py.Fmt("{0}: a heading left without its bold or its underline - {1}", key, why));
                        }
                    }
                    if (op.RoomMm > 0) _roomy.Add((tn, op, cap, key));
                    if (op.Leaders.Count > 0) _leaders.Add((tn, op, key));
                }
                catch (Exception ex)
                {
                    Tally.Fail("Text notes", key, ex);
                }
            }

            /// <summary>A text's angle in the view: its own, and what the drawing is turned by in a view lined up with it.</summary>
            private double Turned(double rot)
            {
                if (_map.Turn == 0) return rot;
                double a = rot + _map.Turn;
                while (a > Math.PI) a -= 2 * Math.PI;
                while (a < -Math.PI) a += 2 * Math.PI;
                return a;
            }

            /// <summary>A note's width in feet, no less and no more than Revit takes for the text type.</summary>
            private double WrapWidth(ElementId type, double mm)
            {
                double w = mm / Prow.MmPerFoot;
                try
                {
                    w = Math.Max(TextElement.GetMinimumAllowedWidth(_doc, type), Math.Min(TextElement.GetMaximumAllowedWidth(_doc, type), w));
                }
                catch (Exception)
                {
                }
                return w;
            }

            /// <summary>
            /// A note's paragraphs as Revit's own: indented first (a
            /// sub-point's level), then numbered, lettered or bulleted, then
            /// started at the markup's number where a list starts at another
            /// than 1, then bold or underlined. Null when done; else why not.
            /// <paramref name="ft"/>: the text to format; null for the note's.
            /// </summary>
            private static string Format(TextNote tn, List<ProwPlan.Para> want, FormattedText ft)
            {
                try
                {
                    ft = ft ?? tn.GetFormattedText();
                    // Revit ends every text with a carriage return of its own
                    string all = ft.GetPlainText();
                    string[] paras = (all.EndsWith("\r", StringComparison.Ordinal) ? all.Substring(0, all.Length - 1) : all).Split('\r');
                    if (paras.Length != want.Count) return "Revit made the note's paragraphs otherwise";
                    var ranges = new TextRange[paras.Length];
                    int at = 0;
                    for (int i = 0; i < paras.Length; i++)
                    {
                        ranges[i] = new TextRange(at, Math.Max(1, paras[i].Length));
                        at += paras[i].Length + 1;
                    }
                    int deepest = ft.GetMaximumIndentLevel();
                    for (int i = 0; i < paras.Length; i++)
                        if (want[i].Level > 0) ft.SetIndentLevel(ranges[i], Math.Min(want[i].Level, deepest));
                    for (int i = 0; i < paras.Length; i++)
                    {
                        ListType lt = ListTypeOf(want[i].Kind);
                        if (lt != ListType.None) ft.SetListType(ranges[i], lt);
                    }
                    int[] starts = ProwPlan.ListStarts(want);
                    int lo = ft.GetMinimumListStartNumber(), hi = ft.GetMaximumListStartNumber();
                    for (int i = 0; i < paras.Length; i++)
                        if (starts[i] > 0) ft.SetListStartNumber(ranges[i], Math.Max(lo, Math.Min(hi, starts[i])));
                    for (int i = 0; i < paras.Length; i++)
                    {
                        if (want[i].Bold) ft.SetBoldStatus(ranges[i], true);
                        if (want[i].Underline) ft.SetUnderlineStatus(ranges[i], true);
                        if (want[i].Italic) ft.SetItalicStatus(ranges[i], true);
                        if (want[i].Scripts == null) continue;
                        // letters set low or high are counted from the paragraph's start: it has to be the one that was asked for
                        if (paras[i] != want[i].Text) return "Revit wrote a paragraph in other letters than it was given";
                        foreach (ProwPlan.Script s in want[i].Scripts)
                        {
                            var letters = new TextRange(ranges[i].Start + s.Start, s.Length);
                            if (s.High) ft.SetSuperscriptStatus(letters, true);
                            else ft.SetSubscriptStatus(letters, true);
                        }
                    }
                    tn.SetFormattedText(ft);
                    return null;
                }
                catch (Exception ex)
                {
                    return ex.Message.Trim();
                }
            }

            private static ListType ListTypeOf(ProwPlan.ListKind k)
            {
                switch (k)
                {
                    case ProwPlan.ListKind.Bullet: return ListType.Bullet;
                    case ProwPlan.ListKind.Numbers: return ListType.ArabicNumbers;
                    case ProwPlan.ListKind.LowerLetters: return ListType.LowerCaseLetters;
                    case ProwPlan.ListKind.UpperLetters: return ListType.UpperCaseLetters;
                    default: return ListType.None;
                }
            }

            /// <summary>
            /// A native dimension between two short invisible lines at the
            /// measured points, its line where the markup's is. Where its
            /// figure has to be the markup's and Revit will not take it, the
            /// dimension is drawn as the markup draws it instead.
            /// </summary>
            private void Dim(ProwPlan.DimOp d, Prow.Element e, Prow.ViewDef pview, string key)
            {
                var made = new List<ElementId>();
                try
                {
                    GraphicsStyle hide = _kit.Invisible ?? _kit.Thin;
                    double refLen = Math.Max(1.0, 2.0 * _kit.ShortCurve * Prow.MmPerFoot / Math.Max(_map.Scale, 1e-9));
                    DetailCurve r1 = NewCurve(Line.CreateBound(_map.At(d.P1), _map.At(d.P1 - d.Witness * refLen)), hide, key);
                    made.Add(r1.Id);
                    DetailCurve r2 = NewCurve(Line.CreateBound(_map.At(d.P2), _map.At(d.P2 - d.Witness * refLen)), hide, key);
                    made.Add(r2.Id);
                    P d1 = d.P1 + d.Witness * d.Offset;
                    P d2 = d.P2 + d.Witness * (d1 - d.P2).Dot(d.Witness);
                    var refs = new ReferenceArray();
                    refs.Append(r1.GeometryCurve.Reference);
                    refs.Append(r2.GeometryCurve.Reference);
                    Dimension dim = _doc.Create.NewDimension(_view, Line.CreateBound(_map.At(d1), _map.At(d2)), refs);
                    if (dim == null) throw new InvalidOperationException("Revit made no dimension");
                    made.Add(dim.Id);
                    Tag(dim, key);
                    if (ProwPlan.DimNumber(d.Text) == null)
                    {
                        // a word for a figure ("VARIES"), or none: Revit takes words
                        string words = ProwPlan.DimOverride(d, _map.Scale, pview != null ? pview.Measure : null);
                        if (words != null) dim.ValueOverride = words;
                    }
                    else
                    {
                        _dims.Add(new PendingDim { Dim = dim, Op = d, Element = e, View = pview, Key = key, Made = made });
                    }
                    Tally.Add(Tally.Made, "Dimensions");
                }
                catch (Exception ex)
                {
                    try { if (made.Count > 0) _doc.Delete(made); } catch (Exception) { }
                    DrawnInstead(e, pview, key, ex);
                }
            }

            /// <summary>A dimension as the markup draws it: its lines, arrowheads and figure.</summary>
            private void DrawnInstead(Prow.Element e, Prow.ViewDef pview, string key, Exception why)
            {
                ProwPlan.ElementPlan drawn = ProwPlan.Build(e, _styles, null, dimAsDrawn: true);
                if (drawn.Count == 0)
                {
                    Tally.Fail("Dimensions", key, why);
                    return;
                }
                Draw(drawn, pview);
                Tally.Add(Tally.Made, "Dimensions drawn as lines");
                if (Tally.Problems.Count < 40)
                    Tally.Problems.Add(Py.Fmt("{0} dimension drawn as lines: {1}", key, why != null ? why.Message.Trim() : "not made"));
                if (Tally.Remarks.Count < 200) Tally.Remarks.Add(Py.Fmt("{0}: its dimension is drawn as lines and a figure - Revit would not make a dimension there", key));
            }
        }

        // ------------------------------------------------------------------ drafting views

        /// <summary>The drafting view family type, or null when the model has none.</summary>
        public static ViewFamilyType DraftingType(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(t => t.ViewFamily == ViewFamily.Drafting);
        }

        /// <summary>A new drafting view named for a PRoW view, at its scale.</summary>
        public static ViewDrafting NewDraftingView(Document doc, ViewFamilyType type, Prow.ViewDef vd)
        {
            ViewDrafting v = ViewDrafting.Create(doc, type.Id);
            try
            {
                v.Name = vd.Name;
            }
            catch (Exception)
            {
                v.Name = vd.Name + " (PRoW)";       // the name is another kind of view's
            }
            try { v.Scale = vd.RevitScale; } catch (Exception) { }
            return v;
        }

        /// <summary>
        /// Paper to a drafting view made for a PRoW view: the view's corner
        /// at the view's origin, the drawing at the scale
        /// <see cref="Prow.ViewDef.MapScale"/> gives for the view's (the exact
        /// scale of the sketch while the view keeps the scale it was made
        /// with). A view built at another scale than it is sketched at is
        /// true to the model at any scale, larger or smaller than on the PDF
        /// about its middle (<see cref="Prow.ViewDef.DraftingOrigin"/>).
        /// </summary>
        public static Mapper DraftingMapper(View view, Prow.ViewDef vd)
        {
            return Mapper.Local(view, vd.DraftingOrigin, vd.MapScale(view.Scale),
                                Py.Fmt("with the view's corner at its origin, 1:{0}", view.Scale));
        }

        /// <summary>
        /// Place a drafting view on its sheet where the PRoW view is on the
        /// PDF: the viewport goes on, then moves so the view's corner lands
        /// on the page's. A view built at another scale than it is sketched
        /// at - S-0033's joint plans, S-0030's section - is larger or smaller
        /// than on the PDF and goes by its middle instead, so that it stays
        /// centred on its place. Needs an open transaction.
        /// </summary>
        public static Viewport PlaceInPlace(Document doc, ViewSheet sheet, View view, Prow.ViewDef vd, Mapper local)
        {
            P page = PageOrigin(doc, sheet);
            P centre = Prow.ToSheet(vd.Rect.Centre, page);
            doc.Regenerate();
            Viewport vp = Viewport.Create(doc, sheet.Id, view.Id, new XYZ(centre.X, centre.Y, 0));
            doc.Regenerate();
            try
            {
                XYZ at = ProjectionOf(doc, view, vp).ToSheet(local.At(vd.SheetAnchor));
                P want = Prow.ToSheet(vd.SheetAnchor, page);
                var move = new XYZ(want.X - at.X, want.Y - at.Y, 0);
                if (!move.IsZeroLength()) ElementTransformUtils.MoveElement(doc, vp.Id, move);
            }
            catch (Exception)
            {
                // left centred on where the view is on the PDF
            }
            return vp;
        }

        /// <summary>Whether markups were drawn in a view by this panel: its coordinates are then the PDF view's, corner at the origin.</summary>
        public static bool HoldsMarkups(Document doc, View view)
        {
            try
            {
                return new FilteredElementCollector(doc, view.Id).WherePasses(new ExtensibleStorageFilter(SchemaGuid)).Any();
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Put a drafting view made for a PRoW view on its drawing's sheet,
        /// where the view is on the PDF; what happened, in words. A view the
        /// markups were drawn in goes by its corner, which is the view's
        /// origin (by its middle where it is not the size it has on the
        /// PDF); any other - drawn by hand - is centred on where the view
        /// is on the PDF. A view already on a sheet stays where it is. Needs
        /// an open transaction.
        /// </summary>
        public static string PlaceView(Document doc, ViewSheet sheet, View view, Prow.ViewDef vd)
        {
            Viewport on = ViewportOf(doc, view);
            if (on != null)
            {
                var other = doc.GetElement(on.SheetId) as ViewSheet;
                return other != null ? "already on " + other.SheetNumber : "already on a sheet";
            }
            if (sheet == null) return "no sheet for " + vd.SheetId + " (Create Sheets makes it)";
            if (sheet.IsPlaceholder) return sheet.SheetNumber + " is a placeholder";
            try
            {
                doc.Regenerate();
                if (!Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id))
                    return "not placed: Revit will not put it on " + sheet.SheetNumber + " (an empty view?)";
                if (HoldsMarkups(doc, view))
                {
                    PlaceInPlace(doc, sheet, view, vd, DraftingMapper(view, vd));
                    return "placed on " + sheet.SheetNumber +
                           (SheetProjection.Exact ? "" : " (as near as Revit 2022 tells: check it against the PDF)");
                }
                P centre = Prow.ToSheet(vd.Rect.Centre, PageOrigin(doc, sheet));
                Viewport.Create(doc, sheet.Id, view.Id, new XYZ(centre.X, centre.Y, 0));
                return "placed on " + sheet.SheetNumber + ", centred where the view is on the PDF";
            }
            catch (Exception ex)
            {
                return "not placed: " + ex.Message.Trim();
            }
        }

        // ------------------------------------------------------------------ the report

        public static void Report(Output output, string heading, Tally tally)
        {
            var rows = new List<List<object>>();
            foreach (string what in Tally.Order)
            {
                int made = Py.Get(tally.Made, what, 0), failed = Py.Get(tally.Failed, what, 0);
                if (made == 0 && failed == 0) continue;
                rows.Add(new List<object> { what, made, failed > 0 ? (object)failed : "" });
            }
            if (rows.Count > 0) output.PrintTable(rows, new List<string> { "Drawn", "Made", "Not made" }, title: heading);
            else output.PrintMd("### " + heading + "\n\nNothing to draw with these options.");
            if (tally.Replaced > 0) output.PrintMd(Py.Fmt("Replaced {0} elements drawn from the same markups before.", tally.Replaced));
            if (tally.LeftOut.Count > 0)
                output.PrintMd("Left out: " + string.Join(", ", tally.LeftOut.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                                                     .Select(kv => Py.Fmt("{0} {1}", kv.Value, kv.Key.ToLowerInvariant()))) + ".");
            if (tally.Problems.Count > 0)
                output.PrintMd("Not as on the markups:\n\n" + string.Join("\n", tally.Problems.Select(p => "- " + p)));
        }
    }
}
