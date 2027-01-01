using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The list behind `Ops`, the last entry of the bar at the quiet helm: what the ship gives away of itself, the seats, the view and the course. It
    /// opens upward from its button and stands on the bar, so its foot with `Decouple` keeps its place while a sentence comes over it. A group is there
    /// only when the server has its order, and one that cannot be given has the server's reason once.
    /// </summary>
    internal sealed class TacSimOpsMenu
    {
        internal const string Name = "Ops";
        internal const float Width = 380f, OverBar = 8f;
        /// <summary>So long after the order a line that offers another way to give it belongs to it.</summary>
        internal const float AnswerSeconds = 10f;
        internal const string LeaveId = "ops:seat-off", ResetId = "ops:view-reset", DecoupleId = "ops:decouple", DriftId = "ops:drift";
        private const string Emissions = "+helm/emcon", Seat = "+helm/station", LeaveSeat = "+helm/station off", Course = "+helm/decouple";
        private const float Pad = 14f, Head = 26f, Air = 8f, Row = 30f, Between = 6f;

        private static readonly TacSimKitChoice[] Postures = new[] { "ghost", "passive", "standard", "combat" }.Select(slug => new TacSimKitChoice(slug, TacSimHelmWords.Emissions(slug))).ToArray();
        private static readonly TacSimKitChoice[][] Seats = new[] { new[] { "command", "helm", "tactical" }, new[] { "ew", "engineering", "flight_ops" } }
            .Select(row => row.Select(slug => new TacSimKitChoice(slug, TacSimHelmWords.SeatName(slug))).ToArray()).ToArray();
        private static readonly TacSimKitChoice[] Tanks = { new TacSimKitChoice("ui:holo_auto", "Auto"), new TacSimKitChoice("ui:holo_solar", "Solar system"), new TacSimKitChoice("ui:holo_local", "Around the ship") };

        /// <summary>The band at the head of a group.</summary>
        private sealed class Band
        {
            public Image Fill;
            public Text Words;
            public TacSimKitCap Cap;
        }

        private readonly TacSimHudController _hud;
        private readonly TacSimQuickBar _bar;
        private readonly TacSimKitSheet _sheet;
        private readonly TacSimKitDesk _desk;
        private readonly Band _emissionsHead, _seatsHead, _viewHead, _courseHead;
        private readonly TacSimKitSegments _emissions, _tank;
        private readonly TacSimKitSegments[] _seats;
        private readonly TacSimKitButton _leave, _reset, _decouple;
        private readonly TacSimKitLine _why, _whyEmissions, _whySeats, _whyCourse, _deed;
        private readonly Text _tankWord;
        private readonly List<string> _says = new List<string>();
        private bool _isStale;
        private (string, BridgeHoloMode, bool, bool) _drawn;
        private float _high;
        /// <summary>Until when an answer to `Decouple` is waited for.</summary>
        private float _answersUntil = float.MinValue;
        /// <summary>The order that the server has offered, and its whole line. One more press sends that.</summary>
        private (string Command, string Line)? _offer;

        internal TacSimOpsMenu(TacSimHudController hud, TacSimQuickBar bar, Font font)
        {
            (_hud, _bar) = (hud, bar);
            _sheet = new TacSimKitSheet(bar.Root, Name, 6f);
            _sheet.OnLeft += Left;
            _desk = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => IsOpen);
            _desk.OnChanged += Touch;
            var into = _sheet.Panel;

            Band HeadOf(string words, string key = null)
            {
                var fill = TacSimBarParts.Box(into, $"Ops_Head_{words}").gameObject.AddComponent<Image>();
                fill.color = TacSimPalette.Raised(0.07f);
                fill.raycastTarget = false;
                var text = TacSimBarParts.Word(fill.transform, font, words.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
                TacSimFonts.Wear(text, TacSimFace.Label);
                return new Band { Fill = fill, Words = text, Cap = key == null ? null : new TacSimKitCap(fill.transform, font, key) };
            }
            TacSimKitSegments Choices(string name, Action<string> pick) => new TacSimKitSegments(into, name, font, pick, shares: true);
            TacSimKitButton Button(string name, float height) => new TacSimKitButton(into, name, font, _desk, height, ownLine: false, listens: false);

            _emissionsHead = HeadOf("Emissions", "K");
            _emissions = Choices("Ops_Emissions", slug =>
            {
                if (!Space.HasEmcon || slug != Posture) Order($"{Emissions} {slug}");
            });
            _seatsHead = HeadOf("Seats");
            _seats = Seats.Select((_, at) => Choices($"Ops_Seats{at + 1}", slug =>
            {
                if (slug != Space.ActiveBridgeSeat || !Space.BridgeSeatAssigned) Order($"{Seat} {slug}");
            })).ToArray();
            _leave = Button("Ops_LeaveSeat", TacSimKitButton.InRow);
            _viewHead = HeadOf("View");
            _tankWord = TacSimBarParts.Word(into, font, "Holotank:", 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
            _tank = Choices("Ops_Holotank", hud.SendCommand);
            _reset = Button("Ops_ResetView", TacSimKitButton.InRow);
            _courseHead = HeadOf("Course");
            _decouple = Button("Ops_Decouple", TacSimKitButton.Normal);
            _decouple.Fills = true;
            (_why, _whyEmissions, _whySeats, _whyCourse, _deed) = (new TacSimKitLine(into, font), new TacSimKitLine(into, font), new TacSimKitLine(into, font), new TacSimKitLine(into, font), new TacSimKitLine(into, font));
        }

        private SpaceFlightController Space => _hud.SpaceStage;
        private string Posture => Space.EmconPosture == "std" ? "standard" : Space.EmconPosture;
        internal bool IsOpen => _sheet.IsOpen;
        internal RectTransform Panel => _sheet.Panel;
        internal TacSimKitDesk Desk => _desk;
        internal TacSimKitButton Decouple => _decouple;
        /// <summary>All that it says, a line each. Empty while it is closed.</summary>
        internal string Words => IsOpen ? string.Join("\n", _says) : string.Empty;

        /// <summary>The row of an order, or null when there is none: no frame has come, or this ship cannot do it now.</summary>
        private PortGateButton? RowOf(string order) => Space != null && Space.HasOrderFrame && Space.OrderGate(order) is { Offered: true } gate ? gate : (PortGateButton?)null;
        /// <summary>At the end of a flight the last rows of the passage stay until the next frame, so the board counts as well.</summary>
        private PortGateButton? CourseRow => _hud.HelmState.Board == TacSimHelmBoard.Voyage ? RowOf(Course) : null;

        // ---- Open and closed -------------------------------------------------------------------------------------------

        internal void Toggle()
        {
            if (!Leave()) Open();
        }

        internal void Open()
        {
            if (IsOpen) return;
            _offer = null;
            Draw();
            _sheet.Open();
            _bar.ShowLastOpen(IsOpen);
        }

        /// <summary>Closes it, for Esc too. A press that waits waits no longer, and an offer of the server is dropped.</summary>
        /// <returns>False when it was not open.</returns>
        internal bool Leave()
        {
            if (!IsOpen) return false;
            return _sheet.Leave();
        }

        private void Left()
        {
            _bar.ShowLastOpen(false);
            _offer = null;
            _desk.Disarm();
        }

        /// <summary>Another character plays, or nobody.</summary>
        internal void Reset()
        {
            Leave();
            _answersUntil = float.MinValue;
            _desk.Forget();
        }

        // ---- The orders ------------------------------------------------------------------------------------------------

        /// <summary>An order of one press from a choice. Those that are off take no press.</summary>
        private void Order(string line)
        {
            if (_hud.WhyNothingGoes == null) _hud.SendCommand(line);
        }

        private void Send(string line)
        {
            // The player has read the warning of the server and pressed once more, so nobody asks again.
            if (_offer is { } offer && offer.Command == line) TacSimSecondPress.LetGo(line);
            _answersUntil = line == Course ? Time.unscaledTime + AnswerSeconds : float.MinValue;
            _hud.SendCommand(line);
        }

        /// <summary>The server has answered with a line that offers an order. Only one that answers `Decouple` from this list takes its place here; the log has every line.</summary>
        internal void Hear(string line, IReadOnlyList<string> offered)
        {
            if (!IsOpen || Time.unscaledTime > _answersUntil) return;
            string command = offered.FirstOrDefault(one => TacSimServerAct.Of(one)?.Command == Course);
            if (command == null) return;
            _answersUntil = float.MinValue;
            _offer = (command, TacSimOwnTime.Said(line, TacSimOwnTime.Now));
            // What lies under the mouse means another thing now.
            _desk.RowsMoved();
            Draw();
        }

        private TacSimAct CourseAct(PortGateButton gate)
        {
            bool isKeyOff = _hud.HoldsControls;
            if (_offer is { } offer)
                return new TacSimAct { Id = DriftId, Label = "Decouple", Kind = TacSimKitKind.Destructive, Cap = "U", IsKeyOff = isKeyOff, Command = gate.Interactable ? offer.Command : null, Reason = gate.Reason, GoesOnce = true, IsUnknown = gate.IsUnknown };
            var act = TacSimAct.From("Decouple", gate, Course, TacSimServerAct.Of(Course)?.Says);
            (act.Id, act.Kind, act.Cap, act.IsKeyOff) = (DecoupleId, TacSimKitKind.Destructive, "U", isKeyOff);
            return act;
        }

        /// <summary>
        /// The key U. On a voyage the first one opens the list with `Decouple` waiting, and the next one sends it. Elsewhere there is nothing to leave.
        /// In the clean view there is no list to read the question in, so the order goes the way of the older helm, which asks over the scene.
        /// </summary>
        internal bool PressDecouple()
        {
            if (!(CourseRow is { } gate)) return false;
            if (!_bar.Root.gameObject.activeInHierarchy) return _hud.Overlays.ClickSpaceDecoupleForTests();
            Open();
            _desk.Press(CourseAct(gate));
            Draw();
            return true;
        }

        // ---- The looks -------------------------------------------------------------------------------------------------

        /// <summary>Something that it shows has changed. It is drawn once, in this frame.</summary>
        internal void Touch() => _isStale = true;

        private (string, BridgeHoloMode, bool, bool) Now => (_hud.WhyNothingGoes, _hud.HoloTable, _hud.IsBridgeViewed, _hud.HoldsControls);

        /// <summary>In each frame.</summary>
        internal void Follow()
        {
            _bar.ShowLastOpen(IsOpen);
            if (!IsOpen) return;
            // A window came over the helm. One that stood there before, such as a side panel, is no reason.
            if (_hud.HoldsControls && !_drawn.Item4)
            {
                Leave();
                return;
            }
            _desk.TickInFrame();
            if (_isStale || !Now.Equals(_drawn)) Draw();
            else Stand();
        }

        private void Draw()
        {
            (_isStale, _drawn) = (false, Now);
            _says.Clear();
            string nothing = _hud.WhyNothingGoes;
            bool isKeyOff = _hud.HoldsControls;
            float y = 1f, room = Width - 2f * Pad;

            void Say(TacSimKitLine line, string words, TacSimKitLine.Tone tone)
            {
                float high = line.Show(words, tone, room);
                if (high <= 0f) return;
                line.Root.anchoredPosition = new Vector2(Pad, -y);
                y += high + Air;
                _says.Add(words);
            }
            void Begin(Band head, bool isThere, bool isOff = false)
            {
                TacSimKitWords.Switch(head.Fill, isThere);
                if (!isThere) return;
                TacSimKitWords.Stand(head.Fill.rectTransform, 1f, y, Width - 2f, Head);
                TacSimKitWords.Stand(head.Words.rectTransform, Pad - 1f, 0f, room, Head);
                if (head.Cap != null)
                {
                    TacSimKitWords.Stand(head.Cap.Root, Width - 2f - head.Cap.Width - 4f, 2f, head.Cap.Width, TacSimKitCap.Size);
                    head.Cap.Dim(isOff || isKeyOff);
                }
                _says.Add(head.Words.text);
                y += Head + Air;
            }
            void Choose(TacSimKitSegments segments, IReadOnlyList<TacSimKitChoice> choices, string on, string why)
            {
                // The words are said alone, so the reason stands under the group and not in every part of it.
                segments.Show(why == null ? choices : choices.Select(one => new TacSimKitChoice(one.Id, one.Words, whyOff: why)).ToArray(), on);
                segments.LayOut(Pad, y, room, Row);
                _says.Add(string.Join(" / ", choices.Select(one => one.Id == on ? $"[{one.Words}]" : one.Words)));
                y += Row;
            }

            // That nothing can be sent goes before all reasons of the server, and is said once.
            if (nothing != null) y += Air;
            Say(_why, nothing, TacSimKitLine.Tone.Reason);

            var emissions = RowOf(Emissions);
            TacSimKitWords.Switch(_emissions.Root, emissions != null);
            string why = emissions is { Interactable: false } no ? no.Reason ?? PortGateButton.NotSaid : null;
            Begin(_emissionsHead, emissions != null, why != null || nothing != null);
            if (emissions != null)
            {
                Choose(_emissions, Postures, Space.HasEmcon ? Posture : null, nothing ?? why);
                y += Air;
            }
            Say(_whyEmissions, emissions != null ? why : null, TacSimKitLine.Tone.Reason);

            var seats = RowOf(Seat);
            foreach (var row in _seats) TacSimKitWords.Switch(row.Root, seats != null);
            why = seats is { Interactable: false } none ? none.Reason ?? PortGateButton.NotSaid : null;
            // `none` stands for no station, and no choice has it.
            string seat = seats != null ? Space.ActiveBridgeSeat : string.Empty;
            Begin(_seatsHead, seats != null);
            if (seats != null)
            {
                Choose(_seats[0], Seats[0], seat, nothing ?? why);
                y += Between;
                Choose(_seats[1], Seats[1], seat, nothing ?? why);
                y += Air;
            }
            Say(_whySeats, seats != null ? why : null, TacSimKitLine.Tone.Reason);
            _leave.Show(seats != null && RowOf(LeaveSeat) is { } may ? LeaveAct(may) : null);
            if (_leave.Says.Length > 0)
            {
                _leave.LayOut(_leave.PreferredWidth);
                _leave.Root.anchoredPosition = new Vector2(Pad, -y);
                _says.Add(_leave.Says);
                y += _leave.Height + Air;
            }

            Begin(_viewHead, true);
            TacSimKitWords.Stand(_tankWord.rectTransform, Pad, y, 120f, Row);
            _says.Add(_tankWord.text);
            _reset.Show(_hud.IsBridgeViewed ? new TacSimAct { Id = ResetId, Label = "Reset the view", Local = () => _hud.SendCommand("ui:holo_reset") } : null);
            if (_reset.Says.Length > 0)
            {
                _reset.LayOut(_reset.PreferredWidth);
                _reset.Root.anchoredPosition = new Vector2(Width - Pad - _reset.PreferredWidth, -y);
                _says.Add(_reset.Says);
            }
            y += Row + Between;
            Choose(_tank, Tanks, _hud.HoloTable == BridgeHoloMode.SolarSystem ? "ui:holo_solar" : _hud.HoloTable == BridgeHoloMode.LocalBubble ? "ui:holo_local" : "ui:holo_auto", null);
            y += Air;

            var course = CourseRow;
            Begin(_courseHead, course != null);
            _decouple.Show(course is { } gate ? CourseAct(gate) : null, room);
            bool waits = course != null && _decouple.State == TacSimKitState.Armed, isOffered = course != null && _offer != null;
            Say(_deed, isOffered ? _offer.Value.Line : waits ? _decouple.Line : null, isOffered ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Deed);
            if (course != null)
            {
                _decouple.Root.anchoredPosition = new Vector2(Pad, -y);
                _says.Add(_decouple.Says);
                y += _decouple.Height + Air;
            }
            Say(_whyCourse, course != null && !waits && nothing == null ? _decouple.Line : null, TacSimKitLine.Tone.Reason);

            _high = y + 4f;
            TacSimPanelColumn.Stand(_sheet.Panel, 0f, 0f, Width, _high);
            Stand();
        }

        private static TacSimAct LeaveAct(PortGateButton gate)
        {
            var act = TacSimAct.From("Leave the seat", gate, LeaveSeat);
            act.Id = LeaveId;
            return act;
        }

        /// <summary>Its lower right corner is over the right end of its button, and it is never left of the bar.</summary>
        private void Stand() => TacSimKitChoices.Place(_sheet.Root, Mathf.Max(0f, _bar.LastEnd - Width), -OverBar - _high, Width, _high);
    }
}
