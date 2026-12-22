using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DCAutomate.Core;
using DCAutomate.Lib;
using Xunit;

namespace DCAutomate.Tests
{
    /// <summary>
    /// PRoW Bridge: the exports of the window (ProwDxf, ProwExport) against
    /// the files the browser dashboard of v1.9 saved.
    ///
    /// Golden/prow-exports.json is what that page answered, in Chromium, for
    /// a list of cases (tools/prow/dxf_golden.js writes it and says how):
    /// per case what was set on the page, the options the page worked out,
    /// the file's name, its SHA-256, its length and how many entities it
    /// holds; the same for "all sheets" and for the list of texts; the
    /// page's labels; where its base point snaps; and how the browser
    /// writes, reads and calculates numbers. A few small files are kept
    /// whole in Golden/prow, so that a difference can be read. To read one
    /// in any other case, run the script with --keep and name that folder
    /// in PROW_GOLDEN_KEEP.
    ///
    /// Sheet S-9001 is made up (Golden/prow/S-9001.json, written by the same
    /// script, which hands it to the page as well): it holds what the real
    /// sheets do not - odd numbers, odd text, patterns without lines,
    /// colours that are none.
    /// </summary>
    public class ProwDxfTests : IClassFixture<ProwDxfTests.MadeUp>
    {
        private const string MadeUpId = "S-9001";

        private static string GoldenDir()
        {
            return Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAutomate.Tests", "Golden");
        }

        private static string DataDir()
        {
            return Path.Combine(FrameworkCoreTests.RepoRoot(), "content", "prow", "dashboard");
        }

        private static readonly Lazy<JObj> Gold = new Lazy<JObj>(
            () => Json.ParseObj(File.ReadAllText(Path.Combine(GoldenDir(), "prow-exports.json"), Encoding.UTF8)));

        private static readonly Lazy<ProwBoard.Set> Board = new Lazy<ProwBoard.Set>(() => ProwBoard.Load(DataDir()));

        /// <summary>
        /// The made-up sheet as a set of its own: a folder laid out as
        /// content/prow/dashboard, with that one sheet and the real DXF
        /// template; removed when the tests are done.
        /// </summary>
        public sealed class MadeUp : IDisposable
        {
            public readonly ProwBoard.Set Set;
            private readonly string _folder;

            public MadeUp()
            {
                _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dca_prow_" + Path.GetRandomFileName())).FullName;
                string data = Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName;
                string sheet = Path.Combine(GoldenDir(), "prow", MadeUpId + ".json");
                File.Copy(sheet, Path.Combine(data, MadeUpId + ".json"));
                File.Copy(Path.Combine(DataDir(), "data", "dxf-template.json"), Path.Combine(data, "dxf-template.json"));
                var records = (JArr)Json.Parse(File.ReadAllText(sheet, Encoding.UTF8));
                File.WriteAllText(Path.Combine(data, "sheets.json"), Json.Dumps(new JArr { records[0] }), new UTF8Encoding(false));
                Set = ProwBoard.Load(_folder);
            }

            public void Dispose()
            {
                try { Directory.Delete(_folder, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private readonly MadeUp _madeUp;

        public ProwDxfTests(MadeUp madeUp) { _madeUp = madeUp; }

        private ProwBoard.Set SetOf(string sheetId) { return sheetId == MadeUpId ? _madeUp.Set : Board.Value; }

        private ProwBoard.Set SetOf(JObj c) { return c.GetBool("made_up") ? _madeUp.Set : Board.Value; }

        private static IEnumerable<JObj> Rows(string key) { return Gold.Value.GetArr(key).Cast<JObj>(); }

        private static IEnumerable<JArr> Table(string key) { return Gold.Value.GetArr(key).Cast<JArr>(); }

        private static string Sha(byte[] bytes)
        {
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }

        /// <summary>A double's sixteen hex digits, as the script writes them; any NaN as the one JavaScript has.</summary>
        private static string Bits(double d)
        {
            return double.IsNaN(d) ? "7ff8000000000000" : BitConverter.DoubleToInt64Bits(d).ToString("x16");
        }

        private static double FromBits(string hex)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)Convert.ToUInt64(hex, 16)));
        }

        private static double[] Doubles(object arr)
        {
            return arr == null ? null : ((JArr)arr).Select(Prow.D).ToArray();
        }

        private static string BitsOf(double[] a)
        {
            return a == null ? "none" : string.Join(" ", a.Select(Bits));
        }

        private static ICollection<string> Names(object list)
        {
            return list == null ? null : new HashSet<string>(((JArr)list).Cast<string>(), StringComparer.Ordinal);
        }

        /// <summary>The ticks of a case: {"S-0031": [0, 12]} is the markups S-0031/0 and S-0031/12.</summary>
        private static void Tick(ProwChoices choices, object bySheet, bool say)
        {
            foreach (KeyValuePair<string, object> kv in (JObj)bySheet)
                foreach (object i in (JArr)kv.Value) choices.Set(kv.Key + "/" + Py.Str(i), say);
        }

        /// <summary>
        /// Where two texts part: the line, what was expected there and what
        /// came, with the lines before it.
        /// </summary>
        private static string FirstDifference(string expected, string actual)
        {
            string[] e = expected.Split('\n'), a = actual.Split('\n');
            int n = Math.Min(e.Length, a.Length), i = 0;
            while (i < n && e[i] == a[i]) i++;
            if (i == n && e.Length == a.Length) return "no difference";
            var sb = new StringBuilder();
            sb.Append("first difference in line ").Append(i + 1).Append(" of ").Append(e.Length).Append(" (").Append(a.Length).Append(" here)");
            for (int k = Math.Max(0, i - 6); k < i; k++) sb.Append("\n      ").Append(e[k]);
            sb.Append("\n  page: ").Append(i < e.Length ? e[i] : "(the file ends)");
            sb.Append("\n  here: ").Append(i < a.Length ? a[i] : "(the file ends)");
            return sb.ToString();
        }

        /// <summary>The script's safe(): a case's name as part of a file name.</summary>
        private static string Safe(string name) { return Regex.Replace(name, "[^A-Za-z0-9.-]+", "_"); }

        /// <summary>The page's file, where there is one to read: kept whole in Golden/prow, or in the folder of a --keep run.</summary>
        private static string PageFile(JObj want, string keptAs)
        {
            string whole = want.GetStr("whole");
            if (whole != null) return Path.Combine(GoldenDir(), whole.Replace('/', Path.DirectorySeparatorChar));
            string keep = Environment.GetEnvironmentVariable("PROW_GOLDEN_KEEP");
            if (string.IsNullOrEmpty(keep)) return null;
            string file = Path.Combine(keep, keptAs);
            return File.Exists(file) ? file : null;
        }

