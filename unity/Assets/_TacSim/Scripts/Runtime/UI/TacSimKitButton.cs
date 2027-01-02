using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    internal enum TacSimKitState { Rest, Armed, Sent, Off, Unknown }

    /// <summary>
    /// The button of the kit: a name, a price in a part of its own, and under it a line with what the second press does, or why the
    /// button is off. It draws the state that <see cref="TacSimKitDesk"/> has for its act. When there is no room the name is cut and
    /// the price never, and the line has the name whole.
    /// </summary>
    internal sealed class TacSimKitButton
    {
        /// <summary>The heights: the first act of a card, any other, one over the whole width, one in a card, one in a row, one in a low row of a table, and one beside the name of a group.</summary>
        public const float Primary = 44f, Normal = 40f, Wide = 36f, InCard = 32f, InRow = 30f, InTable = 26f, InGroup = 24f;
        /// <summary>On both sides of the line before the price.</summary>
        private const float Gap = 10f;
        private const float LineGap = 6f;
        /// <summary>The air at each end of one that shares its row with others.</summary>
        private const float HalfPad = 8f;
        /// <summary>The width of the line under a button that nobody has laid out.</summary>
        private const float LineWidth = 220f;
        /// <summary>The square that an arrow is drawn in, of which it fills two thirds.</summary>
        private const float ShapeSize = 13f;
        /// <summary>The diamond of a quest, and the air between what stands before the name.</summary>
        private const float DiamondSize = 10f, LeadGap = 6f;
        internal const string DiamondName = "QuestMark";

        /// <summary>A slot: its air at the sides, and where its two rows stand.</summary>
        private const float SlotPad = 9f, SlotTop = 7f, SlotSecond = 31f, SlotSecondLine = 18f;
        /// <summary>The same where eight stand in the width of six: less air at the sides and behind the key.</summary>
        private const float TightPad = 7f, TightLeadGap = 4f;
        /// <summary>How long the line of one is bright whose act has just been done.</summary>
        internal const float FlashSeconds = 0.25f;
        /// <summary>One with a line under its name: where the two stand, in one of <see cref="Double"/>.</summary>
        internal const float Double = 34f;
        private const float DoubleTop = 1f, DoubleLine = 18f, DoubleSecond = 18f, DoubleSecondLine = 13f;
        private readonly bool _isSlot;
        private readonly Text _second;

        private readonly TacSimKitDesk _desk;
        private readonly float _height;
        private readonly float _pad, _leadGap;
        private float _waitsSince, _brightUntil = float.MinValue;
        private bool _wasBright;
        private readonly TacSimChrome _chrome;
        private readonly Text _label;
        private readonly Text _price;
        private readonly Image _rule;
        private readonly TacSimKitLine _line;
        private Image _shape;
        private TacSimKitCap _cap;
        private Image _diamond;
        private TacSimAct _act;
        private float _width;
        private bool _over;
        private bool _held;
        private bool _focused, _onRaised;
        private (TacSimKitState state, float timeLeft)? _posed;
        private (string words, float scale, float width) _widest;
        /// <summary>What the act does and for how much when the mouse went down on it, and the frame in which the mouse came up again.</summary>
        private string _aimedAt;
        private int _upIn = -1;

        /// <param name="name">The name of the button in the scene. It never begins with `Btn_`: those make their letters smaller.</param>
        /// <param name="ownLine">The deed or the reason stands under the button. Without it the caller shows <see cref="Line"/> where it wants.</param>
        /// <param name="half">It shares its row with others of the same width: its words are smaller, stand nearer to its ends and in its middle.</param>
        /// <param name="isSlot">It has two rows: the key with the name, and <see cref="Second"/> under both. It takes its whole width, and nothing in it stands in the middle.</param>
        /// <param name="isTight">A slot among eight: smaller letters and less air.</param>
        /// <param name="isDouble"><see cref="Second"/> stands under its name, smaller and in its middle, and the name alone stands in the middle of its height.</param>
        /// <param name="listens">It draws itself when the desk says that something changed. Without it the owner draws it with <see cref="Show(TacSimAct, float)"/>.</param>
        public TacSimKitButton(Transform parent, string name, Font font, TacSimKitDesk desk, float height = Normal, bool ownLine = true, bool half = false, bool listens = true, bool isSlot = false, bool isTight = false, bool isDouble = false)
        {
            _desk = desk;
            _isSlot = isSlot;
            _leadGap = isTight ? TightLeadGap : LeadGap;
            _height = height;
            bool small = height <= InCard, smallest = height <= InTable;
            _pad = isSlot ? isTight ? TightPad : SlotPad : half || smallest ? HalfPad : small ? 10f : 14f;
            Fills = half || height == Wide || isSlot;

            Root = TacSimBarParts.Box(parent, $"{name}_Box");
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            var box = TacSimBarParts.Box(Root, name);
            var fill = box.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            _chrome = fill.GetComponent<TacSimChrome>();
            Button = box.gameObject.AddComponent<Button>();
            Button.targetGraphic = fill;
            // The mesh has the colors of each state, and the engine's own tint would go over all of it.
            Button.colors = new ColorBlock
            {
                normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white,
                colorMultiplier = 1f,
            };
            Button.onClick.AddListener(Press);
            box.gameObject.AddComponent<TacSimKitTouch>().On = this;

            _label = TacSimBarParts.Word(box, font, string.Empty, smallest || isTight ? 12 : small || half || isSlot ? 13 : 14, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            if (isSlot || isDouble)
            {
                _second = TacSimBarParts.Word(box, font, string.Empty, isTight || isDouble ? 11 : 12, FontStyle.Normal, isDouble ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
                // The letters for figures are wider than there is room among eight.
                if (!isTight && !isDouble) TacSimFonts.Wear(_second, TacSimFace.Number);
            }
            _rule = TacSimBarParts.Box(box, "PriceRule").gameObject.AddComponent<Image>();
            _rule.raycastTarget = false;
            _price = TacSimBarParts.Word(box, font, string.Empty, smallest ? 12 : 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_price, TacSimFace.Number);
            if (ownLine) _line = new TacSimKitLine(Root, font);
            if (listens) _desk.OnChanged += Changed;
            Show(null);
        }

        /// <summary>The button and its line. Its upper left corner is what the caller puts in place.</summary>
        public RectTransform Root { get; }
        internal float Height => _height;
        /// <summary>Its first text is the label.</summary>
        public Button Button { get; }
        public TacSimKitState State { get; private set; }
        /// <summary>What the second press does, or why the button is off, in plain text. Empty for nothing.</summary>
        public string Line { get; private set; } = string.Empty;
        /// <summary>What it reads now, with the whole name and the price. Empty when there is no button.</summary>
        public string Says { get; private set; } = string.Empty;
        internal TacSimKitKind Kind => _act?.Kind ?? TacSimKitKind.Normal;
        /// <summary>The whole name of its act, also while it waits or is cut.</summary>
        internal string Label => _act != null && _act.Offered ? _act.Label ?? string.Empty : string.Empty;
        /// <summary>What its act goes by, or null while there is no button.</summary>
        internal string Id => _act != null && _act.Offered ? _act.Id ?? _act.Label : null;
        /// <summary>Whether that is a number of its own, so that the desk can hold its press (<see cref="TacSimKitDesk.IsHeld"/>).</summary>
        internal bool HasOwnId => _act != null && _act.Offered && _act.Id != null;
        /// <summary>The width with the whole name.</summary>
        public float PreferredWidth { get; private set; }
        /// <summary>Whether the button takes all of the width that it gets, with the price at its right end. One of <see cref="Wide"/> does.</summary>
        public bool Fills { get; set; }
        /// <summary>In a table: when the name and the price have no room together, the price goes, and the name keeps all of its letters.</summary>
        internal bool KeepsName { get; set; }

        /// <summary>It stands on a raised card, or in the head of a group.</summary>
        internal bool OnRaised
        {
            get => _onRaised;
            set
            {
                if (_onRaised == value) return;
                _onRaised = value;
                Paint();
            }
        }

        /// <summary>Under the name of a slot, or of one with two lines, in every state. Set it before <see cref="Show(TacSimAct)"/>.</summary>
        internal string Second { get; set; } = string.Empty;
        /// <summary>So much at the right end of a button with two lines is for a mark of its owner, such as that it opens a list: the name keeps off it.</summary>
        internal float Trail { get; set; }
        internal float SecondWidth => _second == null || _second.text.Length == 0 ? 0f : Mathf.Ceil(_second.preferredWidth);

        /// <summary>Draws the ring of the keyboard around it.</summary>
        public bool Focused
        {
            get => _focused;
            set
            {
                _focused = value;
                Paint();
            }
        }

        /// <summary>Draws the button from the act, all at once, or takes it away when there is none for this player.</summary>
        public void Show(TacSimAct act)
        {
            Keep(act);
            Draw();
        }

        /// <summary>The same with <see cref="LayOut"/>, in one go.</summary>
        internal void Show(TacSimAct act, float width)
        {
            _width = width;
            Show(act);
        }

        /// <summary>The same act anew, for a button that stands there with these words already (<see cref="TacSimAct.ReadsAs"/>). It writes nothing.</summary>
        internal void Take(TacSimAct act) => Keep(act);

        private void Keep(TacSimAct act) => (_act, _waitsSince) = (act, Time.unscaledTime);

        /// <summary>What is left of the wait that the owner counts, between two draws too.</summary>
        private float OwnWait => Mathf.Clamp01((_act.Waits ?? 0f) - (Time.unscaledTime - _waitsSince) / TacSimSecondPress.WindowSeconds);

        /// <summary>Its act has just been done: its line is bright for a moment. The ground of the button never is, since a filled one waits for a press.</summary>
        internal void Flash()
        {
            _brightUntil = Time.unscaledTime + FlashSeconds;
            Paint();
        }
        internal bool IsBright => Time.unscaledTime < _brightUntil;

        /// <summary>
        /// The width that this act needs in all its states. A button that gets it stays as wide while it waits and after it has gone, so
        /// that what stands beside it does not move. Ask before <see cref="Show"/>.
        /// </summary>
        internal float WidthFor(TacSimAct act)
        {
            if (act.Shape != null) return _height;
            string after = act.Names != null ? act.Asks : null, gone = act.GoesOnce || act.Names != null && act.Local == null ? act.OutWords : null;
            string words = string.Join("\n", act.Label, act.Price, after, act.Total, gone, act.Cap, act.IsOfQuest ? DiamondName : null);
            float scale = _label.pixelsPerUnit;
            if (_widest.words == words && _widest.scale == scale) return _widest.width;
            float lead = LeadOf(act);
            float Of(string name, string price)
            {
                if (name == null) return 0f;
                _price.text = price ?? string.Empty;
                return 2f * _pad + lead + WidthOf(name) + (string.IsNullOrEmpty(price) ? 0f : 2f * Gap + 1f + Mathf.Ceil(_price.preferredWidth));
            }
            float width = Mathf.Max(Of(act.Label, act.Price), Mathf.Max(Of(after, act.Total ?? act.Price), Of(gone, null)));
            _widest = (words, scale, width);
            return width;
        }

        /// <summary>For the picture of all states: only one button in the client can wait for its second press.</summary>
        internal void Pose(TacSimAct act, TacSimKitState state, bool over = false, bool held = false, float timeLeft = 0f)
        {
            _posed = (state, timeLeft);
            _over = over;
            _held = held;
            Show(act);
        }

        /// <summary>
        /// Gives it this width at most. The button stands at the upper left corner of <see cref="Root"/>, and its line under it takes
        /// the whole width.
        /// </summary>
        /// <returns>The height with the line, and 0 when there is no button.</returns>
        public float LayOut(float width)
        {
            _width = width;
            return Lay();
        }

        /// <summary>
        /// A click counts when the mouse comes up. What the act sends, or its price, can have changed since the mouse went down: then the player has
        /// aimed at another one, and nothing goes.
        /// </summary>
        private void Press()
        {
            // The engine tells of the mouse that came up and of the click in one frame. A press with a key has no such frame.
            bool isOther = _aimedAt != null && _upIn == Time.frameCount && _aimedAt != AimOf(_act);
            _aimedAt = null;
            if (!isOther) _desk.Press(_act);
        }

        private static string AimOf(TacSimAct act) => act == null ? string.Empty : act.Local != null ? $"{act.Id ?? act.Label}" : string.Join("\n", act.Id, act.Command, act.Names, act.Price, act.Total);

        internal void MouseDown() => _aimedAt = AimOf(_act);
        internal void MouseUp() => _upIn = Time.frameCount;

        internal void Touch(bool over, bool held)
        {
            if (_posed != null || _over == over && _held == held) return;
            _over = over;
            _held = held;
            Paint();
        }

        internal void Follow()
        {
            if (_posed != null) return;
            _desk.TickInFrame();
            if (State == TacSimKitState.Armed || _wasBright) Paint();
        }

        private void Changed()
        {
            if (Root == null) _desk.OnChanged -= Changed;
            else Draw();
        }

        /// <summary>The state of an act on this button now, and <see cref="Line"/> for it. It draws nothing.</summary>
        internal (TacSimKitState State, string Line) StandingOf(TacSimAct act)
        {
            if (act == null || !act.Offered) return (TacSimKitState.Rest, string.Empty);
            var state = _posed?.state ??
                (_desk.IsOut(act) ? TacSimKitState.Sent
                : act.IsUnknown ? TacSimKitState.Unknown
                : !_desk.CanGo(act) ? TacSimKitState.Off
                : act.Waits != null || _desk.IsArmed(act) ? TacSimKitState.Armed
                : TacSimKitState.Rest);
            return (state, state switch
            {
                // Its owner says what the second press does, over all of the acts that give it.
                TacSimKitState.Armed when act.Waits != null => string.Empty,
                TacSimKitState.Armed => $"Press again{(act.Local == null ? " to send" : string.Empty)}: {act.Names}",
                TacSimKitState.Off => (string.IsNullOrEmpty(act.Reason) ? _desk.WhyNot : act.Reason) ?? string.Empty,
                TacSimKitState.Unknown => act.Reason ?? string.Empty,
                _ => string.Empty,
            });
        }

        private void Draw()
        {
            bool offered = _act != null && _act.Offered;
            Root.gameObject.SetActive(offered);
            (State, Line) = StandingOf(_act);
            if (!offered)
            {
                Says = string.Empty;
                return;
            }
            Button.interactable = State == TacSimKitState.Rest || State == TacSimKitState.Armed;
            Lay();
            Paint();
        }

        private void Paint()
        {
            if (_act == null) return;
            var (skin, words, dashed) = TacSimKitLook.Of(_act.Kind, State, _over, _held, _onRaised);
            float left = State != TacSimKitState.Armed ? 0f : _posed?.timeLeft ?? (_act.Waits != null ? OwnWait : _desk.TimeLeft);
            _wasBright = IsBright;
            if (_wasBright) skin = new TacSimSkin(skin.Fill, TacSimPalette.Text, TacSimKitLook.LeadsLine);
            _chrome.Wear(skin, dashed, left, TacSimKitLook.Bar(skin), _focused);
            _label.color = words;
            if (_second != null) _second.color = State == TacSimKitState.Rest ? TacSimPalette.TextMuted : words;
            if (_shape != null) _shape.color = words;
            bool isLive = State == TacSimKitState.Rest || State == TacSimKitState.Armed;
            _cap?.Dim(!isLive || _act.IsKeyOff);
            // On a filled button amber would not be seen.
            if (_diamond != null) _diamond.color = State == TacSimKitState.Rest && !IsFilled(_act.Kind) ? TacSimPalette.Amber : words;
            _price.color = _act.IsIncome && State == TacSimKitState.Rest && skin.Fill.a < 0.5f ? TacSimPalette.Green : words;
            _rule.color = TacSimKitLook.PriceRule(_act.Kind, State);
        }

        private static bool IsFilled(TacSimKitKind kind) => kind == TacSimKitKind.Quest || kind == TacSimKitKind.Bright || kind == TacSimKitKind.Ready;

        /// <summary>While several acts give the same answer no key is that of this one.</summary>
        private static string CapOf(TacSimAct act) => act.Waits != null ? null : act.Cap;

        /// <summary>What the key and the diamond of this act take before its name.</summary>
        private float LeadOf(TacSimAct act)
        {
            float lead = act.IsOfQuest && !_isSlot ? DiamondSize + LeadGap : 0f;
            if (string.IsNullOrEmpty(CapOf(act))) return lead;
            if (_cap == null) _cap = new TacSimKitCap(Button.transform, _label.font, act.Cap);
            else _cap.Say(act.Cap);
            return lead + _cap.Width + _leadGap;
        }

        /// <summary>The key and then the diamond, from here on. They stand in the same place in every state.</summary>
        private void LayLead(float x)
        {
            bool hasCap = !string.IsNullOrEmpty(CapOf(_act)), isOfQuest = _act.IsOfQuest;
            if (_cap != null) TacSimKitWords.Switch(_cap.Root, hasCap);
            if (_diamond != null) TacSimKitWords.Switch(_diamond, isOfQuest);
            if (hasCap)
            {
                TacSimKitWords.Stand(_cap.Root, x, _isSlot ? SlotTop : (_height - TacSimKitCap.Size) / 2f, _cap.Width, TacSimKitCap.Size);
                x += _cap.Width + _leadGap;
            }
            if (!isOfQuest) return;
            if (_diamond == null)
            {
                _diamond = TacSimBarParts.Box(Button.transform, DiamondName).gameObject.AddComponent<Image>();
                _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
                _diamond.raycastTarget = false;
            }
            // A slot has no room for it before its name, and no slot may move for it: it stands on the upper edge, near the right end.
            if (_isSlot) TacSimKitWords.Stand(_diamond.rectTransform, _width - SlotPad - DiamondSize, -DiamondSize / 2f, DiamondSize, DiamondSize);
            else TacSimKitWords.Stand(_diamond.rectTransform, x, (_height - DiamondSize) / 2f, DiamondSize, DiamondSize);
        }

        private float Lay()
        {
            if (_act == null || !_act.Offered) return 0f;
            if (LayShape()) return _height;
            string price = State == TacSimKitState.Sent ? null : State == TacSimKitState.Armed ? _act.Total ?? _act.Price : _act.Price;
            bool priced = !string.IsNullOrEmpty(price);
            _price.text = price ?? string.Empty;
            float figure = priced ? Mathf.Ceil(_price.preferredWidth) : 0f;
            float after = priced ? Gap + 1f + Gap + figure : 0f;

            string name = (State == TacSimKitState.Armed ? _act.Asks : State == TacSimKitState.Sent ? _act.OutWords : _act.Label) ?? string.Empty;
            float lead = LeadOf(_act);
            PreferredWidth = 2f * _pad + lead + WidthOf(name) + after;
            float room = _width > 0f ? _width : PreferredWidth;
            if (KeepsName && priced && PreferredWidth > room) (priced, after) = (false, 0f);
            _price.gameObject.SetActive(priced);
            _rule.gameObject.SetActive(priced);
            Says = priced ? $"{name} {price}" : name;
            float width = Fills ? room : Mathf.Min(PreferredWidth, room);
            float forName = width - 2f * _pad - after - lead;
            bool isInMiddle = Fills && !priced && !_isSlot;
            // The key stays where it stands beside the name at rest, also when another word comes.
            float from = _pad + (isInMiddle && lead > 0f ? Mathf.Floor(Mathf.Max(0f, forName - WidthOf(_act.Label ?? string.Empty)) / 2f) : 0f);
            _label.text = TacSimKitWords.Cut(name, _pad + forName - from, WidthOf);
            _label.alignment = isInMiddle && lead == 0f ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;

            TacSimKitWords.Stand((RectTransform)Button.transform, 0f, 0f, width, _height);
            LayLead(from);
            if (_isSlot)
            {
                _second.text = TacSimKitWords.Cut(Second, width - 2f * _pad, words =>
                {
                    _second.text = words;
                    return Mathf.Ceil(_second.preferredWidth);
                });
                TacSimKitWords.Stand(_label.rectTransform, from + lead, SlotTop, forName, TacSimKitCap.Size);
                TacSimKitWords.Stand(_second.rectTransform, _pad, SlotSecond, width - 2f * _pad, SlotSecondLine);
            }
            else
            {
                bool hasSecond = _second != null && !string.IsNullOrEmpty(Second);
                TacSimBarParts.Place(_label.rectTransform, Vector2.zero, Vector2.up, new Vector2(from + lead, hasSecond ? _height - DoubleTop - DoubleLine : 0f), new Vector2(_pad + lead + forName - Trail, hasSecond ? -DoubleTop : 0f));
                if (_second != null)
                {
                    TacSimKitWords.Switch(_second, hasSecond);
                    _second.text = Second ?? string.Empty;
                    TacSimKitWords.Stand(_second.rectTransform, 0f, DoubleSecond, width, DoubleSecondLine);
                }
            }
            if (priced)
            {
                float at = width - _pad - figure;
                TacSimBarParts.Place(_price.rectTransform, Vector2.zero, Vector2.up, new Vector2(at, 0f), new Vector2(at + figure, 0f));
                TacSimBarParts.Place(_rule.rectTransform, Vector2.zero, Vector2.up, new Vector2(at - Gap - 1f, 1f), new Vector2(at - Gap, -1f));
            }

            float height = _height;
            if (_line != null)
            {
                float wide = _width > 0f ? _width : Mathf.Max(width, LineWidth);
                float line = _line.Show(Line, State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, wide);
                _line.Root.anchoredPosition = new Vector2(0f, -_height - LineGap);
                if (line > 0f) height += LineGap + line;
                Root.sizeDelta = new Vector2(line > 0f ? wide : width, height);
            }
            else Root.sizeDelta = new Vector2(width, height);
            return height;
        }

        /// <summary>One with a shape keeps its size and its shape in every state. What a second press does stands where the owner shows <see cref="Line"/>.</summary>
        private bool LayShape()
        {
            bool has = _act.Shape != null;
            if (_shape != null) TacSimKitWords.Switch(_shape, has);
            TacSimKitWords.Switch(_label, !has);
            if (!has) return false;
            if (_shape == null)
            {
                _shape = TacSimPanelShapes.Put(Button.transform, _act.Shape.Value, ShapeSize, TacSimPalette.Text);
                _shape.name = "Shape";
            }
            _shape.sprite = TacSimPanelShapes.Of(_act.Shape.Value);
            float at = (_height - ShapeSize) / 2f;
            TacSimKitWords.Stand(_shape.rectTransform, at, at, ShapeSize, ShapeSize);
            TacSimKitWords.Switch(_price, false);
            TacSimKitWords.Switch(_rule, false);
            if (_cap != null) TacSimKitWords.Switch(_cap.Root, false);
            if (_diamond != null) TacSimKitWords.Switch(_diamond, false);
            _label.text = Says = _act.Label ?? string.Empty;
            PreferredWidth = _height;
            TacSimKitWords.Stand((RectTransform)Button.transform, 0f, 0f, _height, _height);
            Root.sizeDelta = new Vector2(_height, _height);
            return true;
        }

        /// <summary>A text tells the width of its own words alone.</summary>
        private float WidthOf(string words)
        {
            _label.text = words;
            return Mathf.Ceil(_label.preferredWidth);
        }
    }

    /// <summary>Tells a button of the kit of the pointer, and of each frame.</summary>
    internal sealed class TacSimKitTouch : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        internal TacSimKitButton On;
        private bool _over;
        private bool _held;

        public void OnPointerEnter(PointerEventData eventData) => Set(true, _held);
        public void OnPointerExit(PointerEventData eventData) => Set(false, _held);
        public void OnPointerDown(PointerEventData eventData)
        {
            On?.MouseDown();
            Set(_over, true);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            On?.MouseUp();
            Set(_over, false);
        }

        // A window that closes under the pointer sends no exit.
        private void OnDisable() => Set(false, false);

        private void LateUpdate() => On?.Follow();

        private void Set(bool over, bool held)
        {
            _over = over;
            _held = held;
            On?.Touch(over, held);
        }
    }

    /// <summary>A line with a rule at its left: what a second press does, why an act is off, or what the server refused. It wraps and is never cut.</summary>
    internal sealed class TacSimKitLine
    {
        /// <summary><see cref="Quiet"/> has no rule, for words such as that somebody is thinking.</summary>
        public enum Tone { Deed, Reason, Refused, Quiet }

        private const int Size = 13;
        internal const float LineHeight = 17f;
        private const float Inset = 11f;

        private readonly Text _words;
        private readonly Image _rule;

        public TacSimKitLine(Transform parent, Font font)
        {
            Root = TacSimBarParts.Box(parent, "KitLine");
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _words = TacSimBarParts.Word(Root, font, string.Empty, Size, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Text);
            _words.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_words);
            _rule = TacSimBarParts.Box(Root, "Rule").gameObject.AddComponent<Image>();
            _rule.raycastTarget = false;
            Root.gameObject.SetActive(false);
        }

        public RectTransform Root { get; }

        /// <summary>How wide it is with these words on one line.</summary>
        internal float WidthOf(string plain)
        {
            _words.text = plain;
            return Inset + Mathf.Ceil(_words.preferredWidth);
        }

        /// <returns>The height, and 0 for empty words: then it is hidden.</returns>
        public float Show(string plain, Tone tone, float width)
        {
            bool any = !string.IsNullOrEmpty(plain);
            Root.gameObject.SetActive(any);
            if (!any) return 0f;
            float inset = tone == Tone.Quiet ? 0f : Inset;
            _words.color = tone == Tone.Deed ? TacSimPalette.Text : tone == Tone.Quiet ? TacSimPalette.TextMuted : TacSimPalette.TextOverWorld;
            _rule.color = tone == Tone.Deed ? TacSimPalette.Text : tone == Tone.Refused ? TacSimPalette.Red : TacSimPalette.QuietRule;
            _rule.gameObject.SetActive(tone != Tone.Quiet);
            float height = LineHeight * TacSimKitWords.Lines(_words, plain, width - inset);
            Root.sizeDelta = new Vector2(width, height);
            TacSimKitWords.Stand(_words.rectTransform, inset, 0f, width - inset, height);
            TacSimKitWords.Stand(_rule.rectTransform, 0f, 0f, 2f, height);
            return height;
        }
    }

    /// <summary>Words of the kit: what gives way when there is no room, and how money is written.</summary>
    internal static class TacSimKitWords
    {
        private const string End = "…";

        /// <summary>The words, or as many letters as fit with "…" behind them.</summary>
        /// <param name="measure">The width of words, in units.</param>
        public static string Cut(string words, float room, Func<string, float> measure)
        {
            if (string.IsNullOrEmpty(words)) return string.Empty;
            if (measure(words) <= room) return words;
            int fits = 0, over = words.Length;
            while (over - fits > 1)
            {
                int middle = (fits + over) / 2;
                if (measure(Head(words, middle)) <= room) fits = middle;
                else over = middle;
            }
            return Head(words, fits);
        }

        private static string Head(string words, int letters)
        {
            // Half of a pair is no letter.
            if (letters > 0 && char.IsHighSurrogate(words[letters - 1])) letters--;
            return words.Substring(0, letters).TrimEnd() + End;
        }

        /// <summary>Money as it stands on a button and in a figure: "1,400 cr", and "2.50 cr" with the parts of a credit.</summary>
        public static string Credits(long minor) =>
            (minor / 100m).ToString(minor % 100 == 0 ? "N0" : "N2", CultureInfo.InvariantCulture) + " cr";

        /// <summary>Lines as far apart as on the boards. A text of the client stands in lower ones, for the windows that were made for the built-in font.</summary>
        internal static void OpenLines(Text text)
        {
            text.lineSpacing = 1f;
            if (!(text is TacSimText ours)) return;
            ours.LineSlack = 0f;
            ours.OnPixels = true;
        }

        /// <summary>A figure and its unit stay on one line: `24,000 cr`, `12 t` and `4.8 m³` have a space that no line breaks at.</summary>
        internal static string WithUnits(string words) => Regex.Replace(words ?? string.Empty, "(?<=[0-9]) (?=(cr|t|m³)(?![a-z]))", "\u00a0");

        /// <summary>Writes the words, and tells how many lines they take at this width.</summary>
        internal static int Lines(Text text, string words, float width)
        {
            text.text = words;
            // Without an engine nothing tells the height.
            float high = text is TacSimText ours ? ours.Measure(words, text.fontSize, width).y : 0f;
            if (high > 1f) return Mathf.Max(1, Mathf.RoundToInt(high / (text.fontSize * TacSimFonts.PlexLine)));
            int lines = Broken(text, words, width).Count;
            text.text = words;
            return lines;
        }

        /// <summary>
        /// The words on lines of this width, broken between two words. For words that need to know where each line ends, such as a link with a
        /// line under it: a text that wraps by itself does not tell.
        /// </summary>
        internal static List<string> Broken(Text text, string words, float width)
        {
            float WidthOf(string part)
            {
                text.text = part;
                return text.preferredWidth;
            }
            var lines = new List<string>();
            foreach (string paragraph in words.Split('\n'))
            {
                string line = string.Empty;
                foreach (string word in paragraph.Split(' '))
                {
                    string longer = line.Length == 0 ? word : $"{line} {word}";
                    if (line.Length > 0 && WidthOf(longer) > width)
                    {
                        lines.Add(line);
                        line = word;
                    }
                    else line = longer;
                }
                lines.Add(line);
            }
            return lines;
        }

        /// <summary>Puts a part on the screen or takes it off, and does nothing when it is so already.</summary>
        internal static void Switch(Component part, bool on)
        {
            if (part.gameObject.activeSelf != on) part.gameObject.SetActive(on);
        }

        /// <summary>Puts a part so far from the upper left corner of what it is in, and tells it its size.</summary>
        internal static void Stand(RectTransform part, float x, float y, float width, float height)
        {
            TacSimBarParts.Place(part, Vector2.up, Vector2.up, new Vector2(x, -y - height), new Vector2(x + width, -y));
            part.sizeDelta = new Vector2(width, height);
        }
    }
}
