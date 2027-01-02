using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Arena;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The practice detachment, or the squad of who leads the side, or the one machine of a pod pair: one of them at a time, since the machines of a
    /// detachment take no squad orders. It is there only while there is somebody to order, or a detachment to read. In that one only its leader has
    /// the buttons. Its height is the same with and without an answer, so that no button moves for what it did.
    /// </summary>
    internal sealed class TacSimSquadCard : ITacSimGroundCard
    {
        internal const string Name = "FightSquad", OrderName = "SquadOrder_", TickName = "SquadTheyHoldFire", SegmentsName = "SquadPick", PlacesName = "SquadPlaces", UnitsName = "SquadSupport", AllPick = "all";
        internal const float Head = 30f;
        private const float Side = 14f, UnderHead = 6f, ChipGap = 4f, UnderChips = 4f, WhomHigh = 22f, UnderWhom = 2f, ButtonGap = 4f, Between = 5f, OverAnswer = 5f, AnswerLine = 16f, Foot = 7f, Gap = 8f;
        private const float TickGap = 7f, BesideName = 4f, AsideLine = 15f, Chevron = 12f, ChevronSide = 8f, ChevronRoom = 14f;
        private const int ChipsInRow = 3, AnswerSize = 12;
        private static readonly string[][] Rows = { new[] { "engage", "advance", "hold" }, new[] { "screen", "withdraw", "support", "release" } };
        /// <summary>How the second row shares its width, by the longest words of each. The first has three equal parts.</summary>
        private static readonly float[] SecondRow = { 92f, 78f, 92f, 75f };

        private readonly TacSimFight _fight;
        private readonly Func<Vector2> _screen;
        private readonly Font _font;
        private readonly RectTransform _root, _tickRow;
        private readonly Text _head, _tickWords;
        private readonly TacSimPagePen _pen;
        private readonly Button _tickButton;
        private readonly TacSimKitTick _tick;
        private readonly TacSimKitSegments _segments;
        private readonly TacSimKitMenu _places, _units;
        private readonly List<TacSimSquadChip> _chips = new List<TacSimSquadChip>();
        private readonly Dictionary<string, TacSimKitButton> _buttons = new Dictionary<string, TacSimKitButton>();
        private readonly Dictionary<string, Image> _chevrons = new Dictionary<string, Image>();
        private readonly TacSimSquadAnswers _answers = new TacSimSquadAnswers();
        private (long Match, string Callsign, bool IsPractice) _of;
        private string _over;
        private float _atY, _high;

        /// <param name="screen">How large the screen is, for the lists that open out of the card.</param>
        internal TacSimSquadCard(TacSimFight fight, Font font, Func<Vector2> screen)
        {
            (_fight, _font, _screen) = (fight, font, screen);
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Squad), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _head = TacSimBarParts.Word(_root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_head, TacSimFace.Label);
            _pen = new TacSimPagePen(_root, font);
            _segments = new TacSimKitSegments(_root, SegmentsName, font, id => fight.SquadPicked = id == AllPick ? null : id, shares: true);

            _tickRow = TacSimKitChoices.Root(_root, TickName);
            _tickRow.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _tickButton = _tickRow.gameObject.AddComponent<Button>();
            _tickButton.targetGraphic = _tickRow.GetComponent<Image>();
            _tickButton.onClick.AddListener(() => fight.TheyHoldFire = !fight.TheyHoldFire);
            _tick = new TacSimKitTick(_tickRow);
            _tickWords = TacSimBarParts.Word(_tickRow, font, TacSimSquadWords.TheyHoldFire, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);

            _places = new TacSimKitMenu(_root, PlacesName, font, letter => Press(fight.Order("advance", letter)), isBare: true);
            _units = new TacSimKitMenu(_root, UnitsName, font, callsign => Press(fight.Order("support", callsign)), isBare: true);
            fight.OnVerb += Went;
            fight.OnLine += line =>
            {
                if (_answers.Hear(line, fight.Frame)) fight.Touch();
            };
            TacSimKitWords.Switch(_root, false);
        }

        private void Press(TacSimAct act)
        {
            if (_fight.Acts.CanGo(act)) _fight.Acts.Press(act);
        }

        /// <summary>An order goes out. For a detachment the server answers without saying which one.</summary>
        private void Went(string line)
        {
            if (_fight.Acts.Pressing?.StartsWith(TacSimFight.OrderId, StringComparison.Ordinal) != true || _fight.Detachment is not { } all) return;
            string what = _fight.Acts.Pressing.Substring(TacSimFight.OrderId.Length);
            int at = line.LastIndexOf(what.ToUpperInvariant(), StringComparison.Ordinal);
            if (at >= 0) _answers.Went(Picked(all)?.Callsign, what, line.Substring(at));
        }

        /// <summary>The picked slot while the roster has it, or null for all.</summary>
        private ArenaDetachmentSlot Picked(ArenaDetachmentState all) => all.Slots.FirstOrDefault(slot => TacSimSquadWords.Number(slot) == _fight.SlotPicked);

        // ---- For the tests -----------------------------------------------------------------------------------

        internal TacSimKitButton ButtonOf(string what) => _buttons.TryGetValue(what, out var button) && button.Id != null ? button : null;
        internal TacSimSquadChip Chip(int number) => _chips.Count >= number && _chips[number - 1].Root.gameObject.activeSelf ? _chips[number - 1] : null;
        internal TacSimKitTick Tick => _tick;
        internal Button TickButton => _tickButton;
        internal TacSimKitMenu Places => _places;
        internal TacSimKitMenu Units => _units;
        /// <summary>The pointer is on this order, or on none.</summary>
        internal void Point(string what)
        {
            if (_over == what) return;
            _over = what;
            _fight.Touch();
        }

        // ---- Drawing -----------------------------------------------------------------------------------------

        public bool Grows => false;
        public float High(float width) => _high = Write(width);
        public float Least(float width) => _high;

        public void Draw(Rect at)
        {
            _atY = at.y;
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            // What can be picked may have changed under an open list.
            if (_places.IsOpen) Open(_places);
            if (_units.IsOpen) Open(_units);
        }

        private float Write(float width)
        {
            var (frame, all) = (_fight.Frame, _fight.Detachment);
            bool isPractice = frame?.Detachment != null;
            // Another match or another seat, or a detachment that has begun: what was answered before is not about these.
            if (frame != null && _of != (frame.Match, frame.Callsign, isPractice))
            {
                _answers.Forget();
                _of = (frame.Match, frame.Callsign, isPractice);
            }
            _pen.Begin();
            if (frame == null || frame.IsWreck || !isPractice && frame.Command == null)
            {
                _places.Leave();
                _units.Leave();
                _pen.End();
                return 0f;
            }
            float y = DrawHead(frame, all, isPractice, width) + UnderHead;
            bool orders = _fight.LeadsDetachment || !isPractice || _fight.IsUnreadable;
            y = DrawChips(all, y, width);
            TacSimKitWords.Switch(_tickRow, orders && !_fight.IsUnreadable);
            if (!orders)
            {
                foreach (var button in _buttons.Values) button.Show(null);
                _places.Leave();
                _units.Leave();
                _pen.End();
                return y + Foot - UnderChips;
            }
            if (!_fight.IsUnreadable) y = DrawWhom(frame, all, y, width) + UnderWhom;
            y = DrawButtons(y, width) + OverAnswer;
            y += DrawAnswer(isPractice, y, width - 2f * Side);
            _pen.End();
            return Mathf.Ceil(y + Foot);
        }

        private float DrawHead(TacSimFightFrame frame, ArenaDetachmentState all, bool isPractice, float width)
        {
            string head = isPractice ? TacSimSquadWords.PracticeHead : TacSimSquadWords.Head(frame.Command), aside = !isPractice ? null : all == null ? TacSimSquadWords.Unread : TacSimSquadWords.Leads(all, frame.Callsign);
            _head.text = head.ToUpperInvariant();
            float label = Mathf.Ceil(_head.preferredWidth);
            TacSimKitWords.Stand(_head.rectTransform, Side, 0f, label, Head);
            _pen.Says.Add(aside == null ? head : $"{head} | {aside}");
            if (aside != null)
            {
                float room = width - 2f * Side - label - Gap;
                string shown = TacSimKitWords.Cut(aside, room, words => _pen.WidthOf(words, 12));
                _pen.Text(shown, 0f, (Head - AsideLine) / 2f, 0f, 12, ink: TacSimPalette.TextSecondary, rightEnd: width - Side, says: false);
            }
            _pen.Hairline(1f, Head, width - 2f);

            bool several = !isPractice && frame.Command.Squads.Count > 1;
            TacSimKitWords.Switch(_segments.Root, several);
            if (several)
            {
                var picks = new[] { new TacSimKitChoice(AllPick, AllPick) }.Concat(frame.Command.Squads.Select(one => new TacSimKitChoice(one.Id, one.Id))).ToList();
                string on = frame.Command.Squads.Any(one => one.Id == _fight.SquadPicked) ? _fight.SquadPicked : AllPick;
                _segments.Show(picks, on);
                float wide = Mathf.Min(width - 2f * Side - label - Gap, 62f * picks.Count);
                _segments.LayOut(width - Side - wide, (Head - TacSimKitSegments.Low) / 2f, wide, TacSimKitSegments.Low);
                _pen.Says.Add(string.Join(" ", picks.Select(one => one.Id == on ? $"({one.Words})" : one.Words)));
            }
            return Head;
        }

        private float DrawChips(ArenaDetachmentState all, float y, float width)
        {
            var slots = all?.Slots ?? new List<ArenaDetachmentSlot>();
            bool leads = _fight.LeadsDetachment;
            // One or two would be as wide as a button of the whole card.
            int inRow = Mathf.Clamp(slots.Count, 2, ChipsInRow);
            float wide = Mathf.Floor((width - 2f * Side - (inRow - 1) * ChipGap) / inRow);
            for (int i = 0; i < slots.Count; i++)
            {
                if (i == _chips.Count)
                {
                    int at = i;
                    _chips.Add(new TacSimSquadChip(_root, _font, $"{i + 1}", () => Pick(at)));
                }
                var (slot, chip) = (slots[i], _chips[i]);
                bool isOwn = slot.Callsign == _fight.Frame.Callsign, isLeader = slot.Slot == all.LeaderSlot;
                TacSimKitWords.Switch(chip.Root, true);
                // Nobody orders the own machine: the player drives it.
                foreach (string words in TacSimSquadWords.Slot(slot, isOwn, isLeader, leads ? _answers.OrderedOf(slot.Callsign) : null))
                {
                    chip.Show(slot.Callsign, words, leads && Picked(all) == slot, !leads || isOwn, wide);
                    if (!chip.IsCut) break;
                }
                chip.Root.anchoredPosition = new Vector2(Side + i % inRow * (wide + ChipGap), -y - i / inRow * (TacSimSquadChip.Height + ChipGap));
                _pen.Says.Add(chip.Says);
            }
            for (int i = slots.Count; i < _chips.Count; i++) TacSimKitWords.Switch(_chips[i].Root, false);
            return slots.Count == 0 ? y : y + Mathf.Ceil(slots.Count / (float)inRow) * (TacSimSquadChip.Height + ChipGap) - ChipGap + UnderChips;
        }

        private void Pick(int at)
        {
            if (_fight.Detachment is not { } all || at >= all.Slots.Count) return;
            string number = TacSimSquadWords.Number(all.Slots[at]);
            _fight.SlotPicked = _fight.SlotPicked == number ? null : number;
        }

        /// <summary>Who gets the next order, and the tick that goes with four of them.</summary>
        private float DrawWhom(TacSimFightFrame frame, ArenaDetachmentState all, float y, float width)
        {
            bool mayTick = _fight.WhyNoOrders == null && _fight.Acts.WhyNot == null, counts = mayTick && !(_over is "hold" or "advance" or "release");
            _tickButton.interactable = mayTick;
            _tick.Show(!counts ? TacSimTick.Cannot : _fight.TheyHoldFire ? TacSimTick.On : TacSimTick.Off);
            _tickWords.color = counts ? TacSimPalette.Text : TacSimPalette.TextOff;
            float words = Mathf.Ceil(_tickWords.preferredWidth), tick = TacSimKitTick.Size + TickGap + words;
            TacSimKitWords.Stand(_tickRow, width - Side - tick, y, tick, WhomHigh);
            _tick.Root.anchoredPosition = new Vector2(0f, -(WhomHigh - TacSimKitTick.Size) / 2f);
            TacSimKitWords.Stand(_tickWords.rectTransform, TacSimKitTick.Size + TickGap, 0f, words, WhomHigh);

            string to = all != null ? TacSimSquadWords.To(Picked(all)) : TacSimSquadWords.To(frame.Command, _fight.SquadPicked);
            float room = width - 2f * Side - tick - Gap;
            string shown = TacSimKitWords.Cut(to, room, one => _pen.WidthOf(one));
            _pen.Text(shown, Side, y + (WhomHigh - TacSimPagePen.Body) / 2f, room, ink: TacSimPalette.TextSecondary, says: false);
            _pen.Says.Add(to);
            _pen.Says.Add($"{TacSimKitTick.WordsOf(_fight.TheyHoldFire ? TacSimTick.On : TacSimTick.Off)} {TacSimSquadWords.TheyHoldFire}{(counts ? string.Empty : " (off)")}");
            return y + WhomHigh;
        }

        private float DrawButtons(float y, float width)
        {
            float wide = width - 2f * Side;
            foreach (string[] row in Rows)
            {
                bool isFirst = row == Rows[0];
                float room = wide - Between * (row.Length - 1), x = Side;
                for (int i = 0; i < row.Length; i++)
                {
                    float its = i == row.Length - 1 ? Side + wide - x : Mathf.Round(isFirst ? room / row.Length : room * SecondRow[i] / SecondRow.Sum());
                    DrawButton(row[i], x, y, its);
                    x += its + Between;
                }
                y += TacSimKitButton.Double + ButtonGap;
            }
            return y - ButtonGap;
        }

        private TacSimKitMenu ListOf(string what) => what == "advance" ? _places : what == "support" ? _units : null;

        private void DrawButton(string what, float x, float y, float width)
        {
            if (!_buttons.TryGetValue(what, out var button))
            {
                _buttons[what] = button = new TacSimKitButton(_root, OrderName + what, _font, _fight.Acts, TacSimKitButton.Double, ownLine: false, half: true, listens: false, isDouble: true);
                button.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) =>
                {
                    if (over || _over == what) Point(over ? what : null);
                };
            }
            var act = ActOf(what);
            button.Second = what switch
            {
                "engage" => _fight.Frame.Lock is { IsWreck: false, Side: TacSimFightSide.Hostile } foe ? foe.Name : TacSimSquadWords.WhatTheyFind,
                "advance" => TacSimSquadWords.AdvanceMeans,
                "hold" => TacSimSquadWords.HoldMeans,
                _ => string.Empty,
            };
            button.Trail = ListOf(what) != null ? ChevronRoom : 0f;
            button.Show(act, width);
            button.Root.anchoredPosition = new Vector2(x, -y);
            if (ListOf(what) is { } list)
            {
                if (!_chevrons.TryGetValue(what, out var chevron))
                    _chevrons[what] = chevron = TacSimPanelShapes.Put(button.Button.transform, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.Text);
                chevron.sprite = TacSimPanelShapes.Of(list.IsOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
                chevron.color = button.State == TacSimKitState.Rest ? TacSimPalette.Text : TacSimPalette.TextOff;
                TacSimKitWords.Stand(chevron.rectTransform, width - ChevronSide - Chevron, what == "advance" ? BesideName : (TacSimKitButton.Double - Chevron) / 2f, Chevron, Chevron);
            }
            _pen.Says.Add(string.Join(" | ", new[] { button.Says, button.Second }.Where(words => words.Length > 0)) + (button.State == TacSimKitState.Off ? " (off)" : string.Empty));
        }

        private TacSimAct ActOf(string what)
        {
            var list = ListOf(what);
            if (list == null) return _fight.Order(what);
            string why = _fight.WhyNoOrders ?? _fight.Acts.WhyNot ?? (what == "advance" && _fight.Ground == null ? TacSimFightWords.AskingForMap : null);
            return new TacSimAct { Id = TacSimFight.OrderId + what, Label = what == "advance" ? TacSimSquadWords.DefaultPlace : TacSimSquadWords.DefaultUnit, Reason = why, Local = why != null ? null : () => Toggle(list) };
        }

        private void Toggle(TacSimKitMenu list)
        {
            bool wasOpen = list.IsOpen;
            _places.Leave();
            _units.Leave();
            if (!wasOpen) Open(list);
            _fight.Touch();
        }

        /// <summary>The list stands over its button, since the card is at the foot of the column.</summary>
        private void Open(TacSimKitMenu list)
        {
            string what = list == _places ? "advance" : "support";
            if (ButtonOf(what)?.State != TacSimKitState.Rest)
            {
                list.Leave();
                return;
            }
            var (at, size) = (_buttons[what].Root, _screen());
            float top = TacSimFight.ColumnTop + _atY - ((RectTransform)_root.parent).anchoredPosition.y, left = size.x - TacSimFrameLayout.SideMargin - TacSimFight.ColumnWidth;
            list.Open(new Vector2(at.anchoredPosition.x + at.sizeDelta.x, -at.anchoredPosition.y - ButtonGap), new Rect(-left, -top, size.x, size.y), null, list == _places ? TacSimSquadWords.Places(_fight) : TacSimSquadWords.Support(_fight), null, upward: true);
        }

        private float DrawAnswer(bool isPractice, float y, float wide)
        {
            if (_fight.IsUnreadable) return Mathf.Max(AnswerLine, _pen.Line(TacSimFightWords.NotReadable, TacSimKitLine.Tone.Reason, Side, y, wide));
            string squad = isPractice || _fight.Frame.Command.Squads.Count < 2 || _fight.Frame.Command.Squads.All(one => one.Id != _fight.SquadPicked) ? null : _fight.SquadPicked;
            var (first, second) = TacSimSquadAnswers.Lines(_answers.Of(squad));
            float high = _pen.Text(first ?? TacSimSquadWords.NothingOrdered, Side, y, wide, AnswerSize, ink: first == null ? TacSimPalette.TextMuted : TacSimPalette.Text, line: AnswerLine);
            if (second != null) high += _pen.Text(second, Side, y + high, wide, AnswerSize, ink: TacSimPalette.TextSecondary, line: AnswerLine);
            return Mathf.Max(high, isPractice ? AnswerLine : 2f * AnswerLine);
        }

        public void SetShown(bool on)
        {
            if (!on)
            {
                _places.Leave();
                _units.Leave();
            }
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            _places.Follow();
            _units.Follow();
        }

        public bool Leaves()
        {
            if (!_places.IsOpen && !_units.IsOpen) return false;
            _places.Leave();
            _units.Leave();
            _fight.Touch();
            return true;
        }

        public void Reset()
        {
            _places.Leave();
            _units.Leave();
            _answers.Forget();
            (_of, _over) = (default, null);
        }

        public string Words => string.Join("\n", _pen.Says);
    }
}
