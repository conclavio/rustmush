using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The diamond of the quest and the ship: small images that are used again at each draw, one behind the other.</summary>
    internal sealed class TacSimChartImages
    {
        private readonly List<Image> _made = new List<Image>();
        private int _used;

        internal TacSimChartImages(RectTransform into) => Into = into;

        internal RectTransform Into { get; }
        /// <summary>Those of the last draw.</summary>
        internal IReadOnlyList<Image> Shown => _made.GetRange(0, _used);

        internal void Begin() => _used = 0;

        internal void End()
        {
            for (int i = _used; i < _made.Count; i++) TacSimKitWords.Switch(_made[i], false);
        }

        /// <param name="at">Its middle, from the upper left corner of what it is in.</param>
        /// <param name="turn">In degrees, against the clock.</param>
        internal void Put(Sprite shape, Vector2 at, Vector2 size, Color ink, float turn = 0f)
        {
            if (_used == _made.Count)
            {
                var made = TacSimBarParts.Box(Into, "Sign").gameObject.AddComponent<Image>();
                made.raycastTarget = false;
                _made.Add(made);
            }
            var image = _made[_used++];
            if (image.sprite != shape) image.sprite = shape;
            if (!image.color.Equals(ink)) image.color = ink;
            TacSimPanelColumn.Stand(image.rectTransform, at.x - size.x / 2f, at.y - size.y / 2f, size.x, size.y);
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, turn);
            TacSimKitWords.Switch(image, true);
        }
    }

    /// <summary>The ship on its way: an arrow with a dark edge, so that it stands off from the line that it is on.</summary>
    internal static class TacSimChartArrow
    {
        /// <summary>With the edge, and with the point of the arrow that lies on the line in its middle.</summary>
        internal static readonly Vector2 Size = new Vector2(14f, 17f);
        private const int Fine = 4, Parts = 4;
        private const float Edge = 1f;

        /// <summary>As the board has it: 10 wide and 13 high, y down, and it points up.</summary>
        private static readonly Vector2[] Corners = { new Vector2(0f, -7f), new Vector2(5f, 6f), new Vector2(0f, 3f), new Vector2(-5f, 6f) };
        private static Sprite _made;

        internal static Sprite Shape
        {
            get
            {
                if (_made != null) return _made;
                int wide = (int)Size.x * Fine, high = (int)Size.y * Fine;
                var texture = new Texture2D(wide, high, TextureFormat.RGBA32, true) { name = "TacSimChartArrow", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[wide * high];
                for (int y = 0; y < high; y++)
                    for (int x = 0; x < wide; x++)
                    {
                        int inside = 0, near = 0;
                        for (int part = 0; part < Parts * Parts; part++)
                        {
                            var at = new Vector2((x + (part % Parts + 0.5f) / Parts) / Fine - Size.x / 2f, Size.y / 2f - (y + (part / Parts + 0.5f) / Parts) / Fine);
                            if (IsInside(at)) inside++;
                            else if (FromEdge(at) <= Edge) near++;
                        }
                        var color = inside + near == 0 ? TacSimPalette.PanelSolid : TacSimPalette.Mix(TacSimPalette.Cyan, inside / (float)(inside + near), TacSimPalette.PanelSolid);
                        color.a = (inside + near) / (float)(Parts * Parts);
                        pixels[y * wide + x] = color;
                    }
                texture.SetPixels32(pixels);
                texture.Apply(true, false);
                return _made = Sprite.Create(texture, new Rect(0f, 0f, wide, high), new Vector2(0.5f, 0.5f), 100f);
            }
        }

        internal static bool IsInside(Vector2 at)
        {
            bool inside = false;
            for (int i = 0, last = Corners.Length - 1; i < Corners.Length; last = i++)
                if (Corners[i].y > at.y != Corners[last].y > at.y && at.x < (Corners[last].x - Corners[i].x) * (at.y - Corners[i].y) / (Corners[last].y - Corners[i].y) + Corners[i].x) inside = !inside;
            return inside;
        }

        private static float FromEdge(Vector2 at)
        {
            float least = float.MaxValue;
            for (int i = 0, last = Corners.Length - 1; i < Corners.Length; last = i++)
            {
                var way = Corners[i] - Corners[last];
                least = Mathf.Min(least, Vector2.Distance(at, Corners[last] + way * Mathf.Clamp01(Vector2.Dot(at - Corners[last], way) / way.sqrMagnitude)));
            }
            return least;
        }
    }

    /// <summary>The mouse on the picture of the sky, and each of its frames.</summary>
    internal sealed class TacSimChartMouse : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IDragHandler, IScrollHandler
    {
        internal Action<PointerEventData> Down, Click, Drag, Wheel;
        internal Action Frame;

        public void OnPointerDown(PointerEventData mouse) => Down?.Invoke(mouse);
        public void OnPointerClick(PointerEventData mouse) => Click?.Invoke(mouse);
        public void OnDrag(PointerEventData mouse) => Drag?.Invoke(mouse);
        public void OnScroll(PointerEventData mouse) => Wheel?.Invoke(mouse);
        private void LateUpdate() => Frame?.Invoke();
    }
}
