using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAutomate.Lib;

namespace DCAutomate.UI
{
    /// <summary>
    /// PRoW Bridge window - the More menu: the panel's dialogs of before, the
    /// hatches, and the types the markups are drawn with.
    /// </summary>
    public partial class ProwBridgeWindow
    {
        private void on_more(object sender, RoutedEventArgs e)
        {
            Guard(() => OpenMore(false));
        }

        /// <summary>The More menu, as the model stands now. <paramref name="stay"/>: it stays open until it is closed by name (Go).</summary>
        private void OpenMore(bool stay)
        {
            bool model = _scan.HasModel, can = model && !UiBusy;
            ProwSettings now = _scan.Settings;
            var menu = new ContextMenu();
            if (!model)
            {
                menu.Items.Add(new MenuItem { Header = MenuText(_scanned ? NoModel + " All of this needs one." : "Reading the model\u2026"), IsEnabled = false });
                menu.Items.Add(new Separator());
            }

            foreach (string which in new[] { "sheets", "drafting", "copy", "place" })
            {
                string name = ProwView.ClassicName(which);
                menu.Items.Add(JobItem(name + "\u2026", new ProwJob(ProwJobKind.Classic) { Which = which },
                                       "The dialog this panel had before the window: it opens in Revit, and the window waits until it is closed.", can));
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(JobItem("Make the hatches", new ProwJob(ProwJobKind.Hatches),
                                   "The fill pattern of every hatch on the PDFs, and a filled region type of its name, where the model lacks them.", can));
            menu.Items.Add(new Separator());

            // the types the markups are drawn with
            const string own = "PRoW's own";
            menu.Items.Add(TypeMenu("Text", now.TextType, own + ": a type for each size", _scan.TextTypes, can,
                                    "The text type every note is written in. PRoW's own are made as they are needed, one for each size AK used.",
                                    name => Change(s => s.TextType = name)));

            string one = string.IsNullOrEmpty(now.HatchType) ? "the model's default type" : Named(now.HatchType);
            var hatches = new MenuItem { Header = MenuText("Hatches: " + (now.OwnHatches ? "each its own pattern" : one)), IsEnabled = can };
            ProwUi.Tip(hatches, "How a hatched region is filled: with the pattern AK drew, as a PRoW pattern and region type of its own, or every one of them with one type of the model's.");
            hatches.Items.Add(Choice("Each hatch its own PRoW pattern and region type", now.OwnHatches, () => Change(s => s.OwnHatches = true)));
            hatches.Items.Add(new Separator());
            hatches.Items.Add(new MenuItem { Header = MenuText("One type for all of them:"), IsEnabled = false });
            hatches.Items.Add(Choice("The model's default filled region type", !now.OwnHatches && string.IsNullOrEmpty(now.HatchType), () => Change(s =>
            {
                s.OwnHatches = false;
                s.HatchType = "";
            })));
            foreach (string name in Names(_scan.RegionTypes, now.OwnHatches ? null : now.HatchType))
            {
                string type = name;
                hatches.Items.Add(Choice(Shown(type, _scan.RegionTypes), !now.OwnHatches && now.HatchType == type, () => Change(s =>
                {
                    s.OwnHatches = false;
                    s.HatchType = type;
                })));
            }
            menu.Items.Add(hatches);

            menu.Items.Add(TypeMenu("White boxes", now.MaskType, own + ": white and masking", _scan.RegionTypes, can,
                                    "The filled region type of the white boxes the markups hide things behind.",
                                    name => Change(s => s.MaskType = name)));
            menu.Items.Add(TypeMenu("Solid fills", now.SolidType, own + ": solid black", _scan.RegionTypes, can,
                                    "The filled region type of the small solid fills: dots and bullets.",
                                    name => Change(s => s.SolidType = name)));

            menu.Items.Add(new Separator());
            var again = new MenuItem { Header = MenuText("Read the model again"), InputGestureText = "F5", IsEnabled = _host != null && !UiBusy };
            again.Click += (s, e) => Guard(Rescan);
            menu.Items.Add(again);
            OpenMenu(menu, BtnMore, stay);
        }

        private MenuItem JobItem(string label, ProwJob job, string tip, bool enabled)
        {
            var item = new MenuItem { Header = MenuText(label), IsEnabled = enabled };
            ProwUi.Tip(item, tip);
            item.Click += (s, e) => Guard(() =>
            {
                EndModes();
                Start(job, label);
            });
            return item;
        }

        private MenuItem Choice(string label, bool chosen, Action choose)
        {
            var item = new MenuItem { Header = MenuText(label), IsCheckable = true, IsChecked = chosen };
            item.Click += (s, e) => Guard(choose);
            return item;
        }

        /// <summary>A sub-menu to choose a type by name: PRoW's own ("" in the settings), or one the model has.</summary>
        private MenuItem TypeMenu(string what, string current, string own, List<string> names, bool enabled, string tip, Action<string> choose)
        {
            current = current ?? "";
            var menu = new MenuItem { Header = MenuText(what + ": " + (current.Length == 0 ? "PRoW's own" : Named(current))), IsEnabled = enabled };
            ProwUi.Tip(menu, tip);
            menu.Items.Add(Choice(own, current.Length == 0, () => choose("")));
            List<string> all = Names(names, current);
            if (all.Count > 0) menu.Items.Add(new Separator());
            foreach (string name in all)
            {
                string type = name;
                menu.Items.Add(Choice(Shown(type, names), current == type, () => choose(type)));
            }
            return menu;
        }

        private static string Named(string type)
        {
            return string.IsNullOrEmpty(type) ? "none chosen" : "'" + type + "'";
        }

        /// <summary>The model's types by name, and the one that is chosen even where this model does not have it.</summary>
        private static List<string> Names(List<string> names, string chosen)
        {
            var all = new List<string>();
            if (names != null) all.AddRange(names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(chosen) && !all.Contains(chosen)) all.Insert(0, chosen);
            return all;
        }

        private static string Shown(string type, List<string> names)
        {
            return names != null && names.Contains(type) ? type : type + "  (not in this model)";
        }

        private void Change(Action<ProwSettings> how)
        {
            if (!_scan.HasModel) return;
            ProwSettings s = _scan.Settings.Copy();
            how(s);
            SaySettings(s);
        }
    }
}
