using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.World
{
    /// <summary>A port that the ship can clear for from where she lies, with the places that a route can take on the way.</summary>
    public sealed class TacSimDestination
    {
        public string Venue = string.Empty;
        public string Name = string.Empty;
        public bool IsSite;
        /// <summary>What the place is, or null.</summary>
        public TacSimPlaceAbout About;
        public readonly List<(string Id, string Label)> Via = new List<(string, string)>();
    }

    /// <summary>A voyage that a line begins, or that a plan has as its first departure.</summary>
    public sealed class TacSimDeparting
    {
        public string To = string.Empty;
        /// <summary>The way that it takes, or null for the fastest.</summary>
        public string Via;
        public int Throttle = 1000;
        /// <summary>When to be there, as `port.passage` takes it: `+8h`, or `07:10` in UTC. Null for the soonest.</summary>
        public string Arrive;
        /// <summary>The most that she may burn, in tonnes, or null.</summary>
        public int? FuelT;
        /// <summary>It leaves at an hour of its own, so nobody can say when she arrives.</summary>
        public bool HasHour;
        /// <summary>It goes on the sailing plan, and does not take her out now.</summary>
        public bool Filed;
        /// <summary>The name of the port, of a plan.</summary>
        public string Name = string.Empty;
        /// <summary>No order of the plan to file comes before it.</summary>
        public bool First = true;

        /// <summary>The voyage of `+ship/undock`, `+ship/lift` or `+ship/order depart`, or null for any other line.</summary>
        public static TacSimDeparting Of(string line)
        {
            var words = (line ?? string.Empty).ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            bool filed = words.Count > 1 && words[0] == "+ship/order" && words[1] == "depart";
            if (!filed && (words.Count == 0 || (words[0] != "+ship/undock" && words[0] != "+ship/lift"))) return null;
            words.RemoveRange(0, filed ? 2 : 1);
            string After(string key) => words.Find(word => word.StartsWith(key, StringComparison.Ordinal))?.Substring(key.Length);
            string to = words.Find(word => word.IndexOf('=') < 0);
            if (to == null) return null;
            int? Whole(string key) => int.TryParse(After(key), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0 ? number : (int?)null;
            return new TacSimDeparting
            {
                To = to,
                Via = After("via="),
                Throttle = Whole("throttle=") ?? 1000,
                Arrive = ArriveAfter(After("at="), After("arrive=")),
                FuelT = Whole("fuel="),
                HasHour = !string.IsNullOrEmpty(After("at=")),
                Filed = filed
            };
        }

        /// <summary>
        /// When she is to be there, as the server is asked for it. It counts from now, so for a departure at <paramref name="at"/> an
        /// hour of the clock is the time between the two. Any other `at=` leaves the hour as it is, and the question has no figures.
        /// </summary>
        private static string ArriveAfter(string at, string arrive)
        {
            int? Minutes(string hour) => TimeSpan.TryParseExact(hour, "hh\\:mm", CultureInfo.InvariantCulture, out var time) ? (int)time.TotalMinutes : (int?)null;
            if (string.IsNullOrEmpty(arrive)) return null;
            return Minutes(at) is int from && Minutes(arrive) is int to ? Span(to - from) : arrive;
        }

        /// <summary>A span of so many minutes, or of that much on the next day.</summary>
        private static string Span(long minutes)
        {
            minutes = (minutes % 1_440 + 1_440) % 1_440;
            return $"+{(minutes == 0 ? 1_440 : minutes)}m";
        }

        /// <summary>The voyage of a `depart` order in a feed, or null when nobody can say where to.</summary>
        internal static TacSimDeparting Of(JsonNode what)
        {
            string to = what["to"].Str("venue");
            if (string.IsNullOrEmpty(to)) return null;
            string arrive = null;
            if (what["arrive_after_utc_secs"].IsNumber)
            {
                // As the desk asks for it, so that the answer is held already.
                long after = what.Long("arrive_after_utc_secs");
                arrive = after % 3_600 == 0 ? $"+{after / 3_600}h" : $"+{after / 60}m";
            }
            else if (what["arrive_utc"].IsNumber)
                arrive = what["not_before_utc"].IsNumber
                    ? Span((what.Long("arrive_utc") - what.Long("not_before_utc")) / 60)
                    : DateTimeOffset.FromUnixTimeSeconds(what.Long("arrive_utc")).UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
            return new TacSimDeparting
            {
                To = to,
                Via = what["via"].IsNull ? null : what.Str("via"),
                Throttle = what["throttle_permille"].IsNumber ? (int)what.Long("throttle_permille") : 1000,
                Arrive = arrive,
                FuelT = what["fuel_t"].IsNumber ? what.Int("fuel_t") : (int?)null,
                HasHour = what.Str("when") != "now",
                Filed = true,
                Name = what["to"].Str("port_name") ?? "unknown"
            };
        }
    }

    /// <summary>The way home from a mining site with a full hold of ore. The fuel and the provisions are null where the ship could not lift with it.</summary>
    public sealed class TacSimLadenHome
    {
        public int CargoT;
        public int? BurnT, CrewDays;
    }

    /// <summary>The throttle at which what is aboard is enough for a mining site and back, and what the trip takes then.</summary>
    public sealed class TacSimThrottleFit
    {
        public int Throttle;
        public int? BurnT, CrewDays;
    }

    /// <summary>
    /// Choosing a passage (doc 53 unit CL.34), from `port.passage`. The server works out the burn, the stores and the time
    /// for the player's own ship at the load that she has, and says whether she can leave. This only puts it into words. Its
    /// twins are the web's `passage.ts` and the terminal's `passage.rs`, and `fixtures/passage.json` has the same words for
    /// all three. All of it is plain text.
    /// </summary>
    public sealed class TacSimPassage
    {
        /// <summary>What the cards show first, such as `[FUEL SHORT]`.</summary>
        public string Tag = "[UNKNOWN]";
        /// <summary>`Fuel 42/59 t (17 t short) · Provisions 146/10 d`, or nothing without figures.</summary>
        public string Supplies = string.Empty;
        /// <summary>`4.0 IC days, ~4h 01m real`, or nothing.</summary>
        public string Time = string.Empty;
        /// <summary>`4 h 04 min (4.1 game days)`: the same with the player's own time first, for the panels of this client alone.</summary>
        public string OwnTime => IcSecs is > 0L ? $"{OwnSpan(IcSecs.Value)} ({(IcSecs.Value / 86_400.0).ToString("0.0", CultureInfo.InvariantCulture)} game days)" : string.Empty;
        /// <summary>Why she cannot leave, in the server's words.</summary>
        public string Reason = string.Empty;
        /// <summary>With what she can leave when something is short, or nothing: the arrival that fits, or a throttle for a mining site.</summary>
        public string Advice = string.Empty;
        /// <summary>The same with its figures, or null.</summary>
        public TacSimThrottleFit ThrottleFit;
        /// <summary>What the player can choose. It does not depend on the arrival that was asked for.</summary>
        public List<TacSimArrival> Arrivals = new List<TacSimArrival>();
        /// <summary>The second when she is there, for an hour of the clock that was asked for and can be kept. Null for any other passage.</summary>
        public long? ArrivesUtc;
        /// <summary>Whether `+ship/undock` takes her now. Null is unknown.</summary>
        public bool? CanDepart;
        /// <summary>The figures, or null where the server gave none. What is needed has the leg home from a mining site in it.</summary>
        public int? TankT, TankNeededT, TankShortT, StoresDays, StoresNeededDays, StoresShortDays;
        /// <summary>The leg itself, for its cost and its length.</summary>
        public int? BurnT, CrewDays;
        /// <summary>What is held back for the leg home from a mining site. Null for a port and for a belt.</summary>
        public int? HomeBurnT, HomeCrewDays;
        /// <summary>The throttle that the plan goes by, or null. The server can choose a low one for a belt.</summary>
        public int? ThrottlePermille;
        /// <summary>
        /// What is left in the tank on arrival when nothing more is burned, the fuel for maneuvers too, or null while the tank is
        /// short or nobody can say.
        /// </summary>
        public int? TankLeftT => TankShortT > 0 ? null : TankT - TankNeededT + (ManeuverT ?? 0);
        /// <summary>The fuel that stays aboard for maneuvers, beside the burn. It is in <see cref="TankNeededT"/>.</summary>
        public int? ManeuverT;
        /// <summary>`1 t of fuel stays aboard for maneuvers.`, which every sentence with the burn has behind it, or nothing where none is kept.</summary>
        public string StaysAboard => BurnT.HasValue && TankT.HasValue && ManeuverT > 0 ? $"{ManeuverT} t of fuel stays aboard for maneuvers." : string.Empty;
        /// <summary>All that she carries now, the fuel too, and the most that the hull is rated for.</summary>
        public int? PayloadKg, MaxPayloadKg;
        /// <summary>The ship carries more than it is rated for, so the way out is the hold and not the tank. False while nobody can say.</summary>
        public bool IsTooHeavy => PayloadKg > MaxPayloadKg;
        /// <summary>How long the drive is off, in seconds of the game, or null without figures.</summary>
        public long? CoastIcSecs;
        /// <summary>The way home from a mining site with a full hold of ore, or null for any other place and for a hull that takes none.</summary>
        public TacSimLadenHome Laden;
        /// <summary>Whether the arrival and the fuel that were asked for can be kept, or null when nothing was asked.</summary>
        public bool? IsMet;
        /// <summary>What became of the question.</summary>
        internal PortSectionState State = PortSectionState.NotHere;
        /// <summary>The answer before this one still stands, because the server makes a player wait who asks too often.</summary>
        public bool IsOld;
        public long? IcSecs;
        public string DutyText = string.Empty;
        public string ToName = string.Empty;

        public bool IsShort => TankShortT > 0 || StoresShortDays > 0;
        /// <summary>
        /// The need is the burn at the load that she has now. The fuel that is still to be bought makes her heavier, so that much is
        /// too little once it is aboard. A server that counts it says how much is kept for maneuvers, which can be 0.
        /// </summary>
        public bool LeavesOutFuelToBuy { get; private set; }
        /// <summary>The reason and the advice in one line, or nothing.</summary>
        public string Why => string.Join(" ", new[] { Reason, Advice }.Where(line => line.Length > 0));

        /// <summary>`+17 t fuel, +6 d provisions`, or nothing.</summary>
        public string Missing => string.Join(", ", new[]
        {
            TankShortT > 0 ? $"+{TankShortT} t fuel" : string.Empty,
            StoresShortDays > 0 ? $"+{StoresShortDays} d provisions" : string.Empty
        }.Where(part => part.Length > 0));

        /// <summary>
        /// What a player reads before the second press of a departure (Q-53-7, the owner's ruling of 2026-12-26): where she
        /// goes, how long it takes, when she is there, and what it takes. The second press matches the command and not these
        /// figures. When she does not leave <paramref name="atOnce"/>, nobody can say when she arrives, and the orders before it
        /// can change her load. For an hour of the clock the figures are those of a ship that leaves now, so there are none for one
        /// that leaves later. Nothing while the port or the time is unknown, and the question never waits for it.
        /// </summary>
        public string LeavingWords(long nowUtc, bool hasHour, bool atOnce)
        {
            if (ToName.Length == 0 || Time.Length == 0 || (ArrivesUtc.HasValue && (hasHour || !atOnce))) return string.Empty;
            long there = ArrivesUtc ?? (long)Math.Floor(nowUtc + IcSecs.Value / TacSimIcRate.Now);
            var takes = new List<string>();
            if (BurnT.HasValue && TankT.HasValue) takes.Add($"{BurnT} of {TankT} t of fuel");
            if (CrewDays.HasValue && StoresDays.HasValue) takes.Add($"{CrewDays} of {StoresDays} d of provisions");
            return $"{(atOnce ? string.Empty : "At her load now: ")}{ToName}: {Time}" +
                   (hasHour || !atOnce ? "." : $", there about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, nowUtc)}.") +
                   (takes.Count > 0 ? $" Takes {string.Join(" and ", takes)}." : string.Empty) +
                   (StaysAboard.Length > 0 ? $" {StaysAboard}" : string.Empty) +
                   (DutyText.Length > 0 ? $" Duty about {DutyText}." : string.Empty);
        }

        internal static TacSimPassage Read(PortSectionView view)
        {
            var it = ReadAnswer(view);
            it.State = view.State;
            // An answer is marked as old while another one is asked for as well. Only the wait has a question that failed without a line.
            it.IsOld = view.Old && view.FailedAsk > 0 && view.Trouble == null;
            return it;
        }

        private static TacSimPassage ReadAnswer(PortSectionView view)
        {
            switch (view.State)
            {
                case PortSectionState.Loading: return new TacSimPassage { Reason = "The server was asked for the passage." };
                case PortSectionState.NoAnswer: return new TacSimPassage { Reason = "The server did not answer." };
                case PortSectionState.Refused: return new TacSimPassage { Reason = view.Trouble ?? string.Empty };
                case PortSectionState.NotHere: return new TacSimPassage { Reason = "There is no passage to ask for here." };
            }
            var frame = view.Frame;
            if (!frame.ContainsKey("passage")) return new TacSimPassage { Reason = "unknown" };
            var row = frame["passage"];
            long now = frame.Long("now_utc", 0);
            if (row.IsNull) return new TacSimPassage { Tag = "[NO PASSAGE]", Reason = TacSimOwnTime.Said(frame.Str("refused_text"), now) };
            var it = new TacSimPassage
            {
                TankT = Number(row, "tank_t"),
                TankNeededT = Number(row, "tank_needed_t"),
                TankShortT = Number(row, "tank_short_t"),
                StoresDays = Number(row, "stores_crew_days"),
                StoresNeededDays = Number(row, "stores_needed_crew_days"),
                StoresShortDays = Number(row, "stores_short_crew_days"),
                BurnT = Number(row, "burn_t"),
                ManeuverT = Number(row, "maneuver_t"),
                PayloadKg = Number(row, "payload_kg"),
                MaxPayloadKg = Number(row, "max_payload_kg"),
                CoastIcSecs = row["coast_ic_secs"].IsNumber ? row.Long("coast_ic_secs") : (long?)null,
                IsMet = row["asked"]["is_met"].Kind == JsonKind.Bool ? row["asked"].Bool("is_met") : (bool?)null,
                Laden = LadenOf(row["home_leg"]["laden"]),
                ThrottleFit = FitOf(row["throttle_that_fits"]),
                CrewDays = Number(row, "crew_days"),
                HomeBurnT = Number(row["home_leg"], "burn_t"),
                HomeCrewDays = Number(row["home_leg"], "crew_days"),
                ThrottlePermille = Number(row, "throttle_permille"),
                CanDepart = row.ContainsKey("can_depart") && !row["can_depart"].IsNull ? row.Bool("can_depart") : (bool?)null,
                DutyText = row.Str("duty_estimate_text") ?? string.Empty,
                ToName = row["to"].Str("port_name") ?? string.Empty,
                Arrivals = TacSimArrival.In(row)
            };
            it.LeavesOutFuelToBuy = it.ManeuverT == null && it.TankShortT > 0 && it.TankNeededT <= it.BurnT + (Number(row["home_leg"], "burn_t") ?? 0);
            if (it.CanDepart != true) it.Reason = TacSimOwnTime.Said(Text(row, "plan_blocked_text") ?? Text(row, "depart_blocked_text"), now);
            it.Tag = TagOf(it);
            if (it.TankNeededT.HasValue || it.StoresNeededDays.HasValue)
                it.Supplies = $"Fuel {Supply(it.TankT, it.TankNeededT, it.TankShortT, "t")} · Provisions {Supply(it.StoresDays, it.StoresNeededDays, it.StoresShortDays, "d")}";
            if (row["total_ic_secs"].IsNumber)
            {
                long secs = row.Long("total_ic_secs");
                it.IcSecs = secs;
                it.Time = $"{(secs / 86_400.0).ToString("0.0", CultureInfo.InvariantCulture)} IC days, {TacSimTradeAndShipState.FormatRealTransitDuration(secs)}";
                // The figures of an hour of the clock count from the answer, and not from the question that shows them.
                if (frame["params"].Str("arrive", string.Empty).IndexOf(':') > 0) it.ArrivesUtc = (long)Math.Floor(now + secs / TacSimIcRate.Now);
            }
            it.Advice = AdviceOf(it, now);
            return it;
        }

        private static TacSimLadenHome LadenOf(JsonNode row) =>
            Number(row, "cargo_t") is int cargo ? new TacSimLadenHome { CargoT = cargo, BurnT = Number(row, "burn_t"), CrewDays = Number(row, "crew_days") } : null;

        private static TacSimThrottleFit FitOf(JsonNode row) =>
            Number(row, "throttle_permille") is int throttle ? new TacSimThrottleFit { Throttle = throttle, BurnT = Number(row, "burn_t"), CrewDays = Number(row, "crew_days") } : null;

        /// <summary>Of so many seconds of the game, in real time and to the minute, as <see cref="Time"/> has it.</summary>
        internal static string OwnSpan(long icSecs)
        {
            long minutes = Math.Max(1L, (long)Math.Round(icSecs / TacSimIcRate.Now / 60.0, MidpointRounding.AwayFromZero));
            return minutes < 60L ? $"{minutes} min" : minutes < 1_440L ? $"{minutes / 60L} h {minutes % 60L:00} min" : $"{minutes / 1_440L} d {minutes % 1_440L / 60L} h";
        }

        private static string AdviceOf(TacSimPassage it, long now)
        {
            // The line with which `+ship/undock` refuses for want of fuel says what fits too.
            if (it.Reason.Split('\n').Any(line => line.StartsWith("Arrival:", StringComparison.Ordinal) || line.StartsWith("Throttle:", StringComparison.Ordinal))) return string.Empty;
            if (it.ThrottleFit is { } fit)
                return $"At throttle {fit.Throttle} what is aboard is enough: {fit.BurnT} t of fuel and {fit.CrewDays} d of provisions.";
            return (it.IsShort ? it.Arrivals.Find(row => row.Fits)?.FitsWords(now) : null) ?? string.Empty;
        }

        private static string TagOf(TacSimPassage it)
        {
            if (it.CanDepart == true) return "[READY TO LEAVE]";
            string shorts = it.TankShortT > 0 ? it.StoresShortDays > 0 ? "FUEL AND PROVISIONS" : "FUEL" : it.StoresShortDays > 0 ? "PROVISIONS" : null;
            if (shorts != null) return $"[{shorts} SHORT]";
            return it.CanDepart == null ? "[UNKNOWN]" : "[NOT READY]";
        }

        private static string Supply(int? have, int? need, int? missing, string unit) =>
            $"{have?.ToString() ?? "?"}/{need?.ToString() ?? "?"} {unit}{(missing > 0 ? $" ({missing} {unit} short)" : string.Empty)}";

        private static int? Number(JsonNode row, string key) => row[key].IsNumber ? (int)row.Long(key) : (int?)null;
        private static string Text(JsonNode row, string key) => row.ContainsKey(key) && !row[key].IsNull ? row.Str(key) : null;

        internal static List<TacSimDestination> Ports(JsonNode frame)
        {
            var rows = frame["destinations"].AsArray();
            return rows?.ConvertAll(row =>
            {
                var port = new TacSimDestination { Venue = row.Str("venue") ?? string.Empty, Name = row.Str("port_name") ?? "unknown", IsSite = row.Bool("is_site"), About = TacSimPlaceAbout.Of(row) };
                foreach (var way in row["via_options"].AsArray() ?? new List<JsonNode>())
                    port.Via.Add((way.Str("via") ?? string.Empty, way.Str("via_label") ?? "unknown"));
                return port;
            });
        }
    }

    /// <summary>
    /// The passages that the windows read. Whatever a window reads is asked for, and what no window has read for two minutes
    /// is not any more. A window that draws itself anew reads it again.
    /// </summary>
    public sealed class TacSimPassages
    {
        /// <summary>A player gets eight passages at once, so no more than these are kept fresh.</summary>
        private const int MostShown = 8;
        private const float ForgetAfterSecs = 120f;

        private sealed class Asked
        {
            public string Key;
            public JsonNode Params;
            public PortFeedPane Pane = new PortFeedPane(PortFeedStore.PassageFeed, PortFeedStore.WholeFrame);
            public float ReadAt;
            /// <summary>The answer that the rest was read from.</summary>
            public PortSectionView View = PortSectionView.Loading;
            public TacSimPassage Passage = TacSimPassage.Read(PortSectionView.Loading);
            public List<TacSimDestination> Ports;
            public string From;
            public TacSimPlaceAbout FromAbout;
        }

        private readonly TacSimTradeAndShipState _trade;
        private readonly List<Asked> _asked = new List<Asked>();
        private PortFeedStore _store;
        private bool _news;
        /// <summary>Answers in place of a server, for tests of a window without one: the ship, the request, and the answer or null.</summary>
        internal static Func<TacSimTradeAndShipState, JsonNode, JsonNode> AnswersForTests;

        /// <summary>
        /// When to be there, as `arrive=` takes it, or null for the soonest. The player picks it on the sailing desk, and it holds for
        /// the voyage to the port that the desk is on until she is filed or the desk goes to another port.
        /// </summary>
        public string Arrive { get; set; }

        /// <summary>From 250 to 1000, for the same voyage as <see cref="Arrive"/>. The desk offers it for a mining site alone.</summary>
        public int Throttle { get; set; } = 1000;

        /// <summary>Another voyage begins with the soonest arrival at full thrust.</summary>
        internal void ForgetPick() => (Arrive, Throttle) = (null, 1000);

        private (string, int, string, string) _drawnAt;

        internal TacSimPassages(TacSimTradeAndShipState trade)
        {
            _trade = trade;
            _drawnAt = OfTheDesk;
        }

        private (string, int, string, string) OfTheDesk => (Arrive, Throttle, _trade.PreferredVia, _trade.SelectedDestinationPort);

        /// <summary>It may run in every frame. The passage of a ship that has left is no news, so nobody asks for it.</summary>
        public void Follow(PortFeedStore store)
        {
            _store = store;
            if (_trade.HasPassage) ForgetPick();
            float now = TacSim.Time.unscaledTime;
            foreach (var asked in _asked)
            {
                bool wanted = !_trade.HasActiveVoyage && !string.IsNullOrEmpty(_trade.ShipHullId) && now - asked.ReadAt < ForgetAfterSecs;
                asked.Pane.Follow(wanted, store, asked.Params);
            }
            _asked.RemoveAll(asked => now - asked.ReadAt >= ForgetAfterSecs);
        }

        /// <summary>
        /// Whether an answer has come since the last call, or the player has picked another voyage on the sailing desk, so that the
        /// windows draw again. The answer for what is picked can be here already.
        /// </summary>
        public bool TakeNews()
        {
            foreach (var asked in _asked) Read(asked);
            bool news = _news || _drawnAt != OfTheDesk;
            _news = false;
            _drawnAt = OfTheDesk;
            return news;
        }

        /// <summary>What every card says of the fuel while she is on a voyage: it is taken out of the tank when she is cleared.</summary>
        public const string FuelIsSpent = "Fuel for this trip is already spent.";

        /// <summary>
        /// The voyage as the server has it for her now. To the port that the sailing desk is on it has the arrival and the way that
        /// are picked there, so that every card says the same of it. A ship on a voyage is short of nothing.
        /// </summary>
        public TacSimPassage To(string port)
        {
            if (string.IsNullOrWhiteSpace(port)) return new TacSimPassage();
            if (_trade.HasPassage) return new TacSimPassage { Tag = "[IN TRANSIT]", Reason = $"{_trade.VoyageLine}. {FuelIsSpent}", TankShortT = 0, StoresShortDays = 0 };
            string at = port.Trim().ToLowerInvariant();
            var (via, throttle, arrive) = Picked(at);
            return View(at, via, throttle, arrive).Passage;
        }

        /// <summary>
        /// The passage of a departure that has picks of its own, such as one under "To file". With the picks of the sailing desk it is that of
        /// <see cref="To"/>. Null for a place that this port does not clear her for: the server would only refuse the question.
        /// </summary>
        internal TacSimPassage For(TacSimDeparting voyage) =>
            voyage == null || _trade.HasPassage || !CanClearFor(voyage.To) ? null : View(voyage.To, voyage.Via, voyage.Throttle, voyage.Arrive, voyage.FuelT).Passage;

        /// <summary>
        /// The line of figures under the question before <paramref name="voyage"/>, or nothing. A departure for the plan has them
        /// only when it is the next one, since those of this berth would be of another leg. Reading it also asks for it.
        /// </summary>
        /// <param name="leavesAtOnce"><see cref="TacSim.UI.TacSimSailingPlan.LeavesAtOnce"/> of the filed plan.</param>
        internal string Leaving(TacSimDeparting voyage, bool? leavesAtOnce)
        {
            if (voyage == null || _trade.HasPassage || (voyage.Filed && leavesAtOnce == null)) return string.Empty;
            bool atOnce = !voyage.Filed || (voyage.First && leavesAtOnce == true);
            return $"{View(voyage.To, voyage.Via, voyage.Throttle, voyage.Arrive, voyage.FuelT).Passage.LeavingWords(TacSimOwnTime.Now, voyage.HasHour, atOnce)} {_trade.RigWarning(voyage.To)}".Trim();
        }

        /// <summary>The command for the voyage that <see cref="To"/> tells of. A window without a ship has none picked.</summary>
        public static string Command(TacSimTradeAndShipState trade, string verb, string port) => trade?.Passages.Command(verb, port) ?? $"{verb} {port}";

        /// <summary>The command for the voyage that <see cref="To"/> tells of.</summary>
        public string Command(string verb, string port)
        {
            var (via, throttle, arrive) = Picked(port);
            string line = TacSimTradeAndShipState.FormatCorridorSailCommand(verb, port, via, throttle, arrive);
            // For an hour of the clock that is far off the server asks once more, and its question ends with this word. It changes nothing when
            // the server does not ask, so the client needs no border of its own. A span is never asked about, and no order takes the word.
            return verb == "+ship/undock" && arrive?.IndexOf(':') > 0 ? $"{line} go" : line;
        }

        private (string Via, int Throttle, string Arrive) Picked(string port)
        {
            if (Arrive == null && Throttle >= 1000 && string.IsNullOrEmpty(_trade.PreferredVia)) return (null, 1000, null);
            string desk = Next(_trade.SelectedDestinationPort);
            return string.Equals(desk, port.Trim(), StringComparison.OrdinalIgnoreCase) ? (Via(desk), Throttle, Arrive) : (null, 1000, null);
        }

        /// <summary>What the player has picked on the sailing desk for the voyage to this port, which <see cref="To"/> and <see cref="Command(string, string)"/> count in. Null when it is the soonest arrival, at full thrust, by the fastest way.</summary>
        internal (string Arrive, string Via, int Throttle)? PickedFor(string port)
        {
            if (string.IsNullOrWhiteSpace(port)) return null;
            var (via, throttle, arrive) = Picked(port);
            return arrive == null && string.IsNullOrEmpty(via) && throttle >= 1000 ? ((string, string, int)?)null : (arrive, via, throttle);
        }

        /// <summary>The ports that she can clear for, or null while nobody has said.</summary>
        public List<TacSimDestination> Ports => View(null).Ports;

        /// <summary>Why the ship can clear for no port now, in the words of the server, such as for a passenger. Null when there is one.</summary>
        internal string WhyNoPlaces => View(null) is { } all && !(all.Ports?.Count > 0) && all.Passage.Reason.Length > 0 ? all.Passage.Reason : null;
        /// <summary>What became of the question for them. An answer can also say that there is none.</summary>
        internal PortSectionState PlacesState => View(null).Passage.State;

        /// <summary>The market where she lies, or null while nobody has said, and at sea.</summary>
        public string From => View(null).From;
        /// <summary>What that place is, or null.</summary>
        public TacSimPlaceAbout FromAbout => View(null).FromAbout;

        public bool CanClearFor(string port) => Ports?.Exists(at => string.Equals(at.Venue, port, StringComparison.OrdinalIgnoreCase)) ?? false;

        /// <summary>
        /// The first of these that she can clear for, else the only port that she can clear for when there is just one. Null for several, since
        /// nobody picked one of them, and while nobody has said.
        /// </summary>
        public string Next(params string[] wanted)
        {
            var ports = Ports;
            foreach (string port in wanted)
            {
                var found = ports?.Find(at => string.Equals(at.Venue, port?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (found != null) return found.Venue;
            }
            return ports?.Count == 1 ? ports[0].Venue : null;
        }

        /// <summary>Where she is bound: the quest's port, or the one picked, or the only one. Null when nobody picked one.</summary>
        public string Bound(string questPort) =>
            !string.IsNullOrEmpty(questPort) && !string.Equals(questPort, From, StringComparison.OrdinalIgnoreCase)
                ? questPort
                : Next(_trade.SelectedDestinationPort);

        /// <summary>The way that the player picked for the voyage to this port, or null for the fastest.</summary>
        public string Via(string port) =>
            Ports?.Find(at => at.Venue == port)?.Via.Find(way => way.Id == _trade.PreferredVia).Id;

        /// <summary>Asks again for what is on the screen: before a press, when nothing tells that the sky has moved.</summary>
        public void Refresh() => _store?.Refresh(PortFeedStore.PassageFeed, PortFeedStore.WholeFrame);

        private Asked View(string to, string via = null, int throttle = 1000, string arrive = null, int? fuelT = null)
        {
            string key = $"{to} {via} {throttle} {arrive} {fuelT}";
            var asked = _asked.Find(held => held.Key == key);
            if (asked == null)
            {
                if (_asked.Count > MostShown)
                {
                    // The list of ports has no limit and is read by every window.
                    var oldest = _asked.Where(held => held.Params.ContainsKey("to")).OrderBy(held => held.ReadAt).First();
                    oldest.Pane.Close();
                    _asked.Remove(oldest);
                }
                var query = JsonNode.NewObject();
                if (to != null) query["to"] = JsonNode.FromString(to);
                if (!string.IsNullOrEmpty(via)) query["via"] = JsonNode.FromString(via);
                if (throttle < 1000) query["throttle"] = JsonNode.FromLong(throttle);
                if (!string.IsNullOrEmpty(arrive)) query["arrive"] = JsonNode.FromString(arrive);
                if (fuelT.HasValue) query["fuel"] = JsonNode.FromLong(fuelT.Value);
                _asked.Add(asked = new Asked { Key = key, Params = query });
            }
            asked.ReadAt = TacSim.Time.unscaledTime;
            Read(asked);
            return asked;
        }

        private void Read(Asked asked)
        {
            var made = AnswersForTests?.Invoke(_trade, asked.Params);
            var view = made != null ? new PortSectionView(PortSectionState.Data, made, made) : asked.Pane.View(PortFeedStore.WholeFrame);
            if (ReferenceEquals(view, asked.View)) return;
            asked.View = view;
            asked.Passage = TacSimPassage.Read(view);
            bool known = view.State == PortSectionState.Data;
            asked.Ports = known ? TacSimPassage.Ports(view.Frame) : null;
            string from = known ? view.Frame["from"].Str("venue") : null;
            asked.From = string.IsNullOrEmpty(from) ? null : from;
            asked.FromAbout = known ? TacSimPlaceAbout.Of(view.Frame["from"]) : null;
            _news = true;
        }
    }
}
