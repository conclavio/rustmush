using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The number of a step in its ring, on the tracker and on the map of the deck, so that the player finds the one by the other. A
    /// recorded step is a green disk with a check.
    /// </summary>
    internal sealed class TacSimStepBadge
    {
        internal const float Size = 18f;
        private readonly Image _ring, _disc;
        private readonly RectTransform _check;
        private readonly Text _number;

        internal TacSimStepBadge(Transform parent, Font font)
        {
            Root = TacSimBarParts.Box(parent, "StepBadge");
            _ring = TacSimPanelShapes.Put(Root, TacSimPanelShape.ThinRing, Size, TacSimPalette.Amber);
            _disc = TacSimPanelShapes.Put(Root, TacSimPanelShape.Disc, Size, TacSimPalette.Green);
            _check = TacSimPanelShapes.Put(_disc.transform, TacSimPanelShape.Check, Size, TacSimPalette.OnGreen).rectTransform;
            _number = TacSimBarParts.Word(Root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Amber);
            TacSimFonts.Wear(_number, TacSimFace.Readout);
        }

        internal RectTransform Root { get; }
        internal bool IsShown => Root.gameObject.activeSelf;
        /// <summary>The number, or nothing for a recorded step.</summary>
        internal string Says => _number.gameObject.activeSelf ? _number.text : string.Empty;
        internal Color Ink => _ring.color;

        internal void Hide()
        {
            if (Root.gameObject.activeSelf) Root.gameObject.SetActive(false);
        }

        internal void Show(int number, TacSimStepState state, float x, float y, float size = Size)
        {
            if (!Root.gameObject.activeSelf) Root.gameObject.SetActive(true);
            TacSimPanelColumn.Stand(Root, x, y, size, size);
            bool isDone = state == TacSimStepState.Recorded;
            _disc.gameObject.SetActive(isDone);
            _ring.gameObject.SetActive(!isDone);
            _number.gameObject.SetActive(!isDone);
            foreach (var part in new[] { _ring.rectTransform, _disc.rectTransform, _check, _number.rectTransform }) TacSimPanelColumn.Stand(part, 0f, 0f, size, size);
            _number.text = number.ToString(CultureInfo.InvariantCulture);
            _ring.color = _number.color = state switch
            {
                TacSimStepState.Next => TacSimPalette.Amber,
                TacSimStepState.Ready => TacSimPalette.Green,
                TacSimStepState.Blocked => TacSimPalette.Red,
                _ => TacSimPalette.Raised(0.50f),
            };
            if (state == TacSimStepState.Open) _number.color = TacSimPalette.TextSecondary;
        }
    }
}
