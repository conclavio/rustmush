using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>Why the plan goes no further, from `hold` of the filed plan.</summary>
    public sealed class TacSimPlanHold
    {
        /// <summary>The order that holds it, or null when the server did not say.</summary>
        public int? StepId;
        public string Reason = string.Empty;
        /// <summary>The order tries again by itself, and the plan runs on then. Otherwise the plan waits for the player.</summary>
        public bool Retries;
    }

    /// <summary>One step of the filed sailing plan. Plain text.</summary>
    public sealed class TacSimSailingStep
    {
        /// <summary>The number that never changes, or null when the server did not say.</summary>
        public int? Id;
        /// <summary>The plan stops at it.</summary>
        public bool IsHeld;
        /// <summary>It is being carried out now, and nobody can change it.</summary>
        public bool IsAtCounter;
        /// <summary>`4. depart for Ceres Freeport now`.</summary>
        public string Head = string.Empty;
        /// <summary>`depart for Ceres Freeport now`, without its number.</summary>
        internal string Summary = string.Empty;
        /// <summary>The word of `+ship/orders`, such as "next" or "at the counter".</summary>
        public string State = string.Empty;
        public string Where = string.Empty;
        /// <summary>Why it has not run yet.</summary>
        public string Why = string.Empty;
        /// <summary>The same in the words of the tab Sailing plan, without the line of the server, which stands over the whole plan there.</summary>
        internal string Waits = string.Empty;
        /// <summary>What a buy or a sale would do as things stand, or nothing.</summary>
        public string Forecast = string.Empty;
        /// <summary>Up, Down, Skip and Strike.</summary>
        internal readonly List<TacSimAct> Acts = new List<TacSimAct>();
        internal JsonNode What = JsonNode.Null;
        /// <summary>The market where it runs, or null while nobody can say.</summary>
        internal string Venue;
        /// <summary>The server's figures for it, or null.</summary>
        internal PricedUnits? Told;
    }

    /// <summary>
    /// The sailing plan of the ship that the player commands (doc 53 unit CL.33), from `port.fleet` `hulls`. The server says
    /// where each step runs, what the plan waits for and what a player may do, and this only puts it into words. Its twins
    /// are the web's `sailingPlan.ts` and the terminal's `sailing_plan.rs`, and `fixtures/sailing_plan.json` has the same
    /// words for all three.
    /// </summary>
    public sealed class TacSimSailingPlan
    {
        public const string Feed = "port.fleet";
        private const string Unknown = TacSimFeedWords.Unknown;

        /// <summary>The ship that it is for, also when it has none, or null while nobody has said.</summary>
        public string HullId;
        /// <summary>Its own name, or null.</summary>
        internal string HullName;
        /// <summary>It goes up by one with each change that a player makes. Null without a plan, and while nobody has said.</summary>
        public long? Rev;
        /// <summary>The number that the next new order gets, or null without a plan.</summary>
        public int? NextStepId;
        /// <summary>Whether the player may file purchases and sales for the ship, or null when the server did not say.</summary>
        public bool? MayTradeHold;
        /// <summary>What holds it, or null.</summary>
        public TacSimPlanHold Hold;
        /// <summary>The first `stop` that is still ahead: the plan pauses there. Null without one.</summary>
        public TacSimSailingStep StopStep => Steps.Find(step => step.What.Str("kind") == "stop");
        public string Title = string.Empty;
        /// <summary>`running`, `paused`, `held`, or nothing without a plan.</summary>
        public string State = string.Empty;
        public string NextDue = string.Empty;
        public readonly List<TacSimSailingStep> Steps = new List<TacSimSailingStep>();
        /// <summary>Pause or Resume, and Clear. None without a plan.</summary>
        internal readonly List<TacSimAct> Acts = new List<TacSimAct>();
        /// <summary>How many steps still fit, or null when the server did not say.</summary>
        public int? Free;
        /// <summary>How many orders it has, and how many of them are not over, or null when the server did not say.</summary>
        internal int? Total, Unfinished;
        /// <summary>The port of its first open departure, by the server's name for it, or nothing.</summary>
        internal string DepartsFor = string.Empty;
        /// <summary>Why it is held, or nothing.</summary>
        internal string HeldBecause = string.Empty;
        /// <summary>Why the plan does not go on, or null. A hold that ends by itself is told in the same place, and only the other one is red.</summary>
        internal (string Why, TacSimKitLine.Tone Tone)? StandsStill
        {
            get
            {
                bool retries = Hold != null && Hold.Retries && State != "held";
                string why = HeldBecause.Length > 0 ? HeldBecause : retries ? Hold.Reason : null;
                return string.IsNullOrEmpty(why) ? ((string, TacSimKitLine.Tone)?)null : (why, retries ? TacSimKitLine.Tone.Reason : TacSimKitLine.Tone.Refused);
            }
        }
        /// <summary>Whether there is a plan is not known, or its record cannot be read. <see cref="Title"/> says it.</summary>
        internal bool IsUnread;
        /// <summary>In how many seconds after the answer the forecasts can be asked for again, or null.</summary>
        public long? ForecastsInSecs;
        /// <summary>Whether a new step can be filed.</summary>
        private PortGateButton _file;
        /// <summary>It may lack what was filed since.</summary>
        private bool _old;

        /// <summary>What the section says of the plan. Before there is an answer, nothing can be filed.</summary>
        internal static TacSimSailingPlan Read(PortSectionView view)
        {
            var plan = new TacSimSailingPlan { _old = view.Old };
            if (view.State != PortSectionState.Data) return plan;
            var rows = view.Data["rows"].AsArray();
            var ship = rows?.FirstOrDefault(row => row.Bool("is_commanded"));
            if (ship == null)
            {
                plan.Title = rows == null ? "Your ships are unknown." : Said(view.Frame, "no_ship_text", "You command no ship.");
                plan.IsUnread = rows == null;
                return plan;
            }
            plan.HullId = ship.Str("hull_id");
            plan.MayTradeHold = ship["may_trade_hold"].Kind == JsonKind.Bool ? ship.Bool("may_trade_hold") : (bool?)null;
            string name = Said(ship, "hull_name");
            plan.HullName = ship.Str("hull_name");
            plan._file = PortGateButton.From(ship, "can_order");
            var filed = ship["orders_plan"];
            if (!ship.ContainsKey("orders_plan"))
            {
                plan.Title = $"Whether a sailing plan is filed for the {name} is unknown.";
                plan.IsUnread = true;
                return plan;
            }
            if (filed.IsNull)
            {
                plan.Title = $"You have filed no sailing plan for the {name}.";
                plan.Free = Ref.Constant("max_sailing_orders");
                return plan;
            }
            if (filed.Bool("record_unreadable"))
            {
                plan.Title = $"The sailing plan of the {name} cannot be read.";
                plan.IsUnread = true;
                return plan;
            }
            plan.ReadFiled(filed, name, view.Frame["now_utc"]);
            // Its lines were written at the hour of the answer.
            long now = view.Frame.Long("now_utc", 0);
            plan.NextDue = TacSimOwnTime.Said(plan.NextDue, now);
            plan.HeldBecause = TacSimOwnTime.Said(plan.HeldBecause, now);
            if (plan.Hold != null) plan.Hold.Reason = TacSimOwnTime.Said(plan.Hold.Reason, now);
            foreach (var step in plan.Steps)
            {
                step.Head = TacSimOwnTime.Said(step.Head, now);
                step.Summary = TacSimOwnTime.Said(step.Summary, now);
                step.Why = TacSimOwnTime.Said(step.Why, now);
                foreach (var act in step.Acts) act.Names = act.Names == null ? null : TacSimOwnTime.Said(act.Names, now);
            }
            return plan;
        }

        private void ReadFiled(JsonNode filed, string name, JsonNode now)
        {
            State = Said(filed, "state");
            (Rev, NextStepId) = (Number(filed, "rev"), (int?)Number(filed, "next_step_id"));
            var hold = filed["hold"];
            if (hold.IsObject) Hold = new TacSimPlanHold { StepId = (int?)Number(hold, "step_id"), Reason = Said(hold, "reason"), Retries = hold.Bool("retry") };
            long? most = Number(filed, "max_step_count"), left = Number(filed, "unfinished_step_count"), all = Number(filed, "total_step_count");
            string steps = $"{left?.ToString() ?? Unknown} of {most?.ToString() ?? Unknown} steps{(all > left ? $", {all - left} finished" : string.Empty)}";
            Title = $"Sailing plan of the {name}, revision {Said(filed, "rev")}: {State}. {steps}.";
            NextDue = $"Next due: {Said(filed["next_due"], "text")}";
            Acts.Add(State == "running"
                ? Act("Pause", PortGateButton.From(filed, "can_pause"), "+ship/order pause")
                : Act("Resume", PortGateButton.From(filed, "can_resume"), "+ship/order resume"));
            Acts.Add(Act("Clear", _file, "+ship/order clear", $"strikes the whole sailing plan ({steps}, revision {Said(filed, "rev")})"));
            if (most.HasValue && left.HasValue) Free = (int)Math.Max(0L, most.Value - left.Value);
            (Total, Unfinished) = ((int?)all, (int?)left);
            if (State == "held") HeldBecause = Said(filed["hold"], "reason");
            if (Number(filed, "forecasts_from_utc") is long from && now.IsNumber) ForecastsInSecs = Math.Max(1L, from - now.AsLong());
            var rows = TacSimFeedWords.Rows(filed["steps"]);
            for (int i = 0; i < rows.Count; i++)
                Steps.Add(ReadStep(filed, rows, i, now));
            DepartsFor = Steps.Find(step => step.What.Str("kind") == "depart")?.What["to"].Str("port_name") ?? string.Empty;
        }

        /// <summary>
        /// Whether a new departure on it would leave this berth at once. False when the plan stands still or has another order
        /// first. Null when it would begin at another berth, or when nobody can say.
        /// </summary>
        internal bool? LeavesAtOnce =>
            _old || !Free.HasValue || Steps.Exists(step => step.What.Str("kind") == "depart") ? (bool?)null
            : Steps.Count == 0 && (State.Length == 0 || State == "running");

        /// <summary>What a move does that puts <paramref name="row"/> first, or nothing when it is no departure.</summary>
        private static string LeavesFirst(JsonNode row) =>
            row["what"].Str("kind") == "depart" ? $"puts \"{Said(row, "summary", Unknown)}\" first, and the ship leaves when it is due" : null;

        private static TacSimSailingStep ReadStep(JsonNode filed, List<JsonNode> rows, int at, JsonNode now)
        {
            var row = rows[at];
            JsonNode before = at > 0 ? rows[at - 1] : null, after = at + 1 < rows.Count ? rows[at + 1] : null;
            string id = Said(row, "id"), summary = Said(row, "summary", Unknown), state = Said(row, "state");
            var next = filed["next_due"];
            bool isNext = row["id"].IsNumber && next["step_id"].IsNumber && row.Long("id") == next.Long("step_id");
            var forecast = row["forecast"];
            var step = new TacSimSailingStep
            {
                Id = (int?)Number(row, "id"),
                IsHeld = state == "held",
                IsAtCounter = state == "inflight",
                Head = $"{id}. {summary}",
                Summary = summary,
                State = isNext && state == "pending" ? "next" : state == "inflight" ? "at the counter" : state,
                Where = row.ContainsKey("port_name") ? $"at {Said(row, "port_name", "a port that nobody can name yet")}" : "its port is unknown",
                Why = isNext ? WhyNext(filed["hold"], next, now) : $"waits for order {(before != null ? Said(before, "id") : Said(next, "step_id", Unknown))}",
                Waits = WaitsWords(filed, rows, at, isNext, now),
                Forecast = ForecastWords(row),
                What = row["what"],
                Venue = row["venue"].IsNull ? null : row.Str("venue"),
                Told = forecast["units"].IsNumber ? new PricedUnits(Number(forecast, "unit_price_minor") ?? 0L, (int)forecast.Long("units")) : (PricedUnits?)null
            };
            var move = PortGateButton.From(row, "can_move");
            // Only a move that puts a departure first asks.
            step.Acts.Add(Act("Up", move, MoveTo(row, before), at == 1 ? LeavesFirst(row) : null));
            step.Acts.Add(Act("Down", move, MoveTo(row, after), at == 0 && after != null ? LeavesFirst(after) : null));
            step.Acts.Add(Act("Skip", PortGateButton.From(row, "can_skip"), $"+ship/order skip {id}"));
            step.Acts.Add(Act("Strike", PortGateButton.From(row, "can_strike"), $"+ship/order del {id}", $"strikes \"{summary}\""));
            return step;
        }

        private static string WaitsWords(JsonNode filed, List<JsonNode> rows, int at, bool isNext, JsonNode now)
        {
            var (next, what) = (filed["next_due"], rows[at]["what"]);
            bool hasHour = what.Str("kind") == "depart" && (what.Str("when") == "at" || what.Str("when") == "daily");
            if (!isNext)
            {
                if (at > 0 && rows[at - 1]["what"].Str("kind") == "stop") return "waits for Resume after the stop";
                return $"waits for order {(at > 0 ? Said(rows[at - 1], "id") : Said(next, "step_id", Unknown))}{(hasHour ? ", and for its hour of departure" : string.Empty)}";
            }
            if (next.Str("state") == "held") return "held";
            if (next.Str("state") != "paused" && next.Str("state") != "inflight" && filed["hold"].Bool("retry")) return "tries again by itself";
            if (next.Str("state") == "waiting" && next.Str("waits_for") == "parking") return "waits until the rigs are parked";
            if (next.Str("state") == "waiting" && next.Str("waits_for") == "docking") return $"waits until the ship docks{(next["due_utc"].IsNumber ? ", and for its hour of departure" : string.Empty)}";
            return WhyNext(filed["hold"], next, now);
        }

        /// <summary>To the place of the step beside it. A finished step between the two is not on the list.</summary>
        private static string MoveTo(JsonNode row, JsonNode beside)
        {
            long? place = beside == null ? null : Number(beside, "position"), first = Number(row, "move_min"), last = Number(row, "move_max");
            return place >= first && place <= last ? $"+ship/order move {Said(row, "id")}={place}" : null;
        }

        /// <summary>What the step waits for that the plan does next.</summary>
        private static string WhyNext(JsonNode hold, JsonNode next, JsonNode now)
        {
            string state = next.Str("state");
            switch (state)
            {
                case "held": return $"held: {Said(hold, "reason")}";
                case "paused": return "waits while the plan is paused";
                case "inflight": return "is being carried out";
            }
            if (hold.Bool("retry")) return $"tries again by itself: {Said(hold, "reason")}";
            long? due = Number(next, "due_utc");
            switch (state)
            {
                case "next_tick": return "runs on the next tick";
                case "scheduled": return now.IsNumber && due <= now.AsLong() ? "leaves on the next tick" : "waits for its hour of departure";
                case "waiting" when next.Str("waits_for") == "parking": return "waits until her rigs are parked";
                case "waiting" when next.Str("waits_for") == "docking":
                    return $"waits until she docks{(due.HasValue ? ", and for its hour of departure" : string.Empty)}";
                default: return $"waits for: {Unknown}";
            }
        }

        /// <summary>What `+ship/plan` says that a buy or a sale would do now.</summary>
        internal static string ForecastWords(JsonNode row)
        {
            var it = row["forecast"];
            if (row.ContainsKey("forecast") && it.IsNull) return string.Empty;
            if (!it.ContainsKey("units")) return $"As things stand: {Unknown}";
            string cut = Said(it, "cut_by_text");
            // Why the step is not carried out. Otherwise it names what runs short.
            if (cut.StartsWith("it would ", StringComparison.Ordinal)) return $"As things stand, {cut}";
            bool sells = row["what"].Str("kind") == "sell";
            string traded = it.ContainsKey("unit_price_text") && it["unit_price_text"].IsNull
                ? "nothing"
                : $"{Said(it, "units")} at {Said(it, "unit_price_text")} each {(sells ? "to" : "from")} {Said(it, "vendor_name", Unknown)}";
            return $"As things stand, it would {(sells ? "sell" : "buy")} {traded}{(cut.Length > 0 ? $", cut by {cut}" : string.Empty)}.";
        }

        /// <summary>Why <paramref name="count"/> more steps cannot be filed now, or null when they can. Plain text.</summary>
        public string WhyNotFiled(int count) => WhyNotFiled(count, 0);

        /// <param name="ahead">How many new orders go in before them.</param>
        internal string WhyNotFiled(int count, int ahead)
        {
            if (!Free.HasValue)
            {
                if (State.Length > 0) return "How many more steps fit into the sailing plan is unknown.";
                return Title.Length > 0 ? Title : NotRead;
            }
            if (!_file.Interactable) return _file.Reason ?? Unknown;
            int free = Math.Max(0, Free.Value - ahead);
            return free < count ? $"The sailing plan has room for {free} more, and this needs {count}." : null;
        }

        internal const string NotRead = "The sailing plan was not read yet.";
        /// <summary>Nobody has said yet what is filed.</summary>
        internal bool IsNotReadYet => !Free.HasValue && State.Length == 0 && Title.Length == 0;

        /// <summary>
        /// The ports that a departure can be filed for: those that she can clear for now, and every port once she leaves from
        /// another one first. The server checks the route from there.
        /// </summary>
        public List<(string Venue, string Name)> DepartPorts(bool underWay, IEnumerable<TacSimDestination> clears)
        {
            var ports = (clears ?? Enumerable.Empty<TacSimDestination>()).Select(port => (port.Venue, port.Name)).ToList();
            if (underWay || Steps.Exists(step => step.What.Str("kind") == "depart"))
                ports.AddRange(Ref.PortIds.Where(id => !ports.Exists(port => port.Venue == id)).Select(id => (id, Ref.PortName(id))).ToList());
            return ports;
        }

        /// <summary>The market where the plan leaves her, or <paramref name="here"/>.</summary>
        public string EndsAt(string here)
        {
            var last = Steps.LastOrDefault(step => step.What.Str("kind") == "depart");
            return TacSimTradeAndShipState.ResolveCanonicalVenuePortId(last?.What["to"].Str("venue") ?? here);
        }

        /// <summary>The plan and its first steps, a line for each, for a window that only shows them. Plain text.</summary>
        public IEnumerable<string> Lines(int steps) => new[] { Title.Length > 0 ? Title : NotRead }
            .Concat(Steps.Take(steps).Select(step => $"{step.Head} [{step.State}] {step.Where}"));

        private static TacSimAct Act(string label, PortGateButton gate, string command, string names = null) =>
            new TacSimAct { Label = label, Offered = gate.Offered, Reason = gate.Reason, Command = gate.Interactable ? command : null, Names = names };

        /// <summary>A value in words: <paramref name="none"/> for null and an empty text, and "unknown" for a field that is not there.</summary>
        private static string Said(JsonNode row, string key, string none = "")
        {
            if (!row.ContainsKey(key)) return Unknown;
            string text = row[key].IsNull ? string.Empty : row[key].AsString(Unknown);
            return text.Length > 0 ? text : none;
        }

        private static long? Number(JsonNode row, string key) => row[key].IsNumber ? row.Long(key) : (long?)null;
    }
}
