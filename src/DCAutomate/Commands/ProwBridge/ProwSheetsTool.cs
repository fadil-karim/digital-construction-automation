using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>
    /// PRoW Bridge > More > Create Sheets, the dialog of before the window:
    /// bring the model's sheets in line with the
    /// PRoW drawing register. It makes the sheets the model does not have yet
    /// and gives the sheets it has the register's number and name where they
    /// carry others.
    ///
    /// A drawing's sheet is the one whose drawing number, as the title block
    /// writes it, ends in the drawing's S-number. Where the model keeps the
    /// number in parts - this project's title block writes Project Number,
    /// SHEET_Number01 to 05 and Sheet Number, so Sheet Number 0030 is
    /// HTR-GHD-ZZ-BD-DR-S-0030 - Sheet Number takes only the last part and
    /// the parts parameters the rest. A drawing that has its sheet is locked
    /// out, and so is one whose Sheet Number another sheet has. Names can go
    /// in capitals; the sheets' other parameters (Drawn By, status ...) can
    /// be filled in as on a sheet already done.
    ///
    /// Nothing changes before a list shows every new sheet, and every
    /// difference on the sheets in the model as it is and as it will be,
    /// each with a tick. The new sheets take the title block the model's
    /// PRoW sheets already use. One undo step.
    /// </summary>
    /// <remarks>
    /// Not a ribbon button any more: the window opens it (ProwSession), and the
    /// button itself falls back on it if the window cannot be opened.
    /// </remarks>
    public sealed class ProwSheetsTool : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Prow.DataSet data = ProwRevit.LoadData();
            ProwRevit.ModelSheets model = ProwRevit.ReadSheets(Doc, values: true);
            Prow.Numbering n = model.Numbering;
            JObj settings = Config.LoadSettings();
            bool split = settings.GetBool(ProwRevit.SETTINGS_SHEET_SPLIT, true);
            bool caps = settings.GetBool(ProwRevit.SETTINGS_SHEET_CAPS, true);
            bool fill = settings.GetBool(ProwRevit.SETTINGS_SHEET_FILL, true);

            // the sheets to fill the others in from: the PRoW drawings' first, then those with most filled in
            Dictionary<string, Prow.ModelSheet> byDrawing = Prow.SheetsByDrawing(model.Sheets, n, data.Register);
            var drawingOf = new Dictionary<long, string>();
            foreach (KeyValuePair<string, Prow.ModelSheet> kv in byDrawing) drawingOf[kv.Value.Id] = kv.Key;
            List<ProwSheetsWindow.Source> sources = model.Sheets
                .Where(s => !s.Placeholder)
                .Select(s => new { Sheet = s, Count = Prow.FillValues(s, n).Count, Drawing = Py.Get(drawingOf, s.Id, null) })
                .Where(x => x.Count > 0)
                .OrderBy(x => x.Drawing != null ? 0 : 1).ThenByDescending(x => x.Count)
                .ThenBy(x => Prow.DrawingNumber(x.Sheet, n), StringComparer.Ordinal)
                .Select(x => new ProwSheetsWindow.Source
                {
                    Sheet = x.Sheet,
                    Label = Py.Fmt("{0}   ({1}{2} filled in)", x.Sheet.Label, x.Drawing != null ? x.Drawing + ", " : "",
                                   x.Count == 1 ? "1 value" : x.Count + " values"),
                })
                .ToList();
            Func<Prow.SheetOptions, Prow.SheetPlan> planner = o => Prow.PlanSheets(data.Register, model.Sheets, n, o);

            Prow.SheetPlan first = planner(new Prow.SheetOptions
            {
                Split = split, Caps = caps, FillFrom = fill && sources.Count > 0 ? sources[0].Sheet : null,
            });
            if (!first.Makeable.Any() && !first.Updates.Any())
            {
                List<Prow.DrawingPlan> locked = first.Missing.Where(d => d.Locked != null).ToList();
                int have = first.Drawings.Count(d => d.Sheet != null);
                string why = string.Join("\n", locked.Select(d => Py.Fmt("- {0}: {1}", d.Entry.Id, d.Locked)));
                string msg = locked.Count == 0
                    ? Py.Fmt("Every drawing in the PRoW register has a sheet in this model, numbered and named as the register " +
                             "says ({0} drawings).", have)
                    : have == 0
                        ? Py.Fmt("None of the PRoW register's {0} drawings has a sheet in this model, and none can be made:\n\n{1}",
                                 locked.Count, why)
                        : Py.Fmt("{0} of the PRoW register's {1} drawings {2} a sheet in this model, numbered and named as the " +
                                 "register says. No sheet can be made for the other {3}:\n\n{4}",
                                 have, have + locked.Count, have == 1 ? "has" : "have", locked.Count, why);
                Forms.Alert(msg, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 1. What to do: shown, and ticked, before anything changes
            // -----------------------------------------------------------------
            string intro = "Nothing changes until OK, and OK is one undo step. ";
            intro += n.HasParts
                ? Py.Fmt("The title block writes the drawing number from Project Number ({0}), {1} and Sheet Number: a drawing's sheet " +
                         "is the one whose number, so written, ends in the drawing's S-number. ",
                         n.ProjectNumber.Length > 0 ? n.ProjectNumber : "empty", n.PartsLabel)
                : "A drawing's sheet is the one whose number ends in the drawing's S-number. ";
            intro += "New sheets take the title block the PRoW sheets already use.";
            var win = new ProwSheetsWindow(intro, n, sources, split, caps, fill, planner);
            win.ShowDialog();
            ProwSheetsWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            try
            {
                if (n.HasParts) settings[ProwRevit.SETTINGS_SHEET_SPLIT] = choice.Split;
                settings[ProwRevit.SETTINGS_SHEET_CAPS] = choice.Caps;
                if (sources.Count > 0) settings[ProwRevit.SETTINGS_SHEET_FILL] = choice.Fill;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }
            Prow.SheetPlan plan = choice.Plan;
            List<Prow.DrawingPlan> make = plan.Makeable.Where(d => choice.Make.Contains(d.Entry.Id)).ToList();
            Dictionary<string, string> give = plan.Fill.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

            // -----------------------------------------------------------------
            // 2. The title block, for new sheets
            // -----------------------------------------------------------------
            ElementId titleBlock = ElementId.InvalidElementId;
            if (make.Count > 0)
            {
                titleBlock = TitleBlock(byDrawing.Values.Select(model.Of), choice.Options.FillFrom != null ? model.Of(choice.Options.FillFrom) : null);
                if (titleBlock == null) throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 3. The sheets
            // -----------------------------------------------------------------
            var made = new List<(Prow.DrawingPlan Plan, ViewSheet Sheet, List<string> Problems)>();
            var changed = new List<(Prow.DrawingPlan Plan, ViewSheet Sheet, List<string> Was, List<string> Problems)>();
            var t = new Transaction(Doc, Brand.Text("pyMEP: PRoW sheets"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (Prow.DrawingPlan d in plan.Updates)
                {
                    string id = d.Entry.Id;
                    bool number = d.Renumber && d.RenumberBlocked == null && choice.Renumber.Contains(id);
                    bool parts = d.Reparts && choice.Reparts.Contains(id);
                    bool name = d.Rename && choice.Rename.Contains(id);
                    bool fillIn = d.Fill.Count > 0 && choice.FillIn.Contains(id);
                    ViewSheet sheet = model.Of(d.Sheet);
                    if (sheet == null || !(number || parts || name || fillIn)) continue;
                    FamilyInstance tb = ProwRevit.TitleBlockOn(Doc, sheet);
                    var was = new List<string>();
                    var problems = new List<string>();
                    if (number)
                    {
                        string before = sheet.SheetNumber;
                        if (SetNumber(sheet, d.Number, problems)) was.Add("Sheet Number " + before);
                    }
                    if (parts && SetParts(sheet, tb, n, d.Parts, problems)) was.Add(Py.Fmt("{0} {1}", n.PartsLabel, Prow.PartsText(d.Sheet.Parts)));
                    if (name)
                    {
                        string before = sheet.Name;
                        if (SetName(sheet, d.Name, problems)) was.Add(Py.Fmt("named \"{0}\"", before));
                    }
                    if (fillIn)
                    {
                        List<string> filled = Fill(sheet, tb, d.Fill, give, problems);
                        if (filled.Count > 0) was.Add("filled in " + string.Join(", ", filled));
                    }
                    changed.Add((d, sheet, was, problems));
                }

                if (make.Count > 0)
                {
                    var symbol = Doc.GetElement(titleBlock) as FamilySymbol;
                    if (symbol != null && !symbol.IsActive) symbol.Activate();
                }
                // each numbered as soon as it is made, so that none holds a number Revit gave it that another wants
                foreach (Prow.DrawingPlan d in make)
                {
                    ViewSheet sheet = ViewSheet.Create(Doc, titleBlock);
                    var problems = new List<string>();
                    SetNumber(sheet, d.Number, problems);
                    SetName(sheet, d.Name, problems);
                    made.Add((d, sheet, problems));
                }
                if (made.Count > 0)
                {
                    Doc.Regenerate();
                    foreach (var m in made)
                    {
                        FamilyInstance tb = ProwRevit.TitleBlockOn(Doc, m.Sheet);
                        if (plan.Split && m.Plan.Parts != null) SetParts(m.Sheet, tb, n, m.Plan.Parts, m.Problems);
                        if (m.Plan.Fill.Count > 0) Fill(m.Sheet, tb, m.Plan.Fill, give, m.Problems);
                    }
                }
                t.Commit();
            }
            catch (Exception ex)
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                Forms.Alert("The sheets could not be changed: " + ex.Message, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 4. Report
            // -----------------------------------------------------------------
            ProwRevit.ModelSheets after = ProwRevit.ReadSheets(Doc);
            Func<ViewSheet, string> drawingNumber = sheet =>
            {
                Prow.ModelSheet s = after.Sheets.FirstOrDefault(x => x.Id == RevitUtil.IdValue(sheet.Id));
                return s != null ? Prow.DrawingNumber(s, after.Numbering) : sheet.SheetNumber;
            };
            if (made.Count > 0)
            {
                var rows = made.Select(m => (IEnumerable<object>)new List<object>
                {
                    output.Linkify(m.Sheet.Id, m.Sheet.SheetNumber), drawingNumber(m.Sheet), m.Sheet.Name,
                    m.Plan.Entry.HasData ? "markups ready" : "no markups yet",
                    m.Plan.Fill.Count > 0 ? m.Plan.Fill.Count + " filled in" : "", string.Join("; ", m.Problems),
                }).ToList();
                output.PrintTable(rows, new List<string> { "Sheet", "Drawing number", "Name", "PRoW", "Parameters", "" },
                                  title: Py.Fmt("PRoW: {0} new sheets", made.Count));
            }
            if (changed.Count > 0)
            {
                var rows = changed.Select(c => (IEnumerable<object>)new List<object>
                {
                    output.Linkify(c.Sheet.Id, c.Sheet.SheetNumber), drawingNumber(c.Sheet), c.Sheet.Name,
                    string.Join("; ", c.Was), string.Join("; ", c.Problems),
                }).ToList();
                output.PrintTable(rows, new List<string> { "Sheet", "Drawing number", "Name", "Was", "" },
                                  title: Py.Fmt("PRoW: {0} sheets brought in line with the register", changed.Count));
            }
            var left = new List<string>();
            foreach (Prow.DrawingPlan d in plan.Updates)
            {
                string id = d.Entry.Id;
                if (d.Renumber && d.RenumberBlocked != null)
                    left.Add(Py.Fmt("- {0} Sheet Number {1}: the register's {2} cannot be given, {3}", id, d.Sheet.Number, d.Number, d.RenumberBlocked));
                else if (d.Renumber && !choice.Renumber.Contains(id))
                    left.Add(Py.Fmt("- {0} Sheet Number {1}: the register's is {2}", id, d.Sheet.Number, d.Number));
                if (d.Reparts && !choice.Reparts.Contains(id))
                    left.Add(Py.Fmt("- {0} {1} {2}: the register's are {3}", id, n.PartsLabel, Prow.PartsText(d.Sheet.Parts), Prow.PartsText(d.Parts)));
                if (d.Rename && !choice.Rename.Contains(id))
                    left.Add(Py.Fmt("- {0} name \"{1}\": the register's is \"{2}\"", id, d.Sheet.Name, d.Name));
                if (d.Fill.Count > 0 && !choice.FillIn.Contains(id))
                    left.Add(Py.Fmt("- {0} not filled in: {1}", id, string.Join(", ", d.Fill)));
            }
            if (left.Count > 0) output.PrintMd("Left as they are (unticked):\n\n" + string.Join("\n", left));
            List<Prow.DrawingPlan> notMade = plan.Makeable.Where(d => !choice.Make.Contains(d.Entry.Id)).ToList();
            if (notMade.Count > 0)
                output.PrintMd(Py.Fmt("Not made (unticked): {0}.", string.Join(", ", notMade.Select(d => d.DrawingNumber))));
            List<Prow.DrawingPlan> lockedOut = plan.Missing.Where(d => d.Locked != null).ToList();
            if (lockedOut.Count > 0)
                output.PrintMd("No sheet could be made for:\n\n" +
                               string.Join("\n", lockedOut.Select(d => Py.Fmt("- {0} {1}: {2}", d.Entry.Id, d.DrawingNumber, d.Locked))));
        }

        private static bool SetNumber(ViewSheet sheet, string number, List<string> problems)
        {
            try
            {
                sheet.SheetNumber = number;
                return true;
            }
            catch (Exception ex)
            {
                problems.Add(Py.Fmt("Sheet Number {0} not taken ({1})", number, ex.Message.Trim()));
                return false;
            }
        }

        private static bool SetName(ViewSheet sheet, string name, List<string> problems)
        {
            try
            {
                sheet.Name = name;
                return true;
            }
            catch (Exception ex)
            {
                problems.Add(Py.Fmt("name not taken ({0})", ex.Message.Trim()));
                return false;
            }
        }

        /// <summary>The parts of the drawing number into their parameters; false where one would not take its part.</summary>
        private static bool SetParts(ViewSheet sheet, FamilyInstance tb, Prow.Numbering n, List<string> parts, List<string> problems)
        {
            bool ok = true;
            for (int i = 0; i < n.Parts.Count && i < parts.Count; i++)
            {
                Parameter p = ProwRevit.SheetParameter(sheet, tb, n.Parts[i]);
                if (p == null || !ProwRevit.SetText(p, parts[i]))
                {
                    problems.Add(Py.Fmt("{0} not set to {1}{2}", n.Parts[i], parts[i], p == null ? " (not on this sheet)" : p.IsReadOnly ? " (read-only)" : ""));
                    ok = false;
                }
            }
            return ok;
        }

        /// <summary>The values given into the sheet's parameters of those names; the names filled in.</summary>
        private static List<string> Fill(ViewSheet sheet, FamilyInstance tb, IEnumerable<string> names, Dictionary<string, string> give,
                                         List<string> problems)
        {
            var done = new List<string>();
            foreach (string name in names)
            {
                string value;
                if (!give.TryGetValue(name, out value)) continue;
                Parameter p = ProwRevit.SheetParameter(sheet, tb, name);
                if (p != null && ProwRevit.SetText(p, value)) done.Add(name);
                else problems.Add(Py.Fmt("{0} not filled in{1}", name, p == null ? " (not on this sheet)" : ""));
            }
            return done;
        }

        /// <summary>
        /// The title block the model's PRoW sheets use (the commonest), else
        /// the one on the sheet filled in from, else the only one loaded,
        /// else the one chosen. InvalidElementId makes sheets without one;
        /// null stops.
        /// </summary>
        private ElementId TitleBlock(IEnumerable<ViewSheet> prowSheets, ViewSheet source)
        {
            var onPRoW = prowSheets.Where(s => s != null && !s.IsPlaceholder).Select(s => ProwRevit.TitleBlockOn(Doc, s)).Where(tb => tb != null)
                .GroupBy(tb => RevitUtil.IdValue(tb.GetTypeId())).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (onPRoW != null) return onPRoW.First().GetTypeId();
            FamilyInstance onSource = source != null ? ProwRevit.TitleBlockOn(Doc, source) : null;
            if (onSource != null) return onSource.GetTypeId();
            List<FamilySymbol> types = new FilteredElementCollector(Doc).OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsElementType().OfType<FamilySymbol>().ToList();
            if (types.Count == 1) return types[0].Id;
            if (types.Count == 0)
            {
                bool go = Forms.Alert("The model has no title block loaded. Make the sheets without one?",
                                      ok: false, yes: true, no: true);
                return go ? ElementId.InvalidElementId : null;
            }
            var used = new Dictionary<long, int>();
            foreach (FamilyInstance tb in new FilteredElementCollector(Doc).OfCategory(BuiltInCategory.OST_TitleBlocks)
                         .WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                long k = RevitUtil.IdValue(tb.GetTypeId());
                used[k] = Py.Get(used, k, 0) + 1;
            }
            List<FamilySymbol> ordered = types.OrderByDescending(s => Py.Get(used, RevitUtil.IdValue(s.Id), 0))
                .ThenBy(s => s.FamilyName + ": " + s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            FamilySymbol chosen = Forms.SelectFromList(
                ordered, "PRoW: title block for the new sheets", "Use",
                name: s => Py.Fmt("{0}: {1}  (on {2} sheets)", s.FamilyName, s.Name, Py.Get(used, RevitUtil.IdValue(s.Id), 0)));
            return chosen != null ? chosen.Id : null;
        }
    }
}
