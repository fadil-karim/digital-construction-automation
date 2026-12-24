using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>
    /// View > Duplicate and Place (DCAutomate's own: no pyMEP script stands
    /// behind it): duplicate the section whose mark is selected once for
    /// every sheet ticked, and place each duplicate on its sheet.
    ///
    /// The dialog (UI/DuplicatePlaceWindow) asks whether to duplicate with
    /// detailing and whether each duplicate keeps a section mark of its own,
    /// lists the sheets to tick, says how many duplicates that comes to,
    /// and has a row for each duplicate in which its name, its title on the
    /// sheet, its type and its view template are chosen.
    ///
    /// Each duplicate is made (View.Duplicate), named, given its title,
    /// type and template, and placed on its sheet: where the original is on
    /// its own sheet when that place is clear, else in the first clear place
    /// from the top left (ViewPlace.FindSpot), in a viewport dressed like
    /// the original's. Revit makes a mark for every section; without "new
    /// section marker" the duplicate's is hidden in every view
    /// (ViewPlaceRevit.HideMark). One transaction, so one undo step; the
    /// output lists every duplicate with what was done to it.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class DuplicateAndPlaceCommand : DcaCommand
    {
        private const string TITLE = "Duplicate and Place";

        private static readonly ViewType[] HAVE_MARKS = { ViewType.Section, ViewType.Detail, ViewType.Elevation };

        /// <summary>A view to duplicate, with what the dialog's words stand for.</summary>
        private sealed class Origin
        {
            public View View;
            public ViewPlace.Source Source;
            public Dictionary<string, ElementId> Types = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            public Dictionary<string, ElementId> Templates = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            public double[] Place;
            public ViewPlaceRevit.Looks Looks;
        }

        protected override void Run()
        {
            if (Doc == null)
            {
                Forms.Alert("Open a model first.", title: TITLE, exitscript: true);
                throw Script.Exit();
            }
            Output output = Script.GetOutput();

            // -----------------------------------------------------------------
            // 1. The views: those of the marks selected, else of one picked now
            // -----------------------------------------------------------------
            List<View> picked = ViewSelection.PickViews(UiDoc, "Pick the section mark to duplicate", TITLE);
            var views = new List<View>();
            var refused = new List<string>();
            foreach (View v in picked)
            {
                bool can;
                try
                {
                    can = v.CanViewBeDuplicated(ViewDuplicateOption.Duplicate);
                }
                catch (Exception)
                {
                    can = false;
                }
                if (can) views.Add(v);
                else refused.Add(ViewPlaceRevit.NameOf(v));
            }
            if (views.Count == 0)
            {
                Forms.Alert(Py.Fmt("Revit will not duplicate {0}.", string.Join(", ", refused)), title: TITLE, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 2. The sheets, and what each view may be given
            // -----------------------------------------------------------------
            List<ViewSheet> sheets = ViewPlaceRevit.Sheets(Doc);
            if (sheets.Count == 0)
            {
                Forms.Alert("The model has no sheet to place on.", title: TITLE, exitscript: true);
                throw Script.Exit();
            }
            var sheetOf = new Dictionary<string, ViewSheet>(StringComparer.Ordinal);
            var sheetRows = new List<ViewPlace.Sheet>();
            foreach (ViewSheet sh in sheets)
            {
                ViewPlace.Sheet s = ViewPlaceRevit.AsSheet(sh);
                sheetOf[s.Key] = sh;
                sheetRows.Add(s);
            }

            List<View> all;
            try
            {
                all = new FilteredElementCollector(Doc).OfClass(typeof(View)).Cast<View>().ToList();
            }
            catch (Exception)
            {
                all = new List<View>();
            }
            List<View> templates = all.Where(IsTemplate).ToList();
            List<string> viewNames = all.Where(v => !IsTemplate(v)).Select(ViewPlaceRevit.NameOf).ToList();

            var origins = new Dictionary<string, Origin>(StringComparer.Ordinal);
            var sources = new List<ViewPlace.Source>();
            foreach (View v in views)
            {
                Origin o = Describe(v, templates);
                origins[o.Source.Key] = o;
                sources.Add(o.Source);
            }

            // -----------------------------------------------------------------
            // 3. The dialog
            // -----------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            var win = new DuplicatePlaceWindow(sources, sheetRows, viewNames,
                                               settings.GetBool(ViewPlace.SETTINGS_DETAILING, true),
                                               settings.GetBool(ViewPlace.SETTINGS_MARKER, false),
                                               views.All(v => HAVE_MARKS.Contains(v.ViewType)));
            win.ShowDialog();
            DuplicatePlaceWindow.Choice choice = win.Result;
            if (choice == null || choice.Rows.Count == 0) throw Script.Exit();
            try
            {
                settings[ViewPlace.SETTINGS_DETAILING] = choice.Detailing;
                settings[ViewPlace.SETTINGS_MARKER] = choice.Marker;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // -----------------------------------------------------------------
            // 4. Duplicate, dress and place
            // -----------------------------------------------------------------
            ViewDuplicateOption how = choice.Detailing ? ViewDuplicateOption.WithDetailing : ViewDuplicateOption.Duplicate;
            var table = new List<List<object>>();
            int made = 0, placed = 0;
            var t = new Transaction(Doc, Brand.Text(Py.Fmt("pyMEP: Duplicate and place ({0})",
                                                           ViewPlace.Count(choice.Rows.Count, "duplicate"))));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (ViewPlace.Row row in choice.Rows)
                {
                    Origin o = origins[row.Of.Key];
                    ViewSheet sheet = sheetOf[row.On.Key];
                    var notes = new List<string>();
                    string mark = "-";
                    View dup = null;
                    try
                    {
                        ViewDuplicateOption option = how;
                        if (!o.View.CanViewBeDuplicated(option))
                        {
                            option = ViewDuplicateOption.Duplicate;
                            notes.Add("Revit will not duplicate this view with detailing: duplicated without");
                        }
                        dup = Doc.GetElement(o.View.Duplicate(option)) as View;
                    }
                    catch (Exception ex)
                    {
                        notes.Add("not duplicated: " + ex.Message.Trim());
                    }
                    if (dup == null)
                    {
                        if (notes.Count == 0) notes.Add("not duplicated: Revit made no view");
                        table.Add(new List<object> { row.Name, row.Of.Name, row.On.Label, "-", "-", "-", string.Join("; ", notes) });
                        continue;
                    }
                    made++;

                    // its name
                    string wanted = (row.Name ?? "").Trim();
                    try
                    {
                        if (wanted.Length > 0 && dup.Name != wanted) dup.Name = wanted;
                    }
                    catch (Exception ex)
                    {
                        notes.Add(Py.Fmt("keeps the name Revit gave it ({0})", ex.Message.Trim()));
                    }

                    // its title on the sheet: Title on Sheet, left empty where the name says the same
                    try
                    {
                        Parameter p = dup.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION);
                        string title = (row.Title ?? "").Trim();
                        string set = title == dup.Name ? "" : title;
                        if (p != null && !p.IsReadOnly && (p.AsString() ?? "") != set) p.Set(set);
                        else if (p != null && p.IsReadOnly && (p.AsString() ?? "") != set)
                            notes.Add("its title on the sheet is not open to change");
                    }
                    catch (Exception ex)
                    {
                        notes.Add("its title on the sheet was not set: " + ex.Message.Trim());
                    }

                    // its type. Revit may answer a change of type with another element
                    // in the place of the one changed; the duplicate is then that one.
                    string type = row.Type;
                    if (!row.KeepsType)
                    {
                        try
                        {
                            ElementId tid;
                            if (!o.Types.TryGetValue(row.Type, out tid))
                            {
                                type = o.Source.Type;
                                notes.Add(Py.Fmt("keeps the type {0}: the model has no type {1} for it", o.Source.Type, row.Type));
                            }
                            else if (!dup.GetTypeId().Equals(tid))
                            {
                                ElementId now = dup.ChangeTypeId(tid);
                                if (now != null && now != ElementId.InvalidElementId && !now.Equals(dup.Id))
                                {
                                    var changed = Doc.GetElement(now) as View;
                                    if (changed != null) dup = changed;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            type = o.Source.Type;
                            notes.Add(Py.Fmt("keeps the type {0} ({1})", o.Source.Type, ex.Message.Trim()));
                        }
                    }

                    // its view template
                    string template = row.KeepsTemplate ? (o.Source.Template.Length > 0 ? o.Source.Template : "none")
                                    : row.DropsTemplate ? "none" : row.Template;
                    if (!row.KeepsTemplate)
                    {
                        try
                        {
                            ElementId tid = ElementId.InvalidElementId;
                            if (row.DropsTemplate || o.Templates.TryGetValue(row.Template, out tid))
                            {
                                if (!dup.ViewTemplateId.Equals(tid)) dup.ViewTemplateId = tid;
                            }
                            else
                            {
                                template = o.Source.Template.Length > 0 ? o.Source.Template : "none";
                                notes.Add(Py.Fmt("keeps the original's template: the model has no view template {0} for it", row.Template));
                            }
                        }
                        catch (Exception ex)
                        {
                            template = o.Source.Template.Length > 0 ? o.Source.Template : "none";
                            notes.Add(Py.Fmt("keeps the original's template ({0})", ex.Message.Trim()));
                        }
                    }

                    try
                    {
                        Doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }

                    // on its sheet
                    string said;
                    if (ViewPlaceRevit.PutOn(Doc, sheet, dup, out said, null, null, o.Place, o.Looks)) placed++;
                    notes.Insert(0, said.TrimEnd('.'));

                    // its mark: a section, a callout or an elevation has one in other views; a plan has none to speak of
                    bool marked = HAVE_MARKS.Contains(dup.ViewType);
                    if (choice.Marker)
                    {
                        if (marked) mark = "shown";
                    }
                    else if (marked || ViewPlaceRevit.MarksOf(Doc, dup).Count > 0)
                    {
                        string hid;
                        bool hidden = ViewPlaceRevit.HideMark(Doc, dup, out hid);
                        if (marked || hid != ViewPlaceRevit.SHOWN_NOWHERE)
                        {
                            mark = hidden ? "hidden" : "shown";
                            notes.Add("its mark is " + hid);
                        }
                    }

                    table.Add(new List<object>
                    {
                        output.Linkify(dup.Id, ViewPlaceRevit.NameOf(dup)), row.Of.Name, row.On.Label, type, template, mark,
                        string.Join("; ", notes),
                    });
                }
                if (made > 0) t.Commit();
                else t.RollBack();
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                Forms.Alert(Py.Fmt("Failed, nothing was duplicated:\n\n{0}", ex.Message), title: TITLE, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 5. The report
            // -----------------------------------------------------------------
            output.PrintMd("### Duplicate and Place");
            output.PrintMd(Py.Fmt("**{0}**  |  **Detailing:** {1}  |  **Section marks of the duplicates:** {2}",
                                  ViewPlace.MadeLine(choice.Rows.Count, made, placed),
                                  choice.Detailing ? "taken along" : "left behind",
                                  choice.Marker ? "shown" : "hidden"));
            output.PrintTable(table.Select(r => (IEnumerable<object>)r),
                              new[] { "Duplicate", "Of", "Sheet", "Type", "View template", "Mark", "What was done" });
            if (refused.Count > 0)
                output.PrintMd("**Left out:** Revit will not duplicate " + string.Join(", ", refused) + ".");
            if (made == 0)
                Forms.Alert("No duplicate was made - see the output window for why.", title: TITLE);
        }

        private static bool IsTemplate(View v)
        {
            try { return v != null && v.IsTemplate; }
            catch (Exception) { return false; }
        }

        /// <summary>A view as the dialog needs it: its name and title, where it is, and the types and templates it may be given.</summary>
        private Origin Describe(View v, List<View> templates)
        {
            var o = new Origin { View = v };
            var s = new ViewPlace.Source { Key = RevitUtil.IdValue(v.Id).ToString(), Name = ViewPlaceRevit.NameOf(v) };

            string title = "";
            try
            {
                Parameter p = v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION);
                if (p != null && p.HasValue) title = (p.AsString() ?? "").Trim();
            }
            catch (Exception)
            {
            }
            s.Title = title.Length > 0 ? title : s.Name;

            Viewport on = v.ViewType == ViewType.Legend ? null : ViewPlaceRevit.ViewportOf(Doc, v);
            if (on != null)
            {
                s.OnSheet = ViewPlaceRevit.Label(ViewPlaceRevit.SheetOf(Doc, on));
                o.Place = ViewPlaceRevit.PlaceOf(Doc, on);
                o.Looks = ViewPlaceRevit.Looks.Of(on);
            }

            // the types it may be given, its own among them
            var typeIds = new List<ElementId>();
            try
            {
                typeIds.AddRange(v.GetValidTypes());
            }
            catch (Exception)
            {
            }
            ElementId own = ElementId.InvalidElementId;
            try { own = v.GetTypeId(); } catch (Exception) { }
            if (own != ElementId.InvalidElementId && !typeIds.Any(i => i.Equals(own))) typeIds.Add(own);
            var kinds = new List<(ElementId id, string family, string name)>();
            foreach (ElementId id in typeIds)
            {
                var et = Doc.GetElement(id) as ElementType;
                if (et == null) continue;
                string family = "", name = "";
                try { family = et.FamilyName ?? ""; } catch (Exception) { }
                try { name = et.Name ?? ""; } catch (Exception) { }
                kinds.Add((id, family, name));
            }
            kinds = kinds.OrderBy(k => k.family, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(k => k.name, StringComparer.OrdinalIgnoreCase).ToList();
            List<string> labels = ViewPlace.TypeLabels(kinds.Select(k => k.family).ToList(), kinds.Select(k => k.name).ToList());
            for (int i = 0; i < kinds.Count; i++)
            {
                o.Types[labels[i]] = kinds[i].id;
                s.Types.Add(labels[i]);
                if (kinds[i].id.Equals(own)) s.Type = labels[i];
            }

            // the view templates it may be given
            ElementId has = ElementId.InvalidElementId;
            try { has = v.ViewTemplateId; } catch (Exception) { }
            foreach (View tpl in templates)
            {
                bool fits;
                try
                {
                    fits = v.IsValidViewTemplate(tpl.Id);
                }
                catch (Exception)
                {
                    fits = false;
                }
                string name = ViewPlaceRevit.NameOf(tpl);
                if (tpl.Id.Equals(has)) s.Template = name;
                if (!fits || name.Length == 0 || o.Templates.ContainsKey(name)) continue;
                o.Templates[name] = tpl.Id;
                s.Templates.Add(name);
            }

            o.Source = s;
            return o;
        }
    }
}
