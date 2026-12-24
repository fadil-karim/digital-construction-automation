// Bridge Builder window - what stands between it and the model.
//
// The window never touches Revit: it lays the bridge out on what it was given
// (BridgeBuilder) and asks its host for the two things that need the model -
// reading the model again, and building. With Revit behind it the host is
// BridgeBuilderSession, which does both from an external event; for a picture
// of the window it is a host that has nothing behind it and says so.
using System;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>What the window asks to have built.</summary>
    public sealed class BridgeBuildRequest
    {
        /// <summary>The bridge's name, as the box in the header holds it.</summary>
        public string Name;
        /// <summary>
        /// The design file as Save design would write it at this moment
        /// ("kind": "pymep-bridge", with the name, the design and the posts).
        /// Build reads it exactly as it reads a saved file, so what is built
        /// from the window is what the file would have built.
        /// </summary>
        public string Text;
        /// <summary>The design file the window last saved this design to; null when it saved none.</summary>
        public string DesignFile;
    }

    /// <summary>How a build went.</summary>
    public sealed class BridgeBuildResult
    {
        /// <summary>The bridge is in the model, built from the design as the window had it.</summary>
        public bool Ok;
        /// <summary>Built, but something in it failed - a member, the deck: the line is shown as a warning.</summary>
        public bool Warn;
        /// <summary>One line for the window's status.</summary>
        public string Message;
        /// <summary>The model read again after the build (see <see cref="IBridgeBuilderHost.Changed"/>); null when it could not be.</summary>
        public JObj Data;
        /// <summary>What is wrong with the posts after it, or null.</summary>
        public string Posts;
    }

    /// <summary>Whatever holds the model for the Bridge Builder window.</summary>
    public interface IBridgeBuilderHost
    {
        /// <summary>True with Revit behind it; false for the preview, which builds nothing.</summary>
        bool Live { get; }

        /// <summary>A build is under way (Revit may be asking something).</summary>
        bool Busy { get; }

        /// <summary>Where a design file is saved the first time: Downloads, where Update Bridges looks for newer designs. Null when unknown.</summary>
        string DesignFolder { get; }

        /// <summary>
        /// Build the bridge. Returns at once; <paramref name="done"/> is called
        /// on the window's thread when Revit has built it, or would not.
        /// </summary>
        void Build(BridgeBuildRequest request, Action<BridgeBuildResult> done);

        /// <summary>
        /// Read the model again when Revit is next free - the posts where they
        /// stand now, the types and the levels - and raise <see cref="Changed"/>.
        /// Nothing while a build is under way: its answer brings the same.
        /// </summary>
        void Rescan();

        /// <summary>
        /// The model was read again: what the builder takes from it (the keys
        /// of the page's DATA that come from the model - frame, posts,
        /// shared_elev_m, source, model, the type lists and levels; a key that
        /// could not be read is left out), and what is wrong with the posts,
        /// or null. Raised on the window's thread.
        /// </summary>
        event Action<JObj, string> Changed;
    }
}
