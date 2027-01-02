using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A small whole number as dots: the filled ones are what there is, and the rings what there could be. The figure itself stands beside them, for its owner to write.</summary>
    internal sealed class TacSimKitDots
    {
        internal const float Size = 10f, Pitch = 14f;

        private readonly List<Image> _dots = new List<Image>();

        internal TacSimKitDots(Transform into, string name)
        {
            Root = TacSimBarParts.Box(into, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
        }

        internal RectTransform Root { get; }
        /// <summary>How many are filled and how many stand there.</summary>
        internal (int Filled, int Of) Shown { get; private set; }

        /// <param name="value">Null for one that nobody told: no dot stands there then, since a row of rings would say 0.</param>
        /// <returns>How wide they are.</returns>
        internal float Show(int? value, int most)
        {
            int count = value == null ? 0 : Mathf.Max(0, most), filled = Mathf.Clamp(value ?? 0, 0, count);
            while (_dots.Count < count)
            {
                var dot = TacSimPanelShapes.Put(Root, TacSimPanelShape.Disc, Size, TacSimPalette.Text);
                TacSimPanelColumn.Stand(dot.rectTransform, _dots.Count * Pitch, 0f, Size, Size);
                _dots.Add(dot);
            }
            for (int i = 0; i < _dots.Count; i++)
            {
                TacSimKitWords.Switch(_dots[i], i < count);
                _dots[i].sprite = TacSimPanelShapes.Of(i < filled ? TacSimPanelShape.Disc : TacSimPanelShape.Ring);
                _dots[i].color = i < filled ? TacSimPalette.Text : TacSimPalette.TextOff;
            }
            Shown = (filled, count);
            float wide = count == 0 ? 0f : count * Pitch - (Pitch - Size);
            Root.sizeDelta = new Vector2(wide, Size);
            return wide;
        }
    }
}
