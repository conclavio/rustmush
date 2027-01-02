using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The frame of a window that fills the right area as the trade terminal does (<see cref="TacSimTerminal"/>, whose measures it has): a small line, the
    /// title, the money, the way out, and a line under them. With tabs these stand under the title, and without them the body begins there. A window can
    /// have a name with a line of figures before the money, and words to press at the right end of its tabs. It knows nothing of what is in it, and says
    /// how large the body is: nobody reads that from a rect.
    /// </summary>
    internal sealed class TacSimWindowFrame
    {
        internal const string CloseName = "Close", CreditsName = "Credits", TabName = "Tab_", RightName = "Right_";
        /// <summary>From the window to the body at both sides, and at its head without tabs and with them.</summary>
        internal const float Side = TacSimTerminal.Side, HeadFoot = 71f, TabsFoot = TacSimTerminal.BodyTop;
        private const float KickerTop = 15f, TitleTop = 31f, TitleHeight = 30f, LabelTop = 17f, CreditsTop = 31f, CreditsHeight = 28f;
        private const float CloseWidth = 97f, CloseTop = 20f, CloseHeight = 36f, CreditsGap = 20f, Gap = 28f, TabHeight = 40f, TabGap = 24f, LineTop = 35f;

        private sealed class Tab
        {
            public string Id;
            public TacSimLogButton Button;
            public Image Open;
        }

        private readonly Text _kicker, _creditsLabel, _closeWord;
        private readonly Button _close, _money;
        private readonly RectTransform _cap;
        private readonly Image _rule;
        private readonly float _capWidth;
        private readonly Font _font;
        private readonly List<Tab> _tabs = new List<Tab>();
        /// <summary>The words at the right end of the tabs, from the left.</summary>
        private readonly List<Tab> _rights = new List<Tab>();
        private Text _shipName, _shipLine;
        private string _title = string.Empty;
        private Action<string> _pick;
        private Canvas _canvas;
        private float _scale = 1f;

        /// <param name="name">The name of the window in the scene, by which the room, the stack and the panel bar find it.</param>
        /// <param name="close">A press on `Close`. Esc comes through the stack of the windows.</param>
        /// <param name="money">A press on the money, or null when it is only read.</param>
        internal TacSimWindowFrame(Transform hud, string name, Font font, Action close, Action money = null)
        {
            _font = font;
            var root = TacSimBarParts.Box(hud, name);
            Root = root.gameObject;
            TacSimBarParts.Place(root, Vector2.zero, Vector2.one, new Vector2(TacSimFrameLayout.RightAreaLeft, TacSimFrameLayout.BottomMargin), new Vector2(-TacSimFrameLayout.SideMargin, -TacSimFrameLayout.RightAreaTop));
            var fill = Root.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.TerminalFill);
            TacSimChrome.Put(fill, TacSimChrome.Kind.Panel, TacSimPalette.TerminalFill, 6f).Wear(new TacSimSkin(TacSimPalette.TerminalFill, TacSimPalette.Hairline));
            TitleText = Says(root, "Title", 26, TextAnchor.MiddleLeft, TacSimFace.Title, TacSimPalette.Text);
            _money = TacSimBarParts.Flat(root, CreditsName, () => money?.Invoke());
            _money.interactable = money != null;
            _money.targetGraphic.raycastTarget = money != null;
            CreditsText = Says(_money.transform, "CreditsFigure", 20, TextAnchor.MiddleRight, TacSimFace.Readout, TacSimPalette.Green);
            _kicker = Says(root, "Kicker", 11, TextAnchor.MiddleLeft, TacSimFace.Label, TacSimPalette.TextMuted);
            _creditsLabel = Says(_money.transform, "CreditsLabel", 11, TextAnchor.MiddleRight, TacSimFace.Label, TacSimPalette.TextMuted);
            _creditsLabel.text = "Credits".ToUpperInvariant();
            _close = TacSimBarParts.Flat(root, CloseName, close);
            TacSimPanelColumn.Stand(TacSimLogPanel.Framed(_close.transform, "CloseFrame", 4f, TacSimBarParts.Clear, TacSimPalette.Raised(0.30f)), 0f, 0f, CloseWidth, CloseHeight);
            _closeWord = TacSimBarParts.Word(_close.transform, font, "Close", 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _cap = TacSimBarParts.Cap(_close.transform, font, "Esc", out _capWidth);
            _rule = TacSimPanelColumn.Hairline(root);
            (Width, Height) = SizeOn(new Vector2(TacSimScreenFit.BoardWidth, TacSimScreenFit.BoardHeight));
            LayOutHead();
            LayOutTabs();
            Root.SetActive(false);
        }

        private Text Says(Transform on, string part, int size, TextAnchor align, TacSimFace face, Color ink)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
            text.name = part;
            TacSimFonts.Wear(text, face);
            return text;
        }

        internal GameObject Root { get; }
        internal Text TitleText { get; }
        internal Text CreditsText { get; }
        internal string Kicker => _kicker.text;
        /// <summary>The name before the money and the line under it, each empty without one.</summary>
        internal (string Name, string Line) Ship => _shipName == null ? (string.Empty, string.Empty) : (_shipName.text, _shipLine.text);
        internal bool IsOpen => Root != null && Root.activeSelf;
        /// <summary>It is open, and has not stepped back under another window. A first press does not live on there.</summary>
        internal bool IsSeen => IsOpen && Root.activeInHierarchy && !(Root.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);

        /// <summary>What <see cref="LayOut"/> has said, and that of the smallest screen until then.</summary>
        internal float Width { get; private set; }
        internal float Height { get; private set; }
        private float BodyTop => _tabs.Count > 0 ? TabsFoot : HeadFoot;
        /// <summary>The body goes down to the lower edge. What air it has there is its own.</summary>
        internal float BodyWidth => Width - 2f * Side;
        internal float BodyHeight => Height - BodyTop;

        /// <summary>It has another size, or the letters have.</summary>
        internal event Action OnSized;

        private static (float Width, float Height) SizeOn(Vector2 screen)
        {
            var area = TacSimWindowRoom.RightArea(screen).size;
            return (area.x, area.y);
        }

        /// <summary>In each frame, before the room is arranged, and when it opens.</summary>
        /// <param name="screen">The canvas of the HUD. One that nobody has laid out yet changes nothing.</param>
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

        internal void SetOpen(bool open)
        {
            Root.SetActive(open);
            if (open) Root.transform.SetAsLastSibling();
        }

        /// <summary>Puts the body in its place under the head. Call it again when the window has got its first tabs.</summary>
        internal void Seat(RectTransform body)
        {
            if (body.parent != Root.transform) body.SetParent(Root.transform, false);
            TacSimBarParts.Place(body, Vector2.zero, Vector2.one, new Vector2(Side, 0f), new Vector2(-Side, -BodyTop));
        }

        /// <summary>The tabs under the title, for a window that has several pages.</summary>
        internal void PutTabs(IEnumerable<(string Id, string Words)> tabs, Action<string> pick)
        {
            _pick = pick;
            foreach (var (id, words) in tabs)
            {
                var tab = new Tab { Id = id, Button = new TacSimLogButton(Root.transform, TabName + id, _font, words, 14, FontStyle.Bold, TacSimLogButton.Look.Tab) };
                tab.Button.Button.onClick.AddListener(() => _pick(id));
                tab.Open = TacSimBarParts.Box(tab.Button.Root, "OpenLine").gameObject.AddComponent<Image>();
                tab.Open.color = TacSimPalette.Cyan;
                tab.Open.raycastTarget = false;
                TacSimBarParts.Place(tab.Open.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f));
                _tabs.Add(tab);
            }
            LayOutTabs();
        }

        /// <summary>Makes words to press at the right end of the tabs, from the left. <see cref="ShowRight"/> says which of them stand there.</summary>
        internal void PutRight(IEnumerable<string> ids, Action<string> press)
        {
            foreach (string id in ids)
            {
                var one = new Tab { Id = id, Button = new TacSimLogButton(Root.transform, RightName + id, _font, string.Empty, 14, FontStyle.Bold, TacSimLogButton.Look.Tab) };
                one.Button.Button.onClick.AddListener(() => press(id));
                TacSimKitWords.Switch(one.Button.Root, false);
                _rights.Add(one);
            }
        }

        /// <param name="words">Null takes it away.</param>
        /// <param name="reason">Why it cannot be pressed now, in a few words behind a colon, or null. It is off then.</param>
        /// <param name="isOff">It is off without a reason of its own: the window says why elsewhere.</param>
        internal void ShowRight(string id, string words, string reason = null, bool isOff = false)
        {
            var button = _rights.Find(one => one.Id == id).Button;
            string says = words == null ? string.Empty : reason == null ? words : $"{words}: {reason}";
            bool off = isOff || reason != null, moved = button.Word.text != says || button.Root.gameObject.activeSelf != (words != null);
            if (button.Word.text != says) button.Say(says);
            if (button.Off != off) button.Off = off;
            TacSimKitWords.Switch(button.Root, words != null);
            if (moved) LayOutTabs();
        }

        /// <param name="tab">The id of the tab that is open, or null without tabs.</param>
        /// <param name="ship">A name with a line of figures under it, before the money. The title gives way to both.</param>
        internal void Show(string kicker, string title, string credits, bool knowsCredits, string tab = null, (string Name, string Line)? ship = null)
        {
            if (ship != null && _shipName == null)
            {
                _shipName = Says(Root.transform, "ShipName", 11, TextAnchor.MiddleRight, TacSimFace.Label, TacSimPalette.TextMuted);
                _shipLine = Says(Root.transform, "ShipLine", 12, TextAnchor.MiddleRight, TacSimFace.Number, TacSimPalette.TextMuted);
            }
            bool moved = Write(_kicker, kicker.ToUpperInvariant()) | Write(CreditsText, credits) | _title != title;
            if (_shipName != null) moved |= Write(_shipName, (ship?.Name ?? string.Empty).ToUpperInvariant()) | Write(_shipLine, ship?.Line ?? string.Empty);
            _title = title;
            CreditsText.color = knowsCredits ? TacSimPalette.Green : TacSimPalette.TextMuted;
            if (moved) LayOutHead();
            foreach (var one in _tabs)
            {
                bool on = one.Id == tab;
                if (one.Button.IsOn != on) one.Button.IsOn = on;
                TacSimKitWords.Switch(one.Open, on);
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
            TacSimPanelColumn.Stand((RectTransform)_money.transform, right - wide, LabelTop, wide, CreditsTop - LabelTop + CreditsHeight);
            TacSimPanelColumn.Stand(_creditsLabel.rectTransform, 0f, 0f, wide, 14f);
            TacSimPanelColumn.Stand(CreditsText.rectTransform, 0f, CreditsTop - LabelTop, wide, CreditsHeight);
            right -= wide + Gap;
            if (_shipName != null)
            {
                float figures = Mathf.Max(WidthOf(_shipName), WidthOf(_shipLine));
                TacSimPanelColumn.Stand(_shipName.rectTransform, right - figures, LabelTop, figures, 14f);
                TacSimPanelColumn.Stand(_shipLine.rectTransform, right - figures, LineTop, figures, 17f);
                if (figures > 0f) right -= figures + Gap;
            }
            // The figures stay whole, and the words at the left give way.
            float room = Mathf.Max(0f, right - Side);
            TitleText.text = TacSimKitWords.Cut(_title, room, words =>
            {
                TitleText.text = words;
                return Mathf.Ceil(TitleText.preferredWidth);
            });
            TacSimPanelColumn.Stand(TitleText.rectTransform, Side, TitleTop, room, TitleHeight);
            TacSimPanelColumn.Stand(_kicker.rectTransform, Side, KickerTop, room, 14f);
        }

        private void LayOutTabs()
        {
            float x = Side;
            foreach (var tab in _tabs)
            {
                float wide = tab.Button.WordWidth;
                TacSimPanelColumn.Stand(tab.Button.Root, x, HeadFoot, wide, TabHeight);
                x += wide + TabGap;
            }
            float right = Width - Side;
            for (int i = _rights.Count - 1; i >= 0; i--)
            {
                var button = _rights[i].Button;
                if (!button.Root.gameObject.activeSelf) continue;
                float wide = button.WordWidth;
                TacSimPanelColumn.Stand(button.Root, right - wide, HeadFoot, wide, TabHeight);
                right -= wide + TabGap;
            }
            TacSimPanelColumn.Stand(_rule.rectTransform, 1f, HeadFoot + (_tabs.Count > 0 ? TabHeight : 0f), Width - 2f, 1f);
        }
    }
}
