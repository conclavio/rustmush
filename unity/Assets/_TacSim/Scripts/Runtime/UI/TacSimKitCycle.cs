using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A row that steps through the few things of one kind, such as the faces of a body: its label, and between two arrows the name of the one that is
    /// picked and which of how many it is. Behind the last one comes the first. It says which way the player stepped, and its owner keeps the pick.
    /// </summary>
    internal sealed class TacSimKitCycle
    {
        internal const float High = 40f, Arrow = 28f, LabelWide = 120f;
        /// <summary>The names of the two arrows in the scene.</summary>
        internal const string BackName = "Back", OnName = "On";
        private const float Shape = 18f, Between = 5f, BesideArrow = 8f;

        private readonly Text _label, _value, _rest;
        private readonly Image _rule;
        private readonly (Button Button, TacSimChrome Chrome, Image Shape) _back, _on;

        /// <param name="step">-1 for the one before, and 1 for the next.</param>
        internal TacSimKitCycle(Transform into, string name, Font font, Action<int> step)
        {
            Root = TacSimBarParts.Box(into, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Text Word(string part, FontStyle style, TacSimFace face, Color ink)
            {
                var text = TacSimBarParts.Word(Root, font, string.Empty, 13, style, TextAnchor.MiddleLeft, ink);
                text.name = part;
                TacSimFonts.Wear(text, face);
                return text;
            }
            _label = Word("CycleLabel", FontStyle.Normal, TacSimFace.Body, TacSimPalette.TextMuted);
            _value = Word("CycleValue", FontStyle.Bold, TacSimFace.Strong, TacSimPalette.Text);
            _rest = Word("CycleRest", FontStyle.Normal, TacSimFace.Body, TacSimPalette.TextMuted);
            (Button, TacSimChrome, Image) Make(string part, TacSimPanelShape shape, int way)
            {
                var button = TacSimBarParts.Flat(Root, part, () => step(way));
                var frame = TacSimLogPanel.Framed(button.transform, "Frame", 4f, TacSimBarParts.Clear, TacSimPalette.ControlBorder);
                TacSimPanelColumn.Stand(frame, 0f, 0f, Arrow, Arrow);
                frame.GetComponent<Image>().raycastTarget = false;
                var image = TacSimPanelShapes.Put(button.transform, shape, Shape, TacSimPalette.Text);
                TacSimPanelColumn.Stand(image.rectTransform, (Arrow - Shape) / 2f, (Arrow - Shape) / 2f, Shape, Shape);
                return (button, frame.GetComponent<TacSimChrome>(), image);
            }
            _back = Make(BackName, TacSimPanelShape.ChevronLeft, -1);
            _on = Make(OnName, TacSimPanelShape.ChevronRight, 1);
            _rule = TacSimPanelColumn.Hairline(Root);
        }

        internal RectTransform Root { get; }
        internal Button Back => _back.Button;
        internal Button On => _on.Button;
        /// <summary>The row as it reads, without its label.</summary>
        internal string Says => _value.text + _rest.text;
        internal string Words => $"{_label.text}: {Says}";

        /// <param name="at">Which one is picked, from 0.</param>
        /// <param name="count">Of how many. With one alone there is nothing to step to.</param>
        /// <param name="aside">A few words more behind that, or null.</param>
        /// <returns>Its height, with the line under it.</returns>
        internal float Show(string label, string value, int at, int count, float width, string aside = null)
        {
            Root.sizeDelta = new Vector2(width, High);
            _label.text = label;
            TacSimPanelColumn.Stand(_label.rectTransform, 0f, 0f, LabelWide, High);
            float arrows = (High - Arrow) / 2f, from = LabelWide + Arrow + BesideArrow, room = Mathf.Max(0f, width - Arrow - BesideArrow - from);
            TacSimPanelColumn.Stand((RectTransform)Back.transform, LabelWide, arrows, Arrow, Arrow);
            TacSimPanelColumn.Stand((RectTransform)On.transform, width - Arrow, arrows, Arrow, Arrow);
            foreach (var (button, chrome, shape) in new[] { _back, _on })
            {
                button.interactable = count > 1;
                shape.color = count > 1 ? TacSimPalette.Text : TacSimPalette.TextOff;
                chrome.Wear(new TacSimSkin(TacSimBarParts.Clear, count > 1 ? TacSimPalette.ControlBorder : TacSimPalette.Raised(0.16f)));
            }
            // The name stays whole, and what stands behind it gives way.
            _value.text = value;
            string rest = string.Format(CultureInfo.InvariantCulture, "· {0} of {1}{2}", at + 1, count, string.IsNullOrEmpty(aside) ? string.Empty : $" · {aside}");
            float wide = Mathf.Ceil(_value.preferredWidth);
            _rest.text = TacSimKitWords.Cut(rest, Mathf.Max(0f, room - wide - Between), words =>
            {
                _rest.text = words;
                return Mathf.Ceil(_rest.preferredWidth);
            });
            float behind = Mathf.Ceil(_rest.preferredWidth), x = from + Mathf.Max(0f, Mathf.Floor((room - wide - Between - behind) / 2f));
            TacSimPanelColumn.Stand(_value.rectTransform, x, 0f, wide, High);
            TacSimPanelColumn.Stand(_rest.rectTransform, x + wide + Between, 0f, behind, High);
            TacSimPanelColumn.Stand(_rule.rectTransform, 0f, High - 1f, width, 1f);
            return High;
        }
    }
}
