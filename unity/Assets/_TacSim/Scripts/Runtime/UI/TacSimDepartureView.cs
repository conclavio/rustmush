using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The page Departure of the tab Sailing plan (boards B1 to B5). At a berth the player picks a place, an arrival and a route at the left, each
    /// with what it takes, and leaves from the card at the right. The client picks none of them. Under way it is <see cref="TacSimFlightPage"/>.
    /// </summary>
    internal sealed class TacSimDepartureView : ITacSimSailingView, ITacSimSailingPlaces
    {
        internal const string PlacesName = "SailingTo", RouteName = "SailingRoute", ThrottleId = "sail:throttle", Fastest = "fastest";
        internal const string PickOne = "Pick a place", PickOneToSee = "Pick a place to see its flights.", NoPlace = "No port can be reached from here.", OneTime = "A site on the same body has no choice of arrival.";
        internal const string FreeFlight = "In free flight", NoDeparture = "There is no departure from here. The helm flies the ship.", OpenDesk = "Open the Co-op desk";
        internal const string CannotLift = "With a full hold of ore the ship could not lift from there.", FullThrust = "Full thrust again";
        /// <summary>The pane at the left is so much wider on both sides than what stands in it, for its bar and for the end of a mark.</summary>
        private const float Reach = 8f;
        private const float CardWide = 400f, Gap = 24f, BoxAt = 24f, BoxWide = 440f, UnderTo = 48f;
        /// <summary>The places of the parts under each other, as on the boards.</summary>
        private const float SayGap = 10f, SayRoom = 28f, RouteGap = 14f, BarsGap = 18f, SiteGap = 22f, Inset = 11f, Rule = 2f, FigureLine = 18f, UnderFigure = 9f, Between = 16f, ThrottleHigh = 32f, ThrottleWide = 136f;

        private readonly TacSimHudController _hud;
        private readonly TacSimKitDesk _desk;
        private readonly RectTransform _root, _view, _content;
        private readonly UnityEngine.UI.ScrollRect _scroll;
        private readonly TacSimPagePen _top, _pen;
        private readonly TacSimKitBox _box;
        private readonly TacSimKitPicker _places;
        private readonly TacSimArrivalsTable _arrivals;
        private readonly TacSimKitSegments _route;
        private readonly TacSimKitBar[] _bars;
        private readonly TacSimKitButton _throttle;
        private readonly TacSimDepartureCard _card;
        private readonly TacSimFlightPage _flight;
        private TacSimSurveys _listensTo;
        private Vector2 _size, _placesFor;
        private string _drawnFor;
        private long _drawnIn;
        private bool _isShown, _opensWhenRead;

        internal TacSimDepartureView(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
            _desk = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen && hud.Sailing.Page == TacSimSailingPage.Departure);
            _desk.OnChanged += Redraw;
            _root = TacSimKitChoices.Root(into, "SailingDeparture");
            _top = new TacSimPagePen(_root, font);
            _box = new TacSimKitBox(_root, $"{PlacesName}_Box", font, Toggle);

            _view = TacSimKitChoices.Root(_root, "DepartureLeft");
            _view.gameObject.AddComponent<UnityEngine.UI.Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "DepartureContent");
            _scroll = TacSimKitScroll.Make(_view, _content);
            _pen = new TacSimPagePen(_content, font);
            _arrivals = new TacSimArrivalsTable(_content, font, _desk, () => hud.Trade.Passages, Redraw);
            _route = new TacSimKitSegments(_content, RouteName, font, PickRoute);
            _bars = new[] { new TacSimKitBar(_content, font), new TacSimKitBar(_content, font) };
            _throttle = new TacSimKitButton(_content, ThrottleId, font, _desk, ThrottleHigh, ownLine: false) { Fills = true };

            _card = new TacSimDepartureCard(_root, font, _desk);
            _flight = new TacSimFlightPage(hud, _root, font, _desk);
            // Last, so that it lies over all of the page.
            _places = new TacSimKitPicker(_root, PlacesName, font, PickPlace);
            _places.OnLeft += Redraw;
            SetShown(false);
        }

        internal TacSimKitDesk Desk => _desk;
        internal TacSimArrivalsTable Arrivals => _arrivals;
        internal TacSimKitPicker Places => _places;
        internal TacSimKitBox Box => _box;
        internal TacSimKitBar[] Bars => _bars;
        internal TacSimDepartureCard Card => _card;
        internal TacSimFlightPage Flight => _flight;
        /// <summary>The act that adds the departure to the plan, as it was drawn last, or null without a place.</summary>
        internal TacSimAct Add { get; private set; }
        internal TacSimKitButton ThrottleButton => _throttle;
        internal bool HasRoute => _route.Root.gameObject.activeInHierarchy;
        /// <summary>How high the left side is under the place, and how much of that can be seen.</summary>
        internal (float High, float Room) Left { get; private set; }

        private void Redraw() => _hud.Sailing?.Draw();

        // ---- What the page is told ----------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (on) return;
            _opensWhenRead = false;
            _places?.Leave();
            _desk.Disarm();
        }

        public void Reset()
        {
            _arrivals.Reset();
            _places.Leave();
            _places.Search.Empty();
            _opensWhenRead = false;
            _desk.Forget();
            _drawnFor = null;
        }

        public bool Leaves() => _places.Leave();

        public void Follow()
        {
            _places.Follow();
            var trade = _hud.Trade;
            if (trade == null) return;
            // A hop has one time, and a pick from another voyage would ask for an arrival that nobody can choose.
            if (_arrivals.Rows.Count == 1 && !_arrivals.IsStale && trade.Passages.Arrive != null) trade.Passages.Arrive = null;
            if (_hud.SolarMap != null) _hud.SolarMap.Surveys.Tick();
            if (TacSimOwnTime.Now / 60L != _drawnIn || _flight.WantsDraw) Redraw();
        }

        private static Vector2 UnderTheBox => new Vector2(BoxAt, TacSimKitBox.Height + TacSimKitBox.UnderBox);

        public void OpenPlaces()
        {
            // The ports are asked for when the page opens, so the list can have to wait for them.
            _opensWhenRead = _hud.Trade.Passages.Ports == null;
            if (_places.IsOpen || !_box.Root.gameObject.activeSelf || !_box.Button.interactable) return;
            _placesFor = _size;
            _places.Open(UnderTheBox, BoxWide, new Rect(0f, 0f, _size.x, _size.y), GroupsOf(), _hud.SailTo);
            Redraw();
        }

        public string Words => string.Join("\n", (_flight.IsShown ? _flight.Words : Enumerable.Empty<string>())
            .Concat(new[] { _top.Says.Count > 0 ? string.Join(" ", _top.Says) : null, _box.Root.gameObject.activeSelf ? _box.Shown : null, _places.Shown })
            .Concat(_view.gameObject.activeSelf ? _arrivals.Words.Concat(_pen.Says).Append(_throttle.Says) : Enumerable.Empty<string>()).Append(_card.Shown).Where(line => !string.IsNullOrEmpty(line)));

        // ---- The picks ----------------------------------------------------------------------------------------------

        private void Toggle()
        {
            if (!_places.Leave()) OpenPlaces();
        }

        private void PickPlace(string venue) => _hud.PickTripTo(venue);

        private void PickRoute(string id)
        {
            _hud.Trade.PreferredVia = id == Fastest ? null : id;
            Redraw();
        }

        private void PickThrottle(int throttle)
        {
            _hud.Trade.Passages.Throttle = throttle;
            Redraw();
        }

        /// <summary>The line, or the lines, of an act that was pressed for the last time. What leads out of the window closes it first.</summary>
        private void Send(string lines)
        {
            if (lines.Split('\n').Any(line => line.StartsWith("+market/buy", StringComparison.Ordinal)))
            {
                _hud.SendTrade(lines);
                return;
            }
            if (lines == "+ship/leave" || lines == TacSimRecoverRig.Command) _hud.CloseTradeTerminal();
            _hud.SendCommand(lines);
        }

        /// <summary>The place of the quest on this page: the port that the journal knows, or the one that the desk was put on for it.</summary>
        internal static string QuestPlace(TacSimHudController hud) => hud.PortOfTheQuest ?? (hud.TryResolveSailingQuestDestination(out var quest) ? quest.PortId : null);

        private List<TacSimKitPickGroup> GroupsOf()
        {
            var ports = _hud.Trade.Passages.Ports ?? new List<TacSimDestination>();
            var groups = TacSimSailingPlaces.Of(_hud, ports.Select(port => (port.Venue, port.Name)).ToList(), withFigures: true);
            string quest = QuestPlace(_hud);
            foreach (var row in groups.SelectMany(group => group.Rows)) row.IsOfQuest = row.Id == quest;
            return groups;
        }

        // ---- Drawing ------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            _size = size;
            _drawnIn = TacSimOwnTime.Now / 60L;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var trade = _hud.Trade;
            _top.Begin();
            Add = null;
            bool isAtBerth = false, isFlight = false;
            var now = TacSimFlightPage.NowOf(_hud);
            bool hasShip = trade.ShipHullId.Length > 0 || trade.Passages.Ports?.Count > 0;
            // Until the market was read nobody knows whether there is a ship.
            if (!hasShip && !trade.KnowsPort) _card.Say(0f, 0f, Mathf.Min(CardWide, size.x), null, TacSimChartActs.Asked);
            else if (!hasShip) DrawNoShip(size);
            else if (trade.BerthState == "free_flight") _card.Say(0f, 0f, CardWide, FreeFlight, NoDeparture);
            else if (trade.HasPassage && trade.IsVoyageDeparting)
            {
                isFlight = true;
                DrawCleared(size, now);
            }
            else if (trade.HasPassage || now?.IsStopped == true && now.HullId == trade.ShipHullId)
            {
                isFlight = true;
                _flight.Draw(size, now, isCleared: false);
            }
            else
            {
                isAtBerth = true;
                DrawBerth(size);
            }
            _top.End();
            _card.End();
            if (!isFlight) _flight.SetShown(false);
            TacSimKitWords.Switch(_view, isAtBerth);
            if (isAtBerth) return;
            TacSimKitWords.Switch(_box.Root, false);
            _places.Leave();
        }

        private void DrawNoShip(Vector2 size)
        {
            string says = _hud.HullsView.State == PortSectionState.Data ? _hud.HullsView.Frame?.Str("no_ship_text") : null;
            _card.Say(0f, 0f, Mathf.Min(CardWide, size.x), null, string.IsNullOrEmpty(says) ? TacSimTreasury.NoCharter : says, new TacSimAct
            {
                Id = TacSimDepartureCard.DeskId, Label = OpenDesk, Local = () =>
                {
                    _hud.CloseTradeTerminal();
                    _hud.CoopDesk.Open();
                },
            });
        }

        private Rect CardAt(Vector2 size) => new Rect(size.x - CardWide, 0f, CardWide, size.y);
        private float LeftWide => _size.x - CardWide - Gap;

        private void DrawCleared(Vector2 size, TacSimPassageNow now)
        {
            var trade = _hud.Trade;
            string venue = TacSimTradeAndShipState.VenueNamed(trade.VoyageDestination, out string name);
            var place = _hud.SolarMap?.CurrentFrame?.FindPlace(venue);
            string summary = TacSimFlightPage.RowOf(_hud)?["voyage"]["passage"].Str("summary");
            string says = now?.HeldText ?? (string.IsNullOrEmpty(summary) ? trade.VoyageLine : TacSimOwnTime.Said(summary, _hud.HullsView.Frame.Long("now_utc", 0)));
            _card.DrawCleared(CardAt(size), venue, string.IsNullOrEmpty(name) ? trade.VoyageDestination : name, place?.About?.Kind, place?.About, venue == QuestPlace(_hud), says, now?.HeldText != null);
            _flight.Draw(new Vector2(LeftWide, size.y), now, isCleared: true);
        }

        private void DrawBerth(Vector2 size)
        {
            var trade = _hud.Trade;
            var ports = trade.Passages.Ports;
            string venue = _hud.SailTo, quest = QuestPlace(_hud);
            var port = ports?.Find(at => at.Venue == venue);
            // Another voyage was picked since the last draw: it is read from its top.
            string drawnFor = $"{trade.ShipHullId} {venue}";
            bool isOther = _drawnFor != drawnFor;
            _drawnFor = drawnFor;

            _top.Label("To", 0f, 11f);
            bool isOne = ports?.Count == 1 && port != null;
            TacSimKitWords.Switch(_box.Root, !isOne);
            if (isOne)
            {
                float name = _top.WidthOf(port.Name, 14, TacSimFace.Strong);
                _top.Text(port.Name, BoxAt, 9f, name + 2f, 14, TacSimFace.Strong);
                _top.Text(port.About?.Kind, BoxAt + name + 10f, 10f, LeftWide - BoxAt - name - 10f, 12, ink: TacSimPalette.TextMuted);
                _places.Leave();
            }
            else
            {
                bool isOff = ports == null || ports.Count == 0;
                _box.Show(new TacSimKitBoxLook
                {
                    Words = port?.Name, Aside = port?.About?.Kind, Hint = PickOne, WhyOff = isOff ? " " : null,
                    IsOfQuest = port != null && port.Venue == quest, IsOpen = _places.IsOpen,
                });
                _box.LayOut(BoxAt, 0f, BoxWide);
                if (isOff) _places.Leave();
                else if (_places.IsOpen)
                {
                    _places.Show(GroupsOf(), venue);
                    // In a lower window it has less room.
                    if (_placesFor != size) _places.StandAt(UnderTheBox, new Rect(0f, 0f, size.x, size.y));
                    _placesFor = size;
                }
                else if (_opensWhenRead) OpenPlaces();
            }

            float room = Mathf.Max(0f, size.y - UnderTo), wide = LeftWide;
            TacSimKitChoices.Place(_view, -Reach, UnderTo, wide + 2f * Reach, room);
            if (port == null)
            {
                _arrivals.SetShown(false);
                HideParts();
                _pen.Begin();
                float says = ports?.Count > 0 ? 0f : _pen.Line(ports == null ? TacSimChartActs.Asked : NoPlace, TacSimKitLine.Tone.Reason, Reach, 0f, wide);
                _pen.End();
                Fit(says, wide, room, isOther);
                if (ports?.Count > 0) _card.Say(size.x - CardWide, 0f, CardWide, null, PickOneToSee);
                return;
            }

            var passage = trade.Passages.To(venue);
            _arrivals.Read(venue, $"{venue} {_hud.SailVia} {trade.Passages.Throttle}", passage);
            bool isOfQuest = venue == quest;
            // One amber act on a page: the band of the quest has it while the quest asks for anything else first.
            bool isTheFlight = TacSimTradeCall.OnSailing(_hud, TacSimSailingPage.Departure)?.IsTheFlight == true;
            var acts = TacSimDepartureActs.Of(_hud, venue, port.Name, passage, isTheFlight);
            Add = acts.Add;
            Fit(DrawLeft(port, passage, wide), wide, room, isOther);
            _card.Draw(CardAt(size), venue, port.Name, port.About?.Kind, port.About, isOfQuest, acts);
        }

        private void Fit(float high, float wide, float room, bool fromTop)
        {
            Left = (high, room);
            _content.sizeDelta = new Vector2(wide + 2f * Reach, high);
            TacSimKitScroll.ScrollTo(_scroll, fromTop ? 0f : _content.anchoredPosition.y, high, room);
        }

        private void HideParts()
        {
            TacSimKitWords.Switch(_route.Root, false);
            foreach (var bar in _bars) TacSimKitWords.Switch(bar.Root, false);
            _throttle.Show(null);
        }

        /// <returns>The height of all of it.</returns>
        private float DrawLeft(TacSimDestination port, TacSimPassage passage, float wide)
        {
            var trade = _hud.Trade;
            bool isSite = TacSimDepartureActs.IsSite(_hud, port.Venue);
            HideParts();
            _pen.Begin();
            float y = 0f;
            bool hasChoice = _arrivals.Rows.Count > 1;
            if (hasChoice)
            {
                y += _arrivals.Draw(passage, y, wide, Reach);
                y += SayUnder(passage, y, wide);
            }
            else
            {
                _arrivals.SetShown(false);
                y += SayOneTime(passage, isSite, y + 4f, wide) + 4f;
            }

            if (port.Via.Count > 0)
            {
                y += RouteGap;
                _pen.Label("Route", Reach, y + 11f);
                TacSimKitWords.Switch(_route.Root, true);
                _route.Show(port.Via.Select(way => new TacSimKitChoice(way.Id, $"Via {way.Label}")).Prepend(new TacSimKitChoice(Fastest, "The fastest")).ToList(), _hud.SailVia ?? Fastest);
                // It tells its width only when it is laid out from its right end.
                float at = Reach + 47f, its = -_route.LayOut(0f, y);
                _route.LayOut(at + its, y);
                _pen.Says.Add(string.Join(" · ", port.Via.Select(way => $"{(way.Id == _hud.SailVia ? "✓ " : string.Empty)}Via {way.Label}").Prepend($"{(_hud.SailVia == null ? "✓ " : string.Empty)}The fastest")));
                DutyAt(passage, at + its + 16f, y + 9f, wide);
                y += TacSimKitSegments.Height;
            }
            else if (passage.DutyText.Length > 0)
            {
                y += RouteGap;
                y += DutyAt(passage, Reach, y, wide);
            }

            if (passage.TankNeededT != null || passage.StoresNeededDays != null)
            {
                y += hasChoice || !isSite ? BarsGap : SiteGap;
                y += isSite && passage.HomeBurnT != null ? SiteNeeds(passage, y, wide) : PortNeeds(passage, y, wide);
            }
            if (isSite) y = OfTheSite(port, passage, y, wide);
            else y = CargoOf(port.Venue, y, wide);
            _pen.End();
            return y + 2f;
        }

        private float DutyAt(TacSimPassage passage, float x, float y, float wide) =>
            passage.DutyText.Length == 0 ? 0f : _pen.Text($"Duty about {passage.DutyText}", x, y, Reach + wide - x);

        /// <summary>One line under the arrivals, in a place that is always there, so that nothing under it moves with each pick.</summary>
        private float SayUnder(TacSimPassage passage, float y, float wide)
        {
            float high;
            // The one sentence that matters stands at the field: too soon, no hour, or nothing typed.
            if (passage.IsMet == false && passage.Reason.Length > 0) high = _pen.Line(passage.Reason, TacSimKitLine.Tone.Refused, Reach, y + SayGap, wide);
            else if (_arrivals.HourSays is { } hour) high = _pen.Line(hour.Plain, hour.Tone, Reach, y + SayGap, wide);
            else
            {
                var picked = _arrivals.Rows.FirstOrDefault(row => row.Arrive == _hud.Trade.Passages.Arrive);
                string saves = _arrivals.IsStale ? string.Empty : TacSimArrival.SavesWords(_arrivals.Rows, picked?.IcSecs ?? passage.IcSecs, picked?.BurnT ?? passage.BurnT);
                high = _pen.Text(saves, Reach, y + SayGap, wide, ink: TacSimPalette.TextOverWorld);
            }
            return Mathf.Max(SayRoom, SayGap + high);
        }

        private float SayOneTime(TacSimPassage passage, bool isSite, float y, float wide)
        {
            if (!(passage.IcSecs is { } secs)) return 0f;
            long now = TacSimOwnTime.Now, there = passage.ArrivesUtc ?? (long)Math.Floor(now + secs / TacSimIcRate.Now);
            string time = $"One flight time: {TacSimChartWords.Span(secs)}.", day = TacSimOwnTime.Day(there, now);
            float its = _pen.WidthOf(time, 16, TacSimFace.Strong);
            _pen.Text(time, Reach, y, its + 2f, 16, TacSimFace.Strong, line: 22f);
            string about = $"There about {TacSimOwnTime.Clock(there)}{(day == "today" ? string.Empty : $" {day}")}.{(isSite ? $" {OneTime}" : string.Empty)}";
            return Mathf.Max(22f, 2f + _pen.Text(about, Reach + its + 12f, y + 2f, wide - its - 12f, ink: TacSimPalette.TextMuted));
        }

        // ---- What it takes ------------------------------------------------------------------------------------------

        private static string Count(int? figure) => figure?.ToString("#,##0", CultureInfo.InvariantCulture) ?? "?";

        /// <summary>`5 of 9 t · 4 t short`, and `4 of 10 crew-days · 6 short`.</summary>
        internal static string OfNeed(int? has, int? needs, int? missing, string unit, string shortUnit) => $"{Count(has)} of {Count(needs)} {unit}{(missing > 0 ? $" · {Count(missing)}{shortUnit} short" : string.Empty)}";

        /// <summary>A need in one part, with the fuel that stays aboard for maneuvers apart from it.</summary>
        private static TacSimKitBarPart[] Takes(int needed, int kept, string unit)
        {
            var takes = new TacSimKitBarPart("takes", $"{Count(needed - kept)}{unit}", needed - kept);
            return kept > 0 ? new[] { takes, TacSimKitBar.Kept($"{Count(kept)}{unit}", kept) } : new[] { takes };
        }

        private float PortNeeds(TacSimPassage passage, float y, float wide)
        {
            float half = Mathf.Floor((wide - Gap) / 2f), high = 0f;
            var needs = new[]
            {
                ("Fuel", passage.TankT, passage.TankNeededT, passage.TankShortT, "t", " t"), ("Provisions", passage.StoresDays, passage.StoresNeededDays, passage.StoresShortDays, "crew-days", string.Empty),
            };
            // Three figures on both sides and a shortage have no room beside the name. Then both figures go under their names, so that the bars stay beside each other.
            bool isTall = needs.Any(need => Inset + _pen.WidthOf(need.Item1) + 9f + _pen.WidthOf(OfNeed(need.Item2, need.Item3, need.Item4, need.Item5, need.Item6), face: TacSimFace.Number) > half);
            for (int i = 0; i < needs.Length; i++)
            {
                var (name, has, needed, missing, unit, shortUnit) = needs[i];
                if (needed == null) continue;
                float x = Reach + i * (half + Gap), room = half - Inset, at = y + Figure(name, OfNeed(has, needed, missing, unit, shortUnit), missing > 0, x, y, half, isTall) + UnderFigure;
                TacSimKitWords.Switch(_bars[i].Root, true);
                float its = _bars[i].Show(Takes(needed.Value, i == 0 ? passage.ManeuverT ?? 0 : 0, string.Empty), has is { } aboard ? ("aboard", Count(aboard), aboard) : ((string, string, float)?)null, Mathf.Max(needed.Value, has ?? 0), room);
                _bars[i].Root.anchoredPosition = new Vector2(x + Inset, -at);
                _pen.Says.Add(_bars[i].Shown);
                at += its;
                if (missing > 0) _pen.Box(x, y, Rule, at - y, TacSimPalette.Red);
                high = Mathf.Max(high, at - y);
            }
            return high;
        }

        /// <summary>A name with its figure at the right end of its part, or under it.</summary>
        private float Figure(string name, string figure, bool isShort, float x, float y, float wide, bool isTall)
        {
            float under = isTall ? FigureLine : 0f;
            _pen.Text(name, x + Inset, y, wide, ink: TacSimPalette.TextMuted, says: false);
            _pen.Text(figure, 0f, y + under, 0f, 13, TacSimFace.Number, isShort ? TacSimPalette.Red : TacSimPalette.Text, rightEnd: x + wide, joins: name);
            return FigureLine + under;
        }

        /// <summary>The fuel of a landing site in its parts, as on the solar chart, and the provisions.</summary>
        private float SiteNeeds(TacSimPassage passage, float y, float wide)
        {
            float top = y;
            if (passage.TankNeededT is { } needed)
            {
                float at = y + Figure("Fuel", OfNeed(passage.TankT, needed, passage.TankShortT, "t", " t"), passage.TankShortT > 0, Reach, y, wide, false) + UnderFigure;
                TacSimKitWords.Switch(_bars[0].Root, true);
                at += passage.TankT is { } tank ? _bars[0].Show(passage.BurnT ?? 0, passage.HomeBurnT ?? 0, passage.ManeuverT ?? 0, needed, tank, wide - Inset)
                    : _bars[0].Show(Takes(needed, passage.ManeuverT ?? 0, " t"), null, needed, wide - Inset);
                _bars[0].Root.anchoredPosition = new Vector2(Reach + Inset, -y - FigureLine - UnderFigure);
                _pen.Says.Add(_bars[0].Shown);
                if (passage.TankShortT > 0) _pen.Box(Reach, y, Rule, at - y, TacSimPalette.Red);
                y = at;
            }
            if (passage.StoresNeededDays is { } days)
            {
                y += y > top ? Between : 0f;
                bool isShort = passage.StoresShortDays > 0;
                float x = Reach + Inset;
                x += _pen.WidthOf("Provisions") + 9f;
                _pen.Text("Provisions", Reach + Inset, y, wide, ink: TacSimPalette.TextMuted, says: false);
                string figure = OfNeed(passage.StoresDays, days, passage.StoresShortDays, "crew-days", string.Empty);
                float its = _pen.WidthOf(figure, face: TacSimFace.Number);
                _pen.Text(figure, x, y, its + 2f, 13, TacSimFace.Number, isShort ? TacSimPalette.Red : TacSimPalette.Text);
                if (passage.HomeCrewDays > 0) _pen.Text($"· {passage.HomeCrewDays} of them held back for the way home", x + its + 9f, y, wide, ink: TacSimPalette.TextMuted);
                if (isShort) _pen.Box(Reach, y, Rule, FigureLine, TacSimPalette.Red);
                y += FigureLine;
            }
            return y - top;
        }

        /// <summary>`Held back is the way home with an empty hold. With 86 t of ore it burns 1 t.` Null for a hull that takes no ore.</summary>
        internal static string LadenWords(TacSimPassage passage)
        {
            if (!(passage.Laden is { } laden)) return null;
            if (!(laden.BurnT is { } burn)) return CannotLift;
            string more = passage.HomeBurnT is { } home && burn > home ? $" That is {burn - home} t more." : string.Empty;
            return $"Held back is the way home with an empty hold. With {laden.CargoT} t of ore it burns {burn} t.{more}";
        }

        private float OfTheSite(TacSimDestination port, TacSimPassage passage, float y, float wide)
        {
            var trade = _hud.Trade;
            void Say(string words)
            {
                if (string.IsNullOrEmpty(words)) return;
                y += Between;
                y += _pen.Line(words, TacSimKitLine.Tone.Reason, Reach, y, wide);
            }
            Say(LadenWords(passage));

            int now = trade.Passages.Throttle;
            if (passage.ThrottleFit is { } fit && fit.Throttle != now)
            {
                Say($"At throttle {fit.Throttle} what is aboard is enough: {Count(fit.BurnT)} t of fuel and {(fit.CrewDays is { } days ? TacSimChartWords.CrewDays(days) : "? crew-days")} of provisions.");
                y = ThrottleAt($"Use throttle {fit.Throttle}", fit.Throttle, y);
            }
            else if (now < 1000)
            {
                Say($"These figures are for throttle {now} of 1000.");
                y = ThrottleAt(FullThrust, 1000, y);
            }

            string body = TacSimDepartureActs.BodyOf(_hud, port.Venue);
            if (!string.IsNullOrEmpty(body) && SurveysOf() is { } surveys)
            {
                surveys.Want(body);
                var survey = surveys.SurveyOf(body);
                var site = survey.SiteOf(port.Venue);
                string trouble = site == null && survey.State != PortSectionState.Loading ? survey.Trouble : null;
                if (site != null || !string.IsNullOrEmpty(trouble))
                {
                    y += 22f;
                    _pen.Hairline(Reach, y, wide);
                    y += 18f;
                    _pen.Label("Ground", Reach, y);
                    y += 18f;
                    if (site == null) y += _pen.Line(trouble, TacSimKitLine.Tone.Reason, Reach, y, wide);
                    else
                    {
                        y += _pen.Text(site.Survey, Reach, y, wide) + 3f;
                        y += _pen.Text(string.Join(" · ", new[] { site.Tenure, site.BestLine }.Where(part => !string.IsNullOrEmpty(part))), Reach, y, wide, ink: TacSimPalette.TextOverWorld);
                    }
                }
            }
            Say(trade.RigWarning(port.Venue));
            return y;
        }

        private float ThrottleAt(string label, int throttle, float y)
        {
            _throttle.Show(new TacSimAct { Id = ThrottleId, Label = label, Local = () => PickThrottle(throttle) }, ThrottleWide);
            _throttle.Root.anchoredPosition = new Vector2(Reach, -y - SayGap);
            return y + SayGap + ThrottleHigh;
        }

        /// <summary>The chart keeps what the Registry says of the ground, for this page too.</summary>
        private TacSimSurveys SurveysOf()
        {
            var surveys = _hud.SolarMap?.Surveys;
            if (surveys == _listensTo) return surveys;
            if (_listensTo != null) _listensTo.OnChanged -= SurveyCame;
            _listensTo = surveys;
            if (surveys != null) surveys.OnChanged += SurveyCame;
            return surveys;
        }

        private void SurveyCame()
        {
            if (_isShown) Redraw();
        }

        /// <summary>What the cargo brings there, by the bulletin.</summary>
        private float CargoOf(string venue, float y, float wide)
        {
            var trade = _hud.Trade;
            if (!trade.CargoLots.Exists(lot => lot != null && lot.Quantity > 0 && !lot.IsSupply)) return y;
            bool isSold = trade.TryEstimateDestinationCargoNetPnl(venue, out var net) && net.NetProceedsMinor > 0L;
            // Without a bulletin nobody knows that there is no buyer.
            if (!isSold && !trade.HasMarketBulletin) return y;
            var pays = isSold ? new TacSimChartTrade(TacSimChartTradeCase.Cargo, net.GoodCount, net.NetProceedsMinor, net.KnowsGain ? net.NetPnlMinor : (long?)null) : new TacSimChartTrade(TacSimChartTradeCase.NoBuyer);
            y += BarsGap;
            float x = Reach + Inset;
            _pen.Text(TacSimChartPlaceCard.CargoThere, x, y, wide, ink: TacSimPalette.TextMuted, says: false);
            var says = new List<string> { TacSimChartPlaceCard.CargoThere };
            x += _pen.WidthOf(TacSimChartPlaceCard.CargoThere) + 9f;
            void Put(string words, TacSimFace face, Color ink)
            {
                if (string.IsNullOrEmpty(words)) return;
                _pen.Text(words, x, y, Reach + wide - x, 13, face, ink, says: false);
                x += _pen.WidthOf(words, face: face) + 9f;
                says.Add(words);
            }
            if (pays.Case == TacSimChartTradeCase.NoBuyer) Put(pays.Words, TacSimFace.Body, TacSimPalette.TextMuted);
            else
            {
                Put(pays.Sum, TacSimFace.Number, TacSimPalette.Text);
                Put(pays.Gain, TacSimFace.Number, pays.GainMinor > 0L ? TacSimPalette.Green : pays.GainMinor < 0L ? TacSimPalette.Red : TacSimPalette.Text);
                Put(pays.GainMinor is { } gain ? $"{(gain > 0L ? "over cost" : gain < 0L ? "under cost" : "at cost")}, before fuel" : "before fuel", TacSimFace.Body, TacSimPalette.TextMuted);
            }
            _pen.Says.Add(string.Join(" ", says));
            return y + FigureLine;
        }
    }
}
