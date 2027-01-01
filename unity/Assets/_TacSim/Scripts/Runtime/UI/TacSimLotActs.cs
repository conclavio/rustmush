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

        /// <summary>The rows of `lots`.</summary>
        /// <param name="own">The buttons of the window itself beside a lot, from its row.</param>
        /// <param name="parts">How many to split off a lot, or null for the half of it.</param>
        public static List<TacSimActCard> LotCards(JsonNode lots, Func<JsonNode, IEnumerable<TacSimAct>> own, Func<string, int?> parts)
        {
            var rows = TacSimFeedWords.Rows(lots);
            string LotIn(JsonNode row) => LotWord.IsMatch(row.Str("lot", string.Empty)) ? row.Str("lot") : null;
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
                bool Alike(JsonNode other, string key) => row.ContainsKey(key) && other.ContainsKey(key) && row[key].ToJson() == other[key].ToJson();
                var others = rows.Where(other => !ReferenceEquals(other, row) && IsTrue(other, "can_merge") && LotIn(other) != null &&
                    Alike(other, "vault_id") && Alike(other, "good") && Alike(other, "grade")).Take(MergeMost - 1).ToList();
                var merge = PortGateButton.From(row, "can_merge");
                var acts = own(row).Concat(new[]
                {
                    TacSimAct.From(canSplit ? $"SPLIT OFF {part}" : "SPLIT", split, lot != null && canSplit ? $"@inv/split {lot}={part}" : null),
                    merge.Interactable && others.Count == 0
                        ? TacSimAct.Off("MERGE", "The lot to merge it with is not in the list.")
                        : TacSimAct.From(merge.Interactable ? $"MERGE WITH {others.Count} ALIKE" : "MERGE", merge,
                            lot == null ? null : $"@inv/merge {string.Join(",", new[] { lot }.Concat(others.Select(LotIn)))}"),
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

        /// <summary>
        /// What the player can offer for sale, each with who sells it: the lots that no listing holds, and from `assets` the
        /// ships and the facilities of the player and of an organization that they act for.
        /// </summary>
        public static TacSimChoices SaleChoices(PortSectionView lots, PortSectionView assets) => TacSimChoices.ChoicesOf(new[] { lots, assets },
            TacSimFeedWords.Rows(lots.Data).Where(row => !IsTrue(row, "is_listed") && IsText(row, "lot"))
                .Select(row => new TacSimChoice
                {
                    Value = row.Str("lot"),
                    Seller = SellerOf(row, row["organization_id"]),
                    Label = $"{Plain(row, "quantity")} × {Plain(row, "good_label")}, grade {Plain(row, "grade")}, in {Plain(row, "vault_name")}{TacSimVaults.Of(row)}"
                })
                .Concat(TacSimFeedWords.Rows(assets.Data).Where(row => (row.Str("kind") == "ship" || row.Str("kind") == "facility") && IsText(row, "object_id"))
                    .Where(row => row.Str("lifecycle") == "active" && !IsTrue(row, "is_frozen"))
                    .Select(row => new TacSimChoice
                    {
                        Value = row.Str("object_id"),
                        Seller = AssetSeller(row),
                        Label = $"{Plain(row, "object_name")} ({Plain(row, "object_id")}){TacSimVaults.OwnerOf(row)}"
                    }))
                .Where(choice => choice.Seller != null),
            "Choose what to sell", "You have nothing to sell");
    }
}
