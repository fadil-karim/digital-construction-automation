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
    /// View > Place on Sheet (DCAutomate's own: no pyMEP script stands
    /// behind it): put the section whose mark is selected on the sheet of
    /// the view being worked in.
    ///
    /// The views are those of the section marks selected (callouts and
    /// elevations count, and so do views picked in the Project Browser);
    /// with nothing selected, one mark is picked. The sheet is the one the
    /// active view sits on - or the active view itself when that is a
    /// sheet; a view that is on no sheet gets the list of sheets to choose
    /// from, and so does a click with Shift held, for a section that
    /// belongs on another sheet than the plan it was cut in. A view that is
    /// on another sheet already is moved only after a question; one that is
    /// on this sheet stays where it is.
    ///
    /// Placed means: a viewport where there is room for it, beside the view
    /// being worked in when there is (ViewPlace.FindSpot). Moved means the
    /// viewport on the other sheet is deleted and a new one made here with
    /// the same viewport type, rotation and title position - Revit has no
    /// way to carry a viewport from one sheet to another. One transaction.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceOnSheetCommand : DcaCommand
    {
        private const string TITLE = "Place on Sheet";

        protected override void Run()
        {
            if (Doc == null)
            {
                Forms.Alert("Open a model first.", title: TITLE, exitscript: true);
                throw Script.Exit();
            }

            // Shift held as the button is clicked: the sheet is chosen from the list, whatever the view is on
            bool choose = false;
            try
            {
                choose = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
            }
            catch (Exception)
            {
            }

            // -----------------------------------------------------------------
            // 1. The views: those of the marks selected, else of one picked now
            // -----------------------------------------------------------------
            List<View> views = ViewSelection.PickViews(UiDoc, "Pick the section mark to place on the sheet", TITLE);

            // -----------------------------------------------------------------
            // 2. The sheet: the one the view being worked in is on, else chosen
            // -----------------------------------------------------------------
            View active = Doc.ActiveView;
            var own = active as ViewSheet;                                // the sheet the view being worked in is, or is on
            Viewport activeOn = null;
            if (own == null)
            {
                activeOn = ViewPlaceRevit.ViewportOf(Doc, active);
                own = ViewPlaceRevit.SheetOf(Doc, activeOn);
            }
            ViewSheet sheet = own;
            if (sheet == null || choose)
            {
                List<ViewSheet> sheets = ViewPlaceRevit.Sheets(Doc);
                if (sheets.Count == 0)
                {
                    Forms.Alert("The model has no sheet to place on.", title: TITLE, exitscript: true);
                    throw Script.Exit();
                }
                string ask = own == null
                    ? Py.Fmt("{0}: {1} is on no sheet - choose one", TITLE, ViewPlaceRevit.NameOf(active))
                    : Py.Fmt("{0}: choose the sheet", TITLE);
                sheet = Forms.SelectFromList(sheets, title: ask, buttonName: "Place on this sheet", name: ViewPlaceRevit.Label);
                if (sheet == null) throw Script.Exit();
            }
            // the view being worked in is something to stand beside only on its own sheet
            Viewport beside = activeOn != null && own != null && sheet.Id.Equals(own.Id) ? activeOn : null;
            if (sheet.IsPlaceholder)
            {
                Forms.Alert(Py.Fmt("{0} is a placeholder sheet: nothing can be placed on it.", ViewPlaceRevit.Label(sheet)),
                            title: TITLE, exitscript: true);
                throw Script.Exit();
            }
            string here = ViewPlaceRevit.Label(sheet);

            // -----------------------------------------------------------------
            // 3. Where each view is now
            // -----------------------------------------------------------------
            var toPlace = new List<View>();
            var toMove = new List<(View view, Viewport from, ViewSheet sheet)>();
            var notes = new List<string>();
            foreach (View v in views)
            {
                Viewport on = ViewPlaceRevit.ViewportOf(Doc, v);
                if (on == null || v.ViewType == ViewType.Legend)
                {
                    // a legend may be on any number of sheets: it is placed, never moved
                    if (on != null && ViewportOn(v, sheet) != null) notes.Add(Py.Fmt("{0} is on this sheet already.", ViewPlaceRevit.NameOf(v)));
                    else toPlace.Add(v);
                    continue;
                }
                if (on.SheetId.Equals(sheet.Id))
                {
                    notes.Add(Py.Fmt("{0} is on this sheet already.", ViewPlaceRevit.NameOf(v)));
                    continue;
                }
                toMove.Add((v, on, ViewPlaceRevit.SheetOf(Doc, on)));
            }

            // -----------------------------------------------------------------
            // 4. Ask before anything leaves the sheet it is on
            // -----------------------------------------------------------------
            if (toMove.Count == 1 && toPlace.Count == 0)
            {
                var m = toMove[0];
                if (!Forms.Alert(ViewPlace.MoveQuestion(ViewPlaceRevit.NameOf(m.view), ViewPlaceRevit.Label(m.sheet), here), title: TITLE,
                                 subMsg: "Its viewport there is deleted and a new one is made here, with the same viewport type and title.",
                                 yes: true, no: true, warnIcon: false))
                    throw Script.Exit();
            }
            else if (toMove.Count > 0)
            {
                string moveAll = Py.Fmt("Move {0} to {1}", toMove.Count == 1 ? "it" : "them", sheet.SheetNumber);
                string leave = toPlace.Count > 0
                    ? Py.Fmt("Leave {0} and place only the {1}", toMove.Count == 1 ? "it where it is" : "them where they are",
                             toPlace.Count == 1 ? "other one" : "others")
                    : null;
                var options = new List<string> { moveAll };
                if (leave != null) options.Add(leave);
                string listed = string.Join("\n", toMove.Select(m => Py.Fmt("{0} - on {1}", ViewPlaceRevit.NameOf(m.view), ViewPlaceRevit.Label(m.sheet))));
                string answer = Forms.Alert(ViewPlace.OnOtherSheets(toMove.Count, toMove.Count + toPlace.Count), options, title: TITLE,
                                            subMsg: listed, warnIcon: false);
                if (answer == null) throw Script.Exit();
                if (answer != moveAll)
                {
                    foreach (var m in toMove)
                        notes.Add(Py.Fmt("{0} stays on {1}.", ViewPlaceRevit.NameOf(m.view), ViewPlaceRevit.Label(m.sheet)));
                    toMove.Clear();
                }
            }
            if (toPlace.Count == 0 && toMove.Count == 0)
            {
                Forms.Alert(notes.Count > 0 ? string.Join("\n", notes) : "Nothing to place.", title: TITLE, warnIcon: false,
                            exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 5. Place and move
            // -----------------------------------------------------------------
            string besideName = beside != null ? ViewPlaceRevit.NameOf(active) : null;
            int done = 0;
            var t = new Transaction(Doc, Brand.Text(Py.Fmt("pyMEP: Place on sheet {0}", sheet.SheetNumber)));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (View v in toPlace)
                {
                    string said;
                    if (ViewPlaceRevit.PutOn(Doc, sheet, v, out said, beside, besideName)) done++;
                    notes.Add(Py.Fmt("{0} {1}", ViewPlaceRevit.NameOf(v), said));
                }
                foreach (var m in toMove)
                {
                    ViewPlaceRevit.Looks looks = ViewPlaceRevit.Looks.Of(m.from);
                    string from = ViewPlaceRevit.Label(m.sheet);
                    var st = new SubTransaction(Doc);
                    st.Start();
                    string said;
                    bool ok;
                    try
                    {
                        Doc.Delete(m.from.Id);
                        Doc.Regenerate();
                        ok = ViewPlaceRevit.PutOn(Doc, sheet, m.view, out said, beside, besideName, null, looks);
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        said = "could not be moved: " + ex.Message.Trim();
                    }
                    if (ok)
                    {
                        st.Commit();
                        done++;
                        notes.Add(Py.Fmt("{0} moved here from {1}: {2}", ViewPlaceRevit.NameOf(m.view), from, said));
                    }
                    else
                    {
                        // the viewport it had is put back: a view that cannot come here stays where it was
                        st.RollBack();
                        notes.Add(Py.Fmt("{0} stays on {1}: it {2}", ViewPlaceRevit.NameOf(m.view), from, said));
                    }
                }
                if (done > 0) t.Commit();
                else t.RollBack();
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                Forms.Alert(Py.Fmt("Failed, nothing was placed:\n\n{0}", ex.Message), title: TITLE, exitscript: true);
                throw Script.Exit();
            }

            // -----------------------------------------------------------------
            // 6. Say what happened, and offer the sheet
            // -----------------------------------------------------------------
            string head = done == 0
                ? Py.Fmt("Nothing was placed on {0}.", here)
                : Py.Fmt("{0} placed on {1}.", ViewPlace.Count(done, "view"), here);
            string body = string.Join("\n", notes);
            if (done == 0 || sheet.Id.Equals(active.Id))
            {
                Forms.Alert(head, title: TITLE, subMsg: body, warnIcon: done == 0);
                return;
            }
            string open = Py.Fmt("Open sheet {0}", sheet.SheetNumber);
            string answer2 = Forms.Alert(head, new List<string> { open, "Stay in this view" }, title: TITLE, subMsg: body,
                                         warnIcon: false);
            if (answer2 == open)
            {
                try
                {
                    UiDoc.ActiveView = sheet;
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>The viewport that shows a view on one sheet, or null.</summary>
        private Viewport ViewportOn(View view, ViewSheet sheet)
        {
            try
            {
                return sheet.GetAllViewports().Select(id => Doc.GetElement(id)).OfType<Viewport>()
                    .FirstOrDefault(vp => vp.ViewId.Equals(view.Id));
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
