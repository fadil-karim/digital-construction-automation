using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;
using V3 = DCAutomate.Lib.ProwFit.V3;

namespace DCAutomate.Tests
{
    /// <summary>
    /// PRoW Bridge: AK's drawings laid on a model. The drawings are the real
    /// ones (content/prow/revit); the model is made up here - a bridge with
    /// grid BA at one abutment, BB forty metres on at the other, and B1 and
    /// B2 running from one to the other 3,500 apart with B2 the north one,
    /// as the Revit model has them (AK's plans have the two bubbles the
    /// other way round; the data carries the model's names).
    /// </summary>
    public class ProwFitTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private const double B2_MM = 3500.0;        // B2 north of B1: (475.96 - 300.96) mm at 1:20, the plans being on the model's lines
        private const double BB_MM = 40000.0;       // BB east of BA

        private static Prow.SheetDef Sheet(string id) { return Data.Value.Sheet(id); }
        private static Prow.ViewDef View(string id) { return Sheet(id.Substring(0, 6)).ViewOrPart(id); }
        private static double Ft(double mm) { return mm / Prow.MmPerFoot; }
        private static V3 Pt(double xMm, double yMm, double zMm = 0) { return new V3(Ft(xMm), Ft(yMm), Ft(zMm)); }

        private static void Near(double expectedMm, double actualFeet, double tolMm = 1.0)
        {
            Assert.InRange(actualFeet * Prow.MmPerFoot, expectedMm - tolMm, expectedMm + tolMm);
        }

        private static void Same(V3 expected, V3 actual, double tol = 1e-9)
        {
            Assert.True(expected.DistanceTo(actual) <= tol, "expected " + expected + ", got " + actual);
        }

        /// <summary>The bridge's grids, turned about the model's origin and moved.</summary>
        private static List<ProwFit.GridLine> Bridge(double turnDeg = 0, double moveXmm = 0, double moveYmm = 0)
        {
            double a = turnDeg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            Func<double, double, V3> at = (x, y) => Pt(x * c - y * s + moveXmm, x * s + y * c + moveYmm);
            return new List<ProwFit.GridLine>
            {
                new ProwFit.GridLine("BA", at(0, -3000), at(0, 7000)),
                new ProwFit.GridLine("BB", at(BB_MM, -3000), at(BB_MM, 7000)),
                new ProwFit.GridLine("B1", at(-5000, 0), at(BB_MM + 5000, 0)),
                new ProwFit.GridLine("B2", at(-5000, B2_MM), at(BB_MM + 5000, B2_MM)),
            };
        }

        private static ProwFit.Record WestPlan()
        {
            ProwFit.PlanFit fit = ProwFit.ByGrids(View("S-0031-V1").Grids, Bridge(), new ProwFit.Frame(), 20);
            Assert.True(fit.Ok, fit.Why);
            return fit.ToRecord(new ProwFit.Frame(), "S-0031-V1");
        }

        private static ProwFit.Record EastPlan()
        {
            ProwFit.PlanFit fit = ProwFit.ByGrids(View("S-0032-V1").Grids, Bridge(), new ProwFit.Frame(), 20);
            Assert.True(fit.Ok, fit.Why);
            return fit.ToRecord(new ProwFit.Frame(), "S-0032-V1");
        }

        // ------------------------------------------------------------ plans on their grids

        [Fact]
        public void The_west_abutment_plan_lies_on_the_model_by_its_three_grids()
        {
            ProwFit.PlanFit fit = ProwFit.ByGrids(View("S-0031-V1").Grids, Bridge(), new ProwFit.Frame(), 20);
            Assert.True(fit.Ok, fit.Why);
            Assert.Equal("grids B1, B2 and BA", fit.By);
            Assert.Equal(new[] { "B1", "B2", "BA" }, fit.Names);
            Assert.Equal(2, fit.Crossings);                                  // B1 and B2 run side by side
            Assert.Equal(0.0, fit.Angle, 6);
            Assert.InRange(fit.ResidualMm, 0, 0.5);
            Assert.Null(fit.Remark);
            P top = fit.At(new P(112.78, 475.96)), bottom = fit.At(new P(112.78, 300.96));
            Near(0, top.X); Near(B2_MM, top.Y);
            Near(0, bottom.X); Near(0, bottom.Y);
            // a point 100 mm right of BA on the page is 2 m east of it in the model
            Near(2000, fit.At(new P(212.78, 300.96)).X);

            ProwFit.Record rec = fit.ToRecord(new ProwFit.Frame(), "S-0031-V1");
            Assert.Equal("S-0031-V1", rec.View);
            Assert.True(rec.HeightSet);
            Assert.False(rec.Made);
            Same(new V3(1, 0, 0), rec.X);
            Same(new V3(0, 1, 0), rec.Y);
            Near(B2_MM, rec.At(new P(112.78, 475.96)).Y);
            Assert.Equal(0.0, rec.Turn(new V3(1, 0, 0), new V3(0, 1, 0)), 9);
        }

        [Fact]
        public void By_the_names_on_the_PDF_the_plan_would_lie_turned_half_round()
        {
            // AK's bubbles have B1 on the north line and B2 on the south one; the model has them the other way.
            // Lined up by those names the plan fits just as well - upside down, the back of the abutment in the span
            List<Prow.GridDef> asOnThePdf = View("S-0031-V1").Grids.Select(g => new Prow.GridDef
            {
                Name = g.Name == "B1" ? "B2" : g.Name == "B2" ? "B1" : g.Name, A = g.A, B = g.B,
            }).ToList();
            ProwFit.PlanFit fit = ProwFit.ByGrids(asOnThePdf, Bridge(), new ProwFit.Frame(), 20);
            Assert.True(fit.Ok, fit.Why);
            Assert.Equal(Math.PI, Math.Abs(fit.Angle), 6);
            Assert.InRange(fit.ResidualMm, 0, 0.5);
            Near(650, fit.At(new P(112.78 - 32.5, 388)).X);                  // 650 mm behind BA on the page: 650 mm into the span
            Near(-650, ProwFit.ByGrids(View("S-0031-V1").Grids, Bridge(), new ProwFit.Frame(), 20).At(new P(112.78 - 32.5, 388)).X);
        }

