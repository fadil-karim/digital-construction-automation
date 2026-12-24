using System;
using System.Collections.Generic;
using System.Linq;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// View > Place on Sheet and View > Duplicate and Place, the part that
    /// needs no Revit (Lib/ViewPlace): where a new viewport finds room on a
    /// sheet, what the duplicates are called, the plan of them as sheets are
    /// ticked, and what the two tools say. The panel is DCAutomate's own, so
    /// these tests are its reference - there is no pyMEP script to compare
    /// with.
    /// </summary>
    public class ViewPlaceTests
    {
        // an A1 sheet in millimetres, origin at its bottom left corner
        private static readonly ViewPlace.Box A1 = new ViewPlace.Box(0, 0, 841, 594);

        private static ViewPlace.Spot Find(IList<ViewPlace.Box> taken, double w, double h,
                                           ViewPlace.Box? beside = null, double[] prefer = null, string name = null)
        {
            return ViewPlace.FindSpot(A1, taken, w, h, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM, beside, prefer, name);
        }

        private static ViewPlace.Box At(ViewPlace.Spot s, double w, double h) { return ViewPlace.Box.About(s.Cx, s.Cy, w, h); }

        // ------------------------------------------------------------------ boxes

        [Fact]
        public void A_box_knows_its_size_its_middle_and_what_it_holds()
        {
            var b = new ViewPlace.Box(30, 40, 10, 20);                      // corners in any order
            Assert.Equal(new[] { 10.0, 20.0, 30.0, 40.0 }, new[] { b.X0, b.Y0, b.X1, b.Y1 });
            Assert.Equal(20, b.W);
            Assert.Equal(20, b.H);
            Assert.Equal(20, b.Cx);
            Assert.Equal(30, b.Cy);

            ViewPlace.Box about = ViewPlace.Box.About(100, 50, 40, 20);
            Assert.Equal(new[] { 80.0, 40.0, 120.0, 60.0 }, new[] { about.X0, about.Y0, about.X1, about.Y1 });
            ViewPlace.Box from = ViewPlace.Box.From(80, 60, 40, 20);       // its top left corner
            Assert.Equal(new[] { 80.0, 40.0, 120.0, 60.0 }, new[] { from.X0, from.Y0, from.X1, from.Y1 });
            ViewPlace.Box around = ViewPlace.Box.Around(new ViewPlace.Box(0, 0, 10, 10), new ViewPlace.Box(30, -5, 40, 5));
            Assert.Equal(new[] { 0.0, -5.0, 40.0, 10.0 }, new[] { around.X0, around.Y0, around.X1, around.Y1 });

            ViewPlace.Box inner = A1.In(20);
            Assert.Equal(new[] { 20.0, 20.0, 821.0, 574.0 }, new[] { inner.X0, inner.Y0, inner.X1, inner.Y1 });
            Assert.Equal(30, new ViewPlace.Box(0, 0, 30, 30).In(20).W);    // too small to draw in: left as it is

            Assert.True(A1.Holds(inner));
            Assert.True(inner.Holds(inner));                                // its own edge is inside
            Assert.False(inner.Holds(A1));
            Assert.False(inner.Holds(new ViewPlace.Box(800, 100, 822, 200)));
        }

        [Fact]
        public void Two_boxes_are_near_when_they_overlap_or_stand_closer_than_the_gap()
        {
            var a = new ViewPlace.Box(100, 100, 200, 200);
            Assert.True(a.Near(new ViewPlace.Box(150, 150, 250, 250), 10));           // overlapping
            Assert.True(a.Near(new ViewPlace.Box(205, 100, 300, 200), 10));           // 5 away
            Assert.False(a.Near(new ViewPlace.Box(210, 100, 300, 200), 10));          // the gap exactly: clear
            Assert.False(a.Near(new ViewPlace.Box(100, 210, 200, 300), 10));
            Assert.True(a.Near(new ViewPlace.Box(100, 209, 200, 300), 10));
            Assert.False(a.Near(new ViewPlace.Box(211, 211, 300, 300), 10));          // off its corner
            Assert.False(a.Near(new ViewPlace.Box(200, 100, 300, 200), 0));           // no gap asked: touching is clear
            Assert.True(a.Near(new ViewPlace.Box(199.5, 100, 300, 200), 0));          // and lying over it is not
        }

        // ------------------------------------------------------------------ room on a sheet

        [Fact]
        public void An_empty_sheet_takes_the_view_at_its_top_left_inside_the_margin()
        {
            ViewPlace.Spot s = Find(new List<ViewPlace.Box>(), 200, 100);
            Assert.True(s.Free);
            Assert.Equal("in the first clear place from the top left", s.How);
            ViewPlace.Box b = At(s, 200, 100);
            Assert.Equal(20, b.X0, 9);
            Assert.Equal(574, b.Y1, 9);
        }

        [Fact]
        public void The_next_view_goes_beside_what_is_there_then_into_the_row_below()
        {
            var taken = new List<ViewPlace.Box> { ViewPlace.Box.From(20, 574, 300, 200) };
            ViewPlace.Spot s = Find(taken, 300, 200);
            ViewPlace.Box b = At(s, 300, 200);
            Assert.True(s.Free);
            Assert.Equal(330, b.X0, 9);                                     // the gap to its right
            Assert.Equal(574, b.Y1, 9);

            // the top row is full: 20..320, 330..630, and 640 + 300 would pass the margin at 821
            taken.Add(b);
            s = Find(taken, 300, 200);
            b = At(s, 300, 200);
            Assert.True(s.Free);
            Assert.Equal(20, b.X0, 9);
            Assert.Equal(364, b.Y1, 9);                                     // 574 - 200 - the gap
            Assert.DoesNotContain(taken, t => t.Near(b, ViewPlace.GAP_MM));
            Assert.True(A1.In(ViewPlace.MARGIN_MM).Holds(b));
        }

        [Fact]
        public void Beside_the_view_being_worked_in_comes_first_right_below_left_above()
        {
            ViewPlace.Box plan = ViewPlace.Box.About(420, 300, 200, 150);   // 320..520, 225..375
            var taken = new List<ViewPlace.Box> { plan };

            ViewPlace.Spot s = Find(taken, 150, 100, plan);
            ViewPlace.Box b = At(s, 150, 100);
            Assert.Equal("to the right of the view you are in", s.How);
            Assert.Equal(530, b.X0, 9);
            Assert.Equal(375, b.Y1, 9);                                     // tops in line

            taken.Add(b);                                                   // the right is taken now
            s = Find(taken, 150, 100, plan, null, "PLAN ON DECK");
            b = At(s, 150, 100);
            Assert.Equal("below PLAN ON DECK", s.How);
            Assert.Equal(320, b.X0, 9);
            Assert.Equal(215, b.Y1, 9);

            taken.Add(b);
            s = Find(taken, 150, 100, plan);
            b = At(s, 150, 100);
            Assert.Equal("to the left of the view you are in", s.How);
            Assert.Equal(310, b.X1, 9);
            Assert.Equal(375, b.Y1, 9);

            taken.Add(b);
            s = Find(taken, 150, 100, plan);
            b = At(s, 150, 100);
            Assert.Equal("above the view you are in", s.How);
            Assert.Equal(320, b.X0, 9);
            Assert.Equal(385, b.Y0, 9);

            taken.Add(b);                                                   // all four sides taken: the nearest clear place
            s = Find(taken, 150, 100, plan);
            b = At(s, 150, 100);
            Assert.True(s.Free);
            Assert.Equal("in the clear place nearest to the view you are in", s.How);
            Assert.DoesNotContain(taken, t => t.Near(b, ViewPlace.GAP_MM));
            Assert.True(A1.In(ViewPlace.MARGIN_MM).Holds(b));
        }

        [Fact]
        public void A_side_that_would_leave_the_sheet_is_passed_over()
        {
            // a plan hard against the right margin: to its right is off the sheet, so below it
            ViewPlace.Box plan = ViewPlace.Box.From(621, 574, 200, 150);
            ViewPlace.Spot s = Find(new List<ViewPlace.Box> { plan }, 150, 100, plan);
            Assert.Equal("below the view you are in", s.How);
            Assert.True(A1.In(ViewPlace.MARGIN_MM).Holds(At(s, 150, 100)));
        }

        [Fact]
        public void A_duplicate_goes_where_its_original_is_on_its_own_sheet_when_that_place_is_clear()
        {
            ViewPlace.Spot s = Find(new List<ViewPlace.Box>(), 200, 100, null, new[] { 600.0, 200.0 });
            Assert.True(s.Free);
            Assert.Equal("where the original is on its own sheet", s.How);
            Assert.Equal(600, s.Cx, 9);
            Assert.Equal(200, s.Cy, 9);

            // something is there on this sheet: the first clear place instead
            var taken = new List<ViewPlace.Box> { ViewPlace.Box.About(650, 220, 100, 100) };
            s = Find(taken, 200, 100, null, new[] { 600.0, 200.0 });
            Assert.True(s.Free);
            Assert.Equal("in the first clear place from the top left", s.How);

            // and a place that would hang over the edge of this sheet is not taken either
            s = Find(new List<ViewPlace.Box>(), 200, 100, null, new[] { 800.0, 200.0 });
            Assert.Equal("in the first clear place from the top left", s.How);
        }

        [Fact]
        public void A_full_sheet_still_gets_the_view_and_says_that_it_lies_over_something()
        {
            var full = new List<ViewPlace.Box> { A1 };
            ViewPlace.Spot s = Find(full, 200, 100);
            Assert.False(s.Free);
            Assert.Equal("in the middle of the sheet, over what is there: the sheet has no clear place of its size", s.How);
            Assert.Equal(420.5, s.Cx, 9);
            Assert.Equal(297, s.Cy, 9);

            // beside the view all the same, pushed back onto the sheet
            ViewPlace.Box plan = ViewPlace.Box.From(621, 574, 200, 150);
            s = Find(full, 150, 100, plan, null, "PLAN");
            Assert.False(s.Free);
            Assert.Equal("beside PLAN, over what is there: the sheet has no clear place of its size", s.How);
            Assert.True(A1.In(ViewPlace.MARGIN_MM).Holds(At(s, 150, 100)));
        }

        [Fact]
        public void A_view_larger_than_the_sheet_inside_its_margin_is_placed_on_the_sheet_itself()
        {
            // 830 wide: the margin would leave 801
            ViewPlace.Spot s = Find(new List<ViewPlace.Box>(), 830, 100);
            Assert.True(s.Free);
            Assert.True(A1.Holds(At(s, 830, 100)));
            // larger than the sheet altogether: its middle, and no claim that the place is clear
            s = Find(new List<ViewPlace.Box>(), 900, 700);
            Assert.False(s.Free);
            Assert.Equal(420.5, s.Cx, 9);
        }

        [Fact]
        public void Placing_one_view_after_another_never_lays_one_over_the_other()
        {
            var taken = new List<ViewPlace.Box>();
            var sizes = new[] { new[] { 260.0, 180.0 }, new[] { 120.0, 90.0 }, new[] { 300.0, 150.0 }, new[] { 90.0, 200.0 },
                                new[] { 200.0, 120.0 }, new[] { 150.0, 150.0 }, new[] { 240.0, 100.0 } };
            foreach (double[] wh in sizes)
            {
                ViewPlace.Spot s = Find(taken, wh[0], wh[1]);
                ViewPlace.Box b = At(s, wh[0], wh[1]);
                Assert.True(s.Free, "there is room for " + wh[0] + " x " + wh[1]);
                Assert.DoesNotContain(taken, t => t.Near(b, ViewPlace.GAP_MM));
                Assert.True(A1.In(ViewPlace.MARGIN_MM).Holds(b));
                taken.Add(b);
            }
        }

        [Fact]
        public void What_touches_on_a_sheet_is_kept_clear_of_as_one_thing()
        {
            // a table: its frame, two rules, and the words in its cells
            var table = new List<ViewPlace.Box>
            {
                new ViewPlace.Box(600, 400, 800, 400), new ViewPlace.Box(600, 500, 800, 500),     // top and bottom: lines have no height
                new ViewPlace.Box(600, 400, 600, 500), new ViewPlace.Box(800, 400, 800, 500),
                new ViewPlace.Box(600, 450, 800, 450), new ViewPlace.Box(700, 400, 700, 500),
                new ViewPlace.Box(605, 460, 690, 490), new ViewPlace.Box(705, 410, 790, 440),
            };
            // and a note well away from it
            var note = new ViewPlace.Box(100, 100, 200, 130);
            List<ViewPlace.Box> merged = ViewPlace.Merge(table.Concat(new[] { note }).ToList(), ViewPlace.JOIN_MM);
            Assert.Equal(2, merged.Count);
            ViewPlace.Box t = merged.Single(b => b.X0 > 300);
            Assert.Equal(new[] { 600.0, 400.0, 800.0, 500.0 }, new[] { t.X0, t.Y0, t.X1, t.Y1 });
            ViewPlace.Box n = merged.Single(b => b.X0 < 300);
            Assert.Equal(new[] { 100.0, 100.0, 200.0, 130.0 }, new[] { n.X0, n.Y0, n.X1, n.Y1 });

            // the order they come in changes nothing
            List<ViewPlace.Box> back = ViewPlace.Merge(new[] { note }.Concat(Enumerable.Reverse(table)).ToList(), ViewPlace.JOIN_MM);
            Assert.Equal(2, back.Count);
            Assert.Contains(back, b => b.X0 == 600 && b.Y0 == 400 && b.X1 == 800 && b.Y1 == 500);

            // things that only come near are left apart: 5 between them, 3 joins
            var apart = new List<ViewPlace.Box> { new ViewPlace.Box(0, 0, 10, 10), new ViewPlace.Box(15, 0, 25, 10) };
            Assert.Equal(2, ViewPlace.Merge(apart, ViewPlace.JOIN_MM).Count);
            Assert.Single(ViewPlace.Merge(apart, 6));
            // a chain joins end to end
            var chain = Enumerable.Range(0, 20).Select(i => new ViewPlace.Box(i * 12, 0, i * 12 + 10, 10)).ToList();
            ViewPlace.Box one = Assert.Single(ViewPlace.Merge(chain, ViewPlace.JOIN_MM));
            Assert.Equal(238, one.X1, 9);

            Assert.Empty(ViewPlace.Merge(null, 3));
            Assert.Single(ViewPlace.Merge(new List<ViewPlace.Box> { note }, 3));
        }

        [Fact]
        public void A_sheet_strewn_with_small_things_is_still_only_so_many_to_keep_clear_of()
        {
            // 400 marks 30 apart: none touches another, and looking for room among 400 would take long
            var strewn = new List<ViewPlace.Box>();
            for (int i = 0; i < 20; i++)
                for (int j = 0; j < 20; j++)
                    strewn.Add(new ViewPlace.Box(i * 30, j * 30, i * 30 + 5, j * 30 + 5));
            Assert.Equal(400, ViewPlace.Merge(strewn, ViewPlace.JOIN_MM, 1000).Count);
            List<ViewPlace.Box> few = ViewPlace.Merge(strewn, ViewPlace.JOIN_MM);
            Assert.True(few.Count <= 120, few.Count + " left");
            // nothing was lost: every mark lies in one of them
            foreach (ViewPlace.Box mark in strewn) Assert.Contains(few, b => b.Holds(mark));

            // and room is found beside them in no time at all
            ViewPlace.Spot s = ViewPlace.FindSpot(new ViewPlace.Box(-20, -20, 1200, 800), few, 200, 100, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM);
            Assert.True(s.Free);
            Assert.DoesNotContain(strewn, m => m.Near(ViewPlace.Box.About(s.Cx, s.Cy, 200, 100), ViewPlace.GAP_MM));
        }

        // ------------------------------------------------------------------ names

        [Fact]
        public void A_name_Revit_would_refuse_is_told_before_Revit_is_asked()
        {
            Assert.Null(ViewPlace.NameProblem("SECTION A-A - S-0031"));
            Assert.Null(ViewPlace.NameProblem("Section 1 (RC) / deck, 1:50 scale".Replace(":", " to ")));
            Assert.Equal("has no name", ViewPlace.NameProblem(""));
            Assert.Equal("has no name", ViewPlace.NameProblem("   "));
            Assert.Equal("has no name", ViewPlace.NameProblem(null));
            Assert.Equal("holds a character Revit does not take in a view's name: :", ViewPlace.NameProblem("SECTION A-A: DECK"));
            Assert.Equal("holds a character Revit does not take in a view's name: ?", ViewPlace.NameProblem("WHICH?"));
            Assert.Equal("holds a character Revit does not take in a view's name: a line break or tab", ViewPlace.NameProblem("A\tB"));
            foreach (char c in ViewPlace.BAD_NAME_CHARS) Assert.NotNull(ViewPlace.NameProblem("A" + c + "B"));
            Assert.Equal(13, ViewPlace.BAD_NAME_CHARS.Length);              // \ : { } [ ] | ; < > ? ` ~
        }

        [Fact]
        public void A_duplicate_is_named_after_its_original_and_its_sheet()
        {
            var taken = new List<string> { "SECTION A-A", "Level 0" };
            Assert.Equal("SECTION A-A - S-0031", ViewPlace.ProposeName("SECTION A-A", "S-0031", taken));
            taken.Add("section a-a - s-0031");                              // Revit compares names case aside
            Assert.Equal("SECTION A-A - S-0031 (2)", ViewPlace.ProposeName("SECTION A-A", "S-0031", taken));
            taken.Add("SECTION A-A - S-0031 (2)");
            Assert.Equal("SECTION A-A - S-0031 (3)", ViewPlace.ProposeName("SECTION A-A", "S-0031", taken));
            Assert.Equal("SECTION A-A - Copy", ViewPlace.ProposeName(" SECTION A-A ", "", null));
        }

        [Fact]
        public void Types_of_one_name_are_told_apart_by_their_family()
        {
            Assert.Equal(new[] { "Building Section", "Wall Section" },
                         ViewPlace.TypeLabels(new[] { "Section", "Section" }, new[] { "Building Section", "Wall Section" }));
            Assert.Equal(new[] { "Building Section", "Section: Detail", "Detail View: Detail" },
                         ViewPlace.TypeLabels(new[] { "Section", "Section", "Detail View" }, new[] { "Building Section", "Detail", "Detail" }));
            // one family, one name, twice: counted
            Assert.Equal(new[] { "Section: Detail", "Section: Detail (2)" },
                         ViewPlace.TypeLabels(new[] { "Section", "Section" }, new[] { "Detail", "Detail" }));
            // no family known: the names as they are, counted
            Assert.Equal(new[] { "Detail", "Detail (2)" }, ViewPlace.TypeLabels(new string[0], new[] { "Detail", "Detail" }));
            Assert.Empty(ViewPlace.TypeLabels(new string[0], new string[0]));
        }

        // ------------------------------------------------------------------ the plan of duplicates

        private static ViewPlace.Plan PlanOf(string stage, out List<ViewPlace.Sheet> sheets)
        {
            List<ViewPlace.Source> sources;
            List<string> names;
            ViewPlace.Preview(stage, out sources, out sheets, out names);
            return new ViewPlace.Plan(sources, names);
        }

        private static List<ViewPlace.Sheet> Ticked(List<ViewPlace.Sheet> sheets, params string[] numbers)
        {
            return sheets.Where(s => numbers.Contains(s.Number)).ToList();
        }

        [Fact]
        public void One_duplicate_is_planned_for_every_sheet_ticked()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan plan = PlanOf("one", out sheets);
            Assert.Empty(plan.Rows(new List<ViewPlace.Sheet>()));

            List<ViewPlace.Row> rows = plan.Rows(Ticked(sheets, "S-0031", "S-0032", "S-0040"));
            Assert.Equal(3, rows.Count);
            Assert.Equal(new[] { "S-0031", "S-0032", "S-0040" }, rows.Select(r => r.On.Number).ToArray());
            // the model has a view called SECTION A-A - S-0032 already: counted on
            Assert.Equal(new[] { "SECTION A-A - S-0031", "SECTION A-A - S-0032 (2)", "SECTION A-A - S-0040" },
                         rows.Select(r => r.Name).ToArray());
            foreach (ViewPlace.Row r in rows)
            {
                Assert.Equal("SECTION A-A", r.Of.Name);
                Assert.Equal("SECTION A-A", r.Title);                       // reads on the sheet as the original does
                Assert.Equal("Building Section", r.Type);
                Assert.True(r.KeepsType);
                Assert.Equal("<As the original: Sections - General Arrangement>", r.Template);
                Assert.True(r.KeepsTemplate);
                Assert.False(r.DropsTemplate);
            }
            Assert.Empty(plan.Problems(rows));
            Assert.Equal(3, plan.Count(3));
        }

        [Fact]
        public void A_row_keeps_what_was_chosen_in_it_while_its_sheet_is_unticked_and_ticked_again()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan plan = PlanOf("one", out sheets);
            List<ViewPlace.Row> rows = plan.Rows(Ticked(sheets, "S-0031", "S-0040"));
            rows[1].Name = "SECTION A-A (PILES)";
            rows[1].Type = "Detail";
            rows[1].Template = ViewPlace.NO_TEMPLATE;
            Assert.False(rows[1].KeepsType);
            Assert.False(rows[1].KeepsTemplate);
            Assert.True(rows[1].DropsTemplate);

            Assert.Single(plan.Rows(Ticked(sheets, "S-0031")));             // unticked
            List<ViewPlace.Row> again = plan.Rows(Ticked(sheets, "S-0031", "S-0033", "S-0040"));
            Assert.Equal(3, again.Count);
            Assert.Same(rows[0], again[0]);
            Assert.Same(rows[1], again[2]);
            Assert.Equal("SECTION A-A (PILES)", again[2].Name);
            Assert.Equal("Detail", again[2].Type);
            Assert.Equal("SECTION A-A - S-0033", again[1].Name);
        }

        [Fact]
        public void Two_views_come_to_one_duplicate_of_each_on_every_sheet()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan plan = PlanOf("two", out sheets);
            List<ViewPlace.Row> rows = plan.Rows(Ticked(sheets, "S-0031", "S-0041"));
            Assert.Equal(4, rows.Count);
            Assert.Equal(new[] { "S-0031", "S-0031", "S-0041", "S-0041" }, rows.Select(r => r.On.Number).ToArray());
            Assert.Equal(new[] { "SECTION A-A", "SECTION B-B", "SECTION A-A", "SECTION B-B" }, rows.Select(r => r.Of.Name).ToArray());
            Assert.Equal(4, rows.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            // the second view has a title of its own and no template
            Assert.Equal("CROSS SECTION AT MIDSPAN", rows[1].Title);
            Assert.Equal("Wall Section", rows[1].Type);
            Assert.Equal("<As the original: none>", rows[1].Template);
            Assert.Equal(4, plan.Count(2));
            Assert.Empty(plan.Problems(rows));
        }

        [Fact]
        public void The_template_choices_start_with_as_the_original_and_none()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan plan = PlanOf("two", out sheets);
            Assert.Equal(new[]
                         {
                             "<As the original: Sections - General Arrangement>", "<None>",
                             "Sections - General Arrangement", "Sections - Reinforcement", "Sections - Setting Out",
                         },
                         plan.Sources[0].TemplateChoices.ToArray());
            Assert.Equal("<As the original: none>", plan.Sources[1].TemplateChoices[0]);
            // by name, whatever order Revit lists them in
            var s = new ViewPlace.Source { Templates = new List<string> { "b", "C", "a" } };
            Assert.Equal(new[] { "<As the original: none>", "<None>", "a", "b", "C" }, s.TemplateChoices.ToArray());
        }

        [Fact]
        public void The_dialog_says_how_many_duplicates_the_ticks_come_to()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan one = PlanOf("one", out sheets);
            Assert.Equal("No sheet is ticked yet: tick the sheets to place on, and one duplicate is made for each.", one.CountLine(0));
            Assert.Equal("1 sheet ticked: 1 duplicate of SECTION A-A will be made.", one.CountLine(1));
            Assert.Equal("3 sheets ticked: 3 duplicates of SECTION A-A will be made, one on each.", one.CountLine(3));

            ViewPlace.Plan two = PlanOf("two", out sheets);
            Assert.Equal("No sheet is ticked yet: tick the sheets to place on, and one duplicate is made for each.", two.CountLine(0));
            Assert.Equal("2 views on 1 sheet: 2 duplicates will be made, one of each view on the sheet.", two.CountLine(1));
            Assert.Equal("2 views on 3 sheets: 6 duplicates will be made, one of each view on each sheet.", two.CountLine(3));

            Assert.Equal("Nothing to duplicate.", new ViewPlace.Plan(null, null).CountLine(2));
            Assert.Equal(0, one.Count(-1));
        }

        [Fact]
        public void Names_that_cannot_be_given_are_said_before_anything_is_made()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan plan = PlanOf("one", out sheets);
            List<ViewPlace.Row> rows = plan.Rows(Ticked(sheets, "S-0031", "S-0033"));

            rows[1].Name = "section a-a - s-0031";                          // the first row's, case aside
            Assert.Equal(new[] { "Two duplicates are called section a-a - s-0031: every view needs a name of its own." },
                         plan.Problems(rows).ToArray());

            rows[1].Name = "Section C-C";                                   // a view the model has
            Assert.Equal(new[] { "The duplicate for S-0033 cannot be called Section C-C: the model has a view of that name." },
                         plan.Problems(rows).ToArray());

            rows[1].Name = "SECTION A-A";                                   // the original's own
            Assert.Single(plan.Problems(rows));

            rows[0].Name = "  ";
            rows[1].Name = "A|B";
            Assert.Equal(new[]
                         {
                             "The duplicate for S-0031 has no name.",
                             "The duplicate for S-0033 holds a character Revit does not take in a view's name: |.",
                         },
                         plan.Problems(rows).ToArray());

            rows[0].Name = "SECTION A-A (DECK)";
            rows[1].Name = " SECTION A-A (JOINTS) ";                        // spaces at the ends do not count
            Assert.Empty(plan.Problems(rows));
        }

        // ------------------------------------------------------------------ the made-up model and the steps

        [Fact]
        public void The_made_up_model_has_what_the_pictures_need()
        {
            Assert.Equal(new[] { "one", "two" }, ViewPlace.PreviewStages);
            foreach (string stage in ViewPlace.PreviewStages)
            {
                List<ViewPlace.Source> sources;
                List<ViewPlace.Sheet> sheets;
                List<string> names;
                ViewPlace.Preview(stage, out sources, out sheets, out names);
                Assert.Equal(stage == "one" ? 1 : 2, sources.Count);
                Assert.Equal(9, sheets.Count);
                Assert.Equal(sheets.Count, sheets.Select(s => s.Key).Distinct().Count());
                Assert.Equal(sheets.Count, sheets.Select(s => s.Number).Distinct().Count());
                Assert.Equal(sources.Count, sources.Select(s => s.Key).Distinct().Count());
                foreach (ViewPlace.Source s in sources)
                {
                    Assert.Contains(s.Name, names);                         // the originals are views of the model
                    Assert.Contains(s.Type, s.Types);
                    if (s.Template.Length > 0) Assert.Contains(s.Template, s.Templates);
                    if (s.OnSheet.Length > 0) Assert.Contains(sheets, sh => sh.Label == s.OnSheet);
                }
            }
            Assert.Equal("S-0031 - DECK PLAN AND SECTIONS", new ViewPlace.Sheet { Number = "S-0031", Name = "DECK PLAN AND SECTIONS" }.Label);
            Assert.Equal("S-0031", new ViewPlace.Sheet { Number = "S-0031" }.Label);
        }

        [Fact]
        public void A_step_for_a_picture_is_read_as_what_to_do_and_what_with()
        {
            string what, arg;
            Assert.True(ViewPlace.Step("tick:S-0031", out what, out arg));
            Assert.Equal("tick", what);
            Assert.Equal("S-0031", arg);
            Assert.True(ViewPlace.Step(" Name : 2=SECTION A-A: DECK ", out what, out arg));
            Assert.Equal("name", what);
            Assert.Equal("2=SECTION A-A: DECK", arg);                       // only the first colon parts them
            Assert.True(ViewPlace.Step("open:template:2", out what, out arg));
            Assert.Equal("template:2", arg);
            Assert.False(ViewPlace.Step("dance:now", out what, out arg));
            Assert.False(ViewPlace.Step("tick", out what, out arg));
            Assert.False(ViewPlace.Step("", out what, out arg));
            Assert.False(ViewPlace.Step(null, out what, out arg));

            int row;
            string value;
            Assert.True(ViewPlace.RowStep("2=SECTION A-A (RC)", out row, out value));
            Assert.Equal(2, row);
            Assert.Equal("SECTION A-A (RC)", value);
            Assert.True(ViewPlace.RowStep("1=", out row, out value));       // an empty name is a thing to picture too
            Assert.Equal("", value);
            Assert.False(ViewPlace.RowStep("0=x", out row, out value));
            Assert.False(ViewPlace.RowStep("x=1", out row, out value));
            Assert.False(ViewPlace.RowStep("3", out row, out value));
            Assert.False(ViewPlace.RowStep(null, out row, out value));
        }

        // ------------------------------------------------------------------ words

        [Fact]
        public void The_tools_count_and_ask_in_plain_words()
        {
            Assert.Equal("1 view", ViewPlace.Count(1, "view"));
            Assert.Equal("3 views", ViewPlace.Count(3, "view"));
            Assert.Equal("0 views", ViewPlace.Count(0, "view"));
            Assert.Equal("2 of them", ViewPlace.Count(2, "of it", "of them"));

            Assert.Equal("SECTION A-A is already on sheet S-0030 - GENERAL ARRANGEMENT.\n\nMove it to S-0031 - DECK PLAN AND SECTIONS?",
                         ViewPlace.MoveQuestion("SECTION A-A", "S-0030 - GENERAL ARRANGEMENT", "S-0031 - DECK PLAN AND SECTIONS"));

            Assert.Equal("1 of the 3 views is on another sheet already.", ViewPlace.OnOtherSheets(1, 3));
            Assert.Equal("2 of the 3 views are on other sheets already.", ViewPlace.OnOtherSheets(2, 3));
            Assert.Equal("Both views are on other sheets already.", ViewPlace.OnOtherSheets(2, 2));
            Assert.Equal("All 4 views are on other sheets already.", ViewPlace.OnOtherSheets(4, 4));
        }

        [Fact]
        public void The_report_says_how_many_duplicates_were_made_and_placed()
        {
            Assert.Equal("1 duplicate made and placed on its sheet.", ViewPlace.MadeLine(1, 1, 1));
            Assert.Equal("3 duplicates made, each placed on its sheet.", ViewPlace.MadeLine(3, 3, 3));
            Assert.Equal("3 duplicates made; 2 placed on their sheets.", ViewPlace.MadeLine(3, 3, 2));
            Assert.Equal("3 duplicates made; 1 placed on its sheet.", ViewPlace.MadeLine(3, 3, 1));
            Assert.Equal("3 duplicates made; 0 placed on their sheets.", ViewPlace.MadeLine(3, 3, 0));
            Assert.Equal("2 of 3 duplicates made, each placed on its sheet.", ViewPlace.MadeLine(3, 2, 2));
            Assert.Equal("1 of 3 duplicates made and placed on its sheet.", ViewPlace.MadeLine(3, 1, 1));
            Assert.Equal("No duplicate was made of the 3 asked for.", ViewPlace.MadeLine(3, 0, 0));
        }

        [Fact]
        public void The_two_ticks_are_remembered_under_keys_of_their_own()
        {
            Assert.Equal("view_duplicate_detailing", ViewPlace.SETTINGS_DETAILING);
            Assert.Equal("view_duplicate_marker", ViewPlace.SETTINGS_MARKER);
            Assert.Equal("<None>", ViewPlace.NO_TEMPLATE);
        }
    }
}
