using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the player picked for the board, and what the quest and the picked trip have to say of its rows.</summary>
    internal sealed class TacSimSaleAsk
    {
        /// <summary><see cref="TacSimTradeView.ForSale"/> or <see cref="TacSimTradeView.Wanted"/>.</summary>
        public TacSimTradeView View;
        public string Search = string.Empty;
        public int Lot = 1;
        public bool IsMax;
        /// <summary>The amounts that the player set in the rows, by the key of the row (<see cref="TacSimSaleBoard.KeyOf"/>). One goes before that of the quest, and that before the lot.</summary>
        public IReadOnlyDictionary<string, int> Typed = new Dictionary<string, int>();
        /// <summary>Whether a bid is the player's own, or one of an organization that they act for. The server takes no sale into it. Null while that was not read.</summary>
        public Func<MarketListingRow, bool?> IsOwn = _ => false;
        /// <summary>What the quest wants of a row, such as "for the quest: 5 t to buy", or null for a row that it does not want.</summary>
        public Func<MarketListingRow, string> OfQuest = _ => null;
        /// <summary>The amount of it, or 0 when the row begins with the lot.</summary>
        public Func<MarketListingRow, int> QuestAmount = _ => 0;
        /// <summary>Why a purchase out of this row does not count for a run that is open, as a sentence, or null.</summary>
        public Func<MarketListingRow, string> NotForTheRun = _ => null;
        /// <summary>The trip that somebody picked, or null.</summary>
        public TacSimTradeTrip Trip;
        /// <summary>What the server said against the last trade of an act, by its id, or null.</summary>
        public Func<string, string> Refused = _ => null;
        /// <summary>Why the state of the ship lets nobody sell out of it now, in a word for a button, or null.</summary>
        public string Stop;
        /// <summary>Lists the rows of one shop.</summary>
        public Action<string> OpenShop = _ => { };
    }

    /// <summary>What stands in the box before the act of a row.</summary>
    internal readonly struct TacSimSaleAmountOf : IEquatable<TacSimSaleAmountOf>
    {
        /// <summary>The key of the row that it stands in.</summary>
        internal readonly string Key;
        internal readonly int Value;
        /// <summary>The most that the row can be for now, and at least 1.</summary>
        internal readonly int Most;

        internal TacSimSaleAmountOf(string key, int value, int most) => (Key, Value, Most) = (key, value, most);

        public bool Equals(TacSimSaleAmountOf other) => Key == other.Key && Value == other.Value && Most == other.Most;
        public override bool Equals(object other) => other is TacSimSaleAmountOf one && Equals(one);
        public override int GetHashCode() => (Key, Value, Most).GetHashCode();
    }

    /// <summary>
    /// What is for sale at a port, or what is wanted there, as rows of a table: by shop, each good with its price, how much of it there is, and
    /// the price of the whole lot on its button. Nothing in it says that one row is better than another. The order is that of the shops, and
    /// in a shop that of the names and the prices, in whatever order the pages came.
    /// </summary>
    internal sealed class TacSimSaleBoard
    {
        /// <summary>The names in the scene of a row and of the head of a shop, with the number of the listing or the id of the shop behind them.</summary>
        internal const string RowName = "Listing_", GroupName = "ShopGroup_";
        /// <summary>Behind the key of a bid: the row under it, for a sale out of the locker.</summary>
        private const string OutOfLocker = "_locker";
        private const string Between = " · ";

        internal IReadOnlyList<TacSimKitTableRow> Rows => _rows;
        /// <summary>The listings that it shows, in their order.</summary>
        internal IReadOnlyList<MarketListingRow> Listings { get; private set; }
        /// <summary>How many of them the quest wants.</summary>
        internal int OfQuest { get; private set; }
        /// <summary>How many rows of this view the search hides, and how many it finds in the other one.</summary>
        internal int Hidden { get; private set; }
        internal int FoundInOther { get; private set; }
        /// <summary>How many rows the other view has here.</summary>
        internal int InOther { get; private set; }
        /// <summary>For some sale the player gets less than the price times the amount.</summary>
        internal bool HasShares { get; private set; }
        /// <summary>The server says of a sale here that it has to wait, and that this ends by itself.</summary>
        internal bool Waits { get; private set; }
        private List<TacSimKitTableRow> _rows;
        /// <summary>The words of the quest on its rows, by the number of the listing.</summary>
        private Dictionary<ulong, string> _ofQuest;
        /// <summary>The listing behind each row, by its key. A bid can have two.</summary>
        private Dictionary<string, MarketListingRow> _byKey;

        /// <summary>The key of a row: that of a listing, or that of the sale into it out of the locker. The amounts go by it.</summary>
        internal static string KeyOf(ulong listing, bool fromLocker = false) => RowName + listing.ToString(CultureInfo.InvariantCulture) + (fromLocker ? OutOfLocker : string.Empty);

        internal static IReadOnlyList<TacSimKitColumn> ColumnsOf(TacSimTradeView view, int lot, bool isMax, bool byShop)
        {
            bool wanted = view == TacSimTradeView.Wanted;
            string acts = isMax ? wanted ? "Lot, all that it takes" : "Lot, as much as fits" : $"Lot of {TacSimTradeWords.Count(lot)}";
            string name = $"{(wanted ? "Wanted" : "For sale")}{(byShop ? ", by shop" : string.Empty)}";
            TacSimKitColumn Column(string head, float least, bool isRight = false, bool grows = false) => new TacSimKitColumn { Head = head, Least = least, IsRight = isRight, Grows = grows };
            return wanted
                ? new[] { Column(name, 202f, grows: true), Column("Pays", 140f, true), Column("Takes", 150f, true), Column("Buyer", 182f), Column("You hold", 90f, true), Column(acts, 302f) }
                : new[] { Column(name, 370f, grows: true), Column("Price", 201f, true), Column("On offer", 171f, true), Column(acts, 324f) };
        }

        /// <summary>A sale out of the locker has columns of its own, so that the words on its button take no room from the names of the goods.</summary>
        private const int LockerSet = 1;
        private static readonly IReadOnlyList<TacSimKitColumn>[] WithLocker =
            { new[] { new TacSimKitColumn { Least = 202f, Grows = true }, new TacSimKitColumn { Least = 90f, IsRight = true }, new TacSimKitColumn { Least = 302f } } };

        /// <summary>The columns beside <see cref="ColumnsOf"/>: none while no row needs them.</summary>
        internal IReadOnlyList<TacSimKitColumn>[] MoreColumns => _rows.Exists(row => row.Set == LockerSet) ? WithLocker : Array.Empty<IReadOnlyList<TacSimKitColumn>>();

        internal static TacSimSaleBoard Of(TacSimTradeAndShipState trade, TacSimSaleAsk ask)
        {
            bool wanted = ask.View == TacSimTradeView.Wanted;
            var shop = trade.OpenShop;
            var all = trade.RowsOf(shop);
            // The whole port folds the bids for what is not in the hold. One that the locker can serve stands there too.
            bool IsForLocker(MarketListingRow row) => TacSimLockerSale.FreeFor(trade, row) > 0 && ask.IsOwn(row) == false;
            bool IsFolded(MarketListingRow row) => trade.IsFolded(row) && !IsForLocker(row);
            if (shop == null) all = trade.Listings.FindAll(row => !IsFolded(row));
            var side = all.FindAll(row => row.IsWantedBid == wanted);
            var found = side.FindAll(row => Matches(trade, row, ask.Search));
            // The bids that the whole port does not list. Each shop has one line for them, which opens it.
            var folded = wanted && shop == null ? trade.Listings.FindAll(row => IsFolded(row) && Matches(trade, row, ask.Search)) : new List<MarketListingRow>();
            var ofQuest = new Dictionary<ulong, string>();
            foreach (var row in found)
                if (ask.OfQuest(row) is { Length: > 0 } words) ofQuest[row.ListingId] = words;

            var rows = new List<TacSimKitTableRow>();
            var listings = new List<MarketListingRow>();
            var byKey = new Dictionary<string, MarketListingRow>();
            void Add(IEnumerable<MarketListingRow> some)
            {
                foreach (var row in some.OrderBy(row => ofQuest.ContainsKey(row.ListingId) ? 0 : 1).ThenBy(row => NameOf(trade, row), StringComparer.OrdinalIgnoreCase).ThenBy(row => row.UnitPriceMinor).ThenBy(row => row.ListingId))
                {
                    listings.Add(row);
                    ofQuest.TryGetValue(row.ListingId, out string quest);
                    rows.Add(RowOf(trade, row, ask, quest));
                    byKey[KeyOf(row.ListingId)] = row;
                    if (!IsForLocker(row)) continue;
                    rows.Add(LockerRow(trade, row, ask));
                    byKey[KeyOf(row.ListingId, fromLocker: true)] = row;
                }
            }
            if (shop != null || trade.Shops.Count == 0) Add(found);
            else
            {
                foreach (var one in trade.Shops.OrderBy(one => found.Exists(row => row.Shop == one.Id && ofQuest.ContainsKey(row.ListingId)) ? 0 : 1))
                {
                    var here = found.FindAll(row => row.Shop == one.Id);
                    int more = folded.Count(row => row.Shop == one.Id);
                    if (here.Count == 0 && more == 0) continue;
                    string id = one.Id;
                    var head = new TacSimKitTableRow { Key = GroupName + id, Group = one.Name, Aside = Keeper(one) };
                    if (more > 0)
                    {
                        head.Aside = TacSimShops.FoldWords(one, more, here.Count > 0, trade.NextAfterListingId.HasValue);
                        head.Acts = new[] { new TacSimAct { Id = $"shop:{id}:open", Label = "Open shop", Local = () => ask.OpenShop(id) } };
                    }
                    rows.Add(head);
                    Add(here);
                }
                var others = found.FindAll(row => trade.ShopNamed(row.Shop) == null);
                if (others.Count > 0)
                {
                    rows.Add(new TacSimKitTableRow { Key = GroupName, Group = wanted ? "Other bids" : "Other offers" });
                    Add(others);
                }
            }
            return new TacSimSaleBoard
            {
                _rows = rows, _ofQuest = ofQuest, _byKey = byKey, Listings = listings, OfQuest = ofQuest.Count, Hidden = side.Count - found.Count, InOther = all.Count - side.Count,
                FoundInOther = all.Count(row => row.IsWantedBid != wanted && Matches(trade, row, ask.Search)),
                HasShares = wanted && listings.Exists(row => row.IsFunded && (trade.SellableInto(row) > 0 && trade.NetOfSale(row, 100) != row.UnitPriceMinor * 100L ||
                    IsForLocker(row) && (row.NetUnitMinor ?? row.UnitPriceMinor) != row.UnitPriceMinor)),
                Waits = wanted && listings.Exists(row => LotFor(trade, row)?.SaleWaits == true),
            };
        }

        private static TacSimKitTableRow RowOf(TacSimTradeAndShipState trade, MarketListingRow row, TacSimSaleAsk ask, string quest) =>
            row.IsWantedBid ? BidRow(trade, row, ask, quest) : OfferRow(trade, row, ask, quest);

        /// <summary>Works out one row anew, for another amount in it, and puts it in the place of the old one.</summary>
        /// <returns>Null when it does not show a row with this key.</returns>
        internal TacSimKitTableRow Renew(TacSimTradeAndShipState trade, TacSimSaleAsk ask, string key)
        {
            int at = _rows.FindIndex(one => one.Key == key);
            if (at < 0 || !_byKey.TryGetValue(key, out var row)) return null;
            if (IsOfLocker(key)) return _rows[at] = LockerRow(trade, row, ask);
            _ofQuest.TryGetValue(row.ListingId, out string quest);
            return _rows[at] = RowOf(trade, row, ask, quest);
        }

        private static bool IsOfLocker(string key) => key.EndsWith(OutOfLocker, StringComparison.Ordinal);

        /// <summary>The most that the amount in the row with this key can be, or null when there is no such row.</summary>
        internal int? MostOf(TacSimTradeAndShipState trade, string key) =>
            !_byKey.TryGetValue(key, out var row) ? null : IsOfLocker(key) ? TacSimLockerSale.Most(trade, row) : TacSimTradeActs.Most(trade, row);

        /// <summary>"Rosalind Qureshi-Mbeki · Exchange Hall".</summary>
        internal static string Keeper(TacSimShop shop) => Joined(shop.KeeperName, shop.RoomName);

        /// <summary>`Showing only what matches "ore". 10 offers are hidden.`</summary>
        internal static string HiddenWords(string search, int hidden, bool wanted) =>
            $"Showing only what matches \"{search}\". {TacSimTradeWords.Count(hidden)} {(wanted ? "bid" : "offer")}{(hidden == 1 ? " is" : "s are")} hidden.";

        /// <summary>"2 bids match under Wanted.", for a search that finds nothing in the open view.</summary>
        internal static string FoundWords(int found, bool wanted) =>
            $"{TacSimTradeWords.Count(found)} {(wanted ? "offer" : "bid")}{(found == 1 ? " matches" : "s match")} under {(wanted ? "For sale" : "Wanted")}.";

        // ---- What a row says ----------------------------------------------------------------------------------

        private static string CodeOf(MarketListingRow row) => string.IsNullOrEmpty(row.GoodCode) ? row.ItemName : row.GoodCode;
        private static string NameOf(TacSimTradeAndShipState trade, MarketListingRow row) => TacSimTradeWords.NameOf(trade, row.GoodCode, row.ItemName, row.IsAsset, row.ListingId);
        private static string Joined(params string[] parts) => string.Join(Between, parts.Where(words => !string.IsNullOrEmpty(words)));

        private static string UnitOf(TacSimTradeAndShipState trade, MarketListingRow row) =>
            row.IsAsset ? null : trade.FindGoodByNameOrCode(row.GoodCode)?.LedgerUnit ?? (TacSimTradeAndShipState.IsPartGood(CodeOf(row)) ? "each" : null);

        private static bool Matches(TacSimTradeAndShipState trade, MarketListingRow row, string search)
        {
            bool Has(string words) => !string.IsNullOrEmpty(words) && words.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
            return string.IsNullOrEmpty(search) || Has(NameOf(trade, row)) || Has(row.GoodCode) || Has(row.VendorName) || Has("#" + row.ListingId.ToString(CultureInfo.InvariantCulture));
        }

        private static TacSimKitCell PriceOf(TacSimTradeAndShipState trade, MarketListingRow row)
        {
            if (row.UnitPriceMinor <= 0L) return new TacSimKitCell { Words = TacSimFeedWords.Unknown, IsFigure = true, Ink = TacSimKitInk.Quiet };
            string per = TacSimTradeWords.PerUnit(UnitOf(trade, row));
            return new TacSimKitCell { Words = TacSimTradeWords.Number(row.UnitPriceMinor), Unit = per.Length > 0 ? $"cr {per}" : "cr", IsFigure = true };
        }

        /// <summary>What each other port pays, all of them, the nearest first: "Stickney 280, takes 2,142".</summary>
        internal static IEnumerable<string> Elsewhere(TacSimTradeAndShipState trade, string good) =>
            TacSimHoldSales.BuyersOf(trade, good, trade.PlanningPort, TacSimTradeAndShipState.VenueNamed(trade.ActiveVenue, out _)).Select(one => $"{one.Name} {TacSimTradeWords.Number(one.PriceMinor)}, takes {TacSimTradeWords.Count(one.Takes)}");

        /// <summary>"2.3 m³ a tonne" of a good that fills the hold before it is too heavy for it, or null.</summary>
        private static string VolumeOf(TacSimTradeAndShipState trade, MarketListingRow row)
        {
            var good = row.IsAsset || !trade.IsShipDockedHere || !trade.KnowsHoldMass || !trade.KnowsHoldVolume ? null : trade.FindGoodByNameOrCode(row.GoodCode);
            if (good == null || good.Stowage == "stow.propellant" || good.Stowage == "stow.provisions" || good.VolumeLPerUnit <= 0) return null;
            double byVolume = Math.Max(0L, trade.HoldVolumeLimitL - trade.HoldVolumeL) / (double)good.VolumeLPerUnit;
            double byMass = good.MassKgPerUnit > 0 ? Math.Max(0L, trade.HoldMassLimitKg - trade.HoldMassKg) / (double)good.MassKgPerUnit : double.MaxValue;
            string per = TacSimTradeWords.PerUnit(good.LedgerUnit);
            return byVolume >= byMass || per.Length == 0 ? null : $"{(good.VolumeLPerUnit / 1000.0).ToString("0.0##", CultureInfo.InvariantCulture)} m³ {per}";
        }

        /// <summary>How much the player has of the good of a row: where a sale here takes from, what of that is sold already, what lies aboard a ship that is not here, and what
        /// lies in the locker while a sale takes from the hold.</summary>
        private static (int Here, int Going, int Away, int Locker) HeldOf(TacSimTradeAndShipState trade, MarketListingRow row)
        {
            if (row.IsAsset) return (0, 0, 0, 0);
            string good = CodeOf(row);
            int Units(IEnumerable<HoldCargoLot> lots, Func<HoldCargoLot, int> of) => TacSimTradeAndShipState.UnitsOf(lots, good, of);
            return (Units(trade.DeskStock, lot => lot.Quantity), Units(trade.DeskStock, lot => lot.HandingOverQuantity), trade.IsShipDockedHere ? 0 : Units(trade.HoldStock, lot => lot.Quantity),
                trade.IsShipDockedHere ? Units(trade.LockerStock, lot => lot.Quantity) : 0);
        }

        private const string InLocker = "in your locker";
        private static string AwayWords(TacSimTradeAndShipState trade) => trade.AtBerth && trade.ShipPortName.Length > 0 ? $"aboard, at {trade.ShipPortName}" : "aboard, not here";

        private static TacSimKitTableRow OfferRow(TacSimTradeAndShipState trade, MarketListingRow row, TacSimSaleAsk ask, string quest)
        {
            string unit = UnitOf(trade, row);
            var (here, _, away, locker) = HeldOf(trade, row);
            // Of fuel and stores the ship says how much there is also without a lot of them.
            if (trade.IsShipDockedHere && !row.IsAsset) here = Math.Max(here, trade.GetHoldCommodityQuantity(CodeOf(row)));
            var said = new List<string>
            {
                quest, row.VendorName,
                here > 0 ? $"{(trade.IsShipDockedHere ? "you hold" : "in your locker:")} {TacSimTradeWords.Amount(here, unit)}" : null,
                away > 0 ? $"you hold {TacSimTradeWords.Amount(away, unit)} {AwayWords(trade)}" : null,
                locker > 0 ? $"in your locker: {TacSimTradeWords.Amount(locker, unit)}" : null,
                row.SoldWhole ? "sold whole" : null, row.IsPrivate ? "offered to you" : null, VolumeOf(trade, row),
            };
            said.AddRange(Elsewhere(trade, CodeOf(row)));
            said.Add($"#{row.ListingId}");

            var (amount, _, box) = AmountOf(trade, row, ask);
            var act = TacSimTradeActs.Buy(trade, row, amount, ask.NotForTheRun(row));
            int most = TacSimTradeActs.Most(trade, row);
            return WithRefusal(new TacSimKitTableRow
            {
                Key = KeyOf(row.ListingId), IsOfQuest = quest != null,
                Cells = new[]
                {
                    new TacSimKitCell { Words = NameOf(trade, row), IsStrong = true }, PriceOf(trade, row),
                    new TacSimKitCell { Words = row.QuantityUnknown ? TacSimFeedWords.Unknown : TacSimTradeWords.Amount(row.Quantity, unit), IsFigure = true, Ink = TacSimKitInk.Second },
                },
                Second = Joined(said.ToArray()), SecondSpan = 3, Acts = new[] { act },
                // Neither the lot nor the most of it changes while the player goes through the amounts, so the button stays where it is.
                Widest = new[] { TacSimTradeActs.Buy(trade, row, most), TacSimTradeActs.Buy(trade, row, Math.Min(ask.Lot, Math.Max(1, row.Quantity))) },
                Part = box ? new TacSimSaleAmountOf(KeyOf(row.ListingId), amount, most) : (object)null,
                Then = act.IsOn ? ThenWords(trade, row, amount, ask.Trip) : null,
            }, act, ask);
        }

        /// <summary>
        /// What stays of the money when that does not cover what the ship still lacks for the picked trip. It blocks nothing. Who buys fuel or
        /// stores does just that.
        /// </summary>
        private static string ThenWords(TacSimTradeAndShipState trade, MarketListingRow row, int amount, TacSimTradeTrip trip)
        {
            if (trip == null || trip.CostMinor <= 0L || trip.FuelMissing <= 0 && trip.StoresMissing <= 0 || !trade.HasCreditBalance || !trade.IsShipDockedHere) return null;
            string stowage = trade.FindGoodByNameOrCode(row.GoodCode)?.Stowage;
            if (stowage == "stow.propellant" || stowage == "stow.provisions") return null;
            long stays = trade.CreditsMinor - row.UnitPriceMinor * amount;
            if (stays < 0L || stays >= trip.CostMinor) return null;
            string what = trip.FuelMissing <= 0 ? "stores" : trip.StoresMissing <= 0 ? "fuel" : "fuel and stores";
            return $"Then {TacSimKitWords.Credits(stays)} stay; {what} for {trip.Name} {(what == "fuel" ? "costs" : "cost")} {TacSimKitWords.Credits(trip.CostMinor)} as the ship is loaded now.";
        }

        private static TacSimKitTableRow BidRow(TacSimTradeAndShipState trade, MarketListingRow row, TacSimSaleAsk ask, string quest)
        {
            string unit = UnitOf(trade, row);
            bool isOwn = ask.IsOwn(row) == true;
            var said = new List<string> { isOwn ? "yours" : null, quest, row.IsPrivate ? "offered to you" : null };
            said.AddRange(Elsewhere(trade, CodeOf(row)));
            said.Add($"#{row.ListingId}");
            // A buyer without the money takes nothing, whatever the bid was posted for.
            int takes = row.IsFunded ? row.Quantity : 0;
            string of = row.WantedQuantity is { } asked && asked != takes ? $"{TacSimTradeWords.Count(takes)} of {TacSimTradeWords.Amount(asked, unit)}" : TacSimTradeWords.Amount(row.Quantity, unit);

            var (here, going, away, locker) = HeldOf(trade, row);
            int held = here > 0 ? here : away > 0 ? away : locker;
            var hold = new TacSimKitCell
            {
                Words = held > 0 ? TacSimTradeWords.Amount(held, unit) : "none", IsFigure = held > 0, Ink = held > 0 ? TacSimKitInk.Plain : TacSimKitInk.Quiet,
                Second = held <= 0 ? null : here <= 0 ? away > 0 ? AwayWords(trade) : InLocker : going > 0 ? $"{TacSimTradeWords.Amount(going, unit)} going out" : trade.IsShipDockedHere ? null : InLocker,
            };
            var made = new TacSimKitTableRow
            {
                Key = KeyOf(row.ListingId), IsOfQuest = quest != null,
                Cells = new[]
                {
                    new TacSimKitCell { Words = NameOf(trade, row), IsStrong = true }, PriceOf(trade, row),
                    new TacSimKitCell { Words = row.QuantityUnknown ? TacSimFeedWords.Unknown : of, IsFigure = true, Ink = TacSimKitInk.Second }, new TacSimKitCell { Words = row.VendorName }, hold,
                },
                // Beside a second line in the last cell, and not under it.
                Second = Joined(said.ToArray()), SecondSpan = hold.Second == null ? 5 : 4,
            };
            // Who has none of it can do nothing here, nor who has it in the locker: with the ship here a sale takes from the hold.
            // Nobody sells into a bid of their own (`OWN_LISTING`).
            if (here <= 0 && away <= 0 || isOwn) return made;
            var (amount, all, box) = AmountOf(trade, row, ask);
            string id = $"#{row.ListingId}:sell";
            var act = SaleOf(trade, row, amount, all, id, here, going, ask.Stop);
            int most = TacSimTradeActs.Most(trade, row);
            made.Acts = new[] { act };
            made.Part = box ? new TacSimSaleAmountOf(KeyOf(row.ListingId), amount, most) : (object)null;
            made.Widest = new[] { TacSimTradeActs.Sell(trade, row, most, all: false, id), TacSimTradeActs.Sell(trade, row, most, all: true, id), SaleOf(trade, row, most, all: false, id, here, going, ask.Stop) };
            return WithRefusal(made, act, ask);
        }

        /// <summary>The sale out of the locker, in a row of its own under the bid: what lies there free, an amount of its own, and what it brings.</summary>
        private static TacSimKitTableRow LockerRow(TacSimTradeAndShipState trade, MarketListingRow row, TacSimSaleAsk ask)
        {
            string key = KeyOf(row.ListingId, fromLocker: true), unit = UnitOf(trade, row);
            int most = TacSimLockerSale.Most(trade, row), going = TacSimLockerSale.GoingOf(trade, row);
            bool isTyped = ask.Typed.TryGetValue(key, out int typed) && typed > 0, all = !isTyped && ask.IsMax;
            int amount = all ? most : Math.Max(1, Math.Min(isTyped ? typed : ask.Lot, most));
            var act = TacSimLockerSale.Act(trade, row, amount, all);
            return WithRefusal(new TacSimKitTableRow
            {
                Key = key, Set = LockerSet, Acts = new[] { act }, Widest = new[] { TacSimLockerSale.Act(trade, row, most, all: false) },
                Cells = new[]
                {
                    new TacSimKitCell { Words = "from your locker", Ink = TacSimKitInk.Second },
                    new TacSimKitCell { Words = $"{TacSimTradeWords.Amount(TacSimLockerSale.ThereOf(trade, row), unit)} there", IsFigure = true, Second = going > 0 ? $"{TacSimTradeWords.Amount(going, unit)} going out" : null },
                },
                Part = most > 1 && row.UnitPriceMinor > 0L ? new TacSimSaleAmountOf(key, amount, most) : (object)null,
            }, act, ask);
        }

        /// <summary>The sale into a bid. What the server says against such a sale now stands under the row, and for what lies here and cannot be sold the button has a word.</summary>
        private static TacSimAct SaleOf(TacSimTradeAndShipState trade, MarketListingRow row, int amount, bool all, string id, int here, int going, string stop)
        {
            var act = TacSimTradeActs.Sell(trade, row, amount, all, id);
            if (row.UnitPriceMinor <= 0L)
            {
                (act.Label, act.Price, act.Command, act.IsUnknown) = ("Unknown", null, null, true);
                return act;
            }
            if (row.QuantityUnknown || !row.IsFunded || row.Quantity <= 0 || !(trade.SellableInto(row) is { } free)) return act;
            if (free <= 0)
            {
                (act.Label, act.Price, act.Command) = (here == 0 ? "No ship here" : going >= here ? "Sold already" : "Sealed lot", null, null);
                return act;
            }
            if (stop != null && trade.IsShipDockedHere)
            {
                (act.Label, act.Price, act.Command) = (stop, null, null);
                return act;
            }
            if (LotFor(trade, row)?.SaleBlockedText is { Length: > 0 } blocked) (act.Command, act.Reason) = (null, blocked);
            return act;
        }

        /// <summary>The lot of which the server says how it sells into this very bid, or null.</summary>
        private static HoldCargoLot LotFor(TacSimTradeAndShipState trade, MarketListingRow row)
        {
            string good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(CodeOf(row));
            return trade.DeskStock.FirstOrDefault(lot => lot != null && lot.BidHere?.ListingId == row.ListingId && TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId) == good);
        }

        private static TacSimKitTableRow WithRefusal(TacSimKitTableRow row, TacSimAct act, TacSimSaleAsk ask)
        {
            row.Under = ask.Refused(act.Id);
            row.IsRefused = row.Under != null;
            return row;
        }

        // ---- How much -----------------------------------------------------------------------------------------

        /// <summary>
        /// The amount of a row, whether it is all that a bid takes, and whether the player can change it. What the player set in the row goes
        /// first, then what the quest still needs, and then the lot. A lot that is more than there is on offer is all of it.
        /// </summary>
        internal static (int Amount, bool All, bool HasBox) AmountOf(TacSimTradeAndShipState trade, MarketListingRow row, TacSimSaleAsk ask)
        {
            int there = Math.Max(1, row.Quantity);
            if (row.SoldWhole || row.IsAsset) return (there, false, false);
            int most = TacSimTradeActs.Most(trade, row);
            // One unit can only be one, and where nobody can buy or sell there is nothing to choose.
            bool box = !row.QuantityUnknown && row.UnitPriceMinor > 0L && (row.IsWantedBid ? row.IsFunded && most > 1 : row.Quantity > 1 && trade.CanTakeGoodsHere != false);
            int Within(int amount) => Math.Max(1, Math.Min(amount, row.IsWantedBid ? most : there));
            if (ask.Typed.TryGetValue(KeyOf(row.ListingId), out int typed) && typed > 0) return (Math.Max(1, Math.Min(typed, most)), false, box);
            int quest = ask.QuestAmount(row);
            if (quest > 0) return (Within(quest), false, box);
            return ask.IsMax ? (most, row.IsWantedBid, box) : (Within(ask.Lot), false, box);
        }
    }
}
