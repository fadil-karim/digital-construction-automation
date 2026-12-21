using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// PRoW Bridge > Create Sheets: make the sheets of the PRoW drawing
    /// register that the model does not have yet - the "new drawings" of the
    /// dashboard - numbered and named as the dashboard shows them
    /// (HTR-GHD-PR-BD-DR-S-0031, "West abutment layout").
    ///
    /// A drawing counts as in the model when a sheet number ends in its
    /// S-number, whatever comes before it (the current set numbers some
    /// HTR-GHD-ZZ-...). The new sheets take the title block the model's PRoW
    /// sheets already use, else the one chosen. Sheets that exist are not
    /// touched; where the register gives one another title, the output says
    /// so.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProwCreateSheetsCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Prow.DataSet data = ProwRevit.LoadData();
            Dictionary<string, ViewSheet> have = ProwRevit.SheetsByDrawing(Doc);
            List<Prow.RegisterEntry> missing = data.Register.Where(r => !have.ContainsKey(r.Id)).ToList();
            if (missing.Count == 0)
            {
                Forms.Alert(Py.Fmt("Every drawing in the PRoW register has a sheet in this model ({0} drawings, " +
                                   "matched by the S-number their sheet numbers end in).", data.Register.Count),
                            exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 1. Which drawings
            // -----------------------------------------------------------------
            List<Prow.RegisterEntry> pick = Forms.SelectManyFromList(
                missing, "PRoW: new drawings to make sheets for", "Create Sheets",
                name: r => r.Number + "    " + r.Title + (r.HasData ? "" : "    (no markups yet)"),
                isChecked: r => true);
            if (pick == null || pick.Count == 0) throw Script.Exit();

            // -----------------------------------------------------------------
            // 2. The title block
            // -----------------------------------------------------------------
            ElementId titleBlock = TitleBlock(have);
            if (titleBlock == null) throw Script.Exit();

            // -----------------------------------------------------------------
            // 3. The sheets
            // -----------------------------------------------------------------
            var made = new List<(Prow.RegisterEntry Entry, ViewSheet Sheet, string Problem)>();
            var t = new Transaction(Doc, Brand.Text("pyMEP: PRoW sheets"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                var symbol = Doc.GetElement(titleBlock) as FamilySymbol;
                if (symbol != null && !symbol.IsActive) symbol.Activate();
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
                Forms.Alert("The sheets could not be made: " + ex.Message, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 4. Report
            // -----------------------------------------------------------------
            var rows = made.Select(m => (IEnumerable<object>)new List<object>
            {
                output.Linkify(m.Sheet.Id, m.Sheet.SheetNumber), m.Sheet.Name,
                m.Entry.HasData ? "markups ready" : "no markups yet", m.Problem ?? "",
            }).ToList();
            output.PrintTable(rows, new List<string> { "Sheet", "Name", "PRoW", "" },
                              title: Py.Fmt("PRoW: {0} new sheets", made.Count));
            var renamed = new List<string>();
            foreach (Prow.RegisterEntry r in data.Register)
            {
                ViewSheet s;
                if (!have.TryGetValue(r.Id, out s)) continue;
                if (!string.Equals((s.Name ?? "").Trim(), r.Title.Trim(), StringComparison.OrdinalIgnoreCase))
                    renamed.Add(Py.Fmt("- {0} \"{1}\": the register calls it \"{2}\"", s.SheetNumber, s.Name, r.Title));
            }
            if (renamed.Count > 0)
                output.PrintMd("Sheets already in the model, left as they are:\n\n" + string.Join("\n", renamed));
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
