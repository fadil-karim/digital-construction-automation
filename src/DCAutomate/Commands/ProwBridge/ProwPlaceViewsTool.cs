using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;
using DCAutomate.UI;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Commands
{
    /// <summary>
    /// PRoW Bridge > More > Place Views, the dialog of before the window:
    /// find the drafting views of the PRoW
    /// drawings and put them on their sheets, where they sit on the PDF.
    ///
    /// A view is found by its name - Drafting Views names them
    /// "S-0031 - WEST ABUTMENT SECTION A-A" - in any case, or with spaces and
    /// punctuation aside, or by the markups Drafting Views drew in it; a name
    /// that differs only in case goes into capitals. Its sheet is its
    /// drawing's, as Create Sheets finds it. A view the markups were drawn in
    /// is placed by its corner, exactly; one drawn by hand is centred on
    /// where the view is on the PDF.
    ///
    /// The tree by sheet shows each view: to tick, or greyed out with the
    /// reason - not found, no sheet yet, already on a sheet, or empty. Each
    /// sheet's notes and lists outside its views - by the title block, in
    /// the border's right-hand column - can be drawn on the sheet as well,
    /// in place of those drawn there before; a note the sheet has already by
    /// hand or in a legend (the safety box) is not doubled. One undo step.
    /// </summary>
    /// <remarks>
    /// Not a ribbon button any more: the window opens it (ProwSession), and the
    /// button itself falls back on it if the window cannot be opened.
    /// </remarks>
    public sealed class ProwPlaceViewsTool : DcaCommand
    {
        private const string SheetNotes = "|notes";
        private const string OnItsSheet = "on its sheet already";

        protected override void Run()
        {
            Output output = Script.GetOutput();
            Prow.DataSet data = ProwRevit.LoadData();
            Dictionary<string, ViewSheet> modelSheets = ProwRevit.SheetsByDrawing(Doc, data.Register);
            Dictionary<string, ViewDrafting> found = ProwRevit.FindDraftingViews(Doc, data);

            // -----------------------------------------------------------------
            // 1. What can go on the sheets
            // -----------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            JArr last = settings.GetArr(ProwRevit.SETTINGS_PLACE_SKIP);
            var skip = last != null ? new HashSet<string>(last.Select(x => Py.Str(x)), StringComparer.Ordinal) : new HashSet<string>();
            var tree = new List<ProwViewsWindow.Node>();
            var opts = new ProwPlan.Options { Titles = true };
            var there = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (Prow.SheetDef s in data.Sheets)
            {
                List<Prow.Element> notes = s.Elements.Where(e => Prow.ZoneOf(e) == Prow.Zone.Sheet && ProwPlan.Wanted(e, opts)).ToList();
                if (s.Views.Count == 0 && notes.Count == 0) continue;
                ViewSheet sheet;
                modelSheets.TryGetValue(s.Id, out sheet);
                there[s.Id] = ProwRevit.OnSheetAlready(Doc, sheet, notes);
                int toDraw = notes.Count(e => !there[s.Id].Contains(e.Id));
                string noSheet = sheet == null ? "no sheet yet: Create Sheets makes it"
                    : sheet.IsPlaceholder ? Py.Fmt("sheet {0} is a placeholder", sheet.SheetNumber) : null;
                var node = new ProwViewsWindow.Node
                {
                    Key = s.Id, Text = s.Id + "  " + s.Title, Hint = sheet != null ? "sheet " + sheet.SheetNumber : null, Locked = noSheet,
                };
                foreach (Prow.ViewDef vd in s.Views)
                {
                    ViewDrafting view;
                    found.TryGetValue(vd.Id, out view);
                    string locked = Lock(vd, view, sheet, noSheet);
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = vd.Id, Text = vd.Title, Locked = locked, Checked = !skip.Contains(vd.Id),
                        Hint = view != null ? Py.Fmt("{0} · 1:{1}", view.Name, view.Scale) : null,
                    });
                }
                if (notes.Count > 0)
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = s.Id + SheetNotes, Text = "The sheet's notes",
                        Locked = noSheet != null ? "" : toDraw == 0 ? OnItsSheet : null,
                        Hint = toDraw == 0 ? null
                            : Py.Fmt("{0} {1} outside the views, drawn on the sheet", toDraw, toDraw == 1 ? "note" : "notes and lists"),
                        Checked = !skip.Contains(s.Id + SheetNotes),
                    });
                tree.Add(node);
            }
            if (!tree.Any(n => n.Locked == null && n.Children.Any(c => c.Locked == null)))
            {
                int views = data.Sheets.Sum(s => s.Views.Count);
                Forms.Alert(Py.Fmt("Nothing to place. Of the {0} views of the PRoW drawings, {1} {2} a drafting view in this model, and " +
                                   "every one found is on a sheet already or has no sheet to go on.\n\nDrafting Views makes the views, " +
                                   "named after the drawing and the view (S-0031 - WEST ABUTMENT SECTION A-A); Create Sheets makes " +
                                   "the sheets.", views, found.Count, found.Count == 1 ? "has" : "have"),
                            exitscript: true);
                throw Script.Exit();
            }
            var init = new ProwViewsWindow.Choice { Titles = true };
            List<string> textTypes, regionTypes;
            ProwTypeChoice.Init(Doc, settings, init, out textTypes, out regionTypes);
            var win = new ProwViewsWindow(ProwViewsWindow.Mode.Place, "PRoW Place Views",
                                          "The drafting views of the PRoW drawings found in the model, by sheet: tick the ones to " +
                                          "put on their sheets. The types below are for the sheets' notes.",
                                          "Place", null, tree, init, textTypes, regionTypes);
            win.ShowDialog();
            ProwViewsWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            ProwRevit.TypePicks picks = ProwTypeChoice.Picked(settings, choice);
            try
            {
                // what was left unticked, so that views found later start ticked
                IEnumerable<string> open = tree.SelectMany(n => n.Children).Where(c => c.Locked == null).Select(c => c.Key);
                settings[ProwRevit.SETTINGS_PLACE_SKIP] = new JArr(open.Where(k => !choice.Keys.Contains(k))
                                                                       .OrderBy(k => k, StringComparer.Ordinal).Cast<object>());
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // -----------------------------------------------------------------
            // 2. Place, and draw the sheets' notes
            // -----------------------------------------------------------------
            var placed = new List<(Prow.ViewDef Def, View View, string What)>();
            var drawn = new List<(Prow.SheetDef Def, ViewSheet Sheet, ProwRevit.Tally Tally)>();
            var renamed = new List<string>();
            var kit = new ProwRevit.Kit(Doc);
            kit.Choose(picks);
            var t = new Transaction(Doc, Brand.Text("pyMEP: PRoW place views"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (Prow.SheetDef s in data.Sheets)
                {
                    ViewSheet sheet;
                    modelSheets.TryGetValue(s.Id, out sheet);
                    foreach (Prow.ViewDef vd in s.Views.Where(v => choice.Keys.Contains(v.Id)))
                    {
                        ViewDrafting view;
                        if (!found.TryGetValue(vd.Id, out view)) continue;
                        string was = ProwRevit.NameInCaps(view, vd);
                        if (was != null) renamed.Add(Py.Fmt("- {0} \u2192 {1}", was, view.Name));
                        placed.Add((vd, view, ProwRevit.PlaceView(Doc, sheet, view, vd)));
                    }
                    if (choice.Keys.Contains(s.Id + SheetNotes) && sheet != null && !sheet.IsPlaceholder)
                    {
                        Prow.SheetDef def = s;
                        Func<Prow.Element, bool> isNote = e => Prow.ZoneOf(e) == Prow.Zone.Sheet;
                        var tally = new ProwRevit.Tally();
                        ProwRevit.Mapper map = ProwRevit.Mapper.ForSheet(Doc, sheet);
                        map.FindPlane(Doc, sheet, new P(Prow.PaperW / 2, Prow.PaperH / 2));
                        tally.Replaced = ProwRevit.DeleteDrawn(Doc, sheet, new HashSet<string>(def.Elements.Where(isNote).Select(e => e.Id)));
                        var drawer = new ProwRevit.Drawer(Doc, sheet, map, kit, data.Styles, tally);
                        drawer.DrawSheet(def, e => isNote(e) && !there[def.Id].Contains(e.Id), opts);
                        if (there[def.Id].Count > 0) tally.Add(tally.LeftOut, "Notes the sheet has already", there[def.Id].Count);
                        drawer.Finish();
                        drawn.Add((def, sheet, tally));
                    }
                }
                t.Commit();
            }
            catch (Exception ex)
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                Forms.Alert("The views could not be placed: " + ex.Message, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 3. Report
            // -----------------------------------------------------------------
            if (placed.Count > 0)
            {
                var rows = placed.Select(p => (IEnumerable<object>)new List<object>
                {
                    output.Linkify(p.View.Id, p.View.Name), "1:" + p.View.Scale, p.What,
                }).ToList();
                output.PrintTable(rows, new List<string> { "Drafting view", "Scale", "Sheet" },
                                  title: Py.Fmt("PRoW: {0} of {1} views placed", placed.Count(p => p.What.StartsWith("placed", StringComparison.Ordinal)),
                                                placed.Count));
            }
            if (renamed.Count > 0)
                output.PrintMd("Named in capitals:\n\n" + string.Join("\n", renamed));
            foreach (var d in drawn)
                ProwRevit.Report(output, Py.Fmt("{0}: the sheet's notes on {1}", d.Def.Id, d.Sheet.SheetNumber), d.Tally);
            if (kit.TypesMade.Count > 0)
                output.PrintMd("New types, to restyle as you like: " + string.Join(", ", kit.TypesMade) + ".");
            var left = new List<string>();
            foreach (ProwViewsWindow.Node n in tree)
            {
                if (!string.IsNullOrEmpty(n.Locked) && n.Locked != OnItsSheet)
                    left.Add(Py.Fmt("- {0}: {1}", n.Text, n.Locked));
                foreach (ProwViewsWindow.Node c in n.Children.Where(c => !string.IsNullOrEmpty(c.Locked) && c.Locked != OnItsSheet))
                    left.Add(Py.Fmt("- {0} {1}: {2}", n.Key, c.Text, c.Locked));
            }
            if (left.Count > 0) output.PrintMd("Not placed:\n\n" + string.Join("\n", left));
        }

        /// <summary>Why a view cannot be placed; null where it can.</summary>
        private string Lock(Prow.ViewDef vd, ViewDrafting view, ViewSheet sheet, string noSheet)
        {
            if (view == null) return "no drafting view found: Drafting Views makes it as " + vd.Name;
            Viewport on = ProwRevit.ViewportOf(Doc, view);
            if (on != null)
            {
                var other = Doc.GetElement(on.SheetId) as ViewSheet;
                if (sheet != null && on.SheetId.Equals(sheet.Id)) return OnItsSheet;
                return other != null ? "already on sheet " + other.SheetNumber : "already on a sheet";
            }
            if (noSheet != null) return "";
            try
            {
                if (!Viewport.CanAddViewToSheet(Doc, sheet.Id, view.Id)) return "Revit will not place it: is it empty?";
            }
            catch (Exception)
            {
            }
            return null;
        }
    }
}
