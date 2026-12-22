using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - what the window (UI/ProwBridgeWindow) works out that
    /// needs no window: what a markup's state is called and why it stands as
    /// it does, what a tick by hand changes, which of its words a click
    /// copies, where the sheet is under the pointer, which markup a click
    /// hits and which corner it snaps to, what
    /// an export would hold, the rows of the register and the lines of a hatch
    /// swatch. Kept here so that it can be tested where no window can be
    /// opened.
    ///
    /// Sheets are in PDF points with y down, as ProwBoard has them.
    /// </summary>
    public static class ProwView
    {
        // ---------------------------------------------------------------- how a markup stands

        /// <summary>The states the legend lists, what is left first.</summary>
        public static readonly ProwMark[] Legend =
        {
            ProwMark.Left, ProwMark.Waiting, ProwMark.Failed, ProwMark.Done, ProwMark.Already, ProwMark.Out,
        };

        public static string MarkName(ProwMark m)
        {
            switch (m)
            {
                case ProwMark.Left: return "To draw";
                case ProwMark.Waiting: return "Waiting for its view";
                case ProwMark.Failed: return "Would not draw";
                case ProwMark.Done: return "Drawn";
                case ProwMark.Already: return "Already there";
                case ProwMark.Out: return "Left out";
                default: return "Nothing to draw";
            }
        }

        /// <summary>The colour a markup of that state is drawn in (#rrggbb).</summary>
        public static string MarkColour(ProwMark m)
        {
            switch (m)
            {
                case ProwMark.Left: return "#d1242f";
                case ProwMark.Waiting: return "#b7791f";
                case ProwMark.Failed: return "#8250df";
                case ProwMark.Done: return "#1a7f37";
                case ProwMark.Already: return "#0969da";
                case ProwMark.Out: return "#8c959f";
                default: return "#8a8f9c";
            }
        }

        /// <summary>Still to do: to draw, waiting for its view, or what Revit would not draw.</summary>
        public static bool IsLeft(ProwMark m)
        {
            return m == ProwMark.Left || m == ProwMark.Waiting || m == ProwMark.Failed;
        }

        /// <summary>Drawn, or to be: everything a build wants.</summary>
        public static bool IsWanted(ProwMark m)
        {
            return m != ProwMark.None && m != ProwMark.Out;
        }

        /// <summary>
        /// How many markups of a sheet stand in each state, counted as the
        /// status counts them: an arrow that is the leader of a note is not
        /// counted beside its note, and a white box that only hides what is
        /// under it counts like any other markup - Revit draws it.
        /// </summary>
        public static Dictionary<ProwMark, int> Counts(ProwBoard.Sheet sheet, ProwStatus st)
        {
            var n = new Dictionary<ProwMark, int>();
            foreach (ProwMark m in Legend) n[m] = 0;
            n[ProwMark.None] = 0;
            if (sheet == null || st == null) return n;
            foreach (ProwBoard.Item it in sheet.Items)
            {
                if (st.NoteOf.ContainsKey(it.Id)) continue;
                n[st.Of(it.Id)]++;
            }
            return n;
        }

        /// <summary>"1,095 of 1,854 markups drawn · 756 to go · 3 Revit would not draw".</summary>
        public static string Totals(ProwStatus st, bool hasModel)
        {
            if (st == null) return "";
            if (!hasModel) return N(st.Total) + " markups in the set";
            if (st.Total == 0) return "Nothing to draw";
            string s = N(st.Done) + " of " + N(st.Total) + " markups drawn";
            if (st.Left > 0) s += " \u00b7 " + N(st.Left) + " to go";
            if (st.Failed > 0) s += " \u00b7 " + N(st.Failed) + " Revit would not draw";
            if (st.Left == 0 && st.Failed == 0) s += " \u00b7 all done";
            return s;
        }

        private static string N(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }

        private static string F(double v, string format) { return v.ToString(format, CultureInfo.InvariantCulture); }

        // ---------------------------------------------------------------- rows

        /// <summary>What a view is called by its kind: "Plan", "Section", "Elevation", "Schedule", "Notes", "Detail".</summary>
        public static string KindName(string kind)
        {
            switch (kind ?? "")
            {
                case "plan": return "Plan";
                case "section": return "Section";
                case "elevation": return "Elevation";
                case "schedule": return "Schedule";
                case "notes": return "Notes";
                default: return "Detail";
            }
        }

        /// <summary>A row's heading: the view's title, or what the sheet's own row is.</summary>
        public static string RowTitle(ProwViewStatus row)
        {
            if (row == null) return "";
            return row.View == null ? "The sheet itself" : row.View.Title;
        }

        /// <summary>"Plan · 1:20 (titled 1:10)", "Detail", "Notes and lists outside every view".</summary>
        public static string RowKind(ProwViewStatus row)
        {
            if (row == null) return "";
            if (row.View == null) return "Notes, lists and tables outside every view";
            string s = (row.IsPart ? "Part of the " + KindName(row.View.Kind).ToLowerInvariant() : KindName(row.View.Kind));
            if (row.View.Scale.HasValue && row.View.Scale.Value >= 1) s += " \u00b7 " + row.View.ScaleText;
            return s;
        }

        /// <summary>
        /// The colour of a row by how far it is (#rrggbb): green when it is
        /// done, red where something can be built or drawn now, amber where
        /// somebody has to do something first, grey when it is left out.
        /// </summary>
        public static string StepColour(ProwStep step)
        {
            switch (step)
            {
                case ProwStep.Done: return MarkColour(ProwMark.Done);
                case ProwStep.Off: return MarkColour(ProwMark.Out);
                case ProwStep.CanBuild:
                case ProwStep.NeedsDrawing:
                case ProwStep.NeedsPlacing: return MarkColour(ProwMark.Left);
                default: return MarkColour(ProwMark.Waiting);
            }
        }

        /// <summary>
        /// A view's frame on the page as the window draws it: x0, y0, x1, y1
        /// in PDF points with y down, from the view's rectangle in the Revit
        /// data (millimetres, y up).
        /// </summary>
        public static double[] Frame(ProwBoard.SheetInfo sheet, Prow.ViewDef v)
        {
            if (sheet == null || v == null) return null;
            return new[] { v.Rect.X0 / ProwBoard.PT, sheet.H - v.Rect.Y1 / ProwBoard.PT, v.Rect.X1 / ProwBoard.PT, sheet.H - v.Rect.Y0 / ProwBoard.PT };
        }

        /// <summary>"HTR-GHD-PR-BD-DR-S-0031 · New drawing · 299 markups · calibrated 1:20".</summary>
        public static string SheetLine(ProwBoard.SheetInfo sheet)
        {
            if (sheet == null) return "";
            ProwBoard.ExistingSheet ex = sheet.Existing;
            string s = sheet.Number + " \u00b7 " +
                       (ex == null ? "New drawing" : "Edit of \u201c" + ex.Title + "\u201d" + (string.IsNullOrEmpty(ex.Revision) ? "" : " " + ex.Revision)) +
                       " \u00b7 " + (sheet.N > 0 ? N(sheet.N) + " markup" + (sheet.N == 1 ? "" : "s") : "no markups");
            if (sheet.Scale.HasValue && sheet.Scale.Value >= 1) s += " \u00b7 calibrated 1:" + F(sheet.Scale.Value, "0.##");
            return s;
        }

        /// <summary>"12 / 40": drawn of wanted; "" where nothing is wanted.</summary>
        public static string Progress(ProwViewStatus row)
        {
            return row == null || row.Total == 0 ? "" : N(row.Done) + " / " + N(row.Total);
        }

        // ---------------------------------------------------------------- one markup

        /// <summary>What the window says of the markup that is selected.</summary>
        public sealed class Detail
        {
            /// <summary>The markup a tick is about: the note, where an arrow that is its leader was clicked.</summary>
            public string Id;
            /// <summary>"Callout S-0031/23".</summary>
            public string Title = "";
            /// <summary>Its words, its measurement, or its size on the sheet.</summary>
            public string Words = "";
            /// <summary>Name and value, in the order they are shown: kind, layer, view, who and when, and so on.</summary>
            public List<KeyValuePair<string, string>> Rows = new List<KeyValuePair<string, string>>();
            public ProwMark Mark;
            /// <summary>The state's name, and in a line why it is that.</summary>
            public string State = "", Why = "";
            /// <summary>Whether "Draw this" is ticked, and whether it can be changed.</summary>
            public bool Tick, CanTick;
            /// <summary>Why the tick cannot be changed; "" where it can.</summary>
            public string NoTick = "";
            /// <summary>"As the rules say", "Left out by hand", "Put in by hand".</summary>
            public string Said = "";
            /// <summary>Something was said of it by hand, which can be taken back.</summary>
            public bool ByHand;
            /// <summary>What was drawn from it can be shown in Revit.</summary>
            public bool CanShow;
        }

        private static string LayerName(string id)
        {
            foreach (ProwBoard.Layer l in ProwBoard.Layers) if (l.Id == id) return l.Name;
            return string.IsNullOrEmpty(id) ? "" : id == "MK-IMAGE" ? "Pasted pictures" : id;
        }

        private static void Add(Detail d, string name, string value)
        {
            if (!string.IsNullOrEmpty(value)) d.Rows.Add(new KeyValuePair<string, string>(name, value));
        }

        /// <summary>
        /// What a markup is and where it stands. <paramref name="item"/> is
        /// the markup of the window's data; its element in the Revit data and
        /// its row in the status say the rest.
        /// </summary>
        public static Detail Describe(Prow.DataSet data, ProwBoard.Sheet sheet, ProwBoard.Item item, ProwScan scan, ProwStatus st)
        {
            var d = new Detail();
            if (item == null) return d;
            scan = scan ?? new ProwScan();
            Prow.SheetDef def = data != null ? data.Sheet(item.SheetId) : null;
            Prow.Element e = def != null ? def.Elements.FirstOrDefault(x => x.Id == item.Id) : null;

            string noteId;
            bool leader = st != null && st.NoteOf.TryGetValue(item.Id, out noteId);
            d.Id = leader ? st.NoteOf[item.Id] : item.Id;
            Prow.Element subject = leader && def != null ? def.Elements.FirstOrDefault(x => x.Id == d.Id) ?? e : e;
            d.Title = (string.IsNullOrEmpty(item.Kind) ? "Markup" : item.Kind) + " " + item.Id;
            d.Words = !string.IsNullOrEmpty(item.Comment) ? item.Comment : item.Label ?? "";

            Add(d, "Kind", item.Kind);
            Add(d, "Layer", LayerName(item.Layer));
            ProwBoard.View view = sheet != null && item.ViewId != null ? sheet.Views.FirstOrDefault(v => v.Id == item.ViewId) : null;
            Add(d, "View", view != null ? view.Title + (item.ViewTitle ? " (its title)" : "") : item.ViewId == null ? "None: on the sheet itself" : item.ViewId);
            if (leader)
            {
                ProwBoard.Item note = sheet != null ? sheet.Items.FirstOrDefault(x => x.Id == d.Id) : null;
                Add(d, "Leader of", note != null && !string.IsNullOrEmpty(note.Label) ? note.Label : d.Id);
            }
            string by = item.Redrawn && (string.IsNullOrEmpty(item.Author) || item.Author == "redrawn") ? "Drawn again from a pasted picture"
                      : item.Redrawn && item.Author == "schedule" ? "Set out from the engineer's schedule"
                      : item.Author;
            if (!string.IsNullOrEmpty(item.Date)) by = string.IsNullOrEmpty(by) ? item.Date : by + " \u00b7 " + item.Date;
            Add(d, "By", by);
            Add(d, "In the PDF", !string.IsNullOrEmpty(item.Subject) ? item.Subject : item.PdfType);
            if (item.Calibration.HasValue)
                Add(d, "Calibration", !string.IsNullOrEmpty(item.CalibrationText) ? item.CalibrationText : "1:" + F(item.Calibration.Value, "0.##"));
            Add(d, "Moved", item.Moved);
            if (item.Generated) Add(d, "Drawn by", "The bridge from the model, not by hand");
            if (!string.IsNullOrEmpty(item.Superseded)) Add(d, "Replaced", item.Superseded);
            if (item.Box != null && item.Box.Length == 4)
                Add(d, "Size", F((item.Box[2] - item.Box[0]) * ProwBoard.PT, "0.#") + " \u00d7 " + F((item.Box[3] - item.Box[1]) * ProwBoard.PT, "0.#") + " mm on the sheet");

            d.Mark = st != null ? st.Of(item.Id) : ProwMark.None;
            d.State = MarkName(d.Mark);
            d.Tick = IsWanted(d.Mark);
            ProwViewStatus row = RowOf(def, e, scan, st);
            d.Why = Why(item, subject, d.Mark, row, scan, leader);
            d.CanShow = d.Mark == ProwMark.Done && scan.HasModel;

            bool viewOff = subject != null && ((subject.ViewId != null && scan.Choices.ViewsOut.Contains(subject.ViewId)) ||
                                               (subject.PartId != null && scan.Choices.ViewsOut.Contains(subject.PartId)));
            bool nothing = subject == null || subject.Excluded || subject.Category == "image";
            d.CanTick = !nothing && !viewOff;
            d.NoTick = nothing ? "There is nothing of it to draw." : viewOff ? "Its view is left out: put the view back in first." : "";
            bool? said = subject != null ? (scan.Choices.Out.Contains(d.Id) ? (bool?)false : scan.Choices.In.Contains(d.Id) ? (bool?)true : null) : null;
            d.ByHand = said.HasValue;
            d.Said = said == false ? "Left out by hand" : said == true ? "Put in by hand" : "As the rules say";
            return d;
        }

        /// <summary>The row a markup's element is counted in; null where it is in none.</summary>
        private static ProwViewStatus RowOf(Prow.SheetDef def, Prow.Element e, ProwScan scan, ProwStatus st)
        {
            if (def == null || e == null || st == null) return null;
            ProwSheetStatus ss = st.Sheet(def.Id);
            if (ss == null) return null;
            string key = ProwStatus.KeyOf(e, def, scan);
            return ss.Rows().FirstOrDefault(r => r.Key == key);
        }

        private static string Why(ProwBoard.Item item, Prow.Element e, ProwMark mark, ProwViewStatus row, ProwScan scan, bool leader)
        {
            string lead = leader ? "It is the leader of a note and stands as its note does. " : "";
            string where = row == null ? "" : row.View == null ? "on the sheet itself"
                         : row.Home != null ? "in '" + row.Home.Name + "'" : "in " + row.View.Title;
            switch (mark)
            {
                case ProwMark.Done:
                    return lead + "Drawn " + (where.Length > 0 ? where : "in the model") + ".";
                case ProwMark.Already:
                    return lead + "The sheet has it already, without this panel.";
                case ProwMark.Left:
                    return lead + "To be drawn " + (where.Length > 0 ? where : "in the model") + ".";
                case ProwMark.Failed:
                {
                    string reason;
                    return lead + "Revit would not draw it" + (e != null && scan.Failed.TryGetValue(e.Id, out reason) && !string.IsNullOrEmpty(reason) ? ": " + reason + "." : ".");
                }
                case ProwMark.Waiting:
                    if (row == null) return lead + "Waiting for its place in the model.";
                    return lead + "Waiting. " + (row.View != null ? row.View.Title + ": " : "") + row.Say.TrimEnd('.') + ".";
                case ProwMark.Out:
                    return lead + WhyOut(e, row, scan);
                default:
                    if (item.Category == "image")
                        return !string.IsNullOrEmpty(item.Superseded) ? "A pasted picture. " + item.Superseded + "." : "A pasted picture: nothing of it can be drawn.";
                    if (!string.IsNullOrEmpty(item.Superseded)) return "Replaced: " + item.Superseded + ".";
                    return "Nothing of it is drawn.";
            }
        }

        private static string WhyOut(Prow.Element e, ProwViewStatus row, ProwScan scan)
        {
            if (e == null) return "Left out.";
            if (e.ViewId != null && scan.Choices.ViewsOut.Contains(e.ViewId)) return "Left out with its view.";
            if (e.PartId != null && scan.Choices.ViewsOut.Contains(e.PartId)) return "Left out with its part of the view.";
            if (scan.Choices.Out.Contains(e.Id)) return "Left out by hand.";
            bool model = row != null && (row.Home != null ? row.Home.OfModel : row.View != null && row.View.OfModel);
            if (e.Mark != null && model)
                return (e.Mark == "grid" ? "A grid" : "A section mark") + " AK drew: a view of the model shows the model's own.";
            if (e.Category != "arrow" && Prow.ZoneOf(e) == Prow.Zone.TitleBlock) return "A field of the title block: the sheet's parameters say it.";
            if (e.ViewTitle && !scan.Settings.Titles) return "A view title AK wrote: the viewport shows its own. The kind is switched off.";
            // in a drafting view these two are drawn whatever the kinds say, so this is a view of the model or the sheet
            if (e.Category == "sketch" && !scan.Settings.Sketch)
                return "Bridge or ground sketched to scale: " + (model ? "a view of the model shows the model's own. The" : "the") + " kind is switched off.";
            if (e.Category == "snapshot" && !scan.Settings.Snapshots)
                return "Content copied from another drawing: " + (model ? "a view of the model shows the model's own. The" : "the") + " kind is switched off.";
            return "Left out.";
        }

        /// <summary>
        /// The choices after "Draw this" was ticked (<paramref name="on"/>) or
        /// unticked for a markup: nothing is kept of it where that is what
        /// the rules say anyway, else it is put in, or left out, by hand.
        /// </summary>
        public static ProwChoices Tick(Prow.DataSet data, ProwScan scan, string markupId, bool on)
        {
            scan = scan ?? new ProwScan();
            ProwScan plain = ProwPreview.Copy(scan);
            plain.Choices.Set(markupId, null);
            bool rules = IsWanted(ProwStatus.Of(data, plain).Of(markupId));
            if (rules != on) plain.Choices.Set(markupId, on);
            return plain.Choices;
        }

        // ---------------------------------------------------------------- a markup's words

        /// <summary>What a click that copies takes from a markup.</summary>
        public sealed class Words
        {
            /// <summary>The words, CR LF between their lines; null where there are none to take.</summary>
            public string Text;
            /// <summary>What the foot of the window says of it: "Copied: 950 mm", or why nothing was copied.</summary>
            public string Say = "";
            /// <summary>The same in a word or two, for by the pointer.</summary>
            public string Tag = "";
        }

        /// <summary>
        /// The words of a markup, for the clipboard.
        ///
        /// A note, a callout or a title gives all of its words as its writer
        /// typed them: a line ends where the writer ended it, not where the
        /// PDF wrapped it in its box, so the text wraps anew wherever it is
        /// pasted. A dimension gives its figure. Where the PDF has no such
        /// words for a markup, or other ones than the sheet shows (a title
        /// drawn again, with its scale under it), it gives its lines as the
        /// sheet shows them.
        ///
        /// A markup that holds several notes - the safety box, a drawing
        /// copied in with its labels - gives the one that was clicked:
        /// <paramref name="line"/> is the line of its text the click was on
        /// (PickWords), or -1 where the click hit the markup and not its
        /// words; the note at the pointer is taken then
        /// (<paramref name="at"/>: page points, y down;
        /// <paramref name="reach"/>: how far off it may be, page points),
        /// and nothing where the pointer is on none of them. With neither a
        /// line nor a pointer it gives them all, an empty line between
        /// them. The items of a list have their numbers typed in front of
        /// them.
        ///
        /// A markup that shows no words gives none: what the PDF has as its
        /// comment is then a measured area or the name of a part, not
        /// writing on the sheet.
        /// </summary>
        public static Words WordsOf(Prow.DataSet data, ProwBoard.SheetInfo sheet, ProwBoard.Item item, double[] at, double reach, int line = -1)
        {
            var w = new Words();
            if (item == null)
            {
                w.Say = "Nothing copied: no markup was clicked.";
                w.Tag = "No words here";
                return w;
            }
            string name = (string.IsNullOrEmpty(item.Kind) ? "Markup" : item.Kind) + " " + item.Id;
            string typed = Lines(item.Comment);
            string shown = string.Concat(item.Texts.Select(t => t.S ?? ""));
            if (Letters(shown).Length == 0)
            {
                if (item.Category == "dim" && typed != null) return Copied(w, typed);
                w.Say = "Nothing copied: " + name + " has no words on the sheet.";
                w.Tag = "No words here";
                return w;
            }
            if (typed != null && Letters(typed) == Letters(shown)) return Copied(w, typed);

            Prow.SheetDef def = data != null ? data.Sheet(item.SheetId) : null;
            Prow.Element e = def != null ? def.Elements.FirstOrDefault(x => x.Id == item.Id) : null;
            List<NoteAt> notes = NotesOf(e, data != null ? data.Styles : null);
            // nothing more is known of it than its lines
            if (notes.Count == 0) return Copied(w, Lines(string.Join("\n", item.Texts.Select(t => t.S ?? ""))));
            if (notes.Count == 1) return Copied(w, notes[0].Text);

            bool onLine = line >= 0 && line < item.Texts.Count && !string.IsNullOrWhiteSpace(item.Texts[line].S);
            if (!onLine && (at == null || at.Length < 2 || sheet == null))
                return Copied(w, string.Join("\r\n\r\n", notes.Select(n => n.Text)));

            NoteAt best = null;
            if (onLine)
            {
                // the note that line is in: the one it was put into, where the lines were; else, of the ones that have its letters, the nearest
                ProwBoard.Text t = item.Texts[line];
                Prow.TextLine same = e.Texts.Count == item.Texts.Count ? e.Texts[line] : null;
                if (same != null) best = notes.FirstOrDefault(n => n.Lines != null && n.Lines.Contains(same));
                if (best == null && sheet != null)
                {
                    double[] mid = Middle(t);
                    Prow.P p = ProwBoard.ToPage(sheet, mid[0], mid[1]);
                    string letters = Letters(t.S);
                    List<NoteAt> among = notes.Where(n => Letters(n.Text).Contains(letters)).ToList();
                    best = Nearest(among.Count > 0 ? among : notes, p);
                }
                best = best ?? notes[0];
            }
            else
            {
                Prow.P p = ProwBoard.ToPage(sheet, at[0], at[1]);
                best = Nearest(notes, p);
                if (best.Box.Distance(p) > Math.Max(reach, 0) * ProwBoard.PT)
                {
                    w.Say = "Nothing copied: " + name + " holds " + N(notes.Count) + " notes. Click on the words you want.";
                    w.Tag = "Click on the words";
                    return w;
                }
            }
            return Copied(w, best.Text);
        }

        /// <summary>One of the notes a markup's lines make up: the place it takes on the page (mm, y up), its words, and its lines where it was put together from lines.</summary>
        private sealed class NoteAt
        {
            public Prow.Box Box;
            public string Text;
            public List<Prow.TextLine> Lines;
        }

        private static NoteAt Nearest(List<NoteAt> notes, Prow.P p)
        {
            return notes.OrderBy(n => n.Box.Distance(p)).ThenBy(n => n.Box.Width * n.Box.Height).First();
        }

        /// <summary>
        /// The notes a markup's lines make up: the ones the data gives
        /// paragraph by paragraph, else the ones its lines fall into
        /// (ProwPlan.GroupLines), written as they are on the sheet.
        /// </summary>
        private static List<NoteAt> NotesOf(Prow.Element e, Prow.Styles styles)
        {
            var res = new List<NoteAt>();
            if (e == null) return res;
            foreach (Prow.Note n in e.Notes)
            {
                string text = Lines(ProwPlan.PlainText(n.Paras));
                if (text == null) continue;
                double left = n.Centred ? n.At.X - n.WidthMm / 2 : n.At.X;
                res.Add(new NoteAt { Box = new Prow.Box(left, n.At.Y - n.RoomMm, left + n.WidthMm, n.At.Y), Text = text });
            }
            if (e.Notes.Count > 0) return res;
            foreach (List<Prow.TextLine> g in ProwPlan.GroupLines(e.Texts, styles ?? new Prow.Styles()))
            {
                string text = Lines(string.Join("\n", g.Select(t => t.Text ?? "")));
                if (text != null) res.Add(new NoteAt { Box = Prow.Box.Around(g.SelectMany(t => t.Corners())), Text = text, Lines = g });
            }
            return res;
        }

        private static Words Copied(Words w, string text)
        {
            w.Text = text;
            string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None).Where(l => l.Trim().Length > 0).ToArray();
            string first = lines.Length > 0 ? lines[0].Trim() : "";
            if (first.Length > 80) first = first.Substring(0, 78).TrimEnd() + "\u2026";
            else if (lines.Length > 1) first += " \u2026";
            w.Say = (lines.Length > 1 ? "Copied " + N(lines.Length) + " lines: " : "Copied: ") + first;
            w.Tag = w.Say;
            return w;
        }

        /// <summary>
        /// A text with CR LF between its lines, nothing after the last word
        /// of a line, and no empty line before its first or after its last;
        /// null where it has no words. A line alone has nothing before its
        /// first word either.
        /// </summary>
        private static string Lines(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            List<string> lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Split('\n').Select(l => l.TrimEnd()).ToList();
            while (lines.Count > 0 && lines[0].Trim().Length == 0) lines.RemoveAt(0);
            while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            if (lines.Count == 0) return null;
            return lines.Count == 1 ? lines[0].Trim() : string.Join("\r\n", lines);
        }

        /// <summary>A text without its white space: what is the same of words however they are wrapped.</summary>
        private static string Letters(string text)
        {
            return new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
        }

        // ---------------------------------------------------------------- where the sheet is in the window

        /// <summary>
        /// Where the sheet is in the window: a page point (x, y) is at the
        /// pixel (x * Scale + X, y * Scale + Y).
        /// </summary>
        public sealed class Camera
        {
            public double Scale = 1, X, Y;

            public double[] ToPage(double sx, double sy) { return new[] { (sx - X) / Scale, (sy - Y) / Scale }; }

            public double[] ToScreen(double px, double py) { return new[] { px * Scale + X, py * Scale + Y }; }

            /// <summary>Show a rectangle of the page whole and centred in a window of w by h pixels, margin pixels free around it.</summary>
            public void Fit(double x0, double y0, double x1, double y1, double w, double h, double margin)
            {
                double rw = Math.Max(Math.Abs(x1 - x0), 1e-6), rh = Math.Max(Math.Abs(y1 - y0), 1e-6);
                double aw = Math.Max(w - 2 * margin, 16), ah = Math.Max(h - 2 * margin, 16);
                Scale = Math.Min(aw / rw, ah / rh);
                X = (w - rw * Scale) / 2 - Math.Min(x0, x1) * Scale;
                Y = (h - rh * Scale) / 2 - Math.Min(y0, y1) * Scale;
            }

            /// <summary>
            /// Zoom by a factor about a pixel, which stays where it is. A page
            /// of pageW points is never smaller than a quarter of the window's
            /// width, and a point never larger than 300 pixels across it.
            /// </summary>
            public void ZoomAt(double sx, double sy, double factor, double pageW, double w)
            {
                if (!(factor > 0) || pageW <= 0 || w <= 0) return;
                double min = w / (pageW * 4), max = w * 300 / pageW;
                double to = Math.Min(Math.Max(Scale * factor, min), max);
                double[] p = ToPage(sx, sy);
                Scale = to;
                X = sx - p[0] * Scale;
                Y = sy - p[1] * Scale;
            }

            public void Pan(double dx, double dy)
            {
                X += dx;
                Y += dy;
            }
        }

        // ---------------------------------------------------------------- what a click hits

        /// <summary>
        /// The layer a path is drawn with, bottom first as ProwBoard.DrawOrder
        /// has them; "mask" for a white box under a note; null for what is
        /// not drawn (the outline a flattened region came with). A leader is
        /// drawn with the text.
        /// </summary>
        public static string GroupOf(ProwBoard.Path p)
        {
            if (p == null) return null;
            if (p.Role == "mask") return "mask";
            if (p.Role == "leader") return "MK-TEXT";
            if (p.Layer == null) return null;
            return Array.IndexOf(ProwBoard.DrawOrder, p.Layer) >= 0 ? p.Layer : "MK-LINES";
        }

        public static string GroupOf(ProwBoard.Text t)
        {
            return t != null && t.Layer != null && Array.IndexOf(ProwBoard.DrawOrder, t.Layer) >= 0 ? t.Layer : "MK-TEXT";
        }

        /// <summary>
        /// The markup at a point: of those whose box, grown by the tolerance,
        /// holds it, the one with the smallest box. <paramref name="shown"/>
        /// says which markups are there to be hit (null: all).
        /// </summary>
        public static ProwBoard.Item Pick(ProwBoard.Sheet sheet, double x, double y, double tol, Func<ProwBoard.Item, bool> shown)
        {
            if (sheet == null) return null;
            ProwBoard.Item best = null;
            double bestArea = double.MaxValue;
            foreach (ProwBoard.Item it in sheet.Items)
            {
                double[] b = it.Box;
                if (b == null || b.Length < 4) continue;
                if (x < b[0] - tol || x > b[2] + tol || y < b[1] - tol || y > b[3] + tol) continue;
                if (shown != null && !shown(it)) continue;
                double area = Math.Max(b[2] - b[0], tol) * Math.Max(b[3] - b[1], tol);
                if (area < bestArea) { best = it; bestArea = area; }
            }
            return best;
        }

        /// <summary>
        /// Whether a markup has words a click can copy: it shows some, or it
        /// is a dimension whose figure the PDF has.
        /// </summary>
        public static bool HasWords(ProwBoard.Item it)
        {
            if (it == null) return false;
            return it.Texts.Any(t => !string.IsNullOrWhiteSpace(t.S)) || (it.Category == "dim" && !string.IsNullOrWhiteSpace(it.Comment));
        }

        /// <summary>
        /// The markup whose words are at a point: the one with a line of
        /// text within the tolerance of it - the nearest, of several the
        /// point lies on the smallest markup, and of that the shortest
        /// line. A line or a shape that crosses the words is not in the
        /// way, as it is for Pick. <paramref name="line"/> is then which of
        /// its lines of text that is. Null, and -1, where no words are that
        /// near.
        /// </summary>
        public static ProwBoard.Item PickWords(ProwBoard.Sheet sheet, double x, double y, double tol, Func<ProwBoard.Item, bool> shown, out int line)
        {
            line = -1;
            if (sheet == null) return null;
            tol = Math.Max(tol, 0);
            ProwBoard.Item best = null;
            double bestOff = double.MaxValue, bestArea = double.MaxValue, bestLine = double.MaxValue;
            foreach (ProwBoard.Item it in sheet.Items)
            {
                double[] b = it.Box;
                if (it.Texts.Count == 0 || b == null || b.Length < 4) continue;
                double area = Math.Max(b[2] - b[0], tol) * Math.Max(b[3] - b[1], tol);
                bool asked = false;
                for (int i = 0; i < it.Texts.Count; i++)
                {
                    ProwBoard.Text t = it.Texts[i];
                    if (string.IsNullOrWhiteSpace(t.S) || !(t.Size > 0)) continue;
                    double off = Off(t, x, y), length = LengthOf(t) * t.Size;
                    if (off > tol || off > bestOff) continue;
                    if (off == bestOff && (area > bestArea || (area == bestArea && length >= bestLine))) continue;
                    if (!asked)
                    {
                        if (shown != null && !shown(it)) break;
                        asked = true;
                    }
                    best = it;
                    bestOff = off;
                    bestArea = area;
                    bestLine = length;
                    line = i;
                }
            }
            return best;
        }

        /// <summary>How long a line of text is on the page, points: as the PDF has it, else as its letters make likely.</summary>
        private static double LengthOf(ProwBoard.Text t)
        {
            return t.Width > 0 ? t.Width : t.Size * 0.55 * (t.S ?? "").Length;
        }

        /// <summary>How far a point is from a line of text, points: 0 on it, from its baseline's start to its end and from the top of its letters to the foot of them.</summary>
        private static double Off(ProwBoard.Text t, double x, double y)
        {
            double rx = x - t.X, ry = y - t.Y;
            double along = rx * t.Dx + ry * t.Dy, below = ry * t.Dx - rx * t.Dy;
            double top = -(t.Ascent > 0 ? t.Ascent : 0.9) * t.Size, foot = (t.Descent < 0 ? -t.Descent : 0.2) * t.Size;
            double da = along < 0 ? -along : Math.Max(along - LengthOf(t), 0);
            double db = below < top ? top - below : Math.Max(below - foot, 0);
            return Math.Sqrt(da * da + db * db);
        }

        /// <summary>The middle of a line of text: half way along it, a third of its size above its baseline.</summary>
        private static double[] Middle(ProwBoard.Text t)
        {
            double half = LengthOf(t) / 2, up = t.Size / 3;
            return new[] { t.X + t.Dx * half + t.Dy * up, t.Y + t.Dy * half - t.Dx * up };
        }

        /// <summary>The view whose frame holds a point: the smallest, where frames overlap. Null for none.</summary>
        public static ProwBoard.View ViewAt(ProwBoard.Sheet sheet, double x, double y)
        {
            if (sheet == null) return null;
            ProwBoard.View best = null;
            double bestArea = double.MaxValue;
            foreach (ProwBoard.View v in sheet.Views)
            {
                double[] r = v.Rect;
                if (r == null || r.Length < 4 || x < r[0] || x > r[2] || y < r[1] || y > r[3]) continue;
                double area = (r[2] - r[0]) * (r[3] - r[1]);
                if (area < bestArea) { best = v; bestArea = area; }
            }
            return best;
        }

        /// <summary>The points a path goes through: where its lines and curves start and end (an ellipse: its centre).</summary>
        public static List<double[]> Vertices(ProwBoard.Path p)
        {
            var pts = new List<double[]>();
            if (p == null) return pts;
            if (p.Ellipse != null && p.Ellipse.Length >= 2) pts.Add(new[] { p.Ellipse[0], p.Ellipse[1] });
            string d = p.D;
            if (string.IsNullOrEmpty(d)) return pts;
            var nums = new List<double>();
            char cmd = 'M';
            int i = 0, n = d.Length;
            Action flush = () =>
            {
                int step = cmd == 'C' ? 6 : 2;
                for (int k = 0; k + step <= nums.Count; k += step)
                    pts.Add(new[] { nums[k + step - 2], nums[k + step - 1] });
                nums.Clear();
            };
            while (i < n)
            {
                char c = d[i];
                if (char.IsLetter(c))
                {
                    flush();
                    cmd = char.ToUpperInvariant(c);
                    i++;
                    continue;
                }
                if (c == '-' || c == '+' || c == '.' || (c >= '0' && c <= '9'))
                {
                    int j = i + 1;
                    while (j < n)
                    {
                        char x = d[j];
                        bool exp = (x == 'e' || x == 'E') && j + 1 < n && (d[j + 1] == '-' || d[j + 1] == '+' || (d[j + 1] >= '0' && d[j + 1] <= '9'));
                        if ((x >= '0' && x <= '9') || x == '.') j++;
                        else if (exp) j += 2;
                        else break;
                    }
                    double v;
                    if (double.TryParse(d.Substring(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) nums.Add(v);
                    i = j;
                    continue;
                }
                i++;
            }
            flush();
            return pts;
        }

        /// <summary>
        /// The corner or line end nearest a point, within the tolerance, of
        /// the markups <paramref name="shown"/> lets through (null: all);
        /// the point itself where none is near.
        /// </summary>
        public static double[] Snap(ProwBoard.Sheet sheet, double x, double y, double tol, Func<ProwBoard.Item, bool> shown)
        {
            var best = new[] { x, y };
            if (sheet == null) return best;
            double bestD = tol * tol;
            foreach (ProwBoard.Item it in sheet.Items)
            {
                double[] b = it.Box;
                if (b == null || b.Length < 4 || x < b[0] - tol || x > b[2] + tol || y < b[1] - tol || y > b[3] + tol) continue;
                if (shown != null && !shown(it)) continue;
                foreach (ProwBoard.Path p in it.Paths)
                {
                    if (GroupOf(p) == null || p.Role == "mask") continue;
                    if (p.Box != null && p.Box.Length == 4 && (x < p.Box[0] - tol || x > p.Box[2] + tol || y < p.Box[1] - tol || y > p.Box[3] + tol)) continue;
                    foreach (double[] v in Vertices(p))
                    {
                        double dd = (v[0] - x) * (v[0] - x) + (v[1] - y) * (v[1] - y);
                        if (dd <= bestD) { bestD = dd; best = v; }
                    }
                }
            }
            return new[] { best[0], best[1] };
        }

        // ---------------------------------------------------------------- what an export holds

        /// <summary>The layers an export leaves out where nobody said otherwise: sketch geometry and snapshots.</summary>
        public static HashSet<string> DefaultOff()
        {
            return new HashSet<string>(ProwBoard.Layers.Where(l => !l.Export).Select(l => l.Id), StringComparer.Ordinal);
        }

        /// <summary>"MK-REGION-CROSS-HATCH" as the list of layers names it: "Cross-hatch".</summary>
        public static string RegionName(string regionLayer)
        {
            string s = regionLayer ?? "";
            const string prefix = "MK-REGION-";
            if (s.StartsWith(prefix, StringComparison.Ordinal)) s = s.Substring(prefix.Length);
            s = s.ToLowerInvariant();
            return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public sealed class ExportCount
        {
            /// <summary>Lines and regions, lines of text, and the layers they are on.</summary>
            public int Paths, Texts, Layers;
            public bool Any { get { return Paths + Texts > 0; } }
        }

        /// <summary>
        /// What an export of a sheet would hold: the markups that are in
        /// (ProwBoard.Included), on layers that are not switched off, whose
        /// box touches the area (null: the whole sheet).
        /// </summary>
        public static ExportCount Count(ProwBoard.Sheet sheet, ProwChoices choices, ICollection<string> off, double[] area)
        {
            var c = new ExportCount();
            if (sheet == null) return c;
            off = off ?? DefaultOff();
            var layers = new HashSet<string>(StringComparer.Ordinal);
            foreach (ProwBoard.Item it in sheet.Items)
            {
                if (it.OnlyMask || it.Category == "image" || !ProwBoard.Included(it, choices)) continue;
                double[] b = it.Box;
                if (area != null && area.Length == 4 && b != null && b.Length == 4 &&
                    (b[2] < area[0] || b[0] > area[2] || b[3] < area[1] || b[1] > area[3])) continue;
                foreach (ProwBoard.Path p in it.Paths)
                {
                    if (p.Layer == null || off.Contains(p.Layer) || (p.RegionLayer != null && off.Contains(p.RegionLayer))) continue;
                    c.Paths++;
                    layers.Add(p.Layer);
                }
                foreach (ProwBoard.Text t in it.Texts)
                {
                    if (t.Layer == null || off.Contains(t.Layer)) continue;
                    c.Texts++;
                    layers.Add(t.Layer);
                }
            }
            c.Layers = layers.Count;
            return c;
        }

        /// <summary>How many paths and texts of a sheet are on each layer and region layer, of the markups that are in.</summary>
        public static Dictionary<string, int> LayerCounts(ProwBoard.Sheet sheet, ProwChoices choices)
        {
            var n = new Dictionary<string, int>(StringComparer.Ordinal);
            if (sheet == null) return n;
            Action<string> add = id =>
            {
                if (id == null) return;
                int was;
                n.TryGetValue(id, out was);
                n[id] = was + 1;
            };
            foreach (ProwBoard.Item it in sheet.Items)
            {
                if (!ProwBoard.Included(it, choices)) continue;
                foreach (ProwBoard.Path p in it.Paths) { add(p.Layer); add(p.RegionLayer); }
                foreach (ProwBoard.Text t in it.Texts) add(t.Layer);
            }
            return n;
        }

        /// <summary>
        /// "412 line and region groups and 170 text lines on 6 layers · model
        /// 1:20 · origin at the picked point · the drawn area only"; for a
        /// view (<paramref name="view"/>) "… · origin at the view's base
        /// point · what lies in the view only".
        /// </summary>
        public static string ExportSummary(ExportCount c, double scale, bool pickedBase, bool area, bool view = false)
        {
            if (c == null || !c.Any)
                return view ? "Nothing to export: nothing of this view is on the layers that are on."
                            : "Nothing to export: every layer is switched off, or the area is empty.";
            return N(c.Paths) + " line and region group" + (c.Paths == 1 ? "" : "s") + " and " + N(c.Texts) + " text line" + (c.Texts == 1 ? "" : "s") +
                   " on " + N(c.Layers) + " layer" + (c.Layers == 1 ? "" : "s") +
                   " \u00b7 " + (scale > 1 ? "model 1:" + F(scale, "0.##") : "sheet 1:1") +
                   " \u00b7 origin at " + (!pickedBase ? "the sheet's bottom-left" : view ? "the view's base point" : "the picked point") +
                   (view ? " \u00b7 what lies in the view only" : area ? " \u00b7 the drawn area only" : "");
        }

        /// <summary>"Area 120.5 × 80.0 mm on the sheet."</summary>
        public static string AreaText(double[] area)
        {
            if (area == null || area.Length < 4) return "No area yet: drag a box around what you want to export.";
            return "Area " + F(Math.Abs(area[2] - area[0]) * ProwBoard.PT, "0.0") + " \u00d7 " + F(Math.Abs(area[3] - area[1]) * ProwBoard.PT, "0.0") + " mm on the sheet.";
        }

        /// <summary>"Base point at 18.0, 280.5 mm from the sheet's bottom-left."</summary>
        public static string BaseText(ProwBoard.SheetInfo sheet, double[] point)
        {
            if (sheet == null || point == null || point.Length < 2) return "Base point: the sheet's bottom-left corner.";
            Prow.P p = ProwBoard.ToPage(sheet, point[0], point[1]);
            return "Base point at " + F(p.X, "0.0") + ", " + F(p.Y, "0.0") + " mm from the sheet's bottom-left.";
        }

        /// <summary>A view's rectangle with a twentieth of its size free around it, to zoom to: x0, y0, x1, y1.</summary>
        public static double[] Around(double[] rect, double share)
        {
            if (rect == null || rect.Length < 4) return null;
            double mx = Math.Abs(rect[2] - rect[0]) * share, my = Math.Abs(rect[3] - rect[1]) * share;
            return new[] { Math.Min(rect[0], rect[2]) - mx, Math.Min(rect[1], rect[3]) - my, Math.Max(rect[0], rect[2]) + mx, Math.Max(rect[1], rect[3]) + my };
        }

        // ---------------------------------------------------------------- the hand-over page

        /// <summary>
        /// The rows of the drawing register, as the dashboard filled it in:
        /// its number in the list, the drawing's number, its title, whether
        /// it is an edit of a sheet the Revit set has or a new drawing, and
        /// how many markups it has.
        /// </summary>
        public static List<string[]> Register(Prow.DataSet data, ProwBoard.Set board)
        {
            var rows = new List<string[]>();
            if (data == null) return rows;
            foreach (Prow.RegisterEntry r in data.Register)
            {
                ProwBoard.SheetInfo info = board != null ? board.Info(r.Id) : null;
                string status, markups;
                if (info == null)
                {
                    status = "New drawing \u2014 not generated yet";
                    markups = "Not generated yet";
                }
                else
                {
                    ProwBoard.ExistingSheet ex = info.Existing;
                    status = ex == null ? "New drawing"
                           : "Edit existing \u2014 Revit sheet \u201c" + ex.Title + "\u201d" + (string.IsNullOrEmpty(ex.Revision) ? "" : " " + ex.Revision) + (ex.Empty ? " (blank)" : "");
                    markups = info.N > 0 ? N(info.N) + " markup" + (info.N == 1 ? "" : "s") : "No markups";
                }
                rows.Add(new[] { r.No.ToString(CultureInfo.InvariantCulture), r.Number, r.Title, status, markups });
            }
            return rows;
        }

        /// <summary>
        /// The strokes of a hatch in a swatch of w by h millimetres, as the
        /// dashboard drew it: each as x1, y1, x2, y2 with y down from the
        /// swatch's top. The pattern's own origin is the swatch's bottom-left
        /// corner.
        /// </summary>
        public static List<double[]> Swatch(ProwBoard.Hatch hatch, double w, double h)
        {
            return Swatch(hatch, w, h, SwatchLimit);
        }

        /// <summary>The most strokes a swatch is given, give or take a line's worth: the finest hatch of the set has 51,000 in 40 by 24 mm.</summary>
        public const int SwatchLimit = 80000;

        private static List<double[]> Swatch(ProwBoard.Hatch hatch, double w, double h, int limit)
        {
            var segs = new List<double[]>();
            if (hatch == null || w <= 0 || h <= 0) return segs;
            double[][] corners = { new[] { 0.0, 0.0 }, new[] { w, 0.0 }, new[] { w, h }, new[] { 0.0, h } };
            for (int li = 0; li < hatch.Lines.Count; li++)
            {
                double[] l = hatch.Lines[li];
                if (l == null || l.Length < 5) continue;
                double a = l[0] * Math.PI / 180, ox = l[1], oy = l[2], shift = l[3], off = l[4];
                if (Math.Abs(off) < 1e-9) continue;
                double[] dashes = li < hatch.Dashes.Count && hatch.Dashes[li] != null ? hatch.Dashes[li] : new double[0];
                double ux = Math.Cos(a), uy = Math.Sin(a);
                double kMin = double.MaxValue, kMax = double.MinValue;
                foreach (double[] p in corners)
                {
                    double k = ((p[1] - oy) * ux - (p[0] - ox) * uy) / off;
                    kMin = Math.Min(kMin, k);
                    kMax = Math.Max(kMax, k);
                }
                double per = dashes.Sum(v => Math.Abs(v));
                for (int k = (int)Math.Floor(kMin); k <= (int)Math.Ceiling(kMax); k++)
                {
                    if (segs.Count > limit) return segs;                 // a pattern far finer than the swatch: enough to see it
                    double x = ox + k * (shift * ux - off * uy), y = oy + k * (shift * uy + off * ux);
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (double[] p in corners)
                    {
                        double t = (p[0] - x) * ux + (p[1] - y) * uy;
                        lo = Math.Min(lo, t);
                        hi = Math.Max(hi, t);
                    }
                    Action<double, double> seg = (s, e) =>
                    {
                        if (e > lo && s < hi) segs.Add(new[] { x + s * ux, h - y - s * uy, x + e * ux, h - y - e * uy });
                    };
                    if (dashes.Length == 0 || per < 1e-9) { seg(lo, hi); continue; }
                    for (double t = Math.Floor(lo / per) * per; t < hi; t += per)
                    {
                        double s = t;
                        for (int i = 0; i < dashes.Length; i++)
                        {
                            double len = Math.Abs(dashes[i]);
                            if (i % 2 == 0) seg(s, s + Math.Max(len, 0.05));     // a dot is a dash of no length: drawn as a speck
                            s += len;
                        }
                    }
                }
            }
            return segs;
        }

        // ---------------------------------------------------------------- jobs

        /// <summary>A job that only reads the model or keeps a tick: nothing to wait for, nothing to say.</summary>
        public static bool Quiet(ProwJobKind kind)
        {
            return kind == ProwJobKind.Scan || kind == ProwJobKind.SaveChoices || kind == ProwJobKind.SaveSettings;
        }

        /// <summary>
        /// What the window says while a job is under way: what somebody has
        /// to do in Revit meanwhile, or what Revit is doing. "" for a job
        /// that is over before it could be read.
        /// </summary>
        public static string Waiting(ProwJob job, string label)
        {
            if (job == null || Quiet(job.Kind)) return "";
            const string esc = " - Esc there gives up";
            switch (job.Kind)
            {
                case ProwJobKind.PickCut:
                    return "Waiting for you in Revit: pick the two ends of the cut, then the side it looks at" + esc;
                case ProwJobKind.SetHeight:
                    return "Waiting for you in Revit: click the same point in the section" + esc;
                case ProwJobKind.LineUp:
                    if (job.How != "clicks") break;
                    return job.Points != null && job.Points.Count >= 2
                        ? "Waiting for you in Revit: click the same two points in the plan, in the same order" + esc
                        : "Waiting for you in Revit: click the same point in the view" + esc;
                case ProwJobKind.Classic:
                    return "Waiting for you in Revit: " + ClassicName(job.Which) + " is open there";
                case ProwJobKind.Show:
                    return "Revit is bringing it to the front\u2026";
            }
            string what = (label ?? "").TrimEnd('\u2026', '.', ' ');
            return what.Length > 0 ? "Revit is at work: " + what + "\u2026" : "Revit is at work\u2026";
        }

        /// <summary>What the panel's dialogs of before are called, by ProwJob.Which.</summary>
        public static string ClassicName(string which)
        {
            switch (which)
            {
                case "sheets": return "Create Sheets";
                case "drafting": return "Drafting Views";
                case "copy": return "Copy Markups";
                case "place": return "Place Views";
                default: return "the dialog";
            }
        }

        /// <summary>
        /// One step of ProwBridgeWindow.Go: "sheet:S-0031" is what "sheet"
        /// and arg "S-0031". False for a text that is no step.
        /// </summary>
        public static bool Step(string step, out string what, out string arg)
        {
            what = arg = "";
            if (string.IsNullOrWhiteSpace(step)) return false;
            int at = step.IndexOf(':');
            if (at <= 0) return false;
            what = step.Substring(0, at).Trim().ToLowerInvariant();
            arg = step.Substring(at + 1).Trim();
            return what.Length > 0;
        }
    }
}
