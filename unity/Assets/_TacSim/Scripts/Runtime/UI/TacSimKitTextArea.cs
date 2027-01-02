using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A box for words of the player that can be long, and go out as one line of the game: a label with a count over it, and the words in a pane that
    /// scrolls. It keeps what the player types until it is told that another character plays, and it says what would go out and whether that is another
    /// text than the server holds. It sends nothing: the button is its owner's.
    /// </summary>
    internal sealed class TacSimKitTextArea
    {
        /// <summary>What the server takes.</summary>
        internal const int Most = 8000;
        /// <summary>The box is never lower than this, and the count and the label stand over it.</summary>
        internal const float LeastBox = LeastLines * LineHigh + 2f * PadY, LabelHigh = 20f;
        private const int LeastLines = 5, Letters = 13;
        private const float LineHigh = 18f, PadX = 10f, PadY = 8f, ForBar = 14f;

        private readonly Text _label, _count, _hint, _text;
        private readonly TacSimChrome _chrome;
        private readonly RectTransform _frame, _view, _content, _field;
        private readonly ScrollRect _scroll;
        private string _stored = string.Empty;
        private int _caret = -1;
        private bool _seeks;
        private float _width, _room;

        internal TacSimKitTextArea(Transform into, string name, Font font)
        {
            Root = TacSimBarParts.Box(into, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _label = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_label, TacSimFace.Body);
            _count = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperRight, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_count, TacSimFace.Number);
            _frame = TacSimLogPanel.Framed(Root, $"{name}_Box", 4f, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
            _chrome = _frame.GetComponent<TacSimChrome>();
            _view = TacSimBarParts.Box(_frame, $"{name}_View");
            TacSimBarParts.Place(_view, Vector2.zero, Vector2.one, new Vector2(1f, 1f), new Vector2(-1f, -1f));
            // The cursor and the light behind picked words are no graphics of their own, so only a mask of this kind cuts them off. It needs something to be drawn.
            _view.gameObject.AddComponent<Image>().color = Color.white;
            _view.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            _content = TacSimBarParts.Box(_view, "Content");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _field = TacSimBarParts.Box(_content, $"{name}_Field");
            _field.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            Input = TacSimTextFields.AddAreaTo(_field.gameObject);
            Text Words(string says, Color ink)
            {
                var text = TacSimBarParts.Word(_field, font, says, Letters, FontStyle.Normal, TextAnchor.UpperLeft, ink);
                TacSimFonts.Wear(text, TacSimFace.Body);
                TacSimKitWords.OpenLines(text);
                // A line of letters of 13 on 18.
                text.lineSpacing = LineHigh / (Letters * TacSimFonts.PlexLine);
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                TacSimBarParts.Place(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                return text;
            }
            _hint = Words("You have written none.", TacSimPalette.TextOff);
            _text = Words(string.Empty, TacSimPalette.Text);
            Input.targetGraphic = _field.GetComponent<Image>();
            Input.placeholder = _hint;
            Input.textComponent = _text;
            Input.lineType = InputField.LineType.MultiLineNewline;
            Input.characterLimit = Most;
            Input.customCaretColor = true;
            Input.caretColor = TacSimPalette.Cyan;
            Input.selectionColor = TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.40f);
            Input.onValueChanged.AddListener(_ =>
            {
                _seeks = true;
                if (_width > 0f) LayOut(_label.text, _width, _room);
                OnEdit?.Invoke();
            });
            _scroll = TacSimKitScroll.Make(_view, _content);
        }

        internal RectTransform Root { get; }
        internal TacSimAreaField Input { get; }
        /// <summary>The player changed the words. The box is as high as they need by then, so what stands under it has to move.</summary>
        internal event Action OnEdit;

        /// <summary>What would go out: one line, without spaces at its ends. Words that nobody touched go as they are, with the line breaks that another client wrote.</summary>
        internal string Goes => Input.text == _stored ? _stored : TacSimAreaField.OneLine(Input.text).Trim();
        /// <summary>That is another text than the one the server holds.</summary>
        internal bool IsChanged => Goes != _stored;
        /// <summary>No letter more goes in.</summary>
        internal bool IsFull => Goes.Length >= Most;
        /// <summary>It was stored with more letters than the server takes now.</summary>
        internal bool IsTooLong => Goes.Length > Most;
        /// <summary>The words over the box, and what stands in it.</summary>
        internal string Words => $"{_label.text} {_count.text}\n{(Input.text.Length == 0 ? _hint.text : Input.text)}";
        internal string Count => _count.text;
        /// <summary>What stands in the box while it is empty.</summary>
        internal string Hint
        {
            get => _hint.text;
            set
            {
                if (_hint.text != value) _hint.text = value;
            }
        }
        /// <summary>How high the box is, without the label.</summary>
        internal float BoxHeight => _frame.sizeDelta.y;

        /// <summary>What the server holds, and null for none. Words that the player has changed stay.</summary>
        internal void Tell(string stored)
        {
            bool edited = IsChanged;
            _stored = stored ?? string.Empty;
            // The engine cuts a text that is longer than the limit, and then the next save would cut the one of the server.
            Input.characterLimit = Math.Max(Most, _stored.Length);
            if (!edited && Input.text != _stored) Write(_stored);
        }

        /// <summary>Another character plays: nothing of the last one stays.</summary>
        internal void Empty()
        {
            _stored = string.Empty;
            Input.characterLimit = Most;
            Write(string.Empty);
        }

        private void Write(string words)
        {
            Input.SetTextWithoutNotify(words);
            _caret = -1;
            TacSimKitScroll.ScrollTo(_scroll, 0f, 0f, 0f);
        }

        /// <param name="room">What the box may have at most. Words that need more scroll in it.</param>
        /// <returns>The height with the label.</returns>
        internal float LayOut(string label, float width, float room)
        {
            (_width, _room) = (width, room);
            _label.text = label;
            _count.text = $"{TacSimTradeWords.Count(Goes.Length)} of {TacSimTradeWords.Count(Most)}";
            _count.color = IsFull ? TacSimPalette.Text : TacSimPalette.TextMuted;
            TacSimPanelColumn.Stand(_label.rectTransform, 0f, 0f, width, LabelHigh);
            TacSimPanelColumn.Stand(_count.rectTransform, 0f, 0f, width, LabelHigh);
            float wide = Mathf.Max(1f, width - 2f - PadX - ForBar), needs = LinesOf(Input.text, wide) * LineHigh + 2f * PadY;
            float box = Mathf.Clamp(needs, LeastBox, Mathf.Max(LeastBox, room));
            TacSimPanelColumn.Stand(_frame, 0f, LabelHigh, width, box);
            bool changed = IsChanged;
            _chrome.Wear(new TacSimSkin(TacSimPalette.OnPanel(TacSimPalette.Cyan, changed ? 0.07f : 0.03f), changed ? TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.60f) : TacSimPalette.ControlBorder));
            // The field has a line more than its words, or the engine would hide the first one while the next is begun. The whole box takes the click.
            TacSimPanelColumn.Stand(_field, PadX, PadY, wide, Mathf.Max(needs, box) - 2f * PadY + LineHigh);
            TacSimKitScroll.Fit(_scroll, width - 2f, needs - 2f, box - 2f);
            Root.sizeDelta = new Vector2(width, LabelHigh + box);
            return LabelHigh + box;
        }

        private int LinesOf(string words, float width)
        {
            if (words.Length == 0) return 1;
            // It measures the letters, and leaves the text that stands there alone.
            float high = _hint is TacSimText ours ? ours.Measure(words, Letters, width).y : 0f;
            if (high > 1f) return Mathf.Max(1, Mathf.RoundToInt(high / LineHigh));
            string hint = _hint.text;
            int lines = TacSimKitWords.Broken(_hint, words, width).Count;
            _hint.text = hint;
            return lines;
        }

        /// <summary>In each frame: the pane follows the cursor.</summary>
        internal void Follow()
        {
            if (!Input.isFocused) return;
            if (Input.caretPosition != _caret)
            {
                // The engine has put the letters on their lines by the next frame.
                (_caret, _seeks) = (Input.caretPosition, true);
                return;
            }
            if (!_seeks) return;
            _seeks = false;
            float top = LineAt(_caret) * LineHigh, down = _content.anchoredPosition.y, room = BoxHeight - 2f - 2f * PadY;
            TacSimKitScroll.ScrollTo(_scroll, Mathf.Clamp(down, top + LineHigh - room, top), _content.sizeDelta.y, BoxHeight - 2f);
        }

        /// <summary>The line that the cursor is on, from 0.</summary>
        private int LineAt(int letter)
        {
            IList<UILineInfo> lines = _text.cachedTextGenerator.lines;
            for (int i = lines.Count - 1; i >= 0; i--)
                if (lines[i].startCharIdx <= letter) return i;
            return LinesOf(Input.text.Substring(0, Mathf.Clamp(letter, 0, Input.text.Length)), _field.sizeDelta.x) - 1;
        }

        /// <summary>How far down the pane is scrolled.</summary>
        internal float Down => _content.anchoredPosition.y;

        /// <summary>The player leaves it, and the words stay.</summary>
        internal void Leave()
        {
            if (Input.isFocused) Input.DeactivateInputField();
            var events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject == Input.gameObject) events.SetSelectedGameObject(null);
        }
    }
}
