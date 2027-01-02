using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A row of colors to pick one from, with words before them for a choice that is no color of its own, such as `As the roots`. The picked one has a ring
    /// around it and a tick in it, so that it is known without its color. What it is called stands beside the label of the row, for the owner to write.
    /// </summary>
    internal sealed class TacSimKitSwatches
    {
        internal const float Size = 26f, Gap = 6f;
        /// <summary>The choice that is words.</summary>
        internal const int First = -1;
        internal const string FirstName = "First", RingName = "PickedRing";
        private const float LessGap = 4f, Ring = 3f, RingLine = 2f, Radius = 3f, Mark = 18f, FirstPad = 12f, AfterFirst = 8f;

        private sealed class Swatch
        {
            public Button Button;
            public TacSimChrome Fill;
            public Image Tick;
        }

        private readonly string _name;
        private readonly Action<int> _pick;
        private readonly List<Swatch> _swatches = new List<Swatch>();
        private readonly RectTransform _ring;
        private readonly TacSimLogButton _first;

        /// <param name="pick">The place of the color that was pressed, or <see cref="First"/>. It is called also for the one that is picked.</param>
        /// <param name="first">The words before the colors, or null.</param>
        internal TacSimKitSwatches(Transform into, string name, Font font, Action<int> pick, string first = null)
        {
            (_name, _pick) = (name, pick);
            Root = TacSimBarParts.Box(into, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _ring = TacSimLogPanel.Framed(Root, RingName, Radius + Ring, TacSimBarParts.Clear, TacSimPalette.Text);
            _ring.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimBarParts.Clear, TacSimPalette.Text, RingLine));
            _ring.GetComponent<Image>().raycastTarget = false;
            if (first == null) return;
            _first = new TacSimLogButton(Root, $"{name}_{FirstName}", font, first, 12, FontStyle.Bold, TacSimLogButton.Look.Pill);
            _first.Button.onClick.AddListener(() => _pick(First));
        }

        internal RectTransform Root { get; }
        /// <summary>The one that is picked, or null for a color that is not among them.</summary>
        internal int? Picked { get; private set; }

        /// <summary>The button of a color, or of <see cref="First"/>.</summary>
        internal Button ButtonOf(int at) => at == First ? _first.Button : _swatches[at].Button;

        /// <param name="picked">The place of the picked color, <see cref="First"/>, or null for none of these.</param>
        /// <param name="width">What it has. The colors are narrower where they would not fit.</param>
        /// <returns>Its height.</returns>
        internal float Show(IReadOnlyList<Color> colors, int? picked, float width)
        {
            Picked = picked;
            while (_swatches.Count < colors.Count)
            {
                int at = _swatches.Count;
                var button = TacSimBarParts.Flat(Root, $"{_name}_{at}", () => _pick(at));
                var fill = TacSimLogPanel.Framed(button.transform, "Color", Radius, Color.white, TacSimBarParts.Clear);
                fill.GetComponent<Image>().raycastTarget = false;
                _swatches.Add(new Swatch { Button = button, Fill = fill.GetComponent<TacSimChrome>(), Tick = TacSimPanelShapes.Put(button.transform, TacSimPanelShape.Check, Mark, Color.white) });
            }
            float x = 0f;
            if (_first != null)
            {
                float words = _first.WordWidth + 2f * FirstPad;
                _first.IsOn = picked == First;
                TacSimPanelColumn.Stand(_first.Root, 0f, 0f, words, Size);
                x = words + AfterFirst;
            }
            int count = colors.Count;
            float room = width - x, gap = count * (Size + Gap) - Gap <= room ? Gap : LessGap;
            float wide = count == 0 ? 0f : Mathf.Min(Size, Mathf.Floor((room - (count - 1) * gap) / count));
            TacSimKitWords.Switch(_ring, picked is { } shown && shown >= 0 && shown < count);
            for (int i = 0; i < _swatches.Count; i++)
            {
                var swatch = _swatches[i];
                TacSimKitWords.Switch(swatch.Button, i < count);
                if (i >= count) continue;
                TacSimPanelColumn.Stand((RectTransform)swatch.Button.transform, x, 0f, wide, Size);
                TacSimPanelColumn.Stand((RectTransform)swatch.Fill.transform, 0f, 0f, wide, Size);
                // A dark one would be lost on the dark of the window.
                swatch.Fill.Wear(new TacSimSkin(colors[i], Brightness(colors[i]) < 0.15f ? TacSimPalette.Raised(0.30f) : TacSimBarParts.Clear));
                TacSimKitWords.Switch(swatch.Tick, i == picked);
                swatch.Tick.color = IsLight(colors[i]) ? TacSimPalette.OnLight : TacSimPalette.Text;
                TacSimPanelColumn.Stand(swatch.Tick.rectTransform, (wide - Mark) / 2f, (Size - Mark) / 2f, Mark, Mark);
                if (i == picked) TacSimPanelColumn.Stand(_ring, x - Ring, -Ring, wide + 2f * Ring, Size + 2f * Ring);
                x += wide + gap;
            }
            Root.sizeDelta = new Vector2(width, Size);
            return Size;
        }

        /// <summary>A dark tick is seen better on it than a light one.</summary>
        internal static bool IsLight(Color color) => Brightness(color) > 0.5f;

        private static float Brightness(Color color) => 0.299f * color.r + 0.587f * color.g + 0.114f * color.b;
    }
}
