using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// "Mail: 2 unread" in the middle under the target, once for each letter that comes in, and for four seconds (boards Frame-place
    /// and Frame-states-1). The count stays on Social in the panel bar, and the line in the log.
    /// </summary>
    internal sealed class TacSimMailNotice
    {
        /// <summary>`TacSimWindowRoom` knows it by this name.</summary>
        internal const string Name = "MailNotice";
        internal const float Seconds = 4f;
        /// <summary>From what stands over it.</summary>
        internal const float Gap = 10f;
        internal const float Height = 34f;
        private const float Side = 12f, Inside = 10f, DotSize = 7f, CapHeight = 22f;
        /// <summary>It comes up by this much at its start.</summary>
        private const float Rise = 12f, RiseSeconds = 0.25f;
        /// <summary>The picture of the pill has two pixels for each unit.</summary>
        private const int Sharp = 2;

        private static Sprite _pill;

        private readonly RectTransform _root;
        private readonly RectTransform _dot;
        private readonly Text _words;
        private readonly RectTransform _cap;
        private readonly float _capWidth;
        private readonly Func<bool> _keyLive;
        private float _left;

        /// <param name="keyLive">Whether the key O opens the mail here. In a fight it does something else.</param>
        internal TacSimMailNotice(Transform hudRoot, Font font, Func<bool> keyLive)
        {
            _keyLive = keyLive;
            _root = TacSimBarParts.Box(hudRoot, Name);
            var pill = _root.gameObject.AddComponent<Image>();
            pill.sprite = Pill;
            pill.type = Image.Type.Sliced;
            pill.color = Color.white;
            pill.raycastTarget = false;
            _dot = TacSimBarParts.Box(_root, "Dot");
            var dot = _dot.gameObject.AddComponent<Image>();
            dot.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
            dot.color = TacSimPalette.Cyan;
            dot.raycastTarget = false;
            _words = TacSimBarParts.Word(_root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _cap = TacSimBarParts.Cap(_root, font, "O", out _capWidth);
            _root.gameObject.SetActive(false);
        }

        internal RectTransform Root => _root;
        internal bool IsShown => _root.gameObject.activeSelf;
        internal string Words => IsShown ? _words.text : string.Empty;
        internal bool HasCap => _cap.gameObject.activeSelf;

        /// <summary>A letter came in. One that comes while the pill stands there changes its number, and it stays as long again.</summary>
        internal void Show(int unread, float screenWidth, float top)
        {
            if (unread <= 0)
            {
                Forget();
                return;
            }
            bool isNew = _left <= 0f;
            _left = isNew ? Seconds + RiseSeconds : Seconds;
            _words.text = $"Mail: {unread} unread";
            _root.gameObject.SetActive(true);
            Place(screenWidth, top);
        }

        private float _side = TacSimFrameLayout.TrackerWidth;

        /// <summary>In each frame.</summary>
        /// <param name="side">The width of what stands at the right edge.</param>
        internal void Step(float seconds, float screenWidth, float top, float side = TacSimFrameLayout.TrackerWidth)
        {
            _side = side;
            if (!IsShown) return;
            _left -= seconds;
            if (_left <= 0f) Forget();
            else Place(screenWidth, top);
        }

        /// <summary>Its time is over, or another character plays.</summary>
        internal void Forget()
        {
            _left = 0f;
            _root.gameObject.SetActive(false);
        }

        /// <param name="top">How far down what stands over it reaches.</param>
        private void Place(float screenWidth, float top)
        {
            bool live = _keyLive();
            if (_cap.gameObject.activeSelf != live) _cap.gameObject.SetActive(live);
            float x = Side;
            TacSimKitWords.Stand(_dot, x, (Height - DotSize) / 2f, DotSize, DotSize);
            x += DotSize + Inside;
            float words = Mathf.Ceil(_words.preferredWidth);
            TacSimKitWords.Stand(_words.rectTransform, x, 0f, words, Height);
            x += words;
            if (live)
            {
                x += Inside;
                TacSimKitWords.Stand(_cap, x, (Height - CapHeight) / 2f, _capWidth, CapHeight);
                x += _capWidth;
            }
            float width = x + Side;
            float low = Rise * Mathf.Clamp01((_left - Seconds) / RiseSeconds);
            float left = Mathf.Floor(TacSimFrameLayout.MiddleOf(screenWidth >= 1f ? screenWidth : 1600f, _side) - width / 2f);
            TacSimKitWords.Stand(_root, left, top + Gap + low, width, Height);
        }

        /// <summary>The boxes of the client have corners of 12 pixels at most, so the pill has a picture of its own, with its line and its fill.</summary>
        internal static Sprite Pill
        {
            get
            {
                if (_pill != null) return _pill;
                const int size = (int)Height * Sharp;
                const float radius = size / 2f;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "TacSimPill", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                Color fill = TacSimPalette.PanelFill, line = TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.50f);
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = x + 0.5f - radius, dy = y + 0.5f - radius;
                        float inside = radius - Mathf.Sqrt(dx * dx + dy * dy);
                        var color = Color.Lerp(line, fill, Mathf.Clamp01(inside - Sharp + 0.5f));
                        color.a *= Mathf.Clamp01(inside + 0.5f);
                        pixels[y * size + x] = color;
                    }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                float edge = radius - 1f;
                _pill = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f * Sharp, 0, SpriteMeshType.FullRect, new Vector4(edge, edge, edge, edge));
                return _pill;
            }
        }
    }
}
