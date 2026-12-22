using System;
using System.Collections.Generic;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    /// <summary>
    /// PRoW Bridge - a sheet's markups as a DXF file, the file the browser
    /// dashboard saved up to v1.9, character for character.
    /// </summary>
    public static class ProwDxf
    {
        public sealed class Options
        {
            /// <summary>
            /// Model units to a millimetre on paper: 1 for a file the size of
            /// the sheet, a view's scale (20 for 1:20) for one at full size.
            /// </summary>
            public double Scale = 1;
            /// <summary>The page point (PDF points, y down) that becomes 0,0. ForSheet: the sheet's bottom-left corner.</summary>
            public double BaseX, BaseY;
            /// <summary>x0, y0, x1, y1 in PDF points: only the markups in it. Null: the whole sheet.</summary>
            public double[] Area;
            /// <summary>Text heights: the height of the capitals (what CAD calls the text height); false - the font size.</summary>
            public bool CapHeight = true;
            /// <summary>The view the file is of, for its name; null for none.</summary>
            public string View;
            /// <summary>
            /// The layers switched off: MK-… layers and the MK-REGION-…
            /// layers of the filled regions. Null: those ProwBoard.Layers
            /// leaves out by default (sketch geometry and snapshots).
            /// </summary>
            public ICollection<string> Off;
        }

        public sealed class Result
        {
            public string Dxf;
            /// <summary>How many entities the file holds.</summary>
            public int Entities;
        }

        /// <summary>The whole sheet at the size it is on paper, 0,0 at its bottom-left corner.</summary>
        public static Options ForSheet(ProwBoard.Sheet sheet)
        {
            throw new NotImplementedException();
        }

        /// <summary>One view: what lies in it, at its own scale, 0,0 at its base point.</summary>
        public static Options ForView(ProwBoard.Sheet sheet, ProwBoard.View view)
        {
            throw new NotImplementedException();
        }

        public static Result Build(ProwBoard.Set set, ProwBoard.Sheet sheet, Options o, ProwChoices choices)
        {
            throw new NotImplementedException();
        }

        /// <summary>"HTR-GHD-PR-BD-DR-S-0031_markups_V2_1-20.dxf".</summary>
        public static string FileName(ProwBoard.SheetInfo sheet, Options o)
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>PRoW Bridge - the other files the window saves.</summary>
    public static class ProwExport
    {
        public const string TextListFile = "PRoW-markup-text.csv";

        /// <summary>
        /// The text of every markup of every sheet as a CSV list - sheet,
        /// item, kind, layer, text, place, rotation, size, colour, whether a
        /// DXF export holds it, author and date - as the dashboard saved it:
        /// the text starts with a byte order mark and its lines end CR LF.
        /// <paramref name="off"/> as ProwDxf.Options.Off.
        /// </summary>
        public static string TextList(ProwBoard.Set set, ProwChoices choices, ICollection<string> off)
        {
            throw new NotImplementedException();
        }
    }
}
