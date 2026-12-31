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
    internal sealed class TacSimKitRows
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
        }

        private readonly RectTransform _into;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimKitRowForm _form;
        private readonly bool _deedOver;
        private readonly List<View> _views = new List<View>();
        private View[] _shown = Array.Empty<View>();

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
                view.Root.gameObject.SetActive(true);
                if (view.Root.GetSiblingIndex() != i) view.Root.SetSiblingIndex(i);
                view.Fade.alpha = isOld ? OldAlpha : 1f;
                view.Key = rows[i].Key;
                view.Row = rows[i];
                view.Top = y;
                view.Height = Lay(view, width);
                TacSimKitWords.Stand(view.Root, 0f, y, width, view.Height);
                y += view.Height;
            }
            foreach (var view in free)
            {
                view.Key = null;
                view.Row = null;
                view.Act.Show(null);
                view.Root.gameObject.SetActive(false);
            }
            return y;
        }

        /// <summary>The key and the place of the row whose act waits for its second press, or null.</summary>
        internal (string Key, float Top, float Height)? Armed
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
            view.Act = new TacSimKitButton(view.Root, "RowAct", _font, _desk, IsCard ? TacSimKitButton.InCard : TacSimKitButton.InRow, ownLine: false);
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

            view.Act.Show(row.Act);
            bool acts = row.Act != null && row.Act.Offered;
            string says = acts && view.Act.Line != _desk.WhyNot ? view.Act.Line : string.Empty;
            bool isDeed = view.Act.State == TacSimKitState.Armed;
            float at = IsCard ? left : pad;
            float under = view.Under.Show(says, isDeed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, width - at - pad);
            // How far down the row itself begins.
            float over = _deedOver && isDeed && under > 0f ? under + UnderCard : 0f;
            float actAt = right, act = 0f;
            if (acts)
            {
                act = Mathf.Min(view.Act.PreferredWidth, Mathf.Floor((right - left) / 2f));
                view.Act.LayOut(act);
                actAt = right - act;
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
    /// answer never looks like an empty list, and where something went wrong there is a way to ask again.
    /// </summary>
    internal sealed class TacSimKitList
    {
        internal const float Head = 36f;
        internal const string TryAgain = "Try again", PageIsOut = "Loading more...";
        private const float Side = TacSimKitRows.Side;
        private const float WordLine = 20f;
        /// <summary>How long the bars are that stand for the words of three rows, in parts of the room.</summary>
        private static readonly float[] Bars = { 0.70f, 0.55f, 0.82f };

        private readonly RectTransform _box;
        private readonly TacSimKitDesk _desk;
        private readonly Action _again;
        private readonly Text _title, _aside, _says, _foot;
        private readonly RectTransform _view, _content, _rowsBox;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitRows _rows;
        private readonly TacSimKitButton _tryAgain, _page, _pageOut;
        private readonly TacSimKitLine _offline, _trouble, _pageFailed;
        private readonly Image _bar;
        private readonly List<Image> _rules = new List<Image>();
        private readonly List<RectTransform> _shapes = new List<RectTransform>();
        private Action _drawAgain;
        private int _rulesUsed, _shapesUsed;
        private float _width, _y;

        /// <param name="box">The panel that the list fills. Its size is that of the list.</param>
        /// <param name="again">Asks the server again.</param>
        public TacSimKitList(RectTransform box, Font font, TacSimKitDesk desk, Action again)
        {
            _box = box;
            _desk = desk;
            _again = again;
            _title = TacSimBarParts.Word(box, font, string.Empty, 15, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_title, TacSimFace.Title);
            _aside = TacSimBarParts.Word(box, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_aside, TacSimFace.Code);

            _view = TacSimBarParts.Box(box, "ListView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimBarParts.Box(_view, "ListContent");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);

            _bar = TacSimBarParts.Box(_content, "TroubleBar").gameObject.AddComponent<Image>();
            _bar.color = TacSimPalette.Raised(0.07f);
            _bar.raycastTarget = false;
            _rowsBox = TacSimBarParts.Box(_content, "ListRows");
            _rows = new TacSimKitRows(_rowsBox, font, desk);
            _says = TacSimBarParts.Word(_content, font, string.Empty, 14, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
            _says.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_says);
            _foot = TacSimBarParts.Word(_content, font, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
            TacSimKitWords.OpenLines(_foot);
            _offline = new TacSimKitLine(_content, font);
            _trouble = new TacSimKitLine(_content, font);
            _pageFailed = new TacSimKitLine(_content, font);
            _tryAgain = new TacSimKitButton(_content, "ListTryAgain", font, desk, TacSimKitButton.InRow, ownLine: false);
            _page = new TacSimKitButton(_content, "ListNextPage", font, desk, TacSimKitButton.InRow, ownLine: false) { Fills = true };
            _pageOut = new TacSimKitButton(_content, "ListPageOut", font, desk, TacSimKitButton.InRow, ownLine: false) { Fills = true };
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
        internal float ContentHeight => _y;

        /// <summary>Draws the list. The state comes from <paramref name="view"/>.</summary>
        /// <param name="rows">Null when the server did not say what is in the list, which is not the same as nothing.</param>
        /// <param name="empty">The list's own words for nothing.</param>
        /// <param name="aside">In the head at the right. Null: how many of the rows are here, or when they were read.</param>
        /// <param name="page">For a list that comes in pages, or null.</param>
        public void Draw(PortSectionView view, IReadOnlyList<TacSimKitRow> rows, string empty, string aside = null, TacSimKitPage page = null)
        {
            _drawAgain = () => Draw(view, rows, empty, aside, page);
            _width = _box.rect.width;
            bool has = view.State == PortSectionState.Data;
            LayHead(aside ?? (has ? Aside(view, rows?.Count ?? 0, page != null) : string.Empty));

            _y = 0f;
            _rulesUsed = _shapesUsed = 0;
            foreach (var one in new Component[] { _bar, _rowsBox, _says, _foot }) one.gameObject.SetActive(false);
            foreach (var one in new[] { _offline, _trouble, _pageFailed }) one.Show(null, TacSimKitLine.Tone.Quiet, 0f);
            foreach (var one in new[] { _tryAgain, _page, _pageOut }) one.Show(null);

            // Once, and not under each act that it takes away.
            string why = view.State == PortSectionState.NotHere ? null : _desk.WhyNot;
            if (why != null)
            {
                Rule();
                float high = _offline.Show(why, TacSimKitLine.Tone.Reason, _width - 2f * Side);
                _offline.Root.anchoredPosition = new Vector2(Side, -_y - 9f);
                _y += high + 18f;
            }
            switch (view.State)
            {
                case PortSectionState.Loading:
                    Rule();
                    Says(view.Notice, TacSimPalette.TextSecondary, 12f, 0f);
                    foreach (float part in Bars) Shapes(part);
                    break;
                case PortSectionState.NotHere:
                    Rule();
                    Says(view.Notice, TacSimPalette.TextSecondary, 10f, 12f);
                    break;
                case PortSectionState.NoAnswer:
                    Rule();
                    Says(view.Notice, TacSimPalette.Text, 9f, 12f);
                    ShowTryAgain();
                    _tryAgain.Root.anchoredPosition = new Vector2(Side, -_y);
                    _y += TacSimKitButton.InRow + 9f;
                    break;
                case PortSectionState.Refused:
                    Trouble(view.Notice, TacSimKitLine.Tone.Refused);
                    break;
                default:
                    if (view.Trouble != null)
                    {
                        float from = _y;
                        Trouble(view.Notice, TacSimKitLine.Tone.Reason);
                        _bar.gameObject.SetActive(true);
                        TacSimKitWords.Stand(_bar.rectTransform, 0f, from + 1f, _width, _y - from - 1f);
                    }
                    ShowRows(view, rows, empty, page);
                    break;
            }
            for (int i = _rulesUsed; i < _rules.Count; i++) _rules[i].gameObject.SetActive(false);
            for (int i = _shapesUsed; i < _shapes.Count; i++) _shapes[i].gameObject.SetActive(false);
            TacSimKitScroll.Fit(_scroll, _width, _y, Mathf.Max(0f, _box.rect.height - Head));
        }

        private void ShowRows(PortSectionView view, IReadOnlyList<TacSimKitRow> rows, string empty, TacSimKitPage page)
        {
            if (rows == null || rows.Count == 0)
            {
                Rule();
                Says(rows == null ? TacSimFeedWords.UnknownList : empty, TacSimPalette.TextSecondary, 10f, 12f);
            }
            else
            {
                _rowsBox.gameObject.SetActive(true);
                float high = _rows.Draw(rows, _width, isOld: view.Trouble != null);
                TacSimKitWords.Stand(_rowsBox, 0f, _y, _width, high);
                _y += high;
            }
            string cut = page != null || !view.Data.IsObject ? null : TacSimFeedWords.CutLine(view.Data);
            if (cut != null)
            {
                Rule();
                _foot.gameObject.SetActive(true);
                _foot.text = cut;
                TacSimKitWords.Stand(_foot.rectTransform, Side, _y + 9f, _width - 2f * Side, 17f);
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
            float line = _pageFailed.Show(page.Failed, TacSimKitLine.Tone.Refused, _width - 2f * Side);
            if (line > 0f)
            {
                _pageFailed.Root.anchoredPosition = new Vector2(Side, -_y - 1f);
                _y += 1f + line + 8f;
            }
            _page.Show(Asks(page.Label, page.Ask));
            PutWide(_page);
        }

        private void PutWide(TacSimKitButton button)
        {
            button.LayOut(_width - 2f * Side);
            button.Root.anchoredPosition = new Vector2(Side, -_y);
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

        private void Trouble(string says, TacSimKitLine.Tone tone)
        {
            Rule();
            ShowTryAgain();
            float button = _tryAgain.PreferredWidth;
            float line = _trouble.Show(says, tone, _width - 2f * Side - 12f - button);
            float high = Mathf.Max(line, TacSimKitButton.InRow);
            _trouble.Root.anchoredPosition = new Vector2(Side, -_y - 9f - Mathf.Floor((high - line) / 2f));
            _tryAgain.Root.anchoredPosition = new Vector2(_width - Side - button, -_y - 9f - Mathf.Floor((high - TacSimKitButton.InRow) / 2f));
            _y += high + 18f;
        }

        private void Says(string words, Color color, float before, float after)
        {
            _says.gameObject.SetActive(!string.IsNullOrEmpty(words));
            if (string.IsNullOrEmpty(words)) return;
            _says.color = color;
            float high = WordLine * TacSimKitWords.Lines(_says, words, _width - 2f * Side);
            TacSimKitWords.Stand(_says.rectTransform, Side, _y + before, _width - 2f * Side, high);
            _y += before + high + after;
        }

        /// <summary>The line over a part, which takes no room of its own.</summary>
        private void Rule()
        {
            if (_rulesUsed == _rules.Count)
            {
                var made = TacSimBarParts.Box(_content, "Rule").gameObject.AddComponent<Image>();
                made.color = TacSimPalette.Hairline;
                made.raycastTarget = false;
                _rules.Add(made);
            }
            var rule = _rules[_rulesUsed++];
            rule.gameObject.SetActive(true);
            TacSimKitWords.Stand(rule.rectTransform, 0f, _y, _width, 1f);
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
            shape.gameObject.SetActive(true);
            float height = TacSimKitRows.ListRow, right = _width - Side;
            TacSimKitWords.Stand(shape, 0f, _y, _width, height);
            void Bar(int at, float x, float width, float high) =>
                TacSimKitWords.Stand((RectTransform)shape.GetChild(at), x, Mathf.Floor((height - high) / 2f), width, high);
            float figure = right - 52f - 12f - 60f;
            Bar(0, Side, Mathf.Round((figure - 12f - Side) * part), 10f);
            Bar(1, figure, 60f, 10f);
            Bar(2, right - 52f, 52f, 26f);
            _y += height;
        }

        private void LayHead(string aside)
        {
            _aside.text = aside;
            float wide = aside.Length == 0 ? 0f : Mathf.Ceil(_aside.preferredWidth);
            TacSimKitWords.Stand(_aside.rectTransform, _width - Side - wide, 0f, wide, Head);
            TacSimKitWords.Stand(_title.rectTransform, Side, 0f, Mathf.Max(0f, _width - 2f * Side - (wide > 0f ? wide + 12f : 0f)), Head);
            TacSimKitWords.Stand(_view, 0f, Head, _width, Mathf.Max(0f, _box.rect.height - Head));
        }

        private static string Aside(PortSectionView view, int rows, bool inPages)
        {
            var read = view.Frame?["now_utc"] ?? JsonNode.Null;
            // The hour of the player's own time comes first there.
            if (view.Trouble != null) return read.IsNumber ? $"read {TacSimOwnTime.Clock(read.AsLong()).Substring(0, 5)}" : string.Empty;
            bool isCut = inPages || view.Data.IsObject && view.Data.Bool("truncated");
            if (!isCut || rows == 0) return string.Empty;
            return view.Data.IsObject && view.Data["total"].IsNumber ? $"{rows} of {view.Data.Long("total")}" : $"{rows} shown";
        }

        private void Changed()
        {
            if (_box == null) _desk.OnChanged -= Changed;
            else _drawAgain?.Invoke();
        }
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

        internal static void ScrollTo(ScrollRect scroll, float down, float height, float room) =>
            scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, Mathf.Clamp(down, 0f, Mathf.Max(0f, height - room)));
    }
}
