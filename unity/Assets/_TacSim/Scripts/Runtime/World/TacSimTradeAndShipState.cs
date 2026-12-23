using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.World
{
    [Serializable]
    public sealed class MarketListingRow
    {
        public ulong ListingId;
        public string ItemName;
        public string GoodCode;
        public int Quantity;
        public long UnitPriceMinor;
        public string UnitPriceText;
        public decimal UnitPriceMajor;
        public string Venue;
        public string VendorName;
        public bool IsPersonal;
        public bool IsWantedBid;
        public bool IsFunded = true;
        /// <summary>The server sells this lot only whole (`is_exact_lot`).</summary>
        public bool SoldWhole;
    }

    [Serializable]
    public sealed class HoldCargoLot
    {
        public string GoodId;
        public string Label;
        public string Category;
        public string Unit;
        public string Stowage;
        public int Quantity;
        /// <summary>What one `@inv/move` can take: 0 for a part and for a sealed lot.</summary>
        public int MovableQuantity;
        public int UnitMassKg;
        public int UnitVolumeL;
        public long TotalMassKg;
        public long TotalVolumeL;
        public long ReferenceMinor;
        public string Note;
        public long? AvgCostMinor;
        public string AvgCostText;
        public long? TotalCostMinor;
        public string TotalCostText;
        /// <summary>`purchased`, `mixed`, `mined` or `unknown`. With `unknown` the costs are null.</summary>
        public string CostSource;
        public bool IsSupply;

        /// <summary>
        /// What one unit cost its owner, as the server says it: 0 when they mined it, and null when the
        /// cost is unknown. No profit can be worked out from an unknown cost (B-040).
        /// </summary>
        public long? UnitCostMinor =>
            CostSource == "unknown" ? null
            : CostSource == "mined" ? 0L
            : AvgCostMinor;

        /// <summary>What a delivery can take: the loose units, or every part. Never a sealed lot.</summary>
        public int DeliverableQuantity =>
            TacSimTradeAndShipState.IsPartGood(GoodId) ? Quantity : MovableQuantity;

        /// <summary>What one sale can take: the loose units, or one part, for parts sell one at a time.</summary>
        public int SellableQuantity =>
            TacSimTradeAndShipState.IsPartGood(GoodId) ? Math.Min(1, Quantity) : MovableQuantity;
    }

    /// <summary>A price, and the units that trade at it.</summary>
    public readonly struct PricedUnits
    {
        public readonly long UnitMinor;
        public readonly int Quantity;

        public PricedUnits(long unitMinor, int quantity)
        {
            UnitMinor = unitMinor;
            Quantity = quantity;
        }

        /// <summary>
        /// What <paramref name="quantity"/> units come to against <paramref name="levels"/>, best price
        /// first: no more at a price than it covers.
        /// </summary>
        public static long PriceFromBook(IReadOnlyList<PricedUnits> levels, int quantity, out int filled)
        {
            filled = 0;
            long total = 0L;
            for (int i = 0; i < levels.Count; i++)
            {
                int take = Math.Min(Math.Max(0, quantity - filled), Math.Max(0, levels[i].Quantity));
                filled += take;
                total += take * levels[i].UnitMinor;
            }
            return total;
        }

        /// <summary>
        /// What <paramref name="quantity"/> units come to at this price alone. Offers are ranked by it, so
        /// that a high price for a unit or two never hides the port that takes them all.
        /// </summary>
        public long Worth(int quantity) => UnitMinor * Math.Min(Math.Max(0, quantity), Math.Max(0, Quantity));

        /// <summary>How many units a budget pays for, from <paramref name="levels"/>, cheapest first.</summary>
        public static int UnitsWithinBudget(IReadOnlyList<PricedUnits> levels, long budgetMinor)
        {
            long units = 0L;
            for (int i = 0; i < levels.Count; i++)
            {
                long take = Math.Min(Math.Max(0, levels[i].Quantity), Math.Max(0L, budgetMinor / levels[i].UnitMinor));
                units += take;
                budgetMinor -= take * levels[i].UnitMinor;
            }
            return (int)Math.Min(int.MaxValue, units);
        }
    }

    [Serializable]
    public sealed class PortBulletinQuote
    {
        public string Venue;
        public string PortId;
        public string PortName;
        public string GoodCode;
        public long? BestBidMinor;
        public string BestBidText;
        /// <summary>Units wanted at the best bid (`best_bid_qty`), not at every price.</summary>
        public int BidQuantity;
        public long? BestAskMinor;
        public string BestAskText;
        /// <summary>Units on offer at the best ask (`best_ask_qty`), not at every price.</summary>
        public int AskQuantity;
        public bool IsCurrentPort;
    }

    public struct ProfitableCorridorLoadPlan
    {
        public MarketListingRow Ask;
        public int Quantity;
        public string DestinationPortId;
        public string DestinationLabel;
        public long TotalCostMinor;
        public long EstimatedProfitMinor;
        public long UnitProfitCr;
        public long ReservedFuelMinor;
        public long RemoteUnitBidMinor;
        public bool IsBulletinBacked;
    }

    public struct SellableCargoOffer
    {
        public MarketListingRow Bid;
        public int HeldQuantity;
        public int SellQuantity;
        public string Unit;
        public long GrossMinor;
        public bool SellAll;
    }

    public struct DestinationCargoPayout
    {
        public string DestinationLabel;
        public int TotalTonnes;
        public long EstimatedGrossMinor;
        public string ItemSummary;
    }

    public struct RouteSupplyTopUpItem
    {
        public string Slug;
        public int HaveQuantity;
        public int NeedQuantity;
        public int BuyQuantity;
        public string Unit;
        public MarketListingRow Ask;
        public long CostMinor;
    }

    public struct RouteSupplyTopUpPlan
    {
        public string DestinationLabel;
        public bool HasFuel;
        public RouteSupplyTopUpItem Fuel;
        public bool HasStores;
        public RouteSupplyTopUpItem Stores;
        public bool CanBuyAll;
        public long TotalCostMinor;
    }

    public struct DockedTurnaroundPlan
    {
        public int FuelHaveTonnes;
        public int FuelTargetTonnes;
        public int FuelMissingTonnes;
        public bool HasFuelBuy;
        public RouteSupplyTopUpItem FuelBuy;
        public string FuelBuyCommand;

        public int StoresHaveDays;
        public int StoresTargetDays;
        public int StoresMissingDays;
        public bool HasStoresBuy;
        public RouteSupplyTopUpItem StoresBuy;
        public string StoresBuyCommand;

        public bool BothSuppliesReady;
        public bool CanBuyAll;
        public long TotalCostMinor;
    }

    public enum TradeStateDeltaKind
    {
        Credits = 0,
        Cargo = 1,
        Propellant = 2,
        Provisions = 3
    }

    public readonly struct TradeStateDelta
    {
        public readonly TradeStateDeltaKind Kind;
        public readonly string Label;
        public readonly long DeltaValue;
        public readonly bool IsPositive;
        public readonly string FormattedText;

        public TradeStateDelta(TradeStateDeltaKind kind, string label, long deltaValue, string formattedText)
        {
            Kind = kind;
            Label = label ?? string.Empty;
            DeltaValue = deltaValue;
            IsPositive = deltaValue > 0;
            FormattedText = formattedText ?? string.Empty;
        }
    }

    /// <summary>
    /// Authoritative client trade, credit, hold-gauge, and sailing-plan state for the
    /// Visual Commodity Exchange, Dual Mass/Volume Hold Bars, and Sailing Plan Builder.
    /// Consumes structured `port.trade` panel keyframes (with post-spread pricing, pagination,
    /// and correlated `open_quotes` verification before `+market/accept`), with safe fallback
    /// line parsing for older servers.
    /// </summary>
    public sealed class TacSimTradeAndShipState
    {
        private static readonly Regex ListingRegex = new Regex(
            @"^#(\d+)\s+(.+?)\s+[—\-]+\s+(wanted\s+)?(\d+)\s+[×x]\s+([^\s\[]+)\s+\[([^\]]+)\](?:\s+(?:at|by)\s+(.+?))?(\s+[—\-]+\s+not buying)?(\s+\(hidden\))?\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ShipHoldSummaryRegex = new Regex(
            @"cargo\s+(\d+)\s*/\s*(\d+)\s*t\s*[·|]\s*([\d.]+)\s*/\s*(\d+)\s*m(?:³|3)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex TankPairRegex = new Regex(
            @"(?:tank|TANKAGE)\s+(\d+)\s*/\s*(\d+)\s*t|reaction mass,\s*(\d+)\s+of\s+(\d+)\s*t",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex LockerPairRegex = new Regex(
            @"(?:locker|STORES)\s+(\d+)\s*/\s*(\d+)\s*crew-days|voyage provisions,\s*(\d+)\s+of\s+(\d+)\s*crew-days",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex LoadCellTotalRegex = new Regex(
            @"^\s*TOTAL:\s*(\d+)\s*t\s*[·|]\s*([\d.]+)\s*m(?:³|3)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex LoadCellLimitRegex = new Regex(
            @"^\s*LIMIT:\s*(\d+)\s*t\s*[·|]\s*(\d+)\s*m(?:³|3)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AvailableCreditRegex = new Regex(
            @"(\d[\d,]*\.\d{2}\s*cr|\d[\d,]*\s*cr)\s+available\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex CreditAmountRegex = new Regex(
            @"(\d[\d,]*\.\d{2}\s*cr|\d[\d,]*\s*cr)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The server's own lines on a hull, each from its first word to its last (`tacsim/src/port/ship.rs`,
        // `voyage.rs`). A name, a note or an invitation that only holds such words moves no hull.
        // A hull's name is as the Registry admits it (`port/coop.rs`, `name_shape_ok`).
        private const string HullName = @"(?<hull>[A-Za-z][A-Za-z0-9 '.-]{0,31})";
        // A port's name, or a cluster's with its id: `Ceres Halo (ceres_halo)` (`voyage.rs`, `venue_name`).
        private const string Destination = @"[^.,;()]+(?: \([a-z0-9_.]+\))?";
        private const string Departs = @"(?:; departs \d\d:\d\d UTC \(in [^()]+\))?\.\r?$";

        private static readonly Regex ShipUnderWayRegex = new Regex(
            "^" + HullName + @" \([^()]+\): under way for (" + Destination + @"), leg (\d+) of (\d+); arrives in ([0-9.]+) IC days(?:, about ([^.]+))?\.\r?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

        private static readonly Regex ClearanceGrantedUnderWayRegex = new Regex(
            @"^Clearance granted\. .+ crew-days committed; the " + HullName + @" is under way for (" + Destination + @"), arrival in ([0-9.]+) IC days\.\r?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

        private static readonly Regex ShipClearedRegex = new Regex(
            "^(?:" + HullName + @" \([^()]+\): |Aboard the " + HullName + @" \([^()]+\), |The " + HullName +
            @" is )cleared for (" + Destination + @")(?:; the lock is sealing|; nothing leaves the bay)?\.\r?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

        private static readonly Regex ShipAtPortRegex = new Regex(
            "^(?:" + HullName + @" docks at (?<port>[^.,;()]+)\.\r?$" +
            @"|\d\d:\d\d UTC " + HullName + @" (?:docked|settled on the pad) at (?<port>[^.,;()]+)[^.;()]*\." +
            "|" + HullName + @" \([^()]+\): (?:docked|settled on the pad at) (?<port>[^.,;()]+)[^.;()]*" + Departs +
            "|Aboard the " + HullName + @" \([^()]+\), (?:docked|settled on the pad) at (?<port>[^.,;()]+)" + Departs + ")",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

        /// <summary>Whether this is the server's own word that the hull stands at a port or on a pad.</summary>
        public static bool IsHullAtPortLine(string line, string ownHull = "") =>
            line != null && IsOfHull(ShipAtPortRegex.Match(line), ownHull);

        /// <summary>
        /// Whether the line matched and names this hull. A player may own several, and `+ship` lists them all.
        /// With no name known, any hull will do.
        /// </summary>
        private static bool IsOfHull(Match match, string ownHull) =>
            match.Success && (string.IsNullOrEmpty(ownHull) ||
                string.Equals(match.Groups["hull"].Value, ownHull, StringComparison.OrdinalIgnoreCase));

        private static readonly Regex OrbitalPingHeaderRegex = new Regex(
            @"^Prospecting\s+ping\s+in\s+(.+?)\s*\((Core|Frontier)\s+zone\):?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex OrbitalPingRockRegex = new Regex(
            @"^Block\s+([A-Z])\s+\(`([^`]+)`\s+(C-TYPE|S-TYPE|M-TYPE)\):\s*range\s+(\d+)\s*m,\s*rel\s+speed\s+([0-9.]+)\s*m/s,\s*reserves\s+\[([^\]]*)\],\s*tenure:\s*(.+?)\.?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex OrbitalReserveEntryRegex = new Regex(
            @"([a-z0-9_]+)\s*=\s*(\d+)\s*t(?:\s*\((\d+)\s*L/t\))?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex OrbitalMineStatusRegex = new Regex(
            @"^Mining\s+status\s+aboard\s+.+?\s+in\s+(.+?)\s*\(`([^`]+)`\):.*?matched=([^,]+),\s*laser=([^,]+(?:\([^)]*\))?),\s*active\s+drones=(\d+)/(\d+),\s*frontier\s+bloom\s+heat=(\d+),\s*`stow\.ore`\s+hold=(\d+)/(\d+)\s*t",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex OrbitalMineStatusLaserRegex = new Regex(
            @"^Block\s+([A-Z])\s*\(([^,]+),\s*(\d+)\s*t",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public enum OrbitalRockTenureKind
        {
            Unknown = 0,
            Commons = 1,
            Open = 2,
            Yours = 3,
            Held = 4
        }

        public struct OrbitalRockReserveEntry
        {
            public string GoodId;
            public int Tonnes;
            public int SpecificVolumeLPerT;
        }

        public sealed class OrbitalRockAssayRecord
        {
            public string RockId = string.Empty;
            public string Alias = string.Empty;
            public string SpectralCode = string.Empty;
            public int RangeM;
            public float RelSpeedMps;
            public List<OrbitalRockReserveEntry> Reserves = new List<OrbitalRockReserveEntry>();
            public OrbitalRockTenureKind TenureKind;
            public string TenureLabel = string.Empty;
            public string TenureRaw = string.Empty;
            public int TotalReserveTonnes
            {
                get
                {
                    int sum = 0;
                    if (Reserves != null)
                    {
                        for (int i = 0; i < Reserves.Count; i++)
                            sum += Mathf.Max(0, Reserves[i].Tonnes);
                    }
                    return sum;
                }
            }
        }

        public struct OrbitalMiningStatusSnapshot
        {
            public bool Active;
            public string ClusterName;
            public string ClusterId;
            public string MatchedRock;
            public bool LaserActive;
            public string LaserRock;
            public string LaserFamily;
            public int LaserYieldTonnes;
            public int ActiveDrones;
            public int MaxDrones;
            public int FrontierBloomHeat;
            public int HoldUsedTonnes;
            public int HoldCapTonnes;
        }

        public List<GoodItemDef> GoodsCatalog { get; private set; }
        public List<MarketListingRow> Listings { get; } = new List<MarketListingRow>();
        public List<HoldCargoLot> CargoLots { get; } = new List<HoldCargoLot>();
        public List<HoldCargoLot> SupplyLots { get; } = new List<HoldCargoLot>();
        public ulong ShipHoldVaultId { get; private set; }
        public bool ShipHoldCharterLocked { get; private set; }
        public bool HasPortLocker { get; private set; }
        /// <summary>
        /// At a port the server sends a locker, open or not. It sends null there only when the goods in
        /// the locker do not read, so null does not mean that there is none (B-432).
        /// </summary>
        public bool PortLockerUnread => !HasPortLocker && !string.IsNullOrEmpty(ActiveVenue);
        public const string LockerUnreadText = "Your port locker cannot be read right now.";
        public bool PortLockerOpen { get; private set; }
        public string PortLockerVenue { get; private set; } = string.Empty;
        public ulong PortLockerVaultId { get; private set; }
        public long PortLockerMassKg { get; private set; }
        public long PortLockerMassLimitKg { get; private set; } = 20000;
        public long PortLockerVolumeL { get; private set; }
        public long PortLockerVolumeLimitL { get; private set; } = 40000;
        public string PortLockerRateText { get; private set; } = "0.00cr";
        public long PortLockerRateMinor { get; private set; }
        public string PortLockerArrearsText { get; private set; } = "0.00cr";
        public long PortLockerArrearsMinor { get; private set; }
        public List<HoldCargoLot> PortLockerItems { get; } = new List<HoldCargoLot>();
        public Dictionary<string, List<PortBulletinQuote>> BulletinByGood { get; } =
            new Dictionary<string, List<PortBulletinQuote>>(StringComparer.OrdinalIgnoreCase);
        public long BulletinPublishedIcDay { get; private set; }
        public long BulletinPublishedIcSecs { get; private set; }
        public long BulletinAgeIcHours { get; private set; }
        public string BulletinCadence { get; private set; } = "daily";
        public bool HasMarketBulletin => BulletinByGood.Count > 0;
        public List<string> SailingOrderLines { get; } = new List<string>();
        public List<string> SailingPlanMetaLines { get; } = new List<string>();
        /// <summary>Whether the server has shown the plan, or its absence, since login.</summary>
        public bool SailingPlanRead { get; private set; }
        public List<string> CoopStatementLines { get; } = new List<string>();
        public List<string> AccountStandingLines { get; } = new List<string>();
        public List<string> PilotConditionLines { get; } = new List<string>();
        public List<string> MiningClaimLines { get; } = new List<string>();
        public string OrbitalAssayClusterId { get; private set; } = string.Empty;
        public string OrbitalAssayClusterName { get; private set; } = string.Empty;
        public string OrbitalAssayZone { get; private set; } = string.Empty;
        public Dictionary<string, OrbitalRockAssayRecord> OrbitalRockAssays { get; } =
            new Dictionary<string, OrbitalRockAssayRecord>(StringComparer.OrdinalIgnoreCase);
        public OrbitalMiningStatusSnapshot OrbitalMiningStatus { get; private set; }
        public List<TacSimDockedHullRef> BerthDockedHulls { get; } = new List<TacSimDockedHullRef>();
        public bool HasAuthoritativeBerthFeed { get; private set; }

        public int SelectedTradeQuantity { get; set; } = 1;
        public bool SelectedSellAll { get; set; }
        public string SelectedDestinationPort { get; set; } = "stickney";
        public bool PreferViaKirkwood { get; set; }

        /// <summary>`CLEARED_INFLIGHT` in `crates/tacsim/src/port/orders.rs`.</summary>
        private static readonly Regex RxClearedInflight = new Regex(@" Order (\d+), being carried out, stays\.$", RegexOptions.Compiled);

        public string ActiveVenue { get; private set; } = string.Empty;
        private string _portName = string.Empty;
        /// <summary>The port here by the server's name for it, or nothing away from a port. A command takes the id instead.</summary>
        public string PortHereName =>
            _portName.Length > 0 ? _portName
            : AboardDockedPortHint.Length > 0 ? AboardDockedPortHint
            : FormatArrivalPortDisplayName(ActiveVenue.Length > 0 ? ActiveVenue : ShipDockedPort);
        public string AboardDockedPortHint { get; private set; } = string.Empty;
        public string ShipDockedPort { get; private set; } = string.Empty;
        public ulong? NextAfterListingId { get; private set; }

        // Review B-88: Shared half-up rounding helpers matching JS `Math.round()`, below zero too (53a B-231),
        // so Unity and Web agree on every `.50` midpoint credit/percent.
        public static long RoundHalfUp(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0L;
            return (long)(value < 0.0 ? Math.Floor(value + 0.5) : Math.Round(value, MidpointRounding.AwayFromZero));
        }

        public static long RoundHalfUp(decimal value)
        {
            return (long)Math.Round(value, MidpointRounding.AwayFromZero);
        }

        public static int RoundHalfUpInt(double value) => (int)RoundHalfUp(value);

        // Review B-78 / B-82 / B-83: Authoritative server proceeds & Port Locker constants
        // (`crates/tacsim/src/port/proceeds.rs:92-109`, `crates/mush-market/src/fees.rs:29-33`,
        // `crates/tacsim/src/port/import_duty.rs:9-10`, `crates/tacsim/src/port/locker.rs:40-42`).
        public const int CoopDefaultSharePermille = 250;
        public const int PersonalListingFeePermille = 10;
        /// <summary>The least listing fee at a port, 10 cr (`berth.rs`, `LISTING_FLOOR_CR`).</summary>
        public const long PersonalListingFeeFloorMinor = 1000L;
        public const int PersonalSaleCutPermille = 30;
        public const int PersonalSaleLevyPermille = 10;
        public const long PortLockerMaxKg = 20000L;
        public const long PortLockerMaxL = 40000L;

        // Review B-198: Fixed Co-op programme reference prices (`ceres_phobos.json:2845`)
        // take precedence over `goods.json` `reference_major` per `proceeds.rs:166-179`.
        private static readonly Dictionary<string, long> CoopFixedReferenceMinor =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                { "metal_ore", 3500L },
                { "ice_ore", 1750L },
            };

        // Review B-198: Corridor reference vendor asks (`ceres_phobos.json:2835-2844`)
        // used by `proceeds.rs:199-222` before falling back to `goods.json` `reference_major`.
        private static readonly Dictionary<string, long> DefaultGoodReferenceMinor =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                { "metals", 20000L },
                { "volatiles", 10000L },
                { "structural_alloys", 45000L },
                { "industrial_parts", 52000L },
                { "propellant", 4000L },
                { "provisions", 1000L },
                { "instrument_boards", 90000L },
                { "carbon_feedstock", 25000L },
                { "metal_ore", 3500L },
                { "ice_ore", 1750L },
                { "carbon_ore", 6000L },
                { "strategic_ore", 80000L },
            };

        public struct SaleProceedsBreakdown
        {
            public long GrossMinor;
            public long CoopShareMinor;
            public long VenueCutMinor;
            public long VenueLevyMinor;
            public long ImportDutyMinor;
            public long TotalDeductionsMinor;
            public long NetProceedsMinor;
        }

        /// <summary>What a personal listing of <paramref name="grossMinor"/> costs to post (53a B-235).</summary>
        public static long PersonalListingFeeMinor(long grossMinor) =>
            grossMinor <= 0L ? 0L : Math.Max(PersonalListingFeeFloorMinor, (grossMinor * PersonalListingFeePermille) / 1000L);

        public long ResolveGoodReferencePriceMinor(string goodCodeOrName, long fallbackBidMinor = 0L)
        {
            string slug = CanonicalCargoGoodSlug(goodCodeOrName);
            if (string.IsNullOrEmpty(slug)) return 0L;
            // 1. Fixed programme reference_minor (`proceeds.rs:166-172`: metal_ore 35cr, ice_ore 17.50cr).
            if (CoopFixedReferenceMinor.TryGetValue(slug, out long fixedRef) && fixedRef > 0L)
                return fixedRef;
            // 2. Explicit reference carried on live cargo lot.
            if (CargoLots != null)
            {
                for (int i = 0; i < CargoLots.Count; i++)
                {
                    var lot = CargoLots[i];
                    if (lot == null || lot.ReferenceMinor <= 0L) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (string.Equals(g, slug, StringComparison.OrdinalIgnoreCase))
                        return lot.ReferenceMinor;
                }
            }
            // 3. Corridor reference vendor ask (`proceeds.rs:199-222`).
            if (DefaultGoodReferenceMinor.TryGetValue(slug, out long builtIn) && builtIn > 0L)
                return builtIn;
            // 4. `goods.json` `reference_major` baseline (`proceeds.rs:224-240`).
            var def = FindGoodByNameOrCode(slug);
            if (def != null && def.ReferencePriceCr > 0)
                return (long)def.ReferencePriceCr * 100L;
            if (slug.EndsWith("_ore", StringComparison.OrdinalIgnoreCase) && fallbackBidMinor > 0L)
                return fallbackBidMinor / 2L;
            return 0L;
        }

        /// <summary>
        /// Review B-198: Import duty reference price (`crates/tacsim/src/port/import_duty.rs:74-82`)
        /// ALWAYS uses `goods.json` `reference_major` first rather than Co-op `programme.reference_minor`.
        /// </summary>
        public long ResolveImportDutyReferencePriceMinor(string goodCodeOrName)
        {
            string slug = CanonicalCargoGoodSlug(goodCodeOrName);
            if (string.IsNullOrEmpty(slug)) return 0L;
            var def = FindGoodByNameOrCode(slug);
            if (def != null && def.ReferencePriceCr > 0)
                return (long)def.ReferencePriceCr * 100L;
            if (CargoLots != null)
            {
                for (int i = 0; i < CargoLots.Count; i++)
                {
                    var lot = CargoLots[i];
                    if (lot == null || lot.ReferenceMinor <= 0L) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (string.Equals(g, slug, StringComparison.OrdinalIgnoreCase))
                        return lot.ReferenceMinor;
                }
            }
            return DefaultGoodReferenceMinor.TryGetValue(slug, out long builtIn) && builtIn > 0L ? builtIn : 0L;
        }

        public static SaleProceedsBreakdown ComputeSaleNetProceeds(
            long unitPriceMinor,
            int quantity,
            long referenceMinor = 0L,
            bool charterLocked = false,
            int? coopSharePermille = null,
            bool isPersonal = false,
            int importDutyPermille = 0,
            long? dutyReferenceMinor = null)
        {
            int qty = Math.Max(0, quantity);
            long unitPrice = Math.Max(0L, unitPriceMinor);
            long grossMinor = unitPrice * qty;
            if (grossMinor <= 0L)
                return default;

            long refMinor = Math.Max(0L, referenceMinor);
            long dutyRefMinor = Math.Max(0L, dutyReferenceMinor ?? refMinor);
            int permille = coopSharePermille.HasValue && coopSharePermille.Value >= 0
                ? Math.Min(900, coopSharePermille.Value)
                : (charterLocked ? CoopDefaultSharePermille : 0);
            long coopShareMinor = (permille > 0 && refMinor > 0L && unitPrice > refMinor)
                ? ((unitPrice - refMinor) * qty * permille) / 1000L
                : 0L;
            long venueCutMinor = isPersonal
                ? (grossMinor * PersonalSaleCutPermille) / 1000L
                : 0L;
            long venueLevyMinor = isPersonal
                ? (grossMinor * PersonalSaleLevyPermille) / 1000L
                : 0L;
            int dutyPermille = Math.Max(0, importDutyPermille);
            long importDutyMinor = (dutyPermille > 0 && dutyRefMinor > 0L)
                ? Math.Min(grossMinor, (dutyRefMinor * qty * dutyPermille) / 1000L)
                : 0L;
            long totalDeductions = Math.Min(grossMinor, coopShareMinor + venueCutMinor + venueLevyMinor + importDutyMinor);
            return new SaleProceedsBreakdown
            {
                GrossMinor = grossMinor,
                CoopShareMinor = coopShareMinor,
                VenueCutMinor = venueCutMinor,
                VenueLevyMinor = venueLevyMinor,
                ImportDutyMinor = importDutyMinor,
                TotalDeductionsMinor = totalDeductions,
                NetProceedsMinor = Math.Max(0L, grossMinor - totalDeductions)
            };
        }

        // Live hull capacity gauges
        public bool HasAuthoritativeStowage { get; private set; }
        /// <summary>The last frame had no ship, so there is no hold and no tank (53a B-276). Before a frame the limits are a Dray's.</summary>
        public bool HasNoShip => !HasAuthoritativeStowage && string.IsNullOrEmpty(ShipHullId) && HoldMassLimitTonnes == 0 && TankLimitTonnes == 0;
        public long HoldMassKg { get; private set; }
        public long HoldMassLimitKg { get; private set; }
        public long HoldVolumeL { get; private set; }
        public long HoldVolumeLimitL { get; private set; }
        public int HoldMassTonnes { get; private set; }
        public int HoldMassLimitTonnes { get; private set; } = 100;
        public float HoldVolumeM3 { get; private set; }
        public float HoldVolumeLimitM3 { get; private set; } = 120f;
        public int TankTonnes { get; private set; }
        public int TankLimitTonnes { get; private set; } = 80;
        public int StoresCrewDays { get; private set; }
        public int StoresLimitCrewDays { get; private set; } = 120;
        public string CreditsText { get; private set; } = "— cr";
        public long CreditsMinor { get; private set; }
        private bool _hasExplicitCredits;
        public bool HasCreditBalance =>
            _hasExplicitCredits ||
            CreditsMinor > 0L ||
            (!string.IsNullOrWhiteSpace(CreditsText) &&
             !string.Equals(CreditsText.Trim(), "— cr", StringComparison.Ordinal) &&
             !string.Equals(CreditsText.Trim(), "-- cr", StringComparison.Ordinal));

        /// <summary>
        /// The helm hull as `#&lt;dbref&gt;` (the `port.trade` frame's `ship.hull_id`), or empty with no helm hull.
        /// `+escort/post` takes exactly this word.
        /// </summary>
        public string ShipHullId { get; private set; } = string.Empty;
        public string ShipHullName { get; private set; } = string.Empty;
        public string ShipHullClass { get; private set; } = string.Empty;
        public string ShipUnitId { get; private set; } = string.Empty;

        // Active voyage / passage ETA (hydrated from structured `port.trade` `ship.voyage` or `+ship` lines)
        public bool IsVoyageUnderWay { get; private set; }
        public bool IsVoyageDeparting { get; private set; }
        public bool HasActiveVoyage => IsVoyageUnderWay || IsVoyageDeparting;
        public string VoyageOrigin { get; private set; } = string.Empty;
        public string VoyageDestination { get; private set; } = string.Empty;
        public int VoyageLeg { get; private set; }
        public int VoyageTotalLegs { get; private set; }
        public string VoyageEtaIcDays { get; private set; } = string.Empty;
        public string VoyageEtaUtc { get; private set; } = string.Empty;
        public string VoyageSummary { get; private set; } = string.Empty;
        public long VoyageEtaRealSeconds { get; private set; } = -1;
        public int VoyageProgressPermille { get; private set; }
        public float VoyageCapturedAtUnscaledTime { get; private set; } = -1f;
        public string RecentArrivalPort { get; private set; } = string.Empty;

        public void ClearRecentArrival()
        {
            if (string.IsNullOrEmpty(RecentArrivalPort)) return;
            RecentArrivalPort = string.Empty;
            OnStateChanged?.Invoke();
        }

        private static double ResolvePortOrbitalAu(string rawPort)
        {
            if (string.IsNullOrWhiteSpace(rawPort)) return 2.77;
            string s = rawPort.Trim().ToLowerInvariant();
            if (s.Contains("luna") || s.Contains("aitken")) return 1.0;
            if (s.Contains("mars") || s.Contains("phobos") || s.Contains("stickney") ||
                s.Contains("deimos") || s.Contains("voltaire") || s.Contains("isidis")) return 1.52;
            if (s.Contains("titan") || s.Contains("ligeia")) return 9.54;
            return 2.77;
        }

        /// <summary>
        /// Wave L: Computes realistic one-way light-delay relay lag (seconds) along a corridor leg
        /// to the nearest major port hub (~499s per AU).
        /// </summary>
        public static int ComputeCorridorLightLagSeconds(string originPort, string destPort, float progress01)
        {
            double p = Math.Max(0.0, Math.Min(1.0, progress01));
            double r0 = ResolvePortOrbitalAu(originPort);
            double r1 = ResolvePortOrbitalAu(destPort);
            double spanAu = Math.Abs(r1 - r0);
            double distToHubAu = spanAu > 0.01 ? Math.Min(p, 1.0 - p) * spanAu : 0.02 * Math.Sin(p * Math.PI);
            return Math.Max(1, (int)Math.Round(distToHubAu * 499.0));
        }

        /// <summary>
        /// Wave L: Formats light-delay relay lag (`+42s lag` or `+5m 12s lag`).
        /// </summary>
        public static string FormatLightLagText(int lagSeconds)
        {
            int sec = Math.Max(1, lagSeconds);
            if (sec < 60) return $"+{sec}s lag";
            int m = sec / 60;
            int s = sec % 60;
            return s > 0 ? $"+{m}m {s}s lag" : $"+{m}m lag";
        }

        public static string FormatArrivalPortDisplayName(string rawPort)
        {
            if (string.IsNullOrWhiteSpace(rawPort)) return string.Empty;
            string low = rawPort.Trim().ToLowerInvariant();
            if (low == "ceres" || low.Contains("ceres")) return "Ceres Freeport";
            if (low == "stickney" || low.Contains("stickney")) return "Stickney Yards";
            if (low == "luna" || low.Contains("aitken")) return "Aitken Highport";
            if (low == "deimos" || low.Contains("voltaire")) return "Voltaire Anchorage";
            if (low == "titan" || low.Contains("ligeia")) return "Ligeia Terminal";
            if (low == "isidis" || low.Contains("isidis")) return "Isidis Concession";
            return rawPort.Trim();
        }

        /// <summary>
        /// Returns all stowed items across cargo hold and ship supplies (propellant / provisions),
        /// synthesizing supply entries from tank/locker gauges when connected to older servers.
        /// </summary>
        public List<HoldCargoLot> GetAllStowedItems()
        {
            var result = new List<HoldCargoLot>(CargoLots.Count + SupplyLots.Count + 2);
            for (int i = 0; i < CargoLots.Count; i++)
            {
                if (CargoLots[i] != null && CargoLots[i].Quantity > 0)
                    result.Add(CargoLots[i]);
            }
            bool hasPropSupply = false;
            bool hasProvSupply = false;
            for (int i = 0; i < SupplyLots.Count; i++)
            {
                var s = SupplyLots[i];
                if (s == null || s.Quantity <= 0) continue;
                string slug = CanonicalCargoGoodSlug(s.GoodId);
                if (slug == "propellant") hasPropSupply = true;
                else if (slug == "provisions") hasProvSupply = true;
                result.Add(s);
            }
            if (!hasPropSupply && TankTonnes > 0)
                result.Add(BuildFallbackHoldLot("propellant", "reaction mass", TankTonnes, isSupply: true));
            if (!hasProvSupply && StoresCrewDays > 0)
                result.Add(BuildFallbackHoldLot("provisions", "voyage provisions", StoresCrewDays, isSupply: true));
            return result;
        }

        public List<PortBulletinQuote> GetBulletinQuotesForGood(string goodCodeOrName)
        {
            string slug = CanonicalCargoGoodSlug(goodCodeOrName);
            if (!string.IsNullOrEmpty(slug) && BulletinByGood.TryGetValue(slug, out var list) && list != null)
                return list;
            string rawNorm = NormalizeGoodSlug(goodCodeOrName);
            if (!string.IsNullOrEmpty(rawNorm) && BulletinByGood.TryGetValue(rawNorm, out var rawList) && rawList != null)
                return rawList;
            return null;
        }

        /// <summary>The port whose bid pays the most for <paramref name="qty"/> units: for one unit, the highest bid.</summary>
        public bool TryGetBestBulletinBid(string goodCodeOrName, out PortBulletinQuote bestBid, bool excludeCurrentPort = false, int qty = 1)
        {
            bestBid = null;
            long bestWorth = 0L;
            var quotes = GetBulletinQuotesForGood(goodCodeOrName);
            if (quotes == null || quotes.Count == 0)
                return false;
            for (int i = 0; i < quotes.Count; i++)
            {
                var q = quotes[i];
                if (q == null || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0 || q.BidQuantity <= 0)
                    continue;
                if (excludeCurrentPort && q.IsCurrentPort)
                    continue;
                long worth = new PricedUnits(q.BestBidMinor.Value, q.BidQuantity).Worth(qty);
                if (worth <= bestWorth) continue;
                bestWorth = worth;
                bestBid = q;
            }
            return bestBid != null;
        }

        /// <summary>
        /// Formats a daily published resale hint for an Ask row using live `market_bulletins`,
        /// falling back cleanly to static corridor hints if no daily bulletin has arrived yet.
        /// </summary>
        public string FormatBulletinResaleHint(string venue, string goodSlug, long askUnitPriceMinor = 0)
        {
            if (TryGetBestBulletinBid(goodSlug, out var bestBid, excludeCurrentPort: true) &&
                bestBid.BestBidMinor.HasValue && bestBid.BestBidMinor.Value > 0)
            {
                long bidMinor = bestBid.BestBidMinor.Value;
                string bidTxt = !string.IsNullOrEmpty(bestBid.BestBidText)
                    ? bestBid.BestBidText
                    : $"{bidMinor / 100.0:0}cr";
                if (askUnitPriceMinor > 0)
                {
                    long deltaMinor = bidMinor - askUnitPriceMinor;
                    if (deltaMinor > 0)
                        return $"→ {bestBid.PortName} ({bidTxt} bid, +{deltaMinor / 100.0:0}cr)";
                }
                return $"→ {bestBid.PortName} ({bidTxt} bid)";
            }
            return FormatCorridorMarginHint(venue, goodSlug, askUnitPriceMinor);
        }

        /// <summary>
        /// Wave LU: Resolves the weighted average unit cost basis and source ("purchased" / "mined")
        /// for a held cargo or supply commodity so Standing Bids and the Vendor Hold pane can display
        /// live P/L previews before selling.
        /// </summary>
        public bool TryGetHoldCostBasis(string goodCodeOrName, out long avgCostMinor, out string costSource)
        {
            return TryGetHoldCostBasis(goodCodeOrName, out avgCostMinor, out costSource, out _);
        }

        public bool TryGetHoldCostBasis(string goodCodeOrName, out long avgCostMinor, out string costSource, out int basisQty)
        {
            avgCostMinor = 0;
            costSource = "unknown";
            basisQty = 0;
            string want = CanonicalCargoGoodSlug(goodCodeOrName);
            if (string.IsNullOrEmpty(want)) return false;

            long totalWeightedMinor = 0;
            long totalBasisQty = 0;
            bool sawMined = false;
            string boughtSource = string.Empty;

            void ScanList(List<HoldCargoLot> lots)
            {
                if (lots == null) return;
                for (int i = 0; i < lots.Count; i++)
                {
                    var lot = lots[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string slug = CanonicalCargoGoodSlug(lot.GoodId);
                    if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                    if (slug != want) continue;

                    if (!lot.UnitCostMinor.HasValue) continue;
                    totalBasisQty += lot.Quantity;
                    if (lot.CostSource == "mined")
                    {
                        sawMined = true;
                    }
                    else
                    {
                        totalWeightedMinor += lot.UnitCostMinor.Value * lot.Quantity;
                        boughtSource = string.IsNullOrEmpty(lot.CostSource) ? "purchased" : lot.CostSource;
                    }
                }
            }

            ScanList(CargoLots);
            ScanList(SupplyLots);

            if (totalBasisQty <= 0)
                return false;

            basisQty = (int)Math.Min(int.MaxValue, totalBasisQty);
            if (totalWeightedMinor == 0 && sawMined)
            {
                avgCostMinor = 0;
                costSource = "mined";
                return true;
            }

            // Review B-88: Round half-up to match Web `Math.round`.
            avgCostMinor = RoundHalfUp((double)totalWeightedMinor / totalBasisQty);
            costSource = sawMined ? "mixed" : boughtSource;
            return true;
        }

        /// <summary>
        /// Wave LU / Review B-78: Computes live gross revenue and estimated net P/L vs paid/mined
        /// cost basis after server Co-op share and personal-market fee deductions.
        /// </summary>
        public bool TryComputeBidProfitPreview(
            MarketListingRow row,
            int sellQty,
            out long grossMinor,
            out long netProfitMinor,
            out string costSource,
            out bool hasBasis)
        {
            grossMinor = 0;
            netProfitMinor = 0;
            costSource = "unknown";
            hasBasis = false;
            if (row == null || sellQty <= 0) return false;
            long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : RoundHalfUp(row.UnitPriceMajor * 100m);
            if (unitMinor <= 0) return false;

            grossMinor = unitMinor * sellQty;
            long refMinor = ResolveGoodReferencePriceMinor(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName, unitMinor);
            var proceeds = ComputeSaleNetProceeds(
                unitMinor,
                sellQty,
                referenceMinor: refMinor,
                charterLocked: ShipHoldCharterLocked,
                isPersonal: row.IsPersonal);
            if (TryGetHoldCostBasis(row.GoodCode, out long avgBasis, out string src) ||
                TryGetHoldCostBasis(row.ItemName, out avgBasis, out src))
            {
                hasBasis = true;
                costSource = src;
                netProfitMinor = string.Equals(src, "mined", StringComparison.OrdinalIgnoreCase)
                    ? proceeds.NetProceedsMinor
                    : proceeds.NetProceedsMinor - avgBasis * sellQty;
            }
            return true;
        }

        /// <summary>
        /// Wave LU / Review B-78 / B-80: Computes projected total resale profit for buying
        /// <paramref name="buyQty"/> units of an Ask and reselling at the best remote daily bulletin
        /// bid, capped by destination `bid_qty` and net of Co-op charter deductions.
        /// </summary>
        public bool TryComputeAskResaleProfit(
            string venue,
            MarketListingRow row,
            int buyQty,
            out long projectedProfitMinor,
            out string destPortName)
        {
            projectedProfitMinor = 0;
            destPortName = string.Empty;
            if (row == null || row.IsWantedBid || buyQty <= 0) return false;
            long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : RoundHalfUp(row.UnitPriceMajor * 100m);
            if (unitMinor <= 0) return false;

            // Review B-44: Only report projected resale profit backed by live remote Daily Bulletin bids;
            // show nothing when remote prices are unknown (never invent hard-coded corridor bids).
            if (TryGetBestBulletinBid(row.GoodCode, out var bestBid, excludeCurrentPort: true, qty: buyQty) &&
                bestBid.BestBidMinor.HasValue && bestBid.BestBidMinor.Value > unitMinor && bestBid.BidQuantity > 0)
            {
                int sellQty = Math.Min(buyQty, bestBid.BidQuantity);
                long refMinor = ResolveGoodReferencePriceMinor(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName, bestBid.BestBidMinor.Value);
                var proceeds = ComputeSaleNetProceeds(
                    bestBid.BestBidMinor.Value,
                    sellQty,
                    referenceMinor: refMinor,
                    charterLocked: ShipHoldCharterLocked);
                long netProfit = proceeds.NetProceedsMinor - unitMinor * sellQty;
                if (netProfit <= 0L) return false;
                projectedProfitMinor = netProfit;
                destPortName = bestBid.PortName;
                return true;
            }
            return false;
        }

        public string FormatBulletinAgeSummary()
        {
            if (!HasMarketBulletin)
                return "Daily Port Bulletin: awaiting feed";
            string age = BulletinAgeIcHours <= 0 ? "fresh" : $"{BulletinAgeIcHours}h IC ago";
            return $"Daily Port Bulletin · IC Day {BulletinPublishedIcDay} ({age})";
        }

        /// <summary>
        /// Honest corridor reference margin hint for Exchange Ask listings so new traders
        /// can immediately spot profitable Ceres &lt;-&gt; Stickney trade cargo.
        /// </summary>
        public static string FormatCorridorMarginHint(string venue, string goodSlug, long askUnitPriceMinor = 0)
        {
            if (string.IsNullOrWhiteSpace(venue) || string.IsNullOrWhiteSpace(goodSlug))
                return string.Empty;
            string v = venue.Trim().ToLowerInvariant();
            string g = goodSlug.Trim().ToLowerInvariant();
            int colon = g.LastIndexOf(':');
            if (colon >= 0) g = g.Substring(colon + 1);
            g = g.Replace(' ', '_').Replace('-', '_');

            bool isCeres = v.Contains("ceres") || v.Contains("occator") || v.Contains("freeport");
            bool isStickney = v.Contains("stickney") || v.Contains("phobos");

            if (isCeres)
            {
                if (g == "metals" || g == "metal_concentrate" || g == "refined_metals")
                {
                    if (askUnitPriceMinor > 0 && askUnitPriceMinor < 28000)
                    {
                        long deltaCr = (28000 - askUnitPriceMinor) / 100;
                        return $"→ Stickney (~280cr bid, +{deltaCr}cr/t ref)";
                    }
                    return "→ Stickney (~280cr bid ref)";
                }
                if (g == "carbon_ore")
                    return "→ Stickney (mill bid)";
            }
            else if (isStickney)
            {
                if (g == "industrial_parts")
                {
                    if (askUnitPriceMinor > 0 && askUnitPriceMinor < 60000)
                    {
                        long deltaCr = (60000 - askUnitPriceMinor) / 100;
                        return $"→ Ceres (~600cr bid, +{deltaCr}cr/t ref)";
                    }
                    return "→ Ceres (~600cr bid ref)";
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// Wave 170: True when planning between Ceres and Stickney, where players may choose
        /// either the default Wave 168 direct torch corridor or the regulated Kirkwood Depot route.
        /// </summary>
        public static bool SupportsKirkwoodViaOption(string originPort, string destPort)
        {
            if (string.IsNullOrWhiteSpace(destPort)) return false;
            string dest = destPort.Trim().ToLowerInvariant();
            string origin = (originPort ?? string.Empty).Trim().ToLowerInvariant();
            bool destStickney = dest == "stickney" || dest.Contains("stickney") || dest == "phobos";
            bool destCeres = dest == "ceres" || dest.Contains("ceres") || dest.Contains("freeport");
            if (string.IsNullOrEmpty(origin)) return destStickney || destCeres;
            bool origCeres = origin == "ceres" || origin.Contains("ceres") || origin.Contains("freeport");
            bool origStickney = origin == "stickney" || origin.Contains("stickney") || origin == "phobos";
            return (origCeres && destStickney) || (origStickney && destCeres);
        }

        /// <summary>
        /// Wave 170: Formats `+ship/plan`, `+ship/undock`, or `+ship/order depart` with optional
        /// `via=kirkwood` when enabled for an eligible Ceres &lt;-&gt; Stickney corridor pair.
        /// </summary>
        public static string FormatCorridorSailCommand(string verb, string destPort, bool viaKirkwood, string originPort)
        {
            string cleanDest = string.IsNullOrWhiteSpace(destPort) ? "stickney" : destPort.Trim();
            string suffix = viaKirkwood && SupportsKirkwoodViaOption(originPort, cleanDest) ? " via=kirkwood" : string.Empty;
            return $"{verb} {cleanDest}{suffix}";
        }

        /// <summary>
        /// Wave 170: Formats IC transit seconds into compact wall-clock duration at the given IC ratio (default 24:1).
        /// </summary>
        public static string FormatRealTransitDuration(double icSeconds, double icRate = 24.0)
        {
            if (double.IsNaN(icSeconds) || icSeconds <= 0.0) return string.Empty;
            double rate = icRate > 0.0 ? icRate : 24.0;
            int realSec = Math.Max(60, (int)Math.Round(icSeconds / rate, MidpointRounding.AwayFromZero));
            int totalMin = (int)Math.Round(realSec / 60.0, MidpointRounding.AwayFromZero);
            int hours = totalMin / 60;
            int mins = totalMin % 60;
            if (hours <= 0) return $"~{Math.Max(1, mins)}m real";
            if (mins == 0) return $"~{hours}h real";
            return $"~{hours}h {mins:00}m real";
        }

        /// <summary>
        /// The cheapest ask in stock for a good. The caller sets the amount, so a lot that is sold only
        /// whole is passed over.
        /// </summary>
        private MarketListingRow PickCheapestAsk(string wantSlug)
        {
            MarketListingRow best = null;
            for (int i = 0; i < Listings.Count; i++)
            {
                var row = Listings[i];
                if (row == null || row.IsWantedBid || row.SoldWhole || row.Quantity <= 0 || row.UnitPriceMinor <= 0)
                    continue;
                string slug = CanonicalCargoGoodSlug(row.GoodCode);
                if (string.IsNullOrEmpty(slug))
                    slug = CanonicalCargoGoodSlug(row.ItemName);
                if (slug != wantSlug)
                    continue;
                if (best == null ||
                    row.UnitPriceMinor < best.UnitPriceMinor ||
                    (row.UnitPriceMinor == best.UnitPriceMinor && row.ListingId < best.ListingId))
                {
                    best = row;
                }
            }
            return best;
        }

        /// <summary>
        /// Wave 174: Computes exact route propellant &amp; provisions top-up recommendations against
        /// live `sky.chart` burn/crew-day requirements, picking the cheapest in-stock port ask for
        /// each consumable and flagging `CanBuyAll` when both are needed and affordable together.
        /// </summary>
        public bool TryComputeRouteSupplyTopUps(
            int needFuelTonnes,
            int needStoresDays,
            string destinationLabel,
            out RouteSupplyTopUpPlan plan)
        {
            plan = default;
            if (Listings == null || Listings.Count == 0)
                return false;

            plan.DestinationLabel = string.IsNullOrWhiteSpace(destinationLabel)
                ? "Corridor Destination"
                : destinationLabel.Trim();

            if (needFuelTonnes > 0 && TankTonnes < needFuelTonnes)
            {
                var fuelAsk = PickCheapestAsk("propellant");
                if (fuelAsk != null)
                {
                    int buyQty = ComputeSmartQuickBuyQty(fuelAsk, "propellant", needFuelTonnes, false, out _, out _);
                    if (buyQty > 0)
                    {
                        plan.HasFuel = true;
                        plan.Fuel = new RouteSupplyTopUpItem
                        {
                            Slug = "propellant",
                            HaveQuantity = Math.Max(0, TankTonnes),
                            NeedQuantity = needFuelTonnes,
                            BuyQuantity = buyQty,
                            Unit = "t",
                            Ask = fuelAsk,
                            CostMinor = fuelAsk.UnitPriceMinor * buyQty
                        };
                    }
                }
            }

            if (needStoresDays > 0 && StoresCrewDays < needStoresDays)
            {
                var storesAsk = PickCheapestAsk("provisions");
                if (storesAsk != null)
                {
                    int buyQty = ComputeSmartQuickBuyQty(storesAsk, "provisions", needStoresDays, false, out _, out _);
                    if (buyQty > 0)
                    {
                        plan.HasStores = true;
                        plan.Stores = new RouteSupplyTopUpItem
                        {
                            Slug = "provisions",
                            HaveQuantity = Math.Max(0, StoresCrewDays),
                            NeedQuantity = needStoresDays,
                            BuyQuantity = buyQty,
                            Unit = "d",
                            Ask = storesAsk,
                            CostMinor = storesAsk.UnitPriceMinor * buyQty
                        };
                    }
                }
            }

            if (!plan.HasFuel && !plan.HasStores)
                return false;

            plan.TotalCostMinor = (plan.HasFuel ? plan.Fuel.CostMinor : 0L) +
                                  (plan.HasStores ? plan.Stores.CostMinor : 0L);
            // Review B-199: 0 credits with a known balance is broke, NOT unlimited.
            plan.CanBuyAll = plan.HasFuel && plan.HasStores &&
                             (!HasCreditBalance || plan.TotalCostMinor <= CreditsMinor);
            return true;
        }

        /// <summary>
        /// Wave 171: Estimates minor-unit credits to hold back for missing route fuel &amp; provisions
        /// so the 1-click corridor cargo loader never spends a new player's fuel money on cargo.
        /// The prices are those of the asks that the top-up buys from.
        /// </summary>
        public long EstimateRouteSupplyReserveMinor(int needFuelTonnes, int needStoresDays)
        {
            long reserve = 0;
            int missingFuel = Math.Max(0, needFuelTonnes - TankTonnes);
            if (missingFuel > 0)
            {
                int roomFuel = TankLimitTonnes > 0 ? Math.Max(0, TankLimitTonnes - TankTonnes) : missingFuel;
                int buyFuel = Math.Min(missingFuel, roomFuel);
                reserve += (PickCheapestAsk("propellant")?.UnitPriceMinor ?? 0L) * buyFuel;
            }

            int missingStores = Math.Max(0, needStoresDays - StoresCrewDays);
            if (missingStores > 0)
            {
                int roomStores = StoresLimitCrewDays > 0 ? Math.Max(0, StoresLimitCrewDays - StoresCrewDays) : missingStores;
                int buyStores = Math.Min(missingStores, roomStores);
                reserve += (PickCheapestAsk("provisions")?.UnitPriceMinor ?? 0L) * buyStores;
            }
            return reserve;
        }

        /// <summary>
        /// Wave E / Review B-44: Scans all in-stock local Asks against Daily Published Port Bulletins at remote ports,
        /// clamping to hold mass/volume and liquid credits minus `routeReserveMinor`, and returns the top profitable runs.
        /// Returns empty when no live remote bulletin bid is known (never falls back to hard-coded bids).
        /// </summary>
        public List<ProfitableCorridorLoadPlan> ComputeBulletinArbitrageOpportunities(
            int maxResults = 3,
            long routeReserveMinor = 0)
        {
            var results = new List<ProfitableCorridorLoadPlan>();
            if (Listings == null || Listings.Count == 0 || CreditsMinor <= 0)
                return results;

            long reserved = Math.Max(0L, routeReserveMinor);
            long spendable = Math.Max(0L, CreditsMinor - reserved);
            if (spendable <= 0) return results;

            int freeKg = Math.Max(0, (HoldMassLimitTonnes - HoldMassTonnes) * 1000);
            int freeL = Math.Max(0, Mathf.RoundToInt((HoldVolumeLimitM3 - HoldVolumeM3) * 1000f));
            if (freeKg <= 0 || freeL <= 0) return results;

            var bestByKey = new Dictionary<string, ProfitableCorridorLoadPlan>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < Listings.Count; i++)
            {
                var row = Listings[i];
                if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0)
                    continue;
                string canon = CanonicalCargoGoodSlug(row.GoodCode);
                if (string.IsNullOrEmpty(canon)) canon = CanonicalCargoGoodSlug(row.ItemName);
                if (string.IsNullOrEmpty(canon) || canon == "propellant" || canon == "provisions")
                    continue;

                var goodDef = FindGoodByNameOrCode(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                int massPerUnit = goodDef != null && goodDef.MassKgPerUnit > 0 ? goodDef.MassKgPerUnit : 1000;
                int volPerUnit = goodDef != null && goodDef.VolumeLPerUnit > 0 ? goodDef.VolumeLPerUnit : 1200;
                int fitUnits = Math.Min(freeKg / massPerUnit, freeL / volPerUnit);
                if (fitUnits <= 0) continue;
                int affordUnits = (int)Math.Min(int.MaxValue, spendable / row.UnitPriceMinor);
                if (affordUnits <= 0) continue;

                var quotes = GetBulletinQuotesForGood(canon);
                if (quotes != null && quotes.Count > 0)
                {
                    for (int qIdx = 0; qIdx < quotes.Count; qIdx++)
                    {
                        var q = quotes[qIdx];
                        if (q == null || q.IsCurrentPort || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= row.UnitPriceMinor || q.BidQuantity <= 0)
                            continue;
                        long unitMargin = q.BestBidMinor.Value - row.UnitPriceMinor;
                        int qty = Math.Min(row.Quantity, Math.Min(q.BidQuantity, Math.Min(fitUnits, affordUnits)));
                        if (qty <= 0 || (row.SoldWhole && qty < row.Quantity)) continue;
                        string destId = !string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue;
                        string destLbl = !string.IsNullOrEmpty(q.PortName) ? q.PortName : FormatArrivalPortDisplayName(destId);
                        var candidate = new ProfitableCorridorLoadPlan
                        {
                            Ask = row,
                            Quantity = qty,
                            DestinationPortId = destId,
                            DestinationLabel = destLbl,
                            TotalCostMinor = row.UnitPriceMinor * qty,
                            EstimatedProfitMinor = unitMargin * qty,
                            UnitProfitCr = unitMargin / 100,
                            ReservedFuelMinor = reserved,
                            RemoteUnitBidMinor = q.BestBidMinor.Value,
                            IsBulletinBacked = true
                        };
                        string key = $"{canon}->{destId}";
                        if (!bestByKey.TryGetValue(key, out var existing) ||
                            candidate.EstimatedProfitMinor > existing.EstimatedProfitMinor)
                        {
                            bestByKey[key] = candidate;
                        }
                    }
                }
            }

            foreach (var kv in bestByKey)
                results.Add(kv.Value);
            results.Sort((a, b) =>
            {
                int cmp = b.EstimatedProfitMinor.CompareTo(a.EstimatedProfitMinor);
                if (cmp != 0) return cmp;
                return b.UnitProfitCr.CompareTo(a.UnitProfitCr);
            });
            if (maxResults > 0 && results.Count > maxResults)
                results.RemoveRange(maxResults, results.Count - maxResults);
            return results;
        }

        /// <summary>
        /// Wave 171 + Wave E: Computes the best fuel-safe profitable trade cargo load for the current port,
        /// preferring live Daily Port Bulletins across all ports &amp; commodities and falling back to
        /// Ceres &lt;-&gt; Stickney corridor reference rates when bulletins are absent.
        /// </summary>
        public bool TryComputeProfitableCorridorLoad(long routeReserveMinor, out ProfitableCorridorLoadPlan plan)
        {
            plan = default;
            var ops = ComputeBulletinArbitrageOpportunities(maxResults: 1, routeReserveMinor: routeReserveMinor);
            if (ops.Count == 0) return false;
            plan = ops[0];
            return true;
        }

        public static string CanonicalGoodSlug(string raw) => CanonicalCargoGoodSlug(raw);

        public static string FormatVaultMoveCommand(ulong fromVaultId, ulong toVaultId, string goodId, int quantity)
        {
            if (fromVaultId == 0 || toVaultId == 0 || fromVaultId == toVaultId || quantity <= 0)
                return string.Empty;
            string cleanGood = (goodId ?? string.Empty).Trim();
            if (cleanGood.StartsWith("tacsim:", StringComparison.OrdinalIgnoreCase))
                cleanGood = cleanGood.Substring(7);
            if (string.IsNullOrEmpty(cleanGood)) return string.Empty;
            return $"@inv/move {fromVaultId}/{cleanGood}:{quantity}={toVaultId}";
        }

        private static string CanonicalCargoGoodSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            int colon = s.LastIndexOf(':');
            if (colon >= 0 && colon < s.Length - 1)
                s = s.Substring(colon + 1);
            int comma = s.IndexOf(',');
            if (comma >= 0)
                s = s.Substring(0, comma).Trim();
            s = s.Replace('-', '_').Replace(' ', '_');
            while (s.Contains("__"))
                s = s.Replace("__", "_");
            if (s == "metal_concentrate" || s == "refined_metals") return "metals";
            if (s == "water_ice") return "volatiles";
            if (s == "yard_fittings") return "industrial_parts";
            if (s == "structural_alloy_stock") return "structural_alloys";
            if (s == "reaction_mass") return "propellant";
            if (s == "voyage_provisions") return "provisions";
            if (s == "carbon_billet") return "carbon_feedstock";
            if (s == "space_torpedoes") return "torpedo";
            if (s == "spinal_gun_rounds") return "spinal_round";
            if (s == "point_defense_rounds") return "pd_box";
            if (s == "relay_blanks") return "relay_blank";
            if (s == "30_mm_ap_rounds") return "ammo_ap_30";
            if (s == "7.62_mm_ball") return "ammo_ball_762";
            if (s == "105_mm_he_rounds") return "ammo_he_105";
            if (s == "anti_armor_missiles") return "ammo_missile";
            return s;
        }

        /// <summary>
        /// Review B-65: Maps any server venue display name, venue ID, or port alias onto its
        /// canonical venue ID (`crates/tacsim/content/lane/ceres_phobos.json`).
        /// </summary>
        public static string ResolveCanonicalVenuePortId(string raw)
        {
            string venue = VenueNamed(raw, out _);
            return venue.Length > 0 ? venue : (raw ?? string.Empty).Trim().ToLowerInvariant();
        }

        /// <summary>Every port and site of the lane: its venue word and its name (`content/lane/ceres_phobos.json`).</summary>
        public static readonly IReadOnlyList<(string Id, string Label)> Venues = new[]
        {
            ("ceres", "Ceres Freeport"), ("stickney", "Stickney Yards"), ("luna", "Aitken Highport"),
            ("deimos", "Voltaire Anchorage"), ("titan", "Ligeia Terminal"), ("isidis", "Isidis Concession"),
            ("commons", "Freeport Commons"), ("kerwan", "Kerwan Floor"), ("ahuna", "Ahuna Flank"),
            ("juling", "Juling Shadow"), ("occator", "Occator Rim"), ("rheasilvia", "Rheasilvia Commons"),
            ("urvara", "Urvara Reach"),
        };

        /// <summary>
        /// The port or site that `raw` names in full: by its venue word (`luna`), its name (`Aitken Highport`), its place
        /// in the pack (`aitken_highport`) or its port entry (`luna_port`). Two sites are called Commons and two names
        /// hold "Freeport", so a part of a name is no match (53a B-082).
        /// </summary>
        public static string VenueNamed(string raw, out string label)
        {
            string Snake(string name) => Regex.Replace((name ?? string.Empty).Trim().ToLowerInvariant(), @"[\s-]+", "_");
            string key = Regex.Replace(Snake(raw), "_port$", string.Empty);
            foreach (var venue in Venues)
            {
                if (venue.Id != key && Snake(venue.Label) != key) continue;
                label = venue.Label;
                return venue.Id;
            }
            label = string.Empty;
            return string.Empty;
        }

        /// <summary>The port or site whose whole name stands last in `text`: where a job goes, or where its work is.</summary>
        public static string LastVenueIn(string text, out string label)
        {
            string found = string.Empty;
            label = string.Empty;
            int last = -1;
            foreach (var venue in Venues)
            {
                int at = (text ?? string.Empty).LastIndexOf(venue.Label, StringComparison.OrdinalIgnoreCase);
                if (at <= last) continue;
                last = at;
                label = venue.Label;
                found = venue.Id;
            }
            return found;
        }

        private string _chartPort = string.Empty;
        private readonly List<string> _chartVenues = new List<string>();
        private string _chartAskedFor = string.Empty;

        /// <summary>The port where the ship is docked, or else the port here.</summary>
        private string PlanningPort => VenueNamed(!string.IsNullOrEmpty(ShipDockedPort) ? ShipDockedPort : ActiveVenue, out _);

        /// <summary>
        /// Whether this port clears a ship for `venue`, as the sky chart says. It says nothing while it is of another port.
        /// </summary>
        public bool ClearsFor(string venue) => _chartPort.Length > 0 && _chartPort == PlanningPort && _chartVenues.Contains(venue);

        /// <summary>Reads the port that the sky chart is of, and the ports that one clears for.</summary>
        public void ObserveSkyChart(TacSim.Space.TacSimSolarChartFrame chart)
        {
            _chartPort = VenueNamed(chart.Vantage.Port, out _);
            _chartVenues.Clear();
            foreach (var route in chart.Routes) _chartVenues.Add(route.Venue);
        }

        /// <summary>
        /// The chart is a pull feed, so an arrival asks for it again. So does another <paramref name="room"/>, for a chart that
        /// never came or is of another port. Each port and room asks once.
        /// </summary>
        public bool WantsSkyChart(string room)
        {
            string here = PlanningPort;
            string asking = $"{here} {room}";
            if (here.Length == 0 || here == _chartPort || asking == _chartAskedFor) return false;
            _chartAskedFor = asking;
            return true;
        }

        /// <summary>A part is held as its own lot and never loose (the server's `PART_PREFIX`).</summary>
        public static bool IsPartGood(string good) =>
            CanonicalCargoGoodSlug(good).StartsWith("tacsim.part.", StringComparison.Ordinal);

        /// <summary>Whether the feed's ship is docked at this port, so that a sale or a delivery takes from its hold.</summary>
        public bool IsShipDockedHere =>
            !string.IsNullOrEmpty(ShipDockedPort) &&
            ResolveCanonicalVenuePortId(ShipDockedPort) == ResolveCanonicalVenuePortId(ActiveVenue);

        /// <summary>
        /// The stock that a sale or a delivery takes from when its command names none, as the server picks
        /// it (`PortVenueGate::endpoint_for`): the hold of the ship docked at this port, else the open locker.
        /// </summary>
        public IEnumerable<HoldCargoLot> DeskStock => IsShipDockedHere ? HoldStock : LockerStock;

        /// <summary>
        /// The units that one sale into <paramref name="bid"/> can take from the <see cref="DeskStock"/>:
        /// never a sealed lot, and one part at a time. Null when the server refuses every sale, for a port
        /// house takes no goods from a locker, and with no ship here a player's own bid needs an open one.
        /// </summary>
        public int? SellableInto(MarketListingRow bid) =>
            IsShipDockedHere || (bid.IsPersonal && PortLockerOpen)
                ? UnitsOf(DeskStock, !string.IsNullOrEmpty(bid.GoodCode) ? bid.GoodCode : bid.ItemName, lot => lot.SellableQuantity)
                : (int?)null;

        public IEnumerable<HoldCargoLot> HoldStock
        {
            get
            {
                foreach (var lot in CargoLots) yield return lot;
                foreach (var lot in SupplyLots) yield return lot;
            }
        }

        public IEnumerable<HoldCargoLot> LockerStock =>
            PortLockerOpen ? (IEnumerable<HoldCargoLot>)PortLockerItems : Array.Empty<HoldCargoLot>();

        /// <summary>The units of a good in <paramref name="lots"/>, counted by <paramref name="unitsOf"/>.</summary>
        public static int UnitsOf(IEnumerable<HoldCargoLot> lots, string good, Func<HoldCargoLot, int> unitsOf)
        {
            string want = CanonicalCargoGoodSlug(good);
            int total = 0;
            foreach (var lot in lots)
            {
                if (lot != null && CanonicalCargoGoodSlug(lot.GoodId) == want) total += unitsOf(lot);
            }
            return total;
        }

        /// <summary>
        /// Review B-64: Standing orders (`+ship/order`) refuse `GoodClass::Part` and `GoodClass::Kit`
        /// (`crates/tacsim/src/port/orders.rs:1256-1263`).
        /// </summary>
        public static bool IsOrderableTradeGood(string rawGood, GoodItemDef goodDef = null)
        {
            string g = (rawGood ?? string.Empty).Trim().ToLowerInvariant();
            if (g.StartsWith("tacsim:", StringComparison.Ordinal)) g = g.Substring(7);
            if (string.IsNullOrEmpty(g)) return false;
            string cls = (goodDef?.GoodClass ?? string.Empty).Trim().ToLowerInvariant();
            if (cls == "part" || cls == "kit") return false;
            if (g.StartsWith("tacsim.part.", StringComparison.Ordinal) ||
                g.StartsWith("part.", StringComparison.Ordinal) ||
                g.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal) ||
                g.StartsWith("hull_kit.", StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Wave 172: Matches held non-consumable cargo lots against funded Port Bids at the current
        /// venue so arriving traders get a 1-click `[SELL CARGO]` payday strip without hunting the
        /// Wanted/Bids filter. Picks the highest-paying funded bid per held good, sorted by largest gross.
        /// None while the ship is not docked at this port: a sale cannot take from its hold.
        /// </summary>
        public List<SellableCargoOffer> ComputeSellableCargoOffers()
        {
            var results = new List<SellableCargoOffer>();
            if (!IsShipDockedHere || CargoLots == null || CargoLots.Count == 0 || Listings == null || Listings.Count == 0)
                return results;

            var heldBySlug = new Dictionary<string, (int Held, int Sellable)>(StringComparer.Ordinal);
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0) continue;
                string slug = CanonicalCargoGoodSlug(lot.GoodId);
                if (string.IsNullOrEmpty(slug))
                    slug = CanonicalCargoGoodSlug(lot.Label);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions")
                    continue;
                heldBySlug.TryGetValue(slug, out var existing);
                heldBySlug[slug] = (existing.Held + lot.Quantity, existing.Sellable + lot.SellableQuantity);
            }
            if (heldBySlug.Count == 0) return results;

            var bestBySlug = new Dictionary<string, SellableCargoOffer>(StringComparer.Ordinal);
            for (int i = 0; i < Listings.Count; i++)
            {
                var bid = Listings[i];
                if (bid == null || !bid.IsWantedBid || !bid.IsFunded || bid.Quantity <= 0 || bid.UnitPriceMinor <= 0)
                    continue;
                string slug = CanonicalCargoGoodSlug(bid.GoodCode);
                if (string.IsNullOrEmpty(slug))
                    slug = CanonicalCargoGoodSlug(bid.ItemName);
                if (string.IsNullOrEmpty(slug) || !heldBySlug.TryGetValue(slug, out var held))
                    continue;

                int sellQty = Math.Min(held.Sellable, bid.Quantity);
                if (sellQty <= 0) continue;
                long grossMinor = bid.UnitPriceMinor * sellQty;
                var goodDef = FindGoodByNameOrCode(!string.IsNullOrEmpty(bid.GoodCode) ? bid.GoodCode : bid.ItemName);
                string unit = goodDef != null && !string.IsNullOrEmpty(goodDef.LedgerUnit) ? goodDef.LedgerUnit : "t";

                var candidate = new SellableCargoOffer
                {
                    Bid = bid,
                    HeldQuantity = held.Held,
                    SellQuantity = sellQty,
                    Unit = unit,
                    GrossMinor = grossMinor,
                    SellAll = sellQty >= held.Held
                };

                if (!bestBySlug.TryGetValue(slug, out var current) ||
                    bid.UnitPriceMinor > current.Bid.UnitPriceMinor ||
                    (bid.UnitPriceMinor == current.Bid.UnitPriceMinor &&
                     (sellQty > current.SellQuantity ||
                      (sellQty == current.SellQuantity && bid.ListingId < current.Bid.ListingId))))
                {
                    bestBySlug[slug] = candidate;
                }
            }

            foreach (var kv in bestBySlug)
                results.Add(kv.Value);

            results.Sort((a, b) =>
            {
                int cmp = b.GrossMinor.CompareTo(a.GrossMinor);
                return cmp != 0 ? cmp : a.Bid.ListingId.CompareTo(b.Bid.ListingId);
            });
            return results;
        }

        public bool TryGetBestSellableCargoOffer(out SellableCargoOffer offer)
        {
            var offers = ComputeSellableCargoOffers();
            if (offers.Count > 0)
            {
                offer = offers[0];
                return true;
            }
            offer = default;
            return false;
        }

        public struct ExchangeHoldLiquidationSummary
        {
            public List<SellableCargoOffer> Offers;
            public int TotalLotCount;
            public int TotalSellTonnes;
            public long TotalGrossMinor;
            public bool HasCostBasis;
            /// <summary>Some of the cargo has an unknown cost: the net P/L leaves it out.</summary>
            public bool HasUnknownCost;
            public long TotalCostBasisMinor;
            public long EstRealizedNetPnlMinor;
            public int HoldBackCount;
            public string TopHoldBackItemLabel;
            public string TopHoldBackPortLabel;
            public long TopHoldBackExtraMinor;
        }

        /// <summary>
        /// Wave MO: Evaluates all locally sellable cargo lots together — computing total bulk liquidation
        /// revenue, cost-basis realized net P/L (treating mined ore as zero cost), and flagging any lot
        /// where another port's live Daily Bulletin bid pays at least 15% more (Hold-Back Alert).
        /// </summary>
        public bool TryEvaluateExchangeHoldLiquidation(out ExchangeHoldLiquidationSummary summary)
        {
            summary = default;
            var offers = ComputeSellableCargoOffers();
            if (offers == null || offers.Count == 0)
                return false;

            // Pre-aggregate weighted unit cost per canonical cargo slug
            var costBySlug = new Dictionary<string, (int costedQty, long totalCostMinor, bool hasBasis)>(StringComparer.Ordinal);
            if (CargoLots != null)
            {
                for (int i = 0; i < CargoLots.Count; i++)
                {
                    var lot = CargoLots[i];
                    if (lot == null || lot.Quantity <= 0 || lot.IsSupply) continue;
                    string slug = CanonicalCargoGoodSlug(lot.GoodId);
                    if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                    if (string.IsNullOrEmpty(slug)) continue;
                    if (!lot.UnitCostMinor.HasValue) continue;
                    long lotCost = lot.UnitCostMinor.Value == 0L
                        ? 0L
                        : lot.TotalCostMinor ?? (lot.UnitCostMinor.Value * lot.Quantity);
                    if (costBySlug.TryGetValue(slug, out var cur))
                        costBySlug[slug] = (cur.costedQty + lot.Quantity, cur.totalCostMinor + lotCost, true);
                    else
                        costBySlug[slug] = (lot.Quantity, lotCost, true);
                }
            }

            long totalGross = 0;
            int totalTonnes = 0;
            bool hasCostBasis = false;
            bool hasUnknownCost = false;
            long costedGross = 0;
            long totalBasis = 0;
            int holdBackCount = 0;
            string topHbItem = string.Empty;
            string topHbPort = string.Empty;
            long topHbExtra = 0;

            for (int i = 0; i < offers.Count; i++)
            {
                var o = offers[i];
                totalGross += o.GrossMinor;
                totalTonnes += o.SellQuantity;
                string slug = CanonicalCargoGoodSlug(o.Bid?.GoodCode);
                if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(o.Bid?.ItemName);
                if (!string.IsNullOrEmpty(slug))
                {
                    costBySlug.TryGetValue(slug, out var cb);
                    if (cb.costedQty < o.SellQuantity) hasUnknownCost = true;
                    if (cb.hasBasis && cb.costedQty > 0)
                    {
                        hasCostBasis = true;
                        int matchedQty = Mathf.Min(o.SellQuantity, cb.costedQty);
                        long unitCost = RoundHalfUp((double)cb.totalCostMinor / cb.costedQty);
                        long refMinor = ResolveGoodReferencePriceMinor(slug, o.Bid.UnitPriceMinor);
                        long matchedNet = ComputeSaleNetProceeds(
                            o.Bid.UnitPriceMinor,
                            matchedQty,
                            referenceMinor: refMinor,
                            charterLocked: ShipHoldCharterLocked,
                            isPersonal: o.Bid.IsPersonal).NetProceedsMinor;
                        costedGross += matchedNet;
                        totalBasis += matchedQty * unitCost;
                    }
                    if (o.Bid != null && o.Bid.UnitPriceMinor > 0 &&
                        TryGetBestBulletinBid(slug, out var otherBid, excludeCurrentPort: true, qty: o.SellQuantity) &&
                        otherBid.BestBidMinor.HasValue &&
                        otherBid.BestBidMinor.Value * 100L >= o.Bid.UnitPriceMinor * 115L)
                    {
                        holdBackCount++;
                        long extraMinor = (otherBid.BestBidMinor.Value - o.Bid.UnitPriceMinor) *
                                          Math.Min(o.SellQuantity, otherBid.BidQuantity);
                        if (extraMinor > topHbExtra)
                        {
                            topHbExtra = extraMinor;
                            topHbItem = !string.IsNullOrEmpty(o.Bid.ItemName) ? o.Bid.ItemName : o.Bid.GoodCode;
                            topHbPort = !string.IsNullOrEmpty(otherBid.PortName) ? otherBid.PortName : otherBid.PortId;
                        }
                    }
                }
            }

            summary = new ExchangeHoldLiquidationSummary
            {
                Offers = offers,
                TotalLotCount = offers.Count,
                TotalSellTonnes = totalTonnes,
                TotalGrossMinor = totalGross,
                HasCostBasis = hasCostBasis,
                HasUnknownCost = hasUnknownCost,
                TotalCostBasisMinor = totalBasis,
                EstRealizedNetPnlMinor = hasCostBasis ? (costedGross - totalBasis) : 0L,
                HoldBackCount = holdBackCount,
                TopHoldBackItemLabel = topHbItem,
                TopHoldBackPortLabel = topHbPort,
                TopHoldBackExtraMinor = topHbExtra
            };
            return true;
        }

        /// <summary>
        /// Wave C (P2/P3): Computes an actionable 1-click docked turnaround plan for topping up
        /// Reaction Tank propellant and Crew Provisions against either a specific route requirement
        /// (when `targetFuelTonnes` / `targetStoresDays` &gt; 0) or standard full-tank / 30d turnaround
        /// targets, using cheapest available local port asks and atomic `+market/buy` commands.
        /// </summary>
        public DockedTurnaroundPlan ComputeDockedTurnaroundPlan(int targetFuelTonnes = -1, int targetStoresDays = -1)
        {
            int maxTank = Mathf.Max(1, TankLimitTonnes);
            int maxStores = Mathf.Max(1, StoresLimitCrewDays);
            int haveFuel = Mathf.Max(0, TankTonnes);
            int haveStores = Mathf.Max(0, StoresCrewDays);

            int wantFuel = targetFuelTonnes > 0
                ? Mathf.Min(maxTank, targetFuelTonnes)
                : maxTank;
            int wantStores = targetStoresDays > 0
                ? Mathf.Min(maxStores, targetStoresDays)
                : Mathf.Min(maxStores, 30);

            int missingFuel = Mathf.Max(0, wantFuel - haveFuel);
            int missingStores = Mathf.Max(0, wantStores - haveStores);

            var plan = new DockedTurnaroundPlan
            {
                FuelHaveTonnes = haveFuel,
                FuelTargetTonnes = wantFuel,
                FuelMissingTonnes = missingFuel,
                StoresHaveDays = haveStores,
                StoresTargetDays = wantStores,
                StoresMissingDays = missingStores,
                BothSuppliesReady = missingFuel <= 0 && missingStores <= 0
            };

            if (missingFuel > 0)
            {
                var fuelAsk = PickCheapestAsk("propellant");
                if (fuelAsk != null)
                {
                    int buyQty = ComputeSmartQuickBuyQty(fuelAsk, "propellant", wantFuel, false, out _, out _);
                    if (buyQty > 0)
                    {
                        string cmd = FormatOneClickAtomicBuyCommand(fuelAsk.ListingId, buyQty, fuelAsk.UnitPriceMinor);
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            long costMinor = fuelAsk.UnitPriceMinor * buyQty;
                            plan.HasFuelBuy = true;
                            plan.FuelBuy = new RouteSupplyTopUpItem
                            {
                                Slug = "propellant",
                                HaveQuantity = haveFuel,
                                NeedQuantity = wantFuel,
                                BuyQuantity = buyQty,
                                Unit = "t",
                                Ask = fuelAsk,
                                CostMinor = costMinor
                            };
                            plan.FuelBuyCommand = cmd;
                            plan.TotalCostMinor += costMinor;
                        }
                    }
                }
            }

            if (missingStores > 0)
            {
                var provAsk = PickCheapestAsk("provisions");
                if (provAsk != null)
                {
                    int buyQty = ComputeSmartQuickBuyQty(provAsk, "provisions", wantStores, false, out _, out _);
                    if (buyQty > 0)
                    {
                        string cmd = FormatOneClickAtomicBuyCommand(provAsk.ListingId, buyQty, provAsk.UnitPriceMinor);
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            long costMinor = provAsk.UnitPriceMinor * buyQty;
                            plan.HasStoresBuy = true;
                            plan.StoresBuy = new RouteSupplyTopUpItem
                            {
                                Slug = "provisions",
                                HaveQuantity = haveStores,
                                NeedQuantity = wantStores,
                                BuyQuantity = buyQty,
                                Unit = "d",
                                Ask = provAsk,
                                CostMinor = costMinor
                            };
                            plan.StoresBuyCommand = cmd;
                            plan.TotalCostMinor += costMinor;
                        }
                    }
                }
            }

            // Review B-199: 0 credits with a known balance is broke, NOT unlimited.
            plan.CanBuyAll = plan.HasFuelBuy && plan.HasStoresBuy &&
                (!HasCreditBalance || plan.TotalCostMinor <= CreditsMinor);
            return plan;
        }

        private bool TryFindBulletinBidForPort(string destPort, string goodSlug, out long bidMinor, out string portLabel)
        {
            return TryFindBulletinBidForPort(destPort, goodSlug, out bidMinor, out _, out portLabel);
        }

        private bool TryFindBulletinBidForPort(string destPort, string goodSlug, out long bidMinor, out int bidQty, out string portLabel)
        {
            bidMinor = 0;
            bidQty = 0;
            portLabel = string.Empty;
            var quotes = GetBulletinQuotesForGood(goodSlug);
            if (quotes == null || quotes.Count == 0 || string.IsNullOrWhiteSpace(destPort))
                return false;
            string needle = destPort.Trim().ToLowerInvariant();
            string canonNeedle = ResolveCanonicalVenuePortId(needle);
            for (int i = 0; i < quotes.Count; i++)
            {
                var q = quotes[i];
                if (q == null || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0 || q.BidQuantity <= 0)
                    continue;
                string pid = (q.PortId ?? string.Empty).Trim().ToLowerInvariant();
                string ven = (q.Venue ?? string.Empty).Trim().ToLowerInvariant();
                string pnm = (q.PortName ?? string.Empty).Trim().ToLowerInvariant();
                string canonQ = ResolveCanonicalVenuePortId(!string.IsNullOrEmpty(pid) ? pid : (!string.IsNullOrEmpty(ven) ? ven : pnm));
                bool match =
                    (!string.IsNullOrEmpty(canonNeedle) && !string.IsNullOrEmpty(canonQ) && canonNeedle == canonQ) ||
                    pid == needle || ven == needle || pnm == needle;
                if (match && q.BestBidMinor.Value > bidMinor)
                {
                    bidMinor = q.BestBidMinor.Value;
                    bidQty = q.BidQuantity;
                    portLabel = !string.IsNullOrEmpty(q.PortName) ? q.PortName : FormatArrivalPortDisplayName(destPort);
                }
            }
            return bidMinor > 0 && bidQty > 0;
        }

        /// <summary>
        /// Wave 173 + Wave C: Estimates destination payout for commercial corridor cargo currently
        /// stowed in the hold, preferring live Daily Port Bulletin bids for the destination port
        /// when present and falling back to Corridor reference bids for Stickney / Ceres.
        /// </summary>
        public bool TryEstimateDestinationCargoPayout(string destPort, out DestinationCargoPayout payout)
        {
            payout = default;
            if (string.IsNullOrWhiteSpace(destPort) || CargoLots == null || CargoLots.Count == 0)
                return false;

            string d = destPort.Trim().ToLowerInvariant();
            bool isStickney = d == "stickney" || d.Contains("stickney") || d == "phobos";
            bool isCeres = d == "ceres" || d.Contains("ceres") || d.Contains("freeport");
            if (!isStickney && !isCeres && !HasMarketBulletin) return false;

            string destLabel = isStickney
                ? "Stickney Yards"
                : (isCeres ? "Ceres Freeport" : FormatArrivalPortDisplayName(destPort));
            var heldBySlug = new Dictionary<string, (int qty, string name)>(StringComparer.Ordinal);
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0) continue;
                string slug = CanonicalCargoGoodSlug(lot.GoodId);
                if (string.IsNullOrEmpty(slug))
                    slug = CanonicalCargoGoodSlug(lot.Label);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions")
                    continue;
                string displayName = slug == "metals"
                    ? "Metals"
                    : slug == "volatiles"
                        ? "Water Ice"
                        : slug == "industrial_parts"
                            ? "Yard Fittings"
                            : slug == "structural_alloys"
                                ? "Alloys"
                                : slug == "carbon_ore"
                                    ? "Carbon Ore"
                                    : slug == "metal_ore"
                                        ? "Metal Ore"
                                        : slug == "ice_ore"
                                            ? "Ice Ore"
                                            : slug == "strategic_ore"
                                                ? "Strategic Ore"
                                                : (!string.IsNullOrEmpty(lot.Label) ? lot.Label : slug);
                if (heldBySlug.TryGetValue(slug, out var prev))
                    heldBySlug[slug] = (prev.qty + lot.Quantity, prev.name);
                else
                    heldBySlug[slug] = (lot.Quantity, displayName);
            }

            int totalTonnes = 0;
            long estGrossMinor = 0;
            var parts = new List<(long gross, string text)>();
            foreach (var kv in heldBySlug)
            {
                long refBidMinor = 0;
                int sellableQty = kv.Value.qty;
                if (TryFindBulletinBidForPort(destPort, kv.Key, out long bulletinBid, out int bulletinQty, out string bPortLabel))
                {
                    refBidMinor = bulletinBid;
                    // Review B-80: Cap valued quantity by destination bulletin `bid_qty`.
                    if (bulletinQty > 0)
                        sellableQty = Math.Min(kv.Value.qty, bulletinQty);
                    if (!string.IsNullOrEmpty(bPortLabel))
                        destLabel = bPortLabel;
                }
                else if (!HasMarketBulletin && isStickney)
                {
                    if (kv.Key == "metals") refBidMinor = 28000;
                    else if (kv.Key == "volatiles") refBidMinor = 15000;
                    else if (kv.Key == "strategic_ore") refBidMinor = 70000;
                    else if (kv.Key == "carbon_ore") refBidMinor = 6000;
                }
                else if (!HasMarketBulletin && isCeres)
                {
                    if (kv.Key == "industrial_parts") refBidMinor = 60000;
                    else if (kv.Key == "structural_alloys") refBidMinor = 45000;
                    else if (kv.Key == "strategic_ore") refBidMinor = 60000;
                    else if (kv.Key == "metal_ore") refBidMinor = 7000;
                    else if (kv.Key == "carbon_ore") refBidMinor = 5000;
                    else if (kv.Key == "ice_ore") refBidMinor = 3500;
                }
                if (refBidMinor <= 0 || sellableQty <= 0) continue;
                long gross = sellableQty * refBidMinor;
                totalTonnes += sellableQty;
                estGrossMinor += gross;
                parts.Add((gross, $"{sellableQty}t {kv.Value.name}"));
            }
            if (totalTonnes <= 0 || estGrossMinor <= 0) return false;

            parts.Sort((a, b) => b.gross.CompareTo(a.gross));
            var labels = new List<string>(parts.Count);
            for (int i = 0; i < parts.Count; i++)
                labels.Add(parts[i].text);

            payout = new DestinationCargoPayout
            {
                DestinationLabel = destLabel,
                TotalTonnes = totalTonnes,
                EstimatedGrossMinor = estGrossMinor,
                ItemSummary = string.Join(" + ", labels)
            };
            return true;
        }

        private static readonly string[] MajorPayoutPorts = { "ceres", "stickney", "luna", "deimos", "isidis", "titan" };

        /// <summary>
        /// Wave LV: Compares stowed commercial/ore cargo payout across all 5 major corridor ports
        /// (preferring live Daily Port Bulletin bids) and returns the highest-paying port.
        /// </summary>
        public bool TryEstimateBestDestinationCargoPayout(out string bestPortId, out DestinationCargoPayout bestPayout)
        {
            bestPortId = string.Empty;
            bestPayout = default;
            bool found = false;
            for (int i = 0; i < MajorPayoutPorts.Length; i++)
            {
                string port = MajorPayoutPorts[i];
                if (!TryEstimateDestinationCargoPayout(port, out var cand))
                    continue;
                if (!found || cand.EstimatedGrossMinor > bestPayout.EstimatedGrossMinor)
                {
                    bestPortId = port;
                    bestPayout = cand;
                    found = true;
                }
            }
            return found;
        }

        public struct CargoPortfolioSummary
        {
            public int LotCount;
            public int TotalTonnes;
            public bool HasCostBasis;
            public long TotalCostBasisMinor;
            public long EstimatedBestMarketValueMinor;
            public bool HasNetPnl;
            /// <summary>Over the lots with a known cost, and the units that the best bid wants.</summary>
            public long EstimatedNetPnlMinor;
            /// <summary>Lots whose cost the server does not know: no profit is worked out for them.</summary>
            public int UnknownCostLotCount;
            public bool HasBestPort;
            public string BestPortId;
            public string BestPortLabel;
            public long BestPortGrossMinor;
        }

        /// <summary>
        /// The bulletin bid that pays the most for a lot: what it pays, and the units it takes at that price. Without
        /// a bid, the catalog's reference price for all of it.
        /// </summary>
        public long EstimateCargoLotBestSaleMinor(HoldCargoLot lot, out int soldQty)
        {
            soldQty = 0;
            if (lot == null || lot.Quantity <= 0) return 0L;
            if (TryGetBestBulletinBid(lot.GoodId, out var best, excludeCurrentPort: false, qty: lot.Quantity) && best.BestBidMinor.HasValue)
            {
                soldQty = Math.Min(lot.Quantity, best.BidQuantity);
                return best.BestBidMinor.Value * soldQty;
            }
            soldQty = lot.Quantity;
            return Math.Max(0L, lot.ReferenceMinor) * lot.Quantity;
        }

        /// <summary>The profit on what the best bid takes of a lot, or null when its cost is unknown.</summary>
        public long? EstimateCargoLotNetProfitMinor(HoldCargoLot lot)
        {
            long value = EstimateCargoLotBestSaleMinor(lot, out int soldQty);
            if (value <= 0L || !lot.UnitCostMinor.HasValue) return null;
            return value - lot.UnitCostMinor.Value * soldQty;
        }

        /// <summary>
        /// Wave LX: Aggregates commercial &amp; mined cargo lots across the ship hold into total paid cost
        /// basis, estimated best daily-bulletin market valuation, net unrealized P/L, and highest-paying
        /// single destination port.
        /// </summary>
        public CargoPortfolioSummary ComputeCargoPortfolioSummary()
        {
            var summary = new CargoPortfolioSummary
            {
                BestPortId = string.Empty,
                BestPortLabel = string.Empty
            };
            if (CargoLots == null || CargoLots.Count == 0)
                return summary;

            long totalMassKg = 0L;
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0 || lot.IsSupply) continue;
                summary.LotCount++;
                // Review B-139: Sum actual mass (kg -> tonnes) instead of raw ledger unit counts.
                long lotMassKg = lot.TotalMassKg > 0L
                    ? lot.TotalMassKg
                    : (long)lot.Quantity * (lot.UnitMassKg > 0 ? lot.UnitMassKg : 1000);
                totalMassKg += lotMassKg;

                if (lot.UnitCostMinor.HasValue)
                {
                    summary.HasCostBasis = true;
                    if (lot.UnitCostMinor.Value != 0L)
                        summary.TotalCostBasisMinor += lot.TotalCostMinor ?? (lot.UnitCostMinor.Value * lot.Quantity);
                }
                else
                {
                    summary.UnknownCostLotCount++;
                }

                summary.EstimatedBestMarketValueMinor += EstimateCargoLotBestSaleMinor(lot, out _);
                long? net = EstimateCargoLotNetProfitMinor(lot);
                if (net.HasValue)
                {
                    summary.HasNetPnl = true;
                    summary.EstimatedNetPnlMinor += net.Value;
                }
            }
            summary.TotalTonnes = totalMassKg > 0L ? RoundHalfUpInt(totalMassKg / 1000.0) : 0;

            if (TryEstimateBestDestinationCargoPayout(out string bestPortId, out var bestPay))
            {
                summary.HasBestPort = true;
                summary.BestPortId = bestPortId;
                summary.BestPortLabel = bestPay.DestinationLabel;
                summary.BestPortGrossMinor = bestPay.EstimatedGrossMinor;
            }

            return summary;
        }

        public struct WashFamilyOreMarketQuote
        {
            public string OreSlug;
            public string OreLabel;
            public long BestBidMinor;
            public int BestBidQty;
            public string BestPortLabel;
            public bool IsLiveBulletin;
            public int FreeHoldTonnes;
            public long EstFullHoldMinor;

            /// <summary>Units that sell at the bid: a reference price has no limit.</summary>
            public int WantedQty => IsLiveBulletin ? BestBidQty : int.MaxValue;
        }

        /// <summary>
        /// Wave LY: Resolves the best public market bid (preferring live Daily Port Bulletins, falling
        /// back to corridor reference bids) and estimated full-hold payout for a planetary Ground Chart
        /// mineral wash family (<c>carbon</c>, <c>metals</c>, <c>volatiles</c>, <c>strategic</c>). The port is
        /// the one that pays the most for <paramref name="loadTonnes"/>: the free hold, or 100 t without one.
        /// </summary>
        public bool TryResolveWashFamilyOreMarket(string family, out WashFamilyOreMarketQuote quote, int? loadTonnes = null)
        {
            quote = default;
            if (string.IsNullOrWhiteSpace(family)) return false;
            string fam = family.Trim().ToLowerInvariant();
            string oreSlug;
            string oreLabel;
            long fallbackBidMinor;
            string fallbackPort;
            switch (fam)
            {
                case "carbon":
                case "carbon_ore":
                case "carbon_feedstock":
                case "carbon feedstock":
                    oreSlug = "carbon_ore";
                    oreLabel = "Carbon Ore";
                    fallbackBidMinor = 6000;
                    fallbackPort = "Stickney Yards";
                    break;
                case "metals":
                case "metal":
                case "metal_ore":
                case "metal ore":
                    oreSlug = "metal_ore";
                    oreLabel = "Metal Ore";
                    fallbackBidMinor = 7000;
                    fallbackPort = "Ceres Freeport";
                    break;
                case "volatiles":
                case "ice":
                case "ice_ore":
                case "ice ore":
                    oreSlug = "ice_ore";
                    oreLabel = "Ice Ore";
                    fallbackBidMinor = 3500;
                    fallbackPort = "Ceres Freeport";
                    break;
                case "strategic":
                case "strategic_ore":
                case "strategic_elements":
                case "strategic elements":
                    oreSlug = "strategic_ore";
                    oreLabel = "Strategic Ore";
                    fallbackBidMinor = 70000;
                    fallbackPort = "Stickney Yards";
                    break;
                default:
                    return false;
            }

            long bestBidMinor = fallbackBidMinor;
            int bestBidQty = 0;
            string bestPort = fallbackPort;
            bool isLive = false;
            // Review B-143: Do not invent a 100t free hold before authoritative stowage arrives.
            int freeHold = HasAuthoritativeStowage
                ? (int)Math.Max(0L, (HoldMassLimitKg - HoldMassKg) / 1000L)
                : 0;
            int load = loadTonnes ?? (HasAuthoritativeStowage && HoldMassLimitKg > 0L ? Math.Max(1, freeHold) : 100);
            if (TryGetBestBulletinBid(oreSlug, out var bQuote, excludeCurrentPort: false, qty: load) &&
                bQuote.BestBidMinor.HasValue && bQuote.BestBidMinor.Value > 0)
            {
                bestBidMinor = bQuote.BestBidMinor.Value;
                bestBidQty = bQuote.BidQuantity > 0 ? bQuote.BidQuantity : 0;
                bestPort = !string.IsNullOrEmpty(bQuote.PortName) ? bQuote.PortName : fallbackPort;
                isLive = true;
            }

            int sellableTonnes = bestBidQty > 0 ? Math.Min(freeHold, bestBidQty) : freeHold;
            quote = new WashFamilyOreMarketQuote
            {
                OreSlug = oreSlug,
                OreLabel = oreLabel,
                BestBidMinor = bestBidMinor,
                BestBidQty = bestBidQty,
                BestPortLabel = bestPort,
                IsLiveBulletin = isLive,
                FreeHoldTonnes = freeHold,
                EstFullHoldMinor = sellableTonnes > 0 ? bestBidMinor * sellableTonnes : 0
            };
            return true;
        }

        public struct DestinationCargoNetPnl
        {
            public DestinationCargoPayout Payout;
            public bool HasCostBasis;
            /// <summary>Some of what this port would buy has an unknown cost: the net P/L leaves it out.</summary>
            public bool HasUnknownCost;
            public long MatchedCostBasisMinor;
            public long NetPnlMinor;

            /// <summary>The profit in words. Cargo with an unknown cost has none, and says so.</summary>
            public string Label
            {
                get
                {
                    if (!HasCostBasis) return "cost unknown";
                    long whole = NetPnlMinor / 100;
                    string profit = whole > 0 ? $"+{whole}cr net" : whole < 0 ? $"{whole}cr net" : "break-even";
                    return HasUnknownCost ? profit + ", some cost unknown" : profit;
                }
            }
        }

        /// <summary>
        /// The destination's payout, and the net P/L on the part of it with a known cost: what was paid,
        /// or nothing for ore the player mined. Capped by what the port wants, after the Co-op's share.
        /// </summary>
        public bool TryEstimateDestinationCargoNetPnl(string destPort, out DestinationCargoNetPnl result)
        {
            result = default;
            if (!TryEstimateDestinationCargoPayout(destPort, out var payout))
                return false;

            string d = destPort.Trim().ToLowerInvariant();
            bool isStickney = d == "stickney" || d.Contains("stickney") || d == "phobos";
            bool isCeres = d == "ceres" || d.Contains("ceres") || d.Contains("freeport");

            var qtyBySlug = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0 || lot.IsSupply) continue;
                string slug = CanonicalCargoGoodSlug(lot.GoodId);
                if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;
                qtyBySlug[slug] = (qtyBySlug.TryGetValue(slug, out int cur) ? cur : 0) + lot.Quantity;
            }

            bool hasAnyBasis = false;
            long costedNetProceedsMinor = 0L;
            long totalBasisMinor = 0L;
            bool hasUnknownCost = false;
            foreach (var kv in qtyBySlug)
            {
                long refBidMinor = ResolveDestinationBidMinor(destPort, kv.Key, isStickney, isCeres, out int bidQtyCap, out _);
                if (refBidMinor <= 0 || bidQtyCap <= 0) continue;
                // Review B-80: Cap valued quantity by destination `bid_qty`.
                int sellableQty = Math.Min(kv.Value, bidQtyCap);
                if (sellableQty <= 0) continue;
                long goodRefMinor = ResolveGoodReferencePriceMinor(kv.Key, refBidMinor);
                bool hasBasisForGood = TryGetHoldCostBasis(kv.Key, out long avgCostMinor, out string costSource, out int basisQty);
                // Review B-89: Clamp matched quantity strictly to basis-backed quantity.
                int matchedQty = hasBasisForGood && basisQty > 0 ? Math.Min(sellableQty, basisQty) : 0;
                if (matchedQty < sellableQty) hasUnknownCost = true;
                if (matchedQty > 0 && hasBasisForGood)
                {
                    hasAnyBasis = true;
                    costedNetProceedsMinor += ComputeSaleNetProceeds(
                        refBidMinor,
                        matchedQty,
                        referenceMinor: goodRefMinor,
                        charterLocked: ShipHoldCharterLocked).NetProceedsMinor;
                    if (!string.Equals(costSource, "mined", StringComparison.OrdinalIgnoreCase))
                        totalBasisMinor += matchedQty * avgCostMinor;
                }
            }

            result = new DestinationCargoNetPnl
            {
                Payout = payout,
                HasCostBasis = hasAnyBasis,
                HasUnknownCost = hasUnknownCost,
                MatchedCostBasisMinor = totalBasisMinor,
                NetPnlMinor = hasAnyBasis ? costedNetProceedsMinor - totalBasisMinor : 0
            };
            return true;
        }

        private long ResolveDestinationBidMinor(
            string destPort,
            string goodSlug,
            bool isStickney,
            bool isCeres,
            out string destLabel)
        {
            return ResolveDestinationBidMinor(destPort, goodSlug, isStickney, isCeres, out _, out destLabel);
        }

        private long ResolveDestinationBidMinor(
            string destPort,
            string goodSlug,
            bool isStickney,
            bool isCeres,
            out int bidQtyCap,
            out string destLabel)
        {
            bidQtyCap = int.MaxValue;
            destLabel = isStickney
                ? "Stickney Yards"
                : (isCeres ? "Ceres Freeport" : FormatArrivalPortDisplayName(destPort));
            if (TryFindBulletinBidForPort(destPort, goodSlug, out long bulletinBid, out int bulletinQty, out string bPortLabel))
            {
                bidQtyCap = bulletinQty;
                if (!string.IsNullOrEmpty(bPortLabel))
                    destLabel = bPortLabel;
                return bulletinBid;
            }
            if (HasMarketBulletin)
            {
                bidQtyCap = 0;
                return 0;
            }
            if (isStickney)
            {
                if (goodSlug == "metals") return 28000;
                if (goodSlug == "volatiles") return 15000;
                if (goodSlug == "strategic_ore") return 70000;
                if (goodSlug == "carbon_ore") return 6000;
            }
            else if (isCeres)
            {
                if (goodSlug == "industrial_parts") return 60000;
                if (goodSlug == "structural_alloys") return 45000;
                if (goodSlug == "strategic_ore") return 60000;
                if (goodSlug == "metal_ore") return 7000;
                if (goodSlug == "carbon_ore") return 5000;
                if (goodSlug == "ice_ore") return 3500;
            }
            bidQtyCap = 0;
            return 0;
        }

        public struct OutboundRouteArbitrage
        {
            public ulong ListingId;
            public string GoodSlug;
            public string ItemLabel;
            public string DestLabel;
            public long AskUnitMinor;
            public long DestBidMinor;
            public int DestBidQty;
            public long UnitSpreadMinor;
            public int LoadableQty;
            public long TotalCostMinor;
            public long EstTotalProfitMinor;
            public string AtomicBuyCommand;
        }

        /// <summary>
        /// Wave LZ / Review B-63: Scans local Exchange asks against the destination port's LIVE Daily
        /// Bulletin bid (never invented fallback bids) and caps loadable quantity by destination
        /// `bid_qty`, ask stock, hold fit, and available credits.
        /// </summary>
        public bool TryFindBestOutboundArbitrageForPort(string destPort, out OutboundRouteArbitrage arbitrage)
        {
            arbitrage = default;
            if (string.IsNullOrWhiteSpace(destPort) || Listings == null || Listings.Count == 0 || !HasMarketBulletin)
                return false;

            bool hasCreditBaseline = CreditsMinor > 0 ||
                (!string.IsNullOrEmpty(CreditsText) && !string.Equals(CreditsText.Trim(), "— cr", StringComparison.Ordinal));
            bool found = false;

            for (int i = 0; i < Listings.Count; i++)
            {
                var row = Listings[i];
                if (row == null || row.IsWantedBid || row.Quantity <= 0) continue;
                long askMinor = row.UnitPriceMinor > 0
                    ? row.UnitPriceMinor
                    : (long)Math.Round(row.UnitPriceMajor * 100m);
                if (askMinor <= 0) continue;

                string slug = CanonicalCargoGoodSlug(row.GoodCode);
                if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(row.ItemName);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions")
                    continue;

                // Review B-63: Offer outbound load ONLY against a live Daily Bulletin bid with positive bid_qty.
                if (!TryFindBulletinBidForPort(destPort, slug, out long destBidMinor, out int destBidQty, out string destLabel))
                    continue;
                if (destBidMinor <= askMinor || destBidQty <= 0) continue;

                long unitSpread = destBidMinor - askMinor;
                int fitUnits = !string.IsNullOrEmpty(ShipHullId)
                    ? ComputeMaxAdditionalUnitsForHold(slug)
                    : row.Quantity;
                int loadable = Math.Min(Math.Min(row.Quantity, destBidQty), Math.Max(0, fitUnits));
                if (hasCreditBaseline)
                {
                    int affordable = (int)Math.Min(int.MaxValue, Math.Max(0L, CreditsMinor) / askMinor);
                    loadable = Math.Min(loadable, affordable);
                }
                if (row.SoldWhole && loadable < row.Quantity) continue;
                long totalCost = loadable > 0 ? askMinor * loadable : 0L;
                long totalProfit = loadable > 0 ? unitSpread * loadable : 0L;

                bool better = !found ||
                    (totalProfit > arbitrage.EstTotalProfitMinor) ||
                    (totalProfit == arbitrage.EstTotalProfitMinor && unitSpread > arbitrage.UnitSpreadMinor) ||
                    (totalProfit == arbitrage.EstTotalProfitMinor && unitSpread == arbitrage.UnitSpreadMinor && row.ListingId < arbitrage.ListingId);
                if (better)
                {
                    found = true;
                    string label = !string.IsNullOrEmpty(row.ItemName) ? row.ItemName : slug;
                    string buyCmd = loadable > 0
                        ? FormatOneClickAtomicBuyCommand(row.ListingId, loadable, askMinor)
                        : string.Empty;
                    arbitrage = new OutboundRouteArbitrage
                    {
                        ListingId = row.ListingId,
                        GoodSlug = slug,
                        ItemLabel = label,
                        DestLabel = destLabel,
                        AskUnitMinor = askMinor,
                        DestBidMinor = destBidMinor,
                        DestBidQty = destBidQty,
                        UnitSpreadMinor = unitSpread,
                        LoadableQty = loadable,
                        TotalCostMinor = totalCost,
                        EstTotalProfitMinor = totalProfit,
                        AtomicBuyCommand = buyCmd ?? string.Empty
                    };
                }
            }
            return found;
        }

        public struct BulletinCommoditySpreadRow
        {
            public string GoodSlug;
            public string GoodLabel;
            public string BuyPortId;
            public string BuyPortName;
            public long BuyAskMinor;
            public int BuyAskQty;
            public bool IsBuyAtCurrentPort;
            public string SellPortId;
            public string SellPortName;
            public long SellBidMinor;
            public int SellBidQty;
            public long UnitSpreadMinor;
            public float RoiPercent;
            public int BookDepthQty;
            public int HoldLoadQty;
            public long EstLoadProfitMinor;
            // Wave NY: Route & refining-adjusted arbitrage metrics
            public double RouteDays;
            public double EstBurnTonnes;
            public long EstTripCostMinor;
            public long EstNetLoadProfitMinor;
            public long NetProfitPerDayMinor;
            public string RefinedProductSlug;
            public string RefinedProductLabel;
            public long RefinedExtraPerInputMinor;
        }

        private static readonly Dictionary<string, (double days, double burnTonnes)> BaselineCorridorTransits =
            new Dictionary<string, (double days, double burnTonnes)>(StringComparer.OrdinalIgnoreCase)
            {
                { "ceres:deimos", (12.0, 19.0) },
                { "ceres:isidis", (12.5, 20.0) },
                { "ceres:luna", (16.0, 24.0) },
                { "ceres:stickney", (11.5, 18.0) },
                { "ceres:titan", (28.0, 42.0) },
                { "deimos:isidis", (1.5, 4.0) },
                { "deimos:luna", (14.5, 22.0) },
                { "deimos:stickney", (1.0, 2.0) },
                { "deimos:titan", (24.5, 36.0) },
                { "isidis:luna", (15.0, 23.0) },
                { "isidis:stickney", (1.5, 4.0) },
                { "isidis:titan", (25.0, 37.0) },
                { "luna:stickney", (14.0, 22.0) },
                { "luna:titan", (34.0, 48.0) },
                { "stickney:titan", (24.0, 36.0) },
            };

        private static readonly Dictionary<string, (string productSlug, string productLabel, int inPerBatch, int outPerBatch)> SpreadRefiningUpgrades =
            new Dictionary<string, (string productSlug, string productLabel, int inPerBatch, int outPerBatch)>(StringComparer.OrdinalIgnoreCase)
            {
                { "metal_ore", ("metals", "Refined Metals", 10, 4) },
                { "ice_ore", ("volatiles", "Volatiles & Ice", 20, 8) },
                { "carbon_ore", ("carbon_feedstock", "Carbon Feedstock", 5, 4) },
                { "metals", ("structural_alloys", "Structural Alloys", 5, 4) },
            };

        public static (double days, double burnTonnes) EstimateCorridorTransitEconomics(
            string buyPortId,
            string sellPortId,
            Func<string, string, (double days, double burnTonnes)?> liveChartLookup = null)
        {
            string a = (buyPortId ?? string.Empty).Trim().ToLowerInvariant();
            string b = (sellPortId ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b) return (1.0, 0.0);
            if (liveChartLookup != null)
            {
                var live = liveChartLookup(a, b);
                if (live.HasValue && live.Value.days > 0.0)
                    return (Math.Max(0.5, live.Value.days), Math.Max(0.0, live.Value.burnTonnes));
            }
            string key = string.CompareOrdinal(a, b) < 0 ? $"{a}:{b}" : $"{b}:{a}";
            return BaselineCorridorTransits.TryGetValue(key, out var est) ? est : (12.0, 18.0);
        }

        private long LookupBulletinConsumableMinor(string slug, long fallbackMinor, string portId)
        {
            if (BulletinByGood != null && BulletinByGood.TryGetValue(slug, out var qs) && qs != null)
            {
                for (int i = 0; i < qs.Count; i++)
                {
                    var q = qs[i];
                    if (q != null && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L &&
                        string.Equals((q.PortId ?? q.Venue ?? string.Empty).Trim(), portId, StringComparison.OrdinalIgnoreCase))
                        return q.BestAskMinor.Value;
                }
                for (int i = 0; i < qs.Count; i++)
                {
                    var q = qs[i];
                    if (q != null && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L)
                        return q.BestAskMinor.Value;
                }
            }
            var def = FindGoodByNameOrCode(slug);
            return def != null && def.ReferencePriceCr > 0m ? (long)Math.Round(def.ReferencePriceCr * 100m) : fallbackMinor;
        }

        /// <summary>The best bid for a good at one port, or 0 when that port has none (53a B-347).</summary>
        private long LookupBulletinBestBidMinor(string slug, string portId)
        {
            if (BulletinByGood == null || !BulletinByGood.TryGetValue(slug, out var qs) || qs == null) return 0L;
            for (int i = 0; i < qs.Count; i++)
            {
                var q = qs[i];
                if (q == null || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                if (string.Equals((q.PortId ?? q.Venue ?? string.Empty).Trim(), portId, StringComparison.OrdinalIgnoreCase))
                    return q.BestBidMinor.Value;
            }
            return 0L;
        }

        /// <summary>
        /// Wave MA / NY: Scans every commodity across all ports in the Daily Port Bulletin to surface
        /// cross-port arbitrage corridors with route fuel/provisions burn, net cr/day, and refining value-add.
        /// </summary>
        public List<BulletinCommoditySpreadRow> ComputeBulletinSpreadMatrix(
            string searchQuery = null,
            bool onlyFromCurrentPort = false,
            bool sortByNetPerDay = false,
            Func<string, string, (double days, double burnTonnes)?> liveChartLookup = null)
        {
            var results = new List<BulletinCommoditySpreadRow>();
            if (BulletinByGood == null || BulletinByGood.Count == 0)
                return results;

            string q = (searchQuery ?? string.Empty).Trim();
            string curVenue = (ActiveVenue ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(curVenue))
                curVenue = (AboardDockedPortHint ?? string.Empty).Trim().ToLowerInvariant();
            bool hasHull = !string.IsNullOrEmpty(ShipHullId);

            var visitedSlugs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in BulletinByGood)
            {
                var quotes = kv.Value;
                if (quotes == null || quotes.Count < 2) continue;
                string slug = CanonicalCargoGoodSlug(kv.Key);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions")
                    continue;
                if (!visitedSlugs.Add(slug)) continue;

                var goodDef = FindGoodByNameOrCode(slug);
                string rawLabel = goodDef != null && !string.IsNullOrEmpty(goodDef.Label)
                    ? goodDef.Label
                    : slug.Replace('_', ' ');
                string goodLabel = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(rawLabel);
                int holdFit = hasHull ? ComputeMaxAdditionalUnitsForHold(slug) : int.MaxValue;

                bool foundBest = false;
                BulletinCommoditySpreadRow best = default;
                for (int b = 0; b < quotes.Count; b++)
                {
                    var buyQ = quotes[b];
                    if (buyQ == null || !buyQ.BestAskMinor.HasValue || buyQ.BestAskMinor.Value <= 0 || buyQ.AskQuantity <= 0)
                        continue;
                    string buyPortId = !string.IsNullOrEmpty(buyQ.PortId) ? buyQ.PortId : buyQ.Venue;
                    if (string.IsNullOrWhiteSpace(buyPortId)) continue;
                    bool isBuyHere = buyQ.IsCurrentPort ||
                        (!string.IsNullOrEmpty(curVenue) &&
                         (string.Equals(buyPortId.Trim(), curVenue, StringComparison.OrdinalIgnoreCase) ||
                          (!string.IsNullOrEmpty(buyQ.Venue) && string.Equals(buyQ.Venue.Trim(), curVenue, StringComparison.OrdinalIgnoreCase))));
                    if (onlyFromCurrentPort && !isBuyHere) continue;

                    long askMinor = buyQ.BestAskMinor.Value;
                    for (int s = 0; s < quotes.Count; s++)
                    {
                        if (s == b) continue;
                        var sellQ = quotes[s];
                        if (sellQ == null || !sellQ.BestBidMinor.HasValue || sellQ.BestBidMinor.Value <= askMinor || sellQ.BidQuantity <= 0)
                            continue;
                        string sellPortId = !string.IsNullOrEmpty(sellQ.PortId) ? sellQ.PortId : sellQ.Venue;
                        if (string.IsNullOrWhiteSpace(sellPortId)) continue;
                        if (string.Equals(buyPortId.Trim(), sellPortId.Trim(), StringComparison.OrdinalIgnoreCase))
                            continue;

                        long bidMinor = sellQ.BestBidMinor.Value;
                        long spreadMinor = bidMinor - askMinor;
                        int bookDepth = Math.Min(buyQ.AskQuantity, sellQ.BidQuantity);
                        int holdLoad = hasHull ? Math.Min(bookDepth, Math.Max(0, holdFit)) : bookDepth;
                        long estProfit = holdLoad > 0 ? spreadMinor * holdLoad : 0;
                        // Review B-88 / B-143: Integer half-up ROI matching Web `Math.round((spread * 100) / ask)` so tie-break order matches.
                        float roi = RoundHalfUpInt(spreadMinor * 100.0 / askMinor);
                        string normBuy = buyPortId.Trim().ToLowerInvariant();
                        string normSell = sellPortId.Trim().ToLowerInvariant();
                        var transit = EstimateCorridorTransitEconomics(normBuy, normSell, liveChartLookup);
                        long fuelPriceMinor = LookupBulletinConsumableMinor("propellant", 4000L, normBuy);
                        long storesPriceMinor = LookupBulletinConsumableMinor("provisions", 1000L, normBuy);
                        long estTripCostMinor = (long)Math.Ceiling(transit.burnTonnes) * fuelPriceMinor
                            + (long)Math.Ceiling(transit.days) * storesPriceMinor;
                        long estNetLoadProfitMinor = estProfit - estTripCostMinor;
                        long netPerDayMinor = RoundHalfUp(estNetLoadProfitMinor / Math.Max(0.5, transit.days));

                        string refinedSlug = string.Empty;
                        string refinedLabel = string.Empty;
                        long refinedExtraPerInput = 0L;
                        if (SpreadRefiningUpgrades.TryGetValue(slug, out var upg))
                        {
                            long prodBid = LookupBulletinBestBidMinor(upg.productSlug, normSell);
                            if (prodBid > 0L)
                            {
                                long refinedPerInput = RoundHalfUp(prodBid * upg.outPerBatch / (double)upg.inPerBatch);
                                long delta = refinedPerInput - bidMinor;
                                if (delta > 0L)
                                {
                                    refinedSlug = upg.productSlug;
                                    refinedLabel = upg.productLabel;
                                    refinedExtraPerInput = delta;
                                }
                            }
                        }

                        // By what the load earns: one high bid for a unit or two never hides the port that takes the rest.
                        bool better = !foundBest ||
                            estProfit > best.EstLoadProfitMinor ||
                            (estProfit == best.EstLoadProfitMinor && spreadMinor > best.UnitSpreadMinor) ||
                            (spreadMinor == best.UnitSpreadMinor && estProfit == best.EstLoadProfitMinor && isBuyHere && !best.IsBuyAtCurrentPort);
                        if (better)
                        {
                            foundBest = true;
                            best = new BulletinCommoditySpreadRow
                            {
                                GoodSlug = slug,
                                GoodLabel = goodLabel,
                                BuyPortId = normBuy,
                                BuyPortName = !string.IsNullOrEmpty(buyQ.PortName) ? buyQ.PortName : FormatArrivalPortDisplayName(buyPortId),
                                BuyAskMinor = askMinor,
                                BuyAskQty = buyQ.AskQuantity,
                                IsBuyAtCurrentPort = isBuyHere,
                                SellPortId = normSell,
                                SellPortName = !string.IsNullOrEmpty(sellQ.PortName) ? sellQ.PortName : FormatArrivalPortDisplayName(sellPortId),
                                SellBidMinor = bidMinor,
                                SellBidQty = sellQ.BidQuantity,
                                UnitSpreadMinor = spreadMinor,
                                RoiPercent = roi,
                                BookDepthQty = bookDepth,
                                HoldLoadQty = holdLoad,
                                EstLoadProfitMinor = estProfit,
                                RouteDays = transit.days,
                                EstBurnTonnes = transit.burnTonnes,
                                EstTripCostMinor = estTripCostMinor,
                                EstNetLoadProfitMinor = estNetLoadProfitMinor,
                                NetProfitPerDayMinor = netPerDayMinor,
                                RefinedProductSlug = refinedSlug,
                                RefinedProductLabel = refinedLabel,
                                RefinedExtraPerInputMinor = refinedExtraPerInput
                            };
                        }
                    }
                }

                if (!foundBest) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit =
                        best.GoodLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        best.GoodSlug.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        best.BuyPortName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        best.BuyPortId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        best.SellPortName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        best.SellPortId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                }
                results.Add(best);
            }

            results.Sort((a, b) =>
            {
                if (sortByNetPerDay)
                {
                    int ndCmp = b.NetProfitPerDayMinor.CompareTo(a.NetProfitPerDayMinor);
                    if (ndCmp != 0) return ndCmp;
                    int npCmp = b.EstNetLoadProfitMinor.CompareTo(a.EstNetLoadProfitMinor);
                    if (npCmp != 0) return npCmp;
                }
                int pCmp = b.EstLoadProfitMinor.CompareTo(a.EstLoadProfitMinor);
                if (pCmp != 0) return pCmp;
                int sCmp = b.UnitSpreadMinor.CompareTo(a.UnitSpreadMinor);
                if (sCmp != 0) return sCmp;
                int rCmp = b.RoiPercent.CompareTo(a.RoiPercent);
                if (rCmp != 0) return rCmp;
                return string.Compare(a.GoodLabel, b.GoodLabel, StringComparison.OrdinalIgnoreCase);
            });
            return results;
        }

        public struct BulletinRoundTripLoop
        {
            public string PortAId;
            public string PortAName;
            public string PortBId;
            public string PortBName;
            public bool StartsAtCurrentPort;
            public string OutGoodSlug;
            public string OutGoodLabel;
            public int OutQty;
            public long OutBuyAskMinor;
            public long OutSellBidMinor;
            public long OutProfitMinor;
            public string BackGoodSlug;
            public string BackGoodLabel;
            public int BackQty;
            public long BackBuyAskMinor;
            public long BackSellBidMinor;
            public long BackProfitMinor;
            public long CombinedProfitMinor;
        }

        public struct DestinationTopBidEntry
        {
            public string GoodSlug;
            public string GoodLabel;
            public long BestBidMinor;
            public int BidQty;
        }

        public struct CargoRefiningOpportunity
        {
            public string InputSlug;
            public string OutputSlug;
            public string OutputLabel;
            public int RatioIn;
            public int RatioOut;
            public int ConvertibleInputQty;
            public int RefinedOutputQty;
            public int NeedsMoreForLot;
            public long RawSaleMinor;
            public string RawBestPortName;
            public long RefinedSaleMinor;
            public string RefinedBestPortName;
            public long ValueAddMinor;
            public bool HasMarketComparison;
            public string SummaryText;
        }

        /// <summary>
        /// Wave MX / Review B-81: Evaluates exact single-input player milling/refining recipes from
        /// `crates/tacsim/content/industry/recipes-v2.json` (10:4 metal_ore->metals, 20:8 ice_ore->volatiles,
        /// 5:4 carbon_ore->carbon_feedstock, 5:4 metals->structural_alloys; no player propellant recipe).
        /// </summary>
        public bool TryEvaluateCargoRefiningOpportunity(string goodId, int quantity, out CargoRefiningOpportunity opp)
        {
            opp = default;
            if (string.IsNullOrWhiteSpace(goodId) || quantity <= 0) return false;
            string slug = CanonicalCargoGoodSlug(goodId);
            string outSlug;
            string outLabel;
            int ratioIn;
            int ratioOut;
            switch (slug)
            {
                case "metal_ore":
                    outSlug = "metals";
                    outLabel = "Metals";
                    ratioIn = 10;
                    ratioOut = 4;
                    break;
                case "ice_ore":
                    outSlug = "volatiles";
                    outLabel = "Volatiles";
                    ratioIn = 20;
                    ratioOut = 8;
                    break;
                case "carbon_ore":
                    outSlug = "carbon_feedstock";
                    outLabel = "Carbon Feedstock";
                    ratioIn = 5;
                    ratioOut = 4;
                    break;
                case "metals":
                    outSlug = "structural_alloys";
                    outLabel = "Structural Alloys";
                    ratioIn = 5;
                    ratioOut = 4;
                    break;
                default:
                    return false;
            }

            int lots = quantity / ratioIn;
            int convIn = lots * ratioIn;
            int outQty = lots * ratioOut;
            int needsMore = convIn <= 0 ? (ratioIn - quantity) : 0;

            long rawBidMinor = 0;
            long rawSale = 0;
            string rawPort = string.Empty;
            if (TryGetBestBulletinBid(slug, out var rawQ, qty: Math.Max(1, convIn)) && rawQ.BestBidMinor.HasValue && rawQ.BestBidMinor.Value > 0)
            {
                rawBidMinor = rawQ.BestBidMinor.Value;
                rawSale = rawBidMinor * Math.Min(convIn, rawQ.BidQuantity);
                rawPort = rawQ.PortName ?? string.Empty;
            }
            long refBidMinor = 0;
            long refSale = 0;
            string refPort = string.Empty;
            if (TryGetBestBulletinBid(outSlug, out var refQ, qty: Math.Max(1, outQty)) && refQ.BestBidMinor.HasValue && refQ.BestBidMinor.Value > 0)
            {
                refBidMinor = refQ.BestBidMinor.Value;
                refSale = refBidMinor * Math.Min(outQty, refQ.BidQuantity);
                refPort = refQ.PortName ?? string.Empty;
            }

            bool hasCmp = convIn > 0 && rawBidMinor > 0 && refBidMinor > 0;
            long valueAdd = hasCmp ? (refSale - rawSale) : 0;

            string summary;
            if (needsMore > 0)
            {
                summary = $"REFINING ({ratioIn}:{ratioOut}): Need +{needsMore}t more for {outLabel} mill lot";
            }
            else if (hasCmp)
            {
                long rawCr = RoundHalfUp(rawSale / 100.0);
                long refCr = RoundHalfUp(refSale / 100.0);
                long deltaCr = RoundHalfUp(Math.Abs(valueAdd) / 100.0);
                string verdict = valueAdd > 0
                    ? $"+{deltaCr}cr {BeforeWorksFee}"
                    : (valueAdd < 0 ? $"-{deltaCr}cr (SELL RAW)" : $"even {BeforeWorksFee}");
                summary = $"REFINING ({ratioIn}:{ratioOut}): {convIn}t -> {outQty}t {outLabel} (~{refCr}cr @ {refPort} vs ~{rawCr}cr raw · {verdict})";
            }
            else
            {
                summary = $"REFINING ({ratioIn}:{ratioOut}): {convIn}t -> {outQty}t {outLabel} at Port Works";
            }

            opp = new CargoRefiningOpportunity
            {
                InputSlug = slug,
                OutputSlug = outSlug,
                OutputLabel = outLabel,
                RatioIn = ratioIn,
                RatioOut = ratioOut,
                ConvertibleInputQty = convIn,
                RefinedOutputQty = outQty,
                NeedsMoreForLot = needsMore,
                RawSaleMinor = rawSale,
                RawBestPortName = rawPort,
                RefinedSaleMinor = refSale,
                RefinedBestPortName = refPort,
                ValueAddMinor = valueAdd,
                HasMarketComparison = hasCmp,
                SummaryText = summary
            };
            return true;
        }

        public bool HasLocalFundedBidForGood(string goodId)
        {
            if (string.IsNullOrWhiteSpace(goodId)) return false;
            string want = CanonicalCargoGoodSlug(goodId);
            if (string.IsNullOrEmpty(want)) return false;
            for (int i = 0; i < Listings.Count; i++)
            {
                var l = Listings[i];
                if (l == null || !l.IsWantedBid || !l.IsFunded || l.Quantity <= 0 || l.UnitPriceMinor <= 0)
                    continue;
                if (string.Equals(CanonicalCargoGoodSlug(!string.IsNullOrEmpty(l.GoodCode) ? l.GoodCode : l.ItemName), want, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            var quotes = GetBulletinQuotesForGood(want);
            if (quotes != null)
            {
                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q != null && q.IsCurrentPort && q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0 && q.BidQuantity > 0)
                        return true;
                }
            }
            return false;
        }

        public struct DestinationBackhaulBrief
        {
            public string DestPortId;
            public string DestPortName;
            public List<DestinationTopBidEntry> TopBids;
            public string TopBidsSummary;
            public bool HasBackhaul;
            public string GoodSlug;
            public string GoodLabel;
            public long BuyAskMinor;
            public string SellPortId;
            public string SellPortName;
            public long SellBidMinor;
            public long UnitSpreadMinor;
            public int RoiPct;
            public int LoadableQty;
            public long EstProfitMinor;
            public bool IsReturnToOrigin;
            public string BackhaulSummary;
        }

        /// <summary>
        /// Wave MV: Evaluates the Daily Port Bulletin for a chosen Sailing Plan destination port,
        /// returning its top standing buyer bids and the best profitable backhaul cargo (preferring
        /// return to the player's current port so the ship doesn't deadhead empty).
        /// </summary>
        public bool TryEvaluateDestinationBackhaulBrief(string destPortId, out DestinationBackhaulBrief brief)
        {
            brief = default;
            if (string.IsNullOrWhiteSpace(destPortId) || BulletinByGood.Count == 0)
                return false;

            string normDest = destPortId.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(normDest)) return false;

            string curOriginRaw = !string.IsNullOrEmpty(ActiveVenue) ? ActiveVenue : ShipDockedPort;
            string normOrigin = (curOriginRaw ?? string.Empty).Trim().ToLowerInvariant();
            string destName = FormatArrivalPortDisplayName(normDest);
            int maxHoldT = Mathf.Max(1, HoldMassLimitTonnes);

            var topBids = new List<DestinationTopBidEntry>();
            bool foundBack = false;
            bool bestIsReturn = false;
            long bestEstProfit = 0;
            DestinationBackhaulBrief bestBrief = default;

            foreach (var kv in BulletinByGood)
            {
                var quotes = kv.Value;
                if (quotes == null || quotes.Count == 0) continue;
                string slug = CanonicalCargoGoodSlug(kv.Key);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions")
                    continue;
                var goodDef = FindGoodByNameOrCode(slug);
                string rawLabel = goodDef != null && !string.IsNullOrEmpty(goodDef.Label)
                    ? goodDef.Label
                    : slug.Replace('_', ' ');
                string label = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(rawLabel);

                PortBulletinQuote destQuote = null;
                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q == null) continue;
                    string qPort = (!string.IsNullOrEmpty(q.PortId) ? q.PortId : (q.Venue ?? string.Empty)).Trim().ToLowerInvariant();
                    if (string.Equals(qPort, normDest, StringComparison.OrdinalIgnoreCase))
                    {
                        destQuote = q;
                        if (!string.IsNullOrEmpty(q.PortName)) destName = q.PortName;
                        break;
                    }
                }
                if (destQuote == null) continue;

                if (destQuote.BestBidMinor.HasValue && destQuote.BestBidMinor.Value > 0 && destQuote.BidQuantity > 0)
                {
                    topBids.Add(new DestinationTopBidEntry
                    {
                        GoodSlug = slug,
                        GoodLabel = label,
                        BestBidMinor = destQuote.BestBidMinor.Value,
                        BidQty = destQuote.BidQuantity
                    });
                }

                if (IsOrderableTradeGood(kv.Key, goodDef) &&
                    IsOrderableTradeGood(slug, goodDef) &&
                    destQuote.BestAskMinor.HasValue && destQuote.BestAskMinor.Value > 0 && destQuote.AskQuantity > 0)
                {
                    long askMinor = destQuote.BestAskMinor.Value;
                    for (int j = 0; j < quotes.Count; j++)
                    {
                        var sellQ = quotes[j];
                        if (sellQ == null || !sellQ.BestBidMinor.HasValue || sellQ.BestBidMinor.Value <= askMinor || sellQ.BidQuantity <= 0)
                            continue;
                        string sellPort = (!string.IsNullOrEmpty(sellQ.PortId) ? sellQ.PortId : (sellQ.Venue ?? string.Empty)).Trim().ToLowerInvariant();
                        if (string.IsNullOrEmpty(sellPort) || string.Equals(sellPort, normDest, StringComparison.OrdinalIgnoreCase))
                            continue;
                        long spread = sellQ.BestBidMinor.Value - askMinor;
                        int qty = Mathf.Min(maxHoldT, Mathf.Min(destQuote.AskQuantity, sellQ.BidQuantity));
                        if (qty <= 0) continue;
                        long estProfit = spread * qty;
                        bool isRet = !string.IsNullOrEmpty(normOrigin) && string.Equals(sellPort, normOrigin, StringComparison.OrdinalIgnoreCase);
                        bool better = !foundBack ||
                            (isRet && !bestIsReturn) ||
                            (isRet == bestIsReturn && estProfit > bestEstProfit);
                        if (better)
                        {
                            foundBack = true;
                            bestIsReturn = isRet;
                            bestEstProfit = estProfit;
                            int roiPct = RoundHalfUpInt(spread * 100.0 / askMinor);
                            string sellName = !string.IsNullOrEmpty(sellQ.PortName) ? sellQ.PortName : FormatArrivalPortDisplayName(sellPort);
                            bestBrief = new DestinationBackhaulBrief
                            {
                                HasBackhaul = true,
                                GoodSlug = slug,
                                GoodLabel = label,
                                BuyAskMinor = askMinor,
                                SellPortId = sellPort,
                                SellPortName = sellName,
                                SellBidMinor = sellQ.BestBidMinor.Value,
                                UnitSpreadMinor = spread,
                                RoiPct = roiPct,
                                LoadableQty = qty,
                                EstProfitMinor = estProfit,
                                IsReturnToOrigin = isRet
                            };
                        }
                    }
                }
            }

            if (topBids.Count == 0 && !foundBack)
                return false;

            topBids.Sort((a, b) =>
            {
                int cmp = b.BestBidMinor.CompareTo(a.BestBidMinor);
                if (cmp != 0) return cmp;
                return string.Compare(a.GoodLabel, b.GoodLabel, StringComparison.OrdinalIgnoreCase);
            });
            if (topBids.Count > 3)
                topBids.RemoveRange(3, topBids.Count - 3);

            var topSb = new System.Text.StringBuilder(128);
            for (int i = 0; i < topBids.Count; i++)
            {
                if (i > 0) topSb.Append(" · ");
                // Review B-143: Round half-up instead of truncating credits in destination brief.
                topSb.Append($"{topBids[i].GoodLabel} {RoundHalfUp(topBids[i].BestBidMinor / 100.0)}cr");
            }

            brief = bestBrief;
            brief.DestPortId = normDest;
            brief.DestPortName = destName;
            brief.TopBids = topBids;
            brief.TopBidsSummary = topSb.ToString();
            if (brief.HasBackhaul)
            {
                brief.BackhaulSummary =
                    $"Buy {brief.GoodLabel} @ {RoundHalfUp(brief.BuyAskMinor / 100.0)}cr → {brief.SellPortName} @ {RoundHalfUp(brief.SellBidMinor / 100.0)}cr (+{RoundHalfUp(brief.UnitSpreadMinor / 100.0)}cr/t · +{brief.RoiPct}% · Est. +{RoundHalfUp(brief.EstProfitMinor / 100.0)}cr for {brief.LoadableQty}t)";
            }
            return true;
        }

        /// <summary>
        /// Wave MP: Pairs profitable outbound (`Port A -> Port B`) and return (`Port B -> Port A`)
        /// Daily Port Bulletin commodity spreads to find two-leg round-trip trade loops without deadheading.
        /// Prioritizes loops starting at the player's current port, then highest combined profit.
        /// </summary>
        public List<BulletinRoundTripLoop> ComputeBestRoundTripBulletinLoops(bool onlyFromCurrentPort = false)
        {
            var loops = new List<BulletinRoundTripLoop>();
            var spreads = ComputeBulletinSpreadMatrix();
            if (spreads == null || spreads.Count < 2)
                return loops;

            var seenPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < spreads.Count; i++)
            {
                var outLeg = spreads[i];
                if (onlyFromCurrentPort && !outLeg.IsBuyAtCurrentPort)
                    continue;
                if (string.IsNullOrEmpty(outLeg.BuyPortId) || string.IsNullOrEmpty(outLeg.SellPortId))
                    continue;
                if (!IsOrderableTradeGood(outLeg.GoodSlug, FindGoodByNameOrCode(outLeg.GoodSlug)))
                    continue;

                int outQty = outLeg.HoldLoadQty > 0
                    ? outLeg.HoldLoadQty
                    : Math.Min(25, Math.Max(1, outLeg.BookDepthQty));
                long outProfit = outLeg.HoldLoadQty > 0
                    ? outLeg.EstLoadProfitMinor
                    : outLeg.UnitSpreadMinor * outQty;
                if (outProfit <= 0L) continue;

                BulletinCommoditySpreadRow bestBack = default;
                int bestBackQty = 0;
                long bestBackProfit = 0L;
                bool foundBack = false;

                for (int j = 0; j < spreads.Count; j++)
                {
                    if (i == j) continue;
                    var retLeg = spreads[j];
                    if (!IsOrderableTradeGood(retLeg.GoodSlug, FindGoodByNameOrCode(retLeg.GoodSlug)))
                        continue;
                    if (!string.Equals(retLeg.BuyPortId, outLeg.SellPortId, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(retLeg.SellPortId, outLeg.BuyPortId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    int bQty = retLeg.HoldLoadQty > 0
                        ? retLeg.HoldLoadQty
                        : Math.Min(25, Math.Max(1, retLeg.BookDepthQty));
                    long bProfit = retLeg.HoldLoadQty > 0
                        ? retLeg.EstLoadProfitMinor
                        : retLeg.UnitSpreadMinor * bQty;
                    if (bProfit <= 0L) continue;
                    if (!foundBack || bProfit > bestBackProfit)
                    {
                        foundBack = true;
                        bestBack = retLeg;
                        bestBackQty = bQty;
                        bestBackProfit = bProfit;
                    }
                }

                if (!foundBack) continue;

                // Deduplicate A->B->A vs B->A->B when not filtered by current port
                string pairKey = string.Compare(outLeg.BuyPortId, outLeg.SellPortId, StringComparison.OrdinalIgnoreCase) <= 0
                    ? $"{outLeg.BuyPortId}:{outLeg.SellPortId}:{outLeg.GoodSlug}:{bestBack.GoodSlug}"
                    : $"{outLeg.SellPortId}:{outLeg.BuyPortId}:{bestBack.GoodSlug}:{outLeg.GoodSlug}";
                if (!outLeg.IsBuyAtCurrentPort && !seenPairs.Add(pairKey))
                    continue;
                if (outLeg.IsBuyAtCurrentPort)
                    seenPairs.Add(pairKey);

                loops.Add(new BulletinRoundTripLoop
                {
                    PortAId = outLeg.BuyPortId,
                    PortAName = outLeg.BuyPortName,
                    PortBId = outLeg.SellPortId,
                    PortBName = outLeg.SellPortName,
                    StartsAtCurrentPort = outLeg.IsBuyAtCurrentPort,
                    OutGoodSlug = outLeg.GoodSlug,
                    OutGoodLabel = outLeg.GoodLabel,
                    OutQty = outQty,
                    OutBuyAskMinor = outLeg.BuyAskMinor,
                    OutSellBidMinor = outLeg.SellBidMinor,
                    OutProfitMinor = outProfit,
                    BackGoodSlug = bestBack.GoodSlug,
                    BackGoodLabel = bestBack.GoodLabel,
                    BackQty = bestBackQty,
                    BackBuyAskMinor = bestBack.BuyAskMinor,
                    BackSellBidMinor = bestBack.SellBidMinor,
                    BackProfitMinor = bestBackProfit,
                    CombinedProfitMinor = outProfit + bestBackProfit
                });
            }

            loops.Sort((a, b) =>
            {
                int curCmp = b.StartsAtCurrentPort.CompareTo(a.StartsAtCurrentPort);
                if (curCmp != 0) return curCmp;
                int pCmp = b.CombinedProfitMinor.CompareTo(a.CombinedProfitMinor);
                if (pCmp != 0) return pCmp;
                return string.Compare(a.PortAId, b.PortAId, StringComparison.OrdinalIgnoreCase);
            });
            return loops;
        }

        public struct SailingTripEconomics
        {
            public int NeedFuelTonnes;
            public int NeedStoresDays;
            public int RoundTripFuelTonnes;
            public bool RoundTripFuelReady;
            public int RoundTripFuelDeficit;
            public long FuelBurnCostMinor;
            public long StoresBurnCostMinor;
            public long TotalBurnCostMinor;
            public bool HasCargoPayout;
            public DestinationCargoNetPnl CargoNetPnl;
            public long NetTripProfitMinor;
        }

        private long ResolveBestConsumableAskUnitMinor(string slug, long fallbackMinor)
        {
            long best = 0;
            if (Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0) continue;
                    long price = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                    if (price <= 0) continue;
                    string g = CanonicalCargoGoodSlug(row.GoodCode);
                    if (string.IsNullOrEmpty(g)) g = CanonicalCargoGoodSlug(row.ItemName);
                    if (g == slug && (best == 0 || price < best))
                        best = price;
                }
            }
            if (best > 0) return best;

            var quotes = GetBulletinQuotesForGood(slug);
            if (quotes != null)
            {
                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q == null || !q.BestAskMinor.HasValue || q.BestAskMinor.Value <= 0 || q.AskQuantity <= 0)
                        continue;
                    if (best == 0 || q.BestAskMinor.Value < best)
                        best = q.BestAskMinor.Value;
                }
            }
            return best > 0 ? best : fallbackMinor;
        }

        /// <summary>
        /// Wave MB: Evaluates fuel &amp; provisions trip burn cost (using local asks, bulletin asks, or
        /// corridor reference rates), round-trip fuel reserve sufficiency, and burn-adjusted net trip
        /// profit for a planned passage to <paramref name="destPort"/>.
        /// </summary>
        public SailingTripEconomics EvaluateSailingTripEconomics(string destPort, int needFuelTonnes, int needStoresDays)
        {
            int safeFuel = Math.Max(0, needFuelTonnes);
            int safeStores = Math.Max(0, needStoresDays);
            int rtFuel = safeFuel * 2;
            int haveFuel = Math.Max(0, TankTonnes);
            long fuelUnitMinor = safeFuel > 0 ? ResolveBestConsumableAskUnitMinor("propellant", 1200L) : 0L;
            long storesUnitMinor = safeStores > 0 ? ResolveBestConsumableAskUnitMinor("provisions", 1500L) : 0L;
            long fuelCost = safeFuel * fuelUnitMinor;
            long storesCost = safeStores * storesUnitMinor;
            long totalBurn = fuelCost + storesCost;

            bool hasCargo = TryEstimateDestinationCargoNetPnl(destPort, out var cargoNetPnl);
            long baseReturn = hasCargo
                ? (cargoNetPnl.HasCostBasis ? cargoNetPnl.NetPnlMinor : cargoNetPnl.Payout.EstimatedGrossMinor)
                : 0L;

            return new SailingTripEconomics
            {
                NeedFuelTonnes = safeFuel,
                NeedStoresDays = safeStores,
                RoundTripFuelTonnes = rtFuel,
                RoundTripFuelReady = safeFuel <= 0 || haveFuel >= rtFuel,
                RoundTripFuelDeficit = Math.Max(0, rtFuel - haveFuel),
                FuelBurnCostMinor = fuelCost,
                StoresBurnCostMinor = storesCost,
                TotalBurnCostMinor = totalBurn,
                HasCargoPayout = hasCargo,
                CargoNetPnl = cargoNetPnl,
                NetTripProfitMinor = baseReturn - totalBurn
            };
        }

        public struct SpectralOreValuation
        {
            public string SpectralCode;
            public string CompositionSummary;
            public string TopOreSlug;
            public string TopOreLabel;
            public long BestBidMinor;
            /// <summary>Units that sell at the bid (53a B-041).</summary>
            public int WantedQty;
            public string BestPortLabel;
            public bool IsLiveBulletin;
        }

        public struct SpectralOreFamilyOption
        {
            public string FamilyToken;
            public string OreSlug;
            public string OreLabel;
            public long BestBidMinor;
            public int BestBidQty;
            public string BestPortLabel;
            public bool IsLiveBulletin;
            public bool IsPrimaryDefault;
            public bool IsTopValue;
        }

        /// <summary>
        /// Wave MQ: Returns all legal server ore-family targets for a rock's spectral class
        /// (mirroring `crates/tacsim/src/space/mining.rs` `families()` &amp; `primary_family()`)
        /// priced against live Daily Port Bulletins (falling back to corridor reference bids).
        /// </summary>
        public List<SpectralOreFamilyOption> GetSpectralOreFamilyOptions(string spectralCode)
        {
            var opts = new List<SpectralOreFamilyOption>(2);
            if (string.IsNullOrWhiteSpace(spectralCode))
                return opts;
            string s = spectralCode.Trim().ToUpperInvariant();
            (string famTok, string washKey, bool isPrimary)[] defs;
            if (s.StartsWith("M", StringComparison.Ordinal))
            {
                defs = new[]
                {
                    ("metals", "metals", true),
                    ("strategic_elements", "strategic", false)
                };
            }
            else if (s.StartsWith("C", StringComparison.Ordinal))
            {
                defs = new[]
                {
                    ("volatiles", "volatiles", true),
                    ("carbon_feedstock", "carbon", false)
                };
            }
            else if (s.StartsWith("S", StringComparison.Ordinal))
            {
                defs = new[]
                {
                    ("metals", "metals", true)
                };
            }
            else
            {
                return opts;
            }

            long maxBid = -1;
            int maxIdx = -1;
            for (int i = 0; i < defs.Length; i++)
            {
                if (!TryResolveWashFamilyOreMarket(defs[i].washKey, out var q))
                    continue;
                var opt = new SpectralOreFamilyOption
                {
                    FamilyToken = defs[i].famTok,
                    OreSlug = q.OreSlug,
                    OreLabel = q.OreLabel,
                    BestBidMinor = q.BestBidMinor,
                    BestBidQty = q.BestBidQty,
                    BestPortLabel = q.BestPortLabel,
                    IsLiveBulletin = q.IsLiveBulletin,
                    IsPrimaryDefault = defs[i].isPrimary,
                    IsTopValue = false
                };
                opts.Add(opt);
                if (opt.BestBidMinor > maxBid)
                {
                    maxBid = opt.BestBidMinor;
                    maxIdx = opts.Count - 1;
                }
            }
            if (maxIdx >= 0)
            {
                var top = opts[maxIdx];
                top.IsTopValue = true;
                opts[maxIdx] = top;
            }
            return opts;
        }

        public struct OrbitalMiningClusterSummary
        {
            public string ClusterId;
            public string Label;
            public string Zone;
            public string TenureSummary;
            public string AnchorBody;
            public string RockComposition;
            public bool HasMType;
            public bool IsSyndicateHeld;
            public string TopOreLabel;
            public long TopBidMinor;
            public string BestPortLabel;
            public int FreeHoldTonnes;
            public long EstFullHoldMinor;
            /// <summary>Review B-208: Optional one-way transit estimate &amp; net value adjusted for round-trip fuel.</summary>
            public int TransitSeconds;
            public int TransitFuelTonnes;
            public long EstNetRunMinor;
            public string AutopilotCommand;
        }

        /// <summary>
        /// Wave MR + Review B-208: Evaluates the 4 canonical orbital asteroid mining clusters
        /// (`crates/tacsim/content/lane/ceres_phobos.json`) against live Daily Port Bulletins,
        /// ship hold capacity, and optional transit distance/fuel, ranking best net-value belts first.
        /// </summary>
        public List<OrbitalMiningClusterSummary> EvaluateOrbitalMiningClusters(
            string currentBodyId = null,
            IReadOnlyList<TacSim.Space.SolarChartRoute> routes = null)
        {
            var defs = new (string id, string label, string zone, string tenure, string anchor, string comp, string[] spectrals, bool syndicate)[]
            {
                ("ceres_halo", "Ceres Halo", "Core", "Patrolled Commons", "ceres", "C / S / C", new[] { "C-TYPE", "S-TYPE" }, false),
                ("kirkwood_gap_3_1", "Kirkwood 3:1 Gap", "Frontier", "Open Claims", "ceres", "S / M / C", new[] { "S-TYPE", "M-TYPE", "C-TYPE" }, false),
                ("pallas_inclined_belt", "Pallas Inclined Belt", "Frontier", "Syndicate + Open", "pallas", "S / M / S", new[] { "S-TYPE", "M-TYPE" }, true),
                ("saturn_b_ring_edge", "Saturn B-Ring Edge", "Frontier", "Open Claims", "titan", "C / C / S", new[] { "C-TYPE", "S-TYPE" }, false)
            };

            // Review B-201 / B-139: A full hold shows 0t free (never invent 100t); only fall back when stowage is absent.
            int estTonnes = HasAuthoritativeStowage
                ? (int)Math.Max(0L, (HoldMassLimitKg - HoldMassKg) / 1000L)
                : (HoldMassLimitTonnes > 0 ? Math.Max(0, HoldMassLimitTonnes - HoldMassTonnes) : 0);

            string curBodyNorm = (currentBodyId ?? string.Empty).Trim().ToLowerInvariant();
            const long PropRefMinorPerT = 5000L;
            (int secs, int fuelT, int distRank) ResolveAnchorTransit(string anchor)
            {
                string anchorNorm = (anchor ?? string.Empty).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(curBodyNorm) && curBodyNorm == anchorNorm)
                    return (0, 0, 0);
                if (routes != null)
                {
                    for (int ri = 0; ri < routes.Count; ri++)
                    {
                        var r = routes[ri];
                        if (r == null) continue;
                        if (string.Equals(r.To, anchorNorm, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(r.Body, anchorNorm, StringComparison.OrdinalIgnoreCase))
                        {
                            var p = r.Loaded ?? r.Empty;
                            int secs = p != null && p.TotalSeconds > 0.0 ? (int)Math.Round(p.TotalSeconds) : -1;
                            int burn = p != null && p.BurnTonnes > 0.0 ? (int)Math.Ceiling(p.BurnTonnes) : -1;
                            int rank = secs >= 0 ? secs : (burn >= 0 ? burn * 100 : 1000000);
                            return (secs, burn, rank);
                        }
                    }
                }
                int fb = anchorNorm == "ceres" ? 1 : (anchorNorm == "pallas" ? 2 : 3);
                return (-1, -1, fb * 1000000);
            }

            var ranked = new List<(OrbitalMiningClusterSummary item, int distRank)>(defs.Length);
            for (int i = 0; i < defs.Length; i++)
            {
                var d = defs[i];
                string topOre = "Metal Ore";
                long topBid = 0;
                int topBidQty = 0;
                string bestPort = "Ceres Freeport";
                bool hasM = false;
                for (int si = 0; si < d.spectrals.Length; si++)
                {
                    if (string.Equals(d.spectrals[si], "M-TYPE", StringComparison.OrdinalIgnoreCase))
                        hasM = true;
                    var opts = GetSpectralOreFamilyOptions(d.spectrals[si]);
                    for (int oi = 0; oi < opts.Count; oi++)
                    {
                        if (opts[oi].BestBidMinor > topBid)
                        {
                            topBid = opts[oi].BestBidMinor;
                            topBidQty = opts[oi].BestBidQty;
                            topOre = opts[oi].OreLabel;
                            bestPort = opts[oi].BestPortLabel;
                        }
                    }
                }
                // Review B-203: Cap full-hold payout by live port bid intake (`bid_qty`).
                int sellableTonnes = topBidQty > 0 ? Math.Min(estTonnes, topBidQty) : estTonnes;
                long estFullHold = topBid * sellableTonnes;
                var tr = ResolveAnchorTransit(d.anchor);
                long roundTripFuelMinor = tr.fuelT > 0 ? tr.fuelT * 2L * PropRefMinorPerT : 0L;
                long estNetRun = Math.Max(0L, estFullHold - roundTripFuelMinor);
                ranked.Add((new OrbitalMiningClusterSummary
                {
                    ClusterId = d.id,
                    Label = d.label,
                    Zone = d.zone,
                    TenureSummary = d.tenure,
                    AnchorBody = d.anchor,
                    RockComposition = d.comp,
                    HasMType = hasM,
                    IsSyndicateHeld = d.syndicate,
                    TopOreLabel = topOre,
                    TopBidMinor = topBid,
                    BestPortLabel = bestPort,
                    FreeHoldTonnes = estTonnes,
                    EstFullHoldMinor = estFullHold,
                    TransitSeconds = tr.secs,
                    TransitFuelTonnes = tr.fuelT,
                    EstNetRunMinor = estNetRun,
                    AutopilotCommand = $"+helm/autopilot {d.id}"
                }, tr.distRank));
            }

            ranked.Sort((a, b) =>
            {
                long netA = estTonnes > 0 ? a.item.EstNetRunMinor : a.item.TopBidMinor;
                long netB = estTonnes > 0 ? b.item.EstNetRunMinor : b.item.TopBidMinor;
                int nCmp = netB.CompareTo(netA);
                if (nCmp != 0) return nCmp;
                int dCmp = a.distRank.CompareTo(b.distRank);
                if (dCmp != 0) return dCmp;
                int bCmp = b.item.TopBidMinor.CompareTo(a.item.TopBidMinor);
                if (bCmp != 0) return bCmp;
                int sCmp = a.item.IsSyndicateHeld.CompareTo(b.item.IsSyndicateHeld);
                if (sCmp != 0) return sCmp;
                int zCmp = string.Equals(b.item.Zone, "Core", StringComparison.OrdinalIgnoreCase)
                    .CompareTo(string.Equals(a.item.Zone, "Core", StringComparison.OrdinalIgnoreCase));
                if (zCmp != 0) return zCmp;
                return string.Compare(a.item.Label, b.item.Label, StringComparison.OrdinalIgnoreCase);
            });
            var list = new List<OrbitalMiningClusterSummary>(ranked.Count);
            for (int i = 0; i < ranked.Count; i++) list.Add(ranked[i].item);
            return list;
        }

        /// <summary>
        /// Wave MD: Maps an asteroid spectral class (<c>C-TYPE</c>, <c>S-TYPE</c>, <c>M-TYPE</c>) to
        /// its conserved ore families and highest public port market bid (preferring live Daily Port
        /// Bulletins, falling back to corridor reference bids).
        /// </summary>
        public bool TryResolveSpectralOreMarket(string spectralCode, out SpectralOreValuation valuation)
        {
            valuation = default;
            if (string.IsNullOrWhiteSpace(spectralCode)) return false;
            string s = spectralCode.Trim().ToUpperInvariant();
            string normalized;
            string composition;
            string[] families;
            if (s == "C" || s.StartsWith("C-TYPE", StringComparison.Ordinal) || s.Contains("CARBON"))
            {
                normalized = "C-TYPE";
                composition = "Ice + Carbon";
                families = new[] { "volatiles", "carbon" };
            }
            else if (s == "S" || s.StartsWith("S-TYPE", StringComparison.Ordinal) || s.Contains("SILICA"))
            {
                normalized = "S-TYPE";
                composition = "Metal Ore";
                families = new[] { "metals" };
            }
            else if (s == "M" || s.StartsWith("M-TYPE", StringComparison.Ordinal) || s.Contains("METAL"))
            {
                normalized = "M-TYPE";
                composition = "Metal + Strategic";
                families = new[] { "metals", "strategic" };
            }
            else
            {
                return false;
            }

            bool found = false;
            WashFamilyOreMarketQuote bestQuote = default;
            for (int i = 0; i < families.Length; i++)
            {
                if (!TryResolveWashFamilyOreMarket(families[i], out var q)) continue;
                if (!found || q.BestBidMinor > bestQuote.BestBidMinor)
                {
                    bestQuote = q;
                    found = true;
                }
            }
            if (!found) return false;

            valuation = new SpectralOreValuation
            {
                SpectralCode = normalized,
                CompositionSummary = composition,
                TopOreSlug = bestQuote.OreSlug,
                TopOreLabel = bestQuote.OreLabel,
                BestBidMinor = bestQuote.BestBidMinor,
                WantedQty = bestQuote.WantedQty,
                BestPortLabel = bestQuote.BestPortLabel,
                IsLiveBulletin = bestQuote.IsLiveBulletin
            };
            return true;
        }

        public struct WorksRecipeMarginSummary
        {
            public string RecipeId;
            public string Label;
            public string OutputGoodSlug;
            public int OutputQty;
            public long InputValueMinor;
            public long OutputValueMinor;
            public long ValueAddMinor;
            public bool HasOutputValuation;
            public string BestSellPortName;
            public bool InputsReadyInHold;
            public bool HasPartialInputsInHold;
            public string HoldReadinessText;
            public int MaxCraftableBatches;
            public long MaxBatchValueAddMinor;
            public long MaxBatchOutputValueMinor;
        }

        private static readonly (string id, string label, (string slug, int qty)[] inputs, string outSlug, int outQty)[] CanonicalWorksRefiningRecipes =
        {
            ("metals", "Mill Metals", new[] { ("metal_ore", 10) }, "metals", 4),
            ("carbon_feedstock", "Carbon Feedstock", new[] { ("carbon_ore", 5) }, "carbon_feedstock", 4),
            ("volatiles", "Ice Milling", new[] { ("ice_ore", 20) }, "volatiles", 8),
            ("structural_alloys", "Alloy Refining", new[] { ("metals", 5) }, "structural_alloys", 4),
            ("fittings", "Fittings Batch", new[] { ("structural_alloys", 5), ("carbon_ore", 1) }, "industrial_parts", 5)
        };

        private int GetHoldQuantityForSlug(string goodSlug)
        {
            if (string.IsNullOrWhiteSpace(goodSlug) || CargoLots == null) return 0;
            int total = 0;
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0 || lot.IsSupply) continue;
                string slug = CanonicalCargoGoodSlug(lot.GoodId);
                if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                if (string.Equals(slug, goodSlug, StringComparison.Ordinal))
                    total += lot.Quantity;
            }
            return total;
        }

        /// <summary>
        /// The prices for a works input, in the order that a buyer takes them: the asks here, then the other ports' best asks,
        /// and past them, with no limit, the best bid in the bulletins or the reference price (53a B-041).
        /// </summary>
        private List<PricedUnits> WorksInputLevels(string goodSlug)
        {
            var levels = new List<PricedUnits>();
            if (Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0) continue;
                    long price = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                    if (price <= 0) continue;
                    string g = CanonicalCargoGoodSlug(row.GoodCode);
                    if (string.IsNullOrEmpty(g)) g = CanonicalCargoGoodSlug(row.ItemName);
                    if (string.Equals(g, goodSlug, StringComparison.Ordinal)) levels.Add(new PricedUnits(price, row.Quantity));
                }
            }
            levels.Sort((a, b) => a.UnitMinor.CompareTo(b.UnitMinor));

            bool soldHere = levels.Count > 0;
            long bestBulletinBid = 0L;
            var posted = new List<PricedUnits>();
            foreach (var q in GetBulletinQuotesForGood(goodSlug) ?? new List<PortBulletinQuote>())
            {
                if (q == null) continue;
                if (q.BestAskMinor > 0L && q.AskQuantity > 0 && !(q.IsCurrentPort && soldHere))
                    posted.Add(new PricedUnits(q.BestAskMinor.Value, q.AskQuantity));
                if (q.BidQuantity > 0) bestBulletinBid = Math.Max(bestBulletinBid, q.BestBidMinor ?? 0L);
            }
            posted.Sort((a, b) => a.UnitMinor.CompareTo(b.UnitMinor));
            levels.AddRange(posted);
            levels.Add(new PricedUnits(bestBulletinBid > 0L ? bestBulletinBid : WorksInputReferenceMinor(goodSlug), int.MaxValue));
            return levels;
        }

        private long ResolveWorksInputUnitPriceMinor(string goodSlug) =>
            string.IsNullOrWhiteSpace(goodSlug) ? 0L : WorksInputLevels(goodSlug)[0].UnitMinor;

        private static long WorksInputReferenceMinor(string goodSlug)
        {
            switch (goodSlug)
            {
                case "metal_ore": return 7000L;
                case "carbon_ore": return 6000L;
                case "ice_ore": return 3500L;
                case "strategic_ore": return 70000L;
                case "metals": return 24000L;
                case "volatiles": return 12000L;
                case "carbon_feedstock": return 15000L;
                case "structural_alloys": return 38000L;
                case "industrial_parts": return 52000L;
                case "instrument_boards": return 75000L;
                default: return 0L;
            }
        }

        /// <summary>
        /// The bid that pays the most for <paramref name="qty"/> units: a port's in the bulletin, else one here.
        /// </summary>
        private long ResolveWorksOutputBestSellMinor(string goodSlug, int qty, out string bestPortName, out int wantedQty)
        {
            bestPortName = string.Empty;
            wantedQty = int.MaxValue;
            if (string.IsNullOrWhiteSpace(goodSlug)) return 0L;

            if (TryGetBestBulletinBid(goodSlug, out var bQuote, excludeCurrentPort: false, qty: qty) &&
                bQuote.BestBidMinor.HasValue && bQuote.BestBidMinor.Value > 0)
            {
                bestPortName = !string.IsNullOrEmpty(bQuote.PortName) ? bQuote.PortName : FormatArrivalPortDisplayName(bQuote.PortId);
                wantedQty = bQuote.BidQuantity;
                return bQuote.BestBidMinor.Value;
            }

            long bestLocalBid = 0L;
            long bestLocalWorth = 0L;
            if (Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || !row.IsWantedBid || row.Quantity <= 0) continue;
                    long price = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                    if (price <= 0) continue;
                    string g = CanonicalCargoGoodSlug(row.GoodCode);
                    if (string.IsNullOrEmpty(g)) g = CanonicalCargoGoodSlug(row.ItemName);
                    long worth = new PricedUnits(price, row.Quantity).Worth(qty);
                    if (string.Equals(g, goodSlug, StringComparison.Ordinal) && worth > bestLocalWorth)
                    {
                        bestLocalWorth = worth;
                        bestLocalBid = price;
                        wantedQty = row.Quantity;
                    }
                }
            }
            if (bestLocalBid > 0L)
            {
                bestPortName = !string.IsNullOrEmpty(ActiveVenue) ? FormatArrivalPortDisplayName(ActiveVenue) : "Local Port";
                return bestLocalBid;
            }

            switch (goodSlug)
            {
                case "metals": bestPortName = "Stickney Yards"; return 28000L;
                case "carbon_feedstock": bestPortName = "Stickney Yards"; return 18000L;
                case "volatiles": bestPortName = "Stickney Yards"; return 15000L;
                case "structural_alloys": bestPortName = "Ceres Freeport"; return 45000L;
                case "industrial_parts": bestPortName = "Ceres Freeport"; return 60000L;
                case "instrument_boards": bestPortName = "Ceres Freeport"; return 85000L;
                default: return 0L;
            }
        }

        /// <summary>
        /// What an estimate from market prices leaves out. Only the server has a works's fee: `+works/quote` gives it.
        /// </summary>
        public const string BeforeWorksFee = "before works fee";

        /// <summary>
        /// Wave ME: Evaluates refining/milling input value, hold input readiness, best output sell
        /// value across ports (preferring live Daily Bulletins), and refining value-add before the works fee for a
        /// canonical Port Works commodity recipe.
        /// </summary>
        public bool TryEvaluateWorksRecipeMargin(string recipeId, out WorksRecipeMarginSummary summary)
        {
            summary = default;
            if (string.IsNullOrWhiteSpace(recipeId)) return false;
            string key = recipeId.Trim().ToLowerInvariant();
            for (int i = 0; i < CanonicalWorksRefiningRecipes.Length; i++)
            {
                var def = CanonicalWorksRefiningRecipes[i];
                if (!string.Equals(def.id, key, StringComparison.Ordinal)) continue;

                long InputsFor(int batches)
                {
                    long total = 0L;
                    foreach (var (slug, qty) in def.inputs) total += PricedUnits.PriceFromBook(WorksInputLevels(slug), qty * batches, out _);
                    return total;
                }
                long inputTotal = InputsFor(1);
                bool allReady = true;
                bool anyInHold = false;
                int minBatches = int.MaxValue;
                string firstShortfall = string.Empty;
                for (int k = 0; k < def.inputs.Length; k++)
                {
                    var inp = def.inputs[k];
                    int held = GetHoldQuantityForSlug(inp.slug);
                    if (held > 0) anyInHold = true;
                    int batchesForInput = inp.qty > 0 ? Math.Max(0, held / inp.qty) : 0;
                    if (batchesForInput < minBatches) minBatches = batchesForInput;
                    if (held < inp.qty)
                    {
                        allReady = false;
                        if (held > 0 && string.IsNullOrEmpty(firstShortfall))
                            firstShortfall = $"Hold {held}/{inp.qty} {inp.slug.Replace('_', ' ')}";
                    }
                }
                int maxBatches = (def.inputs.Length > 0 && minBatches < int.MaxValue)
                    ? Math.Min(100, Math.Max(0, minBatches))
                    : 0;

                long outUnit = ResolveWorksOutputBestSellMinor(def.outSlug, def.outQty, out string bestPort, out int wantedQty);
                long outTotal = outUnit * Math.Min(def.outQty, wantedQty);
                int maxOutQty = def.outQty * maxBatches;
                long maxOutTotal = maxOutQty > 0
                    ? ResolveWorksOutputBestSellMinor(def.outSlug, maxOutQty, out _, out int maxWantedQty) * Math.Min(maxOutQty, maxWantedQty)
                    : 0L;
                long valueAdd = outUnit > 0L ? (outTotal - inputTotal) : 0L;
                string holdTxt = allReady
                    ? "READY IN HOLD"
                    : firstShortfall;

                summary = new WorksRecipeMarginSummary
                {
                    RecipeId = def.id,
                    Label = def.label,
                    OutputGoodSlug = def.outSlug,
                    OutputQty = def.outQty,
                    InputValueMinor = inputTotal,
                    OutputValueMinor = outTotal,
                    ValueAddMinor = valueAdd,
                    HasOutputValuation = outUnit > 0L,
                    BestSellPortName = bestPort,
                    InputsReadyInHold = allReady,
                    HasPartialInputsInHold = anyInHold && !allReady,
                    HoldReadinessText = holdTxt,
                    MaxCraftableBatches = maxBatches,
                    MaxBatchValueAddMinor = outUnit > 0L ? maxOutTotal - InputsFor(maxBatches) : 0L,
                    MaxBatchOutputValueMinor = maxOutTotal
                };
                return true;
            }
            return false;
        }

        /// <summary>
        /// Wave ME: Returns the ranked list of canonical Port Works refining margins, prioritizing
        /// recipes whose inputs are already ready in the ship hold, then highest positive value-add.
        /// </summary>
        public List<WorksRecipeMarginSummary> GetTopWorksRefiningMargins()
        {
            var list = new List<WorksRecipeMarginSummary>(CanonicalWorksRefiningRecipes.Length);
            for (int i = 0; i < CanonicalWorksRefiningRecipes.Length; i++)
            {
                if (TryEvaluateWorksRecipeMargin(CanonicalWorksRefiningRecipes[i].id, out var m))
                    list.Add(m);
            }
            list.Sort((a, b) =>
            {
                if (a.InputsReadyInHold != b.InputsReadyInHold)
                    return a.InputsReadyInHold ? -1 : 1;
                if (a.HasPartialInputsInHold != b.HasPartialInputsInHold)
                    return a.HasPartialInputsInHold ? -1 : 1;
                int cmp = b.ValueAddMinor.CompareTo(a.ValueAddMinor);
                if (cmp != 0) return cmp;
                return string.Compare(a.Label, b.Label, StringComparison.Ordinal);
            });
            return list;
        }

        public struct OrbitalOreHoldReturnSummary
        {
            public int OreTonnes;
            public int HoldUsedTonnes;
            public int HoldMaxTonnes;
            public int HoldFillPercent;
            public bool IsHoldNearlyFull;
            public bool IsHoldFull;
            public string OreSummary;
            public string BestPortId;
            public string BestPortLabel;
            public long EstGrossMinor;
            public bool IsLiveBulletin;
            public string PlanCommand;
            public long SplitBonusMinor;
            public string SplitPortSummary;
            public long RefinedEstGrossMinor;
            public long RefinedUpliftMinor;
            public string RecommendedWorksRecipeId;
            public int RecommendedWorksBatches;
            public string RecommendedWorksSummary;
            public string RecommendedWorksCommand;
        }

        private static readonly string[] CanonicalOreSlugs =
        {
            "strategic_ore",
            "metal_ore",
            "carbon_ore",
            "ice_ore"
        };

        // Review B-143: Only shipped commercial port venues (`crates/tacsim/content/lane/ceres_phobos.json`).
        private static readonly string[] DefaultReturnPorts =
        {
            "ceres",
            "stickney",
            "luna",
            "deimos",
            "isidis",
            "titan"
        };

        /// <summary>
        /// Wave MF / Review B-80 / B-143: Evaluates mined ore lots currently stowed in the ship's
        /// cargo hold across all commercial corridor ports (canonicalizing port IDs and capping
        /// quantities by live `bid_qty`).
        /// </summary>
        public bool TryEvaluateOrbitalOreHoldReturn(out OrbitalOreHoldReturnSummary summary)
        {
            summary = default;
            if (CargoLots == null || CargoLots.Count == 0) return false;

            var oreQty = new Dictionary<string, int>(StringComparer.Ordinal);
            int totalOreT = 0;
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0 || lot.IsSupply) continue;
                string slug = CanonicalCargoGoodSlug(lot.GoodId);
                if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                if (Array.IndexOf(CanonicalOreSlugs, slug) < 0) continue;
                oreQty[slug] = (oreQty.TryGetValue(slug, out int cur) ? cur : 0) + lot.Quantity;
                totalOreT += lot.Quantity;
            }
            if (totalOreT <= 0) return false;

            var candidatePorts = new List<string>(DefaultReturnPorts);
            foreach (var kv in oreQty)
            {
                var quotes = GetBulletinQuotesForGood(kv.Key);
                if (quotes == null) continue;
                for (int q = 0; q < quotes.Count; q++)
                {
                    var bq = quotes[q];
                    if (bq == null) continue;
                    string pid = ResolveCanonicalVenuePortId(!string.IsNullOrEmpty(bq.PortId) ? bq.PortId : (!string.IsNullOrEmpty(bq.Venue) ? bq.Venue : bq.PortName));
                    if (!string.IsNullOrEmpty(pid) && !candidatePorts.Contains(pid))
                        candidatePorts.Add(pid);
                }
            }

            string bestPortId = string.Empty;
            string bestPortLabel = string.Empty;
            long bestGross = 0L;
            bool bestIsLive = false;

            for (int p = 0; p < candidatePorts.Count; p++)
            {
                string pid = candidatePorts[p];
                bool isStickney = pid == "stickney" || pid.Contains("stickney") || pid == "phobos";
                bool isCeres = pid == "ceres" || pid.Contains("ceres") || pid.Contains("freeport");
                long gross = 0L;
                bool anyLive = false;
                string label = FormatArrivalPortDisplayName(pid);

                foreach (var kv in oreQty)
                {
                    long bid = 0L;
                    int sellQty = kv.Value;
                    if (TryFindBulletinBidForPort(pid, kv.Key, out long bBid, out int bQty, out string bPortLbl) && bBid > 0L)
                    {
                        bid = bBid;
                        if (bQty > 0) sellQty = Math.Min(kv.Value, bQty);
                        anyLive = true;
                        if (!string.IsNullOrEmpty(bPortLbl)) label = bPortLbl;
                    }
                    else if (!HasMarketBulletin)
                    {
                        bid = ResolveDestinationBidMinor(pid, kv.Key, isStickney, isCeres, out string refLbl);
                        if (!string.IsNullOrEmpty(refLbl) && !anyLive) label = refLbl;
                    }
                    if (bid > 0L && sellQty > 0)
                        gross += bid * sellQty;
                }

                if (gross > bestGross || (gross == bestGross && gross > 0L && anyLive && !bestIsLive))
                {
                    bestGross = gross;
                    bestPortId = pid;
                    bestPortLabel = label;
                    bestIsLive = anyLive;
                }
            }
            if (bestGross <= 0L || string.IsNullOrEmpty(bestPortId)) return false;

            var parts = new List<(string text, long weight)>(oreQty.Count);
            foreach (var kv in oreQty)
            {
                string oreName = kv.Key == "strategic_ore" ? "Strategic Ore"
                    : kv.Key == "metal_ore" ? "Metal Ore"
                    : kv.Key == "carbon_ore" ? "Carbon Ore"
                    : "Ice Ore";
                long unitRef = kv.Key == "strategic_ore" ? 70000L
                    : kv.Key == "metal_ore" ? 7000L
                    : kv.Key == "carbon_ore" ? 6000L
                    : 3500L;
                parts.Add(($"{kv.Value}t {oreName}", unitRef * kv.Value));
            }
            parts.Sort((a, b) => b.weight.CompareTo(a.weight));
            string oreSummary = parts.Count == 1
                ? parts[0].text
                : $"{parts[0].text}, {parts[1].text}";

            int maxT = Math.Max(0, HoldMassLimitTonnes);
            int usedT = Math.Max(totalOreT, Math.Max(0, HoldMassTonnes));
            int fillPct = maxT > 0 ? Math.Min(100, RoundHalfUpInt(usedT * 100.0 / maxT)) : 0;
            string planCmd = MushProtocol.TryValidateSafeCommandToken(bestPortId, out string safePort)
                ? $"+ship/plan {safePort}"
                : string.Empty;

            // Wave MY / Review B-80: Check if splitting 2+ distinct ores across their individual top ports beats single-port liquidation
            long splitBonusMinor = 0L;
            string splitSummary = string.Empty;
            if (oreQty.Count >= 2)
            {
                long splitGross = 0L;
                var splitPortLabels = new List<string>(3);
                foreach (var kv in oreQty)
                {
                    long slugBestGross = 0L;
                    string slugBestLbl = string.Empty;
                    for (int p = 0; p < candidatePorts.Count; p++)
                    {
                        string pid = candidatePorts[p];
                        bool isStickney = pid == "stickney" || pid.Contains("stickney") || pid == "phobos";
                        bool isCeres = pid == "ceres" || pid.Contains("ceres") || pid.Contains("freeport");
                        long bid = 0L;
                        int sellQty = kv.Value;
                        string pLbl = FormatArrivalPortDisplayName(pid);
                        if (TryFindBulletinBidForPort(pid, kv.Key, out long bBid, out int bQty, out string bPortLbl) && bBid > 0L)
                        {
                            bid = bBid;
                            if (bQty > 0) sellQty = Math.Min(kv.Value, bQty);
                            if (!string.IsNullOrEmpty(bPortLbl)) pLbl = bPortLbl;
                        }
                        else if (!HasMarketBulletin)
                        {
                            bid = ResolveDestinationBidMinor(pid, kv.Key, isStickney, isCeres, out string refLbl);
                            if (!string.IsNullOrEmpty(refLbl)) pLbl = refLbl;
                        }
                        long candGross = bid > 0L && sellQty > 0 ? bid * sellQty : 0L;
                        if (candGross > slugBestGross)
                        {
                            slugBestGross = candGross;
                            slugBestLbl = pLbl;
                        }
                    }
                    if (slugBestGross > 0L)
                    {
                        splitGross += slugBestGross;
                        if (!string.IsNullOrEmpty(slugBestLbl) && !splitPortLabels.Contains(slugBestLbl))
                            splitPortLabels.Add(slugBestLbl);
                    }
                }
                if (splitPortLabels.Count >= 2 && splitGross > bestGross)
                {
                    splitBonusMinor = splitGross - bestGross;
                    long bonusCr = RoundHalfUp(splitBonusMinor / 100.0);
                    splitSummary = $"Split Bonus: +{bonusCr}cr ({splitPortLabels[0]} + {splitPortLabels[1]})";
                }
            }

            // Wave OC: Compare live raw-ore sale value against milling full batches at Works
            // (`10 metal_ore -> 4 metals`, `20 ice_ore -> 8 volatiles`, `5 carbon_ore -> 4 carbon_feedstock`).
            bool hasCraftableMillBatch = false;
            string topRecipeId = string.Empty;
            int topRecipeBatches = 0;
            long topRecipeUpliftMinor = 0L;

            // What `qty` units fetch at the port that pays the most for that many.
            long BestSaleValueMinor(string goodSlug, int qty, long fallbackRefMinor)
            {
                if (!HasMarketBulletin) return fallbackRefMinor * qty;
                var quotes = GetBulletinQuotesForGood(goodSlug);
                long best = 0L;
                if (quotes != null)
                {
                    for (int qi = 0; qi < quotes.Count; qi++)
                    {
                        var bq = quotes[qi];
                        if (bq != null && bq.BestBidMinor.HasValue)
                            best = Math.Max(best, new PricedUnits(bq.BestBidMinor.Value, bq.BidQuantity).Worth(qty));
                    }
                }
                return best;
            }

            foreach (var kv in oreQty)
            {
                long rawFallback = kv.Key == "strategic_ore" ? 70000L
                    : kv.Key == "metal_ore" ? 7000L
                    : kv.Key == "carbon_ore" ? 6000L
                    : 3500L;
                long rawAllValue = BestSaleValueMinor(kv.Key, kv.Value, rawFallback);

                int batchOreT = 0;
                string recipeId = null;
                string outSlug = null;
                int yieldT = 0;
                long outFallback = 0L;
                if (kv.Key == "metal_ore")
                {
                    batchOreT = 10; recipeId = "metals"; outSlug = "metals"; yieldT = 4; outFallback = 22000L;
                }
                else if (kv.Key == "ice_ore")
                {
                    batchOreT = 20; recipeId = "volatiles"; outSlug = "volatiles"; yieldT = 8; outFallback = 12000L;
                }
                else if (kv.Key == "carbon_ore")
                {
                    batchOreT = 5; recipeId = "carbon_feedstock"; outSlug = "carbon_feedstock"; yieldT = 4; outFallback = 11000L;
                }

                if (batchOreT <= 0 || kv.Value < batchOreT) continue;

                hasCraftableMillBatch = true;
                int batches = Math.Min(99, kv.Value / batchOreT);
                int remainderOre = kv.Value - (batches * batchOreT);
                long milledValue = BestSaleValueMinor(outSlug, batches * yieldT, outFallback) +
                                   BestSaleValueMinor(kv.Key, remainderOre, rawFallback);
                long uplift = milledValue - rawAllValue;
                if (uplift > topRecipeUpliftMinor)
                {
                    topRecipeUpliftMinor = uplift;
                    topRecipeId = recipeId;
                    topRecipeBatches = batches;
                }
            }

            // What the named recipe adds, and not what the other ores bring at another port (53a B-334).
            long refinedUpliftMinor = topRecipeUpliftMinor;
            long refinedEstGrossMinor = bestGross + refinedUpliftMinor;
            string recRecipeId = topRecipeId;
            int recBatches = topRecipeBatches;
            string recSummary = string.Empty;
            if (refinedUpliftMinor > 0L && !string.IsNullOrEmpty(recRecipeId))
            {
                long upliftCr = RoundHalfUp(refinedUpliftMinor / 100.0);
                recSummary = $"Mill +{upliftCr}cr {BeforeWorksFee} @ Works ({recBatches}x {recRecipeId})";
            }
            else if (hasCraftableMillBatch)
            {
                recSummary = "Sell Raw (Beats Works)";
            }
            string recCmd = !string.IsNullOrEmpty(recRecipeId) && recBatches > 0
                ? $"+works/quote {recRecipeId} {recBatches}"
                : string.Empty;

            summary = new OrbitalOreHoldReturnSummary
            {
                OreTonnes = totalOreT,
                HoldUsedTonnes = usedT,
                HoldMaxTonnes = maxT,
                HoldFillPercent = fillPct,
                IsHoldNearlyFull = maxT > 0 && fillPct >= 85,
                IsHoldFull = maxT > 0 && usedT >= maxT,
                OreSummary = oreSummary,
                BestPortId = bestPortId,
                BestPortLabel = bestPortLabel,
                EstGrossMinor = bestGross,
                IsLiveBulletin = bestIsLive,
                PlanCommand = planCmd,
                SplitBonusMinor = splitBonusMinor,
                SplitPortSummary = splitSummary,
                RefinedEstGrossMinor = refinedEstGrossMinor,
                RefinedUpliftMinor = refinedUpliftMinor,
                RecommendedWorksRecipeId = recRecipeId,
                RecommendedWorksBatches = recBatches,
                RecommendedWorksSummary = recSummary,
                RecommendedWorksCommand = recCmd
            };
            return true;
        }

        public struct PortLockerLotValuation
        {
            public string GoodId;
            public string GoodSlug;
            public long UnitBidMinor;
            public long EstValueMinor;
            public string BestPortName;
        }

        public struct PortLockerValuationSummary
        {
            public int LotCount;
            public int TotalTonnes;
            public long TotalEstValueMinor;
            public string BestPortLabel;
            public long BestPortPayoutMinor;
            public bool HasArrears;
            public long ArrearsMinor;
            public string ArrearsText;
            public Dictionary<string, PortLockerLotValuation> ByGoodId;
        }

        private static long ParseMinorFromCreditText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0L;
            var m = Regex.Match(text.Replace(",", string.Empty), @"(\d+(?:\.\d+)?)");
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0.0)
                return (long)Math.Round(v * 100.0);
            return 0L;
        }

        /// <summary>
        /// Wave MH: Evaluates stowed Port Locker lots against live Daily Port Bulletins (falling
        /// back to local bids and corridor reference bids) to surface total locker market value,
        /// per-lot resale hints, best sell port, and storage arrears urgency.
        /// </summary>
        public PortLockerValuationSummary EvaluatePortLockerValuation()
        {
            var byGood = new Dictionary<string, PortLockerLotValuation>(StringComparer.OrdinalIgnoreCase);
            long totalEst = 0L;
            long totalMassKg = 0L;
            var portTotals = new Dictionary<string, (string label, long minor)>(StringComparer.OrdinalIgnoreCase);

            if (PortLockerItems != null)
            {
                for (int i = 0; i < PortLockerItems.Count; i++)
                {
                    var lot = PortLockerItems[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    // Review B-139: Sum actual mass (kg -> tonnes) rather than raw ledger unit counts.
                    totalMassKg += lot.TotalMassKg > 0L
                        ? lot.TotalMassKg
                        : (long)lot.Quantity * (lot.UnitMassKg > 0 ? lot.UnitMassKg : 1000);
                    string slug = CanonicalCargoGoodSlug(lot.GoodId);
                    if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                    if (string.IsNullOrEmpty(slug)) continue;

                    // Review B-80: Cap valuation by live bulletin `bid_qty` when available.
                    long unitBid = 0L;
                    string portName = string.Empty;
                    int bidQtyCap = 0;
                    if (TryGetBestBulletinBid(slug, out var liveQ, excludeCurrentPort: false, qty: lot.Quantity) &&
                        liveQ.BestBidMinor.HasValue && liveQ.BestBidMinor.Value > 0L && liveQ.BidQuantity > 0)
                    {
                        unitBid = liveQ.BestBidMinor.Value;
                        portName = !string.IsNullOrEmpty(liveQ.PortName) ? liveQ.PortName : liveQ.PortId;
                        bidQtyCap = liveQ.BidQuantity;
                    }
                    else
                    {
                        unitBid = ResolveWorksOutputBestSellMinor(slug, lot.Quantity, out portName, out bidQtyCap);
                        if (unitBid <= 0L && TryResolveWashFamilyOreMarket(slug, out var oreQ, lot.Quantity))
                        {
                            unitBid = oreQ.BestBidMinor;
                            portName = oreQ.BestPortLabel;
                            bidQtyCap = oreQ.WantedQty;
                        }
                    }
                    if (unitBid <= 0L) continue;

                    int sellableQty = Math.Min(lot.Quantity, bidQtyCap);
                    long lotVal = unitBid * sellableQty;
                    totalEst += lotVal;
                    if (!string.IsNullOrEmpty(portName))
                    {
                        if (portTotals.TryGetValue(portName, out var prev))
                            portTotals[portName] = (prev.label, prev.minor + lotVal);
                        else
                            portTotals[portName] = (portName, lotVal);
                    }
                    byGood[lot.GoodId] = new PortLockerLotValuation
                    {
                        GoodId = lot.GoodId,
                        GoodSlug = slug,
                        UnitBidMinor = unitBid,
                        EstValueMinor = lotVal,
                        BestPortName = portName
                    };
                }
            }
            int totalQty = totalMassKg > 0L ? RoundHalfUpInt(totalMassKg / 1000.0) : 0;

            string bestPort = string.Empty;
            long bestPortMinor = 0L;
            foreach (var kv in portTotals)
            {
                if (kv.Value.minor > bestPortMinor)
                {
                    bestPortMinor = kv.Value.minor;
                    bestPort = kv.Value.label;
                }
            }

            long arrearsMinor = PortLockerArrearsMinor > 0L
                ? PortLockerArrearsMinor
                : ParseMinorFromCreditText(PortLockerArrearsText);

            return new PortLockerValuationSummary
            {
                LotCount = PortLockerItems != null ? PortLockerItems.Count : 0,
                TotalTonnes = totalQty,
                TotalEstValueMinor = totalEst,
                BestPortLabel = bestPort,
                BestPortPayoutMinor = bestPortMinor,
                HasArrears = arrearsMinor > 0L,
                ArrearsMinor = arrearsMinor,
                ArrearsText = !string.IsNullOrEmpty(PortLockerArrearsText) ? PortLockerArrearsText : "0.00cr",
                ByGoodId = byGood
            };
        }

        public struct PersonalPostPricingHint
        {
            public string GoodSlug;
            public long BestAskMinor;
            public long BestBidMinor;
            public int UndercutAskCr;
            public int MatchAskCr;
            public int MatchBidCr;
            public int HoldQty;
            public long EstHoldProceedsMinor;
            public string CompetitivenessKind;
            public string CompetitivenessText;
        }

        /// <summary>
        /// Wave MJ: Evaluates a personal `+market/post` draft price against the active local port
        /// book (and current-port Daily Bulletin fallback), returning 1-click Undercut/Match price
        /// presets, competitiveness status, and estimated hold proceeds for matching stowed cargo.
        /// </summary>
        public bool TryEvaluatePersonalPostPricing(string targetRef, decimal draftPriceCr, out PersonalPostPricingHint hint)
        {
            hint = default;
            if (string.IsNullOrWhiteSpace(targetRef)) return false;
            string slug = CanonicalCargoGoodSlug(targetRef);
            if (string.IsNullOrEmpty(slug)) return false;

            long bestAsk = 0L;
            long bestBid = 0L;
            if (Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.Quantity <= 0) continue;
                    long price = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                    if (price <= 0) continue;
                    string g = CanonicalCargoGoodSlug(row.GoodCode);
                    if (string.IsNullOrEmpty(g)) g = CanonicalCargoGoodSlug(row.ItemName);
                    if (!string.Equals(g, slug, StringComparison.Ordinal)) continue;
                    if (!row.IsWantedBid && (bestAsk == 0L || price < bestAsk))
                        bestAsk = price;
                    else if (row.IsWantedBid && price > bestBid)
                        bestBid = price;
                }
            }

            if (bestAsk == 0L || bestBid == 0L)
            {
                var quotes = GetBulletinQuotesForGood(slug);
                string curVen = (ActiveVenue ?? string.Empty).Trim().ToLowerInvariant();
                if (quotes != null)
                {
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (q == null) continue;
                        bool isHere = q.IsCurrentPort ||
                            (!string.IsNullOrEmpty(curVen) &&
                             (string.Equals(q.PortId, curVen, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(q.Venue, curVen, StringComparison.OrdinalIgnoreCase)));
                        if (!isHere) continue;
                        if (bestAsk == 0L && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0 && q.AskQuantity > 0)
                            bestAsk = q.BestAskMinor.Value;
                        if (bestBid == 0L && q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0 && q.BidQuantity > 0)
                            bestBid = q.BestBidMinor.Value;
                    }
                }
            }

            int holdQty = GetHoldQuantityForSlug(slug);
            if (bestAsk == 0L && bestBid == 0L && holdQty <= 0) return false;

            // Review B-88: Use half-up rounding so Match, Undercut, and Bid presets agree with Web on `.50` prices.
            int matchAskCr = bestAsk > 0L ? Math.Max(1, RoundHalfUpInt(bestAsk / 100.0)) : 0;
            int undercutAskCr = 0;
            if (bestAsk > 0L)
            {
                int raw99 = (int)Math.Floor((bestAsk * 0.99) / 100.0);
                undercutAskCr = Math.Max(1, matchAskCr > 1 ? Math.Min(matchAskCr - 1, raw99) : 1);
            }
            int matchBidCr = bestBid > 0L ? Math.Max(1, RoundHalfUpInt(bestBid / 100.0)) : 0;

            long draftMinor = draftPriceCr > 0m ? RoundHalfUp(draftPriceCr * 100m) : 0L;
            string compKind = "neutral";
            string compText = string.Empty;
            if (draftMinor > 0L)
            {
                if (bestBid > 0L && draftMinor <= bestBid)
                {
                    // Review B-79: `+market/post` only lists the lot and charges a 1% listing fee — never auto-fills bids.
                    compKind = "instant";
                    compText = "At/below best bid — sell into bid to avoid 1% listing fee";
                }
                else if (bestAsk > 0L && draftMinor < bestAsk)
                {
                    int pct = Math.Max(1, RoundHalfUpInt(((bestAsk - draftMinor) * 100.0) / bestAsk));
                    compKind = "competitive";
                    compText = $"Undercuts best ask (-{pct}%)";
                }
                else if (bestAsk > 0L && draftMinor == bestAsk)
                {
                    compKind = "matched";
                    compText = "Matches best ask";
                }
                else if (bestAsk > 0L && draftMinor > bestAsk)
                {
                    int pct = Math.Max(1, RoundHalfUpInt(((draftMinor - bestAsk) * 100.0) / bestAsk));
                    compKind = "high";
                    compText = $"Above best ask (+{pct}%)";
                }
            }

            // Review B-79: Show personal post hold proceeds net of 1% listing fee + 3% operator cut + 1% sink levy (+ Co-op share if chartered).
            long estGrossMinor = holdQty > 0 && draftMinor > 0L ? draftMinor * holdQty : 0L;
            long estListingFeeMinor = PersonalListingFeeMinor(estGrossMinor);
            long estHoldProceedsMinor = 0L;
            if (estGrossMinor > 0L)
            {
                var postSaleNet = ComputeSaleNetProceeds(
                    draftMinor,
                    holdQty,
                    referenceMinor: ResolveGoodReferencePriceMinor(slug, draftMinor),
                    charterLocked: ShipHoldCharterLocked,
                    isPersonal: true);
                estHoldProceedsMinor = Math.Max(0L, postSaleNet.NetProceedsMinor - estListingFeeMinor);
            }

            hint = new PersonalPostPricingHint
            {
                GoodSlug = slug,
                BestAskMinor = bestAsk,
                BestBidMinor = bestBid,
                UndercutAskCr = undercutAskCr,
                MatchAskCr = matchAskCr,
                MatchBidCr = matchBidCr,
                HoldQty = holdQty,
                EstHoldProceedsMinor = estHoldProceedsMinor,
                CompetitivenessKind = compKind,
                CompetitivenessText = compText
            };
            return true;
        }

        // ── Wave NG: 24-Week Price History Live Exchange Book & Hold Context ────────

        public struct HistoryLiveBookContext
        {
            public string GoodSlug;
            public bool IsSupply;
            public long LiveAskMinor;
            public int LiveAskQty;
            public long LiveBidMinor;
            public int LiveBidQty;
            public double? LiveAskVsAvgPct;
            public double? LiveBidVsAvgPct;
            public int HoldQty;
            public long EstHoldLocalProceedsMinor;
            public int AffordableBuyUnits;
            public string BestRemoteBidPortName;
            public long BestRemoteBidMinor;
            public long RemoteSpreadVsAskMinor;
            public bool CanBuyHere;
            public bool CanSellHeld;
        }

        /// <summary>
        /// Wave NG: Evaluates the selected 24-week price-history commodity against live docked
        /// Exchange asks/bids (falling back to current-port Daily Port Bulletin quotes),
        /// current ship hold quantity/valuation, credit affordability, and best remote port bid.
        /// </summary>
        public bool TryEvaluateHistoryLiveBookContext(
            string goodCode,
            double? askAvgMajor,
            double? bidAvgMajor,
            out HistoryLiveBookContext ctx)
        {
            ctx = default;
            if (string.IsNullOrWhiteSpace(goodCode)) return false;
            string slug = CanonicalCargoGoodSlug(goodCode);
            if (string.IsNullOrEmpty(slug)) slug = NormalizeGoodSlug(goodCode);
            if (string.IsNullOrEmpty(slug)) return false;

            bool isSupply = string.Equals(slug, "propellant", StringComparison.Ordinal) ||
                            string.Equals(slug, "provisions", StringComparison.Ordinal);

            long bestAsk = 0L;
            int totalAskQty = 0;
            long bestBid = 0L;
            int totalBidQty = 0;
            var askLevels = new List<PricedUnits>();
            var bidLevels = new List<PricedUnits>();
            if (Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.Quantity <= 0) continue;
                    long price = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                    if (price <= 0) continue;
                    string g = CanonicalCargoGoodSlug(row.GoodCode);
                    if (string.IsNullOrEmpty(g)) g = CanonicalCargoGoodSlug(row.ItemName);
                    if (!string.Equals(g, slug, StringComparison.Ordinal)) continue;
                    if (!row.IsWantedBid)
                    {
                        totalAskQty += row.Quantity;
                        askLevels.Add(new PricedUnits(price, row.Quantity));
                        if (bestAsk == 0L || price < bestAsk) bestAsk = price;
                    }
                    else if (row.IsFunded)
                    {
                        totalBidQty += row.Quantity;
                        bidLevels.Add(new PricedUnits(price, row.Quantity));
                        if (price > bestBid) bestBid = price;
                    }
                }
            }
            askLevels.Sort((a, b) => a.UnitMinor.CompareTo(b.UnitMinor));
            bidLevels.Sort((a, b) => b.UnitMinor.CompareTo(a.UnitMinor));

            if (bestAsk == 0L || bestBid == 0L)
            {
                var quotes = GetBulletinQuotesForGood(slug);
                string curVen = (ActiveVenue ?? string.Empty).Trim().ToLowerInvariant();
                if (quotes != null)
                {
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (q == null) continue;
                        bool isHere = q.IsCurrentPort ||
                            (!string.IsNullOrEmpty(curVen) &&
                             (string.Equals(q.PortId, curVen, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(q.Venue, curVen, StringComparison.OrdinalIgnoreCase)));
                        if (!isHere) continue;
                        if (bestAsk == 0L && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0 && q.AskQuantity > 0)
                        {
                            bestAsk = q.BestAskMinor.Value;
                            totalAskQty = Math.Max(totalAskQty, q.AskQuantity);
                            askLevels.Add(new PricedUnits(bestAsk, q.AskQuantity));
                        }
                        if (bestBid == 0L && q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0 && q.BidQuantity > 0)
                        {
                            bestBid = q.BestBidMinor.Value;
                            totalBidQty = Math.Max(totalBidQty, q.BidQuantity);
                            bidLevels.Add(new PricedUnits(bestBid, q.BidQuantity));
                        }
                    }
                }
            }

            int holdQty = isSupply
                ? GetHoldCommodityQuantity(slug)
                : Math.Max(GetHoldQuantityForSlug(slug), GetHoldCommodityQuantity(slug));

            string remotePortName = string.Empty;
            long remoteBidMinor = 0L;
            if (TryGetBestBulletinBid(slug, out var bestRemote, excludeCurrentPort: true) &&
                bestRemote != null && bestRemote.BestBidMinor.HasValue && bestRemote.BestBidMinor.Value > 0)
            {
                remotePortName = !string.IsNullOrEmpty(bestRemote.PortName) ? bestRemote.PortName : bestRemote.PortId;
                remoteBidMinor = bestRemote.BestBidMinor.Value;
            }

            if (bestAsk <= 0L && bestBid <= 0L && holdQty <= 0 && remoteBidMinor <= 0L)
                return false;

            double? askVsAvg = null;
            if (bestAsk > 0L && askAvgMajor.HasValue && askAvgMajor.Value > 0.0001)
                askVsAvg = (((bestAsk / 100.0) - askAvgMajor.Value) / askAvgMajor.Value) * 100.0;

            double? bidVsAvg = null;
            if (bestBid > 0L && bidAvgMajor.HasValue && bidAvgMajor.Value > 0.0001)
                bidVsAvg = (((bestBid / 100.0) - bidAvgMajor.Value) / bidAvgMajor.Value) * 100.0;

            int affordable = PricedUnits.UnitsWithinBudget(askLevels, CreditsMinor);

            long remoteSpread = (bestAsk > 0L && remoteBidMinor > bestAsk)
                ? (remoteBidMinor - bestAsk)
                : 0L;

            ctx = new HistoryLiveBookContext
            {
                GoodSlug = slug,
                IsSupply = isSupply,
                LiveAskMinor = bestAsk,
                LiveAskQty = totalAskQty,
                LiveBidMinor = bestBid,
                LiveBidQty = totalBidQty,
                LiveAskVsAvgPct = askVsAvg,
                LiveBidVsAvgPct = bidVsAvg,
                HoldQty = holdQty,
                EstHoldLocalProceedsMinor = isSupply ? 0L : PricedUnits.PriceFromBook(bidLevels, holdQty, out _),
                AffordableBuyUnits = affordable,
                BestRemoteBidPortName = remotePortName,
                BestRemoteBidMinor = remoteBidMinor,
                RemoteSpreadVsAskMinor = remoteSpread,
                CanBuyHere = bestAsk > 0L,
                CanSellHeld = !isSupply && holdQty > 0
            };
            return true;
        }

        // ── Wave NJ: Personal Market Listings Competitive Book Audit ────────────────

        public struct PersonalListingBookAudit
        {
            public string GoodSlug;
            public long ListingUnitPriceMinor;
            public long BestCompetitorMinor;
            public long DeltaMinor;
            public string StatusKind; // "top" | "tied" | "undercut" | "outbid"
            public string BadgeText;
            public bool IsStale;
            public int SuggestedRepriceCr;
        }

        /// <summary>
        /// Wave NJ: Audits an active player-posted personal listing (`+market/mine`) against
        /// competing live book orders (excluding the player's own listing ID) or remote port
        /// Daily Port Bulletins to flag Top of Book, Tied, Undercut, or Outbid status and suggest
        /// an exact competitive undercut reprice.
        /// </summary>
        public bool TryEvaluatePersonalListingAudit(
            string listingIdText,
            bool isBid,
            string itemName,
            string unitPriceText,
            string venue,
            out PersonalListingBookAudit audit)
        {
            audit = default;
            if (string.IsNullOrWhiteSpace(itemName)) return false;
            string slug = CanonicalCargoGoodSlug(itemName);
            if (string.IsNullOrEmpty(slug)) slug = NormalizeGoodSlug(itemName);
            if (string.IsNullOrEmpty(slug)) return false;

            decimal parsedMajor = ParseDecimalMoney(unitPriceText);
            if (parsedMajor <= 0m) return false;
            long myPriceMinor = RoundHalfUp(parsedMajor * 100m);
            string cleanListingId = (listingIdText ?? string.Empty).Trim().TrimStart('#');
            ulong.TryParse(cleanListingId, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong myId);

            string venueNorm = ResolveCanonicalVenuePortId(venue);
            string curVen = ResolveCanonicalVenuePortId(ActiveVenue);
            bool isCurrentVenue = string.IsNullOrEmpty(venueNorm) ||
                                  string.IsNullOrEmpty(curVen) ||
                                  string.Equals(venueNorm, curVen, StringComparison.OrdinalIgnoreCase);

            long bestComp = 0L;
            bool sawOwnInLiveBook = false;
            if (isCurrentVenue && Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.Quantity <= 0) continue;
                    if (row.IsWantedBid != isBid) continue;
                    if (isBid && !row.IsFunded) continue;
                    string g = CanonicalCargoGoodSlug(row.GoodCode);
                    if (string.IsNullOrEmpty(g)) g = CanonicalCargoGoodSlug(row.ItemName);
                    if (!string.Equals(g, slug, StringComparison.Ordinal)) continue;
                    if (myId > 0 && row.ListingId == myId)
                    {
                        sawOwnInLiveBook = true;
                        continue;
                    }
                    long price = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : RoundHalfUp(row.UnitPriceMajor * 100m);
                    if (price <= 0) continue;
                    if (!isBid)
                    {
                        if (bestComp == 0L || price < bestComp) bestComp = price;
                    }
                    else
                    {
                        if (price > bestComp) bestComp = price;
                    }
                }
            }

            if (bestComp == 0L && (!isCurrentVenue || !sawOwnInLiveBook))
            {
                var quotes = GetBulletinQuotesForGood(slug);
                if (quotes != null)
                {
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (q == null) continue;
                        string qVen = ResolveCanonicalVenuePortId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                        bool venueMatches = !string.IsNullOrEmpty(venueNorm)
                            ? string.Equals(qVen, venueNorm, StringComparison.OrdinalIgnoreCase)
                            : q.IsCurrentPort;
                        if (!venueMatches) continue;
                        if (!isBid && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0 && q.AskQuantity > 0)
                        {
                            // Review B-139: Do not count the player's own listing as a competing ask when sole on bulletin.
                            if (q.BestAskMinor.Value == myPriceMinor) continue;
                            if (bestComp == 0L || q.BestAskMinor.Value < bestComp)
                                bestComp = q.BestAskMinor.Value;
                        }
                        else if (isBid && q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0 && q.BidQuantity > 0)
                        {
                            if (q.BestBidMinor.Value == myPriceMinor) continue;
                            if (q.BestBidMinor.Value > bestComp)
                                bestComp = q.BestBidMinor.Value;
                        }
                    }
                }
            }

            string statusKind;
            string badgeText;
            bool isStale = false;
            long deltaMinor = 0L;
            int suggestedRepriceCr = 0;

            if (!isBid)
            {
                if (bestComp <= 0L)
                {
                    statusKind = "top";
                    badgeText = "TOP OF BOOK (SOLE ASK)";
                }
                else if (myPriceMinor > bestComp)
                {
                    statusKind = "undercut";
                    isStale = true;
                    deltaMinor = myPriceMinor - bestComp;
                    // Review B-88: Round half-up to match Web `Math.round`.
                    int matchAskCr = Math.Max(1, RoundHalfUpInt(bestComp / 100.0));
                    int raw99 = (int)Math.Floor((bestComp * 0.99) / 100.0);
                    suggestedRepriceCr = Math.Max(1, matchAskCr > 1 ? Math.Min(matchAskCr - 1, raw99) : 1);
                    badgeText = string.Format(
                        CultureInfo.InvariantCulture,
                        "UNDERCUT (+{0:0.00}cr vs {1:0.00}cr)",
                        deltaMinor / 100m,
                        bestComp / 100m);
                }
                else if (myPriceMinor == bestComp)
                {
                    statusKind = "tied";
                    badgeText = "TIED BEST ASK";
                }
                else
                {
                    statusKind = "top";
                    deltaMinor = bestComp - myPriceMinor;
                    badgeText = string.Format(
                        CultureInfo.InvariantCulture,
                        "TOP OF BOOK (-{0:0.00}cr vs next)",
                        deltaMinor / 100m);
                }
            }
            else
            {
                if (bestComp <= 0L)
                {
                    statusKind = "top";
                    badgeText = "TOP BID (SOLE BID)";
                }
                else if (myPriceMinor < bestComp)
                {
                    statusKind = "outbid";
                    isStale = true;
                    deltaMinor = bestComp - myPriceMinor;
                    badgeText = string.Format(
                        CultureInfo.InvariantCulture,
                        "OUTBID (-{0:0.00}cr vs {1:0.00}cr)",
                        deltaMinor / 100m,
                        bestComp / 100m);
                }
                else if (myPriceMinor == bestComp)
                {
                    statusKind = "tied";
                    badgeText = "TIED TOP BID";
                }
                else
                {
                    statusKind = "top";
                    deltaMinor = myPriceMinor - bestComp;
                    badgeText = string.Format(
                        CultureInfo.InvariantCulture,
                        "TOP BID (+{0:0.00}cr vs next)",
                        deltaMinor / 100m);
                }
            }

            audit = new PersonalListingBookAudit
            {
                GoodSlug = slug,
                ListingUnitPriceMinor = myPriceMinor,
                BestCompetitorMinor = bestComp,
                DeltaMinor = deltaMinor,
                StatusKind = statusKind,
                BadgeText = badgeText,
                IsStale = isStale,
                SuggestedRepriceCr = suggestedRepriceCr
            };
            return true;
        }

        public struct HaulPostReadiness
        {
            public string GoodSlug;
            public string OriginPortId;
            public string DestPortId;
            public string DestPortName;
            public int Quantity;
            public int FeeCr;
            public long FeeMinor;
            public double FeePerTonneCr;
            public bool HasLockerTelemetry;
            public bool LockerOpen;
            public int LockerQty;
            public int HoldQty;
            public int MissingLockerQty;
            public bool IsReady;
            public string BlockerKind;
            public string StatusText;
            public string QuickFixCommand;
            public string QuickFixLabel;
            public long UnitRefPriceMinor;
            public long EstCargoValueMinor;
            public long EstHaulerBondMinor;
            public long DestBidMinor;
            public long EstDestProceedsMinor;
            public long EstNetAfterFeeMinor;
        }

        /// <summary>
        /// Wave NM: Evaluates `+haul/post` pre-flight readiness against authoritative server rules
        /// (`crates/tacsim/src/services/haul.rs`): distinct destination port, open origin Port Locker,
        /// sufficient locker stock (with 1-click `@inv/move` staging when carried in ship hold),
        /// fee escrow affordability, 25% hauler bond estimate (Q-48-42), and destination port bid value.
        /// </summary>
        public bool TryEvaluateHaulPostReadiness(
            int qty,
            string goodCode,
            string destPortId,
            int feeCr,
            out HaulPostReadiness readiness)
        {
            readiness = default;
            string slug = CanonicalCargoGoodSlug(goodCode);
            if (string.IsNullOrEmpty(slug) || qty <= 0 || feeCr <= 0)
                return false;

            string normDest = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
            string originRaw = !string.IsNullOrEmpty(ActiveVenue) ? ActiveVenue : ShipDockedPort;
            string originPort = (originRaw ?? string.Empty).Trim().ToLowerInvariant();
            string destName = !string.IsNullOrEmpty(normDest) ? FormatArrivalPortDisplayName(normDest) : "destination";

            int lockerQty = 0;
            long lotRefMinor = 0L;
            if (PortLockerItems != null)
            {
                for (int i = 0; i < PortLockerItems.Count; i++)
                {
                    var lot = PortLockerItems[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (string.Equals(g, slug, StringComparison.OrdinalIgnoreCase))
                    {
                        lockerQty += lot.DeliverableQuantity;
                        if (lotRefMinor <= 0L && lot.ReferenceMinor > 0L)
                            lotRefMinor = lot.ReferenceMinor;
                    }
                }
            }

            int holdQty = 0;
            int holdMovableQty = 0;
            string holdMoveGoodId = string.Empty;
            for (int listIdx = 0; listIdx < 2; listIdx++)
            {
                var list = listIdx == 0 ? CargoLots : SupplyLots;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var lot = list[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (string.Equals(g, slug, StringComparison.OrdinalIgnoreCase))
                    {
                        holdQty += lot.Quantity;
                        holdMovableQty += lot.MovableQuantity;
                        if (string.IsNullOrEmpty(holdMoveGoodId) && !string.IsNullOrEmpty(lot.GoodId))
                            holdMoveGoodId = lot.GoodId;
                        if (lotRefMinor <= 0L && lot.ReferenceMinor > 0L)
                            lotRefMinor = lot.ReferenceMinor;
                    }
                }
            }

            long unitRefMinor = 0L;
            var goodDef = FindGoodByNameOrCode(slug);
            if (goodDef != null && goodDef.ReferencePriceCr > 0)
                unitRefMinor = (long)goodDef.ReferencePriceCr * 100L;
            if (unitRefMinor <= 0L && lotRefMinor > 0L)
                unitRefMinor = lotRefMinor;

            long destBidMinor = 0L;
            int destBidQty = 0;
            long fallbackBulletinAsk = 0L;
            long fallbackBulletinBid = 0L;
            var quotes = GetBulletinQuotesForGood(slug);
            if (quotes != null)
            {
                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q == null) continue;
                    string qPort = (!string.IsNullOrEmpty(q.PortId) ? q.PortId : (q.Venue ?? string.Empty)).Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(normDest) && string.Equals(qPort, normDest, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(q.PortName)) destName = q.PortName;
                        if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > destBidMinor && q.BidQuantity > 0)
                        {
                            destBidMinor = q.BestBidMinor.Value;
                            destBidQty = q.BidQuantity;
                        }
                    }
                    // Review B-143: Track best ask and best bid independently of quote order.
                    if (q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L &&
                        (fallbackBulletinAsk <= 0L || q.BestAskMinor.Value < fallbackBulletinAsk))
                        fallbackBulletinAsk = q.BestAskMinor.Value;
                    if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L &&
                        q.BestBidMinor.Value > fallbackBulletinBid)
                        fallbackBulletinBid = q.BestBidMinor.Value;
                }
            }
            long fallbackBulletinMinor = fallbackBulletinAsk > 0L ? fallbackBulletinAsk : fallbackBulletinBid;

            if (unitRefMinor <= 0L && Listings != null)
            {
                // Review B-143: Track lowest ask and highest bid separately so listing order never skews reference price.
                long bestListingAsk = 0L;
                long bestListingBid = 0L;
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                    if (!string.Equals(g, slug, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!row.IsWantedBid)
                    {
                        if (bestListingAsk <= 0L || row.UnitPriceMinor < bestListingAsk)
                            bestListingAsk = row.UnitPriceMinor;
                    }
                    else
                    {
                        if (row.UnitPriceMinor > bestListingBid)
                            bestListingBid = row.UnitPriceMinor;
                    }
                }
                unitRefMinor = bestListingAsk > 0L ? bestListingAsk : bestListingBid;
            }
            if (unitRefMinor <= 0L)
                unitRefMinor = destBidMinor > 0L ? destBidMinor : fallbackBulletinMinor;

            long feeMinor = (long)feeCr * 100L;
            double feePerTonne = (double)feeCr / qty;
            long estCargoValueMinor = unitRefMinor > 0L ? unitRefMinor * qty : 0L;
            long estHaulerBondMinor = estCargoValueMinor > 0L ? (estCargoValueMinor * 250L) / 1000L : 0L;
            long estDestProceedsMinor = destBidMinor * Math.Min(qty, destBidQty);
            long estNetAfterFeeMinor = estDestProceedsMinor > 0L ? estDestProceedsMinor - feeMinor : 0L;
            int missingLocker = HasPortLocker ? Math.Max(0, qty - lockerQty) : 0;

            // Review B-82: Enforce server Port Locker capacity (`crates/tacsim/src/port/locker.rs:40-42`: 20,000 kg / 40,000 L).
            long haulUnitMassKg = goodDef != null && goodDef.MassKgPerUnit > 0 ? goodDef.MassKgPerUnit : 1000L;
            long haulUnitVolL = goodDef != null && goodDef.VolumeLPerUnit > 0 ? goodDef.VolumeLPerUnit : 0L;
            long lockerMassLimitKg = PortLockerMassLimitKg > 0L ? PortLockerMassLimitKg : PortLockerMaxKg;
            long lockerVolLimitL = PortLockerVolumeLimitL > 0L ? PortLockerVolumeLimitL : PortLockerMaxL;
            long remLockerKg = Math.Max(0L, lockerMassLimitKg - Math.Max(0L, PortLockerMassKg));
            long remLockerL = Math.Max(0L, lockerVolLimitL - Math.Max(0L, PortLockerVolumeL));
            long neededMoveKg = missingLocker * haulUnitMassKg;
            long neededMoveL = missingLocker * haulUnitVolL;
            long totalHaulKg = qty * haulUnitMassKg;
            long totalHaulL = qty * haulUnitVolL;
            bool exceedsLockerMax = totalHaulKg > lockerMassLimitKg || (haulUnitVolL > 0L && totalHaulL > lockerVolLimitL);
            bool exceedsLockerRoom = neededMoveKg > remLockerKg || (haulUnitVolL > 0L && neededMoveL > remLockerL);

            bool isReady = true;
            string blockerKind = "ready";
            string statusText;
            string quickFixCmd = string.Empty;
            string quickFixLbl = string.Empty;

            if (!string.IsNullOrEmpty(originPort) && !string.IsNullOrEmpty(normDest) &&
                string.Equals(originPort, normDest, StringComparison.OrdinalIgnoreCase))
            {
                isReady = false;
                blockerKind = "same_port";
                statusText = "A haul goes to another port — pick a different destination.";
            }
            else if (HasPortLocker && !PortLockerOpen)
            {
                isReady = false;
                blockerKind = "no_locker";
                statusText = "No Port Locker open here (+haul ships from your locker).";
                quickFixCmd = "+locker/open";
                quickFixLbl = "OPEN LOCKER";
            }
            else if (HasPortLocker && PortLockerOpen && lockerQty < qty)
            {
                isReady = false;
                blockerKind = "short_locker";
                if (exceedsLockerMax)
                {
                    long reqT = (totalHaulKg + 999L) / 1000L;
                    long capT = RoundHalfUp(lockerMassLimitKg / 1000.0);
                    statusText = $"Haul ({reqT}t) exceeds the {capT}t Port Locker cap — cannot be staged in locker.";
                }
                else if (exceedsLockerRoom)
                {
                    long fitMassUnits = remLockerKg / haulUnitMassKg;
                    long fitVolUnits = haulUnitVolL > 0L ? (remLockerL / haulUnitVolL) : fitMassUnits;
                    long fitUnits = Math.Max(0L, Math.Min(fitMassUnits, fitVolUnits));
                    statusText = $"Locker has only {remLockerKg / 1000L}t free ({fitUnits} fit of {missingLocker} needed) — clear locker space first.";
                }
                else if (holdMovableQty >= missingLocker && !ShipHoldCharterLocked && ShipHoldVaultId > 0 && PortLockerVaultId > 0)
                {
                    quickFixCmd = FormatVaultMoveCommand(
                        ShipHoldVaultId,
                        PortLockerVaultId,
                        !string.IsNullOrEmpty(holdMoveGoodId) ? holdMoveGoodId : slug,
                        missingLocker);
                    quickFixLbl = $"STOW {missingLocker}t TO LOCKER";
                    statusText = $"Locker has {lockerQty}/{qty}t {slug} ({holdQty}t in hold — stow {missingLocker}t first).";
                }
                else if (holdQty >= missingLocker && ShipHoldCharterLocked)
                {
                    statusText = $"Locker has {lockerQty}/{qty}t {slug} (hold cargo is charter-locked).";
                }
                else
                {
                    statusText = $"Locker has {lockerQty}/{qty}t {slug} (need {missingLocker}t more in locker).";
                }
            }
            else if (HasCreditBalance && feeMinor > CreditsMinor)
            {
                isReady = false;
                blockerKind = "short_credits";
                statusText = string.Format(
                    CultureInfo.InvariantCulture,
                    "Fee {0}cr exceeds balance ({1:0.00}cr available).",
                    feeCr,
                    CreditsMinor / 100m);
            }
            else
            {
                statusText = HasPortLocker
                    ? $"Locker ready ({lockerQty}/{qty}t {slug} -> {destName})"
                    : $"Haul draft ({qty}t {slug} -> {destName})";
            }

            readiness = new HaulPostReadiness
            {
                GoodSlug = slug,
                OriginPortId = originPort,
                DestPortId = normDest,
                DestPortName = destName,
                Quantity = qty,
                FeeCr = feeCr,
                FeeMinor = feeMinor,
                FeePerTonneCr = feePerTonne,
                HasLockerTelemetry = HasPortLocker,
                LockerOpen = PortLockerOpen,
                LockerQty = lockerQty,
                HoldQty = holdQty,
                MissingLockerQty = missingLocker,
                IsReady = isReady,
                BlockerKind = blockerKind,
                StatusText = statusText,
                QuickFixCommand = quickFixCmd,
                QuickFixLabel = quickFixLbl,
                UnitRefPriceMinor = unitRefMinor,
                EstCargoValueMinor = estCargoValueMinor,
                EstHaulerBondMinor = estHaulerBondMinor,
                DestBidMinor = destBidMinor,
                EstDestProceedsMinor = estDestProceedsMinor,
                EstNetAfterFeeMinor = estNetAfterFeeMinor
            };
            return true;
        }

        public struct SailingOrderLegPreview
        {
            public bool IsBuy;
            public bool IsConsumable;
            public string GoodSlug;
            public string GoodLabel;
            public string QtyMode;
            public int RequestedQty;
            public int EffectiveQty;
            public int MaxFitQty;
            public int AffordableQty;
            public int HeldQty;
            public int RecommendedClampQty;
            public long RequiredMassKg;
            public long RequiredVolumeL;
            public long UnitPriceMinor;
            public long EstTotalMinor;
            public long DestBidMinor;
            public string DestPortName;
            public long UnitMarginMinor;
            public long EstTripProfitMinor;
            public long AvgCostMinor;
            public long EstSellNetPnlMinor;
            public bool ExceedsCapacity;
            public bool ShortCredits;
            public bool NotHeld;
            public bool ExceedsHold;
            public bool CapMismatch;
            public string CapMismatchNote;
            public string SummaryText;
        }

        /// <summary>
        /// Wave NO: Evaluates a `+ship/order buy|sell` leg draft against live hold mass/volume room,
        /// tankage/stores capacity, credit balance, local live book, and destination Daily Port Bulletin
        /// bids so captains see fit, cost, clamp recommendation, and projected trip margin before queuing.
        /// </summary>
        public bool TryEvaluateSailingOrderLegPreview(
            bool isBuy,
            string goodCode,
            string qtyMode,
            int requestedQty,
            int priceLimitMajor,
            string destPortId,
            out SailingOrderLegPreview preview)
        {
            preview = default;
            string slug = CanonicalCargoGoodSlug(goodCode);
            if (string.IsNullOrEmpty(slug))
                return false;

            string mode = string.IsNullOrWhiteSpace(qtyMode) ? "count" : qtyMode.Trim().ToLowerInvariant();
            bool isPropellant = slug == "propellant";
            bool isProvisions = slug == "provisions";
            bool isConsumable = isPropellant || isProvisions;

            var goodDef = FindGoodByNameOrCode(slug);
            string goodLabel = goodDef != null && !string.IsNullOrEmpty(goodDef.Label)
                ? goodDef.Label
                : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(slug.Replace('_', ' '));
            int unitMassKg = goodDef != null && goodDef.MassKgPerUnit > 0 ? goodDef.MassKgPerUnit : 1000;
            int unitVolL = goodDef != null && goodDef.VolumeLPerUnit > 0 ? goodDef.VolumeLPerUnit : 1200;

            string normDest = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
            string destName = !string.IsNullOrEmpty(normDest) ? FormatArrivalPortDisplayName(normDest) : "destination";

            int heldQty = 0;
            for (int listIdx = 0; listIdx < 2; listIdx++)
            {
                var list = listIdx == 0 ? CargoLots : SupplyLots;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var lot = list[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (string.Equals(g, slug, StringComparison.OrdinalIgnoreCase))
                        heldQty += lot.Quantity;
                }
            }
            bool hasCost = TryGetHoldCostBasis(slug, out long avgCostMinor, out _);
            if (isPropellant && heldQty <= 0) heldQty = Math.Max(0, TankTonnes);
            if (isProvisions && heldQty <= 0) heldQty = Math.Max(0, StoresCrewDays);

            var askLevels = new List<PricedUnits>();
            var bidLevels = new List<PricedUnits>();
            if (Listings != null)
            {
                for (int i = 0; i < Listings.Count; i++)
                {
                    var row = Listings[i];
                    if (row == null || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                    if (!string.Equals(g, slug, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!row.IsWantedBid)
                        askLevels.Add(new PricedUnits(row.UnitPriceMinor, row.Quantity));
                    else if (row.IsFunded)
                        bidLevels.Add(new PricedUnits(row.UnitPriceMinor, row.Quantity));
                }
            }
            askLevels.Sort((a, b) => a.UnitMinor.CompareTo(b.UnitMinor));
            bidLevels.Sort((a, b) => b.UnitMinor.CompareTo(a.UnitMinor));

            long destBidMinor = 0L;
            int destBidQty = 0;
            var quotes = GetBulletinQuotesForGood(slug);
            if (quotes != null)
            {
                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q == null) continue;
                    string qPort = (!string.IsNullOrEmpty(q.PortId) ? q.PortId : (q.Venue ?? string.Empty)).Trim().ToLowerInvariant();
                    if (q.IsCurrentPort)
                    {
                        if (askLevels.Count == 0 && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L && q.AskQuantity > 0)
                            askLevels.Add(new PricedUnits(q.BestAskMinor.Value, q.AskQuantity));
                        if (bidLevels.Count == 0 && q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L && q.BidQuantity > 0)
                            bidLevels.Add(new PricedUnits(q.BestBidMinor.Value, q.BidQuantity));
                    }
                    if (!string.IsNullOrEmpty(normDest) && string.Equals(qPort, normDest, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(q.PortName)) destName = q.PortName;
                        if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > destBidMinor && q.BidQuantity > 0)
                        {
                            destBidMinor = q.BestBidMinor.Value;
                            destBidQty = q.BidQuantity;
                        }
                    }
                }
            }
            long localAskMinor = askLevels.Count > 0 ? askLevels[0].UnitMinor : 0L;
            long localBidMinor = bidLevels.Count > 0 ? bidLevels[0].UnitMinor : 0L;

            long refMinor = goodDef != null && goodDef.ReferencePriceCr > 0 ? (long)goodDef.ReferencePriceCr * 100L : 0L;
            long limitMinor = priceLimitMajor > 0 ? (long)priceLimitMajor * 100L : 0L;

            if (isBuy)
            {
                int maxFit;
                if (isPropellant)
                    maxFit = Math.Max(0, TankLimitTonnes - TankTonnes);
                else if (isProvisions)
                    maxFit = Math.Max(0, StoresLimitCrewDays - StoresCrewDays);
                else
                {
                    // Review B-143: Use exact kg/L stowage when authoritative rather than whole-tonne floored gauges.
                    long freeKg = HasAuthoritativeStowage
                        ? Math.Max(0L, HoldMassLimitKg - HoldMassKg)
                        : Math.Max(0L, (long)(HoldMassLimitTonnes - HoldMassTonnes) * 1000L);
                    long freeL = HasAuthoritativeStowage
                        ? Math.Max(0L, HoldVolumeLimitL - HoldVolumeL)
                        : Math.Max(0L, RoundHalfUp(Math.Max(0f, HoldVolumeLimitM3 - HoldVolumeM3) * 1000.0));
                    maxFit = (int)Math.Min(int.MaxValue, Math.Min(freeKg / unitMassKg, freeL / unitVolL));
                }

                int effQty = (mode == "fill" && isConsumable) ? maxFit : Math.Max(0, requestedQty);
                long unitBuyMinor = localAskMinor > 0L ? localAskMinor : (limitMinor > 0L ? limitMinor : refMinor);
                // Past the end of the book, a unit is reckoned at the dearest price on it.
                askLevels.Add(new PricedUnits(askLevels.Count > 0 ? askLevels[askLevels.Count - 1].UnitMinor : unitBuyMinor, int.MaxValue));
                long CostMinor(int qty) => PricedUnits.PriceFromBook(askLevels, qty, out _);
                long estSpendMinor = effQty > 0 ? CostMinor(effQty) : 0L;
                int affordable = unitBuyMinor > 0L && HasCreditBalance
                    ? PricedUnits.UnitsWithinBudget(askLevels, CreditsMinor)
                    : 0;
                bool exceedsCap = mode != "fill" && effQty > maxFit;
                bool shortCredits = HasCreditBalance && estSpendMinor > CreditsMinor;
                int clampTarget = maxFit;
                if (HasCreditBalance && unitBuyMinor > 0L)
                    clampTarget = Math.Min(clampTarget, affordable);
                int recClamp = (exceedsCap || shortCredits) && mode != "fill" && clampTarget > 0 && clampTarget < effQty
                    ? clampTarget
                    : 0;

                bool capMismatch = limitMinor > 0L && localAskMinor > 0L && limitMinor < localAskMinor;
                string capNote = capMismatch
                    ? string.Format(CultureInfo.InvariantCulture, "Max {0}cr < ask {1:0.00}cr", priceLimitMajor, localAskMinor / 100m)
                    : string.Empty;

                long unitMargin = !isConsumable && unitBuyMinor > 0L && destBidMinor > 0L ? destBidMinor - unitBuyMinor : 0L;
                int resaleQty = Math.Min(effQty, destBidQty);
                long estProfit = !isConsumable && resaleQty > 0 && unitBuyMinor > 0L
                    ? destBidMinor * resaleQty - CostMinor(resaleQty)
                    : 0L;
                long reqKg = isConsumable ? 0L : (long)effQty * unitMassKg;
                long reqL = isConsumable ? 0L : (long)effQty * unitVolL;

                var sb = new System.Text.StringBuilder(180);
                string unit = isProvisions ? "d" : "t";
                if (isConsumable)
                {
                    sb.Append(exceedsCap
                        ? $"Over Cap ({effQty}/{maxFit}{unit} free)"
                        : $"Fits ({effQty}/{maxFit}{unit} free)");
                }
                else
                {
                    sb.Append(exceedsCap
                        ? string.Format(CultureInfo.InvariantCulture, "Over Hold ({0:0.#}t / {1:0.0}m³; max {2}t)", reqKg / 1000.0, reqL / 1000.0, maxFit)
                        : string.Format(CultureInfo.InvariantCulture, "Hold +{0:0.#}t / {1:0.0}m³ (max {2}t)", reqKg / 1000.0, reqL / 1000.0, maxFit));
                }
                if (estSpendMinor > 0L)
                {
                    sb.Append(string.Format(CultureInfo.InvariantCulture, " · Est {0:0.00}cr", estSpendMinor / 100m));
                    if (shortCredits)
                        sb.Append(string.Format(CultureInfo.InvariantCulture, " (Short {0:0.00}cr)", (estSpendMinor - CreditsMinor) / 100m));
                }
                if (capMismatch)
                    sb.Append($" · {capNote}");
                if (!isConsumable && destBidMinor > 0L && unitBuyMinor > 0L && effQty > 0)
                {
                    sb.Append(string.Format(
                        CultureInfo.InvariantCulture,
                        " · {0} Bid {1:0.00}cr ({2:+0.00;-0.00;0.00}cr/t · Est {3:+0.00;-0.00;0.00}cr)",
                        destName,
                        destBidMinor / 100m,
                        unitMargin / 100m,
                        estProfit / 100m));
                }

                preview = new SailingOrderLegPreview
                {
                    IsBuy = true,
                    IsConsumable = isConsumable,
                    GoodSlug = slug,
                    GoodLabel = goodLabel,
                    QtyMode = mode,
                    RequestedQty = requestedQty,
                    EffectiveQty = effQty,
                    MaxFitQty = maxFit,
                    AffordableQty = affordable,
                    HeldQty = heldQty,
                    RecommendedClampQty = recClamp,
                    RequiredMassKg = reqKg,
                    RequiredVolumeL = reqL,
                    UnitPriceMinor = unitBuyMinor,
                    EstTotalMinor = estSpendMinor,
                    DestBidMinor = destBidMinor,
                    DestPortName = destName,
                    UnitMarginMinor = unitMargin,
                    EstTripProfitMinor = estProfit,
                    ExceedsCapacity = exceedsCap,
                    ShortCredits = shortCredits,
                    CapMismatch = capMismatch,
                    CapMismatchNote = capNote,
                    SummaryText = sb.ToString()
                };
                return true;
            }
            else
            {
                int effQty = mode == "all" ? heldQty : Math.Max(0, requestedQty);
                bool notHeld = heldQty <= 0;
                bool exceedsHold = mode != "all" && heldQty > 0 && requestedQty > heldQty;
                int recClamp = exceedsHold ? heldQty : 0;
                long unitSellMinor = destBidMinor > 0L ? destBidMinor : (localBidMinor > 0L ? localBidMinor : refMinor);
                string sellPortLabel = destBidMinor > 0L ? destName : (!string.IsNullOrEmpty(ActiveVenue) ? FormatArrivalPortDisplayName(ActiveVenue) : "Port");
                IReadOnlyList<PricedUnits> sellLevels = destBidMinor > 0L
                    ? new[] { new PricedUnits(destBidMinor, destBidQty) }
                    : bidLevels.Count > 0
                        ? bidLevels
                        : (IReadOnlyList<PricedUnits>)new[] { new PricedUnits(refMinor, effQty) };
                long estProceeds = PricedUnits.PriceFromBook(sellLevels, effQty, out int soldQty);
                long estNetPnl = hasCost && estProceeds > 0L ? estProceeds - avgCostMinor * soldQty : 0L;
                bool capMismatch = limitMinor > 0L && unitSellMinor > 0L && limitMinor > unitSellMinor;
                string capNote = capMismatch
                    ? string.Format(CultureInfo.InvariantCulture, "Min {0}cr > bid {1:0.00}cr", priceLimitMajor, unitSellMinor / 100m)
                    : string.Empty;

                string unit = isProvisions ? "d" : "t";
                var sb = new System.Text.StringBuilder(180);
                if (notHeld)
                    sb.Append($"Not Held (0{unit} {goodLabel})");
                else if (exceedsHold)
                    sb.Append($"Exceeds Hold ({requestedQty}/{heldQty}{unit} held)");
                else
                    sb.Append($"Hold {heldQty}{unit} (selling {effQty}{unit})");
                if (estProceeds > 0L)
                    sb.Append(string.Format(CultureInfo.InvariantCulture, " · Est {0:0.00}cr @ {1}", estProceeds / 100m, sellPortLabel));
                if (estProceeds > 0L && soldQty < effQty)
                    sb.Append($" for {soldQty}{unit}");
                if (hasCost && estProceeds > 0L)
                    sb.Append(string.Format(CultureInfo.InvariantCulture, " (Net {0:+0.00;-0.00;0.00}cr)", estNetPnl / 100m));
                else if (!notHeld && estProceeds > 0L)
                    sb.Append(" (Cost unknown)");
                if (capMismatch)
                    sb.Append($" · {capNote}");

                preview = new SailingOrderLegPreview
                {
                    IsBuy = false,
                    IsConsumable = isConsumable,
                    GoodSlug = slug,
                    GoodLabel = goodLabel,
                    QtyMode = mode,
                    RequestedQty = requestedQty,
                    EffectiveQty = effQty,
                    HeldQty = heldQty,
                    RecommendedClampQty = recClamp,
                    UnitPriceMinor = unitSellMinor,
                    EstTotalMinor = estProceeds,
                    DestBidMinor = destBidMinor,
                    DestPortName = sellPortLabel,
                    AvgCostMinor = avgCostMinor,
                    EstSellNetPnlMinor = estNetPnl,
                    NotHeld = notHeld,
                    ExceedsHold = exceedsHold,
                    CapMismatch = capMismatch,
                    CapMismatchNote = capNote,
                    SummaryText = sb.ToString()
                };
                return true;
            }
        }

        public struct CoopBuyoutForecast
        {
            public long ShortfallMinor;
            public int LayPct;
            public int KeepRatePct;
            public long HoldLiquidationGrossMinor;
            public long EffectiveHoldNetMinor;
            public string HoldBestPortId;
            public string HoldBestPortLabel;
            public bool HoldClosesBuyout;
            public long SurplusAfterHoldMinor;
            public long RemainingAfterHoldMinor;
            public long LockerLiquidationMinor;
            public string TopRunLabel;
            public long NetKeeperPerRunMinor;
            public int EstimatedRunsRemaining;
            public string SummaryText;
        }

        /// <summary>
        /// Wave MK: Projects Co-op charter buyout completion using ship hold liquidation value,
        /// Port Locker value, and lay-adjusted runs on the top Daily Port Bulletin spread corridor.
        /// </summary>
        public bool TryEvaluateCoopBuyoutForecast(
            string charterStatus,
            long shortfallMinor,
            int sharePermille,
            out CoopBuyoutForecast forecast)
        {
            forecast = default;
            if (!string.Equals(charterStatus, "in_force", StringComparison.OrdinalIgnoreCase) || shortfallMinor <= 0L)
                return false;

            int layPermille = Math.Max(0, Math.Min(900, sharePermille));
            int layPct = RoundHalfUpInt(layPermille / 10.0);
            int keepPct = 100 - layPct;

            long holdGross = 0L;
            long holdNet = 0L;
            string holdBestPortId = string.Empty;
            string holdBestPortLabel = string.Empty;
            if (TryEstimateBestDestinationCargoPayout(out string bestPortId, out var bestPay) && bestPay.EstimatedGrossMinor > 0L)
            {
                holdGross = bestPay.EstimatedGrossMinor;
                holdBestPortId = bestPortId;
                holdBestPortLabel = bestPay.DestinationLabel;
                // Review B-83: Compute Co-op share strictly from price above reference (`crates/tacsim/src/port/proceeds.rs:92-109`):
                // `basis = max(0, price - reference) * qty`, `share = floor(basis * layPermille / 1000)`.
                var heldBySlug = new Dictionary<string, int>(StringComparer.Ordinal);
                if (CargoLots != null)
                {
                    for (int i = 0; i < CargoLots.Count; i++)
                    {
                        var lot = CargoLots[i];
                        if (lot == null || lot.Quantity <= 0 || lot.IsSupply) continue;
                        string slug = CanonicalCargoGoodSlug(lot.GoodId);
                        if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                        if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;
                        heldBySlug[slug] = (heldBySlug.TryGetValue(slug, out int cur) ? cur : 0) + lot.Quantity;
                    }
                }
                string bd = bestPortId.Trim().ToLowerInvariant();
                bool bIsStickney = bd == "stickney" || bd.Contains("stickney") || bd == "phobos";
                bool bIsCeres = bd == "ceres" || bd.Contains("ceres") || bd.Contains("freeport");
                long totalLayCut = 0L;
                foreach (var kv in heldBySlug)
                {
                    long unitBid = ResolveDestinationBidMinor(bestPortId, kv.Key, bIsStickney, bIsCeres, out int bidQtyCap, out _);
                    int sellQty = bidQtyCap > 0 ? Math.Min(kv.Value, bidQtyCap) : kv.Value;
                    if (unitBid <= 0L || sellQty <= 0) continue;
                    long refMinor = ResolveGoodReferencePriceMinor(kv.Key, unitBid);
                    totalLayCut += ComputeSaleNetProceeds(
                        unitBid,
                        sellQty,
                        referenceMinor: refMinor,
                        coopSharePermille: layPermille).CoopShareMinor;
                }
                holdNet = Math.Max(0L, holdGross - totalLayCut);
            }

            var lockerVal = EvaluatePortLockerValuation();
            long lockerMinor = lockerVal.TotalEstValueMinor;

            bool closes = holdNet >= shortfallMinor;
            long surplus = closes ? (holdNet - shortfallMinor) : 0L;
            long remaining = closes ? 0L : (shortfallMinor - holdNet);

            string topRunLabel = string.Empty;
            long netPerRun = 0L;
            int estRuns = 0;
            if (remaining > 0L)
            {
                var spreads = ComputeBulletinSpreadMatrix();
                for (int i = 0; i < spreads.Count; i++)
                {
                    var s = spreads[i];
                    if (s.EstLoadProfitMinor <= 0L) continue;
                    long topRefMinor = ResolveGoodReferencePriceMinor(s.GoodSlug, s.SellBidMinor);
                    long runLayCut = ComputeSaleNetProceeds(
                        s.SellBidMinor,
                        s.HoldLoadQty,
                        referenceMinor: topRefMinor,
                        coopSharePermille: layPermille).CoopShareMinor;
                    long keeper = Math.Max(100L, s.EstLoadProfitMinor - runLayCut);
                    netPerRun = keeper;
                    estRuns = Math.Max(1, (int)Math.Ceiling(remaining / (double)keeper));
                    topRunLabel = $"{s.GoodLabel} ({s.BuyPortName} -> {s.SellPortName})";
                    break;
                }
            }

            if (holdNet <= 0L && lockerMinor <= 0L && estRuns <= 0)
                return false;

            string summary;
            if (closes)
            {
                long netCr = RoundHalfUp(holdNet / 100.0);
                long surCr = RoundHalfUp(surplus / 100.0);
                summary = $"Hold cargo closes buyout! Selling at {holdBestPortLabel} (~{netCr:0}cr net after {layPct}% lay) leaves +{surCr:0}cr surplus";
            }
            else if (holdNet > 0L && estRuns > 0)
            {
                long netCr = RoundHalfUp(holdNet / 100.0);
                long remCr = RoundHalfUp(remaining / 100.0);
                long runCr = RoundHalfUp(netPerRun / 100.0);
                string runWord = estRuns == 1 ? "run" : "runs";
                summary = $"After hold (~{netCr:0}cr net @ {holdBestPortLabel}): {remCr:0}cr left · ~{estRuns} {runWord} on {topRunLabel} (~{runCr:0}cr/run net)";
            }
            else if (estRuns > 0)
            {
                long runCr = RoundHalfUp(netPerRun / 100.0);
                string runWord = estRuns == 1 ? "run" : "runs";
                summary = $"~{estRuns} {runWord} to buyout on {topRunLabel} (~{runCr:0}cr/run net after {layPct}% lay)";
            }
            else if (holdNet > 0L)
            {
                long netCr = RoundHalfUp(holdNet / 100.0);
                long remCr = RoundHalfUp(remaining / 100.0);
                summary = $"Selling hold at {holdBestPortLabel} (~{netCr:0}cr net) leaves {remCr:0}cr to buyout";
            }
            else
            {
                long lkCr = RoundHalfUp(lockerMinor / 100.0);
                summary = $"Port locker holds ~{lkCr:0}cr toward your buyout";
            }

            forecast = new CoopBuyoutForecast
            {
                ShortfallMinor = shortfallMinor,
                LayPct = layPct,
                KeepRatePct = keepPct,
                HoldLiquidationGrossMinor = holdGross,
                EffectiveHoldNetMinor = holdNet,
                HoldBestPortId = holdBestPortId,
                HoldBestPortLabel = holdBestPortLabel,
                HoldClosesBuyout = closes,
                SurplusAfterHoldMinor = surplus,
                RemainingAfterHoldMinor = remaining,
                LockerLiquidationMinor = lockerMinor,
                TopRunLabel = topRunLabel,
                NetKeeperPerRunMinor = netPerRun,
                EstimatedRunsRemaining = estRuns,
                SummaryText = summary
            };
            return true;
        }

        public struct SailingOrderLegInput
        {
            public string Summary;
            public string PortLabel;
            public bool IsTerminal;
        }

        public struct SailingPlanPnlSummary
        {
            public int RemainingLegs;
            public int BuyLegs;
            public int SellLegs;
            public int DepartLegs;
            public long EstBuyOutlayMinor;
            public long EstSellRevenueMinor;
            public long EstNetMarginMinor;
            public string SummaryText;
        }

        // Review B-65: Server renders `buy {label}, {qty} {unit}` / `sell {label}, all` (`crates/tacsim/src/port/orders.rs:910-931`),
        // where `{label}` may contain commas (e.g. `yard fittings, crated, 10 t`), and `depart for {venue_name} now|at ...`.
        private static readonly Regex RxOrderBuySellComma = new Regex(
            @"^\s*(buy|sell)\s+(.+?),\s*(all|fill|\d+(?:\s+[a-z][a-z0-9_./-]*)?)(?:\s*,|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOrderBuySellQtyFirst = new Regex(
            @"^\s*(buy|sell)\s+(\d+|all|fill)\s+([a-z0-9_:]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOrderBuySellGoodFirst = new Regex(
            @"^\s*(buy|sell)\s+([a-z0-9_:]+)\s+(\d+|all|fill)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOrderDepartPort = new Regex(
            @"^\s*depart\s+(?:for\s+)?(.+?)(?:\s+(?:now|daily\s+at\b|at\b|until\b|via\b|throttle\b)|,|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private PricedUnits ResolveOrderPortAsk(string portId, string slug)
        {
            string canon = ResolveCanonicalVenuePortId(portId);
            if (!string.IsNullOrWhiteSpace(canon))
            {
                var quotes = GetBulletinQuotesForGood(slug);
                if (quotes != null)
                {
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (q == null || !q.BestAskMinor.HasValue || q.BestAskMinor.Value <= 0 || q.AskQuantity <= 0) continue;
                        string qCanon = ResolveCanonicalVenuePortId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                        if (string.Equals(qCanon, canon, StringComparison.OrdinalIgnoreCase))
                            return new PricedUnits(q.BestAskMinor.Value, q.AskQuantity);
                    }
                }
            }
            return new PricedUnits(ResolveWorksInputUnitPriceMinor(slug), int.MaxValue);
        }

        private PricedUnits ResolveOrderPortBid(string portId, string slug, int qty)
        {
            string canon = ResolveCanonicalVenuePortId(portId);
            if (!string.IsNullOrWhiteSpace(canon))
            {
                bool isStickney = canon == "stickney";
                bool isCeres = canon == "ceres";
                long bid = ResolveDestinationBidMinor(canon, slug, isStickney, isCeres, out int bidQty, out _);
                if (bid > 0L) return new PricedUnits(bid, bidQty);
            }
            long sell = ResolveWorksOutputBestSellMinor(slug, qty, out _, out int wantedQty);
            return new PricedUnits(sell, wantedQty);
        }

        /// <summary>
        /// Review B-64: Resolves the canonical port where the ship will end up after all non-terminal
        /// legs in the currently filed `+ship/orders` plan (falling back to current port).
        /// </summary>
        public static string ResolveSailingPlanTerminalPortId(
            IReadOnlyList<SailingOrderLegInput> orders,
            string currentPort)
        {
            string port = ResolveCanonicalVenuePortId(currentPort);
            if (orders == null) return port;
            for (int i = 0; i < orders.Count; i++)
            {
                var leg = orders[i];
                if (leg.IsTerminal || string.IsNullOrWhiteSpace(leg.Summary)) continue;
                var dm = RxOrderDepartPort.Match(leg.Summary);
                if (dm.Success)
                {
                    string next = ResolveCanonicalVenuePortId(dm.Groups[1].Value);
                    if (!string.IsNullOrEmpty(next)) port = next;
                }
            }
            return port;
        }

        /// <summary>
        /// Wave ML / Review B-65: Simulates remaining non-terminal legs in a filed `+ship/orders` plan
        /// across ports (tracking `depart for <Port> now` transitions and server `buy/sell <label>, <qty> <unit>`
        /// rows) and estimates buy outlay, sell revenue, and net automated loop margin.
        /// </summary>
        public bool TryEvaluateSailingPlanPnl(
            IReadOnlyList<SailingOrderLegInput> orders,
            out SailingPlanPnlSummary summary)
        {
            summary = default;
            if (orders == null || orders.Count == 0) return false;

            string simPort = ResolveCanonicalVenuePortId(
                !string.IsNullOrWhiteSpace(ActiveVenue) ? ActiveVenue : ShipDockedPort);

            // One hold through the whole plan: a buy adds to it and a sale takes from it (53a B-333).
            var aboard = new Dictionary<string, int>(StringComparer.Ordinal);
            int remainingLegs = 0;
            int buyLegs = 0;
            int sellLegs = 0;
            int departLegs = 0;
            long totalBuyMinor = 0L;
            long totalSellMinor = 0L;

            for (int i = 0; i < orders.Count; i++)
            {
                var leg = orders[i];
                if (leg.IsTerminal || string.IsNullOrWhiteSpace(leg.Summary)) continue;
                remainingLegs++;

                if (!string.IsNullOrWhiteSpace(leg.PortLabel))
                    simPort = ResolveCanonicalVenuePortId(leg.PortLabel);

                var dm = RxOrderDepartPort.Match(leg.Summary);
                if (dm.Success)
                {
                    departLegs++;
                    simPort = ResolveCanonicalVenuePortId(dm.Groups[1].Value);
                    continue;
                }

                string action = string.Empty;
                string goodTok = string.Empty;
                string qtyTok = string.Empty;
                var mc = RxOrderBuySellComma.Match(leg.Summary);
                if (mc.Success)
                {
                    action = mc.Groups[1].Value.ToLowerInvariant();
                    goodTok = mc.Groups[2].Value.Trim();
                    string rawAmt = mc.Groups[3].Value.Trim().ToLowerInvariant();
                    var numM = Regex.Match(rawAmt, @"^(\d+)");
                    qtyTok = numM.Success ? numM.Groups[1].Value : rawAmt;
                }
                else
                {
                    var m1 = RxOrderBuySellQtyFirst.Match(leg.Summary);
                    if (m1.Success)
                    {
                        action = m1.Groups[1].Value.ToLowerInvariant();
                        qtyTok = m1.Groups[2].Value.ToLowerInvariant();
                        goodTok = m1.Groups[3].Value;
                    }
                    else
                    {
                        var m2 = RxOrderBuySellGoodFirst.Match(leg.Summary);
                        if (m2.Success)
                        {
                            action = m2.Groups[1].Value.ToLowerInvariant();
                            goodTok = m2.Groups[2].Value;
                            qtyTok = m2.Groups[3].Value.ToLowerInvariant();
                        }
                    }
                }
                if (string.IsNullOrEmpty(action)) continue;

                string slug = CanonicalCargoGoodSlug(goodTok);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;

                if (!aboard.TryGetValue(slug, out int aboardQty)) aboardQty = GetHoldQuantityForSlug(slug);
                int qty = 0;
                if (int.TryParse(qtyTok, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQty) && parsedQty > 0)
                    qty = parsedQty;
                else if (qtyTok == "all")
                    qty = aboardQty;
                if (qty <= 0) continue;

                if (action == "buy")
                {
                    var ask = ResolveOrderPortAsk(simPort, slug);
                    if (ask.UnitMinor > 0L)
                    {
                        buyLegs++;
                        int bought = Math.Min(qty, ask.Quantity);
                        totalBuyMinor += ask.UnitMinor * bought;
                        aboard[slug] = aboardQty + bought;
                    }
                }
                else if (action == "sell")
                {
                    var bid = ResolveOrderPortBid(simPort, slug, qty);
                    if (bid.UnitMinor > 0L)
                    {
                        sellLegs++;
                        int sold = Math.Min(qty, Math.Min(aboardQty, bid.Quantity));
                        totalSellMinor += bid.UnitMinor * sold;
                        aboard[slug] = aboardQty - sold;
                    }
                }
            }

            if (buyLegs == 0 && sellLegs == 0) return false;
            long netMinor = totalSellMinor - totalBuyMinor;
            string legWord = remainingLegs == 1 ? "leg" : "legs";
            string txt;
            if (buyLegs > 0 && sellLegs > 0)
            {
                string sign = netMinor >= 0L ? "+" : "-";
                txt = $"Plan Forecast: Buy ~{RoundHalfUp(totalBuyMinor / 100.0):0}cr -> Sell ~{RoundHalfUp(totalSellMinor / 100.0):0}cr (Est. {sign}{RoundHalfUp(Math.Abs(netMinor) / 100.0):0}cr net across {remainingLegs} {legWord})";
            }
            else if (sellLegs > 0)
            {
                txt = $"Plan Forecast: Est. Sell Revenue ~{RoundHalfUp(totalSellMinor / 100.0):0}cr ({remainingLegs} {legWord})";
            }
            else
            {
                txt = $"Plan Forecast: Est. Buy Outlay ~{RoundHalfUp(totalBuyMinor / 100.0):0}cr ({remainingLegs} {legWord})";
            }

            summary = new SailingPlanPnlSummary
            {
                RemainingLegs = remainingLegs,
                BuyLegs = buyLegs,
                SellLegs = sellLegs,
                DepartLegs = departLegs,
                EstBuyOutlayMinor = totalBuyMinor,
                EstSellRevenueMinor = totalSellMinor,
                EstNetMarginMinor = netMinor,
                SummaryText = txt
            };
            return true;
        }

        public long GetRemainingRealSeconds(float currentUnscaledTimeS)
        {
            if (!IsVoyageUnderWay || VoyageEtaRealSeconds < 0)
                return -1;
            if (VoyageCapturedAtUnscaledTime < 0f)
                return VoyageEtaRealSeconds;
            long elapsed = (long)Mathf.Max(0f, currentUnscaledTimeS - VoyageCapturedAtUnscaledTime);
            return Math.Max(0L, VoyageEtaRealSeconds - elapsed);
        }

        public static string FormatRealCountdown(long seconds)
        {
            if (seconds < 0) return string.Empty;
            long h = seconds / 3600L;
            long m = (seconds % 3600L) / 60L;
            long s = seconds % 60L;
            return h > 0 ? $"{h:00}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
        }

        /// <summary>
        /// Wave 210: Computes real seconds remaining until the 50% brachistochrone midpoint flip
        /// turnover while accelerating (`progress01 &lt; 0.47`). Returns -1 once at/past flip or if ETA is unknown.
        /// </summary>
        public static long ComputeSecondsToFlip(float progress01, long remainingRealSeconds)
        {
            float p = Mathf.Clamp01(progress01);
            if (p >= 0.47f || remainingRealSeconds <= 0L)
                return -1L;
            double fracToFlip = Math.Max(0.0, 0.50 - p);
            double fracRem = Math.Max(0.01, 1.0 - p);
            return Math.Max(0L, (long)Math.Round(remainingRealSeconds * (fracToFlip / fracRem)));
        }

        /// <summary>
        /// Wave 210: Formats a compact brachistochrone flip-burn milestone readout for HUD strips.
        /// </summary>
        public string FormatFlipBurnCountdown(float currentUnscaledTimeS = -1f)
        {
            if (!IsVoyageUnderWay) return string.Empty;
            float p = GetVoyageProgress01();
            if (p < 0.47f)
            {
                long liveSecs = currentUnscaledTimeS >= 0f ? GetRemainingRealSeconds(currentUnscaledTimeS) : VoyageEtaRealSeconds;
                long flipSecs = ComputeSecondsToFlip(p, liveSecs);
                if (flipSecs > 0L)
                    return $"Flip in {FormatRealCountdown(flipSecs)}";
                int pctToFlip = Math.Max(1, Mathf.RoundToInt((0.50f - p) * 100f));
                return $"Flip in {pctToFlip}%";
            }
            if (p <= 0.53f)
                return "Flip Now";
            if (p < 0.90f)
                return "Decel Burn";
            return "Final Approach";
        }

        public float GetVoyageProgress01()
        {
            if (!IsVoyageUnderWay) return 0f;
            if (VoyageProgressPermille > 0)
                return Mathf.Clamp01(VoyageProgressPermille / 1000f);
            if (VoyageTotalLegs > 1 && VoyageLeg > 1)
                return Mathf.Clamp01((VoyageLeg - 1f) / VoyageTotalLegs);
            return 0.04f;
        }

        public string FormatCompactVoyageSubtitle()
        {
            if (IsVoyageUnderWay)
            {
                string dest = string.IsNullOrEmpty(VoyageDestination) ? "Corridor" : VoyageDestination;
                return VoyageTotalLegs > 0
                    ? $"→ {dest} (Leg {VoyageLeg}/{VoyageTotalLegs})"
                    : $"→ {dest} (Under Way)";
            }
            if (IsVoyageDeparting)
            {
                string dest = string.IsNullOrEmpty(VoyageDestination) ? "Corridor" : VoyageDestination;
                return $"Cleared → {dest}";
            }
            return string.Empty;
        }

        public string FormatCompactVoyageEta(float currentUnscaledTimeS = -1f)
        {
            if (IsVoyageUnderWay)
            {
                long liveSecs = currentUnscaledTimeS >= 0f ? GetRemainingRealSeconds(currentUnscaledTimeS) : VoyageEtaRealSeconds;
                string liveClock = liveSecs >= 0 ? FormatRealCountdown(liveSecs) : string.Empty;
                if (!string.IsNullOrEmpty(VoyageEtaIcDays) && !string.IsNullOrEmpty(liveClock))
                    return $"ETA {VoyageEtaIcDays}d · {liveClock} real";
                if (!string.IsNullOrEmpty(VoyageEtaIcDays) && !string.IsNullOrEmpty(VoyageEtaUtc))
                    return $"ETA {VoyageEtaIcDays}d · ~{VoyageEtaUtc}";
                if (!string.IsNullOrEmpty(VoyageEtaIcDays))
                    return $"ETA {VoyageEtaIcDays} IC days";
                if (!string.IsNullOrEmpty(VoyageSummary))
                    return VoyageSummary;
                return "UNDER WAY";
            }
            if (IsVoyageDeparting)
                return "DEPARTING";
            return string.Empty;
        }

        private void ClearVoyageState()
        {
            IsVoyageUnderWay = false;
            IsVoyageDeparting = false;
            VoyageOrigin = string.Empty;
            VoyageDestination = string.Empty;
            VoyageLeg = 0;
            VoyageTotalLegs = 0;
            VoyageEtaIcDays = string.Empty;
            VoyageEtaUtc = string.Empty;
            VoyageSummary = string.Empty;
            VoyageEtaRealSeconds = -1;
            VoyageProgressPermille = 0;
            VoyageCapturedAtUnscaledTime = -1f;
        }

        /// <summary>
        /// Reconciles stale client-side `IsVoyageUnderWay` state when an authoritative server `room`
        /// frame reports that the ship is already docked at a berth or settled on a pad (e.g., after
        /// arriving while offline or reconnecting). Returns true if stale voyage state was cleared.
        /// </summary>
        public bool ReconcileAuthoritativeDocked(string dockedPortHint, bool isSettledPad)
        {
            if (!string.IsNullOrWhiteSpace(dockedPortHint))
            {
                string trimmedPort = dockedPortHint.Trim();
                AboardDockedPortHint = trimmedPort;
                if (!isSettledPad)
                    ShipDockedPort = trimmedPort;
            }
            // Note: A ship with a freshly filed clearance (`IsVoyageDeparting == true`) stays
            // docked briefly until the lock seals; only an `IsVoyageUnderWay` flag contradicts
            // an authoritative docked room frame.
            if (!IsVoyageUnderWay)
                return false;

            if (!isSettledPad)
            {
                string rawPort = !string.IsNullOrWhiteSpace(dockedPortHint) ? dockedPortHint : AboardDockedPortHint;
                if (string.IsNullOrWhiteSpace(rawPort)) rawPort = VoyageDestination;
                if (string.IsNullOrWhiteSpace(rawPort)) rawPort = ActiveVenue;
                RecentArrivalPort = FormatArrivalPortDisplayName(rawPort);
            }
            ClearVoyageState();
            OnStateChanged?.Invoke();
            return true;
        }

        // Pending correlated 1-click buy intent (matched strictly against structured open_quotes)
        private ulong? _pendingBuyListingId;
        private int _pendingBuyQuantity;
        private long _pendingBuyMaxTotalMinor;
        private float _pendingBuyExpiresAt;
        private bool _clearListingsOnNextRow;
        private readonly HashSet<ulong> _knownOpenQuoteIds = new HashSet<ulong>();
        private readonly HashSet<ulong> _excludedQuoteIdsForPendingBuy = new HashSet<ulong>();
        private bool _hasHydratedPortTradeBaseline;
        private readonly List<TradeStateDelta> _lastTradeDeltas = new List<TradeStateDelta>();

        public IReadOnlyList<TradeStateDelta> LastTradeDeltas => _lastTradeDeltas;

        public event Action OnStateChanged;
        public event Action<IReadOnlyList<TradeStateDelta>> OnTradeDeltasDetected;

        public TacSimTradeAndShipState(List<GoodItemDef> goodsCatalog = null)
        {
            GoodsCatalog = goodsCatalog ?? TacSimContentLoader.LoadGoodsTable();
        }

        public void ResetSessionState()
        {
            Listings.Clear();
            CargoLots.Clear();
            SupplyLots.Clear();
            ShipHoldVaultId = 0;
            ShipHoldCharterLocked = false;
            HasPortLocker = false;
            PortLockerOpen = false;
            PortLockerVenue = string.Empty;
            PortLockerVaultId = 0;
            PortLockerMassKg = 0;
            PortLockerMassLimitKg = 20000;
            PortLockerVolumeL = 0;
            PortLockerVolumeLimitL = 40000;
            PortLockerRateText = "0.00cr";
            PortLockerRateMinor = 0;
            PortLockerArrearsText = "0.00cr";
            PortLockerArrearsMinor = 0;
            PortLockerItems.Clear();
            BulletinByGood.Clear();
            BulletinPublishedIcDay = 0;
            BulletinPublishedIcSecs = 0;
            BulletinAgeIcHours = 0;
            BulletinCadence = "daily";
            SailingOrderLines.Clear();
            SailingPlanMetaLines.Clear();
            SailingPlanRead = false;
            CoopStatementLines.Clear();
            AccountStandingLines.Clear();
            PilotConditionLines.Clear();
            MiningClaimLines.Clear();
            OrbitalAssayClusterId = string.Empty;
            OrbitalAssayClusterName = string.Empty;
            OrbitalAssayZone = string.Empty;
            OrbitalRockAssays.Clear();
            OrbitalMiningStatus = default;
            BerthDockedHulls.Clear();
            HasAuthoritativeBerthFeed = false;
            ActiveVenue = string.Empty;
            _portName = string.Empty;
            _chartPort = string.Empty;
            _chartAskedFor = string.Empty;
            AboardDockedPortHint = string.Empty;
            NextAfterListingId = null;
            HasAuthoritativeStowage = false;
            HoldMassKg = 0L;
            HoldMassLimitKg = 0L;
            HoldVolumeL = 0L;
            HoldVolumeLimitL = 0L;
            HoldMassTonnes = 0;
            HoldMassLimitTonnes = 100;
            HoldVolumeM3 = 0f;
            HoldVolumeLimitM3 = 120f;
            TankTonnes = 0;
            TankLimitTonnes = 80;
            StoresCrewDays = 0;
            StoresLimitCrewDays = 120;
            CreditsText = "— cr";
            CreditsMinor = 0;
            _hasExplicitCredits = false;
            ShipHullId = string.Empty;
            ShipHullName = string.Empty;
            ShipHullClass = string.Empty;
            ShipUnitId = string.Empty;
            RecentArrivalPort = string.Empty;
            ClearVoyageState();
            _clearListingsOnNextRow = false;
            _knownOpenQuoteIds.Clear();
            _hasHydratedPortTradeBaseline = false;
            _lastTradeDeltas.Clear();
            CancelPendingBuy();
            OnStateChanged?.Invoke();
        }

        public void ReloadGoodsCatalog()
        {
            GoodsCatalog = TacSimContentLoader.LoadGoodsTable();
            OnStateChanged?.Invoke();
        }

        public void NotifyMarketRefreshRequested()
        {
            _clearListingsOnNextRow = true;
        }

        /// <summary>
        /// Builds the single-command atomic server buy line (`+market/buy #&lt;listing&gt;=&lt;qty&gt; go max=&lt;minor&gt;`)
        /// so clicking Buy settles immediately without requiring `+market/accept` or a quote-poll race,
        /// while still enforcing the displayed price ceiling server-side.
        /// </summary>
        public string FormatOneClickAtomicBuyCommand(ulong listingId, int quantity, long displayedUnitPriceMinor = 0)
        {
            int safeQty = Mathf.Max(1, quantity);
            if (displayedUnitPriceMinor <= 0)
            {
                var found = Listings.Find(r => r.ListingId == listingId);
                if (found != null)
                {
                    displayedUnitPriceMinor = found.UnitPriceMinor > 0
                        ? found.UnitPriceMinor
                        : (long)Math.Round(found.UnitPriceMajor * 100m);
                }
            }
            if (displayedUnitPriceMinor <= 0)
                return null;

            long maxTotal;
            try
            {
                maxTotal = checked(displayedUnitPriceMinor * safeQty);
            }
            catch (OverflowException)
            {
                maxTotal = long.MaxValue;
            }
            return $"+market/buy #{listingId}={safeQty} go max={maxTotal}";
        }

        public string BeginOneClickBuy(ulong listingId, int quantity, float currentTimeS, long displayedUnitPriceMinor = 0)
        {
            int safeQty = Mathf.Max(1, quantity);
            if (displayedUnitPriceMinor <= 0)
            {
                var found = Listings.Find(r => r.ListingId == listingId);
                if (found != null)
                {
                    displayedUnitPriceMinor = found.UnitPriceMinor > 0
                        ? found.UnitPriceMinor
                        : (long)Math.Round(found.UnitPriceMajor * 100m);
                }
            }

            // Never arm an unbounded auto-accept without a positive displayed price ceiling!
            if (displayedUnitPriceMinor <= 0)
            {
                CancelPendingBuy();
                return null;
            }

            _pendingBuyListingId = listingId;
            _pendingBuyQuantity = safeQty;
            try
            {
                _pendingBuyMaxTotalMinor = checked(displayedUnitPriceMinor * safeQty);
            }
            catch (OverflowException)
            {
                _pendingBuyMaxTotalMinor = long.MaxValue;
            }
            _pendingBuyExpiresAt = currentTimeS + 8.0f;
            // Snapshot already-open quote IDs so an unrelated pre-existing open quote is NEVER auto-accepted!
            _excludedQuoteIdsForPendingBuy.Clear();
            foreach (ulong qid in _knownOpenQuoteIds)
                _excludedQuoteIdsForPendingBuy.Add(qid);

            // `mush-market` reads quantity from the `=` right-hand side (`+market/quote #<id>=<qty>`)
            return $"+market/quote #{listingId}={safeQty}";
        }

        public void CancelPendingBuy()
        {
            _pendingBuyListingId = null;
            _pendingBuyQuantity = 0;
            _pendingBuyMaxTotalMinor = 0;
            _excludedQuoteIdsForPendingBuy.Clear();
        }

        /// <summary>
        /// Correlates a pending 1-click buy against structured `open_quotes` in `port.trade`.
        /// Only emits `+market/accept #&lt;quote_id&gt;` when `listing_id`, `quantity`, AND
        /// `total_minor &lt;= expectedMaxTotalMinor` all agree. If the seller's price moved up,
        /// cancels auto-accept and returns a warning so the player explicitly decides.
        /// </summary>
        public bool TryResolvePendingQuoteFromFeed(
            JsonNode data,
            float currentTimeS,
            out string acceptCommand,
            out string priceMovedWarning)
        {
            acceptCommand = null;
            priceMovedWarning = null;

            if (!_pendingBuyListingId.HasValue)
                return false;

            if (currentTimeS > _pendingBuyExpiresAt)
            {
                CancelPendingBuy();
                return false;
            }

            if (data == null || !data.IsObject)
                return false;

            var quotes = data["open_quotes"].AsArray();
            if (quotes == null || quotes.Count == 0)
                return false;

            ulong wantedListing = _pendingBuyListingId.Value;
            int wantedQty = _pendingBuyQuantity;
            long maxTotal = _pendingBuyMaxTotalMinor;

            // Scan newest quote first, skipping any quote_id that already existed before BeginOneClickBuy.
            for (int i = quotes.Count - 1; i >= 0; i--)
            {
                var q = quotes[i];
                if (!q.IsObject) continue;
                ulong qid = q.ULong("quote_id", 0);
                ulong lid = q.ULong("listing_id", 0);
                int qty = q.Int("quantity", 0);
                long totalMinor = q.Long("total_minor", -1);
                if (qid == 0 || lid != wantedListing || qty != wantedQty || totalMinor < 0)
                    continue;
                if (_excludedQuoteIdsForPendingBuy.Contains(qid))
                    continue;

                CancelPendingBuy();
                if (maxTotal <= 0 || totalMinor > maxTotal)
                {
                    string totalTxt = q.Str("total_text", $"{(totalMinor / 100.0):0.00}cr");
                    priceMovedWarning =
                        $"Quote #{qid} for listing #{lid} ({qty} units) priced at {totalTxt}, above displayed {(Math.Max(0L, maxTotal) / 100.0):0.00}cr — auto-accept held. Run `+market/accept #{qid}` to confirm.";
                    return true;
                }

                acceptCommand = $"+market/accept #{qid}";
                return true;
            }
            return false;
        }

        /// <summary>
        /// Review B-178: Evaluates public local asks for a Works/Shipyard bill shortfall, returning:
        /// - <paramref name="nextLineBuyCostMinor"/>: exact cost of one `+works/buy` purchase (cheapest ask capped at its <c>available_qty</c>),
        /// - <paramref name="fullLineCostMinor"/>: ask-book cost walking ascending asks up to <paramref name="requiredQty"/>,
        /// - <paramref name="cheapestUnitPriceMinor"/>: lowest available ask unit price (for hold savings estimate).
        /// </summary>
        public void EvaluateLocalAskBook(
            string goodSlug,
            int requiredQty,
            out long nextLineBuyCostMinor,
            out long fullLineCostMinor,
            out long cheapestUnitPriceMinor)
        {
            nextLineBuyCostMinor = 0L;
            fullLineCostMinor = 0L;
            cheapestUnitPriceMinor = 0L;
            if (requiredQty <= 0 || Listings == null || Listings.Count == 0 || string.IsNullOrWhiteSpace(goodSlug))
                return;
            string want = CanonicalCargoGoodSlug(goodSlug);
            if (string.IsNullOrEmpty(want))
                want = goodSlug.Trim().ToLowerInvariant();
            if (want.StartsWith("tacsim:", StringComparison.Ordinal))
                want = want.Substring("tacsim:".Length);

            var levels = new List<(long price, int qty)>();
            for (int i = 0; i < Listings.Count; i++)
            {
                var row = Listings[i];
                if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L)
                    continue;
                string g = CanonicalCargoGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                if (string.IsNullOrEmpty(g))
                    g = (!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName ?? string.Empty).Trim().ToLowerInvariant();
                if (g.StartsWith("tacsim:", StringComparison.Ordinal))
                    g = g.Substring("tacsim:".Length);
                if (!string.Equals(g, want, StringComparison.OrdinalIgnoreCase))
                    continue;
                levels.Add((row.UnitPriceMinor, row.Quantity));
            }
            if (levels.Count == 0) return;
            levels.Sort((a, b) => a.price.CompareTo(b.price));

            cheapestUnitPriceMinor = levels[0].price;
            int firstTake = Math.Min(requiredQty, levels[0].qty);
            nextLineBuyCostMinor = cheapestUnitPriceMinor * firstTake;

            int rem = requiredQty;
            long total = 0L;
            for (int i = 0; i < levels.Count && rem > 0; i++)
            {
                int take = Math.Min(rem, levels[i].qty);
                total += levels[i].price * take;
                rem -= take;
            }
            fullLineCostMinor = total;
        }

        public static string FormatOneClickSellCommand(ulong listingId, int quantity, bool sellAll, ulong fromVaultId = 0UL)
        {
            string cmd = sellAll
                ? $"+market/sell {listingId}=all"
                : $"+market/sell {listingId}={Mathf.Max(1, quantity)}";
            if (fromVaultId > 0UL)
                cmd += $" from={fromVaultId}";
            return cmd;
        }

        /// <summary>
        /// Hydrates credits, paginated market asks/bids, and own-ship stowage from structured `port.trade` JSON.
        /// </summary>
        public void ApplyPortTradeFeed(JsonNode data, bool appendPage = false)
        {
            if (data == null || !data.IsObject || !data.Bool("enabled", false))
                return;

            bool trackDeltas = _hasHydratedPortTradeBaseline && !appendPage;
            long prevCreditsMinor = CreditsMinor;
            int prevTankTonnes = TankTonnes;
            int prevStoresDays = StoresCrewDays;
            Dictionary<string, (int qty, string label, string unit)> prevCargo = null;
            if (trackDeltas)
            {
                prevCargo = new Dictionary<string, (int qty, string label, string unit)>(StringComparer.Ordinal);
                for (int i = 0; i < CargoLots.Count; i++)
                {
                    var lot = CargoLots[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string slug = CanonicalCargoGoodSlug(lot.GoodId);
                    if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                    if (string.IsNullOrEmpty(slug)) continue;
                    string lbl = !string.IsNullOrEmpty(lot.Label) ? lot.Label : lot.GoodId;
                    string unit = !string.IsNullOrEmpty(lot.Unit) ? lot.Unit : "t";
                    if (prevCargo.TryGetValue(slug, out var cur))
                        prevCargo[slug] = (cur.qty + lot.Quantity, cur.label, cur.unit);
                    else
                        prevCargo[slug] = (lot.Quantity, lbl, unit);
                }
            }

            string balTxt = data.Str("balance_text", string.Empty);
            if (string.IsNullOrEmpty(balTxt))
                balTxt = data.Str("credits_text", string.Empty);
            if (!string.IsNullOrEmpty(balTxt))
                CreditsText = balTxt;
            long rawMinor = data.Long("credits_minor", data.Long("balance_minor", -1));
            if (rawMinor >= 0)
            {
                CreditsMinor = rawMinor;
                _hasExplicitCredits = true;
            }
            else if (!string.IsNullOrEmpty(balTxt))
            {
                decimal parsedCr = ParseDecimalMoney(balTxt);
                CreditsMinor = RoundHalfUp(parsedCr * 100m);
                _hasExplicitCredits = true;
            }

            ActiveVenue = data.Str("venue", string.Empty);
            _portName = data.Str("port_name", string.Empty);
            AboardDockedPortHint = data.Str("aboard_docked_port", string.Empty);

            var nextNode = data["next_after"];
            NextAfterListingId = (nextNode != null && !nextNode.IsNull && nextNode.AsLong(0) > 0)
                ? (ulong?)((ulong)nextNode.AsLong(0))
                : null;

            var listArr = data["listings"].AsArray();
            if (listArr != null)
            {
                if (!appendPage)
                    Listings.Clear();
                _clearListingsOnNextRow = false;

                for (int i = 0; i < listArr.Count; i++)
                {
                    var l = listArr[i];
                    if (!l.IsObject) continue;
                    ulong id = (ulong)Math.Max(0L, l.Long("id", 0));
                    if (id == 0) continue;
                    string side = l.Str("side", "ask");
                    string goodCode = l.Str("good", string.Empty);
                    string goodLabel = l.Str("good_label", goodCode);
                    int qty = l.Int("available_qty", 0);
                    long priceMinor = l.Long("unit_price_minor", 0);
                    string priceTxt = l.Str("price_text", "0.00cr");
                    string vendor = l.Str("vendor_name", string.Empty);
                    bool isBid = string.Equals(side, "bid", StringComparison.OrdinalIgnoreCase);
                    bool funded = l.ContainsKey("funded") ? l.Bool("funded", qty > 0) : qty > 0;

                    var row = new MarketListingRow
                    {
                        ListingId = id,
                        ItemName = goodLabel,
                        GoodCode = goodCode,
                        Quantity = qty,
                        UnitPriceMinor = priceMinor,
                        UnitPriceText = priceTxt,
                        UnitPriceMajor = priceMinor > 0 ? priceMinor / 100m : ParseDecimalMoney(priceTxt),
                        Venue = ActiveVenue,
                        VendorName = vendor,
                        IsPersonal = l.Bool("is_personal", false),
                        IsWantedBid = isBid,
                        IsFunded = funded,
                        SoldWhole = l.Bool("is_exact_lot", false)
                    };

                    int existing = Listings.FindIndex(r => r.ListingId == id);
                    if (existing >= 0) Listings[existing] = row;
                    else Listings.Add(row);
                }
            }

            var openQuotesArr = data["open_quotes"].AsArray();
            if (openQuotesArr != null)
            {
                _knownOpenQuoteIds.Clear();
                for (int i = 0; i < openQuotesArr.Count; i++)
                {
                    var q = openQuotesArr[i];
                    if (!q.IsObject) continue;
                    ulong qid = q.ULong("quote_id", 0);
                    if (qid > 0) _knownOpenQuoteIds.Add(qid);
                }
            }

            var bulletinObj = data["market_bulletins"];
            if (bulletinObj.IsObject)
            {
                BulletinPublishedIcDay = bulletinObj.Long("published_ic_day", 0);
                BulletinPublishedIcSecs = bulletinObj.Long("published_ic_secs", 0);
                BulletinAgeIcHours = bulletinObj.Long("age_ic_hours", 0);
                BulletinCadence = bulletinObj.Str("cadence", "daily");
                var byGoodObj = bulletinObj["by_good"].AsObject();
                if (byGoodObj != null)
                {
                    BulletinByGood.Clear();
                    foreach (var kv in byGoodObj)
                    {
                        var rowsArr = kv.Value.AsArray();
                        if (rowsArr == null || rowsArr.Count == 0) continue;
                        var parsed = new List<PortBulletinQuote>(rowsArr.Count);
                        for (int r = 0; r < rowsArr.Count; r++)
                        {
                            var qn = rowsArr[r];
                            if (!qn.IsObject) continue;
                            var bidNode = qn["best_bid_minor"];
                            var askNode = qn["best_ask_minor"];
                            long? bidMinor = (bidNode != null && !bidNode.IsNull) ? (long?)bidNode.AsLong(0) : null;
                            long? askMinor = (askNode != null && !askNode.IsNull) ? (long?)askNode.AsLong(0) : null;
                            parsed.Add(new PortBulletinQuote
                            {
                                Venue = qn.Str("venue", string.Empty),
                                PortId = qn.Str("port_id", qn.Str("venue", string.Empty)),
                                PortName = qn.Str("port_name", qn.Str("venue", string.Empty)),
                                GoodCode = kv.Key,
                                BestBidMinor = bidMinor,
                                BestBidText = qn.Str("best_bid_text", bidMinor.HasValue ? $"{bidMinor.Value / 100.0:0.00}cr" : string.Empty),
                                BidQuantity = qn.Int("best_bid_qty", 0),
                                BestAskMinor = askMinor,
                                BestAskText = qn.Str("best_ask_text", askMinor.HasValue ? $"{askMinor.Value / 100.0:0.00}cr" : string.Empty),
                                AskQuantity = qn.Int("best_ask_qty", 0),
                                IsCurrentPort = qn.Bool("is_current_port", false)
                            });
                        }
                        if (parsed.Count > 0)
                        {
                            string rawKey = NormalizeGoodSlug(kv.Key);
                            string canonKey = CanonicalCargoGoodSlug(kv.Key);
                            if (!string.IsNullOrEmpty(rawKey))
                                BulletinByGood[rawKey] = parsed;
                            if (!string.IsNullOrEmpty(canonKey) && !BulletinByGood.ContainsKey(canonKey))
                                BulletinByGood[canonKey] = parsed;
                        }
                    }
                }
            }

            var berthObj = data["berth"];
            if (berthObj.IsObject)
            {
                HasAuthoritativeBerthFeed = true;
                BerthDockedHulls.Clear();
                var bhArr = berthObj["docked_hulls"].AsArray();
                if (bhArr != null)
                {
                    for (int i = 0; i < bhArr.Count; i++)
                    {
                        var h = bhArr[i];
                        if (!h.IsObject) continue;
                        BerthDockedHulls.Add(new TacSimDockedHullRef
                        {
                            Id = h.Str("id", string.Empty),
                            Name = h.Str("name", string.Empty),
                            Mark = h.Str("mark", string.Empty),
                            Unit = h.Str("unit", string.Empty)
                        });
                    }
                }
            }

            var shipObj = data["ship"];
            bool prevActiveVoyage = HasActiveVoyage;
            string prevVoyageDest = VoyageDestination;
            ShipHullId = shipObj.IsObject ? NormalizeHullRef(shipObj.Str("hull_id", string.Empty)) : string.Empty;
            ShipHullName = shipObj.IsObject ? shipObj.Str("hull_name", string.Empty).Trim() : string.Empty;
            ShipHullClass = shipObj.IsObject ? shipObj.Str("class", shipObj.Str("hull_class", string.Empty)).Trim() : string.Empty;
            ShipUnitId = shipObj.IsObject ? shipObj.Str("unit", string.Empty).Trim() : string.Empty;
            ShipDockedPort = (shipObj.IsObject && shipObj.Bool("docked", false))
                ? shipObj.Str("port", string.Empty).Trim()
                : string.Empty;
            if (shipObj.IsObject && shipObj["voyage"].IsObject)
            {
                var v = shipObj["voyage"];
                string vStatus = v.Str("status", string.Empty);
                IsVoyageUnderWay = string.Equals(vStatus, "under_way", StringComparison.OrdinalIgnoreCase);
                IsVoyageDeparting = string.Equals(vStatus, "departing", StringComparison.OrdinalIgnoreCase);
                if (IsVoyageUnderWay || IsVoyageDeparting)
                    RecentArrivalPort = string.Empty;
                VoyageOrigin = v.Str("origin", string.Empty);
                VoyageDestination = v.Str("destination", string.Empty);
                VoyageLeg = v.Int("leg", 0);
                VoyageTotalLegs = v.Int("legs", 0);
                VoyageEtaIcDays = v.Str("eta_ic_days", string.Empty);
                VoyageEtaUtc = v.Str("eta_utc", string.Empty);
                VoyageSummary = v.Str("summary", string.Empty);
                var etaRealNode = v["eta_real_seconds"];
                VoyageEtaRealSeconds = (etaRealNode != null && !etaRealNode.IsNull)
                    ? etaRealNode.AsLong(-1)
                    : -1;
                VoyageProgressPermille = Mathf.Clamp(v.Int("progress_permille", 0), 0, 1000);
                VoyageCapturedAtUnscaledTime = Time.unscaledTime;
            }
            else if (shipObj.IsObject && shipObj.Bool("docked", false))
            {
                if (prevActiveVoyage)
                {
                    string rawPort = shipObj.Str("port", string.Empty);
                    if (string.IsNullOrEmpty(rawPort)) rawPort = AboardDockedPortHint;
                    if (string.IsNullOrEmpty(rawPort)) rawPort = prevVoyageDest;
                    if (string.IsNullOrEmpty(rawPort)) rawPort = ActiveVenue;
                    RecentArrivalPort = FormatArrivalPortDisplayName(rawPort);
                }
                ClearVoyageState();
            }
            else if (shipObj.IsObject && shipObj.ContainsKey("voyage") && shipObj["voyage"].IsNull)
            {
                if (prevActiveVoyage)
                {
                    string rawPort = shipObj.Str("port", string.Empty);
                    if (string.IsNullOrEmpty(rawPort)) rawPort = AboardDockedPortHint;
                    if (string.IsNullOrEmpty(rawPort)) rawPort = prevVoyageDest;
                    RecentArrivalPort = FormatArrivalPortDisplayName(rawPort);
                }
                ClearVoyageState();
            }
            if (shipObj.IsObject && shipObj["stowage"].IsObject)
            {
                var st = shipObj["stowage"];
                long rawHoldVault = st.Long("vault_id", 0);
                ShipHoldVaultId = rawHoldVault > 0 ? (ulong)rawHoldVault : 0UL;
                ShipHoldCharterLocked = st.Bool("charter_locked", false);
                ApplyRawStowageNumbers(
                    st.Long("cargo_kg", 0),
                    st.Long("cargo_limit_kg", 100000),
                    st.Long("cargo_l", 0),
                    st.Long("cargo_limit_l", 120000),
                    st.Long("tank_kg", 0),
                    st.Long("tank_limit_kg", 80000),
                    st.Long("stores_days", 0),
                    st.Long("stores_limit_days", 120),
                    notify: false);

                var itemsArr = st["items"].AsArray() ?? st["cargo_lines"].AsArray();
                if (itemsArr != null)
                {
                    CargoLots.Clear();
                    for (int i = 0; i < itemsArr.Count; i++)
                    {
                        var lot = ParseHoldLot(itemsArr[i], isSupply: false);
                        if (lot != null) CargoLots.Add(lot);
                    }
                }
                var suppliesArr = st["supplies"].AsArray();
                if (suppliesArr != null)
                {
                    SupplyLots.Clear();
                    for (int i = 0; i < suppliesArr.Count; i++)
                    {
                        var sup = ParseHoldLot(suppliesArr[i], isSupply: true);
                        if (sup != null) SupplyLots.Add(sup);
                    }
                }
            }
            else if (data.ContainsKey("ship") && (!shipObj.IsObject || (shipObj.ContainsKey("stowage") && shipObj["stowage"].IsNull)))
            {
                CargoLots.Clear();
                SupplyLots.Clear();
                ShipHoldVaultId = 0;
                ShipHoldCharterLocked = false;
                HasAuthoritativeStowage = false;
                HoldMassKg = 0L;
                HoldMassLimitKg = 0L;
                HoldVolumeL = 0L;
                HoldVolumeLimitL = 0L;
                HoldMassTonnes = 0;
                HoldMassLimitTonnes = 0;
                HoldVolumeM3 = 0f;
                HoldVolumeLimitM3 = 0f;
                TankTonnes = 0;
                TankLimitTonnes = 0;
                StoresCrewDays = 0;
                StoresLimitCrewDays = 0;
            }

            var lockerObj = data["locker"];
            if (lockerObj.IsObject)
            {
                HasPortLocker = true;
                PortLockerOpen = lockerObj.Bool("open", false);
                PortLockerVenue = lockerObj.Str("venue", ActiveVenue);
                long lkVault = lockerObj.Long("vault_id", 0);
                PortLockerVaultId = lkVault > 0 ? (ulong)lkVault : 0UL;
                PortLockerMassKg = Math.Max(0L, lockerObj.Long("mass_kg", 0));
                PortLockerMassLimitKg = Math.Max(1L, lockerObj.Long("mass_limit_kg", 20000));
                PortLockerVolumeL = Math.Max(0L, lockerObj.Long("volume_l", 0));
                PortLockerVolumeLimitL = Math.Max(1L, lockerObj.Long("volume_limit_l", 40000));
                PortLockerRateText = lockerObj.Str("rate_text", "0.00cr");
                PortLockerRateMinor = Math.Max(0L, lockerObj.Long("rate_minor", 0));
                PortLockerArrearsText = lockerObj.Str("arrears_text", "0.00cr");
                PortLockerArrearsMinor = Math.Max(0L, lockerObj.Long("arrears_minor", 0));
                PortLockerItems.Clear();
                var lkItems = lockerObj["items"].AsArray();
                if (lkItems != null)
                {
                    for (int i = 0; i < lkItems.Count; i++)
                    {
                        var lot = ParseHoldLot(lkItems[i], isSupply: false);
                        if (lot != null) PortLockerItems.Add(lot);
                    }
                }
            }
            else if (data.ContainsKey("locker") && lockerObj.IsNull)
            {
                HasPortLocker = false;
                PortLockerOpen = false;
                PortLockerVaultId = 0;
                PortLockerItems.Clear();
            }

            if (trackDeltas)
            {
                _lastTradeDeltas.Clear();
                if (CreditsMinor != prevCreditsMinor)
                {
                    long diff = CreditsMinor - prevCreditsMinor;
                    string sign = diff > 0 ? "+" : "-";
                    double cr = Math.Abs(diff) / 100.0;
                    _lastTradeDeltas.Add(new TradeStateDelta(
                        TradeStateDeltaKind.Credits,
                        "Credits",
                        diff,
                        $"{sign}{cr:N2}cr"));
                }
                if (TankTonnes != prevTankTonnes)
                {
                    int diff = TankTonnes - prevTankTonnes;
                    string sign = diff > 0 ? "+" : "-";
                    _lastTradeDeltas.Add(new TradeStateDelta(
                        TradeStateDeltaKind.Propellant,
                        "Propellant",
                        diff,
                        $"{sign}{Math.Abs(diff)}t Propellant"));
                }
                if (StoresCrewDays != prevStoresDays)
                {
                    int diff = StoresCrewDays - prevStoresDays;
                    string sign = diff > 0 ? "+" : "-";
                    _lastTradeDeltas.Add(new TradeStateDelta(
                        TradeStateDeltaKind.Provisions,
                        "Provisions",
                        diff,
                        $"{sign}{Math.Abs(diff)}d Provisions"));
                }
                var nowCargo = new Dictionary<string, (int qty, string label, string unit)>(StringComparer.Ordinal);
                for (int i = 0; i < CargoLots.Count; i++)
                {
                    var lot = CargoLots[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string slug = CanonicalCargoGoodSlug(lot.GoodId);
                    if (string.IsNullOrEmpty(slug)) slug = CanonicalCargoGoodSlug(lot.Label);
                    if (string.IsNullOrEmpty(slug)) continue;
                    string lbl = !string.IsNullOrEmpty(lot.Label) ? lot.Label : lot.GoodId;
                    string unit = !string.IsNullOrEmpty(lot.Unit) ? lot.Unit : "t";
                    if (nowCargo.TryGetValue(slug, out var cur))
                        nowCargo[slug] = (cur.qty + lot.Quantity, cur.label, cur.unit);
                    else
                        nowCargo[slug] = (lot.Quantity, lbl, unit);
                }
                foreach (var kv in nowCargo)
                {
                    int prevQty = prevCargo != null && prevCargo.TryGetValue(kv.Key, out var prevInfo) ? prevInfo.qty : 0;
                    int diff = kv.Value.qty - prevQty;
                    if (diff != 0)
                    {
                        string sign = diff > 0 ? "+" : "-";
                        _lastTradeDeltas.Add(new TradeStateDelta(
                            TradeStateDeltaKind.Cargo,
                            kv.Value.label,
                            diff,
                            $"{sign}{Math.Abs(diff)}{kv.Value.unit} {kv.Value.label}"));
                    }
                }
                if (prevCargo != null)
                {
                    foreach (var kv in prevCargo)
                    {
                        if (nowCargo.ContainsKey(kv.Key) || kv.Value.qty <= 0) continue;
                        _lastTradeDeltas.Add(new TradeStateDelta(
                            TradeStateDeltaKind.Cargo,
                            kv.Value.label,
                            -kv.Value.qty,
                            $"-{kv.Value.qty}{kv.Value.unit} {kv.Value.label}"));
                    }
                }
                if (_lastTradeDeltas.Count > 0)
                    OnTradeDeltasDetected?.Invoke(_lastTradeDeltas);
            }
            if (!appendPage)
                _hasHydratedPortTradeBaseline = true;

            OnStateChanged?.Invoke();
        }

        private HoldCargoLot ParseHoldLot(JsonNode it, bool isSupply)
        {
            if (it == null || !it.IsObject) return null;
            string gid = it.Str("good", it.Str("good_id", string.Empty));
            int qty = it.Int("qty", it.Int("quantity", 0));
            if (string.IsNullOrEmpty(gid) || qty <= 0) return null;

            var def = FindGoodByNameOrCode(gid);
            string lbl = it.Str("label", it.Str("name", def != null && !string.IsNullOrEmpty(def.Label) ? def.Label : gid));
            string unit = it.Str("unit", def != null && !string.IsNullOrEmpty(def.LedgerUnit) ? def.LedgerUnit : "t");
            string stowage = it.Str("stowage", def != null && !string.IsNullOrEmpty(def.Stowage) ? def.Stowage : (isSupply ? "stow.supply" : "stow.bulk"));
            string category = it.Str("category", def != null && !string.IsNullOrEmpty(def.GoodClass) ? def.GoodClass : (isSupply ? "ship_supply" : "trade"));
            int unitMass = it.Int("unit_mass_kg", def != null ? def.MassKgPerUnit : 0);
            int unitVol = it.Int("unit_volume_l", def != null ? def.VolumeLPerUnit : 0);
            long totalMass = it.Long("total_mass_kg", (long)unitMass * qty);
            long totalVol = it.Long("total_volume_l", (long)unitVol * qty);
            long refMinor = it.Long("reference_minor", def != null ? (long)def.ReferencePriceCr * 100L : 0L);
            string note = it.Str("note", def != null && !string.IsNullOrEmpty(def.Note) ? def.Note : string.Empty);

            var avgNode = it["avg_cost_minor"];
            var totNode = it["total_cost_minor"];
            long? avgCost = (avgNode != null && !avgNode.IsNull) ? (long?)avgNode.AsLong(0) : null;
            long? totCost = (totNode != null && !totNode.IsNull) ? (long?)totNode.AsLong(0) : null;
            string avgText = it.Str("avg_cost_text", avgCost.HasValue ? $"{avgCost.Value / 100.0:0.00}cr" : string.Empty);
            string totText = it.Str("total_cost_text", totCost.HasValue ? $"{totCost.Value / 100.0:0.00}cr" : string.Empty);
            string costSrc = it.Str("cost_source", "unknown");

            return new HoldCargoLot
            {
                GoodId = gid,
                Label = lbl,
                Category = category,
                Unit = unit,
                Stowage = stowage,
                Quantity = qty,
                MovableQuantity = Math.Max(0, it.Int("movable_qty", 0)),
                UnitMassKg = unitMass,
                UnitVolumeL = unitVol,
                TotalMassKg = totalMass,
                TotalVolumeL = totalVol,
                ReferenceMinor = refMinor,
                Note = note,
                AvgCostMinor = avgCost,
                AvgCostText = avgText,
                TotalCostMinor = totCost,
                TotalCostText = totText,
                CostSource = costSrc,
                IsSupply = isSupply
            };
        }

        private HoldCargoLot BuildFallbackHoldLot(string gid, string defaultLabel, int qty, bool isSupply)
        {
            var def = FindGoodByNameOrCode(gid);
            int unitMass = def != null ? def.MassKgPerUnit : (gid == "provisions" ? 4 : 1000);
            int unitVol = def != null ? def.VolumeLPerUnit : (gid == "provisions" ? 10 : 1000);
            string unit = def != null && !string.IsNullOrEmpty(def.LedgerUnit) ? def.LedgerUnit : (gid == "provisions" ? "crew_day" : "t");
            return new HoldCargoLot
            {
                GoodId = gid,
                Label = def != null && !string.IsNullOrEmpty(def.Label) ? def.Label : defaultLabel,
                Category = isSupply ? "ship_supply" : "trade",
                Unit = unit,
                Stowage = def != null && !string.IsNullOrEmpty(def.Stowage) ? def.Stowage : (gid == "propellant" ? "stow.propellant" : "stow.provisions"),
                Quantity = qty,
                UnitMassKg = unitMass,
                UnitVolumeL = unitVol,
                TotalMassKg = (long)unitMass * qty,
                TotalVolumeL = (long)unitVol * qty,
                ReferenceMinor = def != null ? (long)def.ReferencePriceCr * 100L : 0L,
                Note = def != null && !string.IsNullOrEmpty(def.Note) ? def.Note : string.Empty,
                AvgCostMinor = null,
                AvgCostText = string.Empty,
                TotalCostMinor = null,
                TotalCostText = string.Empty,
                CostSource = "unknown",
                IsSupply = isSupply
            };
        }

        public int GetHoldCommodityQuantity(string commoditySlug)
        {
            if (string.IsNullOrWhiteSpace(commoditySlug)) return 0;
            string want = NormalizeGoodSlug(commoditySlug);
            if (want == "propellant") return Mathf.Max(0, TankTonnes);
            if (want == "provisions") return Mathf.Max(0, StoresCrewDays);

            int total = 0;
            for (int i = 0; i < CargoLots.Count; i++)
            {
                var lot = CargoLots[i];
                if (lot == null || lot.Quantity <= 0) continue;
                if (NormalizeGoodSlug(lot.GoodId) == want || NormalizeGoodSlug(lot.Label) == want)
                    total += lot.Quantity;
            }
            return total;
        }

        private static string NormalizeGoodSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            int colon = s.LastIndexOf(':');
            if (colon >= 0 && colon < s.Length - 1)
                s = s.Substring(colon + 1);
            return s.Replace('-', '_').Replace(' ', '_');
        }

        /// <summary>
        /// A hull reference as `#&lt;dbref&gt;` (what `ObjId` prints), or empty when it is not one.
        /// A bare number gains its `#`.
        /// </summary>
        public static string NormalizeHullRef(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string digits = raw.Trim();
            if (digits.StartsWith("#", StringComparison.Ordinal))
                digits = digits.Substring(1);
            if (!uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out uint id))
                return string.Empty;
            return "#" + id.ToString(CultureInfo.InvariantCulture);
        }

        public void ApplyStowageAmbient(TacSimStowageAmbient st)
        {
            if (st == null) return;
            ApplyRawStowageNumbers(
                st.CargoKg,
                st.CargoLimitKg,
                st.CargoL,
                st.CargoLimitL,
                st.TankKg,
                st.TankLimitKg,
                st.StoresDays,
                st.StoresLimitDays,
                notify: true);
        }

        private void ApplyRawStowageNumbers(
            long cargoKg, long cargoLimitKg,
            long cargoL, long cargoLimitL,
            long tankKg, long tankLimitKg,
            long storesDays, long storesLimitDays,
            bool notify)
        {
            HasAuthoritativeStowage = true;
            HoldMassKg = Math.Max(0L, cargoKg);
            if (cargoLimitKg > 0) HoldMassLimitKg = cargoLimitKg;
            HoldVolumeL = Math.Max(0L, cargoL);
            if (cargoLimitL > 0) HoldVolumeLimitL = cargoLimitL;
            HoldMassTonnes = (int)(Math.Max(0L, cargoKg) / 1000L);
            if (cargoLimitKg > 0) HoldMassLimitTonnes = Mathf.Max(1, (int)(cargoLimitKg / 1000L));
            HoldVolumeM3 = Mathf.Floor(Math.Max(0L, cargoL) / 100f) * 0.1f;
            if (cargoLimitL > 0) HoldVolumeLimitM3 = Mathf.Max(1f, cargoLimitL / 1000f);
            TankTonnes = (int)(Math.Max(0L, tankKg) / 1000L);
            if (tankLimitKg > 0) TankLimitTonnes = Mathf.Max(1, (int)(tankLimitKg / 1000L));
            StoresCrewDays = (int)Math.Max(0L, storesDays);
            if (storesLimitDays > 0) StoresLimitCrewDays = Mathf.Max(1, (int)storesLimitDays);

            if (notify)
                OnStateChanged?.Invoke();
        }

        /// <summary>
        /// The code of the good that the server prints as <paramref name="name"/>, or null when no good is known by it. The
        /// server prints a good's name from the goods table ("metal concentrate"), and no shipped name is its code (53a B-083).
        /// </summary>
        public string GoodCodeNamed(string name)
        {
            string key = (name ?? string.Empty).Trim();
            if (key.StartsWith("tacsim:", StringComparison.OrdinalIgnoreCase)) key = key.Substring(7);
            if (key.Length == 0) return null;
            foreach (var good in GoodsCatalog ?? new List<GoodItemDef>())
            {
                if (string.Equals(good.Id, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(good.Label.Trim(), key, StringComparison.OrdinalIgnoreCase))
                    return good.Id;
            }
            // Until the whole table arrives, the bulk goods are known by their names.
            string bulk = CanonicalCargoGoodSlug(key);
            return bulk != Regex.Replace(key.ToLowerInvariant().Split(',')[0].Trim(), @"[\s-]+", "_") ? bulk : null;
        }

        public GoodItemDef FindGoodByNameOrCode(string nameOrCode)
        {
            if (string.IsNullOrWhiteSpace(nameOrCode) || GoodsCatalog == null)
                return null;
            string trimmed = nameOrCode.Trim();
            for (int i = 0; i < GoodsCatalog.Count; i++)
            {
                var g = GoodsCatalog[i];
                if (string.Equals(g.Id, trimmed, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(g.Label, trimmed, StringComparison.OrdinalIgnoreCase))
                    return g;
            }
            for (int i = 0; i < GoodsCatalog.Count; i++)
            {
                var g = GoodsCatalog[i];
                if (!string.IsNullOrEmpty(g.Label) && g.Label.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
                    return g;
            }
            return null;
        }

        public int ComputeMaxAdditionalUnitsForHold(string goodCode)
        {
            string normSlug = (goodCode ?? string.Empty).Trim().ToLowerInvariant();
            if (normSlug.Contains(":")) normSlug = normSlug.Substring(normSlug.LastIndexOf(':') + 1);
            if (normSlug == "propellant" || normSlug == "reaction_mass" || normSlug == "reaction mass")
                return Mathf.Max(0, TankLimitTonnes - TankTonnes);
            if (normSlug == "provisions")
                return Mathf.Max(0, StoresLimitCrewDays - StoresCrewDays);

            var g = FindGoodByNameOrCode(goodCode);
            if (g == null)
                return Mathf.Max(0, HoldMassLimitTonnes - HoldMassTonnes);

            if (g.Stowage == "stow.propellant")
                return Mathf.Max(0, TankLimitTonnes - TankTonnes);
            if (g.Stowage == "stow.provisions")
                return Mathf.Max(0, StoresLimitCrewDays - StoresCrewDays);

            long freeKg = HasAuthoritativeStowage
                ? Math.Max(0L, HoldMassLimitKg - HoldMassKg)
                : Math.Max(0L, (long)(HoldMassLimitTonnes - HoldMassTonnes) * 1000L);
            long freeL = HasAuthoritativeStowage
                ? Math.Max(0L, HoldVolumeLimitL - HoldVolumeL)
                : Math.Max(0L, RoundHalfUp((HoldVolumeLimitM3 - HoldVolumeM3) * 1000.0));

            long byMass = g.MassKgPerUnit > 0 ? freeKg / g.MassKgPerUnit : 999L;
            long byVol = g.VolumeLPerUnit > 0 ? freeL / g.VolumeLPerUnit : 999L;
            return (int)Math.Max(0L, Math.Min(int.MaxValue, Math.Min(byMass, byVol)));
        }

        /// <summary>
        /// Computes a safe 1-click vendor buy quantity clamped against live remaining tankage,
        /// provisions locker, cargo mass/volume, listing stock, and liquid credits — preventing
        /// overflowing buys (e.g. buying 70t propellant when 20/80t is already in the tank).
        /// </summary>
        public int ComputeSmartQuickBuyQty(
            MarketListingRow askRow,
            string goodSlug,
            int desiredQty,
            bool isQuestTarget,
            out bool isTopUp,
            out bool capacityFull)
        {
            isTopUp = false;
            capacityFull = false;
            if (askRow == null || askRow.Quantity <= 0 || desiredQty <= 0)
                return 0;

            string slug = (goodSlug ?? askRow.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
            if (slug.Contains(":")) slug = slug.Substring(slug.LastIndexOf(':') + 1);

            int remaining = ComputeMaxAdditionalUnitsForHold(slug);
            if (remaining <= 0)
            {
                capacityFull = true;
                return 0;
            }

            int targetAdd = desiredQty;
            if (!isQuestTarget)
            {
                if (slug == "propellant")
                {
                    if (TankTonnes > 0)
                    {
                        isTopUp = true;
                        targetAdd = TankTonnes < desiredQty ? (desiredQty - TankTonnes) : remaining;
                    }
                }
                else if (slug == "provisions")
                {
                    if (StoresCrewDays > 0)
                    {
                        isTopUp = true;
                        targetAdd = StoresCrewDays < desiredQty ? (desiredQty - StoresCrewDays) : remaining;
                    }
                }
            }

            int qty = Mathf.Min(targetAdd, Mathf.Min(remaining, askRow.Quantity));
            long unitMinor = askRow.UnitPriceMinor > 0
                ? askRow.UnitPriceMinor
                : (long)Math.Round(askRow.UnitPriceMajor * 100m);
            // Review B-199: 0 credits with a known balance clamps quick-buy quantity to 0, NOT unlimited.
            if (HasCreditBalance && unitMinor > 0)
            {
                int affordable = (int)Math.Min(int.MaxValue, Math.Max(0L, CreditsMinor) / unitMinor);
                qty = Mathf.Min(qty, affordable);
            }
            return Mathf.Max(0, qty);
        }

        /// <summary>
        /// Wave 175: Computes a fuel-safe 1-click vendor buy quantity for commercial cargo,
        /// holding back `routeReserveMinor` credits needed for missing route fuel/provisions
        /// so clicking Buy at a merchant never drains fuel money.
        /// </summary>
        public int ComputeFuelSafeVendorQuickBuyQty(
            MarketListingRow askRow,
            string goodSlug,
            int desiredQty,
            bool isQuestTarget,
            long routeReserveMinor,
            out bool isTopUp,
            out bool capacityFull,
            out bool fuelReserveApplied)
        {
            fuelReserveApplied = false;
            int qty = ComputeSmartQuickBuyQty(askRow, goodSlug, desiredQty, isQuestTarget, out isTopUp, out capacityFull);
            if (qty <= 0 || capacityFull || askRow == null)
                return qty;

            string slug = CanonicalCargoGoodSlug(goodSlug);
            if (string.IsNullOrEmpty(slug))
                slug = CanonicalCargoGoodSlug(askRow.GoodCode);
            if (slug == "propellant" || slug == "provisions" || CreditsMinor <= 0 || routeReserveMinor <= 0)
                return qty;

            long unitMinor = askRow.UnitPriceMinor > 0
                ? askRow.UnitPriceMinor
                : (long)Math.Round(askRow.UnitPriceMajor * 100m);
            if (unitMinor <= 0)
                return qty;

            long spendable = Math.Max(0L, CreditsMinor - routeReserveMinor);
            if (!isQuestTarget || spendable >= unitMinor)
            {
                fuelReserveApplied = true;
                int fuelSafeAfford = (int)Math.Min(int.MaxValue, spendable / unitMinor);
                qty = Mathf.Min(qty, Mathf.Max(0, fuelSafeAfford));
            }
            return Mathf.Max(0, qty);
        }

        public bool IngestServerLine(string rawLine, float currentTimeS, out List<string> followUpCommands)
        {
            return IngestServerLineScoped(
                rawLine, currentTimeS,
                allowMarket: true,
                allowShipAndSailing: true,
                allowCoopCredit: true,
                allowMiningClaims: true,
                out followUpCommands,
                out _, out _, out _, out _);
        }

        /// <summary>
        /// Review B-163 (B-01/B-25 Unity parity): Scopes query-driven trade, sailing-plan,
        /// credit/co-op, and mining/claims text parsers to active outbound reply windows while
        /// always admitting unsolicited server voyage, docking, contract, and condition pushes.
        /// </summary>
        public bool IngestServerLineScoped(
            string rawLine,
            float currentTimeS,
            bool allowMarket,
            bool allowShipAndSailing,
            bool allowCoopCredit,
            bool allowMiningClaims,
            out List<string> followUpCommands,
            out bool consumedMarket,
            out bool consumedShipAndSailing,
            out bool consumedCoopCredit,
            out bool consumedMiningClaims)
        {
            followUpCommands = null;
            consumedMarket = false;
            consumedShipAndSailing = false;
            consumedCoopCredit = false;
            consumedMiningClaims = false;
            if (string.IsNullOrWhiteSpace(rawLine))
                return false;

            string line = rawLine.Trim();
            bool mutated = false;

            if (allowMarket && string.Equals(line, "Nothing is for sale.", StringComparison.OrdinalIgnoreCase))
            {
                Listings.Clear();
                _clearListingsOnNextRow = false;
                consumedMarket = true;
                OnStateChanged?.Invoke();
                return true;
            }

            Match lm = allowMarket ? ListingRegex.Match(line) : Match.Empty;
            if (lm.Success && ulong.TryParse(lm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong lid))
            {
                if (_clearListingsOnNextRow)
                {
                    Listings.Clear();
                    _clearListingsOnNextRow = false;
                }

                string itemName = lm.Groups[2].Value.Trim();
                bool isWanted = !string.IsNullOrWhiteSpace(lm.Groups[3].Value);
                int.TryParse(lm.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qty);
                string priceTxt = lm.Groups[5].Value.Trim();
                string venue = lm.Groups[6].Value.Trim();
                string vendor = lm.Groups[7].Success ? lm.Groups[7].Value.Trim() : string.Empty;
                bool notBuying = lm.Groups[8].Success && !string.IsNullOrWhiteSpace(lm.Groups[8].Value);

                var good = FindGoodByNameOrCode(itemName);
                decimal decPrice = ParseDecimalMoney(priceTxt);
                var row = new MarketListingRow
                {
                    ListingId = lid,
                    ItemName = itemName,
                    GoodCode = good != null ? good.Id : itemName,
                    Quantity = qty,
                    UnitPriceMinor = (long)Math.Round(decPrice * 100m),
                    UnitPriceText = priceTxt,
                    UnitPriceMajor = decPrice,
                    Venue = venue,
                    VendorName = vendor,
                    IsWantedBid = isWanted,
                    IsFunded = !notBuying && qty > 0
                };

                int existing = Listings.FindIndex(r => r.ListingId == lid);
                if (existing >= 0) Listings[existing] = row;
                else Listings.Add(row);

                consumedMarket = true;
                OnStateChanged?.Invoke();
                return true;
            }

            // Note: Blind text-scraped auto-accept is intentionally omitted — purchase confirmation
            // correlates structured `open_quotes` via `TryResolvePendingQuoteFromFeed` so an
            // unrelated quote or moved price is never accepted blindly.

            if (line.StartsWith("Agreed. Contract #", StringComparison.OrdinalIgnoreCase) ||
                line.IndexOf("your payment is escrowed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("reaches you once the goods have moved", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _clearListingsOnNextRow = true;
                followUpCommands = new List<string> { "ui:refresh_trade" };
                mutated = true;
            }
            // B-096: no feed is pushed when a locker opens, so ask for the frame that names its vault.
            else if (line.StartsWith("Your locker at ", StringComparison.Ordinal) &&
                (line.Contains(" is open.") || line.Contains(" is already open.")))
            {
                followUpCommands = new List<string> { "ui:refresh_trade" };
                mutated = true;
            }

            Match uwm = ShipUnderWayRegex.Match(line);
            if (IsOfHull(uwm, ShipHullName))
            {
                IsVoyageUnderWay = true;
                IsVoyageDeparting = false;
                VoyageDestination = uwm.Groups[1].Value.Trim();
                VoyageLeg = ParseIntSafe(uwm.Groups[2].Value, 1);
                VoyageTotalLegs = ParseIntSafe(uwm.Groups[3].Value, 1);
                VoyageEtaIcDays = uwm.Groups[4].Value.Trim();
                VoyageEtaUtc = uwm.Groups[5].Success ? uwm.Groups[5].Value.Trim() : string.Empty;
                VoyageSummary = string.IsNullOrEmpty(VoyageEtaUtc)
                    ? $"→ {VoyageDestination} (leg {VoyageLeg}/{VoyageTotalLegs}) · ETA {VoyageEtaIcDays}d"
                    : $"→ {VoyageDestination} (leg {VoyageLeg}/{VoyageTotalLegs}) · ETA {VoyageEtaIcDays}d (~{VoyageEtaUtc})";
                mutated = true;
            }
            else if (IsOfHull(ClearanceGrantedUnderWayRegex.Match(line), ShipHullName))
            {
                Match cgm = ClearanceGrantedUnderWayRegex.Match(line);
                IsVoyageUnderWay = true;
                IsVoyageDeparting = false;
                VoyageDestination = cgm.Groups[1].Value.Trim();
                if (VoyageLeg <= 0) VoyageLeg = 1;
                VoyageEtaIcDays = cgm.Groups[2].Value.Trim();
                VoyageSummary = $"→ {VoyageDestination} · ETA {VoyageEtaIcDays}d";
                mutated = true;
                if (followUpCommands == null) followUpCommands = new List<string>();
                if (!followUpCommands.Contains("ui:refresh_trade"))
                    followUpCommands.Add("ui:refresh_trade");
            }
            else if (IsOfHull(ShipClearedRegex.Match(line), ShipHullName))
            {
                Match cm2 = ShipClearedRegex.Match(line);
                if (cm2.Success)
                {
                    IsVoyageUnderWay = false;
                    IsVoyageDeparting = true;
                    VoyageDestination = cm2.Groups[1].Value.Trim();
                    VoyageLeg = 0;
                    VoyageTotalLegs = 0;
                    VoyageEtaIcDays = string.Empty;
                    VoyageEtaUtc = string.Empty;
                    VoyageSummary = $"Cleared for {VoyageDestination} — departing";
                    mutated = true;
                }
            }
            else if (HasActiveVoyage && IsHullAtPortLine(line, ShipHullName))
            {
                if (line.IndexOf("settled", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    RecentArrivalPort = FormatArrivalPortDisplayName(ShipAtPortRegex.Match(line).Groups["port"].Value.Trim());
                }
                ClearVoyageState();
                mutated = true;
            }

            if (allowShipAndSailing)
            {
                Match hm = ShipHoldSummaryRegex.Match(line);
                if (hm.Success)
                {
                    HasAuthoritativeStowage = true;
                    HoldMassTonnes = ParseIntSafe(hm.Groups[1].Value, HoldMassTonnes);
                    HoldMassLimitTonnes = Mathf.Max(1, ParseIntSafe(hm.Groups[2].Value, HoldMassLimitTonnes));
                    HoldVolumeM3 = ParseFloatSafe(hm.Groups[3].Value, HoldVolumeM3);
                    HoldVolumeLimitM3 = Mathf.Max(1f, ParseFloatSafe(hm.Groups[4].Value, HoldVolumeLimitM3));
                    HoldMassKg = (long)Math.Max(0, HoldMassTonnes) * 1000L;
                    HoldMassLimitKg = (long)Math.Max(1, HoldMassLimitTonnes) * 1000L;
                    HoldVolumeL = Math.Max(0L, RoundHalfUp(HoldVolumeM3 * 1000.0));
                    HoldVolumeLimitL = Math.Max(1000L, RoundHalfUp(HoldVolumeLimitM3 * 1000.0));
                    consumedShipAndSailing = true;
                    mutated = true;
                }

                Match tm = TankPairRegex.Match(line);
                if (tm.Success)
                {
                    string a = tm.Groups[1].Success && tm.Groups[1].Length > 0 ? tm.Groups[1].Value : tm.Groups[3].Value;
                    string b = tm.Groups[2].Success && tm.Groups[2].Length > 0 ? tm.Groups[2].Value : tm.Groups[4].Value;
                    TankTonnes = ParseIntSafe(a, TankTonnes);
                    TankLimitTonnes = Mathf.Max(1, ParseIntSafe(b, TankLimitTonnes));
                    consumedShipAndSailing = true;
                    mutated = true;
                }

                Match sm = LockerPairRegex.Match(line);
                if (sm.Success)
                {
                    string a = sm.Groups[1].Success && sm.Groups[1].Length > 0 ? sm.Groups[1].Value : sm.Groups[3].Value;
                    string b = sm.Groups[2].Success && sm.Groups[2].Length > 0 ? sm.Groups[2].Value : sm.Groups[4].Value;
                    StoresCrewDays = ParseIntSafe(a, StoresCrewDays);
                    StoresLimitCrewDays = Mathf.Max(1, ParseIntSafe(b, StoresLimitCrewDays));
                    consumedShipAndSailing = true;
                    mutated = true;
                }

                Match totM = LoadCellTotalRegex.Match(line);
                if (totM.Success)
                {
                    HasAuthoritativeStowage = true;
                    HoldMassTonnes = ParseIntSafe(totM.Groups[1].Value, HoldMassTonnes);
                    HoldVolumeM3 = ParseFloatSafe(totM.Groups[2].Value, HoldVolumeM3);
                    HoldMassKg = (long)Math.Max(0, HoldMassTonnes) * 1000L;
                    HoldVolumeL = Math.Max(0L, RoundHalfUp(HoldVolumeM3 * 1000.0));
                    consumedShipAndSailing = true;
                    mutated = true;
                }

                Match limM = LoadCellLimitRegex.Match(line);
                if (limM.Success)
                {
                    HasAuthoritativeStowage = true;
                    HoldMassLimitTonnes = Mathf.Max(1, ParseIntSafe(limM.Groups[1].Value, HoldMassLimitTonnes));
                    HoldVolumeLimitM3 = Mathf.Max(1f, ParseFloatSafe(limM.Groups[2].Value, HoldVolumeLimitM3));
                    HoldMassLimitKg = (long)Math.Max(1, HoldMassLimitTonnes) * 1000L;
                    HoldVolumeLimitL = Math.Max(1000L, RoundHalfUp(HoldVolumeLimitM3 * 1000.0));
                    consumedShipAndSailing = true;
                    mutated = true;
                }
            }

            if (allowCoopCredit && !lm.Success)
            {
                // Prefer `{available} available` in `+credit` ("Credit: 100.00cr posted, 30.00cr held, 70.00cr available.")
                Match availM = AvailableCreditRegex.Match(line);
                if (availM.Success)
                {
                    CreditsText = availM.Groups[1].Value.Replace(" ", "");
                    consumedCoopCredit = true;
                    mutated = true;
                }
                else if (line.StartsWith("Cash:", StringComparison.OrdinalIgnoreCase) ||
                         line.IndexOf("balance", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Match cm = CreditAmountRegex.Match(line);
                    if (cm.Success)
                    {
                        CreditsText = cm.Groups[1].Value.Replace(" ", "");
                        consumedCoopCredit = true;
                        mutated = true;
                    }
                }
            }

            if (allowShipAndSailing)
            {
                Match struckMatch = Regex.Match(line, @"^Order\s+(\d+)\s+is\s+struck\s+from\s+the\s+sailing\s+plan", RegexOptions.IgnoreCase);
                if (struckMatch.Success)
                {
                    string idToken = struckMatch.Groups[1].Value;
                    int removed = SailingOrderLines.RemoveAll(s =>
                        Regex.IsMatch(s, @"^\s*" + Regex.Escape(idToken) + @"[.:]\s") ||
                        s.StartsWith($"Order {idToken} ", StringComparison.OrdinalIgnoreCase));
                    consumedShipAndSailing = true;
                    if (removed > 0)
                        mutated = true;
                }
                else if ((line.IndexOf("sailing plan (", StringComparison.OrdinalIgnoreCase) >= 0 &&
                          line.IndexOf("revision ", StringComparison.OrdinalIgnoreCase) >= 0) ||
                         line.StartsWith("The sailing plan from order ", StringComparison.OrdinalIgnoreCase))
                {
                    // Fresh `+ship/orders` or `+ship/plan` header resets previous cached order rows
                    SailingOrderLines.Clear();
                    SailingPlanMetaLines.Clear();
                    SailingPlanMetaLines.Add(line);
                    // The other header lists only what is left of the plan from one order on.
                    if (line.IndexOf("sailing plan (", StringComparison.OrdinalIgnoreCase) >= 0) SailingPlanRead = true;
                    consumedShipAndSailing = true;
                    mutated = true;
                }
                else if (line.StartsWith("Next due:", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("Waiting:", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("Held:", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("The sailing plan is paused", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("The sailing plan is resumed", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("The sailing plan runs again", StringComparison.OrdinalIgnoreCase))
                {
                    if (SailingPlanMetaLines.Count >= 12) SailingPlanMetaLines.RemoveAt(0);
                    SailingPlanMetaLines.Add(line);
                    consumedShipAndSailing = true;
                    mutated = true;
                }
                else if (Regex.IsMatch(line, @"^\s*\d+[.:]\s*(?:buy|sell|depart|stop|await)\b", RegexOptions.IgnoreCase) ||
                         Regex.IsMatch(line, @"^\s*\d+\.\s+.+\s+—\s+", RegexOptions.IgnoreCase) ||
                         (line.StartsWith("Order ", StringComparison.OrdinalIgnoreCase) && line.IndexOf(" filed:", StringComparison.OrdinalIgnoreCase) > 0))
                {
                    if (SailingOrderLines.Count >= 16) SailingOrderLines.RemoveAt(0);
                    SailingOrderLines.Add(line);
                    consumedShipAndSailing = true;
                    mutated = true;
                }
                else if (line.IndexOf("sailing plan is cleared", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("Sailing plan cleared", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.StartsWith("No sailing plan is filed for", StringComparison.OrdinalIgnoreCase) ||
                         line.IndexOf("no sailing plan", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("nothing left to do", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("holds no orders", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("has no orders", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("No orders are filed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var inflight = RxClearedInflight.Match(line);
                    SailingOrderLines.RemoveAll(row => !inflight.Success ||
                        !Regex.IsMatch(row, $@"^\s*(?:Order\s+)?{inflight.Groups[1].Value}(?:[.:]\s|\s+filed:)", RegexOptions.IgnoreCase));
                    SailingPlanMetaLines.Clear();
                    SailingPlanRead = true;
                    consumedShipAndSailing = true;
                    mutated = true;
                }
            }

            if (allowCoopCredit)
            {
                if (line.StartsWith("Statement: the ", StringComparison.OrdinalIgnoreCase) &&
                    line.IndexOf("First Captain program", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    CoopStatementLines.Clear();
                    CoopStatementLines.Add(line);
                    consumedCoopCredit = true;
                    mutated = true;
                }
                else if (line.Equals("You hold no charter.", StringComparison.OrdinalIgnoreCase))
                {
                    CoopStatementLines.Clear();
                    CoopStatementLines.Add(line);
                    consumedCoopCredit = true;
                    mutated = true;
                }
                else if (CoopStatementLines.Count > 0 &&
                         (line.StartsWith("Terms: stake ", StringComparison.OrdinalIgnoreCase) ||
                          line.StartsWith("Sales:", StringComparison.OrdinalIgnoreCase) ||
                          line.StartsWith("Cash:", StringComparison.OrdinalIgnoreCase) ||
                          line.StartsWith("Charter:", StringComparison.OrdinalIgnoreCase)))
                {
                    if (CoopStatementLines.Count < 8)
                        CoopStatementLines.Add(line);
                    consumedCoopCredit = true;
                    mutated = true;
                }

                bool isCreditLine =
                    line.StartsWith("Credit:", StringComparison.OrdinalIgnoreCase) ||
                    line.Equals("No credit account is open in your name.", StringComparison.OrdinalIgnoreCase);
                bool isLicenseLine =
                    line.StartsWith("You hold no prospecting license.", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Your prospecting license from the ", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Your license lapsed at ", StringComparison.OrdinalIgnoreCase) ||
                    line.IndexOf("has suspended your prospecting license", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("licenses you to prospect at its sites", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("extends your license", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isCreditLine || isLicenseLine)
                {
                    AccountStandingLines.RemoveAll(existing =>
                        (isCreditLine && (existing.StartsWith("Credit:", StringComparison.OrdinalIgnoreCase) ||
                                          existing.Equals("No credit account is open in your name.", StringComparison.OrdinalIgnoreCase))) ||
                        (isLicenseLine && (existing.StartsWith("You hold no prospecting license.", StringComparison.OrdinalIgnoreCase) ||
                                           existing.StartsWith("Your prospecting license from the ", StringComparison.OrdinalIgnoreCase) ||
                                           existing.StartsWith("Your license lapsed at ", StringComparison.OrdinalIgnoreCase) ||
                                           existing.IndexOf("has suspended your prospecting license", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           existing.IndexOf("licenses you to prospect at its sites", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           existing.IndexOf("extends your license", StringComparison.OrdinalIgnoreCase) >= 0)));
                    AccountStandingLines.Add(line);
                    consumedCoopCredit = true;
                    mutated = true;
                }
            }

            bool isConditionLine =
                line.StartsWith("Crew:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("You are under treatment at ", StringComparison.OrdinalIgnoreCase) ||
                line.Equals("Your treatment is done: you are fit again.", StringComparison.OrdinalIgnoreCase) ||
                line.IndexOf("cannot bring you home: you are stranded on ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("for now: you are incapacitated.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.StartsWith("Extraction requested. A recovery service will lift you to ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("The recovery service sets you down at ", StringComparison.OrdinalIgnoreCase);
            if (isConditionLine)
            {
                PilotConditionLines.Clear();
                PilotConditionLines.Add(line);
                mutated = true;
            }

            if (allowMiningClaims)
            {
                bool isOrbitalPingLine = false;
                Match pingHeadM = OrbitalPingHeaderRegex.Match(line);
                if (pingHeadM.Success)
                {
                    OrbitalAssayClusterName = pingHeadM.Groups[1].Value.Trim();
                    OrbitalAssayZone = pingHeadM.Groups[2].Value.Trim();
                    OrbitalRockAssays.Clear();
                    isOrbitalPingLine = true;
                    consumedMiningClaims = true;
                    mutated = true;
                }
                else
                {
                    Match pingRockM = OrbitalPingRockRegex.Match(line);
                    if (pingRockM.Success)
                    {
                        string rId = pingRockM.Groups[1].Value.Trim().ToUpperInvariant();
                        string rAlias = pingRockM.Groups[2].Value.Trim();
                        string rSpec = pingRockM.Groups[3].Value.Trim().ToUpperInvariant();
                        int rRange = ParseIntSafe(pingRockM.Groups[4].Value, 0);
                        float rSpeed = ParseFloatSafe(pingRockM.Groups[5].Value, 0f);
                        string rResRaw = pingRockM.Groups[6].Value;
                        string rTenureRaw = pingRockM.Groups[7].Value.Trim().TrimEnd('.');
                        var reserves = new List<OrbitalRockReserveEntry>();
                        foreach (Match rm in OrbitalReserveEntryRegex.Matches(rResRaw))
                        {
                            string goodSlug = rm.Groups[1].Value.Trim().ToLowerInvariant();
                            int tonnes = ParseIntSafe(rm.Groups[2].Value, 0);
                            int sv = rm.Groups[3].Success ? ParseIntSafe(rm.Groups[3].Value, 0) : 0;
                            if (!string.IsNullOrEmpty(goodSlug))
                            {
                                reserves.Add(new OrbitalRockReserveEntry
                                {
                                    GoodId = goodSlug,
                                    Tonnes = tonnes,
                                    SpecificVolumeLPerT = sv
                                });
                            }
                        }
                        OrbitalRockTenureKind tenureKind = ClassifyOrbitalRockTenure(rTenureRaw, out string tenureLabel);
                        OrbitalRockAssays[rId] = new OrbitalRockAssayRecord
                        {
                            RockId = rId,
                            Alias = rAlias,
                            SpectralCode = rSpec,
                            RangeM = rRange,
                            RelSpeedMps = rSpeed,
                            Reserves = reserves,
                            TenureKind = tenureKind,
                            TenureLabel = tenureLabel,
                            TenureRaw = rTenureRaw
                        };
                        isOrbitalPingLine = true;
                        consumedMiningClaims = true;
                        mutated = true;
                    }
                    else
                    {
                        Match statusM = OrbitalMineStatusRegex.Match(line);
                        if (statusM.Success)
                        {
                            string matchedRaw = statusM.Groups[3].Value.Trim();
                            string matchedId = string.Empty;
                            if (matchedRaw.StartsWith("Block ", StringComparison.OrdinalIgnoreCase) && matchedRaw.Length >= 7)
                                matchedId = matchedRaw.Substring(6, 1).ToUpperInvariant();
                            string laserRaw = statusM.Groups[4].Value.Trim();
                            bool laserActive = !laserRaw.Equals("idle", StringComparison.OrdinalIgnoreCase);
                            string laserRock = string.Empty;
                            string laserFamily = string.Empty;
                            int laserYield = 0;
                            if (laserActive)
                            {
                                Match lm2 = OrbitalMineStatusLaserRegex.Match(laserRaw);
                                if (lm2.Success)
                                {
                                    laserRock = lm2.Groups[1].Value.Trim().ToUpperInvariant();
                                    laserFamily = lm2.Groups[2].Value.Trim().ToLowerInvariant();
                                    laserYield = ParseIntSafe(lm2.Groups[3].Value, 0);
                                }
                            }
                            OrbitalMiningStatus = new OrbitalMiningStatusSnapshot
                            {
                                Active = true,
                                ClusterName = statusM.Groups[1].Value.Trim(),
                                ClusterId = statusM.Groups[2].Value.Trim().ToLowerInvariant(),
                                MatchedRock = matchedId,
                                LaserActive = laserActive,
                                LaserRock = laserRock,
                                LaserFamily = laserFamily,
                                LaserYieldTonnes = laserYield,
                                ActiveDrones = ParseIntSafe(statusM.Groups[5].Value, 0),
                                MaxDrones = Mathf.Max(1, ParseIntSafe(statusM.Groups[6].Value, 4)),
                                FrontierBloomHeat = ParseIntSafe(statusM.Groups[7].Value, 0),
                                HoldUsedTonnes = ParseIntSafe(statusM.Groups[8].Value, 0),
                                HoldCapTonnes = ParseIntSafe(statusM.Groups[9].Value, 0)
                            };
                            isOrbitalPingLine = true;
                            consumedMiningClaims = true;
                            mutated = true;
                        }
                        else if (line.StartsWith("Mining status aboard ", StringComparison.OrdinalIgnoreCase) &&
                                 line.IndexOf("not in an orbital cluster", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            OrbitalMiningStatus = default;
                            OrbitalRockAssays.Clear();
                            OrbitalAssayClusterName = string.Empty;
                            OrbitalAssayZone = string.Empty;
                            isOrbitalPingLine = true;
                            consumedMiningClaims = true;
                            mutated = true;
                        }
                    }
                }

                bool isOwnClaimReset =
                    line.StartsWith("Your claims (", StringComparison.OrdinalIgnoreCase) ||
                    line.Equals("You hold no claims.", StringComparison.OrdinalIgnoreCase);
                bool isRegReset =
                    line.StartsWith("The ", StringComparison.OrdinalIgnoreCase) &&
                    line.IndexOf("'s claims at ", StringComparison.OrdinalIgnoreCase) > 0;
                bool isClaimBody = !isOrbitalPingLine && (
                    (line.IndexOf(" block ", StringComparison.OrdinalIgnoreCase) > 0 &&
                     line.IndexOf(": term to ", StringComparison.OrdinalIgnoreCase) > 0) ||
                    line.StartsWith("Block ", StringComparison.OrdinalIgnoreCase) ||
                    (line.IndexOf("open,", StringComparison.OrdinalIgnoreCase) > 0 && line.IndexOf("commons, unclaimed", StringComparison.OrdinalIgnoreCase) > 0) ||
                    line.Equals("No block is under claim.", StringComparison.OrdinalIgnoreCase));
                if (isOwnClaimReset)
                {
                    MiningClaimLines.RemoveAll(s =>
                        s.StartsWith("Your claims (", StringComparison.OrdinalIgnoreCase) ||
                        s.Equals("You hold no claims.", StringComparison.OrdinalIgnoreCase) ||
                        (s.IndexOf(" block ", StringComparison.OrdinalIgnoreCase) > 0 &&
                         s.IndexOf(": term to ", StringComparison.OrdinalIgnoreCase) > 0));
                    MiningClaimLines.Add(line);
                    consumedMiningClaims = true;
                    mutated = true;
                }
                else if (isRegReset)
                {
                    MiningClaimLines.RemoveAll(s =>
                        (s.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && s.IndexOf("'s claims at ", StringComparison.OrdinalIgnoreCase) > 0) ||
                        s.StartsWith("Block ", StringComparison.OrdinalIgnoreCase) ||
                        s.IndexOf("commons, unclaimed", StringComparison.OrdinalIgnoreCase) > 0 ||
                        s.Equals("No block is under claim.", StringComparison.OrdinalIgnoreCase));
                    MiningClaimLines.Add(line);
                    consumedMiningClaims = true;
                    mutated = true;
                }
                else if (isClaimBody)
                {
                    if (MiningClaimLines.Count >= 48) MiningClaimLines.RemoveAt(0);
                    MiningClaimLines.Add(line);
                    consumedMiningClaims = true;
                    mutated = true;
                }
            }

            if (mutated)
                OnStateChanged?.Invoke();

            return mutated;
        }

        private static OrbitalRockTenureKind ClassifyOrbitalRockTenure(string raw, out string label)
        {
            string s = (raw ?? string.Empty).Trim();
            if (s.StartsWith("commons", StringComparison.OrdinalIgnoreCase))
            {
                label = "COMMONS";
                return OrbitalRockTenureKind.Commons;
            }
            if (s.StartsWith("your claim", StringComparison.OrdinalIgnoreCase))
            {
                label = "YOUR CLAIM";
                return OrbitalRockTenureKind.Yours;
            }
            if (s.StartsWith("held by ", StringComparison.OrdinalIgnoreCase))
            {
                string holder = s.Substring("held by ".Length).Trim();
                label = string.IsNullOrEmpty(holder) ? "HELD" : $"HELD: {holder}";
                return OrbitalRockTenureKind.Held;
            }
            if (s.StartsWith("open", StringComparison.OrdinalIgnoreCase))
            {
                label = "OPEN";
                return OrbitalRockTenureKind.Open;
            }
            label = string.IsNullOrEmpty(s) ? string.Empty : s.ToUpperInvariant();
            return OrbitalRockTenureKind.Unknown;
        }

        public bool TryGetOrbitalRockAssay(string rockId, out OrbitalRockAssayRecord assay)
        {
            assay = null;
            if (string.IsNullOrWhiteSpace(rockId)) return false;
            return OrbitalRockAssays.TryGetValue(rockId.Trim().ToUpperInvariant(), out assay);
        }

        public long EvaluateOrbitalRockReserveValueMinor(OrbitalRockAssayRecord assay)
        {
            if (assay == null || assay.Reserves == null || assay.Reserves.Count == 0)
                return 0;
            long totalMinor = 0;
            for (int i = 0; i < assay.Reserves.Count; i++)
            {
                var r = assay.Reserves[i];
                if (r.Tonnes <= 0 || string.IsNullOrEmpty(r.GoodId)) continue;
                if (TryGetBestBulletinBid(r.GoodId, out var q, qty: r.Tonnes))
                    totalMinor += new PricedUnits(q.BestBidMinor.Value, q.BidQuantity).Worth(r.Tonnes);
            }
            return totalMinor;
        }

        private static string ShortOreReserveLabel(string goodId)
        {
            switch ((goodId ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "ice_ore": return "Ice";
                case "carbon_ore": return "Carbon";
                case "metal_ore": return "Metal";
                case "strategic_ore": return "Strategic";
                default: return goodId ?? string.Empty;
            }
        }

        public string FormatOrbitalRockAssayCompact(OrbitalRockAssayRecord assay)
        {
            if (assay == null) return string.Empty;
            var sb = new System.Text.StringBuilder(96);
            if (assay.Reserves != null && assay.Reserves.Count > 0)
            {
                for (int i = 0; i < assay.Reserves.Count; i++)
                {
                    if (i > 0) sb.Append(" + ");
                    sb.Append(assay.Reserves[i].Tonnes);
                    sb.Append("t ");
                    sb.Append(ShortOreReserveLabel(assay.Reserves[i].GoodId));
                }
                long valMinor = EvaluateOrbitalRockReserveValueMinor(assay);
                if (valMinor > 0)
                {
                    sb.Append(" (~");
                    sb.Append(Math.Round(valMinor / 100.0).ToString("0", CultureInfo.InvariantCulture));
                    sb.Append("cr)");
                }
            }
            if (!string.IsNullOrEmpty(assay.TenureLabel))
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(assay.TenureLabel);
            }
            return sb.ToString();
        }

        public string FormatOrbitalAssaySummary()
        {
            var sb = new System.Text.StringBuilder(192);
            if (!string.IsNullOrEmpty(OrbitalAssayClusterName))
            {
                sb.Append(OrbitalAssayClusterName);
                if (!string.IsNullOrEmpty(OrbitalAssayZone))
                    sb.Append($" ({OrbitalAssayZone})");
            }
            if (OrbitalRockAssays.Count > 0)
            {
                var keys = new List<string>(OrbitalRockAssays.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < keys.Count; i++)
                {
                    var rec = OrbitalRockAssays[keys[i]];
                    if (sb.Length > 0) sb.Append(" | ");
                    sb.Append($"Block {rec.RockId} [{rec.SpectralCode}]: {FormatOrbitalRockAssayCompact(rec)}");
                }
            }
            if (OrbitalMiningStatus.Active && OrbitalMiningStatus.FrontierBloomHeat > 0)
            {
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append($"Bloom Heat: {OrbitalMiningStatus.FrontierBloomHeat}");
            }
            return sb.ToString();
        }

        public struct OrbitalClusterAssayRankEntry
        {
            public string RockId;
            public string SpectralCode;
            public int TotalReserveTonnes;
            public long EstValueMinor;
            public int RangeM;
            public OrbitalRockTenureKind TenureKind;
            public string TenureLabel;
            public bool IsDepleted;
            public bool IsBloomRisk;
        }

        /// <summary>
        /// Review B-92: Clears cached `+mine/ping` rock assays and `+mine/status` when the ship
        /// switches to a different orbital asteroid cluster or leaves a cluster.
        /// </summary>
        public void ReconcileOrbitalCluster(string clusterId, bool inCluster)
        {
            string nextId = (clusterId ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(nextId))
            {
                string statusCluster = (OrbitalMiningStatus.Active ? OrbitalMiningStatus.ClusterId : string.Empty ?? string.Empty).Trim().ToLowerInvariant();
                string nameSlug = !string.IsNullOrWhiteSpace(OrbitalAssayClusterName)
                    ? Regex.Replace(OrbitalAssayClusterName.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_')
                    : string.Empty;
                bool changed =
                    (!string.IsNullOrEmpty(OrbitalAssayClusterId) && !string.Equals(OrbitalAssayClusterId, nextId, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(statusCluster) && !string.Equals(statusCluster, nextId, StringComparison.OrdinalIgnoreCase)) ||
                    (string.IsNullOrEmpty(OrbitalAssayClusterId) &&
                     string.IsNullOrEmpty(statusCluster) &&
                     !string.IsNullOrEmpty(nameSlug) &&
                     !string.Equals(nameSlug, nextId, StringComparison.OrdinalIgnoreCase) &&
                     !nextId.StartsWith(nameSlug, StringComparison.OrdinalIgnoreCase) &&
                     !nameSlug.StartsWith(nextId, StringComparison.OrdinalIgnoreCase));
                if (changed)
                {
                    OrbitalAssayClusterName = string.Empty;
                    OrbitalAssayZone = string.Empty;
                    OrbitalRockAssays.Clear();
                    OrbitalMiningStatus = default;
                    OnStateChanged?.Invoke();
                }
                OrbitalAssayClusterId = nextId;
            }
            else if (!inCluster && !string.IsNullOrEmpty(OrbitalAssayClusterId))
            {
                OrbitalAssayClusterId = string.Empty;
                OrbitalAssayClusterName = string.Empty;
                OrbitalAssayZone = string.Empty;
                OrbitalRockAssays.Clear();
                OrbitalMiningStatus = default;
                OnStateChanged?.Invoke();
            }
        }

        /// <summary>
        /// Review B-93: Server adds +18 Frontier bloom heat on ANY Frontier-zone rock whose tenure
        /// is neither Commons nor Yours (including Open, Held, and Unknown), plus any Held rock.
        /// </summary>
        public static bool IsOrbitalRockBloomRisk(string zone, OrbitalRockTenureKind tenureKind)
        {
            if (tenureKind == OrbitalRockTenureKind.Held)
                return true;
            if (!string.IsNullOrWhiteSpace(zone) &&
                string.Equals(zone.Trim(), "frontier", StringComparison.OrdinalIgnoreCase))
            {
                return tenureKind != OrbitalRockTenureKind.Commons &&
                       tenureKind != OrbitalRockTenureKind.Yours;
            }
            return false;
        }

        /// <summary>
        /// Wave ND: Ranks all live `+mine/ping` assayed rocks across the cluster by non-depleted
        /// status first, then safe/non-bloom-risk tenure (avoiding +18 Frontier Bloom Heat),
        /// then highest live Daily Bulletin reserve valuation, then reserve tonnage, then proximity.
        /// </summary>
        public List<OrbitalClusterAssayRankEntry> RankOrbitalClusterAssays()
        {
            var ranked = new List<OrbitalClusterAssayRankEntry>(OrbitalRockAssays.Count);
            foreach (var kv in OrbitalRockAssays)
            {
                var rec = kv.Value;
                if (rec == null || string.IsNullOrWhiteSpace(rec.RockId)) continue;
                int totalT = rec.TotalReserveTonnes;
                long valMinor = EvaluateOrbitalRockReserveValueMinor(rec);
                ranked.Add(new OrbitalClusterAssayRankEntry
                {
                    RockId = rec.RockId.Trim().ToUpperInvariant(),
                    SpectralCode = rec.SpectralCode ?? string.Empty,
                    TotalReserveTonnes = totalT,
                    EstValueMinor = valMinor,
                    RangeM = rec.RangeM,
                    TenureKind = rec.TenureKind,
                    TenureLabel = rec.TenureLabel ?? string.Empty,
                    IsDepleted = totalT <= 0,
                    IsBloomRisk = IsOrbitalRockBloomRisk(OrbitalAssayZone, rec.TenureKind)
                });
            }
            ranked.Sort((a, b) =>
            {
                if (a.IsDepleted != b.IsDepleted) return a.IsDepleted ? 1 : -1;
                if (a.IsBloomRisk != b.IsBloomRisk) return a.IsBloomRisk ? 1 : -1;
                int vc = b.EstValueMinor.CompareTo(a.EstValueMinor);
                if (vc != 0) return vc;
                int tc = b.TotalReserveTonnes.CompareTo(a.TotalReserveTonnes);
                if (tc != 0) return tc;
                int rc = a.RangeM.CompareTo(b.RangeM);
                if (rc != 0) return rc;
                return string.Compare(a.RockId, b.RockId, StringComparison.OrdinalIgnoreCase);
            });
            return ranked;
        }

        public bool TryPickBestAssayedRock(out OrbitalClusterAssayRankEntry best)
        {
            best = default;
            var ranked = RankOrbitalClusterAssays();
            for (int i = 0; i < ranked.Count; i++)
            {
                if (!ranked[i].IsDepleted)
                {
                    best = ranked[i];
                    return true;
                }
            }
            return false;
        }

        private static decimal ParseDecimalMoney(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0m;
            var cleaned = Regex.Replace(raw, @"[^\d.]", "");
            return decimal.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d) ? d : 0m;
        }

        private static int ParseIntSafe(string s, int fallback) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        private static float ParseFloatSafe(string s, float fallback) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }
}
