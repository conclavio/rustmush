using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The acts of a person, or of a small desk, that come from the game: made anew each time that the panel is drawn, so that a price, a
    /// hold or a step that changes is seen at once.
    /// </summary>
    internal sealed class TacSimTalkGroups
    {
        /// <summary>Where the goods of the quest are when this keeper has them not, as a sentence, or null.</summary>
        public string Goods;
        /// <summary>The one act that the quest waits for, or null.</summary>
        public TacSimAct Next;
        /// <summary>What the player can sell and buy here now.</summary>
        public readonly List<TacSimAct> Counter = new List<TacSimAct>();
        /// <summary>Why the acts of the counter are off, or null.</summary>
        public string CounterNote;
        /// <summary>The state of the license, or null where the license is not to be had.</summary>
        public string License;
        /// <summary>Acts of the whole width, such as those with a price.</summary>
        public readonly List<TacSimAct> Desk = new List<TacSimAct>();
        /// <summary>Acts that stand two in a row.</summary>
        public readonly List<TacSimAct> Pairs = new List<TacSimAct>();
        public TacSimPanelFeeds Feeds;
        /// <summary>A rig can go down the ramp with a mind of the player, or null.</summary>
        public TacSimMindLaunch Mind;

        /// <summary>The license and the lease, as Rosalind, the bay and the fit-out have them.</summary>
        /// <param name="rig">False where a lease makes no sense yet.</param>
        internal void AddLicenseAndRig(Func<PortSectionView> license, Func<PortSectionView> rigs, bool termEnded, bool rig, Action askLicense, Action askRigs)
        {
            Feeds |= TacSimPanelFeeds.License | (rig ? TacSimPanelFeeds.Rigs : TacSimPanelFeeds.None);
            License = license().Data == null ? null : TacSimTreasury.LicenseLine(license());
            var buy = LicenseAct(license());
            (buy.Reads, buy.After) = (license, askLicense);
            Desk.Add(buy);
            if (!rig) return;
            var lease = LeaseAct(rigs(), termEnded);
            (lease.Reads, lease.After) = (rigs, askRigs);
            Desk.Add(lease);
        }

        private static TacSimAct LicenseAct(PortSectionView view)
        {
            string status = view.Data?.Str("status");
            string label = status == "in_force" || status == "grace" ? "Extend the prospecting license" : "Buy a prospecting license";
            if (view.Data != null && view.Data["term_ic_days"].IsNumber) label += $", {TacSimPortActs.OwnDays(view.Data.Long("term_ic_days"))}";
            return TacSimPortActs.License(view, label);
        }

        private static TacSimAct LeaseAct(PortSectionView rigs, bool termEnded)
        {
            var act = TacSimPortActs.Lease(rigs, "Lease a surface rig", termEnded);
            if (act.Price != null && TacSimPortActs.DepositOf(rigs) is { } deposit) act.Price = $"{act.Price} + {deposit} deposit";
            return act;
        }
    }

    /// <summary>The launch of a rig that a mind drives: which rigs are in the bay, and the act for one of them.</summary>
    internal sealed class TacSimMindLaunch
    {
        internal const string NameOne = "Name a mind: filed:12 or draft:name.", OneWord = "Write the organization in one word.";

        /// <summary>The places of the rigs in the bay. Null while nobody has said which there are: then the player picks one of <see cref="Places"/>.</summary>
        public IReadOnlyList<int> Slots;
        /// <summary>Puts an order for a rig that does something else off. The line is that of this very rig.</summary>
        public Func<TacSimAct, string, TacSimAct> UnlessBusy = (act, _) => act;
        internal static readonly int[] Places = { 1, 2, 3, 4 };

        internal static string IdOf(int slot) => $"bay:launch-mind:{slot}";

        /// <summary>What goes out is made here alone: a mind that is named wrong never sends a launch without one.</summary>
        internal TacSimAct ActFor(int slot, string mind, string organization)
        {
            string command = TacSimEconomyParsers.FormatTvLaunchMindCommand(slot, mind, organization, commit: true);
            string org = (organization ?? string.Empty).Trim();
            var act = new TacSimAct { Id = IdOf(slot), Label = $"Launch rig {slot} with this mind" };
            if (command.Length == 0) act.Reason = TacSimEconomyParsers.FormatTvLaunchMindCommand(slot, mind, null, commit: true).Length == 0 ? NameOne : OneWord;
            else
            {
                string named = command.Split(' ').First(word => word.StartsWith("mind=", StringComparison.Ordinal)).Substring(5);
                (act.Command, act.Names) = (command, $"launches rig {slot} down the stern ramp with the mind {named}{(org.Length > 0 ? $", for {org}" : string.Empty)}.");
            }
            return UnlessBusy(act, $"+tv/{slot} launch");
        }
    }

    /// <summary>
    /// What a keeper offers over the counter: at most two sales out of the hold, and at most two purchases. The client picks the amount,
    /// so each takes a second press. The line of an act is the one that goes out, byte for byte.
    /// </summary>
    internal sealed class TacSimCounter
    {
        private const int Most = 2;

        public TacSimTradeAndShipState Trade;
        /// <summary>The rows of this keeper.</summary>
        public List<MarketListingRow> Rows;
        /// <summary>What they sell, in the order in which it is offered.</summary>
        public IReadOnlyList<string> Goods = Array.Empty<string>();
        /// <summary>What the quest wants traded here, or empty, whether it is sold, and how much is still to be bought.</summary>
        public string QuestGood = string.Empty;
        public bool QuestSells;
        public int QuestAmount;
        /// <summary>What the next voyage takes, in tonnes and in crew-days, or 0.</summary>
        public int FuelNeeded, StoresNeeded;
        /// <summary>Asks for the board again, after a trade went out.</summary>
        public Action Ask;
        /// <summary>The name of the player, so that nobody is offered what they sell themselves. Null while it is not known.</summary>
        public string Player;
        /// <summary>Why a purchase out of this row does not count for a run that is open, as a sentence, or null.</summary>
        public Func<MarketListingRow, string> NotForTheRun = _ => null;

        internal const string OneIsOut = "A trade is on its way. The amounts follow when it is done.";

        private bool IsQuest(string slug) => QuestGood.Length > 0 && string.Equals(slug, QuestGood, StringComparison.OrdinalIgnoreCase);

        internal void AddTo(TacSimTalkGroups groups)
        {
            if (Trade == null || Trade.Listings.Count == 0) return;
            groups.Counter.AddRange(Sales());
            if (!QuestSells) groups.Counter.AddRange(Purchases());
            // The server takes one act of a player at a time, and what is left to trade is not known before the board was read again.
            if (groups.Counter.Count == 0 || Trade.TradesOut.Length == 0) return;
            groups.CounterNote = OneIsOut;
            foreach (var act in groups.Counter) act.Command = act.Reason = null;
        }

        private IEnumerable<TacSimAct> Sales()
        {
            var goods = new List<string>();
            if (QuestSells && QuestGood.Length > 0) goods.Add(QuestGood);
            foreach (var lot in Trade.CargoLots ?? new List<HoldCargoLot>())
            {
                if (lot == null || lot.Quantity <= 0 || string.IsNullOrEmpty(lot.GoodId)) continue;
                string slug = lot.GoodId.Trim().ToLowerInvariant();
                goods.Add(slug.Substring(slug.LastIndexOf(':') + 1));
            }
            int made = 0;
            foreach (string slug in goods.Where(slug => slug.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (made == Most) yield break;
                var sale = TacSimSale.Of(Trade, slug, Rows, forQuest: IsQuest(slug) && QuestSells);
                if (sale == null) continue;
                var row = sale.OnBoard ?? sale.Bid;
                string what = AmountOf(row, slug, sale.Units);
                made++;
                var act = Made($"sell:{sale.Bid.ListingId}", $"Sell {what}", "+" + Gets(sale), IsQuest(slug) && QuestSells, isIncome: true,
                    $"sells {what} {(row.IsPersonal && !string.IsNullOrEmpty(row.VendorName) ? $"to {row.VendorName}" : $"at {PlaceOf(row)}")} for {TacSimKitWords.Credits(sale.GrossMinor)}{Taken(sale)}",
                    TacSimTradeAndShipState.SellCommandFor(sale.Bid, sale.Units, false));
                if ((Trade.IsClearedToLeave ? TacSimTradeActs.ClearedReason : sale.BlockedText) is { } why) (act.Command, act.Reason) = (null, why);
                yield return act;
            }
        }

        /// <summary>What the player gets: to the part of a credit where nothing is taken off it, and else in whole credits.</summary>
        internal static string Gets(TacSimSale sale) => TacSimKitWords.Credits(TacSimSale.Said(sale.NetMinor, sale.GrossMinor));

        /// <summary>`, of which you get about 8,092 cr after what the port takes`, or nothing.</summary>
        internal static string Taken(TacSimSale sale)
        {
            if (!sale.IsEstimate) return string.Empty;
            string who = sale.PortTakesMinor == 0L ? "the Co-op's share" : sale.CoopTakesMinor == 0L ? "what the port takes" : "what the port and the Co-op take";
            return $", of which you get about {Gets(sale)} after {who}";
        }

        private IEnumerable<TacSimAct> Purchases()
        {
            long reserve = Trade.EstimateRouteSupplyReserveMinor(FuelNeeded, StoresNeeded);
            // Nobody can buy what they sell themselves.
            var rows = string.IsNullOrEmpty(Player) ? Rows : Rows.FindAll(row => row != null && !(row.IsPersonal && string.Equals(row.VendorName, Player, StringComparison.OrdinalIgnoreCase)));
            int made = 0;
            foreach (string slug in new[] { QuestGood }.Concat(Goods).Where(slug => !string.IsNullOrEmpty(slug)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (made == Most) yield break;
                // What a person sells counts for no quest, whatever it costs.
                var ask = TacSimGameCoordinator.FindBestVendorAskListing(IsQuest(slug) ? rows.FindAll(row => row != null && !row.IsOfPerson) : rows, slug, null);
                if (ask == null) continue;
                bool forQuest = IsQuest(slug) && QuestAmount > 0;
                int amount = Trade.ComputeFuelSafeVendorQuickBuyQty(ask, slug, Wanted(slug, forQuest), forQuest, reserve, out bool isTopUp, out bool isFull, out bool keepsFuel);
                if (amount <= 0 || isFull) continue;
                string what = AmountOf(ask, slug, amount), price = TacSimKitWords.Credits(ask.UnitPriceMinor * amount);
                made++;
                var act = Made($"buy:{ask.ListingId}", $"{(isTopUp && !IsQuest(slug) ? "Top up" : "Buy")} {what}", price, IsQuest(slug), isIncome: false,
                    $"buys {what} {(ask.IsPersonal && !string.IsNullOrEmpty(ask.VendorName) ? $"from {ask.VendorName}" : $"at {PlaceOf(ask)}")} for {price}{(keepsFuel ? ", with the fuel for the trip reserved" : string.Empty)}{(NotForTheRun(ask) is { } note ? $". {note}" : string.Empty)}",
                    Trade.FormatOneClickAtomicBuyCommand(ask.ListingId, amount, ask.UnitPriceMinor));
                if (Trade.IsClearedToLeave) (act.Command, act.Reason) = (null, TacSimTradeActs.ClearedReason);
                yield return act;
            }
        }

        /// <summary>
        /// How much of a good is wanted. Of fuel and stores it is also what the next voyage takes, so that nobody comes back for the rest.
        /// </summary>
        private int Wanted(string slug, bool forQuest)
        {
            bool isFuel = slug.Equals("propellant", StringComparison.OrdinalIgnoreCase), isStores = slug.Equals("provisions", StringComparison.OrdinalIgnoreCase);
            int needed = isFuel ? FuelNeeded : isStores ? StoresNeeded : 0;
            if (!forQuest) return Mathf.Max(UsualAmount(slug), needed);
            // Both are what is still missing aboard.
            return needed <= 0 ? QuestAmount : Mathf.Max(QuestAmount, needed - Mathf.Max(0, isFuel ? Trade.TankTonnes : Trade.StoresCrewDays));
        }

        private static int UsualAmount(string slug)
        {
            switch (slug.Trim().ToLowerInvariant())
            {
                case "provisions": return 30;
                case "propellant": return 70;
                case "metals": return 60;
                case "industrial_parts": return 35;
                default: return 10;
            }
        }

        private TacSimAct Made(string id, string label, string price, bool isQuest, bool isIncome, string names, string command) => new TacSimAct
        {
            Id = id, Label = label, Price = price, Kind = isQuest ? TacSimKitKind.Quest : TacSimKitKind.Normal, IsIncome = isIncome, Names = names, Command = command,
            // Without a board that was asked for nothing says when the trade is done.
            Reads = Trade.BoardView.State == PortSectionState.Data ? () => Trade.BoardView : (Func<PortSectionView>)null,
            After = () =>
            {
                Ask?.Invoke();
                Trade.NoteTradeSent(command);
            },
        };

        private static string AmountOf(MarketListingRow row, string slug, int amount)
        {
            string good = TacSimReference.HasGood(row.GoodCode) ? row.GoodCode : slug;
            string unit = TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : "t";
            return $"{TacSimFeedWords.Amount(amount, unit)} {TacSimShops.ShortLabel(string.IsNullOrEmpty(row.ItemName) ? slug.Replace('_', ' ') : row.ItemName)}";
        }

        private string PlaceOf(MarketListingRow row) => Trade.ShopNamed(row.Shop)?.Name ?? (string.IsNullOrEmpty(row.VendorName) ? "this port" : row.VendorName);
    }
}
