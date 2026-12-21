using System.IO;
using Autodesk.Revit.Attributes;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// PRoW Bridge > Dashboard: open the PRoW markup dashboard in the
    /// browser - every marked-up sheet with its markups in place, the views
    /// each sheet is bundled into (the viewports the other buttons make),
    /// the drawing register and the engineer's notes. It runs from the
    /// installed copy, offline.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProwDashboardCommand : DcaCommand
    {
        protected override void Run()
        {
            string path = Script.ContentFile("prow", "dashboard", "index.html");
            if (!File.Exists(path))
            {
                Forms.Alert(Brand.Text(Py.Fmt("The PRoW dashboard is not installed with pyMEP ({0} is missing). " +
                                              "Install the latest release again.", path)), exitscript: true);
                throw Script.Exit();
            }
            DashboardLaunch.LaunchHtml(path);
        }
    }
}
