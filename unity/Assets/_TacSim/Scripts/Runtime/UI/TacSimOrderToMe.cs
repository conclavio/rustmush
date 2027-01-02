using System;
using System.Collections.Generic;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The order of the leader of a practice detachment to the player: the loudest card of the column. Nothing moves a player, so it has two answers and no
    /// more. After one of them the other stays, smaller, since the player may change it.
    /// </summary>
    internal sealed class TacSimOrderToMe : ITacSimGroundCard
    {
        internal const string Name = "FightOrderToMe", WilcoName = "OrderWilco", NegativeName = "OrderNegative";
        internal const float Head = 30f;
        private const float Side = 14f, WordsLine = 20f, Top = 9f, Under = 9f, Gap = 8f, OverButtons = 6f, AsideLine = 15f;
        private const int Size = 16;

        private readonly TacSimFight _fight;
        private readonly RectTransform _root;
        private readonly TacSimPagePen _pen;
        private readonly Text _from;
        private float _high;
        private readonly TacSimKitButton _wilco, _negative, _wilcoLow, _negativeLow;

        internal TacSimOrderToMe(TacSimFight fight, Font font)
        {
            _fight = fight;
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Order), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Cyan);
            _pen = new TacSimPagePen(_root, font);
            _from = TacSimBarParts.Word(_root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Cyan);
            TacSimFonts.Wear(_from, TacSimFace.Label);
            TacSimKitButton Button(string name, float high) => new TacSimKitButton(_root, name, font, fight.Acts, high, ownLine: false, listens: false);
            (_wilco, _negative) = (Button(WilcoName, TacSimKitButton.InCard), Button(NegativeName, TacSimKitButton.InCard));
            (_wilcoLow, _negativeLow) = (Button(WilcoName + "Low", TacSimKitButton.InTable), Button(NegativeName + "Low", TacSimKitButton.InTable));
            TacSimKitWords.Switch(_root, false);
        }

        /// <summary>The buttons that stand now, from the left.</summary>
        internal IReadOnlyList<TacSimKitButton> Buttons { get; private set; } = Array.Empty<TacSimKitButton>();

        public bool Grows => false;
        public float High(float width) => _high = Write(width);
        public float Least(float width) => _high;
        public void Draw(Rect at) => TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);

        /// <returns>The height, and 0 without an order, and for a wreck, which has nobody to answer for.</returns>
        private float Write(float width)
        {
            _pen.Begin();
            var order = _fight.Detachment?.MyOrder;
            if (order == null || _fight.Frame.IsWreck)
            {
                foreach (var button in new[] { _wilco, _negative, _wilcoLow, _negativeLow }) button.Show(null);
                Buttons = Array.Empty<TacSimKitButton>();
                _from.text = string.Empty;
                _pen.End();
                return 0f;
            }
            float wide = width - 2f * Side, right = width - Side;
            string answered = TacSimSquadWords.Answered(order);
            float aside = _pen.Text(answered, 0f, (Head - AsideLine) / 2f, 0f, size: 12, ink: TacSimPalette.TextSecondary, rightEnd: right, says: false);
            // The log has a name whole that is too long for the head.
            _from.text = TacSimKitWords.Cut(TacSimSquadWords.OrderFrom(order).ToUpperInvariant(), wide - aside - Gap, words =>
            {
                _from.text = words;
                return Mathf.Ceil(_from.preferredWidth);
            });
            TacSimKitWords.Stand(_from.rectTransform, Side, 0f, wide - aside - Gap, Head);
            _pen.Says.Add($"{TacSimSquadWords.OrderFrom(order)} | {answered}");
            _pen.Hairline(1f, Head, width - 2f);

            string words = TacSimFightWords.OrderOf(order.Objective, _fight.Ground).Words;
            var (wilco, negative) = (_fight.Wilco, _fight.Negative);
            var shown = order.Response switch
            {
                "wilco" => new[] { (_negativeLow, negative) },
                "negative" => new[] { (_wilcoLow, wilco) },
                _ => new[] { (_wilco, wilco), (_negative, negative) },
            };
            float row = 0f;
            foreach (var (button, act) in shown) row += button.WidthFor(act) + (row > 0f ? Gap : 0f);
            // By the room of both answers, also when one of them is given: nothing under the card moves for a press then.
            bool isBeside = _pen.WidthOf(words, Size, TacSimFace.Strong) + Gap <= wide - _wilco.WidthFor(wilco) - Gap - _negative.WidthFor(negative);
            float top = Head + Top, buttonHigh = shown[0].Item1.Height;
            float high = _pen.Text(words, Side, isBeside ? top + (TacSimKitButton.InCard - WordsLine) / 2f : top, isBeside ? wide - row - Gap : wide, Size, TacSimFace.Strong, line: WordsLine);
            float y = isBeside ? top : top + high + OverButtons, x = right - row;
            foreach (var (button, act) in shown)
            {
                float its = button.WidthFor(act);
                button.Show(act, its);
                button.Root.anchoredPosition = new Vector2(x, -y - (TacSimKitButton.InCard - buttonHigh) / 2f);
                x += its + Gap;
                _pen.Says.Add(button.State == TacSimKitState.Off ? $"{button.Says} (off)" : button.Says);
            }
            Buttons = Array.ConvertAll(shown, one => one.Item1);
            foreach (var button in new[] { _wilco, _negative, _wilcoLow, _negativeLow })
                if (Array.IndexOf((TacSimKitButton[])Buttons, button) < 0) button.Show(null);
            _pen.End();
            return y + TacSimKitButton.InCard + Under;
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() { }
        public string Words => string.Join("\n", _pen.Says);
    }
}
