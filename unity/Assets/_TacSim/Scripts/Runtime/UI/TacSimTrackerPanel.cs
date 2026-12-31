using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Draws the card of the tracker, 320 wide at the right edge and as high as what it says. Nothing in it is ever cut off: where it has
    /// less room it leaves out the steps, then the line of the ship and the row about another quest.
    /// </summary>
    internal sealed class TacSimTrackerPanel
    {
        /// <summary>The room of the windows, the names over people and the tools know it by this name.</summary>
        internal const string ObjectName = "PinnedObjectiveTracker";
        internal const string NextButton = "TrackerNext", SizeButton = "TrackerSize", RoomButton = "TrackerRoom", NoteButton = "TrackerNote", AwayButton = "TrackerAway";

        private const float Width = TacSimFrameLayout.TrackerWidth, Side = 17f, Inner = Width - 2f * Side, Right = Side + Inner;
        private const float Gap = 10f, HeadRow = 16f, Small = 20f, TickHigh = 4f, TickGap = 4f, Line = 18f;
        /// <summary>From the edge to the words beside the badge of a step, and beside the diamond.</summary>
        private const float StepLeft = 26f, NextLeft = 15f;
        private const float Diamond = 9f, AsidePad = 14f, NoteAir = 9f, NoteSide = 10f;
        private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

        private readonly RectTransform _hud, _root;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimChrome _chrome;
        private readonly TacSimPanelText _head, _figure, _kicker, _title, _words, _more, _next, _place, _far, _ship, _noteHead, _noteLine;
        private readonly Button _cycle, _size, _room, _note;
        private readonly Image _sizeWay, _rule, _diamond;
        private readonly RectTransform _noteBox, _noteMark;
        private readonly List<Image> _ticks = new List<Image>();
        private readonly List<StepView> _steps = new List<StepView>();
        private readonly List<(TacSimPanelText Words, Image Under)> _roomLines = new List<(TacSimPanelText, Image)>();
        /// <summary>The main button: the high one of an offer, the usual one, and one with smaller letters for a long name.</summary>
        private readonly TacSimKitButton _tall, _wide, _tight;
        private readonly TacSimLogButton _away;
        private readonly TacSimKitLine _why;

        private TacSimTrackerCard _card;
        private TacSimAct _walk;
        private string _signature, _pressable;
        private bool _hasOther, _isSmall;
        private float _top = 124f, _hudHeight, _scale;
        private float? _most;
        private Canvas _canvas;

        private sealed class StepView
        {
            public TacSimStepBadge Badge;
            public TacSimPanelText Title, Count;
        }

        internal TacSimTrackerPanel(Transform hud, Font font, TacSimKitDesk desk, Action cycle, Action resize)
        {
            _hud = hud as RectTransform;
            _font = font;
            _desk = desk;
            _root = TacSimBarParts.Box(hud, ObjectName);
            _root.anchorMin = _root.anchorMax = Vector2.one;
            var fill = _root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelFill);
            _chrome = fill.GetComponent<TacSimChrome>();

            TacSimPanelText Text(int size, float line, TacSimFace face, Color ink, bool isMarkup = false, Transform on = null) => new TacSimPanelText(on != null ? on : _root, font, size, line, face, ink, isMarkup);
            _head = Text(11, HeadRow, TacSimFace.Label, TacSimPalette.TextMuted);
            _figure = Text(12, HeadRow, TacSimFace.Number, TacSimPalette.TextMuted);
            _kicker = Text(11, 15f, TacSimFace.Label, TacSimPalette.Amber);
            _title = Text(19, 23f, TacSimFace.Title, TacSimPalette.Text);
            _words = Text(13, Line, TacSimFace.Body, TacSimPalette.TextSecondary);
            _more = Text(13, Line, TacSimFace.Body, TacSimPalette.TextMuted);
            _next = Text(13, Line, TacSimFace.Body, TacSimPalette.TextSecondary, isMarkup: true);
            _place = Text(13, Line, TacSimFace.Body, TacSimPalette.TextSecondary, isMarkup: true);
            _ship = Text(13, Line, TacSimFace.Body, TacSimPalette.TextMuted);

            _cycle = TacSimBarParts.Flat(_root, NextButton, cycle);
            Stand(TacSimPanelShapes.Put(_cycle.transform, TacSimPanelShape.ChevronRight, 14f, TacSimPalette.TextMuted), 3f, 3f, 14f, 14f);
            _size = TacSimBarParts.Flat(_root, SizeButton, resize);
            _sizeWay = TacSimPanelShapes.Put(_size.transform, TacSimPanelShape.ChevronUp, 14f, TacSimPalette.TextMuted);
            Stand(_sizeWay, 3f, 3f, 14f, 14f);
            _rule = TacSimPanelColumn.Hairline(_root);
            _diamond = TacSimBarParts.Box(_root, "NextMark").gameObject.AddComponent<Image>();
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _diamond.color = TacSimPalette.Amber;
            _diamond.raycastTarget = false;

            _room = TacSimBarParts.Flat(_root, RoomButton, () => _desk.Press(_walk));
            _far = Text(13, Line, TacSimFace.Body, TacSimPalette.TextMuted);

            TacSimKitButton Main(float height, bool half) => new TacSimKitButton(_root, half ? "TrackerActTight" : "TrackerAct", font, desk, height, ownLine: false, half: half) { Fills = true };
            _tall = Main(TacSimKitButton.Normal, false);
            _wide = Main(TacSimKitButton.Wide, false);
            _tight = Main(TacSimKitButton.Wide, true);
            _away = new TacSimLogButton(_root, AwayButton, font, string.Empty, 14, FontStyle.Normal, TacSimLogButton.Look.Lined);
            _away.Button.onClick.AddListener(() => _desk.Press(_card?.Aside));
            _why = new TacSimKitLine(_root, font);

            _noteBox = TacSimLogPanel.Framed(_root, "NoteBox", 4f, Clear, Clear);
            _noteBox.GetComponent<Image>().raycastTarget = false;
            _note = TacSimBarParts.Flat(_noteBox, NoteButton, () => _desk.Press(_card?.Note?.Open));
            _noteMark = TacSimMarkBox.Make(_noteBox, font);
            _noteHead = Text(13, Line, TacSimFace.Strong, TacSimPalette.Green, on: _noteBox);
            _noteLine = Text(13, Line, TacSimFace.Body, TacSimPalette.Text, on: _noteBox);

            _root.gameObject.SetActive(false);
            _desk.OnChanged += () =>
            {
                if (_root != null && IsShown) Draw();
            };
        }

        internal RectTransform Root => _root;
        internal bool IsShown => _root != null && _root.gameObject.activeSelf;
        /// <summary>It is there, and has not stepped back behind a window.</summary>
        internal bool CanBeSeen => IsShown && !(_root.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);
        internal Text KickerText => _kicker.Text;
        internal float Height { get; private set; }
        /// <summary>How many of the steps stand there. They go first where there is no room.</summary>
        internal int StepsShown { get; private set; }
        internal Button MainButton => MainNow?.Button;
        /// <summary>For the tests: counts lines with the letters of the real font.</summary>
        internal TacSimLinesOf LinesOf { get; set; }
        private TacSimKitButton MainNow { get; set; }

        /// <summary>Gives it another card. One that says and does the same is not drawn again.</summary>
        /// <param name="hasOther">There is another quest to go to with the small button in the head.</param>
        internal void Show(TacSimTrackerCard card, bool hasOther)
        {
            string signature = card.Signature;
            _card = card;
            _walk = card.Walk.Length > 0 ? new TacSimAct { Id = $"walk:{card.Walk}", Label = card.Room, Command = card.Walk } : null;
            if (_signature == signature && _hasOther == hasOther) return;
            _signature = signature;
            _hasOther = hasOther;
            Draw();
        }

        internal void SetShown(bool shown)
        {
            if (_root == null || _root.gameObject.activeSelf == shown) return;
            _root.gameObject.SetActive(shown);
            // The desk may have told something meanwhile, and nothing under the mouse was there a moment ago.
            if (!shown) return;
            _pressable = null;
            Draw();
        }

        internal void SetSmall(bool small)
        {
            if (_isSmall == small) return;
            _isSmall = small;
            Draw();
        }

        /// <summary>In each frame: how far down it begins, and the most height that it has there. Without one it is all of the screen, and else the card is short.</summary>
        internal void StandAt(float top, float? most)
        {
            if (_canvas == null) _canvas = _root.GetComponentInParent<Canvas>();
            float hud = _hud != null && _hud.rect.height > 1f ? _hud.rect.height : TacSimScreenFit.BoardHeight, scale = _canvas != null ? _canvas.rootCanvas.scaleFactor : 1f;
            if (_top == top && _most == most && _hudHeight == hud && _scale == scale) return;
            (_top, _most, _hudHeight, _scale) = (top, most, hud, scale);
            Draw();
        }

        // ---- Drawing ------------------------------------------------------------------------------------------

        private void Draw()
        {
            if (_card == null) return;
            float most = _most ?? (_hudHeight > 1f ? _hudHeight : TacSimScreenFit.BoardHeight) - _top - TacSimFrameLayout.BottomMargin;
            int steps = _most.HasValue ? 0 : _card.Steps.Count;
            float height = Lay(steps, true, true);
            while (height > most && steps > 0) height = Lay(--steps, true, true);
            if (height > most) height = Lay(0, true, false);
            if (height > most) height = Lay(0, false, false);
            StepsShown = _isSmall ? 0 : steps;
            Height = height;
            _root.offsetMin = new Vector2(-TacSimFrameLayout.SideMargin - Width, -_top - height);
            _root.offsetMax = new Vector2(-TacSimFrameLayout.SideMargin, -_top);
            _chrome.Wear(new TacSimSkin(TacSimPalette.PanelFill, _card.IsFinished ? TacSimPalette.OnPanel(TacSimPalette.Green, 0.60f) : TacSimPalette.OnPanel(TacSimPalette.Amber, 0.45f)));

            // Another button can lie under the mouse now.
            string now = string.Join("\n", new[] { (_card.Main?.Id, MainNow?.Root), (_card.Aside?.Id, _away.Root), (_walk?.Id, (RectTransform)_room.transform), (_card.Note?.Open?.Id, _noteBox) }
                .Where(one => one.Item2 != null && one.Item2.gameObject.activeSelf).Select(one => $"{one.Item1} {one.Item2.anchoredPosition}"));
            if (now == _pressable) return;
            _pressable = now;
            _desk.RowsMoved();
        }

        /// <returns>The height of the card.</returns>
        private float Lay(int steps, bool ship, bool note)
        {
            var card = _card;
            float y = Side;
            LayHead(y);
            y += HeadRow + Gap;
            y += LayTicks(card.Ticks, y);

            _kicker.Say(card.Kicker.ToUpperInvariant(), card.IsFinished ? TacSimPalette.Green : card.State == TacSimTrackerState.RecoverRig ? TacSimPalette.Red : TacSimPalette.Amber);
            // The ticks say of the tour where it stands. Of another quest the small card says with this line that it is optional.
            if (Has(_kicker, card.Kicker.Length > 0 && (!_isSmall || card.Ticks.Count == 0))) y += _kicker.LayOut(Side, y, Inner, LinesOf) + 4f;
            _title.Say(card.Title, TacSimPalette.Text);
            y += _title.LayOut(Side, y, Inner, LinesOf);

            bool open = !_isSmall;
            _words.Say(card.Words, TacSimPalette.TextSecondary);
            if (Has(_words, open && card.Words.Length > 0)) y += Gap + _words.LayOut(Side, y + Gap, Inner, LinesOf);
            y = LaySteps(open ? steps : 0, y);
            int left = open && !_most.HasValue ? card.Steps.Count - steps : 0;
            _more.Say(left == 1 ? "1 more step" : $"{left} more steps", TacSimPalette.TextMuted);
            if (Has(_more, left > 0)) y += 4f + _more.LayOut(Side + StepLeft, y + 4f, Inner - StepLeft, LinesOf);

            bool leads = open && (card.Next.Length > 0 || card.Place.Length > 0 || card.Room.Length > 0), ruled = leads && (card.Words.Length > 0 || steps > 0);
            _rule.gameObject.SetActive(ruled);
            if (ruled)
            {
                Stand(_rule, Side, y + Gap, Inner, 1f);
                y += Gap + 1f;
            }
            if (leads) y += Gap;
            y = LayNext(leads, y);
            string ofShip = ship ? card.Ship : string.Empty;
            _ship.Say(ofShip, card.IsShipShort ? TacSimPalette.Red : TacSimPalette.TextMuted);
            if (Has(_ship, open && ofShip.Length > 0)) y += 6f + _ship.LayOut(Side + NextLeft, y + 6f, Inner - NextLeft, LinesOf);
            y = LayActs(open, y);
            y = LayNote(open && note ? card.Note : null, y);
            return y + Side;
        }

        private static bool Has(TacSimPanelText text, bool isOn)
        {
            if (text.Text.gameObject.activeSelf != isOn) text.Text.gameObject.SetActive(isOn);
            return isOn;
        }

        private static void Stand(Component part, float x, float y, float width, float height) => TacSimPanelColumn.Stand((RectTransform)part.transform, x, y, width, height);

        private void LayHead(float y)
        {
            _head.Say(_card.Head.ToUpperInvariant(), TacSimPalette.TextMuted);
            _head.LayOutLine(Side, y);
            // The mark of the button ends where the ticks do.
            float right = Right + 3f - Small;
            Stand(_size, right, y - 2f, Small, Small);
            _sizeWay.sprite = TacSimPanelShapes.Of(_isSmall ? TacSimPanelShape.ChevronDown : TacSimPanelShape.ChevronUp);
            _cycle.gameObject.SetActive(_hasOther);
            if (_hasOther) Stand(_cycle, right -= Small, y - 2f, Small, Small);
            _figure.Say(_card.Figure, TacSimPalette.TextMuted);
            if (Has(_figure, _card.Figure.Length > 0)) _figure.LayOutLine(right - 5f - _figure.Width, y);
        }

        private float LayTicks(IReadOnlyList<TacSimTourTick> ticks, float y)
        {
            while (_ticks.Count < ticks.Count)
            {
                var tick = TacSimBarParts.Box(_root, "Tick").gameObject.AddComponent<Image>();
                TacSimUiTheme.ApplyBarFillChrome(tick, TacSimPalette.Track);
                tick.raycastTarget = false;
                _ticks.Add(tick);
            }
            for (int i = 0; i < _ticks.Count; i++)
            {
                _ticks[i].gameObject.SetActive(i < ticks.Count);
                if (i >= ticks.Count) continue;
                float wide = (Inner - (ticks.Count - 1) * TickGap) / ticks.Count;
                Stand(_ticks[i], Side + i * (wide + TickGap), y, wide, TickHigh);
                var skin = ticks[i] switch
                {
                    TacSimTourTick.Done => new TacSimSkin(_card.IsFinished ? TacSimPalette.Green : TacSimPalette.Amber, Clear),
                    TacSimTourTick.Now => new TacSimSkin(Clear, TacSimPalette.Amber),
                    _ => new TacSimSkin(TacSimPalette.Track, Clear),
                };
                _ticks[i].GetComponent<TacSimChrome>()?.Wear(skin);
            }
            return ticks.Count > 0 ? TickHigh + Gap : 0f;
        }

        private float LaySteps(int count, float y)
        {
            while (_steps.Count < count)
                _steps.Add(new StepView
                {
                    Badge = new TacSimStepBadge(_root, _font),
                    Title = new TacSimPanelText(_root, _font, 13, Line, TacSimFace.Body, TacSimPalette.TextSecondary),
                    Count = new TacSimPanelText(_root, _font, 12, 17f, TacSimFace.Number, TacSimPalette.TextMuted),
                });
            for (int i = 0; i < _steps.Count; i++)
            {
                var view = _steps[i];
                bool used = i < count;
                Has(view.Title, used);
                Has(view.Count, used && _card.Steps[i].Under.Length > 0);
                if (!used)
                {
                    view.Badge.Hide();
                    continue;
                }
                var step = _card.Steps[i];
                y += i == 0 ? Gap : 8f;
                view.Badge.Show(step.Number, step.State, Side, y);
                view.Title.Say(step.Title, TacSimPalette.TextSecondary);
                y += view.Title.LayOut(Side + StepLeft, y, Inner - StepLeft, LinesOf);
                view.Count.Say(step.Under, step.State == TacSimStepState.Ready ? TacSimPalette.Green : TacSimPalette.TextMuted);
                if (step.Under.Length > 0) y += view.Count.LayOut(Side + StepLeft, y, Inner - StepLeft, LinesOf);
            }
            return y;
        }

        private float LayNext(bool isOn, float y)
        {
            var card = _card;
            const float left = Side + NextLeft, room = Inner - NextLeft;
            _diamond.gameObject.SetActive(isOn);
            if (isOn) Stand(_diamond, Side - 1f, y + 5f, Diamond, Diamond);
            string next = MushProtocol.EscapeUnityRichText(card.Next);
            // An offer has nothing before the name of the person, and it is less than what is said of a quest.
            _next.Say(card.SaysNext && next.Length > 0 ? $"<color=#F2B544><b>Next</b></color> {next}" : next, card.State == TacSimTrackerState.Offer ? TacSimPalette.TextMuted : TacSimPalette.TextSecondary);
            if (Has(_next, isOn && next.Length > 0)) y += _next.LayOut(left, y, room, LinesOf);
            string place = MushProtocol.EscapeUnityRichText(card.Place), note = MushProtocol.EscapeUnityRichText(card.PlaceNote);
            _place.Say(note.Length > 0 ? $"{place}{card.Joint.TrimEnd(' ')} <color=#93A4B8>{note}</color>" : place, TacSimPalette.TextSecondary);
            if (Has(_place, isOn && place.Length > 0)) y += _place.LayOut(left, y, room, LinesOf);
            return LayRoom(isOn && card.Room.Length > 0, left, y, room);
        }

        /// <summary>The name of the room that a press walks to. Without a connection nobody can walk, and it is no link.</summary>
        private float LayRoom(bool isOn, float left, float y, float room)
        {
            _room.gameObject.SetActive(isOn);
            Has(_far, isOn && _card.Far.Length > 0);
            var lines = isOn ? Wrap(_card.Room, room) : new List<string>();
            while (_roomLines.Count < lines.Count)
            {
                var words = new TacSimPanelText(_room.transform, _font, 13, Line, TacSimFace.Body, TacSimPalette.Cyan);
                _roomLines.Add((words, TacSimPanelColumn.Hairline(_room.transform, TacSimPalette.Cyan)));
            }
            bool goes = _desk.WhyNot == null;
            _room.interactable = goes;
            float widest = 0f, last = 0f;
            for (int i = 0; i < _roomLines.Count; i++)
            {
                var (words, under) = _roomLines[i];
                Has(words, i < lines.Count);
                under.gameObject.SetActive(i < lines.Count && goes);
                if (i >= lines.Count) continue;
                words.Say(lines[i], goes ? TacSimPalette.Cyan : TacSimPalette.TextMuted);
                last = words.Width;
                widest = Mathf.Max(widest, last);
                words.LayOutLine(0f, i * Line);
                Stand(under, 0f, i * Line + 16f, last, 1f);
            }
            if (!isOn) return y;
            Stand(_room, left, y, widest, lines.Count * Line);
            y += lines.Count * Line;
            if (_card.Far.Length == 0) return y;
            _far.Say($"· {_card.Far}", TacSimPalette.TextMuted);
            if (last + 5f + _far.Width <= room)
            {
                _far.LayOutLine(left + last + 5f, y - Line);
                return y;
            }
            _far.Say(_card.Far, TacSimPalette.TextMuted);
            return y + _far.LayOut(left, y, room, LinesOf);
        }

        /// <summary>The words line by line, since each line of a link has a line under it.</summary>
        private List<string> Wrap(string words, float room)
        {
            var lines = new List<string>();
            foreach (string word in words.Split(' '))
            {
                string longer = lines.Count == 0 ? word : $"{lines[lines.Count - 1]} {word}";
                bool fits = lines.Count > 0 && (LinesOf?.Invoke(longer, TacSimFace.Body, 13, room) ?? (WidthOf(longer) <= room ? 1 : 2)) == 1;
                if (lines.Count == 0 || !fits) lines.Add(word);
                else lines[lines.Count - 1] = longer;
            }
            return lines;
        }

        private float WidthOf(string words)
        {
            _far.Say(words, TacSimPalette.TextMuted);
            return _far.Width;
        }

        private float LayActs(bool isOn, float y)
        {
            var main = isOn ? _card.Main : null;
            var aside = isOn ? _card.Aside : null;
            _away.Root.gameObject.SetActive(aside != null);
            MainNow = null;
            float height = _card.State == TacSimTrackerState.Offer ? TacSimKitButton.Normal : TacSimKitButton.Wide, away = 0f;
            if (aside != null)
            {
                _away.Say(aside.Label);
                away = _away.WordWidth + 2f * AsidePad;
            }
            bool under = false;
            if (main != null)
            {
                float room = Inner - (aside != null ? away + 8f : 0f);
                MainNow = height > TacSimKitButton.Wide ? _tall : _wide.WidthFor(main) <= room ? _wide : _tight;
                // A long name stands alone in its row, and is not cut.
                under = MainNow.WidthFor(main) > room;
                if (under) room = Inner;
                y += Gap;
                MainNow.Show(main);
                MainNow.LayOut(room);
                MainNow.Root.anchoredPosition = new Vector2(Side, -y);
                if (under) y += height + 8f;
            }
            else if (aside != null) y += Gap;
            foreach (var one in new[] { _tall, _wide, _tight })
                if (one != MainNow) one.Show(null);
            if (aside != null) Stand(_away.Root, under ? Side : Right - away, y, under ? Inner : away, height);
            if (main != null || aside != null) y += height;
            // Why the button is off has the whole width.
            float why = _why.Show(MainNow?.Line, TacSimKitLine.Tone.Reason, Inner);
            if (why > 0f)
            {
                _why.Root.anchoredPosition = new Vector2(Side, -y - 6f);
                y += 6f + why;
            }
            return y;
        }

        private float LayNote(TacSimTrackerNote note, float y)
        {
            _noteBox.gameObject.SetActive(note != null);
            if (note == null) return y;
            y += Gap;
            var ink = note.IsReady ? TacSimPalette.Green : TacSimPalette.Amber;
            _noteBox.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.OnPanel(ink, 0.12f), Clear));
            TacSimMarkBox.Show(_noteMark, note.Mark, ink);
            const float left = NoteSide + TacSimMarkBox.Size + 10f, room = Inner - left - NoteSide;
            _noteHead.Say(note.Head, ink);
            _noteLine.Say(note.Line, TacSimPalette.Text);
            float at = NoteAir + _noteHead.LayOut(left, NoteAir, room, LinesOf);
            at += _noteLine.LayOut(left, at, room, LinesOf) + NoteAir;
            Stand(_noteBox, Side, y, Inner, at);
            Stand(_note, 0f, 0f, Inner, at);
            _noteMark.anchoredPosition = new Vector2(NoteSide, -Mathf.Floor((at - TacSimMarkBox.Size) / 2f));
            return y + at;
        }
    }
}
