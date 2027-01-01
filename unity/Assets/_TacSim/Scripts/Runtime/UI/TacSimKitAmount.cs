using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The look of an amount: one less, the number, and one more, in one frame. The boxes for an amount are made of it, so that there is one look.</summary>
    internal sealed class TacSimKitStepper
    {
        internal const float High = 30f, Wide = 92f;
        private const float Step = 28f;

        private readonly Text _number, _lessWord, _moreWord;

        /// <param name="press">What was pressed: -1 for one less, 1 for one more, and 0 for the number.</param>
        internal TacSimKitStepper(Transform into, string name, Font font, Action<int> press)
        {
            Root = TacSimLogPanel.Framed(into, name, 4f, TacSimBarParts.Clear, TacSimPalette.ControlBorder);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Root.sizeDelta = new Vector2(Wide, High);
            (Button, Text) Part(string part, string says, float x, float wide, int step)
            {
                var button = TacSimBarParts.Flat(Root, part, () => press(step));
                TacSimPanelColumn.Stand((RectTransform)button.transform, x, 0f, wide, High);
                var word = TacSimBarParts.Word(button.transform, font, says, 13, FontStyle.Normal, TextAnchor.MiddleCenter, TacSimPalette.Text);
                TacSimFonts.Wear(word, TacSimFace.Number);
                TacSimPanelColumn.Stand(word.rectTransform, 0f, 0f, wide, High);
                return (button, word);
            }
            (Less, _lessWord) = Part(TacSimSaleAmount.LessName, "−", 0f, Step, -1);
            // Under the two others, so that a long number does not take their presses.
            (Number, _number) = Part(TacSimSaleAmount.NumberName, string.Empty, Step, Wide - 2f * Step, 0);
            (More, _moreWord) = Part(TacSimSaleAmount.MoreName, '+'.ToString(), Wide - Step, Step, 1);
        }

        internal RectTransform Root { get; }
        internal Button Less { get; }
        internal Button Number { get; }
        internal Button More { get; }
        /// <summary>The number as it stands there.</summary>
        internal string Says => _number.text;

        /// <summary>At an end the button that leads over it is off.</summary>
        internal void Show(int value, int most)
        {
            _number.text = value.ToString(CultureInfo.InvariantCulture);
            Set(Less, _lessWord, value > 1);
            Set(More, _moreWord, value < most);
        }

        private static void Set(Button button, Text word, bool on)
        {
            button.interactable = on;
            word.color = on ? TacSimPalette.Text : TacSimPalette.TextOff;
        }
    }

    /// <summary>
    /// A box for an amount, such as the runs of an order. A press on the number puts a field there, of the same size, with the number for a hint: Enter
    /// and leaving it take what was typed, and Esc drops it. An empty field and words that are no number change nothing. What is more than there can be
    /// is the most. The amount is its owner's: this says which one the player wants, and shows what it is told.
    /// </summary>
    internal sealed class TacSimKitAmount
    {
        internal const float High = TacSimKitStepper.High, Wide = TacSimKitStepper.Wide;
        private const int Letters = 7;

        private readonly TacSimKitStepper _box;
        private readonly TacSimKitField _field;
        private readonly CanvasGroup _fade;
        private readonly Action<string, int> _set;
        private string _id, _typed = string.Empty;
        private int _value = 1, _most = 1;
        private bool _isTyping;

        /// <param name="set">The player picks this amount of the thing with this id. It is called also when it is the one that stands there.</param>
        internal TacSimKitAmount(Transform into, string name, Font font, Action<string, int> set)
        {
            _set = set;
            _box = new TacSimKitStepper(into, name, font, Press);
            _field = new TacSimKitField(_box.Root, $"{name}_Typed", font, () => null) { SaysWhy = false };
            // It fades in and out, and stays on: a field that is switched off loses the keys without a word.
            _fade = _field.Root.gameObject.AddComponent<CanvasGroup>();
            _field.Input.onEndEdit.AddListener(_ => Ends());
            Hide();
        }

        internal RectTransform Root => _box.Root;
        internal TacSimKitStepper Box => _box;
        internal InputField Input => _field.Input;
        internal bool IsTyping => _isTyping;
        internal string Says => _box.Says;

        /// <summary>After each key, with the amount that stands there then. While it is none nothing is said.</summary>
        internal event Action<string, int> OnTyped;

        /// <param name="id">What the amount is of. With another one a field that is open closes, and what was typed is dropped.</param>
        /// <param name="most">The most that the server takes, and at least 1.</param>
        internal void Show(string id, int value, int most)
        {
            if (_id != id && _isTyping) Drop();
            (_id, _most) = (id, Mathf.Max(1, most));
            _value = Mathf.Clamp(value, 1, _most);
            _box.Show(_value, _most);
            if (_isTyping) Put();
        }

        private void Press(int step)
        {
            if (step != 0)
            {
                Take(_value + step);
                return;
            }
            (_isTyping, _typed) = (true, string.Empty);
            Put();
            _field.Focus();
        }

        private void Put()
        {
            _field.LayOut(new TacSimKitFieldLook { Height = High, Submit = string.Empty, Most = Letters, Hint = _box.Says, Words = _typed, OnEdit = Typed }, Wide);
            (_fade.alpha, _fade.blocksRaycasts) = (1f, true);
        }

        private void Typed(string words)
        {
            _typed = words;
            if (AmountIn(words) is { } amount) OnTyped?.Invoke(_id, Mathf.Clamp(amount, 1, _most));
        }

        /// <summary>The number in what was typed, also with the commas of a large one. Null for none, and for 0.</summary>
        internal static int? AmountIn(string words) =>
            int.TryParse((words ?? string.Empty).Replace(",", string.Empty).Replace(" ", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out int amount) && amount > 0 ? amount : (int?)null;

        private void Ends()
        {
            if (!_isTyping) return;
            // The engine puts the words back that stood there before when Esc ends it.
            int? typed = _field.Input.wasCanceled ? null : AmountIn(_typed);
            Hide();
            if (typed is { } amount) Take(amount);
        }

        private void Take(int amount)
        {
            _value = Mathf.Clamp(amount, 1, _most);
            _box.Show(_value, _most);
            _set(_id, _value);
        }

        /// <summary>Closes the field, and what was typed is gone.</summary>
        internal void Drop()
        {
            if (!_isTyping) return;
            Hide();
            if (_field.Input.isFocused) _field.Leave();
        }

        private void Hide()
        {
            (_isTyping, _typed) = (false, string.Empty);
            _field.Input.SetTextWithoutNotify(string.Empty);
            (_fade.alpha, _fade.blocksRaycasts) = (0f, false);
        }
    }
}
