using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - what the window keeps in the model, so that it is the
    /// same in the next session and for everybody who opens the model:
    ///
    /// - on a Revit view, how AK's drawing lies on it (ProwFit.Record): that
    ///   makes the view the home of a PRoW view, or of a part of one;
    /// - in one data storage element, what was ticked off and on by hand
    ///   (ProwChoices) and the markups Revit would not draw, each with why.
    ///
    /// Each is one text field holding JSON (Extensible Storage, schemas
    /// PRoWView and PRoWBridge), so what is kept can grow without a new
    /// schema. Reading never makes a schema: a model the window was never
    /// used in stays as it is until something is written.
    /// </summary>
    public static class ProwStore
    {
        private static readonly Guid ViewGuid = new Guid("de12740c-a52d-4fd1-8f92-6fe08d1966c3");
        private static readonly Guid BridgeGuid = new Guid("c713a944-8fe0-4d9c-b19f-c441d1fe5d7f");
        private const string RecordField = "Record", ChoicesField = "Choices", FailedField = "Failed";
        private const string StorageName = "PRoW Bridge";

        private static Schema ViewSchema(bool make)
        {
            Schema s = Schema.Lookup(ViewGuid);
            if (s != null || !make) return s;
            var b = new SchemaBuilder(ViewGuid);
            b.SetSchemaName("PRoWView");
            b.SetDocumentation("How a PRoW drawing lies on this view: the view (or part of one) it is the Revit view of, and its lining up.");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetVendorId("GLNT");
            b.AddSimpleField(RecordField, typeof(string));
            return b.Finish();
        }

        private static Schema BridgeSchema(bool make)
        {
            Schema s = Schema.Lookup(BridgeGuid);
            if (s != null || !make) return s;
            var b = new SchemaBuilder(BridgeGuid);
            b.SetSchemaName("PRoWBridge");
            b.SetDocumentation("PRoW Bridge: the markups left out and put in by hand, and those Revit would not draw.");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetVendorId("GLNT");
            b.AddSimpleField(ChoicesField, typeof(string));
            b.AddSimpleField(FailedField, typeof(string));
            return b.Finish();
        }

        // ------------------------------------------------------------------ the record on a view

        /// <summary>How AK's drawing lies on a view; null where the view was never lined up.</summary>
        public static ProwFit.Record RecordOf(View view)
        {
            try
            {
                Schema s = ViewSchema(false);
                if (s == null || view == null) return null;
                Entity en = view.GetEntity(s);
                return en != null && en.IsValid() ? ProwFit.Record.Parse(en.Get<string>(RecordField)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Keep a record on a view. Needs an open transaction; throws where Revit will not keep it.</summary>
        public static void SetRecord(View view, ProwFit.Record rec)
        {
            var en = new Entity(ViewSchema(true));
            en.Set<string>(RecordField, rec.ToJson());
            view.SetEntity(en);
        }

        /// <summary>Take the record off a view; false where it had none. Needs an open transaction.</summary>
        public static bool ClearRecord(View view)
        {
            try
            {
                Schema s = ViewSchema(false);
                return s != null && view != null && view.DeleteEntity(s);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Every view of the model that carries a record, lowest element id first.</summary>
        public static List<KeyValuePair<View, ProwFit.Record>> Records(Document doc)
        {
            var res = new List<KeyValuePair<View, ProwFit.Record>>();
            try
            {
                if (ViewSchema(false) == null) return res;
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View))
                                       .WherePasses(new ExtensibleStorageFilter(ViewGuid)).Cast<View>())
                {
                    if (v.IsTemplate) continue;
                    ProwFit.Record r = RecordOf(v);
                    if (r != null) res.Add(new KeyValuePair<View, ProwFit.Record>(v, r));
                }
            }
            catch (Exception)
            {
            }
            return res.OrderBy(kv => RevitUtil.IdValue(kv.Key.Id)).ToList();
        }

        // ------------------------------------------------------------------ choices and failures

        /// <summary>The element everything of the window is kept in; null where nothing was kept yet.</summary>
        private static DataStorage Storage(Document doc, Schema s)
        {
            if (s == null) return null;
            try
            {
                return new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).Cast<DataStorage>()
                    .Where(d =>
                    {
                        try
                        {
                            Entity en = d.GetEntity(s);
                            return en != null && en.IsValid();
                        }
                        catch (Exception)
                        {
                            return false;
                        }
                    })
                    .OrderBy(d => RevitUtil.IdValue(d.Id)).FirstOrDefault();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Read(Document doc, string field)
        {
            try
            {
                Schema s = BridgeSchema(false);
                DataStorage ds = Storage(doc, s);
                return ds != null ? ds.GetEntity(s).Get<string>(field) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void Write(Document doc, string field, string value)
        {
            Schema s = BridgeSchema(true);
            DataStorage ds = Storage(doc, s);
            Entity en;
            if (ds == null)
            {
                ds = DataStorage.Create(doc);
                try { ds.Name = StorageName; } catch (Exception) { }
                en = new Entity(s);
                en.Set<string>(ChoicesField, "");
                en.Set<string>(FailedField, "");
            }
            else
            {
                en = ds.GetEntity(s);
            }
            en.Set<string>(field, value ?? "");
            ds.SetEntity(en);
        }

        /// <summary>What was ticked off and on by hand; nothing where nothing was kept.</summary>
        public static ProwChoices Choices(Document doc)
        {
            try
            {
                string json = Read(doc, ChoicesField);
                return string.IsNullOrWhiteSpace(json) ? new ProwChoices() : (ProwChoices.Parse(json) ?? new ProwChoices());
            }
            catch (Exception)
            {
                return new ProwChoices();
            }
        }

        /// <summary>Keep the choices. Needs an open transaction; throws where Revit will not keep them.</summary>
        public static void SaveChoices(Document doc, ProwChoices choices)
        {
            Write(doc, ChoicesField, (choices ?? new ProwChoices()).ToJson());
        }

        /// <summary>The markups Revit would not draw, each with why.</summary>
        public static Dictionary<string, string> Failed(Document doc)
        {
            var res = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string json = Read(doc, FailedField);
                if (string.IsNullOrWhiteSpace(json)) return res;
                JObj o = Json.ParseObj(json);
                if (o == null) return res;
                foreach (KeyValuePair<string, object> kv in o)
                    if (!string.IsNullOrEmpty(kv.Key)) res[kv.Key] = Py.Str(kv.Value ?? "");
            }
            catch (Exception)
            {
            }
            return res;
        }

        /// <summary>Keep them. Needs an open transaction; throws where Revit will not keep them.</summary>
        public static void SaveFailed(Document doc, IDictionary<string, string> failed)
        {
            var o = new JObj();
            if (failed != null)
                foreach (KeyValuePair<string, string> kv in failed.OrderBy(kv => kv.Key, StringComparer.Ordinal)) o[kv.Key] = kv.Value ?? "";
            Write(doc, FailedField, Json.Dumps(o));
        }
    }
}
