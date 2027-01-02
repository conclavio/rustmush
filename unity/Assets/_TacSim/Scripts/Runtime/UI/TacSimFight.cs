using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Arena;
using TacSim.Core;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The places of the screen of a fight. Each has one part, which draws nothing outside it.</summary>
    internal enum TacSimFightPlace { Header, Unit, Map, Slots, Drive, Alert, Match, Target, Order, Contacts, Squad, Body, Drawer }

    /// <summary>
    /// The screen of a machine in a fight: where its parts stand, what they all ask, and the one desk with the acts. Its parts are as those of a rig
    /// (<see cref="ITacSimGroundPart"/>): each of the right column and the line of alerts is a card, which says how high it is.
    /// </summary>
    internal sealed partial class TacSimFight
    {
        /// <summary>`TacSimWindowRoom` knows them by these names. The first three keep their place beside a window of the right area, the others step back for it.</summary>
        internal const string HeaderBox = "FightHeader", UnitBox = "FightUnitCard", MapBox = "FightMap", ColumnBox = "FightColumn", FootBox = "FightFoot", AlertBox = "FightAlert";
        internal const float ColumnWidth = TacSimGround.ColumnWidth, ColumnTop = TacSimGround.ColumnTop, Between = TacSimGround.Between, MapTop = TacSimGround.MapTop, UnitHeight = TacSimGround.CardHeight;
        /// <summary>The strip of the drive, over the slots, and the line of alerts over that.</summary>
        internal const float DriveHeight = 44f, OverSlots = 8f, OverDrive = 6f;
        private const float Side = TacSimFrameLayout.SideMargin, FootMargin = TacSimFrameLayout.BottomMargin;
        /// <summary>A hand on the quick bar may be on its way when a fight begins.</summary>
        internal const float KeysRest = 1f;
        private const float Tenth = 0.1f;

        private static readonly TacSimFightPlace[] Column = { TacSimFightPlace.Match, TacSimFightPlace.Target, TacSimFightPlace.Order, TacSimFightPlace.Contacts, TacSimFightPlace.Squad, TacSimFightPlace.Body, TacSimFightPlace.Drawer };
        /// <summary>The drawer with the rules stands in the place of these.</summary>
        private static readonly TacSimFightPlace[] UnderDrawer = { TacSimFightPlace.Contacts, TacSimFightPlace.Squad, TacSimFightPlace.Body };
        private static readonly TacSimFightPlace[] GiveWay = { TacSimFightPlace.Contacts, TacSimFightPlace.Drawer, TacSimFightPlace.Body, TacSimFightPlace.Match };

        private readonly TacSimHudController _hud;
        private readonly Dictionary<TacSimFightPlace, ITacSimGroundPart> _parts = new Dictionary<TacSimFightPlace, ITacSimGroundPart>();
        private readonly Dictionary<TacSimFightPlace, bool> _shown = new Dictionary<TacSimFightPlace, bool>();
        private readonly RectTransform _header, _unit, _map, _column, _content, _foot, _alert;
        private readonly ScrollRect _scroll;
        private readonly TacSimGunNow.Memory _guns = new TacSimGunNow.Memory();
        private bool _isStale;
        private (Vector2 Screen, float Log, float Side, bool Panel) _placed;
        private float _drawnAt, _shownAt = float.MinValue;

        internal TacSimFight(TacSimHudController hud, Transform parent)
        {
            _hud = hud;
            RectTransform Box(string name)
            {
                var box = TacSimKitChoices.Root(parent, name);
                TacSimKitWords.Switch(box, false);
                return box;
            }
            (_header, _unit, _map, _column, _foot, _alert) = (Box(HeaderBox), Box(UnitBox), Box(MapBox), Box(ColumnBox), Box(FootBox), Box(AlertBox));
            _column.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _column.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_column, "FightColumnContent");
            _scroll = TacSimKitScroll.Make(_column, _content);
            Acts = new TacSimKitDesk(Send, () => _hud.WhyNothingGoes, () => IsShown) { RowsStand = true };
            // A shot can be pressed again and again, so it is never on its way as another act is. What the server says soon after it is about it.
            Refusals = new TacSimActRefusals(_ => Time.unscaledTime - _went.At <= HearSeconds, Touch);
            Acts.OnChanged += Touch;
        }

        // ---- The parts ---------------------------------------------------------------------------------------

        /// <summary>What a part of this place makes its box in. All of them count from its upper left corner.</summary>
        internal RectTransform Into(TacSimFightPlace where) => where switch
        {
            TacSimFightPlace.Header => _header,
            TacSimFightPlace.Unit => _unit,
            TacSimFightPlace.Map => _map,
            TacSimFightPlace.Slots or TacSimFightPlace.Drive => _foot,
            TacSimFightPlace.Alert => _alert,
            _ => _content,
        };

        internal void Put(TacSimFightPlace where, ITacSimGroundPart part)
        {
            if ((Array.IndexOf(Column, where) >= 0 || where == TacSimFightPlace.Alert) && !(part is ITacSimGroundCard)) throw new ArgumentException($"{where} has to say how high it is.");
            _parts[where] = part;
            part.SetShown(false);
            _shown[where] = false;
            _isStale = true;
        }

        internal ITacSimGroundPart PartOf(TacSimFightPlace where) => _parts.TryGetValue(where, out var part) ? part : null;
        private ITacSimGroundCard CardOf(TacSimFightPlace where) => (ITacSimGroundCard)PartOf(where);

        /// <summary>The player sits in a fight now, and sees it.</summary>
        internal bool IsShown { get; private set; }

        // ---- What they all ask ------------------------------------------------------------------------------

        private OocArenaController Arena => _hud.ArenaStage;
        /// <summary>The newest frame, or null while nobody sits at the controls.</summary>
        internal TacSimFightFrame Frame { get; private set; }
        /// <summary>Worked out anew for each draw.</summary>
        internal TacSimFightState State { get; private set; } = new TacSimFightState();
        /// <summary>The ground of this match as the server told it, or null.</summary>
        internal TacSimFightMapData Ground => Frame != null && Arena?.GroundTold is { } ground && ground.Match == Frame.Match ? ground : null;
        internal TacSimFightClock Clock { get; } = new TacSimFightClock();
        internal static double Now => Time.unscaledTime;
        /// <summary>What the room says of the place of the machine.</summary>
        internal TacSimFightRoom Room { get; set; }
        /// <summary>The gun of a slot, from 1, or null.</summary>
        internal TacSimGunNow Gun(int number) => number >= 1 && number <= State.Guns.Count ? State.Guns[number - 1] : null;
        /// <summary>The rows of the list, in the one order that there is.</summary>
        internal IReadOnlyList<TacSimFightFrame.Contact> Contacts { get; private set; } = Array.Empty<TacSimFightFrame.Contact>();
        /// <summary>The heading as the view draws it, between two frames too.</summary>
        internal float? HeadingDeg => Frame == null ? null : Arena != null && Arena.IsArenaActive ? Arena.PredictedHeadingDeg : Frame.HeadingDeg;
        /// <summary>Where the machine is now, in meters of the arena, counted on between two frames.</summary>
        internal Vector2? At => Frame == null ? null : Arena?.State != null && Arena.IsArenaActive ? new Vector2(Arena.State.Xm, Arena.State.Zm) : Frame.At;
        /// <summary>The last speed that was ordered here, or null: nobody tells an order of before.</summary>
        internal int? SetKph { get; private set; }
        /// <summary>What the server said of the end of the own machine, whole, for as long as this match has it.</summary>
        internal string EndWords { get; private set; }
        /// <summary>How many fly on each side, by what the simulator said while this match runs, or null.</summary>
        internal (int Red, int Blue)? Size { get; private set; }

        /// <summary>The section `simulator` of the port or of the room. Only a running match has a size: what is claimed before can change.</summary>
        internal void HearSimulator(JsonNode simulator)
        {
            if (simulator == null || !simulator.IsObject) return;
            int Claims(string team) => (simulator["slots"].AsArray() ?? new List<JsonNode>()).Count(slot => slot.Str("team") == team);
            var size = (Math.Max(simulator.Int("ai_fill"), Claims("red")), Math.Max(simulator.Int("ai_fill"), Claims("blue")));
            Size = simulator.Str("match_state") == "running" && size != (0, 0) ? size : ((int, int)?)null;
            Touch();
        }

        /// <summary>A gun has fired: its rounds fell between two frames.</summary>
        internal event Action<string> OnFired;
        /// <summary>A line of the server came in, for what answers in the log alone.</summary>
        internal event Action<TacSimLogLine> OnLine;

        /// <summary>The thing under the pointer, in a row or on the map: the id of a contact, or another key of the map.</summary>
        internal string PointedAt { get; private set; }
        internal event Action OnPointed;

        internal void Point(string key)
        {
            if (PointedAt == key) return;
            PointedAt = key;
            OnPointed?.Invoke();
        }

        private Func<string> _hint;
        /// <summary>What the pointer is on, such as why a slot is off: it stands over the line of alerts. Null for nothing.</summary>
        internal Func<string> Hint
        {
            get => _hint;
            set
            {
                if (_hint == null && value == null) return;
                _hint = value;
                Touch();
            }
        }

        private bool _showsFoot, _drawerIsOpen, _bodyIsOpen, _moreIsOpen, _placesAreOpen, _theyHoldFire;
        private string _slotPicked, _squadPicked;
        private int _percent = 60;

        private void Set<T>(ref T field, T to)
        {
            if (EqualityComparer<T>.Default.Equals(field, to)) return;
            field = to;
            Touch();
        }

        /// <summary>The drawer with the rules and the mind.</summary>
        internal bool DrawerIsOpen { get => _drawerIsOpen; set => Set(ref _drawerIsOpen, value); }
        internal bool BodyIsOpen
        {
            get => _bodyIsOpen;
            set
            {
                _showsFoot = value && !_bodyIsOpen;
                Set(ref _bodyIsOpen, value);
            }
        }

        /// <summary>The list of more acts over the strip of the drive.</summary>
        internal bool MoreIsOpen
        {
            get => _moreIsOpen;
            set
            {
                if (value) PlacesAreOpen = false;
                Set(ref _moreIsOpen, value);
            }
        }

        /// <summary>The list of places in the same place, for a ground that has more than the strip has room for.</summary>
        internal bool PlacesAreOpen
        {
            get => _placesAreOpen;
            set
            {
                if (value) MoreIsOpen = false;
                Set(ref _placesAreOpen, value);
            }
        }

        /// <summary>Who of a detachment is ordered, by the number of the slot, or null for all.</summary>
        internal string SlotPicked { get => _slotPicked; set => Set(ref _slotPicked, value); }
        /// <summary>Which squad is ordered, as `red-2`, or null for all.</summary>
        internal string SquadPicked { get => _squadPicked; set => Set(ref _squadPicked, value); }
        internal bool TheyHoldFire { get => _theyHoldFire; set => Set(ref _theyHoldFire, value); }

        /// <summary>The chances that a rule may ask for, in percent. The server takes none under its floor.</summary>
        internal IReadOnlyList<int> Percents => Enumerable.Range(1, 9).Select(n => 10 * n).Where(one => one >= (Frame?.FloorPercent ?? 0)).ToList();
        /// <summary>The player's own figure for a fire rule. It stays for the session.</summary>
        internal int Percent
        {
            get => Percents is { Count: > 0 } all ? all.Contains(_percent) ? _percent : all.Where(one => one >= _percent).DefaultIfEmpty(all[all.Count - 1]).First() : _percent;
            set => Set(ref _percent, value);
        }

        // ---- What comes in ----------------------------------------------------------------------------------

        /// <summary>A frame of the cockpit, whole.</summary>
        internal void Hear(JsonNode json)
        {
            var frame = TacSimFightFrame.Read(json)?.After(Frame);
            if (frame == null)
            {
                LeaveSeat();
                return;
            }
            if (Frame == null || Frame.Match != frame.Match || Frame.Callsign != frame.Callsign)
                LeaveSeat();
            else
                foreach (var gun in frame.Guns.Where(gun => Frame.Guns.FirstOrDefault(one => one.Id == gun.Id) is { } was && gun.Rounds < was.Rounds)) OnFired?.Invoke(gun.Id);
            Frame = frame;
            Clock.Hear(frame, Now);
            _guns.Hear(frame);
            foreach (var notice in frame.Notices)
                if (notice.Kind is "destroyed" or "disabled") EndWords = notice.Text;
                // An order that the arena turned down a moment later. It came in this frame alone.
                else if (notice.Kind == "refused") _refusedLater = (notice.Text, TacSimKitDesk.Presses);
            if (_askedBy != null && Arena?.NeutralAskLeft == null) _askedBy = null;
            Touch();
        }

        /// <summary>A line of the server that nobody else wrote.</summary>
        internal void HearLine(TacSimLogLine line)
        {
            Refusals.Hear(line);
            OnLine?.Invoke(line);
        }

        private const string Quietly = " QUIET";

        /// <summary>A line went out, from wherever. A held key steers with one line after another, and none of them is an order that could be refused.</summary>
        internal void HearSent(string line)
        {
            line = line?.Trim() ?? string.Empty;
            var words = line.Split(' ');
            if (Frame != null && words.Length >= 2 && words[0].Equals("speed", StringComparison.OrdinalIgnoreCase) && int.TryParse(words[1], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int kph)) SetKph = kph;
            // The machine picks its own speed on the way, and stands when it is there.
            if (words[0].Equals("drive", StringComparison.OrdinalIgnoreCase)) SetKph = null;
            if (!line.EndsWith(Quietly, StringComparison.Ordinal)) Refusals.Sent(line);
            Touch();
        }

        private void LeaveSeat()
        {
            (Frame, SetKph, EndWords, _refusedLater, _off, _askedBy, _slotPicked, _squadPicked) = (null, null, null, default, null, null, null, null);
            // A first press was for this match and this machine. The sentence of `Abort` names neither, so it would be the same act in the next one.
            Acts.Disarm();
            Clock.Forget();
            _guns.Forget();
        }

        // ---- The screen --------------------------------------------------------------------------------------

        /// <summary>Something that a part shows has changed. All of them are drawn once, in this frame.</summary>
        internal void Touch() => _isStale = true;

        /// <summary>In each frame.</summary>
        internal void Follow()
        {
            if (Frame != null && Arena?.IsArenaActive != true) LeaveSeat();
            bool shows = Frame != null && Arena.IsArenaActive && !_hud.IsCinematicHudActive;
            if (shows != IsShown) Turn(shows);
            if (!shows) return;
            Acts.TickInFrame();
            // Its moment is over, or it is on again.
            if (_off != null && WhyOff == null)
            {
                _off = null;
                Touch();
            }
            if (_keysWereTaken != KeysAreTaken) Touch();
            // The panel lies over the strip with their buttons.
            if (IsBesidePanel) (MoreIsOpen, PlacesAreOpen) = (false, false);
            if (Acts.WhyNot != null) Clock.Stand(Now);
            else if (Clock.IsStill) Clock.Run();
            float since = Time.unscaledTime - _drawnAt;
            // A gun that loads counts in tenths, and a question runs out. Ages and clocks go by the second.
            bool counts = State.Guns.Any(gun => gun.Word == TacSimGunWord.Loads) || _askedBy != null;
            if (_isStale || !Clock.IsStill && since >= (counts ? Tenth : 1f) || !SizeNow().Equals(_placed)) Draw();
            foreach (var part in _parts.Where(one => _shown[one.Key]).ToList()) part.Value.Follow();
        }

        private void Turn(bool on)
        {
            IsShown = on;
            foreach (var box in new[] { _header, _unit, _map, _column, _foot, _alert }) TacSimKitWords.Switch(box, on);
            if (on) _shownAt = Time.unscaledTime;
            else
            {
                Acts.Disarm();
                (_moreIsOpen, _placesAreOpen, _drawerIsOpen) = (false, false, false);
                foreach (var where in _parts.Keys) Switch(where, false);
            }
            _hud.ShowFight();
            _isStale = on;
        }

        private void Switch(TacSimFightPlace where, bool on)
        {
            if (_shown[where] == on) return;
            _shown[where] = on;
            _parts[where].SetShown(on);
        }

        /// <summary>A window or a field for words has the keys, so none of the fight does anything. Its buttons still do.</summary>
        internal bool KeysAreTaken => Arena?.KeyboardSuspended == true;
        private bool _keysWereTaken;

        /// <summary>A side panel stands over the right column and the foot, and has the keys. The fight goes on under it.</summary>
        internal bool IsBesidePanel => _hud.Panels?.Shown != null;
        private (Vector2 Screen, float Log, float Side, bool Panel) SizeNow() => (_hud.HudSize, _hud.LogTop, _hud.SideWidth, IsBesidePanel);

        /// <summary>What the line of alerts has now, the worst first. Beside a panel only what cannot wait: power, heat and an own loss.</summary>
        internal IReadOnlyList<TacSimFightAlert> Alerts => !IsBesidePanel ? State.Alerts : State.Alerts.Where(one => one.Kind is TacSimFightAlertKind.Power or TacSimFightAlertKind.Heat or TacSimFightAlertKind.Armor).ToList();

        /// <summary>Draws all of it now.</summary>
        internal void Draw()
        {
            _isStale = false;
            if (!IsShown) return;
            (_placed, _drawnAt, _keysWereTaken) = (SizeNow(), Time.unscaledTime, KeysAreTaken);
            State = TacSimFightState.Of(new TacSimFightState.Input { Frame = Frame, Ground = Ground, Room = Room, Clock = Clock, Guns = _guns, Now = Now, Refused = Notice });
            State.Say(WhyOff);
            Contacts = TacSimContacts.Ordered(Frame);
            DrawLeft();
            DrawColumn();
            DrawFoot();
        }

        private void PutIn(TacSimFightPlace where, Rect at)
        {
            Switch(where, true);
            _parts[where].Draw(at);
        }

        private void DrawLeft()
        {
            const float width = TacSimFrameLayout.ColumnWidth, header = TacSimFrameLayout.MapTop - TacSimFrameLayout.TopMargin;
            TacSimKitWords.Stand(_header, Side, TacSimFrameLayout.TopMargin, width, header);
            PutIn(TacSimFightPlace.Header, new Rect(0f, 0f, width, header));
            TacSimKitWords.Stand(_unit, Side, TacSimFrameLayout.MapTop, width, UnitHeight);
            PutIn(TacSimFightPlace.Unit, new Rect(0f, 0f, width, UnitHeight));
            float high = Mathf.Max(0f, _placed.Screen.y - _placed.Log - TacSimGround.OverLog - MapTop);
            TacSimKitWords.Stand(_map, Side, MapTop, width, high);
            PutIn(TacSimFightPlace.Map, new Rect(0f, 0f, width, high));
        }

        private void DrawColumn()
        {
            float room = _placed.Screen.y - ColumnTop - FootMargin;
            TacSimKitWords.Stand(_column, _placed.Screen.x - Side - ColumnWidth, ColumnTop, ColumnWidth, room);
            var cards = new List<(TacSimFightPlace, float)>();
            foreach (var where in Column)
            {
                bool isHere = where == TacSimFightPlace.Drawer ? DrawerIsOpen : !DrawerIsOpen || Array.IndexOf(UnderDrawer, where) < 0;
                float high = isHere ? CardOf(where).High(ColumnWidth) : 0f;
                cards.Add((where, high));
                if (high <= 0f) Switch(where, false);
            }
            var placed = TacSimSideColumn.Share(cards, GiveWay, where => CardOf(where).Least(ColumnWidth), where => CardOf(where).Grows, room, Between, isWholeOrFolded: where => where == TacSimFightPlace.Body);
            foreach (var (where, top, high) in placed) PutIn(where, new Rect(0f, top, ColumnWidth, high));
            float foot = placed.Count == 0 ? 0f : placed[placed.Count - 1].Top + placed[placed.Count - 1].High;
            TacSimKitScroll.Fit(_scroll, ColumnWidth, foot, room);
            // The last card was opened by a press: where the column has no room for it, it comes into sight and does not open below the edge.
            if (_showsFoot) TacSimKitScroll.ScrollTo(_scroll, foot, foot, room);
            _showsFoot = false;
        }

        /// <summary>The slots, over them the strip of the drive, and over that the line of alerts, which grows upward.</summary>
        private void DrawFoot()
        {
            const float high = TacSimSlotBar.Height + OverSlots + DriveHeight, width = TacSimSlotBar.Width;
            float left = TacSimSlotBar.LeftOn(_placed.Screen.x), top = _placed.Screen.y - FootMargin - high;
            TacSimKitWords.Stand(_foot, left, top, width, high);
            PutIn(TacSimFightPlace.Drive, new Rect(0f, 0f, width, DriveHeight));
            PutIn(TacSimFightPlace.Slots, new Rect(0f, DriveHeight + OverSlots, width, TacSimSlotBar.Height));

            float room = width;
            if (_placed.Panel)
            {
                // It stays at the panel's left edge, in the room that is left beside the left column.
                float from = Side + TacSimFrameLayout.ColumnWidth + Between, to = _placed.Screen.x - Side - _placed.Side - Between;
                room = Mathf.Min(width, to - from);
                left = Mathf.Clamp(left, from, to - room);
            }
            // An open list stands at the right end, and the line beside it: so neither lies on the other, and a first press moves no row.
            else if (MoreIsOpen || PlacesAreOpen) room = width - TacSimFightMenu.Width - Between;
            float line = Mathf.Ceil(CardOf(TacSimFightPlace.Alert).High(room));
            TacSimKitWords.Stand(_alert, left, top - OverDrive - line, room, line);
            if (line > 0f) PutIn(TacSimFightPlace.Alert, new Rect(0f, 0f, room, line));
            else Switch(TacSimFightPlace.Alert, false);
        }

        /// <summary>Where a box of the screen stands, from its upper left corner, for the tests.</summary>
        internal Rect PlaceOf(string box)
        {
            var one = new[] { _header, _unit, _map, _column, _foot, _alert }.First(it => it.name == box);
            return new Rect(one.offsetMin.x, -one.offsetMax.y, one.sizeDelta.x, one.sizeDelta.y);
        }

        /// <summary>Esc: a list that is open, then the drawer. It never leaves a fight.</summary>
        internal bool Leaves()
        {
            // A window lies over it and has the keys.
            if (!IsShown || _hud.HoldsControls) return false;
            if (MoreIsOpen || PlacesAreOpen)
            {
                (MoreIsOpen, PlacesAreOpen) = (false, false);
                return true;
            }
            foreach (var part in _parts.Where(one => _shown[one.Key]).Select(one => one.Value))
                if (part.Leaves()) return true;
            if (!DrawerIsOpen) return false;
            DrawerIsOpen = false;
            return true;
        }

        /// <summary>Another character plays, or nobody.</summary>
        internal void Reset()
        {
            if (IsShown) Turn(false);
            foreach (var part in _parts.Values) part.Reset();
            LeaveSeat();
            (_drawerIsOpen, _bodyIsOpen, _moreIsOpen, _placesAreOpen, _theyHoldFire, _percent, PointedAt, Size, _went, Room, _hint) = (false, false, false, false, false, 60, null, null, default, TacSimFightRoom.Unknown, null);
            Acts.Forget();
            Refusals.Forget();
            (State, Contacts) = (new TacSimFightState(), Array.Empty<TacSimFightFrame.Contact>());
        }

        internal string Words => !IsShown ? string.Empty : string.Join("\n", ((TacSimFightPlace[])Enum.GetValues(typeof(TacSimFightPlace))).Where(where => _shown[where]).Select(where => _parts[where].Words).Where(words => !string.IsNullOrEmpty(words)));
    }
}
