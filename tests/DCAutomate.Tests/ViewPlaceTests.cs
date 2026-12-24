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

        // ------------------------------------------------------------------ the room a title block leaves

        private static ViewPlace.Box L(double x0, double y0, double x1, double y1) { return new ViewPlace.Box(x0, y0, x1, y1); }

        private static double[] Corners(ViewPlace.Box b) { return new[] { b.X0, b.Y0, b.X1, b.Y1 }; }

        /// <summary>
        /// The lines of an A1 title block: the paper's edge, a border 10 in
        /// from it (20 on the left), and a strip 180 wide on the right with
        /// the rows of its title panel and revisions.
        /// </summary>
        private static List<ViewPlace.Box> StripTitleBlock()
        {
            var lines = new List<ViewPlace.Box>
            {
                L(0, 0, 841, 0), L(0, 594, 841, 594), L(0, 0, 0, 594), L(841, 0, 841, 594),
                L(20, 10, 831, 10), L(20, 584, 831, 584), L(20, 10, 20, 584), L(831, 10, 831, 584),
                L(651, 10, 651, 584),
            };
            for (int y = 22; y <= 202; y += 12) lines.Add(L(651, y, 831, y));
            lines.Add(L(741, 22, 741, 202));
            return lines;
        }

        [Fact]
        public void The_room_of_a_sheet_is_the_drawing_area_inside_its_title_block()
        {
            List<ViewPlace.Box> lines = StripTitleBlock();
            ViewPlace.Box room = ViewPlace.Room(A1, lines, ViewPlace.LINE_MM);
            Assert.Equal(new[] { 20.0, 10.0, 651.0, 584.0 }, Corners(room));

            // the order the lines come in is nothing, and neither is a hair's breadth between two that meet
            List<ViewPlace.Box> shaken = Enumerable.Reverse(lines).Select(b => L(b.X0 + 0.0002, b.Y0 - 0.0001, b.X1 + 0.0003, b.Y1)).ToList();
            ViewPlace.Box same = ViewPlace.Room(A1, shaken, ViewPlace.LINE_MM);
            Assert.Equal(Corners(room).Select(v => Math.Round(v, 2)), Corners(same).Select(v => Math.Round(v, 2)));

            // no lines, no room to speak of: the sheet
            Assert.Equal(Corners(A1), Corners(ViewPlace.Room(A1, null, ViewPlace.LINE_MM)));
            Assert.Equal(Corners(A1), Corners(ViewPlace.Room(A1, new List<ViewPlace.Box>(), ViewPlace.LINE_MM)));
            // the short lines of a title panel are no walls
            Assert.Equal(Corners(A1), Corners(ViewPlace.Room(A1, lines.Skip(9).ToList(), ViewPlace.LINE_MM)));

            // a view lies in the room and the margin in from the paper's edge...
            ViewPlace.Box within = ViewPlace.Within(A1, room, ViewPlace.MARGIN_MM, 300, 200);
            Assert.Equal(new[] { 20.0, 20.0, 651.0, 574.0 }, Corners(within));
            // ...and one too large for that anywhere in the room
            Assert.Equal(Corners(room), Corners(ViewPlace.Within(A1, room, ViewPlace.MARGIN_MM, 300, 560)));
            // without a room the margin alone holds, as before
            Assert.Equal(new[] { 20.0, 20.0, 821.0, 574.0 }, Corners(ViewPlace.Within(A1, A1, ViewPlace.MARGIN_MM, 300, 200)));

            // what a view has to keep clear of: the room's own walls, as far as they bound it - nothing of the strip
            List<ViewPlace.Box> walls = ViewPlace.Inside(room, lines, ViewPlace.LINE_MM);
            Assert.Equal(4, walls.Count);
            Assert.Contains(walls, b => b.X0 == 20 && b.X1 == 20 && b.Y0 == 10 && b.Y1 == 584);          // the border's left
            Assert.Contains(walls, b => b.X0 == 651 && b.X1 == 651 && b.Y0 == 10 && b.Y1 == 584);        // the strip's edge
            Assert.Contains(walls, b => b.Y0 == 10 && b.Y1 == 10 && b.X0 == 20 && b.X1 == 652);          // the border's bottom, to the strip
            Assert.Contains(walls, b => b.Y0 == 584 && b.Y1 == 584 && b.X0 == 20 && b.X1 == 652);
            Assert.Empty(ViewPlace.Inside(room, null, ViewPlace.LINE_MM));

            // the first clear place from the top left is the gap off the border, not on it
            List<ViewPlace.Box> taken = ViewPlace.Drawn(walls, A1, ViewPlace.JOIN_MM, ViewPlace.LINE_MM);
            Assert.Equal(4, taken.Count);
            ViewPlace.Spot s = ViewPlace.FindSpot(within, taken, 300, 200, ViewPlace.GAP_MM, 0.0);
            Assert.True(s.Free);
            Assert.Equal(new[] { 30.0, 374.0, 330.0, 574.0 }, Corners(At(s, 300, 200)));

            Assert.Equal(0.4, ViewPlace.ROOM_SHARE);
        }

        [Fact]
        public void A_section_beside_a_plan_stays_out_of_the_title_strip()
        {
            List<ViewPlace.Box> lines = StripTitleBlock();
            var plan = new ViewPlace.Box(40, 150, 560, 560);
            // notes written on the sheet in the strip's column, lower than the plan's top
            var notes = new ViewPlace.Box(656, 210, 826, 440);

            // the sheet's box and margin alone: "to the right of the plan" is clear - and lies across the strip's edge
            ViewPlace.Spot blind = ViewPlace.FindSpot(A1, new[] { plan, notes }, 150, 100, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM, plan, null, "PLAN");
            Assert.Equal("to the right of PLAN", blind.How);
            ViewPlace.Box over = At(blind, 150, 100);
            Assert.True(over.X0 < 651 && over.X1 > 651);

            // with the room the title block leaves, it goes below the plan, inside the border
            ViewPlace.Box room = ViewPlace.Room(A1, lines, ViewPlace.LINE_MM);
            var taken = new List<ViewPlace.Box> { plan };
            taken.AddRange(ViewPlace.Drawn(new[] { notes }.Concat(ViewPlace.Inside(room, lines, ViewPlace.LINE_MM)).ToList(),
                                           A1, ViewPlace.JOIN_MM, ViewPlace.LINE_MM));
            ViewPlace.Box within = ViewPlace.Within(A1, room, ViewPlace.MARGIN_MM, 150, 100);
            ViewPlace.Spot s = ViewPlace.FindSpot(within, taken, 150, 100, ViewPlace.GAP_MM, 0.0, plan, null, "PLAN");
            Assert.True(s.Free);
            Assert.Equal("below PLAN", s.How);
            Assert.Equal(new[] { 40.0, 40.0, 190.0, 140.0 }, Corners(At(s, 150, 100)));

            // a narrow one does fit to the plan's right: up to the gap off the strip's edge, and no further
            ViewPlace.Spot narrow = ViewPlace.FindSpot(within, taken, 71, 100, ViewPlace.GAP_MM, 0.0, plan, null, "PLAN");
            Assert.Equal("to the right of PLAN", narrow.How);
            Assert.Equal(641.0, At(narrow, 71, 100).X1, 9);
            Assert.NotEqual("to the right of PLAN",
                            ViewPlace.FindSpot(within, taken, 72, 100, ViewPlace.GAP_MM, 0.0, plan, null, "PLAN").How);

            // and a place asked for in the strip - where the original is on a sheet with another title block - is not taken
            ViewPlace.Spot asked = ViewPlace.FindSpot(within, taken, 150, 100, ViewPlace.GAP_MM, 0.0, null, new[] { 741.0, 250.0 });
            Assert.True(asked.Free);
            Assert.True(At(asked, 150, 100).X1 <= 641 + 1e-9);
        }

        [Fact]
        public void A_title_panel_in_a_corner_of_the_drawing_area_is_kept_clear_of()
        {
            // a border 10 in, and a title panel 180 by 100 in its bottom right corner: no strip, so no wall but the border
            var lines = new List<ViewPlace.Box>
            {
                L(10, 10, 831, 10), L(10, 584, 831, 584), L(10, 10, 10, 584), L(831, 10, 831, 584),
                L(651, 110, 831, 110), L(651, 10, 651, 110), L(651, 60, 831, 60), L(651, 35, 831, 35), L(741, 10, 741, 60),
            };
            ViewPlace.Box room = ViewPlace.Room(A1, lines, ViewPlace.LINE_MM);
            Assert.Equal(new[] { 10.0, 10.0, 831.0, 584.0 }, Corners(room));

            List<ViewPlace.Box> taken = ViewPlace.Drawn(ViewPlace.Inside(room, lines, ViewPlace.LINE_MM), A1, ViewPlace.JOIN_MM, ViewPlace.LINE_MM);
            // the border's four lines, and the panel as one thing
            Assert.Equal(5, taken.Count);
            Assert.Contains(taken, b => b.X0 == 651 && b.Y0 == 10 && b.X1 == 831 && b.Y1 == 110);

            ViewPlace.Box within = ViewPlace.Within(A1, room, ViewPlace.MARGIN_MM, 200, 150);
            Assert.Equal(new[] { 20.0, 20.0, 821.0, 574.0 }, Corners(within));
            // a place asked for on the panel is refused, and the view goes where the sheet is clear
            ViewPlace.Spot s = ViewPlace.FindSpot(within, taken, 200, 150, ViewPlace.GAP_MM, 0.0, null, new[] { 721.0, 95.0 });
            Assert.True(s.Free);
            Assert.Equal("in the first clear place from the top left", s.How);
            // a plan that leaves room only over the panel: the view has no clear place, and says so
            var plan = new ViewPlace.Box(20, 20, 640, 574);
            ViewPlace.Spot none = ViewPlace.FindSpot(within, taken.Concat(new[] { plan }).ToList(), 150, 100, ViewPlace.GAP_MM, 0.0, plan, null, "PLAN");
            Assert.True(none.Free);
            ViewPlace.Box put = At(none, 150, 100);
            Assert.True(put.Y0 >= 120 - 1e-9, "above the panel and the gap, not on it");
            Assert.Equal("to the right of PLAN", none.How);
        }

        [Fact]
        public void Lines_that_are_no_border_leave_the_sheet_as_it_is()
        {
            // a cross through the middle: four quarters, none of them a drawing area
            var cross = new List<ViewPlace.Box> { L(420, 0, 420, 594), L(0, 297, 841, 297) };
            Assert.Equal(Corners(A1), Corners(ViewPlace.Room(A1, cross, ViewPlace.LINE_MM)));
            // a slanted line and a thick bar are no walls, and neither is anything off the sheet
            var odd = new List<ViewPlace.Box> { L(100, 0, 700, 594), L(300, 0, 320, 594), L(900, 0, 900, 594), L(-50, -40, 900, -40) };
            Assert.Equal(Corners(A1), Corners(ViewPlace.Room(A1, odd, ViewPlace.LINE_MM)));

            // a strip under the drawing area, set off by one line across: the room is above it
            var under = new List<ViewPlace.Box> { L(0, 70, 841, 70) };
            Assert.Equal(new[] { 0.0, 70.0, 841.0, 594.0 }, Corners(ViewPlace.Room(A1, under, ViewPlace.LINE_MM)));
            // a wall that stops short leaves the larger part beside it, not the sliver past its end
            var partly = new List<ViewPlace.Box> { L(651, 200, 651, 594) };
            Assert.Equal(new[] { 0.0, 0.0, 651.0, 594.0 }, Corners(ViewPlace.Room(A1, partly, ViewPlace.LINE_MM)));
            // ...unless the part past its end is the larger
            var stub = new List<ViewPlace.Box> { L(200, 280, 200, 594) };
            Assert.Equal(new[] { 200.0, 0.0, 841.0, 594.0 }, Corners(ViewPlace.Room(A1, stub, ViewPlace.LINE_MM)));
            var low = new List<ViewPlace.Box> { L(280, 0, 280, 300), L(560, 0, 560, 300) };
            Assert.Equal(new[] { 0.0, 300.0, 841.0, 594.0 }, Corners(ViewPlace.Room(A1, low, ViewPlace.LINE_MM)));

            // a sheet of no size has no room to find
            var flat = new ViewPlace.Box(0, 0, 841, 0);
            Assert.Equal(Corners(flat), Corners(ViewPlace.Room(flat, cross, ViewPlace.LINE_MM)));
            // more lines than are looked at: the longest count
            var many = new List<ViewPlace.Box>();
            for (int i = 0; i < 40; i++) many.Add(L(700 + i, 100, 700 + i, 420 + i));
            many.Add(L(651, 0, 651, 594));
            Assert.True(many.Count > ViewPlace.MOST_WALLS);
            Assert.Equal(651.0, ViewPlace.Room(A1, many, 0.1).X1, 9);
        }

        [Fact]
        public void What_two_boxes_have_in_common()
        {
            Assert.Equal(new[] { 5.0, 5.0, 10.0, 10.0 }, Corners(ViewPlace.Box.Common(L(0, 0, 10, 10), L(5, 5, 20, 20))));
            Assert.Equal(new[] { 2.0, 3.0, 4.0, 5.0 }, Corners(ViewPlace.Box.Common(L(0, 0, 10, 10), L(2, 3, 4, 5))));
            // nothing in common, or an edge alone: the first stays
            Assert.Equal(new[] { 0.0, 0.0, 10.0, 10.0 }, Corners(ViewPlace.Box.Common(L(0, 0, 10, 10), L(30, 30, 40, 40))));
            Assert.Equal(new[] { 0.0, 0.0, 10.0, 10.0 }, Corners(ViewPlace.Box.Common(L(0, 0, 10, 10), L(10, 0, 20, 10))));
        }

        [Fact]
        public void A_frame_drawn_around_the_sheet_does_not_fill_the_sheet()
        {
            // an A1 with a frame of four lines 10 in from its edge, a line that sets off a column of notes on the
            // right, a table standing on the frame's bottom line, and the notes
            var sheet = new ViewPlace.Box(0, 0, 841, 594);
            var frame = new List<ViewPlace.Box>
            {
                new ViewPlace.Box(10, 10, 831, 10), new ViewPlace.Box(10, 584, 831, 584),
                new ViewPlace.Box(10, 10, 10, 584), new ViewPlace.Box(831, 10, 831, 584),
                new ViewPlace.Box(700, 10, 700, 584),
            };
            var table = new List<ViewPlace.Box>
            {
                new ViewPlace.Box(400, 10, 690, 10), new ViewPlace.Box(400, 60, 690, 60), new ViewPlace.Box(400, 35, 690, 35),
                new ViewPlace.Box(400, 10, 400, 60), new ViewPlace.Box(690, 10, 690, 60), new ViewPlace.Box(545, 10, 545, 60),
                new ViewPlace.Box(405, 40, 540, 55), new ViewPlace.Box(550, 15, 685, 30),
            };
            var notes = new List<ViewPlace.Box> { new ViewPlace.Box(705, 300, 826, 579), new ViewPlace.Box(705, 200, 826, 298) };
            List<ViewPlace.Box> all = frame.Concat(table).Concat(notes).ToList();

            // drawn together without a thought, the frame's lines make one box of the whole sheet
            ViewPlace.Box whole = Assert.Single(ViewPlace.Merge(all, ViewPlace.JOIN_MM));
            Assert.Equal(new[] { 10.0, 10.0, 831.0, 584.0 }, new[] { whole.X0, whole.Y0, whole.X1, whole.Y1 });
            Assert.False(ViewPlace.FindSpot(sheet, new[] { whole }, 300, 200, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM).Free);

            // as it is: five lines that run across the sheet, the table as one thing, the notes as one thing
            List<ViewPlace.Box> drawn = ViewPlace.Drawn(all, sheet, ViewPlace.JOIN_MM, ViewPlace.LINE_MM);
            Assert.Equal(7, drawn.Count);
            foreach (ViewPlace.Box line in frame) Assert.Contains(drawn, b => b.X0 == line.X0 && b.Y0 == line.Y0 && b.X1 == line.X1 && b.Y1 == line.Y1);
            Assert.Contains(drawn, b => b.X0 == 400 && b.Y0 == 10 && b.X1 == 690 && b.Y1 == 60);
            Assert.Contains(drawn, b => b.X0 == 705 && b.Y0 == 200 && b.X1 == 826 && b.Y1 == 579);

            // and a view finds room inside the frame: top left, the gap off the frame's lines
            ViewPlace.Spot s = ViewPlace.FindSpot(sheet, drawn, 300, 200, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM);
            Assert.True(s.Free);
            Assert.Equal("in the first clear place from the top left", s.How);
            ViewPlace.Box put = ViewPlace.Box.About(s.Cx, s.Cy, 300, 200);
            Assert.Equal(new[] { 20.0, 574.0 }, new[] { put.X0, put.Y1 });
            Assert.DoesNotContain(all, b => b.Near(put, ViewPlace.GAP_MM));

            // a view too wide for the room left of the notes goes nowhere over a line: it has no clear place
            Assert.False(ViewPlace.FindSpot(sheet, drawn, 700, 200, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM).Free);
            // one that fits above the table, and only there, lands there
            ViewPlace.Spot wide = ViewPlace.FindSpot(sheet, drawn, 660, 500, ViewPlace.GAP_MM, ViewPlace.MARGIN_MM);
            Assert.True(wide.Free);
            Assert.True(ViewPlace.Box.About(wide.Cx, wide.Cy, 660, 500).Y0 >= 70 - 1e-9);

            // a long rule of a table is no frame: it runs across less than half the sheet, and the table stays one thing
            Assert.True(690 - 400 < ViewPlace.FRAME_SHARE * sheet.W);
            // a thick bar across the sheet is no line: it is drawn together with what touches it
            var bar = new ViewPlace.Box(10, 280, 831, 300);
            List<ViewPlace.Box> barred = ViewPlace.Drawn(new[] { bar, new ViewPlace.Box(100, 301, 200, 350) }, sheet, ViewPlace.JOIN_MM, ViewPlace.LINE_MM);
            ViewPlace.Box both = Assert.Single(barred);
            Assert.Equal(350, both.Y1, 9);

            Assert.Empty(ViewPlace.Drawn(null, sheet, ViewPlace.JOIN_MM, ViewPlace.LINE_MM));
            Assert.Equal(1.0, ViewPlace.LINE_MM);
            Assert.Equal(0.5, ViewPlace.FRAME_SHARE);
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
            Assert.Equal("has a character Revit does not take in a view's name: \":\"", ViewPlace.NameProblem("SECTION A-A: DECK"));
            Assert.Equal("has a character Revit does not take in a view's name: \"?\"", ViewPlace.NameProblem("WHICH?"));
            Assert.Equal("has a character Revit does not take in a view's name: a line break or tab", ViewPlace.NameProblem("A\tB\nC"));
            // every one it holds, each once, in the order they stand in
            Assert.Equal("has characters Revit does not take in a view's name: \":\" and \"?\"", ViewPlace.NameProblem("SECTION A-A: DECK? WHY: NOT?"));
            Assert.Equal("has characters Revit does not take in a view's name: \"<\", \">\" and \"|\"", ViewPlace.NameProblem("<A>|<B>"));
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
                Assert.Equal("Sections - General Arrangement (as the original)", r.Template);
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
            Assert.Equal("<None> (as the original)", rows[1].Template);
            Assert.True(rows[1].KeepsTemplate);
            Assert.False(rows[1].DropsTemplate);
            Assert.Equal(4, plan.Count(2));
            Assert.Empty(plan.Problems(rows));
        }

        [Fact]
        public void The_template_choices_start_with_the_originals_own_and_none()
        {
            List<ViewPlace.Sheet> sheets;
            ViewPlace.Plan plan = PlanOf("two", out sheets);
            // the template's name comes first, so a narrow cell still shows it, and it is not listed a second time
            Assert.Equal(new[]
                         {
                             "Sections - General Arrangement (as the original)", "<None>",
                             "Sections - Reinforcement", "Sections - Setting Out",
                         },
                         plan.Sources[0].TemplateChoices.ToArray());
            // a view without a template: "none" is what it comes with, and stands once
            Assert.Equal(new[]
                         {
                             "<None> (as the original)",
                             "Sections - General Arrangement", "Sections - Reinforcement", "Sections - Setting Out",
                         },
                         plan.Sources[1].TemplateChoices.ToArray());
            // by name, whatever order Revit lists them in
            var s = new ViewPlace.Source { Templates = new List<string> { "b", "C", "a", "b", "" } };
            Assert.Equal(new[] { "<None> (as the original)", "a", "b", "C" }, s.TemplateChoices.ToArray());
            s.Template = "b";
            Assert.Equal(new[] { "b (as the original)", "<None>", "a", "C" }, s.TemplateChoices.ToArray());
            Assert.Equal(" (as the original)", ViewPlace.AS_ORIGINAL);

            // no choice is there twice, and the first is the one a new row starts with
            foreach (ViewPlace.Source src in plan.Sources)
            {
                Assert.Equal(src.TemplateChoices.Count, src.TemplateChoices.Distinct().Count());
                Assert.Equal(src.SameTemplate, src.TemplateChoices[0]);
            }
        }

        [Fact]
        public void Lists_of_names_read_as_a_sentence_would()
        {
            Assert.Equal("", ViewPlace.AndList(null));
            Assert.Equal("", ViewPlace.AndList(new string[0]));
            Assert.Equal("A", ViewPlace.AndList(new[] { "A" }));
            Assert.Equal("A and B", ViewPlace.AndList(new[] { "A", "B" }));
            Assert.Equal("A, B and C", ViewPlace.AndList(new[] { "A", "", "B", null, "C" }));

            Assert.Equal("", ViewPlace.OnThisSheet(null));
            Assert.Equal("", ViewPlace.OnThisSheet(new string[0]));
            Assert.Equal("SECTION A-A is on this sheet", ViewPlace.OnThisSheet(new[] { "SECTION A-A" }));
            Assert.Equal("SECTION A-A and SECTION B-B are on this sheet", ViewPlace.OnThisSheet(new[] { "SECTION A-A", "SECTION B-B" }));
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
                             "The duplicate for S-0033 has a character Revit does not take in a view's name: \"|\".",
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
