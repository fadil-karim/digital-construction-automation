using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - AK's hatches as Revit's own. Every hatch of the markups
    /// becomes a drafting fill pattern of its name ("PRoW Fill Crosshatch"),
    /// made from its lines, and every way AK used one becomes a filled region
    /// type: named after the pattern and drawn black, with " - Opaque" after
    /// it where AK had it hide what is behind; a region of one colour gets a
    /// solid type named after the colour. What the model has under the name
    /// already is used as it is - a type somebody tuned stays tuned - and the
    /// rest is made the first time a region needs it.
    ///
    /// A hatch Revit will not make a pattern of falls back to the one type
    /// picked for hatches, as every hatch did before; "PRoW hatches.pat" in
    /// the exports has the same patterns for loading by hand.
    ///
    /// Needs an open transaction. Made for one transaction: after a roll
    /// back, what it made is gone, and another one has to be made.
    /// </summary>
    public sealed class ProwHatches
    {
        private readonly Document _doc;
        private readonly Prow.Styles _styles;
        private readonly ProwRevit.Kit _kit;
        /// <summary>The Revit type of a region type of the markups; null where it takes the picked one.</summary>
        private readonly Dictionary<string, ElementId> _typeOf = new Dictionary<string, ElementId>(StringComparer.Ordinal);
        /// <summary>The Revit type of a name; null where it could not be made.</summary>
        private readonly Dictionary<string, ElementId> _byName = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ElementId> _patterns = new Dictionary<string, ElementId>(StringComparer.Ordinal);
        private Dictionary<string, FilledRegionType> _have;

        /// <summary>What was made, by name; and what Revit refused, in words.</summary>
        public readonly List<string> TypesMade = new List<string>(), PatternsMade = new List<string>(), Notes = new List<string>();

        public ProwHatches(Document doc, Prow.Styles styles, ProwRevit.Kit kit)
        {
            _doc = doc;
            _styles = styles ?? new Prow.Styles();
            _kit = kit;
        }

        /// <summary>
        /// The filled region type of a region type of the markups
        /// (Prow.RegionType.Id): the model's own of that name, else made
        /// now. Null where there is none to be had - the region then takes
        /// the type picked for hatches.
        /// </summary>
        public ElementId TypeFor(string regionType)
        {
            if (regionType == null) return null;
            ElementId id;
            if (_typeOf.TryGetValue(regionType, out id)) return id;
            id = null;
            try
            {
                Prow.RegionType t;
                if (_styles.RegionTypes.TryGetValue(regionType, out t))
                {
                    ProwFit.RegionSpec spec = ProwFit.SpecOf(t, _styles);
                    if (spec != null) id = Type(spec);
                }
            }
            catch (Exception)
            {
                id = null;
            }
            _typeOf[regionType] = id;
            return id;
        }

        /// <summary>
        /// Every fill pattern and region type the markups can ask for, so
        /// that they are in the model before anything is drawn: how many
        /// types the markups have, and how many of them the model has now.
        /// </summary>
        public void MakeAll(out int wanted, out int there)
        {
            List<ProwFit.RegionSpec> specs = ProwFit.Specs(_styles);
            wanted = specs.Count;
            there = 0;
            foreach (ProwFit.RegionSpec spec in specs)
            {
                ElementId id = null;
                try { id = Type(spec); } catch (Exception) { }
                if (id != null) there++;
            }
        }

        // ------------------------------------------------------------------ region types

        private Dictionary<string, FilledRegionType> Have()
        {
            if (_have != null) return _have;
            _have = new Dictionary<string, FilledRegionType>(StringComparer.OrdinalIgnoreCase);
            foreach (FilledRegionType t in new FilteredElementCollector(_doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>())
            {
                string name = null;
                try { name = t.Name; } catch (Exception) { }
                if (!string.IsNullOrEmpty(name) && !_have.ContainsKey(name)) _have[name] = t;
            }
            return _have;
        }

        private ElementId Type(ProwFit.RegionSpec spec)
        {
            ElementId id;
            if (_byName.TryGetValue(spec.Name, out id)) return id;
            FilledRegionType have;
            if (Have().TryGetValue(spec.Name, out have)) id = have.Id;
            else id = spec.Pattern != null ? Hatched(spec) : Solid(spec);
            _byName[spec.Name] = id;
            return id;
        }

        private ElementId Hatched(ProwFit.RegionSpec spec)
        {
            ElementId pattern = Pattern(spec.Pattern);
            if (pattern == null) return null;
            FilledRegionType t = Duplicate(spec.Name);
            if (t == null) return null;
            try
            {
                t.ForegroundPatternId = pattern;
                t.ForegroundPatternColor = Colour(spec.Colour);
            }
            catch (Exception ex)
            {
                Drop(t);
                Say("Revit would not make the filled region type '" + spec.Name + "'" + Says(ex) + ": its hatches take the type picked for hatches.");
                return null;
            }
            try { t.BackgroundPatternId = ElementId.InvalidElementId; } catch (Exception) { }
            if (spec.Opaque)
            {
                try { t.IsMasking = true; } catch (Exception) { }
                if (spec.Background != null)
                {
                    // the grey AK put behind the hatch: a solid background, where this Revit takes one
                    try
                    {
                        ElementId solid = _kit.SolidFill;
                        if (solid != null)
                        {
                            t.BackgroundPatternId = solid;
                            t.BackgroundPatternColor = Colour(spec.Background);
                        }
                    }
                    catch (Exception)
                    {
                        try { t.BackgroundPatternId = ElementId.InvalidElementId; } catch (Exception) { }
                    }
                }
            }
            else
            {
                try { t.IsMasking = false; } catch (Exception) { }
            }
            Made(spec.Name, t);
            return t.Id;
        }

        private ElementId Solid(ProwFit.RegionSpec spec)
        {
            int[] c = spec.Colour ?? new[] { 0, 0, 0 };
            if (c[0] == 0 && c[1] == 0 && c[2] == 0) return _kit.BlackSolid;        // the model's own black, as the small fills take
            ElementId solid = _kit.SolidFill;
            if (solid == null) return null;
            FilledRegionType t = Duplicate(spec.Name);
            if (t == null) return null;
            try
            {
                t.ForegroundPatternId = solid;
                t.ForegroundPatternColor = Colour(c);
            }
            catch (Exception ex)
            {
                Drop(t);
                Say("Revit would not make the filled region type '" + spec.Name + "'" + Says(ex) + ": its regions take the type picked for hatches.");
                return null;
            }
            try { t.BackgroundPatternId = ElementId.InvalidElementId; } catch (Exception) { }
            try { t.IsMasking = false; } catch (Exception) { }
            Made(spec.Name, t);
            return t.Id;
        }

        private FilledRegionType Duplicate(string name)
        {
            var from = _doc.GetElement(_kit.DefaultRegionType) as FilledRegionType;
            if (from == null)
            {
                Say("The model has no filled region type to make '" + name + "' from.");
                return null;
            }
            try
            {
                return from.Duplicate(name) as FilledRegionType;
            }
            catch (Exception ex)
            {
                Say("Revit would not make the filled region type '" + name + "'" + Says(ex) + ".");
                return null;
            }
        }

        private void Made(string name, FilledRegionType t)
        {
            TypesMade.Add(name);
            if (_have != null) _have[name] = t;
        }

        private void Drop(Element el)
        {
            try { _doc.Delete(el.Id); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ fill patterns

        /// <summary>The drafting fill pattern of a hatch of the markups: the model's own of that name, else made from its lines. Null where Revit will not have it.</summary>
        private ElementId Pattern(string patternId)
        {
            ElementId id;
            if (_patterns.TryGetValue(patternId, out id)) return id;
            id = null;
            Prow.FillPattern p = _styles.FillPatternOf(patternId);
            if (p != null && !string.IsNullOrEmpty(p.Name))
            {
                try
                {
                    FillPatternElement have = FillPatternElement.GetFillPatternElementByName(_doc, FillPatternTarget.Drafting, p.Name);
                    id = have != null ? have.Id : Make(p);
                }
                catch (Exception ex)
                {
                    id = null;
                    Say("Revit would not make the fill pattern '" + p.Name + "'" + Says(ex) + ": its hatches take the type picked for hatches. " + ByHand);
                }
            }
            _patterns[patternId] = id;
            return id;
        }

        private const string ByHand = "'PRoW hatches.pat' in the exports has it for loading by hand.";

        private ElementId Make(Prow.FillPattern p)
        {
            List<ProwFit.PatternGrid> lines = ProwFit.RevitGrids(p);
            var grids = new List<FillGrid>();
            int refused = 0;
            foreach (ProwFit.PatternGrid g in lines)
            {
                try
                {
                    var fg = new FillGrid();
                    fg.Angle = g.Angle;
                    fg.Origin = new UV(g.U, g.V);
                    fg.Offset = g.Offset;
                    fg.Shift = g.Shift;
                    if (g.Segments != null && g.Segments.Length > 0) fg.SetSegments(g.Segments.ToList());
                    grids.Add(fg);
                }
                catch (Exception)
                {
                    refused++;
                }
            }
            if (grids.Count == 0)
            {
                Say("Revit took none of the lines of the hatch '" + p.Name + "': its hatches take the type picked for hatches. " + ByHand);
                return null;
            }
            var fp = new FillPattern(p.Name, FillPatternTarget.Drafting, FillPatternHostOrientation.ToView);
            fp.SetFillGrids(grids);
            FillPatternElement made = FillPatternElement.Create(_doc, fp);
            PatternsMade.Add(p.Name);
            if (refused > 0)
                Say("The fill pattern '" + p.Name + "' is short of " + refused.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of its " +
                    lines.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " families of lines, which Revit would not take: compare it with the PDF. " + ByHand);
            return made.Id;
        }

        // ------------------------------------------------------------------ helpers

        private static Color Colour(int[] c)
        {
            c = c ?? new[] { 0, 0, 0 };
            return new Color((byte)c[0], (byte)c[1], (byte)c[2]);
        }

        private void Say(string what)
        {
            if (!Notes.Contains(what)) Notes.Add(what);
        }

        private static string Says(Exception ex)
        {
            string s = ex != null ? (ex.Message ?? "").Trim() : "";
            int nl = s.IndexOfAny(new[] { '\r', '\n' });
            if (nl >= 0) s = s.Substring(0, nl).Trim();
            if (s.Length > 160) s = s.Substring(0, 160).TrimEnd() + "…";
            s = s.TrimEnd('.');
            return s.Length == 0 ? "" : " (Revit says: " + s + ")";
        }
    }
}
