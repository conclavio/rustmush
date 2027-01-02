using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A small button of the log: a word or a shape with a flat fill and a line. It is no act of the kit, since none of these sends
    /// anything that has to wait for an answer.
    /// </summary>
    internal sealed class TacSimLogButton
    {
        internal enum Look
        {
            Tab, Mode, Lined, Chip, Bar,
            /// <summary>A choice of a window that stands by itself, and one in a box with the others (`TacSimKitPills.cs`).</summary>
            Pill, Segment,
            /// <summary>In the list of a chooser: no line, and a light under the mouse.</summary>
            Row
        }

        private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

        private readonly Look _look;
        private readonly TacSimChrome _chrome;
        private readonly Image _shape;
        private bool _over, _held, _isOn, _off, _onRaised;

        internal TacSimLogButton(Transform parent, string name, Font font, string says, int size, FontStyle style, Look look, float radius = 4f, TextAnchor align = TextAnchor.MiddleCenter)
        {
            _look = look;
            Root = TacSimBarParts.Box(parent, name);
            var fill = Root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            _chrome = TacSimChrome.Put(fill, TacSimChrome.Kind.Button, TacSimPalette.PanelSolid, radius);
            Button = Root.gameObject.AddComponent<Button>();
            Button.targetGraphic = fill;
            Button.colors = new ColorBlock
            {
                normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f,
            };
            Root.gameObject.AddComponent<TacSimLogTouch>().On = Touch;
            Word = TacSimBarParts.Word(Root, font, says, size, style, align, TacSimPalette.Text);
            TacSimBarParts.Place(Word.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Paint();
        }

        /// <summary>One with a shape in place of a word. The word is for those who cannot see the shape, and for the tests.</summary>
        internal TacSimLogButton(Transform parent, string name, Font font, TacSimBarParts.Shape shape, float size) : this(parent, name, font, string.Empty, 12, FontStyle.Normal, Look.Lined)
        {
            _shape = TacSimBarParts.Box(Root, "Shape").gameObject.AddComponent<Image>();
            _shape.sprite = TacSimBarParts.Of(shape);
            _shape.raycastTarget = false;
            var middle = new Vector2(0.5f, 0.5f);
            TacSimBarParts.Place(_shape.rectTransform, middle, middle, new Vector2(-size, -size) * 0.5f, new Vector2(size, size) * 0.5f);
            Paint();
        }

        internal RectTransform Root { get; }
        internal Button Button { get; }
        internal Text Word { get; }
        internal float WordWidth => Mathf.Ceil(Word.preferredWidth);

        /// <summary>It is the one that is chosen, or what it opens is open.</summary>
        internal bool IsOn
        {
            get => _isOn;
            set
            {
                _isOn = value;
                Paint();
            }
        }

        internal bool Off
        {
            get => _off;
            set
            {
                _off = value;
                Button.interactable = !value;
                Paint();
            }
        }

        /// <summary>It stands on a raised card, where one that is off is darker than the card.</summary>
        internal bool OnRaised
        {
            set
            {
                _onRaised = value;
                Paint();
            }
        }

        internal TacSimBarParts.Shape Shape
        {
            set => _shape.sprite = TacSimBarParts.Of(value);
        }

        internal void Say(string words, float room = float.MaxValue)
        {
            if (room == float.MaxValue) Word.text = words;
            else Word.text = TacSimKitWords.Cut(words, room, part =>
            {
                Word.text = part;
                return WordWidth;
            });
        }

        private void Touch(bool over, bool held)
        {
            _over = over;
            _held = held;
            Paint();
        }

        private void Paint()
        {
            bool over = _over && !_off, held = _held && !_off;
            Color fill = held ? TacSimPalette.Raised(0.22f) : over ? TacSimPalette.Raised(0.10f) : Clear, line = Clear, words = TacSimPalette.Text;
            switch (_look)
            {
                case Look.Tab:
                    fill = Clear;
                    words = _off ? TacSimPalette.TextOff : _isOn ? TacSimPalette.Text : over ? TacSimPalette.TextSecondary : TacSimPalette.TextMuted;
                    break;
                case Look.Mode:
                    if (_isOn) fill = TacSimPalette.Cyan;
                    words = _isOn ? TacSimPalette.OnCyan : TacSimPalette.TextSecondary;
                    break;
                case Look.Lined:
                    line = _isOn ? TacSimPalette.Cyan : TacSimPalette.Raised(over || held ? 0.60f : 0.40f);
                    break;
                case Look.Chip:
                    if (over || held) fill = TacSimPalette.OnPanel(TacSimPalette.Cyan, held ? 0.24f : 0.12f);
                    line = _off ? TacSimPalette.Raised(0.22f) : TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.40f);
                    words = _off ? TacSimPalette.TextOff : TacSimPalette.CyanLight;
                    break;
                case Look.Pill:
                    if (_isOn) fill = held ? TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.30f) : over ? TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.20f) : TacSimPalette.SelectedFill;
                    line = _isOn ? TacSimPalette.Cyan : TacSimPalette.Raised(_off ? 0.16f : over || held ? 0.60f : 0.30f);
                    words = _off ? TacSimPalette.TextOff : _isOn ? TacSimPalette.Text : TacSimPalette.TextSecondary;
                    break;
                case Look.Row:
                    if (_isOn && !over && !held) fill = TacSimPalette.SelectedFill;
                    words = _off ? TacSimPalette.TextOff : TacSimPalette.Text;
                    break;
                case Look.Segment:
                    if (_isOn) fill = TacSimPalette.Text;
                    else if (_off && _onRaised) fill = TacSimPalette.PanelSolid;
                    words = _isOn ? TacSimPalette.OnLight : _off ? TacSimPalette.TextOff : TacSimPalette.TextSecondary;
                    break;
                default:
                    fill = TacSimPalette.OnPanel(TacSimPalette.Cyan, held ? 0.30f : over ? 0.20f : 0.12f);
                    line = TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.50f);
                    words = TacSimPalette.CyanLight;
                    break;
            }
            _chrome.Wear(new TacSimSkin(fill, line));
            Word.color = words;
            if (_shape != null) _shape.color = words;
        }
    }

    /// <summary>Tells a button of the log of the pointer.</summary>
    internal sealed class TacSimLogTouch : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        internal Action<bool, bool> On;
        private bool _over, _held;

        public void OnPointerEnter(PointerEventData eventData) => Set(true, _held);
        public void OnPointerExit(PointerEventData eventData) => Set(false, _held);
        public void OnPointerDown(PointerEventData eventData) => Set(_over, true);
        public void OnPointerUp(PointerEventData eventData) => Set(_over, false);

        // A chip that goes away under the pointer gets no exit.
        private void OnDisable() => Set(false, false);

        private void Set(bool over, bool held)
        {
            if (_over == over && _held == held) return;
            _over = over;
            _held = held;
            On?.Invoke(over, held);
        }
    }

    /// <summary>
    /// The panel of the log at the lower left: its tabs, the search, the pane with the lines, the place for what is offered, and the box
    /// that the player writes in. It only draws and says what was pressed. <see cref="TacSimHudController"/> knows what is open, and
    /// <see cref="TacSimCommsLog"/> has the lines.
    /// </summary>
    internal sealed class TacSimLogPanel
    {
        internal const string Name = "CommsDrawer";
        internal static readonly string[] TabWords = { "ALL", "LOCAL", "COMMS", "COMBAT", "SYSTEM" };
        internal static readonly string[] TabNames = { "All", "Local", "Comms", "Combat", "System" };
        internal static readonly string[] ModeWords = { "Command", "Say", "Pose", "Page" };

        /// <summary>The heights of the parts, with the line under the first two.</summary>
        internal const float HeadHeight = 39f, SearchHeight = 47f, BoxHeight = 69f, BarHeight = 32f;
        /// <summary>From the foot of the panel to the box, and from its sides.</summary>
        internal const float BoxMargin = 10f;
        /// <summary>The least that stays of the lines when something else asks for room: four of them.</summary>
        internal const float FewestLines = 84f;
        /// <summary>From the edges of the panel to the card of a question, which is as wide as the rows of the offers.</summary>
        private const float QuestionMargin = 12f;
        private const float BarGap = 8f, BarTakes = BarHeight + BarGap;
        private const float LeadWidth = 190f;
        private const int TroubleSize = 13;

        private readonly RectTransform _head;
        private readonly List<TacSimLogButton> _tabs = new List<TacSimLogButton>();
        private readonly List<Image> _dots = new List<Image>();
        private readonly List<Image> _openLines = new List<Image>();
        private readonly TacSimLogButton _size;
        private readonly TacSimLogButton _find;
        private readonly RectTransform _searchBox;
        private readonly Text _count;
        private readonly TacSimLogButton _clear;
        private readonly TacSimLogButton _times;
        private readonly RectTransform _box;
        private readonly List<TacSimLogButton> _modes = new List<TacSimLogButton>();
        private readonly Text _trouble;
        private readonly Text _lead;
        private readonly Text _hint;
        private readonly Button _enter;
        private readonly Text _enterWord;
        private readonly float _enterWidth;
        private readonly TacSimLogButton _newBelow;
        private float _troubleHeight;

        internal TacSimLogPanel(Transform hud, Font font)
        {
            Root = TacSimBarParts.Box(hud, Name);
            Root.anchorMin = Root.anchorMax = Vector2.zero;
            var fill = Root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelFill);
            // One step stronger than the line of the other panels, since the player writes here.
            fill.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.PanelFill, TacSimPalette.Raised(0.30f)));

            _head = TacSimBarParts.Box(Root, "LogHead");
            TacSimBarParts.Place(_head, Vector2.up, Vector2.one, new Vector2(1f, -HeadHeight), Vector2.zero);
            Rule(_head);
            for (int i = 0; i < TabWords.Length; i++)
            {
                var tab = (ChatLogTab)i;
                var button = new TacSimLogButton(_head, $"LogTab_{TabNames[i]}", font, TabWords[i], 12, FontStyle.Bold, TacSimLogButton.Look.Tab, 4f, TextAnchor.MiddleLeft);
                // The words of a button are no caption by themselves.
                TacSimFonts.Wear(button.Word, TacSimFace.Label);
                button.Button.onClick.AddListener(() => OnTab?.Invoke(tab));
                var dot = TacSimBarParts.Box(button.Root, "UnreadDot").gameObject.AddComponent<Image>();
                dot.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
                dot.color = TacSimPalette.Cyan;
                dot.raycastTarget = false;
                var open = TacSimBarParts.Box(button.Root, "OpenLine").gameObject.AddComponent<Image>();
                open.color = TacSimPalette.Cyan;
                open.raycastTarget = false;
                TacSimBarParts.Place(open.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f));
                _tabs.Add(button);
                _dots.Add(dot);
                _openLines.Add(open);
            }
            _find = new TacSimLogButton(_head, "LogSearch", font, TacSimBarParts.Shape.Glass, 17f);
            _find.Button.onClick.AddListener(() => OnFind?.Invoke());
            _size = new TacSimLogButton(_head, "LogSize", font, TacSimBarParts.Shape.ChevronsUp, 16f);
            _size.Button.onClick.AddListener(() => OnSize?.Invoke());
            TacSimBarParts.Place(_find.Root, Vector2.one, Vector2.one, new Vector2(-79f, -34f), new Vector2(-51f, -6f));
            TacSimBarParts.Place(_size.Root, Vector2.one, Vector2.one, new Vector2(-39f, -34f), new Vector2(-11f, -6f));

            SearchRow = TacSimBarParts.Box(Root, "LogSearchRow");
            TacSimBarParts.Place(SearchRow, Vector2.up, Vector2.one, new Vector2(1f, -HeadHeight - SearchHeight), new Vector2(-1f, -HeadHeight));
            Rule(SearchRow);
            _searchBox = Framed(SearchRow, "LogSearchBox", 4f, TacSimPalette.Raised(0.05f), TacSimPalette.Cyan);
            var glass = TacSimBarParts.Box(_searchBox, "Shape").gameObject.AddComponent<Image>();
            glass.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Glass);
            glass.color = TacSimPalette.Text;
            glass.raycastTarget = false;
            TacSimKitWords.Stand(glass.rectTransform, 7f, 6.5f, 17f, 17f);
            Search = Field(_searchBox, "LogSearchField", font, "Find in the log", 13);
            _count = TacSimBarParts.Word(_searchBox, font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_count, TacSimFace.Code);
            _clear = new TacSimLogButton(_searchBox, "LogSearchClear", font, "×", 16, FontStyle.Normal, TacSimLogButton.Look.Tab);
            _clear.Button.onClick.AddListener(() => OnClear?.Invoke());
            _times = new TacSimLogButton(SearchRow, "LogTimes", font, "Times: on", 12, FontStyle.Bold, TacSimLogButton.Look.Lined);
            _times.Button.onClick.AddListener(() => OnTimes?.Invoke());
            SearchRow.gameObject.SetActive(false);

            Pane = TacSimBarParts.Box(Root, "CommsViewport");
            var clear = Pane.gameObject.AddComponent<Image>();
            clear.color = TacSimBarParts.Clear;
            // A new line draws this canvas again, and not all of the HUD.
            var canvas = Pane.gameObject.AddComponent<Canvas>();
            canvas.vertexColorAlwaysGammaSpace = true;
            Pane.gameObject.AddComponent<GraphicRaycaster>();
            Scroll = TacSimLogRows.AddPane(Pane.gameObject);
            var fade = TacSimBarParts.Box(Pane, "Fade").gameObject.AddComponent<Image>();
            fade.sprite = FadeSprite;
            fade.color = TacSimPalette.PanelSolid;
            fade.raycastTarget = false;
            TacSimBarParts.Place(fade.rectTransform, Vector2.up, Vector2.one, new Vector2(1f, -TacSimLogRows.Fade), new Vector2(-1f, 0f));
            var track = TacSimBarParts.Box(Pane, "CommsScrollbar");
            TacSimBarParts.Place(track, new Vector2(1f, 0f), Vector2.one, new Vector2(-9f, 4f), new Vector2(-3f, -4f));
            // It has to be there for the mouse, and nothing is drawn of it.
            track.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            var handle = TacSimBarParts.Box(track, "Handle").gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyBarFillChrome(handle, TacSimPalette.Raised(0.35f));
            handle.raycastTarget = true;
            TacSimScroll.AddBar(Scroll, track.gameObject, handle.gameObject);
            Scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            QuestionSlot = TacSimBarParts.Box(Root, "QuestionSlot");
            OfferSlot = TacSimBarParts.Box(Root, "OfferSlot");
            _newBelow = new TacSimLogButton(Root, "LogNewBelow", font, string.Empty, 13, FontStyle.Bold, TacSimLogButton.Look.Bar);
            _newBelow.Root.gameObject.SetActive(false);

            _box = Framed(Root, "LogInput", 5f, TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.07f), TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.60f));
            var modes = TacSimBarParts.Box(_box, "LogModes");
            TacSimBarParts.Place(modes, Vector2.up, Vector2.one, new Vector2(1f, -30f), new Vector2(-1f, -1f));
            float x = 5f;
            for (int i = 0; i < ModeWords.Length; i++)
            {
                var mode = (LogInputMode)i;
                var button = new TacSimLogButton(modes, $"LogMode_{ModeWords[i]}", font, ModeWords[i], 12, FontStyle.Bold, TacSimLogButton.Look.Mode, 3f);
                button.Button.onClick.AddListener(() => OnMode?.Invoke(mode));
                float wide = button.WordWidth + 18f;
                TacSimKitWords.Stand(button.Root, x, 5f, wide, 24f);
                x += wide + 2f;
                _modes.Add(button);
            }
            var palette = TacSimBarParts.Flat(modes, "LogPalette", () => OnPalette?.Invoke());
            var paletteWord = TacSimBarParts.Word(palette.transform, font, "Palette", 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            var cap = TacSimBarParts.Cap(palette.transform, font, "Ctrl K", out float capWidth);
            float word = Mathf.Ceil(paletteWord.preferredWidth);
            TacSimBarParts.Place((RectTransform)palette.transform, Vector2.one, Vector2.one, new Vector2(-6f - capWidth - 6f - word - 4f, -29f), new Vector2(-6f, -5f));
            TacSimKitWords.Stand(paletteWord.rectTransform, 4f, 0f, word, 24f);
            TacSimKitWords.Stand(cap, 4f + word + 6f, 1f, capWidth, 22f);

            _trouble = TacSimBarParts.Word(_box, font, string.Empty, TroubleSize, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Text);
            _trouble.name = "LogTrouble";
            _trouble.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_trouble);
            _trouble.gameObject.SetActive(false);

            _lead = TacSimBarParts.Word(_box, font, ">", 14, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Cyan);
            _lead.name = "LogLead";
            Input = Field(_box, "LogField", font, string.Empty, 14, keepsWords: true);
            TacSimFonts.WearCode(Input);
            _hint = (Text)Input.placeholder;
            _enter = TacSimBarParts.Flat(_box, "LogEnter", () => OnEnter?.Invoke());
            var enterCap = TacSimBarParts.Cap(_enter.transform, font, "Enter", out _enterWidth);
            TacSimKitWords.Stand(enterCap, 0f, 0f, _enterWidth, 22f);
            _enterWord = enterCap.GetComponentInChildren<Text>();
            TacSimBarParts.Place((RectTransform)_enter.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-9f - _enterWidth, 9f), new Vector2(-9f, 31f));
        }

        internal event Action<ChatLogTab> OnTab;
        internal event Action<LogInputMode> OnMode;
        internal event Action OnFind, OnSize, OnClear, OnTimes, OnPalette, OnEnter;

        internal RectTransform Root { get; }
        internal RectTransform SearchRow { get; }
        internal RectTransform Pane { get; }
        internal ScrollRect Scroll { get; }
        /// <summary>A question of the game that waits, over the offers.</summary>
        internal RectTransform QuestionSlot { get; }
        internal RectTransform OfferSlot { get; }
        internal InputField Input { get; }
        internal InputField Search { get; }
        /// <summary>The bar that tells of new lines below what the player reads.</summary>
        internal Button NewBelow => _newBelow.Button;

        /// <summary>How far up the foot of the offers stands, over the box.</summary>
        internal float OfferFoot => BoxMargin + BoxHeight + _troubleHeight;

        // ---- Where the parts stand ----------------------------------------------------------------------------

        /// <summary>What is left for a question and the offers, so that some lines stay over them, and what of it the offers can have.</summary>
        internal float Room => Mathf.Max(0f, Root.offsetMax.y - Root.offsetMin.y - Above - OfferFoot - FewestLines);
        internal float OfferRoom => Mathf.Max(0f, Room - _question);
        private float _question;

        private float Above => HeadHeight + (SearchRow.gameObject.activeSelf ? SearchHeight : 0f);

        /// <summary>Puts the panel and its parts in place.</summary>
        /// <param name="top">How far up the panel reaches from the lower edge of the screen.</param>
        /// <param name="offers">The height of what is offered.</param>
        /// <param name="question">The height of the question over it.</param>
        /// <param name="newBelow">Whether the bar with the new lines shows. It lies over the lines when they have no room to give.</param>
        /// <returns>How far the foot of the lines went up.</returns>
        internal float LayOut(float top, float offers, float question, bool newBelow)
        {
            _question = question;
            Move(Root, new Vector2(TacSimFrameLayout.SideMargin, TacSimFrameLayout.BottomMargin), new Vector2(TacSimFrameLayout.ColumnRight, top));
            float height = top - TacSimFrameLayout.BottomMargin, foot = OfferFoot + offers;
            Move(OfferSlot, new Vector2(BoxMargin, OfferFoot), new Vector2(-BoxMargin, foot), new Vector2(0f, 0f), new Vector2(1f, 0f));
            Move(QuestionSlot, new Vector2(QuestionMargin, foot), new Vector2(-QuestionMargin, foot + question), new Vector2(0f, 0f), new Vector2(1f, 0f));
            foot += question;
            Move(_box, new Vector2(BoxMargin, BoxMargin), new Vector2(-BoxMargin, OfferFoot), new Vector2(0f, 0f), new Vector2(1f, 0f));
            Move(_newBelow.Root, new Vector2(BoxMargin, foot + BarGap), new Vector2(-BoxMargin, foot + BarTakes), new Vector2(0f, 0f), new Vector2(1f, 0f));
            if (newBelow && height - Above - foot - BarTakes >= FewestLines) foot += BarTakes;
            // The offers can stand there from a time when the log was higher.
            foot = Mathf.Min(foot, height - Above - TacSimLogRows.LineHeight);
            float rose = foot - Pane.offsetMin.y;
            Move(Pane, new Vector2(0f, foot), new Vector2(0f, -Above), Vector2.zero, Vector2.one);
            return rose;
        }

        private static void Move(RectTransform one, Vector2 offsetMin, Vector2 offsetMax) => Move(one, offsetMin, offsetMax, Vector2.zero, Vector2.zero);

        /// <summary>This runs in each frame, and what does not move is not laid out again.</summary>
        private static void Move(RectTransform one, Vector2 offsetMin, Vector2 offsetMax, Vector2 anchorMin, Vector2 anchorMax)
        {
            if (one.anchorMin != anchorMin) one.anchorMin = anchorMin;
            if (one.anchorMax != anchorMax) one.anchorMax = anchorMax;
            if (one.offsetMin != offsetMin) one.offsetMin = offsetMin;
            if (one.offsetMax != offsetMax) one.offsetMax = offsetMax;
        }

        // ---- What they say ------------------------------------------------------------------------------------

        internal void ShowTabs(ChatLogTab open, Func<ChatLogTab, bool> unread)
        {
            float x = 14f;
            for (int i = 0; i < _tabs.Count; i++)
            {
                bool isOpen = i == (int)open, dotted = !isOpen && unread((ChatLogTab)i);
                _tabs[i].IsOn = isOpen;
                _dots[i].enabled = dotted;
                _openLines[i].enabled = isOpen;
                float word = _tabs[i].WordWidth, wide = word + (dotted ? 10f : 0f);
                TacSimKitWords.Stand(_tabs[i].Root, x, 0f, wide, HeadHeight - 1f);
                TacSimKitWords.Stand(_dots[i].rectTransform, word + 4f, 16f, 6f, 6f);
                x += wide + 12f;
            }
        }

        /// <param name="isOpen">The log is the high one, and a press makes it low.</param>
        internal void ShowSize(bool isOpen) => _size.Shape = isOpen ? TacSimBarParts.Shape.ChevronsDown : TacSimBarParts.Shape.ChevronsUp;

        /// <param name="count">How many lines are found, or nothing while nothing is asked for.</param>
        internal void ShowSearch(bool isOpen, string count, bool withTimes)
        {
            _find.IsOn = isOpen;
            if (SearchRow.gameObject.activeSelf != isOpen) SearchRow.gameObject.SetActive(isOpen);
            _times.Say(withTimes ? "Times: on" : "Times: off");
            _count.text = count;
            bool asks = Search.text.Length > 0;
            _clear.Root.gameObject.SetActive(asks);
            const float row = TacSimFrameLayout.ColumnWidth - 2f;
            float times = _times.WordWidth + 20f, field = row - 2f * 9f - 6f - times;
            TacSimKitWords.Stand(_searchBox, 9f, 8f, field, 30f);
            TacSimKitWords.Stand(_times.Root, 9f + field + 6f, 9f, times, 28f);
            float right = field - 6f;
            if (asks)
            {
                TacSimKitWords.Stand(_clear.Root, right - 18f, 6f, 18f, 18f);
                right -= 22f;
            }
            float counted = count.Length == 0 ? 0f : Mathf.Ceil(_count.preferredWidth);
            TacSimKitWords.Stand(_count.rectTransform, right - counted, 0f, counted, 30f);
            TacSimKitWords.Stand((RectTransform)Search.transform, 31f, 0f, Mathf.Max(40f, right - counted - 8f - 31f), 30f);
        }

        /// <param name="lit">The mode that the line has now.</param>
        /// <param name="to">Who gets a page, or nothing.</param>
        internal void ShowMode(LogInputMode lit, string to)
        {
            for (int i = 0; i < _modes.Count; i++) _modes[i].IsOn = i == (int)lit;
            bool isCommand = lit == LogInputMode.Command;
            _lead.fontSize = isCommand ? 14 : 13;
            TacSimFonts.Wear(_lead, isCommand ? TacSimFace.Readout : TacSimFace.Strong);
            string says = isCommand ? ">" : lit == LogInputMode.Page && !string.IsNullOrEmpty(to) ? $"Page to {to}" : ModeWords[(int)lit];
            _lead.text = TacSimKitWords.Cut(says, LeadWidth, part =>
            {
                _lead.text = part;
                return _lead.preferredWidth;
            });
            _hint.text = lit switch
            {
                LogInputMode.Say => "what you say to the room",
                LogInputMode.Pose => "what you do",
                LogInputMode.Page => string.IsNullOrEmpty(to) ? "name = message" : "your message",
                _ => "look, +coop, +market/list",
            };
            float lead = Mathf.Ceil(_lead.preferredWidth);
            var foot = Vector2.zero;
            TacSimBarParts.Place(_lead.rectTransform, foot, foot, new Vector2(11f, 1f), new Vector2(11f + lead, 39f));
            TacSimBarParts.Place((RectTransform)Input.transform, foot, new Vector2(1f, 0f), new Vector2(11f + lead + 8f, 5f), new Vector2(-9f - _enterWidth - 8f, 35f));
        }

        /// <summary>Says over the field why nothing can be sent. The words in the field stay, and Enter does nothing until then.</summary>
        internal void ShowTrouble(string says)
        {
            says ??= string.Empty;
            bool any = says.Length > 0;
            if (_enter.interactable == any)
            {
                _enter.interactable = !any;
                _enterWord.color = any ? TacSimPalette.TextOff : TacSimPalette.Text;
            }
            if (_trouble.text == says && _trouble.gameObject.activeSelf == any) return;
            _trouble.gameObject.SetActive(any);
            const float wide = TacSimFrameLayout.ColumnWidth - 2f * BoxMargin - 22f;
            float lines = any ? TacSimKitLine.LineHeight * TacSimKitWords.Lines(_trouble, says, wide) : 0f;
            if (!any) _trouble.text = says;
            _troubleHeight = any ? lines + 7f : 0f;
            TacSimKitWords.Stand(_trouble.rectTransform, 11f, 37f, wide, lines);
        }

        internal string Trouble => _trouble.gameObject.activeSelf ? _trouble.text : string.Empty;
        internal string Lead => _lead.text;
        internal string Count => _count.text;

        // ---- What they are made of ----------------------------------------------------------------------------

        internal static RectTransform Framed(Transform parent, string name, float radius, Color fill, Color line)
        {
            var box = TacSimBarParts.Box(parent, name);
            var image = box.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(image, TacSimPalette.PanelSolid);
            TacSimChrome.Put(image, TacSimChrome.Kind.Button, TacSimPalette.PanelSolid, radius).Wear(new TacSimSkin(fill, line));
            return box;
        }

        private static void Rule(Transform under)
        {
            var rule = TacSimBarParts.Box(under, "Rule").gameObject.AddComponent<Image>();
            rule.color = TacSimPalette.Hairline;
            rule.raycastTarget = false;
            TacSimBarParts.Place(rule.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 1f));
        }

        internal static InputField Field(Transform parent, string name, Font font, string hint, int size, bool keepsWords = false)
        {
            var box = TacSimBarParts.Box(parent, name);
            box.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            var field = keepsWords ? TacSimTextFields.AddLineTo(box.gameObject) : TacSimTextFields.AddTo(box.gameObject);
            var empty = TacSimBarParts.Word(box, font, hint, size, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextOff);
            var typed = TacSimBarParts.Word(box, font, string.Empty, size, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            foreach (var text in new[] { empty, typed }) TacSimBarParts.Place(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            // What is longer than the field moves in it, and the engine asks for these two for that.
            typed.horizontalOverflow = HorizontalWrapMode.Wrap;
            typed.verticalOverflow = VerticalWrapMode.Truncate;
            field.targetGraphic = box.GetComponent<Image>();
            field.placeholder = empty;
            field.textComponent = typed;
            field.customCaretColor = true;
            field.caretColor = TacSimPalette.Cyan;
            field.selectionColor = TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.40f);
            return field;
        }

        private static Sprite _fade;

        /// <summary>White, from nothing at the foot to all of it at the top.</summary>
        internal static Sprite FadeSprite
        {
            get
            {
                if (_fade != null) return _fade;
                const int high = 32;
                var texture = new Texture2D(1, high, TextureFormat.RGBA32, false) { name = "TacSimLogFade", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                texture.SetPixels32(Enumerable.Range(0, high).Select(y => new Color32(255, 255, 255, (byte)(255 * y / (high - 1)))).ToArray());
                texture.Apply(false, false);
                return _fade = Sprite.Create(texture, new Rect(0f, 0f, 1f, high), new Vector2(0.5f, 0.5f), 100f);
            }
        }
    }
}