        [Theory]
        [InlineData(30.0)]
        [InlineData(-118.0)]
        [InlineData(180.0)]
        public void A_model_that_is_turned_and_moved_is_found_all_the_same(double deg)
        {
            List<ProwFit.GridLine> model = Bridge(deg, 30480, -15240);
            ProwFit.PlanFit fit = ProwFit.ByGrids(View("S-0031-V1").Grids, model, new ProwFit.Frame(), 20);
            Assert.True(fit.Ok, fit.Why);
            double want = deg * Math.PI / 180;
            Assert.Equal(0.0, Math.Sin(fit.Angle - want), 6);
            Assert.True(Math.Cos(fit.Angle - want) > 0.999);
            double c = Math.Cos(want), s = Math.Sin(want);
            P top = fit.At(new P(112.78, 475.96));
            Near(-B2_MM * s + 30480, top.X);
            Near(B2_MM * c - 15240, top.Y);

            // a text along the page's x is turned as much in a view that looks north, and not at all in one turned with the model
            ProwFit.Record rec = fit.ToRecord(new ProwFit.Frame(), "S-0031-V1");
            Assert.Equal(0.0, Math.Sin(rec.Turn(new V3(1, 0, 0), new V3(0, 1, 0)) - want), 6);
            var turned = new ProwFit.Frame(Pt(30480, -15240), new V3(c, s, 0), new V3(-s, c, 0));
            ProwFit.PlanFit inView = ProwFit.ByGrids(View("S-0031-V1").Grids, model, turned, 20);
            Assert.True(inView.Ok, inView.Why);
            Assert.Equal(0.0, inView.Angle, 6);
            Near(B2_MM, inView.At(new P(112.78, 475.96)).Y);
            ProwFit.Record same = inView.ToRecord(turned, "S-0031-V1");
            Same(rec.At(new P(60, 500)), same.At(new P(60, 500)), 1e-6);
            Assert.Equal(0.0, same.Turn(turned.R, turned.U), 6);
        }

        [Fact]
        public void The_plan_of_the_other_abutment_is_refused()
        {
            // what the east abutment's plan shows: four metres either side of BB
            var east = new Prow.Box(Ft(BB_MM - 4000), Ft(-2000), Ft(BB_MM + 4000), Ft(6000));
            ProwFit.PlanFit wrong = ProwFit.ByGrids(View("S-0031-V1").Grids, Bridge(), new ProwFit.Frame(), 20, east);
            Assert.False(wrong.Ok);
            Assert.Contains("cross outside what this view shows", wrong.Why);
            Assert.Contains("other abutment", wrong.Why);

            ProwFit.PlanFit right = ProwFit.ByGrids(View("S-0032-V1").Grids, Bridge(), new ProwFit.Frame(), 20, east);
            Assert.True(right.Ok, right.Why);
            Assert.Equal("grids B1, B2 and BB", right.By);
            Near(BB_MM, right.At(new P(594.82, 300.96)).X);

            var west = new Prow.Box(Ft(-4000), Ft(-2000), Ft(4000), Ft(6000));
            Assert.True(ProwFit.ByGrids(View("S-0031-V1").Grids, Bridge(), new ProwFit.Frame(), 20, west).Ok);
            Assert.False(ProwFit.ByGrids(View("S-0032-V1").Grids, Bridge(), new ProwFit.Frame(), 20, west).Ok);
        }

        [Fact]
        public void Grids_that_run_side_by_side_are_not_enough()
        {
            List<ProwFit.GridLine> model = Bridge();
            ProwFit.PlanFit two = ProwFit.ByGrids(View("S-0031-V1").Grids, model.Where(g => g.Name != "BA").ToList(), new ProwFit.Frame(), 20);
            Assert.False(two.Ok);
            Assert.Contains("B1 and B2", two.Why);
            Assert.Contains("side by side", two.Why);

            ProwFit.PlanFit one = ProwFit.ByGrids(View("S-0031-V1").Grids, model.Where(g => g.Name == "BA").ToList(), new ProwFit.Frame(), 20);
            Assert.False(one.Ok);
            Assert.Contains("Only grid BA", one.Why);

            ProwFit.PlanFit none = ProwFit.ByGrids(View("S-0031-V1").Grids, new List<ProwFit.GridLine>(), new ProwFit.Frame(), 20);
            Assert.False(none.Ok);
            Assert.Contains("none of the grids AK drew here (B1, B2 and BA)", none.Why);

            ProwFit.PlanFit undrawn = ProwFit.ByGrids(View("S-0040-V1").Grids, model, new ProwFit.Frame(), 20);
            Assert.False(undrawn.Ok);                                        // its grids are on its two parts
            Assert.Equal("AK drew no grids on this view.", undrawn.Why);
        }

        [Fact]
        public void Grids_laid_out_otherwise_than_on_the_drawing_are_refused()
        {
            // a model whose B2 is twice as far from B1 as AK drew it
            List<ProwFit.GridLine> model = Bridge();
            model[3] = new ProwFit.GridLine("B2", Pt(-5000, 2 * B2_MM), Pt(BB_MM + 5000, 2 * B2_MM));
            ProwFit.PlanFit fit = ProwFit.ByGrids(View("S-0031-V1").Grids, model, new ProwFit.Frame(), 20);
            Assert.False(fit.Ok);
            Assert.Contains("do not lie in the model as they do on AK's drawing", fit.Why);

            // forty millimetres out is taken, and said
            model[3] = new ProwFit.GridLine("B2", Pt(-5000, B2_MM + 80), Pt(BB_MM + 5000, B2_MM + 80));
            ProwFit.PlanFit near = ProwFit.ByGrids(View("S-0031-V1").Grids, model, new ProwFit.Frame(), 20);
            Assert.True(near.Ok, near.Why);
            Assert.InRange(near.ResidualMm, 39, 41);
            ProwFit.Record rec = near.ToRecord(new ProwFit.Frame(), "S-0031-V1");
            Assert.Equal("The grids are 40 mm from where AK drew them", ProwFit.NoteOf(rec, 20, 20, 0));
        }