        /// <summary>
        /// The bytes are the page's file (<paramref name="want"/>: its
        /// "sha256" and "bytes"); if not, where the two part when the page's
        /// file can be read, else their lengths.
        /// </summary>
        private static void SameFile(string what, JObj want, string keptAs, byte[] bytes)
        {
            if (Sha(bytes) == want.GetStr("sha256") && bytes.Length == want.GetInt("bytes")) return;
            string file = PageFile(want, keptAs);
            var utf8 = new UTF8Encoding(false);
            string where = file != null
                ? FirstDifference(utf8.GetString(File.ReadAllBytes(file)), utf8.GetString(bytes))
                : "no file of the page to compare with: run tools/prow/dxf_golden.js with --keep and name the folder in PROW_GOLDEN_KEEP";
            Assert.Fail(what + ": not the file the page saved - " + bytes.Length + " bytes here, " + want.GetInt("bytes") + " there; " + where);
        }

        private static void None(List<string> wrong, int atLeast, int tried)
        {
            Assert.True(wrong.Count == 0, wrong.Count + " of " + tried + " differ:\n" + string.Join("\n", wrong.Take(20)));
            Assert.True(tried >= atLeast, "only " + tried + " tried");
        }

        // ------------------------------------------------------------ the DXF files

        public static IEnumerable<object[]> DxfCases()
        {
            return Rows("dxf").Select(c => new object[] { c.GetStr("name") });
        }

        /// <summary>
        /// The options of a case, made the way the window makes them - in
        /// the order the script sets the page: a view picked, the list of
        /// views or the scope put back, an area dragged, a scale chosen or
        /// typed, a base point picked.
        /// </summary>
        private static ProwDxf.Options OptionsOf(JObj c, ProwBoard.Sheet sheet)
        {
            ProwDxf.Options o;
            string view = c.GetStr("view"), then = c.GetStr("then"), typed = c.GetStr("scale");
            if (view != null)
            {
                o = ProwDxf.ForView(sheet, sheet.Views.Single(v => v.Id == view));
                if (then == "whole") o.View = null;                               // the list of views back on "whole sheet": the box, the scale and the point stay
                if (then == "sheet") { o.View = null; o.Area = null; }            // the scope back on "whole sheet": the scale and the point stay
            }
            else o = ProwDxf.ForSheet(sheet);
            double[] area = Doubles(c.Get("area")), at = Doubles(c.Get("base"));
            if (area != null) { o.Area = ProwDxf.Area(area[0], area[1], area[2], area[3]); o.View = null; }
            if (c.GetBool("model")) o.Scale = ProwDxf.ModelScale(sheet.Info);
            if (typed != null) o.Scale = ProwDxf.Scale(typed);
            if (at != null)
            {
                double[] p = ProwDxf.BasePoint(sheet, at[0], at[1], Prow.D(c.Get("tol")), null);
                o.BaseX = p[0]; o.BaseY = p[1]; o.View = null;
            }
            o.CapHeight = c.GetStr("th") != "em";
            o.Off = Names(c.Get("off"));
            return o;
        }

        [Theory]
        [MemberData(nameof(DxfCases))]
        public void A_case_gives_the_file_the_page_saved(string name)
        {
            JObj c = Rows("dxf").Single(x => x.GetStr("name") == name);
            ProwBoard.Set set = SetOf(c.GetStr("sheet"));
            ProwBoard.Sheet sheet = set.Sheet(c.GetStr("sheet"));
            ProwDxf.Options o = OptionsOf(c, sheet);
            var choices = new ProwChoices();
            foreach (object i in c.GetArr("out")) choices.Set(sheet.Info.Id + "/" + Py.Str(i), false);
            foreach (object i in c.GetArr("in")) choices.Set(sheet.Info.Id + "/" + Py.Str(i), true);

            // the options are the ones the page worked out
            JObj po = c.GetObj("options");
            Assert.Equal(Bits(Prow.D(po.Get("scale"))), Bits(o.Scale));
            Assert.Equal(Bits(Prow.D(po.Get("bx"))), Bits(o.BaseX));
            Assert.Equal(Bits(Prow.D(po.Get("by"))), Bits(o.BaseY));
            Assert.Equal(BitsOf(Doubles(po.Get("area"))), BitsOf(o.Area));
            Assert.Equal(po.GetStr("th") == "cap", o.CapHeight);
            Assert.Equal(po.GetStr("view"), o.View ?? "");

            Assert.Equal(c.GetStr("file"), ProwDxf.FileName(sheet.Info, o));
            ProwDxf.Result r = ProwDxf.Build(set, sheet, o, choices);
            SameFile(name, c, Safe(name) + ".dxf", r.ToBytes());
            Assert.Equal(c.GetInt("entities"), r.Entities);
            Assert.Equal(c.GetInt("chars"), r.Dxf.Length);
        }

        [Fact]
        public void The_cases_cover_what_the_page_can_be_set_to()
        {
            List<JObj> all = Rows("dxf").ToList();
            Assert.True(all.Count >= 110, all.Count + " cases");
            // every sheet as it opens, and every view of every sheet
            foreach (JObj s in Rows("sheets"))
            {
                string id = s.GetStr("id");
                Assert.Contains(all, c => c.GetStr("via") == "sheet" && c.GetStr("sheet") == id);
                foreach (string v in s.GetArr("views").Cast<string>())
                    Assert.Contains(all, c => c.GetStr("via") == "view" && c.GetStr("view") == v && c.GetStr("then") == null);
            }
            Assert.Contains(all, c => c.Get("area") != null);
            Assert.Contains(all, c => c.Get("base") != null && Prow.D(c.Get("tol")) > 0);
            Assert.Contains(all, c => c.GetStr("scale") != null);
            Assert.Contains(all, c => c.GetBool("model"));
            Assert.Contains(all, c => c.GetStr("th") == "em");
            Assert.Contains(all, c => c.Get("off") != null && c.GetArr("off").Cast<string>().Any(l => l.StartsWith("MK-REGION-", StringComparison.Ordinal)));
            Assert.Contains(all, c => c.GetArr("out").Count > 0);
            Assert.Contains(all, c => c.GetArr("in").Count > 0);
            Assert.Contains(all, c => c.GetStr("then") == "whole");
            Assert.Contains(all, c => c.GetStr("then") == "sheet");
            Assert.Contains(all, c => c.GetInt("entities") == 0);
            // the kinds of entity, each in some file kept whole
            string kept = string.Concat(all.Where(c => c.GetStr("whole") != null).Select(c => File.ReadAllText(PageFile(c, null), Encoding.UTF8)));
            foreach (string entity in new[] { "LINE", "LWPOLYLINE", "CIRCLE", "ELLIPSE", "HATCH", "TEXT" })
                Assert.Contains("\n  0\n" + entity + "\n  5\n", kept);
        }

        [Fact]
        public void The_files_kept_whole_are_the_page_s()
        {
            int n = 0;
            foreach (JObj c in Rows("dxf").Concat(Rows("textlists")))
            {
                string whole = c.GetStr("whole");
                if (whole == null) continue;
                byte[] bytes = File.ReadAllBytes(PageFile(c, null));
                Assert.True(Sha(bytes) == c.GetStr("sha256") && bytes.Length == c.GetInt("bytes"),
                    whole + " is no longer the file of \"" + c.GetStr("name") + "\" (were its line ends changed on the way?)");
                n++;
            }
            Assert.Equal(4, n);
        }

        public static IEnumerable<object[]> AllSheetsCases()
        {
            return Rows("all_sheets").Select(c => new object[] { c.GetStr("name") });
        }

