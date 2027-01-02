using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A thing on a map of the ground. The map knows nothing of what it is.</summary>
    internal sealed class TacSimMapThing
    {
        /// <summary>Which one it is from draw to draw, and for the pointer.</summary>
        internal string Key = string.Empty;
        /// <summary>From the south-west corner of the site, east and north.</summary>
        internal Vector2 Meters;
        internal TacSimGroundMark Mark;
        /// <summary>A contact has a mark of its own kind in place of <see cref="Mark"/>.</summary>
        internal TacSimContactSign Contact;
        /// <summary>A named place: its letter on a round plate, and no other mark. <see cref="IsLit"/> while something drives there.</summary>
        internal string Pill;
        internal bool IsLit;
        /// <summary>The name beside it, or nothing.</summary>
        internal string Name = string.Empty;
        /// <summary>The name while it stands at the edge, such as with its distance, or null for the same one.</summary>
        internal string NameAtEdge;
        /// <summary>The lower one gets its place first. One that keeps its name has it always, any other only where there is room.</summary>
        internal int Rank;
        internal bool Keeps;
        /// <summary>The quest goes on there: it is amber, and a diamond stands beside it.</summary>
        internal bool IsOfQuest;
        /// <summary>Its real size, drawn as a square with gaps around its middle and cut where the picture ends, in meters. Null for a thing without one.</summary>
        internal float? Square;
        /// <summary>The player's own machine: an arrow that points this way, in degrees from north, clockwise.</summary>
        internal float? Heading;
        /// <summary>Outside the picture it stands at the edge as an arrow with its name. Otherwise it is not there.</summary>
        internal bool StaysAtEdge = true;
        /// <summary>A light ring around it: the one that is locked.</summary>
        internal bool IsRinged;
    }

    /// <summary>What a fight has on its map beside things: a part of the ground that is shown, a square that is held, lines and rings. All in meters.</summary>
    internal sealed class TacSimMapMore
    {
        /// <summary>The part that is shown, which can go beyond the ground. Null for all of it.</summary>
        internal Rect? View;
        /// <summary>A filled square with edges, or null.</summary>
        internal Rect? Zone;
        internal IReadOnlyList<(Vector2 From, Vector2 To, Color Ink)> Ways = Array.Empty<(Vector2, Vector2, Color)>();
        /// <summary>A thin ring of its true size, with a figure on it.</summary>
        internal (Vector2 At, float Radius, string Says)? Ring;
    }

    /// <summary>A part of the ground with a letter and thin edges. A claimed one has edges in dashes, and a word.</summary>
    internal sealed class TacSimMapBlock
    {
        internal string Letter = string.Empty;
        /// <summary>From the south-west corner of the site, in meters.</summary>
        internal Rect Meters;
        /// <summary>Whose it is, as `yours` or `held by Aster`, or null for one that nobody has claimed.</summary>
        internal string Claim;
        /// <summary>The same in a word, as `held`, for a block that is too small in the picture for the whole of it.</summary>
        internal string ClaimWord;
    }

    /// <summary>
    /// A map of the ground in a card: a head and a foot for its owner, and between them the ground as the server told it, with marks, names, arrows at the edge
    /// for what lies outside, and a bar of a known length. It shows the whole frame that it is given, in its true shape.
    /// </summary>
    internal sealed class TacSimGroundMap
    {
        internal const float HeadHeight = 28f, FootHeight = 26f;
        internal const string Name = "GroundMap", PictureName = "GroundMapPicture", NameplateName = "GroundMapName", LetterName = "GroundMapLetter";
        /// <summary>The air around the picture, and how far from its edge an arrow stands that points out of it.</summary>
        private const float Pad = 8f, EdgeInset = 9f, NameGap = 5f, BarInset = 8f, PressReach = 12f;
        /// <summary>The plate of a letter, how far it stands from the corner of its block, and the least that is seen of a block with one.</summary>
        private const float LetterLine = 15f, LetterInset = 3f, LeastOfBlock = 24f;
        /// <summary>A round plate with the letter of a place.</summary>
        private const float PillSize = 18f;
        private const float ZoneFill = 0.16f;
        /// <summary>The own arrow is larger than that of the chart, so that it is seen over the mark of the pocket where the machine stands.</summary>
        private const float OwnSize = 1.25f;

        private sealed class Plate
        {
            internal RectTransform Root;
            internal Text Name;
        }

        private readonly Font _font;
        private readonly RawImage _ground;
        private readonly RectTransform _namesLayer;
        private readonly TacSimChartLines _squares, _lines;
        /// <summary>Over the round plates of the places: the one that is locked. And then the own machine, which nothing hides.</summary>
        private TacSimChartLines _over;
        private readonly Image _own;
        private readonly Text _measure, _barWords;
        private readonly RectTransform _barPlate;
        private readonly List<Plate> _plates = new List<Plate>(), _letters = new List<Plate>();
        private List<(TacSimMapBlock Block, Rect Box, string Says)> _blocks = new List<(TacSimMapBlock, Rect, string)>();
        private IReadOnlyList<TacSimMapBlock> _given = Array.Empty<TacSimMapBlock>();
        private readonly Dictionary<string, TacSimChartSide> _sides = new Dictionary<string, TacSimChartSide>();
        private Texture2D _texture;
        private ITacSimMapGround _drawn, _data;
        private TacSimMapMore _more = new TacSimMapMore();
        private RawImage _sheet;
        private readonly List<Plate> _pills = new List<Plate>();
        private Plate _ringWords;
        private IReadOnlyList<TacSimMapThing> _things = Array.Empty<TacSimMapThing>();
        private List<TacSimChartMark> _marks = new List<TacSimChartMark>();
        private List<TacSimChartName> _names = new List<TacSimChartName>();
        private float _barMeters;
        private bool _barIsRight;
        private string _pointed;
        private bool _isOver;

        internal TacSimGroundMap(Transform parent, Font font)
        {
            _font = font;
            Root = TacSimLogPanel.Framed(parent, Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Head = TacSimKitChoices.Root(Root, "GroundMapHead");
            Foot = TacSimKitChoices.Root(Root, "GroundMapFoot");
            var rule = TacSimBarParts.Box(Root, "GroundMapRule").gameObject.AddComponent<Image>();
            (rule.color, rule.raycastTarget) = (TacSimPalette.Hairline, false);
            TacSimBarParts.Place(rule.rectTransform, Vector2.up, Vector2.one, new Vector2(0f, -HeadHeight - 1f), new Vector2(0f, -HeadHeight));
            Picture = TacSimKitChoices.Root(Root, PictureName);
            _ground = Picture.gameObject.AddComponent<RawImage>();
            Picture.gameObject.AddComponent<RectMask2D>();
            var mouse = Picture.gameObject.AddComponent<TacSimGroundMouse>();
            mouse.On = this;
            _squares = Layer("GroundMapSquares");
            _lines = Layer("GroundMapMarks");
            _own = TacSimBarParts.Box(Picture, "GroundMapOwn").gameObject.AddComponent<Image>();
            (_own.sprite, _own.raycastTarget) = (TacSimChartArrow.Shape, false);
            _namesLayer = TacSimBarParts.Box(Picture, "GroundMapNames");
            TacSimBarParts.Place(_namesLayer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _barPlate = TacSimLogPanel.Framed(Picture, "GroundMapBar", 2f, TacSimPalette.PanelSolid, TacSimBarParts.Clear);
            _barPlate.GetComponent<Image>().raycastTarget = false;
            _barWords = TacSimBarParts.Word(_barPlate, font, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
            TacSimFonts.Wear(_barWords, TacSimFace.Number);
            _measure = TacSimBarParts.Word(Picture, font, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimBarParts.Clear);
        }

        private TacSimChartLines Layer(string name)
        {
            var layer = TacSimChartLines.Make(Picture, name);
            TacSimBarParts.Place((RectTransform)layer.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            return layer;
        }

        internal RectTransform Root { get; }
        /// <summary>For the owner: a title, a choice of sizes. 28 high over the whole width.</summary>
        internal RectTransform Head { get; }
        internal RectTransform Picture { get; }
        /// <summary>For the owner: a legend, or buttons, as high as it said in <see cref="LayOut"/>.</summary>
        internal RectTransform Foot { get; }
        internal TacSimGroundMapData Data => _data as TacSimGroundMapData;
        internal ITacSimMapGround Ground => _data;
        /// <summary>What the picture shows, in meters.</summary>
        internal Rect View => _more.View ?? _data.Shown;
        internal IReadOnlyList<TacSimChartName> Names => _names;
        internal IReadOnlyList<TacSimChartMark> Marks => _marks;
        /// <summary>How many times the picture of the ground was made new.</summary>
        internal int Painted { get; private set; }

        /// <summary>A press on the ground: the cell of the site under it.</summary>
        internal event Action<int, int> OnCell;
        /// <summary>The pointer is over this cell of the site, or over none.</summary>
        internal event Action<(int X, int Y)?> OnOver;
        /// <summary>The pointer is over the mark or the name of this thing, or over none.</summary>
        internal event Action<string> OnThing;
        /// <summary>A press on the mark or the name of a thing comes here first. True: it was for the thing and not for the ground under it.</summary>
        internal Func<string, bool> PressThing;

        // ---- Drawing -----------------------------------------------------------------------------------------

        /// <summary>Puts the card in its place. The picture is as large as the room between head and foot lets a square be.</summary>
        internal void LayOut(float x, float y, float width, float height, float foot = FootHeight)
        {
            TacSimKitWords.Stand(Root, x, y, width, height);
            TacSimKitWords.Stand(Head, 0f, 0f, width, HeadHeight);
            TacSimKitWords.Stand(Foot, 0f, height - foot, width, foot);
            float high = height - HeadHeight - 1f - foot, side = Mathf.Floor(Mathf.Max(0f, Mathf.Min(high - Pad, width - 2f * Pad)));
            TacSimKitWords.Stand(Picture, Mathf.Floor((width - side) / 2f), HeadHeight + 1f + Mathf.Floor((high - side) / 2f), side, side);
        }

        /// <summary>Draws all of it at once. Call <see cref="LayOut"/> first.</summary>
        /// <param name="data">Null: there is no ground to show yet, and the card stands empty.</param>
        /// <param name="barMeters">The length of the bar.</param>
        /// <param name="blocks">Parts of the ground with letters, or null. Each letter stands in the upper left corner of what is seen of its block, and no name lies on it.</param>
        /// <param name="pointed">The key of the thing that is lit, because the pointer is on it here or somewhere else, or null.</param>
        internal void Show(ITacSimMapGround data, IReadOnlyList<TacSimMapThing> things, float barMeters, string pointed = null, IReadOnlyList<TacSimMapBlock> blocks = null, TacSimMapMore more = null)
        {
            (_data, _things, _barMeters, _pointed, _given, _more) = (data, things, barMeters, pointed, blocks ?? Array.Empty<TacSimMapBlock>(), more ?? new TacSimMapMore());
            TacSimKitWords.Switch(Picture, data != null);
            if (data == null) return;
            if (!data.SameGroundAs(_drawn)) Paint(data);
            PutSheet();
            Draw();
        }

        /// <summary>
        /// A map that shows all of its ground is the picture itself. One that shows a part has the whole ground on a sheet under the marks, which goes along
        /// while the machine drives, and dark where the ground ends. So the ground is painted once, and not with each step.
        /// </summary>
        private void PutSheet()
        {
            bool isPart = _more.View != null;
            if (_sheet == null && !isPart) return;
            if (_sheet == null)
            {
                _sheet = TacSimKitChoices.Root(Picture, "GroundMapSheet").gameObject.AddComponent<RawImage>();
                _sheet.raycastTarget = false;
                _sheet.transform.SetAsFirstSibling();
            }
            TacSimKitWords.Switch(_sheet, isPart);
            (_ground.texture, _ground.color) = isPart ? ((Texture)null, TacSimPalette.GroundShut) : (_texture, Color.white);
            if (!isPart) return;
            _sheet.texture = _texture;
            Vector2 from = PlaceOf(new Vector2(_data.Shown.xMin, _data.Shown.yMax)), to = PlaceOf(new Vector2(_data.Shown.xMax, _data.Shown.yMin));
            TacSimKitWords.Stand(_sheet.rectTransform, from.x, from.y, to.x - from.x, to.y - from.y);
        }

        private void Paint(ITacSimMapGround data)
        {
            int fine = data.Fine, wide = data.CellsWide * fine, high = data.CellsHigh * fine;
            if (_texture == null || _texture.width != wide || _texture.height != high)
            {
                if (_texture != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(_texture);
                    else UnityEngine.Object.DestroyImmediate(_texture);
                }
                // Without smoothing, or rock would bleed into ice.
                _texture = new Texture2D(wide, high, TextureFormat.RGBA32, false) { name = "TacSimGroundMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _ground.texture = _texture;
            }
            var pixels = new Color32[wide * high];
            for (int y = 0; y < high; y++)
                for (int x = 0; x < wide; x++)
                    // Both the rows of the server and a texture begin in the south.
                    pixels[y * wide + x] = data.ColorOf(x / fine, y / fine, x % fine, y % fine);
            _texture.SetPixels32(pixels);
            _texture.Apply(false, false);
            _drawn = data;
            Painted++;
        }

        internal static Color ColorOf(TacSimGroundClass ground) => ground switch
        {
            TacSimGroundClass.Loose => TacSimPalette.GroundLoose,
            TacSimGroundClass.Rock => TacSimPalette.GroundRock,
            TacSimGroundClass.Ice => TacSimPalette.GroundIce,
            TacSimGroundClass.Other or TacSimGroundClass.Crater => TacSimPalette.GroundOther,
            TacSimGroundClass.Shut => TacSimPalette.GroundShut,
            _ => TacSimPalette.GroundUntold,
        };

        private Vector2 Size => Picture.sizeDelta;

        /// <summary>From the upper left corner of the picture, to the right and down.</summary>
        internal Vector2 PlaceOf(Vector2 meters)
        {
            var shown = View;
            return new Vector2((meters.x - shown.xMin) / shown.width * Size.x, (shown.yMax - meters.y) / shown.height * Size.y);
        }

        internal Vector2 MetersAt(Vector2 place)
        {
            var shown = View;
            return new Vector2(shown.xMin + place.x / Size.x * shown.width, shown.yMax - place.y / Size.y * shown.height);
        }

        private void Draw()
        {
            float perMeter = Size.x / View.width;
            var inside = new Rect(Vector2.zero, Size);
            var squares = new List<TacSimChartLines.Line>();
            var lines = new List<TacSimChartLines.Line>();
            var over = new List<TacSimChartLines.Line>();
            _marks = new List<TacSimChartMark>();
            PutBlocks(squares, inside);
            PutMore(squares, perMeter);
            var pills = new List<(Vector2 At, TacSimMapThing Of)>();
            TacSimMapThing own = null;
            // The bar keeps to the lower left, but for the time in which the player's own machine is there.
            _barIsRight = false;
            var machine = _things.FirstOrDefault(thing => thing.Heading != null);
            _barIsRight = machine != null && Grown(BarBox(perMeter), TacSimGroundMarks.Radius + 5f).Contains(PlaceOf(machine.Meters));
            foreach (var thing in _things)
            {
                var at = PlaceOf(thing.Meters);
                bool isPointed = _pointed != null && thing.Key == _pointed, isIn = inside.Contains(at);
                var ink = isPointed ? TacSimPalette.Cyan : thing.Contact != TacSimContactSign.None ? TacSimContactMarks.InkOf(thing.Contact) : TacSimGroundMarks.InkOf(thing.Mark, thing.IsOfQuest);
                float reach = thing.Pill != null ? PillSize / 2f : TacSimGroundMarks.Radius;
                bool atEdge = false;
                if (thing.Square is { } meters)
                {
                    float half = meters * perMeter / 2f;
                    var box = new Rect(at.x - half, at.y - half, 2f * half, 2f * half);
                    squares.Add(new TacSimChartLines.Line(new[] { new Vector2(box.xMin, box.yMin), new Vector2(box.xMax, box.yMin), new Vector2(box.xMax, box.yMax), new Vector2(box.xMin, box.yMax), new Vector2(box.xMin, box.yMin) },
                        thing.IsOfQuest || isPointed ? ink : TacSimPalette.TextSecondary, 1.5f, 5f, 4f));
                    if (!isIn && box.Overlaps(inside))
                    {
                        // Its name stands in the part of it that can be seen.
                        at = new Vector2((Mathf.Max(box.xMin, 0f) + Mathf.Min(box.xMax, Size.x)) / 2f, (Mathf.Max(box.yMin, 0f) + Mathf.Min(box.yMax, Size.y)) / 2f);
                        isIn = true;
                    }
                }
                if (thing.Heading != null && isIn) own = thing;
                else if (isIn && thing.Pill != null) pills.Add((at, thing));
                else if (isIn && thing.Contact != TacSimContactSign.None) TacSimContactMarks.Draw(thing.IsRinged ? over : lines, at, thing.Contact, ink);
                else if (isIn) TacSimGroundMarks.Draw(lines, at, thing.Mark, ink);
                else if (!thing.StaysAtEdge) continue;
                else
                {
                    var middle = Size / 2f;
                    var way = at - middle;
                    float far = Mathf.Min((middle.x - EdgeInset) / Mathf.Max(0.001f, Mathf.Abs(way.x)), (middle.y - EdgeInset) / Mathf.Max(0.001f, Mathf.Abs(way.y)));
                    at = middle + way * far;
                    Arrow(lines, at, way.normalized, ink);
                    (atEdge, reach) = (true, TacSimGroundMarks.Radius);
                }
                if (isPointed) lines.Add(TacSimChartLines.Line.Ring(at, reach + 4f, TacSimPalette.Cyan, 1.5f));
                else if (thing.IsRinged && !atEdge) over.Add(TacSimChartLines.Line.Ring(at, reach + 4f, TacSimPalette.Text, 1.5f));
                _marks.Add(new TacSimChartMark
                {
                    Key = thing.Key, At = at, Reach = thing.Mark.Sign == TacSimGroundSign.None && thing.Heading == null && thing.Contact == TacSimContactSign.None && thing.Pill == null ? 0f : reach + 1f, Gap = reach + NameGap, Name = atEdge ? thing.NameAtEdge ?? thing.Name : thing.Name,
                    Rank = isPointed ? -1 : thing.Rank, Keeps = thing.Keeps || isPointed, HasDiamond = thing.IsOfQuest && !string.IsNullOrEmpty(thing.Name),
                });
            }
            TacSimKitWords.Switch(_own, own != null);
            if (own != null) PutOwn(own);
            _names = TacSimChartNames.Place(_marks, Size, mark => WidthOf(mark.Name), key => _sides.TryGetValue(key ?? string.Empty, out var side) ? side : (TacSimChartSide?)null, others: _blocks.Select(block => block.Box).Append(BarBox(perMeter)));
            _sides.Clear();
            foreach (var name in _names) _sides[name.Mark.Key ?? string.Empty] = name.Side;
            // The figure of the ring goes before a name, a mark or a pill does: the line under the map has it too.
            if (_ringBox is { } figure && (_names.Any(name => name.Box.Overlaps(figure)) || pills.Any(pill => new Rect(pill.At.x - PillSize / 2f, pill.At.y - PillSize / 2f, PillSize, PillSize).Overlaps(figure)) || _marks.Any(mark => Grown(figure, TacSimGroundMarks.Radius).Contains(mark.At)))) TacSimKitWords.Switch(_ringWords.Root, false);
            foreach (var mark in _marks.Where(mark => mark.HasDiamond))
            {
                var place = TacSimChartNames.DiamondOf(mark, _names.Find(name => name.Mark == mark)?.Side).center;
                float half = TacSimChartNames.Diamond * 0.7f;
                lines.Add(new TacSimChartLines.Line(new[] { place + new Vector2(0f, -half), place + new Vector2(half, 0f), place + new Vector2(0f, half), place + new Vector2(-half, 0f), place + new Vector2(0f, -half) }, TacSimPalette.Amber, half));
            }
            _squares.Show(squares);
            _lines.Show(lines);
            if (over.Count > 0 || _over != null) (_over ??= Layer("GroundMapOver")).Show(over);
            WriteNames();
            WriteLetters();
            WritePills(pills);
            // A map without places has nothing that could lie on the arrow but names, and those keep off it.
            if (pills.Count > 0) _own.transform.SetAsLastSibling();
            PutBar(perMeter);
        }

        /// <summary>Where the figure of the ring stands, or null.</summary>
        private Rect? _ringBox;

        /// <summary>What lies under the marks of a fight: the square that is held, the ways, and the ring of the sight with its figure.</summary>
        private void PutMore(List<TacSimChartLines.Line> into, float perMeter)
        {
            if (_more.Zone is { } zone)
            {
                Vector2 from = PlaceOf(new Vector2(zone.xMin, zone.yMax)), to = PlaceOf(new Vector2(zone.xMax, zone.yMin));
                float middle = (from.y + to.y) / 2f;
                var fill = new Color(TacSimPalette.Text.r, TacSimPalette.Text.g, TacSimPalette.Text.b, ZoneFill);
                into.Add(new TacSimChartLines.Line(new[] { new Vector2(from.x, middle), new Vector2(to.x, middle) }, fill, to.y - from.y));
                into.Add(new TacSimChartLines.Line(new[] { from, new Vector2(to.x, from.y), to, new Vector2(from.x, to.y), from }, TacSimPalette.Text, 1.5f));
            }
            foreach (var (from, to, ink) in _more.Ways) into.Add(new TacSimChartLines.Line(new[] { PlaceOf(from), PlaceOf(to) }, ink, 1.5f, 6f, 4f));
            var ring = _more.Ring;
            _ringBox = null;
            if (_ringWords != null) TacSimKitWords.Switch(_ringWords.Root, ring != null);
            if (!(ring is { } sight)) return;
            Vector2 at = PlaceOf(sight.At);
            float radius = sight.Radius * perMeter;
            into.Add(TacSimChartLines.Line.Ring(at, radius, TacSimPalette.TextMuted, 1f));
            _ringWords ??= Put("GroundMapRing", TacSimPalette.TextMuted);
            _ringWords.Name.text = sight.Says;
            float wide = Mathf.Ceil(_ringWords.Name.preferredWidth) + 2f * TacSimChartNames.PlatePad;
            // On the ring where that is in the picture: in the north, and else where it is nearest to it.
            var spot = new Vector2(Mathf.Round(Mathf.Clamp(at.x - wide / 2f, 2f, Size.x - wide - 2f)), Mathf.Round(Mathf.Clamp(at.y - radius - LetterLine / 2f, 2f, Size.y - LetterLine - 2f)));
            bool isSeen = Mathf.Abs(Vector2.Distance(new Vector2(spot.x + wide / 2f, spot.y + LetterLine / 2f), at) - radius) <= LetterLine;
            TacSimKitWords.Switch(_ringWords.Root, isSeen);
            _ringBox = isSeen ? new Rect(spot.x, spot.y, wide, LetterLine) : (Rect?)null;
            TacSimKitWords.Stand(_ringWords.Root, spot.x, spot.y, wide, LetterLine);
            TacSimKitWords.Stand(_ringWords.Name.rectTransform, TacSimChartNames.PlatePad, 0f, wide - 2f * TacSimChartNames.PlatePad, LetterLine);
        }

        private void WritePills(List<(Vector2 At, TacSimMapThing Of)> pills)
        {
            while (_pills.Count < pills.Count)
            {
                var root = TacSimLogPanel.Framed(_namesLayer, "GroundMapPill", PillSize / 2f, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
                root.GetComponent<Image>().raycastTarget = false;
                _pills.Add(new Plate { Root = root, Name = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Text) });
            }
            for (int i = 0; i < _pills.Count; i++)
            {
                TacSimKitWords.Switch(_pills[i].Root, i < pills.Count);
                if (i >= pills.Count) continue;
                var (at, thing) = pills[i];
                TacSimKitWords.Stand(_pills[i].Root, at.x - PillSize / 2f, at.y - PillSize / 2f, PillSize, PillSize);
                _pills[i].Root.GetComponent<TacSimChrome>().Wear(new TacSimSkin(thing.IsLit ? TacSimPalette.Text : TacSimPalette.PanelSolid, thing.IsLit ? TacSimPalette.Text : TacSimPalette.ControlBorder));
                (_pills[i].Name.text, _pills[i].Name.color) = (thing.Pill, thing.IsLit ? TacSimPalette.OnLight : TacSimPalette.Text);
                TacSimKitWords.Stand(_pills[i].Name.rectTransform, 0f, 0f, PillSize, PillSize);
            }
        }

        /// <summary>The edges between the blocks, each drawn once, and where the letters stand. A claimed block has dashes inside its edges.</summary>
        private void PutBlocks(List<TacSimChartLines.Line> into, Rect inside)
        {
            _blocks = new List<(TacSimMapBlock, Rect, string)>();
            var thin = new Color(TacSimPalette.TextMuted.r, TacSimPalette.TextMuted.g, TacSimPalette.TextMuted.b, 0.45f);
            foreach (var block in _given)
            {
                Vector2 from = PlaceOf(new Vector2(block.Meters.xMin, block.Meters.yMax)), to = PlaceOf(new Vector2(block.Meters.xMax, block.Meters.yMin));
                float left = Mathf.Max(from.x, 0f), top = Mathf.Max(from.y, 0f), right = Mathf.Min(to.x, inside.xMax), foot = Mathf.Min(to.y, inside.yMax);
                if (right <= left || foot <= top) continue;
                if (to.x < inside.xMax - 0.5f) into.Add(new TacSimChartLines.Line(new[] { new Vector2(to.x, top), new Vector2(to.x, foot) }, thin, 1f));
                if (to.y < inside.yMax - 0.5f) into.Add(new TacSimChartLines.Line(new[] { new Vector2(left, to.y), new Vector2(right, to.y) }, thin, 1f));
                if (block.Claim != null)
                {
                    const float inset = 2f;
                    var box = Rect.MinMaxRect(from.x + inset, from.y + inset, to.x - inset, to.y - inset);
                    into.Add(new TacSimChartLines.Line(new[] { box.min, new Vector2(box.xMax, box.yMin), box.max, new Vector2(box.xMin, box.yMax), box.min }, TacSimPalette.TextSecondary, 1.5f, 3f, 3f));
                }
                if (right - left < LeastOfBlock || foot - top < LeastOfBlock) continue;
                float room = right - left - 2f * (LetterInset + TacSimChartNames.PlatePad);
                string says = new[] { block.Claim, block.ClaimWord }.Where(claim => claim != null).Select(claim => $"{block.Letter} {claim}").FirstOrDefault(words => WidthOf(words) <= room) ?? block.Letter;
                _blocks.Add((block, new Rect(left + LetterInset, top + LetterInset, WidthOf(says) + 2f * TacSimChartNames.PlatePad, LetterLine), says));
            }
        }

        /// <summary>What the letters read, with the word of a claim where it has room.</summary>
        internal IEnumerable<string> Letters => _blocks.Select(block => block.Says);

        private void WriteLetters()
        {
            while (_letters.Count < _blocks.Count) _letters.Add(Put(LetterName, TacSimPalette.TextMuted));
            for (int i = 0; i < _letters.Count; i++)
            {
                TacSimKitWords.Switch(_letters[i].Root, i < _blocks.Count);
                if (i >= _blocks.Count) continue;
                var (block, box, says) = _blocks[i];
                TacSimKitWords.Stand(_letters[i].Root, box.x, box.y, box.width, box.height);
                _letters[i].Name.text = says;
                _letters[i].Name.color = block.Claim == null ? TacSimPalette.TextMuted : TacSimPalette.TextSecondary;
                TacSimKitWords.Stand(_letters[i].Name.rectTransform, TacSimChartNames.PlatePad, 0f, box.width - 2f * TacSimChartNames.PlatePad, box.height);
            }
        }

        private Plate Put(string name, Color ink)
        {
            var root = TacSimLogPanel.Framed(_namesLayer, name, 2f, TacSimPalette.PanelSolid, TacSimBarParts.Clear);
            root.GetComponent<Image>().raycastTarget = false;
            return new Plate { Root = root, Name = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, ink) };
        }

        private static Rect Grown(Rect box, float by) => new Rect(box.x - by, box.y - by, box.width + 2f * by, box.height + 2f * by);

        /// <summary>The bar with its words, at the lower left or right. No name lies on it.</summary>
        private Rect BarBox(float perMeter)
        {
            _barWords.text = _barMeters >= 1_000f ? $"{_barMeters / 1_000f:0.#} km" : $"{_barMeters:0} m";
            if (_barMeters <= 0f) return default;
            float wide = Mathf.Max(Mathf.Round(_barMeters * perMeter), Mathf.Ceil(_barWords.preferredWidth)) + 8f;
            return new Rect(_barIsRight ? Size.x - wide - BarInset + 4f : BarInset - 4f, Size.y - BarInset - 18f, wide, 22f);
        }

        private static void Arrow(List<TacSimChartLines.Line> into, Vector2 at, Vector2 way, Color ink)
        {
            var across = new Vector2(-way.y, way.x);
            into.Add(new TacSimChartLines.Line(new[] { at - 4f * way + 4.5f * across, at + 4f * way, at - 4f * way - 4.5f * across }, ink, 2f));
        }

        private void PutOwn(TacSimMapThing own)
        {
            var at = PlaceOf(own.Meters);
            var place = _own.rectTransform;
            place.anchorMin = place.anchorMax = Vector2.up;
            place.pivot = new Vector2(0.5f, 0.5f);
            place.sizeDelta = OwnSize * TacSimChartArrow.Size;
            place.anchoredPosition = new Vector2(at.x, -at.y);
            place.localRotation = Quaternion.Euler(0f, 0f, -own.Heading.Value);
        }

        /// <summary>The player's own machine goes on between two frames. Nothing else is drawn anew for it.</summary>
        internal void Turn(Vector2 meters, float heading)
        {
            if (_data == null || !_own.gameObject.activeSelf) return;
            var at = PlaceOf(meters);
            at = new Vector2(Mathf.Clamp(at.x, 0f, Size.x), Mathf.Clamp(at.y, 0f, Size.y));
            _own.rectTransform.anchoredPosition = new Vector2(at.x, -at.y);
            _own.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -heading);
        }

        internal Vector2 OwnPlace => new Vector2(_own.rectTransform.anchoredPosition.x, -_own.rectTransform.anchoredPosition.y);
        internal bool HasOwn => _own.gameObject.activeSelf;

        private float WidthOf(string words)
        {
            if (string.IsNullOrEmpty(words)) return 0f;
            _measure.text = words;
            return Mathf.Ceil(_measure.preferredWidth);
        }

        private void WriteNames()
        {
            while (_plates.Count < _names.Count) _plates.Add(Put(NameplateName, TacSimPalette.Text));
            for (int i = 0; i < _plates.Count; i++)
            {
                TacSimKitWords.Switch(_plates[i].Root, i < _names.Count);
                if (i >= _names.Count) continue;
                var name = _names[i];
                var thing = _things.FirstOrDefault(one => one.Key == name.Mark.Key);
                TacSimKitWords.Stand(_plates[i].Root, name.Box.x, name.Box.y, name.Box.width, name.Box.height);
                _plates[i].Name.text = name.Mark.Name;
                _plates[i].Name.color = _pointed != null && name.Mark.Key == _pointed ? TacSimPalette.Cyan : thing?.IsOfQuest == true ? TacSimPalette.Amber : thing?.Mark.IsWorkedOut == true ? TacSimPalette.TextOff : TacSimPalette.TextSecondary;
                TacSimKitWords.Stand(_plates[i].Name.rectTransform, TacSimChartNames.PlatePad, 0f, name.Box.width - 2f * TacSimChartNames.PlatePad, TacSimChartNames.NameLine);
            }
        }

        private void PutBar(float perMeter)
        {
            float long_ = Mathf.Round(_barMeters * perMeter);
            TacSimKitWords.Switch(_barPlate, long_ > 0f);
            if (long_ <= 0f) return;
            var box = BarBox(perMeter);
            float words = Mathf.Ceil(_barWords.preferredWidth);
            TacSimKitWords.Stand(_barPlate, box.x, box.y, box.width, box.height);
            TacSimKitWords.Stand(_barWords.rectTransform, 4f, 1f, words, 14f);
            var bar = _barPlate.Find("Length") as RectTransform;
            if (bar == null)
            {
                bar = TacSimBarParts.Box(_barPlate, "Length");
                var image = bar.gameObject.AddComponent<Image>();
                (image.color, image.raycastTarget) = (TacSimPalette.Text, false);
            }
            TacSimKitWords.Stand(bar, 4f, 17f, long_, 2f);
            BarLength = long_;
        }

        internal float BarLength { get; private set; }
        /// <summary>The bar with its words, in the picture.</summary>
        internal Rect Bar => BarBox(Size.x / View.width);

        // ---- The mouse ---------------------------------------------------------------------------------------

        /// <summary>A press at this place, from the upper left corner of the picture.</summary>
        internal void Press(Vector2 at)
        {
            if (_data == null) return;
            if (PressThing != null && KeyAt(at) is { } key && PressThing(key)) return;
            if (!(CellUnder(at) is { } cell)) return;
            OnCell?.Invoke(cell.X, cell.Y);
        }

        /// <summary>The pointer is here, or has left.</summary>
        internal void Hover(Vector2? at)
        {
            if (_data == null || at == null && !_isOver) return;
            _isOver = at != null;
            OnOver?.Invoke(at is { } place ? CellUnder(place) : null);
            OnThing?.Invoke(at is { } over ? KeyAt(over) : null);
        }

        /// <summary>The cell there. A picture that shows a part can go beyond the ground, and there is no cell there.</summary>
        private (int X, int Y)? CellUnder(Vector2 at)
        {
            var meters = MetersAt(at);
            return _more.View != null && !_data.Shown.Contains(meters) ? ((int, int)?)null : _data.CellAt(meters);
        }

        private string KeyAt(Vector2 at)
        {
            var name = _names.FirstOrDefault(one => one.Box.Contains(at));
            if (name != null) return name.Mark.Key;
            return _marks.Where(mark => mark.Reach > 0f && Vector2.Distance(mark.At, at) <= PressReach).OrderBy(mark => Vector2.Distance(mark.At, at)).FirstOrDefault()?.Key;
        }

        internal string Words => string.Join("\n", _names.Select(name => name.Mark.Name));
    }

    /// <summary>The mouse on a map of the ground.</summary>
    internal sealed class TacSimGroundMouse : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        internal TacSimGroundMap On;
        private bool _over;
        private Camera _camera;

        private Vector2 PlaceOf(Vector2 mouse, Camera from)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, mouse, from, out var at);
            var rect = ((RectTransform)transform).rect;
            return new Vector2(at.x - rect.xMin, rect.yMax - at.y);
        }

        public void OnPointerClick(PointerEventData mouse)
        {
            if (mouse.button == PointerEventData.InputButton.Left) On?.Press(PlaceOf(mouse.position, mouse.pressEventCamera));
        }

        public void OnPointerEnter(PointerEventData mouse) => (_over, _camera) = (true, mouse.enterEventCamera);

        public void OnPointerExit(PointerEventData mouse) => Leave();
        private void OnDisable() => Leave();

        private void Leave()
        {
            if (!_over) return;
            _over = false;
            On?.Hover(null);
        }

        private void LateUpdate()
        {
            if (_over) On?.Hover(PlaceOf(new Vector2(Input.mousePosition.x, Input.mousePosition.y), _camera));
        }
    }
}