        [Fact]
        public void One_crossing_gives_the_place_and_the_grid_lines_the_turn()
        {
            // S-0011's detail plan: BB across the page, B2 up it (the bubble on the PDF says B1) - a quarter turn from the abutment plans
            Prow.ViewDef detail = View("S-0011-V4");
            Assert.Equal(new[] { "BB", "B2" }, detail.Grids.Select(g => g.Name));
            V3 crossing = Pt(BB_MM, B2_MM);

            // a view turned like the drawing: no turn left
            var turned = new ProwFit.Frame(V3.Zero, new V3(0, -1, 0), new V3(1, 0, 0));
            ProwFit.PlanFit fit = ProwFit.ByGrids(detail.Grids, Bridge(), turned, 20);
            Assert.True(fit.Ok, fit.Why);
            Assert.Equal(1, fit.Crossings);
            Assert.Equal("grids BB and B2", fit.By);
            Assert.Equal(0.0, fit.Angle, 6);
            Assert.Contains("cross once", fit.Remark);
            Assert.DoesNotContain("upside down", fit.Remark);
            Same(crossing, fit.ToRecord(turned, detail.Id).At(new P(535.87, 295.7)), 1e-6);

            // a view that looks north: a quarter turn either way would do, and it says so
            ProwFit.PlanFit either = ProwFit.ByGrids(detail.Grids, Bridge(), new ProwFit.Frame(), 20);
            Assert.True(either.Ok, either.Why);
            Assert.Equal(Math.PI / 2, either.Angle, 6);
            Assert.Contains("upside down", either.Remark);

            // what the view shows settles it: AK's view fits one way round and not the other
            double k = 20 / Prow.MmPerFoot;
            P at = new ProwFit.Frame().To2(crossing);
            var shows = new Prow.Box(at.X - 64.7 * k, at.Y - 93.13 * k, at.X + 87.3 * k, at.Y + 106.87 * k);
            ProwFit.PlanFit settled = ProwFit.ByGrids(detail.Grids, Bridge(), new ProwFit.Frame(), 20, shows, detail.Rect);
            Assert.True(settled.Ok, settled.Why);
            Assert.Equal(-Math.PI / 2, settled.Angle, 6);
            Assert.DoesNotContain("upside down", settled.Remark);
        }

        [Fact]
        public void The_two_parts_of_the_pile_layout_each_lie_on_their_own_abutment()
        {
            Prow.ViewDef west = View("S-0040-V1W"), north = View("S-0040-V1N");
            Assert.Equal("S-0040-V1", west.PartOf);
            ProwFit.PlanFit w = ProwFit.ByGrids(west.Grids, Bridge(), new ProwFit.Frame(), west.DrawScale);
            ProwFit.PlanFit n = ProwFit.ByGrids(north.Grids, Bridge(), new ProwFit.Frame(), north.DrawScale);
            Assert.True(w.Ok, w.Why);
            Assert.True(n.Ok, n.Why);
            Assert.Equal("grids B1, B2 and BA", w.By);
            Assert.Equal("grids B1, B2 and BB", n.By);
            Near(0, w.At(new P(154.72, 400)).X);
            Near(BB_MM, n.At(new P(605.51, 400)).X);
            Assert.InRange(w.ResidualMm, 0, 1);
            Assert.InRange(n.ResidualMm, 0, 1);
            // side by side on the page they are nine metres apart; the abutments are forty
            Near(9015.8, (605.51 - 154.72) * 20 / Prow.MmPerFoot);
            Near(BB_MM, n.At(new P(605.51, 400)).X - w.At(new P(154.72, 400)).X);
        }

        // ------------------------------------------------------------ clicks, and a view on its sheet

        [Fact]
        public void Two_clicks_give_the_place_and_the_turn_and_keep_the_scale()
        {
            List<ProwFit.GridLine> model = Bridge(30);
            double c = Math.Cos(Math.PI / 6), s = Math.Sin(Math.PI / 6);
            P p1 = new P(112.78, 475.96), p2 = new P(112.78, 300.96);
            V3 m1 = Pt(-B2_MM * s, B2_MM * c), m2 = Pt(0, 0);
            ProwFit.PlanFit fit = ProwFit.ByClicks(p1, p2, m1, m2, new ProwFit.Frame(), 20);
            Assert.True(fit.Ok, fit.Why);
            Assert.Equal("two clicks", fit.By);
            Assert.Equal(Math.PI / 6, fit.Angle, 6);
            Assert.Null(fit.Remark);
            ProwFit.PlanFit grids = ProwFit.ByGrids(View("S-0031-V1").Grids, model, new ProwFit.Frame(), 20);
            Assert.InRange(fit.At(new P(40, 520)).DistanceTo(grids.At(new P(40, 520))) * Prow.MmPerFoot, 0, 1);

            // 2.8% further apart: taken, with a word about it
            ProwFit.PlanFit loose = ProwFit.ByClicks(p1, p2, m1 * 1.028, m2, new ProwFit.Frame(), 20);
            Assert.True(loose.Ok, loose.Why);
            Assert.Contains("98 mm further apart in the model", loose.Remark);
            Assert.Equal("The two points clicked are 49 mm out against AK's drawing",
                         ProwFit.NoteOf(loose.ToRecord(new ProwFit.Frame(), "S-0031-V1"), 20, 20, 0));

            ProwFit.PlanFit wrong = ProwFit.ByClicks(p1, p2, m1 * 2, m2, new ProwFit.Frame(), 20);
            Assert.False(wrong.Ok);
            Assert.Equal("The two points are 7,000 mm apart in the model and 3,500 mm on AK's drawing at 1:20: they are not the same two points.", wrong.Why);
            Assert.False(ProwFit.ByClicks(p1, new P(113, 475), m1, m2, new ProwFit.Frame(), 20).Ok);
            Assert.False(ProwFit.ByClicks(p1, p2, m1, m1, new ProwFit.Frame(), 20).Ok);
        }

