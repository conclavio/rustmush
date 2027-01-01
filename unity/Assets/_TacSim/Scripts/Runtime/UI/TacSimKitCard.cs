using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>Where a card stands: in the solar chart, or beside a page of a window, where its head is lower and its foot has one act over the whole width.</summary>
    internal enum TacSimKitCardLook { Chart, Page }

    /// <summary>A name at the left with its figure at the right end, or a line between two blocks of them.</summary>
    internal readonly struct TacSimKitValue
    {
        internal readonly string Name, Value;
        internal readonly TacSimKitInk Ink;
        /// <summary>The value is words, and not a figure: it has their face, and wraps where it has to.</summary>
        internal readonly bool IsWords;

        internal TacSimKitValue(string name, string value, TacSimKitInk ink = TacSimKitInk.Plain, bool isWords = false) => (Name, Value, Ink, IsWords) = (name ?? string.Empty, value ?? string.Empty, ink, isWords);

        /// <summary>A line, with more air than between two rows.</summary>
        internal static TacSimKitValue Line => default;
        internal bool IsLine => Name == null;
    }

    /// <summary>A row of <see cref="TacSimKitCard.Grid"/>: words, and a figure for each column behind them. One that is null is for nothing there, and reads `–`.</summary>
    internal readonly struct TacSimKitGridRow
    {
        internal readonly string Words;
        internal readonly string[] Figures;
        internal TacSimKitGridRow(string words, params string[] figures) => (Words, Figures) = (words ?? string.Empty, figures);
    }

    /// <summary>
    /// The frame of a card (boards C and B): a head that stands, a middle that scrolls, and a foot that stands with the reasons over its
    /// buttons. Its owner writes all of it anew at each draw, between <see cref="Begin"/> and <see cref="End"/>, and only then is it laid out. The
    /// objects are kept and used again, a button by the id of its act, so that it stays the same one under the mouse.
    /// </summary>
    internal sealed class TacSimKitCard
    {
        /// <summary>
        /// The least height of the card, what is between it and the table over it, and the least that its middle keeps. With two reasons of two
        /// lines in the foot the whole launch window is still in sight then.
        /// </summary>
        internal const float Least = 371f, Gap = 10f, LeastMiddle = 72f;

        private const float KickerTop = 17f, LineTop = 61f, HeadHeight = 87f, WithoutLine = 19f, PageHead = 71f, TitleLine = 24f, UnderKicker = 19f, Diamond = TacSimKitTable.DiamondSize, DiamondGap = 7f;
        private const float Between = 8f, Inset = 11f, Row = 18f, Word = 17f, SmallLine = 16f, WindowRow = 20f, NameGap = 9f, LabelWide = 62f;
        private const float FootPad = 10f, FootGap = 9f, FootEnd = 12f, ButtonGap = 8f, LinkGap = 12f, Rule = 2f;
        /// <summary>Of a page: over the first part of the foot, between two, and from the edge of the card to the last.</summary>
        private const float PagePad = 12f, PageGap = 9f, PageEnd = 15f, ValueGap = 5f, LineAir = 3f;
        /// <summary>How far a button can be from where it was and still be under the same mouse.</summary>
        private const float Moved = 0.5f, Wider = 6f;

        /// <summary>
        /// How a table and the card under it share the room: the table gets what it needs, and at most what the card does not. What the table does
        /// not need goes to the card. So no pick moves a row, and in a higher window the rows gain.
        /// </summary>
        internal static (float Table, float Card) Share(float room, float tableNeeds)
        {
            float table = Mathf.Clamp(tableNeeds, 0f, Mathf.Max(0f, room - Gap - Least));
            return (table, Mathf.Max(0f, room - Gap - table));
        }

        /// <summary>Objects of one kind, given out in order at each draw. What a draw does not use is taken off the screen at its end.</summary>
        private sealed class Pool<T>
        {
            private readonly Func<T> _make;
            private readonly Func<T, Component> _of;
            private readonly List<T> _all = new List<T>();
            private int _used;

            internal Pool(Func<T> make, Func<T, Component> of) => (_make, _of) = (make, of);

            internal void Begin() => _used = 0;

            internal T Next()
            {
                if (_used == _all.Count) _all.Add(_make());
                var one = _all[_used++];
                TacSimKitWords.Switch(_of(one), true);
                return one;
            }

            internal void End()
            {
                for (int i = _used; i < _all.Count; i++) TacSimKitWords.Switch(_of(_all[i]), false);
            }
        }

        /// <summary>Words with a line under them that open something. The whole of it takes the mouse, and not only its letters.</summary>
        private sealed class Link
        {
            internal const string Name = "CardLink";
            internal readonly RectTransform Root;
            private readonly Text _text;
            private readonly Image _line;
            private Action _open;

            internal Link(Transform parent, Font font, TacSimKitDesk desk)
            {
                Root = TacSimBarParts.Box(parent, Name);
                var fill = Root.gameObject.AddComponent<Image>();
                fill.color = TacSimBarParts.Clear;
                var button = Root.gameObject.AddComponent<Button>();
                button.targetGraphic = fill;
                button.onClick.AddListener(() =>
                {
                    // As the desk holds an act: something else can lie under the mouse since a moment.
                    if (!desk.IsHeld) _open?.Invoke();
                });
                _text = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Cyan);
                TacSimKitWords.OpenLines(_text);
                _line = Box(Root, "Underline", TacSimPalette.Cyan);
                Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) =>
                {
                    _text.color = over ? TacSimPalette.CyanLight : TacSimPalette.Cyan;
                    _line.color = _text.color;
                };
            }

            internal float Write(string words, Action open)
            {
                _open = open;
                if (_text.text != words) _text.text = words;
                return WidthOf(_text);
            }

            internal void Stand(float x, float y, float wide)
            {
                TacSimPanelColumn.Stand(Root, x, y, wide, Word);
                TacSimPanelColumn.Stand(_text.rectTransform, 0f, 0f, wide, Word);
                TacSimPanelColumn.Stand(_line.rectTransform, 0f, Word - 2f, wide, 1f);
            }
        }

        private sealed class FootNow
        {
            public string Verdict;
            public TacSimAct Main, LeftHalf, RightHalf;
            public bool IsPage;
            public IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> Why = Array.Empty<(string, TacSimKitLine.Tone)>();
            public Func<TacSimAct, string> Then;
            public TacSimAct[] Left = Array.Empty<TacSimAct>(), Right = Array.Empty<TacSimAct>();
            public string Under;
            public (string Words, Action Open)? Link;
        }

        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly RectTransform _view, _content, _foot;
        private CanvasGroup _fade;
        private readonly ScrollRect _scroll;
        private readonly Text _kicker, _title, _headLine, _under;
        private readonly Image _diamond, _headRule, _footRule;
        private readonly Pool<Text> _texts;
        private readonly Pool<Image> _boxes;
        private readonly Pool<TacSimKitLine> _lines, _footLines;
        private readonly Pool<Link> _links;
        private readonly Pool<TacSimKitBar> _bars;
        private readonly Link _footLink;
        private readonly TacSimKitVerdict _verdict;
        private readonly TacSimKitCardLook _look;
        private readonly float Pad, MiddlePad, TitleTop;
        private readonly Dictionary<string, TacSimKitButton> _buttons = new Dictionary<string, TacSimKitButton>();

        /// <summary>What goes into the middle: it lays itself out from this height on, and says how high it is.</summary>
        private readonly List<Func<float, float>> _middle = new List<Func<float, float>>();
        /// <summary>What stands before each of them.</summary>
        private readonly List<float> _before = new List<float>();
        private readonly List<string> _says = new List<string>();
        private readonly List<string> _footSays = new List<string>();
        private FootNow _footNow;
        private RectTransform _underBox;
        private (float High, Action<RectTransform, float> Put)? _underNow;
        private string _key, _drawnKey;
        private (string Kicker, string IfRoom, TacSimKitInk Ink, string Title, string Line, bool IsOfQuest) _head;
        private float _wide;
        /// <summary>The rule of a figure that is short, from which the bar under it goes on, and where it begins.</summary>
        private (Image Rule, float Top)? _short;
        private Dictionary<string, Rect> _places = new Dictionary<string, Rect>(), _placesBefore = new Dictionary<string, Rect>();

        private bool IsPage => _look == TacSimKitCardLook.Page;

        /// <param name="name">Its name in the scene. Each button has the id of its act there.</param>
        internal TacSimKitCard(RectTransform into, string name, Font font, TacSimKitDesk desk, TacSimKitCardLook look = TacSimKitCardLook.Chart)
        {
            _look = look;
            (Pad, MiddlePad, TitleTop) = IsPage ? (16f, 12f, KickerTop + UnderKicker) : (15f, 10f, 32f);
            _font = font;
            _desk = desk;
            Root = TacSimLogPanel.Framed(into, name, 5f, TacSimPalette.Raised(0.07f), IsPage ? TacSimPalette.Hairline : TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.50f));
            _kicker = Words(Root, 11, TacSimFace.Label, TacSimPalette.Cyan);
            _title = Words(Root, 20, TacSimFace.Title, TacSimPalette.Text);
            _headLine = Words(Root, 12, TacSimFace.Body, TacSimPalette.TextMuted);
            _diamond = Box(Root, "Diamond", TacSimPalette.Amber);
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _headRule = TacSimPanelColumn.Hairline(Root);

            _view = TacSimBarParts.Box(Root, "CardMiddle");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            // A figure that changes draws this canvas again, and not all of the HUD.
            _view.gameObject.AddComponent<Canvas>().vertexColorAlwaysGammaSpace = true;
            _view.gameObject.AddComponent<GraphicRaycaster>();
            _content = TacSimBarParts.Box(_view, "CardContent");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);

            _foot = TacSimBarParts.Box(Root, "CardFoot");
            _footRule = TacSimPanelColumn.Hairline(_foot);
            _under = Words(_foot, 13, TacSimFace.Body, IsPage ? TacSimPalette.TextMuted : TacSimPalette.TextOverWorld);
            if (IsPage) _under.horizontalOverflow = HorizontalWrapMode.Wrap;
            _footLink = new Link(_foot, font, desk);
            _verdict = new TacSimKitVerdict(_foot, font);

            _texts = new Pool<Text>(() => Words(_content, 13, TacSimFace.Body, TacSimPalette.Text), one => one);
            _boxes = new Pool<Image>(() => Box(_content, "Mark", TacSimPalette.Red), one => one);
            _lines = new Pool<TacSimKitLine>(() => new TacSimKitLine(_content, font), one => one.Root);
            _footLines = new Pool<TacSimKitLine>(() => new TacSimKitLine(_foot, font), one => one.Root);
            _links = new Pool<Link>(() => new Link(_content, font, desk), one => one.Root);
            _bars = new Pool<TacSimKitBar>(() => new TacSimKitBar(_content, font), one => one.Root);
        }

        internal RectTransform Root { get; }

        /// <summary>How far down the middle is scrolled, how high all is that stands in it, and how much of it can be seen.</summary>
        internal float Down => _content.anchoredPosition.y;
        internal float MiddleHeight { get; private set; }
        internal float MiddleRoom { get; private set; }

        /// <summary>The button of the act with this id, or null when the card has none now.</summary>
        internal TacSimKitButton ButtonOf(string id) => _buttons.TryGetValue(id, out var button) && button.Id != null ? button : null;

        /// <summary>The link with these words, or null.</summary>
        internal Button LinkOf(string words) =>
            Root.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == Link.Name && button.GetComponentInChildren<Text>().text == words);

        /// <summary>All words on it, a line each: the head, the middle, the reasons or the deed, the buttons, and what stands under them.</summary>
        internal string Shown => string.Join("\n", _says.Concat(_footSays).Where(line => line.Length > 0));

        private Text Words(Transform on, int size, TacSimFace face, Color ink)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.UpperLeft, ink);
            TacSimFonts.Wear(text, face);
            TacSimKitWords.OpenLines(text);
            return text;
        }

        private static Image Box(Transform on, string name, Color ink)
        {
            var image = TacSimBarParts.Box(on, name).gameObject.AddComponent<Image>();
            image.color = ink;
            image.raycastTarget = false;
            return image;
        }

        private static Color InkOf(TacSimKitInk ink, Color plain)
        {
            switch (ink)
            {
                case TacSimKitInk.Quiet: return TacSimPalette.TextMuted;
                case TacSimKitInk.Second: return TacSimPalette.TextSecondary;
                case TacSimKitInk.Gain: return TacSimPalette.Green;
                case TacSimKitInk.Loss: return TacSimPalette.Red;
                case TacSimKitInk.Quest: return TacSimPalette.Amber;
                default: return plain;
            }
        }

        // ---- What its owner writes ------------------------------------------------------------------------------

        /// <summary>Begins a draw. With another key the middle begins at its top. With the same it stays where the player reads.</summary>
        internal void Begin(string key)
        {
            _key = key;
            _middle.Clear();
            _before.Clear();
            _says.Clear();
            _footSays.Clear();
            _footNow = null;
            _underNow = null;
            IsOld = false;
            // A card that is off the screen has none.
            _head = (string.Empty, null, TacSimKitInk.Plain, string.Empty, null, false);
        }

        /// <param name="ink">Of the kicker: plain is cyan, and quiet for a body without a port. Of the quest it is amber, and so is the title.</param>
        /// <param name="line">The distance and the signal, or null: then the head is lower. A card of a page has none.</param>
        /// <param name="ifRoom">More words of the kicker, which it has whole or not at all.</param>
        internal void Head(string kicker, TacSimKitInk ink, string title, string line, bool isOfQuest, string ifRoom = null)
        {
            _head = (kicker ?? string.Empty, ifRoom, ink, title ?? string.Empty, line, isOfQuest);
            // What the kicker says is known when it is laid out.
            _says.Add(string.Empty);
            Note(_says, isOfQuest ? $"◆ {_head.Title}" : _head.Title, IsPage ? null : line);
        }

        /// <summary>
        /// A place between the head and the middle that stands while the middle scrolls, such as for the runs of an order. Its owner puts parts of its
        /// own there: they stay from draw to draw, so a field in it keeps the keys.
        /// </summary>
        /// <param name="put">Lays out the parts: the box that they stand in, which is as wide as the card, and that width. Their air at the sides is theirs.</param>
        internal void Under(float height, Action<RectTransform, float> put) => _underNow = (height, put);

        /// <summary>
        /// What stands in the middle is out of date, such as the figures for another number of runs while the new ones are out: it is paler. Its owner says
        /// it in words too. <see cref="Begin"/> takes it back.
        /// </summary>
        internal bool IsOld
        {
            get => _fade != null && _fade.alpha < 1f;
            set
            {
                if (IsOld == value) return;
                if (_fade == null) _fade = _content.gameObject.AddComponent<CanvasGroup>();
                _fade.alpha = value ? TacSimKitRows.OldAlpha : 1f;
            }
        }

        /// <summary>The air at both sides of what stands in the card.</summary>
        internal float SidePad => Pad;

        private static void Note(List<string> into, params string[] lines) => into.AddRange(lines.Where(line => !string.IsNullOrEmpty(line)));

        private void Put(Func<float, float> lay, float before = Between)
        {
            _before.Add(_middle.Count == 0 ? 0f : before);
            _middle.Add(lay);
        }

        /// <summary>A text of the middle.</summary>
        private Text Text(string says, int size, TacSimFace face, Color ink, bool wraps = false)
        {
            var text = _texts.Next();
            if (text.fontSize != size || text is TacSimText ours && ours.Face != face)
            {
                text.fontSize = size;
                if (!TacSimFonts.Wear(text, face)) text.fontStyle = TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal;
                TacSimKitWords.OpenLines(text);
            }
            var mode = wraps ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            if (text.horizontalOverflow != mode) text.horizontalOverflow = mode;
            if (text.text != says) text.text = says;
            if (!text.color.Equals(ink)) text.color = ink;
            return text;
        }

        private static float WidthOf(Text text) => Mathf.Ceil(text.preferredWidth);

        /// <summary>A name with its figure, such as `Fuel` and `5 of 50 t · 45 t short`.</summary>
        /// <param name="aside">Behind the figure, in its own ink, such as the gain behind a sum.</param>
        /// <param name="right">A second name with its figure at the right end.</param>
        /// <param name="isShort">Something is missing: the figure is red and has a red rule at its left.</param>
        /// <param name="atRight">The figure stands at the right end, as over a bar.</param>
        internal void Figure(string name, string value, TacSimKitInk ink = TacSimKitInk.Plain, string aside = null, TacSimKitInk asideInk = TacSimKitInk.Quiet,
            (string Name, string Value)? right = null, bool isShort = false, bool atRight = false)
        {
            Note(_says, string.Join(" ", new[] { name, value, aside, right?.Name, right?.Value }.Where(part => !string.IsNullOrEmpty(part))));
            Put(y =>
            {
                float x = Pad + Inset, end = _wide - Pad;
                if (right is { } other)
                {
                    var figure = Text(other.Value ?? string.Empty, 13, TacSimFace.Number, TacSimPalette.Text);
                    float wide = WidthOf(figure);
                    TacSimPanelColumn.Stand(figure.rectTransform, end - wide, y, wide, Row);
                    end -= wide + NameGap;
                    var its = Text(other.Name ?? string.Empty, 13, TacSimFace.Body, TacSimPalette.TextMuted);
                    wide = WidthOf(its);
                    TacSimPanelColumn.Stand(its.rectTransform, end - wide, y, wide, Row);
                    end -= wide + NameGap;
                }
                var says = Text(name ?? string.Empty, 13, TacSimFace.Body, TacSimPalette.TextMuted);
                float of = WidthOf(says);
                TacSimPanelColumn.Stand(says.rectTransform, x, y, of, Row);
                x += of + NameGap;
                var ink1 = isShort ? TacSimPalette.Red : InkOf(ink, TacSimPalette.Text);
                float high = Row;
                var main = Text(value ?? string.Empty, 13, TacSimFace.Number, ink1);
                of = WidthOf(main);
                if (atRight) x = Mathf.Max(x, end - of);
                TacSimPanelColumn.Stand(main.rectTransform, x, y, of, Row);
                x += of + NameGap;
                if (!string.IsNullOrEmpty(aside))
                {
                    var beside = Text(aside, 13, TacSimFace.Number, InkOf(asideInk, TacSimPalette.Text));
                    of = WidthOf(beside);
                    // What has no room there goes under it, and nothing is cut.
                    if (x + of > end) (x, high) = (Pad + Inset, 2f * Row);
                    TacSimPanelColumn.Stand(beside.rectTransform, x, y + high - Row, of, Row);
                }
                _short = isShort ? Mark(y, high) : ((Image, float)?)null;
                return high;
            });
        }

        private (Image Rule, float Top) Mark(float y, float high)
        {
            var rule = _boxes.Next();
            rule.color = TacSimPalette.Red;
            rule.sprite = null;
            TacSimPanelColumn.Stand(rule.rectTransform, Pad, y, Rule, high);
            return (rule, y);
        }

        /// <summary>The fuel of a landing site, under its figure. The words of a short one have the same red rule.</summary>
        internal void Bar(int outT, int homeT, int keptT, int needT, int tankT, bool isShort)
        {
            int at = _says.Count;
            _says.Add(string.Empty);
            Put(y =>
            {
                var bar = _bars.Next();
                var from = _short;
                float high = bar.Show(outT, homeT, keptT, needT, tankT, _wide - 2f * Pad - Inset);
                TacSimKitWords.Stand(bar.Root, Pad + Inset, y, _wide - 2f * Pad - Inset, high);
                _says[at] = bar.Shown;
                if (isShort)
                {
                    if (from is { } begun) TacSimPanelColumn.Stand(begun.Rule.rectTransform, Pad, begun.Top, Rule, y + high - begun.Top);
                    else Mark(y, high);
                }
                return high;
            }, before: 9f);
        }

        /// <summary>Rows of a name and a figure, and lines between blocks of them. A value that has no room beside its name stands under it.</summary>
        internal void Values(params TacSimKitValue[] rows)
        {
            foreach (var row in rows)
                if (!row.IsLine) Note(_says, $"{row.Name} {row.Value}".Trim());
            Put(y =>
            {
                float at = y, end = _wide - Pad, room = end - Pad;
                for (int i = 0; i < rows.Length; i++)
                {
                    if (i > 0) at += ValueGap;
                    if (rows[i].IsLine)
                    {
                        var line = _boxes.Next();
                        line.color = TacSimPalette.Hairline;
                        line.sprite = null;
                        TacSimPanelColumn.Stand(line.rectTransform, Pad, at + LineAir, room, 1f);
                        at += 2f * LineAir + 1f;
                        continue;
                    }
                    var name = Text(rows[i].Name, 13, TacSimFace.Body, TacSimPalette.TextMuted);
                    float its = WidthOf(name);
                    TacSimPanelColumn.Stand(name.rectTransform, Pad, at, its, Row);
                    var value = Text(rows[i].Value, 13, rows[i].IsWords ? TacSimFace.Body : TacSimFace.Number, InkOf(rows[i].Ink, TacSimPalette.Text), wraps: rows[i].IsWords);
                    float wide = WidthOf(value), high = Row;
                    if (its + NameGap + wide > room)
                    {
                        at += Row;
                        if (rows[i].IsWords) high = Word * TacSimKitWords.Lines(value, rows[i].Value, room);
                    }
                    // Words that wrap get a hair more than they need, or the last one would go on a line of its own.
                    wide = Mathf.Min(wide + 1f, room);
                    TacSimPanelColumn.Stand(value.rectTransform, end - wide, at, wide, high);
                    at += high;
                }
                return at - y;
            });
        }

        /// <summary>
        /// A small table: words that wrap, and behind them columns of figures at the right, such as what an order takes, what is in the hold, and what is
        /// missing. What is missing is red together with the head of its column, so that the color is not alone.
        /// </summary>
        /// <param name="heads">Of the words, and of each column of figures.</param>
        /// <param name="lossColumn">The column of figures whose figures are red, from 0, or -1 for none.</param>
        internal void Grid(IReadOnlyList<string> heads, IReadOnlyList<TacSimKitGridRow> rows, int lossColumn = -1)
        {
            int columns = heads.Count - 1;
            string Of(TacSimKitGridRow row, int column) => row.Figures != null && column < row.Figures.Length ? row.Figures[column] : null;
            bool isShort = lossColumn >= 0 && rows.Any(row => Of(row, lossColumn) != null);
            Note(_says, string.Join(" | ", heads));
            foreach (var row in rows) Note(_says, string.Join(" | ", Enumerable.Range(0, columns).Select(column => Of(row, column) ?? NoFigure).Prepend(row.Words)));
            Put(y =>
            {
                float left = Pad + GridSide, end = _wide - Pad - GridSide;
                var wide = new float[columns];
                Text Head(int at, bool red) => Text((heads[at] ?? string.Empty).ToUpperInvariant(), 11, TacSimFace.Label, red ? TacSimPalette.Red : TacSimPalette.TextMuted);
                // A figure is never cut, so its column gets wider, and the words wrap more.
                var figures = new Text[rows.Count, columns];
                var tops = new Text[columns];
                for (int column = 0; column < columns; column++)
                {
                    tops[column] = Head(column + 1, isShort && column == lossColumn);
                    wide[column] = Mathf.Max(GridColumn, WidthOf(tops[column]) + GridGap);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        string figure = Of(rows[i], column);
                        figures[i, column] = Text(figure ?? NoFigure, 13, TacSimFace.Number, figure == null ? TacSimPalette.TextMuted : column == lossColumn ? TacSimPalette.Red : TacSimPalette.Text);
                        wide[column] = Mathf.Max(wide[column], WidthOf(figures[i, column]) + GridGap);
                    }
                }
                float room = Mathf.Max(0f, end - left - wide.Sum()), at = y;
                TacSimPanelColumn.Stand(Head(0, false).rectTransform, left, at + 7f, room, 14f);
                float x = left + room;
                for (int column = 0; column < columns; column++)
                {
                    x += wide[column];
                    float its = WidthOf(tops[column]);
                    TacSimPanelColumn.Stand(tops[column].rectTransform, x - its, at + 7f, its, 14f);
                }
                at += GridHead;
                GridRule(at - 1f);
                for (int i = 0; i < rows.Count; i++)
                {
                    var words = Text(rows[i].Words, 13, TacSimFace.Body, TacSimPalette.Text, wraps: true);
                    float high = Word * TacSimKitWords.Lines(words, rows[i].Words, room), row = Mathf.Max(GridLine, high + GridLine - Word);
                    float top = Mathf.Floor((row - 1f - high) / 2f);
                    TacSimPanelColumn.Stand(words.rectTransform, left, at + top, room, high);
                    x = left + room;
                    for (int column = 0; column < columns; column++)
                    {
                        x += wide[column];
                        float its = WidthOf(figures[i, column]);
                        // Beside the first line of the words.
                        TacSimPanelColumn.Stand(figures[i, column].rectTransform, x - its, at + top, its, Word);
                    }
                    at += row;
                    GridRule(at - 1f);
                }
                return at - y;
            }, Under(Between));
        }

        internal const string NoFigure = "–";
        private const float GridSide = 8f, GridColumn = 62f, GridGap = 10f, GridHead = 28f, GridLine = 31f;

        private void GridRule(float y)
        {
            var line = _boxes.Next();
            line.color = TacSimPalette.Hairline;
            line.sprite = null;
            TacSimPanelColumn.Stand(line.rectTransform, Pad, y, _wide - 2f * Pad, 1f);
        }

        /// <summary>A small caption in capitals. What follows it stands close under it.</summary>
        internal void Label(string words)
        {
            Note(_says, words);
            Put(y =>
            {
                var text = Text((words ?? string.Empty).ToUpperInvariant(), 11, TacSimFace.Label, TacSimPalette.TextMuted);
                TacSimPanelColumn.Stand(text.rectTransform, Pad, y, _wide - 2f * Pad, 14f);
                return 14f;
            });
            _afterLabel = _middle.Count;
        }

        private int _afterLabel;
        private float Under(float usual) => _middle.Count > 0 && _afterLabel == _middle.Count ? 4f : usual;

        /// <summary>The launch window: a small label, a figure, and behind it a quiet one, such as the day.</summary>
        internal void Rows(params (string Label, string Value, string Aside)[] rows)
        {
            foreach (var (label, value, aside) in rows) Note(_says, string.Join(" ", new[] { label, value, aside }.Where(part => !string.IsNullOrEmpty(part))));
            Put(y =>
            {
                float at = y;
                foreach (var (label, value, aside) in rows)
                {
                    var name = Text((label ?? string.Empty).ToUpperInvariant(), 11, TacSimFace.Label, TacSimPalette.TextMuted);
                    TacSimPanelColumn.Stand(name.rectTransform, Pad, at + 3f, LabelWide, 14f);
                    float x = Pad + LabelWide;
                    var figure = Text(value ?? string.Empty, 13, TacSimFace.Number, TacSimPalette.Text);
                    float wide = WidthOf(figure);
                    TacSimPanelColumn.Stand(figure.rectTransform, x, at + 1f, wide, Row);
                    if (!string.IsNullOrEmpty(aside))
                    {
                        var beside = Text(aside, 13, TacSimFace.Number, TacSimPalette.TextMuted);
                        float of = WidthOf(beside);
                        x += string.IsNullOrEmpty(value) ? 0f : wide + 8f;
                        if (x + of > _wide - Pad)
                        {
                            at += Row;
                            x = Pad + LabelWide;
                        }
                        TacSimPanelColumn.Stand(beside.rectTransform, x, at + 1f, of, Row);
                    }
                    at += WindowRow;
                }
                return at - y;
            }, Under(Between));
        }

        /// <summary>A paragraph. All of a sentence has one face, also a command in it.</summary>
        internal void Words(string plain, TacSimKitInk ink = TacSimKitInk.Plain) => Paragraph(plain, 13, Word, InkOf(ink, TacSimPalette.LogBody), Pad, Under(Between));

        /// <summary>A small quiet line that belongs to what is over it. After a figure it begins where the name of that does.</summary>
        internal void Small(string plain, bool underFigure = true) => Paragraph(plain, 12, SmallLine, TacSimPalette.TextMuted, Pad + (underFigure ? Inset : 0f), underFigure ? 1f : Under(Between));

        private void Paragraph(string plain, int size, float line, Color ink, float x, float before)
        {
            if (string.IsNullOrEmpty(plain)) return;
            Note(_says, plain);
            Put(y =>
            {
                var text = Text(plain, size, TacSimFace.Body, ink, wraps: true);
                float room = _wide - Pad - x, high = line * TacSimKitWords.Lines(text, plain, room);
                TacSimPanelColumn.Stand(text.rectTransform, x, y, room, high);
                return high;
            }, before);
        }

        /// <summary>A sentence with a rule at its left, such as a line of the server.</summary>
        internal void Line(string plain, TacSimKitLine.Tone tone)
        {
            if (string.IsNullOrEmpty(plain)) return;
            Note(_says, plain);
            Put(y => LayLine(_lines.Next(), plain, tone, y));
        }

        private float LayLine(TacSimKitLine line, string plain, TacSimKitLine.Tone tone, float y)
        {
            float high = line.Show(plain, tone, _wide - 2f * Pad);
            var to = new Vector2(Pad, -y);
            if (line.Root.anchoredPosition != to) line.Root.anchoredPosition = to;
            return high;
        }

        /// <summary>What the quest says of this place, with its diamond.</summary>
        internal void Quest(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return;
            Note(_says, $"◆ {plain}");
            Put(y =>
            {
                var mark = _boxes.Next();
                mark.color = TacSimPalette.Amber;
                mark.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
                TacSimPanelColumn.Stand(mark.rectTransform, Pad, y + (Word - Diamond) / 2f, Diamond, Diamond);
                var text = Text(plain, 13, TacSimFace.Body, TacSimPalette.Amber, wraps: true);
                float x = Pad + Diamond + DiamondGap, room = _wide - Pad - x, high = Word * TacSimKitWords.Lines(text, plain, room);
                TacSimPanelColumn.Stand(text.rectTransform, x, y, room, high);
                return high;
            });
        }

        /// <summary>A link in each row, with quiet words behind it, such as the places of a body. A row that opens nothing is only words, at the same place.</summary>
        internal void Links(params (string Words, string Aside, Action Open)[] rows)
        {
            foreach (var (words, aside, _) in rows) Note(_says, string.Join(" ", new[] { words, aside }.Where(part => !string.IsNullOrEmpty(part))));
            Put(y =>
            {
                float at = y;
                foreach (var (words, aside, open) in rows)
                {
                    float wide;
                    if (open == null)
                    {
                        var plain = Text(words ?? string.Empty, 13, TacSimFace.Body, TacSimPalette.TextMuted);
                        wide = WidthOf(plain);
                        TacSimPanelColumn.Stand(plain.rectTransform, Pad, at + 1f, wide, Word);
                    }
                    else
                    {
                        var link = _links.Next();
                        wide = link.Write(words, open);
                        link.Stand(Pad, at + 1f, wide);
                    }
                    if (!string.IsNullOrEmpty(aside))
                    {
                        var beside = Text(aside, 12, TacSimFace.Body, TacSimPalette.TextMuted);
                        TacSimPanelColumn.Stand(beside.rectTransform, Pad + wide + NameGap, at + 2f, WidthOf(beside), SmallLine);
                    }
                    at += WindowRow;
                }
                return at - y;
            }, Under(Between));
        }

        /// <summary>
        /// The foot. The row of buttons next to the edge never moves: <paramref name="left"/> begin at its left end, and the last of
        /// <paramref name="right"/> ends at its right end. What has no room there stands in a row over it, at the same side. While an act waits for its
        /// second press, what it does stands in the place of the reasons.
        /// </summary>
        /// <param name="why">The reasons, each whole and with its own rule. Why an act is off stands behind them by itself.</param>
        /// <param name="then">What stands behind what the second press of an act does: what moves by itself, such as the hour of the arrival. It is no part of what the first press asked for.</param>
        /// <param name="under">A quiet line under the buttons.</param>
        /// <param name="link">Beside the buttons at the left.</param>
        internal void Foot(IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> why, Func<TacSimAct, string> then, TacSimAct[] left, TacSimAct[] right, string under = null,
            (string Words, Action Open)? link = null) =>
            _footNow = new FootNow
            {
                Why = why ?? Array.Empty<(string, TacSimKitLine.Tone)>(), Then = then, Under = under, Link = link,
                Left = left?.Where(act => act != null && act.Offered).ToArray() ?? Array.Empty<TacSimAct>(),
                Right = right?.Where(act => act != null && act.Offered).ToArray() ?? Array.Empty<TacSimAct>(),
            };

        /// <summary>
        /// The foot of a page, from its lower edge up: a quiet line with a link, two halves beside each other, the reasons, or what the second press
        /// of a half does, the main act over the whole width, what its second press does, and the verdict. So no button moves while it waits, and
        /// what grows pushes only what is over it.
        /// </summary>
        /// <param name="verdict">Such as `Ready to leave`, or null.</param>
        /// <param name="why">The reasons, each whole and with its own rule. Why an act is off stands behind them by itself.</param>
        /// <param name="left">With one half alone the other side stays empty, unless the act has no room in its half in one of its states: then it has the whole width.</param>
        /// <param name="then">What stands behind what the second press of an act does, such as the hour of the arrival. It is no part of what the first press asked for.</param>
        /// <param name="under">A quiet line under all, with the link behind it.</param>
        internal void FootOfPage(string verdict, TacSimAct main, IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> why, TacSimAct left, TacSimAct right, Func<TacSimAct, string> then = null,
            string under = null, (string Words, Action Open)? link = null)
        {
            TacSimAct Here(TacSimAct act) => act != null && act.Offered ? act : null;
            _footNow = new FootNow
            {
                IsPage = true, Verdict = verdict, Main = Here(main), LeftHalf = Here(left), RightHalf = Here(right),
                Why = why ?? Array.Empty<(string, TacSimKitLine.Tone)>(), Then = then, Under = under, Link = link,
            };
            _footNow.Left = new[] { _footNow.Main, _footNow.LeftHalf, _footNow.RightHalf }.Where(act => act != null).ToArray();
        }

        // ---- Laying out -----------------------------------------------------------------------------------------

        /// <summary>Puts the card in its place, with all that was written since <see cref="Begin"/>.</summary>
        internal void End(float x, float y, float width, float height)
        {
            TacSimPanelColumn.Stand(Root, x, y, width, height);
            _wide = width;
            float head = LayHead();
            head += LayUnderHead(head);
            foreach (var pool in new Action[] { _texts.Begin, _boxes.Begin, _lines.Begin, _footLines.Begin, _links.Begin, _bars.Begin }) pool();

            float room = Mathf.Max(0f, height - head);
            var reasons = LayFoot(room, height);
            float middle = Mathf.Max(0f, room - _footHigh);
            LayMiddle(head, middle, reasons);
            foreach (var pool in new Action[] { _texts.End, _boxes.End, _lines.End, _footLines.End, _links.End, _bars.End }) pool();
            HoldWhenMoved(new Vector2(x, y));
            _drawnKey = _key;
        }

        /// <summary>The words of a kicker with those that need not be there, when all of it has room.</summary>
        internal static string KickerOf(string words, string ifRoom, float room, Func<string, float> widthOf)
        {
            if (string.IsNullOrEmpty(ifRoom)) return words;
            string all = $"{words} · {ifRoom}";
            return widthOf(all.ToUpperInvariant()) <= room ? all : words;
        }

        private float LayHead()
        {
            var (kicker, ifRoom, ink, title, line, isOfQuest) = _head;
            float room = _wide - 2f * Pad;
            string Fit(Text text, string says, float wide) => TacSimKitWords.Cut(says, wide, words =>
            {
                text.text = words;
                return WidthOf(text);
            });
            kicker = KickerOf(kicker, ifRoom, room, words =>
            {
                _kicker.text = words;
                return WidthOf(_kicker);
            });
            if (_says.Count > 0) _says[0] = kicker;
            _kicker.color = isOfQuest ? TacSimPalette.Amber : InkOf(ink, TacSimPalette.Cyan);
            _kicker.text = Fit(_kicker, kicker.ToUpperInvariant(), room);
            TacSimPanelColumn.Stand(_kicker.rectTransform, Pad, KickerTop, room, 14f);
            TacSimKitWords.Switch(_diamond, isOfQuest);
            TacSimPanelColumn.Stand(_diamond.rectTransform, Pad, TitleTop + 8f, Diamond, Diamond);
            float at = isOfQuest ? Pad + Diamond + DiamondGap : Pad;
            _title.color = isOfQuest ? TacSimPalette.Amber : TacSimPalette.Text;
            if (IsPage) return LayPageHead(title, at, kicker.Length > 0);
            _title.text = Fit(_title, title, _wide - Pad - at);
            TacSimPanelColumn.Stand(_title.rectTransform, at, TitleTop, _wide - Pad - at, TitleLine);
            bool lined = !string.IsNullOrEmpty(line);
            TacSimKitWords.Switch(_headLine, lined);
            if (lined) _headLine.text = Fit(_headLine, line, room);
            TacSimPanelColumn.Stand(_headLine.rectTransform, Pad, LineTop, room, SmallLine);
            float head = lined ? HeadHeight : HeadHeight - WithoutLine;
            TacSimPanelColumn.Stand(_headRule.rectTransform, 1f, head, _wide - 2f, 1f);
            return head + 1f;
        }

        /// <summary>Beside a page a name wraps and is never cut, and without a kicker it stands in its place.</summary>
        private float LayPageHead(string title, float at, bool hasKicker)
        {
            float top = hasKicker ? TitleTop : KickerTop, room = _wide - Pad - at;
            if (_title.horizontalOverflow != HorizontalWrapMode.Wrap) _title.horizontalOverflow = HorizontalWrapMode.Wrap;
            float words = TitleLine * TacSimKitWords.Lines(_title, title, room);
            TacSimPanelColumn.Stand(_title.rectTransform, at, top - 2f, room, words);
            TacSimPanelColumn.Stand(_diamond.rectTransform, Pad, top + (TitleLine - Diamond) / 2f, Diamond, Diamond);
            TacSimKitWords.Switch(_headLine, false);
            float head = PageHead + words - TitleLine - (hasKicker ? 0f : UnderKicker);
            TacSimPanelColumn.Stand(_headRule.rectTransform, 1f, head, _wide - 2f, 1f);
            return head + 1f;
        }

        private float LayUnderHead(float top)
        {
            if (_underNow is { High: > 0f } under)
            {
                if (_underBox == null) _underBox = TacSimKitChoices.Root(Root, "CardUnder");
                TacSimKitWords.Switch(_underBox, true);
                TacSimPanelColumn.Stand(_underBox, 0f, top, _wide, under.High);
                under.Put(_underBox, _wide);
                return under.High;
            }
            if (_underBox != null) TacSimKitWords.Switch(_underBox, false);
            return 0f;
        }

        private float _footHigh;

        /// <summary>One of the acts at its place in the row, or the link.</summary>
        private struct Placed
        {
            public TacSimAct Act;
            public float X, Wide;
            /// <summary>0 is the row next to the edge.</summary>
            public int Row;
        }

        /// <returns>The reasons that have to go into the middle, since they would leave it less than its least, or none.</returns>
        private IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> LayFoot(float room, float height)
        {
            var foot = _footNow;
            var none = Array.Empty<(string, TacSimKitLine.Tone)>();
            foreach (var one in _buttons)
                if (foot == null || !foot.Left.Concat(foot.Right).Any(act => IdOf(act) == one.Key)) one.Value.Show(null);
            TacSimKitWords.Switch(_foot, foot != null);
            _footHigh = 0f;
            (_places, _placesBefore) = (_placesBefore, _places);
            _places.Clear();
            if (foot?.IsPage != true) _verdict.Show(null, 0f);
            if (foot == null) return none;
            if (foot.IsPage) return LayPageFoot(foot, room, height);

            var rows = Rowed(foot, out int linkRow, out float linkAt, out float linkWide);
            int count = rows.Select(one => one.Row + 1).Concat(new[] { linkRow + 1, 0 }).Max();
            foreach (var one in rows) ButtonFor(one.Act).Show(one.Act, one.Wide);

            // What the reasons, or the deed of the act that waits, say now.
            var armed = rows.Find(one => ButtonFor(one.Act).State == TacSimKitState.Armed).Act;
            var says = new List<(string Plain, TacSimKitLine.Tone Tone)>();
            if (armed != null) says.Add((Joined(ButtonFor(armed).Line, foot.Then?.Invoke(armed)), TacSimKitLine.Tone.Deed));
            else
            {
                says.AddRange(foot.Why.Where(line => !string.IsNullOrEmpty(line.Plain)));
                foreach (var one in rows)
                {
                    string why = ButtonFor(one.Act).Line;
                    // Why nothing can be sent at all is said once, by the list over the card.
                    if (why.Length > 0 && why != _desk.WhyNot && !says.Exists(line => line.Plain == why)) says.Add((why, TacSimKitLine.Tone.Reason));
                }
            }

            bool under = !string.IsNullOrEmpty(foot.Under);
            float buttons = count * TacSimKitButton.InCard + Mathf.Max(0, count - 1) * ButtonGap, below = under ? FootGap + Word * TacSimKitWords.Lines(_under, foot.Under, _wide - 2f * Pad) : 0f;
            float HighOf(int lines, float words) => count == 0 && lines == 0 && !under ? 0f : 1f + FootPad + words + (lines > 1 ? (lines - 1) * FootGap : 0f) + (lines > 0 && count > 0 ? FootGap : 0f) + buttons + below + FootEnd;
            var laid = new List<(TacSimKitLine Line, float High)>();
            foreach (var (plain, tone) in says)
            {
                var line = _footLines.Next();
                laid.Add((line, line.Show(plain, tone, _wide - 2f * Pad)));
            }
            _footHigh = HighOf(laid.Count, laid.Sum(one => one.High));
            var up = none;
            if (armed == null && laid.Count > 0 && room - _footHigh < LeastMiddle)
            {
                up = says.ToArray();
                _footLines.Begin();
                laid.Clear();
                _footHigh = HighOf(0, 0f);
            }
            else Note(_footSays, says.Select(line => line.Plain).ToArray());

            TacSimKitWords.Switch(_foot, _footHigh > 0f);
            TacSimPanelColumn.Stand(_foot, 0f, height - _footHigh, _wide, _footHigh);
            TacSimPanelColumn.Stand(_footRule.rectTransform, 1f, 0f, _wide - 2f, 1f);
            float y = 1f + FootPad;
            foreach (var (line, high) in laid)
            {
                line.Root.anchoredPosition = new Vector2(Pad, -y);
                y += high + FootGap;
            }
            float edge = _footHigh - FootEnd - below - TacSimKitButton.InCard;
            foreach (var one in rows.OrderByDescending(one => one.Row).ThenBy(one => one.X))
            {
                var button = ButtonFor(one.Act);
                float at = edge - one.Row * (TacSimKitButton.InCard + ButtonGap);
                var to = new Vector2(one.X, -at);
                if (button.Root.anchoredPosition != to) button.Root.anchoredPosition = to;
                _places[IdOf(one.Act)] = new Rect(one.X, height - _footHigh + at, one.Wide, TacSimKitButton.InCard);
                Note(_footSays, button.Says);
            }
            TacSimKitWords.Switch(_footLink.Root, foot.Link != null);
            if (foot.Link is { } link)
            {
                _footLink.Stand(linkAt, edge - linkRow * (TacSimKitButton.InCard + ButtonGap) + Mathf.Floor((TacSimKitButton.InCard - Word) / 2f), linkWide);
                Note(_footSays, link.Words);
            }
            TacSimKitWords.Switch(_under, under);
            if (under)
            {
                TacSimPanelColumn.Stand(_under.rectTransform, Pad, _footHigh - FootEnd - below + FootGap, _wide - 2f * Pad, below - FootGap);
                Note(_footSays, foot.Under);
            }
            return up;
        }

        private IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> LayPageFoot(FootNow foot, float room, float height)
        {
            float wide = _wide - 2f * Pad, half = Mathf.Floor((wide - ButtonGap) / 2f);
            if (foot.Main != null) ButtonFor(foot.Main, TacSimKitButton.Primary).Show(foot.Main, wide);
            foreach (var act in new[] { foot.LeftHalf, foot.RightHalf })
                if (act != null) ButtonFor(act, TacSimKitButton.Normal);
            float left = foot.LeftHalf != null && foot.RightHalf == null && ButtonFor(foot.LeftHalf).WidthFor(foot.LeftHalf) > half ? wide : half;
            if (foot.LeftHalf != null) ButtonFor(foot.LeftHalf).Show(foot.LeftHalf, left);
            if (foot.RightHalf != null) ButtonFor(foot.RightHalf).Show(foot.RightHalf, half);
            string DeedOf(TacSimAct act) => act != null && ButtonFor(act).State == TacSimKitState.Armed ? Joined(ButtonFor(act).Line, foot.Then?.Invoke(act)) : null;
            string deed = DeedOf(foot.Main), halfDeed = DeedOf(foot.LeftHalf) ?? DeedOf(foot.RightHalf);

            var says = new List<(string Plain, TacSimKitLine.Tone Tone)>();
            if (halfDeed != null) says.Add((halfDeed, TacSimKitLine.Tone.Deed));
            else
            {
                says.AddRange(foot.Why.Where(line => !string.IsNullOrEmpty(line.Plain)));
                foreach (var act in foot.Left)
                {
                    var button = ButtonFor(act);
                    if (button.State != TacSimKitState.Armed && button.Line.Length > 0 && button.Line != _desk.WhyNot && !says.Exists(line => line.Plain == button.Line)) says.Add((button.Line, TacSimKitLine.Tone.Reason));
                }
            }

            // From the lower edge up. Each part says how high it is, and what is over it begins a gap higher.
            bool under = !string.IsNullOrEmpty(foot.Under), halves = foot.LeftHalf != null || foot.RightHalf != null;
            float linkWide = foot.Link is { } link ? _footLink.Write(link.Words, link.Open) : 0f, underWide = 0f, underHigh = foot.Link != null ? Word : 0f;
            bool linkBeside = false;
            if (under)
            {
                _under.text = foot.Under;
                underWide = WidthOf(_under);
                linkBeside = foot.Link != null && underWide + LinkGap + linkWide <= wide;
                float words = Word * TacSimKitWords.Lines(_under, foot.Under, wide);
                underHigh = linkBeside || foot.Link == null ? words : words + Word;
            }
            TacSimKitLine deedLine = deed == null ? null : _footLines.Next();
            float deedHigh = deedLine?.Show(deed, TacSimKitLine.Tone.Deed, wide) ?? 0f, verdictHigh = _verdict.Show(foot.Verdict, wide);
            var laid = new List<(TacSimKitLine Line, float High)>();
            foreach (var (plain, tone) in says)
            {
                var line = _footLines.Next();
                laid.Add((line, line.Show(plain, tone, wide)));
            }
            float HighOf(IEnumerable<float> lines)
            {
                var parts = new[] { verdictHigh, deedHigh, foot.Main != null ? TacSimKitButton.Primary : 0f }.Concat(lines).Concat(new[] { halves ? TacSimKitButton.Normal : 0f, underHigh }).Where(part => part > 0f).ToList();
                return parts.Count == 0 ? 0f : 1f + PagePad + parts.Sum() + PageGap * (parts.Count - 1) + PageEnd;
            }
            _footHigh = HighOf(laid.Select(one => one.High));
            IReadOnlyList<(string, TacSimKitLine.Tone)> up = Array.Empty<(string, TacSimKitLine.Tone)>();
            if (halfDeed == null && laid.Count > 0 && room - _footHigh < LeastMiddle)
            {
                up = says.ToArray();
                foreach (var (line, _) in laid) line.Show(null, TacSimKitLine.Tone.Quiet, 0f);
                laid.Clear();
                _footHigh = HighOf(Array.Empty<float>());
            }

            TacSimKitWords.Switch(_foot, _footHigh > 0f);
            TacSimPanelColumn.Stand(_foot, 0f, height - _footHigh, _wide, _footHigh);
            TacSimPanelColumn.Stand(_footRule.rectTransform, 1f, 0f, _wide - 2f, 1f);
            float y = 1f + PagePad;
            void Put(RectTransform part, float high)
            {
                if (high <= 0f) return;
                var to = new Vector2(Pad, -y);
                if (part.anchoredPosition != to) part.anchoredPosition = to;
                y += high + PageGap;
            }
            void Act(TacSimAct act, float x, float high, float its)
            {
                var button = ButtonFor(act);
                var to = new Vector2(x, -y);
                if (button.Root.anchoredPosition != to) button.Root.anchoredPosition = to;
                _places[IdOf(act)] = new Rect(x, height - _footHigh + y, its, high);
                Note(_footSays, button.Says);
            }
            Note(_footSays, foot.Verdict, deed);
            Put(_verdict.Root, verdictHigh);
            if (deedLine != null) Put(deedLine.Root, deedHigh);
            if (foot.Main != null)
            {
                Act(foot.Main, Pad, TacSimKitButton.Primary, wide);
                y += TacSimKitButton.Primary + PageGap;
            }
            if (up.Count == 0) Note(_footSays, says.Select(line => line.Plain).ToArray());
            foreach (var (line, high) in laid) Put(line.Root, high);
            if (foot.LeftHalf != null) Act(foot.LeftHalf, Pad, TacSimKitButton.Normal, left);
            if (foot.RightHalf != null) Act(foot.RightHalf, _wide - Pad - half, TacSimKitButton.Normal, half);
            if (halves) y += TacSimKitButton.Normal + PageGap;
            TacSimKitWords.Switch(_under, under);
            TacSimKitWords.Switch(_footLink.Root, foot.Link != null);
            if (under)
            {
                TacSimPanelColumn.Stand(_under.rectTransform, Pad, y, wide, underHigh);
                Note(_footSays, foot.Under);
            }
            if (foot.Link != null)
            {
                _footLink.Stand(linkBeside ? Pad + underWide + LinkGap : Pad, y + (linkBeside ? 0f : underHigh - Word), linkWide);
                Note(_footSays, foot.Link.Value.Words);
            }
            return up;
        }

        internal static string Joined(string deed, string then) =>
            string.IsNullOrEmpty(then) ? deed : deed.EndsWith(".", StringComparison.Ordinal) ? $"{deed} {then}" : $"{deed}. {then}";

        private static string IdOf(TacSimAct act) => act.Id ?? act.Label;

        private TacSimKitButton ButtonFor(TacSimAct act) => ButtonFor(act, 0f);

        /// <param name="high">0: as it is, or as high as the buttons of the chart.</param>
        private TacSimKitButton ButtonFor(TacSimAct act, float high)
        {
            string id = IdOf(act);
            if (_buttons.TryGetValue(id, out var button) && (high <= 0f || button.Height == high)) return button;
            // The same act can be the main one now and a half a moment later.
            button?.Show(null);
            return _buttons[id] = new TacSimKitButton(_foot, id, _font, _desk, high > 0f ? high : TacSimKitButton.InCard, ownLine: false, listens: false) { Fills = true, OnRaised = true };
        }

        /// <summary>
        /// Puts each act in its row. The acts at the left fill the lowest row first, in their order, and of those at the right the last one has its
        /// end. Each one that has no room goes into the next row up that has some.
        /// </summary>
        private List<Placed> Rowed(FootNow foot, out int linkRow, out float linkAt, out float linkWide)
        {
            var placed = new List<Placed>();
            var free = new List<(float From, float To)>();
            float room = _wide - 2f * Pad;
            int Place(float wide, float gap)
            {
                for (int row = 0; ; row++)
                {
                    if (row == free.Count) free.Add((Pad, _wide - Pad));
                    float needs = wide + (free[row].From > Pad || free[row].To < _wide - Pad ? gap : 0f);
                    if (needs <= free[row].To - free[row].From || free[row].From <= Pad && free[row].To >= _wide - Pad) return row;
                }
            }
            foreach (var act in foot.Left)
            {
                float wide = Mathf.Min(room, ButtonFor(act).WidthFor(act));
                int row = Place(wide, 0f);
                float at = free[row].From;
                placed.Add(new Placed { Act = act, X = at, Wide = wide, Row = row });
                free[row] = (at + wide + ButtonGap, free[row].To);
            }
            (linkRow, linkAt, linkWide) = (-1, 0f, 0f);
            // The buttons at the right go before a link: it is only a word.
            for (int i = foot.Right.Length - 1; i >= 0; i--)
            {
                float wide = Mathf.Min(room, ButtonFor(foot.Right[i]).WidthFor(foot.Right[i]));
                int row = Place(wide, 0f);
                float at = free[row].To - wide;
                placed.Add(new Placed { Act = foot.Right[i], X = at, Wide = wide, Row = row });
                free[row] = (free[row].From, at - ButtonGap);
            }
            if (foot.Link is { } link)
            {
                linkWide = Mathf.Min(room, _footLink.Write(link.Words, link.Open));
                linkRow = Place(linkWide, LinkGap - ButtonGap);
                linkAt = free[linkRow].From + (free[linkRow].From > Pad ? LinkGap - ButtonGap : 0f);
            }
            return placed;
        }

        private void LayMiddle(float top, float room, IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> reasons)
        {
            float y = MiddlePad;
            _short = null;
            foreach (var (plain, tone) in reasons)
            {
                y += LayLine(_lines.Next(), plain, tone, y) + Between;
                Note(_footSays, plain);
            }
            for (int i = 0; i < _middle.Count; i++) y += _before[i] + _middle[i](y + _before[i]);
            float high = _middle.Count == 0 && reasons.Count == 0 ? 0f : y + (_middle.Count == 0 ? MiddlePad - Between : MiddlePad);
            MiddleHeight = high;
            MiddleRoom = room;
            TacSimKitWords.Switch(_view, room > 0f);
            TacSimPanelColumn.Stand(_view, 0f, top, _wide, room);
            var size = new Vector2(_wide, high);
            if (_content.sizeDelta != size) _content.sizeDelta = size;
            TacSimKitScroll.ScrollTo(_scroll, _key == _drawnKey ? Down : 0f, high, room);
        }

        /// <summary>
        /// Another act can lie under the mouse now, such as after a pick or when a second row of buttons came. So for a moment the desk takes no press.
        /// A deed that comes or goes moves no button, since the foot grows upward.
        /// </summary>
        private void HoldWhenMoved(Vector2 at)
        {
            bool moved = false;
            foreach (var place in _places)
            {
                var now = place.Value;
                if (!_placesBefore.TryGetValue(place.Key, out var was) || _at != at || Mathf.Abs(now.y - was.y) > Moved || now.xMin < was.xMin - Wider || now.xMax > was.xMax + Wider) moved = true;
            }
            _at = at;
            if (moved && !_desk.MovesRows) _desk.RowsMoved();
        }

        private Vector2 _at;
    }
}
