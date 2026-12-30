using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A box in a row, for a number that the player can change.</summary>
    internal sealed class TacSimCardBox
    {
        public string Label;
        public string Text;
        /// <summary>Takes what was typed, when the player leaves the box.</summary>
        public Action<string> OnTyped;
    }

    /// <summary>
    /// A scrolling list of <see cref="TacSimActCard"/>: each row has its words, why its buttons are off, and below them its
    /// buttons. An act that ends or spends something takes a second press, which says what it does, and goes out once: it
    /// waits until the list has been read again.
    /// </summary>
    internal sealed class TacSimActRows
    {
        private const float LineHeight = 13f;
        private const float ButtonsHeight = 26f;
        private static readonly Regex Tags = new Regex("<[^>]*>", RegexOptions.Compiled);
        private static readonly Color Usual = new Color(0.14f, 0.38f, 0.48f);
        private static readonly Color Ending = new Color(0.50f, 0.18f, 0.20f);

        private sealed class Row
        {
            public GameObject Root;
            public Text Label;
            public Transform Strip;
            /// <summary>The lines of buttons in the strip. The last ones can be off.</summary>
            public readonly List<Transform> Lines = new List<Transform>();
            public int LinesShown = 1;
            public string Words = string.Empty;
            public readonly List<Slot> Slots = new List<Slot>();
            public InputField Box;
            public TacSimCardBox Holds;
        }

        private sealed class Slot
        {
            public Row Row;
            public Button Button;
            public Text Label;
            public TacSimAct Act;
        }

        private readonly RectTransform _rows;
        private readonly Text _listLine;
        private readonly int _across;
        private readonly Func<Transform, GameObject> _newPanel;
        private readonly Func<Transform, Text> _newText;
        private readonly Func<Transform, Action, Button> _newButton;
        private readonly TacSimSecondPress _twice;
        private readonly Action<string> _send;
        private readonly Func<PortSectionView> _view;
        private readonly Func<Transform, InputField> _newBox;
        private readonly Func<TacSimActCard, TacSimCardBox> _boxOf;
        private readonly TacSimSentWords _sent = new TacSimSentWords((_, _) => new List<string>());
        private string _sentCommand;
        private IReadOnlyList<TacSimActCard> _cards = new List<TacSimActCard>();
        private string _line;
        private readonly List<Row> _pool = new List<Row>();

        /// <summary>
        /// Whether the list is being read again. An act that takes one press waits then, so that it goes out once. One with a
        /// second press goes out also then: it is sent once anyway, and the player has confirmed it.
        /// </summary>
        public Func<bool> OnePressWaits = () => false;

        /// <summary>Whether no act may go out now. It tells the player why.</summary>
        public Func<bool> Held = () => false;

        /// <param name="listLine">Stands under the rows: that there are none, or not all.</param>
        /// <param name="across">About how many characters go on one line.</param>
        /// <param name="send">Sends a command and asks again for what it changes.</param>
        /// <param name="view">The list that an act waits for.</param>
        /// <param name="newBox">For a list with cards that take a number.</param>
        /// <param name="boxOf">The box of a card, or null for one without.</param>
        public TacSimActRows(
            RectTransform rows, Text listLine, int across,
            Func<Transform, GameObject> newPanel, Func<Transform, Text> newText, Func<Transform, Action, Button> newButton,
            TacSimSecondPress twice, Action<string> send, Func<PortSectionView> view, Func<Transform, InputField> newBox = null, Func<TacSimActCard, TacSimCardBox> boxOf = null)
        {
            _newBox = newBox;
            _boxOf = boxOf;
            _rows = rows;
            _listLine = listLine;
            _across = across;
            _newPanel = newPanel;
            _newText = newText;
            _newButton = newButton;
            _twice = twice;
            _send = send;
            _view = view;
        }

        /// <summary>The words of every row as they show, and the line under them.</summary>
        public string Shown => string.Join("\n", _pool.Where(row => row.Root.activeSelf).Select(row => row.Label.text).Append(_listLine.gameObject.activeSelf ? _listLine.text : string.Empty));

        /// <summary>The buttons that show with this label, from the top.</summary>
        public List<Button> Buttons(string label) => _pool.Where(row => row.Root.activeSelf).SelectMany(row => row.Slots)
            .Where(slot => slot.Button.gameObject.activeSelf && slot.Label.text == label).Select(slot => slot.Button).ToList();

        /// <summary>The boxes that show, from the top.</summary>
        public List<InputField> Boxes => _pool.Where(row => row.Root.activeSelf && row.Box != null && row.Box.gameObject.activeSelf).Select(row => row.Box).ToList();

        /// <summary>Another character plays.</summary>
        public void Forget() => _sent.Forget();

        /// <param name="line">A line of plain text, or null.</param>
        public void Draw(IReadOnlyList<TacSimActCard> cards, string line)
        {
            _cards = cards;
            _line = line;
            var view = _view();
            _sent.Settle(view);
            bool waits = _sent.IsOut(view);
            for (int i = 0; i < cards.Count; i++) DrawRow(RowAt(i), cards[i], waits);
            for (int i = cards.Count; i < _pool.Count; i++) _pool[i].Root.SetActive(false);
            _listLine.text = line ?? string.Empty;
            _listLine.gameObject.SetActive(!string.IsNullOrEmpty(line));
            _listLine.transform.SetAsLastSibling();
        }

        private void DrawRow(Row row, TacSimActCard card, bool waits)
        {
            var why = card.WhyOff().Select(line => $"<color=#FFCC66>{MushProtocol.EscapeUnityRichText(line)}</color>");
            row.Words = string.Join("\n", new[] { card.Text }.Concat(why));
            while (row.Slots.Count < card.Acts.Count) row.Slots.Add(NewSlot(row));
            for (int i = 0; i < row.Slots.Count; i++)
            {
                var slot = row.Slots[i];
                slot.Act = i < card.Acts.Count ? card.Acts[i] : null;
                slot.Button.gameObject.SetActive(slot.Act != null);
                if (slot.Act == null) continue;
                bool ends = slot.Act.Names != null;
                slot.Button.GetComponent<Image>().color = ends ? Ending : Usual;
                slot.Button.interactable = slot.Act.IsOn && !(ends && waits);
                bool isSent = ends && waits && slot.Act.Command == _sentCommand;
                slot.Label.text = isSent ? "SENT" : slot.Act.Label;
                TacSimKitLook.Dress(slot.Button, false, isSent, null);
            }
            DrawBox(row, card);
            LayOutButtons(row, card);
            Resize(row, row.Words);
            foreach (var slot in row.Slots.Where(slot => slot.Act?.Names != null && slot.Act.IsOn))
                _twice.Redrawn(slot.Act.Command, slot.Act.Names, armed => ShowArmed(slot, armed));
            row.Root.SetActive(true);
        }

        private void DrawBox(Row row, TacSimActCard card)
        {
            row.Holds = _boxOf?.Invoke(card);
            if (row.Holds == null)
            {
                if (row.Box != null) row.Box.gameObject.SetActive(false);
                return;
            }
            if (row.Box == null)
            {
                row.Box = _newBox(row.Strip);
                row.Box.onEndEdit.AddListener(typed => row.Holds?.OnTyped(typed));
            }
            row.Box.gameObject.SetActive(true);
            if (row.Box.placeholder is Text label) label.text = row.Holds.Label;
            // The list is drawn anew while the player types.
            if (!row.Box.isFocused && row.Box.text != row.Holds.Text) row.Box.text = row.Holds.Text;
        }

        /// <summary>How many buttons go on one line, so that the longest of their labels stays whole.</summary>
        internal static int OnOneLine(IEnumerable<string> labels, int across) =>
            Math.Max(1, across / (labels.Select(label => label.Length).DefaultIfEmpty(0).Max() + 4));

        private void LayOutButtons(Row row, TacSimActCard card)
        {
            int each = OnOneLine(card.Acts.Where(act => act != null).Select(act => act.Label), _across);
            row.LinesShown = Math.Max(1, (card.Acts.Count + each - 1) / each);
            while (row.Lines.Count < row.LinesShown) row.Lines.Add(NewLine(row.Strip));
            for (int i = 0; i < row.Lines.Count; i++) row.Lines[i].gameObject.SetActive(i < row.LinesShown);
            for (int i = 0; i < card.Acts.Count; i++)
            {
                row.Slots[i].Button.transform.SetParent(row.Lines[i / each], false);
                row.Slots[i].Button.transform.SetAsLastSibling();
            }
            if (row.Box == null) return;
            row.Box.transform.SetParent(row.Lines[row.LinesShown - 1], false);
            row.Box.transform.SetAsLastSibling();
        }

        private Transform NewLine(Transform strip)
        {
            var line = _newPanel(strip);
            var clear = line.GetComponent<Image>();
            clear.color = Color.clear;
            clear.raycastTarget = false;
            var layout = line.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            return line.transform;
        }

        private void Press(Slot slot)
        {
            var act = slot.Act;
            if (act == null || !slot.Button.interactable) return;
            if (act.Local != null)
            {
                act.Local();
                return;
            }
            if (Held() || (act.Names == null && OnePressWaits())) return;
            if (act.Names != null && !_twice.Press(act.Command, act.Names, armed => ShowArmed(slot, armed))) return;
            _send(act.Command);
            if (act.Names == null) return;
            _sentCommand = act.Command;
            _sent.Send(act.Command, _view(), () => { });
            Draw(_cards, _line);
        }

        /// <summary>The first press shows what the act does and the exact command, and sends nothing.</summary>
        private void ShowArmed(Slot slot, bool armed)
        {
            if (slot.Act == null) return;
            slot.Label.text = armed ? $"CONFIRM {slot.Act.Label}" : slot.Act.Label;
            TacSimKitLook.Dress(slot.Button, armed, false, () => _twice.TimeLeft);
            string asks = $"Press again to send: {slot.Act.Names} {slot.Act.Command}";
            Resize(slot.Row, armed ? $"{slot.Row.Words}\n<color=#FFDF9E>{MushProtocol.EscapeUnityRichText(asks)}</color>" : slot.Row.Words);
        }

        private void Resize(Row row, string words)
        {
            row.Label.text = words;
            int lines = Tags.Replace(words, string.Empty).Split('\n').Sum(line => 1 + line.Length / _across);
            bool acts = row.Slots.Exists(slot => slot.Act != null) || (row.Box != null && row.Box.gameObject.activeSelf);
            row.Strip.gameObject.SetActive(acts);
            float buttons = ButtonsHeight * row.LinesShown;
            row.Root.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 8f + LineHeight * lines + (acts ? buttons : 0f));
            row.Label.rectTransform.offsetMin = new Vector2(8f, acts ? buttons : 2f);
            row.Strip.GetComponent<RectTransform>().offsetMax = new Vector2(-6f, buttons - 1f);
        }

        private Row RowAt(int index)
        {
            while (_pool.Count <= index)
            {
                var row = new Row { Root = _newPanel(_rows) };
                row.Label = _newText(row.Root.transform);
                row.Label.supportRichText = true;
                row.Label.horizontalOverflow = HorizontalWrapMode.Wrap;
                Stretch(row.Label.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -3f));
                var strip = _newPanel(row.Root.transform);
                Stretch(strip.GetComponent<RectTransform>(), Vector2.zero, new Vector2(1f, 0f), new Vector2(6f, 3f), new Vector2(-6f, ButtonsHeight - 1f));
                var layout = strip.AddComponent<VerticalLayoutGroup>();
                layout.spacing = 3f;
                layout.childControlWidth = true;
                layout.childControlHeight = true;
                layout.childForceExpandWidth = true;
                layout.childForceExpandHeight = true;
                row.Strip = strip.transform;
                _pool.Add(row);
            }
            return _pool[index];
        }

        private Slot NewSlot(Row row)
        {
            var slot = new Slot { Row = row };
            slot.Button = _newButton(row.Strip, () => Press(slot));
            slot.Label = slot.Button.GetComponentInChildren<Text>();
            return slot;
        }

        private static void Stretch(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
        }
    }
}
