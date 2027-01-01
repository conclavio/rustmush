using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Surface;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The places of the screen of a rig. Each has one part, which draws nothing outside it.</summary>
    internal enum TacSimGroundPlace { Header, RigCard, Map, Slots, GoesOn, Drill, QuestLine, Chips, Card, Plan, Readings, Hopper }

    /// <summary>One part of the screen of a rig. It makes its box once, in <see cref="TacSimGround.Into"/> for its place, and draws its whole state in one call.</summary>
    internal interface ITacSimGroundPart
    {
        /// <param name="at">Its place in <see cref="TacSimGround.Into"/>: from the upper left corner to the right and down, and how large it is.</param>
        void Draw(Rect at);
        void SetShown(bool on);
        /// <summary>In each frame while it is shown, for what moves between two draws.</summary>
        void Follow();
        /// <summary>Esc: closes what is open on it, and says whether there was anything.</summary>
        bool Leaves();
        /// <summary>Another character plays, or nobody.</summary>
        void Reset();
        /// <summary>All that it says, for the tests and for the state of the screen.</summary>
        string Words { get; }
    }

    /// <summary>A part that says how high it is: each of the right column, and in the foot the line of what goes on and the card of the drill.</summary>
    internal interface ITacSimGroundCard : ITacSimGroundPart
    {
        /// <summary>How high it is with all that it has to say, and 0 when it has nothing: then it is not there. It is asked before <see cref="ITacSimGroundPart.Draw"/>.</summary>
        float High(float width);
        /// <summary>How low it can be made when the column has no room. What it has then is for it to scroll.</summary>
        float Least(float width);
        /// <summary>It takes the room that is left.</summary>
        bool Grows { get; }
    }

    /// <summary>What the part of the slots is too: the keys from 1 go to it.</summary>
    internal interface ITacSimGroundKeys
    {
        /// <returns>False when this key does nothing now.</returns>
        bool Press(int number);
    }

    /// <summary>
    /// The screen of a rig on the ground: where its parts stand, what they all ask, and the one desk with the acts. While one of the parts is missing the
    /// older screen stands, whole, and this one is not there at all (<see cref="Stands"/>).
    /// </summary>
    internal sealed partial class TacSimGround
    {
        /// <summary>`TacSimWindowRoom` knows the four by these names: the first two keep their place beside a window of the right area, the others step back for it.</summary>
        internal const string CardBox = "RigCard", MapBox = "GroundMap", ColumnBox = "GroundColumn", FootBox = "GroundFoot", HeaderBox = "GroundHeader";
        internal const float ColumnWidth = 380f, ColumnTop = 124f, CardHeight = 110f, Between = 8f, UnderCard = 8f, OverLog = 6f;
        internal const float MapTop = TacSimFrameLayout.MapTop + CardHeight + UnderCard;
        private const float Side = TacSimFrameLayout.SideMargin, FootMargin = TacSimFrameLayout.BottomMargin;

        private static readonly TacSimGroundPlace[] Column = { TacSimGroundPlace.QuestLine, TacSimGroundPlace.Chips, TacSimGroundPlace.Card, TacSimGroundPlace.Plan, TacSimGroundPlace.Readings, TacSimGroundPlace.Hopper };
        private static readonly TacSimGroundPlace[] OfFoot = { TacSimGroundPlace.Slots, TacSimGroundPlace.Drill, TacSimGroundPlace.GoesOn };

        private readonly TacSimHudController _hud;
        private readonly Dictionary<TacSimGroundPlace, ITacSimGroundPart> _parts = new Dictionary<TacSimGroundPlace, ITacSimGroundPart>();
        private readonly Dictionary<TacSimGroundPlace, bool> _shown = new Dictionary<TacSimGroundPlace, bool>();
        private readonly RectTransform _header, _card, _map, _column, _content, _foot;
        private readonly ScrollRect _scroll;
        private bool _isStale;
        private (int, int, int, string) _drawnFrom;
        /// <summary>The act whose refusal the last draw had: it goes with the next press, of whatever it is.</summary>
        private string _refusedDrawn;
        /// <summary>The rows of `port.operations` that the last draw had. Posture and place come from them.</summary>
        private JsonNode _rigsDrawn;
        private (Vector2 Screen, float Log, float Side) _placed;
        private float _drawnAt;
        private long _minute;

        internal TacSimGround(TacSimHudController hud, Transform parent)
        {
            _hud = hud;
            RectTransform Box(string name)
            {
                var box = TacSimKitChoices.Root(parent, name);
                TacSimKitWords.Switch(box, false);
                return box;
            }
            (_header, _card, _map, _column, _foot) = (Box(HeaderBox), Box(CardBox), Box(MapBox), Box(ColumnBox), Box(FootBox));
            _column.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _column.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_column, "GroundColumnContent");
            _scroll = TacSimKitScroll.Make(_column, _content);
            Acts = new TacSimKitDesk(Send, () => _hud.WhyNothingGoes, () => IsShown);
            Refusals = new TacSimActRefusals(Acts.IsOut, () =>
            {
                // The answer is here, so the act is not on its way any more.
                Acts.WasRead(_went.Id);
                Touch();
            });
            Acts.OnChanged += Touch;
        }

        // ---- The parts ---------------------------------------------------------------------------------------

        /// <summary>What a part of this place makes its box in. All of them count from its upper left corner.</summary>
        internal RectTransform Into(TacSimGroundPlace where) => where switch
        {
            TacSimGroundPlace.Header => _header,
            TacSimGroundPlace.RigCard => _card,
            TacSimGroundPlace.Map => _map,
            TacSimGroundPlace.Slots or TacSimGroundPlace.GoesOn or TacSimGroundPlace.Drill => _foot,
            _ => _content,
        };

        internal void Put(TacSimGroundPlace where, ITacSimGroundPart part)
        {
            if (Array.IndexOf(Column, where) >= 0 || where == TacSimGroundPlace.GoesOn || where == TacSimGroundPlace.Drill)
                if (!(part is ITacSimGroundCard)) throw new ArgumentException($"{where} has to say how high it is.");
            _parts[where] = part;
            part.SetShown(false);
            _shown[where] = false;
            _isStale = true;
        }

        internal ITacSimGroundPart PartOf(TacSimGroundPlace where) => _parts.TryGetValue(where, out var part) ? part : null;
        private ITacSimGroundCard CardOf(TacSimGroundPlace where) => (ITacSimGroundCard)PartOf(where);

        /// <summary>Every part is there, so this screen stands in place of the older one. Until the last lane has put its parts in, the older one stands whole.</summary>
        internal bool Stands => _parts.Count == Enum.GetValues(typeof(TacSimGroundPlace)).Length;
        /// <summary>The player looks at the ground now, and sees it.</summary>
        internal bool IsShown { get; private set; }

        // ---- What they all ask ------------------------------------------------------------------------------

        private SurfaceMiningController Surface => _hud.SurfaceStage;
        internal TacSimRigBoard Board => _hud.Trade?.Rigs;
        private TacSimGroundKnown Known => Surface?.Ground;

        /// <summary>The newest map around a rig, or null.</summary>
        internal TacSimSiteView Site => Known?.Site;
        internal int Slot => Surface?.AddressedRigSlot ?? 1;
        /// <summary>The picked rig as the map has it, or null.</summary>
        internal TacSimSiteView.Rig Rig => Site?.RigOf(Slot);
        /// <summary>The same with what came since. Every word about a rig goes by this.</summary>
        internal TacSimGroundWords.RigNow RigNow(int slot) => new TacSimGroundWords.RigNow(slot, Site, Board, PlaceOf(slot));
        /// <summary>What stands on the ground, of the picked rig. It is worked out anew for each draw.</summary>
        internal TacSimGroundState State { get; private set; } = TacSimGroundState.Of(default);
        internal TacSimGroundMapData Near => Known?.Near;
        internal TacSimGroundMapData Whole => Known?.Whole;
        /// <summary>The ship on its pad, in meters, or null.</summary>
        internal Vector2? Ship => Known?.Ship;
        /// <summary>Why the newest answer has no map, whole, or null.</summary>
        internal string Refused => Known?.Refused;
        internal string WholeRefused => Known?.WholeRefused;
        /// <summary>The second of the game. Without a connection nothing that a rig does is told, so the time stands where it was lost, and so does all that goes by it.</summary>
        internal double? Now => _still is { } still ? still.Ic : Board?.Clock.Now;
        /// <summary>Nothing can be sent, and what the screen shows is old.</summary>
        internal bool IsStill => Acts.WhyNot != null;
        private (double? Ic, long Utc)? _still;
        /// <summary>What was on its way when the connection was lost still comes in, and has the time too.</summary>
        private int _stillOf;
        internal long NowUtc => _still?.Utc ?? TacSimOwnTime.Now;
        internal string ShipName => _hud.Trade?.ShipHullName ?? string.Empty;
        /// <summary>The ore of the open tab, and that of the quest or nothing.</summary>
        internal string Tab => Surface?.ActiveOreFamily ?? string.Empty;
        internal string QuestFamily => Surface?.QuestTargetFamily ?? string.Empty;
        /// <summary>Another tab or another rig was picked and its map is still to come: the rows are old, and nothing of them can be driven to.</summary>
        internal bool IsOfAnotherPick => Site != null && (Site.Family.Length > 0 && Site.Family != Tab || Site.Addressed is { } slot && slot != Slot);

        /// <summary>The map shows the whole site. Each status of a rig asks for it again then.</summary>
        internal bool ShowsWhole
        {
            get => Known?.ShowsWhole ?? false;
            set
            {
                if (Known == null || Known.ShowsWhole == value) return;
                Known.ShowsWhole = value;
                if (value) _hud.SendCommand(AskWhole);
                Touch();
            }
        }

        internal const string AskWhole = "ui:ground_whole", LeaveGround = "ui:leave_ground", ShowRig = "ui:show_rig", Camera = "ui:ground_camera";

        private JsonNode RowOfFeed(int slot) => (Site?.RigOf(slot)?.Mark ?? string.Empty) is { Length: > 0 } mark ? _hud.Overlays?.RigRowOf(mark) : null;
        private string PlaceOf(int slot) => RowOfFeed(slot)?["where"].Str("kind") ?? string.Empty;
        /// <summary>`return`, `guard` or `hold`, or null while nobody has said it.</summary>
        internal string PostureOf(int slot) => RowOfFeed(slot)?.Str("posture", string.Empty) is { Length: > 0 } posture ? posture.ToLowerInvariant() : null;

        private string _ore;
        private (int Slot, (int, int)? Cell) _oreOf;

        /// <summary>What slot 3 mines: what the player picked here, else the open tab where the pocket has it, else its only ore. Null: there are several, and one has to be picked.</summary>
        internal string Ore
        {
            get
            {
                var rig = Rig;
                if (rig == null) return Tab.Length > 0 ? Tab : null;
                if (_ore != null && _oreOf == (Slot, rig.Cell)) return _ore;
                if (!rig.TellsOres || rig.Ores == null || rig.Ores.Count == 0 || rig.Ores.Contains(Tab)) return Tab.Length > 0 ? Tab : null;
                return rig.Ores.Count == 1 ? rig.Ores[0] : null;
            }
        }

        /// <summary>It holds for this pocket alone.</summary>
        internal void PickOre(string family)
        {
            (_ore, _oreOf) = (family, (Slot, Rig?.Cell));
            Touch();
        }

        /// <summary>The thing under the pointer, in a row or on the map: the name of a reading, or another key of the map.</summary>
        internal string PointedAt { get; private set; }
        internal event Action OnPointed;

        internal void Point(string key)
        {
            if (PointedAt == key) return;
            PointedAt = key;
            OnPointed?.Invoke();
        }

        private bool _plans;
        /// <summary>The form of a plan stands in place of the readings and the hopper.</summary>
        internal bool Plans
        {
            get => _plans;
            set
            {
                if (_plans == value) return;
                _plans = value;
                Touch();
            }
        }

        // ---- The question of the drill ----------------------------------------------------------------------

        private readonly HashSet<string> _left = new HashSet<string>();

        /// <summary>What the card of the drill is about: the question by the order that answers it, so that the next core, another hole and a new sign-in bring it back.</summary>
        private string DrillKey
        {
            get
            {
                var rig = RigNow(Slot);
                if (!rig.IsOut || rig.Doing != null) return null;
                return rig.Ask is { } ask ? $"{Slot} {(ask.Yes.Length > 0 ? ask.Yes : ask.Addr + ask.Text)}" : rig.Find is { } find ? $"{Slot} {find.Id}" : null;
            }
        }

        /// <summary>The card of the drill is open: a question, or a find of a core that left none.</summary>
        internal bool HasDrillCard => DrillKey is { } key && !_left.Contains(key);
        /// <summary>The drill asks, and the player has not put the question aside. No step of the quest leads away meanwhile.</summary>
        internal bool AsksNow => HasDrillCard && RigNow(Slot).Ask != null;
        /// <summary>The question stands, and its card was put aside.</summary>
        internal bool HasLeft => DrillKey is { } key && _left.Contains(key) && RigNow(Slot).Ask != null;

        internal void Leave()
        {
            if (DrillKey is { } key) _left.Add(key);
            Touch();
        }

        internal void ShowQuestion()
        {
            if (DrillKey is { } key) _left.Remove(key);
            Touch();
        }

        /// <summary>The card of the drill tells of this find right now, so no banner has to.</summary>
        internal bool ShowsFind(string title) => IsShown && HasDrillCard && !_hud.HoldsControls && RigNow(Slot).Find?.Title == title;

        // ---- The screen --------------------------------------------------------------------------------------

        /// <summary>Something that a part shows has changed. All of them are drawn once, in this frame.</summary>
        internal void Touch() => _isStale = true;

        /// <summary>In each frame.</summary>
        internal void Follow()
        {
            bool shows = Stands && _hud.Stage == TacSimActiveStage.PlanetarySurface && !_hud.IsCinematicHudActive;
            if (shows != IsShown) Turn(shows);
            if (!shows) return;
            Acts.TickInFrame();
            if (!IsStill) _still = null;
            else if (_still == null || _stillOf != (Board?.Changes ?? 0)) (_still, _stillOf) = ((Board?.Clock.Now, TacSimOwnTime.Now), Board?.Changes ?? 0);
            var from = (Known?.Changes ?? 0, Board?.Changes ?? 0, Slot, Tab);
            // Times run by the second while a rig works, and hours by the minute.
            bool isTime = Time.unscaledTime - _drawnAt >= 1f && (IsStill || Board != null && Board.Rigs.Any(rig => rig.AtWork)) || _minute != TacSimOwnTime.Now / 60L;
            if (_isStale || isTime || _refusedDrawn != RefusedId || !from.Equals(_drawnFrom) || !ReferenceEquals(_rigsDrawn, _hud.Overlays?.RigRows) || !Size().Equals(_placed)) Draw();
            foreach (var part in _parts.Where(one => _shown[one.Key])) part.Value.Follow();
        }

        private void Turn(bool on)
        {
            IsShown = on;
            foreach (var box in new[] { _header, _card, _map, _column, _foot }) TacSimKitWords.Switch(box, on);
            if (!on)
            {
                Acts.Disarm();
                foreach (var where in _parts.Keys) Switch(where, false);
            }
            _hud.ShowGround();
            _isStale = on;
        }

        private void Switch(TacSimGroundPlace where, bool on)
        {
            if (_shown[where] == on) return;
            _shown[where] = on;
            _parts[where].SetShown(on);
        }

        private (Vector2 Screen, float Log, float Side) Size() => (_hud.HudSize, _hud.LogTop, _hud.SideWidth);

        /// <summary>Draws all of it now.</summary>
        internal void Draw()
        {
            _isStale = false;
            if (!IsShown) return;
            (_placed, _drawnFrom, _drawnAt, _minute) = (Size(), (Known?.Changes ?? 0, Board?.Changes ?? 0, Slot, Tab), Time.unscaledTime, TacSimOwnTime.Now / 60L);
            (_rigsDrawn, _refusedDrawn) = (_hud.Overlays?.RigRows, RefusedId);
            State = TacSimGroundState.Of(new TacSimGroundState.Input
            {
                Site = Site, Refused = Refused, Slot = Slot, Board = Board, Place = PlaceOf(Slot), Ship = ShipName, QuestFamily = NeedsOre, NowUtc = NowUtc, StillAt = _still?.Ic,
            });
            DrawLeft();
            DrawColumn();
            DrawFoot();
        }

        private void PutIn(TacSimGroundPlace where, Rect at)
        {
            Switch(where, true);
            _parts[where].Draw(at);
        }

        private void DrawLeft()
        {
            const float width = TacSimFrameLayout.ColumnWidth;
            TacSimKitWords.Stand(_header, Side, TacSimFrameLayout.TopMargin, width, TacSimFrameLayout.MapTop - TacSimFrameLayout.TopMargin);
            PutIn(TacSimGroundPlace.Header, new Rect(0f, 0f, width, TacSimFrameLayout.MapTop - TacSimFrameLayout.TopMargin));
            TacSimKitWords.Stand(_card, Side, TacSimFrameLayout.MapTop, width, CardHeight);
            PutIn(TacSimGroundPlace.RigCard, new Rect(0f, 0f, width, CardHeight));
            float high = Mathf.Max(0f, _placed.Screen.y - _placed.Log - OverLog - MapTop);
            TacSimKitWords.Stand(_map, Side, MapTop, width, high);
            PutIn(TacSimGroundPlace.Map, new Rect(0f, 0f, width, high));
        }

        /// <summary>
        /// The right column from top to foot. What has no room takes it from the readings first and then from the hopper, and after that the column scrolls
        /// whole. What is left goes to those that grow.
        /// </summary>
        private void DrawColumn()
        {
            float room = _placed.Screen.y - ColumnTop - FootMargin;
            TacSimKitWords.Stand(_column, _placed.Screen.x - Side - ColumnWidth, ColumnTop, ColumnWidth, room);
            var there = new List<(TacSimGroundPlace Where, float High)>();
            foreach (var where in Column)
            {
                bool isHere = where == TacSimGroundPlace.Plan ? Plans : !Plans || where != TacSimGroundPlace.Readings && where != TacSimGroundPlace.Hopper;
                float high = isHere ? Mathf.Ceil(CardOf(where).High(ColumnWidth)) : 0f;
                if (high > 0f) there.Add((where, high));
                else Switch(where, false);
            }
            float over = there.Sum(one => one.High) + Between * Mathf.Max(0, there.Count - 1) - room;
            foreach (var where in new[] { TacSimGroundPlace.Readings, TacSimGroundPlace.Hopper, TacSimGroundPlace.Plan })
            {
                int at = there.FindIndex(one => one.Where == where);
                if (over <= 0f || at < 0) continue;
                float given = Mathf.Min(over, Mathf.Max(0f, there[at].High - CardOf(where).Least(ColumnWidth)));
                there[at] = (where, there[at].High - given);
                over -= given;
            }
            int grows = there.FindIndex(one => CardOf(one.Where).Grows);
            if (over < 0f && grows >= 0) there[grows] = (there[grows].Where, there[grows].High - over);
            float y = 0f;
            foreach (var (where, high) in there)
            {
                PutIn(where, new Rect(0f, y, ColumnWidth, high));
                y += high + Between;
            }
            TacSimKitScroll.Fit(_scroll, ColumnWidth, Mathf.Max(0f, y - Between), room);
        }

        /// <summary>The foot grows upward from the slots: the card of the drill over them, and over that what else goes on.</summary>
        private void DrawFoot()
        {
            var highs = OfFoot.Select(where => where == TacSimGroundPlace.Slots ? TacSimSlotBar.Height : Mathf.Ceil(CardOf(where).High(TacSimSlotBar.Width))).ToArray();
            float whole = highs.Sum() + TacSimGoesOnLine.OverSlots * highs.Skip(1).Count(high => high > 0f);
            TacSimKitWords.Stand(_foot, TacSimSlotBar.LeftOn(_placed.Screen.x), _placed.Screen.y - FootMargin - whole, TacSimSlotBar.Width, whole);
            float y = whole;
            for (int i = 0; i < OfFoot.Length; i++)
            {
                if (highs[i] <= 0f)
                {
                    Switch(OfFoot[i], false);
                    continue;
                }
                y -= highs[i];
                PutIn(OfFoot[i], new Rect(0f, y, TacSimSlotBar.Width, highs[i]));
                y -= TacSimGoesOnLine.OverSlots;
            }
        }

        /// <summary>A number key, from 1. It is for the slots alone.</summary>
        internal bool Press(int number) => IsShown && PartOf(TacSimGroundPlace.Slots) is ITacSimGroundKeys keys && keys.Press(number);

        /// <summary>Where a box of the screen stands, from its upper left corner, for the tests.</summary>
        internal Rect PlaceOf(string box)
        {
            var one = new[] { _header, _card, _map, _column, _foot }.First(it => it.name == box);
            return new Rect(one.offsetMin.x, -one.offsetMax.y, one.sizeDelta.x, one.sizeDelta.y);
        }

        /// <summary>Esc: a list that is open, then the form of a plan. It never answers the drill.</summary>
        internal bool Leaves()
        {
            // A window lies over it and has the keys.
            if (!IsShown || _hud.HoldsControls) return false;
            foreach (var part in _parts.Where(one => _shown[one.Key]).Select(one => one.Value))
                if (part.Leaves()) return true;
            if (!Plans) return false;
            Plans = false;
            return true;
        }

        /// <summary>Another character plays, or nobody.</summary>
        internal void Reset()
        {
            if (IsShown) Turn(false);
            foreach (var part in _parts.Values) part.Reset();
            _left.Clear();
            (_ore, _plans, PointedAt, _still, _went) = (null, false, null, null, default);
            Acts.Forget();
            Refusals.Forget();
            State = TacSimGroundState.Of(default);
        }

        internal string Words => !IsShown ? string.Empty : string.Join("\n", ((TacSimGroundPlace[])Enum.GetValues(typeof(TacSimGroundPlace))).Where(where => _shown[where]).Select(where => _parts[where].Words).Where(words => !string.IsNullOrEmpty(words)));
    }

    public sealed partial class TacSimHudController
    {
        /// <summary>The size of the screen, for tests of a place: without an engine nothing lays the canvas out.</summary>
        internal Vector2? HudSizeForTests;

        internal Vector2 HudSize
        {
            get
            {
                if (HudSizeForTests is { } given) return given;
                var size = ((RectTransform)_hudRoot.transform).rect.size;
                // Nothing has laid out the canvas yet, or there is no engine to do it.
                return size.x < 1f || size.y < 1f ? new Vector2(1600f, TacSimScreenFit.BoardHeight) : size;
            }
        }
    }
}
