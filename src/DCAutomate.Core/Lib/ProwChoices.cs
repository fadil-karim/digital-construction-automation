using System;
using System.Collections.Generic;
using System.Linq;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - what was ticked off and back on in the window, by hand:
    /// single markups ("S-0031/23") and whole views ("S-0031-V3", a part of a
    /// view likewise). They are kept in the model (ProwSession), so they are
    /// the same for everybody who opens it, and they decide what is built,
    /// what counts as left to do and what an export holds.
    ///
    /// The kinds of markup - sketches, snapshots, view titles - are not in
    /// here: those are the three options the panel always had, kept in the
    /// settings file (ProwRevit.SETTINGS_SKETCH and its neighbours).
    /// </summary>
    public sealed class ProwChoices
    {
        /// <summary>Markups left out by hand, and markups put in by hand whatever their kind.</summary>
        public readonly HashSet<string> Out = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> In = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Views (and parts of views) left alone altogether.</summary>
        public readonly HashSet<string> ViewsOut = new HashSet<string>(StringComparer.Ordinal);

        public bool IsEmpty { get { return Out.Count == 0 && In.Count == 0 && ViewsOut.Count == 0; } }

        /// <summary>
        /// What was said of a markup by hand: false - out (it, or its view),
        /// true - in, null - nothing. A markup ticked back on in a view that
        /// is off stays off: the view has the last word.
        /// </summary>
        public bool? Of(string markupId, string viewId, string partId = null)
        {
            if (viewId != null && ViewsOut.Contains(viewId)) return false;
            if (partId != null && ViewsOut.Contains(partId)) return false;
            if (Out.Contains(markupId)) return false;
            if (In.Contains(markupId)) return true;
            return null;
        }

        /// <summary>Tick a markup off (false), on (true), or take back what was said of it (null).</summary>
        public void Set(string markupId, bool? say)
        {
            Out.Remove(markupId);
            In.Remove(markupId);
            if (say == false) Out.Add(markupId);
            else if (say == true) In.Add(markupId);
        }

        public void SetView(string viewId, bool on)
        {
            if (on) ViewsOut.Remove(viewId);
            else ViewsOut.Add(viewId);
        }

        /// <summary>What ProwPlan.Options.Out takes: the markups and the views ticked off.</summary>
        public HashSet<string> AllOut()
        {
            var all = new HashSet<string>(Out, StringComparer.Ordinal);
            all.UnionWith(ViewsOut);
            return all;
        }

        public ProwChoices Copy()
        {
            var c = new ProwChoices();
            c.Out.UnionWith(Out);
            c.In.UnionWith(In);
            c.ViewsOut.UnionWith(ViewsOut);
            return c;
        }

        public bool SameAs(ProwChoices o)
        {
            return o != null && Out.SetEquals(o.Out) && In.SetEquals(o.In) && ViewsOut.SetEquals(o.ViewsOut);
        }

        /// <summary>{"out": […], "in": […], "views_out": […]}, each list sorted, so the same choices are the same text.</summary>
        public string ToJson()
        {
            Func<HashSet<string>, JArr> list = set => new JArr(set.OrderBy(s => s, StringComparer.Ordinal).Cast<object>());
            var o = new JObj();
            o["out"] = list(Out);
            o["in"] = list(In);
            o["views_out"] = list(ViewsOut);
            return Json.Dumps(o);
        }

        /// <summary>The choices a text holds; none where it is empty or not what ToJson writes.</summary>
        public static ProwChoices Parse(string json)
        {
            var c = new ProwChoices();
            if (string.IsNullOrWhiteSpace(json)) return c;
            JObj o;
            try { o = Json.ParseObj(json); }
            catch (Exception) { return c; }
            if (o == null) return c;
            Action<string, HashSet<string>> read = (key, set) =>
            {
                JArr a = o.Get(key) as JArr;
                if (a == null) return;
                foreach (object x in a) if (x is string) set.Add((string)x);
            };
            read("out", c.Out);
            read("in", c.In);
            read("views_out", c.ViewsOut);
            return c;
        }
    }
}
