using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// What the vaults and the cargo of a lost ship show (doc 53 unit CL.54a), from `vaults` and `lots` of `port.finance`.
    /// The server decides what a player may do. A field that is not there is unknown, never "no". The twin is
    /// `web/src/lib/tacsim/vaults.ts`, and both say the same words.
    /// </summary>
    internal static class TacSimVaults
    {
        public const string NoVaults = "You have no vault.";
        public const string NoLostCargo = "No lot of yours lies aboard a lost ship.";
        private const string Unknown = TacSimFeedWords.Unknown;

        /// <summary>The number of a thing or a vault as a command takes it, or null.</summary>
        internal static string IdOf(JsonNode row, string key) => row[key].IsNumber || IsText(row, key) ? Plain(row, key) : null;

        internal static string Of(JsonNode row) => Whose(row, string.Empty, name => $", of {name}");

        /// <summary>What a vault is, in words. Empty for one that is nothing special.</summary>
        private static string KindWords(JsonNode row)
        {
            string hold = $"the hold of the {Plain(row, "hull_name")}";
            switch (row.Str("kind"))
            {
                case "hold": return hold;
                case "lost_ship": return $"{hold}, which is lost";
                case "locker": return "a locker";
                case "scrap": return "what a workshop left there";
                case "order_escrow": return "the goods of an order";
                case "other": return string.Empty;
                default: return Unknown;
            }
        }

        /// <summary>
        /// The rows of `vaults`, and below each one a row for each thing in it: the buttons of a row stand side by side, and
        /// the names of many things would be cut.
        /// </summary>
        public static List<TacSimActCard> VaultCards(JsonNode vaults) => TacSimFeedWords.Rows(vaults).SelectMany(row =>
        {
            string id = Plain(row, "vault_id"), name = Plain(row, "vault_name"), kind = KindWords(row);
            bool lost = row.Str("kind") == "lost_ship";
            var lines = new List<string>();
            string status = row.Str("status");
            if (status != "active") lines.Add(status == "frozen" ? "Staff have frozen it: nothing goes in or out." : $"Whether it is frozen is {Unknown}.");
            if (lost)
            {
                lines.Add(IsNullField(row, "last_seen")
                    ? "You may not know where she was last seen."
                    : $"She was last seen at {Plain(row["last_seen"], "place_name")}.");
            }
            lines.Add(IsTrue(row, "has_goods") ? "Goods lie in it."
                : IsFalse(row, "has_goods") ? "No goods lie in it."
                : $"Whether goods lie in it {(IsNullField(row, "has_goods") ? "cannot be read" : $"is {Unknown}")}.");
            if (lost && !IsFalse(row, "has_goods")) lines.Add("Only what lies there as a lot can be brought in. The lots are in the list below.");
            var objects = row["objects"]["rows"].AsArray();
            if (objects == null) lines.Add($"Whether anything else lies in it {(IsNullField(row, "objects") ? "cannot be read" : $"is {Unknown}")}.");
            string cut = objects == null ? null : TacSimFeedWords.CutLine(row["objects"]);
            if (cut != null) lines.Add(cut);
            // A vault that stays has no button to close it, and says why.
            var close = PortGateButton.From(row, "can_close");
            bool stays = IsFalse(row, "can_close") && !string.IsNullOrEmpty(close.Reason);
            if (stays) lines.Add(close.Reason);

            string vault = IdOf(row, "vault_id");
            var acts = new List<TacSimAct>
            {
                TacSimAct.Free("POOL LEDGER", TacSimEconomyParsers.FormatInvShowCommand(vault)),
                TacSimAct.Free("RESERVATIONS", TacSimEconomyParsers.FormatInvReservationsCommand(vault))
            };
            if (!stays) acts.Add(Ends("CLOSE", close, TacSimEconomyParsers.FormatVaultCloseCommand(vault), $"closes the vault {name} (#{id}) for good"));
            var things = (objects ?? new List<JsonNode>()).Select(thing =>
            {
                string what = $"{Plain(thing, "object_name")} ({Plain(thing, "object_id")})";
                return new TacSimActCard(MushProtocol.EscapeUnityRichText($"It holds {what}."), TacSimAct.From(
                    $"WITHDRAW {what}", PortGateButton.From(thing, "can_withdraw"),
                    TacSimEconomyParsers.FormatVaultWithdrawCommand(IdOf(thing, "object_id"), vault)));
            });
            return things.Prepend(Card($"#{id} {name}{Of(row)}{(kind.Length > 0 ? $" — {kind}" : string.Empty)}", lines, acts));
        }).ToList();

        /// <summary>The lots that lie aboard a lost ship, each with the vaults that it can be brought into.</summary>
        /// <param name="vaults">Has the names of the ships.</param>
        public static List<TacSimActCard> LostCargoCards(JsonNode lots, JsonNode vaults) =>
            TacSimFeedWords.Rows(lots).FindAll(row => IsText(row, "lost_ship_id")).ConvertAll(row =>
            {
                string ship = row.Str("lost_ship_id");
                var hold = TacSimFeedWords.Rows(vaults).Find(vault => vault.Str("hull_id") == ship);
                string what = $"{Plain(row, "quantity")} × {Plain(row, "good_label")}, grade {Plain(row, "grade")}";
                var gate = PortGateButton.From(row, "can_recover");
                var into = row["recover_into"].AsArray() ?? new List<JsonNode>();
                var acts = !gate.Interactable ? new List<TacSimAct> { TacSimAct.From("BRING IN", gate, null) }
                    : into.Count == 0 ? new List<TacSimAct> { TacSimAct.Off("BRING IN", "The server did not say where it can go.") }
                    : into.ConvertAll(vault =>
                    {
                        string to = $"{Plain(vault, "vault_name")} (#{Plain(vault, "vault_id")})";
                        return Ends($"BRING INTO {to}", gate,
                            TacSimEconomyParsers.FormatInvSalvageRecoverCommand(ship, IdOf(row, "vault_id"), row.Str("lot"), IdOf(vault, "vault_id")),
                            $"brings {what}, into {to}");
                    });
                return Card(what, new[] { $"{Plain(row, "lot")}, aboard {(hold != null ? $"the {Plain(hold, "hull_name")}" : $"a lost ship ({ship})")}{Of(row)}." }, acts);
            });

        /// <summary>The owner of an asset that is not the player's.</summary>
        internal static string OwnerOf(JsonNode row) =>
            IsTrue(row, "is_personal") ? string.Empty : $", of {Plain(row["owner"], "name", "an owner who is hidden from you")}";
    }
}
