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
    /// PRoW Bridge > More > Drafting Views, the dialog of before the window:
    /// a drafting view for each view of the
    /// PRoW sheets that is ticked in the tree (all of them, or a few), named
    /// in capitals "S-0031 - WEST ABUTMENT SECTION A-A" and at the view's
    /// scale - the scale its dimensions measure true at, where the title on
    /// the markups gives another.
    ///
    /// With "Draw each view's markups" the view gets its markups as Revit
    /// annotation, its bottom-left corner at the view's origin - every line
    /// AK shows in it, the bridge and ground sketched to scale and the
    /// content copied from other drawings included, because nothing else
    /// shows them in a drafting view: every note in
    /// the text type chosen (General Notes - (Opaque) where the model has
    /// it), numbered and bulleted notes as Revit lists, hatches and white
    /// boxes in the filled region type chosen (White where the model has
    /// it). With "Place each view on its sheet" it goes on its drawing's
    /// sheet, moved so it sits where it is on the PDF.
    ///
    /// A view made before is used again - found by its name in any case, by
    /// its name with spaces and punctuation aside, or by the markups drawn in
    /// it - its scale stays, its name goes into capitals where only the case
    /// differs, and the markups drawn from it are replaced. One undo step.
    /// </summary>
    /// <remarks>
    /// Not a ribbon button any more: the window opens it (ProwSession), and the
    /// button itself falls back on it if the window cannot be opened.
    /// </remarks>
    public sealed class ProwDraftingViewsTool : DcaCommand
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
            Dictionary<string, ViewDrafting> found = ProwRevit.FindDraftingViews(Doc, data);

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
                    found.TryGetValue(v.Id, out dv);
                    int n = s.Elements.Count(e => e.ViewId == v.Id && !e.Excluded);
                    string have = dv == null ? ""
                        : string.Equals(dv.Name, v.Name, StringComparison.OrdinalIgnoreCase) ? " · in the model"
                        : " · in the model as " + dv.Name;
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = v.Id, Text = v.Title,
                        Hint = Py.Fmt("{0} · {1} markups{2}", v.ScaleText, n, have),
                        Checked = ticked == null || ticked.Contains(v.Id),
                    });
                }
                tree.Add(node);
            }
            var init = new ProwViewsWindow.Choice
            {
                Titles = settings.GetBool(ProwRevit.SETTINGS_TITLES, true),
                Draw = settings.GetBool(ProwRevit.SETTINGS_DRAW, true),
                Place = settings.GetBool(ProwRevit.SETTINGS_PLACE, false),
            };
            List<string> textTypes, regionTypes;
            ProwTypeChoice.Init(Doc, settings, init, out textTypes, out regionTypes);
            var win = new ProwViewsWindow(ProwViewsWindow.Mode.Draft, "PRoW Drafting Views",
                                          "A drafting view for each ticked view of the PRoW sheets, named after its sheet " +
                                          "and title in capitals and at its scale. Tick a sheet for all of its views.",
                                          "Create", null, tree, init, textTypes, regionTypes);
            win.ShowDialog();
            ProwViewsWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            ProwRevit.TypePicks picks = ProwTypeChoice.Picked(settings, choice);
            try
            {
                settings[ProwRevit.SETTINGS_DRAFT_VIEWS] = new JArr(choice.Keys.OrderBy(k => k, StringComparer.Ordinal).Cast<object>());
                settings[ProwRevit.SETTINGS_TITLES] = choice.Titles;
                settings[ProwRevit.SETTINGS_DRAW] = choice.Draw;
                settings[ProwRevit.SETTINGS_PLACE] = choice.Place;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }
            // a drafting view gets every line AK shows, the bridge and ground sketched to scale and the copied
            // content included: the two kinds are not asked about here, and what Copy Markups saved for them stays
            var opts = new ProwPlan.Options { Titles = choice.Titles, Drafting = choice.Drafting };

            // -----------------------------------------------------------------
            // 2. Make, draw and place
            // -----------------------------------------------------------------
            var results = new List<(Prow.ViewDef Def, View View, bool New, ProwRevit.Tally Tally, string Placed)>();
            var renamed = new List<string>();
            var kit = new ProwRevit.Kit(Doc);
            kit.Choose(picks);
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
                        if (!found.TryGetValue(vd.Id, out view))
                        {
                            view = ProwRevit.NewDraftingView(Doc, draftType, vd);
                            found[vd.Id] = view;
                            made = true;
                        }
                        else
                        {
                            string was = ProwRevit.NameInCaps(view, vd);
                            if (was != null) renamed.Add(Py.Fmt("- {0} → {1}", was, view.Name));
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
                        string placed = choice.Place ? Place(s, vd, view, modelSheets) : "";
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
            if (renamed.Count > 0)
                output.PrintMd("Named in capitals:\n\n" + string.Join("\n", renamed));
            if (kit.TypesMade.Count > 0)
                output.PrintMd("New types, to restyle as you like: " + string.Join(", ", kit.TypesMade) + ".");
            if (choice.Draw)
                foreach (var r in results)
                    ProwRevit.Report(output, r.View.Name, r.Tally);
        }

        /// <summary>Put a view on its drawing's sheet where it is on the PDF; what happened, for the report.</summary>
        private string Place(Prow.SheetDef s, Prow.ViewDef vd, View view, Dictionary<string, ViewSheet> modelSheets)
        {
            ViewSheet sheet;
            modelSheets.TryGetValue(s.Id, out sheet);
            return ProwRevit.PlaceView(Doc, sheet, view, vd);
        }
    }
}
