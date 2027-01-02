using System;
using System.Collections.Generic;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The window of the trade terminal (boards Exchange, Spreads and Exchange-states): its frame, its head with the ship and the money, and
    /// its tabs. It fills the right area of <see cref="TacSimFrameLayout"/> and grows with the screen. It knows no goods and sends nothing by
    /// itself. The bodies of the tabs are its direct children, and it says how large they are: nobody reads that from a rect.
    /// </summary>
    internal sealed class TacSimTerminal
    {
        internal const string Name = "TradeAndSailingTerminal";
        /// <summary>The names of its buttons in the scene. A tab has the name of its value behind the first one.</summary>
        internal const string TabName = "TradeTab_", HelpName = "TradeHelpBtn", RefreshName = "TradeRefresh", CloseName = "TerminalClose", CreditsName = "TerminalCreditsLink";

        /// <summary>From the window to a body at both sides, at its foot and at its head.</summary>
        internal const float Side = 25f, Foot = 15f, BodyTop = 124f;
        private const float KickerTop = 15f, TitleTop = 31f, TitleHeight = 30f, LabelTop = 17f, CreditsTop = 31f, LineTop = 35f;
        private const float CloseWidth = 97f, CloseTop = 20f, CloseHeight = 36f, CreditsGap = 20f, Gap = 28f, TabsTop = 71f, TabHeight = 40f, TabGap = 24f, Diamond = TacSimKitTable.DiamondSize, Space = 7f;

        private static readonly (TradeTerminalTab Tab, string Words)[] Tabs =
        {
            (TradeTerminalTab.Exchange, "Exchange"), (TradeTerminalTab.History, TacSimTerminalWords.NameOfHistory(isOld: true)), (TradeTerminalTab.Jobs, "Jobs & crew"),
            (TradeTerminalTab.Industry, "Works & yard"), (TradeTerminalTab.Money, "Money"), (TradeTerminalTab.Sailing, "Sailing plan"),
        };

        private sealed class Word
        {
            internal readonly TacSimLogButton Button;
            private readonly Image _open;

            internal Word(Transform root, string name, Font font, string words, Action press)
            {
                Button = new TacSimLogButton(root, name, font, words, 14, FontStyle.Bold, TacSimLogButton.Look.Tab);
                Button.Button.onClick.AddListener(() => press());
                _open = TacSimBarParts.Box(Button.Root, "OpenLine").gameObject.AddComponent<Image>();
                _open.color = TacSimPalette.Cyan;
                _open.raycastTarget = false;
                TacSimBarParts.Place(_open.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f));
                TacSimKitWords.Switch(_open, false);
            }

            internal bool IsOpen
            {
                set
                {
                    if (Button.IsOn != value) Button.IsOn = value;
                    TacSimKitWords.Switch(_open, value);
                }
            }
        }

        private readonly Text _kicker, _creditsLabel, _shipName;
        /// <summary>The line of the ship before, in and behind what the quest needs.</summary>
        private readonly Text[] _shipLine = new Text[3];
        private readonly Image _diamond, _rule, _creditsLine;
        private readonly Button _creditsLink;
        private readonly Button _close;
        private readonly RectTransform _cap;
        private readonly Text _closeWord;
        private readonly float _capWidth;
        private readonly Dictionary<TradeTerminalTab, Word> _tabs = new Dictionary<TradeTerminalTab, Word>();
        private readonly Word _help, _refresh;
        private string _title = string.Empty;
        private bool _hasQuestPart;
        private float _scale = 1f;
        private Canvas _canvas;

        internal TacSimTerminal(Transform hud, Font font, Action<TradeTerminalTab> pick, Action close, Action help, Action refresh)
        {
            var root = TacSimBarParts.Box(hud, Name);
            Root = root.gameObject;
            TacSimBarParts.Place(root, Vector2.zero, Vector2.one, new Vector2(TacSimFrameLayout.RightAreaLeft, TacSimFrameLayout.BottomMargin),
                new Vector2(-TacSimFrameLayout.SideMargin, -TacSimFrameLayout.RightAreaTop));
            var fill = Root.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.TerminalFill);
            TacSimChrome.Put(fill, TacSimChrome.Kind.Panel, TacSimPalette.TerminalFill, 6f).Wear(new TacSimSkin(TacSimPalette.TerminalFill, TacSimPalette.Hairline));

            Text Says(string name, int size, FontStyle style, TextAnchor align, TacSimFace face, Color ink)
            {
                var text = TacSimBarParts.Word(root, font, string.Empty, size, style, align, ink);
                text.name = name;
                TacSimFonts.Wear(text, face);
                return text;
            }
            // The title comes first, and the credits after it: `tools/tacsim-shot` shows them in this order.
            TitleText = Says("TerminalTitle", 26, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimFace.Title, TacSimPalette.Text);
            CreditsText = Says("TerminalCredits", 20, FontStyle.Bold, TextAnchor.MiddleRight, TacSimFace.Readout, TacSimPalette.Green);
            _kicker = Says("TerminalKicker", 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimFace.Label, TacSimPalette.TextMuted);
            _creditsLabel = Says("TerminalCreditsLabel", 11, FontStyle.Bold, TextAnchor.MiddleRight, TacSimFace.Label, TacSimPalette.TextMuted);
            _creditsLabel.text = "Credits".ToUpperInvariant();
            _shipName = Says("TerminalShip", 11, FontStyle.Bold, TextAnchor.MiddleRight, TacSimFace.Label, TacSimPalette.TextMuted);
            for (int i = 0; i < _shipLine.Length; i++)
                _shipLine[i] = Says($"TerminalShipLine_{i}", 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimFace.Number, i == 1 ? TacSimPalette.Amber : TacSimPalette.TextMuted);
            _creditsLink = TacSimBarParts.Flat(root, CreditsName, () => OnCredits?.Invoke());
            _creditsLine = TacSimBarParts.Box(_creditsLink.transform, "Underline").gameObject.AddComponent<Image>();
            _creditsLine.color = TacSimPalette.Green;
            _creditsLine.raycastTarget = false;
            TacSimKitWords.Switch(_creditsLine, false);
            _creditsLink.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) => TacSimKitWords.Switch(_creditsLine, over);
            TacSimKitWords.Switch(_creditsLink, false);
            _diamond = TacSimBarParts.Box(root, "TerminalShipQuest").gameObject.AddComponent<Image>();
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _diamond.color = TacSimPalette.Amber;
            _diamond.raycastTarget = false;

            _close = TacSimBarParts.Flat(root, CloseName, close);
            TacSimPanelColumn.Stand(TacSimLogPanel.Framed(_close.transform, "TerminalCloseFrame", 4f, TacSimBarParts.Clear, TacSimPalette.Raised(0.30f)), 0f, 0f, CloseWidth, CloseHeight);
            _closeWord = TacSimBarParts.Word(_close.transform, font, "Close", 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _cap = TacSimBarParts.Cap(_close.transform, font, "Esc", out _capWidth);

            foreach (var (tab, words) in Tabs) _tabs.Add(tab, new Word(root, TabName + tab, font, words, () => pick(tab)));
            // It comes with its pages (`Offer`).
            TacSimKitWords.Switch(_tabs[TradeTerminalTab.Money].Button.Root, false);
            _refresh = new Word(root, RefreshName, font, "Refresh", refresh);
            _help = new Word(root, HelpName, font, "Help", help);
            _rule = TacSimPanelColumn.Hairline(root);

            (Width, Height) = SizeOn(new Vector2(TacSimScreenFit.BoardWidth, TacSimScreenFit.BoardHeight));
            LayOutHead();
            LayOutTabs();
            Root.SetActive(false);
        }

        internal GameObject Root { get; }
        internal Text TitleText { get; }
        internal Text CreditsText { get; }

        /// <summary>A press on the credits. They are a link once the tab Money is there.</summary>
        internal Action OnCredits { get; set; }

        internal bool Has(TradeTerminalTab tab) => _tabs[tab].Button.Root.gameObject.activeSelf;

        /// <summary>Whether the tab is there, and what it is called. The others close up.</summary>
        internal void Offer(TradeTerminalTab tab, bool isThere, string words)
        {
            var button = _tabs[tab].Button;
            bool isNew = button.Word.text != words || Has(tab) != isThere;
            if (tab == TradeTerminalTab.Money) TacSimKitWords.Switch(_creditsLink, isThere);
            if (!isNew) return;
            button.Say(words);
            TacSimKitWords.Switch(button.Root, isThere);
            LayOutTabs();
        }

        internal bool IsOpen => Root != null && Root.activeSelf;
        /// <summary>It is open, and has not stepped back under another window (<see cref="TacSimWindowRoom"/>). A first press does not live on there.</summary>
        internal bool IsSeen => IsOpen && Root.activeInHierarchy && !(Root.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);

        /// <summary>What <see cref="LayOut"/> has said, and that of the smallest screen until then.</summary>
        internal float Width { get; private set; }
        internal float Height { get; private set; }
        /// <summary>The same of the body of a tab.</summary>
        internal float BodyWidth => Width - 2f * Side;
        internal float BodyHeight => Height - BodyTop - Foot;

        /// <summary>It has another size, or the letters have. The tabs lay out again.</summary>
        internal event Action OnSized;

        private static (float Width, float Height) SizeOn(Vector2 screen)
        {
            var area = TacSimWindowRoom.RightArea(screen).size;
            return (area.x, area.y);
        }

        /// <summary>In each frame, before <see cref="TacSimWindowRoom.Arrange(bool, RectTransform, RectTransform[])"/>, and when it opens.</summary>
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
            LayOutHead();
            LayOutTabs();
            OnSized?.Invoke();
            return true;
        }

        /// <summary>Opens it over the other windows. <see cref="TacSimHudController.CloseTradeTerminal"/> alone closes it.</summary>
        internal void SetOpen(bool open)
        {
            Root.SetActive(open);
            if (open) Root.transform.SetAsLastSibling();
        }

        /// <summary>Puts the body of a tab, or a page over it, in its place.</summary>
        internal void Seat(RectTransform body)
        {
            if (body.parent != Root.transform) body.SetParent(Root.transform, false);
            TacSimBarParts.Place(body, Vector2.zero, Vector2.one, new Vector2(Side, Foot), new Vector2(-Side, -BodyTop));
        }

        /// <summary>Draws the head and the tabs. It writes only what is new.</summary>
        /// <param name="canRefresh">The open tab can be asked for again from the head.</param>
        internal void Show(TacSimTerminalHead head, TradeTerminalTab tab, bool isHelpOpen, bool canRefresh)
        {
            bool moved = Write(_kicker, head.Kicker.ToUpperInvariant()) | Write(CreditsText, head.Credits) | Write(_shipName, head.ShipName.ToUpperInvariant());
            CreditsText.color = head.KnowsCredits ? TacSimPalette.Green : TacSimPalette.TextMuted;
            int from = head.QuestPart?.From ?? head.ShipLine.Length, to = from + (head.QuestPart?.Length ?? 0);
            // Nothing tells how wide a space at the end of a text is, so the gaps are ours.
            moved |= Write(_shipLine[0], head.ShipLine.Substring(0, from).TrimEnd()) | Write(_shipLine[1], head.ShipLine.Substring(from, to - from)) | Write(_shipLine[2], head.ShipLine.Substring(to).TrimStart());
            moved |= _title != head.Title || _hasQuestPart != head.QuestPart.HasValue;
            _title = head.Title;
            _hasQuestPart = head.QuestPart.HasValue;
            if (moved) LayOutHead();
            foreach (var one in _tabs) one.Value.IsOpen = one.Key == tab;
            _help.IsOpen = isHelpOpen;
            TacSimKitWords.Switch(_refresh.Button.Root, canRefresh);
        }

        /// <summary>Whether something can be asked of the server now: <c>Help</c> and <c>Refresh</c> are off without a connection.</summary>
        internal bool CanAsk
        {
            set
            {
                foreach (var word in new[] { _help, _refresh })
                    if (word.Button.Off == value) word.Button.Off = !value;
            }
        }

        private static bool Write(Text text, string words)
        {
            if (text.text == words) return false;
            text.text = words;
            return true;
        }

        private static float WidthOf(Text text) => text.text.Length == 0 ? 0f : Mathf.Ceil(text.preferredWidth);

        private void LayOutHead()
        {
            float right = Width - Side;
            TacSimPanelColumn.Stand((RectTransform)_close.transform, right - CloseWidth, CloseTop, CloseWidth, CloseHeight);
            float word = Mathf.Ceil(_closeWord.preferredWidth), pad = Mathf.Max(0f, Mathf.Floor((CloseWidth - _capWidth - 8f - word) / 2f));
            TacSimPanelColumn.Stand(_cap, pad, (CloseHeight - 22f) / 2f, _capWidth, 22f);
            TacSimPanelColumn.Stand(_closeWord.rectTransform, pad + _capWidth + 8f, 0f, word, CloseHeight);

            right -= CloseWidth + CreditsGap;
            float wide = Mathf.Max(WidthOf(_creditsLabel), WidthOf(CreditsText));
            TacSimPanelColumn.Stand(_creditsLabel.rectTransform, right - wide, LabelTop, wide, 14f);
            TacSimPanelColumn.Stand(CreditsText.rectTransform, right - wide, CreditsTop, wide, 28f);
            float sum = WidthOf(CreditsText), high = CreditsTop + 28f - LabelTop;
            TacSimPanelColumn.Stand((RectTransform)_creditsLink.transform, right - wide, LabelTop, wide, high);
            TacSimPanelColumn.Stand(_creditsLine.rectTransform, wide - sum, high - 2f, sum, 1f);

            right -= wide + Gap;
            float[] parts = { WidthOf(_shipLine[0]), WidthOf(_shipLine[1]), WidthOf(_shipLine[2]) };
            float before = parts[0] > 0f && parts[1] > 0f ? Space : 0f, mark = _hasQuestPart ? before + Diamond + 5f : 0f, after = parts[1] > 0f && parts[2] > 0f ? Space : 0f;
            float x = right - (parts[0] + mark + parts[1] + after + parts[2]), ship = Mathf.Min(x, right - WidthOf(_shipName));
            TacSimPanelColumn.Stand(_shipName.rectTransform, ship, LabelTop, right - ship, 14f);
            TacSimKitWords.Switch(_diamond, _hasQuestPart);
            TacSimPanelColumn.Stand(_diamond.rectTransform, x + parts[0] + before, LineTop + (17f - Diamond) / 2f, Diamond, Diamond);
            for (int i = 0; i < parts.Length; i++)
            {
                x += i == 1 ? mark : i == 2 ? after : 0f;
                TacSimPanelColumn.Stand(_shipLine[i].rectTransform, x, LineTop, parts[i], 17f);
                x += parts[i];
            }

            // The figures stay whole, and the words at the left give way.
            float room = Mathf.Max(0f, ship - Gap - Side);
            string cut = TacSimKitWords.Cut(_title, room, words =>
            {
                TitleText.text = words;
                return Mathf.Ceil(TitleText.preferredWidth);
            });
            TitleText.text = cut;
            TacSimPanelColumn.Stand(TitleText.rectTransform, Side, TitleTop, room, TitleHeight);
            TacSimPanelColumn.Stand(_kicker.rectTransform, Side, KickerTop, room, 14f);
        }

        private void LayOutTabs()
        {
            float x = Side;
            foreach (var (tab, _) in Tabs)
            {
                if (!Has(tab)) continue;
                var button = _tabs[tab].Button;
                float wide = button.WordWidth;
                TacSimPanelColumn.Stand(button.Root, x, TabsTop, wide, TabHeight);
                x += wide + TabGap;
            }
            float right = Width - Side;
            foreach (var word in new[] { _help, _refresh })
            {
                float wide = word.Button.WordWidth;
                TacSimPanelColumn.Stand(word.Button.Root, right - wide, TabsTop, wide, TabHeight);
                right -= wide + TabGap;
            }
            TacSimPanelColumn.Stand(_rule.rectTransform, 1f, TabsTop + TabHeight, Width - 2f, 1f);
        }
    }
}
