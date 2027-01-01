using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>Rows of a picker under one head, with a quiet word behind it, such as how they are sorted.</summary>
    internal sealed class TacSimKitPickGroup
    {
        public string Head, Aside;
        public List<TacSimKitPick> Rows = new List<TacSimKitPick>();
    }

    /// <summary>A row of a picker. All words are plain text.</summary>
    internal sealed class TacSimKitPick
    {
        /// <summary><see cref="Words"/> is the name. <see cref="Aside"/> stands behind it, quieter, and goes under it in the whole list when one row has no room for that.</summary>
        public string Id, Words, Aside;
        /// <summary>A line under the name.</summary>
        public string Second;
        /// <summary>At the right end: a figure, or a word such as "not sold here", which stands in the face of words.</summary>
        public string Figure, Word;
        public TacSimKitInk Ink = TacSimKitInk.Quiet;
        /// <summary>It has the diamond of the quest before its name.</summary>
        public bool IsOfQuest;
        /// <summary>Why it cannot be picked. It stands at the right end, and the row takes no press.</summary>
        public string WhyOff;
    }

    /// <summary>
    /// A long list to pick from, which lies open over everything of its window: a search, groups that stay while it filters, and rows that scroll.
    /// It keeps the order that its owner gave, and moves no row by itself. Its owner opens it under a box (<see cref="TacSimKitBox"/>) or a button.
    /// </summary>
    internal sealed class TacSimKitPicker
    {
        internal const float SearchHeight = 32f, GroupHeight = 26f, Low = 32f, Tall = 44f, MostRows = 442f;
        internal const string Nothing = "Nothing matches.";
        private const float Edge = 1f, Pad = 8f, UnderSearch = 6f, NameLine = 17f, SmallLine = 16f;
        private const float CheckAt = 10f, Check = 14f, NameAt = 32f, HeadAt = 12f, Right = 12f, AsideGap = 10f, FigureGap = 16f, Diamond = TacSimKitTable.DiamondSize, DiamondGap = 7f;

        private sealed class Row
        {
            public TacSimLogButton Button;
            public Text Aside, Second, Figure;
            public Image Mark, Diamond;
            public float Top, High;
        }

        private sealed class Head
        {
            public Image Fill;
            public Text Words, Aside;
        }

        private readonly string _name, _hint;
        private readonly Font _font;
        private readonly Action<string> _pick;
        private readonly TacSimKitSheet _sheet;
        private readonly TacSimKitField _search;
        private readonly RectTransform _view, _content;
        private readonly ScrollRect _scroll;
        private readonly Text _nothing;
        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>();
        private readonly List<Head> _heads = new List<Head>();
        private readonly List<string> _shown = new List<string>();
        private IReadOnlyList<TacSimKitPickGroup> _groups = Array.Empty<TacSimKitPickGroup>();
        private string _on, _typed = string.Empty;
        private float _width, _most;

        /// <param name="name">Its parts are `name_List`, `name_Beside`, `name_Panel` and `name_Search`, and each row is the name with its id behind it.</param>
        /// <param name="pick">It is closed when this is called.</param>
        /// <param name="hint">In the empty search. Null: it has no search and no place for a check, for a short list whose rows are acts.</param>
        internal TacSimKitPicker(RectTransform parent, string name, Font font, Action<string> pick, string hint = "type to filter")
        {
            (_name, _font, _pick, _hint) = (name, font, pick, hint);
            _sheet = new TacSimKitSheet(parent, name, 6f);
            _view = TacSimBarParts.Box(_sheet.Panel, $"{name}_View");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimBarParts.Box(_view, $"{name}_Content");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);
            _nothing = Word(_content, 13, TacSimFace.Body, TacSimPalette.TextSecondary);
            if (hint != null) _search = new TacSimKitField(_sheet.Panel, $"{name}_Search", font, () => null) { SaysWhy = false };
        }

        internal RectTransform Root => _sheet.Root;
        internal bool IsOpen => _sheet.IsOpen;
        /// <summary>The search, or null. The player can write in it.</summary>
        internal TacSimKitField Search => _search;
        /// <summary>It has closed, or has let go of the presses that it still took for a moment.</summary>
        internal event Action OnLeft
        {
            add => _sheet.OnLeft += value;
            remove => _sheet.OnLeft -= value;
        }

        private Text Word(Transform on, int size, TacSimFace face, Color ink, TextAnchor align = TextAnchor.UpperLeft)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
            TacSimFonts.Wear(text, face);
            TacSimKitWords.OpenLines(text);
            return text;
        }

        private static float WidthOf(Text text) => text == null || text.text.Length == 0 ? 0f : Mathf.Ceil(text.preferredWidth);

        /// <summary>
        /// Opens it with its upper left corner at a point, or as near to that as it can be whole within a rectangle. Both are measured from the
        /// upper left corner of what it is in, to the right and down. The search is empty, and the row that is picked can be seen.
        /// </summary>
        internal void Open(Vector2 at, float width, Rect within, IReadOnlyList<TacSimKitPickGroup> groups, string on)
        {
            (_width, _typed) = (width, string.Empty);
            (_groups, _on) = (groups, on);
            Stand(at, within, 0f);
            _sheet.Open();
            // Measured anew: a list that is not on the screen has a scale of 1.
            Draw(0f);
            if (on != null && _shown.Contains(on) && _rows.TryGetValue(on, out var row)) ScrollTo(row.Top - (_view.sizeDelta.y - row.High) / 2f);
        }

        private void Stand(Vector2 at, Rect within, float down)
        {
            _most = Mathf.Max(Tall, Mathf.Min(MostRows, within.height - Above - 2f * Edge));
            var size = Draw(down);
            var to = TacSimKitSheet.Within(at, size, within);
            TacSimKitChoices.Place(Root, to.x, to.y, size.x, size.y);
        }

        /// <summary>The open list goes with its box when the window gets another size. Both are measured as in <see cref="Open"/>. It stays where the player reads it.</summary>
        internal void StandAt(Vector2 at, Rect within)
        {
            if (IsOpen) Stand(at, within, _content.anchoredPosition.y);
        }

        /// <summary>The same list with other figures, while it is open. It stays where the player reads it.</summary>
        internal void Show(IReadOnlyList<TacSimKitPickGroup> groups, string on)
        {
            if (!IsOpen) return;
            (_groups, _on) = (groups, on);
            Draw(_content.anchoredPosition.y);
        }

        /// <summary>Closes it, for Esc too.</summary>
        /// <returns>False when it was not open.</returns>
        internal bool Leave()
        {
            _search?.Leave();
            return _sheet.Leave();
        }

        /// <summary>In each frame while it, or what takes the presses in its place, is on the screen.</summary>
        internal void Follow() => _sheet.Follow();

        private float Above => _search == null ? 0f : Pad + SearchHeight + UnderSearch;
        private float Names => _search == null ? CheckAt : NameAt;
        /// <summary>How high each row is: the same in the whole list, also while the search hides the one that needs it.</summary>
        internal float RowHeight { get; private set; } = Low;

        private void Find(string typed)
        {
            _typed = typed ?? string.Empty;
            Draw(0f);
        }

        private bool Matches(TacSimKitPick pick)
        {
            string wanted = _typed.Trim();
            return wanted.Length == 0 || new[] { pick.Words, pick.Aside, pick.Second }.Any(words => words != null && words.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private Vector2 Draw(float down)
        {
            float inner = _width - 2f * Edge, y = Edge + Above;
            if (_search != null)
            {
                _search.LayOut(new TacSimKitFieldLook { IsSearch = true, Height = SearchHeight, Hint = _hint, Words = _typed, OnEdit = Find }, _width - 2f * (Edge + Pad));
                _search.Root.anchoredPosition = new Vector2(Edge + Pad, -Edge - Pad);
            }
            foreach (var group in _groups)
                foreach (var pick in group.Rows) Write(pick);
            bool isTall = _groups.Any(group => group.Rows.Any(pick => !string.IsNullOrEmpty(pick.Second) || !HasRoom(pick, inner)));
            RowHeight = isTall ? Tall : Low;

            _shown.Clear();
            float at = 0f;
            int heads = 0;
            foreach (var group in _groups)
            {
                var rows = group.Rows.Where(Matches).ToList();
                if (rows.Count == 0) continue;
                if (!string.IsNullOrEmpty(group.Head)) at += LayHead(heads++, group, at, inner);
                foreach (var pick in rows)
                {
                    at += Lay(pick, at, inner, isTall);
                    _shown.Add(pick.Id);
                }
            }
            for (int i = heads; i < _heads.Count; i++) TacSimKitWords.Switch(_heads[i].Fill, false);
            foreach (var row in _rows) TacSimKitWords.Switch(row.Value.Button.Root, _shown.Contains(row.Key));
            bool none = _shown.Count == 0;
            TacSimKitWords.Switch(_nothing, none);
            _nothing.text = none ? Nothing : string.Empty;
            TacSimPanelColumn.Stand(_nothing.rectTransform, HeadAt, 8f, inner - 2f * HeadAt, NameLine);
            if (none) at = NameLine + 16f;

            float room = Mathf.Min(at, _most);
            TacSimPanelColumn.Stand(_view, Edge, y, inner, room);
            _content.sizeDelta = new Vector2(inner, at);
            ScrollTo(down);
            var size = new Vector2(_width, y + room + Edge);
            TacSimPanelColumn.Stand(_sheet.Panel, 0f, 0f, size.x, size.y);
            Root.sizeDelta = size;
            return size;
        }

        private void ScrollTo(float down) => TacSimKitScroll.ScrollTo(_scroll, down, _content.sizeDelta.y, _view.sizeDelta.y);

        private float LayHead(int at, TacSimKitPickGroup group, float y, float inner)
        {
            if (at == _heads.Count)
            {
                var fill = TacSimBarParts.Box(_content, $"{_name}_Head").gameObject.AddComponent<Image>();
                fill.color = TacSimPalette.Raised(0.07f);
                fill.raycastTarget = false;
                _heads.Add(new Head { Fill = fill, Words = Word(fill.transform, 11, TacSimFace.Label, TacSimPalette.TextMuted, TextAnchor.MiddleLeft), Aside = Word(fill.transform, 12, TacSimFace.Body, TacSimPalette.TextMuted, TextAnchor.MiddleLeft) });
            }
            var head = _heads[at];
            TacSimKitWords.Switch(head.Fill, true);
            TacSimPanelColumn.Stand(head.Fill.rectTransform, 0f, y, inner, GroupHeight);
            head.Words.text = group.Head.ToUpperInvariant();
            head.Aside.text = group.Aside ?? string.Empty;
            float wide = WidthOf(head.Words);
            TacSimPanelColumn.Stand(head.Words.rectTransform, HeadAt, 0f, wide, GroupHeight);
            TacSimPanelColumn.Stand(head.Aside.rectTransform, HeadAt + wide + 8f, 0f, WidthOf(head.Aside), GroupHeight);
            return GroupHeight;
        }

        private void Write(TacSimKitPick pick)
        {
            if (!_rows.TryGetValue(pick.Id, out var row)) _rows.Add(pick.Id, row = Make(pick.Id));
            bool off = !string.IsNullOrEmpty(pick.WhyOff), on = pick.Id == _on, strong = on || pick.IsOfQuest || !string.IsNullOrEmpty(pick.Second);
            if (row.Button.Off != off) row.Button.Off = off;
            if (row.Button.IsOn != on) row.Button.IsOn = on;
            TacSimFonts.Wear(row.Button.Word, strong ? TacSimFace.Strong : TacSimFace.Body);
            row.Button.Word.text = pick.Words ?? string.Empty;
            string figure = off ? pick.WhyOff : pick.Figure ?? pick.Word ?? string.Empty;
            row.Figure.text = figure;
            TacSimFonts.Wear(row.Figure, !off && pick.Figure != null ? TacSimFace.Number : TacSimFace.Body);
            row.Figure.color = off ? TacSimPalette.TextOff : InkOf(pick.Ink);
            TacSimKitWords.Switch(row.Mark, on);
            TacSimKitWords.Switch(row.Diamond, pick.IsOfQuest);
        }

        private static Color InkOf(TacSimKitInk ink)
        {
            switch (ink)
            {
                case TacSimKitInk.Gain: return TacSimPalette.Green;
                case TacSimKitInk.Loss: return TacSimPalette.Red;
                case TacSimKitInk.Quest: return TacSimPalette.Amber;
                case TacSimKitInk.Plain: return TacSimPalette.Text;
                case TacSimKitInk.Second: return TacSimPalette.TextSecondary;
                default: return TacSimPalette.TextMuted;
            }
        }

        private float LeftOf(TacSimKitPick pick) => Names + (pick.IsOfQuest ? Diamond + DiamondGap : 0f);

        /// <summary>Whether the quiet words have room behind the name of this row.</summary>
        private bool HasRoom(TacSimKitPick pick, float inner)
        {
            if (string.IsNullOrEmpty(pick.Aside)) return true;
            var row = _rows[pick.Id];
            row.Aside.text = pick.Aside;
            float figure = WidthOf(row.Figure);
            return LeftOf(pick) + row.Button.WordWidth + AsideGap + WidthOf(row.Aside) + (figure > 0f ? FigureGap + figure : 0f) + Right <= inner;
        }

        /// <returns>Its height. A row with no second line is low, also in a list where others have one.</returns>
        private float Lay(TacSimKitPick pick, float y, float inner, bool isTall)
        {
            var row = _rows[pick.Id];
            row.Top = y;
            float left = LeftOf(pick), figure = WidthOf(row.Figure), name = row.Button.WordWidth;
            string under = isTall ? string.Join(" · ", new[] { pick.Aside, pick.Second }.Where(words => !string.IsNullOrEmpty(words))) : string.Empty;
            bool two = under.Length > 0, beside = !isTall && !string.IsNullOrEmpty(pick.Aside);
            float high = row.High = two ? Tall : Low;
            TacSimPanelColumn.Stand(row.Button.Root, 0f, y, inner, high);
            float top = Mathf.Floor((high - NameLine - (two ? SmallLine : 0f)) / 2f);
            TacSimPanelColumn.Stand(row.Button.Word.rectTransform, left, top, name, NameLine);
            TacSimKitWords.Switch(row.Aside, beside);
            if (beside)
            {
                row.Aside.text = pick.Aside;
                TacSimPanelColumn.Stand(row.Aside.rectTransform, left + name + AsideGap, 0f, WidthOf(row.Aside), high);
            }
            TacSimKitWords.Switch(row.Second, two);
            row.Second.text = under;
            TacSimPanelColumn.Stand(row.Second.rectTransform, left, top + NameLine, Mathf.Max(0f, inner - left - Right), SmallLine);
            // In the middle of the row, or beside the name alone when the line under it goes on below the figure.
            bool isAbove = two && figure > 0f && left + WidthOf(row.Second) + AsideGap > inner - Right - figure;
            TacSimPanelColumn.Stand(row.Figure.rectTransform, inner - Right - figure, isAbove ? top : 0f, figure, isAbove ? NameLine : high);
            TacSimPanelColumn.Stand(row.Mark.rectTransform, CheckAt - 1f, Mathf.Floor((high - Check) / 2f), Check, Check);
            TacSimPanelColumn.Stand(row.Diamond.rectTransform, Names, top + Mathf.Floor((NameLine - Diamond) / 2f), Diamond, Diamond);
            return high;
        }

        private Row Make(string id)
        {
            var button = new TacSimLogButton(_content, $"{_name}_{id}", _font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Row, 1f, TextAnchor.UpperLeft);
            TacSimKitWords.OpenLines(button.Word);
            button.Button.onClick.AddListener(() =>
            {
                Leave();
                _pick?.Invoke(id);
            });
            var diamond = TacSimBarParts.Box(button.Root, "Diamond").gameObject.AddComponent<Image>();
            diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            diamond.color = TacSimPalette.Amber;
            diamond.raycastTarget = false;
            return new Row
            {
                Button = button, Diamond = diamond,
                Aside = Word(button.Root, 12, TacSimFace.Body, TacSimPalette.TextMuted, TextAnchor.MiddleLeft), Second = Word(button.Root, 12, TacSimFace.Body, TacSimPalette.TextMuted),
                Figure = Word(button.Root, 12, TacSimFace.Number, TacSimPalette.TextMuted, TextAnchor.MiddleLeft), Mark = TacSimPanelShapes.Put(button.Root, TacSimPanelShape.Check, Check, TacSimPalette.Cyan),
            };
        }

        /// <summary>The words on it, a line each: the heads, and each row with what stands at its right. The picked one has a check before it. Empty while it is closed.</summary>
        internal string Shown
        {
            get
            {
                if (!IsOpen) return string.Empty;
                var lines = new List<string>();
                foreach (var group in _groups)
                {
                    var rows = group.Rows.Where(pick => _shown.Contains(pick.Id)).ToList();
                    if (rows.Count == 0) continue;
                    if (!string.IsNullOrEmpty(group.Head)) lines.Add(string.IsNullOrEmpty(group.Aside) ? group.Head : $"{group.Head} · {group.Aside}");
                    foreach (var pick in rows)
                    {
                        var row = _rows[pick.Id];
                        string aside = row.Aside.gameObject.activeSelf ? row.Aside.text : row.Second.gameObject.activeSelf ? row.Second.text : string.Empty;
                        lines.Add($"{(pick.Id == _on ? "✓ " : string.Empty)}{(pick.IsOfQuest ? "◆ " : string.Empty)}{string.Join(" | ", new[] { row.Button.Word.text, aside, row.Figure.text }.Where(words => words.Length > 0))}");
                    }
                }
                return lines.Count > 0 ? string.Join("\n", lines) : Nothing;
            }
        }
    }
}