        [Fact]
        public void A_view_on_its_sheet_is_lined_up_through_its_viewport()
        {
            // a 1:25 plan turned a quarter on its sheet: a foot of paper is 25 feet of model
            V3 at = Pt(1200, 3400, 250);
            ProwFit.Record rec = ProwFit.ByPlaced("S-0031-V1", new P(97, 379), at, at + new V3(0, 25, 0), at + new V3(-25, 0, 0));
            Assert.Equal("its place on the sheet", rec.By);
            Assert.Equal(25.0, rec.Scale, 9);
            Same(new V3(0, 1, 0), rec.X);
            Same(new V3(-1, 0, 0), rec.Y);
            Same(at, rec.At(new P(97, 379)));
            Same(at + new V3(0, Ft(2500), 0), rec.At(new P(197, 379)), 1e-9);
            Assert.Equal("At 1:25; AK drew this at 1:20", ProwFit.NoteOf(rec, 20, 25, 0));
            Assert.Null(ProwFit.ByPlaced("S-0031-V1", new P(0, 0), at, at, at + new V3(0, 0, 1)));

            // a view built at another scale than it is sketched at is not on its sheet as the PDF shows it:
            // the page lies on the model at the scale of the sketch about the point given, whatever the viewport's
            ProwFit.Record joint = ProwFit.ByPlaced("S-0033-V1", new P(129, 399), at, at + new V3(20, 0, 0), at + new V3(0, 20, 0), 23.094);
            Assert.Equal("its place on the sheet", joint.By);
            Assert.Equal(23.094, joint.Scale, 9);
            Same(at, joint.At(new P(129, 399)));
            Same(at + new V3(Ft(2309.4), 0, 0), joint.At(new P(229, 399)), 1e-9);
            Assert.Null(ProwFit.NoteOf(joint, 20, 20, 0));

            ProwFit.Record one = ProwFit.ByClick("S-0031-V2", new P(400, 420), at, new ProwFit.Frame(at, new V3(0, -1, 0), V3.Up), 20);
            Assert.Equal("one click", one.By);
            Assert.True(one.HeightSet);
            Same(at + new V3(0, -Ft(200), Ft(400)), one.At(new P(410, 440)), 1e-9);
        }

        // ------------------------------------------------------------ the record

        [Fact]
        public void A_record_is_the_same_after_it_was_written_and_read()
        {
            ProwFit.Record r = ProwFit.ByGrids(View("S-0031-V1").Grids, Bridge(37, 1234.5, -77), new ProwFit.Frame(), 20)
                                      .ToRecord(new ProwFit.Frame(), "S-0031-V1");
            r.Made = true; r.Flipped = true; r.HeightSet = false; r.AlongSet = true; r.Cut = "A"; r.CutOn = "S-0031-V1"; r.ResidualMm = 12.5;
            ProwFit.Record back = ProwFit.Record.Parse(r.ToJson());
            Assert.NotNull(back);
            Assert.Equal(r.ToJson(), back.ToJson());
            Assert.Equal("S-0031-V1", back.View);
            Assert.Equal("grids B1, B2 and BA", back.By);
            Assert.True(back.Made && back.Flipped && back.AlongSet && !back.HeightSet);
            Assert.Equal("A", back.Cut);
            Assert.Equal(12.5, back.ResidualMm);
            Same(r.At(new P(300, 200)), back.At(new P(300, 200)), 1e-12);
            P page = back.PageOf(r.At(new P(300, 200)) + r.X.Cross(r.Y) * 5.0);      // off its plane: dropped onto it
            Assert.Equal(300.0, page.X, 6);
            Assert.Equal(200.0, page.Y, 6);

            Assert.Null(ProwFit.Record.Parse(null));
            Assert.Null(ProwFit.Record.Parse("  "));
            Assert.Null(ProwFit.Record.Parse("not json"));
            Assert.Null(ProwFit.Record.Parse("{\"view\": \"S-0031-V1\"}"));
            Assert.Null(ProwFit.Record.Parse(r.ToJson().Replace("\"scale\": 20", "\"scale\": 0")));
            Assert.Null(ProwFit.Record.Parse(new ProwFit.Record { View = "" }.ToJson()));

            ProwFit.Record plain = ProwFit.Record.Parse(new ProwFit.Record { View = "S-0020-V1", Scale = 50 }.ToJson());
            Assert.True(plain.HeightSet);
            Assert.False(plain.Made || plain.Flipped || plain.AlongSet);
            Assert.Null(plain.Cut);
        }

        // ------------------------------------------------------------ sections from AK's marks

