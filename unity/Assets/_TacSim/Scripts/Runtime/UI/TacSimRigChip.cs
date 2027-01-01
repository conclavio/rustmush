using System;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A machine of the player in a few words: its name, a sign when it needs the player, what it does, and its charge with a bar. A press looks at it.</summary>
    internal sealed class TacSimRigChip
    {
        internal const float Width = 187f, Whole = 380f, Height = 68f;
        internal const string FillName = "ChipCharge";
        private const float Side = 9f, NameTop = 7f, NameLine = 18f, WordsTop = 25f, WordsLine = 16f, FootTop = 45f, FootLine = 16f, BarHeight = 4f, Gap = 6f;

        private readonly TacSimChrome _chrome;
        private readonly Button _button;
        private readonly Text _name, _words, _charge;
        private readonly RectTransform _sign, _low;
        private readonly Image _track, _fill;
        private readonly TacSimChartLines _gaps;
        private bool _isOver, _isOff;

        internal TacSimRigChip(Transform parent, string name, Font font, Action press)
        {
            Root = TacSimLogPanel.Framed(parent, name, 5f, TacSimPalette.PanelFill, TacSimPalette.ControlBorder);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _chrome = Root.GetComponent<TacSimChrome>();
            _button = Root.gameObject.AddComponent<Button>();
            _button.targetGraphic = Root.GetComponent<Image>();
            _button.colors = new ColorBlock
            {
                normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f,
            };
            _button.onClick.AddListener(() => press?.Invoke());
            Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
            {
                _isOver = over || held;
                Paint();
            };
            _name = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _words = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
            _charge = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            _sign = TacSimKitAlert.Put(Root, font);
            _low = TacSimKitAlert.Put(Root, font);
            _track = Bar("ChipTrack", TacSimPalette.Track);
            _fill = Bar(FillName, TacSimPalette.TextSecondary);
            _gaps = TacSimChartLines.Make(Root, "ChipNoCharge");
        }

        private Image Bar(string name, Color color)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        internal RectTransform Root { get; }
        internal string Says { get; private set; } = string.Empty;
        internal bool IsPicked { get; private set; }

        /// <param name="charge">In percent, or null while nobody has said it: then the track has gaps and nothing in it.</param>
        /// <param name="isOff">It cannot be looked at. What it does says why already.</param>
        internal void Show(string name, TacSimGroundWords.Said does, int? charge, bool isPicked, bool isOff, float width)
        {
            var said = TacSimGroundWords.Charge(charge);
            IsPicked = isPicked;
            Says = $"{name}{(does.HasSign ? " !" : string.Empty)} | {does.Words} | {(said.HasSign ? "! " : string.Empty)}{said.Words}{(isPicked ? " (picked)" : string.Empty)}";
            _isOff = isOff;
            _button.interactable = !isPicked && !isOff;
            Paint();
            _name.text = name;
            _name.color = isOff ? TacSimPalette.TextOff : TacSimPalette.Text;
            float wide = Mathf.Ceil(_name.preferredWidth);
            TacSimKitWords.Stand(_name.rectTransform, Side, NameTop, wide, NameLine);
            TacSimKitWords.Switch(_sign, does.HasSign);
            TacSimKitWords.Stand(_sign, Side + wide + Gap, NameTop + 1f, TacSimKitAlert.Size, TacSimKitAlert.Size);
            _words.color = isOff ? TacSimPalette.TextOff : TacSimPalette.TextSecondary;
            _words.text = TacSimKitWords.Cut(does.Words, width - 2f * Side, words =>
            {
                _words.text = words;
                return Mathf.Ceil(_words.preferredWidth);
            });
            TacSimKitWords.Stand(_words.rectTransform, Side, WordsTop, width - 2f * Side, WordsLine);

            float x = Side;
            TacSimKitWords.Switch(_low, said.HasSign);
            if (said.HasSign)
            {
                TacSimKitWords.Stand(_low, x, FootTop, TacSimKitAlert.Size, TacSimKitAlert.Size);
                x += TacSimKitAlert.Size + Gap;
            }
            _charge.text = said.Words;
            _charge.color = said.HasSign ? TacSimPalette.Red : TacSimPalette.TextMuted;
            float figure = Mathf.Ceil(_charge.preferredWidth);
            TacSimKitWords.Stand(_charge.rectTransform, x, FootTop, figure, FootLine);
            x += figure + Gap;
            float room = Mathf.Max(0f, width - Side - x), full = Mathf.Round(room * Mathf.Clamp01((charge ?? 0) / 100f)), y = FootTop + (FootLine - BarHeight) / 2f;
            TacSimKitWords.Switch(_track, charge != null);
            TacSimKitWords.Switch(_fill, full > 0f);
            TacSimKitWords.Stand(_track.rectTransform, x, y, room, BarHeight);
            TacSimKitWords.Stand(_fill.rectTransform, x, y, full, BarHeight);
            TacSimKitWords.Switch(_gaps, charge == null);
            var gaps = (RectTransform)_gaps.transform;
            TacSimKitWords.Stand(gaps, x, y, room, BarHeight);
            if (charge == null) _gaps.Show(new[] { new TacSimChartLines.Line(new[] { new Vector2(0f, BarHeight / 2f), new Vector2(room, BarHeight / 2f) }, TacSimPalette.ControlBorder, 1.5f, 4f, 4f) });
            Root.sizeDelta = new Vector2(width, Height);
        }

        private void Paint()
        {
            bool isLit = _isOver && !IsPicked && !_isOff;
            _chrome.Wear(new TacSimSkin(IsPicked ? TacSimPalette.SelectedFill : isLit ? TacSimPalette.Raised(0.10f) : TacSimPalette.PanelFill,
                IsPicked ? TacSimPalette.Cyan : _isOff ? TacSimPalette.Raised(0.16f) : isLit ? TacSimPalette.Raised(0.60f) : TacSimPalette.ControlBorder));
        }

        internal void Press() => _button.onClick.Invoke();
        internal bool CanPress => _button.interactable;
    }
}
