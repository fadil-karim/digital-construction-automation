using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;
using P = DCAutomate.Lib.Prow.P;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The schedule of bearings on S-0011: the engineer's own table, set out
    /// in the box AK kept for it. tools/prow/read_schedule.py reads its PDF
    /// into tools/prow/bearing_schedule.json, tools/prow/schedule.py sets
    /// that out on the sheet. Held three ways here: the figures of every
    /// item to the PDF, typed in below; the data to the reading of the PDF,
    /// rule for rule and cell for cell; and what the tools make of a cell -
    /// one note in letters of its own size, the small letters of a symbol
    /// set low or high within the note.
    /// </summary>
    public class ProwScheduleTests
    {
        private static readonly Lazy<Prow.DataSet> Data = new Lazy<Prow.DataSet>(
            () => Prow.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "revit")));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        /// <summary>What read_schedule.py read from the PDF: sizes in points, from the table's top left corner, y down.</summary>
        private static readonly Lazy<JObj> Read = new Lazy<JObj>(
            () => Json.ParseObj(File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "tools", "prow", "bearing_schedule.json"), Encoding.UTF8)));

        private const string Place = "S-0011/99", View = "S-0011-V6";
        private const string Stood = "Kept the place of the schedule of bearings, which stands here now";

        private static Prow.SheetDef Sheet() { return Data.Value.Sheet("S-0011"); }

        private static Prow.Element El(string id) { return Sheet().Elements.Single(e => e.Id == id); }

        private static ProwBoard.Item Item(string id)
        {
            ProwBoard.Item it = Board.Value.Sheet("S-0011").ItemOf(int.Parse(id.Substring(id.IndexOf('/') + 1)));
            Assert.True(it != null, id);
            return it;
        }

        /// <summary>The schedule's pieces in the order they are set out: its rules, then cell by cell as the table reads.</summary>
        private static readonly Lazy<List<Prow.Element>> Pieces = new Lazy<List<Prow.Element>>(() =>
        {
            string name = El(Place).Markup + ".";
            return Sheet().Elements.Where(e => e.Markup != null && e.Markup.StartsWith(name, StringComparison.Ordinal))
                          .OrderBy(e => int.Parse(e.Markup.Substring(name.Length))).ToList();
        });

        private static Prow.Element Rules() { return Pieces.Value[0]; }

        private static List<Prow.Element> Cells() { return Pieces.Value.Skip(1).ToList(); }

        // ---------------------------------------------------------------- the reading of the PDF

        private sealed class Piece
        {
            public double X, W, Base, Size;
            public string Text, Script;
            public bool Bold, Italic;
        }

        private sealed class Line
        {
            public double Base;
            public List<Piece> Pieces = new List<Piece>();
            public string Words { get { return string.Concat(Pieces.Select(p => p.Text)); } }
        }

        private sealed class Block
        {
            public double X0, Y0, X1, Y1, Size;
            public bool Centred, Flow;
            public List<Line> Lines = new List<Line>();
            /// <summary>The cell's words in one line.</summary>
            public string Words { get { return string.Join(" ", Lines.Select(l => l.Words)); } }
            public bool Holds(double x, double y) { return X0 <= x && x <= X1 && Y0 <= y && y <= Y1; }
        }

        private static readonly Lazy<List<Block>> Blocks = new Lazy<List<Block>>(() =>
        {
            var res = new List<Block>();
            foreach (JObj b in Read.Value.GetArr("blocks").Cast<JObj>())
            {
                JArr c = b.GetArr("cell");
                var block = new Block
                {
                    X0 = Prow.D(c[0]), Y0 = Prow.D(c[1]), X1 = Prow.D(c[2]), Y1 = Prow.D(c[3]), Size = Prow.D(b.Get("size")),
                    Centred = b.GetStr("align") == "centre", Flow = b.GetBool("flow"),
                };
                foreach (JObj l in b.GetArr("lines").Cast<JObj>())
                {
                    var line = new Line { Base = Prow.D(l.Get("base")) };
                    foreach (JObj p in l.GetArr("pieces").Cast<JObj>())
                        line.Pieces.Add(new Piece
                        {
                            X = Prow.D(p.Get("x")), W = Prow.D(p.Get("w")), Text = p.GetStr("text"), Script = p.GetStr("script"),
                            Base = p.Get("base") != null ? Prow.D(p.Get("base")) : line.Base, Size = p.Get("size") != null ? Prow.D(p.Get("size")) : block.Size,
                            Bold = p.GetBool("bold"), Italic = p.GetBool("italic"),
                        });
                    block.Lines.Add(line);
                }
                res.Add(block);
            }
            return res;
        });

        private static double Wide { get { return Prow.D(Read.Value.GetArr("size_pt")[0]); } }

        private static double Tall { get { return Prow.D(Read.Value.GetArr("size_pt")[1]); } }

        /// <summary>The box AK drew for the schedule.</summary>
        private static Prow.Box Kept() { return Prow.Box.Around(El(Place).Lines.SelectMany(l => l.Points)); }

        /// <summary>Millimetres on the sheet for a point of the PDF: the table is as tall as the box.</summary>
        private static double Mm { get { return (Kept().Y1 - Kept().Y0) / Tall; } }

        /// <summary>Where a point of the table is on the sheet: the table stands in the middle of the box, its top on the box's.</summary>
        private static P At(double x, double y)
        {
            Prow.Box box = Kept();
            return new P((box.X0 + box.X1) / 2 - Wide * Mm / 2 + x * Mm, box.Y1 - y * Mm);
        }

        private static void Near(P want, P got, string what)
        {
            // the data is written to a thousandth of a millimetre
            Assert.True(Math.Abs(want.X - got.X) < 0.0011 && Math.Abs(want.Y - got.Y) < 0.0011,
                        what + ": " + got.X.ToString("0.###") + ", " + got.Y.ToString("0.###") + " for " + want.X.ToString("0.###") + ", " + want.Y.ToString("0.###"));
        }

        private static void Near(double want, double got, string what)
        {
            Assert.True(Math.Abs(want - got) < 0.0011, what + ": " + got.ToString("0.####") + " for " + want.ToString("0.####"));
        }

        // ---------------------------------------------------------------- its place

        [Fact]
        public void The_schedule_stands_in_the_box_the_engineer_kept_for_it()
        {
            // the crossed box, its two diagonals and the words pointing at it made way
            var o = new ProwPlan.Options { Sketch = true, Snapshots = true, Titles = true };
            foreach (string id in new[] { "S-0011/99", "S-0011/100", "S-0011/101", "S-0011/102" })
            {
                Prow.Element e = El(id);
                Assert.True(e.Excluded && e.Replaced && e.ViewId == View, id);
                Assert.False(ProwPlan.Wanted(e, o), id);
                ProwBoard.Item it = Item(id);
                Assert.True(it.Excluded == Stood || it.Superseded == Stood, id + ": " + it.Excluded + " / " + it.Superseded);
            }
            Assert.Equal("BEARING SCHEDULE", El("S-0011/102").Comment);

            Prow.ViewDef v = Sheet().View(View);
            Assert.Equal("BEARING SCHEDULE", v.Title);
            Assert.Equal("schedule", v.Kind);
            Assert.False(v.OfModel);
            Assert.Equal(20.0, v.Scale);

            Assert.Equal(440, Pieces.Value.Count);
            Assert.All(Pieces.Value, e => Assert.True(e.ViewId == View && !e.Excluded && !e.ViewTitle && ProwPlan.Wanted(e, new ProwPlan.Options()), e.Id));
            Assert.Equal(Enumerable.Range(125, 440).Select(i => "S-0011/" + i), Pieces.Value.Select(e => e.Id));

            // as tall as the box and in its middle: a little smaller than on the PDF's A4 pages, and no wider than the box
            Prow.Box box = Kept(), rules = Prow.Box.Around(Rules().Points()), all = Prow.Box.Around(Pieces.Value.SelectMany(e => e.Points()));
            Near(194.24, box.X1 - box.X0, "the box's width");
            Near(397.2, box.Y1 - box.Y0, "the box's height");
            Near(box.Y0, rules.Y0, "the table's foot");
            Near(box.Y1, rules.Y1, "the table's top");
            Near((box.X0 + box.X1) / 2, (rules.X0 + rules.X1) / 2, "the table's middle");
            Near(Wide * Mm, rules.X1 - rules.X0, "the table's width");
            Assert.InRange(rules.X1 - rules.X0, 179.6, 179.7);
            Assert.InRange(Mm * 72 / 25.4, 0.955, 0.96);
            // no word stands outside the table
            Assert.True(all.X0 >= rules.X0 - 0.01 && all.X1 <= rules.X1 + 0.01 && all.Y0 >= rules.Y0 - 0.01 && all.Y1 <= rules.Y1 + 0.01);
        }

        // ---------------------------------------------------------------- held to the reading of the PDF

        [Fact]
        public void Its_rules_are_the_pdf_s_rule_for_rule()
        {
            List<JArr> rules = Read.Value.GetArr("rules").Cast<JArr>().ToList();
            Prow.Element e = Rules();
            Assert.Equal(184, rules.Count);
            Assert.Equal(184, e.Lines.Count);
            Assert.Empty(e.Texts);
            Assert.Equal(138, rules.Count(r => (string)r[0] == "h"));
            Assert.Equal(46, rules.Count(r => (string)r[0] == "v"));
            Prow.Styles styles = Data.Value.Styles;
            int heavy = 0;
            for (int i = 0; i < rules.Count; i++)
            {
                bool across = (string)rules[i][0] == "h";
                double a = Prow.D(rules[i][1]), b = Prow.D(rules[i][2]), where = Prow.D(rules[i][3]), thick = Prow.D(rules[i][4]);
                Prow.Polyline l = e.Lines[i];
                Assert.True(l.Points.Count == 2 && !l.Closed, "rule " + i);
                Near(across ? At(a, where) : At(where, a), l.Points[0], "rule " + i);
                Near(across ? At(b, where) : At(where, b), l.Points[1], "rule " + i);
                // the heavy rules of the PDF (1.2 and 1.44 pt) are wide lines, the others (0.72 pt) thin ones
                Assert.Equal(thick > 1.1 ? ProwPlan.LineKind.Wide : ProwPlan.LineKind.Thin, ProwPlan.KindOf(styles.Lines[l.Style]));
                if (thick > 1.1) heavy++;
            }
            Assert.Equal(11, heavy);

            ProwPlan.ElementPlan plan = ProwPlan.Build(e, styles);
            Assert.Equal(184, plan.Count);
            Assert.Equal(184, plan.Curves.Count);
            Assert.Equal(11, plan.Curves.Count(c => c.Kind == ProwPlan.LineKind.Wide));
            Assert.Equal(173, plan.Curves.Count(c => c.Kind == ProwPlan.LineKind.Thin));
        }

        [Fact]
        public void Every_cell_holds_the_words_the_pdf_has_there()
        {
            List<Block> blocks = Blocks.Value;
            List<Prow.Element> cells = Cells();
            Assert.Equal(439, blocks.Count);
            Assert.Equal(439, cells.Count);
            Prow.Styles styles = Data.Value.Styles;
            int low = 0, high = 0, wrapped = 0, lines = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                Block b = blocks[i];
                Prow.Element e = cells[i];
                string id = e.Id + " (" + b.Words + ")";
                Assert.Equal("Text", e.Kind);
                Assert.Equal(b.Words, e.Comment);
                Assert.True(e.Lines.Count == 0 && e.Regions.Count == 0 && e.Leaders.Count == 0, id);

                // its words piece by piece, where the PDF has them: what the window, the DXF files and the list of texts show
                List<Piece> pieces = b.Lines.SelectMany(l => l.Pieces).ToList();
                Assert.Equal(pieces.Select(p => p.Text), e.Texts.Select(t => t.Text));
                for (int k = 0; k < pieces.Count; k++)
                {
                    Piece p = pieces[k];
                    Prow.TextLine t = e.Texts[k];
                    Prow.TextStyle ts = styles.Texts[t.Type];
                    Near(p.W * Mm, t.WidthMm, id);
                    Near(0.716 * p.Size * Mm, ts.CapHeightMm, id);
                    Assert.Equal(p.Bold, ts.Bold);
                    Assert.Equal(0.0, t.RotationDeg);
                    Assert.Equal(b.Centred, t.Centred);
                    // a centred line stands on the middle of its cell, another where the PDF starts it
                    P start = b.Centred ? new P(At((b.X0 + b.X1) / 2, 0).X - p.W * Mm / 2, At(0, p.Base).Y) : At(p.X, p.Base);
                    Near(start, t.Baseline, id);
                    Near(new P(start.X, start.Y + ts.CapHeightMm), t.CapTopLeft, id);
                }
                // the small letters are small pieces set lower or higher than their line
                foreach (Line l in b.Lines)
                    foreach (Piece p in l.Pieces)
                    {
                        if (p.Script == null) Assert.True(p.Base == l.Base && p.Size == b.Size, id);
                        else Assert.True(p.Size < 0.7 * b.Size && (p.Script == "sub" ? p.Base > l.Base : p.Base < l.Base), id);
                    }

                // and the one note Revit makes of it
                Prow.Note n = Assert.Single(e.Notes);
                Assert.True(n.OwnType, id);
                Assert.Equal(e.Texts[0].Type, n.Type);
                Assert.Equal(b.Centred, n.Centred);
                Prow.TextStyle main = styles.Texts[n.Type];
                P top = At(b.Centred ? (b.X0 + b.X1) / 2 : b.Lines.Min(l => l.Pieces[0].X), b.Lines[0].Base);
                Near(new P(top.X, top.Y + main.CapHeightMm), n.At, id);
                Assert.All(n.Paras, p => Assert.True(p.Kind == ProwPlan.ListKind.None && p.Level == 0 && !p.Bold && !p.Underline, id));
                if (b.Flow)
                {
                    // a footnote: no rules hold it, so it is one paragraph that wraps anew at the table's width
                    wrapped++;
                    ProwPlan.Para only = Assert.Single(n.Paras);
                    Assert.Equal(b.Words, only.Text);
                    Assert.True(only.Italic && only.Scripts == null && !b.Centred, id);
                    Near(At(Wide, 0).X - 1.5 - n.At.X, n.WidthMm, id);
                    Assert.True(n.RoomMm >= b.Lines.Count * main.CapHeightMm, id);
                    continue;
                }
                Assert.True(n.WidthMm == 0 && n.RoomMm == 0, id);
                Assert.Equal(b.Lines.Select(l => l.Words), n.Paras.Select(p => p.Text));
                for (int k = 0; k < b.Lines.Count; k++)
                {
                    lines++;
                    var want = new List<string>();
                    int at = 0;
                    foreach (Piece p in b.Lines[k].Pieces)
                    {
                        if (p.Script != null) want.Add(at + "+" + p.Text.Length + (p.Script == "sup" ? " high" : " low"));
                        at += p.Text.Length;
                    }
                    ProwPlan.Para para = n.Paras[k];
                    Assert.False(para.Italic, id);
                    Assert.Equal(want, (para.Scripts ?? new List<ProwPlan.Script>()).Select(s => s.Start + "+" + s.Length + (s.High ? " high" : " low")));
                    Assert.Equal(want.Count == 0, para.Scripts == null);
                    low += want.Count(w => w.EndsWith(" low", StringComparison.Ordinal));
                    high += want.Count(w => w.EndsWith(" high", StringComparison.Ordinal));
                }
            }
            Assert.Equal(36, low);
            Assert.Equal(7, high);
            Assert.Equal(5, wrapped);
            Assert.Equal(500, lines);                    // and seven more in the footnotes
            Assert.Equal(304, blocks.Count(b => b.Centred));
        }

        [Fact]
        public void The_reading_says_what_it_changed_and_what_it_left_out()
        {
            // the PDF cuts bearing C's special requirements off at the foot of their cell: finished with the words bearing B's end with
            List<string> changes = Read.Value.GetArr("changes").Cast<string>().ToList();
            Assert.Equal(2, changes.Count);
            Assert.StartsWith("Page 2 follows page 1 without its repeated head", changes[0]);
            Assert.StartsWith("The cell that ends \"than 6 kN (PD\" is cut off at its foot on the PDF. It is finished with \"6703 cl. 4.4.2).\"", changes[1]);
            List<Block> ends = Blocks.Value.Where(b => b.Lines.Count > 1 && b.Lines[b.Lines.Count - 1].Words == "6703 cl. 4.4.2).").ToList();
            Assert.Equal(2, ends.Count);
            Assert.All(ends, b => Assert.Equal("than 6 kN (PD", b.Lines[b.Lines.Count - 2].Words));
            // the words that finish it are as wide as the PDF has them beside it, and stand under the line before them
            Line whole = ends[0].Lines.Last(), added = ends[1].Lines.Last(), before = ends[1].Lines[ends[1].Lines.Count - 2];
            Assert.Equal(whole.Pieces[0].W, added.Pieces[0].W);
            Assert.Equal(before.Pieces[0].X, added.Pieces[0].X);
            Assert.True(added.Base < ends[1].Y1 && added.Base - before.Base > 8, "the line stands in its cell");
            // nothing else of the table was touched: every line stands above the rule under its cell
            Assert.All(Blocks.Value, b => Assert.True(b.Lines.Last().Base <= b.Y1 - 0.9 && b.Lines[0].Base - 0.716 * b.Size >= b.Y0, b.Words));

            List<string> left = Read.Value.GetArr("left_out").Cast<string>().ToList();
            Assert.Equal(2, left.Count);
            Assert.StartsWith("outside the table: ", left[0]);
            Assert.StartsWith("a picture (the logo)", left[1]);
            Assert.Equal("Bedhampton_PRoW_Bearing_Schedule_PD6703_P01_for_drawing.pdf", Read.Value.GetStr("file"));
        }

        [Fact]
        public void The_cell_the_pdf_cuts_off_is_on_the_window_s_list_of_checks()
        {
            // words nobody wrote on the PDF are on a drawing: the hand-over page says which, where the other open points are
            ProwBoard.HandoverBlock checks = Board.Value.Handover.Single(b => b.Type == "checks");
            ProwBoard.HandoverRow check = Assert.Single(checks.Checks, c => c.Name == "Bearing schedule, item 64 for bearing C");
            string says = string.Concat(check.Runs.Select(r => r.S));
            Assert.Contains("after \"not less than 6 kN (PD\"", says);
            Assert.Contains("finishes the sentence with \"6703 cl. 4.4.2).\"", says);
            Assert.Contains("confirmed", says);
            // and they are the words on the sheet: bearing C's cell of item 64 ends with them, as bearing B's does
            List<Prow.Element> cut = Cells().Where(e => e.Comment.EndsWith("not less than 6 kN (PD 6703 cl. 4.4.2).", StringComparison.Ordinal)).ToList();
            Assert.Equal(2, cut.Count);
        }

        // ---------------------------------------------------------------- held to the PDF

        /// <summary>
        /// What the PDF says of bearings A, B and C, item for item, read off it
        /// by eye and by a second reader (poppler's words by their place on the
        /// page). Bearing C's item 64 ends with the words the reading finished
        /// it with (The_reading_says_what_it_changed_and_what_it_left_out).
        /// </summary>
        private static readonly string[] Items =
        {
            "1|Bedhampton PRoW Foot & Cycle Bridge|Bedhampton PRoW Foot & Cycle Bridge|Bedhampton PRoW Foot & Cycle Bridge",
            "2|A|B|C", "3|2|1|1", "4|Steel|Steel|Steel", "5|In-situ concrete|In-situ concrete|In-situ concrete",
            "6|TBC|TBC|TBC", "7|TBC|TBC|TBC", "8|TBC|TBC|TBC", "9|TBC|TBC|TBC", "10|TBC|TBC|TBC", "11|TBC|TBC|TBC",
            "12|235|235|235", "13|90|90|90", "14|195|195|195", "15|20|45|25", "16|95|170|100", "17|290|290|290",
            "18|-5|-5|-5", "19|10|15|5", "20|15|25|20", "21|15|25|15", "22|60|115|60", "23|25|5|25",
            "24|235|235|235", "25|95|145|20", "26|195|195|195", "27|10|85|95", "28|290|290|290", "29|100|130|10",
            "30|260|260|260", "31|5|15|40",
            "32|1.0|0.0|0.0", "33|3.0|0.0|3.0", "34|5.0|0.0|0.0", "35|21.0|0.0|21.0",
            "36|1.0|0.0|0.0", "37|4.0|0.0|4.0", "38|5.0|0.0|0.0", "39|21.0|0.0|21.0",
            "40|0.001|0.001|0.001", "41|0.001|0.001|0.001", "42|0.003|0.002|0.004", "43|0.006|0.006|0.006",
            "44|0.002|0.001|0.002", "45|0.001|0.001|0.001", "46|0.003|0.003|0.004", "47|0.006|0.006|0.006",
            "48|0.0014|0.0013|0.0021", "49|0.0024|0.0024|0.0023",
            "50|500|500|500", "51|500|500|500", "52|500|500|500", "53|500|500|500", "54|150|150|150",
            "55|-|-|-", "56|-|-|-", "57|-|-|-", "58|-|-|-", "59|-|-|-", "60|-|-|-", "61|-|-|-",
            "62|Bolted|Bolted|Bolted",
            "63|Cast-in sockets / anchor plates|Cast-in sockets / anchor plates|Cast-in sockets / anchor plates",
            "64|Elastic support: KH = 4200 kN/m (x and y), KV = 60,000 kN/m, rotations free (Robot nodes 1 and 2). Supplier to confirm bearing " +
                "stiffness against the model values." +
               "|Pinned support: x and y restrained, KV = 60,000 kN/m, rotations free (Robot node 3). Restraint device to resist the greater of " +
                "the design horizontal load effects or 5% of the permanent vertical design load, i.e. not less than 6 kN (PD 6703 cl. 4.4.2)." +
               "|Restrained in y (transverse); elastic in x (longitudinal) KH = 4200 kN/m; KV = 60,000 kN/m, rotations free (Robot node 4). " +
                "Restraint device to resist the greater of the design horizontal load effects or 5% of the permanent vertical design load, " +
                "i.e. not less than 6 kN (PD 6703 cl. 4.4.2).",
            "65|-|-|-", "66|-|-|-", "67|-|-|-", "68|2|1|1", "69|-|-|-", "70|1|1|1",
        };

        /// <summary>The cell a point of the table is in, as the data has it; null for an empty one.</summary>
        private static Prow.Element CellAt(double x, double y)
        {
            List<int> hit = Enumerable.Range(0, Blocks.Value.Count).Where(i => Blocks.Value[i].Holds(x, y)).ToList();
            Assert.True(hit.Count <= 1, "more than one cell at " + x + ", " + y);
            return hit.Count == 0 ? null : Cells()[hit[0]];
        }

        [Fact]
        public void The_figures_of_every_item_are_the_ones_on_the_pdf()
        {
            List<Block> blocks = Blocks.Value;
            // the four columns of bearings are the ones headed "Bearing"; the last is empty on this schedule
            List<Block> heads = blocks.Where(b => b.Words == "Bearing").OrderBy(b => b.X0).ToList();
            Assert.Equal(4, heads.Count);
            Assert.All(heads, h => Assert.Equal(63.6, h.X1 - h.X0, 1));
            Assert.Equal(Wide, heads[3].X1, 2);
            // an item's number stands in the first column; its row is as tall as that cell
            int number = 0;
            Dictionary<int, Block> rows = blocks.Where(b => b.X0 == 0 && b.Lines.Count == 1 && int.TryParse(b.Words, out number) && number >= 1 && number <= 70 &&
                                                            b.Y0 > heads[0].Y1 - 0.5)
                                                .ToDictionary(b => int.Parse(b.Words));
            Assert.Equal(Enumerable.Range(1, 70), rows.Keys.OrderBy(k => k));
            Func<Block, int, string> said = (row, column) =>
            {
                Prow.Element e = CellAt((heads[column].X0 + heads[column].X1) / 2, (row.Y0 + row.Y1) / 2);
                return e == null ? "" : e.Comment;
            };
            Assert.Equal(70, Items.Length);
            foreach (string line in Items)
            {
                string[] want = line.Split('|');
                Block row = rows[int.Parse(want[0])];
                Assert.Equal(want.Skip(1), new[] { said(row, 0), said(row, 1), said(row, 2) });
                // the fourth bearing's column holds nothing but the structure's name, which is written across all four
                Assert.Equal(want[0] == "1" ? want[1] : "", said(row, 3));
            }
            // the row between items 2 and 3 has no number
            Block type = blocks.Single(b => b.Words == "Type of bearing (number in accordance with BS EN 1337-1, Table 1)");
            Assert.Equal(new[] { "1.1 Elastomeric bearing (EB)", "1.6 EB with securing device for two axes", "1.2 EB with restraints (RS) for one axis", "" },
                         Enumerable.Range(0, 4).Select(c => said(type, c)));
            // the test factors of items 65 to 70 stand left of the bearings
            Assert.Equal(new[] { "1", "1.1", "1.3", "1", "1", "1" },
                         Enumerable.Range(65, 6).Select(i => CellAt(heads[0].X0 - 10, (rows[i].Y0 + rows[i].Y1) / 2).Comment));

            // the head of the schedule, its footnotes and its list of revisions
            List<string> words = Cells().Select(e => e.Comment).ToList();
            Assert.Equal("SCHEDULE OF BEARINGS AND DESIGN REQUIREMENTS", words[0]);
            Assert.Equal("The bearings should be designed in accordance with BS EN 1337 supplemented as appropriate by PD 6703:2009 " +
                         "(format: PD 6703:2009 Annex A, Table A.1)", words[1]);
            Assert.Equal(new[] { "Structure name or reference", "Bedhampton PRoW Foot & Cycle Bridge", "Project no.: 12547181",
                                 "Document / revision / date", "TBC-1   Rev P01", "Sheet 1 of 1", "Register no.", "1", "2", "3", "4",
                                 "Item", "Description", "Bearing", "Bearing", "Bearing", "Bearing" }, words.Skip(2).Take(17));
            Assert.Equal(new[]
            {
                "1) For example cement mortar, epoxy mortar, in-situ concrete, precast concrete, steel, timber.",
                "2) Temperature, shrinkage and creep.",
                "3) Test load should be derived from the product of the design load and the test factor above.",
                "Conventions: x = longitudinal (main direction of movement), y = transverse, vertical +ve = compression, -ve = uplift. " +
                    "Horizontal forces, displacements and rotations are worst-case magnitudes.",
                "Values are worst individual values over all supports carrying the mark (EN 1337-1 Annex B.2 item 6); items 25, 27, 29 and 31 " +
                    "give the coexistent horizontal resultant at the governing combination. Rounded up per Project settings.",
            }, Enumerable.Range(0, blocks.Count).Where(i => blocks[i].Flow).Select(i => words[i]));
            Assert.Equal(new[] { "Rev", "Date", "Originator", "Checker", "Approver", "Brief description of changes", "P01", "HA", "First issue" },
                         words.Skip(words.Count - 9));
            // the signs that are not on every keyboard came through
            Assert.Contains("Displacement (\u00b1 mm)", words);
            Assert.Contains("Maximum rate (100 \u00d7 radians / kN)", words);
            Assert.Equal(10, words.Count(w => w.Contains("\u03b1")));
        }

        // ---------------------------------------------------------------- what the tools make of it

        [Fact]
        public void A_cell_is_one_note_in_letters_of_its_own_size()
        {
            Prow.Styles styles = Data.Value.Styles;
            var types = new Dictionary<string, int>(StringComparer.Ordinal);
            int formatted = 0;
            foreach (Prow.Element e in Cells())
            {
                ProwPlan.ElementPlan plan = ProwPlan.Build(e, styles);
                Assert.Equal(1, plan.Count);
                ProwPlan.TextOp op = Assert.Single(plan.Texts);
                Prow.Note n = e.Notes[0];
                Assert.Equal(e.Id, op.Key);
                // its own size whatever is chosen for all notes: a cell has no room for other letters, and an opaque note would hide the rules
                Assert.True(op.OwnType && !op.Framed && !op.Opaque && op.WidthFactor == 1.0 && op.RotationDeg == 0, e.Id);
                Prow.TextStyle ts = styles.Texts[n.Type];
                Assert.Equal(ts.CapHeightMm, op.CapHeightMm);
                Assert.Equal(ts.Bold, op.Bold);
                Assert.Same(n.Paras, op.Paras);
                Assert.Equal(string.Join("\r", n.Paras.Select(p => p.Text)), op.Text);
                Assert.Equal(op.Text, op.Plain);
                Assert.True(!op.IsList && op.Leaders.Count == 0, e.Id);
                Assert.Equal(n.At, op.CapTopLeft);
                Assert.Equal(n.Centred, op.Centred);
                Assert.Equal(n.WidthMm, op.WidthMm);
                Assert.Equal(n.RoomMm, op.RoomMm);
                // a note that wraps nowhere takes the room its lines take on the PDF
                if (n.WidthMm == 0)
                {
                    Prow.Box lines = Prow.Box.Around(e.Texts.SelectMany(t => t.Corners()));
                    Assert.True(op.Box.X0 == lines.X0 && op.Box.Y0 == lines.Y0 && op.Box.X1 == lines.X1 && op.Box.Y1 == lines.Y1, e.Id);
                    Assert.True(op.Box.X1 > op.Box.X0 && op.Box.Y1 > op.Box.Y0, e.Id);
                }
                int had;
                types[op.Type.Name] = (types.TryGetValue(op.Type.Name, out had) ? had : 0) + 1;
                if (!ProwPlan.PlainParagraphs(op.Paras)) formatted++;
            }
            Assert.Equal(new[]
            {
                "PRoW Arial 1.5 mm: 5", "PRoW Arial 1.6 mm Bold: 1", "PRoW Arial 1.8 mm: 412", "PRoW Arial 1.8 mm Bold: 20", "PRoW Arial 2.6 mm Bold: 1",
            }, types.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ": " + kv.Value));
            // Revit is asked for more than the words in the 43 cells with a small letter and the five footnotes
            Assert.Equal(48, formatted);

            // nothing else of the set is a note of this kind
            var mine = new HashSet<string>(Pieces.Value.Select(e => e.Id), StringComparer.Ordinal);
            foreach (Prow.Element e in Data.Value.Sheets.SelectMany(s => s.Elements).Where(e => !mine.Contains(e.Id)))
            {
                Assert.All(e.Notes, n => Assert.True(!n.OwnType && n.Type == null && n.WidthMm > 0 && n.RoomMm > 0, e.Id));
                Assert.All(e.Notes.SelectMany(n => n.Paras), p => Assert.True(!p.Italic && p.Scripts == null, e.Id));
            }
        }

        [Fact]
        public void The_small_letters_of_a_symbol_are_set_low_or_high_in_the_note()
        {
            Func<string, ProwPlan.TextOp> note = words => ProwPlan.Build(Cells().First(e => e.Comment == words), Data.Value.Styles).Texts.Single();
            Func<ProwPlan.TextOp, string> small = op => string.Join("; ", op.Paras.SelectMany(p => (p.Scripts ?? new List<ProwPlan.Script>())
                .Select(s => p.Text.Substring(s.Start, s.Length) + (s.High ? " high" : " low") + " in " + p.Text)));

            ProwPlan.TextOp n = note("Vertical NEd,ser");
            Assert.Equal("Vertical\rNEd,ser", n.Text);
            Assert.Equal("Ed,ser low in NEd,ser", small(n));
            Assert.False(n.Centred);
            Assert.Equal("PRoW Arial 1.8 mm", n.Type.Name);

            Assert.Equal("x,Ed,ser,max low in Longitudinal \u03b1x,Ed,ser,max", small(note("Longitudinal \u03b1x,Ed,ser,max")));
            Assert.Equal("y,Ed,i low in Transverse vy,Ed,i", small(note("Transverse vy,Ed,i")));
            Assert.Equal("2 high in Characteristic strength (N/mm2)", small(note("Characteristic strength (N/mm2)")));
            Assert.Equal("1) high in Material 1)", small(note("Material 1)")));
            Assert.Equal("2) high in T, S, C 2)", small(note("T, S, C 2)")));
            ProwPlan.TextOp test = note("Vertical test and combined vertical and horizontal characteristic load test (all materials) 3)");
            Assert.Equal("Vertical test and combined vertical and horizontal characteristic\rload test (all materials) 3)", test.Text);
            Assert.Equal("3) high in load test (all materials) 3)", small(test));
            Assert.Equal("", small(note("Seating")));

            // a note is plain - done as Revit makes it - only where nothing but its words is asked for
            Func<ProwPlan.Para, bool> plain = p => ProwPlan.PlainParagraphs(new[] { new ProwPlan.Para { Text = "a" }, p });
            Assert.True(plain(new ProwPlan.Para { Text = "b" }));
            Assert.False(plain(new ProwPlan.Para { Text = "b", Italic = true }));
            Assert.False(plain(new ProwPlan.Para { Text = "b", Bold = true }));
            Assert.False(plain(new ProwPlan.Para { Text = "b", Underline = true }));
            Assert.False(plain(new ProwPlan.Para { Text = "b", Level = 1 }));
            Assert.False(plain(new ProwPlan.Para { Text = "b", Kind = ProwPlan.ListKind.Numbers, Number = 1 }));
            Assert.False(plain(new ProwPlan.Para { Text = "b", Scripts = new List<ProwPlan.Script> { new ProwPlan.Script { Start = 0, Length = 1 } } }));
            Assert.True(plain(new ProwPlan.Para { Text = "b", Scripts = new List<ProwPlan.Script>() }));
        }

        [Fact]
        public void Small_letters_that_are_not_in_the_words_are_not_taken()
        {
            const string doc = @"{""sheet"": {""id"": ""S-9999"", ""number"": ""X"", ""title"": ""Made up""}, ""views"": [], ""elements"": [
                {""id"": ""S-9999/0"", ""markup"": ""M"", ""kind"": ""Text"", ""category"": ""text"",
                 ""texts"": [{""layer"": ""MK-TEXT"", ""type"": ""T1"", ""text"": ""NEd"", ""baseline_mm"": [10, 10], ""rotation_deg"": 0, ""width_mm"": 5, ""cap_top_left_mm"": [10, 12]}],
                 ""notes"": [{""at_mm"": [10, 12], ""width_mm"": 0, ""room_mm"": 0, ""type"": ""T1"", ""own_type"": true, ""paragraphs"": [
                    {""text"": ""NEd"", ""sub"": [[1, 2], [2, 5], [-1, 1], [1.5, 1], [0, 0], [3, 1], ""x"", [1]], ""sup"": [[0, 1]]},
                    {""text"": ""plain"", ""italic"": true, ""sub"": []}]}]}]}";
            Prow.Element e = Prow.LoadSheet(Json.ParseObj(doc)).Elements.Single();
            Prow.Note n = e.Notes.Single();
            Assert.True(n.OwnType && n.Type == "T1" && n.WidthMm == 0 && !n.Centred);
            Assert.Equal(new[] { "1+2 low", "0+1 high" }, n.Paras[0].Scripts.Select(s => s.Start + "+" + s.Length + (s.High ? " high" : " low")));
            Assert.False(n.Paras[0].Italic);
            Assert.True(n.Paras[1].Italic && n.Paras[1].Scripts == null);

            // a note that names no style, or one the set does not have, is in the letters of most of its lines, as before
            var styles = new Prow.Styles();
            styles.Texts["T1"] = new Prow.TextStyle { Id = "T1", Font = "Arial", Bold = true, CapHeightMm = 3.0, WidthFactor = 1.0 };
            ProwPlan.TextOp named = ProwPlan.Build(e, styles).Texts.Single();
            Assert.True(named.OwnType && named.Bold && named.CapHeightMm == 3.0);
            Assert.Equal("PRoW Arial 3.0 mm Bold", named.Type.Name);
            n.Type = "T404";
            ProwPlan.TextOp other = ProwPlan.Build(e, styles).Texts.Single();
            Assert.True(other.OwnType && !other.Bold && other.CapHeightMm == 2.5);
        }

        // ---------------------------------------------------------------- the window

        [Fact]
        public void The_window_shows_the_schedule_and_says_where_it_is_from()
        {
            ProwBoard.Sheet sheet = Board.Value.Sheet("S-0011");
            List<ProwBoard.Item> items = sheet.Items.Where(it => it.Author == "schedule").ToList();
            Assert.Equal(Pieces.Value.Select(e => e.Id), items.Select(it => it.Id));
            Assert.All(items, it => Assert.True(it.Redrawn && it.ViewId == View && it.Excluded == null && it.Date == "2026-12-22 12:00", it.Id));
            Assert.Empty(items[0].Texts);
            Assert.Equal("Polyline", items[0].Kind);
            // the same pieces of text as in the data for Revit, the footnotes slanted as on the PDF
            Assert.Equal(Cells().SelectMany(e => e.Texts).Select(t => t.Text), items.Skip(1).SelectMany(it => it.Texts).Select(t => t.S));
            List<ProwBoard.Text> slanted = items.SelectMany(it => it.Texts).Where(t => t.Italic).ToList();
            Assert.Equal(7, slanted.Count);
            Assert.All(slanted, t => Assert.True(t.FontName == "Arial-ItalicMT" && t.Font == "sans", t.S));
            Assert.StartsWith("1) For example cement mortar", slanted[0].S);
            // nothing else on any sheet is slanted
            Assert.Equal(7, Board.Value.Sheets.Where(s => s.N > 0).SelectMany(s => Board.Value.Sheet(s.Id).Items).SelectMany(it => it.Texts).Count(t => t.Italic));

            ProwView.Detail d = ProwView.Describe(Data.Value, sheet, items[1], null, null);
            Assert.Equal("Text S-0011/126", d.Title);
            Assert.Equal("SCHEDULE OF BEARINGS AND DESIGN REQUIREMENTS", d.Words);
            Dictionary<string, string> rows = d.Rows.ToDictionary(kv => kv.Key, kv => kv.Value);
            Assert.Equal("Set out from the engineer's schedule \u00b7 2026-12-22 12:00", rows["By"]);
            Assert.Equal("Schedule of bearings, from Bedhampton_PRoW_Bearing_Schedule_PD6703_P01_for_drawing.pdf (in the place of #99)", rows["In the PDF"]);
            Assert.Equal("BEARING SCHEDULE", rows["View"]);
            // a detail drawn again from a picture still says so
            ProwBoard.Item redrawn = Board.Value.Sheet("S-0033").Items.First(it => it.Redrawn && it.Author == "redrawn");
            Assert.StartsWith("Drawn again from a pasted picture", ProwView.Describe(Data.Value, Board.Value.Sheet("S-0033"), redrawn, null, null)
                                                                         .Rows.Single(kv => kv.Key == "By").Value);
        }

        [Fact]
        public void One_click_copies_a_cell_s_words_in_one_line()
        {
            ProwBoard.SheetInfo info = Board.Value.Info("S-0011");
            foreach (Prow.Element e in Cells())
            {
                ProwView.Words w = ProwView.WordsOf(Data.Value, info, Item(e.Id), null, 0);
                Assert.Equal(e.Comment.Trim(), w.Text);
            }
            Func<string, string> copied = words => ProwView.WordsOf(Data.Value, info, Item(Cells().First(e => e.Comment == words).Id), null, 0).Text;
            Assert.Equal("Vertical NEd,ser", copied("Vertical NEd,ser"));
            Assert.Equal("1.6 EB with securing device for two axes", copied("1.6 EB with securing device for two axes"));
            Assert.EndsWith("i.e. not less than 6 kN (PD 6703 cl. 4.4.2).", copied(Items[63].Split('|')[3]));
            ProwView.Words none = ProwView.WordsOf(Data.Value, info, Item(Rules().Id), null, 0);
            Assert.Null(none.Text);
            Assert.Equal("Nothing copied: Polyline S-0011/125 has no words on the sheet.", none.Say);
        }
    }
}
