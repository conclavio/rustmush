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

        /// <summary>The rows of `lots`.</summary>
        /// <param name="own">The buttons of the window itself beside a lot, from its row.</param>
        /// <param name="parts">How many to split off a lot, or null for the half of it.</param>
        public static List<TacSimActCard> LotCards(JsonNode lots, Func<JsonNode, IEnumerable<TacSimAct>> own, Func<string, int?> parts)
        {
            var rows = TacSimFeedWords.Rows(lots);
            return rows.ConvertAll(row =>
            {
                string lot = LotIn(row);
                string what = $"{Plain(row, "quantity")} × {Plain(row, "good_label")}, grade {Plain(row, "grade")}";
                var lines = new List<string> { $"{Plain(row, "lot")}, in {Plain(row, "vault_name")}{Whose(row, string.Empty, name => $", of {name}")}." };
                if (IsTrue(row, "is_listed")) lines.Add("A listing that sells it holds it.");
                else if (!IsFalse(row, "is_listed")) lines.Add($"Whether a listing holds it {(IsNullField(row, "is_listed") ? "cannot be read" : $"is {Unknown}")}.");
                if (!IsNullField(row, "lost_ship_id")) lines.Add(row.ContainsKey("lost_ship_id") ? "It is aboard a lost ship." : $"Whether it is aboard a lost ship is {Unknown}.");

                var split = PortGateButton.From(row, "can_split");
                long quantity = row.Long("quantity");
                bool canSplit = split.Interactable && quantity > 1;
                long part = Math.Min(quantity - 1, Math.Max(1, parts(lot) ?? quantity / 2));
                var others = AlikeOf(row, rows);
                var merge = PortGateButton.From(row, "can_merge");
                var acts = own(row).Concat(new[]
                {
                    TacSimAct.From(canSplit ? $"SPLIT OFF {part}" : "SPLIT", split, lot != null && canSplit ? SplitCommand(row, part) : null),
                    merge.Interactable && others.Count == 0
                        ? TacSimAct.Off("MERGE", "The lot to merge it with is not in the list.")
                        : TacSimAct.From(merge.Interactable ? $"MERGE WITH {others.Count} ALIKE" : "MERGE", merge,
                            MergeCommand(row, others)),
                    Ends("DISSOLVE", PortGateButton.From(row, "can_dissolve"), lot == null ? null : $"@inv/dissolve {lot}", $"turns {what} into a mere quantity")
                });
                return Card(what, lines, acts);
            });
        }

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

        /// <summary>Both of them as the older form for an ask offers them.</summary>
        public static TacSimChoices SaleChoices(PortSectionView lots, PortSectionView assets) => TacSimChoices.ChoicesOf(new[] { lots, assets },
            LotsForSale(lots.Data).Select(one => new TacSimChoice
                {
                    Value = one.Row.Str("lot"), Seller = one.Seller,
                    Label = $"{Plain(one.Row, "quantity")} × {Plain(one.Row, "good_label")}, grade {Plain(one.Row, "grade")}, in {Plain(one.Row, "vault_name")}{TacSimVaults.Of(one.Row)}"
                })
                .Concat(AssetsForSale(assets.Data).Select(one => new TacSimChoice { Value = one.Row.Str("object_id"), Seller = one.Seller, Label = $"{Plain(one.Row, "object_name")} ({Plain(one.Row, "object_id")}){TacSimVaults.OwnerOf(one.Row)}" })),
            "Choose what to sell", "You have nothing to sell");
    }
}
