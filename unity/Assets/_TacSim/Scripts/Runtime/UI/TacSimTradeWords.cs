using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>How the views of the trade window write an amount, a price, a gain, a good and a port. A code of the server is never shown.</summary>
    internal static class TacSimTradeWords
    {
        /// <summary>"2,400", without a unit.</summary>
        internal static string Count(long quantity) => quantity.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>A price without its unit: "40", "2.50".</summary>
        internal static string Number(long minor)
        {
            string words = TacSimKitWords.Credits(minor);
            return words.Substring(0, words.LastIndexOf(' '));
        }

        /// <summary>Thousands: tonnes of kilograms, and cubic meters of liters. Less than one of them has a decimal, and is never 0.</summary>
        internal static string Thousands(long thousandths) => thousandths <= 0L ? "0"
            : thousandths < 1000L ? Math.Min(0.9, Math.Max(0.1, thousandths / 1000.0)).ToString("0.0", CultureInfo.InvariantCulture) : Count(thousandths / 1000L);

        /// <summary>A good with its amount in a sentence: "25 t of reaction mass", "2 × survey rover".</summary>
        internal static string Goods(long quantity, string unit, string name) => $"{Amount(quantity, unit)} {(unit == "each" || PerUnit(unit).Length == 0 ? "×" : "of")} {name}";

        /// <summary>"5,000 t", "4 boxes", "2,400 crew-days", and "3" for what is counted by itself or in a unit that this client does not know.</summary>
        internal static string Amount(long quantity, string unit)
        {
            string number = Count(quantity);
            var (one, many) = Unit(unit);
            return one == null || unit == "each" ? number : $"{number} {(quantity == 1 ? one : many)}";
        }

        /// <summary>What stands behind a price: "a tonne", "a crew-day", "a round", "a box", "a canister", "a case" or "each". Empty for a unit that this client does not know.</summary>
        internal static string PerUnit(string unit)
        {
            string one = unit == "t" ? "tonne" : Unit(unit).One;
            return one == null ? string.Empty : unit == "each" ? one : $"a {one}";
        }

        private static (string One, string Many) Unit(string unit)
        {
            switch (unit)
            {
                case "t": return ("t", "t");
                case "crew_day": return ("crew-day", "crew-days");
                case "round": return ("round", "rounds");
                case "box": return ("box", "boxes");
                case "canister": return ("canister", "canisters");
                case "case": return ("case", "cases");
                case "each": return ("each", "each");
                default: return (null, null);
            }
        }

        /// <summary>Money that comes or goes, with its sign: "+1,200 cr", "−30 cr" and "0 cr".</summary>
        internal static string Signed(long minor)
        {
            if (minor == 0) return TacSimKitWords.Credits(0);
            return (minor > 0 ? '+' : '−') + TacSimKitWords.Credits(Math.Abs(minor));
        }

        private const string Hull = "hull.", Facility = "facility.", UnitPack = "tacsim.unit.", UnknownGood = "unknown good";

        /// <summary>
        /// The name of a good, a hull or a facility. The server sends the code as the label when it has no row for it
        /// (`port_trade_feed/listings.rs`), so a label that is the code is no name.
        /// </summary>
        /// <param name="id">The number of the listing, for something that has no name anywhere.</param>
        internal static string NameOf(TacSimTradeAndShipState trade, string code, string label, bool isAsset, ulong id = 0)
        {
            code = (code ?? string.Empty).Trim();
            label = (label ?? string.Empty).Trim();
            bool Is(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
            if (label.Length > 0 && !Is(label, code)) return label;
            if (isAsset && AssetName(code) is { } asset) return asset;
            // A good can come as `tacsim:metals`.
            string good = code.Substring(code.LastIndexOf(':') + 1);
            if (good.Length > 0)
            {
                var row = trade?.FindGoodByNameOrCode(good);
                // That one also finds a name that only begins so.
                if (row != null && Is(row.Id, good) && !string.IsNullOrWhiteSpace(row.Label)) return row.Label;
                if (TacSimReference.HasGood(good.ToLowerInvariant())) return TacSimReference.Text("goods", good.ToLowerInvariant(), "label");
            }
            return id > 0 ? $"{UnknownGood} #{id}" : UnknownGood;
        }

        /// <summary>A ship or a facility, by its code: it passes by title, and goes into no hold and no locker.</summary>
        internal static bool IsAssetCode(string code) => code != null && (code.StartsWith(Hull, StringComparison.OrdinalIgnoreCase) || code.StartsWith(Facility, StringComparison.OrdinalIgnoreCase));

        /// <summary>A ship or a facility by its design, with its article: "a Dray-class bulk hauler", "a yard". One that this client does not know is "a ship" or "a facility".</summary>
        internal static string OneAsset(string code, string label)
        {
            string name = NameOf(null, code, label, isAsset: true);
            if (name == UnknownGood) name = code.StartsWith(Hull, StringComparison.OrdinalIgnoreCase) ? "ship" : "facility";
            return $"{("aeiou".IndexOf(char.ToLowerInvariant(name[0])) >= 0 ? "an" : "a")} {name}";
        }

        private static string AssetName(string code)
        {
            code = code.ToLowerInvariant();
            if (code.StartsWith(Hull, StringComparison.Ordinal))
            {
                string design = code.Substring(Hull.Length);
                if (design.StartsWith(UnitPack, StringComparison.Ordinal)) design = design.Substring(UnitPack.Length);
                return TacSimReference.At("units").ContainsKey(design) ? TacSimReference.Text("units", design, "label") : null;
            }
            if (!code.StartsWith(Facility, StringComparison.Ordinal)) return null;
            // The three kinds that a port sells (`port/facility_sale.rs`).
            string kind = code.Substring(Facility.Length);
            return kind == "refinery" || kind == "works" || kind == "yard" ? kind : null;
        }

        /// <summary>
        /// The first word of the name of a port, such as "Stickney", while no other market begins with it. Else the whole name.
        /// </summary>
        /// <param name="id">For a port whose name did not come.</param>
        /// <param name="markets">The other markets, by name or by id. The port itself can be one of them. Null: all that the client knows.</param>
        internal static string ShortPort(string id, string name, IEnumerable<string> markets)
        {
            string Named(string port) => TacSimReference.HasPort(port) ? TacSimReference.PortName(port) : port;
            name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            if (name == null) name = TacSimReference.HasPort(id) ? TacSimReference.PortName(id) : "unknown port";
            string first = name.Split(' ')[0];
            bool isTaken = (markets ?? TacSimReference.MarketPortIds).Where(one => !string.IsNullOrWhiteSpace(one)).Select(Named)
                .Any(other => !string.Equals(other, name, StringComparison.OrdinalIgnoreCase) && other.StartsWith(first, StringComparison.OrdinalIgnoreCase));
            return isTaken || name == "unknown port" ? name : first;
        }
    }
}
