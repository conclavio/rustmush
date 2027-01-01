using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>A good that an order still lacks, and the next purchase of it.</summary>
    internal sealed class TacSimWorksLack
    {
        public string Good;
        /// <summary>As the server has it, such as `carbon ore, run-of-mine`, and without what follows the comma.</summary>
        public string Label, Short;
        /// <summary>`0 of 10 delivered`, and what a press on `Deliver` would bring of it, or null for nothing.</summary>
        public string Delivered, Brings;
        /// <summary>`10 t from Stickney Yards, 60 cr`, or null where nobody sells it to the player now.</summary>
        public string Offer;
        /// <summary>How long the offer stays for the player, or null.</summary>
        public string Held;
        /// <summary>`List it` or `Pay bill`. Null for an order of somebody else, and where nothing of the order is done here.</summary>
        public TacSimAct Buy;
        /// <summary>What the server refused the last time.</summary>
        public string Refused;
    }

    /// <summary>An order as every part of the tab shows it: in the list, in the strip and in the band of the quest. So one act has one id, one command and one state.</summary>
    internal sealed class TacSimWorksOrder
    {
        public JsonNode Row;
        public string Id, Name;
        /// <summary>`4 runs`, or null for a hull.</summary>
        public string Runs;
        /// <summary>`order 176 · 4 runs · Ceres Freeport`, and on a line of its own `fee 1,588 cr`.</summary>
        public string Details, Fee;
        public bool IsOfQuest;
        /// <summary>The player booked it, for themself or for an organization.</summary>
        public bool IsMine;
        /// <summary>It is done at the port where the player is.</summary>
        public bool IsHere;
        /// <summary>The work is over, and something waits to be collected.</summary>
        public bool IsToCollect;
        public TacSimWorksOrderState State;
        /// <summary>The words of the server on its state, whole, or null.</summary>
        public string Phase;
        /// <summary>What the client adds to them, a sentence each.</summary>
        public List<string> Notes = new List<string>();
        /// <summary>The goods that are missing still, in the order of the bill. Empty for an order that waits for none.</summary>
        public List<TacSimWorksLack> Lacks = new List<TacSimWorksLack>();
        /// <summary>Null where the act is not for this state, this player or this port.</summary>
        public TacSimAct Deliver, Collect, Cancel;
        /// <summary>What a press on `Deliver` brings, such as `32 t`, when that is one good. Null else.</summary>
        public string Brings;
        /// <summary>What the server refused the last time, at once or later.</summary>
        public string Refused;
        /// <summary>A figure in its words goes on by itself.</summary>
        public bool CountsDown;

        public IEnumerable<TacSimAct> Acts => new[] { Deliver, Collect, Cancel }.Where(act => act != null);
    }

    /// <summary>
    /// The orders at the works and the yard, out of what the feed says: what each is doing, what it lacks, and what the player can do about it. It draws
    /// nothing. Whether an act can go is what the server says. The one thing that the client works out is whether the hold has room for what was made:
    /// the server takes such an order, and gives the move up later.
    /// </summary>
    internal sealed class TacSimWorksOrders
    {
        /// <summary>The id of the act that collects every order that is ready.</summary>
        internal const string AllId = "orders:all";
        /// <summary>The most finished orders that the list shows.</summary>
        internal const int FinishedShown = 8;
        internal const string Settling = "The counter is still settling its last step.", Aboard = "You are aboard. Deliver and collect from the port.";
        internal const string FullHold = "No room in the hold", OfferOver = "the offer is over";

        private readonly TacSimWorksState _works;
        private readonly Func<MushQuestCheckpoint> _step;
        private readonly Func<bool> _isRunOut;
        /// <summary>When each running order is done, in real seconds of the client. A new answer never sets that back by the unit of work that is being done.</summary>
        private readonly Dictionary<string, float> _doneAt = new Dictionary<string, float>();

        /// <param name="step">The step of the tracked quest that waits for the works, or null.</param>
        /// <param name="isRunOut">A run of several acts is on its way, and the client sends nothing beside it.</param>
        internal TacSimWorksOrders(TacSimWorksState works, Func<MushQuestCheckpoint> step, Func<bool> isRunOut) => (_works, _step, _isRunOut) = (works, step, isRunOut);

        internal static string IdOf(string order, string act) => $"order:{order}:{act}";

        /// <summary>The open orders in the order of the server: those of the player first, and then the newest.</summary>
        internal List<TacSimWorksOrder> Open => Rows(isOpen: true);
        /// <summary>The finished ones, the newest first. The server has those of the player before those of the organizations.</summary>
        internal List<TacSimWorksOrder> Finished => Rows(isOpen: false).OrderByDescending(order => order.Row.Long("booked_ic")).ThenByDescending(order => order.Row.Long("id")).ToList();

        private List<TacSimWorksOrder> Rows(bool isOpen)
        {
            var ofQuest = OfTheQuest();
            return TacSimFeedWords.Rows(_works.Orders.Data).Where(row => TacSimWorksWords.IsOpen(row) == isOpen).Select(row => Of(row, ofQuest)).ToList();
        }

        /// <summary>The numbers of the orders that the step of the tracked quest waits for.</summary>
        private HashSet<string> OfTheQuest() => _step() is { } step && TacSimQuestProgress.OrdersFor(step, _works.Orders) is { } orders ? new HashSet<string>(orders.Select(order => Said(order, "id"))) : new HashSet<string>();

        // ---- One order --------------------------------------------------------------------------------------------------

        private TacSimWorksOrder Of(JsonNode row, HashSet<string> ofQuest)
        {
            string id = Said(row, "id"), phase = row.Str("phase", null);
            bool isOpen = TacSimWorksWords.IsOpen(row), isDark = Is(row, "record_unreadable", true) || string.IsNullOrEmpty(phase), isHull = row.Str("front") == TacSimWorksWords.YardFront;
            var order = new TacSimWorksOrder
            {
                Row = row, Id = id, Name = TacSimWorksWords.NameOf(row.Str("recipe")), IsOfQuest = isOpen && ofQuest.Contains(id), IsMine = !Is(row, "is_requester", false), IsHere = !Is(row, "at_current_port", false),
                IsToCollect = isOpen && !isDark && (phase is "delivered" or "canceled" or "failed"), Phase = row.Str("phase_text", null), Runs = isHull ? null : RunsOf(Number(row, "quantity")), CountsDown = isOpen && (phase == "running" || phase == "delivered"),
            };
            order.Details = string.Join(" · ", new[] { $"order {id}", order.Runs, PortOf(row) }.Where(part => !string.IsNullOrEmpty(part)));
            order.Fee = $"fee {(Number(row, "pinned_fee_minor") is { } fee ? TacSimKitWords.Credits(fee) : TacSimFeedWords.Unknown)}";
            order.State = TacSimWorksWords.StateOf(row, phase == "running" ? PassedOf(row, id) : _works.PassedIcSecs);
            Notes(order, row, isOpen && !isDark);
            order.Refused = _works.LateRefusal(id) ?? RefusedAtOnce(id);
            if (!isOpen || isDark) return order;
            order.Lacks = LacksOf(order, row);
            if (!order.IsHere) return order;

            string verb = $"+{(isHull ? TacSimWorksWords.YardFront : TacSimWorksWords.WorksFront)}";
            if (order.IsToCollect) order.Collect = CollectOf(row, $"{verb}/collect {id}", id, isHull && phase == "delivered");
            else
            {
                if (order.Lacks.Count > 0) order.Deliver = DeliverOf(order, row, $"{verb}/deliver {id}=all");
                if (order.IsMine) order.Cancel = CancelOf(row, $"{verb}/cancel {id}", id);
            }
            return order;
        }

        /// <summary>The line that came at once against an act of the order itself. That of a purchase stands under its good.</summary>
        private string RefusedAtOnce(string id) => new[] { "deliver", "collect", "cancel" }.Select(act => _works.Refusals.Of(IdOf(id, act))).FirstOrDefault(says => says != null);

        private static string RunsOf(long? runs) => runs is { } some ? $"{TacSimTradeWords.Count(some)} {(some == 1 ? "run" : "runs")}" : "an unknown number of runs";

        /// <summary>The port of an order, and the name of its works while nobody has said the port.</summary>
        private static string PortOf(JsonNode row) => row.Str("port_name", null) ?? Said(row, "facility_name", "another port");

        /// <summary>What stands under the words of the server, each only where it applies.</summary>
        private void Notes(TacSimWorksOrder order, JsonNode row, bool isOpen)
        {
            void Add(string says)
            {
                if (!string.IsNullOrEmpty(says)) order.Notes.Add(says);
            }
            Add(order.State.Line);
            if (!isOpen)
            {
                if (!TacSimWorksWords.IsOpen(row)) Add(WhoseWas(order, row));
                return;
            }
            // It counts while the order waits for its materials or a place, and no longer. With all of them there the works cancels it at its next step.
            if (Is(row, "fee_risen", true) && !order.IsToCollect)
                Add($"The fee is {(Number(row, "live_fee_minor") is { } fee ? TacSimKitWords.Credits(fee) : TacSimFeedWords.Unknown)} now. For that the order will be canceled{(row.Str("phase") == "supplied" ? null : " once it has its materials")}, and {(Number(row, "booking_minor") == 0 ? null : "the booking fee and ")}the materials come back.");
            if (Is(row, "settling", true)) Add(Settling);
            if (!order.IsMine) Add(WhoseWas(order, row));
            else if (HouseOf(row) is { } house) Add($"What it makes goes to {house}.");
            if (order.IsHere) return;
            var place = _works.Place;
            Add(place.Where == TacSimWorksWhere.Aboard && place.Name == row.Str("port_name", null) ? Aboard : $"It is at {PortOf(row)}, and what you do with it is done there.");
        }

        /// <summary>The organization that an order is for, or null.</summary>
        private static string HouseOf(JsonNode row) => row["beneficiary"].Str("kind") == "organization" ? Said(row["beneficiary"], "name") : null;

        /// <summary>
        /// Who booked an order, and for whom. Null for one of the player for themself. Only staff are told a name. Without one an order for an organization can
        /// be that of a colleague or of its yard agent, whom the player can have paid for it, so it says neither.
        /// </summary>
        private static string WhoseWas(TacSimWorksOrder order, JsonNode row)
        {
            string house = HouseOf(row);
            if (!order.IsMine && row["requester"].IsObject) return $"{Said(row["requester"], "name")} booked it{(house == null ? null : $" for {house}")}.";
            return house != null ? $"Booked for {house}." : order.IsMine ? null : "A colleague booked it.";
        }

        /// <summary>
        /// How much game time has passed for a running order since its last unit of work. The server counts whole units, so an answer that says the same as
        /// the last one does not begin the unit anew. Only when it is more than a unit behind, its place stood still, and it is counted from there.
        /// </summary>
        private double PassedOf(JsonNode row, string id)
        {
            if (!(Number(row, "total_units") is { } total) || !(Number(row, "progress_units") is { } done)) return 0d;
            double rate = TacSimIcRate.Now, unit = TacSimWorksWords.UnitSecs, whole = (total - done) * unit;
            float read = Time.unscaledTime - (float)(_works.PassedIcSecs / rate), ends = read + (float)(whole / rate);
            if (!_doneAt.TryGetValue(id, out float before) || ends < before || ends - before > unit / rate + 1f) _doneAt[id] = ends;
            return whole - (_doneAt[id] - Time.unscaledTime) * rate;
        }

        // ---- What it lacks ----------------------------------------------------------------------------------------------

        private List<TacSimWorksLack> LacksOf(TacSimWorksOrder order, JsonNode row)
        {
            if (order.IsToCollect) return new List<TacSimWorksLack>();
            return TacSimFeedWords.PlainRows(row["bill"]).Where(line => Number(line, "shortfall") != 0).Select(line =>
            {
                string good = Said(line, "good"), label = Said(line, "good_label", good), id = IdOf(order.Id, $"buy:{good}");
                var lack = new TacSimWorksLack
                {
                    Good = good, Label = label, Short = TacSimShops.ShortLabel(label), Delivered = $"{Said(line, "delivered", TacSimFeedWords.Unknown)} of {Said(line, "required", TacSimFeedWords.Unknown)} delivered",
                    Brings = order.IsHere && Number(line, "deliverable_units") is { } brings && brings > 0 ? $"{TacSimWorksWords.Amount(good, brings)} of it in your hold" : null,
                };
                if (!order.IsHere || !order.IsMine) return lack;
                lack.Refused = _works.Refusals.Of(id);
                BuyOf(lack, line["next_purchase"], PortGateButton.From(line, "can_buy"), $"+{(row.Str("front") == TacSimWorksWords.YardFront ? TacSimWorksWords.YardFront : TacSimWorksWords.WorksFront)}/buy {order.Id}={good}", id, order);
                return lack;
            }).ToList();
        }

        /// <summary>
        /// Both presses have the same line: the first one has the port list the good for the player alone, and the next one pays. Only the offer tells them
        /// apart, and what the second press says, so a press that waits on `List it` never pays.
        /// </summary>
        private void BuyOf(TacSimWorksLack lack, JsonNode next, PortGateButton gate, string command, string id, TacSimWorksOrder order)
        {
            long? total = Number(next, "total_minor"), each = Number(next, "unit_minor"), units = Number(next, "quantity");
            string offer = next.Str("offer", null), seller = Said(next, "seller_name", TacSimFeedWords.Unknown), amount = units is { } some ? TacSimWorksWords.Amount(lack.Good, some) : TacSimFeedWords.Unknown;
            string price = total is { } all ? TacSimKitWords.Credits(all) : null, one = each is { } unit ? $"{TacSimKitWords.Credits(unit)} each" : null;
            if (gate.Interactable && (price == null || one == null || units == null)) gate = gate.Off(NotSaidHowMuch);
            bool isListed = offer != "unlisted", isOver = false;
            if (next.IsObject)
            {
                lack.Offer = isListed ? $"{amount} from {seller} at {one ?? TacSimFeedWords.Unknown}" : $"{amount} from {seller}, {price ?? TacSimFeedWords.Unknown}";
                if (offer == "private" && Left(next) is { } left)
                {
                    isOver = left <= 0d;
                    lack.Held = isOver ? OfferOver : $"held for you, {(left < 60d ? "under 1 min" : $"{(long)Math.Floor(left / 60d)} min")} left";
                    order.CountsDown = true;
                }
            }
            string names = isListed ? $"buys {amount} of {lack.Short} from {seller} for {price}." : $"has {seller} list {amount} of {lack.Short} for you at {one}. The next press buys.";
            lack.Buy = TacSimAct.From(isListed ? "Pay bill" : "List it", gate, command, names);
            lack.Buy.Id = id;
            if (isListed && gate.Interactable) lack.Buy.Price = price;
            // The port has taken it back, and a press would list it once more in place of paying.
            if (isOver) lack.Buy.Command = null;
            Wait(lack.Buy);
        }

        /// <summary>The real seconds that a private offer still stands. It is one of the few times that the server counts on the clock of the wall.</summary>
        private double? Left(JsonNode next) => Number(next, "offer_expires_utc") is { } until && Number(_works.Orders.Frame, "now_utc") is { } now ? until - now - _works.PassedIcSecs / TacSimIcRate.Now : (double?)null;

        /// <summary>Whether an offer has lapsed that the last answer still has, so that the works has to be asked again.</summary>
        internal bool HasLapsed => TacSimFeedWords.Rows(_works.Orders.Data).Where(TacSimWorksWords.IsOpen).SelectMany(row => TacSimFeedWords.PlainRows(row["bill"])).Any(line => line["next_purchase"].Str("offer", null) == "private" && Left(line["next_purchase"]) <= 0d);

        // ---- What can be done with it -----------------------------------------------------------------------------------

        private TacSimAct DeliverOf(TacSimWorksOrder order, JsonNode row, string command)
        {
            var act = TacSimAct.From("Deliver", PortGateButton.From(row, "can_deliver"), command);
            (act.Id, act.GoesOnce) = (IdOf(order.Id, "deliver"), true);
            var brings = TacSimFeedWords.PlainRows(row["bill"]).Where(line => Number(line, "deliverable_units") > 0).ToList();
            if (brings.Count == 1) order.Brings = TacSimWorksWords.Amount(Said(brings[0], "good"), Number(brings[0], "deliverable_units").Value);
            Wait(act);
            return act;
        }

        private TacSimAct CollectOf(JsonNode row, string command, string id, bool isHull)
        {
            var act = TacSimAct.From(isHull ? "Commission" : "Collect", PortGateButton.From(row, "can_collect"), command);
            (act.Id, act.GoesOnce) = (IdOf(id, "collect"), true);
            if (act.Command != null && RoomFor(row, _works.FreeHold) is { } full) (act.Command, act.Reason) = (null, full);
            Wait(act);
            return act;
        }

        private TacSimAct CancelOf(JsonNode row, string command, string id)
        {
            var gate = PortGateButton.From(row, "can_cancel");
            long? booking = Number(row, "booking_minor"), forfeit = Number(row, "cancel_forfeit_minor");
            // The work that is lost is not said while it cannot be canceled, and then the server says why.
            if (gate.Interactable && (booking == null || forfeit == null)) gate = gate.Off(NotSaidHowMuch);
            string names = gate.Interactable ? $"cancels order {id}.{Loses(booking.Value, forfeit.Value)}" : null;
            var act = TacSimAct.From("Cancel", gate, command, names);
            (act.Id, act.Kind, act.Asks) = (IdOf(id, "cancel"), TacSimKitKind.Destructive, "Confirm cancel");
            Wait(act);
            return act;
        }

        /// <summary>A house at its own works paid no booking fee, and loses none.</summary>
        private static string Loses(long booking, long forfeit)
        {
            string work = $"{TacSimKitWords.Credits(forfeit)} for the work done";
            if (booking == 0) return forfeit == 0 ? string.Empty : $" {TacSimFeedWords.Capital(work)} are lost.";
            return $" The booking fee of {TacSimKitWords.Credits(booking)}{(forfeit == 0 ? " is lost." : $" and {work} are lost.")}";
        }

        /// <summary>Beside a run nothing goes out. The list says so once.</summary>
        private void Wait(TacSimAct act)
        {
            if (_isRunOut()) act.Command = null;
        }

        // ---- The room for what was made ---------------------------------------------------------------------------------

        /// <summary>What a press on `Collect` brings aboard, or null while nobody knows. A hull flies by itself, and takes no room.</summary>
        private List<(string Good, long Units)> Load(JsonNode row)
        {
            if (row.Str("phase") != "delivered") return TacSimFeedWords.PlainRows(row["bill"]).All(line => Number(line, "delivered") != null) ? TacSimFeedWords.PlainRows(row["bill"]).ConvertAll(line => (Said(line, "good"), Number(line, "delivered").Value)) : null;
            if (row.Str("front") == TacSimWorksWords.YardFront) return new List<(string, long)>();
            string id = row.Str("recipe");
            var outputs = (_works.RecipeOf(id) ?? (TacSimWorksWords.SectionOf(id) is { } section ? TacSimWorksWords.OfReference(section).FirstOrDefault(recipe => recipe.Id == id) : null))?.Outputs;
            return outputs != null && Number(row, "quantity") is { } runs ? outputs.Select(good => (good.Good, good.Units * runs)).ToList() : null;
        }

        private static (long Kg, long L)? Size(List<(string Good, long Units)> load) => load == null || load.Exists(one => !TacSimReference.HasGood(one.Good)) ? ((long, long)?)null
            : (load.Sum(one => one.Units * TacSimReference.GoodMassKg(one.Good)), load.Sum(one => one.Units * TacSimReference.GoodVolumeL(one.Good)));

        /// <summary>Why it does not fit, short, or null: it fits, or nobody knows, and then the server has the word.</summary>
        private string RoomFor(JsonNode row, (long Kg, long L)? free)
        {
            var load = Load(row);
            if (!(free is { } room) || !(Size(load) is { } size) || size.Kg <= room.Kg && size.L <= room.L) return null;
            if (load.Count != 1) return $"{FullHold} for all of it";
            string good = load[0].Good;
            long mass = TacSimReference.GoodMassKg(good), volume = TacSimReference.GoodVolumeL(good), fits = Math.Min(mass > 0 ? room.Kg / mass : long.MaxValue, volume > 0 ? room.L / volume : long.MaxValue);
            return fits <= 0 ? FullHold : $"Room for {TacSimWorksWords.Amount(good, fits)}";
        }

        /// <summary>The orders that are ready here and fit into the hold one after another, as their rows stand.</summary>
        internal List<TacSimWorksOrder> Ready(List<TacSimWorksOrder> open)
        {
            var free = _works.FreeHold;
            var ready = new List<TacSimWorksOrder>();
            foreach (var order in open.Where(one => one.IsToCollect && one.IsHere && Is(one.Row, "can_collect", true)))
            {
                if (RoomFor(order.Row, free) != null) continue;
                ready.Add(order);
                if (free is { } room && Size(Load(order.Row)) is { } size) free = (room.Kg - size.Kg, room.L - size.L);
            }
            return ready;
        }

        internal static string CommandOf(TacSimWorksOrder order) => $"+{(order.Row.Str("front") == TacSimWorksWords.YardFront ? TacSimWorksWords.YardFront : TacSimWorksWords.WorksFront)}/collect {order.Id}";

        // ---- What needs the player --------------------------------------------------------------------------------------

        /// <summary>The player's own orders at this port that lack goods or wait to be collected: the one of the quest first, and then the newest.</summary>
        internal static List<TacSimWorksOrder> NeedThePlayer(List<TacSimWorksOrder> open) => open.Where(order => order.IsHere && order.IsMine && (order.Lacks.Count > 0 || order.IsToCollect)).OrderBy(order => order.IsOfQuest ? 0 : 1).ToList();

        /// <summary>The order that the next act of the quest is for: one whose act can go, and else the newest. Null while there is none.</summary>
        internal static TacSimWorksOrder OfTheQuest(List<TacSimWorksOrder> open, Func<TacSimWorksOrder, TacSimAct> act) => open.Find(order => order.IsOfQuest && act(order)?.IsOn == true) ?? open.Find(order => order.IsOfQuest && act(order) != null);

        internal void Forget() => _doneAt.Clear();
    }
}
