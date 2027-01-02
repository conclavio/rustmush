using System;
using System.Collections.Generic;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>What the ground of a cell is, as the server told it.</summary>
    internal enum TacSimGroundClass : byte
    {
        /// <summary>A mark stands there, and nobody says what is under it.</summary>
        Untold,
        Loose,
        Rock,
        Ice,
        /// <summary>Other ground that a rig passes.</summary>
        Other,
        Crater,
        /// <summary>A rig does not pass.</summary>
        Shut
    }

    /// <summary>
    /// The picture of one `site.map` frame: the ground, and where things stand on it, in meters from the south-west corner of the site. A frame has cells
    /// of two kinds. Those of its rows are `span` cells of the site wide, and a mark that stands in the rows has such a cell. A rig, a reading and the rig
    /// of somebody else have a cell of the site. <see cref="OfFrameCell"/> and <see cref="OfSiteCell"/> are the two ways in, and there is no third one.
    /// </summary>
    internal sealed class TacSimGroundMapData : ITacSimMapGround
    {
        internal const int MetersOfCell = 10;
        /// <summary>A site has four by four blocks. A is that in the north-west, and P that in the south-east.</summary>
        private const int BlocksOfSide = 4;

        /// <summary>In cells of the frame.</summary>
        internal readonly int Width, Height;
        /// <summary>The cell of the site at the south-west corner, and how many of them a cell of the frame is wide.</summary>
        internal readonly int X0, Y0, Span;
        /// <summary>The side of the whole site, in its cells.</summary>
        internal readonly int SideOfSite;
        internal readonly bool IsWhole;
        private readonly TacSimGroundClass[] _ground;
        internal readonly IReadOnlyList<Pit> Pits;
        internal readonly IReadOnlyList<Other> Others;
        /// <summary>Crates, and wrecks, casualties and remains, by their signs in the rows. The list `site.ground` has their words and no cell.</summary>
        internal readonly IReadOnlyList<Left> Lefts;
        /// <summary>The ship on its pad, in meters, or null where the frame does not have it: outside the window, and in a drive view under a rig.</summary>
        internal readonly Vector2? Ship;

        internal readonly struct Pit
        {
            /// <summary>In meters. It is the pocket where somebody has drilled.</summary>
            internal readonly Vector2 At;
            internal readonly bool IsWorkedOut;
            internal Pit(Vector2 at, bool isWorkedOut) => (At, IsWorkedOut) = (at, isWorkedOut);
        }

        /// <summary>Something that lies there.</summary>
        internal readonly struct Left
        {
            internal readonly Vector2 At;
            internal readonly bool IsCrate;
            internal Left(Vector2 at, bool isCrate) => (At, IsCrate) = (at, isCrate);
        }

        /// <summary>A rig of somebody else, within sight of one of the player's.</summary>
        internal readonly struct Other
        {
            internal readonly Vector2 At;
            internal readonly bool IsSounding;
            internal Other(Vector2 at, bool isSounding) => (At, IsSounding) = (at, isSounding);
        }

        private TacSimGroundMapData(JsonNode frame, JsonNode site, int width, int height)
        {
            (Width, Height) = (width, height);
            var grid = site["grid"];
            Span = Math.Max(1, grid.Int("span", 1));
            (X0, Y0) = (grid.Int("x0"), grid.Int("y0"));
            IsWhole = site.Str("view") == "site";
            int told = frame["extent"].AsArray() is { Count: >= 2 } extent ? extent[0].AsInt() * (IsWhole ? Span : 1) : 0;
            SideOfSite = told > 0 ? told : Math.Max(X0 + Width * Span, Y0 + Height * Span);

            char[] glyphs = TacSimTerrainDecoder.DecodeRleGlyphRows(frame["rows"], Width, Height);
            _ground = new TacSimGroundClass[Width * Height];
            for (int i = 0; i < _ground.Length; i++) _ground[i] = ClassOf(glyphs[i]);
            // What lies under the player's own rigs is told apart. It can be a mark too.
            foreach (var row in site["under"].AsArray() ?? new List<JsonNode>())
                if (row.AsArray() is { Count: >= 3 } under && under[2].AsString(string.Empty) is { Length: > 0 } glyph && IsInFrame(under[0].AsInt(-1), under[1].AsInt(-1)))
                {
                    int at = under[1].AsInt() * Width + under[0].AsInt();
                    _ground[at] = ClassOf(glyph[0]);
                    glyphs[at] = glyph[0];
                }
            var pits = new List<Pit>();
            var lefts = new List<Left>();
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    if (glyphs[y * Width + x] is 'v' or 'V') pits.Add(new Pit(OfFrameCell(x, y), glyphs[y * Width + x] == 'V'));
                    else if (glyphs[y * Width + x] is '&' or '%') lefts.Add(new Left(OfFrameCell(x, y), glyphs[y * Width + x] == '&'));
            (Pits, Lefts) = (pits, lefts);
            var others = new List<Other>();
            foreach (var row in site["others"].AsArray() ?? new List<JsonNode>())
                if (row["cell"].AsArray() is { Count: >= 2 } cell) others.Add(new Other(OfSiteCell(cell[0].AsInt(), cell[1].AsInt()), row.Bool("sounding")));
            Others = others;
            Ship = site["marks"]["hull"].AsArray() is { Count: >= 2 } hull && IsInFrame(hull[0].AsInt(-1), hull[1].AsInt(-1)) ? OfFrameCell(hull[0].AsInt(), hull[1].AsInt()) : (Vector2?)null;
        }

        /// <summary>Null of a frame without ground, such as a refusal.</summary>
        internal static TacSimGroundMapData Read(JsonNode frame)
        {
            if (frame == null || !frame["site"].IsObject || !frame["rows"].IsArray) return null;
            int width = frame.Int("width"), height = frame.Int("height");
            return width <= 0 || height <= 0 || width > TacSimTerrainDecoder.MaxGridDimension || height > TacSimTerrainDecoder.MaxGridDimension ? null
                : new TacSimGroundMapData(frame, frame["site"], width, height);
        }

        private static TacSimGroundClass ClassOf(char glyph) => glyph switch
        {
            ',' => TacSimGroundClass.Loose,
            '^' => TacSimGroundClass.Rock,
            '=' => TacSimGroundClass.Ice,
            '_' => TacSimGroundClass.Other,
            'O' => TacSimGroundClass.Crater,
            ' ' => TacSimGroundClass.Shut,
            _ => TacSimGroundClass.Untold,
        };

        /// <summary>As it stands in the legend, or null where nobody told.</summary>
        internal static string WordOf(TacSimGroundClass ground) => ground switch
        {
            TacSimGroundClass.Loose => "loose",
            TacSimGroundClass.Rock => "rock",
            TacSimGroundClass.Ice => "ice",
            TacSimGroundClass.Other => "other",
            TacSimGroundClass.Crater => "crater",
            TacSimGroundClass.Shut => "closed",
            _ => null,
        };

        private bool IsInFrame(int fx, int fy) => fx >= 0 && fy >= 0 && fx < Width && fy < Height;

        /// <summary>The ground of a cell of the frame, for the picture of it.</summary>
        internal TacSimGroundClass GroundAt(int fx, int fy) => IsInFrame(fx, fy) ? _ground[fy * Width + fx] : TacSimGroundClass.Untold;

        /// <summary>The ground of a cell of the site, or null outside the picture.</summary>
        internal TacSimGroundClass? GroundOfSiteCell(int x, int y)
        {
            int fx = (int)Math.Floor((x - X0) / (double)Span), fy = (int)Math.Floor((y - Y0) / (double)Span);
            return IsInFrame(fx, fy) ? GroundAt(fx, fy) : (TacSimGroundClass?)null;
        }

        /// <summary>Whether ground of this kind is in the picture, so that a legend has to name it.</summary>
        internal bool Has(TacSimGroundClass ground) => Array.IndexOf(_ground, ground) >= 0;

        /// <summary>Whether both pictures have the same ground, so that it need not be drawn again.</summary>
        internal bool HasGroundOf(TacSimGroundMapData other)
        {
            if (other == null || (Width, Height, X0, Y0, Span) != (other.Width, other.Height, other.X0, other.Y0, other.Span)) return false;
            for (int i = 0; i < _ground.Length; i++)
                if (_ground[i] != other._ground[i]) return false;
            return true;
        }

        /// <summary>The middle of a cell of the rows, in meters.</summary>
        internal Vector2 OfFrameCell(int fx, int fy) => new Vector2((X0 + (fx + 0.5f) * Span) * MetersOfCell, (Y0 + (fy + 0.5f) * Span) * MetersOfCell);

        /// <summary>The middle of a cell of the site, in meters.</summary>
        internal static Vector2 OfSiteCell(int x, int y) => new Vector2((x + 0.5f) * MetersOfCell, (y + 0.5f) * MetersOfCell);

        /// <summary>The cell of the site at this place, kept on the site.</summary>
        internal (int X, int Y) SiteCellAt(Vector2 meters) =>
            (Mathf.Clamp(Mathf.FloorToInt(meters.x / MetersOfCell), 0, SideOfSite - 1), Mathf.Clamp(Mathf.FloorToInt(meters.y / MetersOfCell), 0, SideOfSite - 1));

        /// <summary>What the picture shows of the site, in meters.</summary>
        internal Rect Shown => new Rect(X0 * MetersOfCell, Y0 * MetersOfCell, Width * Span * MetersOfCell, Height * Span * MetersOfCell);

        // ---- For the map ------------------------------------------------------------------------------------

        Rect ITacSimMapGround.Shown => Shown;
        int ITacSimMapGround.CellsWide => Width;
        int ITacSimMapGround.CellsHigh => Height;
        /// <summary>The middle one of nine points is the dot of ground that nobody told.</summary>
        int ITacSimMapGround.Fine => 3;
        Color ITacSimMapGround.ColorOf(int x, int y, int pointX, int pointY) =>
            GroundAt(x, y) is var ground && ground == TacSimGroundClass.Untold && pointX == 1 && pointY == 1 ? TacSim.UI.TacSimPalette.GroundUntoldDot : TacSim.UI.TacSimGroundMap.ColorOf(ground);
        (int X, int Y) ITacSimMapGround.CellAt(Vector2 meters) => SiteCellAt(meters);
        bool ITacSimMapGround.SameGroundAs(ITacSimMapGround other) => HasGroundOf(other as TacSimGroundMapData);

        private int SideOfBlock => SideOfSite / BlocksOfSide;

        /// <summary>The letter of the block with this cell of the site, or null outside it.</summary>
        internal string BlockOf((int X, int Y) cell)
        {
            if (cell.X < 0 || cell.Y < 0 || cell.X >= SideOfSite || cell.Y >= SideOfSite || SideOfBlock == 0) return null;
            int row = BlocksOfSide - 1 - cell.Y / SideOfBlock, column = cell.X / SideOfBlock;
            return ((char)('A' + row * BlocksOfSide + column)).ToString();
        }

        /// <summary>The block of a letter, in meters, or null of another letter.</summary>
        internal Rect? RectOf(string letter)
        {
            int at = letter?.Length == 1 ? letter[0] - 'A' : -1;
            if (at < 0 || at >= BlocksOfSide * BlocksOfSide) return null;
            float side = SideOfBlock * MetersOfCell;
            return new Rect(at % BlocksOfSide * side, (BlocksOfSide - 1 - at / BlocksOfSide) * side, side, side);
        }
    }
}
