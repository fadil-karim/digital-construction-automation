# Porting guide: pyMEP (IronPython / pyRevit) to DCAutomate (C#)

DCAutomate is pyMEP rebuilt as a native Revit add-in. The goal of every port
is **the same tool**: same ribbon button, same dialogs, same prompts in the
same order, same messages, same transaction names, same numbers, same files
on disk. Nothing is redesigned, "improved" or simplified on the way. When
the Python does something odd, the C# does the same odd thing (add a
comment if it looks like a bug - do not fix it silently; section 13.3
says what happens to it then).

Where DCAutomate does differ - on purpose, or because a pyMEP bug is fixed
here at the owner's word - section 13 lists it.

The Python sources are the specification:

| what | where (pyMEP checkout) |
| --- | --- |
| button scripts | `pyMEP.extension/pyMEP.tab/<NN_Panel>.panel/.../<Name>.pushbutton/script.py` |
| shared modules | `pyMEP.extension/lib/pymep_*.py` |
| dialogs | `pyMEP.extension/lib/pymep_*.xaml` (and two next to their scripts) |
| tests | `tests/test_*.py` |

`content/ribbon.json` lists every button with its `source` (the script it
ports), its `bundle` name and its C# `class`.

## 1. Layout

```
version.txt                              the one version ("v1.0")
content/                                 shipped next to the DLLs
  ribbon.json                            the whole ribbon: panels, buttons, tooltips, classes
  icons/<PanelKey>/<Name>.png            button icons (+ .dark.png)
  dashboard/  bridge/  ProjectSetup/     bundled HTML / JSON
  prow/                                  PRoW Bridge: the markup set (revit/) and what the window shows of it (dashboard/data, dashboard/img)
src/DCAutomate.Core/                     PURE logic - no Revit, no WPF (netstandard2.0)
  Py.cs  Json.cs  Config.cs ...          Python semantics, JSON, settings
  Lib/<Class>.cs                         pure halves of the lib modules
src/DCAutomate/                          the add-in (one assembly per Revit year)
  Framework/                             the pyRevit-equivalent layer (commands, forms, output, ribbon)
  Lib/<Class>.Revit.cs                   Revit halves of the lib modules
  UI/<Name>Window.xaml(.cs)              dialogs
  Commands/<PanelKey>/<Name>Command.cs   one file per ribbon button
src/DCAutomate.Loader/                   the small DLL Revit starts; it starts the installed version (section 12)
src/DCAutomate.Handover/                 what a copy installed under an earlier name starts instead; it starts the add-in (section 12)
installer/                               the setup: DCAutomate.iss, build.ps1, trial.ps1, Revit's manifest
tests/DCAutomate.Tests/                  xUnit tests of the pure logic
tools/check.sh                           build every Revit year + run the tests
tools/dev-install.ps1                    point one Revit at a local build
tools/prow/                              makes content/prow from the PRoW markups export, which is not in the repository (section 13.2)
tools/bridge/builder_golden.js           writes down what the Bridge Builder page does in a browser, for the tests of the window (section 13.2)
```

`src/DCAutomate` compiles every file under `src/DCAutomate.Core` straight into
the add-in (one DLL ships). The separate Core project exists only so the
pure logic can be unit-tested anywhere. New `.cs` / `.xaml` files are picked
up automatically - no project file needs editing.

## 2. Build and test

```
tools/check.sh                 # all six Revit years + tests  (about 15 s warm)
tools/check.sh 2024 2026       # two years + tests
dotnet build src/DCAutomate -p:RevitYear=2026 -v q -nologo
dotnet test tests/DCAutomate.Tests -v q -nologo
```

Revit 2022-2024 build for .NET Framework 4.8, 2025-2026 for .NET 8, 2027
for .NET 10 - **code must compile for all six**, so stay inside what .NET
Framework 4.8 / netstandard2.0 offer:

* no `Math.Clamp` (use `Py.Clamp`), `HashCode`, `TakeLast`, `SkipLast`,
  `ToHashSet()` (write `new HashSet<T>(seq)`), `Dictionary.TryAdd`,
  `GetValueOrDefault` (use `Py.Get`), `KeyValuePair` deconstruction,
  `string.Contains(char)`, `string.Split(string)` (use `Py.Split`),
  `string.Join(char, ...)`, `Path.GetRelativePath`, the tuple-returning
  `Zip`;
* no ranges / indices (`a[^1]`, `a[1..]`), no records, no `init`, no
  default interface members, no `Span<T>`;
* value tuples, local functions, pattern matching, `out var`, string
  interpolation, `?.` and `??` are all fine (`LangVersion` 12).

Symbols per year: `REVIT2022` ... `REVIT2027` and `REVIT2022_OR_GREATER` ...
`REVIT2027_OR_GREATER`; `Session.RevitYear` is the same number as a const.

## 3. Names

**Modules** become static classes in namespace `DCAutomate.Lib`:

| pymep_ module | class | | pymep_ module | class |
| --- | --- | --- | --- | --- |
| annotate | `Annotate` | | lines_custom_ui | `LinesCustomUi` |
| bridge | `Bridge` | | lines_to_pipes | `LinesToPipes` |
| bridge_dialog | `BridgeDialog` | | log | `DCAutomate.Framework.Logger` |
| bridge_revit | `BridgeRevit` | | manhole_export | `ManholeExport` |
| bridge_sync | `BridgeSync` | | merge_pipes | `MergePipes` |
| build | `Build` | | mesh | `MeshLib` |
| bulk_change | `BulkChange` | | net_param | `NetParam` |
| cad_lines | `CadLines` | | nodes_track | `NodesTrack` |
| chamber_links | `ChamberLinks` | | param_rw | `ParamRw` |
| chamber_sections | `ChamberSections` | | path | `PathLib` |
| cobie | `Cobie` | | pickui | `DCAutomate.Framework.EnterFinishesPick` |
| cobie_revit | `CobieRevit` | | pile_sequence | `PileSequence` |
| cobie_ui | `CobieUi` | | pipe_to_family | `PipeToFamily` |
| conduit | `ConduitLib` | | pipesizes | `PipeSizes` |
| config | `DCAutomate.Core.Config` | | place_coords | `PlaceCoords` |
| connect | `Connect` | | project_data_ui | `ProjectDataUi` |
| connect_fixtures | `ConnectFixtures` | | project_files | `ProjectFiles` |
| csv | `DCAutomate.Core.Csv` | | replace_structure | `ReplaceStructure` |
| csv_params | `CsvParams` | | revit | `RevitUtil` |
| dashboard | `Dashboard` | | ribbon | `DCAutomate.Core.RibbonPanels` |
| dashboard_launch | `DashboardLaunch` | | section_cut | `SectionCut` |
| dashboard_pipes | `DashboardPipes` | | sheet_setup | `SheetSetup` |
| dim_rules_ui | `DimRulesUi` | | structures_place | `StructuresPlace` |
| drainage_networks | `DrainageNetworks` | | topo_align | `TopoAlign` |
| export | `Export` | | topo_cut | `TopoCut` |
| fence | `Fence` | | update | `Updater` |
| fence_revit | `FenceRevit` | | vt_compat | `VtCompat` |
| gully_connect | `GullyConnect` | | vt_deserialize | `VtDeserialize` |
| json | `DCAutomate.Core.Json` | | vt_schema | `VtSchema` |
| kerb_run | `KerbRun` | | vt_serialize | `VtSerialize` |
| landxml_place2 | `LandXmlPlace2` | | | |

* A function keeps its name, PascalCased word by word, leading underscores
  dropped: `get_od` -> `GetOd`, `ft2mm` -> `Ft2Mm`, `_snap_to_grid` ->
  `SnapToGrid`. Module constants keep their spelling (`PIPE_CATS`,
  `DEFAULT_SPACING_MM`). A class defined in a module keeps its name, nested
  in or next to the module's class.
* **Pure code** (no Revit, no WPF type anywhere in the signature or body)
  goes to `src/DCAutomate.Core/Lib/<Class>.cs`. **Revit-facing code** goes to
  `src/DCAutomate/Lib/<Class>.Revit.cs`. A module with both is one
  `public static partial class` split over the two files. Everything a
  Python test exercises MUST land in the Core half (see section 9).
* **Commands** live in ONE flat namespace: `DCAutomate.Commands.<Name>Command`
  in `src/DCAutomate/Commands/<PanelKey>/<Name>Command.cs` - the exact class
  and folder are given by `content/ribbon.json`. Helper classes and
  functions of a script are nested inside its command class (the namespace
  is shared by 63 commands - nothing but the command class may sit in it).
  A big script may be split into `partial` files
  (`ChamberPlansCommand.Geometry.cs`). Two kinds of class sit beside the
  commands without a button of their own, and are named so that the test
  of the ribbon does not take them for one: a `<Name>Tool`, a command in
  all but the button, run from a window (`BuildBridgeTool`, the four
  `Prow...Tool`), and a `<Name>Session`, which keeps a window open beside
  Revit and is its way to the model (`BridgeBuilderSession`,
  `ProwSession`).
* **Dialogs**: `pymep_merge_pipes.xaml` -> `src/DCAutomate/UI/MergePipesWindow.xaml`
  with `x:Class="DCAutomate.UI.MergePipesWindow"` and a code-behind
  `MergePipesWindow.xaml.cs`.

## 4. A command

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>Modelling > Quick Merge (port of 02b_QuickMerge.pushbutton/script.py).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class QuickMergeCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "QuickMerge");
            ...
            if (picked.Count == 0)
            {
                Forms.Alert("Nothing selected.", exitscript: true);
                throw Script.Exit();          // tells the compiler the code stops here
            }
            using (var t = new Transaction(Doc, "Quick merge pipes"))
            {
                t.Start();
                ...
                t.Commit();
            }
            log.Log("### Done");
            log.Close();
        }
    }
}
```

`Doc`, `UiDoc`, `UiApp` are properties of the command (`revit.doc`,
`revit.uidoc`, `__revit__`); lib code that used the pyRevit globals reads
`Session.Doc` / `Session.UiDoc` / `Session.UiApp`. The script body runs
top to bottom in `Run()`; module-level functions of the script become
private methods (or nested static classes) of the command.

How a run ends, exactly as under pyRevit: `Run()` returning = succeeded;
`throw Script.Exit();` (= `script.exit()`) = cancelled, silently; any other
exception = traceback in the output window + cancelled.

## 5. pyRevit -> DCAutomate

| pyRevit / Python | C# |
| --- | --- |
| `revit.doc`, `revit.uidoc`, `__revit__` | `Doc`, `UiDoc`, `UiApp` (command) / `Session.Doc`, `Session.UiDoc`, `Session.UiApp` |
| `script.exit()` | `throw Script.Exit();` |
| `output = script.get_output()` | `Output output = Script.GetOutput();` |
| `output.print_md(text)` | `output.PrintMd(text)` |
| `output.print_table(table_data=rows, columns=[..], title="..")` | `output.PrintTable(rows, new[] { .. }, title: "..")` - rows are `IEnumerable<IEnumerable<object>>` (`List<object[]>`, `List<List<object>>`) |
| `output.linkify(id)`, `output.linkify(ids, title=..)` | `output.Linkify(id)`, `output.Linkify(ids, title)` - returns Markdown link text for `PrintMd` / table cells |
| `output.update_progress(i, n)` | `output.UpdateProgress(i, n)` |
| `output.self_destruct(s)`, `.hide()`, `.show()`, `.close()` | `SelfDestruct(s)`, `Hide()`, `Show()`, `Close()` |
| `log = pymep_log.Logger(output, "Name")`; `log("..")`; `log.close()` | `var log = new Logger(output, "Name");` `log.Log("..");` `log.Close();` - pass `log.Log` where a function wants a log callback (`Action<string>`) |
| `log.log_path`, `log.keep_open` | `log.LogPath`, `log.KeepOpen` |
| `forms.alert(msg)` | `Forms.Alert(msg)` |
| `forms.alert(msg, title=.., sub_msg=.., expanded=.., footer=.., warn_icon=False)` | `Forms.Alert(msg, title: .., subMsg: .., expanded: .., footer: .., warnIcon: false)` |
| `forms.alert(msg, exitscript=True)` | `Forms.Alert(msg, exitscript: true); throw Script.Exit();` |
| `forms.alert(msg, yes=True, no=True)` -> bool | `Forms.Alert(msg, yes: true, no: true)` -> `bool` |
| `forms.alert(msg, ok=False, yes=True, no=True, exitscript=True)` | same named arguments; throws the exit itself on No / close |
| `forms.alert(msg, options=["A", "B"])` -> chosen text or None | `Forms.Alert(msg, new[] { "A", "B" })` -> the option string or `null` |
| `forms.SelectFromList.show(items, title=.., button_name=.., multiselect=False)` | `Forms.SelectFromList(items, title: .., buttonName: ..)` -> item or `null` |
| `forms.SelectFromList.show(items, multiselect=True, ...)` | `Forms.SelectManyFromList(items, ...)` -> `List<T>` or `null` |
| `name_attr="Name"` / option objects | `name: x => x.Name` (the text shown per item); `isChecked: x => ..` pre-ticks |
| `forms.ask_for_string(default=.., prompt=.., title=..)` | `Forms.AskForString(@default: .., prompt: .., title: ..)` -> text or `null` |
| `forms.CommandSwitchWindow.show(opts, message=..)` | `Forms.CommandSwitch(opts, message)` |
| `forms.pick_file(file_ext="csv", init_dir=.., title=..)` | `Forms.PickFile("csv", initDir: .., title: ..)` -> path or `null` |
| `forms.pick_file(files_filter="CSV (*.csv)|*.csv", multi_file=True)` | `Forms.PickFiles(filesFilter: "..")` -> `List<string>` or `null` |
| `forms.save_file(file_ext=.., default_name=..)` | `Forms.SaveFile(fileExt: .., defaultName: ..)` |
| `forms.pick_folder(title=..)` | `Forms.PickFolder(title)` |
| `with forms.ProgressBar(title=.., cancellable=True, step=..) as pb:` `pb.update_progress(i, n)`, `pb.cancelled` | `using (var pb = new Forms.ProgressBar(title, cancellable: true, step: ..)) { pb.UpdateProgress(i, n); pb.Cancelled }` |
| `class W(forms.WPFWindow)` + `W().ShowDialog()` | a compiled window class, section 6 |
| `revit.get_selection()` `.element_ids` `.elements` `.set_to(ids)` | `RevitSelection.Get()` `.ElementIds` `.Elements` `.SetTo(ids)` |
| `with revit.Transaction("name"):` | `RevitTx.Run(Doc, "name", () => { ... });` |
| `with Transaction(doc, "name") as t: t.Start() ... t.Commit()` | `using (var t = new Transaction(doc, "name")) { t.Start(); ... t.Commit(); }` |
| `pymep_revit.quiet(t)` | `RevitUtil.Quiet(t)` |
| `with EnterFinishesPick(uiapp):` | `using (new EnterFinishesPick(UiApp)) { ... }` |
| `class F(ISelectionFilter)` with a one-line `AllowElement` | `new PickFilter(e => e is Pipe)` - or port the class, nested in the command |
| `except OperationCanceledException:` (Esc during a pick) | `catch (Autodesk.Revit.Exceptions.OperationCanceledException)` |
| `eid.IntegerValue` / `eid.Value` / `id_value(eid)` | `RevitUtil.IdValue(eid)` (a `long`) |
| `ElementId(n)` / `make_id(n)` | `RevitUtil.MakeId(n)` |
| `int(BuiltInCategory.OST_X)` compared with a category id | `RevitUtil.CatValue(BuiltInCategory.OST_X)` vs `RevitUtil.IdValue(cat.Id)` |
| `os.startfile(p)`, `webbrowser.open(p)`, `Process.Start(p)` | `Shell.Open(p)` (`Shell.Reveal(p)` = show in Explorer) |
| `traceback.format_exc()` | `Py.FormatExc(ex)` |
| `os.path.join(os.path.dirname(__file__), "x.html")`, `script.get_bundle_file(..)` | `Script.ContentFile("folder", "x.html")` (bundled files live under `content/`) |
| `pymep_config.load_settings()` / `save_settings(s)` | `Config.LoadSettings()` / `Config.SaveSettings(s)` (a `JObj`) |
| `pymep_config.get_export_folder(doc.Title)` | `Config.GetExportFolder(doc.Title)` |
| `sessionmgr.reload_pyrevit()` | not needed - ask before porting such a line |
| `sys._pymep_pipeline` (the Sheets Full Pipeline hand-off) | `PipelineHandoff.Pipe` (may be `null`), `PipelineHandoff.PipeOrEmpty` for `getattr(sys, "_pymep_pipeline", None) or {}` - same keys |
| `exec(compile(open(script).read(), ..))` of another button's script | `RunStep(new OtherCommand())` inside a command - same context, exceptions (`ScriptExit` included) reach the caller |

The dialogs' default title is the running command's bundle name, exactly as
under pyRevit - do not pass a title the Python did not pass.

## 6. A dialog

Copy the XAML **verbatim**, add `x:Class`, keep every `x:Name` and every
handler name (snake_case and all):

```xml
<Window x:Class="DCAutomate.UI.MergePipesWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" ...>
```

```csharp
using System;
using System.Windows;
using System.Windows.Controls;
using DCAutomate.Core;
using DCAutomate.Framework;
using Document = Autodesk.Revit.DB.Document;      // aliases - see below
using ElementId = Autodesk.Revit.DB.ElementId;

