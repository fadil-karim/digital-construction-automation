using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>Settings - one window for every setting (see SettingsWindow).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SettingsCommand : DcaCommand
    {
        protected override void Run()
        {
            new SettingsWindow(new Host(UiApp, Doc)).ShowDialog();
        }

        /// <summary>
        /// Revit behind the Settings window: everything the window does that
        /// needs Revit or the running session. The window itself is free of
        /// both, so that it also opens for a picture on the build server.
        /// </summary>
        private sealed class Host : ISettingsHost
        {
            private readonly UIApplication _uiapp;
            private readonly Document _doc;

            public Host(UIApplication uiapp, Document doc)
            {
                _uiapp = uiapp;
                _doc = doc;
            }

            public bool Live { get { return true; } }

            public bool HasModel { get { return _doc != null; } }

            public string ModelTitle { get { return _doc.Title; } }

            public string RevitYear { get { return Session.RevitYear.ToString(); } }

            public void Alert(string msg)
            {
                Forms.Alert(msg);
            }

            public string Ask(string msg, IList<string> options, string title)
            {
                return Forms.Alert(msg, options, title: title);
            }

            public string PickFolder(string title)
            {
                return Forms.PickFolder(title: title);
            }

            public void ShowPanels(IEnumerable<string> hidden)
            {
                RibbonBuilder.ApplyPanelVisibility(hidden, Session.Manifest.Tab);
            }

            public IList<string> ToolsOn(string panel)
            {
                return PanelsPage.Tools(Session.Manifest, panel);
            }

            public string SwitchTo(string assembly)
            {
                return App.SwitchTo(assembly, _uiapp);
            }
        }
    }
}
