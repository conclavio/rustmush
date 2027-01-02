using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>Something that the player can offer for sale: a lot, a ship or a facility.</summary>
    internal sealed class TacSimSaleThing
    {
        /// <summary>The word that the command takes: `lot#...` or `#564`.</summary>
        public string Id;
        /// <summary>`20 t structural alloy stock, grade 4`, `the Salt Moth`.</summary>
        public string Words;
        /// <summary>The head of its group: the store that it lies in, or `Ships and facilities`.</summary>
        public string Head;
        public bool IsLot, IsShip;
        /// <summary>Of a lot: the good as the client writes it, and how much it is.</summary>
        public string Good;
        public long Quantity = 1;
        /// <summary>Who sells it, as `as=` takes it: empty for the player's own. And the name of that organization, or null.</summary>
        public string Seller = string.Empty, SellerName;
        /// <summary>It lies in a hold that the Co-op has chartered out, and the Co-op takes its share of a sale.</summary>
        public bool IsChartered;
        public bool IsOwn => Seller.Length == 0;
        public string Unit => IsLot ? TacSimPriceBook.UnitOf(Good) : string.Empty;
        /// <summary>Behind the price: `a tonne`, and for what is no good at all the whole of it.</summary>
        public string Per => IsLot ? TacSimTradeWords.PerUnit(Unit) : IsShip ? "for the whole ship" : "for the whole facility";
    }

    /// <summary>What the player typed into one of the two forms.</summary>
    internal sealed class TacSimOfferDraft
    {
        /// <summary>The thing to sell, or the good to bid for.</summary>
        public string What;
        public string Amount = string.Empty, Price = string.Empty, Days = string.Empty, To = string.Empty;
    }

    /// <summary>What both forms know beside what was typed.</summary>
    internal sealed class TacSimOfferKnown
    {
        public long? CreditsMinor;
        /// <summary>`my_listings`.</summary>
        public JsonNode Listings;
        public string Venue = string.Empty;
        /// <summary>The locker of this port: null while nobody has said, 0 for none.</summary>
        public ulong? Locker;
        public bool IsRunOut;
    }

    /// <summary>The sums, the sentences and the acts of the forms for an ask and for a bid (board 10b-3). The figures are those of the server's own rules.</summary>
    internal static class TacSimOfferForms
    {
        internal const string AskId = "offer:ask", BidId = "offer:bid", LockerId = "offer:locker", OpenLocker = "+locker/open";
        internal const string ShipsAndFacilities = "Ships and facilities", HoldEmpty = "The hold has to be empty. Fuel and stores go with the ship.";
        internal const string PickAsk = "Pick what to sell, and a price.", PickBid = "Pick a good, an amount and a price.", NoPrice = "Type a price in credits, such as 300 or 0.50.", NoDays = "Days are a whole number from 1 to 90.", NoAmount = "An amount is a whole number.";
        internal const string NoLocker = "Open a locker here first: what you buy this way comes into it.", Twice = "You already bid for that good here. Withdraw that bid first.", LotsFirst = "Goods are listed as a lot. Make one of loose goods first.", Nothing = "You have nothing to sell.";
        internal const string NotAllKnown = "What you can sell is not all known.";
        /// <summary>Real days: as long as the server lists something when none are named, and the most that it takes.</summary>
        internal const int UsualDays = 14, MostDays = 90;

        // ---- What is for sale -------------------------------------------------------------------------------------------

        /// <param name="trade">For the hold of the ship, which can be on charter.</param>
        internal static List<TacSimSaleThing> Things(JsonNode lots, JsonNode assets, JsonNode vaults, JsonNode hulls, TacSimTradeAndShipState trade)
        {
            string NameOfSeller(JsonNode named, string seller, string key) => seller.Length == 0 ? null : IsText(named, key) ? named.Str(key) : HiddenOrganization;
            var things = TacSimLotActs.LotsForSale(lots).Where(one => TacSimLotActs.LotIn(one.Row) != null && one.Row["quantity"].IsNumber).Select(one => new TacSimSaleThing
            {
                Id = one.Row.Str("lot"), IsLot = true, Words = TacSimLotRows.WhatOf(one.Row), Head = TacSimFeedWords.Capital(TacSimLotRows.StoreOf(one.Row, vaults, hulls)),
                Good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(one.Row.Str("good", string.Empty)), Quantity = one.Row.Long("quantity"), Seller = one.Seller, SellerName = NameOfSeller(one.Row, one.Seller, "organization_name"),
                IsChartered = trade != null && trade.ShipHoldCharterLocked && trade.ShipHoldVaultId > 0UL && one.Row["vault_id"].IsNumber && (ulong)one.Row.Long("vault_id") == trade.ShipHoldVaultId,
            }).OrderBy(thing => thing.Head, StringComparer.OrdinalIgnoreCase).ThenBy(thing => thing.Words, StringComparer.OrdinalIgnoreCase).ToList();
            things.AddRange(TacSimLotActs.AssetsForSale(assets).Select(one => new TacSimSaleThing
            {
                Id = one.Row.Str("object_id"), IsShip = one.Row.Str("kind") == "ship", Words = $"{(one.Row.Str("kind") == "ship" ? "the " : string.Empty)}{Plain(one.Row, "object_name")}", Head = ShipsAndFacilities, Seller = one.Seller,
                SellerName = NameOfSeller(one.Row["owner"], one.Seller, "name"),
            }).OrderBy(thing => thing.Words, StringComparer.OrdinalIgnoreCase));
            return things;
        }

        /// <summary>What can be missing in <see cref="Things"/>, a line for each reason: a list that did not come, was cut, or has a record that cannot be read. None when both are whole.</summary>
        internal static List<string> LeftOut(PortSectionView lots, PortSectionView assets) => new[] { (Name: "Lots", View: lots), (Name: ShipsAndFacilities, View: assets) }
            .SelectMany(one => (one.View.Data == null ? new[] { one.View.Notice } : TacSimMoneyRows.LeftOutOf(one.View.Data)).Select(line => $"{one.Name}: {line}")).ToList();

        internal static List<TacSimKitPickGroup> Groups(List<TacSimSaleThing> things) => things.GroupBy(thing => thing.Head).OrderBy(group => group.Key == ShipsAndFacilities)
            .Select(group => new TacSimKitPickGroup { Head = group.Key, Rows = group.Select(thing => new TacSimKitPick { Id = thing.Id, Words = TacSimFeedWords.Capital(thing.Words), Aside = thing.SellerName == null ? null : $"of {thing.SellerName}" }).ToList() }).ToList();

        // ---- The numbers ------------------------------------------------------------------------------------------------

        /// <summary>The price for one, in the smallest unit of money, or null for none.</summary>
        internal static long? PriceOf(TacSimOfferDraft draft) => TacSimCoreTable.MinorOf(draft.Price);

        /// <summary>The days as they go out, 0 for none named, and null for words that are no such number.</summary>
        internal static int? DaysOf(TacSimOfferDraft draft)
        {
            string typed = draft.Days.Trim();
            if (typed.Length == 0) return 0;
            return Regex.IsMatch(typed, "^[0-9]{1,3}$") && int.Parse(typed, CultureInfo.InvariantCulture) is var days && days >= 1 && days <= MostDays ? days : (int?)null;
        }

        private static string ForDays(int days) => days == 1 ? "for 1 real day" : $"for {(days == 0 ? UsualDays : days)} real days";

        private static long? Times(long? price, long quantity)
        {
            if (price == null || quantity <= 0) return null;
            // More than the server can count is no sum.
            return price.Value > long.MaxValue / quantity ? (long?)null : price.Value * quantity;
        }

        internal static long? AsksInAll(TacSimSaleThing thing, TacSimOfferDraft draft) => thing == null ? null : Times(PriceOf(draft), thing.Quantity);
        internal static long? HoldsInAll(TacSimOfferDraft draft) => TacSimKitAmount.AmountIn(draft.Amount) is { } many ? Times(PriceOf(draft), many) : null;
        private static long FeeOf(long gross) => TacSimTradeAndShipState.PersonalListingFeeMinor(gross);

        /// <summary>What a price button writes into the field: `449.50`, and `449` without cents.</summary>
        internal static string Typed(long minor) => (minor / 100m).ToString(minor % 100L == 0L ? "0" : "0.00", CultureInfo.InvariantCulture);

        // ---- The sums and the sentences ---------------------------------------------------------------------------------

        internal static (List<(string Name, string Value)> Sums, List<string> Says) AskSums(TacSimSaleThing thing, TacSimOfferDraft draft)
        {
            var (sums, says) = (new List<(string, string)>(), new List<string>());
            if (thing == null) return (sums, says);
            if (thing.IsShip) says.Add(HoldEmpty);
            string who = thing.SellerName;
            if (who != null) says.Add($"{TacSimFeedWords.Capital(who)} pays the fee and gets the money.");
            if (!(AsksInAll(thing, draft) is { } all)) return (sums, says);
            sums.Add(("It asks", TacSimKitWords.Credits(all)));
            sums.Add(("Listing fee", TacSimKitWords.Credits(FeeOf(all))));
            // All of it is one sale. The function counts units in an int, and the parts are taken of the sum.
            var sale = TacSimTradeAndShipState.ComputeSaleNetProceeds(all, 1, isPersonal: true);
            var before = new List<string>();
            if (thing.IsChartered) before.Add("the Co-op's share");
            if ((Ref.At("import_duty", "import_goods").AsArray() ?? new List<JsonNode>()).Any(good => good.AsString() == thing.Good)) before.Add("an import duty, where the port takes one");
            says.Add($"When a player buys it {(who == null ? "you get" : $"{who} gets")} {TacSimKitWords.Credits(sale.NetProceedsMinor)}: {Go(sale.VenueCutMinor)} to the port and {TacSimKitWords.Credits(sale.VenueLevyMinor)} {(sale.VenueLevyMinor == 100L ? "is" : "are")} a levy.{(before.Count == 0 ? string.Empty : $" That is before {string.Join(" and before ", before)}.")}");
            return (sums, says);
        }

        private static string Go(long minor) => $"{TacSimKitWords.Credits(minor)} {(minor == 100L ? "goes" : "go")}";

        internal static List<(string Name, string Value)> BidSums(TacSimOfferDraft draft, TacSimOfferKnown known)
        {
            var sums = new List<(string, string)>();
            if (HoldsInAll(draft) is { } all)
            {
                sums.Add(("It holds at once", TacSimKitWords.Credits(all)));
                sums.Add(("Fee", TacSimKitWords.Credits(FeeOf(all))));
            }
            if (known.Locker > 0UL) sums.Add(("The goods come", "into the locker here"));
            return sums;
        }

        // ---- The acts ---------------------------------------------------------------------------------------------------

        private static string WhyTyped(TacSimOfferDraft draft)
        {
            if (draft.Price.Trim().Length > 0 && PriceOf(draft) == null) return NoPrice;
            if (DaysOf(draft) == null) return NoDays;
            // The server ends the name at the first space.
            return draft.To.Trim().Any(char.IsWhiteSpace) ? TacSimCoreTable.NoSpace : TacSimEconomyParsers.OptionWord(draft.To) == null ? "That is no name that can be sent. Type the number of that player, such as #12." : null;
        }

        /// <summary>Whether the player has as many open listings as one may. Those of an organization are its own, and no feed tells how many it has.</summary>
        private static string WhyFull(TacSimOfferKnown known) =>
            known.Listings != null && known.Listings["open_listing_count"].IsNumber && known.Listings["max_listings"].IsNumber && known.Listings.Long("open_listing_count") >= known.Listings.Long("max_listings")
                ? $"{known.Listings.Long("open_listing_count")} of {known.Listings.Long("max_listings")} places are used. Withdraw a listing first." : null;

        private static string Short(long needs, TacSimOfferKnown known) => known.CreditsMinor is { } has && has < needs ? $"Short {TacSimKitWords.Credits(needs - has)}." : null;
        private static string ToWhom(TacSimOfferDraft draft) => draft.To.Trim().Length == 0 ? string.Empty : $", for {draft.To.Trim()} alone";

        internal static TacSimAct AskAct(TacSimSaleThing thing, TacSimOfferDraft draft, TacSimOfferKnown known)
        {
            long? all = AsksInAll(thing, draft), fee = all is { } sum ? FeeOf(sum) : (long?)null;
            string why = WhyTyped(draft) ?? (thing == null || all == null ? PickAsk : thing.IsOwn ? WhyFull(known) ?? Short(fee.Value, known) : null);
            string command = why != null ? null : TacSimEconomyParsers.FormatPersonalPostCommand(thing.Id, PriceOf(draft).Value / 100m, DaysOf(draft).Value, draft.To, thing.Seller);
            if (command == string.Empty) (command, why) = (null, TacSimListingRows.NotAllSaid);
            string names = command == null ? null : $"lists {thing.Words}{(thing.IsShip ? ", with the fuel and the stores in it" : string.Empty)}, at {TacSimKitWords.Credits(PriceOf(draft).Value)} {(thing.IsLot ? $"{thing.Per} " : string.Empty)}{ForDays(DaysOf(draft).Value)}{ToWhom(draft)}, for a listing fee of {TacSimKitWords.Credits(fee.Value)}{(thing.SellerName == null ? string.Empty : $" that {thing.SellerName} pays")}";
            return new TacSimAct { Id = AskId, Label = "Post the ask", Price = fee is { } pays ? TacSimKitWords.Credits(pays) : null, Names = names, Command = known.IsRunOut ? null : command, Reason = known.IsRunOut ? TacSimListingRows.RunOut : why };
        }

        /// <summary>A bid of the player for this good at this port stands already, and the server takes one.</summary>
        internal static bool HasBid(TacSimOfferDraft draft, TacSimOfferKnown known) => draft.What != null && known.Venue.Length > 0 && TacSimFeedWords.Rows(known.Listings).Exists(row =>
            row.Str("side") == "bid" && IsTrue(row, "is_open") && IsTrue(row, "is_personal") && TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty)) == draft.What &&
            TacSimTradeAndShipState.ResolveCanonicalVenuePortId(row.Str("venue", string.Empty)) == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(known.Venue));

        internal static TacSimAct BidAct(TacSimOfferDraft draft, string name, TacSimOfferKnown known)
        {
            int? many = TacSimKitAmount.AmountIn(draft.Amount);
            long? all = HoldsInAll(draft), takes = all is { } held ? held + FeeOf(held) : (long?)null;
            string why = known.Locker == null ? TacSimTradeAndShipState.LockerUnreadText : known.Locker == 0UL ? NoLocker : HasBid(draft, known) ? Twice
                : draft.Amount.Trim().Length > 0 && many == null ? NoAmount : WhyTyped(draft) ?? (draft.What == null || all == null ? PickBid : WhyFull(known) ?? Short(takes.Value, known));
            string command = why != null ? null : TacSimEconomyParsers.FormatPersonalBidCommand(draft.What, many.Value, PriceOf(draft).Value / 100m, known.Locker.Value, DaysOf(draft).Value, draft.To);
            if (command == string.Empty) (command, why) = (null, TacSimListingRows.NotAllSaid);
            string names = command == null ? null : $"holds {TacSimKitWords.Credits(all.Value)} for {TacSimListingRows.Goods(many, draft.What, name)} at {TacSimKitWords.Credits(PriceOf(draft).Value)} {TacSimTradeWords.PerUnit(TacSimPriceBook.UnitOf(draft.What))} {ForDays(DaysOf(draft).Value)}{ToWhom(draft)}, and pays a listing fee of {TacSimKitWords.Credits(FeeOf(all.Value))}".Replace("  ", " ");
            return new TacSimAct { Id = BidId, Label = "Post the bid", Price = takes is { } pays ? TacSimKitWords.Credits(pays) : null, Names = names, Command = known.IsRunOut ? null : command, Reason = known.IsRunOut ? TacSimListingRows.RunOut : why };
        }

        // ---- The price buttons ------------------------------------------------------------------------------------------

        internal const string UnderId = "price:under", AskPriceId = "price:ask", BidPriceId = "price:bid", NobodySells = "nobody sells it here", NobodyBuys = "nobody buys it here", NoBook = "the book has not come yet";

        /// <summary>Three buttons that write a price of the book into the field and send nothing. By the whole book, with the players in it.</summary>
        /// <param name="isKnown">The book of this good has come.</param>
        internal static List<TacSimAct> PriceActs(long? ask, long? bid, bool isKnown, Action<string> write)
        {
            TacSimAct Of(string id, string label, long? minor, string none) => new TacSimAct
            {
                Id = id, Label = label, Local = isKnown && minor > 0L ? () => write(Typed(minor.Value)) : (Action)null, Reason = !isKnown ? NoBook : minor > 0L ? null : none,
            };
            return new List<TacSimAct>
            {
                // Exactly one credit: no more and no less.
                Of(UnderId, "1 under the ask", ask - 100L, ask == null ? NobodySells : "the lowest ask is 1 cr or less"), Of(AskPriceId, "as the ask", ask, NobodySells), Of(BidPriceId, "as the bid", bid, NobodyBuys),
            };
        }

        /// <summary>Why some of them are off, each reason once, behind the names of its buttons. Null when all are on.</summary>
        internal static string WhyOff(List<TacSimAct> acts)
        {
            var off = acts.Where(act => act.Reason != null).GroupBy(act => act.Reason).Select(same => $"{string.Join(", ", same.Select(act => act.Label))}: {same.Key}.").ToList();
            return off.Count == 0 ? null : TacSimFeedWords.Capital(string.Join(" ", off));
        }
    }
}