        [Theory]
        [MemberData(nameof(AllSheetsCases))]
        public void All_sheets_are_the_files_the_page_saved(string name)
        {
            JObj c = Rows("all_sheets").Single(x => x.GetStr("name") == name);
            var choices = new ProwChoices();
            Tick(choices, c.Get("out"), false);
            Tick(choices, c.Get("in"), true);
            List<ProwDxf.Named> files = ProwDxf.AllSheets(SetOf(c), choices, Names(c.Get("off")), c.GetStr("th") != "em");
            List<JObj> want = c.GetArr("files").Cast<JObj>().ToList();
            Assert.Equal(want.Select(f => f.GetStr("file")).ToList(), files.Select(f => f.Name).ToList());
            for (int i = 0; i < files.Count; i++)
                SameFile(name + ", " + files[i].Name, want[i], Safe(name) + "__" + Safe(files[i].Name), files[i].ToBytes());
            // several files went into one zip of this name; a single one was saved as it is
            Assert.Equal(c.GetStr("saved_as"), files.Count == 1 ? files[0].Name : ProwDxf.AllSheetsFile);
        }

        [Fact]
        public void All_sheets_as_the_page_opens_are_each_sheet_s_own_export()
        {
            List<ProwDxf.Named> files = ProwDxf.AllSheets(Board.Value, null, null);
            Assert.Equal(Board.Value.Sheets.Count(s => s.N > 0), files.Count);
            foreach (ProwDxf.Named f in files)
            {
                JObj c = Rows("dxf").Single(x => x.GetStr("via") == "sheet" && x.GetStr("file") == f.Name);
                SameFile(f.Name, c, Safe(c.GetStr("name")) + ".dxf", f.ToBytes());
            }
        }

        [Fact]
        public void A_file_without_entities_is_the_template_with_its_seed_moved_on()
        {
            ProwBoard.Set set = Board.Value;
            ProwBoard.Sheet sheet = set.Sheet("S-0010");                           // a sheet without markups
            ProwDxf.Result r = ProwDxf.Build(set, sheet, ProwDxf.ForSheet(sheet), null);
            Assert.Equal(0, r.Entities);
            // what the page says then, instead of saving
            Assert.Equal("Nothing to export — every layer is switched off or the area is empty.", ProwDxf.NothingToExport);
            Assert.Equal("5B", set.Template.Seed);
            Assert.Contains("$HANDSEED\n  5\n5B\n", set.Template.Dxf);
            Assert.Equal(set.Template.Dxf.Replace("$HANDSEED\n  5\n5B\n", "$HANDSEED\n  5\n6B\n"), r.Dxf);
        }

        [Fact]
        public void Every_entity_takes_the_next_handle_and_the_seed_ends_sixteen_past_the_last()
        {
            ProwBoard.Set set = Board.Value;
            ProwBoard.Sheet sheet = set.Sheet("S-0011");
            ProwDxf.Result r = ProwDxf.Build(set, sheet, ProwDxf.ForView(sheet, sheet.Views.Single(v => v.Id == "S-0011-V7")), null);
            // the entities are what the page puts into the template's empty section of that name, each owned by the model space ("17")
            Assert.Contains("  2\nENTITIES\n  0\nENDSEC\n", set.Template.Dxf);
            Assert.Equal("17", set.Template.ModelSpace);
            int from = r.Dxf.IndexOf("  2\nENTITIES\n", StringComparison.Ordinal) + "  2\nENTITIES\n".Length;
            string entities = r.Dxf.Substring(from, r.Dxf.IndexOf("  0\nENDSEC\n", from, StringComparison.Ordinal) - from);
            List<string> handles = Regex.Matches(entities, "(?:^|\n)  0\n[A-Z]+\n  5\n([0-9A-F]+)\n330\n17\n100\nAcDbEntity\n").Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(r.Entities, handles.Count);
            Assert.True(r.Entities >= 10, r.Entities + " entities");
            Assert.Equal(Enumerable.Range(0x5B, r.Entities).Select(h => h.ToString("X")).ToList(), handles);
            Assert.Contains("$HANDSEED\n  5\n" + (0x5B + r.Entities + 16).ToString("X") + "\n", r.Dxf);
        }

        // ------------------------------------------------------------ the list of texts

        public static IEnumerable<object[]> TextLists()
        {
            return Rows("textlists").Select(c => new object[] { c.GetStr("name") });
        }

        [Theory]
        [MemberData(nameof(TextLists))]
        public void The_list_of_texts_is_the_file_the_page_saved(string name)
        {
            JObj c = Rows("textlists").Single(x => x.GetStr("name") == name);
            var choices = new ProwChoices();
            Tick(choices, c.Get("out"), false);
            Tick(choices, c.Get("in"), true);
            string text = ProwExport.TextList(SetOf(c), choices, Names(c.Get("off")));
            Assert.Equal(ProwExport.TextListFile, c.GetStr("file"));
            Assert.Equal('\ufeff', text[0]);
            byte[] bytes = ProwExport.Bytes(text);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
            Assert.NotEqual((byte)0xEF, bytes[3]);                                 // one mark, not two
            SameFile(name, c, Safe(name) + ".csv", bytes);
            Assert.Equal(c.GetInt("rows"), text.Split(new[] { "\r\n" }, StringSplitOptions.None).Length);
        }

        [Fact]
        public void The_list_of_texts_starts_with_its_header_and_quotes_what_needs_it()
        {
            string text = ProwExport.TextList(_madeUp.Set, null, null);
            string[] rows = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
            Assert.Equal("\ufeffsheet,item,kind,layer,text,x_mm,y_mm,rotation_deg,font_pt,colour,in_dxf,author,date", rows[0]);
            Assert.False(text.EndsWith("\n", StringComparison.Ordinal));           // no line end after the last row
            // a comma, a quotation mark or a line feed puts a cell in quotation marks, with every mark in it doubled
            Assert.Contains(rows, r => r.Contains(",\"say \"\"hi\"\", twice\","));
            Assert.Contains("\"line one\nline two\"", text);
        }

        // ------------------------------------------------------------ a sheet as the page reads it

        [Fact]
        public void A_sheet_is_read_as_the_page_reads_it()
        {
            int sheets = 0;
            foreach (JObj s in Rows("sheets"))
            {
                string id = s.GetStr("id");
                ProwBoard.Sheet sheet = SetOf(id).Sheet(id);
                Assert.Equal(s.GetInt("items"), sheet.Items.Count);
                Assert.Equal(s.GetArr("views").Cast<string>().ToList(), sheet.Views.Select(v => v.Id).ToList());
                // the kinds of filled region, which are layers of their own
                Assert.Equal(s.GetArr("regions").Cast<string>().ToList(), sheet.Regions);
                // which markups only hide what is under them
                string mask = string.Concat(sheet.Items.Select(it => it.OnlyMask ? "1" : "0"));
                if (s.Get("only_mask") != null) Assert.Equal(s.GetStr("only_mask"), mask);
                Assert.True(Sha(Encoding.ASCII.GetBytes(mask)) == s.GetStr("only_mask_sha256"), id + ": not the page's \"only a mask\"");
                // what the page calls each markup
                List<string> labels = sheet.Items.Select(it => it.Label).ToList();
                if (s.Get("labels") != null) Assert.Equal(s.GetArr("labels").Cast<string>().ToList(), labels);
                byte[] bytes = new UTF8Encoding(false).GetBytes(string.Join("\n", labels));
                Assert.True(bytes.Length == s.GetInt("labels_bytes") && Sha(bytes) == s.GetStr("labels_sha256"), id + ": not the page's labels");
                sheets++;
            }
            Assert.Equal(11, sheets);
        }

