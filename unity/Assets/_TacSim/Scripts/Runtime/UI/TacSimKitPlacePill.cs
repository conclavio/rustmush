using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A named place of the ground as one round button with its letter: a press drives there. It is filled while the machine drives there.</summary>
    internal sealed class TacSimKitPlacePill
    {
        internal const float Size = 26f;
        internal const string Name = "PlacePill_";

        private readonly TacSimKitDesk _desk;
        private readonly TacSimChrome _chrome;
        private readonly Button _button;
        private readonly Text _letter;
        private TacSimAct _act;
        private bool _isOver;

        internal TacSimKitPlacePill(Transform parent, Font font, TacSimKitDesk desk, string letter)
        {
            _desk = desk;
            Root = TacSimLogPanel.Framed(parent, Name + letter, Size / 2f, TacSimPalette.Raised(0.16f), TacSimBarParts.Clear);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _chrome = Root.GetComponent<TacSimChrome>();
            _button = Root.gameObject.AddComponent<Button>();
            _button.targetGraphic = Root.GetComponent<Image>();
            _button.colors = new ColorBlock { normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f };
            _button.onClick.AddListener(() => _desk.Press(_act));
            Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
            {
                _isOver = over || held;
                Paint();
            };
            _letter = TacSimBarParts.Word(Root, font, letter, 13, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Text);
            TacSimKitWords.Stand(_letter.rectTransform, 0f, 0f, Size, Size);
            Root.sizeDelta = new Vector2(Size, Size);
        }

        internal RectTransform Root { get; }
        /// <summary>The machine drives there now.</summary>
        internal bool IsLit { get; private set; }
        internal bool CanPress => _desk.CanGo(_act);
        internal string Says => $"{_letter.text}{(IsLit ? " (drives there)" : string.Empty)}{(CanPress ? string.Empty : " (off)")}";

        internal void Show(TacSimAct act, bool isLit)
        {
            (_act, IsLit) = (act, isLit);
            TacSimKitWords.Switch(Root, act != null && act.Offered);
            _button.interactable = CanPress;
            Paint();
        }

        private void Paint()
        {
            bool isOn = CanPress;
            var fill = !isOn ? TacSimPalette.Raised(0.08f) : IsLit ? TacSimPalette.Text : TacSimPalette.Raised(_isOver ? 0.34f : 0.16f);
            _chrome.Wear(new TacSimSkin(fill, TacSimBarParts.Clear));
            _letter.color = !isOn ? TacSimPalette.TextOff : IsLit ? TacSimPalette.OnLight : TacSimPalette.Text;
        }

        internal void Press() => _button.onClick.Invoke();
    }
}
