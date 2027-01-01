using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>What the page of the core shop asks its owner while it makes the rows.</summary>
    internal sealed class TacSimCoreAsks
    {
        /// <summary>The game's hour of the answer, and how many game seconds have passed since.</summary>
        public long? NowIc;
        public double Passed;
        public Func<string, string> Refused = _ => null;
        /// <summary>What an act of the shop, and the one of the register, get before they stand in a row.</summary>
        public Action<TacSimAct> Wire = _ => { }, WireRegister = _ => { };
        /// <summary>The way to the shop, or null where nobody can walk there from here.</summary>
        public TacSimAct Walk;
    }

    /// <summary>What can be offered to a player: a core in hand, or an own ship with the core in it.</summary>
    internal readonly struct TacSimCoreTarget
    {
        internal readonly string Id, Name;
        internal readonly bool IsShip;
        internal TacSimCoreTarget(string id, string name, bool isShip) => (Id, Name, IsShip) = (id, name, isShip);
    }

    /// <summary>
    /// The rows of the core shop, out of `core_shop` of `port.industry` and `end_user` of `port.operations`. It knows no window. Each act follows its own
    /// flag, and its reason is the server's. What is not there is unknown, and never nothing.
    /// </summary>
    internal static class TacSimCoreTable
    {
        internal const string BuyId = "core:buy:", RegisterId = "core:register", SellId = "core:sell:", FitId = "core:fit:", WithdrawId = "core:withdraw:", AcceptId = "core:accept:", OfferId = "core:offer";
        internal const string NoHullHere = "No hull of yours stands at the shop. A ship on charter is the Co-op's.", KeepsTheFit = "The Co-op yard refits no ship with a fitted core.";
        internal const string NameAll = "Name the core, the buyer and a price.";
        internal const string WhereTheBuyerIs = "To take it, the buyer has to be at the same port or in the same room as you.", WhereTheShipLies = "A ship with its core passes where it lies.";
        internal const string WhoPays = "The buyer pays it. The venue's cut and the levy are taken from it.";
        private const string Unknown = TacSimFeedWords.Unknown, NotSaidHowMuch = "The server did not say how much it is.";

        internal static readonly TacSimKitColumn[] Columns = { new TacSimKitColumn { Least = 230f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };
        /// <summary>An offer: who and what, the time that is left, and its act.</summary>
        internal static readonly TacSimKitColumn[] OfferColumns = { new TacSimKitColumn { Grows = true }, new TacSimKitColumn { Least = 200f, IsRight = true }, new TacSimKitColumn() };

        private static string Credits(JsonNode row, string key) => Number(row, key + "_minor") is { } minor ? TacSimKitWords.Credits(minor) : Unknown;
        private static TacSimKitTableRow Says(string key, string words) => new TacSimKitTableRow { Key = key, Says = words };
        private static TacSimKitTableRow Group(string key, string name) => new TacSimKitTableRow { Key = key, Group = name };
        private static string Hours(JsonNode row, string key) => Number(row, key) is { } hours ? TacSimChartWords.Flight(hours * 3_600d) : Unknown;

        /// <summary>`Reserved Mind core, Class II`.</summary>
        internal static string NameOf(JsonNode core) => $"{Said(core, "core_name")}, Class {Said(core, "class")}";

        /// <param name="shop">`core_shop`.</param>
        /// <param name="register">`end_user`, or null while it has not come: then the lines of <paramref name="registerNotice"/> stand there.</param>
        internal static List<TacSimKitTableRow> Of(JsonNode shop, JsonNode register, string registerNotice, TacSimCoreAsks asks)
        {
            var rows = new List<TacSimKitTableRow> { Group("core:shop", "The shop") };
            if (Is(shop, "record_unreadable", true))
            {
                rows.Add(Says("core:unreadable", "The shop's records cannot be read."));
                return rows;
            }
            // While the counter works for the player it takes nothing else, and says so for each of them in the same words.
            string busy = BusyOf(shop);
            TheShop(rows, shop, busy, asks);
            Classes(rows, shop, busy, asks);
            Register(rows, register, registerNotice, asks);
            InHand(rows, shop, busy, asks);
            Offers(rows, shop, asks);
            return rows;
        }

        /// <summary>The one reason of all three classes while the counter works for the player, or null.</summary>
        private static string BusyOf(JsonNode shop)
        {
            if (!shop["work_under_way"].IsObject) return null;
            var classes = ListOf(shop["classes"]);
            if (classes == null || classes.Count == 0 || classes.Exists(row => !Is(row, "can_buy", false))) return null;
            var why = classes.ConvertAll(row => row.Str("buy_blocked_text")).Distinct().ToList();
            return why.Count == 1 && !string.IsNullOrEmpty(why[0]) ? why[0] : null;
        }

        private static TacSimAct Act(Action<TacSimAct> wire, string id, string label, string names, string command, PortGateButton gate, string said = null)
        {
            var act = TacSimAct.From(label, gate, command, names);
            act.Id = id;
            if (said != null && act.Reason == said) act.Reason = null;
            wire(act);
            return act;
        }

        /// <summary>A price on a button, and no button that is on without one: the player would pay what they did not see.</summary>
        private static TacSimAct Priced(TacSimAct act, string price)
        {
            if (price != Unknown) act.Price = price;
            else if (act.IsOn) (act.Command, act.Reason) = (null, NotSaidHowMuch);
            return act;
        }

        private static TacSimKitTableRow Row(TacSimCoreAsks asks, string key, string name, string words, TacSimAct act, string second = null)
        {
            var row = new TacSimKitTableRow { Key = key, Cells = new[] { new TacSimKitCell { Words = name, IsStrong = true }, new TacSimKitCell { Words = words, Second = second } } };
            return With(asks, row, act);
        }

        private static TacSimKitTableRow With(TacSimCoreAsks asks, TacSimKitTableRow row, TacSimAct act)
        {
            if (act == null || !act.Offered) return row;
            row.Acts = new[] { act };
            if (act.Id != null && asks.Refused(act.Id) is { } refused) (row.Under, row.IsRefused) = (refused, true);
            return row;
        }

        // ---- The shop ---------------------------------------------------------------------------------------------------

        /// <summary>`The core shop is in the Visiting Berth Gallery, Ceres Freeport.`</summary>
        internal static string WhereIs(JsonNode shop)
        {
            if (IsNullIn(shop, "place_name")) return "Nobody can go there.";
            string place = Said(shop, "place_name");
            if (place == Unknown) return "Where it stands is unknown.";
            string port = TacSimQuestJournal.InferStationPortFromRoomEntry(shop.Str("place_entry"));
            return $"The core shop is in the {place}{(port == null ? string.Empty : $", {TacSimQuestJournal.FormatPortDisplayName(port)}")}.";
        }

        private static void TheShop(List<TacSimKitTableRow> rows, JsonNode shop, string busy, TacSimCoreAsks asks)
        {
            rows.Add(Row(asks, "core:place", Said(shop, "shop_name"), WhereIs(shop), asks.Walk));
            var work = shop["work_under_way"];
            if (!shop.ContainsKey("work_under_way")) rows.Add(Says("core:work", "What the counter does for you now is unknown."));
            else if (work.IsObject)
            {
                var row = Row(asks, "core:work", "It works for you", TacSimFeedWords.Capital($"{Said(work, "work_text")}: {Said(work, "stage_text")}"), null);
                row.Under = busy;
                rows.Add(row);
            }
        }

        private static void Classes(List<TacSimKitTableRow> rows, JsonNode shop, string busy, TacSimCoreAsks asks)
        {
            rows.Add(Group("core:classes", "Cores to order"));
            var classes = ListOf(shop["classes"]);
            if (classes == null) rows.Add(Says("core:no-classes", "What the shop makes is unknown."));
            foreach (var row in classes ?? new List<JsonNode>())
            {
                string kind = Said(row, "class"), price = Credits(row, "price"), time = Hours(row, "ic_hours");
                var act = Priced(Act(asks.Wire, BuyId + kind, "Order", $"orders a Class {kind} core for {price}, ready in {time}.", $"+core/buy {kind} go", PortGateButton.From(row, "can_buy"), busy), price);
                rows.Add(Row(asks, BuyId + kind, $"Class {kind}", $"Ready in {time}", act));
            }
        }

        private static void Register(List<TacSimKitTableRow> rows, JsonNode register, string notice, TacSimCoreAsks asks)
        {
            rows.Add(Group("core:registration", "Your registration"));
            if (register == null)
            {
                rows.Add(Says(RegisterId, notice ?? "Your standing with the Registry is unknown."));
                return;
            }
            string status = register.Str("status");
            if (status == "registered") rows.Add(Says(RegisterId, "You are registered as a Class III end user."));
            else if (status == "suspended") rows.Add(Says(RegisterId, "The Registry has suspended your registration."));
            else if (status != "unlisted") rows.Add(Says(RegisterId, "Your standing with the Registry is unknown."));
            else
            {
                string fee = Credits(register, "fee");
                var act = Act(asks.WireRegister, RegisterId, "Register", $"registers you as a Class III end user for {fee}, once.", "+enduser/apply go", PortGateButton.From(register, "can_apply"));
                // Null where the Registry takes none, and then the server refuses for it.
                if (act.IsOn || fee != Unknown) Priced(act, fee);
                rows.Add(Row(asks, RegisterId, "Class III end user", "You are not registered. The fee is paid once.", act));
            }
        }

        // ---- The cores in hand ------------------------------------------------------------------------------------------

        /// <summary>The own offers, by what they are about.</summary>
        private static List<JsonNode> OwnOffers(JsonNode shop) => TacSimFeedWords.PlainRows(shop["offers"]).FindAll(offer => offer.Str("role") == "seller");
        private static JsonNode OfferOn(JsonNode shop, string id) => OwnOffers(shop).Find(offer => offer.Str("object_id") == id);
        private static string Other(JsonNode offer) => Said(offer["counterparty"], "name");

        private static void InHand(List<TacSimKitTableRow> rows, JsonNode shop, string busy, TacSimCoreAsks asks)
        {
            rows.Add(Group("core:hand", "Cores in your hands"));
            var cores = ListOf(shop["cores"]);
            if (cores == null) rows.Add(Says("core:no-cores", "Which cores you hold is unknown."));
            else if (cores.Count == 0) rows.Add(Says("core:no-cores", "You hold no core."));
            foreach (var core in cores ?? new List<JsonNode>())
            {
                string id = Said(core, "core_id"), name = NameOf(core), credit = Credits(core, "sale_credit");
                var offered = OfferOn(shop, id);
                string ends = offered == null ? string.Empty : $" Its offer to {Other(offered)} ends.";
                var sell = Act(asks.Wire, SellId + id, "Sell", $"sells the {name}, to the shop for {credit}.{ends}", $"+core/sell {id}=go", PortGateButton.From(core, "can_sell"), busy);
                // Null while the shop would not buy it, and then the button has no sum.
                Priced(sell, credit).IsIncome = true;
                rows.Add(Row(asks, SellId + id, name, offered == null ? "The shop buys it over its counter." : $"Offered to {Other(offered)} for {Credits(offered, "price")}.", sell));
                Fits(rows, shop, core, name, ends, busy, asks);
            }
        }

        private static void Fits(List<TacSimKitTableRow> rows, JsonNode shop, JsonNode core, string name, string ends, string busy, TacSimCoreAsks asks)
        {
            string id = Said(core, "core_id");
            if (!shop.ContainsKey("fit")) rows.Add(Says(FitId + id, "What a fitting costs is unknown."));
            var fit = shop["fit"];
            if (!fit.IsObject) return;
            string cost = Credits(fit, "fee"), time = Hours(core, "fit_ic_hours");
            var hulls = ListOf(fit["hulls"]);
            if (hulls == null) rows.Add(Says(FitId + id, "Which of your hulls stand at the shop is unknown."));
            else if (hulls.Count == 0)
            {
                // To one who does not stand there no hull is told, and the gate says why.
                var gate = PortGateButton.From(fit, "can_fit");
                var row = Row(asks, FitId + id, "Fit it to a ship", $"{cost}, {time}", null);
                row.Under = gate.Interactable ? NoHullHere : gate.Reason == busy ? null : gate.Reason;
                rows.Add(row);
            }
            foreach (var hull in hulls ?? new List<JsonNode>())
            {
                string ship = Said(hull, "hull_id"), called = Said(hull, "hull_name");
                var act = Priced(Act(asks.Wire, $"{FitId}{id}:{ship}", "Fit", $"fits the {name}, to the {called} for {cost}, in {time}. {KeepsTheFit}{ends}", $"+core/fit {id}={ship} go", PortGateButton.From(hull, "can_fit"), busy), cost);
                rows.Add(Row(asks, act.Id, $"Fit it to the {called}", $"Ready in {time}", act));
            }
        }

        // ---- Private offers ---------------------------------------------------------------------------------------------

        /// <summary>What an offer is about, without any number.</summary>
        private static string WhatOf(JsonNode shop, JsonNode offer)
        {
            if (offer["hull_id"].Kind == JsonKind.String) return $"the ship {Said(offer, "hull_name")} with a core fitted";
            var core = (ListOf(shop["cores"]) ?? new List<JsonNode>()).Find(one => one.Str("core_id") == offer.Str("core_id"));
            return core == null ? "a core" : NameOf(core);
        }

        private static void Offers(List<TacSimKitTableRow> rows, JsonNode shop, TacSimCoreAsks asks)
        {
            rows.Add(Group("core:offers", "Private offers"));
            var list = shop["offers"];
            var offers = ListOf(list);
            if (offers == null)
            {
                rows.Add(Says("core:no-offers", "Which offers stand is unknown."));
                return;
            }
            rows.AddRange(offers.Select(offer => OfferRow(shop, offer, asks)));
            if (Is(list, "record_unreadable", true)) rows.Add(Says("core:no-offers", "A record cannot be read, so there can be more."));
            else if (offers.Count == 0) rows.Add(Says("core:no-offers", "No offer stands to you or from you."));
            string cut = TacSimFeedWords.CutLine(list);
            if (cut != null) rows.Add(Says("core:more-offers", cut));
        }

        private static TacSimKitTableRow OfferRow(JsonNode shop, JsonNode offer, TacSimCoreAsks asks)
        {
            string id = Said(offer, "object_id"), what = WhatOf(shop, offer), other = Other(offer), price = Credits(offer, "price");
            bool isSeller = offer.Str("role") == "seller";
            TacSimAct act;
            if (isSeller)
            {
                act = Act(asks.Wire, WithdrawId + id, "Withdraw", $"withdraws your offer of {what}, to {other}.", $"+core/offer {id}=withdraw", PortGateButton.From(offer, "can_withdraw"));
                (act.Kind, act.Asks) = (TacSimKitKind.Destructive, "Confirm withdraw");
            }
            // It names the terms that are shown here, so an offer with others is never paid for.
            else act = Priced(Act(asks.Wire, AcceptId + id, "Accept", $"buys {what} from {other} for {price}.", offer.Str("accept_command", null), PortGateButton.From(offer, "can_accept")), price);
            double? left = Number(offer, "lapses_ic") - asks.NowIc - asks.Passed;
            return With(asks, new TacSimKitTableRow
            {
                Key = act.Id, Set = 1, Cells = new[]
                {
                    new TacSimKitCell
                    {
                        Words = isSeller ? $"You offer: {what}, to {other} for {price}" : $"{other} offers you {what}, for {price}", IsStrong = true,
                        Second = isSeller ? $"The venue takes {Credits(offer, "venue_cut")} and the levy is {Credits(offer, "levy")}, so you get {Credits(offer, "seller_net")}." : null,
                    },
                    left == null ? new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet } : left <= 0d ? new TacSimKitCell { Words = "over", Ink = TacSimKitInk.Quiet }
                        : new TacSimKitCell { Words = $"{TacSimChartWords.Span(left.Value)} left", Second = $"({TacSimChartWords.Game(left.Value)})", IsWhole = true },
                },
            }, act);
        }

        // ---- The offer that the player writes ---------------------------------------------------------------------------

        /// <summary>The cores in hand in the order of the server, and behind them the own ships by name. Which of those has a core is told nowhere.</summary>
        /// <param name="hulls">`hulls` of `port.fleet`, or null while it has not come.</param>
        internal static List<TacSimCoreTarget> Targets(JsonNode shop, JsonNode hulls)
        {
            var targets = (ListOf(shop?["cores"] ?? JsonNode.Null) ?? new List<JsonNode>()).ConvertAll(core => new TacSimCoreTarget(Said(core, "core_id"), NameOf(core), false));
            // A ship on charter is the Co-op's.
            targets.AddRange(TacSimFeedWords.Rows(hulls).Where(hull => hull.Str("standing") == "title").Select(hull => new TacSimCoreTarget(Said(hull, "hull_id"), $"{Said(hull, "hull_name")}, with its core", true)).OrderBy(ship => ship.Name, StringComparer.Ordinal));
            return targets;
        }

        /// <summary>The price that was typed, or null for one that is none.</summary>
        internal static long? MinorOf(string credits)
        {
            string typed = (credits ?? string.Empty).Trim();
            if (!Regex.IsMatch(typed, @"^\d{1,9}(\.\d{1,2})?$")) return null;
            long minor = (long)(decimal.Parse(typed, CultureInfo.InvariantCulture) * 100m);
            return minor > 0 ? minor : (long?)null;
        }

        /// <summary>The act of the form. The gate of a core is in its row. Of a ship the server speaks when it is asked.</summary>
        internal static TacSimAct OfferOf(JsonNode shop, TacSimCoreTarget? target, string buyer, string credits)
        {
            string who = (buyer ?? string.Empty).Trim();
            var minor = MinorOf(credits);
            if (!(target is { } what) || who.Length == 0 || minor == null) return new TacSimAct { Id = OfferId, Label = "Offer", Reason = NameAll };
            var core = (ListOf(shop["cores"]) ?? new List<JsonNode>()).Find(row => row.Str("core_id") == what.Id);
            string price = TacSimKitWords.Credits(minor.Value), command = $"+core/offer {what.Id}={who} price={minor}";
            string replaces = OfferOn(shop, what.Id) is { } before ? $" It replaces the offer to {Other(before)} for {Credits(before, "price")}." : string.Empty;
            var act = TacSimAct.From("Offer", core != null ? PortGateButton.From(core, "can_offer") : new PortGateButton(true, true, null), command, $"offers {(what.IsShip ? "the " : string.Empty)}{what.Name}, to {who} for {price}.{replaces}");
            (act.Id, act.Price) = (OfferId, price);
            return act;
        }
    }
}