        // ------------------------------------------------------------ base points, scales, names

        [Fact]
        public void A_base_point_snaps_where_the_page_s_does()
        {
            int snapped = 0, tried = 0;
            foreach (JObj s in Rows("snaps"))
            {
                string id = s.GetStr("sheet");
                double x = Prow.D(s.Get("x")), y = Prow.D(s.Get("y"));
                double[] p = ProwDxf.BasePoint(SetOf(id).Sheet(id), x, y, Prow.D(s.Get("tol")), Names(s.Get("hidden")));
                Assert.True(BitsOf(Doubles(s.Get("to"))) == BitsOf(p), s + " gives " + Js.Str(p[0]) + ", " + Js.Str(p[1]));
                if (p[0] != x || p[1] != y) snapped++;
                tried++;
            }
            Assert.True(tried >= 25 && snapped >= 8, tried + " clicks, " + snapped + " snapped");
        }

        [Fact]
        public void A_typed_scale_is_what_the_page_makes_of_it()
        {
            var wrong = new List<string>();
            int tried = 0;
            foreach (JArr row in Table("scales"))
            {
                // what was typed into "model scale", what the page then holds
                string typed = (string)row[0];
                double scale = ProwDxf.Scale(typed);
                if (Bits(scale) != (string)row[1]) wrong.Add("\"" + typed + "\": " + Js.Str(scale) + ", the page " + Js.Str(FromBits((string)row[1])));
                tried++;
            }
            None(wrong, 90, tried);
        }

        [Theory]
        [InlineData("20", 20.0)]
        [InlineData("2.5", 2.5)]
        [InlineData("2e1", 20.0)]
        [InlineData("007", 7.0)]
        [InlineData("5.e3", 5000.0)]
        [InlineData("33.337", 33.337)]
        // below 1, or no number: 1
        [InlineData("0.999", 1.0)]
        [InlineData(".5", 1.0)]
        [InlineData("-20", 1.0)]
        [InlineData("", 1.0)]
        [InlineData("twenty", 1.0)]
        // what a number box does not take as a number, though Number() would
        [InlineData("20.", 1.0)]
        [InlineData("+20", 1.0)]
        [InlineData(" 20", 1.0)]
        [InlineData("0x10", 1.0)]
        [InlineData("Infinity", 1.0)]
        [InlineData("1e400", 1.0)]
        public void A_scale_is_typed_as_into_the_page_s_number_box(string typed, double scale)
        {
            Assert.Equal(scale, ProwDxf.Scale(typed));
        }

        [Fact]
        public void The_model_scale_starts_at_the_sheet_s_own()
        {
            Assert.Equal(20.0, ProwDxf.ModelScale(Board.Value.Sheet("S-0031").Info));
            Assert.Equal(1.0, ProwDxf.ModelScale(Board.Value.Sheet("S-0015").Info));      // not calibrated
            Assert.Equal(1.0, ProwDxf.ModelScale(null));
            Assert.Equal(1.0, ProwDxf.Scale(0));
            Assert.Equal(1.0, ProwDxf.Scale(double.NaN));
            Assert.Equal(1.0, ProwDxf.Scale(0.25));
            Assert.Equal(1.0, ProwDxf.Scale(-50));
            Assert.Equal(50.0, ProwDxf.Scale(50));
        }

        [Fact]
        public void A_file_is_named_as_the_page_names_it()
        {
            ProwBoard.SheetInfo info = Board.Value.Sheet("S-0031").Info;
            int tried = 0;
            foreach (JArr row in Table("names"))
            {
                // scale, view, an area or not, the page's fname()
                var o = new ProwDxf.Options { Scale = Prow.D(row[0]), View = (string)row[1], Area = (bool)row[2] ? new double[] { 0, 0, 1, 1 } : null };
                Assert.Equal((string)row[3], ProwDxf.FileName(info, o));
                tried++;
            }
            Assert.True(tried >= 30, tried + " names");
        }

