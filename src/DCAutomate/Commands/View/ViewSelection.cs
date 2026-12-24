using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// What the tools of the View panel work on: the views the selection
    /// stands for - the view of every section mark selected, and every view
    /// picked in the Project Browser - or, with nothing selected, the view of
    /// one mark picked now.
    /// </summary>
    internal static class ViewSelection
    {
        /// <summary>Only the marks of views can be picked.</summary>
        private sealed class MarkFilter : ISelectionFilter
        {
            public bool AllowElement(Element el) { return ViewPlaceRevit.IsMark(el); }
            public bool AllowReference(Reference reference, XYZ pt) { return false; }
        }

        /// <summary>The views to work on; ends the command when there is none.</summary>
        public static List<View> PickViews(UIDocument uidoc, string prompt, string title)
        {
            Document doc = uidoc.Document;
            const string INSTEAD = "Select the section's view in the Project Browser instead and click again.";
            int unknown;
            List<View> views = ViewPlaceRevit.ViewsOf(doc, uidoc.Selection.GetElementIds(), out unknown);
            if (views.Count > 0) return views;
            if (unknown > 0)
            {
                Forms.Alert("The view of the selected mark could not be found.", title: title, subMsg: INSTEAD, exitscript: true);
                throw Script.Exit();
            }
            Reference r;
            try
            {
                r = uidoc.Selection.PickObject(ObjectType.Element, new MarkFilter(), prompt);
            }
            catch (Exception)
            {
                throw Script.Exit();                                   // Esc
            }
            View view = ViewPlaceRevit.ViewOfMark(doc, doc.GetElement(r.ElementId));
            if (!ViewPlaceRevit.Placeable(view))
            {
                Forms.Alert("The view of that mark could not be found.", title: title, subMsg: INSTEAD, exitscript: true);
                throw Script.Exit();
            }
            return new List<View> { view };
        }
    }
}
