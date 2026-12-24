// Bridge Builder window - a made-up model to open it on, and the steps a picture takes.
//
// The window can be looked at without Revit (docs/PORTING.md section 9): the
// build server opens it on what PreviewData gives and takes it through steps
// (tests/DCAutomate.UiSmoke/dialogs.txt). The steps are done here, on the
// builder, so that the tests can take them too and say which of them does
// nothing.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    public sealed partial class BridgeBuilder
    {
        // =================================================================
        // a made-up model
        // =================================================================

        /// <summary>
        /// What the window can be opened on for a picture: a new bridge on
        /// four posts, a bridge built before with its design, a model with no
        /// families loaded, and a saved design that cannot be laid out.
        /// </summary>
        public static readonly string[] PreviewStages = { "new", "saved", "empty", "broken" };

        private static JObj Type(string id, string name, string key, double value)
        {
            return new JObj { { "id", id }, { "name", name }, { key, value } };
        }

        private static JObj Named(string id, string name) { return new JObj { { "id", id }, { "name", name } }; }

        private static JObj PreviewFrame(double z0, double z1, double span, double angle, double tl, double tr, double post, double postT, double height,
                                         double ox, double oy)
        {
            return new JObj
            {
                { "z0", z0 }, { "z1", z1 }, { "span", span }, { "angle", angle }, { "tL", tl }, { "tR", tr }, { "post_size", post },
                { "post_size_t", postT }, { "post_height", height }, { "origin", new JArr { ox, oy } }, { "gradient", span > 0 ? (z1 - z0) / span : 0.0 },
            };
        }

        /// <summary>The data a stage of <see cref="PreviewStages"/> opens the window on - what Bridges > Bridge Builder reads from a model.</summary>
        public static JObj PreviewData(string stage)
        {
            bool empty = stage == "empty", saved = stage == "saved";
            var data = new JObj
            {
                { "name", saved ? "North footbridge" : "Bridge 1" },
                { "model", "Sample model" },
                { "frame", saved ? PreviewFrame(10.2, 10.65, 17.35, 0.3, 1.75, -1.25, 0.25, 0.15, 2.1, -40.5, 12.25)
                                 : PreviewFrame(10.2, 10.2, 12, 0, 1.2, -1.2, 0.2, 0.2, 1.5, 100, 200) },
                { "posts", new JObj { { "start", new JArr() }, { "end", new JArr() } } },
                { "shared_elev_m", saved ? 31.4 : 0.0 },
                { "source", new JObj { { "start_ids", new JArr { 9001L, 9002L } }, { "end_ids", new JArr { 9003L, 9004L } },
                                       { "labels", new JArr { "P1", "P2", "P3", "P4" } } } },
            };
            data["framing_types"] = empty ? new JArr() : new JArr
            {
                Type("101", "UB : 203x133x25", "depth_m", 0.2032), Type("102", "SHS : 100x100x8", "depth_m", 0.1),
                Type("103", "CHS : 60.3x5", "depth_m", 0.0603), Type("104", "PFC : 150x75x18", "depth_m", 0.15),
                Type("105", "Angle : 70x70x7", "depth_m", 0.07),
            };
            data["floor_types"] = empty ? new JArr() : new JArr
            {
                Type("201", "Deck plate 6mm", "thickness_m", 0.006), Type("202", "Timber 45mm", "thickness_m", 0.045),
            };
            data["stiffener_types"] = empty ? new JArr() : new JArr { Named("301", "Stiffener : Flat 80x8"), Named("302", "Stiffener : Flat 100x10") };
            data["railing_types"] = empty ? new JArr() : new JArr { Named("401", "Handrail 1100mm"), Named("402", "Parapet 1400mm") };
            data["levels"] = empty ? new JArr() : new JArr
            {
                Type("501", "Level 0", "elevation_m", 0), Type("502", "Deck", "elevation_m", 10.2), Type("503", "Level 2", "elevation_m", 14),
            };
            if (saved)
                data["design"] = new JObj
                {
                    { "truss", "pratt" }, { "panel_mode", "count" }, { "panels", 7L }, { "height_m", 1.8 }, { "bracing", "x" }, { "split_x", false },
                    { "stringers_across", 2L }, { "stiffener_mode", "count" }, { "stiffeners_across", 3L },
                    { "top_chord_pieces", new JArr { 6.0, null, 4.5 } }, { "railing_width_m", 2.2 }, { "end_posts", true }, { "level", "502" },
                    { "types", new JObj { { "floor", "202" }, { "top_chord", "101" }, { "bottom_chord", "104" }, { "vertical", "102" }, { "diagonal", "103" },
                                          { "railing", "402" }, { "stiffener", "301" }, { "end_crossbeam", "104" } } },
                };
            else if (stage == "broken")
                data["design"] = new JObj { { "top_chord_pieces", new JArr { 20.0, null } }, { "types", new JObj { { "floor", "202" } } } };
            else
                data["design"] = null;
            return data;
        }

        // =================================================================
        // the steps of a picture
        // =================================================================

        /// <summary>
        /// Where things are in the window, for <see cref="Go"/>: a ring and a
        /// box open at a point of it. Without one every point is the corner.
        /// </summary>
        public interface IPlace
        {
            /// <summary>The middle of a shape of a drawing, in the window.</summary>
            double[] Of(Node node);
            /// <summary>The Settings button's left and bottom.</summary>
            double[] SettingsButton();
            /// <summary>The 3D view's left and top.</summary>
            double[] View3D();
        }

        /// <summary>The steps the window takes for a picture (its Go method hands them on to <see cref="Go"/>).</summary>
        public static readonly string[] Steps =
        {
            "click", "menu", "ring", "hub", "type", "escape", "settings", "set", "tick", "untick", "find", "pick", "level", "close",
            "truss", "undo", "redo", "defaults", "mirror", "look", "orbit", "zoom", "hover", "select", "menu3d", "name",
        };

        private static readonly string[] Bare = { "hub", "escape", "settings", "close", "undo", "redo", "defaults" };

        /// <summary>"click:elev/Top chord" as what to do and what with; false for a step the window does not have.</summary>
        public static bool Step(string step, out string what, out string arg)
        {
            what = "";
            arg = "";
            string s = (step ?? "").Trim();
            int at = s.IndexOf(':');
            what = (at < 0 ? s : s.Substring(0, at)).Trim().ToLowerInvariant();
            arg = at < 0 ? "" : s.Substring(at + 1).Trim();
            if (Array.IndexOf(Steps, what) < 0) return false;
            return Array.IndexOf(Bare, what) >= 0 ? arg.Length == 0 : arg.Length > 0;
        }

        private Drawing DrawingOf(string id)
        {
            return id == "elev" ? Elev : id == "plan" ? Plan : id == "sect" ? Sect : null;
        }

        /// <summary>
        /// "elev/Top chord" or "plan/Cross beam#2": the shape of that drawing
        /// whose tip or words start so (the third such, counted from nought)
        /// and that takes a click - or a right click. Null for none.
        /// </summary>
        public Node Shape(string arg, bool menu)
        {
            int slash = arg.IndexOf('/');
            if (slash <= 0) return null;
            Drawing d = DrawingOf(arg.Substring(0, slash));
            if (d == null) return null;
            string text = arg.Substring(slash + 1);
            int nth = 0, hash = text.LastIndexOf('#');
            if (hash > 0 && int.TryParse(text.Substring(hash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out nth)) text = text.Substring(0, hash);
            foreach (Node n in d.Nodes)
            {
                Action<double, double> run = menu ? n.Menu ?? ((n.Is("hit") || n.Is("dim")) ? n.Click : null) : n.Click;
                if (run == null) continue;
                if (!(n.Title ?? "").StartsWith(text, StringComparison.Ordinal) && !(n.Text ?? "").StartsWith(text, StringComparison.Ordinal)) continue;
                if (nth-- == 0) return n;
            }
            return null;
        }

        /// <summary>The member of a role in the 3D view that a click at its middle picks out, and that middle (in the view).</summary>
        public bool Middle3d(string role, out double x, out double y)
        {
            x = y = 0;
            foreach (Prim p in _prims.Where(q => q.M != null && TRole(q.M) == role).OrderBy(q => q.M.Key, StringComparer.Ordinal))
            {
                double mx = (p.A[0] + p.B[0]) / 2, my = (p.A[1] + p.B[1]) / 2;
                if (mx < 0 || my < 0 || mx > _v3w || my > _v3h || !ReferenceEquals(Pick3d(mx, my), p)) continue;
                x = mx;
                y = my;
                return true;
            }
            return false;
        }

        private static double[] Pair(string arg)
        {
            string[] parts = (arg ?? "").Split(',');
            double a, b;
            if (parts.Length != 2 || !double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a)
                || !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return null;
            return new[] { a, b };
        }

        /// <summary>
        /// Does one step of a picture the way a hand would: a click on a shape,
        /// a choice of the ring, a value typed, a line of a panel. False for a
        /// step there is nothing to do with - no such shape, no ring open.
        /// </summary>
        public bool Go(string step, IPlace place = null)
        {
            string what, arg;
            if (!Step(step, out what, out arg)) return false;
            double[] at;
            switch (what)
            {
                case "click":
                case "menu":
                {
                    // a press elsewhere takes the box's value first, and what it draws again is what is clicked
                    Press("other");
                    if (Edit != null) EditDone(true, Edit.Text);
                    Node n = Shape(arg, what == "menu");
                    if (n == null) return false;
                    at = place != null ? place.Of(n) : new[] { 0.0, 0.0 };
                    if (what == "menu") RightClick(n, at[0], at[1]);
                    else Click(n, at[0], at[1]);
                    return true;
                }
                case "ring":
                {
                    if (Ring == null) return false;
                    int i = Ring.Items.FindIndex(x => x.Label.StartsWith(arg, StringComparison.Ordinal));
                    if (i < 0) return false;
                    Press("ring");
                    RingPick(i);
                    return true;
                }
                case "hub":
                    // the words under the ring are no button: a press on them takes the keyboard from an open box
                    if (Ring == null) return false;
                    Press("ring");
                    if (Edit != null) EditDone(true, Edit.Text);
                    RingClose();
                    return true;
                case "type":
                    if (Edit == null) return false;
                    EditDone(true, arg);
                    return true;
                case "escape":
                    if (Edit == null && Ring == null && Family == null && Settings == null) return false;
                    if (Edit != null) EditDone(false, Edit.Text);
                    Escape();
                    return true;
                case "settings":
                    Press("other");
                    if (Edit != null) EditDone(true, Edit.Text);
                    at = place != null ? place.SettingsButton() : new[] { 0.0, 0.0 };
                    OpenSettings(at[0], at[1]);
                    return true;
                case "set":
                {
                    int eq = arg.IndexOf('=');
                    if (eq <= 0 || Settings == null) return false;
                    string id = arg.Substring(0, eq).Trim(), value = arg.Substring(eq + 1).Trim();
                    Field f = Settings.Fields.FirstOrDefault(x => x.Id == id);
                    if (f == null || f.Kind == "check") return false;
                    if (f.Kind == "select" && !f.Options.Any(o => o.Value == value)) return false;
                    Press("pop");
                    SettingsSet(id, value);
                    return true;
                }
                case "tick":
                case "untick":
                {
                    Field f = Settings == null ? null : Settings.Fields.FirstOrDefault(x => x.Id == arg);
                    if (f == null || f.Kind != "check" || f.Checked == (what == "tick")) return false;
                    Press("pop");
                    SettingsCheck(arg, what == "tick");
                    return true;
                }
                case "find":
                    if (Family == null) return false;
                    Press("pop");
                    FamilyFind(arg);
                    return true;
                case "pick":
                {
                    if (Family == null) return false;
                    int i = Family.Options.FindIndex(o => !o.Disabled && o.Value.Length > 0 && o.Text.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (i < 0) return false;
                    Press("pop");
                    FamilyPick(i);
                    return true;
                }
                case "level":
                {
                    if (Family == null || Family.Levels == null) return false;
                    int i = Family.Levels.FindIndex(o => o.Text.StartsWith(arg, StringComparison.Ordinal));
                    if (i < 0) return false;
                    Press("pop");
                    FamilyLevel(i);
                    return true;
                }
                case "close":
                    if (Family == null && Settings == null) return false;
                    Press("pop");
                    ClosePopup();
                    return true;
                case "truss":
                    if (!TRUSSES.Any(t => t[0] == arg) || Truss == arg) return false;
                    Press("other");
                    SetTruss(arg);
                    return true;
                case "undo":
                    if (!CanUndo) return false;
                    Press("other");
                    Undo();
                    return true;
                case "redo":
                    if (!CanRedo) return false;
                    Press("other");
                    Redo();
                    return true;
                case "defaults":
                    Press("other");
                    Reset();
                    return true;
                case "mirror":
                    if (arg != "span" && arg != "across") return false;
                    Press("other");
                    if (arg == "span") MirrorSpan(); else MirrorAcross();
                    return true;
                case "look":
                    Press("other");
                    switch (arg)
                    {
                        case "fit": Fit(); return true;
                        case "iso": Iso(); return true;
                        case "under": Under(); return true;
                        case "side": Do(() => Look(0, 0)); return true;
                    }
                    return false;
                case "orbit":
                {
                    double[] d = Pair(arg);
                    if (d == null || Js.Hypot(d[0], d[1]) <= 3) return false;
                    double cx = _v3w / 2, cy = _v3h / 2;
                    V3Down(cx, cy, 0, false);
                    Press("other");
                    V3Move(cx + d[0], cy + d[1]);
                    V3Up(cx + d[0], cy + d[1], 0, 0, false);
                    return true;
                }
                case "zoom":
                {
                    double dy;
                    if (!double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out dy) || dy == 0) return false;
                    V3Wheel(_v3w / 2, _v3h / 2, dy);
                    return true;
                }
                case "hover":
                case "select":
                case "menu3d":
                {
                    double x, y;
                    if (!Middle3d(arg, out x, out y)) return false;
                    if (what == "hover")
                    {
                        V3Move(x, y);
                        return true;
                    }
                    at = place != null ? place.View3D() : new[] { 0.0, 0.0 };
                    V3Down(x, y, what == "menu3d" ? 2 : 0, false);
                    Press("other");
                    V3Up(x, y, at[0] + x, at[1] + y, false);
                    return true;
                }
                case "name":
                    Do(() => Name = arg);
                    return true;
            }
            return false;
        }

        // =================================================================
        // what the window says after a save
        // =================================================================

        /// <summary>
        /// The design file was written: Save design writes over the file it
        /// has, Save as... asks which. The page went on "now run Bridges >
        /// Build Bridge in Revit"; the window builds itself.
        /// </summary>
        public void Saved(string fileName, bool pickedAgain)
        {
            Do(() =>
            {
                SetStatus("Saved " + fileName + (pickedAgain ? "" : " (overwritten in place)") + ". Save again overwrites it; Save as... picks another file.");
                MarkClean();
            });
        }

        /// <summary>The file dialog of a save was closed without a file.</summary>
        public void SaveCancelled() { Do(() => SetStatus("Save cancelled.")); }
    }
}
