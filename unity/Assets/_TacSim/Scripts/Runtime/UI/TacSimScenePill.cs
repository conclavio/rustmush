using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The scene that the player is in, as a pill in the middle of the view: its title, whose turn it is, and the key that opens it. A
    /// press opens it too. <see cref="TacSimWindowRoom"/> gives it its row under the target and the way.
    /// </summary>
    internal sealed class TacSimScenePill
    {
        /// <summary>`TacSimWindowRoom` knows it by this name.</summary>
        internal const string Name = "ActiveRpSceneBanner";
        internal const float Height = TacSimMailNotice.Height;
        /// <summary>It fits beside a side panel on the smallest screen.</summary>
        internal const float Widest = 560f;
        private const float Side = 12f, Inside = 10f, DotSize = 7f, CapHeight = 22f, WordGap = 4f;

        private readonly RectTransform _dot, _cap;
        private readonly Text _title, _turn;
        private readonly float _capWidth;
        private (string title, string turn, bool isMine, float scale)? _said;

        internal TacSimScenePill(Transform hud, Font font, Action open)
        {
            Root = TacSimBarParts.Box(hud, Name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            var pill = Root.gameObject.AddComponent<Image>();
            pill.sprite = TacSimMailNotice.Pill;
            pill.type = Image.Type.Sliced;
            pill.color = Color.white;
            var button = Root.gameObject.AddComponent<Button>();
            button.targetGraphic = pill;
            button.onClick.AddListener(() => open());
            _dot = TacSimBarParts.Box(Root, "Dot");
            var dot = _dot.gameObject.AddComponent<Image>();
            dot.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
            dot.color = TacSimPalette.Cyan;
            dot.raycastTarget = false;
            _title = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _turn = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            _cap = TacSimBarParts.Cap(Root, font, "L", out _capWidth);
            Root.gameObject.SetActive(false);
        }

        internal RectTransform Root { get; }
        internal bool IsShown => Root != null && Root.gameObject.activeSelf;
        internal string Words => $"{_title.text} {_turn.text}".TrimEnd();

        internal void SetShown(bool shown)
        {
            if (Root.gameObject.activeSelf != shown) Root.gameObject.SetActive(shown);
        }

        /// <param name="title">The player's own words, which can be long. What does not fit stands in the window of the scene.</param>
        /// <param name="turn">Whose turn it is. It is never cut.</param>
        internal void Say(string title, string turn, bool isMine)
        {
            var now = (title ?? string.Empty, turn ?? string.Empty, isMine, _title.pixelsPerUnit);
            if (_said == now) return;
            _said = now;
            _turn.text = now.Item2.Length > 0 ? $"· {now.Item2}" : string.Empty;
            _turn.color = isMine ? TacSimPalette.Text : TacSimPalette.TextMuted;
            TacSimFonts.Wear(_turn, isMine ? TacSimFace.Strong : TacSimFace.Body);
            float turnWidth = Mathf.Ceil(_turn.preferredWidth), around = 2f * Side + DotSize + 2f * Inside + _capWidth;
            float WidthOf(string words)
            {
                _title.text = words;
                return Mathf.Ceil(_title.preferredWidth);
            }
            string shown = TacSimKitWords.Cut(now.Item1, Mathf.Max(60f, Widest - around - turnWidth - WordGap), WidthOf);
            float titleWidth = WidthOf(shown);
            float x = Side;
            TacSimKitWords.Stand(_dot, x, (Height - DotSize) / 2f, DotSize, DotSize);
            x += DotSize + Inside;
            TacSimKitWords.Stand(_title.rectTransform, x, 0f, titleWidth, Height);
            x += titleWidth + WordGap;
            TacSimKitWords.Stand(_turn.rectTransform, x, 0f, turnWidth, Height);
            x += turnWidth + Inside;
            TacSimKitWords.Stand(_cap, x, (Height - CapHeight) / 2f, _capWidth, CapHeight);
            Root.sizeDelta = new Vector2(x + _capWidth + Side, Height);
        }
    }
}
