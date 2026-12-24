using System;
using System.Collections.Generic;
using System.Linq;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    // The ring of choices (a click or right click on anything), the family
    // panel and the settings panel - and the clicks that reach them.
    public sealed partial class BridgeBuilder
    {
        // =================================================================
        // the ring
        // =================================================================

        public sealed class RingItem
        {
            public string Label;
            /// <summary>Where its middle is, from the ring's centre.</summary>
            public double X, Y;
            internal Action Run;
        }

        public sealed class RingState
        {
            /// <summary>The centre: where the click was.</summary>
            public double X, Y;
            public double R;
            /// <summary>The words under the ring: what was clicked.</summary>
            public string Hub;
            /// <summary>How far below the centre the words start.</summary>
            public double HubTop;
            public List<RingItem> Items;
        }

        /// <summary>The ring while it is open; null while there is none.</summary>
        public RingState Ring { get; private set; }

        private static RingItem Item(string label, Action run) { return new RingItem { Label = label, Run = run }; }

        private void OpenRadial(double x, double y, string hub, List<RingItem> items)
        {
            int n = items.Count;
            double r = n > 6 ? 84 : n > 4 ? 72 : 62;
            double low = double.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                double a = -Math.PI / 2 + i * 2 * Math.PI / n;
                items[i].X = Js.Number(Js.ToFixed(r * Math.Cos(a), 1));
                items[i].Y = Js.Number(Js.ToFixed(r * Math.Sin(a), 1));
                low = Math.Max(low, r * Math.Sin(a));
            }
            Ring = new RingState { X = x, Y = y, R = r, Hub = hub, Items = items, HubTop = Js.Number(Js.ToFixed(low + 22 + 8, 0)) };
        }

        private void CloseRadial() { Ring = null; }

        /// <summary>A choice of the ring was clicked: the ring goes, and the choice is done.</summary>
        public void RingPick(int index)
        {
            Do(() =>
            {
                RingState ring = Ring;
                if (ring == null || index < 0 || index >= ring.Items.Count) return;
                CloseRadial();
                ring.Items[index].Run();
            });
        }

        /// <summary>The words under the ring were clicked: the ring goes.</summary>
        public void RingClose() { Do(CloseRadial); }

        /// <summary>chordEndRing: where this chord stops at the posts, and its cutback.</summary>
        private void ChordEndRing(string role, double x, double y)
        {
            string name = role == "top_chord" ? "Top chord" : "Bottom chord", ck = role + "_cutback_m";
            object now = Design.Get(role + "_end");
            string mode = T(now) ? S(now) : "face";
            var items = new List<RingItem>();
            foreach (string[] each in CHORD_ENDS)
            {
                string[] c = each;
                if (c[0] != mode) items.Add(Item("To the " + c[1], () => SetDesign(role + "_end", c[0])));
            }
            items.Add(Item("Cutback at the face... (" + Mm(N(Design.Get(ck))) + ")",
                           () => InlineEditAt(x, y, Spec(N(Design.Get(ck)), "mm", v => SetDesign(ck, Math.Max(0, v.Value))))));
            OpenRadial(x, y, name + " ends - " + ChordEndName(now), items);
        }

        private void PieceRing(string role, int k, List<double?> list, double len, double x, double y)
        {
            bool has = list.Count > 0, isVar = has && list[k] == null;
            string name = ROLES[role];
            if (!has)
            {
                OpenRadial(x, y, name + " - one piece", new List<RingItem>
                {
                    Item("Add split...", () => InlineEditAt(x, y, Spec(len / 2, "mm", v => AddPiece(role, v.Value)))),
                    Item("Equal pieces...", () => InlineEditAt(x, y, Spec(6, "m", v => EqualPieces(role, v.Value)))),
                    Item("Family...", () => FamilyPop(role, x, y)),
                });
                return;
            }
            var items = new List<RingItem>();
            if (!isVar)
                items.Add(Item("Length...", () => InlineEditAt(x, y, Spec(len, "mm", v =>
                {
                    List<double?> l = ChordPieces(role);
                    if (k >= l.Count) return;
                    l[k] = Math.Max(0.001, v.Value);
                    SetPieces(role, l);
                }))));
            else items.Add(Item("Length...", () => InlineEditAt(x, y, Spec(len, "mm", v => SetVariableLength(role, v.Value)))));
            if (!isVar)
                items.Add(Item("Make this variable", () =>
                {
                    List<double?> l = ChordPieces(role);
                    if (k >= l.Count) return;
                    var ce = ChordExtent(role);
                    var sp = PieceSpans(ce.a, ce.b, l, 0);
                    int vi = l.IndexOf(null);
                    if (vi >= 0) l[vi] = sp[vi].b - sp[vi].a;
                    l[k] = null;
                    SetPieces(role, l);
                }));
            items.Add(Item("Add split after...", () => InlineEditAt(x, y, Spec(len / 2, "mm", v => AddPiece(role, v.Value, k)))));
            if (!isVar)
                items.Add(Item("Remove piece", () =>
                {
                    List<double?> l = ChordPieces(role);
                    if (k < l.Count) l.RemoveAt(k);
                    SetPieces(role, l);
                }));
            items.Add(Item("Equal pieces...", () => InlineEditAt(x, y, Spec(len, "m", v => EqualPieces(role, v.Value)))));
            items.Add(Item("One piece", () => SetPieces(role, new List<double?>())));
            items.Add(Item("Family...", () => FamilyPop(role, x, y)));
            OpenRadial(x, y, name + " piece " + Num(k + 1) + (isVar ? " (variable)" : ""), items);
        }

        /// <summary>A copy of design.types to change and hand to setDesign.</summary>
        private JObj TypesCopy() { return (JObj)Clone(Types()); }

        /// <summary>design[key] || dflt, as a number.</summary>
        private double Or(string key, double dflt)
        {
            object v = Design.Get(key);
            return T(v) ? N(v) : dflt;
        }

        private void MemberRing(string role, double x, double y)
        {
            ClosePop();
            var items = new List<RingItem> { Item("Family...", () => FamilyPop(role, x, y)) };
            if (role == "bottom_chord" || role == "top_chord")
            {
                string ck = role + "_cutback_m";
                items.Add(Item("Ends... (" + ChordEndName(Design.Get(role + "_end")) + ")", () => ChordEndRing(role, x, y)));
                items.Add(Item("Cutback at posts... (" + Mm(N(Design.Get(ck))) + ")",
                               () => InlineEditAt(x, y, Spec(N(Design.Get(ck)), "mm", v => SetDesign(ck, Math.Max(0, v.Value))))));
                items.Add(Item("Add split...", () => InlineEditAt(x, y, Spec(2.5, "m", v => AddPiece(role, v.Value)))));
            }
            if (role == "diagonal" || role == "vertical")
                items.Add(Item("Truss type...", () =>
                {
                    Action wanted = TrussWanted;
                    if (wanted != null) wanted();
                }));
            if (role == "diagonal")
                items.Add(Item("End clearance... (" + Mm(N(Design.Get("brace_end_offset_m"))) + ")",
                               () => InlineEditAt(x, y, Spec(N(Design.Get("brace_end_offset_m")), "mm",
                                                           v => SetDesign("brace_end_offset_m", Math.Max(0, v.Value))))));
            if (role == "end_crossbeam" && T(Types().Get("end_crossbeam")))
                items.Add(Item("Same as the cross beams", () =>
                {
                    JObj t = TypesCopy();
                    t.Remove("end_crossbeam");
                    SetDesign("types", t);
                }));
            if (role == "end_crossbeam") items.Add(Item("Cross beams... (" + TypeName("crossbeam") + ")", () => FamilyPop("crossbeam", x, y)));
            if (role == "crossbeam")
                items.Add(Item("End cross beams... (" + TypeName("end_crossbeam") + ")", () => FamilyPop("end_crossbeam", x, y)));
            if (role == "bracing" || role == "crossbeam" || role == "stringer")
            {
                string bracing = S(Design.Get("bracing"));
                if (role == "crossbeam")
                {
                    long between = Model.Layout.Bays - 1;
                    items.Add(Item("Cross beams between... (" + Num(between) + ")",
                                   () => InlineEditAt(x, y, Spec(between, "n", v => SetDesign("plan_bays", Math.Max(0, Js.Round(v.Value)) + 1),
                                                               min: 0))));
                }
                foreach (string[] each in new[] { new[] { "zigzag", "Single diagonals" }, new[] { "x", "X bracing" }, new[] { "none", "No bracing" } })
                {
                    string[] b = each;
                    if (b[0] != bracing) items.Add(Item(b[1], () => SetDesign("bracing", b[0])));
                }
                if (bracing == "zigzag")
                    items.Add(Item("Bays per diagonal... (" + Num(Or("brace_bays", 1)) + ")",
                                   () => InlineEditAt(x, y, Spec(Or("brace_bays", 1), "n",
                                                               v => SetDesign("brace_bays", Math.Max(1, Js.Round(v.Value))), min: 1))));
                if (bracing != "none")
                {
                    items.Add(Item((T(Design.Get("brace_mirror_span")) ? "Unmirror" : "Mirror") + " along the span",
                                   () => SetDesign("brace_mirror_span", !T(Design.Get("brace_mirror_span")))));
                    items.Add(Item((T(Design.Get("brace_mirror_across")) ? "Unmirror" : "Mirror") + " across",
                                   () => SetDesign("brace_mirror_across", !T(Design.Get("brace_mirror_across")))));
                }
                if (bracing == "x")
                    items.Add(Item(T(Design.Get("split_x")) ? "Whole X pieces" : "Split X at centre",
                                   () => SetDesign("split_x", !T(Design.Get("split_x")))));
                items.Add(Item("Beams between... (" + Num(Or("stringers_across", 0)) + ")",
                               () => InlineEditAt(x, y, Spec(Or("stringers_across", 0), "n",
                                                           v => SetDesign("stringers_across", Math.Max(0, Js.Round(v.Value))), min: 0))));
                if (role == "stringer")
                {
                    items.Add(Item("One fewer", () => SetDesign("stringers_across", Math.Max(0, N(Design.Get("stringers_across")) - 1))));
                    items.Add(Item("One more", () => SetDesign("stringers_across", Or("stringers_across", 0) + 1)));
                }
            }
            if (role == "stiffener")
            {
                int nowN = Bridge.StiffenerPositions(Nd(), F).Count;
                items.Add(Item("Spacing... (" + Mm(N(Design.Get("stiffener_spacing_m"))) + ")",
                               () => InlineEditAt(x, y, Spec(N(Design.Get("stiffener_spacing_m")), "mm", v =>
                               {
                                   Design["stiffener_mode"] = "spacing";
                                   SetDesign("stiffener_spacing_m", Math.Max(0, v.Value));
                               }))));
                items.Add(Item("One fewer", () =>
                {
                    Design["stiffener_mode"] = "count";
                    SetDesign("stiffeners_across", (double)Math.Max(0, nowN - 1));
                }));
                items.Add(Item("One more", () =>
                {
                    Design["stiffener_mode"] = "count";
                    SetDesign("stiffeners_across", (double)(nowN + 1));
                }));
                items.Add(Item("End gap... (" + Mm(N(Design.Get("stiffener_gap_m"))) + ")",
                               () => InlineEditAt(x, y, Spec(N(Design.Get("stiffener_gap_m")), "mm",
                                                           v => SetDesign("stiffener_gap_m", Math.Max(0, v.Value))))));
                items.Add(Item("No stiffeners", () =>
                {
                    Design["stiffener_mode"] = "count";
                    SetDesign("stiffeners_across", 0.0);
                }));
            }
            if (role == "railing")
            {
                object width = Design.Get("railing_width_m");
                items.Add(Item("Width... (" + (T(width) ? Mm(N(width)) : "deck") + ")",
                               () => InlineEditAt(x, y, Spec(Design.Get("railing_width_m") == null ? (double?)null : N(Design.Get("railing_width_m")),
                                                           "mm", v => SetDesign("railing_width_m", v == null ? null : (object)Math.Max(0.1, v.Value)),
                                                           true, "deck"))));
                items.Add(Item("No railing", () =>
                {
                    JObj t = TypesCopy();
                    t["railing"] = "none";
                    SetDesign("types", t);
                }));
            }
            if (role == "deck")
            {
                items.Add(Item("Railing... (" + TypeName("railing") + ")", () => FamilyPop("railing", x, y)));
                items.Add(Item("Revit level...", () => FamilyPop("deck", x, y)));
                items.Add(Item("Deck ends...", () =>
                {
                    double d0 = Bridge.DeckExtent(Nd(), F).d0;
                    InlineEditAt(x, y, Spec(-d0, "mm", v => SetDesign("deck_end_m", Box(v)), true, "face"));
                }));
            }
            OpenRadial(x, y, ROLES[role] + " - " + TypeName(role), items);
        }

        private void LevelRing(string key, string which, double x, double y)
        {
            OpenRadial(x, y, which + " level", new List<RingItem>
            {
                Item("Type level...", () =>
                {
                    JObj nd = Nd();
                    Bridge.Frame ef = Bridge.EffectiveFrame(nd, F, Shared);
                    var ex = Bridge.DeckExtent(nd, F);
                    double s = key == "level_start_m" ? ex.d0 : ex.d1;
                    InlineEditAt(x, y, Spec(ef.Z0 + ef.Gradient * s + N(Design.Get("deck_top_offset_m")) + Shared, "level",
                                            v => SetDesign(key, Box(v)), true, "posts"));
                }),
                Item("Use post base", () => SetDesign(key, null)),
                Item("Truss height...", () => InlineEditAt(x, y, Spec(Bridge.TrussHeight(Nd(), F), "mm", v => SetDesign("height_m", Box(v))))),
            });
        }

        // =================================================================
        // the panels: a family for a role, and the settings
        // =================================================================

        /// <summary>A line of a list: what it stands for, and what it says.</summary>
        public sealed class Option
        {
            public string Value, Text;
            public bool Disabled;
        }

        /// <summary>The family panel: the types of the model a role can take, with a box to search them.</summary>
        public sealed class FamilyState
        {
            public string Role;
            /// <summary>Where the click was that opened it; the panel opens just below.</summary>
            public double X, Y;
            public string Heading;
            /// <summary>The name of the type the role has now.</summary>
            public string Current;
            public string FindPlaceholder;
            /// <summary>What is typed in the search box; the list holds the types with every word of it.</summary>
            public string Find = "";
            /// <summary>How many lines of the list show at once.</summary>
            public int Size;
            public List<Option> Options;
            /// <summary>The line picked out in the list; -1 for none.</summary>
            public int Selected;
            /// <summary>A note under the list; null for none.</summary>
            public string Hint;
            /// <summary>The deck's panel also chooses the Revit level; null for any other role.</summary>
            public List<Option> Levels;
            public int Level;
            /// <summary>The deck's own note under the level.</summary>
            public string Hint2;
            internal string Key, Cur;
            internal bool Optional, Same;
            internal List<JObj> List;
        }

        /// <summary>The settings panel: every value of the design that has no place in the drawings.</summary>
        public sealed class SettingsState
        {
            public double X, Y;
            public List<Field> Fields;
        }

        /// <summary>A line of the settings panel.</summary>
        public sealed class Field
        {
            public string Id, Label;
            /// <summary>The grey words after the label; null for none.</summary>
            public string Hint;
            /// <summary>"select", "number" or "check".</summary>
            public string Kind;
            /// <summary>What the box or the list holds.</summary>
            public string Value;
            /// <summary>What an empty box shows in grey.</summary>
            public string Placeholder;
            public bool Checked;
            public List<Option> Options;
            /// <summary>
            /// How far a number box goes on an arrow key or one of its little
            /// arrows - on the page the browser's own doing for a box that
            /// takes numbers; 0 for a line that is no number box.
            /// </summary>
            public double Step;
            /// <summary>The least the arrows take a number box down to; null for no least.</summary>
            public double? Min;
            /// <summary>Where the steps are counted from: the least, or without one what the box held when the panel opened.</summary>
            internal double Base;
        }

        public FamilyState Family { get; private set; }
        public SettingsState Settings { get; private set; }

        private void ClosePop()
        {
            Family = null;
            Settings = null;
        }

        /// <summary>The panel's own close button.</summary>
        public void ClosePopup() { Do(ClosePop); }

        private List<Option> LevelOptions(out int selected)
        {
            var res = new List<Option>();
            selected = 0;
            string now = SU(Design, "level");
            foreach (JObj l in DataList("levels"))
            {
                if (SU(l, "id") == now) selected = res.Count;
                res.Add(new Option { Value = SU(l, "id"), Text = S(l.Get("name")) + " (" + Js.ToFixed(N(l.Get("elevation_m")), 3) + " m)" });
            }
            if (res.Count == 0) selected = -1;             // an empty list shows no line
            return res;
        }

        private static void FamilyOptions(FamilyState f, string q)
        {
            f.Find = q ?? "";
            string[] words = (q ?? "").ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var o = new List<Option>();
            int selected = -1;
            if (f.Optional)
            {
                if (f.Cur == "none" || f.Cur.Length == 0) selected = o.Count;
                o.Add(new Option { Value = "none", Text = "(none)" });
            }
            if (f.Same)
            {
                if (f.Cur.Length == 0) selected = o.Count;
                o.Add(new Option { Value = "same", Text = "(same as the cross beams)" });
            }
            if (f.List.Count == 0) o.Add(new Option { Value = "", Text = "(no types of this kind are loaded in the model)" });
            int shown = 0;
            foreach (JObj t in f.List)
            {
                string name = S(t.Get("name")).ToLowerInvariant();
                if (!words.All(w => name.IndexOf(w, StringComparison.Ordinal) >= 0)) continue;
                shown++;
                if (SU(t, "id") == f.Cur) selected = o.Count;
                o.Add(new Option { Value = SU(t, "id"), Text = S(t.Get("name")) });
            }
            if (f.List.Count > 0 && shown == 0) o.Add(new Option { Value = "", Text = "(nothing matches)", Disabled = true });
            f.Options = o;
            f.Selected = selected;
        }

        private void FamilyPop(string role, double x, double y)
        {
            Settings = null;
            var f = new FamilyState { Role = role, X = x, Y = y, List = TypeList(role), Key = TypeKey(role) };
            object cur = Types().Get(f.Key);
            f.Cur = T(cur) ? S(cur) : "";
            f.Optional = role == "stiffener" || role == "railing";
            f.Same = role == "end_crossbeam";
            JObj known = Known(f.List, f.Cur);
            f.Current = known != null && T(known.Get("name")) ? S(known.Get("name"))
                      : f.Optional ? "(none)" : f.Same ? "(same as the cross beams)" : "(first type)";
            if (role == "top_chord" || role == "bottom_chord")
                f.Hint = "Pieces: the strip under the elevation - click + to add a split and type its length; the dashed piece is the "
                         + "variable one and takes the rest.";
            if (f.Same)
                f.Hint = "The two cross beams on the post centrelines at the ends. Their tops stay on the floor underside like the others.";
            if (role == "deck")
            {
                int level;
                f.Levels = LevelOptions(out level);
                f.Level = level;
                f.Hint2 = "Thickness comes from the floor type.";
            }
            f.Heading = ROLES[role] + " family";
            f.FindPlaceholder = "type to search the " + Num(f.List.Count) + " types...";
            f.Size = Math.Max(4, Math.Min(10, f.List.Count + (f.Optional ? 1 : 0)));
            FamilyOptions(f, "");
            Family = f;
        }

        private void FamilyPickNow(FamilyState f)
        {
            if (f.Selected < 0 || f.Selected >= f.Options.Count) return;
            Option o = f.Options[f.Selected];
            if (o.Value.Length == 0) return;
            JObj t = TypesCopy();
            if (o.Value == "same") t.Remove(f.Key);
            else t[f.Key] = o.Value;
            SetDesign("types", t);
            f.Cur = o.Value == "same" ? "" : o.Value;
            f.Current = o.Text;
        }

        /// <summary>A line of the family panel's list was chosen: the role takes that type.</summary>
        public void FamilyPick(int index)
        {
            Do(() =>
            {
                FamilyState f = Family;
                if (f == null || index < 0 || index >= f.Options.Count || f.Options[index].Disabled) return;
                f.Selected = index;
                FamilyPickNow(f);
            });
        }

        /// <summary>Something was typed in the family panel's search box: the list shows the types with every word in their name.</summary>
        public void FamilyFind(string text)
        {
            Do(() =>
            {
                FamilyState f = Family;
                if (f == null) return;
                FamilyOptions(f, text);
                int n = f.Options.Count;
                if (n == 1 + (f.Optional || f.Same ? 1 : 0) && f.Options[n - 1].Value.Length > 0) f.Selected = n - 1;
            });
        }

        /// <summary>Enter in the search box: the first type of the list is taken.</summary>
        public void FamilyEnter()
        {
            Do(() =>
            {
                FamilyState f = Family;
                if (f == null) return;
                int first = f.Options.FindIndex(o => o.Value.Length > 0 && o.Value != "none" && o.Value != "same");
                if (first < 0) return;
                f.Selected = first;
                FamilyPickNow(f);
            });
        }

        /// <summary>A level was chosen in the deck's panel.</summary>
        public void FamilyLevel(int index)
        {
            Do(() =>
            {
                FamilyState f = Family;
                if (f == null || f.Levels == null || index < 0 || index >= f.Levels.Count) return;
                f.Level = index;
                string v = f.Levels[index].Value;
                SetDesign("level", v.Length > 0 ? v : null);
            });
        }

        private static Field Select(string id, string label, List<Option> options, string value)
        {
            var f = new Field { Id = id, Label = label, Kind = "select", Options = options };
            f.Value = options.Any(o => o.Value == value) ? value : options.Count > 0 ? options[0].Value : "";
            return f;
        }

        private static Field Number(string id, string label, string hint, string value, string placeholder = null)
        {
            return new Field { Id = id, Label = label, Hint = hint, Kind = "number", Value = NumberBox(value), Placeholder = placeholder };
        }

        private static Field Check(string id, string label, bool on)
        {
            return new Field { Id = id, Label = label, Kind = "check", Checked = on };
        }

        private static List<Option> Options(params string[] valueText)
        {
            var res = new List<Option>();
            for (int i = 0; i + 1 < valueText.Length; i += 2) res.Add(new Option { Value = valueText[i], Text = valueText[i + 1] });
            return res;
        }

        private void SettingsPop(double x, double y)
        {
            Family = null;
            int level;
            List<Option> levels = LevelOptions(out level);
            var ends = new List<Option>();
            foreach (string[] c in CHORD_ENDS) ends.Add(new Option { Value = c[0], Text = "the " + c[1] });
            var rails = Options("none", "(none)");
            object railing = Types().Get("railing");
            string rail = !T(railing) || S(railing) == "none" ? "none" : null;
            foreach (JObj t in DataList("railing_types"))
            {
                if (SU(t, "id") == SU(Types(), "railing")) rail = SU(t, "id");
                rails.Add(new Option { Value = SU(t, "id"), Text = S(t.Get("name")) });
            }
            Func<string, string> end = key => T(Design.Get(key)) ? S(Design.Get(key)) : "face";
            object bays = Design.Get("plan_bays"), width = Design.Get("railing_width_m");
            var fields = new List<Field>
            {
                Select("sp_mode", "Panels by", Options("length", "target length", "count", "count"), S(Design.Get("panel_mode"))),
                Number("sp_bays", "Cross beams between the posts", "spread equally; blank = follow the panels",
                       bays == null ? "" : Num(N(bays) - 1), "panels"),
                Select("sp_level", "Revit level", levels, levels.Count > 0 ? levels[level].Value : ""),
                Number("sp_tcut", "Top chord cutback", "mm, short of the post face at each end", Mm(N(Design.Get("top_chord_cutback_m")))),
                Number("sp_cut", "Bottom chord cutback", "mm, short of the post face at each end", Mm(N(Design.Get("bottom_chord_cutback_m")))),
                Select("sp_tend", "Top chord ends at", ends, end("top_chord_end")),
                Select("sp_bend", "Bottom chord ends at", ends, end("bottom_chord_end")),
                Number("sp_boff", "End diagonal clearance",
                       "mm from the post faces; the end diagonals and plan braces stop short, their lines still run to the post centrelines",
                       Mm(N(Design.Get("brace_end_offset_m")))),
                Check("sp_posts", "End posts (the picked posts usually are them)", T(Design.Get("end_posts"))),
                Number("sp_bb", "Bays per brace diagonal", "single diagonals", Num(Or("brace_bays", 1))),
                Check("sp_mspan", "Mirror the plan bracing along the span (end for end)", T(Design.Get("brace_mirror_span"))),
                Check("sp_macross", "Mirror the plan bracing across (side for side)", T(Design.Get("brace_mirror_across"))),
                Check("sp_splitx", "Split each X at its centre (diagonals are always cut at the cross beams)", T(Design.Get("split_x"))),
                Number("sp_str", "Beams between cross beams", "per bay, 0 = none", Num(Or("stringers_across", 0))),
                Select("sp_smode", "Stiffeners set out by", Options("spacing", "spacing", "count", "count"), S(Design.Get("stiffener_mode"))),
                Number("sp_ssp", "Stiffener spacing", "mm, line to line; the set is centred on the floor",
                       Mm(N(Design.Get("stiffener_spacing_m")))),
                Number("sp_stiff", "Stiffeners across (count mode)", null, SU(Design, "stiffeners_across")),
                Number("sp_gap", "Stiffener end gap", "mm", Mm(N(Design.Get("stiffener_gap_m")))),
                Select("sp_rail", "Railing", rails, rail),
                Number("sp_rw", "Railing width", "mm, centred on the centreline; blank = deck less the inset",
                       T(width) ? Mm(N(width)) : "", "deck"),
                Number("sp_ins", "Railing inset", "mm, when no width", Mm(N(Design.Get("railing_inset_m")))),
            };
            foreach (Field f in fields)
            {
                double[] step;
                if (!BoxSteps.TryGetValue(f.Id, out step)) continue;
                f.Step = step[1];
                if (!double.IsNaN(step[0])) f.Min = step[0];
                double held = ParseFloat(f.Value);
                f.Base = f.Min ?? (double.IsNaN(held) ? 0 : held);
            }
            Settings = new SettingsState { X = x, Y = y, Fields = fields };
        }

        /// <summary>The min and step the page gives each number box of its settings (NaN: no min).</summary>
        private static readonly Dictionary<string, double[]> BoxSteps = new Dictionary<string, double[]>
        {
            { "sp_bays", new[] { 0.0, 1 } }, { "sp_tcut", new[] { 0.0, 5 } }, { "sp_cut", new[] { 0.0, 5 } }, { "sp_boff", new[] { 0.0, 10 } },
            { "sp_bb", new[] { 1.0, 1 } }, { "sp_str", new[] { 0.0, 1 } }, { "sp_ssp", new[] { 0.0, 50 } }, { "sp_stiff", new[] { 0.0, 1 } },
            { "sp_gap", new[] { double.NaN, 10 } }, { "sp_rw", new[] { 0.0, 50 } }, { "sp_ins", new[] { double.NaN, 10 } },
        };

        /// <summary>
        /// An arrow key in a number box of the settings, or one of its little
        /// arrows: what the box holds after it, or null when the box stays
        /// as it is. The window puts the text in the box, which then takes
        /// it like anything typed.
        /// </summary>
        public string SettingsStep(string id, string typed, bool up)
        {
            Field f = SettingsField(id);
            if (f == null || f.Kind != "number") return null;
            return StepBox(typed, up, f.Step, f.Min, f.Base);
        }

        /// <summary>
        /// What a number box holds after an arrow key, the way the page's
        /// browser steps one (recorded from it, key by key, in the golden
        /// file): to the next step up or down, the steps counted from
        /// <paramref name="from"/> - the least the box takes, or without one
        /// what it was made with; a box that holds no number counts as
        /// holding nought; a number between two steps goes to the nearer one
        /// in the arrow's direction; under the least, up goes to the least
        /// and down does nothing. Null when the box stays as it is.
        /// </summary>
        public static string StepBox(string typed, bool up, double step, double? min, double from)
        {
            if (!(step > 0) || double.IsInfinity(step) || double.IsNaN(from) || double.IsInfinity(from)) return null;
            decimal st, b, lo = 0, cur;
            try
            {
                st = (decimal)step;
                b = (decimal)from;
                if (min != null) lo = (decimal)min.Value;
            }
            catch (OverflowException) { return null; }
            if (st <= 0) return null;
            string held = NumberBox(typed);
            int n = up ? 1 : -1;
            try
            {
                if (held.Length == 0)
                {
                    // no number: nought, or as near to it as leaves room for the step
                    cur = 0;
                    if (min != null && cur < lo - st * n) cur = lo - st * n;
                }
                else if (!decimal.TryParse(held, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cur))
                    return null;                                        // a number too long for the sums here: left alone
                if (min != null)
                {
                    if (up && cur < lo) return Same(Js.Str((double)lo), typed);
                    if (!up && cur <= lo) return null;
                }
                decimal v = cur;
                bool between = (cur - b) % st != 0;
                if (between)
                {
                    decimal q = (v - b) / st;
                    v = b + (up ? Math.Ceiling(q) : Math.Floor(q)) * st;
                }
                else v = b + Math.Round((v + st * n - b) / st, MidpointRounding.AwayFromZero) * st;
                if (min != null && v < lo) v = b + Math.Ceiling((lo - b) / st) * st;
                return Same(Js.Str((double)v), typed);
            }
            catch (OverflowException) { return null; }
        }

        private static string Same(string text, string typed)
        {
            return text == (typed ?? "") ? null : text;
        }


        /// <summary>The Settings button: the panel opens under it (x, y: the button's left and bottom).</summary>
        public void OpenSettings(double x, double y) { Do(() => SettingsPop(x, y)); }

        private Field SettingsField(string id)
        {
            return Settings == null ? null : Settings.Fields.FirstOrDefault(f => f.Id == id);
        }

        /// <summary>
        /// A box of the settings panel was typed in, or a line of one of its
        /// lists chosen: the design takes the value at once, as the page did
        /// on every key. A box that holds no number changes nothing.
        /// </summary>
        public void SettingsSet(string id, string typed)
        {
            Do(() =>
            {
                Field f = SettingsField(id);
                if (f == null || f.Kind == "check") return;
                string value = f.Kind == "number" ? NumberBox(typed) : typed ?? "";
                f.Value = f.Kind == "number" ? typed ?? "" : value;
                double v;
                switch (id)
                {
                    case "sp_mode": SetDesign("panel_mode", value); break;
                    case "sp_bays":
                        if (value.Length == 0) SetDesign("plan_bays", null);
                        else
                        {
                            v = Js.Round(ParseFloat(value));
                            SetDesign("plan_bays", Math.Max(0, double.IsNaN(v) ? 0 : v) + 1);
                        }
                        break;
                    case "sp_level": SetDesign("level", value.Length > 0 ? value : null); break;
                    case "sp_tcut":
                        v = ParseFloat(value);
                        if (!double.IsNaN(v) && v >= 0) SetDesign("top_chord_cutback_m", v / 1000);
                        break;
                    case "sp_cut":
                        v = ParseFloat(value);
                        if (!double.IsNaN(v) && v >= 0) SetDesign("bottom_chord_cutback_m", v / 1000);
                        break;
                    case "sp_tend": SetDesign("top_chord_end", value); break;
                    case "sp_bend": SetDesign("bottom_chord_end", value); break;
                    case "sp_boff":
                        v = ParseFloat(value);
                        if (!double.IsNaN(v) && v >= 0) SetDesign("brace_end_offset_m", v / 1000);
                        break;
                    case "sp_bb":
                        v = ParseInt(value);
                        if (!double.IsNaN(v)) SetDesign("brace_bays", Math.Max(1, v));
                        break;
                    case "sp_str":
                        v = ParseInt(value);
                        if (!double.IsNaN(v)) SetDesign("stringers_across", Math.Max(0, v));
                        break;
                    case "sp_smode": SetDesign("stiffener_mode", value); break;
                    case "sp_ssp":
                        v = ParseFloat(value);
                        if (!double.IsNaN(v) && v >= 0)
                        {
                            Design["stiffener_mode"] = "spacing";
                            SettingsField("sp_smode").Value = "spacing";
                            SetDesign("stiffener_spacing_m", v / 1000);
                        }
                        break;
                    case "sp_stiff":
                        v = ParseInt(value);
                        if (!double.IsNaN(v))
                        {
                            Design["stiffener_mode"] = "count";
                            SettingsField("sp_smode").Value = "count";
                            SetDesign("stiffeners_across", Math.Max(0, v));
                        }
                        break;
                    case "sp_gap":
                        v = ParseFloat(value);
                        if (!double.IsNaN(v)) SetDesign("stiffener_gap_m", v / 1000);
                        break;
                    case "sp_rail":
                        JObj t = TypesCopy();
                        t["railing"] = value.Length > 0 ? value : "none";
                        SetDesign("types", t);
                        break;
                    case "sp_rw":
                        if (value.Length == 0) SetDesign("railing_width_m", null);
                        else SetDesign("railing_width_m", Math.Max(0.1, ParseFloat(value) / 1000));
                        break;
                    case "sp_ins":
                        v = ParseFloat(value);
                        if (!double.IsNaN(v)) SetDesign("railing_inset_m", v / 1000);
                        break;
                }
            });
        }

        /// <summary>A tick of the settings panel was set or cleared.</summary>
        public void SettingsCheck(string id, bool on)
        {
            Do(() =>
            {
                Field f = SettingsField(id);
                if (f == null || f.Kind != "check") return;
                f.Checked = on;
                switch (id)
                {
                    case "sp_posts": SetDesign("end_posts", on); break;
                    case "sp_mspan": SetDesign("brace_mirror_span", on); break;
                    case "sp_macross": SetDesign("brace_mirror_across", on); break;
                    case "sp_splitx": SetDesign("split_x", on); break;
                }
            });
        }

        // =================================================================
        // clicks
        // =================================================================

        /// <summary>A click on a shape of a drawing, at a point of the window.</summary>
        public void Click(Node node, double x, double y)
        {
            if (node == null || node.Click == null) return;
            Do(() => node.Click(x, y));
        }

        /// <summary>
        /// A right click on a shape: what a click does, for anything that can
        /// be clicked - except a chord piece's length, which opens the ring
        /// where a click opens the box.
        /// </summary>
        public void RightClick(Node node, double x, double y)
        {
            if (node == null || node.In == "v3") return;
            Action<double, double> run = node.Menu ?? ((node.Is("hit") || node.Is("dim")) ? node.Click : null);
            if (run == null) return;
            Do(() => run(x, y));
        }

        /// <summary>
        /// The pointer went down somewhere: on the "ring", in a "pop" (a panel),
        /// in the "edit" box, or anywhere else. A ring closes for a press
        /// outside it; a panel for a press outside it and the box.
        /// </summary>
        public void Press(string where)
        {
            if (Ring == null && Family == null && Settings == null) return;
            Do(() =>
            {
                if (where != "ring") CloseRadial();
                if (where != "pop" && where != "edit") ClosePop();
            });
        }

        /// <summary>Escape: the ring and the panel close.</summary>
        public void Escape()
        {
            Do(() =>
            {
                CloseRadial();
                ClosePop();
            });
        }
    }
}
