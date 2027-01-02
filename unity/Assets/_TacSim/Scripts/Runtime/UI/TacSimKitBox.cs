using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What a box chooser reads. All words are plain text.</summary>
    internal sealed class TacSimKitBoxLook
    {
        /// <summary>What is picked, and quiet words at its right end, such as the kind of a place. Those go when they have no room, and are never cut.</summary>
        public string Words, Aside;
        /// <summary>While nothing is picked.</summary>
        public string Hint;
        /// <summary>Why nothing can be picked now. It stands at the right end, and the box takes no press.</summary>
        public string WhyOff;
        /// <summary>What is picked belongs to the quest.</summary>
        public bool IsOfQuest;
        /// <summary>Its list is open.</summary>
        public bool IsOpen;
    }

    /// <summary>
    /// A box with what is picked, as high as a field. A press opens its list, which is the owner's (<see cref="TacSimKitPicker"/>, or
    /// <see cref="TacSimKitMenu"/>).
    /// </summary>
    internal sealed class TacSimKitBox
    {
        internal const float Height = 36f;
        /// <summary>Between the box and its list.</summary>
        internal const float UnderBox = 4f;
        private const float Pad = 13f, Chevron = 15f, Gap = 8f, Diamond = TacSimKitTable.DiamondSize, DiamondGap = 6f;

        private readonly TacSimChrome _chrome;
        private readonly Text _words, _aside;
        private readonly Image _chevron, _diamond;
        private TacSimKitBoxLook _look = new TacSimKitBoxLook();
        private bool _over, _held;

        /// <param name="opens">Opens the list, or closes it when it is open. It is not called while the box is off.</param>
        /// <param name="onRaised">It stands on a raised card.</param>
        internal TacSimKitBox(Transform parent, string name, Font font, Action opens, bool onRaised = false)
        {
            OnRaised = onRaised;
            Root = TacSimLogPanel.Framed(parent, name, 4f, new Color(0f, 0f, 0f, 0f), TacSimPalette.ControlBorder);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _chrome = Root.GetComponent<TacSimChrome>();
            Button = Root.gameObject.AddComponent<Button>();
            Button.targetGraphic = Root.GetComponent<Image>();
            Button.colors = new ColorBlock { normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f };
            Button.onClick.AddListener(() => opens());
            Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
            {
                (_over, _held) = (over, held);
                Paint();
            };
            _words = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _aside = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            _chevron = TacSimPanelShapes.Put(Root, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.Text);
            _diamond = TacSimBarParts.Box(Root, "Diamond").gameObject.AddComponent<Image>();
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _diamond.color = TacSimPalette.Amber;
            _diamond.raycastTarget = false;
        }

        internal RectTransform Root { get; }
        internal Button Button { get; }
        private bool OnRaised { get; }

        /// <summary>What can be read on it now.</summary>
        internal string Shown => $"{(_diamond.gameObject.activeSelf ? "◆ " : string.Empty)}{_words.text}{(_aside.gameObject.activeSelf ? $" | {_aside.text}" : string.Empty)}";

        /// <summary>Its last layout had room for all of its words and for the quiet ones behind them.</summary>
        internal bool SaysAll { get; private set; }

        /// <summary>Writes it. <see cref="LayOut"/> puts it in its place.</summary>
        internal void Show(TacSimKitBoxLook look)
        {
            _look = look;
            Button.interactable = string.IsNullOrEmpty(look.WhyOff);
            Paint();
        }

        private void Paint()
        {
            bool off = !string.IsNullOrEmpty(_look.WhyOff), over = _over && !off, held = _held && !off, empty = string.IsNullOrEmpty(_look.Words);
            var clear = new Color(0f, 0f, 0f, 0f);
            _chrome.Wear(off
                ? new TacSimSkin(OnRaised ? TacSimPalette.PanelSolid : TacSimPalette.Raised(0.08f), clear)
                : new TacSimSkin(held ? TacSimPalette.Raised(0.22f) : over ? TacSimPalette.Raised(0.10f) : clear, _look.IsOpen ? TacSimPalette.Cyan : over || held ? TacSimPalette.Raised(0.60f) : TacSimPalette.ControlBorder));
            _words.color = off ? TacSimPalette.TextOff : empty ? TacSimPalette.TextMuted : _look.IsOfQuest ? TacSimPalette.Amber : TacSimPalette.Text;
            _aside.color = off ? TacSimPalette.TextOff : TacSimPalette.TextMuted;
            _chevron.color = off ? TacSimPalette.TextOff : TacSimPalette.Text;
            _chevron.sprite = TacSimPanelShapes.Of(_look.IsOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
        }

        internal void LayOut(float x, float y, float width)
        {
            TacSimKitChoices.Place(Root, x, y, width, Height);
            bool empty = string.IsNullOrEmpty(_look.Words), quest = _look.IsOfQuest && !empty;
            TacSimFonts.Wear(_words, empty ? TacSimFace.Body : TacSimFace.Strong);
            float left = Pad + (quest ? Diamond + DiamondGap : 0f), right = width - Pad + 2f - Chevron;
            TacSimPanelColumn.Stand(_chevron.rectTransform, right, (Height - Chevron) / 2f, Chevron, Chevron);
            TacSimKitWords.Switch(_diamond, quest);
            TacSimPanelColumn.Stand(_diamond.rectTransform, Pad, (Height - Diamond) / 2f, Diamond, Diamond);
            float room = right - Gap / 2f - left;
            string says = (empty ? _look.Hint : _look.Words) ?? string.Empty;
            float WidthOf(string words)
            {
                _words.text = words;
                return Mathf.Ceil(_words.preferredWidth);
            }
            float words = WidthOf(says);
            string aside = string.IsNullOrEmpty(_look.WhyOff) ? _look.Aside : _look.WhyOff;
            _aside.text = aside ?? string.Empty;
            float quiet = string.IsNullOrEmpty(aside) ? 0f : Mathf.Ceil(_aside.preferredWidth);
            // The kind of a place is the server's word: it is there whole, or not at all. The list has it.
            bool has = quiet > 0f && words + Gap + quiet <= room;
            TacSimKitWords.Switch(_aside, has);
            if (has) TacSimPanelColumn.Stand(_aside.rectTransform, left + room - quiet, 0f, quiet, Height);
            _words.text = TacSimKitWords.Cut(says, room, WidthOf);
            SaysAll = words <= room && (has || string.IsNullOrEmpty(aside));
            TacSimPanelColumn.Stand(_words.rectTransform, left, 0f, room, Height);
        }
    }
}
