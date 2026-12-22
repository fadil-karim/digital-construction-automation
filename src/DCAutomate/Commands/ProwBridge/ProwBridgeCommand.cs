using System;
using Autodesk.Revit.Attributes;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// PRoW Bridge: the panel's one button. It opens the PRoW Bridge window,
    /// which stays open beside Revit - every marked-up sheet with what is
    /// left to draw on it, the views to line up and the sections to build,
    /// the exports and the hand-over page - or brings it to the front where
    /// it is open already.
    ///
    /// Should the window not open on somebody's machine, the four dialogs it
    /// replaced are offered instead, so the markups can still be built.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProwBridgeCommand : DcaCommand
    {
        protected override void Run()
        {
            if (ProwSession.BringForward()) return;

            Prow.DataSet data = ProwRevit.LoadData();      // says so and stops where the markups are not installed
            try
            {
                ProwBoard.Set board = ProwBoard.Load(Script.ContentFile("prow", "dashboard"));
                ProwSession.Open(UiApp, data, board);
            }
            catch (Exception ex)
            {
                Exception why = ex;
                while (why.InnerException != null) why = why.InnerException;
                string reason = (why.Message ?? "").Trim();
                int line = reason.IndexOfAny(new[] { '\r', '\n' });
                if (line >= 0) reason = reason.Substring(0, line);
                if (reason.Length > 200) reason = reason.Substring(0, 200) + "...";

                string pick = Forms.CommandSwitch(ProwSession.ClassicTitles,
                    "The PRoW Bridge window could not be opened" + (reason.Length > 0 ? " (" + reason + ")" : "") +
                    ". The dialogs it replaced still work - pick one, and please pass the reason on.");
                DcaCommand tool = ProwSession.ClassicTool(pick);
                if (tool == null) throw Script.Exit();
                RunStep(tool);
            }
        }
    }
}
