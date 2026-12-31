using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The amount before the act of a row: one less, the number, one more. It has one size, and stands at one place in all rows, so that a
    /// press on + never moves what lies under the mouse. A press on the number is for the owner, which puts a field there.
    /// </summary>
    internal sealed class TacSimSaleAmount : ITacSimKitPart
    {
        internal const float High = 30f;
        /// <summary>The names in the scene of its three buttons.</summary>
        internal const string LessName = "AmountLess", NumberName = "AmountNumber", MoreName = "AmountMore";
        private const float Wide = 92f, Step = 28f;

        private readonly Text _number;
        private readonly Button _less, _more;
        private readonly Text _lessWord, _moreWord;
        private TacSimSaleAmountOf? _shows;

        /// <param name="set">The player picks this amount for a listing.</param>
        /// <param name="type">The player wants to type one.</param>
        internal TacSimSaleAmount(Transform into, Font font, Action<ulong, int> set, Action<ulong> type)
        {
            Root = TacSimLogPanel.Framed(into, "SaleAmount", 4f, TacSimBarParts.Clear, TacSimPalette.ControlBorder);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Root.sizeDelta = new Vector2(Wide, High);
            (Button, Text) Part(string name, string says, float x, float wide, Action<TacSimSaleAmountOf> press)
            {
                var button = TacSimBarParts.Flat(Root, name, () =>
                {
                    if (_shows is { } shown) press(shown);
                });
                TacSimPanelColumn.Stand((RectTransform)button.transform, x, 0f, wide, High);
                var word = TacSimBarParts.Word(button.transform, font, says, 13, FontStyle.Normal, TextAnchor.MiddleCenter, TacSimPalette.Text);
                TacSimFonts.Wear(word, TacSimFace.Number);
                TacSimPanelColumn.Stand(word.rectTransform, 0f, 0f, wide, High);
                return (button, word);
            }
            (_less, _lessWord) = Part(LessName, "−", 0f, Step, shown => set(shown.Id, Within(shown, shown.Value - 1)));
            // Under the two others, so that a long number does not take their presses.
            (_, _number) = Part(NumberName, string.Empty, Step, Wide - 2f * Step, shown => type(shown.Id));
            (_more, _moreWord) = Part(MoreName, '+'.ToString(), Wide - Step, Step, shown => set(shown.Id, Within(shown, shown.Value + 1)));
        }

        /// <summary>From a lot that is more than has room, one press leads to the most that does.</summary>
        private static int Within(TacSimSaleAmountOf shown, int amount) => Mathf.Clamp(amount, 1, shown.Most);

        public RectTransform Root { get; }
        public float Width => Wide;
        internal bool IsShown => _shows != null;
        /// <summary>The number as it stands there.</summary>
        internal string Says => _number.text;

        public void Show(object what)
        {
            _shows = what as TacSimSaleAmountOf?;
            TacSimKitWords.Switch(Root, _shows != null);
            if (!(_shows is { } shown)) return;
            _number.text = shown.Value.ToString(CultureInfo.InvariantCulture);
            Set(_less, _lessWord, shown.Value > 1);
            Set(_more, _moreWord, shown.Value < shown.Most);
        }

        private static void Set(Button button, Text word, bool on)
        {
            button.interactable = on;
            word.color = on ? TacSimPalette.Text : TacSimPalette.TextOff;
        }
    }
}
