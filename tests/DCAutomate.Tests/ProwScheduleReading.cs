using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAutomate.Core;
using DCAutomate.Lib;

namespace DCAutomate.Tests
{
    /// <summary>
    /// What tools/prow/read_schedule.py read from the PDF of one of the
    /// engineer's schedules, as the tests of the schedules hold the drawings
    /// to it: sizes in points, from the table's top left corner, y down, the
    /// pages under each other as one table.
    /// </summary>
    internal sealed class ScheduleReading
    {
        internal sealed class Piece
        {
            public double X, W, Base, Size;
            public string Text, Script;
            public bool Bold, Italic;
        }

        internal sealed class Line
        {
            public double Base;
            public List<Piece> Pieces = new List<Piece>();
            public string Words { get { return string.Concat(Pieces.Select(p => p.Text)); } }
        }

        internal sealed class Block
        {
            public double X0, Y0, X1, Y1, Size;
            public bool Centred, Flow;
            public List<Line> Lines = new List<Line>();
            /// <summary>The cell's words in one line.</summary>
            public string Words { get { return string.Join(" ", Lines.Select(l => l.Words)); } }
            public bool Holds(double x, double y) { return X0 <= x && x <= X1 && Y0 <= y && y <= Y1; }
        }

        /// <summary>The file as it is.</summary>
        public JObj Json;
        public List<Block> Blocks = new List<Block>();
        /// <summary>The table's width, and its height with every page under the one before.</summary>
        public double Wide, Tall;
        /// <summary>Where each page's own part of the table starts, down the table.</summary>
        public List<double> Pages = new List<double>();

        /// <summary>The size most of the cells are written in.</summary>
        public double MainSize
        {
            get { return Blocks.GroupBy(b => b.Size).OrderByDescending(g => g.Count()).First().Key; }
        }

        public static ScheduleReading Load(string file)
        {
            var res = new ScheduleReading
            {
                Json = DCAutomate.Core.Json.ParseObj(File.ReadAllText(Path.Combine(FrameworkCoreTests.RepoRoot(), "tools", "prow", file), Encoding.UTF8)),
            };
            res.Wide = Prow.D(res.Json.GetArr("size_pt")[0]);
            res.Tall = Prow.D(res.Json.GetArr("size_pt")[1]);
            res.Pages = res.Json.GetArr("pages").Select(Prow.D).ToList();
            foreach (JObj b in res.Json.GetArr("blocks").Cast<JObj>())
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
                res.Blocks.Add(block);
            }
            return res;
        }
    }
}