        [Fact]
        public void Section_A_A_is_cut_where_AK_marked_it_looking_the_way_its_arrows_point()
        {
            Prow.ViewDef plan = View("S-0031-V1"), drawing = View("S-0031-V2");
            Prow.CutDef a = plan.Cuts.Single(c => c.Letter == "A");
            Assert.Equal("S-0031-V2", a.To);
            ProwFit.SectionFrame f = ProwFit.FromCut(WestPlan(), a, plan.Kind, Ft(10000));
            Assert.True(f.Ok, f.Why);
            Assert.False(f.Upright);
            Assert.Null(f.ZLo);
            Near(291.4, f.Origin.X); Near(2042.1, f.Origin.Y);               // 14.57 mm right of BA on the page, mid-cut
            Near((570.25 - 235.88) * 20, f.Width);
            Same(new V3(-1, 0, 0), f.Look);                                  // the arrows point at BA
            Same(new V3(0, 1, 0), f.Right);                                  // so B2, the north line, is on the right

            ProwFit.Record rec = ProwFit.Settle(f, drawing, Bridge());
            Assert.False(f.Flipped);                                         // and AK's drawing has B1 on the left, B2 on the right
            Assert.Null(f.Remark);
            Same(new V3(-1, 0, 0), f.Look);
            Same(new V3(0, 1, 0), f.Right);
            Assert.Equal("S-0031-V2", rec.View);
            Assert.True(rec.Made && rec.AlongSet);
            Assert.False(rec.Flipped);
            Assert.False(rec.HeightSet);
            Assert.Equal(20.0, rec.Scale);
            Same(f.Right, rec.X);
            Same(V3.Up, rec.Y);
            // the sections are as AK sketched them: their grids stand 3,504 apart, the model's 3,500
            Assert.InRange(rec.ResidualMm, 1, 3);
            V3 b1 = rec.At(new P(393.75, 400)), b2 = rec.At(new P(568.97, 400));
            Near(0, b1.Y, 3); Near(291.4, b1.X);                             // grid B1 of the drawing on grid B1 of the model, in the cut's plane
            Near(B2_MM, b2.Y, 3); Near(291.4, b2.X);
            Near(2000, rec.At(new P(393.75, 400)).Z - rec.At(new P(393.75, 300)).Z);
            Assert.Null(ProwFit.NoteOf(rec, 20, 20, 0));
        }

        [Fact]
        public void The_other_abutment_mirrors_it()
        {
            Prow.ViewDef plan = View("S-0032-V1"), drawing = View("S-0032-V2");
            Prow.CutDef a = plan.Cuts.Single(c => c.Letter == "A");
            ProwFit.SectionFrame f = ProwFit.FromCut(EastPlan(), a, plan.Kind, Ft(10000));
            Assert.True(f.Ok, f.Why);
            Near(BB_MM - 292, f.Origin.X);
            Same(new V3(1, 0, 0), f.Look);                                   // the arrows point at BB
            ProwFit.Record rec = ProwFit.Settle(f, drawing, Bridge());
            Assert.False(f.Flipped);                                         // B2 on the left, B1 on the right, as AK drew it
            Same(new V3(1, 0, 0), f.Look);
            Same(new V3(0, -1, 0), f.Right);
            Near(0, rec.At(new P(313.85, 400)).Y, 3);
            Near(B2_MM, rec.At(new P(138.62, 400)).Y, 3);
            Assert.InRange(rec.ResidualMm, 1, 3);
        }

        [Fact]
        public void A_drawing_seen_from_the_other_side_than_its_arrows_turns_the_section_round()
        {
            // the same section drawn from behind: B2 on the left, B1 on the right
            Prow.ViewDef plan = View("S-0031-V1");
            Prow.CutDef a = plan.Cuts.Single(c => c.Letter == "A");
            var drawing = new Prow.ViewDef { Id = "S-0031-V2", SheetId = "S-0031", Kind = "section", Scale = 20, Rect = new Prow.Box(200, 300, 660, 560) };
            drawing.Grids.Add(new Prow.GridDef { Name = "B2", A = new P(393.75, 517), B = new P(393.75, 358) });
            drawing.Grids.Add(new Prow.GridDef { Name = "B1", A = new P(568.97, 517), B = new P(568.97, 358) });
            ProwFit.SectionFrame f = ProwFit.FromCut(WestPlan(), a, plan.Kind, Ft(10000));
            Same(new V3(-1, 0, 0), f.Look);
            ProwFit.Record rec = ProwFit.Settle(f, drawing, Bridge());
            Assert.True(f.Flipped);                                          // what is built matches the drawing, not the arrows
            Assert.True(rec.Flipped);
            Assert.Contains("grids B2 and B1", f.Remark);
            Same(new V3(1, 0, 0), f.Look);
            Same(new V3(0, -1, 0), f.Right);
            Same(f.Right, rec.X);
            Near(B2_MM, rec.At(new P(393.75, 400)).Y, 3);
            Near(0, rec.At(new P(568.97, 400)).Y, 3);
            Assert.Equal("Seen from the other side than the arrows of AK's mark, as AK's drawing of it is", ProwFit.NoteOf(rec, 20, 20, 0));
        }

        [Fact]
        public void One_grid_on_the_drawing_says_where_along_the_cut_it_lies_and_no_more()
        {
            Prow.ViewDef plan = View("S-0031-V1"), drawing = View("S-0031-V4");
            Prow.CutDef b = plan.Cuts.Single(c => c.Letter == "B");
            Assert.Equal("S-0031-V4", b.To);
            ProwFit.SectionFrame f = ProwFit.FromCut(WestPlan(), b, plan.Kind, Ft(10000));
            Assert.True(f.Ok, f.Why);
            Same(new V3(0, 1, 0), f.Look);
            Same(new V3(1, 0, 0), f.Right);
            Near((399.25 - 300.96) * 20, f.Origin.Y);
            ProwFit.Record rec = ProwFit.Settle(f, drawing, Bridge());
            Assert.False(f.Flipped);                                         // one grid cannot contradict the arrows
            Assert.True(rec.AlongSet);
            Assert.Equal(0.0, rec.ResidualMm, 9);
            Near(0, rec.At(new P(550.22, 100)).X);                           // BA of the drawing on BA of the model
            Near(2000, rec.At(new P(650.22, 100)).X);
        }

