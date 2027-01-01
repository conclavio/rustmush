using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the right side of the solar chart shows.</summary>
    internal enum TacSimChartTab { Places, Belts }

    /// <summary>
    /// The window of the solar chart (board C): its frame, its head, and the two choices over its right side. It fills the right area of
    /// <see cref="TacSimFrameLayout"/> and grows with the screen: the square picture first, as far as the height goes, and the right side with
    /// the rest. It knows no chart and sends nothing. It says how large its parts are, and nobody reads that from a rect.
    /// </summary>
    internal sealed class TacSimChart
    {
        internal const string LayerName = "SolarSystemMapOverlay", CardName = "SolarSystemMapCard", CloseName = "ChartClose", TabName = "ChartTab";
        internal const string PlacesTab = "Ports and sites", BeltsTab = "Belts";

        /// <summary>From the window to its parts: at both sides, down to the row of the pills and of the tabs, down to what is under the tabs, and at the foot.</summary>
        internal const float Side = 25f, RowTop = 84f, ContentTop = 130f, Foot = 15f;
        /// <summary>Between the picture and the right side.</summary>
        internal const float Between = 24f;
        /// <summary>What the height and the width keep free beside the picture: the head, the pills, the legend and its lines, and a right side of 482.</summary>
        private const float OverAndUnder = 242f, Beside = 556f;
        private const float KickerTop = 15f, TitleTop = 31f, TitleHeight = 30f, CloseWidth = 97f, CloseTop = 20f, CloseHeight = 36f, Gap = 28f, LineTop = 71f;
        /// <summary>Between the tabs and the line beside them.</summary>
        private const float LineGap = 12f;

        private readonly RectTransform _card;
        private readonly Text _kicker, _title, _tabLine, _closeWord;
        private readonly Button _close;
        private readonly RectTransform _cap;
        private readonly float _capWidth;
        private readonly Image _rule;
        private readonly TacSimKitSegments _tabs;
        private string _says = string.Empty;
        private string[] _lines = Array.Empty<string>();
        private TacSimChartTab _tab;
        private float _scale = 1f;
        private Canvas _canvas;

        internal TacSimChart(Transform hud, Font font, Action<TacSimChartTab> pick, Action close)
        {
            // The layer is as large as the screen, dims nothing and takes no press: the log beside the chart is read and written in while it is open.
            var layer = TacSimBarParts.Box(hud, LayerName);
            Root = layer.gameObject;
            TacSimBarParts.Place(layer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var clear = Root.AddComponent<Image>();
            clear.color = Color.clear;
            clear.raycastTarget = false;

            _card = TacSimBarParts.Box(layer, CardName);
            TacSimBarParts.Place(_card, Vector2.zero, Vector2.one, new Vector2(TacSimFrameLayout.RightAreaLeft, TacSimFrameLayout.BottomMargin),
                new Vector2(-TacSimFrameLayout.SideMargin, -TacSimFrameLayout.RightAreaTop));
            var fill = _card.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.TerminalFill);
            TacSimChrome.Put(fill, TacSimChrome.Kind.Panel, TacSimPalette.TerminalFill, 6f).Wear(new TacSimSkin(TacSimPalette.TerminalFill, TacSimPalette.Hairline));

            Text Says(string name, int size, TextAnchor align, TacSimFace face, Color ink)
            {
                var text = TacSimBarParts.Word(_card, font, string.Empty, size, FontStyle.Bold, align, ink);
                text.name = name;
                TacSimFonts.Wear(text, face);
                return text;
            }
            _title = Says("ChartTitle", 26, TextAnchor.MiddleLeft, TacSimFace.Title, TacSimPalette.Text);
            _kicker = Says("ChartKicker", 11, TextAnchor.MiddleLeft, TacSimFace.Label, TacSimPalette.TextMuted);
            _tabLine = Says("ChartTabLine", 11, TextAnchor.MiddleRight, TacSimFace.Label, TacSimPalette.TextMuted);

            _close = TacSimBarParts.Flat(_card, CloseName, close);
            TacSimPanelColumn.Stand(TacSimLogPanel.Framed(_close.transform, "ChartCloseFrame", 4f, TacSimBarParts.Clear, TacSimPalette.Raised(0.30f)), 0f, 0f, CloseWidth, CloseHeight);
            _closeWord = TacSimBarParts.Word(_close.transform, font, "Close", 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _cap = TacSimBarParts.Cap(_close.transform, font, "Esc", out _capWidth);
            _rule = TacSimPanelColumn.Hairline(_card);

            _tabs = new TacSimKitSegments(_card, TabName, font, id => pick(id == nameof(TacSimChartTab.Belts) ? TacSimChartTab.Belts : TacSimChartTab.Places));
            Sky = TacSimBarParts.Box(_card, "ChartSky");
            Right = TacSimBarParts.Box(_card, "ChartRight");

            (Width, Height) = SizeOn(new Vector2(TacSimScreenFit.BoardWidth, TacSimScreenFit.BoardHeight));
            LayOut();
            Root.SetActive(false);
        }

        /// <summary>The layer, which is active while the chart is open.</summary>
        internal GameObject Root { get; }

        /// <summary>The left side, from the row of the pills down to the foot. It is as wide as the picture.</summary>
        internal RectTransform Sky { get; }
        /// <summary>The right side under the tabs, down to the foot.</summary>
        internal RectTransform Right { get; }

        /// <summary>What <see cref="LayOut(Vector2)"/> has said, and that of the smallest screen until then.</summary>
        internal float Width { get; private set; }
        internal float Height { get; private set; }
        /// <summary>The side of the square picture, which is the width of <see cref="Sky"/> too, and how high that is.</summary>
        internal float SkySize { get; private set; }
        internal float SkyHeight => Height - RowTop - Foot;
        internal float RightWidth { get; private set; }
        internal float RightHeight => Height - ContentTop - Foot;

        internal bool IsOpen => Root != null && Root.activeSelf;
        /// <summary>It is open, and has not stepped back under another window (<see cref="TacSimWindowRoom"/>). A first press does not live on there.</summary>
        internal bool IsSeen => IsOpen && Root.activeInHierarchy && !(Root.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);

        /// <summary>It has another size, or the letters have. All of it is laid out again.</summary>
        internal event Action OnSized;

        private static (float Width, float Height) SizeOn(Vector2 screen)
        {
            var area = TacSimWindowRoom.RightArea(screen).size;
            return (area.x, area.y);
        }

        /// <summary>In each frame, and when it opens.</summary>
        /// <param name="screen">The canvas of the HUD. One that nobody has laid out yet changes nothing.</param>
        /// <returns>Whether it has another size now.</returns>
        internal bool LayOut(Vector2 screen)
        {
            if (screen.x < 1f || screen.y < 1f) return false;
            if (_canvas == null) _canvas = Root.transform.GetComponentInParent<Canvas>();
            float scale = _canvas != null ? _canvas.rootCanvas.scaleFactor : 1f;
            var (width, height) = SizeOn(screen);
            if (width == Width && height == Height && scale == _scale) return false;
            (Width, Height, _scale) = (width, height, scale);
            LayOut();
            OnSized?.Invoke();
            return true;
        }

        internal void SetOpen(bool open)
        {
            Root.SetActive(open);
            if (open) Root.transform.SetAsLastSibling();
        }

        /// <summary>Draws the head and the tabs. It writes only what is new.</summary>
        internal void Show(string kicker, string title, TacSimChartTab tab)
        {
            string capitals = kicker.ToUpperInvariant();
            if (_kicker.text != capitals) _kicker.text = capitals;
            bool moved = _says != title || _tab != tab;
            (_says, _tab) = (title, tab);
            _tabs.Show(new[] { new TacSimKitChoice(nameof(TacSimChartTab.Places), PlacesTab), new TacSimKitChoice(nameof(TacSimChartTab.Belts), BeltsTab) }, tab.ToString());
            if (moved) LayOut();
        }

        /// <summary>
        /// The line at the right end of the row of the tabs, such as the ship and its hold. The first of these that has room there is shown, so
        /// give the longest first. It is not there while the belts are.
        /// </summary>
        internal void ShowTabLine(params string[] longestFirst)
        {
            _lines = longestFirst ?? Array.Empty<string>();
            LayOutTabs();
        }

        /// <summary>All words of the head, a line each, for the tests.</summary>
        internal string Shown => string.Join("\n", _kicker.text, _title.text, _tabLine.text);

        private void LayOut()
        {
            SkySize = Mathf.Max(0f, Mathf.Floor(Mathf.Min(Height - OverAndUnder, Width - Beside)));
            float right = Side + SkySize + Between;
            RightWidth = Mathf.Max(0f, Width - Side - right);
            LayOutHead();
            LayOutTabs();
            TacSimPanelColumn.Stand(_rule.rectTransform, 1f, LineTop, Width - 2f, 1f);
            TacSimPanelColumn.Stand(Sky, Side, RowTop, SkySize, SkyHeight);
            TacSimPanelColumn.Stand(Right, right, ContentTop, RightWidth, RightHeight);
        }

        private void LayOutHead()
        {
            float right = Width - Side;
            TacSimPanelColumn.Stand((RectTransform)_close.transform, right - CloseWidth, CloseTop, CloseWidth, CloseHeight);
            float word = Mathf.Ceil(_closeWord.preferredWidth), pad = Mathf.Max(0f, Mathf.Floor((CloseWidth - _capWidth - 8f - word) / 2f));
            TacSimPanelColumn.Stand(_cap, pad, (CloseHeight - 22f) / 2f, _capWidth, 22f);
            TacSimPanelColumn.Stand(_closeWord.rectTransform, pad + _capWidth + 8f, 0f, word, CloseHeight);

            float room = Mathf.Max(0f, right - CloseWidth - Gap - Side);
            _title.text = TacSimKitWords.Cut(_says, room, words =>
            {
                _title.text = words;
                return Mathf.Ceil(_title.preferredWidth);
            });
            TacSimPanelColumn.Stand(_title.rectTransform, Side, TitleTop, room, TitleHeight);
            TacSimPanelColumn.Stand(_kicker.rectTransform, Side, KickerTop, room, 14f);
        }

        private void LayOutTabs()
        {
            float left = Side + SkySize + Between, right = Width - Side;
            // They are laid out from their right end, and here they begin at the left one.
            float wide = -_tabs.LayOut(0f, RowTop);
            _tabs.LayOut(left + wide, RowTop);
            float from = left + wide + LineGap, room = Mathf.Max(0f, right - from);
            string says = string.Empty;
            if (_tab == TacSimChartTab.Places)
                foreach (string line in _lines)
                {
                    _tabLine.text = says = (line ?? string.Empty).ToUpperInvariant();
                    if (Mathf.Ceil(_tabLine.preferredWidth) <= room) break;
                }
            if (_tabLine.text != says) _tabLine.text = says;
            TacSimPanelColumn.Stand(_tabLine.rectTransform, from, RowTop, room, TacSimKitSegments.Height);
        }
    }
}