namespace DCAutomate.UI
{
    public partial class MergePipesWindow : Window
    {
        public MergePipesWindow(Document doc)
        {
            InitializeComponent();
            Wpf.Setup(this);              // Revit as owner, icon, Esc closes - what forms.WPFWindow did
            ...
        }

        private void on_ok(object sender, RoutedEventArgs e) { ... }
    }
}
```

* `forms.WPFWindow.__init__(self, XAML_PATH)` = `InitializeComponent(); Wpf.Setup(this);`
  The Python `self.some_tb` named elements are the generated fields
  `some_tb`. Results the script read off the window (`dlg.result`) become
  public properties.
* **Never import `Autodesk.Revit.DB` or `Autodesk.Revit.UI` wholesale in a
  file that uses WPF types**: `TextBox`, `ComboBox`, `Grid`, `Line`,
  `Color`, `Visibility`, `TextRange`, `Binding`, `Transform`, `Point`,
  `Rectangle`, `Ellipse`, `Arc`, `Curve`, `View`, `Panel`, `Control`,
  `Selection` ... exist on both sides. Alias the handful of Revit types
  you need (`using XYZ = Autodesk.Revit.DB.XYZ;`).
* Handlers wired in XAML (`SelectionChanged`, `Checked`, `TextChanged`) can
  fire during `InitializeComponent()`, before later-named fields exist -
  Python's dynamic attributes hid this. Null-guard them
  (`if (ok_b == null) return;`).
* Bindings (`{Binding Name}`) need real C# classes with public properties
  where the Python used plain objects / dicts; keep the Python's explicit
  `Items.Refresh()` calls.
* Text the code-behind puts on screen that mentions the product goes
  through `Brand.Text(...)` (section 8). Static XAML text is handled by
  `Wpf.Setup`.
* A dialog shown modelessly (`.Show()`) while Revit keeps working is closed
  by its command; anything still open when a command ends is closed for it.
* If two scripts drive ONE XAML with different code-behind, make one XAML
  copy per window class.
* A `script.exit()` inside a handler is still `throw Script.Exit();`.

## 7. Python semantics (the part that silently changes numbers)

pyMEP ran on **IronPython 2.7**. `DCAutomate.Core.Py` reproduces it:

| Python 2 | C# | note |
| --- | --- | --- |
| `"{} of {:.2f}".format(a, b)` | `Py.Fmt("{} of {:.2f}", a, b)` | keep the ORIGINAL format string; `{:,}` `{:>8}` `{!r}` `{0[key]}` all work |
| `"%s %d %.1f" % (a, b, c)` | `Py.Pct("%s %d %.1f", a, b, c)` | |
| `"{name}".format(name=x)` | `Py.FmtKw("{name}", new Dictionary<string, object> { { "name", x } })` | |
| `str(x)` | `Py.Str(x)` | floats: `"%.12g"` as IronPython does it (`str(3498151.6589)` is `3498151.65890`), `1.0` stays `1.0`, bools `True`/`False`, `None`, ints past 32 bits are longs |
| `repr(x)` | `Py.Repr(x)` | floats: `"%.17g"` (`repr(0.1)` is `0.10000000000000001`), longs end in `L` |
| `round(x)`, `round(x, n)` | `Py.Round(x)`, `Py.Round(x, n)` | half AWAY from zero, returns a float. Never `Math.Round` |
| `int(round(x))` | `Py.RoundInt(x)` | |
| `int(x)` (float) / `int("12")` | `Py.Int(x)` / `Py.Int(s)` | truncates / raises `ValueError`; nan -> `ValueError`, inf -> `OverflowError`; `Py.Long(x)` past 32 bits |
| `float(s)` | `Py.Float(s)`, `Py.TryFloat(s, out d)` | never culture-sensitive |
| `a // b`, `a % b` | `Py.FloorDiv(a, b)`, `Py.Mod(a, b)` | floor, sign of the divisor |
| `a / b` on two ints | `Py.FloorDiv(a, b)` **unless** the module has `from __future__ import division` | check the top of every module |
| `math.floor(x)`, `math.ceil(x)` | `Math.Floor(x)`, `Math.Ceiling(x)` | floats in Python 2 too |
| `s.split()`, `s.split(",")`, `s.strip()`, `s.splitlines()` | `Py.Split(s)`, `Py.Split(s, ",")`, `Py.Strip(s)`, `Py.SplitLines(s)` | .NET namesakes differ |
| `s.startswith(p)`, `p in s`, `s.find(p)` | `Py.StartsWith`, `Py.In`, `Py.Find` | ordinal - the .NET defaults are culture-sensitive |
| `s.lower()`, `s.upper()` | `s.ToLowerInvariant()`, `s.ToUpperInvariant()` | |
| `s[a:b]`, `lst[a:b]`, `lst[-1]` | `Py.Slice(s, a, b)`, `Py.Slice(lst, a, b)`, `Py.At(lst, -1)` | |
| `d.get(k, dflt)`, `d.setdefault(k, v)`, `d.pop(k, None)` | `Py.Get(d, k, dflt)`, `Py.SetDefault(d, k, v)`, `Py.Pop(d, k)` | |
| `sorted(xs, key=f)`, `xs.sort(key=f, reverse=True)` | `Py.Sorted(xs, f)`, `Py.Sort(xs, f, reverse: true)` | STABLE; strings ordinal; a key may be a value tuple. Never `List.Sort` (unstable) |
| `min(xs, key=f)`, `max(xs, key=f)` | `Py.MinBy(xs, f)`, `Py.MaxBy(xs, f)` | first winner on ties |
| `if x:` | `Py.Truthy(x)` or the explicit test | `None`, `0`, `0.0`, `""`, empty containers are false |
| `raise ValueError(..)`, `KeyError`, `RuntimeError`, `TypeError`, `AttributeError`, `IndexError`, `OverflowError`, `ZeroDivisionError` | `throw new ValueError(..)` ... | classes in `DCAutomate.Core` - do not nest private copies |
| `except Exception:` | `catch (Exception)` - **but** see below | |
| `math.degrees`, `radians`, `hypot`, `copysign` | `Py.Degrees`, `Py.Radians`, `Py.Hypot`, `Py.CopySign` | IronPython's arithmetic: `r / (pi / 180)`, `d * (pi / 180)` |

More rules:

* **Culture**: every number -> text and text -> number conversion is
  invariant. Never `x.ToString()`, `double.Parse(s)`, `string.Format(..)`,
  `$"{x}"` on a number without `Py.Inv` - a German Windows must print
  `1.5`. Prefer `Py.Fmt` / `Py.Str` / `Py.F(x, 2)`.
* **Ints vs floats**: keep them as the Python had them. `1` and `1.0` print
  differently and divide differently.
* **`script.exit()` is not an `Exception` in Python.** `except Exception:`
  does not stop it, `catch (Exception)` does. When a `try` body can leave
  the script (`script.exit()`, an alert with `exitscript`, a helper that
  does either) write `catch (Exception ex) when (!(ex is ScriptExit))`. A
  bare `except:` does catch it - plain `catch (Exception)` there.
* **`params object[]` trap**: `Py.Fmt("{}", list)` spreads a `object[]`
  into the arguments. Pass one array / list argument as `(object)list`.
* **Dictionaries** keep insertion order (`Dictionary`, `JObj`) - iterate
  them the way the Python did. A Python `set` that is iterated for output
  becomes a `List` + `HashSet` pair (or `Distinct()`), so the order is the
  insertion order. Where the set's order decides a result and not just a
  listing - `min()` over a set of numbers - walk it in IronPython's order:
  `LandXmlPlace2.SetOrder` (ints and floats).
* **Tuples** become value tuples `(double x, double y)`; a function
  returning `None` or a tuple returns a nullable tuple.
* **Text files**: `PyFile.Read(path)` (`open(p).read()`, newlines as `\n`),
  `PyFile.Write(path, text)` (text mode: `\n` -> CRLF on Windows, UTF-8
  without BOM), `PyFile.Append`. CSV: `PyCsv.Reader / DictReader /
  FormatRow`, `Csv.WriteCsv / ReadCsvDicts`.
