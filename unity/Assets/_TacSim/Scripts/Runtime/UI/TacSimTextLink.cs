using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>Words with a line under them that stand by themselves and open something, such as `Runs from here` on the Exchange.</summary>
    internal sealed class TacSimTextLink
    {
        internal const float Height = 18f;

        private readonly Text _text;
        private readonly Image _line;

        internal TacSimTextLink(Transform parent, string name, Font font, Action open, string words = "Runs from here")
        {
            Root = TacSimKitChoices.Root(parent, name);
            var fill = Root.gameObject.AddComponent<Image>();
            fill.color = TacSimBarParts.Clear;
            Button = Root.gameObject.AddComponent<Button>();
            Button.targetGraphic = fill;
            Button.onClick.AddListener(() => open());
            _text = TacSimBarParts.Word(Root, font, words, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Cyan);
            TacSimKitWords.OpenLines(_text);
            _line = TacSimBarParts.Box(Root, "Underline").gameObject.AddComponent<Image>();
            _line.color = TacSimPalette.Cyan;
            _line.raycastTarget = false;
            Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) => _text.color = _line.color = over ? TacSimPalette.CyanLight : TacSimPalette.Cyan;
        }

        internal RectTransform Root { get; }
        internal Button Button { get; }
        internal string Words => _text.text;
        /// <summary>Other words, such as those of the way that the player has now. <see cref="Stand"/> fits it to them.</summary>
        internal string Says { set => _text.text = value; }
        internal float Width => Mathf.Ceil(_text.preferredWidth);

        /// <summary>Puts it so far from the upper left corner of what it is in.</summary>
        internal void Stand(float x, float y)
        {
            float wide = Width;
            TacSimKitChoices.Place(Root, x, y, wide, Height);
            TacSimPanelColumn.Stand(_text.rectTransform, 0f, 0f, wide, Height);
            TacSimPanelColumn.Stand(_line.rectTransform, 0f, Height - 2f, wide, 1f);
        }
    }
}
