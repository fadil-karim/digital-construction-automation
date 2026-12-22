using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The pictures the build server takes of the PRoW Bridge window
    /// (tests/DCAutomate.UiSmoke/shots.txt). The window ignores a step it
    /// does not know, and one that names something the data does not have:
    /// right for a window, and a picture of nothing in particular for a list
    /// of shots. So the list is read here - every step is one the window has,
    /// and what it names is there.
    /// </summary>
    public class ProwShotsTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        private sealed class Shot
        {
            public string Name, Stage, Size;
            public List<string> Steps = new List<string>();
        }

        private static List<Shot> Shots()
        {
            var shots = new List<Shot>();
            string file = Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAutomate.UiSmoke", "shots.txt");
            foreach (string raw in File.ReadAllLines(file))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] parts = line.Split('|').Select(p => p.Trim()).ToArray();
                Assert.True(parts.Length == 4, "four fields, the steps may be empty: " + line);
                var shot = new Shot { Name = parts[0], Stage = parts[1], Size = parts[2] };
                shot.Steps.AddRange(parts[3].Split(';').Select(s => s.Trim()).Where(s => s.Length > 0));
                shots.Add(shot);
            }
            return shots;
        }

        private static bool OneOf(string say, params string[] among) { return among.Contains(say.ToLowerInvariant()); }

        private static bool Numbers(string text, int count)
        {
            string[] parts = text.Split(',');
            double n;
            return parts.Length == count && parts.All(p => double.TryParse(p.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n));
        }

        private static bool IsView(string id) { return Data.Value.Sheets.Any(s => s.ViewOrPart(id) != null); }

        private static bool IsSheet(string id) { return Board.Value.Info(id) != null && Data.Value.Sheets.Any(s => s.Id == id); }

        /// <summary>"412.5,118" - page millimetres, y up - as the window's own page points.</summary>
        private static double[] PagePoint(string sheet, string arg)
        {
            double[] xy = arg.Split(',').Select(p => double.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
            return ProwBoard.FromPage(Board.Value.Info(sheet), new Prow.P(xy[0], xy[1]));
        }

        [Fact]
        public void The_pictures_of_a_click_that_copies_show_words_copied_and_a_markup_that_has_none()
        {
            int seen = 0;
            foreach (Shot shot in Shots())
            {
                if (!shot.Steps.Contains("copy:on")) continue;
                seen++;
                string sheet = null, click = null;
                foreach (string step in shot.Steps)
                {
                    string what, arg;
                    Assert.True(ProwView.Step(step, out what, out arg), step);
                    if (what == "markup") sheet = arg.Substring(0, arg.IndexOf('/'));
                    else if (what == "sheet") sheet = arg;
                    else if (what == "view") sheet = Data.Value.Sheets.First(s => s.ViewOrPart(arg) != null).Id;
                    else if (what == "click") click = arg;
                }
                Assert.True(sheet != null && click != null, shot.Name + " clicks on a sheet");
                Assert.True(shot.Steps.IndexOf("copy:on") < shot.Steps.FindIndex(s => s.StartsWith("click:", StringComparison.Ordinal)), shot.Name + ": the tick, then the click");
                double[] pt = PagePoint(sheet, click);
                // however far the window is zoomed in for the picture: what the click reaches is the same
                foreach (double reach in new[] { 1.5, 12.0 })
                {
                    int line;
                    ProwBoard.Item words = ProwView.PickWords(Board.Value.Sheet(sheet), pt[0], pt[1], reach, null, out line);
                    ProwBoard.Item hit = words ?? ProwView.Pick(Board.Value.Sheet(sheet), pt[0], pt[1], reach, null);
                    Assert.True(hit != null, shot.Name);
                    ProwView.Words w = ProwView.WordsOf(Data.Value, Board.Value.Info(sheet), hit, pt, reach, line);
                    if (shot.Name == "copy")
                    {
                        Assert.Equal("S-0031/9", hit.Id);
                        Assert.StartsWith("CONSTRUCTION\r\n1. WORKING IN OR NEAR TO WATER", w.Text);
                        Assert.Equal("Copied 4 lines: CONSTRUCTION \u2026", w.Say);
                    }
                    else
                    {
                        Assert.Equal("copynone", shot.Name);
                        Assert.Null(words);
                        Assert.Null(w.Text);
                        Assert.Equal("Nothing copied: Polygon S-0031/101 has no words on the sheet.", w.Say);
                    }
                }
            }
            Assert.Equal(2, seen);
        }

        [Fact]
        public void Every_picture_has_a_name_a_stage_and_a_size_the_window_can_take()
        {
            List<Shot> shots = Shots();
            Assert.True(shots.Count >= 10, "the window is pictured in every state worth a look");
            Assert.Equal(shots.Count, shots.Select(s => s.Name).Distinct().Count());

            string xaml = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "src", "DCAutomate", "UI", "ProwBridgeWindow.xaml"));
            Match least = Regex.Match(xaml, "MinWidth=\"(\\d+)\" MinHeight=\"(\\d+)\"");
            Assert.True(least.Success, "the window says how small it may get");
            int leastW = int.Parse(least.Groups[1].Value), leastH = int.Parse(least.Groups[2].Value);

            foreach (Shot s in shots)
            {
                Assert.Matches("^[a-z0-9]+$", s.Name);                       // a file name, and a group in the job's log
                Assert.Contains(s.Stage, ProwPreview.Stages);
                Match m = Regex.Match(s.Size, "^(\\d+)x(\\d+)(@(\\d+(\\.\\d+)?))?$");
                Assert.True(m.Success, s.Name + ": " + s.Size);
                Assert.True(int.Parse(m.Groups[1].Value) >= leastW && int.Parse(m.Groups[2].Value) >= leastH, s.Name + " is smaller than the window gets");
            }
            foreach (string stage in ProwPreview.Stages) Assert.Contains(shots, s => s.Stage == stage);
        }

        [Fact]
        public void Every_step_is_one_the_window_has_and_names_something_that_is_there()
        {
            string window = File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "src", "DCAutomate", "UI", "ProwBridgeWindow.xaml.cs"));
            foreach (Shot shot in Shots())
            {
                var preview = new ProwPreview(Data.Value, shot.Stage);
                ProwStatus status = ProwStatus.Of(Data.Value, preview.Scan);
                bool changed = false;                                        // a job ran: what is offered after it is not looked up here
                string front = null;                                         // the sheet a step brought to the front
                foreach (string step in shot.Steps)
                {
                    string at = shot.Name + ": " + step, what, arg;
                    Assert.True(ProwView.Step(step, out what, out arg), at);
                    Assert.True(window.Contains("case \"" + what + "\":"), at + " - the window has no such step");
                    string low = arg.ToLowerInvariant();
                    switch (what)
                    {
                        case "sheet":
                            Assert.True(IsSheet(arg), at);
                            front = arg;
                            break;
                        case "view":
                        case "exportview":
                            Assert.True(IsView(arg), at);
                            front = Data.Value.Sheets.First(s => s.ViewOrPart(arg) != null).Id;
                            break;
                        case "markup":
                        {
                            int slash = arg.IndexOf('/');
                            Assert.True(slash > 0, at);
                            string sheet = arg.Substring(0, slash);
                            Assert.True(IsSheet(sheet), at);
                            int n;
                            Assert.True(int.TryParse(arg.Substring(slash + 1), out n), at);
                            Assert.True(Board.Value.Sheet(sheet).ItemOf(n) != null, at);
                            front = sheet;
                            break;
                        }
                        case "page": Assert.True(OneOf(low, "sheets", "export", "handover"), at); break;
                        case "zoom": Assert.True(OneOf(low, "fit", "view", "markup", "in", "out"), at); break;
                        case "filter": Assert.True(OneOf(low, "left", "all"), at); break;
                        case "look": Assert.True(OneOf(low, "state", "drawn"), at); break;
                        case "marked":
                        case "frames":
                        case "notdrawn":
                        case "copy":
                        case "hold":
                            Assert.True(OneOf(low, "on", "off"), at);
                            break;
                        case "menu":
                            Assert.True(OneOf(low, "more", "close") || IsSheet(arg) || IsView(arg), at);
                            break;
                        case "action":
                        {
                            int slash = arg.LastIndexOf('/');
                            Assert.True(slash > 0, at);
                            string row = arg.Substring(0, slash), id = arg.Substring(slash + 1).Trim().ToLowerInvariant();
                            if (row.ToLowerInvariant() == "all") Assert.Equal("build", id);
                            else
                            {
                                Assert.True(IsSheet(row) || IsView(row), at);
                                if (!changed)
                                {
                                    ProwSheetStatus ss = status.Sheet(row);
                                    IEnumerable<ProwAction> offered = ss != null ? ss.Actions.Concat(ss.Own.Actions) : status.Row(row).Actions;
                                    Assert.True(offered.Any(a => a.Id == id), at + " - not offered at stage '" + shot.Stage + "'");
                                }
                            }
                            changed = true;
                            break;
                        }
                        case "click":
                            Assert.True(Numbers(arg, 2), at);
                            if (!changed)
                            {
                                // no action is asking for points: a click on the sheet itself, and a markup is there to be hit
                                Assert.True(front != null, at + " - no step before it says which sheet");
                                double[] pt = PagePoint(front, arg);
                                Assert.True(ProwView.Pick(Board.Value.Sheet(front), pt[0], pt[1], 1.5, null) != null, at + " - no markup is there");
                            }
                            break;
                        case "go": Assert.True(OneOf(low, "ahead", "cancel"), at); break;
                        case "tick": Assert.True(OneOf(low, "on", "off", "rules"), at); break;
                        case "kind":
                            Assert.Matches("^(sketch|snapshots|titles)=(on|off)$", low);
                            changed = true;
                            break;
                        case "scope": Assert.True(OneOf(low, "sheet", "view", "area", "all"), at); break;
                        case "area": Assert.True(Numbers(arg, 4), at); break;
                        case "base": Assert.True(low == "corner" || Numbers(arg, 2), at); break;
                        case "scale": Assert.True(Numbers(arg, 1), at); break;
                        case "layer":
                        {
                            int eq = arg.LastIndexOf('=');
                            Assert.True(eq > 0 && OneOf(arg.Substring(eq + 1), "on", "off"), at);
                            Assert.True(arg.StartsWith("MK-", StringComparison.Ordinal), at);
                            break;
                        }
                        case "report": Assert.True(OneOf(low, "open", "close"), at); break;
                        case "scroll": Assert.True(OneOf(low, "end", "top") || Numbers(arg, 1), at); break;
                        case "stage": Assert.Contains(low, ProwPreview.Stages); break;
                        default:
                            Assert.Fail(at + " - a step this test does not know how to check");
                            break;
                    }
                }
            }
        }
    }
}