* **JSON**: `Json.Parse / Load / Dumps / Dump` behave like Python's `json`
  (and pyMEP's ASCII-safe writer). Objects are `JObj` (ordered), arrays
  `JArr`. **Whole numbers come back as `long`, never `int`** - `(int)obj`
  on a boxed long throws; use `JObj.GetInt / GetLong / GetDouble / GetStr /
  GetBool / GetObj / GetArr` or `Py.Float(obj)`.
* **Invisible characters**: never put zero-width / private-use / BOM
  characters in a source file - write a backslash-u escape. (Beware: some
  editors and tools decode such escapes while saving; a conformance test
  catches what slips through. `(char)0x200B` is always safe.)
* IronPython conveniences to spell out: `out` parameters came back as
  tuples (`ok, res = curve.Intersect(c2)`), indexed properties were
  subscripts (`elem.Parameter[bip]` -> `elem.get_Parameter(bip)`,
  `elem.Geometry[opts]` -> `elem.get_Geometry(opts)`,
  `elem.BoundingBox[view]` -> `elem.get_BoundingBox(view)`), `ConnectorSet`
  and friends are non-generic (`foreach (Connector c in set)`), and
  `isinstance(x, Pipe)` is `x is Pipe`.

### 7.1 IronPython 2.7.12 is the reference - quirks included

`Py.Str`, `Py.Repr`, `Py.Fmt`, `Py.Pct`, `Py.Round`, `Py.Int`, `Py.Float`,
the math helpers, `Py.Strip` / `Split` / `SplitLines`, `Json.Dumps` and
`PyCsv.FormatRow` are ports of IronPython 2.7.12's own code
(`src/DCAutomate.Core/PyIron.cs`: `DoubleOps`, `Int32Ops`, `BigIntegerOps`,
`StringFormatter`, `NewStringFormatter`, `StringFormatSpec`, `MathUtils`,
the `csv` writer; Apache 2.0) calling the same .NET methods, so they print
what pyRevit printed on the same runtime (.NET Framework 4.8 for Revit
2022-2024, .NET 8 for 2025+). `tests/DCAutomate.Tests/PyIronGeneratedTests.cs`
holds about 40,000 cases whose expected text IronPython 2.7.12 computed on
.NET 8, and `tools/pyparity.ps1` (section 9) runs the same cases against
IronPython on either runtime.

**The two runtimes print differently, and so did pyMEP.** IronPython
itself gives another text on .NET Framework for about 1,100 of those cases,
because the .NET number formatter changed underneath it: `repr(1.115)` is
`1.115` on Revit 2022-2024 and `1.1150000000000000` on 2025+,
`str(3498151.6589)` is `3498151.6589` and `3498151.65890`. The helpers
follow on both without any switch of their own. Two spots need the runtime
looked at, both found by the parity check:

- `float("-0.0")` keeps its sign in IronPython although .NET Framework's
  parser drops it, so `PyIron.LiteralParseFloat` and `Json.Parse` put it
  back.
- `"%c"` of a long goes through the runtime's own `BigInteger` to `char`
  operator. .NET 7 and later have one; .NET Framework has none, and there
  IronPython refuses a long with a `TypeError`. `PyIron` asks the runtime
  which it is. (A long that fits 32 bits is an int to DCAutomate - see the
  table of deliberate differences - so only larger values show it.)

**Never "correct" these towards CPython.** What looks like a bug is what
the user saw in pyMEP. Surprising cases (IronPython 2.7.12 on .NET 8, CPython 3
for comparison; the first two rows read like CPython on .NET Framework):

| expression | IronPython | CPython 3 |
| --- | --- | --- |
| `repr(0.1)`, `repr(304.8)` | `0.10000000000000001`, `304.80000000000001` | `0.1`, `304.8` |
| `str(3498151.6589)` | `3498151.65890` | `3498151.6589` |
| `"{:.2f}".format(325.125)`, `"{:.3f}".format(-4.9365)` | `325.13`, `-4.937` (ties away from zero, 15 digits) | `325.12`, `-4.936` |
| `"{:.2f}".format(123456789012345.678)` | `123456789012346.00` (15 significant digits) | `123456789012345.67` |
| `u"1{0:032.9f}".format(1e15 + 0.5)` (Bulk Change sort key) | `10000001000000000000000.000000000` | `10000001000000000000000.500000000` |
| `"%.2f" % (1e15 + 0.5)` | `1000000000000000.50` (`%` is exact) | same |
| `"{:.3g}".format(1234.5)` | `1.24e+03` | `1.23e+03` |
| `"{:g}".format(1e-05)`, `"{:G}".format(1e-10)` | `0.00001`, `0` | `1e-05`, `1E-10` |
| `"{:#g}".format(1.5)` | `1.5` | `1.50000` |
| `"{:.3}".format(0.123456)` | `0.12` | `0.123` |
| `"{:.2f}".format(True)`, `"{:5}".format(True)` | `1`, `    1` | `1.00`, `    1` |
| `"{:d}".format(1.5)` | `ValueError: Unknown format code 'd' for object of type 'float'` | same |
| `"%x" % -2147483648` | `-(0000000` | `-80000000` |
| `"%c" % 65536`, `"%c" % True` | `OverflowError`, `TypeError` | U+10000, `\x01` |
| `repr(99999999999999984.0)` | `ValueError: Valid values are between 0 and 99, inclusive.` | `9.999999999999998e+16` |
| `round(1e17, 6)` then `repr` | the same `ValueError` | `1e+17` |
| `int(float("inf"))`, `int(float("nan"))` | `OverflowError`, `ValueError` | same |
| `float("inf ")`, `float(" inf")` | `ValueError`, `inf` | `inf`, `inf` |
| `u"\x1c x\u3000".strip()` | `u"\x1c x"` (whitespace is .NET's `char.IsWhiteSpace` minus U+001C-U+001F) | `"x"` |
| `u"a\x0bb\x0cc\x1cd\x85e".splitlines()` | splits only on `\n`, `\r`, `\r\n`, U+2028 | splits on all of them |
| `json.dumps(x, indent=2)` | every `,` before a line break is `", "` (lines end in a space) | `","` |
| `json.dumps(u"caf\xe9")` (ensure_ascii) | crashes (`UnicodeEncodeError`) | `"caf\u00e9"` |
| `math.degrees(1e308)` | `OverflowError: math range error` | `inf` |

Rules that follow from it:

- `int(text)` is `Py.Int(s)` (32 bits) or `Py.Long(s)` (64 bits). Both read
  text the way IronPython's own parser does - whitespace around the number
  and after the sign, Arabic-Indic digits - and raise its two `ValueError`
  texts: `invalid literal for int() with base 10: '<repr>'` and, for a
  trailing `L` among others, `invalid integer number literal`.
- A writer whose Python calls the standard `json` module escapes DEL as
  `\u007f`; a `pymep_json` writer leaves it raw. Bridge and COBie files are
  written by the standard module, so their writers replace DEL after
  `Json.Dumps`; every other writer leaves it alone.
- `json.dumps(indent=N)` keeps `", "` in front of every line break unless
  the Python passes `separators`. Only `pymep_vt_schema` does
  (`VtSchema.Dumps` passes `itemSeparator: ","`).
- Use the Core exception classes (`ValueError`, `TypeError`, ...) and
  `Py.Hypot` / `Py.Radians` / `Py.Degrees`, never a private copy: the shared
  ones follow IronPython's formulas to the last bit (`x * (pi / 180)`, not
  `x * pi / 180`) and raise its `OverflowError` where it does.
- `tests/DCAutomate.Tests/JsonWritersTests.cs` holds every JSON file layout
  byte for byte as IronPython wrote it; a new writer gets its case there.
- A .NET enum never equals an int in IronPython (`c.Shape == 0` is always
  False; `int(c.Shape) == 0` works), and only the int 0 converts into an
  enum argument (`note.AddLeader(1)` raises `TypeError`). Where the Python
  compares an enum with a number or passes a number for one, what
  IronPython did with it is a pyMEP bug. The two places so far
  (`get_od`'s round connector, Annotate's leader side) do what was meant
  and are in section 13.3.
- `os.path.getmtime` is `PyFile.GetMtime`: an int of whole seconds
  (IronPython's `stat` cuts the file time off). Never read a file time
  with fractions where the Python sorted, compared or stored one.
  `os.path.getsize` is a long.
- Code inside `try: ... except Exception: pass` is where pyMEP fails
  without anybody noticing: a name Revit does not have, an argument
  IronPython will not convert, a format an int refuses. Check what the
  block really did under IronPython before porting what it was meant to
  do; when the two differ it is a pyMEP bug, and section 13.3 says how
  those are handled.
- `el.Name` cannot be read under IronPython on an element type, a room,
  space or area, a form, an array or an HVAC zone: those classes declare
  `Name` again with a setter only, so the plain read raises
  `AttributeError` and `getattr(el, "Name", d)` gives `d`. Where the
  Python reads `.Name` bare on something that can be one of them, pyMEP
  got the error or the fallback; DCAutomate reads the name. Section 13.3
  lists the places and what a real name changed in each - reading it is
  not always the whole fix (a wall instance's `Name` is its type's name,
  families share type names). `Element.Name.GetValue(el)` and
  `Element.Name.__get__(el)` do read the name in pyMEP too.
- A Python long - a whole number past 32 bits - handed to a .NET method
  with an `int` and a `double` overload goes to the double one:
  `Parameter.Set(int(v))` becomes `Set(double)` there, which Revit refuses
  on an Integer parameter. DCAutomate refuses such a number with its reason
  before the write (section 13.3).

Deliberate differences - the only places DCAutomate does not follow
IronPython:

| case | IronPython | DCAutomate | why |
| --- | --- | --- | --- |
| an int or long with a float presentation and a precision: `"{:.3f}".format(5)` | `ValueError: Precision not allowed in integer format specifier` | `5.000` (formats `float(n)`; `{:.2d}` still raises) | a C# argument typed `int` may have been a float in pyMEP; the two pyMEP cases that hit it (Place Pipes' rescue dialog and Place Structures' "No georeference" alert, whole-number origin) are bugs nobody wants kept |
| JSON with `ensure_ascii=True` and non-ASCII text | crashes | escapes `\uXXXX` as CPython / `pymep_json` do | pyMEP's own writer (`pymep_json`) already works around the crash |
| JSON object key order | dict hash order | insertion order (`JObj`), or sorted with `sort_keys` | files are equal in content, not in key order; everything pyMEP reads back is order-free |
| `System.Int64` values (`ElementId.Value` on Revit 2024+) | repr `5L` | an `int` when it fits 32 bits, a long (`L`) past it | the C# type does not say whether the Python value was an int or a long |
| `float32` / `decimal` arguments | `SingleOps` / `Decimal` formatting | converted to the double with the same shortest text | pyMEP never formats them |
| `int(text)` past 64 bits (`Py.Long`), past 32 bits (`Py.Int`) | a long of any size | `ValueError` with the invalid-literal text; a .NET `OverflowException` from `Py.Int` | no stored id or count in pyMEP's data is that large; ids are read with `Py.Long` |
| `float(None)` | `SystemError` (a .NET null reference) | `TypeError` | every caller catches `Exception`; the text is never shown |
| number formatting culture | the thread culture in a few `ToString()` calls | invariant | a German Windows must print `1.5` |

`Py3` (`Py3.Repr`, `Py3.Str`, `Py3.Round`) is the CPython 3 behaviour
(shortest round-trip repr, half-even rounding) - only for code ported from
CPython 3 scripts (`conduit_analysis/`), never for IronPython code.

## 8. Names on screen: pyMEP -> DCAutomate

The product is called **DCAutomate** on screen; **data keeps its pyMEP
names** so an existing project carries on without migration.

* Keep the ported strings as they are (`"pyMEP - Merge Pipes"`). The
  framework swaps the visible product name at the point of display:
  `Forms.*` (messages, titles, options), `Output.PrintMd` / table titles
  and headers, `Logger`, and `Wpf.Setup` for a window's title and static
  texts.
* `Wpf.Setup`'s pass (`Wpf.Rebrand`) walks the window once and changes
  each text where it stands. Two things about WPF's text blocks shape it:
  * It loops over copies of what it walks. A run's new text changes the
    collection the loop is in, the loop throws at its next step, and
    `Setup` swallows what the pass throws - so up to v1.16 the pass ended,
    unnoticed, at the first text block it changed. One layout had more to
    change after that point: the Ribbon Panels page of Settings said "the
    pyMEP tab" in every version before v1.17.
  * A block given its text as `Text="..."` is changed through `Text`, and
    only a block written in runs has its runs changed. Until a block has
    been measured once its `Text` does not follow a change to the run it
    holds, so a pass that changed the run left `Text` saying the old name
    under a block that showed the new one.

  The picture run fails a pictured window that still names the product
  the old way in a text of its own (`Pictures.OldNames`, by `Brand.Text`
  itself, reading what a block shows), after trying that check and the
  pass on a window it makes for the purpose (`Pictures.ProveOldNames`).
  `DialogShotsTests` holds every layout's texts to the properties the
  pass reads.
* Text the framework cannot see is wrapped by hand in `Brand.Text(...)`:
  **transaction names**, `TaskDialog`s built directly, text assigned to
  controls from code-behind, text written into exported files that a
  person reads.
* **Never change data identifiers**: `pyMEP_settings.json`,
  `%APPDATA%\pyRevit\pyMEP_exports`, the shared parameter `pyMEP_Network`,
  the group `pyMEP COBie`, `pyMEP_TopoCut...`, `pymep_version`, JSON
  `kind` values, registry / file names, view / filter / type names the
  tools create or look up. `Brand.Text` leaves anything that looks like an
  identifier, path or file name alone.
* Reword only what would now be untrue: "reload pyRevit" -> "restart
  Revit"; "the extension" -> "the add-in"; a message citing a pyMEP version
  number. Paths under `%APPDATA%\pyRevit` are still true - keep them.
* Two wordings keep the name pyMEP because they mean the other product:
  "older pyMEP" (a model or file made by an earlier pyMEP has no recorded
  original, a different layout, ...) and "pyMEP v1.2.3" - a three-part
  version is pyMEP's, DCAutomate's have two parts (the import log names the
  version that wrote the file). `Brand.Text` leaves both alone;
  `tests/DCAutomate.Tests/FrameworkCoreTests.cs` holds the cases.

## 9. Tests

* Port every test of the matching `tests/test_*.py` one to one into
  `tests/DCAutomate.Tests/<Class>Tests.cs` (xUnit; same cases, same expected
  values, test names carried over in PascalCase or snake_case). The code
  under test therefore has to live in `src/DCAutomate.Core`.
* Two of pyMEP's test files have no counterpart because the compiler does
  their job here: `test_defined_names.py` (a name used but defined nowhere
  is a build error in C#) and `test_wpf_imports.py` (the order in which a
  script imports WPF does not exist as a problem).
* Many Python tests pull pure functions out of Revit-importing modules /
  scripts by AST. Port those functions into the Core half of the module;
  for helpers that live in a *script*, create
  `src/DCAutomate.Core/Lib/<Name>Logic.cs` (`public static class <Name>Logic`,
  namespace `DCAutomate.Lib`) and have the command call it.
* Where a Python test drives Revit-facing logic through a fake object
  (duck typing), write that logic against a small interface in Core, give
  it a thin Revit adapter in `src/DCAutomate`, and port the test with a fake
  implementation.
* `python3` (with numpy) is installed and the Python sources import fine
  outside Revit for the pure modules: use them to produce golden values
  for extra differential checks where a module has little test coverage.
  Remember CPython 3 differs from IronPython 2.7 (`round`, `/`, `str` of
  floats) - the port follows IronPython.
* **Golden doubles**: compare a computed double with a golden value through
  `Ulp.Same(expected, actual)` / `Ulp.IsSame` (tests/DCAutomate.Tests/Ulp.cs),
  never by comparing bits yourself. `sin`, `cos`, `atan2`, `pow` and their
  relatives come from the platform's maths library, and Windows and Linux
  disagree in the last digit for some inputs; the tests run on both. The
  helper is exact on Linux, where the golden values are made, and allows
  about nine significant digits elsewhere.
* Tests touching `Config` / `Updater` statics or `%APPDATA%` go in
  `[Collection("config")]` and use `ConfigSandbox`.
* `tools/check.sh` must end with all six years building and every test
  passing.
* **Number text against IronPython itself**: `tools/pyparity.ps1 -Framework
  net48|net8.0` hosts IronPython 2.7.12 on that runtime
  (`tools/PyParity/Host`), lets it compute the expected text of every case
  of `tools/PyParity/gen.py`, and runs the Core helpers against them
  (`tools/PyParity/Check`). It ends with "IronPython parity on <framework>:
  N cases, M differences" and fails unless M is 0. net8.0 runs anywhere
  (`pwsh tools/pyparity.ps1 -Framework net8.0`); net48 needs Windows, and
  the build server runs both on every push. A new case goes into `gen.py`;
  `PyParityHost gen.py tests/DCAutomate.Tests/PyIronGeneratedTests.cs --xunit`
  on .NET 8 then rewrites the checked-in tests. IronPython is restored for
  these two programs only - nothing of it ships.
* **Dialogs** have a check of their own on Windows, `tools\uismoke.ps1`
  (the build server runs it): `tests/DCAutomate.UiSmoke` loads each year's
  built add-in the way the loader does and brings up the layout of every
  dialog on that year's runtime - base class constructed, the dialog's own
  constructor skipped, `InitializeComponent()`, measure and arrange. It
  fails on a layout that does not load (a missing resource, a value WPF
  refuses, a layout the runtime cannot find). It cannot judge a dialog whose
  handlers fire while the layout loads and need what the constructor sets
  up; it says so instead of passing it. Keep handlers that can fire during
  loading (`Checked`, `SelectionChanged`, `TextChanged` on a control with a
  value in the XAML) safe to run before the constructor's own lines.
* **A dialog that needs nothing of Revit can be looked at** on the build
  server, where nobody has Revit. Hand it its data as plain words (a class
  in Core) instead of Revit objects, call `Wpf.Setup(this, setOwner: live)`,
  and give its class a `public static <Window> Preview(string stage)` that
  makes it on a made-up model - and, for a picture that shows more than
  the dialog as it opens, a `public void Go(string step)` that does what
  somebody at the dialog would. Each line of
  `tests/DCAutomate.UiSmoke/dialogs.txt` (`name | window | stage | size |
  steps`) is then a picture: the `window` job runs `tools\pictures.ps1`,
  which opens the real dialog (`Pictures.Dialogs`), walks the steps and
  saves it beside the pictures of the PRoW Bridge window, an open
  drop-down as a picture of its own. `tools/prow/window_pictures.sh`
  fetches them all from the job's log. `DialogShotsTests` holds the list
  to account: the window can be opened so, the stage is one it has, and
  every step does something. `DuplicatePlaceWindow` is the first.
* **A dialog that asks Revit for things while it is open** is taken off
  Revit through a host: an interface beside the dialog with what it asks
  as plain words, the command as the host in Revit, and a host that does
  nothing for the picture. `SettingsWindow` is the first
  (`ISettingsHost`: its alerts and its one question, the folder picker,
  the ribbon, the tools on a panel, the session switch; `SettingsCommand`
  is the host). Its made-up settings are a file in a folder of their own
  (`Config.AppDataOverride`, removed when the window closes), so a
  picture neither reads nor writes the machine's settings. Every page of
  it is pictured, not only the one that changed last.
* **A window that took over from a page** is held to the page itself.
  `BridgeBuilderWindow` is the first: what the page's script did is a
  class in Core with no window in it (`BridgeBuilder`), and
  `tools/bridge/builder_golden.js` opens the page in Chromium, takes it
  through a few hundred steps and writes down what it shows after each
  (`tests/DCAutomate.Tests/Golden/bridge-builder.json`).
  `BridgeBuilderTests` replays the steps on the class and compares, so a
  difference is a difference from the page and not from a reading of it.
  The script needs Node with Playwright, which the build server does not
  have: run it by hand after a change to the page and check the JSON in.
  The window itself is pictured like a dialog (`BridgeBuilder.PreviewStages`
  and `Steps` are its stages and steps), through `IBridgeBuilderHost` as
  the Settings window is through its host.

## 10. Revit API differences between 2022 and 2027

The Python handled API changes with `try/except` or `hasattr`; C# decides
at compile time. Use `#if REVIT2024_OR_GREATER ... #else ... #endif` and
keep both behaviours. Known breaks:

| area | old | new |
| --- | --- | --- |
| element ids | `IntegerValue`, `new ElementId(int)` (gone in 2026) | `Value`, `new ElementId(long)` (2024+) -> `RevitUtil.IdValue / MakeId` |
| parameter groups | `BuiltInParameterGroup`, `Definition.ParameterGroup` (gone in 2025) | `GroupTypeId`, `GetGroupTypeId()` (2022+) |
| parameter types | `ParameterType` (gone in 2023) | `SpecTypeId`, `GetDataType()` (2022+) |
| units | `DisplayUnitType` (gone in 2022) | `UnitTypeId` / `ForgeTypeId` - all years |
| toposolids | - | `Toposolid` exists from 2024 only |
| slab shape editing | `floor.SlabShapeEditor`, `DrawPoint` | `GetSlabShapeEditor()`, `AddPoint` (2024+) |
| floors | `doc.Create.NewFloor` (gone in 2023) | `Floor.Create` (2022+) |
| where a view lands on its sheet | nothing (2022): `ProwRevit.ProjectionOf` takes the viewport's box to be centred on the crop region or on what the view shows | `View.GetModelToProjectionTransforms`, `Viewport.GetProjectionToSheetTransform` (2023+) |

Where a tool needs an API a Revit year does not have, that year's build
shows the same "not available" message the Python showed there.
When in doubt, compile all six years - the reference assemblies are the
authority, not this table.

## 11. Working in parallel

Several people (or agents) port at once, each in their own worktree:

* Create only the files of your own package. **Do not edit shared files**:
  anything under `Framework/`, `src/DCAutomate.Core/*.cs` (the top level),
  the project files, `content/ribbon.json`, existing tests. If the
  framework lacks something or has a bug, say so in your report instead of
  patching around it - a private workaround in 20 places is worse than one
  fix.
* Depend only on what is already in the repository. A module that another
  package of the same wave is porting does not exist yet for you.
* Finish with `tools/check.sh` green, commit on your branch, and report:
  files created, tests ported (count), anything not ported or ported with
  a deviation (and why), framework gaps, and open questions.

## 12. Install, update, release

pyMEP was a folder pyRevit scanned; an update overwrote it and pyRevit
reloaded. A compiled add-in cannot work that way - Revit locks the DLL it
has loaded and asks about every unsigned DLL it has not seen. So:

* Each version lives in a folder of its own,
  `%APPDATA%\DCAutomate\versions\<name>`, and
  `%APPDATA%\DCAutomate\current.txt` names the one Revit starts.
* Revit's manifest names `DCAutomate.Loader.dll` (`src/DCAutomate.Loader`), which
  reads that file, loads `bin\R<year>\DCAutomate.<version>.dll` from the
  version folder and calls `DCAutomate.Framework.App`. If that version does not
  start it tries the others, newest first.
* `Updater` (the port of `pymep_update`) keeps pyMEP's flow and messages -
  resolve the newest release, download, verify, deploy - but "deploy" means
  a new version folder plus moving the pointer, and "reload pyRevit" became
  switching the ribbon over in the running session (`App.SwitchTo`) or
  restarting Revit.
* The loader is frozen: see `CLAUDE.md` before touching it.
* The product was called DCForge up to v1.2 and DCAccelerate in v1.3
  (`Brand.FormerNames`), and a copy installed under one of those names is
  carried across rather than left behind. Its loader only starts
  `bin\R<year>\<name>.<version>.dll` with the class `<name>.Framework.App`,
  so every package holds that assembly for each name beside the add-in
  (`src/DCAutomate.Handover`, built once per name: it starts the DCAutomate
  build next to it, nothing else), and its Install Update only sees a
  release that carries `<name>.zip`, so every release carries the package
  under each of those names as well. A copy that came across this way runs
  from the earlier name's folder; `Updater.RunningFrom` is told so at
  start-up and the updater then installs later versions there too. The
  setup removes the earlier names and puts everything under DCAutomate's
  own. `CLAUDE.md`, "The names before this one", says what has to be kept
  for this to go on working.

`installer/README.md` describes the setup and the build; `CLAUDE.md` the
release flow.

## 13. Differences from pyMEP

Everything below was checked against the code as it is now. Number text,
JSON text and the other IronPython runtime quirks are section 7.1, not
repeated here. Groups follow the ribbon (`content/ribbon.json`); "All
tools" comes first and the console tool outside the ribbon last.

What was compared mechanically and found identical: the 20 panel titles,
the 61 button titles and authors, the order of panels and buttons (the
order pyMEP's startup hook sorted the tab into), all 37 dialog layouts
apart from the root line carrying `x:Class`, and all 118 icons (byte for
byte). The three bundled HTML pages differ only where visible text names
the product. One of the 61 buttons has gone since, with its two icons:
Build Bridge, which the Bridge Builder window took over (13.2, Bridges),
so 60 of pyMEP's buttons and 116 of its icons are on the ribbon. The two panels after them are DCAutomate's own (13.2): PRoW
Bridge, with its one button, its window, its two dialogs, its two icons
and its markup set, and View, with its two buttons, its dialog and its
four icons.

### 13.1 Left behind on purpose

These served pyRevit or the external Python and mean nothing in a
compiled add-in. Of pyMEP's 2004 Python functions, the ones listed here
are the only ones without a C# counterpart.

**All tools**

* The `sys.modules` purge at the top of the scripts (pyRevit reload
  plumbing), `XAML_PATH` / `__file__` lookups of dialog files, and the
  `__title__` / `__author__` / `__doc__` module globals (the ribbon reads
  `content/ribbon.json`).
* API fallbacks that only ran on Revit 2021 and older: `DisplayUnitType`,
  `UnitType`, `LabelUtils.GetLabelFor`, `FormatOptions.DisplayUnits`, the
  `ParameterType` / `BuiltInParameterGroup` branches where every built year
  takes the `SpecTypeId` / `GroupTypeId` one, `doc.Create.NewFloor` and
  similar. Where the Python's `try` / `hasattr` chose per year, the C#
  chooses at compile time (section 10).
* pyMEP's `test_defined_names.py` and `test_wpf_imports.py` (section 9).
* The startup hook (`startup.py`, `_reorder_pymep_panels`). DCAutomate builds
  the tab in the hook's order directly; its other job, turning named stack
  buttons into big icon-only ones, is `RibbonBuilder.DressIconOnly` at the
  first idle. `RibbonBuilder.ReorderPanels` runs only after an update has
  switched a running session over (`App.SwitchIn`).

**Setup**

* Settings: the "conduit_analysis folder" and "Python executable" fields
  and their keys `script_folder` / `python_exe` (`get_script_folder`,
  `get_python_exe`, `on_browse_script`). Nothing runs an external Python.
  The keys stay in a shared settings file untouched.

**Electrical - Encasement**

* Everything around starting `run_analysis.py` as a process: reading the
  Python and script-folder settings, the "conduit_analysis folder is not
  set" and "run_analysis.py not found" alerts, the "Python:" / "Script:"
  log lines, the "### ERROR launching Python" branch, `_collect_stderr`,
  and `run_analysis.parse_args` (argparse; `ConduitAnalysis.Options` holds
  the same defaults). See 13.2 for what replaces them.

**Chamber Drawing Setup - Sheets Full Pipeline**

* `_panel_dir`, `PANEL_DIR` and the `STEP_*` script paths: the steps are
  `RunStep(new XCommand())` (section 5), not `exec` of another script.

### 13.2 Deliberate differences

**All tools**

* Product name. pyMEP shows "pyMEP"; DCAutomate shows "DCAutomate" in the tab,
  captions, messages, the output window, the log and transaction names
  ("pyMEP: Bulk change ..." reads "DCAutomate: Bulk change ..."), through
  `Brand.Text` (section 8). Data names stay pyMEP's so both products work
  on the same models and files. The consequence for text that meant the
  real pyMEP is in 13.4.
* The windows pyRevit provided. The alert, the list picker, the option
  switch, the text prompt, the progress bar and the output window are
  DCAutomate's own (`Forms`, `Output`, section 5): pyRevit is GPL and none of
  its code, layouts or style sheets is copied. They take the same
  arguments, show the same texts and return the same values. Their look
  follows pyRevit's without being a pixel copy - most visibly the output
  window, which lays out the same Markdown, tables and clickable element
  links with WPF text instead of an HTML page, so fonts and spacing differ
  a little. The tools' own dialogs are pyMEP's XAML unchanged, but for
  the Ribbon Panels page of Settings (Setup, below).
* Seven tooltips are reworded because the original would now be untrue:
  Settings (no Python executable), Install Update (the DCAutomate package and
  releases), Encasement (no external `.py`, no "Requires Python 3 with
  numpy"), Quick Merge ("the output report"), Angled Kerb and Flat Kerb (no
  "IronPython 2.7", years up to 2027), Chamber Plans (no XAML file name,
  no IronPython ASCII note).
* Where pyMEP crashed with a traceback on a value it formatted, DCAutomate may
  show the alert instead: an integer formatted with a precision prints as a
  float (section 7.1). Visible in Place Pipes' "No usable survey transform"
  rescue dialog and Place Structures' "No georeference" alert when the
  export's origin easting / northing is a whole JSON number: pyMEP failed
  with `ValueError: Precision not allowed in integer format specifier`.
* Exceptions keep their kind and the branch they take; a few values pyMEP
  would have crashed on are now read leniently, listed per tool below.
  All of them need a hand-edited or damaged file or settings value.
* A JSON file that starts with a byte-order mark is read (`PyFile.Read`
  drops the mark). pyMEP read the settings file and the fence, node,
  line, chamber-link and project-file registries with plain `open()`;
  IronPython's `json.load` failed on the mark and the tool carried on as
  if the file were empty. For `fences.json` that meant Update Fence found
  nothing recorded, and the next Place New Fence or Fence Network wrote
  the file anew with only its own record. pyMEP never writes the mark;
  only a file saved by hand in an editor that adds one has it.

**Setup**

* Install Update. pyMEP downloaded a zip of the repository (latest
  release, else the newest tag, else the default branch) over its
  extension folder and reloaded pyRevit. DCAutomate installs the newest
  release that carries `DCAutomate.zip` into a version folder of its own
  (`%APPDATA%\DCAutomate\versions\<name>`), moves the pointer Revit's loader
  follows, and switches the running session over, or the next Revit start
  does (section 12). There is no default-branch fallback: a branch holds
  sources, not a build. A compiled DLL cannot be replaced while Revit has
  it loaded. A package with nothing in it that the installed loader could
  start for the running Revit is refused before anything is changed
  ("this version has no build for Revit <year>").
* The update repository is read from the settings key
  `dcautomate_github_repo` (`Config.GITHUB_REPO_KEY`), not pyMEP's
  `github_repo`: the settings file is shared and the two products update
  from different repositories. A saved value naming pyMEP's repositories
  (`Config.LEGACY_GITHUB_REPOS`) reads as DCAutomate's default, and so do
  the addresses built into the versions with an earlier name
  (`Brand.FormerGitHubRepos`). A value saved under one of those versions'
  keys (`dcaccelerate_github_repo`, `dcforge_github_repo`) is read while
  the new key is not set. When the built-in address does not answer, the
  repository is looked up under its first name (`Updater.FallbackRepo`),
  which GitHub keeps answering for.
* Settings > Ribbon Panels. pyMEP's page is one column of ticks in
  ribbon order. Here, because the owner asked for it, the ticks stand
  under titles - Modelling with the subtitles MEP, Structure, Arch and
  General, then Project Data, Coordination and Drawings - and above them
  is a row of presets, one button for each kind of job, that ticks its
  panels and unticks every other (`PanelsPage` in Core; the page is built
  from it in `SettingsWindow.PanelChecks`). Only the page is different:
  * What is saved is still `hidden_panels`, and still in ribbon order
    (`PanelsPage.Hidden`), so the file reads the same to pyMEP and to
    every earlier version. No preset is stored - the one in use is told
    from the ticks (`PanelsPage.PresetOf`), which is why a file written
    before the presets existed opens with the right button lit.
  * A preset is a click like any other in the window: nothing is saved
    and the tab does not change until OK / Apply.
  * The titles are the page's layout. The tab keeps the order of
    `content/ribbon.json`.
  * A new panel goes into `PanelsPage.Groups` - a test fails until it
    does, and until then the page lists it last under "Other" so that it
    can be hidden all the same - and into the presets that should show
    it. A preset names the panels it shows, so a panel in none of them is
    unticked by every preset but *All panels*.
  * The selections are the owner's to correct, in `PanelsPage.Presets`.
    The guide's two tables are held to the lists by tests
    (`PanelsPageTests`).
  * The tick of a panel says in its tooltip which tools are on it
    (`PanelsPage.Tools`, from the ribbon's own manifest).
* Project Setup: a config naming a method of an enum ("equals") for a
  classification or detail level is reported as unknown; pyMEP looked it
  up in `dir()` and failed later with a TypeError
  (`ProjectSetupLib.EnumMember`).
* A settings file whose content is valid JSON but not an object (`[]`)
  counts as empty (`Config.LoadSettings`); pyMEP handed the list on and
  every tool crashed at its first `settings.get`.
* Project Files: Open and the folder button work in every year
  (`ProjectFilesWindow.StartProcess` starts the file through the Windows
  shell). pyMEP called `Process.Start(path)`, which goes through the
  shell on .NET Framework only: on Revit 2025 and later it showed
  "Couldn't open it: ..." / "Couldn't open the folder: ..." instead.

**Electrical - Encasement**

* The conduit analysis runs in-process (`EncasementLogic.RunAnalysis` ->
  `ConduitAnalysis.Run`) instead of `python run_analysis.py`. Its stdout is
  shown under "### Script output" as the process output was; an exception
  counts as a failed process (exit 1, the traceback under "### stderr").
  The folder is passed as it is, not with trailing backslashes stripped
  (that only served command-line quoting). Outputs go to the export folder,
  as they did through the child's working directory. No Python or numpy
  needs to be installed.

**Civil 3D Conversion**

* Open Project Data / New Data: the dashboard page is the one in the installed
  version's `content\dashboard\` (`Config.DashboardDir`); an update
  replaces it with the version, instead of a file dropped into the
  extension.
* Place Pipes: layers are sorted by their text in lower case; a layer that
  is not text (`"layer": 5`) sorts by its `str()` where pyMEP crashed. The
  Coordinates combo shows "DCAutomate Settings offsets ..." as Place
  Structures' does.
* Place Structures: a layer that is not text is held as its `str()`
  (pyMEP crashed on `.lower()` later); a description that is not text is
  not written to Comments. The Coordinates combo shows "DCAutomate Settings
  offsets ..." but saves pyMEP's text in `place_structs_defaults.coords`,
  so the remembered choice stays shared.

**Pipe Networks**

* Lines to Pipes / Update Pipes: record entries of the wrong JSON type
  (`line_pipes`, `fitting_lines`, `custom_slopes` not objects,
  `fitting_uids` not a list) count as empty, and non-text uids are ignored
  (`LinesToPipesLogic.RecordObj` / `RecordArr`). pyMEP iterated them and
  failed inside a `try` or with a traceback.
* Connect Inflow: a stored `collector` in `node_branches.json` that is not
  text is skipped when collecting the names in use; pyMEP crashed in
  `next_collector_name`.

**Networks**

* Drainage / Apply Edits: a record's collector, an edit's network name or
  node label that is not text is read through `str()`; non-text
  `node_uids` entries are ignored for membership. pyMEP raised at various
  points.

**Fencing**

* Fence Configs: "this is not a pyMEP fence settings export" (a file
  without the `_pymep` marker) reads "... DCAutomate fence settings export";
  the marker itself is data and unchanged.
* Place New Fence / Update Fence / Fence Network: equations (top of
  concrete, parameter assignments) are evaluated by a Python 2 expression
  interpreter written for DCAutomate (`Fence.PyExpr`) instead of Python's
  `eval`; see 13.4 for its limits.

**Chamber Drawing Setup**

* Sheet Setup (headless, from the pipeline): `scale` must be a whole
  number (`SheetSetupLogic.ScaleValue`, ValueError otherwise); pyMEP
  passed anything to `View.Scale`. The pipeline always passes one.
* Sheets Full Pipeline, step 4: an id from Create Sections that does not
  resolve to a view is dropped; pyMEP passed it on to Dimension Section.
  The ids always are views.
* Sheets Full Pipeline: were a step ever to leave its own transaction
  open, DCAutomate would roll back that transaction and keep the pipeline's
  transaction group; pyMEP lost the whole group. No step does.

**Parameters**

* CSV to Parameter: a CSV with a UTF-16 big-endian byte-order mark is read
  big-endian, as the Python code intends (`CsvParams.DecodeBytes`).
  IronPython's own codec ignored that mark and produced garbage.
* Bulk Change: remembered schedule, category, family, type and column
  values in the settings are used only when they have the expected JSON
  type; anything else is ignored instead of failing.
* CSV to Parameter: a remembered CSV path (`csv_params_csv`) that is not
  text is ignored when the dialog opens; pyMEP failed in
  `os.path.isfile`.

**Project Data Transfer**

* Export Project Data: `pymep_version` (the key name is data) holds
  DCAutomate's version (`Config.GetLocalVersion()`), and is left out when that
  is empty, as pyMEP left it out when its `version.txt` could not be read.
  Only `schema_version` is checked on import, so both products read each
  other's files.
* Import Project Data: an empty file is refused with "... (re-export it
  with pyMEP)" (`ImportProjectDataLogic.EMPTY_FILE`) instead of "re-export
  with pyMEP v1.145.0 or newer", which would show a DCAutomate version that
  never existed.
* Import Project Data: the inner transactions are disposed, so an
  exception mid-import rolls the open transaction back and the group
  rollback succeeds. In pyMEP the open transaction made the group rollback
  fail (silently) and Revit cleaned up. The traceback still reaches the
  output window.
* Import Project Data: a file that is not UTF-8 is read as Latin-1
  (`PyFile.Read`) instead of failing with "could not read".
* Import Project Data: in the name-mapping window a row without a name
  (a file `validate_document` already reports) counts as "" for the search
  box; in pyMEP the search stopped filtering at that row.

**COBie**

* COBie Uniclass: a rule set containing an accented Latin-1 letter is
  saved with `\u00XX` escapes (section 7.1); IronPython's `json.dumps`
  crashed and left an empty rules file. A rules file starting with a
  byte-order mark is accepted.

**Bridges**

* Code that called plain `json.dumps` on non-ASCII text crashed in pyMEP;
  DCAutomate escapes it (section 7.1).
* Bridge Builder is a window of the add-in, at the owner's word (v1.18).
  pyMEP wrote `bridge_builder.html` with the model's data in it beside
  the exports and opened it in the browser; the page saved a design file,
  and a second button, Build Bridge, read it back. Here
  `BridgeBuilderCommand` opens `UI/BridgeBuilderWindow` and returns, and
  the window builds. The start of the script is unchanged: the Bridges
  dialog, the four posts, the bridge a post already carries, the frame
  the posts make. What the script printed about the posts is the first
  line at the foot of the window; nothing is printed to the output
  window, which therefore does not open.
* The page's script is `BridgeBuilder`
  (`src/DCAutomate.Core/Lib/BridgeBuilder*.cs`), moved over function by
  function under the page's names: a view-model with no window in it. It
  says what each drawing holds as a list of shapes with SVG's own
  attribute names (`Drawing`, `Node`), what a click on a shape does, what
  the ring, the value box and the family and settings panels hold, the
  tiles, the status line, the undo history and the design file. The
  page's maths - `pymep_bridge.py` over again in JavaScript - is not
  ported a second time: the class calls `Bridge`, the port of the Python.
* The class is held to the page, not to a reading of it (section 9, "A
  window that took over from a page"): 584 steps on six made-up bridges,
  each compared for the status line, the tiles, the values of the design
  that changed, the ring, the box, the panel and the camera, and for
  every shape of every drawing - its kind, its attributes and their
  order, its words and its tip, and at marked steps its numbers to a
  thousandth of a pixel. What a real mouse does in a browser that a
  made-up event does not was tried in Chromium with a real mouse and is
  among the steps: a press in the 3D view or on a choice of the ring
  leaves an open value box open, a click whose press landed on a shape
  that was drawn again is lost, a right click acts on the shape under it
  now.
* The window (`UI/BridgeBuilderWindow`, `UI/BridgeBuilderCanvas`) draws
  those shapes with WPF's own drawing calls, fitted into their room as an
  SVG's viewBox is, and hands the mouse and the keyboard on; it has no
  rules of its own. No browser is embedded: WebView2 would be a runtime
  dependency, and is not on every machine.
* The window reaches the model only through `IBridgeBuilderHost` (Core):
  `Build(request, done)`, `Rescan()` and a `Changed` event with fresh
  data. In Revit the host is `BridgeBuilderSession` (`Commands/Bridges`),
  which raises an external event as `ProwSession` does, subscribes
  Revit's `DocumentClosed` once and keeps it. So the window opens without
  Revit (`Preview(stage)` on `BridgeBuilder.PreviewData`) and the build
  server pictures it. Nothing under `UI/BridgeBuilder*` may use a type of
  Revit's, or that stops working.
* **Build in Revit** hands over the text Save design would write at that
  moment, and `BuildBridgeTool` - the Build Bridge button's command under
  a new name, run through `DcaCommand.RunFrom` - parses it with
  `Bridge.ParseDesignFile` as it parses a file: one path for both.
  Everything after that is the script's: the checks, the questions
  (update in place or rebuild, a name that is taken, posts that carry
  another bridge, a post that is gone), the one transaction, the record
  in `bridges.json`, the selection, the report in the output window and
  the closing alert. The foot of the window then says the outcome in one
  line (`BuildBridgeTool.Outcome`), in red when a member or the deck
  failed. What differs for a design that comes from the window
  (`BuildBridgeTool.From`):
  * the messages name "The design in the builder" where they named the
    file, and the alert for a gone post offers no other design file;
  * `design_file` in the record is the file the window last saved the
    design to, or null when it saved none (`BridgeSync` and `Bridge`
    already took a record without one);
  * `design_mtime` is the moment of the build in whole seconds, where the
    script took the file's time. A design saved to a file before the
    build is therefore not "newer design saved" in Update Bridges
    afterwards; one saved after it is, as before;
  * the question about a bridge deleted since the design was saved is
    never asked: the design is of now, and pressing Build is asking.
* The Build Bridge button is gone, at the owner's word.
  `02_BuildBridge.pushbutton/script.py` is `BuildBridgeTool`; its two
  icons are no longer shipped; Bridge Builder's tooltip is rewritten for
  the window. If the window cannot be opened, the command says why and
  offers what it replaced: the page in the browser, written and opened
  as the script did, and "Build from a saved design file", which is the
  tool reading a file as the button did. The reason is kept for the
  session of Revit, so the next press offers the same with "Try the
  window again". The page's own words still send the reader to "Bridges
  > Build Bridge"; the output line printed with it says where that is
  now.
* The window reads the model again each time it comes to the front, and
  after every build: the types, the levels, the frame and the posts
  (`BridgeBuilderSession.Scan`, `BridgeBuilder.Refresh`). The page had
  what the model gave when it was written and nothing after. A type the
  model has lost falls back as it does on opening, in the undo history
  too; an open ring is closed and an open panel is opened again on the
  model as it is. With a post gone, or posts that cannot carry a bridge
  as they stand, the frame stays as it was and the foot says what is
  wrong.
* One window per session of Revit. The button pressed while it is open
  asks: back to it, or on to another bridge - with a warning when the
  design has changes that are neither built nor saved
  (`BridgeBuilder.Dirty`; a save clears it, and so does a build, if the
  design is still as it was handed over - `Stamp`). Closing the window
  with such changes asks too. A model that is closed leaves the window
  open: the design can still be saved. Build is refused while another
  model is in front.
* Words that differ from the page's, each because the page is not there:
  the status line is at the foot of the window (the page: top right,
  where a long line made the header higher and the drawings jump); the
  save messages do not end with "now run Bridges > Build Bridge in
  Revit"; a save that cannot be written says why and forgets its file
  (the page fell back to a download); Load and Save use Windows' file
  dialogs, opened in Downloads; the Bridges dialog's intro says "the
  builder opens" for "the page opens".
* Smaller differences of the class from the page, each pinned by a test:
  * a design whose `types` is no object is refused on Load ("not a bridge
    design (its types are no list of families)"), where the page's script
    stopped half way; a blank or missing `types` in the design the
    builder opens on is an empty list;
  * values `Bridge.NormalizeDesign` refuses give "Cannot lay out: ..."
    with the Python's reason, where the page's own maths drew something
    else or nothing;
  * a file that is not JSON reads "Could not load: Error: not a JSON
    file (...)" with `Json.Parse`'s reason, not the browser's, and JSON
    that is not an object reads "not a bridge design";
  * the two mirror buttons show the design's state while the design
    cannot be laid out too;
  * spaces round a number typed into a settings box are ignored;
  * a click within three pixels of a thin line, where nothing else is
    painted, takes the line;
  * a line of the settings panel has its words and its grey note on the
    left and its box on the right (the page's grid put the note beside
    the words and the box on a line of its own); the panel has a fixed
    width and, in a low window, scrolls under its heading;
  * a choice of the ring shows three lines of its label and ends in dots
    when there is more, with the whole label in its tip (the page let a
    long label run out of the bottom of its box);
  * the drawings and the 3D view stay side by side down to the smallest
    window, 1000 by 640 (under 1100 pixels the page put the 3D view
    below the drawings, which then shrank to a strip); in a window too
    narrow for the plan's heading the two mirror buttons go under its
    legend, which keeps its line;
  * the 3D view is fitted again when the window is resized, until it is
    turned, moved or zoomed (the page kept its camera, so the bridge sat
    off-centre after a resize).
* The drawings themselves were laid beside the page's, the page in
  Chromium and the window on the build server, on the same made-up
  bridges: shape for shape the same. A label is drawn with the blanks a
  browser shows - a run of them is one (`BridgeBuilder.Shown`); the
  shapes keep what the page wrote.
* Kept as the page has it, where one might expect otherwise: Undo and
  Redo are disabled, not hidden, with nothing to step to; Load does not
  make the loaded file the one Save design writes over; a number box
  steps with the arrow keys and its two arrows as Chromium's does, from
  a value off the step to the next multiple of it (416 presses are among
  the recorded steps); Defaults goes back to the design the builder
  opened with, not to the built-in defaults; a saved design that cannot
  be laid out opens with empty drawings and the reason in the status
  line; an end cross beam type the model has lost stays named in the
  design and shows as "(type <id>)"; the save message says "(overwritten
  in place)" after every Save design, the first included.

**PRoW Bridge**

* The whole panel is DCAutomate's own: no pyMEP script stands behind it,
  so its button has no `source` in `content/ribbon.json` and there is
  nothing to port it back from. It is the last panel, hideable like the
  others ("PRoW Bridge" in `RibbonPanels.HIDEABLE_PANELS`). `Prow` reads
  the markup set, `ProwPlan` decides what each markup is drawn as (both
  pure, tested in `ProwTests`), `ProwRevit` draws it.
* The panel has one button, `ProwBridgeCommand`, which opens
  `UI/ProwBridgeWindow` and returns: the window stays open beside Revit.
  A window that outlives its command may not touch the model, so it is
  written against an interface, `IProwHost` (`ProwHost.cs`, in Core): it
  hands over a `ProwJob` and is called back with a `ProwResult` that
  holds a fresh `ProwScan`, the facts of the model - which sheets and
  homes it has, which markups are drawn where. In Revit the host is
  `ProwSession` (`Commands/ProwBridge`), which raises an external event
  and does the job in it through `ProwEngine`; one job at a time
  (`ProwJobs`, in Core, is the window's queue), and a job may take as
  long as somebody takes to pick a point. A job is one transaction group,
  so one undo step, of steps that are each kept or undone on their own.
  Revit's `ViewActivated` and `DocumentClosed` are subscribed once and
  kept (taking them back is only allowed from a command); they do
  nothing while no window is open. `Wpf.CloseStrays` closes every
  tracked window when a command ends, so this one is set up untracked.
* What the facts mean is worked out in Core, `ProwStatus.Of`: where each
  markup stands (`ProwMark`), what each view needs next (`ProwStep`) and
  which buttons its row gets (`ProwAction`, each carrying the job it
  asks for). So the window has no rules of its own, the rules are tested
  without Revit (`ProwWindowTests`), and what the window counts as left
  is what a build draws: both go by `ProwPlan.FateOf` with
  `ProwStatus.KeyOf` and `ProwStatus.OptionsFor`.
* The window opens without Revit. Core carries a made-up model for it,
  `ProwPreview`, another `IProwHost` whose jobs change its own scan the
  way Revit would change the model. The build server opens the real
  window on it and pictures it (`tools\pictures.ps1`, the `window` job,
  `tests/DCAutomate.UiSmoke/Pictures.cs`, the shots in `shots.txt`); the
  window's `Go(step)` walks it to what a picture should show, and
  `ProwShotsTests` holds every shot to steps the window has and things
  the set holds. `tools/prow/window_pictures.sh` fetches the pictures
  from the job's log. Nothing under `UI/Prow*` may use a type of
  Revit's, or this stops working.
* *Click copies text*, a tick above the sheet, makes a click go for
  words. `ProwView.PickWords` hits the markup whose line of text is under
  the pointer, whatever lies across it; `ProwView.WordsOf` says which
  words go to the clipboard: the markup's comment where its letters are
  the ones the sheet shows (the PDF's own wraps are then not line
  breaks), else the note that was clicked as `ProwPlan` would draw it
  (`Prow.Element.Notes`, `ProwPlan.GroupLines`, a list's numbers typed
  in), a dimension's figure, and nothing for a markup without words -
  the comment of a sketch is the area the PDF measured, not writing.
  Both are pure and tried on every line of text of the set
  (`ProwWordsTests`). The clipboard is all that is touched: no job, no
  transaction, nothing of Revit's (`ProwUi.Copy`, which also takes a
  clipboard that complains although the text got there). The tick is the
  window's own and is kept nowhere: it is off whenever the window opens,
  because a click that copies replaces what Revit put on the clipboard.
  The picture run reads the clipboard back and fails where it does not
  hold what the window says it copied (`Copied`).
* Nothing the window does may reach Revit as an exception: a window that
  lives in Revit's message loop takes the session with it. Every handler
  goes through `Guard` (the canvas: `Safely`), which ends a mistake in
  the foot of the window, and under them the window holds back what its
  own code throws past them (`Dispatcher.UnhandledException`, only for
  an exception whose trace names the window or its canvas - what another
  add-in throws is not its business). The window keeps the last such
  mistake in `Mistake`, and the picture run fails on a shot that has one,
  with the picture made all the same. It fails the same way on a window
  that still names the product the old way (section 8).
* A view of the set is drawn in one Revit view, its home: a view of the
  model that carries a record of how AK's drawing lies on it
  (`ProwFit.Record`), else the drafting view of its name. A markup counts
  as drawn only in the home its view has now. `ProwFit` (pure, tested in
  `ProwFitTests`) makes the records: a plan by the crossings of the grids
  AK drew against the model's grids of the same names (two crossings give
  place and turn, one gives the place and takes the turn from the way the
  grids run; crossings outside the view's crop are the other abutment and
  are refused), by where the view sits on its sheet, or by two clicked
  points (refused where they are more than 15 % further apart or closer
  in the model than on the drawing); a section or elevation by its place
  on the sheet or one clicked point. The scale is always AK's
  (`DrawScale`). The user's own view is never rescaled or cropped, and a
  pinned viewport is never moved.
* Sections: `ProwFit` frames one from AK's mark on a view that is lined
  up - the cut line through the host's record, the look from the mark's
  arrows, turned round where AK's drawing of the section shows two grids
  the other way (`Settle`) - or from two picked ends and a side.
  `ViewSection.CreateSection` takes the box as Autodesk documents it
  (`BasisX` = -right, `BasisY` = up, `BasisZ` = the look, the cut plane
  at `Min.Z`); which way the new view faces is read back, and the other
  box is tried once before it is refused. Nothing can say how high AK's
  drawing sits, so a built section stays off its sheet with nothing
  drawn until one point is clicked on the drawing and picked in the
  section (`SetHeight`); the height is in its record and survives
  building it anew. `Selection.PickPoint` needs a work plane: one is set
  in a step of its own, committed, before the pick.
* In a view of the model AK's own grid bubbles and section marks are not
  drawn (`role` "grid" and "cut" in the set): the model has its own.
* A markup is drawn in one of three places (`ProwPlan.Place`): the sheet
  itself, a drafting view or a view of the model. The export marks the
  bridge and ground AK sketched to scale and the content copied in from
  other drawings as off to begin with (`default_export: false`), because
  the model shows them. That is true of a view of the model, and of the
  sheet, where the two kinds (*Also draw*; `prow_sketch`,
  `prow_snapshots`) go on deciding. In a drafting view nothing else
  shows them, so there they are drawn whatever the kinds say
  (`Options.Drafting`, set by `Options.At`). Up to v1.10 the kinds held
  them back in drafting views too: 472 markups in 23 views, the plinth,
  bearing and abutment of S-0011's plinth detail among them, so that such
  a view came out as dimensions and notes around nothing. A markup or a
  view ticked off by hand stays off, and what was never drawn (pictures,
  what a redrawn detail replaced) is not drawn now. `ProwWindowTests`
  goes through every view of the set for it.
* The four dialogs of v1.5-v1.9 are still there, as `ProwSheetsTool`,
  `ProwDraftingViewsTool`, `ProwCopyMarkupsTool` and `ProwPlaceViewsTool`:
  commands in all but the ribbon button (`DcaCommand.RunFrom` runs one
  from the window's external event, with its own dialogs, alerts and
  output window). The window's More menu opens them, and the button
  offers them when the window itself cannot be opened. They draw as v1.9
  drew (`ProwTests` pins what they choose for every sheet and option),
  but for the rule above: Drafting Views, and Copy Markups with a
  drafting view in front, no longer ask about the sketches and the
  snapshots and draw both.
* The exports are the files the browser page of v1.9 saved, byte for
  byte, for the same choices: `ProwDxf` writes the DXF, `ProwExport` the
  list of texts. The page formatted its numbers with JavaScript, so
  `Js.cs` holds JavaScript's number-to-text rules, for these exports
  only, and `ProwBoard` reads the sheets' numbers through it (the
  runtime's own reader is one step off on .NET Framework for a few of
  them). `ProwDxfTests` checks 119 DXF cases, "every sheet" and the text
  list against what the page saves; `tools/prow/dxf_golden.js` makes
  those from the page (Node and Playwright; the page is written by
  `add_views.py --page <folder>` and is no part of DCAutomate any
  more). `ProwExportPageTests` holds the count the window shows before
  saving to what the file holds.
* `content/prow` is generated, not edited: `tools/prow/add_views.py` takes
  the PRoW markups export (its `data/revit` and dashboard) and the views
  defined in `tools/prow/views.json` - with what each is (plan, section,
  elevation), the grids AK drew on it, the sections AK marked on it and
  the parts of a view that shows two places - assigns every markup to
  the view it lies in, and writes the set (`revit/`) and what the window
  draws from (`dashboard/data` as plain JSON, `dashboard/img` as PNG, the
  hand-over page as data through `handover.py`). To take a new export,
  run it again
  (`python3 -I tools/prow/add_views.py <export folder> content/prow`) and
  check `ProwTests`.
* What the export has only as pasted pictures and copied snapshots is
  drawn again by three modules beside it, plain Python with nothing to
  install: `details.py` holds the seven details in real millimetres (its
  functions name their sources and what was decided where the drawings
  disagree), which copied lines make up which paragraph of the copied
  notes, and which markups they take the place of (`excluded`, with the
  reason); `hatches.py` the hatches, measured from the PDFs' own tiles,
  and the pattern file; `items.py` turns the new elements into the
  dashboard's items. New elements go to the end of their sheet's list, by
  the author "redrawn", so the numbers of the engineer's own markups stay:
  they are what is written on everything drawn in a model.
* The view a redrawn detail is in kept its bottom-left corner, scale and
  title - drafting views made before are filled and placed by them.
* The schedule of bearings on S-0011 is the engineer's own, taken in from
  the PDF of it. `tools/prow/read_schedule.py <schedule.pdf>` (it needs
  `pdfplumber`, as nothing else here does) reads the rules and the letters
  into `tools/prow/bearing_schedule.json`: one table, page 2 under page 1
  without its repeated head, each cell's lines with the small letters set
  low or high as pieces of their own, and in words what it changed and
  what it left out. `schedule.py` sets that out in the crossed box AK kept
  for it - as tall as the box and in its middle, 96 % of the PDF's size -
  and `details.py` takes it in like a detail drawn again: one element with
  every rule, then one per cell, by the author "schedule", numbered after
  everything else on the sheet. The box, its diagonals and its words
  (S-0011/99 to 102) are `excluded`, with the reason. A cell's `texts` are
  its words piece by piece where the PDF has them (the window, the DXF
  files, the list of texts); its `notes` say what Revit makes of it.
  - Each cell is one note, a paragraph for each of its lines, wrapped
    nowhere (`width_mm` 0); a footnote is one paragraph that wraps at the
    table's width. The small letters are `sub` and `sup` ranges of a
    paragraph and become `FormattedText.SetSubscriptStatus` and
    `SetSuperscriptStatus`, the footnotes' slant `SetItalicStatus`
    (`Drawer.Format`). Where Revit refuses, the note keeps its words in
    ordinary letters and the output says once how many did
    (`Drawer.FinishLetters`). A cell in plain letters is done as it is
    made: nothing is read back from Revit for it.
  - A cell's note names its text style (`type`) and keeps to it
    (`own_type`), whatever is chosen for all text: `Kit.TextType` gives
    PRoW's own type of that size, transparent, even with
    `General Notes - (Opaque)` picked. The owner asked for all text in one
    type (v1.7); the table is the exception, because a cell has no room
    for 2.5 mm letters and an opaque note would hide the rules. The
    v1.13 reply says so.
  - Not drawn: the logo (a picture), the black band behind the column
    headings and the grey shading (letters on a fill would not read on a
    drawing whose regions are white; the headings are bold between their
    rules), and the spreadsheet's page footer.
  - P01 cuts bearing C's item 64 off at the foot of its cell, after "than
    6 kN (PD". `COMPLETED` in `read_schedule.py` finishes such a cell -
    here with "6703 cl. 4.4.2).", the words bearing B's cell ends with, as
    wide as the PDF has them there - and the row is a line taller, with
    everything under it moved down. The file's `changes` say so, the
    hand-over page lists it among its checks (`add_views.py`), and the
    engineer has to confirm the words.
  - A new revision: run `read_schedule.py` on its PDF, then `add_views.py`
    and `dxf_golden.js`, read what the reading says it changed, and bring
    `ProwScheduleTests` up to date - the figures of items 1 to 70 are
    typed in there from the PDF, so the test shows what the revision
    changed. A schedule too wide for the box at the box's height stops
    `schedule.py`.
* The schedule of pile reactions on S-0040 is the engineer's own in the
  same way: `tools/prow/pile_reactions.json`, read by the same
  `read_schedule.py`, set out by `schedule.PILES`. The owner sent its PDF
  with "Update the table elements too" (v1.15), and it stands where the
  pasted table of pile loads was, in the view `S-0040-V4`, which is still
  titled PILE LOADS.
  - Its two pages stand beside each other, 10 pt apart, in the middle of
    the room the sheet has there (`box`), in letters as high as the
    schedule of bearings' (`letters`): 78 % of the PDF's size, 288 by
    155 mm. That is far wider than the pasted table, so the pile head
    detail and its view stand 60 mm further right than the pasted picture
    (`details.ASIDE`, `views.json`). The detail did not move in its view;
    a viewport placed before stays where it was put, and the guide says
    to move it.
  - The view kept the bottom-left corner it had for the pasted table
    (`origin` in `views.json`, `origin_mm` in the set), so a drafting view
    made before shows the schedule in its place.
  - The pasted table drawn again (v1.9) stays in `details.py`, `excluded`
    with the reason, so that the numbers of what was made after it stay
    (S-0040/139 to 148); the schedule's pieces are numbered on from it,
    `.11` to `.240` of the same markup - a markup's name is one piece.
    In a model where the table was drawn, its markups are still there.
    `ProwStatus.Of` counts whatever is drawn in its place though nothing
    draws it now as left out and still drawn (`ProwViewStatus.Stale`) -
    left out by a tick, by its kind, or by the set, which has something
    else in its place - so the row says so and offers *Draw again* before
    anything else is drawn. Up to v1.14 a row counted only the first two,
    and the crossed box of the bearing schedule was named in the report
    of a build alone.
  - Text no rules hold - the two tables' titles, NOTES, the twelve notes -
    keeps the PDF's lines here (`wraps=False`), each a paragraph as in a
    cell. The notes fill the width of their page to little more than a
    millimetre: one paragraph wrapping anew in Revit's letters could come
    out a line longer and stand on the note under it. The footnotes of
    the bearings have a twentieth of their width to spare and wrap.
  - The key to the axes is a coloured picture on the PDF (`pictures` in
    the reading). `schedule.axes_key` draws it again in black from its
    measures on the picture: three heavy lines from one point, solid
    arrow heads, a dot, and the names. Not drawn: the logo, the black
    bands and the grey shading, the spreadsheet's page footer.
  - A text style is shared by its name, which gives the size to a
    hundredth of a millimetre: the schedule's heading is in the bearing
    schedule's "MK Arial Bold 3.57".
  - `ProwPileScheduleTests` holds it the way `ProwScheduleTests` holds the
    bearings - the reading rule for rule and cell for cell, the figures of
    both tables typed in from the PDF - and `ProwPreview`'s midway stage
    has the pasted table still drawn beside it, for the window's pictures.
* The plans are held to the Revit model: the owner asked for them
  corrected to it, since some were not sketched to scale and some of
  their dimensions were indicative (v1.14).
  `tools/prow/read_model.py <model.ifc>` (it needs `ifcopenshell` and
  `numpy`, as nothing else here does) reads what the plans show of the
  model - the grids, the abutments with their walls, pile caps and piles,
  the gabion walls, the deck plate and the end beams - into
  `tools/prow/model.json`: millimetres from grid BA along B1 towards BB
  and from B1 towards B2, with the file's name, when Revit wrote it and
  at which save, and nothing of who saved it. `tools/prow/plans.json`
  says where each plan stands on the page (the page point of its
  abutment's grid on B1, the page directions into the span and towards
  B2, the scale) and which lines it is held to: the model's (`model`),
  and AK's own figures where the model has nothing (`from`: the bearings,
  plinths and plates, the joint plates, the first deck panel).
  `to_model.py`, which `add_views.py` calls, puts every corner and every
  dimension end within `tolerance_mm` (15 mm of the model) of such a line
  onto it, a callout's tip along with what it points at, and stops where
  a line `plans.json` has from the model is no longer the model's, within
  5 mm.
  - A markup that went 5 mm or more, or reads otherwise than on the PDF,
    carries `moved`: why, in a sentence or two, which the window shows
    (`ProwBoard.Item.Moved`). `add_views.py --moved` lists every markup
    that went anywhere - 286 of them. A dimension's figure becomes the
    model's where the plan measures that now (S-0040's 435 is 450); one
    that had no figure keeps none, and Revit writes what it measures.
  - The grids of a plan are named as the model names them (`says` in
    `views.json` keeps what the PDF's bubble says, the grid's `note` tells
    it, and the bubble's own text is changed with a `moved` on it). AK's
    plans have B1 and B2 the other way round than the model and than
    AK's sections; `ProwFit.ByGrids` goes by names, so by the PDF's a
    plan lands turned half round (`ProwModelTests`). The plans' own
    lists put B1 first.
  - `build_scale` (`Prow.ViewDef.BuildScale`) is the scale a view is
    built at where it is sketched at no drawing scale; `scale` stays what
    turns the page's millimetres into the model's. S-0033's joint plans
    are S-0031's and S-0032's at 86.6 %, measured in Bluebeam as if they
    were 1:20: `scale` 23.094, `build_scale` 20. S-0030's section is
    sketched at 1:54.25, by the model's abutments, under a title that
    says 1:100: `build_scale` 100. Such a view (`Rescaled`) is drawn true
    to the model whatever scale its Revit view stands at
    (`MapScale` gives `DrawScale` always), so it is larger or smaller
    than on the PDF, about the middle of its rectangle:
    `DraftingOrigin` is the page point that lies at the drafting view's
    origin, `SheetAnchor` the point it is placed by (`PlaceInPlace`, the
    engine's `PutOnSheet`), `Mapper.ForViewport` draws through a viewport
    the same way and `ProwFit.ByPlaced` takes the scale of the sketch
    where a view of the model is lined up by its place on the sheet.
    Every other view is built as before, to the last digit: at its own
    scale at the exact scale of the sketch, at any other by its place on
    paper, with the markup's figure on its dimensions.
  - S-0030's plan was sketched to no one scale, so `plans.json` has it
    drawn again (`redrawn`): the abutments, walls and gabion walls of the
    model at 1:100, the bearings as AK's other sheets have them, the wall
    south of the east abutment - which the model does not have - at the
    size AK sketched it, and the model's four grids, which the PDF does
    not draw there. Its markups keep their numbers and names. It stands
    where section A comes to lie under it once that is built at 1:100.
  - Left as AK drew it, because it looks meant, and listed on the
    hand-over page for the owner: the deck 3,300 wide (3,280 in the
    model), the end beams, the 10 mm between the joint's strip and the
    first deck panel, the levels on the abutment sections, the wall the
    model does not have. The east abutment stands 3.5 mm nearer the span
    in the model than the 350 and 650 from grid BB that AK's figures
    give; the plans keep AK's, and `ProwModelTests` holds the difference
    to those 3.5 mm. The sections were not put on the model.
  - A new export of the model: run `read_model.py` on its IFC, then
    `add_views.py --moved` and `dxf_golden.js`; read what moved, and what
    `to_model.py` prints of lines that no longer agree, before bringing
    `ProwModelTests` and the counts in `ProwTests` up to date.
* Data names, kept from now on like pyMEP's: the Extensible Storage schema
  `cd36836e-5d1b-4a6c-8d4c-52410dd50252` (`PRoWMarkup`, field `Markup`,
  e.g. "S-0031/16") on everything the panel draws, which is how drawing
  again replaces it; the types it makes ("PRoW Arial 2.5 mm" and the like,
  "PRoW Mask", "PRoW Solid Black"), found again by name and then left as
  the user styled them, and the model's types it prefers where they are
  there (`General Notes - (Opaque)` for text, `White` for hatches and
  white boxes); the pattern file `PRoW hatches.pat` and the names in it
  ("PRoW Steel", "PRoW Concrete Pile Cap"), which the user's models take
  over, so a pattern may be added but not renamed; drafting views named `S-0031 - <TITLE>`, in capitals; the
  sheet parameters that hold parts of the drawing number, `SHEET_Number`
  and a number; the settings keys `prow_*` (GUIDE, Settings keys).
  From v1.10 also: the schema `de12740c-a52d-4fd1-8f92-6fe08d1966c3`
  (`PRoWView`, field `Record`) on a view of the model that is the home of
  a PRoW view, and `c713a944-8fe0-4d9c-b19f-c441d1fe5d7f` (`PRoWBridge`,
  fields `Choices` and `Failed`) on one data storage element named "PRoW
  Bridge" - each field one text of JSON, so what is kept can grow without
  a new schema; the fill patterns named as in the pattern file and the
  filled region types named after them, with " - Opaque" where they hide
  what is behind (found again by name, then left as the user styled
  them); built sections named as their drafting views would be; the ids
  of the set's views and parts (`S-0031-V2`, `S-0040-V1N`), which the
  records and the choices are kept by.
* Which markups are the sheet's own: `Prow.ZoneOf` - in no view, they are
  the title block's entries where they lie in the border's right-hand
  column (x from 697 mm) below its top at 272 mm, else the sheet's notes.
  Lists: `ProwPlan` reads a note's numbers, letters and bullets
  (`ProwPlan.ListParagraphs`) and `ProwRevit` makes them Revit lists
  through `FormattedText` (indent levels first, then list types, then the
  start numbers, then bold and underlining); a note Revit would number
  otherwise is kept as written.
* Copied notes: the data gives their paragraphs (`notes`), and Revit wraps
  them (`TextNote.Create` with a width). `Drawer.FinishRoom` measures each
  against its place once Revit has laid it out and takes the empty lines
  out where it is too tall. `ProwPlan.AlreadyThere` knows one on a sheet
  by two of its longer paragraphs, letters and digits only; the text notes
  on the sheet that carry no markup and those in the views placed on it
  are looked at, a title block's own text is not.
* A line, or a thin filled strip, just under words and as long as they are
  is their underline (`ProwPlan.Underlined`), and is not drawn itself: an
  opaque note would cover it, and it would not be the length of the words
  in another type.
* Scales: five drawings' sketches were measured in Bluebeam at 1:20 while
  their titles say 1:10, 1:25 or 1:50 (S-0031 V1-V4, S-0032 V1-V4, S-0033
  V1 and V3, S-0040 V1). Revit's Replace With Text takes no number in
  place of a dimension's measurement, so those views are made at 1:20, the scale they
  are drawn at on the sheet (`scale` 20, `title_scale` the title's;
  S-0033's two through `build_scale`, above, since their sketch is at
  1:23.094), and
  every dimension of the set but one reads as written with no override.
  The one is S-0020's "500", which measures 501.8 at 1:50, so Revit
  writes 502. Once a dimension is made, `ProwPlan.DimOverride` compares
  the markup's number with what Revit writes (`Dimension.ValueString`)
  and gives the markup's figure wherever they differ (that one, and
  markups copied onto a sheet or into a view at another scale); where
  Revit refuses it the dimension is drawn as the markup draws it. A word
  for a figure ("VARIES") is given at once. S-0011's plan keeps 1:100
  with `measure` 100: its Bluebeam calibration (1:10000) was wrong, so
  there Revit's figures are the right ones.
* Revit 2022 has no view-to-sheet transform (section 10): there a view is
  placed, and markups copied through a viewport, by the middle of the
  view's crop region or of what it shows, and the output says to check.

**View**

* The whole panel is DCAutomate's own, like PRoW Bridge: its two buttons
  have no `source` in `content/ribbon.json`, it comes last, and it is
  hideable ("View" in `RibbonPanels.HIDEABLE_PANELS`). `ViewPlace` (Core)
  holds what needs no Revit - room for a viewport on a sheet, the names
  and the plan of the duplicates, the words both tools say - and is
  tested in `ViewPlaceTests`; `ViewPlaceRevit` is the Revit half, and
  `Commands/View` holds the two commands with what they share
  (`ViewSelection`).
* A section mark is an element of the category Views (`OST_Viewers`) with
  no class of its own and no property that names its view. The view is
  looked for in three ways, the first that tells wins
  (`ViewPlaceRevit.ViewOfMark`): what Revit deletes with the mark
  (`GetDependentElements`), the view of the mark's name and type, and the
  view whose id is next to the mark's. A mark whose view cannot be told
  is said so, with the way round it (select the view in the Project
  Browser).
* Revit cannot carry a viewport from one sheet to another, so *Place on
  Sheet* moves a view by deleting its viewport and making a new one with
  the same type, rotation, title offset and title line length
  (`ViewPlaceRevit.Looks`), inside a sub-transaction that is rolled back
  when the view cannot come to the new sheet.
* Room on a sheet is `ViewPlace.FindSpot`: the sheet is the title block's
  box (else the sheet's outline, else an A1), taken is every viewport
  with its title and what is drawn on the sheet itself, with what touches
  drawn together (`ViewPlace.Drawn` and `Merge`: a table of lines and
  text is one thing, and a sheet never comes to more than 120 such things
  to keep clear of). A line that runs across more than half the sheet is
  left out of the drawing together and kept clear of by itself: the four
  lines of a frame, joined into one box, would be the whole sheet.
* The title block is read for its lines (`ViewPlaceRevit.Room`: the
  instance's geometry in the sheet, nested families included). The long
  ones are walls, and views go in the largest rectangle no wall runs
  through (`ViewPlace.Room`) - the drawing area without the strip of
  notes and titles - the margin in from the paper's edge
  (`ViewPlace.Within`); the lines in and around that room are kept clear
  of like anything drawn on the sheet (`ViewPlace.Inside`), which keeps
  views off a title panel in a corner of the drawing area. A room of
  less than 0.4 of the sheet is not believed, and a title block that
  gives no lines leaves the sheet's box and margin, as before. Where a
  view is on its own sheet (`PlaceOf`) is still measured from the title
  block's corner, so it means the same on a sheet whose lines could not
  be read.
* The sheet of *Place on Sheet* is the one the active view is on, and the
  list of sheets where it is on none. Shift held as the button is clicked
  brings the list up in any case (`Keyboard.Modifiers`, read before
  anything else is asked) - the one place in the add-in where a key
  changes what a button does, so the tooltip says it.
* Revit makes a mark for every section and deletes the section with it,
  so "no new section marker" cannot mean no mark: the duplicate's mark is
  hidden instead (`ViewPlaceRevit.HideMark`) - by *Hide at scales coarser
  than* set to 1 : 1, else element by element in each view that shows it.
* The dialog of *Duplicate and Place* takes its views, sheets and names
  as plain words (`ViewPlace.Source`, `Sheet`, `Row`) and uses nothing of
  Revit's, so the build server opens it on a made-up model
  (`ViewPlace.Preview`) and pictures it - section 9, "A dialog that needs
  nothing of Revit". Its table is a `DataGrid` that is read-only as a
  grid: the text boxes and lists in its cells are always there and write
  straight to their row. A grid that edits would swap a cell's content
  for a new one on the second click in a row, under the hand typing in
  it. Every column has a least width, so a narrow window scrolls the
  table rather than squeezing a column shut - the first pictures showed
  that. The first choice of view template is the original's own with
  "(as the original)" after its name, the name first so that a narrow
  cell still shows it.

### 13.3 pyMEP bugs fixed here

pyMEP has each of these bugs today. DCAutomate v1.0 reproduced them on
purpose; v1.1 fixed them at the owner's word, in DCAutomate only, so here the
two products differ by design. Each entry says what DCAutomate does, what
pyMEP does, and where the code is. Where a fix needed something the Python
gives no answer for - a rule, a wording - the entry says so: that part is
DCAutomate's own and has no script to be compared with.

A bug found in pyMEP later is still not fixed silently. Reproduce it, list
it at the end of this section under "Kept as pyMEP has it" and leave the
decision to the owner.

**Civil 3D Conversion**

* Create Pipe Sizes, Place Pipes: a size Revit refuses is logged with
  Revit's own reason after "FAILED -". pyMEP caught the failure of the
  5-argument `MEPSize` constructor and retried with three arguments, a
  constructor no Revit year has, so the line always read "FAILED -
  MEPSize() takes exactly 5 arguments (3 given)". `PipeSizes.MakeMepsize`
  (`src/DCAutomate/Lib/PipeSizes.Revit.cs`).
* Create Pipe Sizes: the picker opens with every size ticked, as the log
  line before it says ("All are pre-selected in the picker"). pyMEP shows
  them unticked. `CreatePipeSizesCommand.Run`.

**Drainage**

* Gully to MH closes its log when the run ends, and when a prompt or the
  point pick is cancelled: the log file is released and the output window
  follows the auto-close and never-show settings like every other tool's.
  pyMEP's script never calls `log.close()`, so its window always stays
  open. `GullyToManholeCommand.Run`, `AskNum`.

**Networks**

* Apply Edits: an edits file without a `saved` stamp is known by its file
  time in whole seconds ("mtime:1785319200"), so it is applied once and
  reported as already applied until the file changes. pyMEP's fallback
  `"mtime:{:.0f}".format(os.path.getmtime(path))` raises inside its `try`
  (IronPython's file time is an int and `{:.0f}` refuses an int), the file
  gets no stamp and is applied again on every run. The dashboard writes
  `saved` on every save, so only a hand-made file gets here.
  `DrainageNetworks.EditsStamp`.

**Topography**

* Cut Toposolid on Revit 2022 and 2023 stops, once the selection has
  passed its checks, with the alert "This version of Revit has no
  Toposolids. / Cut Toposolid works in Revit 2024 and later." - DCAutomate's
  wording. pyMEP on 2022 stops with the traceback "'type' object has no
  attribute 'OST_Toposolid'"; on 2023, where the category exists and the
  element does not, it asks for a Toposolid to be picked and refuses
  whatever is picked. `CutToposolidCommand.AllToposolids` (null below
  2024).
* Cut Toposolid loads each void family, activates its type, places the
  cutter and cuts inside the one transaction named after the element; the
  family document is built, saved and closed before it, with nothing open
  in the model. A failure while loading or activating rolls the element
  back and counts as "family build failed", one while placing or cutting
  as "cut failed", and the undo list keeps one entry per element. pyMEP
  loads the family and activates its type with no transaction open in the
  model. Revit takes changes to a model only inside a transaction, so
  there every element is expected to end in "family build failed (...)";
  nobody has run either product's tool in Revit yet (the checklist asks).
  `TopoCut.CutToposolidFromElements`, `SaveFamilyDoc`, `LoadSavedFamily`.

**Fencing**

* Fence Network records a network modelled on LINKED terrain: the record's
  `terrain_uid` is `FenceRevit.TerrainUid(terrains[0])`, "linkUid::
  elementUid" as Place New Fence stores it, and Update Fence finds the
  terrain again through the link. pyMEP reads `terrains[0].UniqueId`,
  which a (link, element) pair does not have: the log says "! could not
  record the network for updates: 'tuple' object has no attribute
  'UniqueId'" and Update Fence never sees that network.
  `FenceNetworkCommand.Run`.
* Update Fence keeps a fence's posts when it cannot rebuild it. A single
  fence has its post, foundation and end families resolved, and the
  "places nothing" check made, before the old posts are deleted. A network
  has its posts deleted and is re-modelled inside one sub-transaction,
  rolled back when the rebuild stops with a ValueError (the sanity cap, no
  line mapped to a configuration). The row reads "failed" with the same
  reason as before; posts and record stay as they were. pyMEP deletes
  first, so "failed" leaves the record pointing at posts that are gone.
  `UpdateFenceCommand.Run`.
* Update Fence: a network row planned as "SUPERSEDED" is processed as
  superseded (`Row.Superseded`). pyMEP tests `row.get("superseded_by")` for
  truth, so when the record kept has id 0 or none the stacked network is
  rebuilt a second time. DCAutomate's own addition, for registries only a
  hand edit can produce: a superseded record that shares its id with the
  record kept is not dropped by that id, which would take the kept record
  with it (`UpdateFenceLogic.DropSuperseded`).

**Chamber Drawing Setup**

* Sheets Full Pipeline: the chamber list shows every chamber when the
  dialog opens. pyMEP leaves it empty until a type is ticked or the Mark
  search is typed in. `SheetsPipelineWindow` constructor (`FillChambers`).
* Dimension Section reads where a string's references sit back off the
  string (`DimensionSectionCommand.RefPositions`). pyMEP's `_ref_positions`
  hands 3-tuples to functions that read `pt.X` and always returns `[]`, so
  there the two things built on it never act. Here they do:
  * the rule option "only planes within the chamber's visible outline"
    drops the planes more than 100 mm beyond the chamber's visible box and
    remakes the string without them; the row ends ", outside the outline:
    z5";
  * when a chamber's planes have no readable geometry, the throwaway
    dimension through them gives the extent, and the report note says
    "probe".

  None of this code had ever run, and three things in it are DCAutomate's
  own, because the Python as written would have given wrong strings:
  * segments are put in order along the dimension line before they are
    chained (`ChamberSections.PositionsFromSegments`); the Python takes
    them as Revit lists them, which need not be along the line;
  * positions are matched to planes by rank, numbers rising with position
    as the Python assumes (z1 lowest, x1 leftmost) - unless the first and
    last plane's own geometry shows the numbers falling across this view,
    a section looking the other way; then the rank is counted from the
    other end (`DimensionSectionLogic.OutsidePlanes`);
  * when fewer than two planes are left inside the outline the row says
    so at once ("NOT created - fewer than two planes left inside the
    outline"). The Python goes on to try the string the other way up - a
    vertical one for x and y planes, a horizontal one for z planes - with
    every plane again, and reports whatever Revit says to that.

**Parameters**

* CSV to Parameter labels a room, space, area or HVAC zone with its name
  in the preview. pyMEP's `element_label` reads `el.Name`, which
  IronPython cannot read on them (section 7.1), and shows "element".
  `CsvToParameterCommand.ElementLabel`.
* Bulk Change and CSV to Parameter show the name of a room, space or area
  held in an element-id parameter; pyMEP shows "". Types are named by
  their own name as well, the same text their type-name parameter gave.
  `ParamRw.ElementName`.
* Bulk Change and CSV to Parameter: a whole number outside 32 bits for an
  Integer parameter is refused before anything is written, with "too
  large for an Integer parameter" or "too small for an Integer parameter"
  (DCAutomate's wording) in the CSV preview and the cell check. pyMEP
  attempts the write and reports "Set refused": `int(v)` is a long there,
  IronPython hands a long to `Parameter.Set(double)`, and Revit refuses a
  double on an Integer parameter. `CsvParams.ToInteger`.

**Project Data Transfer**

* Export Project Data on Revit 2024 and later writes filters with a rule
  on a built-in parameter, exactly as 2022 and 2023 write them (the
  parameter's enum name). pyMEP skips each such filter there with "'Int64'
  object has no attribute 'IntegerValue'". `VtSerialize.ParamIdentity`.
* Filter rules that point at a type, room, space or area are exported and
  resolved; pyMEP skips the filter on export ("id rule target N has no
  name") and never resolves a reference to a type, because both read
  `el.Name` (section 7.1). `VtSerialize.ElementRef`,
  `VtDeserialize.ResolveElementRef`. With real names the Python's lookup
  as written would pick wrong elements - a wall carries its type's name,
  families share type names - so the rest is DCAutomate's own:
  * a reference to a type also carries `"family"`, the type's family name
    (`VtSerialize.ElementRefOf`). The key is new; references to anything
    else are written as before, and pyMEP ignores a key it does not know;
  * a reference with `family` is looked up among the types only; one
    without, among the instances and then, when it names a category,
    among that category's types by name;
  * an element matches only when it would itself be written as that
    reference (`VtDeserialize.ElementRefMatches`): a reference without a
    category matches only elements without a built-in category, and one
    whose category this Revit does not know matches nothing. pyMEP scans
    every element by name in both cases;
  * only a single match resolves. None, or two of one name, leaves the
    rule target unresolved ("no element named '...' in category ...") as
    a missing one is. pyMEP takes the first it meets.

  For what pyMEP could export - levels, phases, materials and the like,
  whose names are unique in their category - the result is the same as
  pyMEP's.
* Import Project Data: the mapping window's "n of m redirected" count
  follows the combos. pyMEP counts once, when the window opens.
  `MapListWindow.RefreshCount`.

**Annotate**

* Annotate gives every label its leader. pyMEP leaves a label bare when
  its leader should leave the right-hand side of the text - a label
  placed to the left of its bank, and every label on an exactly
  horizontal run: the script imports `TextNoteLeaderType`, a name Revit
  does not have, falls back to the ints 0 and 1 for the two sides, and
  IronPython turns only the int 0 into an enum argument, so `AddLeader(1)`
  raises `TypeError` into the `except` around it. Here both sides add a
  straight leader ending at the bank; the label is placed where pyMEP
  places it. `AnnotateCommand.Run`.
* Annotate attaches leaders at the middle of the label's text
  (`LeaderLeftAttachment` / `LeaderRightAttachment` =
  `LeaderAtachement.Midpoint`). pyMEP's block for it names
  `LeftAttachment` / `RightAttachment` and `Midline`, which Revit does not
  have; it fails inside its `try` and the leader leaves the text where
  the text type puts it. `AnnotateCommand.Run`.
* Annotate, Pipe End Elev and the pipework export behind Encasement: an
  element without an outside-diameter value takes the diameter of its
  first round connector, as `get_od` means to. pyMEP compares
  `Connector.Shape` with the int 0, which IronPython never finds equal
  (section 7.1), and has no diameter for it. Most visible in the fittings
  CSV, whose `OD_mm` is now filled for fittings without an "Outside
  Diameter" parameter. `RevitUtil.GetOd`.

**Conduits**

* Pipes to Conduits creates the missing conduit sizes, so each conduit
  takes its pipe's own size. pyMEP calls `ConduitSize` with five arguments
  where Revit's constructor takes six, logs "could NOT create X mm:
  ConduitSize() takes exactly 6 arguments (5 given)" for every size and
  snaps the conduits to the nearest existing one; behind that, `AddSize`
  returns nothing, so even a working constructor would be reported
  "refused (AddSize returned False)". The sixth argument is the bend
  radius, which the script never names, so the rule for it is DCAutomate's
  own: the bend radius of the standard's size with the nearest outer
  diameter (the smaller on a tie), scaled by the ratio of the outer
  diameters; six times the outer diameter when the standard has no size
  to scale from (`ConduitLib.BendRadiusFor`, `BEND_RADIUS_FACTOR`). A size
  Revit refuses is still listed under "Sizes refused" with Revit's
  reason. `PipesToConduitsCommand.Run`.

**COBie**

* COBie Uniclass decodes the Uniclass CSV tables as UTF-8 and drops a
  leading byte-order mark; a file that is not valid UTF-8 is read one
  character per byte, which is what pyMEP does to every file. In pyMEP
  UTF-8 titles come out garbled and a file starting with a byte-order mark
  is skipped ("no Code / Title columns"). `Cobie.ParseTableCsv(byte[])`,
  `CobieRevit.LoadTables`.
* COBie Uniclass: a parameter name with a character above U+00FF gets a
  stable GUID too. pyMEP hashes a name one byte per character and cannot
  hash such a name; the error is swallowed and Revit picks a GUID that
  differs from project to project. The derivation is DCAutomate's own: the
  lower-cased name as UTF-8, hashed in a second namespace,
  `uuid5(namespace, "utf-8")`, which cannot repeat a GUID of the first.
  Every other name keeps exactly the GUID pyMEP gives it. A shared
  parameter file that already defines such a name keeps the GUID it has.
  `Cobie.ParamGuid`.
* COBie: a whole number outside 32 bits for an Integer parameter fails
  with "'<value>' is too large for an Integer parameter" (or "too
  small"; DCAutomate's wording). pyMEP reports a bare "Set refused", for the
  reason given under Parameters. `CobieRevit.WriteText`.

**Site**

* Element Coordinates and Move to Coordinates label a room, space or area
  with its category and name ("Rooms - Office 101"). pyMEP shows the
  category alone: `_label` reads `el.Name`, which IronPython cannot read
  on them. `ElementCoordinatesCommand.Label`,
  `MoveToCoordinatesCommand.Label`.

**Bridges**

* Build / Update Bridges: when `Floor.Create` fails for the deck, the
  deck result carries Revit's own message. pyMEP falls back to
  `doc.Create.NewSlopedFloor`, which no built year has, and reports
  "'Document' object has no attribute 'NewSlopedFloor'". Should
  `Floor.Create` return nothing without failing, the message is "Revit
  made no deck floor" (DCAutomate's wording). `BridgeRevit.CreateDeck`.

**Kept as pyMEP has it**

* Gully to MH: the script's name test reads the element's name, its
  family's name and - which fails under IronPython and is swallowed - its
  type's name. v1.0 listed that as a bug ("never sees the type name"). It
  is not one: a placed family's own name is its type's name, so the type
  name is the first part of the text in both products. Reading it a
  second time would only add matches across the joins (a type starting
  "FG..." after the family name would read as " fg", a gully). Left as it
  is. `GullyConnect.NameBlob(Element)`.
* Bridge Builder: a design whose floor type is no longer in the model
  opens with no floor type named, where a lost framing, stiffener or
  railing type falls back at once - the page's `fillTypes` fills a
  missing floor type in before it takes an unknown one out. And because
  the page hands its design the model's own list of types rather than a
  copy, the gap is still in that list when Defaults is pressed, which
  then names the model's first floor type. What is built is the same
  either way (the build takes the model's first floor type where the
  design names none); only what the builder shows for the deck differs
  until Defaults is pressed. Found while the page was moved over (v1.18)
  and reproduced: `BridgeBuilder.FillTypes`, `ApplyModelDefaults`, the
  recorded case "old". Swapping the two lines of `fillTypes` would fix
  it in both products.
* Bridge Builder, three things in what it draws, carried over with the
  page's own numbers and seen again when the window was laid beside the
  page (v1.18):
  * a ring with more than six choices has them 76 wide on a circle of
    84, so neighbours overlap: with the nine of a cross beam, "No
    bracing" is half under the choice after it and "Family..." under the
    first and the last. Every choice can still be clicked on the part
    that shows. `openRadial`, `BridgeBuilder.OpenRadial`.
  * on a bridge that rises along its span the elevation's note "top
    chord to the post face, cutback ..." is written at the height of the
    low end and the chord runs through it;
  * and under the low end the third line of notes ("bottom chord to the
    post face, cutback ... at the posts") is half under the strip of
    chord pieces. Both read in full on a level bridge.

### 13.4 Not reproduced exactly

**All tools**

* Error text. Where pyMEP printed `str(ex)` of an exception, DCAutomate
  prints `ex.Message`. For Revit and .NET exceptions that is the same
  text. It differs where the Python raised a Python-native error on bad
  data (`AttributeError`, `TypeError`, IronPython's `IOError` "[Errno 2]"
  prefixes, the json module's parse messages): the step that fails and
  what is rolled back are the same, the wording is .NET's or `Json.Parse`'s.
  Where a message shows `type(ex).__name__`, `Py.ExcName(ex)` gives the
  name IronPython showed (`Exception` for a Revit API exception,
  `SystemError` for an invalid operation or a null reference, `ValueError`
  for a bad argument). Only damaged files, settings or models reach these.
* Order. IronPython 2.7 iterates dicts and sets in hash order, not
  insertion order. Lines to Pipes, Update Pipes, Merge Pipes and Match
  Sections emulate it for int and long keys (`LinesToPipes.IpyDictOrder`,
  `MergePipes.IpyKeyOrder`), and the routing sizes a diameter snaps to
  are walked in the set's order (`LandXmlPlace2.SetOrder`: Place Pipes,
  Gully to MH, Connect Fixtures and the tools built on them); everywhere
  else DCAutomate uses first-seen order. Visible only in ties:
  * names equal apart from letter case, in a list sorted by lower case
    (Family at Pipe Top's categories and families, Connect Inflow's
    workset list, Align to Topo's types, Bulk Change's families / types /
    parameters, Pipe Dia+Slope's worksets, Copy CAD Lines' styles and
    layers, Place at Coordinates' categories, the node / type pickers of
    the drainage tools);
  * two candidate types with the same label (Sheets Full Pipeline, Create
    Sections), two chamber marks of the same length matching one view
    name (Sheet Setup, Sheets Full Pipeline);
  * Drape Floor's "they landed on:" categories with equal hit counts;
  * equally frequent "Why some failed" reasons (Copy CAD Lines), which of
    `obstacle_x` / `obstable_x` wins when both hold values (Export
    Manholes);
  * the order of notes: Import Project Data's "subcategory not in this
    model" notes and its view-range planes (file order), the order ids are
    deleted or listed as kept by Delete / Update Bridges, the key order of
    `members` in `bridges.json`.
* Python ints have no size limit; here they do. Integers longer than 64
  bits are "not a number" where Python carried on with a long: Sheet
  Setup's scale, plane numbers, Sheets Full Pipeline's number fields, pile
  marks (more than 18 digits), a Collection or BendIdx number beyond 32
  bits in Encasement's bends CSV (the run ends in "Build Connections
  failed").

**Electrical - Encasement**

* The analysis is pyMEP's CPython 3 code (`conduit_analysis/`) and follows
  CPython 3.12+ (`Py3`, `ConduitAnalysis.Num`): float sums are
  Neumaier-compensated as in 3.12+, so an older Python could differ in the
  last bit of a bend-radius average (not visible in the 2- and 4-decimal
  CSVs).
* Input CSVs are read as UTF-8 (byte-order mark kept as Python's utf-8
  codec does) with Latin-1 for bytes that are not UTF-8; the chain-order
  and centreline CSVs are written UTF-8. The Python used the Windows
  locale code page. Differs only for non-ASCII element or type names.
* Output lines end in "\n"; the child process on Windows wrote "\r\n". The
  Markdown and the log read the same.

**Pipe Networks**

* Merge Pipes: an element id beyond 32 bits falls back to insertion order
  in the emulated dict order (IronPython hashed it as a long).
* Lines to Pipes: a style slope written with non-Latin digits (`\u0663`)
  is not read as a number; IronPython's `float()` took it.

**Networks**

* Apply Edits: when one network edit reshapes two or more main lines, the
  branches are rebuilt in file order instead of IronPython's dict order of
  the rebuilt lines. Each branch is rebuilt against its own main, so the
  result should be the same. `DrainageNetworks.ApplyEdits`.

**Fencing**

* Fence Network: when two configurations are bound to the same line
  style, the one that wins follows the order of the configurations in the
  settings (`FenceNetworkLogic.Bound`); pyMEP took IronPython's hash order.
* Fence Configs: configurations, and the keys inside each, are written to
  `pyMEP_settings.json` in insertion order, not IronPython's dict order.
  The settings export is written with sorted keys and is unaffected.
* Fence Network: where several lines meet at a corner, double posts are
  placed in ascending line order (`FenceRevit.PlanNetwork`); IronPython's
  int-keyed dict order matches that for small line indices and can differ
  from about seven lines on. Only the order of placement and of the
  "no Diameter" notes can change, not positions or marks. The "(NOT in the
  model: ...)" list of named terrains is in configuration order.
* Equations: the interpreter (`Fence.PyExpr`) rejects, as a syntax error,
  what an equation has no use for - lambda, list / dict / set displays,
  comprehensions, keyword or star arguments, complex numbers. An integer
  result too large for 64 bits becomes a float where Python made a long.
  Syntax-error wording is reproduced for the common cases only, and
  `'{}{}'.format(1)` says "tuple index out of range" where IronPython says
  "index out of range: 1".

**Project Data Transfer**

* Import Project Data: in the mapping window a filter with no name always
  stays "(import as is)": the result cannot hold a null key. Only files
  that validation already flags reach it.

**Bridges**

* `member_ids` read from `bridges.json` are converted to whole numbers; a
  float id is written back as an integer.

**Outside the ribbon - Verify Exports (`tools/VerifyExports`)**

* The port of `scripts/verify_exports.py` (CPython 3) prints only the
  first and the last line of an uncaught traceback; the exit code and the
  stdout before it are the same.
* Malformed XML and JSON fail with the same exception type and a
  different message after the colon. `Json.Parse` accepts leading zeros,
  `1.` and raw control characters where CPython's json refuses them.
* The "flat" list follows XML order (the Python iterated a set whose
  order changes per process). `str.lower()` is `ToLowerInvariant`; file
  errors use the Linux texts.
