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
    /// <summary>
    /// The fitting shop's counter and the Registry's end-user register (doc 53 unit CL.36): what `core_shop` of `port.industry`
    /// and `end_user` of `port.operations` say, and what the player may do there. The twins are `coreDesk.ts` on the web and
    /// `cores.rs` of the terminal. All three make the same rows with the same words, and
    /// `web/src/lib/fixtures/works_desk_words.json` holds them to that. The rules are those of <see cref="TacSimBayDesk"/>.
    /// </summary>
    internal static class TacSimCoreDesk
    {
        private const string Unknown = TacSimFeedWords.Unknown;

        private static TacSimBayGroup Group(string title, params TacSimBayLine[] lines) => new TacSimBayGroup { Title = title, Lines = lines.ToList() };

        /// <summary>The desk of `core_shop`. <paramref name="nowIc"/> is the `now_ic` of the answer.</summary>
        public static List<TacSimBayGroup> Of(JsonNode shop, long? nowIc)
        {
            if (Is(shop, "record_unreadable", true)) return new List<TacSimBayGroup> { Group("The shop", Line("The shop's records cannot be read.", true)) };
            return new List<TacSimBayGroup> { TheShop(shop), Classes(shop), InHand(shop), Offers(shop, nowIc) };
        }

        private static TacSimBayGroup TheShop(JsonNode shop)
        {
            string place = IsNullIn(shop, "place_name") ? "nobody can go there" : $"at {Said(shop, "place_name")}";
            var group = Group("The shop", Line($"{Said(shop, "shop_name")}, {place}."));
            var work = shop["work_under_way"];
            if (!shop.ContainsKey("work_under_way")) group.Lines.Add(Line("What the counter does for you now is unknown."));
            else if (!work.IsNull) group.Lines.Add(Line($"The counter works for you: {Said(work, "work_text")}, {Said(work, "stage_text")}."));
            return group;
        }

        private static TacSimBayGroup Classes(JsonNode shop)
        {
            var lines = ListOf(shop["classes"])?.ConvertAll(row =>
            {
                string kind = Said(row, "class"), cost = Price(row, "price"), hours = IcTime(Number(row, "ic_hours"), "hour");
                var gate = Priced(PortGateButton.From(row, "can_buy"), cost);
                string names = Deed($"Order a Class {kind} core", $" for {cost}, made in {hours}", gate);
                return Line($"Class {kind}: {cost}, made in {hours}", false, Act("Order", names, $"+core/buy {kind} go", gate));
            });
            return new TacSimBayGroup { Title = "Cores to order", Lines = lines ?? new List<TacSimBayLine> { Line("What the shop makes is unknown.") } };
        }

        private static TacSimBayGroup InHand(JsonNode shop)
        {
            var group = Group("Cores in your hands");
            var cores = ListOf(shop["cores"]);
            if (cores == null) group.Lines.Add(Line("Which cores you hold is unknown."));
            else if (cores.Count == 0) group.Lines.Add(Line("You hold no core."));
            foreach (var core in cores ?? new List<JsonNode>())
            {
                group.Lines.Add(Sale(core));
                group.Lines.AddRange(Fits(core, shop));
            }
            return group;
        }

        private static TacSimBayLine Sale(JsonNode core)
        {
            string id = Said(core, "core_id"), credit = Price(core, "sale_credit");
            var gate = Priced(PortGateButton.From(core, "can_sell"), credit);
            // It is null while the shop would not buy it.
            string pays = IsNullIn(core, "sale_credit_minor") ? "nothing now" : credit;
            var sell = Act("Sell", Deed($"Sell core {id} to the shop", $" for {credit}", gate), $"+core/sell {id}=go", gate);
            return Line($"{Said(core, "core_name")} ({id}), Class {Said(core, "class")}: the shop pays {pays}", false, sell);
        }

        private static IEnumerable<TacSimBayLine> Fits(JsonNode core, JsonNode shop)
        {
            if (!shop.ContainsKey("fit")) return new[] { Line("What a fitting costs is unknown.") };
            var fit = shop["fit"];
            if (fit.IsNull) return Array.Empty<TacSimBayLine>();
            var hulls = ListOf(fit["hulls"]);
            string cost = Price(fit, "fee"), id = Said(core, "core_id"), time = IcTime(Number(core, "fit_ic_hours"), "hour");
            if (hulls == null) return new[] { Line("Which of your hulls stand at the shop is unknown.") };
            // To one who does not stand there no hull is told, and the gate says why.
            if (hulls.Count == 0) return new[] { Line($"A fitting costs {cost} and takes {time}. {PortGateButton.From(fit, "can_fit").Reason ?? "No hull of yours stands at the shop."}") };
            return hulls.ConvertAll(hull =>
            {
                string name = $"{Said(hull, "hull_name")} ({Said(hull, "hull_id")})";
                var gate = Priced(PortGateButton.From(hull, "can_fit"), cost);
                string names = Deed($"Fit core {id} to {name}", $" for {cost}, in {time}", gate);
                return Line($"Fit it to {name}: {cost}, {time}", false, Act("Fit", names, $"+core/fit {id}={Said(hull, "hull_id")} go", gate));
            });
        }

        private static TacSimBayGroup Offers(JsonNode shop, long? nowIc)
        {
            var group = Group("Private offers");
            var list = shop["offers"];
            var rows = ListOf(list);
            if (rows == null)
            {
                group.Lines.Add(Line("Which offers stand is unknown."));
                return group;
            }
            group.Lines.AddRange(rows.Select(offer => OfferLine(offer, nowIc)));
            if (Is(list, "record_unreadable", true)) group.Lines.Add(Line("A record cannot be read, so there can be more.", true));
            else if (rows.Count == 0) group.Lines.Add(Line("No offer stands to you or from you."));
            string cut = TacSimFeedWords.CutLine(list);
            if (cut != null) group.Lines.Add(Line(cut));
            return group;
        }

        private static TacSimBayLine OfferLine(JsonNode offer, long? nowIc)
        {
            string id = Said(offer, "object_id"), core = $"core {Said(offer, "core_id")}", other = Said(offer["counterparty"], "name"), cost = Price(offer, "price");
            string what = IsNullIn(offer, "hull_id") ? core : $"{Said(offer, "hull_name")} ({Said(offer, "hull_id")}) with {core}";
            long? left = (Number(offer, "lapses_ic") - nowIc) / 86_400;
            string stands = $"It stands for {IcTime(left < 0 ? 0 : left, "day")} more.";
            if (offer.Str("role") == "seller")
            {
                string cuts = $"The venue takes {Price(offer, "venue_cut")} and the levy is {Price(offer, "levy")}, so you get {Price(offer, "seller_net")}.";
                var withdraw = Act("Withdraw", $"Withdraw your offer of {what} to {other}", $"+core/offer {id}=withdraw", PortGateButton.From(offer, "can_withdraw"));
                return Line($"You offer {what} to {other} for {cost}. {cuts} {stands}", false, withdraw);
            }
            // It names the terms that are shown here, so an offer with others is never paid for.
            string command = offer.Str("accept_command");
            var gate = Priced(PortGateButton.From(command != null ? offer : JsonNode.Null, "can_accept"), cost);
            var accept = Act("Accept", Deed($"Buy {what} from {other}", $" for {cost}", gate), command, gate);
            return Line($"{other} offers you {what} for {cost}. {stands}", false, accept);
        }

        /// <summary>
        /// The offer that the player writes: a core in their hands, or a ship with the core that is fitted in her, to one player
        /// for a price in credits. The gate of a core is in its row. Of a ship the server speaks when it is asked.
        /// </summary>
        public static TacSimBayLine OfferOf(JsonNode shop, string target, string buyer, string credits)
        {
            string id = Regex.IsMatch(target.Trim(), @"^\d+$") ? "#" + target.Trim() : target.Trim();
            string who = buyer.Trim();
            decimal price = Regex.IsMatch(credits.Trim(), @"^\d{1,9}(\.\d{1,2})?$") ? decimal.Parse(credits.Trim(), CultureInfo.InvariantCulture) : 0m;
            var core = (ListOf(shop["cores"]) ?? new List<JsonNode>()).Find(row => row.Str("core_id") == id);
            var open = PortGateButton.From(JsonNode.Parse(@"{""can_offer"":true}"), "can_offer");
            var gate = id.Length == 0 || who.Length == 0 || price <= 0m ? open.Off("Name the core, the buyer and a price in credits.")
                : core != null ? PortGateButton.From(core, "can_offer") : open;
            string names = Deed($"Offer {id} to {who}", $" for {price.ToString("0.00", CultureInfo.InvariantCulture)}cr", gate);
            return Line("The buyer pays the price. The venue's cut and the levy are taken from it.", false,
                Act("Offer", names, $"+core/offer {id}={who} price={(price * 100m).ToString("0", CultureInfo.InvariantCulture)}", gate));
        }

        // ---- The register -------------------------------------------------------------------------------

        /// <summary>Where the player stands with the Registry's Class III end users. The World window shows it too.</summary>
        public static TacSimBayGroup RegisterOf(JsonNode row)
        {
            const string title = "Class III end user";
            string account = $"account #{Said(row, "entitlement_account_id", Unknown)}";
            string status = row.Str("status");
            if (status == "registered") return Group(title, Line($"You are registered as a Class III end user, {account}."));
            if (status == "suspended") return Group(title, Line($"The Registry has suspended your registration as a Class III end user, {account}.", true));
            if (status != "unlisted") return Group(title, Line($"Your standing with the Registry is {Said(row, "status", Unknown)}."));
            string fee = Price(row, "fee");
            var gate = Priced(PortGateButton.From(row, "can_apply"), fee);
            string names = Deed("Register as a Class III end user", $" for {fee}, once", gate);
            return Group(title, Line($"You are not registered as a Class III end user, so no shop makes you a Class III core. It costs {fee}, once.", false,
                Act("Register", names, "+enduser/apply go", gate)));
        }
    }
}