        [Theory]
        [InlineData(1.0, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_sheet-1-1.dxf")]
        [InlineData(1.0, null, true, "HTR-GHD-PR-BD-DR-S-0031_markups_sheet-1-1_area.dxf")]
        [InlineData(20.0, "", false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-20.dxf")]
        [InlineData(20.0, null, true, "HTR-GHD-PR-BD-DR-S-0031_markups_1-20_area.dxf")]
        // a view gives its name without the sheet's, and no "_area"
        [InlineData(20.0, "S-0031-V2", true, "HTR-GHD-PR-BD-DR-S-0031_markups_V2_1-20.dxf")]
        [InlineData(1.0, "S-0031-V2", true, "HTR-GHD-PR-BD-DR-S-0031_markups_V2_sheet-1-1.dxf")]
        [InlineData(113.32, "S-0015-P11", true, "HTR-GHD-PR-BD-DR-S-0031_markups_P11_1-113.32.dxf")]
        [InlineData(20.0, "ODD-VIEW", false, "HTR-GHD-PR-BD-DR-S-0031_markups_ODD-VIEW_1-20.dxf")]
        [InlineData(20.0, "S-0031-S-0032-V1", true, "HTR-GHD-PR-BD-DR-S-0031_markups_S-0032-V1_1-20.dxf")]
        // the scale to two decimals, rounded on what the number really is, and no zeros at the end
        [InlineData(2.5, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-2.5.dxf")]
        [InlineData(33.337, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-33.34.dxf")]
        [InlineData(8.345, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-8.35.dxf")]
        [InlineData(2.675, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-2.67.dxf")]
        [InlineData(1.005, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-1.dxf")]
        [InlineData(12345.678, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-12345.68.dxf")]
        [InlineData(1e21, null, false, "HTR-GHD-PR-BD-DR-S-0031_markups_1-1e+21.dxf")]
        public void A_file_name_says_the_sheet_the_view_and_the_scale(double scale, string view, bool area, string name)
        {
            var o = new ProwDxf.Options { Scale = scale, View = view, Area = area ? new double[] { 0, 0, 1, 1 } : null };
            Assert.Equal(name, ProwDxf.FileName(Board.Value.Sheet("S-0031").Info, o));
        }

        // ------------------------------------------------------------ numbers, held to the browser

        [Fact]
        public void Numbers_are_written_as_the_browser_writes_them()
        {
            JObj n = Gold.Value.GetObj("numbers");
            var wrong = new List<string>();
            int tried = 0;
            foreach (JArr row in n.GetArr("numbers").Cast<JArr>())
            {
                // bits, String(x), toFixed(0), (1), (2), (3), (4), the page's n4(x), Math.round(x)
                double x = FromBits((string)row[0]);
                Action<string, string, object> same = (what, got, want) =>
                {
                    if (got != (string)want) wrong.Add(what + " of " + row[0] + " (" + row[1] + "): " + got + ", the browser " + want);
                };
                same("String", Js.Str(x), row[1]);
                for (int d = 0; d <= 4; d++) same("toFixed(" + d + ")", Js.ToFixed(x, d), row[2 + d]);
                same("n4", ProwDxf.N4(x), row[7]);
                same("Math.round", Bits(Js.Round(x)), row[8]);
                tried++;
            }
            None(wrong, 600, tried);
        }

        [Fact]
        public void Text_is_read_as_the_browser_reads_it()
        {
            var wrong = new List<string>();
            int tried = 0;
            foreach (JArr row in Table("strings"))
            {
                // text, Number(text), parseInt(text, 16)
                string text = (string)row[0];
                if (Bits(Js.Number(text)) != (string)row[1])
                    wrong.Add("Number(\"" + text + "\"): " + Js.Str(Js.Number(text)) + ", the browser " + Js.Str(FromBits((string)row[1])));
                if (Bits(Js.ParseHex(text)) != (string)row[2])
                    wrong.Add("parseInt(\"" + text + "\", 16): " + Js.Str(Js.ParseHex(text)) + ", the browser " + Js.Str(FromBits((string)row[2])));
                tried++;
            }
            None(wrong, 100, tried);
        }

        [Fact]
        public void Lengths_and_angles_are_calculated_as_the_browser_calculates_them()
        {
            JObj n = Gold.Value.GetObj("numbers");
            Assert.Equal(n.GetStr("pt"), Bits(ProwBoard.PT));
            Assert.Equal(n.GetStr("pi"), Bits(Math.PI));
            Assert.Equal(n.GetStr("two_pi"), Bits(2 * Math.PI));
            Assert.Equal(n.GetStr("sqrt2"), Bits(Math.Sqrt(2.0)));
            var wrong = new List<string>();
            int tried = 0;
            foreach (JArr row in n.GetArr("pairs").Cast<JArr>())
            {
                // a, b, Math.hypot(a, b), Math.atan2(a, b)
                double a = FromBits((string)row[0]), b = FromBits((string)row[1]);
                if (Bits(Js.Hypot(a, b)) != (string)row[2]) wrong.Add("hypot(" + Js.Str(a) + ", " + Js.Str(b) + "): " + Bits(Js.Hypot(a, b)) + ", the browser " + row[2]);
                if (Bits(Js.Atan2(a, b)) != (string)row[3]) wrong.Add("atan2(" + Js.Str(a) + ", " + Js.Str(b) + "): " + Bits(Js.Atan2(a, b)) + ", the browser " + row[3]);
                tried++;
            }
            None(wrong, 500, tried);
        }

        [Fact]
        public void An_angle_made_to_lie_half_way_between_two_doubles_is_the_nearest_one_where_the_browser_gives_the_other()
        {
            // The one known difference from the browser (Js.cs, at Math.atan2, says why it cannot be followed): these
            // pairs were made so that the angle lies within 2^-105 of half-way between two doubles. The browser's
            // answer is the farther of the two, the port's the nearer - one step apart. Should the browser's ever
            // change, the golden file will say so here.
            int tried = 0;
            foreach (JArr row in Gold.Value.GetObj("numbers").GetArr("slips").Cast<JArr>())
            {
                // y, x, the browser's Math.atan2(y, x)
                double y = FromBits((string)row[0]), x = FromBits((string)row[1]);
                long browser = unchecked((long)Convert.ToUInt64((string)row[2], 16)), here = BitConverter.DoubleToInt64Bits(Js.Atan2(y, x));
                Assert.True(Math.Abs(browser - here) == 1, "atan2(" + Js.Str(y) + ", " + Js.Str(x) + "): " + here.ToString("x16") + ", the browser " + row[2]);
                tried++;
            }
            Assert.Equal(8, tried);
        }

        // Many more numbers, made here by the same few steps as in tools/prow/dxf_golden.js (bulkInPage) and
        // held by one SHA-256 for every block of them. Change the two together.

        private static readonly double[] P10 =
        {
            1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
        };

        private static readonly double[] BulkScales = { 1, 20, 50, 113.32 };

        private static uint Next(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return s;
        }

        /// <summary>Any double that is a number: the bits as they come, less the ones that say "not a number".</summary>
        private static double Any(uint hi, uint lo)
        {
            if (((hi >> 20) & 0x7ff) == 0x7ff) hi &= 0xBFFFFFFFu;
            return BitConverter.Int64BitsToDouble(unchecked((long)(((ulong)hi << 32) | lo)));
        }

        private static double BulkNumber(int i, ref uint s)
        {
            uint a = Next(ref s), b = Next(ref s), c = Next(ref s);
            switch (i % 4)
            {
                case 0:
                    return Any(a, b);
                case 1:
                {
                    // a short decimal on a rounding edge
                    int d = 1 + (int)(b % 5);
                    double k = (a % 3000) * P10[d] + c % (uint)P10[d];
                    double x = (k + 0.5) / P10[d];
                    return c >= 2147483648u ? -x : x;
                }
                case 2:
                {
                    // any size the exports could meet
                    double m = a + b / 4294967296.0;
                    int e = (int)(c % 25) - 12;
                    return e >= 0 ? m * P10[e] : m / P10[-e];
                }
                default:
                    // a place on a sheet, in millimetres at a scale: (x - bx) * k
                    return ((a % 240000) / 100.0 - (c % 240000) / 100.0) * (ProwBoard.PT * BulkScales[b % 4]);
            }
        }

        private static void BulkPair(int i, ref uint s, out double y, out double x)
        {
            uint a = Next(ref s), b = Next(ref s), c = Next(ref s), d = Next(ref s);
            switch (i % 8)
            {
                case 0:
                    y = Any(a, b); x = Any(c, d); break;
                case 1:
                case 5:
                    // directions as the data writes them
                    y = ((double)(a % 20001) - 10000) / 10000; x = ((double)(b % 20001) - 10000) / 10000; break;
                case 2:
                case 6:
                    // from one place on a sheet to another
                    y = ((double)(a % 480001) - 240000) / 100; x = ((double)(b % 480001) - 240000) / 100; break;
                case 3:
                    y = (a - 2147483648.0) / P10[c % 16]; x = (b - 2147483648.0) / P10[d % 16]; break;
                case 4:
                    y = ((double)(a % 2001) - 1000) / P10[c % 8]; x = ((double)(b % 2001) - 1000) / 1000; break;
                default:
                    y = ((double)(a % 2001) - 1000) / 1000; x = ((double)(b % 2001) - 1000) / P10[c % 8]; break;
            }
        }

        /// <summary>The blocks' hashes; and where the first line differs, when a --keep run left the browser's lines.</summary>
        private static void SameBlocks(string what, List<string> lines, int block, JArr hashes, string keptAs)
        {
            var wrong = new List<int>();
            int blocks = (lines.Count + block - 1) / block;
            Assert.Equal(hashes.Count, blocks);
            for (int b = 0; b < blocks; b++)
            {
                string text = string.Join("\n", lines.Skip(b * block).Take(block));
                if (Sha(Encoding.ASCII.GetBytes(text)) != (string)hashes[b]) wrong.Add(b);
            }
            if (wrong.Count == 0) return;
            string keep = Environment.GetEnvironmentVariable("PROW_GOLDEN_KEEP");
            string file = string.IsNullOrEmpty(keep) ? null : Path.Combine(keep, keptAs);
            string where = file != null && File.Exists(file)
                ? FirstDifference(File.ReadAllText(file, Encoding.ASCII), string.Join("\n", lines) + "\n")
                : "run tools/prow/dxf_golden.js with --keep and name the folder in PROW_GOLDEN_KEEP to see the lines";
            Assert.Fail(what + ": " + wrong.Count + " of " + blocks + " blocks of " + block + " differ from the browser's, the first one block " + wrong[0] + "; " + where);
        }

        [Fact]
        public void Thousands_more_numbers_are_written_as_the_browser_writes_them()
        {
            JObj bulk = Gold.Value.GetObj("bulk");
            int count = bulk.GetInt("numbers");
            var lines = new List<string>(count);
            uint s = 0x1234abcd;
            for (int i = 0; i < count; i++)
            {
                double x = BulkNumber(i, ref s);
                lines.Add(string.Join(" ", Bits(x), Js.Str(x), Js.ToFixed(x, 0), Js.ToFixed(x, 1), Js.ToFixed(x, 2), Js.ToFixed(x, 3), Js.ToFixed(x, 4),
                                      ProwDxf.N4(x), Bits(Js.Round(x))));
            }
            Assert.True(count >= 20000, count + " numbers");
            SameBlocks("numbers", lines, bulk.GetInt("block"), bulk.GetArr("numbers_sha256"), "bulk-numbers.txt");
        }

        [Fact]
        public void Thousands_more_lengths_and_angles_are_the_browser_s()
        {
            JObj bulk = Gold.Value.GetObj("bulk");
            int count = bulk.GetInt("pairs");
            var lines = new List<string>(count);
            uint s = 0x0badf00d;
            for (int i = 0; i < count; i++)
            {
                double y, x;
                BulkPair(i, ref s, out y, out x);
                lines.Add(string.Join(" ", Bits(y), Bits(x), Bits(Js.Atan2(y, x)), Bits(Js.Hypot(y, x))));
            }
            Assert.True(count >= 20000, count + " pairs");
            SameBlocks("pairs", lines, bulk.GetInt("block"), bulk.GetArr("pairs_sha256"), "bulk-pairs.txt");
        }

        [Fact]
        public void Upper_case_and_white_space_are_the_browser_s()
        {
            // every character whose upper case holds one of the letters A to Z, a to z aside: character, its upper case
            var upper = new Dictionary<char, string>();
            foreach (JArr row in Table("upper"))
                upper[(char)Convert.ToInt32((string)row[0], 16)] = string.Concat(((string)row[1]).Split(' ').Select(h => char.ConvertFromUtf32(Convert.ToInt32(h, 16))));
            Assert.Equal(17, upper.Count);
            // what trim() takes off and \s is
            var space = new HashSet<char>(Gold.Value.GetStr("space").Split(' ').Select(h => (char)Convert.ToInt32(h, 16)));
            Assert.Equal(25, space.Count);
            var wrong = new List<string>();
            for (int c = 0; c < 65536; c++)
            {
                char ch = (char)c;
                string one = ch.ToString(), want;
                if (ch >= 'a' && ch <= 'z') want = ((char)(c - 32)).ToString();
                else if (!upper.TryGetValue(ch, out want)) want = one;
                if (Js.UpperLetters(one) != want) wrong.Add("upper case of U+" + c.ToString("X4"));
                if (Js.IsSpace(ch) != space.Contains(ch)) wrong.Add("white space U+" + c.ToString("X4"));
                if ((Js.Trim("a" + one + "b" + one).Length == 3) != space.Contains(ch)) wrong.Add("trim of U+" + c.ToString("X4"));
            }
            None(wrong, 65536, 65536);
        }

        // ------------------------------------------------------------ numbers, by hand

        [Theory]
        // a tie goes up - away from nothing, whichever side of it
        [InlineData(0.5, 0, "1")]
        [InlineData(1.5, 0, "2")]
        [InlineData(2.5, 0, "3")]
        [InlineData(-0.5, 0, "-1")]
        [InlineData(-2.5, 0, "-3")]
        [InlineData(0.25, 1, "0.3")]
        [InlineData(0.125, 2, "0.13")]
        [InlineData(4294967296.5, 0, "4294967297")]
        // what looks like a tie is rounded on what the number really is
        [InlineData(1.005, 2, "1.00")]
        [InlineData(8.345, 2, "8.35")]
        [InlineData(2.675, 2, "2.67")]
        [InlineData(1.45, 1, "1.4")]
        [InlineData(4.35, 1, "4.3")]
        [InlineData(0.15, 1, "0.1")]
        [InlineData(0.35, 1, "0.3")]
        [InlineData(0.045, 2, "0.04")]
        [InlineData(0.055, 2, "0.06")]
        [InlineData(0.00005, 4, "0.0001")]
        [InlineData(0.00015, 4, "0.0001")]
        [InlineData(0.00025, 4, "0.0003")]
        [InlineData(0.00035, 4, "0.0003")]
        // what rounds to nothing from below keeps its sign; nothing itself has none
        [InlineData(-0.00001, 4, "-0.0000")]
        [InlineData(-0.00004999, 4, "-0.0000")]
        [InlineData(-0.00005, 4, "-0.0001")]
        [InlineData(-0.00001, 0, "-0")]
        [InlineData(-0.0, 2, "0.00")]
        [InlineData(0.0, 0, "0")]
        // carried all the way up
        [InlineData(0.999995, 4, "1.0000")]
        [InlineData(9.99995, 4, "10.0000")]
        [InlineData(359.99995, 4, "360.0000")]
        [InlineData(999999999.99995, 4, "1000000000.0000")]
        // large and tiny
        [InlineData(1e20, 2, "100000000000000000000.00")]
        [InlineData(123456789012345680000.0, 0, "123456789012345683968")]
        [InlineData(72057594037927940.0, 1, "72057594037927936.0")]
        [InlineData(1e21, 2, "1e+21")]
        [InlineData(-1e21, 4, "-1e+21")]
        [InlineData(1.7976931348623157e308, 4, "1.7976931348623157e+308")]
        [InlineData(1e-7, 4, "0.0000")]
        [InlineData(5e-324, 4, "0.0000")]
        [InlineData(2.2250738585072014e-308, 0, "0")]
        [InlineData(123456789.12345678, 4, "123456789.1235")]
        [InlineData(double.NaN, 2, "NaN")]
        [InlineData(double.PositiveInfinity, 2, "Infinity")]
        [InlineData(double.NegativeInfinity, 2, "-Infinity")]
        public void ToFixed_rounds_as_JavaScript_does(double x, int digits, string text)
        {
            Assert.Equal(text, Js.ToFixed(x, digits));
        }

        [Theory]
        // what the page prints as it is: a font size, a dash length, a colour's number, a scale in a file name
        [InlineData(8.5, "8.5")]
        [InlineData(9.94, "9.94")]
        [InlineData(17.01, "17.01")]
        [InlineData(113.32, "113.32")]
        [InlineData(100.0, "100")]
        [InlineData(16711680.0, "16711680")]
        [InlineData(33554559.0, "33554559")]
        [InlineData(-123.456, "-123.456")]
        [InlineData(0.0, "0")]
        // the shortest digits that read back as the same number
        [InlineData(0.1, "0.1")]
        [InlineData(0.1 + 0.2, "0.30000000000000004")]
        [InlineData(1 - 0.9, "0.09999999999999998")]
        [InlineData(2.0 / 3, "0.6666666666666666")]
        [InlineData(25.4 / 72, "0.35277777777777775")]
        [InlineData(1.0000000000000002, "1.0000000000000002")]
        [InlineData(0.9999999999999999, "0.9999999999999999")]
        [InlineData(2.4999999999999996, "2.4999999999999996")]
        [InlineData(123456789.12345678, "123456789.12345678")]
        // whole numbers in full below 1e21, an exponent from there on and below 1e-6
        [InlineData(9007199254740992.0, "9007199254740992")]
        [InlineData(9007199254740994.0, "9007199254740994")]
        [InlineData(72057594037927940.0, "72057594037927940")]
        [InlineData(1e20, "100000000000000000000")]
        [InlineData(123456789012345680000.0, "123456789012345680000")]
        [InlineData(1e21, "1e+21")]
        [InlineData(1.5e21, "1.5e+21")]
        [InlineData(8.41e21, "8.41e+21")]
        [InlineData(-1e21, "-1e+21")]
        [InlineData(1e300, "1e+300")]
        [InlineData(1.7976931348623157e308, "1.7976931348623157e+308")]
        [InlineData(0.000001, "0.000001")]
        [InlineData(0.000001234, "0.000001234")]
        [InlineData(1e-7, "1e-7")]
        [InlineData(1.23e-18, "1.23e-18")]
        [InlineData(1e-10, "1e-10")]
        [InlineData(2.2250738585072014e-308, "2.2250738585072014e-308")]
        [InlineData(5e-324, "5e-324")]
        [InlineData(double.NaN, "NaN")]
        [InlineData(double.PositiveInfinity, "Infinity")]
        [InlineData(double.NegativeInfinity, "-Infinity")]
        public void A_number_is_written_as_JavaScript_writes_it(double x, string text)
        {
            Assert.Equal(text, Js.Str(x));
        }

        [Theory]
        // four decimals, without the zeros at the end
        [InlineData(12.5, "12.5")]
        [InlineData(100.0, "100")]
        [InlineData(1.0 / 3, "0.3333")]
        [InlineData(2.0 / 3, "0.6667")]
        [InlineData(6.283185307179586, "6.2832")]
        [InlineData(0.00005, "0.0001")]
        [InlineData(0.00025, "0.0003")]
        [InlineData(359.99995, "360")]
        [InlineData(0.99995, "1")]
        [InlineData(1000000000.00005, "1000000000")]
        [InlineData(0.0, "0")]
        [InlineData(1e-7, "0")]
        // nothing reached from below is "-0", as the page wrote it
        [InlineData(-0.00001, "-0")]
        [InlineData(-0.00004999, "-0")]
        [InlineData(-0.00005, "-0.0001")]
        // too large for decimals, and what is no number
        [InlineData(1e20, "100000000000000000000")]
        [InlineData(1e21, "1e+21")]
        [InlineData(double.NaN, "NaN")]
        [InlineData(double.PositiveInfinity, "Infinity")]
        public void N4_is_the_page_s_four_decimals(double x, string text)
        {
            Assert.Equal(text, ProwDxf.N4(x));
        }

        [Fact]
        public void Minus_nought_is_written_as_nought()
        {
            // String(-0) is "0", and so is what toFixed makes of it: only what rounds to nothing from below keeps a sign
            Assert.Equal("0", Js.Str(-0.0));
            Assert.Equal("0", ProwDxf.N4(-0.0));
            Assert.Equal("0.00", Js.ToFixed(-0.0, 2));
            Assert.Equal("-0.00", Js.ToFixed(-0.001, 2));
            Assert.Equal("-0", ProwDxf.N4(-0.00001));
        }

        [Theory]
        // Math.round: the nearest whole number, a tie upwards
        [InlineData(0.5, 1.0)]
        [InlineData(1.5, 2.0)]
        [InlineData(2.5, 3.0)]
        [InlineData(-1.5, -1.0)]
        [InlineData(-2.5, -2.0)]
        [InlineData(0.49999999999999994, 0.0)]
        [InlineData(2.4999999999999996, 2.0)]
        [InlineData(4294967296.5, 4294967297.0)]
        [InlineData(9007199254740993.0, 9007199254740992.0)]          // the number itself is 2^53
        [InlineData(123456.7, 123457.0)]
        public void Round_is_Math_round(double x, double rounded)
        {
            Assert.Equal(Bits(rounded), Bits(Js.Round(x)));
        }

        [Fact]
        public void Round_keeps_the_sign_of_what_rounds_to_nothing()
        {
            Assert.Equal("8000000000000000", Bits(Js.Round(-0.5)));
            Assert.Equal("8000000000000000", Bits(Js.Round(-0.2)));
            Assert.Equal("8000000000000000", Bits(Js.Round(-0.0)));
            Assert.Equal("0000000000000000", Bits(Js.Round(0.2)));
        }

        [Theory]
        [InlineData("12", 12.0)]
        [InlineData(" 12 ", 12.0)]
        [InlineData("\u00a012\ufeff", 12.0)]
        [InlineData("", 0.0)]
        [InlineData("  ", 0.0)]
        [InlineData(".5", 0.5)]
        [InlineData("5.", 5.0)]
        [InlineData("-.5", -0.5)]
        [InlineData("1e3", 1000.0)]
        [InlineData("0x1F", 31.0)]
        [InlineData("0b101", 5.0)]
        [InlineData("0o17", 15.0)]
        [InlineData("Infinity", double.PositiveInfinity)]
        [InlineData("-Infinity", double.NegativeInfinity)]
        [InlineData("1e400", double.PositiveInfinity)]
        [InlineData("1e-400", 0.0)]
        [InlineData("9007199254740993", 9007199254740992.0)]
        [InlineData("0.30000000000000004", 0.30000000000000004)]
        [InlineData("1.7976931348623157e308", 1.7976931348623157e308)]
        [InlineData("4.9e-324", 5e-324)]
        [InlineData("12px", double.NaN)]
        [InlineData("1e", double.NaN)]
        [InlineData("1,5", double.NaN)]
        [InlineData("- 5", double.NaN)]
        [InlineData("-0x10", double.NaN)]
        [InlineData("infinity", double.NaN)]
        [InlineData("\u200b12", double.NaN)]                           // not white space to JavaScript
        public void Number_reads_text_as_JavaScript_does(string text, double number)
        {
            Assert.Equal(Bits(number), Bits(Js.Number(text)));
        }

        [Fact]
        public void Text_is_trimmed_and_put_in_upper_case_as_JavaScript_does()
        {
            Assert.Equal("ab c", Js.Trim("\ufeff\u00a0 ab c\u2029\t\r\n"));
            Assert.Equal("\u0085x\u200b", Js.Trim("\u0085x\u200b"));               // no white space to JavaScript, though .NET trims the first
            Assert.Equal("", Js.Trim(" \u3000\u2003"));
            Assert.Null(Js.Trim(null));
            Assert.Equal("STRASSE, IN SITU CONC", Js.UpperLetters("Stra\u00dfe, \u0131n s\u0131tu conc"));
            Assert.Equal("FINSUL WOOL", Js.UpperLetters("\ufb01nsul wool"));
            Assert.Equal("\u00e9T\u00e9", Js.UpperLetters("\u00e9t\u00e9"));        // only as far as A to Z go: the page asks for plain words
            Assert.Null(Js.UpperLetters(null));
        }

        // ------------------------------------------------------------ what the port relies on in the data

        [Fact]
        public void What_goes_in_is_decided_as_the_page_decides_it()
        {
            // the page's included(): const o = (S.ovr[id] || {})[it.nm || it.i];
            //                        if (o === 'x') return false; if (o === 'i') return it.cat !== 'image'; return !it.ex && !it.sup;
            Func<string, string, ProwBoard.Item> item = (cat, more) => ProwBoard.ReadSheet((JArr)Json.Parse(
                "[{\"type\":\"sheet\",\"id\":\"S-1\",\"w\":10,\"h\":10}," +
                "{\"type\":\"item\",\"i\":4,\"cat\":\"" + cat + "\",\"bb\":[0,0,1,1],\"g\":[],\"tx\":[]" + more + "}]")).Items[0];
            var none = new ProwChoices();
            Assert.Equal("S-1/4", item("line", "").Id);
            Assert.True(ProwBoard.Included(item("line", ""), null));
            Assert.True(ProwBoard.Included(item("line", ""), none));
            Assert.False(ProwBoard.Included(item("line", ",\"ex\":\"a copy\""), none));
            Assert.False(ProwBoard.Included(item("line", ",\"sup\":\"S-1/9\""), none));
            // what JavaScript takes as "no" is no reason, anything else is one
            foreach (string no in new[] { "\"\"", "0", "false", "null" })
            {
                Assert.True(ProwBoard.Included(item("line", ",\"ex\":" + no), none), "ex " + no);
                Assert.True(ProwBoard.Included(item("line", ",\"sup\":" + no), none), "sup " + no);
            }
            foreach (string yes in new[] { "\" \"", "1", "-0.5", "true", "{}", "[]" })
            {
                Assert.False(ProwBoard.Included(item("line", ",\"ex\":" + yes), none), "ex " + yes);
                Assert.False(ProwBoard.Included(item("line", ",\"sup\":" + yes), none), "sup " + yes);
            }
            // ticked off: never; ticked on: whatever the reason, unless it is a picture
            var off = new ProwChoices();
            off.Set("S-1/4", false);
            var on = new ProwChoices();
            on.Set("S-1/4", true);
            Assert.False(ProwBoard.Included(item("line", ""), off));
            Assert.True(ProwBoard.Included(item("line", ",\"ex\":\"a copy\",\"sup\":\"S-1/9\""), on));
            Assert.False(ProwBoard.Included(item("image", ""), on));
            Assert.True(ProwBoard.Included(item("image", ""), none));              // the rule lets it through; the DXF leaves pictures out itself
        }

        [Fact]
        public void No_two_markups_of_a_sheet_share_a_name()
        {
            // The page keeps its ticks by a markup's name in the PDF (it.nm || it.i), ProwChoices by its number on the
            // sheet. That is the same thing while the names of a sheet are all different.
            foreach (JObj s in Rows("sheets"))
            {
                string id = s.GetStr("id");
                ProwBoard.Sheet sheet = SetOf(id).Sheet(id);
                List<string> keys = sheet.Items.Select(it => string.IsNullOrEmpty(it.Name) ? it.I.ToString(CultureInfo.InvariantCulture) : it.Name).ToList();
                Assert.True(keys.Distinct(StringComparer.Ordinal).Count() == keys.Count, id + ": two markups share a name");
                Assert.Equal(Enumerable.Range(0, sheet.Items.Count).ToList(), sheet.Items.Select(it => it.I).ToList());
            }
        }

        /// <summary>The numbers of a JSON text as they are written, strings left out.</summary>
        private static IEnumerable<string> NumberLiterals(string json)
        {
            int i = 0, n = json.Length;
            while (i < n)
            {
                char c = json[i];
                if (c == '"')
                {
                    for (i++; i < n && json[i] != '"'; i++) if (json[i] == '\\') i++;
                    i++;
                }
                else if (c == '-' || (c >= '0' && c <= '9'))
                {
                    int j = i + 1;
                    while (j < n && "0123456789.eE+-".IndexOf(json[j]) >= 0) j++;
                    yield return json.Substring(i, j - i);
                    i = j;
                }
                else i++;
            }
        }

        [Fact]
        public void Every_number_of_the_data_is_read_as_the_browser_reads_it()
        {
            // A browser reads a decimal as the nearest double, always. .NET 8 does too; .NET Framework (Revit 2022 to
            // 2024) is a step off now and then, and ProwBoard puts that right through Js.OfDecimal15 - which can only
            // do so for decimals of fifteen digits or fewer. So: no number of the data is longer; Js.Number reads each
            // as this runtime does; and OfDecimal15 gives that double back from itself and from the doubles next to it.
            var files = Directory.GetFiles(Path.Combine(DataDir(), "data"), "*.json").ToList();
            files.Add(Path.Combine(GoldenDir(), "prow", MadeUpId + ".json"));
            var literals = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in files)
                foreach (string lit in NumberLiterals(File.ReadAllText(file, Encoding.UTF8))) literals.Add(lit);
            var wrong = new List<string>();
            foreach (string lit in literals)
            {
                string mantissa = lit.Split('e', 'E')[0].Replace("-", "").Replace(".", "").TrimStart('0');
                if (mantissa.Length > 15) { wrong.Add(lit + " has more than fifteen digits"); continue; }
                double x = Js.Number(lit);
                if (double.IsNaN(x) || double.IsInfinity(x)) { wrong.Add(lit + " is no number"); continue; }
                if (Bits(x) != Bits(double.Parse(lit, NumberStyles.Float, CultureInfo.InvariantCulture))) wrong.Add(lit + " is read differently by the runtime");
                if (Bits(Js.OfDecimal15(x)) != Bits(x)) wrong.Add(lit + " is changed");
                if (x == 0) continue;
                long bits = BitConverter.DoubleToInt64Bits(x);                     // one more or less is the next double away from or towards 0
                if (Bits(Js.OfDecimal15(BitConverter.Int64BitsToDouble(bits + 1))) != Bits(x)) wrong.Add(lit + " is not put right from one step above");
                if (Bits(Js.OfDecimal15(BitConverter.Int64BitsToDouble(bits - 1))) != Bits(x)) wrong.Add(lit + " is not put right from one step below");
            }
            None(wrong, 10000, literals.Count);
        }
    }
}
