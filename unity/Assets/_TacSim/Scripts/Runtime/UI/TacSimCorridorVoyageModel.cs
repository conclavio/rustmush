// The quick trade leg of the corridor studio (twin of web corridor-voyage-sim.ts): one good, asked at
// one port and bid for at another. The studio does not judge the voyage (53a, B-188). The arbitrage
// matrix has the route's days and the margin; the server's own forecast needs a real hull and a live
// lane.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public static class TacSimCorridorVoyageModel
    {
        /// <summary>The grade and the issue of a new stock row: what every shipped row has. The server needs both.</summary>
        public const int NewStockGrade = 50;
        public const int NewStockIssue = 1;

        /// <summary>
        /// Put one good on sale at one port and on the Wanted board of another: an ask with stock behind
        /// it, and a bid. Prices are whole credits. A vendor cannot both ask and bid one good, so a vendor
        /// that already trades it the other way, or that makes its port's emergency bids for it, is refused. No vendor named means the port's first vendor.
        /// </summary>
        public static JsonNode UpsertCorridorTradeLeg(
            JsonNode corridorDoc,
            string buyPortId,
            string sellPortId,
            string goodId,
            double askCr,
            double bidCr,
            out string refusal,
            int stockQty = 100,
            int bidIntake = 80,
            string buyVendorOrg = null,
            string sellVendorOrg = null)
        {
            string buyId = (buyPortId ?? string.Empty).Trim();
            string sellId = (sellPortId ?? string.Empty).Trim();
            string good = (goodId ?? string.Empty).Trim();
            double ask = Math.Floor(askCr + 0.5);
            double bid = Math.Floor(bidCr + 0.5);
            refusal = null;
            if (buyId.Length == 0 || sellId.Length == 0 || good.Length == 0)
                refusal = "Buy port, sell port, and commodity are required.";
            else if (string.Equals(buyId, sellId, StringComparison.Ordinal))
                refusal = "Buy and sell ports must differ.";
            else if (!(ask >= 1.0) || !(bid >= 1.0))
                refusal = "Ask and bid prices are at least 1 credit.";
            if (refusal != null || corridorDoc == null) return corridorDoc;

            var doc = corridorDoc.Clone();
            var seller = Vendor(doc, buyId, buyVendorOrg);
            var buyer = Vendor(doc, sellId, sellVendorOrg);
            if (seller == null || buyer == null)
                refusal = "Both ports need the vendor that is to trade the good.";
            else if (Row(seller, "bids", good) != null)
                refusal = $"{seller.Str("org", "The vendor")} bids for {good} already. Choose another vendor to sell it.";
            else if (MakesEmergencyBids(doc["entries"][buyId]["def"]["emergency"], seller, good))
                refusal = $"{seller.Str("org", "The vendor")} makes the emergency bids for {good} at {buyId}. Choose another vendor.";
            else if (MakesEmergencyBids(doc["entries"][sellId]["def"]["emergency"], buyer, good))
                refusal = $"{buyer.Str("org", "The vendor")} makes the emergency bids for {good} at {sellId}. Choose another vendor.";
            else if (Row(buyer, "asks", good) != null)
                refusal = $"{buyer.Str("org", "The vendor")} sells {good} already. Choose another vendor to buy it.";
            if (refusal != null) return corridorDoc;

            RowOrNew(seller, "asks", good, out _)["price_major"] = JsonNode.FromLong((long)ask);
            var stock = RowOrNew(seller, "stock", good, out bool newStock);
            if (newStock)
            {
                stock["qty"] = JsonNode.FromLong(Math.Max(1, stockQty));
                stock["grade"] = JsonNode.FromLong(NewStockGrade);
                stock["issue"] = JsonNode.FromLong(NewStockIssue);
            }
            var wanted = RowOrNew(buyer, "bids", good, out bool newBid);
            wanted["price_major"] = JsonNode.FromLong((long)bid);
            if (newBid) wanted["intake"] = JsonNode.FromLong(Math.Max(1, bidIntake));
            return doc;
        }

        private static JsonNode Vendor(JsonNode doc, string portId, string org)
        {
            var entry = doc["entries"][portId];
            if (!string.Equals(entry.Str("kind", string.Empty), "port", StringComparison.Ordinal)) return null;
            var vendors = entry["def"]["vendors"].AsArray();
            foreach (var vendor in vendors ?? new List<JsonNode>())
            {
                if (string.IsNullOrEmpty(org) || string.Equals(vendor.Str("org", string.Empty), org, StringComparison.Ordinal))
                    return vendor;
            }
            return null;
        }

        private static bool MakesEmergencyBids(JsonNode emergency, JsonNode vendor, string good)
        {
            if (!emergency.IsObject || emergency.Str("org", string.Empty) != vendor.Str("org", string.Empty)) return false;
            foreach (var row in emergency["goods"].AsArray() ?? new List<JsonNode>())
                if (row.AsString(string.Empty) == good) return true;
            return false;
        }

        private static JsonNode Row(JsonNode vendor, string field, string good)
        {
            foreach (var row in vendor[field].AsArray() ?? new List<JsonNode>())
                if (string.Equals(row.Str("good", string.Empty), good, StringComparison.Ordinal)) return row;
            return null;
        }

        private static JsonNode RowOrNew(JsonNode vendor, string field, string good, out bool isNew)
        {
            var row = Row(vendor, field, good);
            isNew = row == null;
            if (!isNew) return row;
            if (!vendor[field].IsArray) vendor[field] = JsonNode.NewArray();
            row = JsonNode.NewObject();
            row["good"] = JsonNode.FromString(good);
            vendor[field].Add(row);
            return row;
        }
    }
}
