using System.Collections.Generic;

namespace DCAutomate.UI
{
    /// <summary>
    /// What the Settings window asks of whatever opened it. The window
    /// itself knows nothing of Revit: in Revit the host is the Settings
    /// command, which asks, picks and switches the way the window always
    /// did; for a picture of the window (SettingsWindow.Preview) it is a
    /// host with nothing behind it.
    /// </summary>
    public interface ISettingsHost
    {
        /// <summary>False when no Revit is behind the window (a picture of it).</summary>
        bool Live { get; }

        /// <summary>A model is open.</summary>
        bool HasModel { get; }

        /// <summary>The open model's title; asked only while <see cref="HasModel"/> is true.</summary>
        string ModelTitle { get; }

        /// <summary>The Revit year this build is for ("2025").</summary>
        string RevitYear { get; }

        /// <summary>Say something and wait for OK.</summary>
        void Alert(string msg);

        /// <summary>Ask with a button for each option; the option chosen, or null.</summary>
        string Ask(string msg, IList<string> options, string title);

        /// <summary>Let a folder be picked; null or "" when none was.</summary>
        string PickFolder(string title);

        /// <summary>Show every panel of the tab but these, at once.</summary>
        void ShowPanels(IEnumerable<string> hidden);

        /// <summary>The captions of the buttons on a panel, for the tooltip of its tick.</summary>
        IList<string> ToolsOn(string panel);

        /// <summary>
        /// Switch the running session to the add-in at this path. Null when
        /// it switched, else why it could not.
        /// </summary>
        string SwitchTo(string assembly);
    }
}
