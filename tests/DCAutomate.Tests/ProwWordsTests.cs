using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// "Click copies text" in the PRoW Bridge window: which markup a click
    /// for words hits, and which words of it go to the clipboard
    /// (ProwView.PickWords, ProwView.WordsOf). Tried on every line of text
    /// of the markup set, and on the markups that are a case of their own.
    /// </summary>
    public class ProwWordsTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        private static IEnumerable<ProwBoard.SheetInfo> Sheets() { return Board.Value.Sheets.Where(s => s.N > 0); }

        private static ProwBoard.Item Item(string id)
        {
            int slash = id.IndexOf('/');
            ProwBoard.Item it = Board.Value.Sheet(id.Substring(0, slash)).ItemOf(int.Parse(id.Substring(slash + 1)));
            Assert.True(it != null, id);
            return it;
        }

        /// <summary>What a click on a markup copies: on one of its lines of text, or (line -1) with nothing said of where.</summary>
        private static ProwView.Words Of(string id, int line = -1)
        {
            ProwBoard.Item it = Item(id);
            return ProwView.WordsOf(Data.Value, Board.Value.Info(it.SheetId), it, null, 0, line);
        }

        private static int LineOf(string id, string start)
        {
            ProwBoard.Item it = Item(id);
            int i = it.Texts.FindIndex(t => (t.S ?? "").StartsWith(start, StringComparison.Ordinal));
            Assert.True(i >= 0, id + " has no line that starts with " + start);
            return i;
        }

        private static string Letters(string s) { return new string((s ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()); }

        /// <summary>The middle of a line of text on the page: half way along it, a third of its size above its baseline.</summary>
        private static double[] Middle(ProwBoard.Text t)
        {
            return new[] { t.X + t.Dx * t.Width / 2 + t.Dy * t.Size / 3, t.Y + t.Dy * t.Width / 2 - t.Dx * t.Size / 3 };
        }

        // ---------------------------------------------------------------- every line of the set

        [Fact]
        public void A_click_on_any_line_of_text_copies_words_that_hold_that_line()
        {
            int lines = 0, own = 0;
            foreach (ProwBoard.SheetInfo info in Sheets())
            {
                ProwBoard.Sheet sheet = Board.Value.Sheet(info.Id);
                foreach (ProwBoard.Item it in sheet.Items)
                {
                    foreach (ProwBoard.Text t in it.Texts)
                    {
                        if (string.IsNullOrWhiteSpace(t.S)) continue;
                        lines++;
                        double[] at = Middle(t);
                        int line;
                        ProwBoard.Item hit = ProwView.PickWords(sheet, at[0], at[1], 0.5, null, out line);
                        Assert.True(hit != null && line >= 0, it.Id + " '" + t.S + "': no words found under a click on them");
                        Assert.True(ProwView.HasWords(hit), hit.Id);
                        ProwView.Words w = ProwView.WordsOf(Data.Value, info, hit, at, 0.5, line);
                        Assert.True(w.Text != null, it.Id + " '" + t.S + "': " + w.Say);
                        Assert.StartsWith("Copied", w.Say);
                        // another markup's words can lie over these (a caption put over a dimension's figure): that one is taken then
                        if (hit != it) continue;
                        own++;
                        Assert.True(Letters(w.Text).Contains(Letters(t.S)), it.Id + " '" + t.S + "' is not in what was copied: " + w.Text);
                    }
                }
            }
            Assert.True(lines > 1500, "the set has " + lines + " lines of text");
            Assert.True(own > lines * 0.9, own + " of " + lines + " lines were hit themselves");
        }

        [Fact]
        public void What_is_copied_is_plain_text_with_Windows_line_ends_and_no_loose_ends()
        {
            int copied = 0;
            foreach (ProwBoard.SheetInfo info in Sheets())
            {
                foreach (ProwBoard.Item it in Board.Value.Sheet(info.Id).Items)
                {
                    ProwView.Words w = ProwView.WordsOf(Data.Value, info, it, null, 0);
                    Assert.Equal(ProwView.HasWords(it), w.Text != null);
                    if (w.Text == null)
                    {
                        Assert.StartsWith("Nothing copied: ", w.Say);
                        Assert.Contains(it.Id, w.Say);
                        continue;
                    }
                    copied++;
                    Assert.True(w.Text.Trim().Length > 0, it.Id);
                    Assert.DoesNotMatch("\r(?!\n)|(?<!\r)\n|\v", w.Text);                       // CR LF and nothing else between lines
                    foreach (string line in Regex.Split(w.Text, "\r\n")) Assert.Equal(line.TrimEnd(), line);
                    Assert.False(w.Text.StartsWith("\r\n", StringComparison.Ordinal) || w.Text.EndsWith("\r\n", StringComparison.Ordinal), it.Id);
                    if (!w.Text.Contains("\r\n")) Assert.Equal(w.Text.Trim(), w.Text);
                    // nothing is made up and nothing is lost: the letters are the sheet's, or the figure of a dimension that shows none
                    string shown = Letters(string.Concat(it.Texts.Select(t => t.S ?? "")));
                    if (shown.Length == 0) Assert.Equal("dim", it.Category);
                    else Assert.Equal(shown.Length, Letters(w.Text).Length);
                }
            }
            Assert.True(copied > 850, copied + " markups have words");
        }

        // ---------------------------------------------------------------- as it was typed

        [Fact]
        public void A_note_is_copied_as_it_was_typed_not_as_the_PDF_wrapped_it()
        {
            // five lines in its box on the sheet, two as its writer typed them
            ProwBoard.Item it = Item("S-0011/0");
            Assert.Equal(5, it.Texts.Count);
            ProwView.Words w = Of("S-0011/0");
            Assert.Equal("PUBLIC RIGHT OF WAY FOOT & CYCLE BRIDGE BEARING GENERAL BEARING\r\nARRANGEMENT AND BEARING SCHEDULE", w.Text);
            // whichever of its lines is clicked: it is one note
            for (int i = 0; i < it.Texts.Count; i++) Assert.Equal(w.Text, Of("S-0011/0", i).Text);

            // in the whole set: a note never comes out in more lines than the sheet shows it in
            int flowed = 0;
            foreach (ProwBoard.SheetInfo info in Sheets())
            {
                foreach (ProwBoard.Item x in Board.Value.Sheet(info.Id).Items)
                {
                    if (x.Category != "text" || string.IsNullOrWhiteSpace(x.Comment) || x.Texts.Count == 0) continue;
                    if (Letters(x.Comment) != Letters(string.Concat(x.Texts.Select(t => t.S)))) continue;
                    string text = ProwView.WordsOf(Data.Value, info, x, null, 0).Text;
                    // as typed, less the blanks its writer left at the ends of lines
                    string asTyped = string.Join("\n", x.Comment.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd()));
                    Assert.Equal(asTyped.Trim(), string.Join("\n", Regex.Split(text, "\r\n")).Trim());
                    int typed = Regex.Split(text, "\r\n").Count(l => l.Length > 0);
                    Assert.True(typed <= x.Texts.Count, x.Id);
                    if (typed < x.Texts.Count) flowed++;
                }
            }
            Assert.True(flowed > 100, flowed + " notes are wrapped by their box and copied as typed");
        }

        [Fact]
        public void Words_set_letter_by_letter_in_a_narrow_box_come_back_whole()
        {
            ProwBoard.Item it = Item("S-0033/49");
            Assert.Equal(new[] { "A", "-", "A" }, it.Texts.Select(t => t.S).ToArray());
            Assert.Equal("A-A", Of("S-0033/49").Text);
            Assert.Equal("A-A", Of("S-0033/49", 1).Text);
        }

        [Fact]
        public void A_title_keeps_the_empty_lines_typed_into_it()
        {
            Assert.Equal("PLAN ON WEST ABUTMENT\r\n\r\nABUTMENT PLAN\r\n\r\n1:10", Of("S-0031/10").Text);
            Assert.Equal("Copied 3 lines: PLAN ON WEST ABUTMENT \u2026", Of("S-0031/10").Say);
        }

        // ---------------------------------------------------------------- several notes in one markup

        [Fact]
        public void The_safety_box_gives_the_note_that_was_clicked()
        {
            const string box = "S-0031/9";
            Assert.Equal("SAFETY, HEALTH & ENVIRONMENTAL (SHE)\r\nINFORMATION", Of(box, LineOf(box, "INFORMATION")).Text);
            Assert.Equal("IN ADDITION TO THE HAZARDS/RISKS NORMALLY ASSOCIATED WITH THE TYPES OF WORK DETAILED ON THIS DRAWING, NOTE THE FOLLOWING:",
                         Of(box, LineOf(box, "ASSOCIATED WITH")).Text);

            // a list: its heading and its items, their numbers typed in, each item on one line however the box wrapped it
            string list = "CONSTRUCTION\r\n" +
                          "1. WORKING IN OR NEAR TO WATER (EXCAVATIONS POTENTIALLY IN WATER) OR WORKING ADJACENT TO WATER (OVER WATER WORKING).\r\n" +
                          "2. CONTRACTOR TO BE AWARE OF TEMPORARY WORKS REQUIREMENTS INCLUDING BUT NOT LIMITED TO SHEET PILED COFFERDAM (FOUNDATIONS), " +
                          "TEMPORARY SUPPORT STRUCTURE (ERECTION) AND CRANE WORKING PLATFORM (LIFTING).\r\n" +
                          "3. RISK OF CONTAMINATION OF RIVER HABITAT DURING CONCRETE WORKS";
            foreach (string start in new[] { "CONSTRUCTION", "1. WORKING", "PILED COFFERDAM", "CONCRETE WORKS" })
                Assert.Equal(list, Of(box, LineOf(box, start)).Text);
            Assert.Equal("Copied 4 lines: CONSTRUCTION \u2026", Of(box, LineOf(box, "1. WORKING")).Say);

            // the same words stand under two headings: the heading over the line clicked is the one that comes with it
            ProwBoard.Item it = Item(box);
            List<int> none = Enumerable.Range(0, it.Texts.Count).Where(i => it.Texts[i].S == "NO SIGNIFICANT RISKS IDENTIFIED").ToList();
            Assert.Equal(2, none.Count);
            int upper = it.Texts[none[0]].Y < it.Texts[none[1]].Y ? none[0] : none[1], lower = upper == none[0] ? none[1] : none[0];
            Assert.Equal("MAINTENANCE/CLEANING\r\nNO SIGNIFICANT RISKS IDENTIFIED", Of(box, upper).Text);
            Assert.Equal("DECOMMISIONING/DEMOLITION\r\nNO SIGNIFICANT RISKS IDENTIFIED", Of(box, lower).Text);

            // with nothing said of where: all five, an empty line between them
            string all = Of(box).Text;
            Assert.Equal(5, Regex.Split(all, "\r\n\r\n").Length);
            Assert.StartsWith("SAFETY, HEALTH & ENVIRONMENTAL (SHE)\r\nINFORMATION\r\n\r\nIN ADDITION", all);
            Assert.Contains("\r\n\r\n" + list + "\r\n\r\n", all);
        }

        [Fact]
        public void In_a_markup_of_several_notes_a_click_off_the_words_copies_nothing_and_says_what_to_click()
        {
            ProwBoard.Item it = Item("S-0031/9");
            ProwBoard.SheetInfo info = Board.Value.Info("S-0031");
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0031");

            // on a line, by the pointer alone: the note there
            double[] on = Middle(it.Texts[LineOf("S-0031/9", "MAINTENANCE/CLEANING")]);
            Assert.StartsWith("MAINTENANCE/CLEANING\r\n", ProwView.WordsOf(Data.Value, info, it, on, 1).Text);

            // well off every note of a drawing that was copied in with its labels: nothing, and why
            ProwBoard.Item drawing = Item("S-0021/0");
            ProwBoard.SheetInfo on21 = Board.Value.Info("S-0021");
            ProwBoard.Sheet sheet21 = Board.Value.Sheet("S-0021");
            double[] off = null;
            for (double x = drawing.Box[0] + 5; x < drawing.Box[2] && off == null; x += 10)
                for (double y = drawing.Box[1] + 5; y < drawing.Box[3] && off == null; y += 10)
                {
                    int line;
                    if (ProwView.PickWords(sheet21, x, y, 40, i => i == drawing, out line) == null) off = new[] { x, y };
                }
            Assert.True(off != null, "the drawing has a place 40 points from all of its labels");
            ProwView.Words w = ProwView.WordsOf(Data.Value, on21, drawing, off, 6);
            Assert.Null(w.Text);
            Assert.Equal("Nothing copied: Snapshot S-0021/0 holds 19 notes. Click on the words you want.", w.Say);
            Assert.Equal("Click on the words", w.Tag);

            // one of its labels, clicked: that label and no other
            int beam = LineOf("S-0021/0", "UB254x146x43");
            Assert.Equal("UB254x146x43", Of("S-0021/0", beam).Text);
            double[] label = Middle(drawing.Texts[beam]);
            Assert.Equal("UB254x146x43", ProwView.WordsOf(Data.Value, on21, drawing, label, 2).Text);
            Assert.NotNull(sheet);
        }

        [Fact]
        public void A_title_drawn_again_gives_its_name_or_the_scale_under_it_as_clicked()
        {
            // what the PDF has as its words lacks the scale the sheet shows: its lines are taken as they stand
            Assert.Equal("SECTION A-A BEARING PLINTH", Item("S-0011/124").Comment);
            Assert.Equal("SECTION A-A BEARING PLINTH", Of("S-0011/124", 0).Text);
            Assert.Equal("SCALE 1 : 10", Of("S-0011/124", 1).Text);
            Assert.Equal("SECTION A-A BEARING PLINTH\r\n\r\nSCALE 1 : 10", Of("S-0011/124").Text);
        }

        [Fact]
        public void Long_notes_come_whole_with_their_lists_numbered()
        {
            string notes = Of("S-0040/64").Text;
            Assert.StartsWith("NOTES\r\n\r\nFOUNDATIONS\r\n\r\n1. FOUNDATIONS TO BE BLINDED IMMEDIATELY FOLLOWING APPROVAL OF FORMATION TO PREVENT SOFTENING OF SUBGRADE.\r\n2. IF THE", notes);
            Assert.Contains("\r\n4. PILES DESIGNED SUCH THAT THE SETTLEMENT OF THE STRUCTURE SUPPORTED IS LIMITED TO:\r\na. MAXIMUM SETTLEMENT = 15mm\r\nb. DIFFERENTIAL SETTLEMENT = 5mm\r\n", notes);
            Assert.EndsWith("BEFORE PILING WORKS START A DESIGN CERTIFICATE AND SUPPORTING CALCULATIONS SHOULD BE SUBMITTED FOR APPROVAL.", notes);
            // one note: any line of it brings all of it
            Assert.Equal(notes, Of("S-0040/64", LineOf("S-0040/64", "SUBGRADE.")).Text);
            Assert.Equal("Copied 24 lines: NOTES \u2026", Of("S-0040/64").Say);

            Assert.Equal("BEARING REPLACEMENT NOTES\r\n\r\n" +
                         "1. BRIDGE TO BE JACKED AT DESIGNATED JACKING POINTS\r\nMAXIMUM JACKING FORCE 180KN PER JACK\r\n" +
                         "2. ALL JACKS TO BE ENGAGED AT SAME TIME TO PREVENT OUT OF BALANCE LOADING OF BRIDGE\r\n" +
                         "3. BEARING REPLACEMENT NOT TO BE CARRIED OUT IN HIGH WINDS AND / OR WHILST SUBJECTED TO VARIABLE LOADS FROM PEDESTRIAN / MAINTENANCE VEHICLES",
                         Of("S-0011/98").Text);
        }

        // ---------------------------------------------------------------- dimensions, and markups without words

        [Fact]
        public void A_dimension_gives_its_figure_whether_the_sheet_shows_it_or_not()
        {
            Assert.Equal("950 mm", Of("S-0031/17").Text);
            Assert.Equal("Copied: 950 mm", Of("S-0031/17").Say);
            Assert.Equal("Copied: 950 mm", Of("S-0031/17").Tag);

            // no caption on the sheet: the figure the PDF measured
            ProwBoard.Item bare = Item("S-0011/51");
            Assert.Equal("dim", bare.Category);
            Assert.Empty(bare.Texts);
            Assert.True(ProwView.HasWords(bare));
            Assert.Equal("350.00 mm", Of("S-0011/51").Text);
        }

        [Fact]
        public void A_markup_that_shows_no_words_gives_none()
        {
            // a rectangle AK sketched: the PDF measured its area, and nobody wrote that on the sheet
            ProwBoard.Item sketch = Item("S-0031/70");
            Assert.Equal("0 sq m", sketch.Comment);
            Assert.False(ProwView.HasWords(sketch));
            ProwView.Words w = Of("S-0031/70");
            Assert.Null(w.Text);
            Assert.Equal("Nothing copied: Sketch rectangle S-0031/70 has no words on the sheet.", w.Say);
            Assert.Equal("No words here", w.Tag);

            ProwView.Words none = ProwView.WordsOf(Data.Value, Board.Value.Info("S-0031"), null, null, 0);
            Assert.Null(none.Text);
            Assert.StartsWith("Nothing copied", none.Say);
        }

        [Fact]
        public void What_the_foot_says_of_a_long_note_is_cut_short()
        {
            ProwView.Words w = Of("S-0031/9", LineOf("S-0031/9", "ASSOCIATED WITH"));
            Assert.Equal("Copied: IN ADDITION TO THE HAZARDS/RISKS NORMALLY ASSOCIATED WITH THE TYPES OF WORK DE\u2026", w.Say);
            Assert.True(w.Text.Length > 100);
        }

        // ---------------------------------------------------------------- which markup a click for words hits

        [Fact]
        public void A_line_or_a_shape_across_the_words_is_not_in_the_way_of_a_click_for_them()
        {
            // as the window has it when the sheet is fitted into it, and looked at closely
            foreach (double tol in new[] { 10.0, 4.0, 1.5 })
            {
                int blocked = 0;
                foreach (ProwBoard.SheetInfo info in Sheets())
                {
                    ProwBoard.Sheet sheet = Board.Value.Sheet(info.Id);
                    Func<ProwBoard.Item, bool> drawn = x => x.Superseded == null;
                    foreach (ProwBoard.Item it in sheet.Items)
                    {
                        if (it.Superseded != null) continue;
                        foreach (ProwBoard.Text t in it.Texts)
                        {
                            if (string.IsNullOrWhiteSpace(t.S)) continue;
                            double[] at = Middle(t);
                            ProwBoard.Item plain = ProwView.Pick(sheet, at[0], at[1], tol, drawn);
                            int line;
                            ProwBoard.Item words = ProwView.PickWords(sheet, at[0], at[1], tol, drawn, out line);
                            Assert.True(words != null && ProwView.HasWords(words), it.Id + " '" + t.S + "'");
                            if (plain == null || !ProwView.HasWords(plain)) blocked++;
                        }
                    }
                }
                Assert.True(blocked >= 20, "at " + tol + " pt a plain click lands on something without words " + blocked + " times");
            }

            // one of them: the figure of a dimension with a line through it
            ProwBoard.Sheet s11 = Board.Value.Sheet("S-0011");
            ProwBoard.Item dim = Item("S-0011/56");
            double[] p = Middle(dim.Texts[0]);
            Assert.Equal("S-0011/73", ProwView.Pick(s11, p[0], p[1], 1.5, null).Id);
            int which;
            Assert.Same(dim, ProwView.PickWords(s11, p[0], p[1], 1.5, null, out which));
            Assert.Equal(0, which);
        }

        [Fact]
        public void A_click_for_words_finds_none_where_none_are_near_or_none_are_shown()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0031");
            int line;
            Assert.Null(ProwView.PickWords(sheet, -500, -500, 6, null, out line));
            Assert.Equal(-1, line);
            Assert.Null(ProwView.PickWords(null, 10, 10, 6, null, out line));

            // the middle of a sketch that has no words on it, and none near it
            ProwBoard.Item sketch = Item("S-0031/70");
            double x = (sketch.Box[0] + sketch.Box[2]) / 2, y = (sketch.Box[1] + sketch.Box[3]) / 2;
            Assert.Null(ProwView.PickWords(sheet, x, y, 2, null, out line));
            Assert.Same(sketch, ProwView.Pick(sheet, x, y, 2, null));

            // words that are not shown are not there to be clicked
            ProwBoard.Item note = Item("S-0031/9");
            double[] at = Middle(note.Texts[0]);
            Assert.Same(note, ProwView.PickWords(sheet, at[0], at[1], 2, null, out line));
            Assert.Null(ProwView.PickWords(sheet, at[0], at[1], 2, i => i != note, out line));
            Assert.Equal(-1, line);
        }

        [Fact]
        public void Where_two_lines_of_one_drawing_cross_the_shorter_one_is_the_one_clicked()
        {
            // a figure set upright across a note, in a detail that was pasted in
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0040");
            ProwBoard.Item drawing = Item("S-0040/61");
            int figure = drawing.Texts.FindIndex(t => t.S == "600");
            Assert.True(figure >= 0);
            double[] at = Middle(drawing.Texts[figure]);
            int line;
            Assert.Same(drawing, ProwView.PickWords(sheet, at[0], at[1], 0.5, i => i == drawing, out line));
            Assert.Equal(figure, line);
            Assert.Equal("600", ProwView.WordsOf(Data.Value, Board.Value.Info("S-0040"), drawing, at, 0.5, line).Text);
        }

        // ---------------------------------------------------------------- the tick itself

        [Fact]
        public void The_tick_is_off_whenever_the_window_opens_and_nothing_of_it_is_kept()
        {
            string root = FrameworkCoreTests.RepoRoot();
            string xaml = File.ReadAllText(Path.Combine(root, "src", "DCAutomate", "UI", "ProwBridgeWindow.xaml"));
            Match tick = Regex.Match(xaml, "<CheckBox x:Name=\"ChkCopy\"[^>]*>");
            Assert.True(tick.Success, "the window has the tick");
            Assert.Contains("Content=\"Click copies text\"", tick.Value);
            Assert.DoesNotContain("IsChecked", tick.Value);

            // it is the window's own: nothing that is saved with the project's settings carries it from one session to the next
            foreach (string name in typeof(ProwSettings).GetFields().Select(f => f.Name).Concat(typeof(ProwSettings).GetProperties().Select(q => q.Name)))
                Assert.DoesNotMatch("(?i)copy|click|words|clipboard", name);
        }
    }
}
