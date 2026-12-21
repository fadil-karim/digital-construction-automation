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
    /// PRoW Bridge > Create Sheets: bring the model's sheets in line with the
    /// PRoW drawing register. It makes the sheets the model does not have yet
    /// - the "new drawings" of the dashboard - numbered and named as the
    /// dashboard shows them (HTR-GHD-PR-BD-DR-S-0031, "West abutment layout"),
    /// and gives the sheets it has the register's number and name where they
    /// carry others (the current set numbers some HTR-GHD-ZZ-...).
    ///
    /// A drawing's sheet is the one whose number ends in its S-number. Nothing
    /// changes before a list shows every new sheet, and every number and name
    /// to change as it is and as it will be, each with a tick: all of it, a
    /// sheet at a time or one number or name at a time. The new sheets take
    /// the title block the model's PRoW sheets already use, else the one
    /// chosen. One undo step.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProwCreateSheetsCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Prow.DataSet data = ProwRevit.LoadData();
            Dictionary<string, ViewSheet> have = ProwRevit.SheetsByDrawing(Doc, data.Register);
            var known = new Dictionary<string, (string Number, string Name)>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, ViewSheet> kv in have) known[kv.Key] = (kv.Value.SheetNumber, kv.Value.Name);
            Prow.SheetPlan plan = Prow.PlanSheets(data.Register, known);
            if (plan.Missing.Count == 0 && plan.Updates.Count == 0)
            {
                Forms.Alert(Py.Fmt("Every drawing in the PRoW register has a sheet in this model, numbered and named as " +
                                   "the register says ({0} drawings, matched by the S-number their sheet numbers end in).",
                                   data.Register.Count),
                            exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 1. What to do: shown, and ticked, before anything changes
            // -----------------------------------------------------------------
            var newSheets = plan.Missing.Select(r => new ProwSheetsWindow.NewSheet
            {
                Key = r.Id, Number = r.Number, Name = r.Title, Hint = r.HasData ? "" : "no markups yet",
            }).ToList();
            var changes = plan.Updates.Select(u => new ProwSheetsWindow.Change
            {
                Key = u.Entry.Id, Label = u.Entry.Id,
                NumberNow = u.Number, NumberNew = u.Renumber ? u.Entry.Number : null,
                NameNow = u.Name, NameNew = u.Rename ? u.Entry.Title : null,
            }).ToList();
            string intro = "Nothing changes until OK, and OK is one undo step. A drawing's sheet is the one whose " +
                           "number ends in its S-number; new sheets take the title block the PRoW sheets already use.";
            if (plan.InLine > 0)
                intro += Py.Fmt(" {0} already {1} the register's number and name.",
                                plan.InLine == 1 ? "1 sheet" : plan.InLine + " sheets", plan.InLine == 1 ? "has" : "have");
            var win = new ProwSheetsWindow(intro, newSheets, changes);
            win.ShowDialog();
            ProwSheetsWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            List<Prow.RegisterEntry> pick = plan.Missing.Where(r => choice.Make.Contains(r.Id)).ToList();
            var updates = plan.Updates
                .Select(u => (Update: u, Renumber: u.Renumber && choice.Renumber.Contains(u.Entry.Id),
                              Rename: u.Rename && choice.Rename.Contains(u.Entry.Id)))
                .ToList();

            // -----------------------------------------------------------------
            // 2. The title block, for new sheets
            // -----------------------------------------------------------------
            ElementId titleBlock = ElementId.InvalidElementId;
            if (pick.Count > 0)
            {
                titleBlock = TitleBlock(have);
                if (titleBlock == null) throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 3. The sheets
            // -----------------------------------------------------------------
            var made = new List<(Prow.RegisterEntry Entry, ViewSheet Sheet, string Problem)>();
            var changed = new List<(Prow.SheetUpdate Update, ViewSheet Sheet, string Was, string Problem)>();
            var t = new Transaction(Doc, Brand.Text("pyMEP: PRoW sheets"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (var u in updates.Where(x => x.Renumber || x.Rename))
                {
                    ViewSheet sheet = have[u.Update.Entry.Id];
                    var was = new List<string>();
                    string problem = null;
                    if (u.Renumber)
                    {
                        string before = sheet.SheetNumber;
                        try
                        {
                            sheet.SheetNumber = u.Update.Entry.Number;
                            was.Add("number " + before);
                        }
                        catch (Exception ex)
                        {
                            problem = Py.Fmt("number {0} not taken ({1})", u.Update.Entry.Number, ex.Message.Trim());
                        }
                    }
                    if (u.Rename)
                    {
                        string before = sheet.Name;
                        try
                        {
                            sheet.Name = u.Update.Entry.Title;
                            was.Add(Py.Fmt("name \"{0}\"", before));
                        }
                        catch (Exception ex)
                        {
                            problem = (problem != null ? problem + "; " : "") + Py.Fmt("name not taken ({0})", ex.Message.Trim());
                        }
                    }
                    changed.Add((u.Update, sheet, string.Join(", ", was), problem));
                }
                if (pick.Count > 0)
                {
                    var symbol = Doc.GetElement(titleBlock) as FamilySymbol;
                    if (symbol != null && !symbol.IsActive) symbol.Activate();
                }
                foreach (Prow.RegisterEntry r in pick)
                {
                    ViewSheet sheet = ViewSheet.Create(Doc, titleBlock);
                    string problem = null;
                    try
                    {
                        sheet.SheetNumber = r.Number;
                    }
                    catch (Exception ex)
                    {
                        problem = Py.Fmt("number {0} not taken ({1})", r.Number, ex.Message.Trim());
                    }
                    try
                    {
                        sheet.Name = r.Title;
                    }
                    catch (Exception ex)
                    {
                        problem = (problem != null ? problem + "; " : "") + Py.Fmt("name not taken ({0})", ex.Message.Trim());
                    }
                    made.Add((r, sheet, problem));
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
            if (made.Count > 0)
            {
                var rows = made.Select(m => (IEnumerable<object>)new List<object>
                {
                    output.Linkify(m.Sheet.Id, m.Sheet.SheetNumber), m.Sheet.Name,
                    m.Entry.HasData ? "markups ready" : "no markups yet", m.Problem ?? "",
                }).ToList();
                output.PrintTable(rows, new List<string> { "Sheet", "Name", "PRoW", "" },
                                  title: Py.Fmt("PRoW: {0} new sheets", made.Count));
            }
            if (changed.Count > 0)
            {
                var rows = changed.Select(c => (IEnumerable<object>)new List<object>
                {
                    output.Linkify(c.Sheet.Id, c.Sheet.SheetNumber), c.Sheet.Name, c.Was, c.Problem ?? "",
                }).ToList();
                output.PrintTable(rows, new List<string> { "Sheet", "Name", "Was", "" },
                                  title: Py.Fmt("PRoW: {0} sheets given the register's number and name", changed.Count));
            }
            var left = new List<string>();
            foreach (var u in updates)
            {
                if (u.Update.Renumber && !u.Renumber)
                    left.Add(Py.Fmt("- {0} number {1}: the register's is {2}", u.Update.Entry.Id, u.Update.Number, u.Update.Entry.Number));
                if (u.Update.Rename && !u.Rename)
                    left.Add(Py.Fmt("- {0} name \"{1}\": the register's is \"{2}\"", u.Update.Entry.Id, u.Update.Name, u.Update.Entry.Title));
            }
            if (left.Count > 0) output.PrintMd("Left as they are (unticked):\n\n" + string.Join("\n", left));
            int skipped = plan.Missing.Count - pick.Count;
            if (skipped > 0)
                output.PrintMd(Py.Fmt("Not made (unticked): {0}.", string.Join(", ", plan.Missing.Where(r => !choice.Make.Contains(r.Id))
                                                                                           .Select(r => r.Number))));
        }

        /// <summary>
        /// The title block the model's PRoW sheets use (the commonest), else
        /// the only one loaded, else the one chosen. InvalidElementId makes
        /// sheets without one; null stops.
        /// </summary>
        private ElementId TitleBlock(Dictionary<string, ViewSheet> have)
        {
            var onPRoW = have.Values.Select(s => ProwRevit.TitleBlockOn(Doc, s)).Where(tb => tb != null)
                .GroupBy(tb => RevitUtil.IdValue(tb.GetTypeId())).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (onPRoW != null) return onPRoW.First().GetTypeId();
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
