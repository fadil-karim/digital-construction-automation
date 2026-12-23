using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;
using V3 = DCAutomate.Lib.ProwFit.V3;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The plans of the markups against the Revit model. AK sketched some of
    /// them to no scale and wrote some of their dimensions by eye;
    /// tools/prow/to_model.py puts them on the lines of the model as
    /// tools/prow/read_model.py read it from the IFC that came with the
    /// markups (tools/prow/model.json), and on AK's own figures where the
    /// model has nothing (tools/prow/plans.json). Held here: what the model
    /// says, the plans standing on it, the three views that are built at
    /// another scale than they are sketched at, and the plans lying on the
    /// model's own grids the right way round.
    /// </summary>
    public class ProwModelTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        /// <summary>What read_model.py read from the IFC: millimetres, x from grid BA along B1 towards BB, y from B1 towards B2.</summary>
        private static readonly Lazy<JObj> Model = new Lazy<JObj>(() => Tool("model.json"));

        /// <summary>Where each plan stands on the page and which lines it is held to.</summary>
        private static readonly Lazy<JObj> Plans = new Lazy<JObj>(() => Tool("plans.json"));

        private static JObj Tool(string name)
        {
            return Json.ParseObj(File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "tools", "prow", name), Encoding.UTF8));
        }

        /// <summary>The six plans of an abutment: both abutments on S-0031/S-0032, on the joint sheet and on the pile layout.</summary>
        private static readonly string[] AbutmentPlans =
            { "S-0031-V1", "S-0032-V1", "S-0033-V1", "S-0033-V3", "S-0040-V1W", "S-0040-V1N" };

        private static Prow.SheetDef Sheet(string id) { return Data.Value.Sheet(id); }
        private static Prow.ViewDef View(string id) { return Sheet(id.Substring(0, 6)).ViewOrPart(id); }
        private static double Ft(double mm) { return mm / Prow.MmPerFoot; }
        private static V3 Pt(double xMm, double yMm) { return new V3(Ft(xMm), Ft(yMm), 0); }
        private static double Mm(double feet) { return feet * Prow.MmPerFoot; }

        private static JObj Part(string what, int nth)
        {
            return Model.Value.GetArr("parts").Cast<JObj>().Where(p => p.GetStr("what") == what).ElementAt(nth);
        }

        private static double[] Span(JObj part, string axis)
        {
            JArr a = part.GetArr(axis);
            return new[] { Prow.D(a[0]), Prow.D(a[1]) };
        }

        private static double Grid(string name) { return Prow.D(Model.Value.GetObj("grids").Get(name)); }

        /// <summary>A plan as plans.json has it: the page point of its abutment's grid on B1, and the page directions into the span and towards B2.</summary>
        private sealed class Plan
        {
            public string Id, At;
            public P Origin, U, V;
            public double Scale;

            /// <summary>The page point of a place given from the abutment's grid into the span and from B1 towards B2 (mm).</summary>
            public P Page(double across, double along)
            {
                return new P(Origin.X + (across * U.X + along * V.X) / Scale, Origin.Y + (across * U.Y + along * V.Y) / Scale);
            }
        }

        private static Plan PlanOf(string id)
        {
            JObj o = Plans.Value.GetObj("plans").GetObj(id);
            Func<string, P> p = k => new P(Prow.D(o.GetArr(k)[0]), Prow.D(o.GetArr(k)[1]));
            return new Plan { Id = id, At = o.GetStr("at"), Origin = p("origin"), U = p("u"), V = p("v"), Scale = o.GetDouble("scale") };
        }

        /// <summary>Every corner of every line drawn in a view or in a part of one.</summary>
        private static List<P> Corners(string viewId)
        {
            Prow.SheetDef s = Sheet(viewId.Substring(0, 6));
            return s.Elements.Where(e => !e.Excluded && (e.ViewId == viewId || e.PartId == viewId))
                    .SelectMany(e => e.Lines).SelectMany(l => l.Points).ToList();
        }

        private static double Nearest(List<P> among, P to)
        {
            return among.Min(q => Math.Sqrt((q.X - to.X) * (q.X - to.X) + (q.Y - to.Y) * (q.Y - to.Y)));
        }

        /// <summary>The model's four grids as a view of it would have them.</summary>
        private static List<ProwFit.GridLine> ModelGrids()
        {
            double ba = Grid("BA"), bb = Grid("BB"), b1 = Grid("B1"), b2 = Grid("B2");
            return new List<ProwFit.GridLine>
            {
                new ProwFit.GridLine("BA", Pt(ba, -3000), Pt(ba, 7000)),
                new ProwFit.GridLine("BB", Pt(bb, -3000), Pt(bb, 7000)),
                new ProwFit.GridLine("B1", Pt(-5000, b1), Pt(bb + 5000, b1)),
                new ProwFit.GridLine("B2", Pt(-5000, b2), Pt(bb + 5000, b2)),
            };
        }

        // ------------------------------------------------------------ the model

        [Fact]
        public void The_model_is_the_one_that_came_with_the_markups()
        {
            JObj from = Model.Value.GetObj("from");
            // which file, when Revit wrote it and at which save - and nothing of who did
            Assert.Equal(new[] { "by", "file", "saves", "written" }, from.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.EndsWith(".ifc", from.GetStr("file"));
            Assert.StartsWith("2026-12-21T11:28:36", from.GetStr("written"));
            Assert.Equal(230, from.GetInt("saves"));
            Assert.StartsWith("Autodesk Revit", from.GetStr("by"));

            // the grids: BA and BB 27.5 m apart, the truss lines 3.5 m apart with B2 the one further along y
            Assert.Equal(0.0, Grid("BA"), 6);
            Assert.Equal(27499.9, Grid("BB"), 6);
            Assert.Equal(0.0, Grid("B1"), 6);
            Assert.Equal(3500.0, Grid("B2"), 6);

            // the abutments: 1,000 by 5,400, 650 behind the grid and 350 in front of it, 950 beyond each truss line
            JObj west = Part("abutment", 0), east = Part("abutment", 1);
            Assert.Equal(new[] { -650.0, 350.0 }, Span(west, "x"));
            Assert.Equal(new[] { -950.0, 4450.0 }, Span(west, "y"));
            Assert.Equal(new[] { -950.0, 4450.0 }, Span(east, "y"));
            // the east one stands 3.5 mm nearer the span than that: 353.5 in front of BB, 646.5 behind it
            Assert.Equal(353.5, Grid("BB") - Span(east, "x")[0], 6);
            Assert.Equal(646.5, Span(east, "x")[1] - Grid("BB"), 6);

            // what the model has and what it has not
            List<string> whats = Model.Value.GetArr("parts").Cast<JObj>().Select(p => p.GetStr("what")).ToList();
            Assert.Equal(26, whats.Count);
            Assert.Equal(3, whats.Count(w => w == "gabion wall"));                  // none south of the east abutment
            Assert.Equal(4, whats.Count(w => w == "pile"));
            Assert.DoesNotContain(whats, w => w.Contains("bearing") || w.Contains("plinth") || w.Contains("joint"));
            double[] deck = Span(Part("deck plate", 0), "y");
            Assert.Equal(3280.0, deck[1] - deck[0], 6);                              // AK's plans have a 3,300 deck
            Assert.All(new[] { Part("end beam", 0), Part("end beam", 1) }, b => Assert.EndsWith("UB254x146x43", b.GetStr("type")));
        }

        [Fact]
        public void What_the_model_has_otherwise_is_on_the_hand_over_page_with_its_figures()
        {
            ProwBoard.HandoverBlock checks = Assert.Single(Board.Value.Handover, b => b.Type == "checks");
            Func<string, string> words = name => string.Concat(Assert.Single(checks.Checks, c => c.Name == name).Runs.Select(r => r.S));
            Func<double, string> mm = v => Math.Round(v).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);

            // which export of the model the plans were held to
            string put = words("Plans put on the model's lines");
            Assert.Contains("21 December 2026", put);
            Assert.Contains("save " + Model.Value.GetObj("from").GetInt("saves"), put);

            // what was left as AK drew it, each with what the model has there
            string left = words("Left as AK drew it, where the model has something else");
            double[] deck = Span(Part("deck plate", 0), "y");
            Assert.Contains("the deck 3,300 wide (" + mm(deck[1] - deck[0]) + " in the model)", left);
            Assert.Contains("RHS 200x100x16 where the model has UB254x146x43", left);
            // from the underside of the pile cap to the top of the wall, at each abutment
            double west = Span(Part("wall", 0), "z")[1] - Span(Part("pile cap", 0), "z")[0];
            double east = Span(Part("wall", 3), "z")[1] - Span(Part("pile cap", 1), "z")[0];
            Assert.Contains("1,556", left);
            Assert.Contains("the model has " + mm(west) + " at the west abutment and " + mm(east) + " at the east", left);
            Assert.Contains("the model has no gabion wall", left);
            Assert.Contains("stands 3.5 mm nearer the span", left);
        }

        // ------------------------------------------------------------ the plans on the model's lines

        [Fact]
        public void Every_plan_of_an_abutment_has_it_where_the_model_has_it()
        {
            JObj west = Part("abutment", 0), east = Part("abutment", 1);
            foreach (string id in AbutmentPlans)
            {
                Plan plan = PlanOf(id);
                Prow.ViewDef view = View(id);
                Assert.Equal(view.DrawScale, plan.Scale, 9);
                List<P> drawn = Corners(id);
                // the west abutment as the model has it; the east one as the mirror of it about the middle of the span,
                // which is where AK's 350 and 650 put it
                foreach (double across in Span(west, "x"))
                    foreach (double along in Span(west, "y"))
                    {
                        P at = plan.Page(across, along);
                        Assert.True(view.Rect.Contains(at), id);
                        Assert.True(Nearest(drawn, at) <= 0.001, id + ": no corner at " + across + ", " + along + " (" + Nearest(drawn, at) + " mm on paper)");
                    }
                if (plan.At != "east") continue;
                // against the model's own east abutment the plan is those 3.5 mm out, and no more
                foreach (double x in Span(east, "x"))
                    foreach (double along in Span(east, "y"))
                        Assert.InRange(Nearest(drawn, plan.Page(Grid("BB") - x, along)) * plan.Scale, 3.4, 3.6);
            }
            Assert.Equal(new[] { "west", "east", "west", "east", "west", "east" }, AbutmentPlans.Select(id => PlanOf(id).At));
        }

        [Fact]
        public void The_piles_stand_where_the_model_has_them()
        {
            // four piles, 600 across: 150 behind the abutment's grid, 450 beyond each truss line
            for (int i = 0; i < 4; i++)
            {
                JObj pile = Part("pile", i);
                bool atEast = i >= 2;
                double x = Prow.D(pile.GetArr("centre")[0]), y = Prow.D(pile.GetArr("centre")[1]);
                Assert.Equal(600, pile.GetInt("diameter"));
                Assert.Equal(-150.0, atEast ? Grid("BB") - x - 3.5 : x, 1);
                Assert.Contains(y, new[] { -450.0, 3950.0 });
                // on the pile layout each is drawn with its sides on those lines
                Plan plan = PlanOf(atEast ? "S-0040-V1N" : "S-0040-V1W");
                Prow.SheetDef s40 = Sheet("S-0040");
                P centre = plan.Page(-150, y);
                double r = 300 / plan.Scale;
                List<Prow.Ellipse> rings = s40.Elements.Where(e => !e.Excluded && e.PartId == plan.Id).SelectMany(e => e.Ellipses).ToList();
                Assert.Contains(rings, c => Math.Abs(c.Centre.X - centre.X) <= 0.002 && Math.Abs(c.Centre.Y - centre.Y) <= 0.002
                                            && Math.Abs(c.Rx - r) <= 0.002 && Math.Abs(c.Ry - r) <= 0.002);
            }
        }

        [Fact]
        public void The_figures_on_the_plans_are_what_the_plans_measure()
        {
            // a figure AK wrote by eye was put right and an end drawn by eye was put on its line: each reads what it
            // measures, to a hundredth of a millimetre where both its ends are on lines the plans are held to
            int figures = 0;
            var loose = new List<string>();
            var read = new Dictionary<string, List<double>>();
            foreach (string id in AbutmentPlans.Concat(new[] { "S-0011-V4" }))
            {
                Prow.ViewDef view = View(id);
                Prow.SheetDef s = Sheet(id.Substring(0, 6));
                read[id] = new List<double>();
                foreach (Prow.Element e in s.Elements.Where(x => !x.Excluded && x.Category == "dim" && (x.ViewId == id || x.PartId == id)))
                {
                    ProwPlan.DimOp d = ProwPlan.DimensionOf(e);
                    double? n = ProwPlan.DimNumber(d.Text);
                    if (n == null) continue;
                    figures++;
                    read[id].Add(n.Value);
                    double off = Math.Abs(n.Value - d.PaperLength * view.DrawScale);
                    if (off > 0.05) loose.Add(e.Id);
                    Assert.True(off <= 0.5, e.Id + " reads " + d.Text + " and measures "
                                + (d.PaperLength * view.DrawScale).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            Assert.Equal(21 + 20 + 11 + 8 + 13 + 13 + 10, figures);
            // four run from a truss line to a point of AK's own, 700 in from it: a quarter of a millimetre short, as drawn
            Assert.Equal(new[] { "S-0031/288", "S-0031/289", "S-0032/291", "S-0032/292" }, loose);
            // the joint plans read what the plans they were copied from read, 86.6 % of it no more
            Assert.Equal(new[] { 300.0, 350, 650, 700, 950, 950, 1000, 1550, 1550, 3300, 5400 }, read["S-0033-V1"].OrderBy(x => x));
            Assert.Equal(new[] { 300.0, 350, 650, 700, 950, 950, 1000, 5400 }, read["S-0033-V3"].OrderBy(x => x));
            Assert.Subset(new HashSet<double>(read["S-0031-V1"]), new HashSet<double>(read["S-0033-V3"]));
            // the pile layout: 450 from the end of the abutment to the middle of a pile, where the sketch had 435
            Assert.Equal(2, read["S-0040-V1W"].Count(x => x == 450));
            Assert.Equal(2, read["S-0040-V1N"].Count(x => x == 450));
            Assert.DoesNotContain(435.0, read["S-0040-V1W"].Concat(read["S-0040-V1N"]));
        }

        [Fact]
        public void The_layout_plan_is_drawn_again_to_the_model_at_1_to_100()
        {
            Prow.SheetDef s30 = Sheet("S-0030");
            Prow.ViewDef plan = s30.View("S-0030-V1");
            Assert.Equal("plan", plan.Kind);
            Assert.Equal(100.0, plan.Scale);
            Assert.False(plan.Rescaled);
            Assert.Contains("drawn again to the model at 1:100", plan.Note);

            JObj spec = Plans.Value.GetObj("redrawn").GetObj("S-0030-V1");
            P origin = new P(Prow.D(spec.GetArr("origin")[0]), Prow.D(spec.GetArr("origin")[1]));
            Func<double, double, P> page = (x, y) => new P(origin.X + x / 100, origin.Y + y / 100);
            Func<string, Prow.Element> el = id => s30.Elements.Single(e => e.Id == id);

            // its grids are the model's, to the tenth of a millimetre of the model that BB is short of 27.5 m
            Assert.Equal(new[] { "BA", "BB", "B1", "B2" }, plan.Grids.Select(g => g.Name));
            Assert.All(plan.Grids, g => Assert.StartsWith("The PDF draws no grids on this plan.", g.Note));
            Func<string, Prow.GridDef> grid = n => plan.Grids.Single(g => g.Name == n);
            Assert.Equal(origin.X, grid("BA").A.X, 6);
            Assert.Equal(origin.X + 275.0, grid("BB").A.X, 6);
            Assert.Equal(origin.Y, grid("B1").A.Y, 6);
            Assert.Equal(origin.Y + 35.0, grid("B2").A.Y, 6);

            // the two abutments, each a box of the model's size where the model has it
            JObj west = Part("abutment", 0);
            Prow.Box w = Prow.Box.Around(el("S-0030/23").Points());
            P w0 = page(Span(west, "x")[0], Span(west, "y")[0]), w1 = page(Span(west, "x")[1], Span(west, "y")[1]);
            Assert.Equal(w0.X, w.X0, 3); Assert.Equal(w0.Y, w.Y0, 3); Assert.Equal(w1.X, w.X1, 3); Assert.Equal(w1.Y, w.Y1, 3);
            Prow.Box e2 = Prow.Box.Around(el("S-0030/29").Points());
            Assert.Equal(10.0, e2.Width, 3);
            Assert.Equal(54.0, e2.Height, 3);
            Assert.Equal(w.X0 + 278.0, e2.X0, 3);                                    // 27,150 + 650 from the back of the west one
            Assert.InRange((e2.X0 - origin.X) * 100 - Span(Part("abutment", 1), "x")[0], 3.5, 3.7);

            // the gabion walls: the model's three, corner for corner; the fourth, which the model has not, as AK sketched it
            string[] ids = { "S-0030/42", "S-0030/41", "S-0030/45" };
            for (int i = 0; i < 3; i++)
            {
                List<P> ring = Part("gabion wall", i).GetArr("ring").Cast<JArr>().Select(q => new P(Prow.D(q[0]), Prow.D(q[1]))).ToList();
                List<P> drawn = el(ids[i]).Points().ToList();
                Assert.NotEmpty(drawn);
                double shift = i == 2 ? 3.6 : 0;                                     // with its abutment
                foreach (P q in ring)
                    Assert.True(Nearest(drawn, page(q.X + shift, q.Y)) <= 0.06, ids[i] + " has no corner at " + q);
            }
            // nineteen markups went, and every one says so in the window
            ProwBoard.Sheet board = Board.Value.Sheet("S-0030");
            Assert.Contains("The model has no wall here", board.ItemOf(46).Moved);
            Assert.Equal(19, board.Items.Count(it => it.Moved != null));
            Assert.Equal(18, board.Items.Count(it => it.Moved != null && it.Moved.EndsWith("Drawn again to the model at 1:100.")));
        }

        [Fact]
        public void A_markup_that_went_further_than_a_lines_width_says_so_in_the_window()
        {
            // what the window shows of a markup that is not where the PDF has it: why, in a sentence
            var said = new Dictionary<string, int>();
            foreach (ProwBoard.SheetInfo info in Board.Value.Sheets)
                said[info.Id] = Board.Value.Sheet(info.Id).Items.Count(it => it.Moved != null);
            Assert.Equal(11, said["S-0011"]);
            Assert.Equal(19, said["S-0030"]);
            Assert.Equal(20, said["S-0031"]);
            Assert.Equal(22, said["S-0032"]);
            Assert.Equal(52 + 4, said["S-0033"]);        // four went to the detail drawn again, before this
            Assert.Equal(13, said["S-0040"]);
            Assert.Equal(329, said["S-0015"]);           // the panels of the sequence, as before
            Assert.Equal(0, said["S-0020"] + said["S-0021"]);
            // each of these in a sentence or two of its own (the older ones are a few words: "P9: moved onto the 1,250 grid")
            Assert.All(new[] { "S-0011", "S-0030", "S-0031", "S-0032", "S-0033", "S-0040" }.SelectMany(id => Board.Value.Sheet(id).Items)
                           .Where(it => it.Moved != null && !it.Moved.StartsWith("Moved from over the pasted picture")),
                       it => Assert.EndsWith(".", it.Moved));
            // a figure that was put right says what the PDF had
            ProwBoard.Sheet s40 = Board.Value.Sheet("S-0040"), s33 = Board.Value.Sheet("S-0033");
            Assert.StartsWith("Measured 435 mm on the PDF.", s40.ItemOf(31).Moved);
            Assert.Contains("it measures 450 mm", s40.ItemOf(31).Moved);
            Assert.StartsWith("The PDF reads 823 mm: the plan is sketched at 86.6 % of 1:20", s33.ItemOf(26).Moved);
            Assert.EndsWith("True to the model it measures 950 mm.", s33.ItemOf(26).Moved);
            // and the three figures AK typed beside the joint plates are on their dimensions now
            foreach (int i in new[] { 146, 147, 148 })
            {
                Assert.Equal("Its figure is on the dimension beside it, which measures it now", s33.ItemOf(i).Superseded);
                Assert.True(Sheet("S-0033").Elements.Single(e => e.Id == "S-0033/" + i).Excluded);
            }
        }

        // ------------------------------------------------------------ B1 and B2

        [Fact]
        public void On_every_plan_B2_is_the_truss_line_the_model_calls_B2()
        {
            // AK's plans have the two bubbles the other way round than the model and than AK's own sections
            int plans = 0, said = 0;
            foreach (Prow.SheetDef s in Data.Value.Sheets)
                foreach (Prow.ViewDef v in s.Views.SelectMany(x => x.Parts.Count > 0 ? x.Parts : new List<Prow.ViewDef> { x }))
                {
                    Prow.GridDef b1 = v.Grids.FirstOrDefault(g => g.Name == "B1"), b2 = v.Grids.FirstOrDefault(g => g.Name == "B2");
                    if (v.Kind != "plan" || b1 == null || b2 == null) continue;
                    plans++;
                    // every plan has north up the page: B2 above B1, 3,500 from it
                    Assert.True(Math.Abs(b1.A.Y - b1.B.Y) < 0.5 && Math.Abs(b2.A.Y - b2.B.Y) < 0.5, v.Id);
                    double apart = (b2.A.Y - b1.A.Y) * v.DrawScale;
                    bool held = Plans.Value.GetObj("plans").ContainsKey(v.Id) || Plans.Value.GetObj("redrawn").ContainsKey(v.Id);
                    Assert.InRange(apart, 3500 - (held ? 0.05 : 6), 3500 + (held ? 0.05 : 6));
                    if (b1.Note != null && b1.Note.Contains("the other way round than the model")) said++;
                }
            Assert.Equal(8, plans);
            Assert.Equal(6, said);                  // not where the PDF has one bubble only, nor where the grids were not drawn at all

            // the bubbles themselves read as the grids are named
            foreach (string id in new[] { "S-0031-V1", "S-0033-V1", "S-0040-V1W", "S-0011-V1" })
            {
                Prow.ViewDef v = View(id);
                Prow.SheetDef s = Sheet(id.Substring(0, 6));
                foreach (string name in new[] { "B1", "B2" })
                {
                    Prow.GridDef g = v.Grids.Single(x => x.Name == name);
                    // (on S-0033 the two letters stand one over the other, as they came out of the copy)
                    Prow.Element bubble = s.Elements.Single(e => e.Mark == "grid" && (e.ViewId == id || e.PartId == id)
                                                                 && string.Concat(e.Texts.Select(t => t.Text.Trim())) == name);
                    Assert.Equal(name, bubble.Comment);
                    Assert.InRange(Prow.Box.Around(bubble.Points()).Centre.Y - g.A.Y, -2.5, 2.5);      // at the end of its own line
                    Assert.StartsWith("The bubble on the PDF says " + (name == "B1" ? "B2" : "B1") + ".",
                                      Board.Value.Sheet(s.Id).ItemOf(int.Parse(bubble.Id.Substring(7))).Moved);
                }
            }
        }

        [Fact]
        public void The_plans_lie_on_the_models_grids_the_right_way_round()
        {
            List<ProwFit.GridLine> model = ModelGrids();
            foreach (string id in AbutmentPlans)
            {
                Prow.ViewDef view = View(id);
                Plan plan = PlanOf(id);
                ProwFit.PlanFit fit = ProwFit.ByGrids(view.Grids, model, new ProwFit.Frame(), view.DrawScale);
                Assert.True(fit.Ok, id + ": " + fit.Why);
                Assert.Equal(0.0, fit.Angle, 6);                                    // north up, as the model
                Assert.InRange(fit.ResidualMm, 0, 0.1);
                Assert.Null(fit.Remark);
                // the back corner of the abutment beyond B1 lands on the model's - at the east one, those 3.5 mm from it
                JObj abutment = Part("abutment", plan.At == "east" ? 1 : 0);
                double back = plan.At == "east" ? Span(abutment, "x")[1] : Span(abutment, "x")[0];
                P corner = fit.At(plan.Page(-650, -950));
                Assert.InRange(Math.Abs(Mm(corner.X) - back), plan.At == "east" ? 3.4 : 0, plan.At == "east" ? 3.6 : 0.05);
                Assert.Equal(-950.0, Mm(corner.Y), 1);

                // by the names on the PDF it fits as well - turned half round, the back of the abutment out in the span
                List<Prow.GridDef> asOnThePdf = view.Grids.Select(g => new Prow.GridDef
                {
                    Name = g.Name == "B1" ? "B2" : g.Name == "B2" ? "B1" : g.Name, A = g.A, B = g.B,
                }).ToList();
                ProwFit.PlanFit turned = ProwFit.ByGrids(asOnThePdf, model, new ProwFit.Frame(), view.DrawScale);
                Assert.True(turned.Ok, id + ": " + turned.Why);
                Assert.Equal(Math.PI, Math.Abs(turned.Angle), 6);
                Assert.InRange(turned.ResidualMm, 0, 0.1);
                double grid = plan.At == "east" ? Grid("BB") : Grid("BA");
                Assert.Equal(grid + (plan.At == "east" ? -650 : 650), Mm(turned.At(plan.Page(-650, 1750)).X), 1);
                Assert.Equal(grid + (plan.At == "east" ? 650 : -650), Mm(fit.At(plan.Page(-650, 1750)).X), 1);
            }

            // the layout plan lies on all four, and the detail of a plinth on its two, a quarter turn from the rest
            Prow.ViewDef layout = View("S-0030-V1");
            ProwFit.PlanFit whole = ProwFit.ByGrids(layout.Grids, model, new ProwFit.Frame(), layout.DrawScale);
            Assert.True(whole.Ok, whole.Why);
            Assert.Equal(0.0, whole.Angle, 6);
            Assert.InRange(whole.ResidualMm, 0, 0.1);
            Assert.Equal("grids BA, BB, B1 and B2", whole.By);
            Prow.ViewDef plinth = View("S-0011-V4");
            ProwFit.PlanFit quarter = ProwFit.ByGrids(plinth.Grids, model, new ProwFit.Frame(), plinth.DrawScale);
            Assert.True(quarter.Ok, quarter.Why);
            Assert.Equal(Math.PI / 2, Math.Abs(quarter.Angle), 6);
            Assert.Equal("grids BB and B2", quarter.By);
        }

        // ------------------------------------------------------------ views built at another scale than sketched

        [Fact]
        public void Three_views_are_built_at_another_scale_than_they_are_sketched_at()
        {
            List<Prow.ViewDef> all = Data.Value.Sheets.SelectMany(s => s.Views).SelectMany(v => new[] { v }.Concat(v.Parts)).ToList();
            Assert.Equal(new[] { "S-0030-V2", "S-0033-V1", "S-0033-V3" }, all.Where(v => v.Rescaled).Select(v => v.Id).OrderBy(x => x, StringComparer.Ordinal));

            // S-0033's joint plans: S-0031's and S-0032's at 86.6 %, measured in Bluebeam as if they were 1:20
            foreach (string id in new[] { "S-0033-V1", "S-0033-V3" })
            {
                Prow.ViewDef v = View(id);
                Assert.Equal(23.094, v.Scale.Value, 9);
                Assert.Equal(20.0, v.BuildScale.Value, 9);
                Assert.Equal(20, v.RevitScale);
                Assert.Equal(23.094, v.DrawScale, 9);
                Assert.Equal("1:20 (titled 1:50)", v.ScaleText);
                Assert.Equal(0.866, 20 / v.DrawScale, 4);
                Assert.Contains("It is built true at 1:20", v.Note);
                // true to the model whatever scale its Revit view stands at
                Assert.All(new[] { 10, 20, 23, 25, 50 }, scale => Assert.Equal(23.094, v.MapScale(scale), 9));
                // a millimetre of the page is 23.094 mm of the model, so AK's 950 measures 950
                P a = Prow.ToDrafting(new P(100, 300), v), b = Prow.ToDrafting(new P(101, 300), v);
                Assert.Equal(23.094, Mm(b.X - a.X), 9);
                // in a drafting view at 1:20 it stands about the middle of where it is on the PDF, 15.47 % larger
                P c = v.Rect.Centre;
                Assert.Equal(c, v.SheetAnchor);
                P mid = Prow.ToDrafting(c, v);
                Assert.Equal(c.X - v.Origin.X, Mm(mid.X) / 20, 6);
                Assert.Equal(c.Y - v.Origin.Y, Mm(mid.Y) / 20, 6);
                P corner = Prow.ToDrafting(new P(v.Rect.X1, v.Rect.Y1), v);
                Assert.Equal((v.Rect.X1 - c.X) * 1.1547, Mm(corner.X - mid.X) / 20, 6);
                Assert.Equal((v.Rect.Y1 - c.Y) * 1.1547, Mm(corner.Y - mid.Y) / 20, 6);
            }

            // S-0030's section: sketched 1:54.25 by the model's abutments, under a title that says 1:100
            Prow.ViewDef section = View("S-0030-V2");
            Assert.Equal(54.25, section.Scale.Value, 9);
            Assert.Equal(100, section.RevitScale);
            Assert.Equal("1:100", section.ScaleText);
            Assert.Equal(54.25, section.MapScale(100), 9);
            Assert.Equal(54.25, section.MapScale(50), 9);
            // built about its middle it comes to lie under the plan, abutment under abutment: BA and BB within a quarter
            // of a millimetre of the plan's on the sheet
            Func<double, double> lands = x => section.Rect.Centre.X + (x - section.Rect.Centre.X) * (section.DrawScale / section.RevitScale);
            Prow.ViewDef plan = View("S-0030-V1");
            Assert.InRange(lands(121.09) - plan.Grids.Single(g => g.Name == "BA").A.X, -0.25, 0.25);
            Assert.InRange(lands(627.83) - plan.Grids.Single(g => g.Name == "BB").A.X, -0.25, 0.25);
            // and the model's two abutments, 27.5 m apart, are that far apart in it
            Assert.InRange((627.83 - 121.09) * section.DrawScale, 27499.9 - 15, 27499.9 + 15);
        }

        [Fact]
        public void Every_other_view_is_built_as_it_is_sketched()
        {
            foreach (Prow.ViewDef v in Data.Value.Sheets.SelectMany(s => s.Views).SelectMany(v => new[] { v }.Concat(v.Parts)).Where(v => !v.Rescaled))
            {
                Assert.Null(v.BuildScale);
                Assert.Equal(v.Origin, v.DraftingOrigin);
                Assert.Equal(v.Origin, v.SheetAnchor);
                // at its own scale it is drawn at the exact scale of the sketch; at any other it keeps its place on paper
                Assert.Equal(v.DrawScale, v.MapScale(v.RevitScale), 9);
                Assert.Equal(v.RevitScale + 7.0, v.MapScale(v.RevitScale + 7), 9);
                if (v.Scale.HasValue) Assert.Equal((int)Math.Round(v.Scale.Value), v.RevitScale);
            }
            Prow.ViewDef west = View("S-0031-V1");
            Assert.Equal(20.0, west.MapScale(20), 9);
            Assert.Equal(25.0, west.MapScale(25), 9);
            Prow.ViewDef rig = View("S-0015-P7");                                      // 1:113.32, a Revit view at 1:113
            Assert.Equal(113.32, rig.MapScale(113), 9);
            Assert.Equal(100.0, rig.MapScale(100), 9);
        }
    }
}
