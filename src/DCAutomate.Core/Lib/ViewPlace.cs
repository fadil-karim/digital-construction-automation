using System;
using System.Collections.Generic;
using System.Linq;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// View > Place on Sheet and View > Duplicate and Place - the part that
    /// needs no Revit: where a new viewport finds room on a sheet, what the
    /// duplicates of a section are called, the plan of them (one for every
    /// sheet ticked) as it is kept while sheets are ticked and unticked, and
    /// the words both tools say.
    ///
    /// The panel is DCAutomate's own: no pyMEP script stands behind it. The
    /// Revit side is ViewPlaceRevit (Lib/ViewPlace.Revit.cs) and the two
    /// commands in Commands/View.
    /// </summary>
    public static class ViewPlace
    {
        /// <summary>The settings file remembers the two ticks of Duplicate and Place.</summary>
        public const string SETTINGS_DETAILING = "view_duplicate_detailing";
        public const string SETTINGS_MARKER = "view_duplicate_marker";

        /// <summary>Clear space kept between a new viewport and what is on the sheet already, in millimetres.</summary>
        public const double GAP_MM = 10.0;

        /// <summary>How far a new viewport stays in from the edge of the sheet, in millimetres.</summary>
        public const double MARGIN_MM = 20.0;

        /// <summary>Line work, text and symbols on a sheet that stand this near to each other count as one thing, in millimetres.</summary>
        public const double JOIN_MM = 3.0;

        /// <summary>How thin something drawn on a sheet is, mm, to be a line.</summary>
        public const double LINE_MM = 1.0;

        /// <summary>
        /// The share of the sheet's width or height beyond which a line is
        /// a frame or a divider of the sheet, not a part of a table.
        /// </summary>
        public const double FRAME_SHARE = 0.5;

        /// <summary>
        /// The least share of a sheet that its room for views is taken to
        /// be: lines that leave less are no title block's border.
        /// </summary>
        public const double ROOM_SHARE = 0.4;

        /// <summary>No more lines than this of each direction are looked at as the walls of a sheet's room.</summary>
        public const int MOST_WALLS = 12;

        /// <summary>The characters Revit does not take in the name of a view.</summary>
        public const string BAD_NAME_CHARS = "\\:{}[]|;<>?`~";

        /// <summary>The view template choice that takes the template away.</summary>
        public const string NO_TEMPLATE = "<None>";

        /// <summary>What follows the first choice of view template: the one the duplicate comes with.</summary>
        public const string AS_ORIGINAL = " (as the original)";

        // ------------------------------------------------------------------ room on a sheet

        /// <summary>A rectangle on a sheet, in any one unit.</summary>
        public struct Box
        {
            public double X0, Y0, X1, Y1;

            public Box(double x0, double y0, double x1, double y1)
            {
                X0 = Math.Min(x0, x1);
                Y0 = Math.Min(y0, y1);
                X1 = Math.Max(x0, x1);
                Y1 = Math.Max(y0, y1);
            }

            public double W { get { return X1 - X0; } }
            public double H { get { return Y1 - Y0; } }
            public double Cx { get { return (X0 + X1) / 2.0; } }
            public double Cy { get { return (Y0 + Y1) / 2.0; } }

            /// <summary>The box of a size about a centre.</summary>
            public static Box About(double cx, double cy, double w, double h)
            {
                return new Box(cx - w / 2.0, cy - h / 2.0, cx + w / 2.0, cy + h / 2.0);
            }

            /// <summary>The box with its top left corner at a point.</summary>
            public static Box From(double x0, double y1, double w, double h)
            {
                return new Box(x0, y1 - h, x0 + w, y1);
            }

            /// <summary>The smallest box around two.</summary>
            public static Box Around(Box a, Box b)
            {
                return new Box(Math.Min(a.X0, b.X0), Math.Min(a.Y0, b.Y0), Math.Max(a.X1, b.X1), Math.Max(a.Y1, b.Y1));
            }

            /// <summary>What two boxes have in common; the first where they have nothing.</summary>
            public static Box Common(Box a, Box b)
            {
                double x0 = Math.Max(a.X0, b.X0), y0 = Math.Max(a.Y0, b.Y0);
                double x1 = Math.Min(a.X1, b.X1), y1 = Math.Min(a.Y1, b.Y1);
                return x1 > x0 && y1 > y0 ? new Box(x0, y0, x1, y1) : a;
            }

            /// <summary>This box drawn in on every side.</summary>
            public Box In(double by)
            {
                if (W <= 2 * by || H <= 2 * by) return this;
                return new Box(X0 + by, Y0 + by, X1 - by, Y1 - by);
            }

            /// <summary>Whether another box lies wholly inside this one.</summary>
            public bool Holds(Box other)
            {
                double slack = 1e-9 * (1.0 + Math.Abs(W) + Math.Abs(H));
                return other.X0 >= X0 - slack && other.X1 <= X1 + slack && other.Y0 >= Y0 - slack && other.Y1 <= Y1 + slack;
            }

            /// <summary>Whether another box overlaps this one or comes nearer to it than the gap.</summary>
            public bool Near(Box other, double gap)
            {
                double slack = 1e-9 * (1.0 + Math.Abs(W) + Math.Abs(H));
                double g = gap - slack;
                return other.X0 < X1 + g && other.X1 > X0 - g && other.Y0 < Y1 + g && other.Y1 > Y0 - g;
            }
        }

        /// <summary>Where a new viewport goes on a sheet: the middle of its box, and how that was come by.</summary>
        public sealed class Spot
        {
            /// <summary>The middle of the box.</summary>
            public double Cx, Cy;

            /// <summary>False when no clear place was found: it lies over something, to be moved by hand.</summary>
            public bool Free;

            /// <summary>In words, to follow "placed": "to the right of the view you are in", "in the first clear place from the top left".</summary>
            public string How;
        }

        /// <summary>
        /// Find room on a sheet for a box <paramref name="w"/> by
        /// <paramref name="h"/>. <paramref name="area"/> is the sheet,
        /// <paramref name="taken"/> what is on it already, all in one unit.
        ///
        /// The first that is clear wins: the place asked for
        /// (<paramref name="prefer"/>, the middle of the box - where the
        /// original is on its own sheet); beside the view being worked in
        /// (<paramref name="beside"/>: to its right, below it, to its left,
        /// above it); the clear place nearest to that view, or - without
        /// one - the first from the top left, row by row. A place is clear
        /// when the box lies inside the sheet's margin and comes no nearer
        /// than the gap to anything taken. When nothing is clear the box
        /// goes beside the view all the same, or in the middle of the sheet,
        /// and the spot says so.
        /// </summary>
        public static Spot FindSpot(Box area, IList<Box> taken, double w, double h, double gap, double margin,
                                    Box? beside = null, double[] prefer = null, string besideName = null)
        {
            taken = taken ?? new List<Box>();
            w = Math.Max(w, 0.0);
            h = Math.Max(h, 0.0);
            Box inner = area.In(margin);
            if (inner.W < w || inner.H < h) inner = area;
            string view = string.IsNullOrEmpty(besideName) ? "the view you are in" : besideName;

            Func<Box, bool> clear = b => inner.Holds(b) && !taken.Any(t => t.Near(b, gap));

            if (prefer != null && prefer.Length == 2)
            {
                Box b = Box.About(prefer[0], prefer[1], w, h);
                if (clear(b)) return new Spot { Cx = b.Cx, Cy = b.Cy, Free = true, How = "where the original is on its own sheet" };
            }

            if (beside != null)
            {
                Box r = beside.Value;
                var around = new[]
                {
                    (Box.From(r.X1 + gap, r.Y1, w, h), "to the right of " + view),
                    (Box.From(r.X0, r.Y0 - gap, w, h), "below " + view),
                    (Box.From(r.X0 - gap - w, r.Y1, w, h), "to the left of " + view),
                    (Box.From(r.X0, r.Y1 + gap + h, w, h), "above " + view),
                };
                foreach (var c in around)
                    if (clear(c.Item1)) return new Spot { Cx = c.Item1.Cx, Cy = c.Item1.Cy, Free = true, How = c.Item2 };
            }

            // every place that touches the margin or stands off something taken by the gap
            var xs = new List<double> { inner.X0, inner.X1 - w };
            var ys = new List<double> { inner.Y1, inner.Y0 + h };
            foreach (Box t in taken)
            {
                xs.Add(t.X1 + gap);
                xs.Add(t.X0 - gap - w);
                xs.Add(t.X0);
                xs.Add(t.X1 - w);
                ys.Add(t.Y0 - gap);
                ys.Add(t.Y1 + gap + h);
                ys.Add(t.Y1);
                ys.Add(t.Y0 + h);
            }
            var places = new List<Box>();
            foreach (double y1 in ys.Distinct())
                foreach (double x0 in xs.Distinct())
                {
                    Box b = Box.From(x0, y1, w, h);
                    if (clear(b)) places.Add(b);
                }
            if (places.Count > 0)
            {
                if (beside != null)
                {
                    Box r = beside.Value;
                    Box near = places.OrderBy(b => Math.Pow(b.Cx - r.Cx, 2) + Math.Pow(b.Cy - r.Cy, 2))
                                     .ThenByDescending(b => b.Y1).ThenBy(b => b.X0).First();
                    return new Spot { Cx = near.Cx, Cy = near.Cy, Free = true, How = "in the clear place nearest to " + view };
                }
                Box first = places.OrderByDescending(b => b.Y1).ThenBy(b => b.X0).First();
                return new Spot { Cx = first.Cx, Cy = first.Cy, Free = true, How = "in the first clear place from the top left" };
            }

            if (beside != null)
            {
                Box r = beside.Value;
                Box b = Box.From(r.X1 + gap, r.Y1, w, h);
                // as far as the sheet lets it: a viewport off the sheet is harder to find than one lying over another
                double dx = b.X1 > inner.X1 ? inner.X1 - b.X1 : b.X0 < inner.X0 ? inner.X0 - b.X0 : 0.0;
                double dy = b.Y0 < inner.Y0 ? inner.Y0 - b.Y0 : b.Y1 > inner.Y1 ? inner.Y1 - b.Y1 : 0.0;
                if (inner.W < w) dx = inner.Cx - b.Cx;
                if (inner.H < h) dy = inner.Cy - b.Cy;
                return new Spot
                {
                    Cx = b.Cx + dx, Cy = b.Cy + dy, Free = false,
                    How = "beside " + view + ", over what is there: the sheet has no clear place of its size",
                };
            }
            return new Spot
            {
                Cx = area.Cx, Cy = area.Cy, Free = false,
                How = "in the middle of the sheet, over what is there: the sheet has no clear place of its size",
            };
        }

        /// <summary>
        /// What stands on a sheet, drawn together: boxes that overlap or
        /// stand nearer to each other than <paramref name="join"/> become
        /// one box around them, until none do. A table drawn of lines and
        /// text is then one thing to keep clear of, not hundreds. No more
        /// than <paramref name="most"/> boxes come back: while there are
        /// more, they are joined over twice the distance.
        /// </summary>
        public static List<Box> Merge(IList<Box> boxes, double join, int most = 120)
        {
            var all = new List<Box>(boxes ?? new List<Box>());
            if (all.Count < 2) return all;
            double reach = Math.Max(join, 0.0);
            Box whole = all[0];
            foreach (Box b in all) whole = Box.Around(whole, b);
            double least = Math.Max(whole.W, whole.H) / 200.0;
            while (true)
            {
                var done = new List<Box>();
                foreach (Box start in all)
                {
                    Box b = start;
                    bool again = true;
                    while (again)
                    {
                        again = false;
                        for (int i = done.Count - 1; i >= 0; i--)
                        {
                            if (!done[i].Near(b, reach)) continue;
                            b = Box.Around(b, done[i]);
                            done.RemoveAt(i);
                            again = true;
                        }
                    }
                    done.Add(b);
                }
                all = done;
                if (all.Count <= Math.Max(most, 1) || least <= 0) return all;
                reach = Math.Max(reach * 2.0, least);
            }
        }

        /// <summary>
        /// What is drawn and written on a sheet, as things for a new
        /// viewport to keep clear of: what touches is drawn together
        /// (<see cref="Merge"/>) - but for the lines that run across more
        /// than <see cref="FRAME_SHARE"/> of the sheet. Those are a frame
        /// or a divider: each stays the thin thing it is, to be kept clear
        /// of by itself. Drawn together, the four lines of a frame would be
        /// one box the size of the sheet, and the sheet would have no room.
        /// </summary>
        /// <param name="area">The sheet.</param>
        /// <param name="join">How near two things are to be one (<see cref="JOIN_MM"/>).</param>
        /// <param name="thin">How thin a box is to be a line (<see cref="LINE_MM"/>).</param>
        public static List<Box> Drawn(IList<Box> boxes, Box area, double join, double thin, int most = 120)
        {
            var across = new List<Box>();
            var rest = new List<Box>();
            foreach (Box b in boxes ?? new List<Box>())
            {
                bool line = Math.Min(b.W, b.H) <= thin;
                bool runs = (area.W > 0 && b.W > FRAME_SHARE * area.W) || (area.H > 0 && b.H > FRAME_SHARE * area.H);
                if (line && runs) across.Add(b);
                else rest.Add(b);
            }
            List<Box> all = Merge(rest, join, most);
            all.AddRange(across);
            return all;
        }

        /// <summary>
        /// The room a sheet has for views: the largest rectangle that none
        /// of the long lines of its title block runs through - the drawing
        /// area inside the border, without the strip of notes and titles
        /// beside or under it. <paramref name="lines"/> are the lines the
        /// title block is drawn of, as boxes. Only the walls among them
        /// count: thin, upright or level, and across more than
        /// <see cref="FRAME_SHARE"/> of the sheet. A wall may reach into the
        /// room by no more than <paramref name="thin"/>, as lines that
        /// cross at a corner do.
        ///
        /// Without walls the room is the sheet; so it is where the largest
        /// rectangle is less than <see cref="ROOM_SHARE"/> of the sheet,
        /// which is no drawing area.
        /// </summary>
        /// <param name="sheet">The sheet: its title block's box.</param>
        /// <param name="thin">How thin a box is to be a line (<see cref="LINE_MM"/>).</param>
        public static Box Room(Box sheet, IList<Box> lines, double thin)
        {
            if (lines == null || lines.Count == 0 || sheet.W <= 0 || sheet.H <= 0) return sheet;
            double tol = Math.Max(thin, 0.0);
            var upright = new List<Box>();
            var level = new List<Box>();
            foreach (Box l in lines)
            {
                // what lies off the sheet is nothing of it; what reaches beyond it counts as far as the sheet goes
                if (l.X1 < sheet.X0 - tol || l.X0 > sheet.X1 + tol || l.Y1 < sheet.Y0 - tol || l.Y0 > sheet.Y1 + tol) continue;
                double x0 = Math.Min(Math.Max(l.X0, sheet.X0), sheet.X1), x1 = Math.Min(Math.Max(l.X1, sheet.X0), sheet.X1);
                double y0 = Math.Min(Math.Max(l.Y0, sheet.Y0), sheet.Y1), y1 = Math.Min(Math.Max(l.Y1, sheet.Y0), sheet.Y1);
                var c = new Box(x0, y0, x1, y1);
                if (c.W <= tol && c.H > FRAME_SHARE * sheet.H) upright.Add(c);
                else if (c.H <= tol && c.W > FRAME_SHARE * sheet.W) level.Add(c);
            }
            if (upright.Count == 0 && level.Count == 0) return sheet;
            upright = upright.OrderByDescending(b => b.H).Take(MOST_WALLS).ToList();
            level = level.OrderByDescending(b => b.W).Take(MOST_WALLS).ToList();

            // a side of the room lies along a wall, or where a wall of the other direction ends
            List<double> xs = Cuts(sheet.X0, sheet.X1,
                                   upright.Select(b => b.Cx).Concat(level.SelectMany(b => new[] { b.X0, b.X1 })), tol);
            List<double> ys = Cuts(sheet.Y0, sheet.Y1,
                                   level.Select(b => b.Cy).Concat(upright.SelectMany(b => new[] { b.Y0, b.Y1 })), tol);
            Box best = sheet;
            double bestArea = -1.0;
            for (int i = 0; i < xs.Count; i++)
                for (int j = i + 1; j < xs.Count; j++)
                    for (int k = 0; k < ys.Count; k++)
                        for (int m = k + 1; m < ys.Count; m++)
                        {
                            var r = new Box(xs[i], ys[k], xs[j], ys[m]);
                            double area = r.W * r.H;
                            if (area <= bestArea) continue;
                            bool crossed =
                                upright.Any(w => w.Cx > r.X0 + tol && w.Cx < r.X1 - tol &&
                                                 Math.Min(w.Y1, r.Y1) - Math.Max(w.Y0, r.Y0) > tol) ||
                                level.Any(w => w.Cy > r.Y0 + tol && w.Cy < r.Y1 - tol &&
                                               Math.Min(w.X1, r.X1) - Math.Max(w.X0, r.X0) > tol);
                            if (crossed) continue;
                            best = r;
                            bestArea = area;
                        }
            return bestArea >= ROOM_SHARE * sheet.W * sheet.H ? best : sheet;
        }

        /// <summary>The two ends of a sheet and the places between them where a side of its room may lie, in order, each once.</summary>
        private static List<double> Cuts(double from, double to, IEnumerable<double> at, double tol)
        {
            var cuts = new List<double> { from };
            foreach (double c in at.Where(c => c > from + tol && c < to - tol).OrderBy(c => c))
                if (c - cuts[cuts.Count - 1] > tol) cuts.Add(c);
            cuts.Add(to);
            return cuts;
        }

        /// <summary>
        /// Where on a sheet a box <paramref name="w"/> by
        /// <paramref name="h"/> may lie: in the sheet's room
        /// (<see cref="Room"/>), and the margin in from the sheet's edge.
        /// A box too large for that may lie anywhere in the room.
        /// </summary>
        public static Box Within(Box sheet, Box room, double margin, double w, double h)
        {
            Box within = Box.Common(room, sheet.In(margin));
            return within.W < w || within.H < h ? room : within;
        }

        /// <summary>
        /// The lines of a title block that a view in the sheet's room has
        /// to keep clear of: those in the room and on its edge, as far as
        /// they lie there. What is drawn in the strip beside the room is
        /// no concern of a view that cannot go there.
        /// </summary>
        public static List<Box> Inside(Box room, IList<Box> lines, double thin)
        {
            var inside = new List<Box>();
            double tol = Math.Max(thin, 0.0);
            foreach (Box l in lines ?? new List<Box>())
            {
                double x0 = Math.Max(l.X0, room.X0 - tol), x1 = Math.Min(l.X1, room.X1 + tol);
                double y0 = Math.Max(l.Y0, room.Y0 - tol), y1 = Math.Min(l.Y1, room.Y1 + tol);
                if (x1 < x0 || y1 < y0) continue;
                // the end of a line that only touches the room's edge from outside is a point, not a thing
                if (Math.Max(x1 - x0, y1 - y0) <= 2 * tol) continue;
                inside.Add(new Box(x0, y0, x1, y1));
            }
            return inside;
        }

        // ------------------------------------------------------------------ names

        /// <summary>
        /// What is wrong with a name for a view, or null: "has no name",
        /// "has a character Revit does not take in a view's name: "?"" -
        /// every such character it holds, each once, in the order they
        /// stand in.
        /// </summary>
        public static string NameProblem(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) return "has no name";
            var bad = new List<string>();
            foreach (char c in n)
            {
                string said = c < ' ' ? "a line break or tab"
                            : BAD_NAME_CHARS.IndexOf(c) >= 0 ? "\"" + c + "\"" : null;
                if (said != null && !bad.Contains(said)) bad.Add(said);
            }
            if (bad.Count == 0) return null;
            return (bad.Count == 1 ? "has a character" : "has characters")
                 + " Revit does not take in a view's name: " + AndList(bad);
        }

        /// <summary>"A", "A and B", "A, B and C".</summary>
        public static string AndList(IEnumerable<string> parts)
        {
            List<string> all = (parts ?? new string[0]).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (all.Count == 0) return "";
            if (all.Count == 1) return all[0];
            return string.Join(", ", all.Take(all.Count - 1)) + " and " + all[all.Count - 1];
        }

        /// <summary>What a sheet in the list says under its name when views to be duplicated are on it: "SECTION A-A is on this sheet".</summary>
        public static string OnThisSheet(IEnumerable<string> views)
        {
            List<string> all = (views ?? new string[0]).Where(v => !string.IsNullOrEmpty(v)).ToList();
            if (all.Count == 0) return "";
            return AndList(all) + (all.Count == 1 ? " is" : " are") + " on this sheet";
        }

        /// <summary>
        /// The name a duplicate starts with: the original's and the number of
        /// the sheet it goes on ("SECTION A-A - S-0031"), with a count after
        /// it while a view of that name exists. Names are compared case
        /// aside, as Revit compares them.
        /// </summary>
        public static string ProposeName(string original, string sheetNumber, ICollection<string> taken)
        {
            string o = (original ?? "").Trim();
            string s = (sheetNumber ?? "").Trim();
            string first = s.Length > 0 ? o + " - " + s : o + " - Copy";
            var have = new HashSet<string>(taken ?? new string[0], StringComparer.OrdinalIgnoreCase);
            if (!have.Contains(first)) return first;
            for (int n = 2; ; n++)
            {
                string next = Py.Fmt("{0} ({1})", first, n);
                if (!have.Contains(next)) return next;
            }
        }

        /// <summary>
        /// What the choice of types reads, one for each: the type's own name
        /// where no other type in the list has it, else its family in front
        /// ("Section: Detail", "Detail View: Detail").
        /// </summary>
        public static List<string> TypeLabels(IList<string> families, IList<string> names)
        {
            var labels = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i] ?? "";
                bool shared = false;
                for (int j = 0; j < names.Count && !shared; j++)
                    shared = j != i && string.Equals(names[j] ?? "", name, StringComparison.OrdinalIgnoreCase);
                string family = i < families.Count ? families[i] ?? "" : "";
                labels.Add(shared && family.Length > 0 ? family + ": " + name : name);
            }
            // two types of one family and one name cannot be told apart by words: count them
            for (int i = 0; i < labels.Count; i++)
            {
                int n = 1;
                for (int j = 0; j < i; j++)
                    if (string.Equals(labels[j], labels[i], StringComparison.OrdinalIgnoreCase)) n++;
                if (n > 1) labels[i] = Py.Fmt("{0} ({1})", labels[i], n);
            }
            return labels;
        }

        // ------------------------------------------------------------------ the plan of duplicates

        /// <summary>A view to be duplicated, as the dialog needs it.</summary>
        public sealed class Source
        {
            /// <summary>What tells it apart: its element id as text.</summary>
            public string Key = "";
            public string Name = "";

            /// <summary>What its title reads on a sheet: Title on Sheet, or its name.</summary>
            public string Title = "";

            /// <summary>The sheet it is on, as the list of sheets words it; "" when on none.</summary>
            public string OnSheet = "";

            /// <summary>Its type, as <see cref="Types"/> words it.</summary>
            public string Type = "";

            /// <summary>The types it may be given, its own among them.</summary>
            public List<string> Types = new List<string>();

            /// <summary>The name of the view template it has; "" when it has none.</summary>
            public string Template = "";

            /// <summary>The view templates it may be given, by name.</summary>
            public List<string> Templates = new List<string>();

            /// <summary>
            /// The first choice of template: what the duplicate comes with,
            /// the template's name first so that a narrow cell still shows
            /// it - "Sections - Setting Out (as the original)", or
            /// "&lt;None&gt; (as the original)" for a view without one.
            /// </summary>
            public string SameTemplate
            {
                get { return (string.IsNullOrEmpty(Template) ? NO_TEMPLATE : Template) + AS_ORIGINAL; }
            }

            /// <summary>
            /// Every choice of template a row of this view offers: as the
            /// original, none, then the other templates by name. What the
            /// first choice stands for is not listed a second time.
            /// </summary>
            public List<string> TemplateChoices
            {
                get
                {
                    var all = new List<string> { SameTemplate };
                    if (!string.IsNullOrEmpty(Template)) all.Add(NO_TEMPLATE);
                    all.AddRange(Templates.Where(t => !string.IsNullOrEmpty(t) && !string.Equals(t, Template, StringComparison.Ordinal))
                                          .Distinct(StringComparer.Ordinal)
                                          .OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
                    return all;
                }
            }
        }

        /// <summary>A sheet a duplicate may go on.</summary>
        public sealed class Sheet
        {
            public string Key = "";
            public string Number = "";
            public string Name = "";

            /// <summary>"S-0031 - GENERAL ARRANGEMENT".</summary>
            public string Label
            {
                get { return string.IsNullOrEmpty(Name) ? Number : Number + " - " + Name; }
            }
        }

        /// <summary>One duplicate: of which view, on which sheet, and what was chosen for it.</summary>
        public sealed class Row
        {
            public Source Of;
            public Sheet On;
            public string Name = "";
            public string Title = "";
            public string Type = "";
            public string Template = "";

            /// <summary>Whether the template is left as the duplicate comes with it.</summary>
            public bool KeepsTemplate { get { return Of == null || Template == Of.SameTemplate; } }

            /// <summary>Whether the template is taken away.</summary>
            public bool DropsTemplate { get { return Template == NO_TEMPLATE; } }

            /// <summary>Whether the type is left as the duplicate comes with it.</summary>
            public bool KeepsType { get { return Of == null || Type == Of.Type; } }
        }

        /// <summary>
        /// The duplicates to make: one of every view for every sheet ticked.
        /// A row keeps what was typed and chosen in it while its sheet is
        /// unticked and ticked again.
        /// </summary>
        public sealed class Plan
        {
            private readonly List<Source> _sources;
            private readonly HashSet<string> _taken;
            private readonly Dictionary<string, Row> _made = new Dictionary<string, Row>(StringComparer.Ordinal);

            /// <param name="sources">The views to duplicate.</param>
            /// <param name="viewNames">The names of the views the model has: a duplicate may take none of them.</param>
            public Plan(IEnumerable<Source> sources, IEnumerable<string> viewNames)
            {
                _sources = (sources ?? new Source[0]).Where(s => s != null).ToList();
                _taken = new HashSet<string>((viewNames ?? new string[0]).Select(n => (n ?? "").Trim()),
                                             StringComparer.OrdinalIgnoreCase);
            }

            public IList<Source> Sources { get { return _sources; } }

            /// <summary>The rows for the sheets ticked, in the order of the sheets given and of the views within a sheet.</summary>
            public List<Row> Rows(IEnumerable<Sheet> ticked)
            {
                var rows = new List<Row>();
                foreach (Sheet sheet in ticked ?? new Sheet[0])
                {
                    if (sheet == null) continue;
                    foreach (Source src in _sources)
                    {
                        string key = src.Key + "|" + sheet.Key;
                        Row row;
                        if (!_made.TryGetValue(key, out row))
                        {
                            var names = new HashSet<string>(_taken, StringComparer.OrdinalIgnoreCase);
                            foreach (Row r in _made.Values) names.Add((r.Name ?? "").Trim());
                            row = new Row
                            {
                                Of = src, On = sheet,
                                Name = ProposeName(src.Name, sheet.Number, names),
                                Title = string.IsNullOrEmpty(src.Title) ? src.Name : src.Title,
                                Type = src.Type,
                                Template = src.SameTemplate,
                            };
                            _made[key] = row;
                        }
                        rows.Add(row);
                    }
                }
                return rows;
            }

            /// <summary>How many duplicates the sheets ticked come to.</summary>
            public int Count(int sheets)
            {
                return Math.Max(sheets, 0) * _sources.Count;
            }

            /// <summary>What the dialog says about the number of duplicates, as sheets are ticked.</summary>
            public string CountLine(int sheets)
            {
                if (_sources.Count == 0) return "Nothing to duplicate.";
                if (sheets <= 0)
                    return "No sheet is ticked yet: tick the sheets to place on, and one duplicate is made for each.";
                int n = Count(sheets);
                if (_sources.Count == 1)
                    return sheets == 1
                        ? Py.Fmt("1 sheet ticked: 1 duplicate of {0} will be made.", _sources[0].Name)
                        : Py.Fmt("{0} sheets ticked: {0} duplicates of {1} will be made, one on each.", sheets, _sources[0].Name);
                return Py.Fmt("{0} views on {1} sheet{2}: {3} duplicates will be made, one of each view on {4}.",
                              _sources.Count, sheets, sheets == 1 ? "" : "s", n, sheets == 1 ? "the sheet" : "each sheet");
            }

            /// <summary>
            /// What stops the rows from being made, most telling first: a
            /// name Revit would refuse, a name used twice, a name a view of
            /// the model has. Empty when they can be made.
            /// </summary>
            public List<string> Problems(IList<Row> rows)
            {
                var problems = new List<string>();
                var seen = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
                foreach (Row row in rows ?? new List<Row>())
                {
                    string name = (row.Name ?? "").Trim();
                    string where = row.On != null ? "The duplicate for " + row.On.Number : "A duplicate";
                    string wrong = NameProblem(name);
                    if (wrong != null)
                    {
                        problems.Add(where + " " + wrong + ".");
                        continue;
                    }
                    if (_taken.Contains(name))
                        problems.Add(Py.Fmt("{0} cannot be called {1}: the model has a view of that name.", where, name));
                    else if (seen.ContainsKey(name))
                        problems.Add(Py.Fmt("Two duplicates are called {0}: every view needs a name of its own.", name));
                    else seen[name] = row;
                }
                return problems.Distinct().ToList();
            }
        }

        // ------------------------------------------------------------------ a made-up model for the dialog

        /// <summary>The made-up models the dialog of Duplicate and Place can be opened on without Revit, to be pictured on the build server.</summary>
        public static readonly string[] PreviewStages = { "one", "two" };

        /// <summary>
        /// A made-up model for <see cref="PreviewStages"/>: one section
        /// selected ("one") or two ("two"), nine sheets, and the names of
        /// the views the model has.
        /// </summary>
        public static void Preview(string stage, out List<Source> sources, out List<Sheet> sheets, out List<string> viewNames)
        {
            var types = new List<string> { "Building Section", "Detail", "Wall Section" };
            var templates = new List<string> { "Sections - General Arrangement", "Sections - Reinforcement", "Sections - Setting Out" };
            sources = new List<Source>
            {
                new Source
                {
                    Key = "501", Name = "SECTION A-A", Title = "SECTION A-A", OnSheet = "S-0030 - GENERAL ARRANGEMENT",
                    Type = "Building Section", Types = types, Template = "Sections - General Arrangement", Templates = templates,
                },
            };
            if (stage == "two")
                sources.Add(new Source
                {
                    Key = "502", Name = "SECTION B-B", Title = "CROSS SECTION AT MIDSPAN", OnSheet = "",
                    Type = "Wall Section", Types = types, Template = "", Templates = templates,
                });
            sheets = new List<Sheet>();
            string[][] made =
            {
                new[] { "S-0010", "LOCATION PLAN" }, new[] { "S-0011", "GENERAL NOTES" },
                new[] { "S-0030", "GENERAL ARRANGEMENT" }, new[] { "S-0031", "DECK PLAN AND SECTIONS" },
                new[] { "S-0032", "ABUTMENT DETAILS" }, new[] { "S-0033", "BEARING AND JOINT DETAILS" },
                new[] { "S-0040", "PILE LAYOUT" }, new[] { "S-0041", "PILE CAP REINFORCEMENT" },
                new[] { "S-0050", "PARAPET DETAILS" },
            };
            for (int i = 0; i < made.Length; i++)
                sheets.Add(new Sheet { Key = (900 + i).ToString(), Number = made[i][0], Name = made[i][1] });
            viewNames = new List<string>
            {
                "SECTION A-A", "SECTION B-B", "SECTION C-C", "PLAN ON DECK", "SECTION A-A - S-0032", "Level 0", "Site",
            };
        }

        /// <summary>The steps the dialog of Duplicate and Place takes for a picture (its Go method).</summary>
        public static readonly string[] Steps =
        {
            "tick", "untick", "detailing", "marker", "find", "name", "title", "type", "template", "open",
        };

        /// <summary>"tick:S-0031" as what to do and what with; false for a step the dialog does not have.</summary>
        public static bool Step(string step, out string what, out string arg)
        {
            what = "";
            arg = "";
            string s = (step ?? "").Trim();
            int at = s.IndexOf(':');
            if (at <= 0) return false;
            what = s.Substring(0, at).Trim().ToLowerInvariant();
            arg = s.Substring(at + 1).Trim();
            return Steps.Contains(what);
        }

        /// <summary>"2=SECTION A-A (RC)" as the row, counted from 1, and what it is given.</summary>
        public static bool RowStep(string arg, out int row, out string value)
        {
            row = 0;
            value = "";
            int at = (arg ?? "").IndexOf('=');
            if (at <= 0 || !int.TryParse(arg.Substring(0, at).Trim(), out row) || row < 1) return false;
            value = arg.Substring(at + 1).Trim();
            return true;
        }

        // ------------------------------------------------------------------ words

        /// <summary>"1 view", "3 views".</summary>
        public static string Count(int n, string one, string many = null)
        {
            return Py.Fmt("{0} {1}", n, n == 1 ? one : many ?? one + "s");
        }

        /// <summary>What Place on Sheet asks before it moves a view that is on another sheet.</summary>
        public static string MoveQuestion(string view, string from, string to)
        {
            return Py.Fmt("{0} is already on sheet {1}.\n\nMove it to {2}?", view, from, to);
        }

        /// <summary>What Place on Sheet says before it asks about several views, some of them on other sheets.</summary>
        public static string OnOtherSheets(int moving, int all)
        {
            if (moving >= all)
                return all == 2 ? "Both views are on other sheets already." : Py.Fmt("All {0} views are on other sheets already.", all);
            return moving == 1
                ? Py.Fmt("1 of the {0} views is on another sheet already.", all)
                : Py.Fmt("{0} of the {1} views are on other sheets already.", moving, all);
        }

        /// <summary>The headline of Duplicate and Place's report.</summary>
        public static string MadeLine(int wanted, int made, int placed)
        {
            if (made == 0) return Py.Fmt("No duplicate was made of the {0} asked for.", wanted);
            string first = made == wanted ? Count(made, "duplicate") + " made" : Py.Fmt("{0} of {1} duplicates made", made, wanted);
            if (placed == made) return first + (made == 1 ? " and placed on its sheet." : ", each placed on its sheet.");
            return first + Py.Fmt("; {0} placed on {1}.", placed, placed == 1 ? "its sheet" : "their sheets");
        }
    }
}
