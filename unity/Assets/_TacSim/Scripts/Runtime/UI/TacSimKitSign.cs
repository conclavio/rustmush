using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The sign of a warning: a mark in a small red frame, before the words that it is about. Without it only a color would say so.</summary>
    internal sealed class TacSimKitSign
    {
        internal const float Size = 16f;
        internal const string Name = "WarningSign";

        internal TacSimKitSign(Transform parent, Font font)
        {
            Root = TacSimLogPanel.Framed(parent, Name, 3f, TacSimBarParts.Clear, TacSimPalette.Red);
            Root.GetComponent<Image>().raycastTarget = false;
            var mark = TacSimBarParts.Word(Root, font, "!", 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Red);
            TacSimBarParts.Place(mark.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        internal RectTransform Root { get; }

        /// <summary>Puts it there, or takes it away.</summary>
        internal void Show(bool on, float x = 0f, float y = 0f)
        {
            TacSimKitWords.Switch(Root, on);
            if (on) TacSimPanelColumn.Stand(Root, x, y, Size, Size);
        }
    }
}
