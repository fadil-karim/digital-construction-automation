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
    /// PRoW Bridge > More > Copy Markups, the dialog of before the window:
    /// draw the markups of the ticked PRoW views
    /// in the active view, where they are on the PDF.
    ///
    /// On a sheet they go where they are on the page (the title block gives
    /// the page's corner). In a view placed on a sheet they go through its
    /// viewport, so they land in the same place on the sheet. In a view on
    /// no sheet, the corner of the PRoW view it is named after (or of the
    /// one view ticked) goes to the view's origin, at the view's scale.
    ///
    /// Text becomes text notes with Revit leaders - a callout's leader, or a
    /// standalone arrow that starts at the text - pointing where the markup
    /// points; dimensions become Revit dimensions (no tags, and nothing
    /// dimensions the model); numbered and bulleted notes become Revit
    /// lists; lines take the standard line styles. Text, hatches, white boxes
    /// and solid fills take the types chosen - General Notes - (Opaque) and
    /// White where the model has them. The bridge and ground sketched to scale
    /// and the content copied from other drawings are drawn where ticked - and
    /// always in a drafting view, where nothing else shows them. A sheet's
    /// notes outside its views are offered on their own, and the title
    /// block's entries (number, title, status) apart from them, unticked: the
    /// title block writes those from the sheet's parameters. A note the sheet
    /// has already by hand or in a legend (the safety box) is not doubled.
    /// Copying again replaces what was copied from the same markups. One undo
    /// step.
    /// </summary>
    /// <remarks>
    /// Not a ribbon button any more: the window opens it (ProwSession), and the
    /// button itself falls back on it if the window cannot be opened.
    /// </remarks>
    public sealed class ProwCopyMarkupsTool : DcaCommand
    {
        // a sheet's markups outside its views: its notes, and the title block's entries
        private const string SheetNotes = "|sheet";
        private const string TitleBlockEntries = "|titleblock";

        private static bool Outside(string key)
        {
            return key.EndsWith(SheetNotes, StringComparison.Ordinal) || key.EndsWith(TitleBlockEntries, StringComparison.Ordinal);
        }

        private static string KeyOf(Prow.SheetDef s, Prow.Element e)
        {
            if (e.ViewId != null) return e.ViewId;
            return s.Id + (Prow.ZoneOf(e) == Prow.Zone.TitleBlock ? TitleBlockEntries : SheetNotes);
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            View view = Doc.ActiveView;
            if (!ProwRevit.TakesMarkups(view))
            {
                Forms.Alert("Open the view to copy the markups into: a sheet, a drafting view, a plan, a section " +
                            "or an elevation.", exitscript: true);
                throw Script.Exit();
            }
            Prow.DataSet data = ProwRevit.LoadData();

            // -----------------------------------------------------------------
            // 1. Where the active view is
            // -----------------------------------------------------------------
            var sheet = view as ViewSheet;
            Viewport vp = sheet == null ? ProwRevit.ViewportOf(Doc, view) : null;
            ViewSheet hostSheet = sheet ?? (vp != null ? Doc.GetElement(vp.SheetId) as ViewSheet : null);
            string drawing = hostSheet != null ? ProwRevit.DrawingOf(Doc, hostSheet, data.Register) : null;
            List<Prow.ViewDef> all = data.Sheets.SelectMany(s => s.Views).ToList();
            Prow.ViewDef named = all.FirstOrDefault(v => string.Equals(v.Name, view.Name, StringComparison.OrdinalIgnoreCase) ||
                                                         string.Equals(v.Name + " (PRoW)", view.Name, StringComparison.OrdinalIgnoreCase));
            if (named == null && !(view is ViewSheet))
            {
                List<Prow.ViewDef> alike = all.Where(v => Prow.ViewKey(v.Name) == Prow.ViewKey(view.Name)).ToList();
                if (alike.Count == 1) named = alike[0];
            }

            // what to tick at the start
            var pre = new HashSet<string>(StringComparer.Ordinal);
            if (named != null)
                pre.Add(named.Id);
            else if (sheet != null && drawing != null && data.Sheet(drawing) != null)
            {
                Prow.SheetDef ps = data.Sheet(drawing);
                foreach (Prow.ViewDef v in ps.Views) pre.Add(v.Id);
                pre.Add(ps.Id + SheetNotes);
            }
            else if (vp != null && drawing != null && data.Sheet(drawing) != null)
            {
                // the PRoW views whose middle the viewport covers
                try
                {
                    Outline box = vp.GetBoxOutline();
                    P page = ProwRevit.PageOrigin(Doc, hostSheet);
                    foreach (Prow.ViewDef v in data.Sheet(drawing).Views)
                    {
                        P c = Prow.ToSheet(v.Rect.Centre, page);
                        if (c.X >= box.MinimumPoint.X && c.X <= box.MaximumPoint.X &&
                            c.Y >= box.MinimumPoint.Y && c.Y <= box.MaximumPoint.Y)
                            pre.Add(v.Id);
                    }
                }
                catch (Exception)
                {
                }
            }

            // -----------------------------------------------------------------
            // 2. The markups to copy, and how
            // -----------------------------------------------------------------
            var tree = new List<ProwViewsWindow.Node>();
            foreach (Prow.SheetDef s in data.Sheets)
            {
                var node = new ProwViewsWindow.Node { Key = s.Id, Text = s.Id + "  " + s.Title };
                foreach (Prow.ViewDef v in s.Views)
                {
                    int n = s.Elements.Count(e => e.ViewId == v.Id && !e.Excluded);
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = v.Id, Text = v.Title, Hint = Py.Fmt("{0} · {1} markups", v.ScaleText, n),
                        Checked = pre.Contains(v.Id),
                    });
                }
                int notes = s.Elements.Count(e => Prow.ZoneOf(e) == Prow.Zone.Sheet);
                if (notes > 0)
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = s.Id + SheetNotes, Text = s.Views.Count > 0 ? "Notes outside the views" : "The sheet's markups",
                        Hint = Py.Fmt("{0} markups, on the sheet", notes), Checked = pre.Contains(s.Id + SheetNotes),
                    });
                int entries = s.Elements.Count(e => Prow.ZoneOf(e) == Prow.Zone.TitleBlock);
                if (entries > 0)
                    node.Children.Add(new ProwViewsWindow.Node
                    {
                        Key = s.Id + TitleBlockEntries, Text = "Title block entries",
                        Hint = Py.Fmt("{0} markups: the title block writes these from the sheet's parameters", entries),
                        Checked = false,
                    });
                if (node.Children.Count > 0) tree.Add(node);
            }
            string where = sheet != null
                ? Py.Fmt("Sheet {0}: the markups go where they are on the PDF, the title block giving the page's corner.", sheet.SheetNumber)
                : vp != null
                    ? Py.Fmt("'{0}' is on sheet {1}: the markups go through its viewport, where they are on the PDF.", view.Name, hostSheet != null ? hostSheet.SheetNumber : "?")
                    : named != null
                        ? Py.Fmt("'{0}' is on no sheet: the corner of {1} goes to the view's origin, at 1:{2}.", view.Name, named.Id, view.Scale)
                        : Py.Fmt("'{0}' is on no sheet: the corner of the view ticked (or of the page, for more than one) goes to the view's origin, at 1:{1}.", view.Name, view.Scale);
            JObj settings = Config.LoadSettings();
            var init = new ProwViewsWindow.Choice
            {
                Titles = settings.GetBool(ProwRevit.SETTINGS_TITLES, true),
                Sketch = settings.GetBool(ProwRevit.SETTINGS_SKETCH, false),
                Snapshots = settings.GetBool(ProwRevit.SETTINGS_SNAPSHOTS, false),
                Replace = settings.GetBool(ProwRevit.SETTINGS_REPLACE, true),
                // a drafting view gets every line AK shows: nothing else shows the bridge there
                Drafting = view is ViewDrafting,
            };
            List<string> textTypes, regionTypes;
            ProwTypeChoice.Init(Doc, settings, init, out textTypes, out regionTypes);
            var win = new ProwViewsWindow(ProwViewsWindow.Mode.Copy, "PRoW Copy Markups",
                                          "Draw the markups of the ticked views in the active view, where they are on the PDF.",
                                          "Copy", where, tree, init, textTypes, regionTypes);
            win.ShowDialog();
            ProwViewsWindow.Choice choice = win.Result;
            if (choice == null) throw Script.Exit();
            ProwRevit.TypePicks picks = ProwTypeChoice.Picked(settings, choice);
            try
            {
                settings[ProwRevit.SETTINGS_TITLES] = choice.Titles;
                settings[ProwRevit.SETTINGS_SKETCH] = choice.Sketch;
                settings[ProwRevit.SETTINGS_SNAPSHOTS] = choice.Snapshots;
                settings[ProwRevit.SETTINGS_REPLACE] = choice.Replace;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }
            var opts = new ProwPlan.Options { Titles = choice.Titles, Sketch = choice.Sketch, Snapshots = choice.Snapshots, Drafting = choice.Drafting };
            Func<Prow.SheetDef, Prow.Element, bool> chosen = (s, e) => choice.Keys.Contains(KeyOf(s, e));

            // -----------------------------------------------------------------
            // 3. Draw
            // -----------------------------------------------------------------
            var tally = new ProwRevit.Tally();
            var kit = new ProwRevit.Kit(Doc);
            kit.Choose(picks);
            ProwRevit.Mapper map;
            var t = new Transaction(Doc, Brand.Text("pyMEP: PRoW markups"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                map = Mapper(view, sheet, vp, hostSheet, named, data, choice.Keys);
                map.FindPlane(Doc, view, new P(Prow.PaperW / 2, Prow.PaperH / 2));
                if (choice.Replace)
                {
                    var keys = new HashSet<string>(data.Sheets.SelectMany(s => s.Elements.Where(e => chosen(s, e)).Select(e => e.Id)));
                    tally.Replaced = ProwRevit.DeleteDrawn(Doc, view, keys);
                }
                var drawer = new ProwRevit.Drawer(Doc, view, map, kit, data.Styles, tally);
                foreach (Prow.SheetDef s in data.Sheets)
                {
                    Prow.SheetDef def = s;
                    List<Prow.Element> these = s.Elements.Where(e => chosen(def, e)).ToList();
                    if (these.Count == 0) continue;
                    HashSet<string> there = ProwRevit.OnSheetAlready(Doc, sheet, these);
                    drawer.DrawSheet(s, e => chosen(def, e) && !there.Contains(e.Id), opts);
                    if (there.Count > 0) tally.Add(tally.LeftOut, "Notes the sheet has already", there.Count);
                }
                drawer.Finish();
                t.Commit();
            }
            catch (Exception ex)
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                Forms.Alert("The markups could not be copied: " + ex.Message, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 4. Report
            // -----------------------------------------------------------------
            output.PrintMd(Py.Fmt("Copied into {0}, {1}.", output.Linkify(view.Id, view.Name), map.How));
            ProwRevit.Report(output, "PRoW markups", tally);
            if (kit.TypesMade.Count > 0)
                output.PrintMd("New types, to restyle as you like: " + string.Join(", ", kit.TypesMade) + ".");
        }

        /// <summary>Paper to the active view: the sheet, the viewport, or the view's origin.</summary>
        private ProwRevit.Mapper Mapper(View view, ViewSheet sheet, Viewport vp, ViewSheet hostSheet, Prow.ViewDef named,
                                        Prow.DataSet data, HashSet<string> keys)
        {
            if (sheet != null) return ProwRevit.Mapper.ForSheet(Doc, sheet);
            if (vp != null && hostSheet != null)
            {
                try
                {
                    return ProwRevit.Mapper.ForViewport(Doc, view, vp, hostSheet);
                }
                catch (Exception)
                {
                    // a view Revit gives no projection for: as if on no sheet
                }
            }
            List<Prow.ViewDef> ticked = data.Sheets.SelectMany(s => s.Views).Where(v => keys.Contains(v.Id)).ToList();
            Prow.ViewDef reference = named ?? (ticked.Count == 1 && !keys.Any(Outside) ? ticked[0] : null);
            if (reference != null)
            {
                double scale = view.Scale == reference.RevitScale ? reference.DrawScale : view.Scale;
                return ProwRevit.Mapper.Local(view, reference.Origin, scale,
                                              Py.Fmt("with the corner of {0} at the view's origin, 1:{1}", reference.Id, view.Scale));
            }
            return ProwRevit.Mapper.Local(view, new P(0, 0), view.Scale,
                                          Py.Fmt("with the page's corner at the view's origin, 1:{0}", view.Scale));
        }
    }
}
