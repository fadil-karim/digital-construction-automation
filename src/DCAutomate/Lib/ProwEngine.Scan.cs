using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    // PRoW Bridge - reading the model.
    //
    // One reading serves two masters: its facts go to the window (ProwScan),
    // and the Revit elements behind them are what a job works on. A job reads
    // again after every step that changes what a later one goes by, so the
    // engine never works from what it remembers.
    //
    // It runs after every job and whenever the window comes to the front, so
    // it has to be quick: every collector here is narrowed by a class or an
    // owner view before anything is looked at. It never throws: each part is
    // read on its own, and what cannot be read is left empty.
    public static partial class ProwEngine
    {
        /// <summary>The Revit view a PRoW view, or a part of one, is drawn in.</summary>
        private sealed class Home
        {
            /// <summary>The PRoW view or part.</summary>
            public string Id;
            public Prow.SheetDef Sheet;
            public Prow.ViewDef Def;
            public View View;
            /// <summary>How AK's drawing lies on it; null for a drafting view, which is found by its name.</summary>
            public ProwFit.Record Rec;
            /// <summary>Where it is on a sheet; null where it is on none.</summary>
            public Viewport Port;
            public ProwHome Fact;
        }

        /// <summary>The model as it was read.</summary>
        private sealed class Model
        {
            public UIApplication App;
            public UIDocument UiDoc;
            public Document Doc;
            public Prow.DataSet Data;
            public readonly ProwScan Scan = new ProwScan();
            /// <summary>Every view and part of the set by its id, with its sheet.</summary>
            public readonly Dictionary<string, KeyValuePair<Prow.SheetDef, Prow.ViewDef>> Defs =
                new Dictionary<string, KeyValuePair<Prow.SheetDef, Prow.ViewDef>>(StringComparer.Ordinal);
            /// <summary>The sheets of the set the model has, by PRoW sheet id; and the other way round, by element id.</summary>
            public readonly Dictionary<string, ViewSheet> Sheets = new Dictionary<string, ViewSheet>(StringComparer.Ordinal);
            public readonly Dictionary<long, string> SheetIds = new Dictionary<long, string>();
            public readonly Dictionary<string, Home> Homes = new Dictionary<string, Home>(StringComparer.Ordinal);
            /// <summary>The PRoW view or part a Revit view is the home of, by the view's element id.</summary>
            public readonly Dictionary<long, string> HomeOfView = new Dictionary<long, string>();
            /// <summary>The markups something is drawn from, by the element id of the view it is drawn in.</summary>
            public readonly Dictionary<long, HashSet<string>> Tags = new Dictionary<long, HashSet<string>>();
            /// <summary>The viewport of every view that is on a sheet, by the view's element id.</summary>
            public readonly Dictionary<long, Viewport> Ports = new Dictionary<long, Viewport>();
            /// <summary>The drafting view found for a PRoW view, whether it is its home or a view of the model took over.</summary>
            public Dictionary<string, ViewDrafting> Drafting = new Dictionary<string, ViewDrafting>(StringComparer.Ordinal);
            /// <summary>The model's straight grids.</summary>
            public readonly List<ProwFit.GridLine> Grids = new List<ProwFit.GridLine>();
            /// <summary>The markups Revit would not draw, as the model keeps them (the scan leaves out those that are drawn since).</summary>
            public Dictionary<string, string> Failed = new Dictionary<string, string>(StringComparer.Ordinal);

            public Home HomeOf(string id)
            {
                Home h;
                return id != null && Homes.TryGetValue(id, out h) ? h : null;
            }

            public ViewSheet SheetOf(string sheetId)
            {
                ViewSheet s;
                return sheetId != null && Sheets.TryGetValue(sheetId, out s) ? s : null;
            }

            public Viewport PortOf(View v)
            {
                Viewport vp;
                return v != null && Ports.TryGetValue(RevitUtil.IdValue(v.Id), out vp) ? vp : null;
            }

            public HashSet<string> TagsIn(View v)
            {
                HashSet<string> set;
                return v != null && Tags.TryGetValue(RevitUtil.IdValue(v.Id), out set) ? set : NoTags;
            }

            private static readonly HashSet<string> NoTags = new HashSet<string>();
        }

        private static void Quietly(Action read)
        {
            try
            {
                read();
            }
            catch (Exception)
            {
            }
        }

        private static Model Read(UIApplication app, Prow.DataSet data)
        {
            var m = new Model { App = app, Data = data };
            UIDocument uidoc = null;
            Document doc = null;
            Quietly(() => uidoc = app != null ? app.ActiveUIDocument : null);
            Quietly(() => doc = uidoc != null ? uidoc.Document : null);
            bool project = false;
            Quietly(() => project = doc != null && doc.IsValidObject && !doc.IsFamilyDocument);
            if (!project || data == null) return m;
            m.UiDoc = uidoc;
            m.Doc = doc;
            ProwScan s = m.Scan;
            s.HasModel = true;
            foreach (Prow.SheetDef sd in data.Sheets)
                foreach (Prow.ViewDef vd in sd.Views)
                {
                    m.Defs[vd.Id] = new KeyValuePair<Prow.SheetDef, Prow.ViewDef>(sd, vd);
                    foreach (Prow.ViewDef part in vd.Parts) m.Defs[part.Id] = new KeyValuePair<Prow.SheetDef, Prow.ViewDef>(sd, part);
                }
            Quietly(() => s.Model = doc.Title ?? "");
            Quietly(() => s.TextTypes = ProwRevit.TextTypeNames(doc));
            Quietly(() => s.RegionTypes = ProwRevit.RegionTypeNames(doc));
            Quietly(() => s.Settings = ReadSettings(s.TextTypes, s.RegionTypes));
            Quietly(() => s.Choices = ProwStore.Choices(doc) ?? new ProwChoices());
            Quietly(() => ReadGrids(m));
            Quietly(() => ReadSheets(m));
            List<Element> tagged = null;
            Quietly(() => tagged = ReadTags(m));
            Quietly(() => ReadPorts(m));
            Quietly(() => m.Drafting = ProwRevit.FindDraftingViews(doc, data, tagged ?? new List<Element>()));
            Quietly(() => ReadHomes(m));
            Quietly(() => ReadPlaced(m));
            Quietly(() => ReadOpen(m));
            Quietly(() => ReadDrawn(m));
            Quietly(() => ReadAlready(m));
            Quietly(() => ReadFailed(m));
            return m;
        }

        /// <summary>What the settings file says, with the defaults of the dialogs of before.</summary>
        private static ProwSettings ReadSettings(List<string> texts, List<string> regions)
        {
            JObj st = Config.LoadSettings() ?? new JObj();
            ProwRevit.TypePicks picks = ProwRevit.LoadPicks(st, texts ?? new List<string>(), regions ?? new List<string>());
            return new ProwSettings
            {
                Titles = st.GetBool(ProwRevit.SETTINGS_TITLES, true),
                Sketch = st.GetBool(ProwRevit.SETTINGS_SKETCH, false),
                Snapshots = st.GetBool(ProwRevit.SETTINGS_SNAPSHOTS, false),
                OwnHatches = st.GetBool(ProwRevit.SETTINGS_OWN_HATCHES, true),
                TextType = picks.Text ?? "", HatchType = picks.Hatch ?? "", MaskType = picks.Mask ?? "", SolidType = picks.Solid ?? "",
            };
        }

        private static void ReadGrids(Model m)
        {
            foreach (Grid g in new FilteredElementCollector(m.Doc).OfClass(typeof(Grid)).Cast<Grid>())
            {
                string name = null;
                Line line = null;
                try
                {
                    name = g.Name;
                    line = g.Curve as Line;
                }
                catch (Exception)
                {
                }
                if (string.IsNullOrWhiteSpace(name)) continue;
                m.Scan.Grids.Add(name);
                if (line == null) continue;         // a curved grid says nothing a straight drawing can be laid on
                try
                {
                    m.Grids.Add(new ProwFit.GridLine(name, ProwRevit.V3(line.GetEndPoint(0)), ProwRevit.V3(line.GetEndPoint(1))));
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>The sheets of the set the model has. A placeholder is none: nothing can be drawn or placed on it.</summary>
        private static void ReadSheets(Model m)
        {
            Dictionary<string, ViewSheet> byDrawing = ProwRevit.SheetsByDrawing(m.Doc, m.Data.Register);
            foreach (Prow.SheetDef sd in m.Data.Sheets)
            {
                ViewSheet vs;
                if (!byDrawing.TryGetValue(sd.Id, out vs) || vs == null || vs.IsPlaceholder) continue;
                m.Sheets[sd.Id] = vs;
                m.SheetIds[RevitUtil.IdValue(vs.Id)] = sd.Id;
                m.Scan.Sheets[sd.Id] = new ProwSheetFact { Number = vs.SheetNumber ?? "", Name = vs.Name ?? "" };
            }
        }

        private static List<Element> ReadTags(Model m)
        {
            List<Element> tagged = ProwRevit.Tagged(m.Doc);
            foreach (Element el in tagged)
            {
                string t = ProwRevit.TagOf(el);
                if (string.IsNullOrEmpty(t)) continue;
                long owner = RevitUtil.IdValue(el.OwnerViewId);
                HashSet<string> set;
                if (!m.Tags.TryGetValue(owner, out set)) m.Tags[owner] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(t);
            }
            return tagged;
        }

        private static void ReadPorts(Model m)
        {
            foreach (Viewport vp in new FilteredElementCollector(m.Doc).OfClass(typeof(Viewport)).Cast<Viewport>())
            {
                long v = RevitUtil.IdValue(vp.ViewId);
                if (!m.Ports.ContainsKey(v)) m.Ports[v] = vp;
            }
        }

        /// <summary>
        /// The home of every view and part: a view of the model that carries
        /// a record for it - of several (a duplicated view takes its record
        /// along) the one on the PRoW sheet, else the oldest - else, for a
        /// whole view, the drafting view found by its name.
        /// </summary>
        private static void ReadHomes(Model m)
        {
            var found = new Dictionary<string, List<KeyValuePair<View, ProwFit.Record>>>(StringComparer.Ordinal);
            foreach (KeyValuePair<View, ProwFit.Record> kv in ProwStore.Records(m.Doc))
            {
                string id = kv.Value.View;
                if (id == null || !m.Defs.ContainsKey(id)) continue;
                List<KeyValuePair<View, ProwFit.Record>> l;
                if (!found.TryGetValue(id, out l)) found[id] = l = new List<KeyValuePair<View, ProwFit.Record>>();
                l.Add(kv);
            }
            foreach (KeyValuePair<string, List<KeyValuePair<View, ProwFit.Record>>> f in found)
            {
                KeyValuePair<Prow.SheetDef, Prow.ViewDef> def = m.Defs[f.Key];
                ViewSheet own = m.SheetOf(def.Key.Id);
                KeyValuePair<View, ProwFit.Record> pick = f.Value[0];
                if (own != null)
                    foreach (KeyValuePair<View, ProwFit.Record> kv in f.Value)
                    {
                        Viewport vp = m.PortOf(kv.Key);
                        if (vp == null || !vp.SheetId.Equals(own.Id)) continue;
                        pick = kv;
                        break;
                    }
                AddHome(m, new Home { Id = f.Key, Sheet = def.Key, Def = def.Value, View = pick.Key, Rec = pick.Value });
            }
            foreach (Prow.SheetDef sd in m.Data.Sheets)
                foreach (Prow.ViewDef vd in sd.Views)
                {
                    ViewDrafting dv;
                    if (m.Homes.ContainsKey(vd.Id) || !m.Drafting.TryGetValue(vd.Id, out dv) || dv == null) continue;
                    AddHome(m, new Home { Id = vd.Id, Sheet = sd, Def = vd, View = dv });
                }
        }

        private static void AddHome(Model m, Home h)
        {
            h.Port = m.PortOf(h.View);
            h.Fact = FactOf(m, h);
            m.Homes[h.Id] = h;
            m.HomeOfView[RevitUtil.IdValue(h.View.Id)] = h.Id;
            m.Scan.Homes[h.Id] = h.Fact;
        }

        private static ProwHome FactOf(Model m, Home h)
        {
            var f = new ProwHome();
            Quietly(() => f.Name = h.View.Name ?? "");
            ViewSheet own = m.SheetOf(h.Sheet.Id);
            if (h.Port != null)
            {
                if (own != null && h.Port.SheetId.Equals(own.Id)) f.OnSheet = true;
                else
                {
                    f.OtherSheet = "another";
                    Quietly(() =>
                    {
                        var other = m.Doc.GetElement(h.Port.SheetId) as ViewSheet;
                        if (other != null && !string.IsNullOrEmpty(other.SheetNumber)) f.OtherSheet = other.SheetNumber;
                    });
                }
            }
            if (h.Rec == null)
            {
                f.Kind = "drafting";
                return f;
            }
            string kind = KindOf(h.View);
            f.Kind = kind == "plan" || kind == "section" || kind == "elevation" ? kind : h.Def.OfModel ? h.Def.Kind : "plan";
            f.By = h.Rec.By ?? "";
            f.NeedsHeight = !h.Rec.HeightSet;
            f.Made = h.Rec.Made;
            Quietly(() => f.Note = ProwFit.NoteOf(h.Rec, h.Def.RevitScale, h.View.Scale, TurnOnSheet(m.Doc, h.View, h.Rec, h.Port)));
            return f;
        }

        /// <summary>
        /// How far AK's drawing is turned as the view shows it on its sheet,
        /// anticlockwise, in degrees: in the view, and with the turn of its
        /// viewport where it is on a sheet.
        /// </summary>
        private static double TurnOnSheet(Document doc, View view, ProwFit.Record rec, Viewport port)
        {
            double turn = rec.Turn(ProwRevit.V3(view.RightDirection), ProwRevit.V3(view.UpDirection)) * 180.0 / Math.PI;
            if (port == null) return turn;
            if (ProwRevit.SheetProjection.Exact)
            {
                try
                {
                    ProwRevit.SheetProjection proj = ProwRevit.ProjectionOf(doc, view, port);
                    XYZ a = proj.ToSheet(ProwRevit.Xyz(rec.M0)), b = proj.ToSheet(ProwRevit.Xyz(rec.M0 + rec.X));
                    if (Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y) > 1e-9) return Math.Atan2(b.Y - a.Y, b.X - a.X) * 180.0 / Math.PI;
                }
                catch (Exception)
                {
                }
            }
            try
            {
                switch (port.Rotation)
                {
                    case ViewportRotation.Clockwise: return turn - 90;
                    case ViewportRotation.Counterclockwise: return turn + 90;
                }
            }
            catch (Exception)
            {
            }
            return turn;
        }

        private static void ReadPlaced(Model m)
        {
            foreach (KeyValuePair<string, ViewSheet> kv in m.Sheets)
            {
                var list = new List<ProwPlaced>();
                foreach (ElementId id in kv.Value.GetAllPlacedViews())
                {
                    var v = m.Doc.GetElement(id) as View;
                    string kind = KindOf(v);
                    if (kind != "plan" && kind != "section" && kind != "elevation") continue;
                    string home;
                    m.HomeOfView.TryGetValue(RevitUtil.IdValue(v.Id), out home);
                    list.Add(new ProwPlaced { Ref = v.UniqueId ?? "", Name = v.Name ?? "", Kind = kind, HomeOf = home });
                }
                if (list.Count > 0) m.Scan.Placed[kv.Key] = list.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        private static void ReadOpen(Model m)
        {
            View av = m.UiDoc.ActiveView;
            if (av == null) return;
            var o = new ProwOpenView { Ref = av.UniqueId ?? "", Name = av.Name ?? "", Kind = KindOf(av) };
            long id = RevitUtil.IdValue(av.Id);
            string sid, home;
            Viewport vp;
            if (m.SheetIds.TryGetValue(id, out sid)) o.SheetId = sid;
            else if (m.Ports.TryGetValue(id, out vp) && m.SheetIds.TryGetValue(RevitUtil.IdValue(vp.SheetId), out sid)) o.SheetId = sid;
            if (m.HomeOfView.TryGetValue(id, out home)) o.HomeOf = home;
            m.Scan.Open = o;
        }

        /// <summary>What is drawn where: on each sheet itself, and in the home of each view and part.</summary>
        private static void ReadDrawn(Model m)
        {
            foreach (KeyValuePair<string, ViewSheet> kv in m.Sheets)
                m.Scan.Drawn[kv.Key] = new HashSet<string>(m.TagsIn(kv.Value), StringComparer.Ordinal);
            foreach (Home h in m.Homes.Values)
                m.Scan.Drawn[h.Id] = new HashSet<string>(m.TagsIn(h.View), StringComparer.Ordinal);
        }

        private static void ReadAlready(Model m)
        {
            foreach (KeyValuePair<string, ViewSheet> kv in m.Sheets)
            {
                Prow.SheetDef sd = m.Data.Sheet(kv.Key);
                if (sd == null) continue;
                KeyValuePair<string, ViewSheet> one = kv;
                Quietly(() => m.Scan.Already.UnionWith(ProwRevit.OnSheetAlready(m.Doc, one.Value, sd.Elements)));
            }
        }

        /// <summary>The markups Revit would not draw: as the model keeps them, less those that are drawn where they belong since.</summary>
        private static void ReadFailed(Model m)
        {
            m.Failed = ProwStore.Failed(m.Doc);
            if (m.Failed.Count == 0) return;
            foreach (Prow.SheetDef sd in m.Data.Sheets)
                foreach (Prow.Element e in sd.Elements)
                {
                    string why;
                    if (e.Id == null || !m.Failed.TryGetValue(e.Id, out why)) continue;
                    if (m.Scan.DrawnIn(ProwStatus.KeyOf(e, sd, m.Scan)).Contains(e.Id)) continue;
                    m.Scan.Failed[e.Id] = why;
                }
        }

        // ------------------------------------------------------------------ views

        /// <summary>What a Revit view is to this panel: "plan", "section", "elevation", "drafting", "sheet" or "other".</summary>
        private static string KindOf(View v)
        {
            try
            {
                if (v == null || v.IsTemplate) return "other";
                switch (v.ViewType)
                {
                    case ViewType.FloorPlan:
                    case ViewType.CeilingPlan:
                    case ViewType.EngineeringPlan:
                    case ViewType.AreaPlan:
                        return "plan";
                    case ViewType.Section:
                        return "section";
                    case ViewType.Elevation:
                        return "elevation";
                    case ViewType.Detail:           // a callout: of a plan or of a section
                        return Math.Abs(v.ViewDirection.Z) > 0.99 ? "plan" : "section";
                    case ViewType.DraftingView:
                        return "drafting";
                    case ViewType.DrawingSheet:
                        return "sheet";
                    default:
                        return "other";
                }
            }
            catch (Exception)
            {
                return "other";
            }
        }

        /// <summary>
        /// The plane of a view with its right and its up: of a plan the
        /// level it is of (Revit says nothing of where a plan's own origin
        /// lies), of a section or an elevation the plane it cuts at.
        /// </summary>
        private static ProwFit.Frame FrameOf(View v)
        {
            XYZ o;
            if (KindOf(v) == "plan")
            {
                double z = 0;
                try
                {
                    if (v.GenLevel != null) z = v.GenLevel.ProjectElevation;
                    else z = v.Origin.Z;
                }
                catch (Exception)
                {
                }
                o = new XYZ(0, 0, z);
            }
            else
            {
                o = v.Origin;
            }
            return new ProwFit.Frame(ProwRevit.V3(o), ProwRevit.V3(v.RightDirection), ProwRevit.V3(v.UpDirection));
        }

        /// <summary>What a view shows, in its own plane: its crop region where that is on; null where it shows everything.</summary>
        private static Prow.Box? CropIn(View v, ProwFit.Frame frame)
        {
            try
            {
                if (!v.CropBoxActive) return null;
                BoundingBoxXYZ cb = v.CropBox;
                if (cb == null) return null;
                var pts = new List<Prow.P>();
                foreach (double x in new[] { cb.Min.X, cb.Max.X })
                    foreach (double y in new[] { cb.Min.Y, cb.Max.Y })
                        pts.Add(frame.To2(ProwRevit.V3(cb.Transform.OfPoint(new XYZ(x, y, 0)))));
                return Prow.Box.Around(pts);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
