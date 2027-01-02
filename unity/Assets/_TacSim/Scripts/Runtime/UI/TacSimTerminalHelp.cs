using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The help page of the trade terminal. It stands in place of the body of the open tab: the window takes that off the screen meanwhile
    /// (<see cref="IsOpen"/>). It says that it waits for the page, and that no answer came. It never reads one: the window gives it the title
    /// and the page (<see cref="TacSimHudController.TryShowTradeHelp"/>).
    /// </summary>
    internal sealed class TacSimTerminalHelp
    {
        // Review B-158 / B-175: Only strip actual Unity rich-text tags — never delete server command placeholders like `<hull>` or `<qty>`.
        private static readonly Regex Tags = new Regex(@"</?(?:color(?:=[^>]*)?|b|i|size(?:=[^>]*)?|material(?:=[^>]*)?|quad(?:\s+[^>]*)?)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal const string Name = "TradeHelpView", CloseName = "TradeHelpClose", AgainName = "TradeHelpAgain", ContentName = "TradeHelpContent", SaysName = "TradeHelpSays";
        internal const string Loading = "Loading...", NoAnswer = "No answer from the game.";
        internal const float AnswerSeconds = PortFeedStore.AnswerMs / 1000f;
        /// <summary>How long a page that nobody waits for any more is still taken for the answer to the button.</summary>
        internal const float LateSeconds = 30f;
        /// <summary>The second press of a double click does not close what the first one has opened.</summary>
        internal const float DoubleClickSeconds = 0.35f;
        /// <summary>A line of the page is no wider than this on a wide screen, where nobody would find the start of the next one.</summary>
        internal const float Widest = 860f;
        private const float Side = 16f, HeadHeight = 48f, Air = 14f, Between = 18f;

        /// <summary>
        /// The page in `docs/help` that holds the rules of a trade tab. Rules text is written once, there
        /// (Q-53-3). The web's twin is `tradeHelp.ts`.
        /// </summary>
        internal static string PageFor(TradeTerminalTab tab) => tab switch
        {
            TradeTerminalTab.Prices => "exchange",
            TradeTerminalTab.Jobs => "exchange",
            TradeTerminalTab.Money => "exchange",
            TradeTerminalTab.Industry => "works",
            TradeTerminalTab.Sailing => "orders",
            _ => "trade",
        };

        internal static string StripRichTags(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            string stripped = Tags.Replace(line, string.Empty);
            // Restore angle-bracket server placeholders escaped by `MushProtocol.EscapeUnityRichText` (`‹hull›` -> `<hull>`).
            if (stripped.IndexOf('‹') >= 0 || stripped.IndexOf('›') >= 0)
                stripped = stripped.Replace('‹', '<').Replace('›', '>');
            return stripped;
        }

        private enum Is { Closed, Waiting, Unanswered, Page }

        private readonly TacSimTerminal _terminal;
        private readonly Action<string> _ask;
        private readonly Action _changed;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimPanelText _title, _says;
        private readonly TacSimKitButton _close, _again;
        private readonly Image _rule;
        private readonly RectTransform _view, _content;
        private readonly ScrollRect _scroll;
        private readonly Font _font;
        private readonly List<TacSimPanelText> _sections = new List<TacSimPanelText>();
        private Is _is;
        private string _page = string.Empty, _head = string.Empty, _body = string.Empty;
        /// <summary>The page that the button has asked for and that did not come yet, or null.</summary>
        private string _out;
        private float _askedAt, _openedAt;

        /// <param name="ask">Asks the server for a page of this name.</param>
        /// <param name="changed">It opened or closed.</param>
        internal TacSimTerminalHelp(TacSimTerminal terminal, Font font, Func<string> whyNot, Action<string> ask, Action changed)
        {
            (_terminal, _font, _ask, _changed) = (terminal, font, ask, changed);
            var root = TacSimBarParts.Box(terminal.Root.transform, Name);
            Root = root.gameObject;
            terminal.Seat(root);
            var fill = Root.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelSolid);
            TacSimChrome.Put(fill, TacSimChrome.Kind.Panel, TacSimPalette.PanelSolid, 6f).Wear(new TacSimSkin(TacSimPalette.PanelSolid, TacSimPalette.Hairline));

            _title = new TacSimPanelText(root, font, 20, 28f, TacSimFace.Title, TacSimPalette.Text);
            _title.Text.name = "TradeHelpTitle";
            _says = new TacSimPanelText(root, font, 14, 21f, TacSimFace.Body, TacSimPalette.TextSecondary);
            _says.Text.name = SaysName;
            _desk = new TacSimKitDesk(ask, whyNot, () => IsOpen && _terminal.IsSeen);
            _close = new TacSimKitButton(root, CloseName, font, _desk, TacSimKitButton.InCard, ownLine: false);
            _again = new TacSimKitButton(root, AgainName, font, _desk, TacSimKitButton.InCard, listens: false);
            _rule = TacSimPanelColumn.Hairline(root);

            _view = TacSimBarParts.Box(root, "TradeHelpViewport");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            // A canvas of its own: a page has more letters than the rest of the window.
            _view.gameObject.AddComponent<Canvas>().vertexColorAlwaysGammaSpace = true;
            _view.gameObject.AddComponent<GraphicRaycaster>();
            _content = TacSimBarParts.Box(_view, ContentName);
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);

            _close.Show(new TacSimAct { Label = "Close help", Id = "help:close", Local = Close });
            // The connection was lost, or is back.
            _desk.OnChanged += Draw;
            Root.SetActive(false);
        }

        internal GameObject Root { get; }
        internal bool IsOpen => _is != Is.Closed;
        /// <summary>What it reads, plain, a line each.</summary>
        internal string Words => string.Join("\n", new[] { _title.Plain, _says.Text.gameObject.activeSelf ? _says.Plain : string.Empty, _again.Says }
            .Concat(_sections.Where(one => one.Text.gameObject.activeSelf).Select(one => one.Plain)).Where(words => words.Length > 0));

        /// <summary>The word in the row of the tabs: it asks for this page, and a second press closes what is open.</summary>
        internal void Press(string page)
        {
            if (!IsOpen) AskFor(page);
            else if (Time.unscaledTime - _openedAt > DoubleClickSeconds) Close();
        }

        private void AskFor(string page)
        {
            bool waits = _out == page && Time.unscaledTime - _askedAt < AnswerSeconds;
            _page = page;
            if (!waits) (_out, _askedAt) = (page, Time.unscaledTime);
            Turn(Is.Waiting);
            // It was closed and opened again before the answer came: one question is enough.
            if (!waits) _ask(page);
        }

        /// <summary>A page came, for the button or for a line that the player typed.</summary>
        internal void Show(string title, string page)
        {
            // The player has closed it, or gone to another tab, before the answer came. It does not open over what they do now, and the log has it.
            bool late = !IsOpen && _out != null && Time.unscaledTime - _askedAt < LateSeconds;
            _out = null;
            if (late) return;
            bool isNew = _is != Is.Page || _head != title || _body != page;
            (_head, _body) = (title ?? string.Empty, page ?? string.Empty);
            if (!isNew) return;
            // One text for each section: Unity cuts a single text at about 16,000 characters.
            int used = 0;
            foreach (string section in TacSimHelpText.Sections(_body))
            {
                if (section.Length == 0) continue;
                if (used == _sections.Count) _sections.Add(new TacSimPanelText(_content, _font, 14, 21f, TacSimFace.Body, TacSimPalette.TextSecondary, isMarkup: true));
                _sections[used++].Say(section, TacSimPalette.TextSecondary);
            }
            for (int i = 0; i < _sections.Count; i++) TacSimKitWords.Switch(_sections[i].Text, i < used);
            _content.anchoredPosition = Vector2.zero;
            Turn(Is.Page);
        }

        internal void Close()
        {
            if (IsOpen) Turn(Is.Closed);
        }

        /// <summary>Another character plays: the answer to the last one is no answer for this one.</summary>
        internal void Forget()
        {
            Close();
            _out = null;
        }

        /// <summary>In each frame while the window is open.</summary>
        internal void Follow()
        {
            if (IsOpen) _desk.TickInFrame();
            if (_is == Is.Waiting && Time.unscaledTime - _askedAt >= AnswerSeconds) Turn(Is.Unanswered);
        }

        private void Turn(Is to)
        {
            bool opens = _is == Is.Closed, closes = to == Is.Closed;
            _is = to;
            if (opens && !closes) _openedAt = Time.unscaledTime;
            if (Root.activeSelf == closes) Root.SetActive(!closes);
            Draw();
            if (opens != closes) _changed();
        }

        /// <summary>The window has another size, or something changed here.</summary>
        internal void Draw()
        {
            if (!IsOpen) return;
            float width = _terminal.BodyWidth, height = _terminal.BodyHeight;
            _close.LayOut(_close.PreferredWidth);
            float at = width - Side - _close.PreferredWidth;
            TacSimPanelColumn.Stand(_close.Root, at, (HeadHeight - TacSimKitButton.InCard) / 2f, _close.PreferredWidth, TacSimKitButton.InCard);
            _title.Say(TacSimKitWords.Cut(_is == Is.Page ? _head : "Help", at - 2f * Side, words =>
            {
                _title.Text.text = words;
                return _title.Width;
            }), TacSimPalette.Text);
            _title.LayOutLine(Side, (HeadHeight - 28f) / 2f);
            TacSimPanelColumn.Stand(_rule.rectTransform, 1f, HeadHeight, width - 2f, 1f);

            bool isPage = _is == Is.Page;
            TacSimKitWords.Switch(_says.Text, !isPage);
            _says.Say(_is == Is.Waiting ? Loading : _is == Is.Unanswered ? NoAnswer : string.Empty, _is == Is.Waiting ? TacSimPalette.TextSecondary : TacSimPalette.Text);
            _says.LayOutLine(Side, HeadHeight + Air);
            _again.Show(_is != Is.Unanswered ? null
                : _desk.WhyNot is { } why ? TacSimAct.Off(TacSimKitList.TryAgain, why)
                : new TacSimAct { Label = TacSimKitList.TryAgain, Id = "help:again", Local = () => AskFor(_page) });
            _again.LayOut(width - 2f * Side);
            TacSimPanelColumn.Stand(_again.Root, Side, HeadHeight + Air + 21f + 10f, width - 2f * Side, TacSimKitButton.InCard);

            TacSimKitWords.Switch(_view, isPage);
            if (!isPage) return;
            float room = height - HeadHeight - 2f, line = Mathf.Min(Widest, width - 2f * Side - 8f), y = Air;
            TacSimPanelColumn.Stand(_view, 1f, HeadHeight + 1f, width - 2f, room);
            foreach (var section in _sections.Where(one => one.Text.gameObject.activeSelf)) y += section.LayOut(Side - 1f, y, line, null) + Between;
            TacSimKitScroll.Fit(_scroll, width - 2f, y - Between + Air, room);
        }
    }
}
