using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using DCAutomate.Lib;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>
    /// The types the markups take, as Drafting Views, Copy Markups and Place
    /// Views offer them: the text type (General Notes - (Opaque) where the
    /// model has it), and the filled region types for hatches and white boxes
    /// (White where the model has it) and for solid fills (solid black). What
    /// was picked last time comes back, in all three.
    /// </summary>
    internal static class ProwTypeChoice
    {
        /// <summary>The model's types for the dialog's lists, and the ones to start at put in <paramref name="init"/>.</summary>
        internal static void Init(Document doc, JObj settings, ProwViewsWindow.Choice init, out List<string> texts, out List<string> regions)
        {
            texts = ProwRevit.TextTypeNames(doc);
            regions = ProwRevit.RegionTypeNames(doc);
            ProwRevit.TypePicks p = ProwRevit.LoadPicks(settings, texts, regions);
            init.TextType = p.Text;
            init.HatchType = p.Hatch;
            init.MaskType = p.Mask;
            init.SolidType = p.Solid;
        }

        /// <summary>The types picked, kept for next time (the settings are saved by the caller).</summary>
        internal static ProwRevit.TypePicks Picked(JObj settings, ProwViewsWindow.Choice choice)
        {
            var p = new ProwRevit.TypePicks
            {
                Text = choice.TextType ?? "", Hatch = choice.HatchType ?? "", Mask = choice.MaskType ?? "", Solid = choice.SolidType ?? "",
            };
            try { ProwRevit.SavePicks(settings, p); }
            catch (Exception) { }
            return p;
        }
    }
}
