// The Bridge Builder window's logic against pyMEP's builder page.
//
// tools/bridge/builder_golden.js opens content/bridge/bridge_builder.html in a
// browser on a few made-up bridges, does to it what somebody would - clicks on
// the drawings, choices in the rings, values typed, the panels, undo, the 3D
// view, a design file loaded - and writes down what the page shows after every
// step (Golden/bridge-builder.json). The first test here does the same steps
// on DCAutomate.Lib.BridgeBuilder and compares everything: the status line,
// the tiles, the design, the ring, the box, the panel, the camera, and every
// shape of the four drawings.
//
// With BRIDGE_GOLDEN_KEEP=<folder> it writes what the class drew into that
// folder, in the form the script writes the page's (see the script's header).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    public class BridgeBuilderTests
    {
        private static readonly string GoldenPath = Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAutomate.Tests", "Golden", "bridge-builder.json");
        private static readonly Lazy<JObj> GoldenFile = new Lazy<JObj>(() => Json.ParseObj(File.ReadAllText(GoldenPath, Encoding.UTF8)));
        private static readonly string[] Drawings = { "elev", "plan", "sect", "v3" };
        private static readonly HashSet<string> Numeric = new HashSet<string> { "x", "y", "x1", "y1", "x2", "y2", "width", "height", "rx", "stroke-width", "font-size", "opacity" };

        private static JObj Case(string name)
        {
            foreach (object c in GoldenFile.Value.GetArr("cases"))
                if (((JObj)c).GetStr("name") == name) return (JObj)c;
            throw new InvalidOperationException("no case " + name + " in " + GoldenPath);
        }

        private static double Num(object v) { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }

        // -----------------------------------------------------------------
        // the class, in the words the script writes the page down in
        // -----------------------------------------------------------------

        private static BridgeBuilder.Drawing Drawing(BridgeBuilder b, string id)
        {
            switch (id)
            {
                case "elev": return b.Elev;
                case "plan": return b.Plan;
                case "sect": return b.Sect;
                case "v3": return b.V3;
            }
            throw new ArgumentException(id);
        }

        /// <summary>A drawing without its numbers: per shape its kind, its attributes in order, its words and its tip.</summary>
        private static string Canon(BridgeBuilder.Drawing d)
        {
            var lines = new List<string>();
            foreach (BridgeBuilder.Node n in d.Nodes)
            {
                var parts = new List<string>();
                foreach (KeyValuePair<string, object> a in n.Attrs)
                    parts.Add(a.Key + "=" + (a.Key == "points" || Numeric.Contains(a.Key) ? "#" : AttrText(a.Value)));
                lines.Add(n.Tag + "\u0001" + string.Join("\u0002", parts) + "\u0001" + (n.Text ?? "") + "\u0001" + (n.Title ?? ""));
            }
            return string.Join("\n", lines);
        }

        private static string AttrText(object v)
        {
            if (v is string) return (string)v;
            if (v is double) return Js.Str((double)v);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static string Sig(string canon)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(canon));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb + ":" + (canon.Length == 0 ? 0 : canon.Split('\n').Length).ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>The numbers of a drawing, shape by shape in the order of its attributes.</summary>
        private static List<List<double>> Numbers(BridgeBuilder.Drawing d)
        {
            var res = new List<List<double>>();
            foreach (BridgeBuilder.Node n in d.Nodes)
            {
                var one = new List<double>();
                foreach (KeyValuePair<string, object> a in n.Attrs)
                {
                    if (a.Key == "points") one.AddRange(a.Value as double[] ?? ParsePoints(a.Value as string));
                    else if (Numeric.Contains(a.Key)) one.Add(a.Value is string ? Js.Number(JsParseFloat((string)a.Value)) : Num(a.Value));
                }
                res.Add(one);
            }
            return res;
        }

        private static double[] ParsePoints(string text)
        {
            return (text ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => Js.Number(s)).ToArray();
        }

        private static string JsParseFloat(string s) { return s; }

        private static JArr Lines(List<BridgeBuilder.Option> options)
        {
            var res = new JArr();
            foreach (BridgeBuilder.Option o in options)
            {
                var one = new JArr { o.Value, o.Text };
                if (o.Disabled) one.Add(true);
                res.Add(one);
            }
            return res;
        }

        private static object Panel(BridgeBuilder b)
        {
            if (b.Family != null)
            {
                BridgeBuilder.FamilyState f = b.Family;
                var hints = new JArr();
                if (f.Hint != null) hints.Add(f.Hint);
                if (f.Hint2 != null) hints.Add(f.Hint2);
                var o = new JObj();
                o["kind"] = "family";
                o["heading"] = f.Heading;
                o["cur"] = f.Current;
                o["find"] = f.FindPlaceholder;
                o["size"] = (long)f.Size;
                o["at"] = (long)f.Selected;
                o["lines"] = Lines(f.Options);
                o["hints"] = hints;
                o["levels"] = f.Levels != null ? Lines(f.Levels) : null;
                o["level"] = f.Levels != null ? (object)(long)f.Level : null;
                return o;
            }
            if (b.Settings != null)
            {
                var fields = new JArr();
                foreach (BridgeBuilder.Field f in b.Settings.Fields)
                {
                    var o = new JObj();
                    o["id"] = f.Id;
                    o["label"] = f.Label;
                    o["hint"] = f.Hint;
                    o["kind"] = f.Kind;
                    // a number box of the page holds nothing while what was typed is no number
                    o["value"] = f.Kind == "check" ? (object)f.Checked : f.Kind == "number" ? BridgeBuilder.NumberBox(f.Value) : f.Value;
                    o["ph"] = string.IsNullOrEmpty(f.Placeholder) ? null : f.Placeholder;
                    o["lines"] = f.Kind == "select" ? Lines(f.Options) : null;
                    fields.Add(o);
                }
                var p = new JObj();
                p["kind"] = "settings";
                p["fields"] = fields;
                return p;
            }
            return null;
        }

        /// <summary>Everything the script writes down of the page, of the class.</summary>
        private static JObj Shown(BridgeBuilder b)
        {
            var s = new JObj();
            s["status"] = new JArr { b.Status, b.StatusWarn };
            var tiles = new JArr();
            foreach (BridgeBuilder.Tile t in b.Tiles) tiles.Add(new JArr { t.B, t.Text });
            if (b.TilesWarn != null) tiles.Add(new JArr { "!", b.TilesWarn });
            s["tiles"] = tiles;
            s["undo"] = new JArr { b.CanUndo, b.UndoTitle };
            s["redo"] = new JArr { b.CanRedo, b.RedoTitle };
            s["name"] = b.Name;
            s["truss"] = b.Truss;
            s["design"] = BridgeBuilder.JsJson(b.Design);
            s["selected"] = b.Selected;
            s["mirror"] = new JArr { b.MirrorSpanOn, b.MirrorAcrossOn };
            s["info"] = b.Info3d;
            s["cursor"] = b.Cursor3d ?? "";
            BridgeBuilder.Camera c = b.Cam;
            s["cam"] = new JArr { c.Az, c.El, c.S, c.Px, c.Py, c.Cx, c.Cy, c.Cz };
            if (b.Ring == null) s["ring"] = null;
            else
            {
                var items = new JArr();
                foreach (BridgeBuilder.RingItem i in b.Ring.Items) items.Add(new JArr { i.Label, i.X, i.Y });
                var r = new JObj();
                r["at"] = new JArr { b.Ring.X, b.Ring.Y };
                r["r"] = b.Ring.R;
                r["hub"] = b.Ring.Hub;
                r["top"] = b.Ring.HubTop;
                r["items"] = items;
                s["ring"] = r;
            }
            s["edit"] = b.Edit == null ? null : new JArr { b.Edit.Text, b.Edit.Placeholder ?? "", b.Edit.Title ?? "" };
            s["panel"] = Panel(b);
            return s;
        }

        // -----------------------------------------------------------------
        // comparing
        // -----------------------------------------------------------------

        private static bool IsNumber(object v) { return v is long || v is double || v is int; }

        /// <summary>null when the two are the same (numbers to within tol), else where they differ.</summary>
        private static string Differ(object want, object have, double tol, string at)
        {
            if (want == null || have == null) return want == null && have == null ? null : at + ": " + Show(want) + " on the page, " + Show(have) + " here";
            if (IsNumber(want) && IsNumber(have))
            {
                double a = Num(want), b = Num(have);
                if (double.IsNaN(a) && double.IsNaN(b)) return null;
                return Math.Abs(a - b) <= tol * Math.Max(1.0, Math.Abs(a)) ? null : at + ": " + Show(want) + " on the page, " + Show(have) + " here";
            }
            var wa = want as JArr; var ha = have as JArr;
            if (wa != null && ha != null)
            {
                if (wa.Count != ha.Count) return at + ": " + wa.Count + " on the page, " + ha.Count + " here - " + Show(want) + " / " + Show(have);
                for (int i = 0; i < wa.Count; i++)
                {
                    string d = Differ(wa[i], ha[i], tol, at + "[" + i + "]");
                    if (d != null) return d;
                }
                return null;
            }
            var wo = want as JObj; var ho = have as JObj;
            if (wo != null && ho != null)
            {
                if (!wo.Keys.SequenceEqual(ho.Keys)) return at + ": keys " + string.Join(",", wo.Keys) + " on the page, " + string.Join(",", ho.Keys) + " here";
                foreach (string k in wo.Keys)
                {
                    string d = Differ(wo[k], ho[k], tol, at + "." + k);
                    if (d != null) return d;
                }
                return null;
            }
            if (want is string && have is string) return (string)want == (string)have ? null : at + ": " + Show(want) + " on the page, " + Show(have) + " here";
            if (want is bool && have is bool) return (bool)want == (bool)have ? null : at + ": " + Show(want) + " on the page, " + Show(have) + " here";
            return at + ": " + Show(want) + " on the page, " + Show(have) + " here";
        }

        private static string Show(object v)
        {
            string s = BridgeBuilder.JsJson(v);
            return s.Length > 1500 ? s.Substring(0, 1500) + "..." : s;
        }

        // -----------------------------------------------------------------
        // doing a step
        // -----------------------------------------------------------------

        private static void Blur(BridgeBuilder b)
        {
            if (b.Edit != null) b.EditDone(true, b.Edit.Text);
        }

        private static string Do(BridgeBuilder b, JArr step, JArr v3)
        {
            string kind = (string)step[0];
            switch (kind)
            {
                case "click":
                case "menu":
                {
                    string where = (string)step[1];
                    int i = (int)Num(step[2]);
                    double x = Num(step[3]), y = Num(step[4]);
                    bool lost = step.Count > 5;
                    b.Press("other");
                    bool redrawn = b.Edit != null && b.EditDone(true, b.Edit.Text);
                    if (kind == "menu")
                    {
                        BridgeBuilder.Drawing d = Drawing(b, where);
                        if (i < d.Nodes.Count) b.RightClick(d.Nodes[i], x, y);
                        return null;
                    }
                    if (redrawn != lost) return "the page " + (lost ? "drew its drawings again for the value in the box, and lost the click" : "kept the click") + "; here " + (redrawn ? "they were drawn again" : "they were not");
                    if (lost) return null;
                    BridgeBuilder.Drawing dr = Drawing(b, where);
                    if (i >= dr.Nodes.Count) return "no shape " + i + " in " + where + " (" + dr.Nodes.Count + " shapes)";
                    b.Click(dr.Nodes[i], x, y);
                    return null;
                }
                case "ring":
                    if (b.Ring == null) return "no ring is open";
                    b.Press("ring");
                    b.RingPick((int)Num(step[1]));
                    return null;
                case "hub":
                    // the words under the ring are no button: a press on them takes the keyboard from the box
                    if (b.Ring == null) return "no ring is open";
                    b.Press("ring"); Blur(b);
                    b.RingClose();
                    return null;
                case "type":
                    if (b.Edit == null) return "no box is open";
                    if ((string)step[2] == "escape") { b.EditDone(false, (string)step[1]); b.Escape(); }
                    else b.EditDone(true, (string)step[1]);
                    return null;
                case "truss":
                    b.Press("other"); Blur(b);
                    b.SetTruss((string)step[1]);
                    return null;
                case "button":
                    b.Press("other"); Blur(b);
                    switch ((string)step[1])
                    {
                        // the two buttons are greyed while there is nothing to step to; the keys are not
                        case "undo": if (b.CanUndo) b.Undo(); break;
                        case "redo": if (b.CanRedo) b.Redo(); break;
                        case "settings": b.OpenSettings(Num(step[2]), Num(step[3])); break;
                        case "reset": b.Reset(); break;
                        case "mirSpan": b.MirrorSpan(); break;
                        case "mirAcross": b.MirrorAcross(); break;
                        case "fit3d": b.Fit(); break;
                        case "iso3d": b.Iso(); break;
                        case "under3d": b.Under(); break;
                        default: return "no button " + step[1];
                    }
                    return null;
                case "set":
                    if (b.Settings == null) return "the settings panel is not open";
                    b.Press("pop"); Blur(b);
                    if (step[2] is bool) b.SettingsCheck((string)step[1], (bool)step[2]);
                    else b.SettingsSet((string)step[1], (string)step[2]);
                    return null;
                case "find":
                    if (b.Family == null) return "no family panel is open";
                    b.Press("pop"); Blur(b);
                    b.FamilyFind((string)step[1]);
                    return null;
                case "pick":
                    if (b.Family == null) return "no family panel is open";
                    b.Press("pop"); Blur(b);
                    b.FamilyPick((int)Num(step[1]));
                    return null;
                case "enter":
                    if (b.Family == null) return "no family panel is open";
                    b.FamilyEnter();
                    return null;
                case "level":
                    if (b.Family == null) return "no family panel is open";
                    b.Press("pop"); Blur(b);
                    b.FamilyLevel((int)Num(step[1]));
                    return null;
                case "closepop":
                    if (b.Family == null && b.Settings == null) return "no panel is open";
                    b.Press("pop"); Blur(b);
                    b.ClosePopup();
                    return null;
                case "key":
                    switch ((string)step[1])
                    {
                        case "Escape":
                            if (b.Edit != null) b.EditDone(false, b.Edit.Text);
                            b.Escape();
                            break;
                        case "undo": b.Undo(); break;
                        default: b.Redo(); break;
                    }
                    return null;
                case "load":
                    b.Press("other"); Blur(b);
                    b.Load((string)step[1], (string)step[2]);
                    return null;
                case "name":
                    b.Name = (string)step[1];
                    return null;
                case "save":
                    return null;
                case "v3hover":
                    b.V3Move(Num(step[1]), Num(step[2]));
                    return null;
                case "v3click":
                {
                    double x = Num(step[1]), y = Num(step[2]);
                    // the page cancels a press in the 3D view: a box that is open stays open, with the keyboard
                    b.V3Down(x, y, (int)Num(step[3]), (bool)step[5]);
                    b.Press("other");
                    b.V3Up(x, y, Num(v3[0]) + x, Num(v3[1]) + y, (bool)step[4]);
                    return null;
                }
                case "v3drag":
                {
                    double ax = Num(step[1]), ay = Num(step[2]), bx = Num(step[3]), by = Num(step[4]);
                    b.V3Down(ax, ay, (int)Num(step[5]), (bool)step[6]);
                    b.Press("other");
                    b.V3Move((ax + bx) / 2, (ay + by) / 2);
                    b.V3Move(bx, by);
                    b.V3Up(bx, by, Num(v3[0]) + bx, Num(v3[1]) + by, false);
                    return null;
                }
                case "wheel":
                    b.V3Wheel(Num(step[1]), Num(step[2]), Num(step[3]));
                    return null;
            }
            return "no such step: " + kind;
        }

        // -----------------------------------------------------------------
        // the replay
        // -----------------------------------------------------------------

        [Theory]
        [InlineData("plain")]
        [InlineData("sloped")]
        [InlineData("bare")]
        [InlineData("nodata")]
        [InlineData("old")]
        [InlineData("broken")]
        public void The_builder_answers_what_the_page_answers(string name)
        {
            JObj c = Case(name);
            JArr v3 = c.GetArr("v3");
            DateTime now = DateTime.Parse(GoldenFile.Value.GetStr("now"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            var b = new BridgeBuilder(c.Get("data") as JObj, Num(v3[2]), Num(v3[3]));
            string keep = Environment.GetEnvironmentVariable("BRIDGE_GOLDEN_KEEP");
            var kept = new StringBuilder();
            var want = new JObj();                       // what the page shows now, field by field
            var wantSig = new Dictionary<string, string>();
            var failures = new List<string>();

            Action<JObj, string, JArr> check = (then, label, did) =>
            {
                // what the page shows after this step: the fields that changed, over what it showed before
                foreach (KeyValuePair<string, object> kv in then)
                {
                    switch (kv.Key)
                    {
                        case "sig":
                            foreach (KeyValuePair<string, object> g in (JObj)kv.Value) wantSig[g.Key] = (string)g.Value;
                            break;
                        case "numbers":
                        case "saved":
                            break;
                        case "design~":
                        {
                            JObj d = Json.ParseObj((string)want["design"]);
                            foreach (KeyValuePair<string, object> ch in (JObj)kv.Value) d[ch.Key] = ch.Value;
                            want["design"] = BridgeBuilder.JsJson(d);
                            break;
                        }
                        case "panel~":
                        {
                            JArr fields = ((JObj)want["panel"]).GetArr("fields");
                            foreach (object ch in (JArr)kv.Value)
                            {
                                var pair = (JArr)ch;
                                ((JObj)fields.First(f => ((JObj)f).GetStr("id") == (string)pair[0]))["value"] = pair[1];
                            }
                            break;
                        }
                        default:
                            want[kv.Key] = kv.Value;
                            break;
                    }
                }
                JObj have = Shown(b);
                var bad = new List<string>();
                foreach (string k in want.Keys)
                {
                    // The page lights its two mirror buttons when it draws, so they stand as they were while
                    // a design cannot be laid out. Here they show the design (docs/PORTING.md 13.2).
                    if (k == "mirror" && !b.LaidOut) continue;
                    // the camera is written down to six decimals, and where a ring stands as the browser
                    // gives a length back: to six digits
                    string d = Differ(want[k], have[k], k == "cam" ? 2e-6 : k == "ring" ? 5e-6 : 1e-9, k);
                    if (d != null && k == "design")
                    {
                        // the values that differ, not the two designs whole
                        JObj a = Json.ParseObj((string)want[k]), h = Json.ParseObj((string)have[k]);
                        var keys = a.Keys.Union(h.Keys).Where(x => BridgeBuilder.JsJson(a.Get(x, "(absent)")) != BridgeBuilder.JsJson(h.Get(x, "(absent)"))).ToList();
                        d = "design: " + (keys.Count == 0 ? "the same values in another order: " + string.Join(",", a.Keys) + " on the page, " + string.Join(",", h.Keys) + " here"
                            : string.Join("; ", keys.Select(x => x + " " + Show(a.Get(x, "(absent)")) + " on the page, " + Show(h.Get(x, "(absent)")) + " here")));
                    }
                    if (d != null) bad.Add(d);
                }
                if (keep != null) kept.Append("== ").Append(label).Append('\n');
                foreach (string g in Drawings)
                {
                    string canon = Canon(Drawing(b, g));
                    if (keep != null) kept.Append("-- ").Append(g).Append('\n').Append(canon.Replace("\u0001", " | ").Replace("\u0002", " ; ")).Append('\n');
                    string sig = Sig(canon);
                    if (wantSig[g] != sig) bad.Add("the " + g + " drawing: " + wantSig[g] + " on the page, " + sig + " here");
                }
                var numbers = then.Get("numbers") as JObj;
                if (numbers != null)
                {
                    foreach (KeyValuePair<string, object> g in numbers)
                    {
                        List<List<double>> mine = Numbers(Drawing(b, g.Key));
                        var theirs = (JArr)g.Value;
                        if (mine.Count != theirs.Count) { bad.Add("the " + g.Key + " drawing has " + theirs.Count + " shapes on the page, " + mine.Count + " here"); continue; }
                        for (int i = 0; i < mine.Count; i++)
                        {
                            var t = (JArr)theirs[i];
                            string was = string.Join(", ", t.Select(v => Js.Str(Num(v)))), got = string.Join(", ", mine[i].Select(v => Js.Str(Math.Round(v, 3))));
                            bool same = t.Count == mine[i].Count;
                            for (int j = 0; same && j < t.Count; j++) same = Math.Abs(Num(t[j]) - mine[i][j]) <= 0.0015;
                            if (same) continue;
                            BridgeBuilder.Node n = Drawing(b, g.Key).Nodes[i];
                            bad.Add("the " + g.Key + " drawing's shape " + i + " (" + n.Tag + " " + (n.Text ?? n.Title ?? "") + "): " + was + " on the page, " + got + " here");
                            if (bad.Count > 12) break;
                        }
                    }
                }
                var saved = then.Get("saved") as JArr;
                if (saved != null)
                {
                    (string file, string text) = b.DesignText(now);
                    if (file != (string)saved[0]) bad.Add("the design file's name: " + saved[0] + " on the page, " + file + " here");
                    if (text != (string)saved[1]) bad.Add("the design file: " + saved[1] + " on the page, " + text + " here");
                }
                if (bad.Count > 0) failures.Add(label + "\n    " + string.Join("\n    ", bad.Take(8)));
            };

            check((JObj)c["start"], "start", null);
            int at = 0;
            foreach (object o in c.GetArr("steps"))
            {
                if (failures.Count >= 6) break;
                var step = (JObj)o;
                var did = step.GetArr("do");
                at++;
                string label = "step " + at + ": " + BridgeBuilder.JsJson(did);
                string wrong = Do(b, did, v3);
                if (wrong != null) { failures.Add(label + "\n    " + wrong); break; }
                if (!step.GetBool("quick")) b.Settle();
                check((JObj)step["then"], label, did);
            }
            if (keep != null)
            {
                Directory.CreateDirectory(keep);
                File.WriteAllText(Path.Combine(keep, name + ".class.txt"), kept.ToString(), new UTF8Encoding(false));
            }
            Assert.True(failures.Count == 0, name + ": the builder does not answer what the page answers (tools/bridge/builder_golden.js)\n" + string.Join("\n", failures));
        }

        [Fact]
        public void The_recording_is_long_enough_to_mean_something()
        {
            // a script cut short, or a page that stopped at its first step, would leave every test above green
            JArr cases = GoldenFile.Value.GetArr("cases");
            Assert.Equal(new[] { "plain", "sloped", "bare", "nodata", "old", "broken" }, cases.Select(c => ((JObj)c).GetStr("name")).ToArray());
            int steps = cases.Sum(c => ((JObj)c).GetArr("steps").Count);
            Assert.True(steps >= 560, steps + " steps");
            var kinds = new HashSet<string>(cases.SelectMany(c => ((JObj)c).GetArr("steps")).Select(s => (string)((JObj)s).GetArr("do")[0]));
            foreach (string kind in new[] { "click", "menu", "ring", "hub", "type", "truss", "button", "set", "find", "pick", "enter", "level", "closepop", "key",
                                            "load", "name", "save", "v3hover", "v3click", "v3drag", "wheel" })
                Assert.Contains(kind, kinds);
            Assert.True(new FileInfo(GoldenPath).Length < 600 * 1024, "the recording has grown past 600 KB");
        }

        // -----------------------------------------------------------------
        // what the page left to the browser
        // -----------------------------------------------------------------

        [Fact]
        public void A_number_box_holds_what_a_browsers_does()
        {
            JArr table = GoldenFile.Value.GetArr("numberBox");
            Assert.True(table.Count >= 30);
            foreach (object row in table)
            {
                string typed = (string)((JArr)row)[0], held = (string)((JArr)row)[1];
                // a browser's box cannot hold a space, so it never had to say what it makes of one; here spaces around a number are dropped
                if (typed.Trim() != typed) continue;
                Assert.True(BridgeBuilder.NumberBox(typed) == held, "\"" + typed + "\": \"" + held + "\" in a browser, \"" + BridgeBuilder.NumberBox(typed) + "\" here");
            }
            Assert.Equal("7", BridgeBuilder.NumberBox(" 7 "));
            Assert.Equal("", BridgeBuilder.NumberBox(null));
            Assert.Equal("", BridgeBuilder.NumberBox("   "));
        }

        [Fact]
        public void The_defaults_are_the_design_files_defaults()
        {
            JObj mine = BridgeBuilder.Defaults();
            Assert.Equal(Bridge.DEFAULTS.Keys.OrderBy(k => k, StringComparer.Ordinal), mine.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (string k in mine.Keys)
                Assert.True(BridgeBuilder.JsJson(mine[k]) == BridgeBuilder.JsJson(Bridge.DEFAULTS[k]), k + ": " + BridgeBuilder.JsJson(mine[k]) + " in the builder, " + BridgeBuilder.JsJson(Bridge.DEFAULTS[k]) + " in a design file");
            // each builder gets its own: nothing done to one shows in the next
            ((JObj)mine["types"])["floor"] = "1";
            ((JArr)mine["top_chord_pieces"]).Add(1.0);
            Assert.Equal("{}", BridgeBuilder.JsJson(BridgeBuilder.Defaults()["types"]));
            Assert.Equal("[]", BridgeBuilder.JsJson(BridgeBuilder.Defaults()["top_chord_pieces"]));
        }

        // -----------------------------------------------------------------
        // the made-up models
        // -----------------------------------------------------------------

        private static BridgeBuilder On(string stage) { return new BridgeBuilder(BridgeBuilder.PreviewData(stage)); }

        [Fact]
        public void The_made_up_models_open()
        {
            Assert.Equal(new[] { "new", "saved", "empty", "broken" }, BridgeBuilder.PreviewStages);
            BridgeBuilder fresh = On("new");
            Assert.True(fresh.LaidOut);
            Assert.Equal("", fresh.Status);
            Assert.Equal("Bridge 1", fresh.Name);
            Assert.Equal(7, fresh.Tiles.Count);
            Assert.True(fresh.Elev.Nodes.Count > 40 && fresh.Plan.Nodes.Count > 30 && fresh.Sect.Nodes.Count > 30 && fresh.V3.Nodes.Count > 60);
            Assert.False(fresh.CanUndo);
            Assert.False(fresh.Dirty);

            BridgeBuilder saved = On("saved");
            Assert.True(saved.LaidOut);
            Assert.Equal("North footbridge", saved.Name);
            Assert.Equal("pratt", saved.Truss);
            Assert.Equal("", saved.Status);
            // every type the saved design names is one the made-up model has
            foreach (KeyValuePair<string, object> t in (JObj)saved.Design["types"])
                Assert.DoesNotContain("(type ", saved.TypeName(t.Key == "floor" ? "deck" : t.Key));

            BridgeBuilder empty = On("empty");
            Assert.True(empty.StatusWarn);
            Assert.StartsWith("The model gave no structural framing types or floor types", empty.Status);
            Assert.True(empty.LaidOut);

            BridgeBuilder broken = On("broken");
            Assert.False(broken.LaidOut);
            Assert.StartsWith("Cannot lay out: Error: the typed chord pieces (20.000 m) leave nothing", broken.Status);
            Assert.Empty(broken.Tiles);
            Assert.Empty(broken.Elev.Nodes);
            Assert.Empty(broken.V3.Nodes);

            // the data is the caller's: the builder works on its own copy
            JObj data = BridgeBuilder.PreviewData("saved");
            string before = BridgeBuilder.JsJson(data);
            var b = new BridgeBuilder(data);
            b.SetTruss("x");
            b.Reset();
            Assert.Equal(before, BridgeBuilder.JsJson(data));
        }

        [Fact]
        public void A_label_is_drawn_with_the_blanks_a_browser_shows()
        {
            // an SVG shows a run of blanks as one, and none at either end
            Assert.Equal("2400 (4 cross beams between)", BridgeBuilder.Shown("2400  (4 cross beams between)"));
            Assert.Equal("a b c", BridgeBuilder.Shown("  a \t b\n\n c  "));
            Assert.Equal("", BridgeBuilder.Shown(null));
            Assert.Equal("", BridgeBuilder.Shown("   "));
            Assert.Equal("17350", BridgeBuilder.Shown("17350"));
            // a blank that does not break is the page's way to keep one, and stays
            Assert.Equal("a\u00a0\u00a0b", BridgeBuilder.Shown("a\u00a0\u00a0b"));

            // the page does write such labels: the class keeps them as written (the recording compares them), the window draws them as shown
            BridgeBuilder b = On("new");
            List<string> doubled = new[] { b.Elev, b.Plan, b.Sect }.SelectMany(d => d.Nodes).Where(n => n.Tag == "text" && (n.Text ?? "").Contains("  "))
                                                                   .Select(n => n.Text).ToList();
            Assert.Contains("12000  (posts)", doubled);
            Assert.Contains("2400  (4 cross beams between)", doubled);
            Assert.Contains("2180  deck", doubled);
            foreach (string text in doubled) Assert.DoesNotContain("  ", BridgeBuilder.Shown(text));
        }

        private static string Print(BridgeBuilder b)
        {
            JObj s = Shown(b);
            foreach (string g in Drawings) s[g] = Sig(Canon(Drawing(b, g))) + string.Join(",", Numbers(Drawing(b, g)).Take(3).SelectMany(n => n).Select(v => Js.Str(Math.Round(v, 3))));
            return BridgeBuilder.JsJson(s);
        }

        [Fact]
        public void The_steps_of_a_picture_do_what_a_hand_would()
        {
            BridgeBuilder b = On("new");
            string[] steps =
            {
                "click:elev/panel length", "type:3000", "click:elev/Top chord", "ring:Family", "find:shs", "pick:SHS", "close",
                "click:plan/Cross beam", "ring:X bracing", "menu:elev/variable piece", "ring:Add split", "type:4000", "menu:elev/4000", "hub",
                "click:elev/variable piece#1", "escape",
                "settings", "set:sp_mode=count", "set:sp_tcut=25", "tick:sp_posts", "untick:sp_posts", "close",
                "click:elev/Deck", "ring:Revit level", "level:Level 2", "close",
                "truss:pratt", "undo", "redo", "mirror:span", "mirror:across", "look:under", "look:side", "look:iso", "orbit:60,-30", "zoom:-300",
                "hover:top_chord", "select:diagonal", "menu3d:bottom_chord", "hub", "look:fit", "defaults", "name:Footbridge 2",
            };
            foreach (string step in steps)
            {
                string what, arg;
                Assert.True(BridgeBuilder.Step(step, out what, out arg), step);
                Assert.Contains(what, BridgeBuilder.Steps);
                string before = Print(b);
                Assert.True(b.Go(step), step + ": nothing to do it with");
                b.Settle();
                Assert.True(Print(b) != before, step + ": nothing changed");
            }
            Assert.Equal("Footbridge 2", b.Name);
            // every step the window has was taken
            foreach (string verb in BridgeBuilder.Steps)
                Assert.Contains(steps, s => s == verb || s.StartsWith(verb + ":", StringComparison.Ordinal));

            // what there is nothing to do with says so, and does nothing
            BridgeBuilder c = On("new");
            string was = Print(c);
            foreach (string step in new[] { "", "bogus:1", "click", "click:elev/No such shape", "click:nowhere/Top chord", "ring:Family", "hub", "type:5", "escape",
                                            "set:sp_mode=count", "tick:sp_posts", "find:x", "pick:x", "level:Deck", "close", "truss:warren", "truss:nope",
                                            "undo", "redo", "mirror:up", "look:sideways", "orbit:1,1", "orbit:x", "zoom:0", "hover:nope", "select:nope",
                                            "settings:now", "name" })
            {
                Assert.False(c.Go(step), step);
                Assert.Equal(was, Print(c));
            }
            c.Go("settings");
            foreach (string step in new[] { "set:sp_mode=nope", "set:sp_nope=1", "set:sp_posts=1", "tick:sp_mode", "untick:sp_posts" }) Assert.False(c.Go(step), step);

            // where a ring opens is where the window says the shape is
            var here = new Here();
            BridgeBuilder d = On("new");
            Assert.True(d.Go("click:elev/Top chord", here));
            Assert.Equal(new[] { 321.0, 123.0 }, new[] { d.Ring.X, d.Ring.Y });
            Assert.True(d.Go("settings", here));
            Assert.Equal(new[] { 40.0, 30.0 }, new[] { d.Settings.X, d.Settings.Y });
            Assert.True(d.Go("menu3d:top_chord", here));
            Assert.True(d.Ring.X > 1000 && d.Ring.Y > 100, d.Ring.X + ", " + d.Ring.Y);
        }

        private sealed class Here : BridgeBuilder.IPlace
        {
            public double[] Of(BridgeBuilder.Node node) { return new[] { 321.0, 123.0 }; }
            public double[] SettingsButton() { return new[] { 40.0, 30.0 }; }
            public double[] View3D() { return new[] { 1000.0, 100.0 }; }
        }

        // -----------------------------------------------------------------
        // what the window adds to the page
        // -----------------------------------------------------------------

        [Fact]
        public void A_file_that_is_no_bridge_design_changes_nothing()
        {
            BridgeBuilder b = On("saved");
            string design = BridgeBuilder.JsJson(b.Design);
            var refused = new Dictionary<string, string>
            {
                { "{ not json", "Could not load: Error: not a JSON file (" },
                { "", "Could not load: Error: not a JSON file (" },
                { "[1, 2]", "Could not load: Error: not a bridge design" },
                { "\"pymep-bridge\"", "Could not load: Error: not a bridge design" },
                { "{\"kind\":\"pymep-fence\",\"design\":{}}", "Could not load: Error: not a bridge design" },
                { "{\"kind\":7,\"design\":{}}", "Could not load: Error: not a bridge design" },
                { "{\"kind\":\"pymep-bridge\",\"design\":{\"types\":[1,2]}}", "Could not load: Error: not a bridge design (its types are no list of families)" },
                { "{\"kind\":\"pymep-bridge\",\"design\":{\"types\":\"101\"}}", "Could not load: Error: not a bridge design (its types are no list of families)" },
            };
            foreach (KeyValuePair<string, string> r in refused)
            {
                b.Load("some.json", r.Key);
                Assert.StartsWith(r.Value, b.Status);
                Assert.Equal(design, BridgeBuilder.JsJson(b.Design));
                Assert.Equal("North footbridge", b.Name);
                Assert.False(b.CanUndo);
            }
            b.Load("some.json", null);
            Assert.StartsWith("Could not load: Error: not a JSON file (", b.Status);

            // one that is: its values over the defaults, its name in the box, one step of undo
            b.Load("bridge_Other.json", "{\"kind\":\"pymep-bridge\",\"name\":\"Other\",\"design\":{\"truss\":\"howe\",\"types\":null}}");
            b.Settle();
            Assert.Equal("Loaded bridge_Other.json.", b.Status);
            Assert.Equal("Other", b.Name);
            Assert.Equal("howe", b.Truss);
            Assert.Equal("{}", BridgeBuilder.JsJson(b.Design["types"]));
            Assert.True(b.CanUndo);
            b.Undo();
            Assert.Equal(design, BridgeBuilder.JsJson(b.Design));
        }

        [Fact]
        public void What_the_window_saves_Build_Bridge_can_read()
        {
            var now = new DateTime(2026, 3, 4, 5, 6, 7, 89, DateTimeKind.Utc);
            foreach (string stage in new[] { "new", "saved" })
            {
                BridgeBuilder b = On(stage);
                b.Go("click:elev/panel length");
                b.Go("type:2750");
                (string file, string text) = b.DesignText(now);
                Assert.Equal("bridge_" + BridgeBuilder.SafeName(b.BridgeName) + ".json", file);
                // the reader of the classic tools, which is pyMEP's
                JObj read = Bridge.ParseDesignFile(text);
                Assert.Equal(b.BridgeName, read.GetStr("name"));
                Assert.Equal(BridgeBuilder.JsJson(((JObj)b.Data["source"])["start_ids"]), BridgeBuilder.JsJson(read.GetObj("source")["start_ids"]));
                Assert.Equal(BridgeBuilder.JsJson(Bridge.NormalizeDesign(b.BuildDesign())), BridgeBuilder.JsJson(read.GetObj("design")));
                Assert.Equal(2.75, read.GetObj("design").GetDouble("panel_length_m"));
                JObj whole = Json.ParseObj(text);
                Assert.Equal("pymep-bridge", whole.GetStr("kind"));
                Assert.Equal("2026-03-04T05:06:07.089Z", whole.GetStr("saved"));
                Assert.Equal("Sample model", whole.GetStr("model"));
                Assert.Equal(new[] { "kind", "name", "design", "source", "saved", "model", "span_m" }, whole.Keys.ToArray());
                // and it comes back through Load as it went out
                BridgeBuilder again = On(stage);
                again.Load(file, text);
                Assert.Equal(BridgeBuilder.JsJson(b.Design), BridgeBuilder.JsJson(again.Design));
            }
            // what is built is a copy: the window can go on being changed while Revit works
            BridgeBuilder c = On("new");
            JObj built = c.BuildDesign();
            c.SetTruss("x");
            Assert.Equal("warren", built.GetStr("truss"));
            Assert.False(ReferenceEquals(built["types"], c.Design["types"]));
        }

        [Fact]
        public void Saving_says_so_and_leaves_nothing_unsaved()
        {
            BridgeBuilder b = On("new");
            Assert.False(b.Dirty);
            b.SetTruss("pratt");
            b.Settle();
            Assert.True(b.Dirty);
            b.Saved("bridge_Bridge_1.json", false);
            Assert.Equal("Saved bridge_Bridge_1.json (overwritten in place). Save again overwrites it; Save as... picks another file.", b.Status);
            Assert.False(b.StatusWarn);
            Assert.False(b.Dirty);
            b.Name = "Another name";
            Assert.True(b.Dirty);
            b.Saved("other.json", true);
            Assert.Equal("Saved other.json. Save again overwrites it; Save as... picks another file.", b.Status);
            Assert.False(b.Dirty);
            b.SetTruss("howe");
            b.SaveCancelled();
            Assert.Equal("Save cancelled.", b.Status);
            Assert.True(b.Dirty);
            // back at what was saved is not a change
            b.Settle();
            b.Undo();
            Assert.False(b.Dirty);
            b.MarkClean();
            b.Say("Built.", false);
            Assert.Equal("Built.", b.Status);
            b.Say("No.", true);
            Assert.True(b.StatusWarn);
            // nothing in the window still sends anybody to a ribbon button that is gone
            Assert.DoesNotContain("Build Bridge", b.Status);
        }

        [Fact]
        public void The_model_read_again_keeps_the_design()
        {
            BridgeBuilder b = On("saved");
            b.SetTruss("howe");
            b.Settle();
            string undo = b.UndoTitle;
            b.MarkClean();
            b.Refresh(null);
            Assert.Equal(17.35, b.F.Span);

            // the posts moved, a level was renamed, and the family of the bottom chords was purged
            JObj data = BridgeBuilder.PreviewData("saved");
            ((JObj)data["frame"])["span"] = 18.0;
            data["shared_elev_m"] = 5.0;
            data["framing_types"] = new JArr(((JArr)data["framing_types"]).Where(t => ((JObj)t).GetStr("id") != "104"));
            ((JObj)((JArr)data["levels"])[1])["name"] = "Deck level";
            data["design"] = new JObj { { "truss", "x" } };                     // not taken: the design in the window is the one being worked on
            data["name"] = "Another name";
            JObj designBefore = b.BuildDesign();
            int changed = 0;
            b.Changed += () => changed++;
            b.Refresh(data);
            Assert.Equal(1, changed);
            b.Refresh(data);                            // nothing new: nothing drawn again, nobody told
            b.Refresh(new JObj());                      // nor from a model that says nothing
            Assert.Equal(1, changed);
            Assert.Equal(18.0, b.F.Span);
            Assert.Equal(5.0, b.Shared);
            Assert.Equal("howe", b.Truss);
            Assert.Equal("North footbridge", b.Name);
            // the chords take the model's first framing type, as in a builder opened afresh; the end cross beams
            // are left naming theirs, as the page leaves them, and say so
            Assert.Equal("101", ((JObj)b.Design["types"]).GetStr("bottom_chord"));
            Assert.Equal("104", ((JObj)b.Design["types"]).GetStr("end_crossbeam"));
            Assert.Equal("(type 104)", b.TypeName("end_crossbeam"));
            JObj afresh = BridgeBuilder.PreviewData("saved");
            foreach (string k in new[] { "frame", "shared_elev_m", "framing_types", "levels" }) afresh[k] = data[k];
            afresh["design"] = designBefore;
            Assert.Equal(BridgeBuilder.JsJson(new BridgeBuilder(afresh).Design), BridgeBuilder.JsJson(b.Design));
            Assert.Equal("18.000 m", b.Tiles[0].B);
            Assert.True(b.LaidOut);
            // no step of undo, nothing unsaved, and undo still goes where it went
            Assert.Equal(undo, b.UndoTitle);
            Assert.False(b.Dirty);
            b.Settle();
            Assert.Equal(undo, b.UndoTitle);
            b.Undo();
            Assert.Equal("pratt", b.Truss);
            // and brings nothing back that the model no longer has
            Assert.Equal("101", ((JObj)b.Design["types"]).GetStr("bottom_chord"));
            b.Redo();
            Assert.Equal("howe", b.Truss);
            Assert.Equal("101", ((JObj)b.Design["types"]).GetStr("bottom_chord"));

            // a step that did nothing but choose a family the model then lost is no step any more
            BridgeBuilder c = On("new");
            Assert.True(c.Go("click:elev/Top chord"));
            Assert.True(c.Go("ring:Family"));
            Assert.True(c.Go("pick:PFC"));
            c.Settle();
            Assert.Equal("Undo top chord family (Ctrl+Z)", c.UndoTitle);
            c.SetTruss("x");
            c.Settle();
            c.Undo();
            Assert.True(c.CanUndo && c.CanRedo);
            JObj less = BridgeBuilder.PreviewData("new");
            less["framing_types"] = new JArr(((JArr)less["framing_types"]).Where(t => ((JObj)t).GetStr("id") != "104"));
            c.Refresh(less);
            Assert.False(c.CanUndo);
            Assert.Equal("Redo truss type (Ctrl+Y)", c.RedoTitle);
            Assert.Equal("101", ((JObj)c.Design["types"]).GetStr("top_chord"));

            // the families gone altogether: the warning comes, and goes again with them
            JObj none = BridgeBuilder.PreviewData("empty");
            b.Refresh(none);
            Assert.True(b.StatusWarn);
            Assert.StartsWith("The model gave no structural framing types or floor types", b.Status);
            b.Refresh(BridgeBuilder.PreviewData("saved"));
            Assert.Equal("", b.Status);
            Assert.False(b.StatusWarn);
        }

        [Fact]
        public void A_panel_that_is_open_follows_the_model()
        {
            // the family panel is open when a family is loaded in the model: the list has it
            BridgeBuilder b = On("new");
            Assert.True(b.Go("click:elev/Top chord"));
            Assert.True(b.Go("ring:Family"));
            BridgeBuilder.FamilyState before = b.Family;
            Assert.NotNull(before);
            Assert.DoesNotContain(before.Options, o => o.Text == "RHS : 200x100x8");
            JObj more = BridgeBuilder.PreviewData("new");
            ((JArr)more["framing_types"]).Add(new JObj { { "id", "106" }, { "name", "RHS : 200x100x8" }, { "depth_m", 0.2 } });
            b.Refresh(more);
            Assert.NotNull(b.Family);
            Assert.NotSame(before, b.Family);
            Assert.Equal("top_chord", b.Family.Role);
            Assert.Equal(before.X, b.Family.X);
            Assert.Contains(b.Family.Options, o => o.Text == "RHS : 200x100x8");
            Assert.Equal("type to search the 6 types...", b.Family.FindPlaceholder);

            // the settings panel is open when a level is added: its list has it
            Assert.True(b.Go("settings"));
            int levels = b.Settings.Fields.First(f => f.Id == "sp_level").Options.Count;
            ((JArr)more["levels"]).Add(new JObj { { "id", "504" }, { "name", "Roof" }, { "elevation_m", 21.5 } });
            b.Refresh(more);
            Assert.Null(b.Family);
            Assert.Equal(levels + 1, b.Settings.Fields.First(f => f.Id == "sp_level").Options.Count);

            // a ring that is open closes: what it offered was of the model as it was
            Assert.True(b.Go("escape"));
            Assert.True(b.Go("click:elev/Top chord"));
            Assert.NotNull(b.Ring);
            ((JObj)more["frame"])["span"] = 12.5;
            b.Refresh(more);
            Assert.Null(b.Ring);
            // and a model that says the same again leaves an open ring alone
            Assert.True(b.Go("click:elev/Top chord"));
            b.Refresh(more);
            Assert.NotNull(b.Ring);
        }

        [Fact]
        public void What_was_built_is_clean_only_if_nothing_moved_on()
        {
            BridgeBuilder b = On("new");
            b.SetTruss("pratt");
            Assert.True(b.Dirty);
            string asked = b.Stamp;                         // Build was pressed here
            b.MarkClean(asked);                             // and Revit built it
            Assert.False(b.Dirty);

            b.SetTruss("howe");
            asked = b.Stamp;
            b.Name = "Footbridge 9";                        // the name was changed while Revit was building
            b.MarkClean(asked);
            Assert.True(b.Dirty);
            b.Name = "Bridge 1";
            Assert.False(b.Dirty);
        }

        [Fact]
        public void Each_thing_done_is_told_once()
        {
            BridgeBuilder b = On("new");
            int changed = 0, truss = 0;
            b.Changed += () => changed++;
            b.TrussWanted += () => truss++;
            Assert.True(b.Go("click:elev/panel length"));
            Assert.Equal(1, changed);
            b.EditDone(true, "3000");
            Assert.Equal(2, changed);
            b.Settle();
            Assert.Equal(3, changed);
            b.Settle();                                 // nothing waiting: nothing to tell
            Assert.Equal(3, changed);
            b.Undo();
            Assert.Equal(4, changed);
            b.V3Move(-50, -50);                         // off the bridge: the line under the view changes once
            b.V3Move(-51, -50);
            Assert.Equal(5, changed);
            // "Truss type..." in a ring sends the keyboard to the list in the header
            Assert.True(b.Go("click:elev/Diagonal"));
            Assert.True(b.Go("ring:Truss type"));
            Assert.Equal(1, truss);
            Assert.Null(b.Ring);
        }

        [Fact]
        public void A_change_becomes_a_step_of_undo_after_half_a_second()
        {
            BridgeBuilder b = On("new");
            Action pending = null;
            int asked = 0, calledOff = 0, wait = 0;
            b.Later = (ms, run) =>
            {
                asked++;
                wait = ms;
                pending = run;
                return () => { calledOff++; pending = null; };
            };
            b.SetTruss("pratt");
            Assert.Equal(1, asked);
            Assert.Equal(500, wait);
            Assert.False(b.CanUndo);                     // not a step yet
            b.MirrorSpan();                             // the clock starts again
            Assert.Equal(2, asked);
            Assert.Equal(1, calledOff);
            pending();
            Assert.True(b.CanUndo);
            Assert.Equal("Undo truss type, mirror along (Ctrl+Z)", b.UndoTitle);
            // Ctrl+Z before the half second is up takes the change waiting as its own step
            b.SetTruss("howe");
            b.Undo();
            Assert.Equal("pratt", b.Truss);
            Assert.Equal("Undone: truss type.", b.Status);
            Assert.Equal("Redo truss type (Ctrl+Y)", b.RedoTitle);
            b.Undo();
            Assert.Equal("warren", b.Truss);
            Assert.False(b.CanUndo);
            b.Undo();
            Assert.Equal("Nothing to undo.", b.Status);
            b.Redo();
            b.Redo();
            Assert.Equal("howe", b.Truss);
            b.Redo();
            Assert.Equal("Nothing to redo.", b.Status);
            // a new change drops what could be redone
            b.Undo();
            b.MirrorAcross();
            b.Settle();
            Assert.False(b.CanRedo);
        }

        [Fact]
        public void A_number_box_steps_as_a_browsers_does()
        {
            // the min and step of every number box are the page's own
            string page = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "bridge", "bridge_builder.html"));
            BridgeBuilder b = On("new");
            Assert.True(b.Go("settings"));
            int boxes = 0;
            foreach (BridgeBuilder.Field f in b.Settings.Fields)
            {
                var m = System.Text.RegularExpressions.Regex.Match(page, "<input type=\"number\"( min=\"([0-9.]+)\")? step=\"([0-9.]+)\" id=\"" + f.Id + "\"");
                Assert.True(m.Success == (f.Kind == "number"), f.Id);
                if (!m.Success)
                {
                    Assert.Equal(0, f.Step);
                    continue;
                }
                boxes++;
                Assert.Equal(double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), f.Step);
                Assert.Equal(m.Groups[2].Success ? (double?)double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : null, f.Min);
            }
            Assert.Equal(11, boxes);
            Assert.Equal(boxes, System.Text.RegularExpressions.Regex.Matches(page, "<input type=\"number\"").Count);

            // every arrow key recorded from the browser, in boxes made like these
            JArr table = GoldenFile.Value.GetArr("numberStep");
            Assert.True(table.Count >= 400);
            var seen = new HashSet<string>();
            foreach (JArr row in table.Cast<JArr>())
            {
                double? min = row[0] == null ? (double?)null : Num(row[0]);
                double step = Num(row[1]), made;
                string with = (string)row[2], typed = (string)row[3], after = (string)row[5];
                bool up = (bool)row[4];
                if (!double.TryParse(with, NumberStyles.Float, CultureInfo.InvariantCulture, out made)) made = 0;
                string mine = BridgeBuilder.StepBox(typed, up, step, min, min ?? made) ?? typed;
                Assert.True(mine == after, "min " + (min == null ? "none" : Js.Str(min.Value)) + ", step " + Js.Str(step) + ", made with \"" + with + "\", holding \"" + typed
                                           + "\", " + (up ? "up" : "down") + ": \"" + after + "\" in a browser, \"" + mine + "\" here");
                seen.Add((min == null ? "-" : Js.Str(min.Value)) + "/" + Js.Str(step));
            }
            // the table has every kind of box the settings have
            foreach (BridgeBuilder.Field f in b.Settings.Fields.Where(f => f.Kind == "number"))
                Assert.Contains((f.Min == null ? "-" : Js.Str(f.Min.Value)) + "/" + Js.Str(f.Step), seen);

            // the settings' own boxes: the least and the step are the field's, the steps counted from what the box opened with
            Assert.Equal("15", b.SettingsStep("sp_tcut", "10", true));
            Assert.Equal("10", b.SettingsStep("sp_tcut", "12", false));
            Assert.Null(b.SettingsStep("sp_tcut", "0", false));
            Assert.Equal("5", b.SettingsStep("sp_tcut", "abc", true));           // no number: as an empty box
            Assert.Equal("1", b.SettingsStep("sp_bb", "", false));
            Assert.Equal("100", b.Settings.Fields.First(f => f.Id == "sp_gap").Value);
            Assert.Equal("110", b.SettingsStep("sp_gap", "103", true));
            Assert.Equal("-10", b.SettingsStep("sp_gap", "0", false));
            Assert.Equal("15", b.SettingsStep("sp_tcut", " 10 ", true));         // spaces around a number are dropped, as when it is typed
            // nothing to step: no such box, a list, a tick, no step, numbers that are none, and no panel at all
            Assert.Null(b.SettingsStep("sp_nope", "1", true));
            Assert.Null(b.SettingsStep("sp_mode", "1", true));
            Assert.Null(b.SettingsStep("sp_posts", "1", true));
            Assert.Null(BridgeBuilder.StepBox("1", true, 0, null, 0));
            Assert.Null(BridgeBuilder.StepBox("1", true, double.NaN, null, 0));
            Assert.Null(BridgeBuilder.StepBox("1", true, 1, null, double.NaN));
            Assert.Null(BridgeBuilder.StepBox("1e29", true, 1, null, 0));
            Assert.Null(BridgeBuilder.StepBox("1", true, 1e300, null, 0));
            b.ClosePopup();
            Assert.Null(b.SettingsStep("sp_tcut", "10", true));
        }

        [Fact]
        public void A_drag_taken_away_is_no_click()
        {
            BridgeBuilder b = On("new");
            double x, y;
            Assert.True(b.Middle3d("top_chord", out x, out y));
            int changed = 0;
            b.Changed += () => changed++;
            b.V3Cancel();                                   // nothing to give up
            Assert.Equal(0, changed);
            b.V3Down(x, y, 0, false);
            b.V3Cancel();
            Assert.Equal("grab", b.Cursor3d);
            Assert.Null(b.Selected);
            b.V3Up(x, y, x, y, false);                      // the pointer coming up later picks nothing out
            Assert.Null(b.Selected);
            b.V3Down(x, y, 0, false);
            b.V3Up(x, y, x, y, false);
            Assert.NotNull(b.Selected);
        }

        [Fact]
        public void Undo_keeps_two_hundred_steps()
        {
            BridgeBuilder b = On("new");
            for (int i = 0; i < 230; i++)
            {
                b.MirrorSpan();
                b.Settle();
            }
            int back = 0;
            while (b.CanUndo)
            {
                b.Undo();
                back++;
            }
            Assert.Equal(200, back);
        }
    }
}
