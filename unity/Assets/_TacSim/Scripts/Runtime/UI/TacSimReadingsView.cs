using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What was read around the rig: a tab for each ore, a row for each pocket and each field with its way there, and what the signs mean. Under the pointer a row and
    /// its mark on the map light up together. The rows scroll between the tabs and the legend.
    /// </summary>
    internal sealed class TacSimReadingsView : ITacSimGroundCard
    {
        internal const string Name = "GroundReadings", TabsName = "GroundOre", RowName = "Reading_", ActName = "ReadingAct_";
        internal const float RowHigh = 30f;
        private const int LeastRows = 4;
        private const float Head = 30f, TabsTop = 37f, TabsSide = 12f, RowsTop = TabsTop + TacSimKitSegments.Height + 6f, Side = 14f, TextLine = 18f, Small = 16f;
        private const float MarkAt = 20f, NameAt = 36f, NameWide = 46f, Gap = 6f, End = 14f, Legend = 26f, LegendGap = 15f, MarkRoom = 16f, UnderNotes = 6f;

        private sealed class View
        {
            internal RectTransform Root;
            internal Image Fill;
            internal Text Target, Words, Far;
            internal TacSimKitButton Act;
            internal TacSimReadings.Row Row;
            internal float Top, High;
            /// <summary>It is drawn in this turn.</summary>
            internal bool IsIn;
        }

        private readonly TacSimGround _ground;
        private readonly Font _font;
        private readonly RectTransform _root, _view, _content, _under;
        private readonly CanvasGroup _fade;
        private readonly ScrollRect _scroll;
        private readonly Text _head, _asking;
        private readonly Image _rule, _footRule;
        private readonly TacSimKitSegments _tabs;
        private readonly TacSimChartLines _marks, _legendMarks;
        private readonly TacSimPagePen _empty, _foot;
        private readonly Dictionary<string, View> _views = new Dictionary<string, View>();
        private readonly List<string> _tabsSaid = new List<string>();
        private TacSimReadings _list;
        private float _whole, _footHigh, _seen;
        private string _overRow, _led;

        internal TacSimReadingsView(TacSimGround ground, Font font)
        {
            (_ground, _font) = (ground, font);
            _root = TacSimLogPanel.Framed(ground.Into(TacSimGroundPlace.Readings), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _head = Word(_root, 11, TacSimPalette.TextMuted, TacSimFace.Label);
            _asking = Word(_root, 12, TacSimPalette.TextMuted, TacSimFace.Body, TextAnchor.MiddleRight);
            _asking.text = TacSimReadings.Asking;
            (_rule, _footRule) = (Box(_root, "Rule", TacSimPalette.Hairline), Box(_root, "FootRule", TacSimPalette.Hairline));
            _tabs = new TacSimKitSegments(_root, TabsName, font, family =>
            {
                if (family != _ground.Tab) _ground.PickTab(family);
                _ground.Touch();
            }, shares: true);
            _view = TacSimBarParts.Box(_root, "ReadingsView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "ReadingsRows");
            _fade = _content.gameObject.AddComponent<CanvasGroup>();
            _scroll = TacSimKitScroll.Make(_view, _content);
            _empty = new TacSimPagePen(_content, font);
            _marks = TacSimChartLines.Make(_content, "ReadingsMarks");
            _under = TacSimKitChoices.Root(_root, "ReadingsFoot");
            _legendMarks = TacSimChartLines.Make(_under, "ReadingsLegend");
            _foot = new TacSimPagePen(_under, font);
            ground.OnPointed += Light;
            TacSimKitWords.Switch(_root, false);
        }

        private Text Word(Transform on, int size, Color ink, TacSimFace face, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
            TacSimFonts.Wear(text, face);
            return text;
        }

        private static Image Box(Transform on, string name, Color ink)
        {
            var image = TacSimBarParts.Box(on, name).gameObject.AddComponent<Image>();
            (image.color, image.raycastTarget) = (ink, false);
            return image;
        }

        private static float WidthOf(Text text) => text.text.Length == 0 ? 0f : Mathf.Ceil(text.preferredWidth);

        // ---- How high it is ----------------------------------------------------------------------------------

        public bool Grows => true;

        public float High(float width)
        {
            _list = TacSimReadings.Of(_ground);
            if (_list == null) return 0f;
            WriteRows(width);
            _footHigh = WriteFoot(width);
            return RowsTop + _whole + _footHigh;
        }

        public float Least(float width) => _list == null ? 0f : RowsTop + Mathf.Min(_whole, _list.Rows.Count == 0 ? _whole : LeastRows * RowHigh) + _footHigh;

        // ---- The rows ----------------------------------------------------------------------------------------

        private void WriteRows(float width)
        {
            var wanted = new HashSet<string>(_list.Rows.Select(row => row.Target));
            foreach (var view in _views.Values) view.IsIn = wanted.Contains(view.Row.Target);
            float y = 0f;
            foreach (var row in _list.Rows)
            {
                var view = ViewOf(row.Target);
                (view.IsIn, view.Row, view.Top) = (true, row, y);
                TacSimKitWords.Switch(view.Root, true);
                view.High = Write(view, width);
                TacSimKitWords.Stand(view.Root, 0f, y, width, view.High);
                y += view.High;
            }
            foreach (var view in _views.Values.Where(view => !view.IsIn)) TacSimKitWords.Switch(view.Root, false);
            _empty.Begin();
            if (_list.Empty.Count > 0) y += 4f;
            foreach (string line in _list.Empty) y += _empty.Text(line, Side, y, width - 2f * Side, ink: TacSimPalette.TextSecondary) + 4f;
            _empty.End();
            _whole = y;
            Light();
        }

        private View ViewOf(string target)
        {
            if (_views.TryGetValue(target, out var view)) return view;
            // A row that is not in the list any more is used again, so that a long day on the ground does not pile them up.
            string spare = _views.FirstOrDefault(one => !one.Value.IsIn).Key;
            if (spare != null)
            {
                view = _views[spare];
                if (_overRow == spare) PointAt(spare, false);
                _views.Remove(spare);
                _views.Add(target, view);
                (view.Root.name, view.Act.Button.name) = (RowName + target, ActName + target);
                return view;
            }
            view = new View { Root = TacSimKitChoices.Root(_content, RowName + target) };
            view.Fill = view.Root.gameObject.AddComponent<Image>();
            view.Fill.color = TacSimBarParts.Clear;
            view.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) => PointAt(view.Row.Target, over);
            view.Target = Word(view.Root, 13, TacSimPalette.Text, TacSimFace.Strong, TextAnchor.UpperLeft);
            TacSimKitWords.OpenLines(view.Target);
            view.Words = Word(view.Root, 13, TacSimPalette.Text, TacSimFace.Body, TextAnchor.UpperLeft);
            view.Words.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(view.Words);
            view.Far = Word(view.Root, 12, TacSimPalette.TextMuted, TacSimFace.Body, TextAnchor.MiddleRight);
            view.Act = new TacSimKitButton(view.Root, ActName + target, _font, _ground.Acts, TacSimKitButton.InTable, ownLine: false, listens: false) { Fills = true };
            _views.Add(target, view);
            // The marks lie over the fill of each row.
            _marks.transform.SetAsLastSibling();
            return view;
        }

        /// <returns>Its height: words without room on one line take two, so that none is cut.</returns>
        private float Write(View view, float width)
        {
            var row = view.Row;
            var ink = row.IsWorkedOut ? TacSimPalette.TextOff : TacSimPalette.Text;
            (view.Target.text, view.Target.color) = (row.Target, ink);
            (view.Far.text, view.Far.color) = (row.Far, row.IsWorkedOut ? TacSimPalette.TextOff : TacSimPalette.TextMuted);
            (view.Words.text, view.Words.color) = (row.Words, ink);
            float right = width - End, button = row.Act == null ? 0f : view.Act.WidthFor(row.Act);
            view.Act.Show(row.Act, button);
            if (row.Act != null) right -= button + Gap + 2f;
            float far = WidthOf(view.Far), name = Mathf.Max(NameWide, WidthOf(view.Target) + Gap), left = NameAt + name;
            float room = Mathf.Max(40f, right - far - (far > 0f ? Gap : 0f) - left);
            int lines = TacSimKitWords.Lines(view.Words, row.Words, room);
            float high = RowHigh + (lines - 1) * Small;
            TacSimKitWords.Stand(view.Target.rectTransform, NameAt, (high - TextLine) / 2f, name, TextLine);
            TacSimKitWords.Stand(view.Far.rectTransform, right - far, 0f, far, high);
            TacSimKitWords.Stand(view.Words.rectTransform, left, (high - lines * TextLine) / 2f, room, lines * TextLine);
            if (row.Act != null) view.Act.Root.anchoredPosition = new Vector2(width - End - button, -(high - TacSimKitButton.InTable) / 2f);
            return high;
        }

        // ---- Under the pointer -------------------------------------------------------------------------------

        private void PointAt(string target, bool over)
        {
            if (over)
            {
                _overRow = target;
                _ground.Point(target);
                return;
            }
            if (_overRow != target) return;
            _overRow = null;
            if (_ground.PointedAt == target) _ground.Point(null);
        }

        /// <summary>The row of what is pointed at, here or on the map, is brighter. One that the map points at comes into sight.</summary>
        private void Light()
        {
            foreach (var view in _views.Values.Where(view => view.IsIn))
            {
                bool isLit = _ground.PointedAt == view.Row.Target;
                var fill = view.Row.IsHere ? TacSimPalette.SelectedFill : isLit ? TacSimPalette.Raised(0.10f) : TacSimBarParts.Clear;
                if (view.Row.IsHere && isLit) fill = TacSimPalette.Mix(TacSimPalette.Text, 0.10f, fill);
                if (!view.Fill.color.Equals(fill)) view.Fill.color = fill;
                if (isLit && _overRow == null) Shows(view);
            }
        }

        private void Shows(View view)
        {
            if (_seen <= 0f) return;
            float at = _content.anchoredPosition.y;
            if (view.Top < at) TacSimKitScroll.ScrollTo(_scroll, view.Top, _whole, _seen);
            else if (view.Top + view.High > at + _seen) TacSimKitScroll.ScrollTo(_scroll, view.Top + view.High - _seen, _whole, _seen);
        }

        // ---- The foot ----------------------------------------------------------------------------------------

        /// <summary>Each sign that stands in the rows with its word, and beside them or under them what the server says of others on the ground.</summary>
        private float WriteFoot(float width)
        {
            _foot.Begin();
            var signs = _list.Signs.Select(sign => (Mark: new TacSimGroundMark(sign), Word: TacSimGroundMarks.WordOf(sign))).ToList();
            if (_list.HasHole) signs.Add((new TacSimGroundMark(TacSimGroundSign.Faint, isHole: true), TacSimGroundMarks.HoleWord));
            var lines = new List<TacSimChartLines.Line>();
            float x = Side, y = signs.Count > 0 ? Legend : UnderNotes;
            foreach (var (mark, word) in signs)
            {
                TacSimGroundMarks.Draw(lines, new Vector2(x + TacSimGroundMarks.Radius, Legend / 2f), mark, TacSimPalette.TextSecondary);
                x += MarkRoom;
                float wide = _foot.WidthOf(word, 12);
                _foot.Text(word, x, (Legend - Small) / 2f, wide + 2f, 12, ink: TacSimPalette.TextMuted, line: Small);
                x += wide + LegendGap;
            }
            _legendMarks.Show(lines);
            for (int i = 0; i < _list.Notes.Count; i++)
            {
                string note = _list.Notes[i];
                if (i == 0 && signs.Count > 0 && x + _foot.WidthOf(note, 12) <= width - Side) _foot.Text(note, 0f, (Legend - Small) / 2f, 0f, 12, ink: TacSimPalette.TextMuted, line: Small, rightEnd: width - Side);
                else y += _foot.Text(note, Side, y, width - 2f * Side, 12, ink: TacSimPalette.TextMuted, line: Small);
            }
            _foot.End();
            return signs.Count == 0 && _list.Notes.Count == 0 ? 0f : y > Legend || signs.Count == 0 ? y + UnderNotes : y;
        }

        // ---- All of it ---------------------------------------------------------------------------------------

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            _head.text = _list.Head.ToUpperInvariant();
            TacSimKitWords.Stand(_head.rectTransform, Side, (Head - TextLine) / 2f, at.width - 2f * Side, TextLine);
            TacSimKitWords.Switch(_asking, _list.IsAsking);
            TacSimKitWords.Stand(_asking.rectTransform, at.width - Side - 60f, (Head - TextLine) / 2f, 60f, TextLine);
            TacSimKitWords.Stand(_rule.rectTransform, 1f, Head, at.width - 2f, 1f);
            var tabs = TacSimReadings.Tabs(_ground);
            TacSimKitWords.Switch(_tabs.Root, tabs.Length > 0);
            _tabs.Show(tabs, _ground.Tab);
            _tabs.LayOut(TabsSide, TabsTop, at.width - 2f * TabsSide, TacSimKitSegments.Height);
            _tabsSaid.Clear();
            _tabsSaid.AddRange(tabs.Select(tab => $"{tab.Words}{(tab.IsOfQuest ? " ◆" : string.Empty)}{(tab.Id == _ground.Tab ? " (picked)" : string.Empty)}"));

            _seen = Mathf.Max(0f, at.height - RowsTop - _footHigh);
            TacSimKitWords.Stand(_view, 1f, RowsTop, at.width - 2f, _seen);
            _fade.alpha = _list.IsOld ? TacSimKitRows.OldAlpha : 1f;
            var marks = new List<TacSimChartLines.Line>();
            foreach (var view in _views.Values.Where(view => view.IsIn))
                TacSimGroundMarks.Draw(marks, new Vector2(MarkAt, view.Top + view.High / 2f), view.Row.Mark, TacSimGroundMarks.InkOf(view.Row.Mark));
            _marks.Show(marks);
            TacSimKitWords.Stand((RectTransform)_marks.transform, 0f, 0f, at.width, Mathf.Max(1f, _whole));
            TacSimKitScroll.Fit(_scroll, at.width, _whole, _seen);
            Leads();

            TacSimKitWords.Switch(_footRule, _footHigh > 0f);
            TacSimKitWords.Stand(_footRule.rectTransform, 1f, at.height - _footHigh, at.width - 2f, 1f);
            TacSimKitWords.Stand(_under, 0f, at.height - _footHigh, at.width, _footHigh);
            TacSimKitWords.Stand((RectTransform)_legendMarks.transform, 0f, 0f, at.width, Mathf.Max(1f, _footHigh));
        }

        /// <summary>The row that the next step of the quest drives to comes into sight once, when it becomes the one: no other button says the step then.</summary>
        private void Leads()
        {
            var led = _views.Values.FirstOrDefault(view => view.IsIn && view.Row.Act?.IsOfQuest == true);
            string now = led == null ? null : $"{_ground.Slot} {led.Row.Target}";
            if (now != null && now != _led) Shows(led);
            _led = now;
        }

        /// <summary>What a row reads, for the tests.</summary>
        internal TacSimKitButton ActOf(string target) => _views.TryGetValue(target, out var view) && view.IsIn && view.Row.Act != null ? view.Act : null;
        internal (float Top, float High, float Down, float Seen) PlaceOf(string target) => (_views[target].Top, _views[target].High, _content.anchoredPosition.y, _seen);
        internal Color FillOf(string target) => _views[target].Fill.color;
        internal void PointForTests(string target, bool over) => PointAt(target, over);

        public void SetShown(bool on)
        {
            TacSimKitWords.Switch(_root, on);
            if (!on && _overRow != null) PointAt(_overRow, false);
        }

        public void Follow() { }
        public bool Leaves() => false;

        public void Reset()
        {
            (_list, _overRow, _led) = (null, null, null);
            _content.anchoredPosition = Vector2.zero;
        }

        public string Words => _list == null ? string.Empty : string.Join("\n", new[] { _list.Head + (_list.IsAsking ? $" | {TacSimReadings.Asking}" : string.Empty), string.Join(" ", _tabsSaid) }
            .Concat(_list.Rows.Select(row => string.Join(" | ", new[] { row.Target, row.Words, row.Far, ActWords(row) }.Where(words => words.Length > 0))))
            .Concat(_empty.Says).Concat(_foot.Says).Where(words => words.Length > 0));

        private string ActWords(TacSimReadings.Row row) =>
            row.Act == null ? string.Empty : $"[{(row.Act.IsOfQuest ? "◆ " : string.Empty)}{_views[row.Target].Act.Says}]{(_views[row.Target].Act.State == TacSimKitState.Off ? " (off)" : string.Empty)}";
    }
}
