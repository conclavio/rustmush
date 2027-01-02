using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A slot of a detachment on one line: its callsign, and behind it who flies it or what it was ordered. A press picks who is ordered.</summary>
    internal sealed class TacSimSquadChip
    {
        internal const float Height = 28f;
        internal const string Name = "SquadChip_";
        private const float Side = 8f, Gap = 6f;

        private readonly TacSimChrome _chrome;
        private readonly Button _button;
        private readonly Text _call, _words;
        private bool _isOver, _isOff;

        internal TacSimSquadChip(Transform parent, Font font, string key, Action press)
        {
            Root = TacSimLogPanel.Framed(parent, Name + key, 4f, TacSimPalette.PanelFill, TacSimPalette.ControlBorder);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _chrome = Root.GetComponent<TacSimChrome>();
            _button = Root.gameObject.AddComponent<Button>();
            _button.targetGraphic = Root.GetComponent<Image>();
            _button.colors = new ColorBlock { normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f };
            _button.onClick.AddListener(() => press?.Invoke());
            Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
            {
                _isOver = over || held;
                Paint();
            };
            _call = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _words = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
        }

        internal RectTransform Root { get; }
        internal bool IsPicked { get; private set; }
        /// <summary>The words are cut at the end of the chip. Their owner has them whole somewhere else.</summary>
        internal bool IsCut { get; private set; }
        internal string Says { get; private set; } = string.Empty;

        /// <param name="isOff">Nobody here can order anybody: it is a list then, and no row of buttons.</param>
        internal void Show(string callsign, string words, bool isPicked, bool isOff, float width)
        {
            (IsPicked, _isOff) = (isPicked, isOff);
            Says = $"{callsign} {words}{(isPicked ? " (picked)" : string.Empty)}".Trim();
            _button.interactable = !isOff;
            _call.text = callsign;
            float wide = Mathf.Ceil(_call.preferredWidth), from = Side + wide + Gap, room = Mathf.Max(0f, width - from - Side);
            TacSimKitWords.Stand(_call.rectTransform, Side, 0f, wide, Height);
            string shown = TacSimKitWords.Cut(words, room, one =>
            {
                _words.text = one;
                return Mathf.Ceil(_words.preferredWidth);
            });
            _words.text = shown;
            IsCut = shown != (words ?? string.Empty);
            TacSimKitWords.Stand(_words.rectTransform, from, 0f, room, Height);
            Root.sizeDelta = new Vector2(width, Height);
            Paint();
        }

        private void Paint()
        {
            bool isLit = _isOver && !_isOff;
            _chrome.Wear(new TacSimSkin(IsPicked ? TacSimPalette.SelectedFill : isLit ? TacSimPalette.Raised(0.10f) : TacSimPalette.PanelFill,
                IsPicked ? TacSimPalette.Cyan : _isOff ? TacSimPalette.Hairline : isLit ? TacSimPalette.Raised(0.60f) : TacSimPalette.ControlBorder));
        }

        internal void Press() => _button.onClick.Invoke();
    }
}
