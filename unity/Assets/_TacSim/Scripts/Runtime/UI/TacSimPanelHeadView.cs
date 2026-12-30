using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>Draws the head of a side panel: what it is, its title, and the ways out of it. It stands while the body scrolls.</summary>
    internal sealed class TacSimPanelHeadView
    {
        private const float Left = TacSimSidePanel.Side, Width = TacSimSidePanel.Inner, Right = Left + Width;
        private const float Top = 14f, Foot = 12f, FirstRow = 28f, BackHeight = 30f, MarkSize = 30f, TabGap = 22f, TabHeight = 38f;
        /// <summary>Between the rows of the head: of a talk or a question, of a quest with its ticks and its mark, and under the way back.</summary>
        private const float Gap = 5f, QuestGap = 8f, BackGap = 10f;

        private readonly Transform _root;
        private readonly Font _font;
        private readonly TacSimPanelText _kicker, _title, _line;
        private readonly RectTransform _close, _cap, _mark;
        private readonly Text _closeWord;
        private readonly float _capWidth;
        private readonly TacSimLogButton _back, _next;
        private readonly Image _backWay, _nextWay, _done, _rule;
        private readonly List<Image> _ticks = new List<Image>();
        private readonly List<TabView> _tabs = new List<TabView>();
        private TacSimPanelHead _head;

        private sealed class TabView
        {
            public Button Button;
            public Text Word, Count;
            public Image Open;
        }

        internal TacSimPanelHeadView(Transform root, Font font, Action close)
        {
            _root = root;
            _font = font;
            _kicker = new TacSimPanelText(root, font, 11, 15f, TacSimFace.Label, TacSimPalette.TextMuted);
            _title = new TacSimPanelText(root, font, 26, 30f, TacSimFace.Title, TacSimPalette.Text);
            _line = new TacSimPanelText(root, font, 13, 18f, TacSimFace.Body, TacSimPalette.TextMuted);
            var button = TacSimBarParts.Flat(root, "PanelClose", close);
            _close = (RectTransform)button.transform;
            _closeWord = TacSimBarParts.Word(_close, font, "Close", 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            _cap = TacSimBarParts.Cap(_close, font, "Esc", out _capWidth);

            _back = new TacSimLogButton(root, "PanelBack", font, string.Empty, 14, FontStyle.Bold, TacSimLogButton.Look.Chip);
            _back.Button.onClick.AddListener(() => _head?.Back?.Invoke());
            _backWay = TacSimPanelShapes.Put(_back.Root, TacSimPanelShape.ChevronLeft, 12f, TacSimPalette.CyanLight);
            _next = new TacSimLogButton(root, "PanelNext", font, string.Empty, 12, FontStyle.Bold, TacSimLogButton.Look.Lined);
            _next.Button.onClick.AddListener(() => _head?.GoNext?.Invoke());
            _nextWay = TacSimPanelShapes.Put(_next.Root, TacSimPanelShape.ChevronRight, 12f, TacSimPalette.Text);

            _mark = TacSimMarkBox.Make(root, font, MarkSize);
            _done = TacSimPanelShapes.Put(root, TacSimPanelShape.Disc, MarkSize, TacSimPalette.Green);
            TacSimPanelShapes.Put(_done.transform, TacSimPanelShape.Check, MarkSize, TacSimPalette.OnGreen);
            _rule = TacSimPanelColumn.Hairline(root);
        }

        internal Text Title => _title.Text;
        internal Text Line => _line.Text;

        internal static (Color Line, Color Kicker) ColorsOf(TacSimPanelAccent accent) => accent switch
        {
            TacSimPanelAccent.Cyan => (TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.50f), TacSimPalette.Cyan),
            TacSimPanelAccent.Amber => (TacSimPalette.OnPanel(TacSimPalette.Amber, 0.45f), TacSimPalette.Amber),
            TacSimPanelAccent.Green => (TacSimPalette.OnPanel(TacSimPalette.Green, 0.60f), TacSimPalette.Green),
            TacSimPanelAccent.Red => (TacSimPalette.Red, TacSimPalette.Red),
            _ => (TacSimPalette.Raised(0.30f), TacSimPalette.TextMuted),
        };

        /// <returns>The height with the line under it.</returns>
        internal float LayOut(TacSimPanelHead head, TacSimLinesOf linesOf)
        {
            _head = head;
            bool back = !string.IsNullOrEmpty(head.BackTo), marked = head.IsDone || head.Mark != TacSimMark.None;
            float gap = back ? BackGap : marked || head.Ticks != null ? QuestGap : Gap;
            var ink = ColorsOf(head.Accent).Kicker;

            // The way out is at the right end of the first row.
            float word = Mathf.Ceil(_closeWord.preferredWidth), close = _capWidth + 8f + word;
            const float reach = 6f;
            TacSimPanelColumn.Stand(_close, Right - close - reach, Top, close + 2f * reach, FirstRow);
            TacSimPanelColumn.Stand(_cap, reach, 3f, _capWidth, 22f);
            TacSimPanelColumn.Stand(_closeWord.rectTransform, reach + _capWidth + 8f, 0f, word, FirstRow);
            float room = Width - close - 14f;
            bool pill = !string.IsNullOrEmpty(head.Next);
            _next.Root.gameObject.SetActive(pill);
            if (pill)
            {
                _next.Say(head.Next);
                float wide = 11f + _next.WordWidth + 4f + 12f + 8f;
                TacSimPanelColumn.Stand(_next.Root, Left + room - wide, Top + 1f, wide, 26f);
                TacSimPanelColumn.Stand(_next.Word.rectTransform, 11f, 0f, _next.WordWidth, 26f);
                TacSimPanelColumn.Stand(_nextWay.rectTransform, wide - 8f - 12f, 7f, 12f, 12f);
                room -= wide + 14f;
            }
            _back.Root.gameObject.SetActive(back);
            float y = Top;
            if (back)
            {
                _back.Say(head.BackTo);
                float wide = 8f + 12f + 6f + _back.WordWidth + 12f;
                TacSimPanelColumn.Stand(_back.Root, Left, Top - 1f, wide, BackHeight);
                TacSimPanelColumn.Stand(_backWay.rectTransform, 8f, 9f, 12f, 12f);
                TacSimPanelColumn.Stand(_back.Word.rectTransform, 26f, 0f, _back.WordWidth, BackHeight);
                y += BackHeight - 1f + gap;
                room = Width;
            }
            bool kicked = !string.IsNullOrEmpty(head.Kicker);
            _kicker.Text.gameObject.SetActive(kicked);
            if (kicked)
            {
                _kicker.Say(head.Kicker.ToUpperInvariant(), ink);
                float high = _kicker.LayOut(Left, y, room, linesOf);
                // One line stands in the middle of the row.
                if (!back && high < FirstRow) _kicker.LayOut(Left, y + Mathf.Floor((FirstRow - high) / 2f), room, linesOf);
                y += (back ? high : Mathf.Max(FirstRow, high)) + gap;
            }
            else if (!back) y += FirstRow + gap;

            y += LayTicks(head.Ticks, y, gap);

            float left = Left;
            // Gray is what tells a quest that is not done from one that is, here as over the person.
            TacSimMarkBox.Show(_mark, head.IsDone ? TacSimMark.None : head.Mark, head.Mark == TacSimMark.InHand ? (Color?)null : ink);
            _done.gameObject.SetActive(head.IsDone);
            if (marked)
            {
                var at = new Vector2(Left, -y);
                if (_mark.anchoredPosition != at) _mark.anchoredPosition = at;
                TacSimPanelColumn.Stand(_done.rectTransform, Left, y, MarkSize, MarkSize);
                left += MarkSize + 12f;
            }
            _title.Say(head.Title, TacSimPalette.Text);
            y += _title.LayOut(left, y, Right - left, linesOf);
            bool lined = !string.IsNullOrEmpty(head.Line);
            _line.Text.gameObject.SetActive(lined);
            _line.Say(head.Line, TacSimPalette.TextMuted);
            if (lined) y += gap + _line.LayOut(Left, y + gap, Width, linesOf);

            bool tabs = head.Tabs != null && head.Tabs.Count > 0;
            y = LayTabs(tabs ? head : null, y + Gap);
            y += tabs ? 1f : Foot - Gap + 1f;
            TacSimPanelColumn.Stand(_rule.rectTransform, 1f, y - 1f, TacSimPanelColumn.Whole, 1f);
            return y;
        }

        private float LayTicks((int At, int Of, bool IsOver)? ticks, float y, float gap)
        {
            int of = ticks?.Of ?? 0;
            while (_ticks.Count < of)
            {
                var tick = TacSimBarParts.Box(_root, "Tick").gameObject.AddComponent<Image>();
                TacSimUiTheme.ApplyBarFillChrome(tick, TacSimPalette.Track);
                _ticks.Add(tick);
            }
            for (int i = 0; i < _ticks.Count; i++)
            {
                _ticks[i].gameObject.SetActive(i < of);
                if (i >= of) continue;
                float wide = (Width - (of - 1) * 4f) / of;
                TacSimPanelColumn.Stand(_ticks[i].rectTransform, Left + i * (wide + 4f), y, wide, 4f);
                bool isThis = !ticks.Value.IsOver && i == ticks.Value.At - 1;
                var fill = ticks.Value.IsOver ? TacSimPalette.Green : i < ticks.Value.At - 1 ? TacSimPalette.Amber : TacSimPalette.Track;
                var clear = new Color(0f, 0f, 0f, 0f);
                _ticks[i].GetComponent<TacSimChrome>()?.Wear(isThis ? new TacSimSkin(clear, TacSimPalette.Amber) : new TacSimSkin(fill, clear));
            }
            return of > 0 ? 4f + gap : 0f;
        }

        private float LayTabs(TacSimPanelHead head, float y)
        {
            int count = head?.Tabs.Count ?? 0;
            while (_tabs.Count < count)
            {
                int at = _tabs.Count;
                var button = TacSimBarParts.Flat(_root, "PanelTab", () => _head?.PickTab?.Invoke(at));
                var tab = new TabView
                {
                    Button = button,
                    Word = TacSimBarParts.Word(button.transform, _font, string.Empty, 14, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text),
                    Count = TacSimBarParts.Word(button.transform, _font, string.Empty, 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text),
                    Open = TacSimBarParts.Box(button.transform, "OpenLine").gameObject.AddComponent<Image>(),
                };
                TacSimFonts.Wear(tab.Count, TacSimFace.Number);
                tab.Open.color = TacSimPalette.Cyan;
                tab.Open.raycastTarget = false;
                _tabs.Add(tab);
            }
            float x = Left;
            for (int i = 0; i < _tabs.Count; i++)
            {
                var tab = _tabs[i];
                tab.Button.gameObject.SetActive(i < count);
                if (i >= count) continue;
                bool isOpen = i == head.Tab;
                tab.Word.text = head.Tabs[i].Word;
                tab.Count.text = head.Tabs[i].Count.ToString(CultureInfo.InvariantCulture);
                tab.Word.color = tab.Count.color = isOpen ? TacSimPalette.Text : TacSimPalette.TextMuted;
                tab.Open.enabled = isOpen;
                float word = Mathf.Ceil(tab.Word.preferredWidth), figure = Mathf.Ceil(tab.Count.preferredWidth), wide = word + 6f + figure;
                TacSimPanelColumn.Stand((RectTransform)tab.Button.transform, x, y, wide, TabHeight);
                TacSimPanelColumn.Stand(tab.Word.rectTransform, 0f, 0f, word, TabHeight);
                TacSimPanelColumn.Stand(tab.Count.rectTransform, word + 6f, 0f, figure, TabHeight);
                TacSimPanelColumn.Stand(tab.Open.rectTransform, 0f, TabHeight - 2f, wide, 2f);
                x += wide + TabGap;
            }
            return count > 0 ? y + TabHeight : y;
        }

        internal void Say(List<string> into)
        {
            void Add(string words)
            {
                if (!string.IsNullOrEmpty(words)) into.Add(words);
            }
            Add(_head.BackTo);
            Add(_head.Kicker);
            Add(_head.Next);
            Add(_head.Title);
            Add(_head.Line);
            if (_head.Tabs == null) return;
            foreach (var (word, count) in _head.Tabs) Add($"{word} {count}");
        }

        internal IEnumerable<(string Label, Button Button)> Labeled()
        {
            if (_back.Root.gameObject.activeSelf) yield return (_head.BackTo, _back.Button);
            if (_next.Root.gameObject.activeSelf) yield return (_head.Next, _next.Button);
            for (int i = 0; i < (_head.Tabs?.Count ?? 0); i++) yield return (_head.Tabs[i].Word, _tabs[i].Button);
            yield return ("Close", _close.GetComponent<Button>());
        }
    }
}
