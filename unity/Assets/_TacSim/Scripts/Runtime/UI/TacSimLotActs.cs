using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The lots in the vaults, and what the player can offer for sale, from `lots` and `assets` of `port.finance`. The server decides what a player may do.
    /// The words of who owns what stand in <see cref="TacSimTreasury"/> and <see cref="TacSimVaults"/>.
    /// </summary>
    internal static class TacSimLotActs
    {
        public const string NoLots = "No lot lies in your vaults.";
        private const string Unknown = TacSimFeedWords.Unknown;
        /// <summary>The most lots that one merge takes.</summary>
        private const int MergeMost = 16;
        private static readonly Regex LotWord = new Regex("^lot#[0-9a-f]{16}$", RegexOptions.Compiled);

        /// <summary>The word of a lot as the commands take it, or null for a row without one.</summary>
        internal static string LotIn(JsonNode row) => LotWord.IsMatch(row.Str("lot", string.Empty)) ? row.Str("lot") : null;

        /// <summary>How many units can be split off at most: all but one. Null when the server lets nobody split it.</summary>
        internal static long? MostToSplit(JsonNode row) => PortGateButton.From(row, "can_split").Interactable && row.Long("quantity") > 1L && LotIn(row) != null ? row.Long("quantity") - 1L : (long?)null;

        internal static string SplitCommand(JsonNode row, long part) => $"@inv/split {LotIn(row)}={part}";

        /// <summary>The other lots that one merge can join with this one: in the same vault, of the same good and grade, and as many as one line takes.</summary>
        internal static List<JsonNode> AlikeOf(JsonNode row, List<JsonNode> rows)
        {
            bool Alike(JsonNode other, string key) => row.ContainsKey(key) && other.ContainsKey(key) && row[key].ToJson() == other[key].ToJson();
            return rows.Where(other => !ReferenceEquals(other, row) && IsTrue(other, "can_merge") && LotIn(other) != null &&
                Alike(other, "vault_id") && Alike(other, "good") && Alike(other, "grade")).Take(MergeMost - 1).ToList();
        }

        internal static string MergeCommand(JsonNode row, List<JsonNode> others) => LotIn(row) == null ? null : $"@inv/merge {string.Join(",", new[] { row }.Concat(others).Select(LotIn))}";

        // ---- What is for sale --------------------------------------------------------------------------

        /// <summary>Who sells what belongs to an organization or, without one, to the player. Null for nobody.</summary>
        private static string SellerOf(JsonNode row, JsonNode organization) =>
            IsTrue(row, "is_personal") ? string.Empty : organization.IsNumber ? $"#{organization.AsLong()}" : null;

        /// <summary>
        /// Who sells a ship or a facility, or null. The list of `assets` has what is only lent to the player too. The server
        /// names the claims on a thing to those alone who act for its owner.
        /// </summary>
        private static string AssetSeller(JsonNode row) => SellerOf(row,
            row["encumbrances"].AsArray() != null ? row["owner"]["id"] : JsonNode.Null);

        /// <summary>The lots that no listing holds, each with who sells it.</summary>
        internal static IEnumerable<(JsonNode Row, string Seller)> LotsForSale(JsonNode lots) =>
            TacSimFeedWords.Rows(lots).Where(row => !IsTrue(row, "is_listed") && IsText(row, "lot")).Select(row => (row, SellerOf(row, row["organization_id"]))).Where(one => one.Item2 != null);

        /// <summary>From `assets` the ships and the facilities of the player and of an organization that they act for, each with who sells it.</summary>
        internal static IEnumerable<(JsonNode Row, string Seller)> AssetsForSale(JsonNode assets) =>
            TacSimFeedWords.Rows(assets).Where(row => (row.Str("kind") == "ship" || row.Str("kind") == "facility") && IsText(row, "object_id"))
                .Where(row => row.Str("lifecycle") == "active" && !IsTrue(row, "is_frozen")).Select(row => (row, AssetSeller(row))).Where(one => one.Item2 != null);
    }
}
