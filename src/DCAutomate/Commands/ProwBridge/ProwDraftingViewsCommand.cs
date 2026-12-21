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
    /// PRoW Bridge > Drafting Views: a drafting view for each view of the
    /// PRoW sheets that is ticked in the tree (all of them, or a few), named
    /// "S-0031 - WEST ABUTMENT SECTION A-A" and at the view's scale - the
    /// scale its dimensions measure true at, where the title on the markups
    /// gives another.
    ///
    /// With "Draw each view's markups" the view gets its markups as Revit
    /// annotation, its bottom-left corner at the view's origin. With "Place
    /// each view on its sheet" it goes on the sheet whose number ends in the
    /// drawing's S-number, moved so it sits where it is on the PDF.
    ///
    /// A view made before is used again: its name and scale stay, and the
    /// markups drawn from it are replaced. One undo step.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProwDraftingViewsCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Prow.DataSet data = ProwRevit.LoadData();
            List<Prow.SheetDef> sheets = data.Sheets.Where(s => s.Views.Count > 0).ToList();
            ViewFamilyType draftType = ProwRevit.DraftingType(Doc);
            if (draftType == null)
            {
                Forms.Alert("The model has no drafting view type.", exitscript: true);
                throw Script.Exit();
            }
            Dictionary<string, ViewSheet> modelSheets = ProwRevit.SheetsByDrawing(Doc, data.Register);
            Dictionary<string, ViewDrafting> existing = ProwRevit.DraftingViewsByName(Doc);

            // -----------------------------------------------------------------
            // 1. The views to make, and how
            // -----------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            JArr last = settings.GetArr(ProwRevit.SETTINGS_DRAFT_VIEWS);
            var ticked = last != null ? new HashSet<string>(last.Select(x => Py.Str(x))) : null;
            var tree = new List<ProwViewsWindow.Node>();
            foreach (Prow.SheetDef s in sheets)
            {
                ViewSheet ms;
                modelSheets.TryGetValue(s.Id, out ms);
                var node = new ProwViewsWindow.Node
                {
                    Key = s.Id, Text = s.Id + "  " + s.Title,
                    Hint = ms != null ? "sheet " + ms.SheetNumber : "no sheet yet",
                };
                foreach (Prow.ViewDef v in s.Views)
                {
                    ViewDrafting dv;
                    existing.TryGetValue(v.Name, out dv);
                    int n = s.Elements.Count(e => e.ViewId == v.Id);
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = v.Id, Text = v.Title,
                        Hint = Py.Fmt("{0} · {1} markups{2}", v.ScaleText, n, dv != null ? " · in the model" : ""),
                        Checked = ticked == null || ticked.Contains(v.Id),
                    });
                }
                tree.Add(node);
            }
            var init = new ProwViewsWindow.Choice
            {
                Titles = settings.GetBool(ProwRevit.SETTINGS_TITLES, true),
                Sketch = settings.GetBool(ProwRevit.SETTINGS_SKETCH, false),
                Snapshots = settings.GetBool(ProwRevit.SETTINGS_SNAPSHOTS, false),
                Draw = settings.GetBool(ProwRevit.SETTINGS_DRAW, true),
                Place = settings.GetBool(ProwRevit.SETTINGS_PLACE, false),
            };
            var win = new ProwViewsWindow(true, "PRoW Drafting Views",
                                          "A drafting view for each ticked view of the PRoW sheets, named after its sheet " +
                                          "and title and at its scale. Tick a sheet for all of its views.",
                                          "Create", null, tree, init);
            win.ShowDialog();
            ProwViewsWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            try
            {
                settings[ProwRevit.SETTINGS_DRAFT_VIEWS] = new JArr(choice.Keys.OrderBy(k => k, StringComparer.Ordinal).Cast<object>());
                settings[ProwRevit.SETTINGS_TITLES] = choice.Titles;
                settings[ProwRevit.SETTINGS_SKETCH] = choice.Sketch;
                settings[ProwRevit.SETTINGS_SNAPSHOTS] = choice.Snapshots;
                settings[ProwRevit.SETTINGS_DRAW] = choice.Draw;
                settings[ProwRevit.SETTINGS_PLACE] = choice.Place;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }
            var opts = new ProwPlan.Options { Titles = choice.Titles, Sketch = choice.Sketch, Snapshots = choice.Snapshots };

            // -----------------------------------------------------------------
            // 2. Make, draw and place
            // -----------------------------------------------------------------
            var results = new List<(Prow.ViewDef Def, View View, bool New, ProwRevit.Tally Tally, string Placed)>();
            var kit = new ProwRevit.Kit(Doc);
            var t = new Transaction(Doc, Brand.Text("pyMEP: PRoW drafting views"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (Prow.SheetDef s in sheets)
                {
                    foreach (Prow.ViewDef vd in s.Views.Where(v => choice.Keys.Contains(v.Id)))
                    {
                        ViewDrafting view;
                        bool made = false;
                        if (!existing.TryGetValue(vd.Name, out view) && !existing.TryGetValue(vd.Name + " (PRoW)", out view))
                        {
                            view = ProwRevit.NewDraftingView(Doc, draftType, vd);
                            existing[view.Name] = view;
                            made = true;
                        }
                        ProwRevit.Mapper map = ProwRevit.DraftingMapper(view, vd);
                        var tally = new ProwRevit.Tally();
                        if (choice.Draw)
                        {
                            Prow.ViewDef def = vd;
                            if (!made)
                            {
                                var keys = new HashSet<string>(s.Elements.Where(e => e.ViewId == def.Id).Select(e => e.Id));
                                tally.Replaced = ProwRevit.DeleteDrawn(Doc, view, keys);
                            }
                            var drawer = new ProwRevit.Drawer(Doc, view, map, kit, data.Styles, tally);
                            drawer.DrawSheet(s, e => e.ViewId == def.Id, opts);
                            drawer.Finish();
                        }
                        string placed = choice.Place ? Place(s, vd, view, map, modelSheets) : "";
                        results.Add((vd, view, made, tally, placed));
                    }
                }
                t.Commit();
            }
            catch (Exception ex)
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                Forms.Alert("The drafting views could not be made: " + ex.Message, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 3. Report
            // -----------------------------------------------------------------
            var rows = results.Select(r => (IEnumerable<object>)new List<object>
            {
                output.Linkify(r.View.Id, r.View.Name), "1:" + r.View.Scale, r.New ? "made" : "in the model",
                choice.Draw ? (object)(r.Tally.Made.Values.Sum()) : "", r.Placed,
            }).ToList();
            output.PrintTable(rows, new List<string> { "Drafting view", "Scale", "", "Markups drawn", "Sheet" },
                              title: Py.Fmt("PRoW: {0} drafting views", results.Count));
            if (kit.TypesMade.Count > 0)
                output.PrintMd("New types, to restyle as you like: " + string.Join(", ", kit.TypesMade) + ".");
            if (choice.Draw)
                foreach (var r in results)
                    ProwRevit.Report(output, r.View.Name, r.Tally);
        }

        /// <summary>Put a view on its sheet where it is on the PDF; what happened, for the report.</summary>
        private string Place(Prow.SheetDef s, Prow.ViewDef vd, View view, ProwRevit.Mapper map,
                             Dictionary<string, ViewSheet> modelSheets)
        {
            Viewport on = ProwRevit.ViewportOf(Doc, view);
            if (on != null)
            {
                var other = Doc.GetElement(on.SheetId) as ViewSheet;
                return other != null ? "already on " + other.SheetNumber : "already on a sheet";
            }
            ViewSheet sheet;
            if (!modelSheets.TryGetValue(s.Id, out sheet)) return "no sheet " + s.Id + " (Create Sheets makes it)";
            if (sheet.IsPlaceholder) return sheet.SheetNumber + " is a placeholder";
            try
            {
                Doc.Regenerate();
                if (!Viewport.CanAddViewToSheet(Doc, sheet.Id, view.Id))
                    return "not placed: Revit will not put it on " + sheet.SheetNumber + " (an empty view?)";
                ProwRevit.PlaceInPlace(Doc, sheet, view, vd, map);
                return "placed on " + sheet.SheetNumber +
                       (ProwRevit.SheetProjection.Exact ? "" : " (as near as Revit 2022 tells: check it against the PDF)");
            }
            catch (Exception ex)
            {
                return "not placed: " + ex.Message.Trim();
            }
        }
    }
}
