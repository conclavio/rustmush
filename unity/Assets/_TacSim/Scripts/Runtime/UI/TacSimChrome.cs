using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Draws an Image as a flat box with round corners and a line around it. One Image has one color, so the line is drawn here
    /// as more quads of the same mesh, from the same texture: no child that a layout or a test would count, and no draw call more.
    /// The colors come from <see cref="TacSimSkin"/> each time the box is drawn, so a caller may go on to set the color of the
    /// Image.
    /// </summary>
    public sealed class TacSimChrome : BaseMeshEffect
    {
        public enum Kind { Panel, Button, Field, Tile, Bar }

        /// <summary>A bar, a track or a mark is thinner than this, and has no line.</summary>
        private const float ThinnestBox = 14f;
        private const float ScreenWidth = TacSimScreenFit.BoardWidth - 100f;
        private const float ScreenHeight = TacSimScreenFit.BoardHeight - 50f;
        /// <summary>
        /// In pixels. A line of one pixel whose edges lie just on the middle of two pixels is drawn twice or not at all, as the
        /// rounding falls. Boxes stand on whole and half pixels often, and on this very seldom.
        /// </summary>
        private const float OffTheMiddle = 0.037f;

        private Kind _kind;
        private Color _made;
        private float _radius;
        private bool _over;
        private bool _held;
        private bool _off;
        private TacSimSkin? _worn;
        private bool _dashed;
        private float _barLeft;
        private Color _bar;
        private bool _focus;

        /// <summary>How high the bar is at the foot of a button that waits for its second press.</summary>
        internal float BarHeight { get; set; } = 4f;
        /// <summary>The ring of the keyboard: how far it stands from the box, and how wide it is.</summary>
        internal const float FocusGap = 2f, FocusWidth = 2f;
        /// <summary>In pixels at 100%.</summary>
        private const float Dash = 3f, DashGap = 2f;

        /// <summary>A button that is off because it is the one in force. It says so, and not that it cannot be had.</summary>
        internal bool StaysWhenOff { get; private set; }

        /// <param name="made">The color from the caller. A later one is compared with it, to see what is on and what is off.</param>
        /// <param name="radius">In units of the board.</param>
        internal static TacSimChrome Put(Image image, Kind kind, Color made, float radius)
        {
            var chrome = image.GetComponent<TacSimChrome>();
            if (chrome == null) chrome = image.gameObject.AddComponent<TacSimChrome>();
            chrome._kind = kind;
            chrome._made = made;
            chrome._radius = radius;
            chrome.Redraw();
            return chrome;
        }

        internal void Redraw()
        {
            if (graphic != null) graphic.SetVerticesDirty();
        }

        /// <summary>
        /// Gives the box this skin, whatever the color of its Image is, or with null the one that goes by the color again. The parts
        /// of the kit know their state and need no guess.
        /// </summary>
        /// <param name="dashed">Draws the line with gaps.</param>
        /// <param name="barLeft">How much of the bar at the foot is left, from 1 down to 0, for no bar.</param>
        /// <param name="focus">Draws the ring of the keyboard outside the box.</param>
        internal void Wear(TacSimSkin? skin, bool dashed = false, float barLeft = 0f, Color bar = default, bool focus = false)
        {
            if (Nullable.Equals(_worn, skin) && _dashed == dashed && _barLeft == barLeft && _bar.Equals(bar) && _focus == focus) return;
            _worn = skin;
            _dashed = dashed;
            _barLeft = Mathf.Clamp01(barLeft);
            _bar = bar;
            _focus = focus;
            Redraw();
        }

        /// <summary>Whether the window gave its button a red, which is for an act that ends something.</summary>
        internal bool IsRed
        {
            get
            {
                var line = TacSimSkin.ForButton(graphic.color, _made).Ring;
                bool Is(Color red) => line.r == red.r && line.g == red.g && line.b == red.b;
                return Is(TacSimSkin.Bad.Ring) || Is(TacSimSkin.StrongBad.Ring);
            }
        }

        internal void Touch(bool over, bool held, bool off)
        {
            if (_over == over && _held == held && _off == off) return;
            _over = over;
            _held = held;
            _off = off;
            Redraw();
        }

        internal void StayWhenOff(bool stay)
        {
            if (StaysWhenOff == stay) return;
            StaysWhenOff = stay;
            Redraw();
        }

        /// <summary>What is drawn for this color on a box of this size.</summary>
        internal TacSimSkin SkinFor(Color now, float width, float height)
        {
            if (_worn is { } worn) return worn;
            var plain = new TacSimSkin(now, Color.clear);
            bool off = _off && !StaysWhenOff;
            switch (_kind)
            {
                case Kind.Bar:
                    return plain;
                case Kind.Tile:
                    return off
                        ? new TacSimSkin(TacSimPalette.Mix(now, 0.55f, TacSimSkin.OffButton.Fill), TacSimSkin.OffButton.Ring)
                        : Touched(new TacSimSkin(now, TacSimPalette.ControlBorder));
                case Kind.Button:
                    return off ? TacSimSkin.ForOffButton(now, _made) : Touched(TacSimSkin.ForButton(now, _made));
                case Kind.Field:
                    return TacSimSkin.ForField(now);
                default:
                    if (Mathf.Min(width, height) < ThinnestBox) return plain;
                    var skin = TacSimSkin.ForPanel(now, _made) ?? plain;
                    if (!FillsTheScreen(width, height)) return skin;
                    bool dims = now.a >= 0.5f && now.a < 0.9f && now.maxColorComponent < 0.12f;
                    return new TacSimSkin(dims ? TacSimPalette.WorldDim : skin.Fill, Color.clear);
            }
        }

        private TacSimSkin Touched(TacSimSkin skin) => _over ? skin.Touched(_held) : skin;

        private static bool FillsTheScreen(float width, float height) => width >= ScreenWidth && height >= ScreenHeight;

        public override void ModifyMesh(VertexHelper vh)
        {
            // Another picture may have been put on the Image since.
            if (!isActiveAndEnabled || !(graphic is Image image) || !TacSimChromeTexture.Has(image.sprite)) return;
            var rect = image.rectTransform.rect;
            vh.Clear();
            if (image.color.a <= 0.01f || rect.width <= 0f || rect.height <= 0f) return;

            var skin = SkinFor(image.color, rect.width, rect.height);
            float scale = PixelsPerUnit();
            float pixel = 1f / scale;
            // A tint or a bar that was made as a panel gets the small corner of a bar.
            float radius = skin.Ring.a > 0f || _worn != null ? _radius : Mathf.Min(_radius, TacSimUiTheme.BarRadius);
            // A box over the whole screen has no corners to see. One that wears a skin is a window, however large.
            int corner = _kind == Kind.Panel && _worn == null && FillsTheScreen(rect.width, rect.height) ? 0
                : Mathf.Clamp(Mathf.RoundToInt(radius * scale), 1, TacSimChromeTexture.LargestRadius);
            corner = Mathf.Min(corner, Mathf.FloorToInt(Mathf.Min(rect.width, rect.height) * 0.5f * scale));

            float shift = OffTheMiddle * pixel;
            var box = new Rect(rect.x + shift, rect.y + shift, rect.width, rect.height);
            if (skin.Fill.a > 0f) Fill(vh, box, skin.Fill, corner, pixel);
            if (skin.Ring.a > 0f) Line(vh, box, skin.Ring, corner, LineWidth(scale, skin.Line), pixel, _dashed ? scale : 0f);
            if (_barLeft > 0f) Bar(vh, box, _bar, corner, pixel, Mathf.Round(BarHeight * scale) * pixel, _barLeft);
            if (_focus) Focus(vh, box, corner, scale, pixel);
        }

        /// <summary>
        /// The ring of the keyboard. The texture has no corner for so wide a line on a large screen, so it is drawn there as more
        /// rings, each one pixel inside the one before. They overlap, or their soft edges would leave a seam in the corners.
        /// </summary>
        private static void Focus(VertexHelper vh, Rect box, int corner, float scale, float pixel)
        {
            int width = Mathf.Max(1, Mathf.RoundToInt(FocusWidth * scale));
            int beyond = Mathf.RoundToInt(FocusGap * scale) + width;
            int radius = Mathf.Min(corner + beyond, TacSimChromeTexture.LargestRadius);
            int line = Mathf.Min(width, TacSimChromeTexture.WidestLine);
            for (int inside = 0; inside <= width - line; inside++)
            {
                float by = (beyond - inside) * pixel;
                Ring(vh, new Rect(box.x - by, box.y - by, box.width + 2f * by, box.height + 2f * by), TacSimPalette.Cyan, Mathf.Max(radius - inside, 1), line, pixel, 0f);
            }
        }

        /// <summary>A line inside the edge of the box. One that is wider than the texture has a corner for is drawn as more of them, each a pixel further in.</summary>
        private static void Line(VertexHelper vh, Rect box, Color32 color, int corner, int width, float pixel, float dashes)
        {
            int one = Mathf.Min(width, TacSimChromeTexture.WidestLine);
            for (int inside = 0; inside <= width - one; inside++)
            {
                float by = inside * pixel;
                Ring(vh, new Rect(box.x + by, box.y + by, box.width - 2f * by, box.height - 2f * by), color, corner == 0 ? 0 : Mathf.Max(corner - inside, 1), one, pixel, dashes);
            }
        }

        /// <summary>The same for a skin with a line of its own, which is wide on every screen: 2, 3 and 3 pixels at 100%, 125% and 150%.</summary>
        internal static int LineWidth(float scale, float line) => line <= 1f ? LineWidth(scale) : Mathf.Max(LineWidth(scale), Mathf.FloorToInt(line * scale + 0.5f));

        /// <summary>
        /// Whole pixels, so that the line is as sharp and as bright on every side: one, and two from 175% on.
        /// </summary>
        internal static int LineWidth(float scale) => Mathf.Clamp(Mathf.FloorToInt(scale + 0.25f), 1, TacSimChromeTexture.WidestLine);

        /// <summary>A window that is made smaller to fit the screen has a scale of its own beside the one of the canvas.</summary>
        private float PixelsPerUnit()
        {
            var canvas = graphic.canvas;
            if (canvas == null) return 1f;
            float whole = canvas.transform.lossyScale.x;
            float own = whole > 0f ? transform.lossyScale.x / whole : 1f;
            float scale = canvas.scaleFactor * own;
            return scale > 0.01f ? scale : 1f;
        }

        internal static void Fill(VertexHelper vh, Rect box, Color32 color, int corner, float pixel)
        {
            float c = corner * pixel;
            Solid(vh, box.xMin, box.yMin + c, box.xMax, box.yMax - c, color);
            if (corner == 0) return;
            Solid(vh, box.xMin + c, box.yMin, box.xMax - c, box.yMin + c, color);
            Solid(vh, box.xMin + c, box.yMax - c, box.xMax - c, box.yMax, color);
            Corners(vh, box, color, c, TacSimChromeTexture.Corner(corner, 0));
        }

        /// <param name="dashes">The scale of the screen for a line with gaps, and 0 for a whole one. A corner is one of the dashes.</param>
        internal static void Ring(VertexHelper vh, Rect box, Color32 color, int corner, int width, float pixel, float dashes)
        {
            float c = corner * pixel;
            float w = width * pixel;
            if (dashes > 0f)
            {
                foreach (var (from, to) in Dashes(box.width - 2f * c, pixel, dashes))
                {
                    Solid(vh, box.xMin + c + from, box.yMin, box.xMin + c + to, box.yMin + w, color);
                    Solid(vh, box.xMin + c + from, box.yMax - w, box.xMin + c + to, box.yMax, color);
                }
                foreach (var (from, to) in Dashes(box.height - 2f * c, pixel, dashes))
                {
                    Solid(vh, box.xMin, box.yMin + c + from, box.xMin + w, box.yMin + c + to, color);
                    Solid(vh, box.xMax - w, box.yMin + c + from, box.xMax, box.yMin + c + to, color);
                }
                if (corner > 0) Corners(vh, box, color, c, TacSimChromeTexture.Corner(corner, width));
                return;
            }
            Solid(vh, box.xMin + c, box.yMin, box.xMax - c, box.yMin + w, color);
            Solid(vh, box.xMin + c, box.yMax - w, box.xMax - c, box.yMax, color);
            // Without round corners the two upright lines stop at the level ones, or a see-through line would be drawn twice there.
            float level = Mathf.Max(c, w);
            Solid(vh, box.xMin, box.yMin + level, box.xMin + w, box.yMax - level, color);
            Solid(vh, box.xMax - w, box.yMin + level, box.xMax, box.yMax - level, color);
            if (corner > 0) Corners(vh, box, color, c, TacSimChromeTexture.Corner(corner, width));
        }

        /// <summary>The dashes between two corners, each of whole pixels, with a gap before the first and behind the last.</summary>
        private static IEnumerable<(float from, float to)> Dashes(float length, float pixel, float scale)
        {
            int whole = Mathf.RoundToInt(length / pixel);
            int dash = Mathf.Max(1, Mathf.RoundToInt(Dash * scale));
            int gap = Mathf.Max(1, Mathf.RoundToInt(DashGap * scale));
            int count = Mathf.RoundToInt((whole - gap) / (float)(dash + gap));
            for (int i = 0; i < count; i++)
            {
                int from = gap + Mathf.RoundToInt(i * (whole - gap) / (float)count);
                yield return (from * pixel, Mathf.Min(from + dash, whole) * pixel);
            }
        }

        /// <summary>The bar at the foot. It ends on a whole pixel, and follows the round corners where it reaches them.</summary>
        private static void Bar(VertexHelper vh, Rect box, Color32 color, int corner, float pixel, float height, float left)
        {
            float c = corner * pixel;
            float end = box.xMin + Mathf.Round(box.width * left / pixel) * pixel;
            float foot = Mathf.Min(c, height);
            var part = TacSimChromeTexture.Corner(Mathf.Max(corner, 1), 0);
            if (corner > 0)
            {
                float top = Mathf.Lerp(part.yMin, part.yMax, foot / c);
                float reach = Mathf.Min(end, box.xMin + c);
                Quad(vh, box.xMin, box.yMin, reach, box.yMin + foot, color, part.xMin, part.yMin, Mathf.Lerp(part.xMin, part.xMax, (reach - box.xMin) / c), top);
                float turn = box.xMax - c;
                if (end > turn) Quad(vh, turn, box.yMin, end, box.yMin + foot, color, part.xMax, part.yMin, Mathf.Lerp(part.xMax, part.xMin, (end - turn) / c), top);
            }
            Solid(vh, box.xMin + c, box.yMin, Mathf.Min(end, box.xMax - c), box.yMin + foot, color);
            if (height > foot) Solid(vh, box.xMin, box.yMin + foot, end, box.yMin + height, color);
        }

        /// <param name="part">Where the lower left corner is on the texture. The others are the same, turned over.</param>
        private static void Corners(VertexHelper vh, Rect box, Color32 color, float c, Rect part)
        {
            Quad(vh, box.xMin, box.yMin, box.xMin + c, box.yMin + c, color, part.xMin, part.yMin, part.xMax, part.yMax);
            Quad(vh, box.xMax - c, box.yMin, box.xMax, box.yMin + c, color, part.xMax, part.yMin, part.xMin, part.yMax);
            Quad(vh, box.xMin, box.yMax - c, box.xMin + c, box.yMax, color, part.xMin, part.yMax, part.xMax, part.yMin);
            Quad(vh, box.xMax - c, box.yMax - c, box.xMax, box.yMax, color, part.xMax, part.yMax, part.xMin, part.yMin);
        }

        internal static void Solid(VertexHelper vh, float left, float bottom, float right, float top, Color32 color)
        {
            const float white = TacSimChromeTexture.White;
            Quad(vh, left, bottom, right, top, color, white, white, white, white);
        }

        private static void Quad(VertexHelper vh, float left, float bottom, float right, float top, Color32 color, float u0, float v0, float u1, float v1)
        {
            if (right <= left || top <= bottom) return;
            int at = vh.currentVertCount;
            vh.AddVert(new Vector3(left, bottom, 0f), color, new Vector4(u0, v0, 0f, 0f));
            vh.AddVert(new Vector3(left, top, 0f), color, new Vector4(u0, v1, 0f, 0f));
            vh.AddVert(new Vector3(right, top, 0f), color, new Vector4(u1, v1, 0f, 0f));
            vh.AddVert(new Vector3(right, bottom, 0f), color, new Vector4(u1, v0, 0f, 0f));
            vh.AddTriangle(at, at + 1, at + 2);
            vh.AddTriangle(at + 2, at + 3, at);
        }
    }

    /// <summary>
    /// Shows that the pointer is on a button, or holds it, and that a button is off. A ColorBlock can only multiply all of the
    /// box, and a line that is already bright would lose its color.
    /// </summary>
    public sealed class TacSimButtonTouch : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private readonly List<Text> _words = new List<Text>();
        private Button _button;
        private TacSimChrome _chrome;
        private bool _over;
        private bool _held;
        private bool _off;
        private bool _tints;
        private Color? _said;

        /// <summary>Gives the words of the button this color, which has to be darker than their own, or with null their own again.</summary>
        internal void Say(Color? words)
        {
            _said = words;
            FindWords();
            Follow();
        }

        public void OnPointerEnter(PointerEventData eventData) => Set(true, _held);
        public void OnPointerExit(PointerEventData eventData) => Set(false, _held);
        public void OnPointerDown(PointerEventData eventData) => Set(_over, true);
        public void OnPointerUp(PointerEventData eventData) => Set(_over, false);

        // A window that closes under the pointer sends no exit.
        private void OnDisable() => Set(false, false);

        // Nothing tells of a button that goes off, and its own click can do it while the pointer is still there.
        private void LateUpdate() => Follow();

        private void Set(bool over, bool held)
        {
            _over = over;
            _held = held;
            Follow();
        }

        internal void Follow()
        {
            if (_chrome == null && (_chrome = GetComponent<TacSimChrome>()) == null) return;
            if (_button == null) _button = GetComponent<Button>();
            bool off = _button != null && !_button.IsInteractable();
            _chrome.Touch(_over && !off, _held && !off, off);
            off &= !_chrome.StaysWhenOff;
            bool tints = off || _said != null;
            if (!tints && !_tints) return;
            _tints = tints;
            if (off != _off)
            {
                _off = off;
                FindWords();
            }
            foreach (var one in _words)
                if (one != null) Tint(one.canvasRenderer, _said is { } said ? TintTo(said, one.color) : off ? TintToOff(one.color) : Color.white);
        }

        /// <summary>The words of this button, and not those of a button that lies on it.</summary>
        private void FindWords()
        {
            _words.Clear();
            foreach (var one in GetComponentsInChildren<Text>(true))
            {
                var on = one.transform;
                while (on != transform && on.GetComponent<Button>() == null) on = on.parent;
                if (on == transform) _words.Add(one);
            }
        }

        /// <summary>The renderer multiplies the color of the text, which stays the window's own.</summary>
        private static void Tint(CanvasRenderer renderer, Color tint)
        {
            if (!renderer.GetColor().Equals(tint)) renderer.SetColor(tint);
        }

        /// <summary>Makes a text of this color look as <see cref="TacSimPalette.TextOff"/>. It can only darken.</summary>
        internal static Color TintToOff(Color words) => TintTo(TacSimPalette.TextOff, words);

        private static Color TintTo(Color wanted, Color words)
        {
            float Part(float want, float have) => have <= want ? 1f : want / have;
            return new Color(Part(wanted.r, words.r), Part(wanted.g, words.g), Part(wanted.b, words.b), 1f);
        }
    }
}
