using System;
using Autodesk.Revit.UI;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - the jobs of the window, done in Revit.
    ///
    /// Both calls are made in API context: from the external event of the
    /// session that keeps the window open (Framework/ProwSession), or from a
    /// command. A job opens its own transactions - one undo step per job -
    /// and asks for its own picks. What it refuses or cannot do comes back in
    /// the result, never as an exception: the window has no command around it
    /// to catch one.
    /// </summary>
    public static class ProwEngine
    {
        /// <summary>
        /// Called right before somebody is asked to pick in Revit, with the
        /// words of the prompt: the session brings Revit to the front and
        /// tells the window what is being waited for. May be null.
        /// </summary>
        public static Action<string> Picking;

        /// <summary>
        /// Read the model: which PRoW sheets and views it has, what is drawn
        /// where. Changes nothing. With no project open the scan says so
        /// (HasModel false); it is never null.
        /// </summary>
        public static ProwScan Scan(UIApplication app, Prow.DataSet data)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Do a job (every kind but Classic, which is the session's) and read
        /// the model again. A pick that was given up with Esc ends the job
        /// with Ok false and nothing changed.
        /// </summary>
        public static ProwResult Run(UIApplication app, Prow.DataSet data, ProwJob job)
        {
            throw new NotImplementedException();
        }
    }
}
