using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A row of a list. All its words are plain text.</summary>
    internal sealed class TacSimKitRow
    {
        /// <summary>What the row is about, such as the id of its listing. A row keeps its place in the scene while its key stays.</summary>
        public string Key;
        public string Name;
        /// <summary>The line under the name. It is cut where there is no room.</summary>
        public string Second;
        /// <summary>The end of that line, which is never cut, such as the time that is left.</summary>
        public string SecondEnd;
        /// <summary>A price or an amount beside the act. It is never cut.</summary>
        public string Figure;
        /// <summary>Null for a row that is only read.</summary>
        public TacSimAct Act;
        public TacSimMark Mark;
        /// <summary>For a press on the row itself, or null.</summary>
        public Action Open;

        /// <summary>Whether it looks the same. What a press calls does not count.</summary>
        internal bool ReadsAs(TacSimKitRow other) =>
            other != null && Name == other.Name && Second == other.Second && SecondEnd == other.SecondEnd && Figure == other.Figure && Mark == other.Mark &&
            (Open == null) == (other.Open == null) && (Act == null ? other.Act == null : Act.ReadsAs(other.Act));

        /// <summary>As it is now. Its owner can change the row and draw it again.</summary>
        internal TacSimKitRow Copy()
        {
            var copy = (TacSimKitRow)MemberwiseClone();
            copy.Act = Act?.Copy();
            return copy;
        }
    }

    /// <summary>Where an act of a list lies in it: from the top of its rows, and from their left edge. Only one with an id counts (<see cref="TacSimKitDesk.RowsMoved"/>).</summary>
    internal readonly struct TacSimKitPlace
    {
        internal readonly string Key, Id;
        internal readonly float Top, Height, Left, Right;

        internal TacSimKitPlace(string key, string id, float top, float height, float left, float right) =>
            (Key, Id, Top, Height, Left, Right) = (key, id, top, height, left, right);
    }

    /// <summary>What a list needs to know of its rows, so that they stay where the player reads them.</summary>
    internal interface ITacSimKitBody
    {
        /// <summary>Each row as it stands, from top to bottom.</summary>
        IReadOnlyList<(string Key, float Top, float Height)> Standing { get; }
        /// <summary>The key and the place of the row whose act waits for its second press, or null.</summary>
        (string Key, float Top, float Height)? Armed { get; }
        void AddPlaces(List<TacSimKitPlace> into);
    }

    /// <summary>The further page of a list that comes in parts.</summary>
    internal sealed class TacSimKitPage
    {
        /// <summary>The words of the button, such as "Load more listings".</summary>
        public string Label;
        /// <summary>It was asked for and is not here yet.</summary>
        public bool IsOut;
        /// <summary>Why it did not come, or null. Plain text.</summary>
        public string Failed;
        public Action Ask;
    }

    internal enum TacSimKitRowForm
    {
        /// <summary>In a list: a line over each row, and a name that takes two lines before it is cut.</summary>
        List,
        /// <summary>In a card that has a head of its own, such as the offers: closer together, with a mark, and a name of one line.</summary>
        Card
    }

    /// <summary>
    /// The rows of a list: a name with a line under it, a figure and an act. Under a row stands what the second press of its act
    /// does, or why the act is off. A reason that no act can go for now is no part of a row: its owner says it once.
    /// </summary>
    internal sealed class TacSimKitRows : ITacSimKitBody
    {
        internal const float ListRow = 44f, CardRow = 33f, CardGap = 8f;
        internal const float Side = 14f;
        private const float NameLine = 17f, SecondLine = 16f, UnderList = 9f, UnderCard = 4f;
        /// <summary>How bright the rows are that may be out of date.</summary>
        internal const float OldAlpha = 0.75f;
        private const string Between = " · ";

        private sealed class View
        {
            public string Key;
            public TacSimKitRow Row;
            public RectTransform Root;
            public CanvasGroup Fade;
            public Image Rule;
            public Button Open;
            public RectTransform Mark;
            public Text Name, Second, Figure;
            public TacSimKitButton Act;
            public TacSimKitLine Under;
            public float Top, Height;
            /// <summary>What was drawn: the row, the state of its act, and at which width and scale.</summary>
            public TacSimKitRow Drawn;
            public (TacSimKitState, string) Stands;
            public (float Width, float Scale, string WhyNot) At;
        }

        private readonly RectTransform _into;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimKitRowForm _form;
        private readonly bool _deedOver;
        private readonly List<View> _views = new List<View>();
        private View[] _shown = Array.Empty<View>();
        private readonly List<(string Key, float Top, float Height)> _standing = new List<(string Key, float Top, float Height)>();

        /// <param name="into">The rows start at its upper left corner. They set no size on it.</param>
        /// <param name="deedOver">What a second press does stands over its row and not under it: for rows that grow up from their lower edge, so that the button stays under the mouse.</param>
        public TacSimKitRows(RectTransform into, Font font, TacSimKitDesk desk, TacSimKitRowForm form = TacSimKitRowForm.List, bool deedOver = false)
        {
            _into = into;
            _font = font;
            _desk = desk;
            _form = form;
            _deedOver = deedOver;
        }

        private bool IsCard => _form == TacSimKitRowForm.Card;

        /// <summary>Draws the rows as they are now. Call it again when the desk says that something changed: a row is higher while its act waits.</summary>
        /// <param name="isOld">They may be out of date.</param>
        /// <returns>The height of all of them.</returns>
        public float Draw(IReadOnlyList<TacSimKitRow> rows, float width, bool isOld = false)
        {
            // Whoever holds the mouse over a row still does when another row comes before it.
            var free = new List<View>(_views);
            _shown = new View[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                _shown[i] = rows[i].Key == null ? null : free.Find(view => view.Key == rows[i].Key);
                free.Remove(_shown[i]);
            }
            float y = 0f;
            string why = _desk.WhyNot;
            _standing.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var view = _shown[i];
                if (view == null)
                {
                    view = free.Count > 0 ? free[0] : Make();
                    free.Remove(view);
                    _shown[i] = view;
                }
                if (IsCard && i > 0) y += CardGap;
                TacSimKitWords.Switch(view.Root, true);
                if (view.Root.GetSiblingIndex() != i) view.Root.SetSiblingIndex(i);
                float alpha = isOld ? OldAlpha : 1f;
                if (view.Fade.alpha != alpha) view.Fade.alpha = alpha;
                view.Key = rows[i].Key;
                view.Row = rows[i];
                view.Top = y;
                var stands = view.Act.StandingOf(rows[i].Act);
                var at = (width, view.Name.pixelsPerUnit, why);
                if (view.Drawn != null && view.At == at && view.Stands == stands && rows[i].ReadsAs(view.Drawn)) view.Act.Take(rows[i].Act);
                else
                {
                    view.Height = Lay(view, width);
                    (view.Drawn, view.Stands, view.At) = (rows[i].Copy(), stands, at);
                    Written++;
                }
                TacSimPanelColumn.Stand(view.Root, 0f, y, width, view.Height);
                _standing.Add((view.Key, y, view.Height));
                y += view.Height;
            }
            foreach (var view in free)
            {
                view.Key = null;
                view.Row = null;
                view.Drawn = null;
                view.Act.Show(null);
                TacSimKitWords.Switch(view.Root, false);
            }
            return y;
        }

        /// <summary>How many rows were written since it was made. One that is as it was is only put in its place.</summary>
        internal int Written { get; private set; }

        public IReadOnlyList<(string Key, float Top, float Height)> Standing => _standing;

        public void AddPlaces(List<TacSimKitPlace> into)
        {
            foreach (var view in _shown)
            {
                if (!view.Act.HasOwnId) continue;
                var act = view.Act.Root;
                into.Add(new TacSimKitPlace(view.Key, view.Act.Id, view.Top - act.anchoredPosition.y, act.sizeDelta.y, act.anchoredPosition.x, act.anchoredPosition.x + act.sizeDelta.x));
            }
        }

        /// <summary>The key and the place of the row whose act waits for its second press, or null.</summary>
        public (string Key, float Top, float Height)? Armed
        {
            get
            {
                var view = Array.Find(_shown, one => one.Act.State == TacSimKitState.Armed);
                return view == null ? ((string, float, float)?)null : (view.Key, view.Top, view.Height);
            }
        }

        internal TacSimKitButton ButtonOf(string key) => Array.Find(_shown, view => view.Key == key)?.Act;

        /// <summary>Each row as it reads: its name, the line under it, its figure, its button, and what stands under the row.</summary>
        internal IReadOnlyList<string> Shown => _shown.Select(view => string.Join(" | ", new[]
        {
            view.Name.text, view.Second.text, view.Figure.text,
            !view.Act.Root.gameObject.activeSelf ? string.Empty : string.Join(" ", view.Act.Button.GetComponentsInChildren<Text>().Select(text => text.text)),
            view.Under.Root.gameObject.activeSelf ? view.Under.Root.GetComponentInChildren<Text>().text : string.Empty,
        }.Where(words => words.Length > 0))).ToList();

        private View Make()
        {
            var view = new View { Root = TacSimBarParts.Box(_into, "KitRow") };
            // It hangs from its upper left corner, as a panel wants it that looks where its buttons are.
            view.Root.pivot = Vector2.up;
            view.Fade = view.Root.gameObject.AddComponent<CanvasGroup>();
            view.Open = TacSimBarParts.Flat(view.Root, "RowOpen", () => view.Row?.Open?.Invoke());
            view.Rule = TacSimBarParts.Box(view.Root, "Rule").gameObject.AddComponent<Image>();
            view.Rule.color = TacSimPalette.Hairline;
            view.Rule.raycastTarget = false;
            view.Rule.gameObject.SetActive(!IsCard);
            view.Mark = TacSimMarkBox.Make(view.Root, _font);
            // The face is fixed: a name in capitals is still a name, and no caption.
            Text Word(int size, FontStyle style, TacSimFace face, Color color)
            {
                var text = TacSimBarParts.Word(view.Root, _font, string.Empty, size, style, TextAnchor.UpperLeft, color);
                TacSimFonts.Wear(text, face);
                TacSimKitWords.OpenLines(text);
                return text;
            }
            view.Name = Word(13, FontStyle.Bold, TacSimFace.Strong, TacSimPalette.Text);
            view.Second = Word(12, FontStyle.Normal, TacSimFace.Body, TacSimPalette.TextMuted);
            view.Figure = Word(13, FontStyle.Normal, TacSimFace.Number, TacSimPalette.Text);
            view.Act = new TacSimKitButton(view.Root, "RowAct", _font, _desk, IsCard ? TacSimKitButton.InCard : TacSimKitButton.InRow, ownLine: false, listens: false);
            view.Under = new TacSimKitLine(view.Root, _font);
            _views.Add(view);
            return view;
        }

        private float Lay(View view, float width)
        {
            var row = view.Row;
            float pad = IsCard ? 0f : Side, gap = IsCard ? 10f : 12f;
            float left = pad, right = width - pad;
            // The rows of a card stand under each other, also one without a mark.
            if (IsCard || row.Mark != TacSimMark.None) left += TacSimMarkBox.Size + 10f;

            bool acts = row.Act != null && row.Act.Offered;
            view.Act.Show(row.Act, Mathf.Floor((right - left) / 2f));
            string says = acts && view.Act.Line != _desk.WhyNot ? view.Act.Line : string.Empty;
            bool isDeed = view.Act.State == TacSimKitState.Armed;
            float at = IsCard ? left : pad;
            float under = view.Under.Show(says, isDeed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, width - at - pad);
            // How far down the row itself begins.
            float over = _deedOver && isDeed && under > 0f ? under + UnderCard : 0f;
            float actAt = right;
            if (acts)
            {
                actAt = right - view.Act.Root.sizeDelta.x;
                right = actAt - gap;
            }
            bool priced = !string.IsNullOrEmpty(row.Figure);
            view.Figure.gameObject.SetActive(priced);
            view.Figure.text = row.Figure ?? string.Empty;
            float figure = priced ? Mathf.Ceil(view.Figure.preferredWidth) : 0f;
            float figureAt = right - figure;
            if (priced) right = figureAt - gap;

            float room = Mathf.Max(0f, right - left);
            int lines = 1;
            if (IsCard) view.Name.text = TacSimKitWords.Cut(row.Name, room, words => WidthOf(view.Name, words));
            else
            {
                view.Name.horizontalOverflow = HorizontalWrapMode.Wrap;
                string name = TacSimKitWords.Cut(row.Name, 2f, words => TacSimKitWords.Lines(view.Name, words, room));
                lines = TacSimKitWords.Lines(view.Name, name, room);
            }
            string second = SecondOf(view.Second, row, room);
            view.Second.gameObject.SetActive(second.Length > 0);
            view.Second.text = second;

            float words = lines * NameLine + (second.Length > 0 ? SecondLine : 0f);
            float height = IsCard ? CardRow : Mathf.Max(ListRow, words + 11f);
            float top = over + Mathf.Floor((height - words) / 2f);
            TacSimKitWords.Stand(view.Name.rectTransform, left, top, room, lines * NameLine);
            TacSimKitWords.Stand(view.Second.rectTransform, left, top + lines * NameLine, room, SecondLine);
            TacSimKitWords.Stand(view.Figure.rectTransform, figureAt, over + Mathf.Floor((height - NameLine) / 2f), figure, NameLine);
            TacSimMarkBox.Show(view.Mark, row.Mark);
            view.Mark.anchoredPosition = new Vector2(pad, -over - Mathf.Floor((height - TacSimMarkBox.Size) / 2f));
            if (acts) view.Act.Root.anchoredPosition = new Vector2(actAt, -over - Mathf.Floor((height - view.Act.Root.sizeDelta.y) / 2f));
            TacSimKitWords.Stand(view.Rule.rectTransform, 0f, 0f, width, 1f);
            view.Open.gameObject.SetActive(row.Open != null);
            TacSimKitWords.Stand((RectTransform)view.Open.transform, 0f, over, width, height);

            if (under == 0f) return height;
            if (over > 0f)
            {
                view.Under.Root.anchoredPosition = new Vector2(at, 0f);
                return over + height;
            }
            view.Under.Root.anchoredPosition = new Vector2(at, -height - (IsCard ? UnderCard : 0f));
            return height + under + (IsCard ? UnderCard : UnderList);
        }

        private static float WidthOf(Text text, string words)
        {
            text.text = words;
            return Mathf.Ceil(text.preferredWidth);
        }

        private static string SecondOf(Text text, TacSimKitRow row, float room)
        {
            float Wide(string words) => WidthOf(text, words);
            bool begins = !string.IsNullOrEmpty(row.Second), ends = !string.IsNullOrEmpty(row.SecondEnd);
            if (!ends) return TacSimKitWords.Cut(row.Second, room, Wide);
            if (!begins) return TacSimKitWords.Cut(row.SecondEnd, room, Wide);
            string end = Between + row.SecondEnd;
            // Three letters say nothing, so there the end stands alone.
            string begin = TacSimKitWords.Cut(row.Second, room - Wide(end), Wide);
            return begin.Length < 4 && begin != row.Second ? TacSimKitWords.Cut(row.SecondEnd, room, Wide) : begin + end;
        }
    }

    /// <summary>
    /// A list as each window has it (board Kit-lists): a head that stays, and under it what the list has, which scrolls. A failed
    /// answer never looks like an empty list, and where something went wrong there is a way to ask again. Its rows are either plain ones
    /// (<see cref="TacSimKitRows"/>) under a title, or a table (<see cref="TacSimKitTable"/>) under the head of its columns.
    /// </summary>
    internal sealed class TacSimKitList
    {
        internal const float Head = 36f;
        internal const string TryAgain = "Try again", PageIsOut = "Loading more...";
        private const float WordLine = 20f;
        /// <summary>How far an act can lie from where it was and still be under the same mouse, down and sideways.</summary>
        private const float Moved = 0.5f, Wider = 6f;
        /// <summary>The pane of a table is so much wider on both sides, for the ring of the keyboard and the bar.</summary>
        private const float PaneReach = 4f;
        /// <summary>How long the bars are that stand for the words of three rows, in parts of the room.</summary>
        private static readonly float[] Bars = { 0.70f, 0.55f, 0.82f };
        private static readonly TacSimKitTableRow[] NoRows = Array.Empty<TacSimKitTableRow>();

        private readonly RectTransform _box;
        private readonly TacSimKitDesk _desk;
        private readonly Action _again;
        private readonly float _side, _reach;
        private readonly Text _title, _aside, _says, _foot;
        private readonly RectTransform _view, _content, _rowsBox, _notices;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitRows _rows;
        private readonly ITacSimKitBody _body;
        private readonly TacSimKitButton _tryAgain, _page, _pageOut, _emptyAct;
        private readonly TacSimKitLine _offline, _trouble, _pageFailed, _emptyLine;
        private readonly Image _bar;
        private readonly List<Image> _rules = new List<Image>();
        private readonly List<RectTransform> _shapes = new List<RectTransform>();
        /// <summary>What this draw shows. The rest is taken off the screen at its end, so that nothing goes off and comes back: the light under the mouse would go out.</summary>
        private readonly HashSet<object> _used = new HashSet<object>();
        private Action _drawAgain;
        private int _rulesUsed, _shapesUsed;
        private float _width, _y;
        private Vector2? _told;
        /// <summary>Where <see cref="Place"/> put the box, and where it stood at the last draw.</summary>
        private Vector2 _placed, _drawnAt;
        /// <summary>Where the pane begins in the box, and where the rows begin in the pane.</summary>
        private float _paneTop, _rowsAt;
        private RectTransform _at;
        private bool _missed;
        private (Vector2 Size, float Scale) _drawnFor;
        /// <summary>The box over the rows (<see cref="Over"/>), and what goes into it.</summary>
        private RectTransform _overBox;
        private CanvasGroup _overFade;
        private float _overHigh;
        private Action<RectTransform, float> _putOver;
        private bool _overIsNew;

        /// <param name="box">The panel that the list fills. Its size is that of the list, unless <see cref="Place"/> tells it.</param>
        /// <param name="again">Asks the server again.</param>
        public TacSimKitList(RectTransform box, Font font, TacSimKitDesk desk, Action again) : this(box, font, desk, again, isTable: false)
        {
            _title = TacSimBarParts.Word(box, font, string.Empty, 15, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_title, TacSimFace.Title);
            _title.transform.SetAsFirstSibling();
            _aside = TacSimBarParts.Word(box, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_aside, TacSimFace.Code);
            _aside.transform.SetSiblingIndex(1);
            _body = _rows = new TacSimKitRows(_rowsBox, font, desk);
        }

        /// <summary>One with a table. It has no title: the head of the columns stands while the rows scroll, and why nothing can be sent or what is old stands under it.</summary>
        /// <param name="rowHeight"><see cref="TacSimKitTable.Low"/> or <see cref="TacSimKitTable.Tall"/>.</param>
        public TacSimKitList(RectTransform box, Font font, TacSimKitDesk desk, Action again, IReadOnlyList<TacSimKitColumn> columns, float rowHeight) : this(box, font, desk, again, isTable: true)
        {
            var head = TacSimBarParts.Box(box, "TableHead");
            head.SetAsFirstSibling();
            _body = Table = new TacSimKitTable(head, _rowsBox, font, desk, rowHeight) { Columns = columns };
        }

        private TacSimKitList(RectTransform box, Font font, TacSimKitDesk desk, Action again, bool isTable)
        {
            _box = box;
            _desk = desk;
            _again = again;
            _side = isTable ? TacSimKitTable.Side : TacSimKitRows.Side;
            _reach = isTable ? PaneReach : 0f;

            _notices = TacSimBarParts.Box(box, "ListNotices");
            _view = TacSimBarParts.Box(box, "ListView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            if (isTable)
            {
                // A price that changes draws this canvas again, and not all of the HUD.
                _view.gameObject.AddComponent<Canvas>().vertexColorAlwaysGammaSpace = true;
                _view.gameObject.AddComponent<GraphicRaycaster>();
            }
            var frame = _view.gameObject.AddComponent<TacSimKitListFrame>();
            frame.On = Follow;
            // It came back: the second press of a double click that opened the window falls on whatever lies there.
            frame.Came = desk.RowsMoved;
            _content = TacSimBarParts.Box(_view, "ListContent");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);

            _bar = TacSimBarParts.Box(_content, "TroubleBar").gameObject.AddComponent<Image>();
            _bar.color = TacSimPalette.Raised(0.07f);
            _bar.raycastTarget = false;
            _rowsBox = TacSimBarParts.Box(_content, "ListRows");
            _says = TacSimBarParts.Word(_content, font, string.Empty, 14, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
            _says.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_says);
            _foot = TacSimBarParts.Word(_content, font, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
            TacSimKitWords.OpenLines(_foot);
            _offline = new TacSimKitLine(_content, font);
            _trouble = new TacSimKitLine(_content, font);
            _pageFailed = new TacSimKitLine(_content, font);
            _emptyLine = new TacSimKitLine(_content, font);
            _tryAgain = new TacSimKitButton(_content, "ListTryAgain", font, desk, TacSimKitButton.InRow, ownLine: false);
            _emptyAct = new TacSimKitButton(_content, "ListEmptyAct", font, desk, TacSimKitButton.InRow, ownLine: false);
            _page = new TacSimKitButton(_content, "ListNextPage", font, desk, TacSimKitButton.InRow, ownLine: false) { Fills = true };
            _pageOut = new TacSimKitButton(_content, "ListPageOut", font, desk, TacSimKitButton.InRow, ownLine: false) { Fills = true };
            _at = _content;
            _desk.OnChanged += Changed;
        }

        public string Title { get => _title.text; set => _title.text = value ?? string.Empty; }

        /// <summary>All words on the list, a line each, for the tests.</summary>
        public string Shown
        {
            get
            {
                var words = new List<string>();
                void Read(Transform part)
                {
                    if (!part.gameObject.activeSelf) return;
                    var text = part.GetComponent<Text>();
                    if (text != null && !string.IsNullOrEmpty(text.text)) words.Add(text.text);
                    for (int i = 0; i < part.childCount; i++) Read(part.GetChild(i));
                }
                for (int i = 0; i < _box.childCount; i++) Read(_box.GetChild(i));
                return string.Join("\n", words);
            }
        }

        internal TacSimKitRows Rows => _rows;
        /// <summary>Null in a list with plain rows.</summary>
        internal TacSimKitTable Table { get; }
        private float HeadHigh => Table?.HeadHigh ?? Head;
        /// <summary>How high all is that scrolls.</summary>
        internal float ContentHeight => _y;
        /// <summary>How high it has to be to show all of it without a scroll: down to its rows, and all of them. It holds after a draw.</summary>
        internal float Needs => _paneTop + _y;
        /// <summary>How far down it is scrolled.</summary>
        internal float Down => _content.anchoredPosition.y;
        /// <summary>What the second press of the act that waits does, and how high the list has to be to show that sentence whole, as far down as it is scrolled now. Null while none waits.</summary>
        internal (string Says, float Needs)? Deed => Table?.Deed is { } deed && IsUsed(_rowsBox) ? (deed.Says, _paneTop + _rowsAt + deed.Foot - Down) : ((string, float)?)null;
        /// <summary>
        /// Whether it says that nothing can be sent now, and that an answer is old. False for a list beside another one that says both. Its buttons are
        /// off all the same.
        /// </summary>
        internal bool SaysNotices { get; set; } = true;

        /// <summary>
        /// A box over the rows that scrolls with them, also when there is no row, such as for bars. It is there whenever the server has answered. Its owner sets
        /// it before each draw; until then the last one stays, and a height of 0 takes it away. A higher one never moves a row that the player has scrolled to.
        /// It is for what is only read: the list does not hold the presses of a button in it.
        /// </summary>
        /// <param name="put">Lays out the parts at each draw: the box that they stand in, which is as wide as the list, and that width.</param>
        internal void Over(float height, Action<RectTransform, float> put) => (_overHigh, _putOver, _overIsNew) = (put == null ? 0f : height, put, true);

        /// <summary>How many times it was drawn.</summary>
        internal int Drawings { get; private set; }

        /// <summary>
        /// Puts it so far from the upper left corner of what it is in, and tells it its size. From then on it never asks its box, whose
        /// size is 0 in the first frame of a window that is stretched.
        /// </summary>
        internal void Place(float x, float y, float width, float height)
        {
            TacSimPanelColumn.Stand(_box, x, y, width, height);
            _placed = new Vector2(x, y);
            _told = new Vector2(width, height);
        }

        private Vector2 Size => _told ?? new Vector2(_box.rect.width, _box.rect.height);
        private float Scale => _says.pixelsPerUnit;
        private float Room => Mathf.Max(0f, Size.y - _paneTop);

        /// <summary>Another view or another search begins at its start. Call it before <see cref="Draw(PortSectionView, IReadOnlyList{TacSimKitTableRow}, string, TacSimAct, TacSimKitPage)"/>, which holds the presses then when other rows come.</summary>
        internal void ToTop()
        {
            if (Down <= 0f) return;
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, 0f);
            _desk.RowsMoved();
        }

        /// <summary>
        /// Scrolls no farther than it takes to see this row whole, or its upper edge when it is higher than the room. For what the player has
        /// picked elsewhere. Call it after the draw that has the row.
        /// </summary>
        internal void Show(string key)
        {
            if (Table == null || !IsUsed(_rowsBox) || !(Table.PlaceOf(key) is { } place)) return;
            float top = _rowsAt + place.Top, foot = top + place.Height, was = Down, to = was;
            if (foot > to + Room) to = foot - Room;
            if (top < to) to = top;
            TacSimKitScroll.ScrollTo(_scroll, to, _y, Room);
            if (Mathf.Abs(Down - was) > Moved) _desk.RowsMoved();
        }

        /// <summary>Draws the list. The state comes from <paramref name="view"/>.</summary>
        /// <param name="rows">Null when the server did not say what is in the list, which is not the same as nothing.</param>
        /// <param name="empty">The list's own words for nothing.</param>
        /// <param name="aside">In the head at the right. Null: how many of the rows are here, or when they were read.</param>
        /// <param name="page">For a list that comes in pages, or null.</param>
        public void Draw(PortSectionView view, IReadOnlyList<TacSimKitRow> rows, string empty, string aside = null, TacSimKitPage page = null)
        {
            _drawAgain = () => Draw(view, rows, empty, aside, page);
            Begin();
            LayHead(aside ?? (view.State == PortSectionState.Data ? Aside(view, rows?.Count ?? 0, page != null) : string.Empty));
            Draw(view, rows?.Count, empty, null, page, () => _rows.Draw(rows, _width, isOld: view.Trouble != null));
        }

        /// <summary>Draws the table with the same states around it.</summary>
        /// <param name="rows">Null when the server did not say what is in it.</param>
        /// <param name="emptyAct">Beside the words for nothing, such as "Show all" for a search without a find.</param>
        public void Draw(PortSectionView view, IReadOnlyList<TacSimKitTableRow> rows, string empty, TacSimAct emptyAct = null, TacSimKitPage page = null)
        {
            _drawAgain = () => Draw(view, rows, empty, emptyAct, page);
            Begin();
            // Its head stands in every state, and rows that are not shown now are no longer there to be pressed.
            if (view.State != PortSectionState.Data || rows == null || rows.Count == 0) Table.Draw(NoRows, _width, false);
            Draw(view, rows?.Count, empty, emptyAct, page, () => Table.Draw(rows, _width, isOld: view.Trouble != null));
        }

        /// <summary>Draws one row of the table anew, which its owner has put in the place of the old one in the rows that it gave.</summary>
        /// <returns>False when more than this row changes, or the list has other reasons to draw. Then the owner draws all of it.</returns>
        internal bool DrawRow(TacSimKitTableRow row) =>
            !_missed && !_overIsNew && _box.gameObject.activeInHierarchy && _drawnFor == (Size, Scale) && IsUsed(_rowsBox) && Table.DrawRow(row);

        private void Begin()
        {
            Drawings++;
            _missed = _overIsNew = false;
            _drawnFor = (Size, Scale);
            _width = Size.x;
            Remember();
        }

        private void Draw(PortSectionView view, int? count, string empty, TacSimAct emptyAct, TacSimKitPage page, Func<float> drawRows)
        {
            bool byDesk = _byDesk;
            _used.Clear();
            _rulesUsed = _shapesUsed = 0;
            bool pins = Table != null, has = view.State == PortSectionState.Data;
            // Once, and not under each act that it takes away. Over a table it does not scroll away: the buttons are off and nothing else would say why.
            _y = 0f;
            _at = pins ? _notices : _content;
            string why = !SaysNotices || view.State == PortSectionState.NotHere ? null : _desk.WhyNot;
            if (why != null)
            {
                Rule();
                float high = _offline.Show(why, TacSimKitLine.Tone.Reason, _width - 2f * _side);
                Put(_offline, _offline.Root, _side, _y + 9f);
                _y += high + 18f;
            }
            if (SaysNotices && has && view.Trouble != null) OldNotice(view.Notice);
            float pinned = pins ? _y : 0f;
            Switch(_notices, pins && pinned > 0f);
            TacSimPanelColumn.Stand(_notices, 0f, HeadHigh, _width, pinned);
            _paneTop = HeadHigh + pinned;
            TacSimPanelColumn.Stand(_view, -_reach, _paneTop, _width + 2f * _reach, Room);
            if (pins)
            {
                _at = _content;
                _y = 0f;
            }
            switch (view.State)
            {
                case PortSectionState.Loading:
                    Rule();
                    Says(view.Notice, TacSimPalette.TextSecondary, 12f, 0f, _width - 2f * _side);
                    foreach (float part in Bars) Shapes(part);
                    break;
                case PortSectionState.NotHere:
                    Rule();
                    Says(view.Notice, TacSimPalette.TextSecondary, 10f, 12f, _width - 2f * _side);
                    break;
                case PortSectionState.NoAnswer:
                    Rule();
                    Says(view.Notice, TacSimPalette.Text, 9f, 12f, _width - 2f * _side);
                    ShowTryAgain();
                    Put(_tryAgain, _tryAgain.Root, _side, _y);
                    _y += TacSimKitButton.InRow + 9f;
                    break;
                case PortSectionState.Refused:
                    Trouble(view.Notice, TacSimKitLine.Tone.Refused);
                    break;
                default:
                    ShowRows(view, count, empty, emptyAct, page, drawRows);
                    break;
            }
            End();
            for (int i = _rulesUsed; i < _rules.Count; i++) Switch(_rules[i], false);
            for (int i = _shapesUsed; i < _shapes.Count; i++) Switch(_shapes[i], false);
            Settle(byDesk);
        }

        private bool IsUsed(object part) => _used.Contains(part);

        /// <summary>Takes off the screen what this draw did not show.</summary>
        private void End()
        {
            foreach (var one in new Component[] { _bar, _rowsBox, _says, _foot }) Switch(one, IsUsed(one));
            if (_overBox != null) Switch(_overBox, IsUsed(_overBox));
            foreach (var one in new[] { _offline, _trouble, _pageFailed, _emptyLine })
                if (!IsUsed(one)) one.Show(null, TacSimKitLine.Tone.Quiet, 0f);
            foreach (var one in new[] { _tryAgain, _emptyAct, _page, _pageOut })
                if (!IsUsed(one)) one.Show(null);
        }

        private static void Switch(Component part, bool on) => TacSimKitWords.Switch(part, on);

        /// <summary>Marks a part as shown, and puts it so far from the upper left corner of what is drawn now.</summary>
        private void Put(object part, RectTransform root, float x, float y)
        {
            _used.Add(part);
            if (root.parent != _at) root.SetParent(_at, false);
            var to = new Vector2(x + (_at == _content ? _reach : 0f), -y);
            if (root.anchoredPosition != to) root.anchoredPosition = to;
        }

        /// <summary>The same for a part that is told its size.</summary>
        private void Stand(object part, RectTransform root, float x, float y, float width, float height)
        {
            _used.Add(part);
            if (root.parent != _at) root.SetParent(_at, false);
            TacSimPanelColumn.Stand(root, x + (_at == _content ? _reach : 0f), y, width, height);
        }

        private void ShowRows(PortSectionView view, int? count, string empty, TacSimAct emptyAct, TacSimKitPage page, Func<float> drawRows)
        {
            if (_overHigh > 0f) PutOver(isOld: view.Trouble != null);
            _rowsAt = _y;
            if (count == null || count == 0)
            {
                Rule();
                bool acts = count == 0 && emptyAct != null && emptyAct.Offered;
                float from = _y, wide = _width - 2f * _side;
                if (acts)
                {
                    _emptyAct.Show(emptyAct, wide / 2f);
                    wide -= _emptyAct.Root.sizeDelta.x + 12f;
                }
                Says(count == null ? TacSimFeedWords.UnknownList : empty, TacSimPalette.TextSecondary, 10f, 12f, wide);
                if (acts)
                {
                    _y = Mathf.Max(_y, from + TacSimKitButton.InRow + 12f);
                    Put(_emptyAct, _emptyAct.Root, _side + wide + 12f, from + Mathf.Floor((_y - from - TacSimKitButton.InRow) / 2f));
                    // What its second press does, or why it is off.
                    string says = _emptyAct.Line != _desk.WhyNot ? _emptyAct.Line : string.Empty;
                    float deed = _emptyLine.Show(says, _emptyAct.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, _width - 2f * _side);
                    if (deed > 0f)
                    {
                        Put(_emptyLine, _emptyLine.Root, _side, _y);
                        _y += deed + 12f;
                    }
                }
            }
            else
            {
                // The line under what is pinned, or none: the head of the columns has its own.
                if (Table != null) Rule();
                float high = drawRows();
                Stand(_rowsBox, _rowsBox, 0f, _y, _width, high);
                _y += high;
            }
            string cut = page != null || !view.Data.IsObject ? null : TacSimFeedWords.CutLine(view.Data);
            if (cut != null)
            {
                Rule();
                _foot.text = cut;
                Stand(_foot, _foot.rectTransform, _side, _y + 9f, _width - 2f * _side, 17f);
                _y += 9f + 17f + 9f;
            }
            if (page == null) return;
            Rule();
            _y += 9f;
            if (page.IsOut)
            {
                _pageOut.Pose(new TacSimAct { Label = page.Label, OutWords = PageIsOut, Local = () => { } }, TacSimKitState.Sent);
                PutWide(_pageOut);
                Rule();
                Shapes(Bars[0]);
                return;
            }
            float line = _pageFailed.Show(page.Failed, TacSimKitLine.Tone.Refused, _width - 2f * _side);
            if (line > 0f)
            {
                Put(_pageFailed, _pageFailed.Root, _side, _y + 1f);
                _y += 1f + line + 8f;
            }
            _page.Show(Asks(page.Label, page.Ask));
            PutWide(_page);
        }

        private void PutOver(bool isOld)
        {
            if (_overBox == null)
            {
                _overBox = TacSimBarParts.Box(_content, "OverRows");
                _overBox.SetSiblingIndex(_rowsBox.GetSiblingIndex());
                _overFade = _overBox.gameObject.AddComponent<CanvasGroup>();
            }
            Stand(_overBox, _overBox, 0f, _y, _width, _overHigh);
            _overFade.alpha = isOld ? TacSimKitRows.OldAlpha : 1f;
            _putOver(_overBox, _width);
            _y += _overHigh;
        }

        private void PutWide(TacSimKitButton button)
        {
            button.LayOut(_width - 2f * _side);
            Put(button, button.Root, _side, _y);
            _y += TacSimKitButton.InRow + 9f;
        }

        /// <summary>An act that asks the server for what it shows. Without a connection nobody hears it.</summary>
        private TacSimAct Asks(string label, Action ask) =>
            ask == null || _desk.WhyNot != null ? TacSimAct.Off(label, _desk.WhyNot) : new TacSimAct { Label = label, Local = ask };

        private void ShowTryAgain()
        {
            _tryAgain.Show(Asks(TryAgain, _again));
            _tryAgain.LayOut(_tryAgain.PreferredWidth);
        }

        private void OldNotice(string says)
        {
            float from = _y;
            Trouble(says, TacSimKitLine.Tone.Reason);
            Stand(_bar, _bar.rectTransform, 0f, from + 1f, _width, _y - from - 1f);
            if (_bar.transform.GetSiblingIndex() != 0) _bar.transform.SetSiblingIndex(0);
        }

        private void Trouble(string says, TacSimKitLine.Tone tone)
        {
            Rule();
            ShowTryAgain();
            float button = _tryAgain.PreferredWidth;
            float line = _trouble.Show(says, tone, _width - 2f * _side - 12f - button);
            float high = Mathf.Max(line, TacSimKitButton.InRow);
            Put(_trouble, _trouble.Root, _side, _y + 9f + Mathf.Floor((high - line) / 2f));
            Put(_tryAgain, _tryAgain.Root, _width - _side - button, _y + 9f + Mathf.Floor((high - TacSimKitButton.InRow) / 2f));
            _y += high + 18f;
        }

        private void Says(string words, Color color, float before, float after, float wide)
        {
            if (string.IsNullOrEmpty(words)) return;
            _says.color = color;
            float high = WordLine * TacSimKitWords.Lines(_says, words, wide);
            Stand(_says, _says.rectTransform, _side, _y + before, wide, high);
            _y += before + high + after;
        }

        /// <summary>The line over a part, which takes no room of its own. The head of a table has one already.</summary>
        private void Rule()
        {
            if (Table != null && _y <= 0f && (_at == _notices || _paneTop <= HeadHigh)) return;
            if (_rulesUsed == _rules.Count)
            {
                var made = TacSimBarParts.Box(_at, "Rule").gameObject.AddComponent<Image>();
                made.color = TacSimPalette.Hairline;
                made.raycastTarget = false;
                _rules.Add(made);
            }
            var rule = _rules[_rulesUsed++];
            Switch(rule, true);
            Stand(rule, rule.rectTransform, 0f, _y, _width, 1f);
        }

        /// <summary>The shape of a row that is not here yet: its name, its figure and its button.</summary>
        private void Shapes(float part)
        {
            if (_shapesUsed == _shapes.Count)
            {
                var made = TacSimBarParts.Box(_content, "RowShape");
                for (int i = 0; i < 3; i++)
                {
                    var bar = TacSimBarParts.Box(made, "Bar").gameObject.AddComponent<Image>();
                    TacSimUiTheme.ApplySlotChrome(bar, TacSimPalette.PanelSolid);
                    bar.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.Raised(0.16f), new Color(0f, 0f, 0f, 0f)));
                    bar.raycastTarget = false;
                }
                _shapes.Add(made);
            }
            var shape = _shapes[_shapesUsed++];
            Switch(shape, true);
            float height = TacSimKitRows.ListRow, right = _width - _side;
            Stand(shape, shape, 0f, _y, _width, height);
            void Bar(int at, float x, float width, float high) =>
                TacSimPanelColumn.Stand((RectTransform)shape.GetChild(at), x, Mathf.Floor((height - high) / 2f), width, high);
            float figure = right - 52f - 12f - 60f;
            Bar(0, _side, Mathf.Round((figure - 12f - _side) * part), 10f);
            Bar(1, figure, 60f, 10f);
            Bar(2, right - 52f, 52f, 26f);
            _y += height;
        }

        private void LayHead(string aside)
        {
            if (_aside.text != aside) _aside.text = aside;
            float wide = aside.Length == 0 ? 0f : Mathf.Ceil(_aside.preferredWidth);
            TacSimPanelColumn.Stand(_aside.rectTransform, _width - _side - wide, 0f, wide, Head);
            TacSimPanelColumn.Stand(_title.rectTransform, _side, 0f, Mathf.Max(0f, _width - 2f * _side - (wide > 0f ? wide + 12f : 0f)), Head);
        }

        private string Aside(PortSectionView view, int rows, bool inPages)
        {
            var read = view.Frame?["now_utc"] ?? JsonNode.Null;
            // The hour of the player's own time comes first there.
            if (SaysNotices && view.Trouble != null) return read.IsNumber ? $"read {TacSimOwnTime.Clock(read.AsLong()).Substring(0, 5)}" : string.Empty;
            bool isCut = inPages || view.Data.IsObject && view.Data.Bool("truncated");
            if (!isCut || rows == 0) return string.Empty;
            return view.Data.IsObject && view.Data["total"].IsNumber ? $"{rows} of {view.Data.Long("total")}" : $"{rows} shown";
        }

        // ---- What stays where it is -----------------------------------------------------------------------------

        private float _wasDown;
        private string _waitedAt;
        /// <summary>The rows that could be seen before this draw, and how far down in the box each stood.</summary>
        private readonly List<(string Key, float At)> _seen = new List<(string Key, float At)>();
        private readonly List<TacSimKitPlace> _found = new List<TacSimKitPlace>();
        private Dictionary<(string Key, string Id), TacSimKitPlace> _before = new Dictionary<(string Key, string Id), TacSimKitPlace>();
        private Dictionary<(string Key, string Id), TacSimKitPlace> _places = new Dictionary<(string Key, string Id), TacSimKitPlace>();

        /// <summary>Notes what the player sees now, also after they scrolled.</summary>
        private void Remember()
        {
            _wasDown = Down;
            _waitedAt = null;
            _sawFrom = _paneTop;
            _sawTo = _drawnFoot;
            _seen.Clear();
            (_before, _places) = (_places, _before);
            _places.Clear();
            if (_body == null || _paneTop <= 0f) return;
            float shift = _paneTop + _rowsAt - _wasDown, foot = _drawnFoot;
            foreach (var (key, top, height) in _body.Standing)
            {
                float at = top + shift;
                if (at + height <= _paneTop) continue;
                if (at >= foot) break;
                if (key != null) _seen.Add((key, at));
            }
            if (_body.Armed is { } armed && _seen.Exists(one => one.Key == armed.Key)) _waitedAt = armed.Key;
            _shiftBefore = shift;
        }

        private float _drawnFoot, _shiftBefore;
        /// <summary>Between these two heights in the box the rows could be seen before this draw.</summary>
        private float _sawFrom, _sawTo;

        /// <summary>
        /// Keeps the rows where the player reads them: the one that is pressed right now, the one whose act waits, or did, when it can be seen,
        /// else the first that can. At the
        /// very top nothing is corrected, so that a new row there is seen. Then it holds the presses when an act lies on the screen where it did
        /// not, or where something else hid it, such as a notice that has gone.
        /// </summary>
        private void Settle(bool byDesk)
        {
            float to = _wasDown;
            if (_wasDown > Moved && AnchorNow() is { } anchor) to = _paneTop + _rowsAt + anchor.Top - anchor.At;
            float room = Room;
            var size = new Vector2(_width + _reach, _y);
            if (_content.sizeDelta != size) _content.sizeDelta = size;
            TacSimKitScroll.ScrollTo(_scroll, to, _y, room);
            _drawnFoot = _paneTop + room;

            bool shows = IsUsed(_rowsBox), moved = false;
            _found.Clear();
            if (shows) _body.AddPlaces(_found);
            if (IsUsed(_emptyAct) && _emptyAct.HasOwnId)
            {
                var root = _emptyAct.Root;
                _found.Add(new TacSimKitPlace(string.Empty, _emptyAct.Id, -root.anchoredPosition.y - _rowsAt, root.sizeDelta.y, root.anchoredPosition.x, root.anchoredPosition.x + root.sizeDelta.x));
            }
            float shift = _paneTop + _rowsAt - Down;
            // How far the box itself has moved on the screen since then.
            var by = _placed - _drawnAt;
            _drawnAt = _placed;
            foreach (var place in _found)
            {
                _places[(place.Key, place.Id)] = place;
                // What cannot be seen cannot be under the mouse: a further page at the end holds nothing.
                float at = place.Top + shift;
                if (at + place.Height <= _paneTop || at >= _drawnFoot) continue;
                if (!_before.TryGetValue((place.Key, place.Id), out var before))
                {
                    moved = true;
                    continue;
                }
                float was = before.Top + _shiftBefore;
                bool isUncovered = Mathf.Max(at, _paneTop) + by.y < Mathf.Max(was, _sawFrom) - Moved || Mathf.Min(at + place.Height, _drawnFoot) + by.y > Mathf.Min(was + before.Height, _sawTo) + Moved;
                if (isUncovered || Mathf.Abs(at + by.y - was) > Moved || place.Left + by.x < before.Left - Wider || place.Right + by.x > before.Right + Wider) moved = true;
            }
            if (moved && !byDesk) _desk.RowsMoved();
        }

        private (float Top, float At)? AnchorNow()
        {
            string armed = _desk.Pressing == null ? null : _before.Keys.FirstOrDefault(place => place.Id == _desk.Pressing).Key;
            if (armed == null || !_seen.Exists(one => one.Key == armed)) armed = _body.Armed?.Key;
            if (armed == null || !_seen.Exists(one => one.Key == armed)) armed = _waitedAt;
            if (armed != null && TopOf(armed) is { } top) return (top, _seen.Find(one => one.Key == armed).At);
            foreach (var (key, at) in _seen)
                if (TopOf(key) is { } now) return (now, at);
            return null;
        }

        private float? TopOf(string key)
        {
            if (!IsUsed(_rowsBox)) return null;
            foreach (var row in _body.Standing)
                if (row.Key == key) return row.Top;
            return null;
        }

        // ---- When it is drawn again -----------------------------------------------------------------------------

        /// <summary>The desk says now that the line of an act came or went, and holds the other acts itself.</summary>
        private bool _byDesk;

        private void Changed()
        {
            if (_box == null)
            {
                _desk.OnChanged -= Changed;
                return;
            }
            if (_drawAgain == null) return;
            // Four views of a window can share a desk, and three of them are not seen.
            if (!_box.gameObject.activeInHierarchy)
            {
                _missed = true;
                return;
            }
            _byDesk = _desk.MovesRows;
            try
            {
                _drawAgain();
            }
            finally
            {
                _byDesk = false;
            }
        }

        /// <summary>
        /// In each frame while it is on the screen. It is drawn once when it comes back after something had changed, and when it was drawn for
        /// another size or another scale: a window that is not on the screen has a scale of 1, and its words other widths.
        /// </summary>
        internal void Follow()
        {
            _desk.TickInFrame();
            if (_drawAgain != null && (_missed || _drawnFor.Size != Size || _drawnFor.Scale != Scale)) _drawAgain();
        }
    }

    /// <summary>Tells a list of the kit of each frame in which it can be seen, and that it can be seen again.</summary>
    internal sealed class TacSimKitListFrame : MonoBehaviour
    {
        internal Action On, Came;

        private void OnEnable() => Came?.Invoke();

        private void LateUpdate() => On?.Invoke();
    }

    /// <summary>A pane of the kit that scrolls, with a thin bar at its right edge while there is more than it can show.</summary>
    internal static class TacSimKitScroll
    {
        private const float BarWidth = 4f, BarInset = 4f;

        internal static ScrollRect Make(RectTransform view, RectTransform content)
        {
            var scroll = TacSimScroll.AddTo(view.gameObject);
            scroll.viewport = view;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            var track = TacSimBarParts.Box(view, "ScrollTrack");
            TacSimBarParts.Place(track, new Vector2(1f, 0f), Vector2.one, new Vector2(-BarInset - BarWidth, 2f), new Vector2(-BarInset, -2f));
            track.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            var handle = TacSimBarParts.Box(track, "Handle");
            handle.gameObject.AddComponent<Image>().color = TacSimPalette.Raised(0.40f);
            TacSimScroll.AddBar(scroll, track.gameObject, handle.gameObject);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return scroll;
        }

        /// <summary>Tells the pane how high its content is, and keeps it where the player scrolled it to as far as that is still there.</summary>
        internal static void Fit(ScrollRect scroll, float width, float height, float room)
        {
            scroll.content.sizeDelta = new Vector2(width, height);
            ScrollTo(scroll, scroll.content.anchoredPosition.y, height, room);
        }

        internal static void ScrollTo(ScrollRect scroll, float down, float height, float room)
        {
            var to = new Vector2(scroll.content.anchoredPosition.x, Mathf.Clamp(down, 0f, Mathf.Max(0f, height - room)));
            if (scroll.content.anchoredPosition != to) scroll.content.anchoredPosition = to;
        }
    }
}
