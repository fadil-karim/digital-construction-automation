using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Lib
{
    // PRoW Bridge - drawing markups where they belong.
    //
    // A markup is drawn in one place: on its sheet itself, or in the home of
    // its view or of its part (ProwStatus.KeyOf), with the options that place
    // draws with (ProwStatus.OptionsFor) and by the one rule that says what
    // becomes of it (ProwPlan.FateOf). The window counts by the same three,
    // so what it shows as left is what a build draws.
    //
    // Drawing only ever adds. What was drawn goes with "Draw again", with
    // "Take away what was drawn", and when a view is lined up afresh - never
    // because a markup was ticked off since: that is said, and left alone.
    public static partial class ProwEngine
    {
        /// <summary>A sheet of the set as the window counts it: where each markup goes, and what becomes of it there.</summary>
        private sealed class Counted
        {
            public readonly Prow.SheetDef Sheet;
            private readonly ProwScan _scan;
            private readonly ProwPlan.Options _o, _on, _off;
            private readonly Dictionary<Prow.Element, Prow.Element> _notesOn, _notesOff;

            public Counted(Prow.SheetDef sheet, ProwScan scan)
            {
                Sheet = sheet;
                _scan = scan;
                _o = scan.Settings.Options(scan.Choices);
                _on = _o.WithMarks(true);
                _off = _o.WithMarks(false);
                _notesOn = ProwPlan.NotesOfArrows(sheet, _on);
                _notesOff = ProwPlan.NotesOfArrows(sheet, _off);
            }

            /// <summary>Where a markup is drawn: the sheet's id, a view's or a part's.</summary>
            public string KeyOf(Prow.Element e) { return ProwStatus.KeyOf(e, Sheet, _scan); }

            /// <summary>A place the sheet has: itself, one of its views, a part of one.</summary>
            public bool Has(string key) { return key == Sheet.Id || Sheet.ViewOrPart(key) != null; }

            /// <summary>AK's grid bubbles and section marks are drawn there: everywhere but in a view of the model, which has its own.</summary>
            public bool Marks(string key)
            {
                if (key == Sheet.Id) return true;
                return ProwStatus.OptionsFor(_scan.HomeOf(key), Sheet.ViewOrPart(key), _o).Marks;
            }

            public ProwPlan.Options Options(string key) { return Marks(key) ? _on : _off; }

            /// <summary>What becomes of a markup where it goes; for a leader, the note it is drawn with.</summary>
            public ProwPlan.Fate FateOf(Prow.Element e, out Prow.Element note)
            {
                note = null;
                string key = KeyOf(e);
                if (!Has(key)) return ProwPlan.Fate.Nothing;
                bool marks = Marks(key);
                return ProwPlan.FateOf(e, marks ? _on : _off, marks ? _notesOn : _notesOff, out note);
            }

            public bool Wanted(Prow.Element e)
            {
                Prow.Element note;
                return FateOf(e, out note) == ProwPlan.Fate.Draw;
            }

            /// <summary>
            /// A field of the title block that Copy Markups wrote on the
            /// sheet: the window neither draws nor counts those, so drawing
            /// again leaves them where they are. Only "Take away what was
            /// drawn" removes them.
            /// </summary>
            public bool NotOurs(Prow.Element e)
            {
                return e.ViewId == null && Prow.ZoneOf(e) == Prow.Zone.TitleBlock && !Wanted(e);
            }

            /// <summary>The view or part of a place was ticked off: nothing of it is drawn, and nothing of it is said.</summary>
            public bool Off(string key)
            {
                if (key == Sheet.Id) return false;
                Prow.ViewDef v = Sheet.ViewOrPart(key);
                ProwChoices c = _scan.Choices;
                return v != null && c != null && (c.ViewsOut.Contains(v.Id) || (v.PartOf != null && c.ViewsOut.Contains(v.PartOf)));
            }
        }

        /// <summary>Somewhere markups are drawn: a sheet itself, or the home of a view or of a part.</summary>
        private sealed class Spot
        {
            public string Key;
            public Prow.SheetDef Sheet;
            /// <summary>The view or part; null on the sheet itself.</summary>
            public Prow.ViewDef Def;
            public Home Home;
            /// <summary>The Revit view it is drawn in: the sheet, or the home. Null where there is none yet.</summary>
            public View View;
            /// <summary>"sheet 0031", "'S-0031 - WEST ABUTMENT PLAN'".</summary>
            public string What = "";

            /// <summary>Its markups can be drawn now: the place is there, and a section has its height.</summary>
            public bool Ready { get { return View != null && (Home == null || Home.Rec == null || Home.Rec.HeightSet); } }
        }

        private static Spot SpotOf(Model m, Prow.SheetDef sd, string key)
        {
            var s = new Spot { Key = key, Sheet = sd };
            if (key == sd.Id)
            {
                ViewSheet vs = m.SheetOf(sd.Id);
                s.View = vs;
                s.What = "sheet " + (vs != null ? vs.SheetNumber : sd.Id);
                return s;
            }
            s.Def = sd.ViewOrPart(key);
            s.Home = m.HomeOf(key);
            if (s.Home != null)
            {
                s.View = s.Home.View;
                s.What = "'" + s.Home.Fact.Name + "'";
            }
            else
            {
                s.What = Title(s.Def);
            }
            return s;
        }

        /// <summary>The spot a Draw or an Erase names: the home of View, or with Sheet alone the sheet itself.</summary>
        private static Spot SpotNamed(Job j)
        {
            ProwJob q = j.Ask;
            if (!string.IsNullOrEmpty(q.View))
            {
                Prow.SheetDef sd;
                Prow.ViewDef vd = Named(j, q.View, out sd);
                Spot s = SpotOf(j.M, sd, vd.Id);
                if (s.View == null) throw new Refusal(Title(vd) + " has no Revit view yet.");
                return s;
            }
            Prow.SheetDef sheet = string.IsNullOrEmpty(q.Sheet) ? null : j.Data.Sheet(q.Sheet);
            if (sheet == null) throw new Refusal("The markup set has no sheet " + (string.IsNullOrEmpty(q.Sheet) ? "by that name" : q.Sheet) + ".");
            Spot own = SpotOf(j.M, sheet, sheet.Id);
            if (own.View == null) throw new Refusal("Sheet " + sheet.Id + " is not in the model yet: Create Sheets makes it.");
            return own;
        }

        /// <summary>The markups of a view or of a part, whatever becomes of them: what is taken away when it is emptied.</summary>
        private static HashSet<string> Belonging(Prow.SheetDef sd, Prow.ViewDef vd)
        {
            IEnumerable<Prow.Element> es = vd.PartOf != null ? sd.Elements.Where(e => e.PartId == vd.Id) : sd.Elements.Where(e => e.ViewId == vd.Id);
            return new HashSet<string>(es.Where(e => e.Id != null).Select(e => e.Id), StringComparer.Ordinal);
        }

        /// <summary>The markups that are drawn in a spot as the window counts them now, whatever becomes of them.</summary>
        private static HashSet<string> MineIn(Model m, Spot s)
        {
            var counted = new Counted(s.Sheet, m.Scan);
            return new HashSet<string>(s.Sheet.Elements.Where(e => e.Id != null && counted.KeyOf(e) == s.Key).Select(e => e.Id), StringComparer.Ordinal);
        }

        // ------------------------------------------------------------------ what a job drew

        /// <summary>What a job drew, summed over the places it drew in.</summary>
        private sealed class Work
        {
            public readonly ProwRevit.Tally Tally = new ProwRevit.Tally();
            /// <summary>Markups drawn; elements taken away first; places something was drawn in; places Revit would not keep.</summary>
            public int Markups, Gone, Places, Broken;
            /// <summary>Left out now and still drawn: only "Draw again" takes those away.</summary>
            public int Stale;
            /// <summary>Drawn, but for a piece too small for Revit at the scale.</summary>
            public int Small;
            /// <summary>The markups Revit would not draw in this job, and why.</summary>
            public readonly Dictionary<string, string> Failed = new Dictionary<string, string>(StringComparer.Ordinal);
            /// <summary>A line per place; and what needs a look.</summary>
            public readonly List<string> Lines = new List<string>(), Says = new List<string>();
            public readonly List<string> Types = new List<string>(), Patterns = new List<string>();
        }

        /// <summary>The line styles, text types and region types a job draws with, as the settings say.</summary>
        private static ProwRevit.Kit KitFor(Job j, out ProwHatches hatches)
        {
            ProwSettings st = j.M.Scan.Settings ?? new ProwSettings();
            var kit = new ProwRevit.Kit(j.Doc);
            kit.Choose(new ProwRevit.TypePicks
            {
                Text = st.TextType ?? "", Hatch = st.HatchType ?? "", Mask = st.MaskType ?? "", Solid = st.SolidType ?? "",
            });
            hatches = null;
            if (st.OwnHatches)
            {
                hatches = new ProwHatches(j.Doc, j.Data.Styles, kit);
                kit.OwnHatch = hatches.TypeFor;
            }
            return kit;
        }

        /// <summary>Paper to a spot. In a view of the model the plane Revit takes detail lines in is found first (an open transaction).</summary>
        private static ProwRevit.Mapper MapperOf(Job j, Spot s)
        {
            if (s.Def == null) return ProwRevit.Mapper.ForSheet(j.Doc, (ViewSheet)s.View);
            if (s.Home.Rec == null) return ProwRevit.DraftingMapper(s.View, s.Def);
            ProwRevit.Mapper map = ProwRevit.Mapper.ForRecord(s.View, s.Home.Rec);
            map.FindPlane(j.Doc, s.View, s.Def.Rect.Centre);
            return map;
        }

        /// <summary>
        /// Draw in one spot what is wanted there and not there yet - with
        /// <paramref name="again"/>, take away first what was drawn there
        /// from its markups and draw all of it. One step: where Revit will
        /// not keep it, nothing of this spot changed and the others go on.
        /// </summary>
        private static void DrawSpot(Job j, Spot s, bool again, Work w)
        {
            if (!s.Ready) return;
            Model m = j.M;
            Document doc = j.Doc;
            var counted = new Counted(s.Sheet, m.Scan);
            List<Prow.Element> mine = s.Sheet.Elements.Where(e => e.Id != null && counted.KeyOf(e) == s.Key).ToList();
            if (mine.Count == 0) return;
            HashSet<string> drawn = m.TagsIn(s.View);
            HashSet<string> already = s.Def == null ? m.Scan.Already : new HashSet<string>();
            List<Prow.Element> wanted = mine.Where(counted.Wanted).ToList();
            // what goes first when it is drawn again: everything of this place but the title block's fields, which are not the window's
            var afresh = new HashSet<string>(mine.Where(e => !counted.NotOurs(e)).Select(e => e.Id), StringComparer.Ordinal);
            int toDraw = wanted.Count(e => !already.Contains(e.Id) && (again || !drawn.Contains(e.Id)));
            bool toErase = again && afresh.Any(drawn.Contains);
            if (!again && !counted.Off(s.Key))
                w.Stale += mine.Count(e => drawn.Contains(e.Id) && !counted.Wanted(e) && !counted.NotOurs(e));
            if (toDraw == 0 && !toErase) return;

            var tally = new ProwRevit.Tally();
            ProwRevit.Kit kit = null;
            ProwHatches hatches = null;
            List<string> tried = null;
            HashSet<string> now = null;
            int gone = 0;
            Exception ex = Step(j, "markups", () =>
            {
                kit = KitFor(j, out hatches);
                ProwRevit.Mapper map = MapperOf(j, s);
                HashSet<string> there = already;
                if (again) gone = ProwRevit.DeleteDrawn(doc, s.View, afresh);
                else there = new HashSet<string>(drawn.Concat(already), StringComparer.Ordinal);
                var drawer = new ProwRevit.Drawer(doc, s.View, map, kit, j.Data.Styles, tally);
                drawer.DrawSheet(s.Sheet, e => counted.KeyOf(e) == s.Key, counted.Options(s.Key), e => there.Contains(e.Id));
                drawer.Finish();
                tried = drawer.Tried;
                try { doc.Regenerate(); } catch (Exception) { }
                now = ProwRevit.TagsIn(doc, s.View);
            });
            if (ex != null)
            {
                bool noPlane = ex is InvalidOperationException && (ex.Message ?? "").IndexOf("does not take detail lines", StringComparison.Ordinal) >= 0;
                w.Broken++;
                w.Says.Add("Nothing was drawn " + (s.Def == null ? "on " : "in ") + s.What + ": " +
                           (noPlane ? "Revit takes no detail lines in it." : "Revit would not keep it" + Says(ex) + "."));
                return;
            }

            int made = 0;
            foreach (string id in tried)
            {
                string why;
                tally.Reasons.TryGetValue(id, out why);
                if (now.Contains(id))
                {
                    made++;
                    if (why == null) continue;
                    if (why.StartsWith("It is too small", StringComparison.Ordinal)) w.Small++;
                    else if (w.Says.Count < 60) w.Says.Add(id + " is drawn in part: " + Lower(why) + ".");
                }
                else
                {
                    w.Failed[id] = why ?? "Revit made nothing of it";
                }
            }
            w.Markups += made;
            w.Gone += gone;
            if (made > 0 || gone > 0) w.Places++;
            w.Lines.Add(Cap(s.What) + ": " + (made > 0 ? Count(made, "markup") + " drawn" : "nothing drawn") +
                        (gone > 0 ? ", after " + Count(gone, "element") + " drawn before " + (gone == 1 ? "was" : "were") + " taken away" : "") + ".");
            foreach (KeyValuePair<string, int> kv in tally.Made) w.Tally.Add(w.Tally.Made, kv.Key, kv.Value);
            foreach (string r in tally.Remarks) if (w.Says.Count < 60) w.Says.Add(r + ".");
            foreach (string t in kit.TypesMade) if (!w.Types.Contains(t)) w.Types.Add(t);
            if (hatches != null)
            {
                foreach (string t in hatches.TypesMade) if (!w.Types.Contains(t)) w.Types.Add(t);
                foreach (string p in hatches.PatternsMade) if (!w.Patterns.Contains(p)) w.Patterns.Add(p);
                foreach (string n in hatches.Notes) if (!w.Says.Contains(n)) w.Says.Add(n);
            }
        }

        /// <summary>
        /// After the drawing of a job: the markups Revit would not draw are
        /// kept in the model - those of before and those of now, less what
        /// is drawn since and what is no longer wanted - so the window shows
        /// them until they are.
        /// </summary>
        private static void KeepFailed(Job j, Work w)
        {
            j.Reread();
            Model m = j.M;
            if (m.Failed.Count == 0 && w.Failed.Count == 0) return;
            var all = new Dictionary<string, string>(m.Failed, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in w.Failed) all[kv.Key] = kv.Value;
            var keep = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Prow.SheetDef sd in j.Data.Sheets)
            {
                Counted counted = null;
                foreach (Prow.Element e in sd.Elements)
                {
                    string why;
                    if (e.Id == null || !all.TryGetValue(e.Id, out why)) continue;
                    counted = counted ?? new Counted(sd, m.Scan);
                    if (!counted.Wanted(e)) continue;
                    if (m.Scan.DrawnIn(counted.KeyOf(e)).Contains(e.Id)) continue;
                    keep[e.Id] = why;
                }
            }
            if (keep.Count == m.Failed.Count && keep.All(kv => m.Failed.ContainsKey(kv.Key) && m.Failed[kv.Key] == kv.Value)) return;
            Exception ex = Step(j, "markups not drawn", () => ProwStore.SaveFailed(j.Doc, keep));
            if (ex != null)
            {
                w.Says.Add("The list of markups Revit would not draw could not be kept in the model" + Says(ex) + ".");
                return;
            }
            // what was kept is what a reading would find: every one of them is wanted, and not drawn
            m.Failed = keep;
            m.Scan.Failed = new Dictionary<string, string>(keep, StringComparer.Ordinal);
            j.Fresh = true;
        }

        /// <summary>What was drawn, line by line, into the job's report.</summary>
        private static void ReportWork(Job j, Work w)
        {
            if (w.Lines.Count > 1 || (w.Lines.Count == 1 && w.Gone > 0)) foreach (string l in w.Lines) j.Say(l);
            if (w.Markups > 0)
            {
                var parts = new List<string>();
                foreach (string what in ProwRevit.Tally.Order)
                {
                    int n = Py.Get(w.Tally.Made, what, 0);
                    if (n > 0) parts.Add(KindWords(what, n));
                }
                if (parts.Count > 0) j.Say("Made of them: " + string.Join(", ", parts) + ".");
            }
            if (w.Patterns.Count > 0) j.Say("New fill patterns in the model: " + string.Join(", ", w.Patterns) + ".");
            if (w.Types.Count > 0) j.Say("New types in the model: " + string.Join(", ", w.Types) + ".");
            int shown = 0;
            foreach (KeyValuePair<string, string> kv in w.Failed.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (shown++ >= 25) break;
                j.Say(kv.Key + " was not drawn: " + Lower(kv.Value) + ".");
            }
            if (w.Failed.Count > 25) j.Say("… and " + Count(w.Failed.Count - 25, "more markup") + " Revit would not draw: the window marks them.");
            foreach (string s in w.Says.Take(40)) j.Say(s);
            if (w.Says.Count > 40) j.Say("… and " + N(w.Says.Count - 40) + " more remarks of the kind.");
            if (w.Small > 0)
                j.Say(Count(w.Small, "markup") + " " + (w.Small == 1 ? "has" : "have") + " a piece too small for Revit to draw at this scale; the rest of " +
                      (w.Small == 1 ? "it" : "each") + " is drawn.");
            if (w.Stale > 0)
                j.Say(Count(w.Stale, "markup") + " that " + (w.Stale == 1 ? "is" : "are") + " left out now " + (w.Stale == 1 ? "is" : "are") +
                      " still drawn: 'Draw again' on " + (w.Stale == 1 ? "its" : "their") + " row takes " + (w.Stale == 1 ? "it" : "them") + " away.");
        }

        private static string KindWords(string what, int n)
        {
            string one, many;
            switch (what)
            {
                case "Text notes": one = "text note"; many = "text notes"; break;
                case "Lists": one = "list"; many = "lists"; break;
                case "Leaders": one = "leader"; many = "leaders"; break;
                case "Dimensions": one = "dimension"; many = "dimensions"; break;
                case "Dimensions drawn as lines": one = "dimension drawn as lines"; many = "dimensions drawn as lines"; break;
                case "Lines": one = "line"; many = "lines"; break;
                case "Arcs": one = "arc"; many = "arcs"; break;
                case "Ellipses": one = "circle or ellipse"; many = "circles and ellipses"; break;
                case "Regions": one = "hatch"; many = "hatches"; break;
                case "Solid fills": one = "solid fill"; many = "solid fills"; break;
                case "Masks": one = "white box"; many = "white boxes"; break;
                default: one = many = what.ToLowerInvariant(); break;
            }
            return n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);
        }

        private static string Cap(string s)
        {
            return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        /// <summary>A reason as the tail of a sentence: no capital at its head, no full stop at its end.</summary>
        private static string Lower(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = s.TrimEnd('.');
            return s.StartsWith("Revit", StringComparison.Ordinal) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
        }

        // ------------------------------------------------------------------ the jobs

        private static void Draw(Job j)
        {
            Spot s = SpotNamed(j);
            if (!s.Ready) throw new Refusal(Cap(s.What) + " needs its height first: one click on AK's drawing, the same point in Revit.");
            Begin(j, "draw");
            var w = new Work();
            DrawSpot(j, s, j.Ask.Again, w);
            if (w.Broken > 0) throw new Refusal(w.Says[w.Says.Count - 1]);
            KeepFailed(j, w);
            ReportWork(j, w);
            string where = s.Def == null ? "on " + s.What : "in " + s.What;
            if (w.Markups == 0 && w.Failed.Count == 0 && w.Gone == 0)
                j.Res.Message = w.Says.Count > 0 ? w.Says[0] : "Everything wanted is drawn " + where + " already.";
            else
                j.Res.Message = "Drew " + Count(w.Markups, "markup") + (j.Ask.Again ? " afresh " : " ") + where +
                                (w.Failed.Count > 0 ? "; Revit would not draw " + N(w.Failed.Count) : "") + ".";
        }

        private static void Erase(Job j)
        {
            Spot s = SpotNamed(j);
            HashSet<string> mine = s.Def != null ? Belonging(s.Sheet, s.Def) : MineIn(j.M, s);
            if (s.Def != null) mine.UnionWith(MineIn(j.M, s));
            if (!mine.Any(id => j.M.TagsIn(s.View).Contains(id)))
            {
                j.Res.Message = "Nothing was drawn " + (s.Def == null ? "on " : "in ") + s.What + " from its markups.";
                return;
            }
            Begin(j, "take away");
            int gone = 0;
            Must(j, "take away", "Revit would not take it away", () => gone = ProwRevit.DeleteDrawn(j.Doc, s.View, mine));
            j.Res.Message = "Took away what was drawn " + (s.Def == null ? "on " : "in ") + s.What + ": " + Count(gone, "element") + ".";
        }
    }
}