        [Fact]
        public void A_drawing_without_grids_is_put_mid_cut_until_somebody_clicks()
        {
            Prow.ViewDef plan = View("S-0011-V4"), drawing = View("S-0011-V5");
            var turned = new ProwFit.Frame(V3.Zero, new V3(0, -1, 0), new V3(1, 0, 0));
            ProwFit.Record host = ProwFit.ByGrids(plan.Grids, Bridge(), turned, 20).ToRecord(turned, plan.Id);
            Prow.CutDef a = plan.Cuts.Single();
            Assert.Equal("S-0011-V5", a.To);
            ProwFit.SectionFrame f = ProwFit.FromCut(host, a, plan.Kind, Ft(10000));
            Assert.True(f.Ok, f.Why);
            Same(host.Y, f.Look, 1e-9);                                      // up the page, wherever that is in the model
            ProwFit.Record rec = ProwFit.Settle(f, drawing, Bridge());
            Assert.False(rec.AlongSet);
            Assert.False(f.Flipped);
            Assert.Equal(drawing.Rect.Centre.X, rec.P0.X);
            Assert.Equal(drawing.Rect.Y0, rec.P0.Y);
            Same(f.Origin, rec.M0, 1e-9);

            // the click for the height then moves it both ways, but never off its plane
            V3 picked = rec.At(new P(500, 100)) + f.Right * 3.0 + V3.Up * 2.0 + f.Look * 7.0;
            ProwFit.Record set = ProwFit.WithHeight(rec, new P(500, 100), picked);
            Assert.True(set.HeightSet);
            Same(rec.At(new P(500, 100)) + f.Right * 3.0 + V3.Up * 2.0, set.At(new P(500, 100)), 1e-9);
            Assert.False(rec.HeightSet);                                     // the record it came from is left alone
        }

        [Fact]
        public void The_click_for_the_height_leaves_a_section_where_its_grids_put_it()
        {
            Prow.ViewDef plan = View("S-0031-V1");
            ProwFit.SectionFrame f = ProwFit.FromCut(WestPlan(), plan.Cuts.Single(c => c.Letter == "A"), plan.Kind, Ft(10000));
            ProwFit.Record rec = ProwFit.Settle(f, View("S-0031-V2"), Bridge());
            var page = new P(450, 480);
            ProwFit.Record set = ProwFit.WithHeight(rec, page, rec.At(page) + f.Right * 0.8 + V3.Up * 11.5);
            Assert.True(set.HeightSet);
            Same(rec.At(page) + V3.Up * 11.5, set.At(page), 1e-9);
            Near(0, set.At(new P(393.75, 400)).Y, 3);                        // still on its grids
            Near(2000, set.At(new P(450, 580)).Z - set.At(page).Z);
        }

        [Fact]
        public void Only_an_upright_mark_on_a_section_is_a_section()
        {
            // a section that looks west: the page's x runs north, its y up
            var host = new ProwFit.Record { View = "S-0031-V2", P0 = new P(400, 300), M0 = Pt(1000, 0, 0), X = new V3(0, 1, 0), Y = V3.Up, Scale = 20 };
            var upright = new Prow.CutDef { Letter = "D", A = new P(450, 500), B = new P(450, 350), Look = new P(1, 0) };
            ProwFit.SectionFrame f = ProwFit.FromCut(host, upright, "section", 10.0);
            Assert.True(f.Ok, f.Why);
            Assert.True(f.Upright);
            Same(new V3(0, 1, 0), f.Look);                                   // the way its arrows point on the section
            Same(new V3(1, 0, 0), f.Right);                                  // east: towards whoever looks at the section it was marked on
            Assert.Equal(10.0, f.Width);
            Near(1000, f.ZLo.Value); Near(4000, f.ZHi.Value);
            Near(1000, f.Origin.X); Near(1000, f.Origin.Y); Near(1000, f.Origin.Z);

            var flat = new Prow.CutDef { Letter = "E", A = new P(400, 400), B = new P(500, 400), Look = new P(0, 1) };
            ProwFit.SectionFrame no = ProwFit.FromCut(host, flat, "elevation", 10.0);
            Assert.False(no.Ok);
            Assert.Contains("only an upright cut", no.Why);

            var upward = new Prow.CutDef { Letter = "F", A = new P(450, 500), B = new P(450, 350), Look = new P(0, 1) };
            Assert.Contains("sideways", ProwFit.FromCut(host, upward, "section", 10.0).Why);

            // on a plan: arrows that point along the line say nothing, and a point is no line
            ProwFit.Record plan = WestPlan();
            var along = new Prow.CutDef { Letter = "G", A = new P(100, 400), B = new P(160, 400), Look = new P(1, 0) };
            Assert.Contains("which side", ProwFit.FromCut(plan, along, "plan", 10.0).Why);
            var point = new Prow.CutDef { Letter = "H", A = new P(100, 400), B = new P(100, 400), Look = new P(1, 0) };
            Assert.Contains("same point", ProwFit.FromCut(plan, point, "plan", 10.0).Why);
            // arrows a little off square still say the side
            var skew = new Prow.CutDef { Letter = "J", A = new P(100, 400), B = new P(160, 400), Look = new P(0.6, -0.8) };
            Same(new V3(0, -1, 0), ProwFit.FromCut(plan, skew, "plan", 10.0).Look);
        }

