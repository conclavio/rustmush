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
            return new TacSimDeparting
            {
                To = to,
                Via = After("via="),
                Throttle = int.TryParse(After("throttle="), NumberStyles.None, CultureInfo.InvariantCulture, out int throttle) ? throttle : 1000,
                HasHour = !string.IsNullOrEmpty(After("at=")),
                Filed = filed
            };
        }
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
        /// <summary>Why she cannot leave, in the server's words.</summary>
        public string Reason = string.Empty;
        /// <summary>The throttle at which what is aboard is enough, or nothing.</summary>
        public string Advice = string.Empty;
        public int? ThrottleThatFits;
        /// <summary>Whether `+ship/undock` takes her now. Null is unknown.</summary>
        public bool? CanDepart;
        /// <summary>The figures, or null where the server gave none. What is needed has the leg home from a mining site in it.</summary>
        public int? TankT, TankNeededT, TankShortT, StoresDays, StoresNeededDays, StoresShortDays;
        /// <summary>The leg itself, for its cost and its length.</summary>
        public int? BurnT, CrewDays;
        /// <summary>All that she carries now, the fuel too.</summary>
        public int? PayloadKg;
        public long? IcSecs;
        public string DutyText = string.Empty;
        public string ToName = string.Empty;

        public bool IsShort => TankShortT > 0 || StoresShortDays > 0;
        /// <summary>
        /// The need is the burn at the load that she has now. The fuel that is still to be bought makes her heavier, so that much is
        /// too little once it is aboard. A server that counts it gives a need above that burn.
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
        /// can change her load. Nothing while the port or the time is unknown, and the question never waits for it.
        /// </summary>
        public string LeavingWords(DateTime nowUtc, bool hasHour, bool atOnce)
        {
            if (ToName.Length == 0 || Time.Length == 0) return string.Empty;
            var there = nowUtc.AddSeconds(IcSecs.Value / (double)TacSim.UI.TacSimVoidOffer.IcRate);
            int days = (there.Date - nowUtc.Date).Days;
            string day = days <= 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days";
            var takes = new List<string>();
            if (BurnT.HasValue && TankT.HasValue) takes.Add($"{BurnT} of {TankT} t of fuel");
            if (CrewDays.HasValue && StoresDays.HasValue) takes.Add($"{CrewDays} of {StoresDays} d of provisions");
            return $"{(atOnce ? string.Empty : "At her load now: ")}{ToName}: {Time}" +
                   (hasHour || !atOnce ? "." : $", there about {there.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC {day}.") +
                   (takes.Count > 0 ? $" Takes {string.Join(" and ", takes)}." : string.Empty) +
                   (DutyText.Length > 0 ? $" Duty about {DutyText}." : string.Empty);
        }

        internal static TacSimPassage Read(PortSectionView view)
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
            if (row.IsNull) return new TacSimPassage { Tag = "[NO PASSAGE]", Reason = frame.Str("refused_text") ?? string.Empty };
            var it = new TacSimPassage
            {
                TankT = Number(row, "tank_t"),
                TankNeededT = Number(row, "tank_needed_t"),
                TankShortT = Number(row, "tank_short_t"),
                StoresDays = Number(row, "stores_crew_days"),
                StoresNeededDays = Number(row, "stores_needed_crew_days"),
                StoresShortDays = Number(row, "stores_short_crew_days"),
                BurnT = Number(row, "burn_t"),
                PayloadKg = Number(row, "payload_kg"),
                CrewDays = Number(row, "crew_days"),
                CanDepart = row.ContainsKey("can_depart") && !row["can_depart"].IsNull ? row.Bool("can_depart") : (bool?)null,
                DutyText = row.Str("duty_estimate_text") ?? string.Empty,
                ToName = row["to"].Str("port_name") ?? string.Empty
            };
            it.LeavesOutFuelToBuy = it.TankShortT > 0 && it.TankNeededT <= it.BurnT + (Number(row["home_leg"], "burn_t") ?? 0);
            if (it.CanDepart != true) it.Reason = Text(row, "plan_blocked_text") ?? Text(row, "depart_blocked_text") ?? string.Empty;
            it.Tag = TagOf(it);
            if (it.TankNeededT.HasValue || it.StoresNeededDays.HasValue)
                it.Supplies = $"Fuel {Supply(it.TankT, it.TankNeededT, it.TankShortT, "t")} · Provisions {Supply(it.StoresDays, it.StoresNeededDays, it.StoresShortDays, "d")}";
            if (row["total_ic_secs"].IsNumber)
            {
                long secs = row.Long("total_ic_secs");
                it.IcSecs = secs;
                it.Time = $"{(secs / 86_400.0).ToString("0.0", CultureInfo.InvariantCulture)} IC days, {TacSimTradeAndShipState.FormatRealTransitDuration(secs)}";
            }
            var fits = row["throttle_that_fits"];
            it.ThrottleThatFits = Number(fits, "throttle_permille");
            // The line with which `+ship/undock` refuses for want of fuel names the throttle too.
            if (it.ThrottleThatFits.HasValue && it.Reason.IndexOf("Throttle:", StringComparison.Ordinal) < 0)
                it.Advice = $"At throttle {it.ThrottleThatFits} what is aboard is enough: {Number(fits, "burn_t")} t of fuel and {Number(fits, "crew_days")} d of provisions.";
            return it;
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
        }

        private readonly TacSimTradeAndShipState _trade;
        private readonly List<Asked> _asked = new List<Asked>();
        private PortFeedStore _store;
        private bool _news;
        /// <summary>Answers in place of a server, for tests of a window without one: the ship, the request, and the answer or null.</summary>
        internal static Func<TacSimTradeAndShipState, JsonNode, JsonNode> AnswersForTests;

        /// <summary>From 250 to 1000. The player picks it on the sailing desk, and it holds for the voyage that is planned there.</summary>
        public int Throttle = 1000;

        private (int, string, string) _drawnAt;

        internal TacSimPassages(TacSimTradeAndShipState trade)
        {
            _trade = trade;
            _drawnAt = OfTheDesk;
        }

        private (int, string, string) OfTheDesk => (Throttle, _trade.PreferredVia, _trade.SelectedDestinationPort);

        /// <summary>It may run in every frame. The passage of a ship that has left is no news, so nobody asks for it.</summary>
        public void Follow(PortFeedStore store)
        {
            _store = store;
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
        /// The voyage as the server has it for her now. To the port that the sailing desk is on it goes at the throttle and by the
        /// way that are picked there, so that every card says the same of it. A ship on a voyage is short of nothing.
        /// </summary>
        public TacSimPassage To(string port)
        {
            if (string.IsNullOrWhiteSpace(port)) return new TacSimPassage();
            if (_trade.HasPassage) return new TacSimPassage { Tag = "[IN TRANSIT]", Reason = $"{_trade.VoyageLine}. {FuelIsSpent}", TankShortT = 0, StoresShortDays = 0 };
            string at = port.Trim().ToLowerInvariant();
            var (via, throttle) = Picked(at);
            return View(at, via, throttle).Passage;
        }

        /// <summary>The voyage at full throttle by the fastest way, as a trade run files it.</summary>
        internal TacSimPassage AtFullThrottle(string port) => View(port, null, 1000).Passage;

        /// <summary>
        /// The line of figures under the question before <paramref name="voyage"/>, or nothing. A departure for the plan has them
        /// only when it is the next one, since those of this berth would be of another leg. Reading it also asks for it.
        /// </summary>
        /// <param name="leavesAtOnce"><see cref="TacSim.UI.TacSimSailingPlan.LeavesAtOnce"/> of the filed plan.</param>
        internal string Leaving(TacSimDeparting voyage, bool? leavesAtOnce)
        {
            if (voyage == null || _trade.HasPassage || (voyage.Filed && leavesAtOnce == null)) return string.Empty;
            bool atOnce = !voyage.Filed || (voyage.First && leavesAtOnce == true);
            return $"{View(voyage.To, voyage.Via, voyage.Throttle).Passage.LeavingWords(DateTime.UtcNow, voyage.HasHour, atOnce)} {_trade.RigWarning(voyage.To)}".Trim();
        }

        /// <summary>The command for the voyage that <see cref="To"/> tells of. A window without a ship has none picked.</summary>
        public static string Command(TacSimTradeAndShipState trade, string verb, string port) => trade?.Passages.Command(verb, port) ?? $"{verb} {port}";

        /// <summary>The command for the voyage that <see cref="To"/> tells of.</summary>
        public string Command(string verb, string port)
        {
            var (via, throttle) = Picked(port);
            return TacSimTradeAndShipState.FormatCorridorSailCommand(verb, port, via, throttle);
        }

        private (string Via, int Throttle) Picked(string port)
        {
            if (Throttle >= 1000 && string.IsNullOrEmpty(_trade.PreferredVia)) return (null, 1000);
            string desk = Next(_trade.SelectedDestinationPort);
            return string.Equals(desk, port.Trim(), StringComparison.OrdinalIgnoreCase) ? (Via(desk), Throttle) : (null, 1000);
        }

        /// <summary>The ports that she can clear for, or null while nobody has said.</summary>
        public List<TacSimDestination> Ports => View(null, null, 1000).Ports;

        /// <summary>The market where she lies, or null while nobody has said, and at sea.</summary>
        public string From => View(null, null, 1000).From;

        public bool CanClearFor(string port) => Ports?.Exists(at => string.Equals(at.Venue, port, StringComparison.OrdinalIgnoreCase)) ?? false;

        /// <summary>The first of these that she can clear for, else the first port that she can clear for. Null while nobody has said.</summary>
        public string Next(params string[] wanted)
        {
            var ports = Ports;
            foreach (string port in wanted)
            {
                var found = ports?.Find(at => string.Equals(at.Venue, port?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (found != null) return found.Venue;
            }
            return ports?.FirstOrDefault()?.Venue;
        }

        /// <summary>Where she is bound: the quest's port, or the one picked, else the first that she can clear for.</summary>
        public string Bound(string questPort) =>
            !string.IsNullOrEmpty(questPort) && !string.Equals(questPort, From, StringComparison.OrdinalIgnoreCase)
                ? questPort
                : Next(_trade.SelectedDestinationPort);

        /// <summary>The way that the player picked for the voyage to this port, or null for the fastest.</summary>
        public string Via(string port) =>
            Ports?.Find(at => at.Venue == port)?.Via.Find(way => way.Id == _trade.PreferredVia).Id;

        /// <summary>Asks again for what is on the screen: before a press, when nothing tells that the sky has moved.</summary>
        public void Refresh() => _store?.Refresh(PortFeedStore.PassageFeed, PortFeedStore.WholeFrame);

        private Asked View(string to, string via, int throttle)
        {
            string key = $"{to} {via} {throttle}";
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
            _news = true;
        }
    }
}
