using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// The export page says what a file will hold before it is saved
    /// (ProwView.Count), and ProwDxf writes the file. Two places that decide
    /// what goes in: here they are held to the same answer - where the page
    /// promises something the file has it, and where the file would be empty
    /// the page says so.
    /// </summary>
    public class ProwExportPageTests
    {
        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(
            () => ProwBoard.Load(Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard")));

        private static IEnumerable<ProwBoard.Sheet> Sheets()
        {
            return Board.Value.Sheets.Where(s => s.N > 0).Select(s => Board.Value.Sheet(s.Id));
        }

        private static void Agree(ProwBoard.Sheet sheet, ProwDxf.Options o, ProwChoices choices, string what)
        {
            ProwView.ExportCount c = ProwView.Count(sheet, choices, o.Off, o.Area);
            ProwDxf.Result r = ProwDxf.Build(Board.Value, sheet, o, choices);
            Assert.True(c.Any == (r.Entities > 0), sheet.Info.Id + " " + what + ": the page counts " + c.Paths + " + " + c.Texts +
                                                   ", the file holds " + r.Entities + " entities");
        }

        [Fact]
        public void A_sheet_the_page_counts_something_for_gives_a_file_that_holds_something()
        {
            foreach (ProwBoard.Sheet sheet in Sheets())
            {
                ProwDxf.Options o = ProwDxf.ForSheet(sheet);
                o.Off = ProwView.DefaultOff();
                Agree(sheet, o, null, "whole");
                Agree(sheet, o, new ProwChoices(), "whole, nothing ticked");
            }
        }

        [Fact]
        public void So_does_each_view()
        {
            foreach (ProwBoard.Sheet sheet in Sheets())
                foreach (ProwBoard.View v in sheet.Views)
                {
                    ProwDxf.Options o = ProwDxf.ForView(sheet, v);
                    o.Off = ProwView.DefaultOff();
                    Agree(sheet, o, null, v.Id);
                }
        }

        [Fact]
        public void And_each_layer_alone_whether_it_is_one_of_the_set_or_a_region_of_the_sheet()
        {
            foreach (ProwBoard.Sheet sheet in Sheets())
            {
                List<string> all = ProwBoard.Layers.Select(l => l.Id).Concat(sheet.Regions).ToList();
                foreach (string only in all)
                {
                    ProwDxf.Options o = ProwDxf.ForSheet(sheet);
                    o.Off = new HashSet<string>(all.Where(l => l != only), StringComparer.Ordinal);
                    Agree(sheet, o, null, "only " + only);
                }
                // and everything on, the layers that are off as the page opens included
                ProwDxf.Options every = ProwDxf.ForSheet(sheet);
                every.Off = new HashSet<string>(StringComparer.Ordinal);
                Agree(sheet, every, null, "every layer");
            }
        }

        [Fact]
        public void An_area_that_touches_nothing_is_empty_for_both()
        {
            foreach (ProwBoard.Sheet sheet in Sheets())
            {
                ProwDxf.Options o = ProwDxf.ForSheet(sheet);
                o.Off = ProwView.DefaultOff();
                o.Area = ProwDxf.Area(-500, -500, -400, -400);
                Agree(sheet, o, null, "off the page");
                Assert.False(ProwView.Count(sheet, null, o.Off, o.Area).Any);
            }
        }
    }
}
