using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>What the ground of a fight is, for the picture of it.</summary>
    internal enum TacSimFightGround : byte
    {
        /// <summary>Nobody told.</summary>
        Untold,
        Open, Road, Woods, WoodsDeep, Water, WaterDeep, Rough, Wall
    }

    /// <summary>
    /// The ground of a fight as one `arena.map` frame has it. Its cells are those of the arena, 10 m wide, and the first row is the south edge. The server
    /// sends the whole ground, or a window of it around the machine when the ground is too large. Nothing of the ground that the view draws until this has
    /// come can reach it.
    /// </summary>
    internal sealed class TacSimFightMapData : ITacSimMapGround
    {
        /// <summary>A named place of the ground.</summary>
        internal sealed class Place
        {
            internal string Letter = string.Empty, Name = string.Empty;
            internal (int X, int Y) Cell;
            internal Vector2 At => Middle(Cell);
        }

        internal const float MetersOfCell = TacSimFightFrame.MetersOfCell;
        /// <summary>A window is asked for again when the machine is nearer to its edge than this share of its side, and not oftener than this.</summary>
        internal const float NearEdge = 0.25f, AskAgainSeconds = 30f;

        internal readonly long Match;
        /// <summary>The name of the ground in the files of the server, as `tacsim.arena.proving_ground`.</summary>
        internal readonly string Surface;
        internal readonly int Width, Height;
        internal readonly int X0, Y0;
        /// <summary>The whole ground, in cells. It is larger than the picture when that is a window.</summary>
        internal readonly int WholeWidth, WholeHeight;
        internal readonly IReadOnlyList<Place> Places;
        private readonly TacSimFightGround[] _ground;
        private readonly float[] _height;
        private readonly string[] _words;
        private readonly char[] _glyphs;

        internal bool IsWindow => Width < WholeWidth || Height < WholeHeight;
        /// <summary>What the picture has, in meters from the south-west corner of the arena.</summary>
        internal Rect Shown => new Rect(X0 * MetersOfCell, Y0 * MetersOfCell, Width * MetersOfCell, Height * MetersOfCell);
        /// <summary>The whole ground.</summary>
        internal Rect Whole => new Rect(0f, 0f, WholeWidth * MetersOfCell, WholeHeight * MetersOfCell);

        /// <summary>Null of a frame without ground, such as one that says that nobody sits at the controls.</summary>
        internal static TacSimFightMapData Read(JsonNode frame)
        {
            if (frame == null || !frame["rows"].IsArray || !frame["match"].IsNumber) return null;
            int width = frame.Int("width"), height = frame.Int("height");
            return width <= 0 || height <= 0 || width > TacSimTerrainDecoder.MaxGridDimension || height > TacSimTerrainDecoder.MaxGridDimension ? null : new TacSimFightMapData(frame, width, height);
        }

        private TacSimFightMapData(JsonNode frame, int width, int height)
        {
            (Match, Surface, Width, Height) = (frame.Long("match"), frame.Str("surface", string.Empty), width, height);
            if (frame["origin_cell"].AsArray() is { Count: >= 2 } origin) (X0, Y0) = (origin[0].AsInt(), origin[1].AsInt());
            (WholeWidth, WholeHeight) = frame["extent"].AsArray() is { Count: >= 2 } extent ? (Math.Max(extent[0].AsInt(), X0 + width), Math.Max(extent[1].AsInt(), Y0 + height)) : (X0 + width, Y0 + height);
            var words = new Dictionary<char, string>();
            foreach (var row in frame["legend"].AsArray() ?? new List<JsonNode>())
                if (row.AsArray() is { Count: >= 2 } one && one[0].AsString() is { Length: 1 } glyph) words[glyph[0]] = one[1].AsString(string.Empty);
            _glyphs = TacSimTerrainDecoder.DecodeRleGlyphRows(frame["rows"], width, height);
            _words = new string[256];
            foreach (var one in words.Where(one => one.Key < 256)) _words[one.Key] = one.Value;
            var kinds = new TacSimFightGround[256];
            for (int i = 0; i < 256; i++) kinds[i] = ClassOf(_words[i]);
            _ground = _glyphs.Select(glyph => glyph < 256 ? kinds[glyph] : TacSimFightGround.Untold).ToArray();
            _height = frame["elev"]["data"].AsString() is { Length: > 0 } relief
                ? TacSimTerrainDecoder.DecodeZigzagLeb128DeltaElevCm(relief, width * height).Select(one => one * 0.01f * Math.Max(1, frame["elev"].Int("unit_cm", 1))).ToArray()
                : new float[width * height];
            Places = (frame["spots"].AsArray() ?? new List<JsonNode>()).Where(one => one["cell"].AsArray() is { Count: >= 2 } && one.Str("letter", string.Empty).Length > 0)
                .Select(one => new Place { Letter = one.Str("letter"), Name = one.Str("name", string.Empty), Cell = (one["cell"][0].AsInt(), one["cell"][1].AsInt()) }).ToList();
        }

        /// <summary>By the words of the legend, which are the names that the server has for its ground.</summary>
        private static TacSimFightGround ClassOf(string word) => word switch
        {
            "road" or "paved" or "platform" => TacSimFightGround.Road,
            "woods_light" => TacSimFightGround.Woods,
            "woods_heavy" => TacSimFightGround.WoodsDeep,
            "water" => TacSimFightGround.Water,
            "water_deep" => TacSimFightGround.WaterDeep,
            "rubble" or "rock" => TacSimFightGround.Rough,
            "wall" => TacSimFightGround.Wall,
            "ground" or "grass" or "floor" or "door" or "sand" or "ice" or "regolith" => TacSimFightGround.Open,
            _ => TacSimFightGround.Untold,
        };

        internal static Vector2 Middle((int X, int Y) cell) => new Vector2((cell.X + 0.5f) * MetersOfCell, (cell.Y + 0.5f) * MetersOfCell);

        private int? IndexOf(int x, int y) => x < X0 || y < Y0 || x >= X0 + Width || y >= Y0 + Height ? (int?)null : (y - Y0) * Width + x - X0;
        internal bool Has((int X, int Y) cell) => IndexOf(cell.X, cell.Y) != null;

        /// <summary>The ground of a cell of the arena. One outside the window is <see cref="TacSimFightGround.Untold"/> and never open ground.</summary>
        internal TacSimFightGround GroundAt(int x, int y) => IndexOf(x, y) is { } at ? _ground[at] : TacSimFightGround.Untold;
        internal float HeightAt(int x, int y) => IndexOf(x, y) is { } at ? _height[at] : 0f;

        /// <summary>The ground in the words of the server, as `woods, light`, or null outside the window.</summary>
        internal string WordAt(int x, int y)
        {
            if (!(IndexOf(x, y) is { } at) || _glyphs[at] >= 256 || !(_words[_glyphs[at]] is { Length: > 0 } word)) return null;
            return string.Join(", ", word.Split('_'));
        }

        /// <summary>The cell of the arena at a place, kept on the ground that is loaded.</summary>
        internal (int X, int Y) CellAt(Vector2 meters) =>
            (Mathf.Clamp(Mathf.FloorToInt(meters.x / MetersOfCell), X0, X0 + Width - 1), Mathf.Clamp(Mathf.FloorToInt(meters.y / MetersOfCell), Y0, Y0 + Height - 1));

        /// <summary>The nearest place within so many meters of a cell, or null.</summary>
        internal Place Near((int X, int Y) cell, float meters) =>
            Places.Select(one => (one, far: Vector2.Distance(one.At, Middle(cell)))).Where(one => one.far <= meters).OrderBy(one => one.far).Select(one => one.one).FirstOrDefault();

        internal Place On((int X, int Y) cell) => Places.FirstOrDefault(one => one.Cell == cell);

        /// <summary>
        /// The machine nears an edge of the window that is no edge of the ground, so the server has more to show there. Of the whole ground never.
        /// </summary>
        internal bool WantsAnother((int X, int Y) cell)
        {
            if (!IsWindow) return false;
            float x = Width * NearEdge, y = Height * NearEdge;
            return X0 > 0 && cell.X - X0 < x || Y0 > 0 && cell.Y - Y0 < y || X0 + Width < WholeWidth && X0 + Width - 1 - cell.X < x || Y0 + Height < WholeHeight && Y0 + Height - 1 - cell.Y < y;
        }

        // ---- For the map ------------------------------------------------------------------------------------

        /// <summary>The whole ground is painted once, and what is not loaded has stripes: a fight drives, and a window of the picture goes with it.</summary>
        Rect ITacSimMapGround.Shown => Whole;
        int ITacSimMapGround.CellsWide => WholeWidth;
        int ITacSimMapGround.CellsHigh => WholeHeight;
        int ITacSimMapGround.Fine => 1;
        /// <summary>A press on ground that is not loaded means that ground, and not the edge of the window.</summary>
        (int X, int Y) ITacSimMapGround.CellAt(Vector2 meters) => (Mathf.Clamp(Mathf.FloorToInt(meters.x / MetersOfCell), 0, WholeWidth - 1), Mathf.Clamp(Mathf.FloorToInt(meters.y / MetersOfCell), 0, WholeHeight - 1));
        bool ITacSimMapGround.SameGroundAs(ITacSimMapGround other) => HasGroundOf(other as TacSimFightMapData);

        private const int StripeEvery = 8, StripeWide = 2;
        /// <summary>How much lighter or darker a slope is, and the slope at which that ends, as meters of height to a meter of way.</summary>
        private const float ShadeMost = 0.35f, SteepestShade = 0.5f;

        Color ITacSimMapGround.ColorOf(int x, int y, int pointX, int pointY)
        {
            var ground = GroundAt(x, y);
            if (ground == TacSimFightGround.Untold) return (x + y) % StripeEvery < StripeWide ? TacSim.UI.TacSimPalette.GroundUntoldDot : TacSim.UI.TacSimPalette.GroundUntold;
            var tone = ToneOf(ground);
            // One light from the north-west: what falls toward it is lit, and what falls away is in the shade.
            float slope = (HeightNear(x + 1, y - 1, x, y) - HeightNear(x - 1, y + 1, x, y)) / (2f * 1.4142f * MetersOfCell);
            float shade = Mathf.Clamp(slope / SteepestShade, -1f, 1f) * ShadeMost;
            return shade >= 0f ? Color.Lerp(tone, Color.Lerp(tone, Color.white, 0.45f), shade) : Color.Lerp(tone, Color.black, -shade);
        }

        /// <summary>The height of a cell beside another one, and that of the other one where the ground ends.</summary>
        private float HeightNear(int x, int y, int ofX, int ofY) => IndexOf(x, y) is { } at ? _height[at] : HeightAt(ofX, ofY);

        internal static Color ToneOf(TacSimFightGround ground) => ground switch
        {
            TacSimFightGround.Open => TacSim.UI.TacSimPalette.FightOpen,
            TacSimFightGround.Road => TacSim.UI.TacSimPalette.FightRoad,
            TacSimFightGround.Woods => TacSim.UI.TacSimPalette.FightWoods,
            TacSimFightGround.WoodsDeep => TacSim.UI.TacSimPalette.FightWoodsDeep,
            TacSimFightGround.Water => TacSim.UI.TacSimPalette.FightWater,
            TacSimFightGround.WaterDeep => TacSim.UI.TacSimPalette.FightWaterDeep,
            TacSimFightGround.Rough => TacSim.UI.TacSimPalette.FightRough,
            TacSimFightGround.Wall => TacSim.UI.TacSimPalette.FightWall,
            _ => TacSim.UI.TacSimPalette.GroundUntold,
        };

        /// <summary>Whether both have the same ground, so that it need not be painted again.</summary>
        internal bool HasGroundOf(TacSimFightMapData other) => other != null && (Width, Height, X0, Y0) == (other.Width, other.Height, other.X0, other.Y0) && _ground.SequenceEqual(other._ground) && _height.SequenceEqual(other._height);
    }
}
