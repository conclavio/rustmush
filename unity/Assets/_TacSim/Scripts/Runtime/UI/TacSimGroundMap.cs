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
        /// <summary>The name beside it, or nothing.</summary>
        internal string Name = string.Empty;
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
    }

    /// <summary>
    /// A map of the ground in a card: a head and a foot for its owner, and between them the ground as the server told it, with marks, names, arrows at the edge
    /// for what lies outside, and a bar of a known length. It shows the whole frame that it is given, in its true shape.
    /// </summary>
    internal sealed class TacSimGroundMap
    {
        internal const float HeadHeight = 28f, FootHeight = 26f;
        internal const string Name = "GroundMap", PictureName = "GroundMapPicture", NameplateName = "GroundMapName";
        /// <summary>The air around the picture, and how far from its edge an arrow stands that points out of it.</summary>
        private const float Pad = 8f, EdgeInset = 9f, NameGap = 5f, BarInset = 8f, PressReach = 12f;
        /// <summary>How many points of the picture a cell of the ground has to a side. The middle one is the dot of ground that nobody told.</summary>
        private const int Fine = 3;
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
        private readonly Image _own;
        private readonly Text _measure, _barWords;
        private readonly RectTransform _barPlate;
        private readonly List<Plate> _plates = new List<Plate>();
        private readonly Dictionary<string, TacSimChartSide> _sides = new Dictionary<string, TacSimChartSide>();
        private Texture2D _texture;
        private TacSimGroundMapData _drawn, _data;
        private IReadOnlyList<TacSimMapThing> _things = Array.Empty<TacSimMapThing>();
        private List<TacSimChartMark> _marks = new List<TacSimChartMark>();
        private List<TacSimChartName> _names = new List<TacSimChartName>();
        private float _barMeters;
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
        internal TacSimGroundMapData Data => _data;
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
        /// <param name="pointed">The key of the thing that is lit, because the pointer is on it here or somewhere else, or null.</param>
        internal void Show(TacSimGroundMapData data, IReadOnlyList<TacSimMapThing> things, float barMeters, string pointed = null)
        {
            (_data, _things, _barMeters, _pointed) = (data, things, barMeters, pointed);
            TacSimKitWords.Switch(Picture, data != null);
            if (data == null) return;
            if (!data.HasGroundOf(_drawn)) Paint(data);
            Draw();
        }

        private void Paint(TacSimGroundMapData data)
        {
            int wide = data.Width * Fine, high = data.Height * Fine;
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
                {
                    var ground = data.GroundAt(x / Fine, y / Fine);
                    bool isDot = ground == TacSimGroundClass.Untold && x % Fine == 1 && y % Fine == 1;
                    // Both the rows of the server and a texture begin in the south.
                    pixels[y * wide + x] = isDot ? TacSimPalette.GroundUntoldDot : ColorOf(ground);
                }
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
            var shown = _data.Shown;
            return new Vector2((meters.x - shown.xMin) / shown.width * Size.x, (shown.yMax - meters.y) / shown.height * Size.y);
        }

        internal Vector2 MetersAt(Vector2 place)
        {
            var shown = _data.Shown;
            return new Vector2(shown.xMin + place.x / Size.x * shown.width, shown.yMax - place.y / Size.y * shown.height);
        }

        private void Draw()
        {
            float perMeter = Size.x / _data.Shown.width;
            var inside = new Rect(Vector2.zero, Size);
            var squares = new List<TacSimChartLines.Line>();
            var lines = new List<TacSimChartLines.Line>();
            _marks = new List<TacSimChartMark>();
            TacSimMapThing own = null;
            foreach (var thing in _things)
            {
                var at = PlaceOf(thing.Meters);
                bool isPointed = _pointed != null && thing.Key == _pointed, isIn = inside.Contains(at);
                var ink = isPointed ? TacSimPalette.Cyan : TacSimGroundMarks.InkOf(thing.Mark, thing.IsOfQuest);
                float reach = TacSimGroundMarks.Radius;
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
                else if (isIn) TacSimGroundMarks.Draw(lines, at, thing.Mark, ink);
                else if (!thing.StaysAtEdge) continue;
                else
                {
                    var middle = Size / 2f;
                    var way = at - middle;
                    float far = Mathf.Min((middle.x - EdgeInset) / Mathf.Max(0.001f, Mathf.Abs(way.x)), (middle.y - EdgeInset) / Mathf.Max(0.001f, Mathf.Abs(way.y)));
                    at = middle + way * far;
                    Arrow(lines, at, way.normalized, ink);
                }
                if (isPointed) lines.Add(TacSimChartLines.Line.Ring(at, TacSimGroundMarks.Radius + 4f, TacSimPalette.Cyan, 1.5f));
                _marks.Add(new TacSimChartMark
                {
                    Key = thing.Key, At = at, Reach = thing.Mark.Sign == TacSimGroundSign.None && thing.Heading == null ? 0f : reach + 1f, Gap = reach + NameGap, Name = thing.Name,
                    Rank = isPointed ? -1 : thing.Rank, Keeps = thing.Keeps || isPointed, HasDiamond = thing.IsOfQuest && !string.IsNullOrEmpty(thing.Name),
                });
            }
            TacSimKitWords.Switch(_own, own != null);
            if (own != null) PutOwn(own);
            _names = TacSimChartNames.Place(_marks, Size, mark => WidthOf(mark.Name), key => _sides.TryGetValue(key ?? string.Empty, out var side) ? side : (TacSimChartSide?)null, others: new[] { BarBox(perMeter) });
            _sides.Clear();
            foreach (var name in _names) _sides[name.Mark.Key ?? string.Empty] = name.Side;
            foreach (var mark in _marks.Where(mark => mark.HasDiamond))
            {
                var place = TacSimChartNames.DiamondOf(mark, _names.Find(name => name.Mark == mark)?.Side).center;
                float half = TacSimChartNames.Diamond * 0.7f;
                lines.Add(new TacSimChartLines.Line(new[] { place + new Vector2(0f, -half), place + new Vector2(half, 0f), place + new Vector2(0f, half), place + new Vector2(-half, 0f), place + new Vector2(0f, -half) }, TacSimPalette.Amber, half));
            }
            _squares.Show(squares);
            _lines.Show(lines);
            WriteNames();
            PutBar(perMeter);
        }

        /// <summary>The bar with its words, at the lower left. No name lies on it.</summary>
        private Rect BarBox(float perMeter)
        {
            _barWords.text = _barMeters >= 1_000f ? $"{_barMeters / 1_000f:0.#} km" : $"{_barMeters:0} m";
            return _barMeters <= 0f ? default : new Rect(BarInset - 4f, Size.y - BarInset - 18f, Mathf.Max(Mathf.Round(_barMeters * perMeter), Mathf.Ceil(_barWords.preferredWidth)) + 8f, 22f);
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
            while (_plates.Count < _names.Count)
            {
                var root = TacSimLogPanel.Framed(_namesLayer, NameplateName, 2f, TacSimPalette.PanelSolid, TacSimBarParts.Clear);
                root.GetComponent<Image>().raycastTarget = false;
                _plates.Add(new Plate { Root = root, Name = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text) });
            }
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
        internal Rect Bar => BarBox(Size.x / _data.Shown.width);

        // ---- The mouse ---------------------------------------------------------------------------------------

        /// <summary>A press at this place, from the upper left corner of the picture.</summary>
        internal void Press(Vector2 at)
        {
            if (_data == null) return;
            var (x, y) = _data.SiteCellAt(MetersAt(at));
            OnCell?.Invoke(x, y);
        }

        /// <summary>The pointer is here, or has left.</summary>
        internal void Hover(Vector2? at)
        {
            if (_data == null || at == null && !_isOver) return;
            _isOver = at != null;
            OnOver?.Invoke(at is { } place ? _data.SiteCellAt(MetersAt(place)) : ((int, int)?)null);
            OnThing?.Invoke(at is { } over ? KeyAt(over) : null);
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
