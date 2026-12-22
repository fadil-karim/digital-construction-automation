using System;
using System.Windows;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge: the window that stays open beside Revit. The sheets of
    /// the markup set with what is left to do on each, the sheet itself as
    /// AK marked it up, its views with what each needs next, and the buttons
    /// that do it. Everything it knows of the model it is told by its host
    /// (IProwHost), and everything it does to the model it asks the host for.
    /// </summary>
    public partial class ProwBridgeWindow : Window
    {
        private readonly IProwHost _host;
        private readonly Prow.DataSet _data;
        private readonly ProwBoard.Set _board;

        /// <param name="host">What holds the model: ProwSession in Revit, a preview without it.</param>
        /// <param name="data">content/prow/revit: what is built.</param>
        /// <param name="board">content/prow/dashboard: what is shown and exported.</param>
        public ProwBridgeWindow(IProwHost host, Prow.DataSet data, ProwBoard.Set board)
        {
            InitializeComponent();
            Wpf.Setup(this, handleEsc: false, setOwner: host != null && host.Live, track: false);
            _host = host;
            _data = data;
            _board = board;
            Placeholder.Text = "PRoW Bridge";
        }
    }
}