        [Fact]
        public void The_box_of_a_section_is_what_Revit_builds_it_from()
        {
            Prow.ViewDef plan = View("S-0031-V1"), drawing = View("S-0031-V2");
            ProwFit.SectionFrame f = ProwFit.FromCut(WestPlan(), plan.Cuts.Single(c => c.Letter == "A"), plan.Kind, Ft(10000));
            ProwFit.BoxSpec bare = ProwFit.BoxOf(f, -30, 45, Ft(1000));
            Same(f.Origin, bare.Origin);
            Same(bare.BasisZ, bare.BasisX.Cross(bare.BasisY));               // right-handed, as Revit wants it
            Same(f.Look, bare.BasisZ);                                       // Revit looks along BasisZ ...
            Same(-f.Right, bare.BasisX);                                     // ... and takes the other way from BasisX for its right
            Assert.Equal(-f.Width / 2, bare.Min.X, 9);
            Assert.Equal(f.Width / 2, bare.Max.X, 9);
            Assert.Equal(-30 - f.Origin.Z, bare.Min.Y, 9);
            Assert.Equal(45 - f.Origin.Z, bare.Max.Y, 9);
            Assert.Equal(0.0, bare.Min.Z);                                   // it cuts at its plane
            Near(1000, bare.Max.Z);                                          // and sees a metre behind it

            // once AK's drawing is laid along the cut the box is as wide as that too
            ProwFit.Record rec = ProwFit.Settle(f, drawing, Bridge());
            ProwFit.BoxSpec box = ProwFit.BoxOf(f, -30, 45, Ft(1000), rec, drawing.Rect);
            Same(-f.Right, box.BasisX);                                      // turned round with the frame
            Same(box.BasisZ, box.BasisX.Cross(box.BasisY));
            double left = (rec.At(new P(drawing.Rect.X0, 0)) - f.Origin).Dot(f.Right), right = (rec.At(new P(drawing.Rect.X1, 0)) - f.Origin).Dot(f.Right);
            Assert.True(left < -f.Width / 2);                                // AK's view runs past the end of the cut on the left
            Assert.Equal(-left, box.Max.X, 9);                               // the section's left end is the box's far one along BasisX
            Assert.Equal(-Math.Max(right, f.Width / 2), box.Min.X, 9);
            // every corner of the box is the same model point whichever way round it is written
            ProwFit.BoxSpec way = ProwFit.BoxOf(f, -30, 45, Ft(1000), rec, drawing.Rect, other: true);
            Same(f.Right, way.BasisX);
            Same(-f.Look, way.BasisZ);
            Same(way.BasisZ, way.BasisX.Cross(way.BasisY));
            Func<ProwFit.BoxSpec, V3, V3> at = (s, q) => s.Origin + s.BasisX * q.X + s.BasisY * q.Y + s.BasisZ * q.Z;
            Same(at(box, box.Min), at(way, new V3(way.Max.X, way.Min.Y, way.Max.Z)), 1e-9);
            Same(at(box, box.Max), at(way, new V3(way.Min.X, way.Max.Y, way.Min.Z)), 1e-9);

            Assert.Equal(1, ProwFit.Facing(f, -f.Look, f.Right));
            Assert.Equal(-1, ProwFit.Facing(f, f.Look, -f.Right));
            Assert.Equal(0, ProwFit.Facing(f, V3.Up, f.Right));
            Assert.Equal(0, ProwFit.Facing(f, -f.Look, -f.Right));
        }

        [Fact]
        public void AK_s_view_rectangle_becomes_the_crop_of_the_section()
        {
            Prow.ViewDef plan = View("S-0031-V1"), drawing = View("S-0031-V2");
            ProwFit.SectionFrame f = ProwFit.FromCut(WestPlan(), plan.Cuts.Single(c => c.Letter == "A"), plan.Kind, Ft(10000));
            ProwFit.Record rec = ProwFit.WithHeight(ProwFit.Settle(f, drawing, Bridge()), new P(400, 300), Pt(291.4, 3000, 1000));
            Prow.Box crop = ProwFit.CropOf(rec, drawing.Rect, f.Origin, f.Right, f.Up);
            Near(drawing.Rect.Width * 20, crop.Width);
            Near(drawing.Rect.Height * 20, crop.Height);
            Near(1000, f.Origin.Z + crop.Y0);                                // the foot of AK's view is the point clicked, at y 300
            P b1 = new P((rec.At(new P(393.75, 300)) - f.Origin).Dot(f.Right), 0);
            Assert.InRange(b1.X, crop.X0, crop.X1);
        }

        [Fact]
        public void What_does_not_agree_with_the_drawing_is_said_beside_the_view()
        {
            ProwFit.Record rec = WestPlan();
            Assert.Null(ProwFit.NoteOf(rec, 20, 20, 0));
            Assert.Null(ProwFit.NoteOf(rec, 20, 20, 0.3));
            Assert.Null(ProwFit.NoteOf(rec, 20, 20, 360));
            Assert.Equal("At 1:25; AK drew this at 1:20", ProwFit.NoteOf(rec, 20, 25, 0));
            Assert.Equal("Turned 37° against AK's drawing", ProwFit.NoteOf(rec, 20, 20, -37.2));
            Assert.Equal("Turned 180° against AK's drawing", ProwFit.NoteOf(rec, 20, 20, 180));
            Assert.Equal("At 1:50; AK drew this at 1:20. Turned 90° against AK's drawing", ProwFit.NoteOf(rec, 20, 50, 90));
            Assert.Equal("Turned 1° against AK's drawing", ProwFit.NoteOf(null, 20, 20, 0.7));
        }

        // ------------------------------------------------------------ hatches

