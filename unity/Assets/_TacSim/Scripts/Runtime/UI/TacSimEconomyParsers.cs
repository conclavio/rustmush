using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    public sealed class ParsedDebtCard
    {
        public string Id = string.Empty;
        public string AmountText = string.Empty;
        public string Creditor = string.Empty;
        public bool IsDelinquent;
        public PortGateButton Pay;
        public string PayCommand = string.Empty;
    }

    /// <summary>The charter as the sales from its hold reckon with it: `TacSimTreasury.StatementOf` reads it from `port.finance`.</summary>
    public sealed class ParsedCoopStatement
    {
        /// <summary>False while there is no charter to reckon with, or none was read.</summary>
        public bool HasStatement;
        public int SharePermille;
        public string CharterStatus = "none"; // in_force | bought_out | buyout_pending | ended | none
        public int ProgressPct;
        public long ShortfallMinor;
    }

    public sealed class ParsedPersonalListingCard
    {
        public string ListingId = string.Empty;
        public bool IsBid;
        /// <summary>One that has run out or is sold stays until its goods are out of it.</summary>
        public bool IsOpen;
        /// <summary>How long it stands, or why it does not.</summary>
        public string Standing = string.Empty;
        public string GoodCode = string.Empty;
        public string ItemName = string.Empty;
        public long? Quantity;
        public long? UnitPriceMinor;
        public string UnitPriceText = string.Empty;
        public string Venue = string.Empty;
        public string PortName = string.Empty;
        public PortGateButton Withdraw;
        public string WithdrawCommand = string.Empty;
        public string InspectCommand = string.Empty;
        public bool IsPrivate;
        public string OrgLabel = string.Empty;
    }

    public sealed class ParsedOpenQuoteCard
    {
        public string QuoteId = string.Empty;
        public string Summary = string.Empty;
        public string StateText = string.Empty;
        public bool IsOpen;
        public int Quantity;
        /// <summary>Null when the server did not say how much.</summary>
        public long? TotalMinor;
        public string AcceptCommand = string.Empty;
    }

    /// <summary>A sale of the player's into a bid, whose goods are still to be handed over.</summary>
    public sealed class ParsedSaleCard
    {
        public string SaleId = string.Empty;
        public string Summary = string.Empty;
        public PortGateButton AskAgain;
        public string AskAgainCommand = string.Empty;
    }

    public sealed class ParsedPersonalMarketDesk
    {
        public List<ParsedPersonalListingCard> Listings = new List<ParsedPersonalListingCard>();
        public List<ParsedOpenQuoteCard> Quotes = new List<ParsedOpenQuoteCard>();
        public List<ParsedSaleCard> Sales = new List<ParsedSaleCard>();
    }
    /// <summary>
    /// Wave B (P0): Deterministic parsers turning `+market/jobs`, `+sortie/crew`, `+works` and `+yard`
    /// server replies into structured interactive cards with direct 1-click actions.
    /// </summary>
    public static partial class TacSimEconomyParsers
    {
        private static readonly Regex RxValidPersonalPostTarget = new Regex(
            @"^(?:(?:lot#)?[0-9a-f]{16}|#\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxValidLotId = new Regex(
            @"^(?:lot#)?[0-9a-f]{16}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static readonly int MaxBayRigSlots = Ref.Constant("max_rig_slots");
        public static readonly int MaxAwaitRigIcHours = Ref.Constant("max_await_rig_ic_hours");

        /// <summary>
        /// Review B-58: Server `+market/post` accepts only a 16-hex lot ID (with optional `lot#`)
        /// or a titled `#object` ref (`crates/mush-market/src/commands.rs:1255-1273`).
        /// </summary>
        public static bool IsValidPersonalPostTarget(string targetLotOrHull)
        {
            string clean = (targetLotOrHull ?? string.Empty).Trim();
            return !string.IsNullOrEmpty(clean) && RxValidPersonalPostTarget.IsMatch(clean);
        }

        /// <summary>
        /// An option's value as the one word that the server reads: empty when the box is empty, and null
        /// when it holds more than one. A command is never sent without an option the player filled in.
        /// </summary>
        public static string OptionWord(string raw)
        {
            string clean = (raw ?? string.Empty).Trim();
            for (int i = 0; i < clean.Length; i++)
            {
                if (char.IsWhiteSpace(clean[i])) return null;
            }
            return clean;
        }

        /// <summary>Why no command can be built from a box, or empty when one can.</summary>
        public static string OptionWordProblem(string label, string value, string whatToType) =>
            OptionWord(value) == null ? $"{label} takes one word: {whatToType}." : string.Empty;

        public const string OrgWordHint = "the organization's alias or its #id";
        public const string PlayerWordHint = "the player's name or their #id";
        public const string VenueWordHint = "the port's id, such as stickney";

        /// <summary>
        /// The price of one unit in whole minor units, as the command sends it. Every total is made of this, for the server
        /// multiplies the price that it was sent. Zero when there is no price, or less than half a minor unit.
        /// </summary>
        public static long UnitPriceMinor(decimal priceCredits) =>
            priceCredits <= 0m || priceCredits > MostMinor / 100L ? 0L : (long)Math.Round(priceCredits * 100m, MidpointRounding.AwayFromZero);

        /// <summary>What so many units cost at the price that goes out. 0 when that is more than can be reckoned with.</summary>
        public static long TotalMinor(long quantity, decimal priceCredits)
        {
            long unit = UnitPriceMinor(priceCredits);
            return unit <= 0L || quantity <= 0L || quantity > MostMinor / unit ? 0L : quantity * unit;
        }

        /// <summary>A thousandth of what a long holds, because a fee is reckoned in thousandths of the price.</summary>
        private const long MostMinor = long.MaxValue / 1000L;

        public static string FormatPersonalPostCommand(
            string targetLotOrHull,
            decimal priceCredits,
            int days = 0,
            string privateTo = null,
            string asOrg = null,
            string marketVenue = null)
        {
            string cleanTarget = (targetLotOrHull ?? string.Empty).Trim();
            long minor = UnitPriceMinor(priceCredits);
            if (!IsValidPersonalPostTarget(cleanTarget) || minor <= 0L) return string.Empty;
            var sb = new System.Text.StringBuilder(96);
            sb.Append("+market/post ").Append(cleanTarget).Append(" price=").Append(minor);
            if (days > 0) sb.Append(" days=").Append(days);
            string cleanTo = OptionWord(privateTo);
            string cleanOrg = OptionWord(asOrg);
            string cleanVenue = OptionWord(marketVenue);
            if (cleanTo == null || cleanOrg == null || cleanVenue == null) return string.Empty;
            if (!string.IsNullOrEmpty(cleanTo)) sb.Append(" to=").Append(cleanTo);
            if (!string.IsNullOrEmpty(cleanOrg)) sb.Append(" as=").Append(cleanOrg);
            if (!string.IsNullOrEmpty(cleanVenue)) sb.Append(" market=").Append(cleanVenue.ToLowerInvariant());
            return sb.ToString();
        }

        /// <summary>
        /// Wave NX: Formats `+market/bid tacsim:&lt;good&gt; qty=&lt;n&gt; price=&lt;minor&gt; into=&lt;vault&gt;`
        /// (`crates/mush-market/src/commands.rs:1402-1466`). Note: server rejects `as=&lt;org&gt;` on bids.
        /// </summary>
        public static string FormatPersonalBidCommand(
            string goodSlug,
            int quantity,
            decimal priceCredits,
            ulong intoVaultId,
            int days = 0,
            string privateTo = null,
            string marketVenue = null)
        {
            string cleanGood = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (cleanGood.StartsWith("tacsim:", StringComparison.Ordinal)) cleanGood = cleanGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(cleanGood) || !Regex.IsMatch(cleanGood, @"^[a-z0-9_]+$")) return string.Empty;
            long minor = UnitPriceMinor(priceCredits);
            if (TotalMinor(quantity, priceCredits) <= 0L || intoVaultId == 0UL) return string.Empty;
            var sb = new System.Text.StringBuilder(96);
            sb.Append("+market/bid tacsim:").Append(cleanGood)
              .Append(" qty=").Append(quantity)
              .Append(" price=").Append(minor)
              .Append(" into=").Append(intoVaultId);
            if (days > 0) sb.Append(" days=").Append(days);
            string cleanTo = OptionWord(privateTo);
            string cleanVenue = OptionWord(marketVenue);
            if (cleanTo == null || cleanVenue == null) return string.Empty;
            if (!string.IsNullOrEmpty(cleanTo)) sb.Append(" to=").Append(cleanTo);
            if (!string.IsNullOrEmpty(cleanVenue)) sb.Append(" market=").Append(cleanVenue.ToLowerInvariant());
            return sb.ToString();
        }

        public static string NormalizeLotIdToken(string lotId)
        {
            string clean = (lotId ?? string.Empty).Trim();
            if (!RxValidLotId.IsMatch(clean)) return string.Empty;
            string low = clean.ToLowerInvariant();
            if (low.StartsWith("lot#", StringComparison.Ordinal)) return low;
            return "lot#" + low;
        }

        public static string FormatInvLotInspectCommand(string lotId)
        {
            string norm = NormalizeLotIdToken(lotId);
            return string.IsNullOrEmpty(norm) ? string.Empty : $"@inv/lot {norm}";
        }

        public static string FormatInvCrystallizeCommand(ulong vaultId, string goodSlug, int quantity, int grade = 0)
        {
            if (vaultId == 0UL || quantity < 1) return string.Empty;
            string cleanGood = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (cleanGood.StartsWith("tacsim:", StringComparison.Ordinal)) cleanGood = cleanGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(cleanGood) || !Regex.IsMatch(cleanGood, @"^[a-z0-9_]+$")) return string.Empty;
            int g = Math.Max(0, Math.Min(100, grade));
            return g > 0
                ? $"@inv/crystallize {vaultId}/{cleanGood}={quantity}/{g}"
                : $"@inv/crystallize {vaultId}/{cleanGood}={quantity}";
        }

        public static string FormatMarketQuoteCommand(ulong listingId, int quantity = 0, bool remote = false)
        {
            if (listingId == 0UL) return string.Empty;
            string head = quantity > 0 ? $"+market/quote {listingId}={quantity}" : $"+market/quote {listingId}";
            return remote ? head + " remote" : head;
        }

        public static readonly int MinDepartThrottlePermille = Ref.Constant("min_throttle_permille");
        public static readonly int MaxDepartThrottlePermille = Ref.Constant("max_throttle_permille");

        public static readonly string[] EscortFieldSites = new List<string>(Ref.SiteIds).ToArray();

        private static readonly Regex RxDepartRelWindow = new Regex(
            @"^\+([1-9]\d*)([hm])$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartDailyClock = new Regex(
            @"^daily\s+(\d{2}):(\d{2})$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartClock = new Regex(
            @"^(\d{2}):(\d{2})$",
            RegexOptions.Compiled);

        public static long ComputeDeclaredHaulBondMinor(int valueCredits)
        {
            if (valueCredits <= 0) return 0L;
            return (long)Math.Round(valueCredits * 100.0 * 0.25, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Wave OD: Formats `+haul/post &lt;qty&gt; &lt;good&gt; to=&lt;port&gt; fee=&lt;cr&gt; [value=&lt;cr&gt;] [as=&lt;org&gt; [into=&lt;org&gt;]] [go]`.
        /// </summary>
        public static string FormatHaulPostCommand(
            int qty,
            string goodCode,
            string destPort,
            int feeCredits,
            bool commit = true,
            int valueCredits = 0,
            string asOrg = null,
            string intoOrg = null)
        {
            int q = Math.Max(1, qty);
            string g = string.IsNullOrWhiteSpace(goodCode) ? "volatiles" : goodCode.Trim();
            string p = string.IsNullOrWhiteSpace(destPort) ? "stickney" : destPort.Trim();
            int f = Math.Max(1, feeCredits);
            var sb = new System.Text.StringBuilder(96);
            sb.Append("+haul/post ").Append(q).Append(' ').Append(g).Append(" to=").Append(p).Append(" fee=").Append(f);
            if (valueCredits > 0)
                sb.Append(" value=").Append(valueCredits);
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            if (org.Length > 0)
            {
                sb.Append(" as=").Append(org);
                string into = OptionWord(intoOrg);
                if (into == null) return string.Empty;
                if (!string.IsNullOrEmpty(into))
                    sb.Append(" into=").Append(into);
            }
            if (commit) sb.Append(" go");
            return sb.ToString();
        }

        /// <summary>
        /// Wave OD: Formats `+haul/accept #&lt;job&gt; [as=&lt;org&gt;] [go]`.
        /// </summary>
        public static string FormatHaulAcceptCommand(string jobId, bool commit = true, string asOrg = null)
        {
            string digits = (jobId ?? string.Empty).Trim().TrimStart('#');
            if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || id <= 0)
                return string.Empty;
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            string orgTok = string.IsNullOrEmpty(org) ? string.Empty : $" as={org}";
            return commit ? $"+haul/accept #{id}{orgTok} go" : $"+haul/accept #{id}{orgTok}";
        }

        /// <summary>
        /// Wave OD: Formats all 3 server-verified `+escort/post` modes (`passage`, `field`, `haul`).
        /// </summary>
        public static string FormatEscortPostByModeCommand(
            string mode,
            string hullDbref,
            string destPort,
            string fieldSite,
            string haulJobId,
            int feeCredits,
            bool commit = true,
            string asOrg = null)
        {
            if (feeCredits <= 0) return string.Empty;
            string m = (mode ?? "passage").Trim().ToLowerInvariant();
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            string orgTok = string.IsNullOrEmpty(org) ? string.Empty : $" as={org}";
            string goTok = commit ? " go" : string.Empty;

            if (m == "haul")
            {
                string digits = (haulJobId ?? string.Empty).Trim().TrimStart('#');
                if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || id <= 0)
                    return string.Empty;
                return $"+escort/post haul=#{id} fee={feeCredits}{orgTok}{goTok}";
            }

            string h = (hullDbref ?? string.Empty).Trim();
            if (!Regex.IsMatch(h, @"^#\d+$")) return string.Empty;

            if (m == "field")
            {
                string site = OptionWord(fieldSite)?.ToLowerInvariant();
                if (string.IsNullOrEmpty(site)) return string.Empty;
                return $"+escort/post {h} field={site} fee={feeCredits}{orgTok}{goTok}";
            }

            string p = string.IsNullOrWhiteSpace(destPort) ? "stickney" : destPort.Trim();
            return $"+escort/post {h} to={p} fee={feeCredits}{orgTok}{goTok}";
        }

        /// <summary>
        /// Wave OD: Formats `+escort/accept #&lt;job&gt; with=#&lt;hull&gt; [as=&lt;org&gt;] [go]`.
        /// </summary>
        public static string FormatEscortAcceptCommand(string jobId, string hullDbref, bool commit = true, string asOrg = null)
        {
            string digits = (jobId ?? string.Empty).Trim().TrimStart('#');
            if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || id <= 0)
                return string.Empty;
            string h = (hullDbref ?? string.Empty).Trim();
            if (!Regex.IsMatch(h, @"^#\d+$")) return string.Empty;
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            string orgTok = string.IsNullOrEmpty(org) ? string.Empty : $" as={org}";
            return commit
                ? $"+escort/accept #{id} with={h}{orgTok} go"
                : $"+escort/accept #{id} with={h}{orgTok}";
        }

        public static bool TryNormalizeDepartAtToken(string raw, out string normalized)
        {
            normalized = string.Empty;
            string s = Regex.Replace((raw ?? string.Empty).Trim().ToLowerInvariant(), @"\s+", " ");
            if (string.IsNullOrEmpty(s) || s == "now") return true;
            var mRel = RxDepartRelWindow.Match(s);
            if (mRel.Success)
            {
                if (!int.TryParse(mRel.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
                string unit = mRel.Groups[2].Value;
                // The server takes a week.
                if ((unit == "h" && n >= 1 && n <= 168) || (unit == "m" && n >= 1 && n <= 10_080))
                {
                    normalized = $"+{n}{unit}";
                    return true;
                }
                return false;
            }
            var mDaily = RxDepartDailyClock.Match(s);
            if (mDaily.Success)
            {
                int hh = int.Parse(mDaily.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int mm = int.Parse(mDaily.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (hh <= 23 && mm <= 59)
                {
                    normalized = $"daily {mDaily.Groups[1].Value}:{mDaily.Groups[2].Value}";
                    return true;
                }
                return false;
            }
            var mClock = RxDepartClock.Match(s);
            if (mClock.Success)
            {
                int hh = int.Parse(mClock.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int mm = int.Parse(mClock.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (hh <= 23 && mm <= 59)
                {
                    normalized = $"{mClock.Groups[1].Value}:{mClock.Groups[2].Value}";
                    return true;
                }
                return false;
            }
            return false;
        }

        public static bool TryNormalizeDepartUntilToken(string raw, out string normalized)
        {
            normalized = string.Empty;
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return true;
            var mRel = RxDepartRelWindow.Match(s);
            if (!mRel.Success) return false;
            if (!int.TryParse(mRel.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
            string unit = mRel.Groups[2].Value;
            if ((unit == "h" && n >= 1 && n <= 24) || (unit == "m" && n >= 1 && n <= 1440))
            {
                normalized = $"+{n}{unit}";
                return true;
            }
            return false;
        }

        /// <summary>The most units of one order, and the most credits for a unit that a price limit can name (`crates/tacsim/src/port/orders.rs`).</summary>
        internal const int MaxOrderAmount = 100_000, MaxOrderLimit = 1_000_000;

        /// <summary>The whole number that a player typed, from 1 to <paramref name="most"/>, or null. The server takes no sign, no space and no zero before it.</summary>
        internal static int? WholeOf(string typed, int most)
        {
            if (string.IsNullOrEmpty(typed) || typed.Length > 9 || typed[0] == '0') return null;
            foreach (char sign in typed) if (sign < '0' || sign > '9') return null;
            int number = int.Parse(typed, NumberStyles.None, CultureInfo.InvariantCulture);
            return number <= most ? number : (int?)null;
        }

        /// <summary>
        /// Wave I / NT / OD: Formats a canonical `+ship/order` leg matching `crates/tacsim/src/port/orders.rs`
        /// (`buy`, `sell`, `depart` with `at=`/`until=`/`via=`/`throttle=`/`arrive=`/`fuel=`, `stop`, and `await tv`). Nothing for an order that
        /// the server would not take.
        /// </summary>
        public static string FormatSailingOrderLegCommand(
            string action,
            string goodSlug = null,
            int quantity = 1,
            string qtyMode = "count",
            int priceLimitMajor = 0,
            string shortPolicy = "partial",
            string destPortId = null,
            string via = null,
            int awaitRigSlot = 0,
            int awaitUntilIcHours = 0,
            string departAt = null,
            string departUntil = null,
            string arrive = null,
            int throttle = 1000,
            int? fuelT = null)
        {
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act == "stop") return "+ship/order stop";
            if (act == "await" || act == "await_tv")
            {
                string slotTok = (awaitRigSlot >= 1 && awaitRigSlot <= MaxBayRigSlots)
                    ? awaitRigSlot.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "all";
                string untilTok = awaitUntilIcHours > 0
                    ? $" until={Math.Min(awaitUntilIcHours, MaxAwaitRigIcHours).ToString(System.Globalization.CultureInfo.InvariantCulture)}h"
                    : string.Empty;
                return $"+ship/order await tv {slotTok}{untilTok}";
            }
            if (act == "depart")
            {
                string port = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(port)) return string.Empty;
                if (!TryNormalizeDepartAtToken(departAt, out string atTok)) return string.Empty;
                if (!TryNormalizeDepartUntilToken(departUntil, out string untilTok)) return string.Empty;
                if (throttle < MinDepartThrottlePermille || fuelT < 1) return string.Empty;
                // A departure of every day has no one hour of arrival.
                if (atTok.StartsWith("daily", StringComparison.Ordinal) && arrive?.IndexOf(':') > 0) return string.Empty;
                var dsb = new System.Text.StringBuilder(72);
                dsb.Append("+ship/order depart ").Append(port);
                if (!string.IsNullOrEmpty(atTok)) dsb.Append(" at=").Append(atTok);
                if (!string.IsNullOrEmpty(untilTok)) dsb.Append(" until=").Append(untilTok);
                if (!string.IsNullOrEmpty(via)) dsb.Append(" via=").Append(via);
                if (throttle < MaxDepartThrottlePermille) dsb.Append(" throttle=").Append(throttle.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(arrive)) dsb.Append(" arrive=").Append(arrive);
                if (fuelT.HasValue) dsb.Append(" fuel=").Append(fuelT.Value.ToString(CultureInfo.InvariantCulture));
                return dsb.ToString();
            }
            if (act != "buy" && act != "sell") return string.Empty;

            string good = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (good.StartsWith("tacsim:", StringComparison.Ordinal)) good = good.Substring(7);
            if (string.IsNullOrEmpty(good)) return string.Empty;

            string mode = (qtyMode ?? "count").Trim().ToLowerInvariant();
            bool isConsumable = good == "propellant" || good == "provisions";
            string qtyTok;
            if (act == "buy" && mode == "fill")
            {
                if (!isConsumable) return string.Empty;
                qtyTok = "fill";
            }
            else if (act == "sell" && mode == "all")
            {
                qtyTok = "all";
            }
            else
            {
                if (quantity <= 0 || quantity > MaxOrderAmount) return string.Empty;
                qtyTok = quantity.ToString(CultureInfo.InvariantCulture);
            }

            if (priceLimitMajor > MaxOrderLimit) return string.Empty;
            var sb = new System.Text.StringBuilder(64);
            sb.Append("+ship/order ").Append(act).Append(' ').Append(good).Append(' ').Append(qtyTok);
            if (priceLimitMajor > 0)
            {
                sb.Append(act == "buy" ? " max=" : " min=").Append(priceLimitMajor);
            }
            string sp = (shortPolicy ?? string.Empty).Trim().ToLowerInvariant();
            if (sp == "partial" || sp == "skip" || sp == "hold")
            {
                sb.Append(" short=").Append(sp);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Review B-64: Standing orders (`+ship/order`) refuse `GoodClass::Part` and `GoodClass::Kit`
        /// (`crates/tacsim/src/port/orders.rs:1256-1263`).
        /// </summary>
        public static bool IsStandingOrderEligibleGood(string goodSlug)
        {
            string good = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (good.StartsWith("tacsim:", StringComparison.Ordinal)) good = good.Substring(7);
            if (string.IsNullOrEmpty(good)) return false;
            if (good.StartsWith("tacsim.part.", StringComparison.Ordinal) ||
                good.StartsWith("part.", StringComparison.Ordinal) ||
                good.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal) ||
                good.StartsWith("hull_kit.", StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Wave I / Review B-64: Builds a full multi-leg trade loop (`[pre-depart] -> buy -> [refuel/stores] -> depart -> sell all`)
        /// from a Daily Bulletin Arbitrage plan with 5% buy ceiling &amp; 10% sell floor guards.
        /// </summary>
        /// <summary>
        /// The port that a new run must sail to before it can buy at <paramref name="buyPort"/>, or null when
        /// the orders already filed end there. A buy filed after them happens where they end, not where the
        /// ship is now.
        /// </summary>
        public static string DepartureToBuyPort(TacSimSailingPlan plan, string currentPort, string buyPort)
        {
            bool endsThere = string.Equals(
                TacSimTradeAndShipState.ResolveCanonicalVenuePortId(buyPort),
                plan != null ? plan.EndsAt(currentPort) : TacSimTradeAndShipState.ResolveCanonicalVenuePortId(currentPort),
                StringComparison.OrdinalIgnoreCase);
            return endsThere ? null : buyPort;
        }

        /// <summary>The same behind the filed plan and the new orders together.</summary>
        internal static string DepartureToBuyPort(TacSimPlanAhead ahead, string currentPort, string buyPort) =>
            string.Equals(TacSimTradeAndShipState.ResolveCanonicalVenuePortId(buyPort), ahead.EndsAfter(currentPort), StringComparison.OrdinalIgnoreCase) ? null : buyPort;

        /// <summary>The limit of a purchase of a run, in whole credits: 5% over the price of the bulletin, rounded up. 0 without a price.</summary>
        internal static int BuyLimitOf(long askUnitPriceMinor) => askUnitPriceMinor > 0 ? Math.Max(1, (int)Math.Ceiling((askUnitPriceMinor / 100.0) * 1.05)) : 0;
        /// <summary>The limit of its sale: 10% under the price there, rounded down. 0 without a price.</summary>
        internal static int SaleLimitOf(long remoteUnitBidMinor) => remoteUnitBidMinor > 0 ? Math.Max(1, (int)Math.Floor((remoteUnitBidMinor / 100.0) * 0.90)) : 0;

        /// <param name="arrive">When the run is to be there, as a span after it leaves (`+8h`), or null for the soonest. A moment goes on the order itself (<see cref="TacSimDraftOrder.ArrivesUtc"/>).</param>
        /// <param name="maxLimit">The limit of the purchase in whole credits, 0 for none. Null: <see cref="BuyLimitOf"/>.</param>
        /// <param name="minLimit">The same for the sale. Null: <see cref="SaleLimitOf"/>.</param>
        /// <param name="onShort">What becomes of the purchase when only a part can be had: `hold` or `partial`.</param>
        public static List<string> BuildArbitrageLoopCommands(
            string goodSlug,
            int quantity,
            long askUnitPriceMinor,
            string destPortId,
            long remoteUnitBidMinor,
            bool includeConsumableFill = false,
            string preDepartPortId = null,
            string arrive = null,
            int? maxLimit = null,
            int? minLimit = null,
            string onShort = "hold")
        {
            var cmds = new List<string>(6);
            string good = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (good.StartsWith("tacsim:", StringComparison.Ordinal)) good = good.Substring(7);
            string dest = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(good) || quantity <= 0 || string.IsNullOrEmpty(dest) || !IsStandingOrderEligibleGood(good))
                return cmds;

            int maxMajor = maxLimit ?? BuyLimitOf(askUnitPriceMinor), minMajor = minLimit ?? SaleLimitOf(remoteUnitBidMinor);

            string preDepart = (preDepartPortId ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(preDepart))
            {
                string preCmd = FormatSailingOrderLegCommand("depart", destPortId: preDepart);
                if (!string.IsNullOrEmpty(preCmd)) cmds.Add(preCmd);
            }
            // Review B-171: Use `short=hold` on buy legs so a 0-fill buy safely pauses the plan
            // instead of skipping straight to `depart` and deadheading empty (`executor.rs:2368-2388`).
            string buyCmd = FormatSailingOrderLegCommand("buy", good, quantity, "count", maxMajor, onShort);
            if (!string.IsNullOrEmpty(buyCmd)) cmds.Add(buyCmd);
            if (includeConsumableFill)
            {
                cmds.Add("+ship/order buy propellant fill short=partial");
                cmds.Add("+ship/order buy provisions fill short=partial");
            }
            string depCmd = FormatSailingOrderLegCommand("depart", destPortId: dest, arrive: arrive);
            if (!string.IsNullOrEmpty(depCmd)) cmds.Add(depCmd);
            // The load of this run and no more: another lot of the good can be aboard for a quest.
            string sellCmd = FormatSailingOrderLegCommand("sell", good, quantity, "count", minMajor, "partial");
            if (!string.IsNullOrEmpty(sellCmd)) cmds.Add(sellCmd);
            return cmds;
        }
    }

    // ── Wave NL: Public Market Depth Order-Book Ladder (`order_depth` of `port.finance`) ────

    public sealed class ParsedMarketDepthLevel
    {
        public string PriceText;
        public long PriceMinor;
        /// <summary>Null when the server did not say.</summary>
        public int? Quantity;
        public int CumulativeQty;
        public int SharePct;
    }

    public sealed class ParsedMarketDepthBook
    {
        public bool HasData;
        public string GoodCode = string.Empty;
        public string Venue = string.Empty;
        public string LastTradeText = "—";
        public string BandLoText = "—";
        public string BandHiText = "—";
        public int WindowDays = 7;
        public string VolumeText = "—";
        /// <summary>Offers that are sold only whole. They are in no level.</summary>
        public int WholeLots;
        /// <summary>What can be bought in any amount, and 0 while some of it is unknown.</summary>
        public int TotalDepthQty;
        public long WeightedAvgMinor;
        public readonly List<ParsedMarketDepthLevel> Levels = new List<ParsedMarketDepthLevel>();
        /// <summary>What buyers take and can pay for now.</summary>
        public readonly List<ParsedMarketDepthLevel> Bids = new List<ParsedMarketDepthLevel>();
    }

    public static partial class TacSimEconomyParsers
    {
        // ── Wave NV: Complete 28-Recipe Works & 17-Hull Shipyard Catalog, BoM Quote & Commission ──

        public enum IndustryCatalogCategory
        {
            Refining = 0,
            Munitions = 1,
            Parts = 2,
            Modules = 3,
            LightYard = 4,
            HeavyYard = 5,
            Drydock = 6
        }

        public sealed class IndustryCatalogEntry
        {
            public string Id;
            public string Label;
            public string InputsSummary;
            public string OutputSummary;
            public IndustryCatalogCategory Category;
            public int WorkUnits;
            public bool HeavyYardOnly;
            public bool IsYard;
        }

        /// <summary>One recipe as the desks show it. A works recipe says what it makes, and a hull recipe says where it is built.</summary>
        private static IndustryCatalogEntry CatalogEntry(Ref.Recipe recipe)
        {
            bool works = recipe.Shop == "works";
            bool heavy = recipe.Shop == "heavy_yard";
            bool part = recipe.Output.StartsWith("tacsim.part.", StringComparison.Ordinal);
            return new IndustryCatalogEntry
            {
                Id = recipe.Id,
                Label = recipe.Label,
                InputsSummary = string.Join(" + ", Array.ConvertAll(recipe.Inputs, input => $"{input.Qty} {input.Good}")),
                OutputSummary = heavy ? "Stickney Heavy Yard"
                    : !works ? "Ceres & Stickney Yards"
                    : part ? $"{recipe.OutputQty} × {recipe.Label}" : $"{recipe.OutputQty} {recipe.Output}",
                Category = heavy ? IndustryCatalogCategory.HeavyYard
                    : !works ? IndustryCatalogCategory.LightYard
                    : recipe.Output.StartsWith("tacsim.part.core.", StringComparison.Ordinal) ? IndustryCatalogCategory.Modules
                    : part ? IndustryCatalogCategory.Parts
                    : Ref.At("goods", recipe.Output, "rounds_per_unit").IsNull ? IndustryCatalogCategory.Refining : IndustryCatalogCategory.Munitions,
                WorkUnits = recipe.WorkUnits,
                HeavyYardOnly = heavy,
                IsYard = !works
            };
        }

        private static IndustryCatalogEntry[] CatalogOf(params string[] shops)
        {
            var entries = new List<IndustryCatalogEntry>();
            foreach (string shop in shops) entries.AddRange(Ref.RecipesOf(shop).ConvertAll(CatalogEntry));
            return entries.ToArray();
        }

        /// <summary>Every works recipe.</summary>
        public static readonly IndustryCatalogEntry[] WorksCatalog = CatalogOf("works");

        /// <summary>Wave NV: every hull recipe, the light yards' first.</summary>
        public static readonly IndustryCatalogEntry[] YardCatalog = CatalogOf("yard", "heavy_yard");

        public static List<IndustryCatalogEntry> GetIndustryCatalogEntries(IndustryCatalogCategory category)
        {
            var list = new List<IndustryCatalogEntry>();
            if (category == IndustryCatalogCategory.LightYard || category == IndustryCatalogCategory.HeavyYard)
            {
                for (int i = 0; i < YardCatalog.Length; i++)
                {
                    if (YardCatalog[i].Category == category) list.Add(YardCatalog[i]);
                }
            }
            else
            {
                for (int i = 0; i < WorksCatalog.Length; i++)
                {
                    if (WorksCatalog[i].Category == category) list.Add(WorksCatalog[i]);
                }
            }
            return list;
        }

        // ── Wave OA: Salvage Claims Desk, Legal Recovery Actions, Retrieval Posting & Restored Hull Dealership ──

        private static string NormalizeSalvageHullRef(string raw)
        {
            string clean = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            bool allDigits = true;
            for (int i = 0; i < clean.Length; i++)
            {
                if (!char.IsDigit(clean[i])) { allDigits = false; break; }
            }
            return allDigits ? $"#{clean}" : clean;
        }

        public static string FormatSalvageContestCommand(string hullRef, string ground, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            if (string.IsNullOrEmpty(r)) return string.Empty;
            string g = (ground ?? string.Empty).Trim().ToLowerInvariant();
            string suffix = (g == "recovery" || g == "procedure" || g == "right") ? $"={g}" : string.Empty;
            return confirm ? $"+salvage/contest {r}{suffix} go" : $"+salvage/contest {r}{suffix}";
        }

        public static string FormatSalvageInspectCommand(string hullRef)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            return string.IsNullOrEmpty(r) ? string.Empty : $"+salvage/inspect {r}";
        }

        public static string FormatSalvageReportCommand(string hullRef, string recipient, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            string who = (recipient ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(r) || string.IsNullOrEmpty(who)) return string.Empty;
            return confirm ? $"+salvage/report {r}={who} go" : $"+salvage/report {r}={who}";
        }

        public static string FormatSalvageRegistryLogCommand(string site, string filter = "")
        {
            string s = (site ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string f = (filter ?? string.Empty).Trim();
            return string.IsNullOrEmpty(f) ? $"+salvage/report {s} registry" : $"+salvage/report {s}={f} registry";
        }

        public static string FormatSalvageAuthorizeCommand(string targetRef, string who, long? untilSec, bool confirm)
        {
            string t = (targetRef ?? string.Empty).Trim();
            string w = (who ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(t) || string.IsNullOrEmpty(w)) return string.Empty;
            string normTarget = NormalizeSalvageHullRef(t);
            string untilPart = untilSec.HasValue && untilSec.Value > 0L ? $" until={untilSec.Value}" : string.Empty;
            return confirm
                ? $"+salvage/authorize {normTarget}={w}{untilPart} go"
                : $"+salvage/authorize {normTarget}={w}{untilPart}";
        }

        public static string FormatSalvageAskConsentCommand(string siteBlock, bool confirm)
        {
            string sb = (siteBlock ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(sb) || !sb.Contains("/")) return string.Empty;
            return confirm ? $"+salvage/ask {sb} go" : $"+salvage/ask {sb}";
        }

        public static string FormatSalvageRefuseConsentCommand(string siteBlock, string who, bool confirm)
        {
            string sb = (siteBlock ?? string.Empty).Trim();
            string w = (who ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(sb) || !sb.Contains("/") || string.IsNullOrEmpty(w)) return string.Empty;
            return confirm ? $"+salvage/refuse {sb}={w} go" : $"+salvage/refuse {sb}={w}";
        }

        public static string FormatSalvageRetrieveCommand(string hullRef, string destPort, int? feeCredits, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            if (string.IsNullOrEmpty(r)) return string.Empty;
            string p = (destPort ?? string.Empty).Trim();
            string head = string.IsNullOrEmpty(p) ? r : $"{r}={p}";
            string feePart = feeCredits.HasValue && feeCredits.Value > 0 ? $" fee={feeCredits.Value}" : string.Empty;
            return confirm ? $"+salvage/retrieve {head}{feePart} go" : $"+salvage/retrieve {head}{feePart}";
        }

        // ── Wave OB: Surface Mining Depth, Stealth Sounding, Route Plan Builder, Mind-Sealed Launch, Field Recovery & Claim Contestation ──

        private static int NormalizeRigSlot(int slot) => slot >= 1 ? slot : 1;

        public static string FormatSurfaceQuietSoundCommand(int rigSlot, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            return confirm ? $"+tv/{n} sound quiet go" : $"+tv/{n} sound quiet";
        }

        public static string FormatSurfaceQuietAlertsCommand(bool mute) => mute ? "+tv/quiet on" : "+tv/quiet off";

        public static string FormatSurfaceTargetedMineCommand(int rigSlot, string family, int? cycles, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            var parts = new List<string>(4) { $"+tv/{n} mine" };
            string fam = Regex.Replace((family ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_]", string.Empty);
            if (!string.IsNullOrEmpty(fam) && fam != "auto" && fam != "all") parts.Add(fam);
            if (cycles.HasValue) parts.Add(Math.Max(1, Math.Min(8, cycles.Value)).ToString(CultureInfo.InvariantCulture));
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        public static string FormatSurfaceRoutePlanCommand(int rigSlot, IReadOnlyList<string> targets, string family, bool confirm)
        {
            if (targets == null || targets.Count == 0) return string.Empty;
            int n = NormalizeRigSlot(rigSlot);
            var clean = new List<string>(targets.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < targets.Count; i++)
            {
                // One field name in the list would make the server refuse all of it.
                string tok = (targets[i] ?? string.Empty).Trim().ToUpperInvariant();
                if (TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress(tok) && seen.Add(tok)) clean.Add(tok);
            }
            if (clean.Count == 0) return string.Empty;
            var parts = new List<string>(4) { $"+tv/{n} plan", string.Join(",", clean) };
            string fam = Regex.Replace((family ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_]", string.Empty);
            if (!string.IsNullOrEmpty(fam) && fam != "auto" && fam != "all") parts.Add($"family={fam}");
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        public static string FormatSurfacePlanShowCommand(int rigSlot) => $"+tv/{NormalizeRigSlot(rigSlot)} plan show";

        public static string FormatSurfaceMindLaunchCommand(int rigSlot, string mindRef, string orgName, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            // The organization holds the license of the mind, so without a mind the server takes none.
            if (string.IsNullOrWhiteSpace(mindRef)) return $"+tv/{n} launch{(confirm ? " go" : string.Empty)}";
            return FormatTvLaunchMindCommand(n, mindRef, orgName, confirm);
        }

        public static string FormatSurfacePostureCommand(int rigSlot, string posture)
        {
            int n = NormalizeRigSlot(rigSlot);
            string p = (posture ?? string.Empty).Trim().ToLowerInvariant();
            if (p == "return" || p == "guard" || p == "hold") return $"+tv/{n} posture {p}";
            return $"+tv/{n} posture";
        }

        public static string FormatSurfacePermissionsCommand(int rigSlot, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            return confirm ? $"+tv/{n}/permissions go" : $"+tv/{n}/permissions";
        }

        public static string FormatSurfaceForgetCommand(string siteOrBody, bool confirm)
        {
            string clean = (siteOrBody ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            return confirm ? $"+tv/forget {clean} go" : $"+tv/forget {clean}";
        }

        public static string FormatSurfaceFieldRecoveryCommand(int rigSlot, string action, string targetRef, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act != "tow" && act != "release" && act != "load" && act != "pickup" && act != "scrap")
                return string.Empty;
            string rawT = (targetRef ?? string.Empty).Trim();
            var parts = new List<string>(3) { $"+tv/{n} {act}" };
            if (act == "tow" && !string.IsNullOrEmpty(rawT))
            {
                parts.Add(NormalizeSalvageHullRef(rawT));
            }
            else if ((act == "pickup" || act == "scrap") && !string.IsNullOrEmpty(rawT))
            {
                string digits = rawT.TrimStart('#');
                bool allDigits = digits.Length > 0;
                for (int i = 0; i < digits.Length; i++) { if (!char.IsDigit(digits[i])) { allDigits = false; break; } }
                if (allDigits) parts.Add(digits);
            }
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        // ── Wave OE: Org Treasury, Escrow Holds, Recurring Obligations & Bilateral Contracts Governance ──

        private static readonly Regex RxTreasuryForPrincipal = new Regex(
            @"^(?:#\d+|org:[A-Za-z0-9_.-]+|sys:[A-Za-z0-9_.-]+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxTreasuryExpiresToken = new Regex(
            @"^(?:ic:)?[1-9]\d*$",
            RegexOptions.Compiled);

        /// <summary>
        /// Converts player-entered whole/decimal credits to exact integer minor units (centicredits)
        /// expected by `mush-economy::commands::parse_amount`.
        /// </summary>
        public static long CreditsToMinorInt(decimal credits)
        {
            if (credits <= 0m) return 0L;
            return (long)Math.Round(credits * 100m, MidpointRounding.AwayFromZero);
        }

        private static string NormalizePositiveNumericId(string raw)
        {
            string digits = (raw ?? string.Empty).Trim().TrimStart('#');
            if (string.IsNullOrEmpty(digits)) return string.Empty;
            for (int i = 0; i < digits.Length; i++)
            {
                if (!char.IsDigit(digits[i])) return string.Empty;
            }
            return ulong.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong val) && val > 0UL
                ? digits
                : string.Empty;
        }

        public static string FormatEconPayCommand(string fromAccountId, string toAccountId, decimal credits, string assetObjId = null)
        {
            string from = NormalizePositiveNumericId(fromAccountId);
            string to = NormalizePositiveNumericId(toAccountId);
            long minor = CreditsToMinorInt(credits);
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || minor <= 0L)
                return string.Empty;
            string cmd = $"@econ/pay #{from}=#{to} {minor.ToString(CultureInfo.InvariantCulture)}";
            string asset = NormalizePositiveNumericId(assetObjId);
            if (!string.IsNullOrEmpty(asset))
                cmd += $" asset=#{asset}";
            return cmd;
        }

        public static string FormatHoldPlaceCommand(
            string accountId,
            decimal credits,
            string forPrincipal = null,
            string expiresToken = null,
            string reason = null)
        {
            string id = NormalizePositiveNumericId(accountId);
            long minor = CreditsToMinorInt(credits);
            if (string.IsNullOrEmpty(id) || minor <= 0L)
                return string.Empty;
            string cmd = $"@hold/place #{id}={minor.ToString(CultureInfo.InvariantCulture)}";
            string fp = (forPrincipal ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(fp) && RxTreasuryForPrincipal.IsMatch(fp))
                cmd += $" for={fp}";
            string exp = (expiresToken ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(exp) && RxTreasuryExpiresToken.IsMatch(exp))
                cmd += $" expires={exp}";
            string cleanReason = Regex.Replace(reason ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (cleanReason.Length > 80) cleanReason = cleanReason.Substring(0, 80);
            if (!string.IsNullOrEmpty(cleanReason))
                cmd += $" {cleanReason}";
            return cmd;
        }

        // ── Wave OF: the commands on an asset and on a unit grant ──

        public static readonly (string id, string label)[] UnitGrantCapabilities =
        {
            ("operate_crew", "Operate Crew"),
            ("deploy", "Deploy Unit"),
            ("command_assigned_ai", "Command Assigned AI"),
            ("recover_load", "Recover & Load"),
            ("maintain_refit", "Maintain & Refit")
        };

        private static readonly Regex RxSafePrincipalToken = new Regex(
            @"^(?:#[1-9]\d*|org:[A-Za-z0-9_.-]+|sys:[A-Za-z0-9_.-]+|[A-Za-z][A-Za-z0-9_.-]{0,47})$",
            RegexOptions.Compiled);

        private static string NormalizePrincipalToken(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            return RxSafePrincipalToken.IsMatch(s) ? s : string.Empty;
        }

        private static string NormalizeUnitCapability(string raw)
        {
            string clean = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (clean.StartsWith("unit.", StringComparison.Ordinal))
                clean = clean.Substring("unit.".Length);
            for (int i = 0; i < UnitGrantCapabilities.Length; i++)
            {
                if (UnitGrantCapabilities[i].id == clean)
                    return clean;
            }
            return string.Empty;
        }

        public static string FormatAssetAssignCommand(string objId, string principal, string purpose = null, long untilUnix = 0L)
        {
            string id = NormalizePositiveNumericId(objId);
            string to = NormalizePrincipalToken(principal);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(to)) return string.Empty;
            string cmd = $"@asset/assign #{id}={to}";
            string cleanPurpose = Regex.Replace(purpose ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (cleanPurpose.Length > 64) cleanPurpose = cleanPurpose.Substring(0, 64);
            if (!string.IsNullOrEmpty(cleanPurpose)) cmd += $" {cleanPurpose}";
            if (untilUnix > 0L) cmd += $" until={untilUnix.ToString(CultureInfo.InvariantCulture)}";
            return cmd;
        }

        public static string FormatAssetUnassignCommand(string objId)
        {
            string id = NormalizePositiveNumericId(objId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@asset/unassign #{id}";
        }

        public static string FormatVaultDepositCommand(string objId, string vaultId)
        {
            string obj = NormalizePositiveNumericId(objId);
            string v = NormalizePositiveNumericId(vaultId);
            if (string.IsNullOrEmpty(obj) || string.IsNullOrEmpty(v)) return string.Empty;
            return $"@vault/deposit #{obj}=#{v}";
        }

        public static string FormatVaultWithdrawCommand(string objId, string vaultId)
        {
            string obj = NormalizePositiveNumericId(objId);
            string v = NormalizePositiveNumericId(vaultId);
            if (string.IsNullOrEmpty(obj) || string.IsNullOrEmpty(v)) return string.Empty;
            return $"@vault/withdraw #{obj}=#{v}";
        }

        public static string FormatVaultCloseCommand(string vaultId)
        {
            string v = NormalizePositiveNumericId(vaultId);
            return string.IsNullOrEmpty(v) ? string.Empty : $"@vault/close #{v}";
        }

        public static string FormatUnitGrantCheckCommand(string unitId, string capability)
        {
            string unit = NormalizePositiveNumericId(unitId);
            string cap = NormalizeUnitCapability(capability);
            if (string.IsNullOrEmpty(unit) || string.IsNullOrEmpty(cap)) return string.Empty;
            return $"@unitgrant/check #{unit}={cap}";
        }

        public static string FormatUnitGrantIssueCommand(
            string unitId,
            string granteeCharId,
            string capability,
            bool delegateFlag = false,
            long untilUnix = 0L,
            string parentGrantId = null)
        {
            string unit = NormalizePositiveNumericId(unitId);
            string grantee = NormalizePositiveNumericId(granteeCharId);
            string cap = NormalizeUnitCapability(capability);
            if (string.IsNullOrEmpty(unit) || string.IsNullOrEmpty(grantee) || string.IsNullOrEmpty(cap))
                return string.Empty;
            var parts = new List<string>(6) { $"@unitgrant/issue #{unit}=#{grantee}", cap };
            if (delegateFlag) parts.Add("delegate");
            if (untilUnix > 0L) parts.Add($"until={untilUnix.ToString(CultureInfo.InvariantCulture)}");
            string parent = NormalizePositiveNumericId(parentGrantId);
            if (!string.IsNullOrEmpty(parent)) parts.Add($"parent={parent}");
            return string.Join(" ", parts);
        }

        public static string FormatUnitGrantRevokeCommand(string grantId)
        {
            string id = NormalizePositiveNumericId(grantId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@unitgrant/revoke {id}";
        }

        // ── Wave OI: the commands on a vault ──

        private static readonly Regex RxInvLotId = new Regex(
            @"^(?:lot#)?([0-9a-f]{16})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSafeOrgSlug = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_.-]{0,47}$",
            RegexOptions.Compiled);

        public static string NormalizeInventoryLotId(string raw)
        {
            var m = RxInvLotId.Match((raw ?? string.Empty).Trim());
            return m.Success ? $"lot#{m.Groups[1].Value.ToLowerInvariant()}" : string.Empty;
        }

        public static string FormatInvSalvageRecoverCommand(string wreckId, string fromEndpointId, string lotId, string toEndpointId)
        {
            string wreck = NormalizePositiveNumericId(wreckId);
            string fromEp = NormalizePositiveNumericId(fromEndpointId);
            string lot = NormalizeInventoryLotId(lotId);
            string toEp = NormalizePositiveNumericId(toEndpointId);
            if (string.IsNullOrEmpty(wreck) || string.IsNullOrEmpty(fromEp) || string.IsNullOrEmpty(lot) || string.IsNullOrEmpty(toEp) || fromEp == toEp)
                return string.Empty;
            return $"@salvage/recover {wreck}/{fromEp}/{lot}={toEp}";
        }

        public static string FormatInvShowCommand(string endpointId)
        {
            string ep = NormalizePositiveNumericId(endpointId);
            return string.IsNullOrEmpty(ep) ? string.Empty : $"@inv/show {ep}";
        }

        public static string FormatInvReservationsCommand(string endpointId)
        {
            string ep = NormalizePositiveNumericId(endpointId);
            return string.IsNullOrEmpty(ep) ? string.Empty : $"@inv/reservations {ep}";
        }

        // ── Wave OJ: Ship & Rig Autonomy Posture, Mind-Guided Launch, Rig Cab Boarding, Permissions & Captives ──

        private static readonly Regex RxSafeTokenWord = new Regex(
            @"^[A-Za-z0-9._-]+$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeStationName = new Regex(
            @"^[A-Za-z0-9_.-]{1,32}$",
            RegexOptions.Compiled);

        public static string FormatTvLaunchMindCommand(int slot, string mindSpec, string orgName = null, bool commit = false)
        {
            if (slot < 1 || slot > 4) return string.Empty;
            string rawMind = (mindSpec ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(rawMind) || rawMind.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '=' }) >= 0)
                return string.Empty;

            string mindToken;
            int colon = rawMind.IndexOf(':');
            if (colon > 0)
            {
                string prefix = rawMind.Substring(0, colon).ToLowerInvariant();
                string val = rawMind.Substring(colon + 1);
                if ((prefix != "filed" && prefix != "draft") || string.IsNullOrEmpty(val) || !RxSafeTokenWord.IsMatch(val))
                    return string.Empty;
                mindToken = $"{prefix}:{val}";
            }
            else if (Regex.IsMatch(rawMind, @"^\d+$"))
            {
                mindToken = $"filed:{rawMind}";
            }
            else if (RxSafeTokenWord.IsMatch(rawMind))
            {
                mindToken = $"draft:{rawMind}";
            }
            else
            {
                return string.Empty;
            }

            string org = (orgName ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(org) && (!RxSafeOrgSlug.IsMatch(org) || org.IndexOf('=') >= 0))
                return string.Empty;

            string cmd = $"+tv/{slot}/launch mind={mindToken}";
            if (!string.IsNullOrEmpty(org)) cmd += $" org={org}";
            if (commit) cmd += " go";
            return cmd;
        }

        /// <summary>
        /// A command on one station of a unit, by the unit's number: alone, or after its name as `+stations` prints it.
        /// From inside a cab or a bridge the name matches nothing in the room, so the server finds the unit by number
        /// alone (53a B-080).
        /// </summary>
        private static string FormatStationCommand(string verb, string unit, string station)
        {
            var number = Regex.Match((unit ?? string.Empty).Trim(), @"^#?(\d+)$|\(#(\d+)\)$");
            string st = (station ?? string.Empty).Trim();
            if (!number.Success || !RxSafeStationName.IsMatch(st)) return string.Empty;
            return $"{verb} #{number.Groups[1].Value}{number.Groups[2].Value}/{st}";
        }

        public static string FormatStationFocusCommand(string unit, string station) => FormatStationCommand("+focus", unit, station);

        public static string FormatStationHandoffCommand(string unit, string station) => FormatStationCommand("@station/handoff", unit, station);

        public static string FormatStationReleaseCommand(string unit, string station) => FormatStationCommand("@station/release", unit, station);

        // ── Wave OK: The corridor atlas, the world clock and the rules packs are only read, and the tab shows the server's words ──

        public static readonly string[] ShippedCorridorPresetIds = new[]
        {
            "ceres_stickney",
            "ceres_stickney_direct",
            "stickney_ceres",
            "ceres_aitken",
            "aitken_voltaire",
            "aitken_ligeia",
            "stickney_isidis",
            "ceres_rheasilvia",
            "ceres_commons",
            "ceres_occator"
        };

        private static readonly Regex RxCorridorRouteId = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_.:@-]{0,63}$",
            RegexOptions.Compiled);

        public static string FormatCorridorShowCommand(string routeId)
        {
            string clean = (routeId ?? string.Empty).Trim();
            return RxCorridorRouteId.IsMatch(clean) ? $"@corridor/show {clean}" : string.Empty;
        }

        public static string FormatCorridorRulesCommand(string routeId)
        {
            string clean = (routeId ?? string.Empty).Trim();
            return RxCorridorRouteId.IsMatch(clean) ? $"@corridor/rules {clean}" : string.Empty;
        }

        public static string FormatCorridorDomainCommand(string routeId)
        {
            string clean = (routeId ?? string.Empty).Trim();
            return RxCorridorRouteId.IsMatch(clean) ? $"@corridor/domain {clean}" : string.Empty;
        }

        public static string FormatWorldTimeShowCommand() => "@tacsim/time show";

        public static string FormatRulesPackListCommand() => "@tacsim/pack list";

        public static string FormatRulesPackShowCommand(string packRef, string cursor = null)
        {
            string clean = (packRef ?? string.Empty).Trim();
            if (!RxCorridorRouteId.IsMatch(clean)) return string.Empty;
            string cur = (cursor ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(cur) && !RxCorridorRouteId.IsMatch(cur)) return string.Empty;
            return string.IsNullOrEmpty(cur) ? $"@tacsim/pack show {clean}" : $"@tacsim/pack show {clean} {cur}";
        }

        // ── Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing ──

        private static readonly Regex RxMindListingCode = new Regex(
            @"^[A-Za-z0-9]{8}$",
            RegexOptions.Compiled);

        public static string FormatMindsNextCommand(string cursorCode)
        {
            string code = (cursorCode ?? string.Empty).Trim();
            return RxMindListingCode.IsMatch(code) ? $"+minds/next {code}" : string.Empty;
        }

        // -------------------------------------------------------------------
        // Wave ON: Mind Proving / Doctrine (@mind/*)
        // -------------------------------------------------------------------

        public static readonly string[] MindDoctrinePresets = new[]
        {
            "Line", "Sentry", "Sniper", "Skirmisher", "Hunter", "Rearguard"
        };

        public static readonly string[] MindProvingScenarios = new[]
        {
            "DUEL", "MUSTER", "HOLD"
        };

        private static string CleanSingleLineToken(string raw, int maxLen = 80)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = Regex.Replace(raw, @"[\r\n\t]+", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > maxLen ? s.Substring(0, maxLen) : s;
        }

        private static string CleanPositiveIntStr(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return Regex.IsMatch(s, @"^[1-9]\d*$") ? s : string.Empty;
        }

        private static string QuoteMindProveRef(string raw)
        {
            string clean = CleanSingleLineToken(raw, 120);
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            if (Regex.IsMatch(clean, @"[\s""\\]"))
                return "\"" + clean.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            return clean;
        }

        public static string FormatMindDoctrineCommand(string preset = "")
        {
            string p = CleanSingleLineToken(preset, 24);
            for (int i = 0; i < MindDoctrinePresets.Length; i++)
            {
                if (string.Equals(MindDoctrinePresets[i], p, StringComparison.OrdinalIgnoreCase))
                    return $"@mind/doctrine {MindDoctrinePresets[i]}";
            }
            return "@mind/doctrine";
        }

        public static string FormatMindProveCommand(
            string candidate,
            string opponent,
            int games = 30,
            string scenario = "MUSTER",
            int teamSize = 1,
            string seed = "")
        {
            string left = QuoteMindProveRef(candidate);
            string right = QuoteMindProveRef(opponent);
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return string.Empty;
            int g = Math.Max(10, Math.Min(100, games));
            if (g % 2 != 0) g = Math.Min(100, g + 1);
            string scen = "MUSTER";
            string sClean = CleanSingleLineToken(scenario, 16).ToUpperInvariant();
            for (int i = 0; i < MindProvingScenarios.Length; i++)
            {
                if (MindProvingScenarios[i] == sClean) { scen = MindProvingScenarios[i]; break; }
            }
            int sz = Math.Max(1, Math.Min(6, teamSize));
            string seedStr = (seed ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(seedStr))
            {
                if (!Regex.IsMatch(seedStr, @"^\d{1,20}$")) return string.Empty;
                return $"@mind/prove {left} VS {right} {g} {scen} {sz}v{sz} SEED {seedStr}";
            }
            return $"@mind/prove {left} VS {right} {g} {scen} {sz}v{sz}";
        }

        public static string FormatMindCancelCommand(string runId)
        {
            string id = CleanPositiveIntStr(runId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@mind/cancel {id}";
        }

        public static string FormatMindForgetCommand(string runId)
        {
            string id = CleanPositiveIntStr(runId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@mind/forget {id}";
        }

        // -------------------------------------------------------------------
        // A report of a sensor contact (+order/report), for the World window
        // -------------------------------------------------------------------

        public static string FormatOrderReportCommand(string recipient, string contactIdPrefix)
        {
            string rcpt = CleanSingleLineToken(recipient, 64);
            string cid = (contactIdPrefix ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(rcpt) || rcpt.IndexOf('=') >= 0 || !Regex.IsMatch(cid, @"^[0-9a-f]{4,32}$"))
                return string.Empty;
            return $"+order/report {rcpt}={cid}";
        }

        // -------------------------------------------------------------------
        // Wave OP: Declared Operations (@op/*)
        // -------------------------------------------------------------------

        public static readonly string[] OperationTermFields = new[]
        {
            "objective", "objective.kind", "target", "targets",
            "stake.front", "stake.outcome", "stakes",
            "bond", "bond.forfeit", "side", "sides",
            "defender", "defenders", "visibility", "notice", "window"
        };

        /// <summary>The longest objective that the server takes.</summary>
        private const int OperationWordsMax = 240;

        private static string NormalizeOperationId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("op", StringComparison.Ordinal)) s = s.Substring(2);
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return Regex.IsMatch(s, @"^[1-9]\d*$") ? $"op{s}" : string.Empty;
        }

        public static string FormatOpDeclareCommand(string objectiveSummary)
        {
            string obj = CleanSingleLineToken(objectiveSummary, OperationWordsMax);
            if (string.IsNullOrEmpty(obj) || obj.IndexOf('=') >= 0) return string.Empty;
            return $"@op/declare {obj}";
        }

        public static string FormatOpTermsCommand(string opId, string field, string value)
        {
            string op = NormalizeOperationId(opId);
            string f = (field ?? string.Empty).Trim().ToLowerInvariant();
            string val = CleanSingleLineToken(value, OperationWordsMax);
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(val)) return string.Empty;
            if (Array.IndexOf(OperationTermFields, f) < 0) return string.Empty;
            return $"@op/terms {op}/{f}={val}";
        }

        public static string FormatOpActivateCommand(string opId)
        {
            string op = NormalizeOperationId(opId);
            return string.IsNullOrEmpty(op) ? string.Empty : $"@op/activate {op}";
        }

        public static string FormatOpJoinCommand(string opId, string unitId)
        {
            string op = NormalizeOperationId(opId);
            string u = CleanPositiveIntStr(unitId);
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(u)) return string.Empty;
            return $"@op/join {op}=#{u}";
        }

        public static string FormatOpWithdrawCommand(string opId, string unitId)
        {
            string op = NormalizeOperationId(opId);
            string u = CleanPositiveIntStr(unitId);
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(u)) return string.Empty;
            return $"@op/withdraw {op}=#{u}";
        }

        public static string FormatOpConcedeFailureCommand(string opId)
        {
            string op = NormalizeOperationId(opId);
            return string.IsNullOrEmpty(op) ? string.Empty : $"@op/resolve {op}=failure";
        }

        /// <summary>To call one off. Its declarer can until it is activated.</summary>
        public static string FormatOpDropCommand(string opId)
        {
            string op = NormalizeOperationId(opId);
            return string.IsNullOrEmpty(op) ? string.Empty : $"@op/resolve {op}=abort";
        }

        public static string FormatMinorCreditsCompact(long minor)
        {
            string sign = minor < 0 ? "-" : string.Empty;
            long abs = minor < 0 ? -minor : minor;
            long whole = abs / 100L;
            long frac = abs % 100L;
            return frac == 0L
                ? $"{sign}{whole.ToString("N0", CultureInfo.InvariantCulture)}cr"
                : $"{sign}{whole.ToString("N0", CultureInfo.InvariantCulture)}.{frac:00}cr";
        }

        /// <summary>
        /// The player's ship, by the last word of her unit id (`dray_p`). The class is a word for people, "Dray-P",
        /// and stands in only when the server sent no unit. Empty without a ship.
        /// </summary>
        public static string ShipUnitKey(TacSimTradeAndShipState trade)
        {
            string unit = (trade?.ShipUnitId ?? string.Empty).Trim().ToLowerInvariant();
            return unit.Length > 0
                ? unit.Substring(unit.LastIndexOf('.') + 1)
                : (trade?.ShipHullClass ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_');
        }
    }
}
