using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A panel at the right edge of the HUD (boards Detail-shopkeeper, Coop, Quest and Journal): a talk, a question, a desk, a quest or
    /// the Journal. It has a head that stands, a body that scrolls, the acts of a talk, a foot that stands, and a field. The owner gives it
    /// a page, and the panel asks for that page again whenever something can have changed. Each window has a panel of its own under its own
    /// name in the scene, and <see cref="TacSimSidePanels"/> shows one at a time.
    /// </summary>
    internal sealed class TacSimSidePanel
    {
        /// <summary>
        /// The width with its lines, from its edge to its words, the width of the words, and what the body keeps while the acts of a talk
        /// want more.
        /// </summary>
        internal const float Width = TacSimFrameLayout.PanelWidth, Side = 21f, Inner = 478f, LeastBody = 200f;
        /// <summary>What a foot that is higher than the panel leaves of the body, and the least of the acts between them.</summary>
        private const float FewestBody = 100f, FewestActs = 80f;
        /// <summary>From the edge of the panel to the field under the foot, and over it when it has no foot.</summary>
        private const float UnderField = 16f, OverField = 12f;

        private readonly RectTransform _hud;
        private readonly TacSimSidePanels _host;
        private readonly TacSimChrome _chrome;
        private readonly TacSimPanelHeadView _head;
        private readonly TacSimPanelPane _body, _acts, _foot;
        private readonly Image _overActs, _overFoot, _overField;
        private readonly List<string> _said = new List<string>();
        private Func<TacSimPanelPage> _source;
        private string _key;
        private bool _hasKey, _isNew, _drawing, _again;
        private float _top = float.NaN, _height, _scale = 1f;
        private Canvas _canvas;

        /// <param name="hud">What the parts of the HUD are in.</param>
        /// <param name="name">Its name in the scene. The room of the windows, their stack and the pictures know it by that.</param>
        /// <param name="desk">The desk of its acts. It is the owner's, who sends with it.</param>
        /// <param name="onClosed">It was closed, for any reason. Another panel can be opening then.</param>
        internal TacSimSidePanel(Transform hud, string name, Font font, TacSimSidePanels host, TacSimKitDesk desk, Action onClosed = null)
        {
            _hud = hud as RectTransform;
            _host = host;
            Desk = desk;
            OnClosed = onClosed;
            Root = TacSimBarParts.Box(hud, name);
            Root.anchorMin = new Vector2(1f, 0f);
            Root.anchorMax = Vector2.one;
            var fill = Root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelFill);
            _chrome = fill.GetComponent<TacSimChrome>();

            _body = new TacSimPanelPane(Root, "PanelBody", font, desk, growsUp: false);
            _acts = new TacSimPanelPane(Root, "PanelActs", font, desk, growsUp: true);
            _foot = new TacSimPanelPane(Root, "PanelFoot", font, desk, growsUp: true);
            _head = new TacSimPanelHeadView(Root, font, Close);
            _overActs = TacSimPanelColumn.Hairline(Root);
            _overFoot = TacSimPanelColumn.Hairline(Root);
            _overField = TacSimPanelColumn.Hairline(Root);
            Field = new TacSimKitField(Root, "PanelField", font, () => Desk.WhyNot, desk);
            WordsText = TacSimBarParts.Word(Root, font, string.Empty, 14, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Text);
            WordsText.name = "PanelWords";
            WordsText.gameObject.SetActive(false);

            Root.gameObject.SetActive(false);
            _host.Add(this);
            Desk.OnChanged += Redraw;
        }

        internal RectTransform Root { get; }
        internal bool IsOpen => Root != null && Root.gameObject.activeSelf;
        /// <summary>What stands there now, or null while it is closed.</summary>
        internal TacSimPanelPage Page { get; private set; }
        internal TacSimKitDesk Desk { get; }
        internal TacSimKitField Field { get; }
        internal Action OnClosed { get; set; }
        /// <summary>The room where the body of the player stood at the last <see cref="Show"/>, or null.</summary>
        internal string OpenedIn { get; private set; }
        internal Text TitleText => _head.Title;
        internal Text LineText => _head.Line;
        /// <summary>It is switched off, and has <see cref="Words"/>, for the tools that read the client from outside.</summary>
        internal Text WordsText { get; }
        /// <summary>For the tests: counts lines with the letters of the real font.</summary>
        internal TacSimLinesOf LinesOf { get; set; }
        /// <summary>It is open, but another window lies over it, so that it has stepped back.</summary>
        internal bool IsAway => Root.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f;

        /// <summary>
        /// Opens it over any other panel, or gives it another page. The page is asked for at each draw, and one that is null closes the
        /// panel.
        /// </summary>
        internal void Show(Func<TacSimPanelPage> page)
        {
            _host.CloseOthers(this);
            _source = page;
            OpenedIn = _host.RoomOfBody();
            if (!IsOpen)
            {
                _isNew = true;
                Root.gameObject.SetActive(true);
            }
            Root.SetAsLastSibling();
            Redraw();
        }

        /// <summary>Asks for the page again and draws it. It does nothing while the panel is closed.</summary>
        internal void Redraw()
        {
            if (!IsOpen || _source == null) return;
            if (_drawing)
            {
                _again = true;
                return;
            }
            _drawing = true;
            bool gone = false;
            try
            {
                // Once more is enough: what a page changes while it is drawn is drawn the next time.
                _again = true;
                for (int i = 0; i < 2 && _again && !gone; i++)
                {
                    _again = false;
                    var page = _source();
                    // Whoever made the page can have closed the panel, or opened another one.
                    if (!IsOpen) return;
                    gone = page == null;
                    if (!gone) Draw(page);
                }
            }
            finally
            {
                _drawing = false;
            }
            if (gone) Close();
        }

        /// <summary>Closes it. No first press waits any more, and the field gives the keys back.</summary>
        internal void Close()
        {
            if (!IsOpen) return;
            // A press that falls back asks for the page again, and there is none any more.
            _source = null;
            Desk.Disarm();
            foreach (var field in _fields) field.Leave();
            _fields.Clear();
            Root.gameObject.SetActive(false);
            Page = null;
            OnClosed?.Invoke();
        }

        /// <summary>Another character plays: nothing of this one stays.</summary>
        internal void Forget()
        {
            Close();
            _key = null;
            _hasKey = false;
            Field.Empty();
            Desk.Forget();
            _said.Clear();
            WordsText.text = string.Empty;
        }

        /// <summary>Scrolls the body to its lower end, where the newest line of a talk is.</summary>
        internal void ToEnd() => _body.ToEnd();

        /// <summary>All that stands there, a line each, without markup: for the tests and for the tools.</summary>
        internal string Words => string.Join("\n", _said);

        // ---- The buttons --------------------------------------------------------------------------------------

        /// <summary>The button of the act with this label, or else the first whose label has these words. The label counts whole, also where the button cuts it.</summary>
        internal Button ButtonOf(string partOfLabel)
        {
            if (!IsOpen || Page == null || string.IsNullOrEmpty(partOfLabel)) return null;
            var all = _body.Column.Labeled().Concat(_acts.Column.Labeled()).Concat(_foot.Column.Labeled()).ToList();
            if (Page.Field?.Beside is { Offered: true } beside && Field.BesideButton != null) all.Add((beside.Label ?? string.Empty, Field.BesideButton.Button));
            all.AddRange(_head.Labeled());
            var whole = all.Find(one => string.Equals(one.Label, partOfLabel, StringComparison.OrdinalIgnoreCase)).Button;
            return whole != null ? whole : all.Find(one => one.Label.IndexOf(partOfLabel, StringComparison.OrdinalIgnoreCase) >= 0).Button;
        }

        /// <summary>Presses it as the player does. For a moment after another page or a row came, the desk takes no press of an act with an id.</summary>
        /// <returns>False when there is no such button, or when it is off.</returns>
        internal bool Press(string partOfLabel)
        {
            var button = ButtonOf(partOfLabel);
            if (button == null || !button.interactable) return false;
            button.onClick.Invoke();
            return true;
        }

        // ---- The fields ---------------------------------------------------------------------------------------

        /// <summary>The field under the foot while it stands, and those that stand in a part of the page.</summary>
        private readonly List<TacSimKitField> _fields = new List<TacSimKitField>();

        /// <summary>The player presses Esc in a field: it lets go, and the words stay.</summary>
        internal bool LeavesField()
        {
            bool left = false;
            foreach (var field in _fields) left |= field.Leave();
            return left;
        }

        /// <summary>The player presses Enter while no field has the keys.</summary>
        internal bool TakesEnter()
        {
            var field = IsAway ? null : _fields.FirstOrDefault();
            field?.Focus();
            return field != null;
        }

        // ---- The place, and how it is drawn -------------------------------------------------------------------

        /// <summary>In each frame, after the keys were heard. It writes only what has changed.</summary>
        internal void Follow()
        {
            foreach (var field in _fields) field.Follow();
            // A page without a button has nobody else who looks whether the connection is there.
            Desk.Tick();
            if (Stand()) Redraw();
        }

        /// <summary>Puts the panel in its place.</summary>
        /// <returns>Whether its height or the scale of the interface is another one.</returns>
        private bool Stand()
        {
            float top = _host.Top, hud = _hud != null && _hud.rect.height > 1f ? _hud.rect.height : TacSimScreenFit.BoardHeight;
            float height = hud - top - TacSimFrameLayout.BottomMargin;
            if (_canvas == null) _canvas = Root.GetComponentInParent<Canvas>();
            float scale = _canvas != null ? _canvas.rootCanvas.scaleFactor : 1f;
            if (_top == top && _height == height && _scale == scale) return false;
            _top = top;
            _height = height;
            _scale = scale;
            Root.offsetMin = new Vector2(-TacSimFrameLayout.SideMargin - Width, TacSimFrameLayout.BottomMargin);
            Root.offsetMax = new Vector2(-TacSimFrameLayout.SideMargin, -top);
            return true;
        }

        private void Draw(TacSimPanelPage page)
        {
            Stand();
            Page = page;
            bool other = !_hasKey || !string.Equals(_key, page.Key, StringComparison.Ordinal);
            _key = page.Key;
            _hasKey = true;
            if (other)
            {
                Desk.Disarm();
                Field.Leave();
                Field.Empty();
            }
            var head = page.Head ?? new TacSimPanelHead();
            _chrome.Wear(new TacSimSkin(TacSimPalette.PanelFill, TacSimPanelHeadView.ColorsOf(head.Accent).Line));
            float top = _head.LayOut(head, LinesOf);

            foreach (var (pane, write) in new[] { (_body, page.Body), (_acts, page.Acts), (_foot, page.Foot) })
            {
                pane.Column.Begin();
                write?.Invoke(pane.Column);
            }
            // Why nothing can be sent is said once: where it stands in sight, over the acts that stand, else over those that scroll.
            string why = Desk.WhyNot;
            bool acts = !_acts.Column.IsEmpty, foot = !_foot.Column.IsEmpty, field = page.Field != null;
            bool sends = why != null && (field || _body.Column.Sends || _acts.Column.Sends || _foot.Column.Sends);
            bool inFoot = sends && (foot || !acts && !field), inActs = sends && !inFoot && acts;
            Field.SaysWhy = !inFoot && !inActs;
            foot |= inFoot;

            float bodyHeight = _body.Column.End(LinesOf);
            float actsHeight = _acts.Column.End(LinesOf, inActs ? why : null, isLast: !foot && !field);
            float footHeight = _foot.Column.End(LinesOf, inFoot ? why : null, isLast: !field);
            Field.Root.gameObject.SetActive(field);
            float fieldHeight = 0f;
            bool alone = field && !acts && !foot;
            if (field) fieldHeight = Field.LayOut(page.Field, Inner) + UnderField + (alone ? OverField : 0f);

            float room = Mathf.Max(0f, _height - top - fieldHeight);
            float footRoom = Mathf.Min(footHeight, Mathf.Max(0f, room - FewestBody));
            float forActs = Mathf.Max(room - footRoom - LeastBody, Mathf.Min(FewestActs, room - footRoom));
            float actsRoom = Mathf.Min(actsHeight, Mathf.Max(0f, forActs));
            float bodyRoom = Mathf.Max(0f, room - footRoom - actsRoom);
            float footTop = top + bodyRoom + actsRoom;
            bool moved = _body.Place(top, bodyRoom, bodyHeight, other, page.HangsFromFoot) | _acts.Place(top + bodyRoom, actsRoom, actsHeight, other, false) | _foot.Place(footTop, footRoom, footHeight, other, false);
            Rule(_overActs, acts, top + bodyRoom);
            Rule(_overFoot, foot, footTop);
            Rule(_overField, alone, _height - fieldHeight);
            if (field) Field.Root.anchoredPosition = new Vector2(Side, -(_height - fieldHeight) - (alone ? OverField : 0f));

            _fields.Clear();
            if (field) _fields.Add(Field);
            _fields.AddRange(_body.Column.Fields.Concat(_foot.Column.Fields));
            foreach (var one in _fields)
            {
                one.On = Desk;
                if (other || _isNew) one.Rest();
            }

            // Another button can lie under the mouse now.
            if (other || _isNew || moved) Desk.RowsMoved();
            _isNew = false;
            Say(field);
        }

        private static void Rule(Image rule, bool isOn, float y)
        {
            if (rule.gameObject.activeSelf != isOn) rule.gameObject.SetActive(isOn);
            TacSimPanelColumn.Stand(rule.rectTransform, 1f, y, TacSimPanelColumn.Whole, 1f);
        }

        private void Say(bool field)
        {
            _said.Clear();
            _head.Say(_said);
            foreach (var pane in new[] { _body, _acts, _foot }) pane.Column.Say(_said);
            if (field)
            {
                string typed = Field.Input.text;
                _said.AddRange(new[] { Field.Caption, typed.Length > 0 ? typed : Page.Field.Hint, Page.Field.Beside is { Offered: true } ? Field.BesideButton?.Says : null, Field.Line }
                    .Where(words => !string.IsNullOrEmpty(words)));
            }
            WordsText.text = Words;
        }

        /// <summary>For the tests: where each part begins, how much of it can be seen, how high it is, and how far down it is scrolled.</summary>
        internal TacSimPanelPane Body => _body;
        internal TacSimPanelPane ActsPane => _acts;
        internal TacSimPanelPane FootPane => _foot;
        internal float Height => _height;
    }
}