        [Fact]
        public void Every_hatch_comes_out_in_Revit_s_terms()
        {
            Prow.Styles styles = Data.Value.Styles;
            Assert.Equal(25, styles.FillPatterns.Count);
            foreach (Prow.FillPattern p in styles.FillPatterns)
            {
                List<ProwFit.PatternGrid> grids = ProwFit.RevitGrids(p);
                Assert.Equal(p.Grids.Count, grids.Count);
                Assert.NotEmpty(grids);
                foreach (ProwFit.PatternGrid g in grids)
                {
                    Assert.True(g.Offset > 0, p.Name);
                    Assert.True(g.Offset < 0.05, p.Name);                    // feet of paper: none wider than 15 mm
                    Assert.Equal(0, g.Segments.Length % 2);
                    Assert.All(g.Segments, s => Assert.True(s > 0 && s < 0.25, p.Name));   // the longest is a stipple's gap of 69 mm
                }
            }
            List<ProwFit.PatternGrid> cross = ProwFit.RevitGrids(styles.FillPatternOf("MK-CROSS"));
            Assert.Equal(2, cross.Count);
            Assert.Equal(Math.PI / 4, cross[0].Angle, 9);
            Assert.Equal(3 * Math.PI / 4, cross[1].Angle, 9);
            Assert.Equal(4.4901 / 304.8, cross[0].Offset, 12);
            Assert.Empty(cross[0].Segments);
            ProwFit.PatternGrid herring = ProwFit.RevitGrids(styles.FillPatternOf("MK-HERRINGBONE"))[1];
            Assert.Equal(-1.27 / 304.8, herring.U, 12);
            Assert.Equal(1.27 / 304.8, herring.V, 12);
            Assert.Equal(3.5921 / 304.8, herring.Shift, 12);
            Assert.Equal(new[] { 5.3882 / 304.8, 1.7961 / 304.8 }, herring.Segments);

            // a family of lines no distance apart is none; dashes that do not end on a gap are written twice
            var odd = new Prow.FillPattern { Id = "X", Name = "X" };
            odd.Grids.Add(new Prow.FillGrid { AngleDeg = 90, OffsetMm = 0 });
            odd.Grids.Add(new Prow.FillGrid { AngleDeg = 90, OffsetMm = 3.048, SegmentsMm = new[] { 3.048, 0.6096, 1.524 } });
            ProwFit.PatternGrid only = Assert.Single(ProwFit.RevitGrids(odd));
            Assert.Equal(Math.PI / 2, only.Angle, 12);
            Assert.Equal(new[] { 0.01, 0.002, 0.005, 0.01, 0.002, 0.005 }, only.Segments.Select(s => Math.Round(s, 9)));
            Assert.Empty(ProwFit.RevitGrids(null));
        }

        [Fact]
        public void Every_region_type_of_the_markups_has_its_Revit_type()
        {
            Prow.Styles styles = Data.Value.Styles;
            Assert.Equal(35, styles.RegionTypes.Count);
            Assert.All(styles.RegionTypes.Values, t => Assert.NotNull(ProwFit.SpecOf(t, styles)));
            List<ProwFit.RegionSpec> specs = ProwFit.Specs(styles);
            Assert.Equal(34, specs.Count);
            Assert.Equal(29, specs.Count(s => s.Pattern != null));
            Assert.Equal(specs.Count, specs.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(25, specs.Where(s => s.Pattern != null).Select(s => s.Pattern).Distinct().Count());   // every hatch is used
            Assert.All(specs.Where(s => s.Pattern != null), s => Assert.Equal(new[] { 0, 0, 0 }, s.Colour));  // black, whatever AK marked up in

            // a hatch AK used both ways has both types
            ProwFit.RegionSpec open = ProwFit.SpecOf(styles.RegionTypes["MK-REGION-CROSS"], styles),
                               opaque = ProwFit.SpecOf(styles.RegionTypes["MK-REGION-CROSS-2"], styles);
            Assert.Equal("PRoW Fill Crosshatch", open.Name);
            Assert.False(open.Opaque);
            Assert.Equal("PRoW Fill Crosshatch - Opaque", opaque.Name);
            Assert.True(opaque.Opaque);
            Assert.Equal("PRoW Fill Crosshatch", opaque.PatternName);
            Assert.Null(opaque.Background);                                  // white
            Assert.Equal(4, specs.Count(s => s.Name.EndsWith(" - Opaque") && specs.Any(o => o.Name + " - Opaque" == s.Name)));

            // the two colours of deck plates are one black type
            Assert.Equal("PRoW Deck Plates", ProwFit.SpecOf(styles.RegionTypes["MK-REGION-INSUL"], styles).Name);
            Assert.Equal("PRoW Deck Plates", ProwFit.SpecOf(styles.RegionTypes["MK-REGION-INSUL-2"], styles).Name);

            // the grey behind the diagonal hatch
            ProwFit.RegionSpec grey = ProwFit.SpecOf(styles.RegionTypes["MK-REGION-DIAGONAL-2"], styles);
            Assert.Equal("PRoW Diagonal - Opaque", grey.Name);
            Assert.Equal(new[] { 200, 200, 200 }, grey.Background);

            Assert.Equal(new[] { "PRoW Solid 80FFFF", "PRoW Solid Black", "PRoW Solid Grey 150", "PRoW Solid Grey 200", "PRoW Solid Grey 230" },
                         specs.Where(s => s.Pattern == null).Select(s => s.Name));
            ProwFit.RegionSpec water = specs.Single(s => s.Name == "PRoW Solid 80FFFF");
            Assert.Equal(new[] { 128, 255, 255 }, water.Colour);
            Assert.False(water.Opaque);

            Assert.Null(ProwFit.SpecOf(null, styles));
            Assert.Null(ProwFit.SpecOf(new Prow.RegionType { Id = "X", FillPattern = "MK-NONE" }, styles));
            Assert.Null(ProwFit.SpecOf(new Prow.RegionType { Id = "X" }, styles));
            Assert.Null(ProwFit.Rgb("red"));
            Assert.Equal(new[] { 0, 128, 192 }, ProwFit.Rgb("#0080c0"));
        }

        [Fact]
        public void Names_are_strung_together_as_one_says_them()
        {
            Assert.Equal("", ProwFit.Words(new string[0]));
            Assert.Equal("B1", ProwFit.Words(new[] { "B1" }));
            Assert.Equal("B1 and B2", ProwFit.Words(new[] { "B1", "B2" }));
            Assert.Equal("B1, B2 and BA", ProwFit.Words(new[] { "B1", "B2", "BA" }));
        }
    }
}
