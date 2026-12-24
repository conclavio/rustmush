using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;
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
        private static string IdOf(JsonNode row, string key) => row[key].IsNumber || IsText(row, key) ? Plain(row, key) : null;

        private static string Of(JsonNode row) => Whose(row, string.Empty, name => $", of {name}");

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

        // ---- Lists to choose from -----------------------------------------------------------------------

        private static TacSimChoices ChoicesOf(PortSectionView[] views, IEnumerable<TacSimChoice> rows, string prompt, string none)
        {
            var found = rows.ToList();
            var more = views.Where(view => view.Data != null)
                .SelectMany(view => new[] { view.Data.Bool("record_unreadable") ? "A record cannot be read, so there can be more." : null, TacSimFeedWords.CutLine(view.Data) })
                .Where(line => line != null).Distinct().ToList();
            bool unread = views.Any(view => view.State != PortSectionState.NotHere && view.Data?["rows"].AsArray() == null);
            return new TacSimChoices
            {
                Rows = found,
                More = more.Count > 0 ? string.Join(" ", more) : null,
                Hint = found.Count > 0 ? prompt
                    : views.Any(view => view.State == PortSectionState.Loading) ? "Not read yet"
                    : unread || more.Count > 0 ? "It could not be read"
                    : none
            };
        }

        /// <summary>The vaults that a thing can be put into. Nothing goes into a frozen one.</summary>
        public static TacSimChoices VaultChoices(PortSectionView vaults) => ChoicesOf(new[] { vaults },
            TacSimFeedWords.Rows(vaults.Data).Where(row => row["vault_id"].IsNumber && row.Str("status") != "frozen")
                .Select(row => new TacSimChoice { Value = Plain(row, "vault_id"), Label = $"{Plain(row, "vault_name")} (#{Plain(row, "vault_id")}){Of(row)}" }),
            "Choose a vault", "You have no vault");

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
        public static TacSimChoices SaleChoices(PortSectionView lots, PortSectionView assets) => ChoicesOf(new[] { lots, assets },
            TacSimFeedWords.Rows(lots.Data).Where(row => !IsTrue(row, "is_listed") && IsText(row, "lot"))
                .Select(row => new TacSimChoice
                {
                    Value = row.Str("lot"),
                    Seller = SellerOf(row, row["organization_id"]),
                    Label = $"{Plain(row, "quantity")} × {Plain(row, "good_label")}, grade {Plain(row, "grade")}, in {Plain(row, "vault_name")}{Of(row)}"
                })
                .Concat(TacSimFeedWords.Rows(assets.Data).Where(row => (row.Str("kind") == "ship" || row.Str("kind") == "facility") && IsText(row, "object_id"))
                    .Where(row => row.Str("lifecycle") == "active" && !IsTrue(row, "is_frozen"))
                    .Select(row => new TacSimChoice
                    {
                        Value = row.Str("object_id"),
                        Seller = AssetSeller(row),
                        Label = $"{Plain(row, "object_name")} ({Plain(row, "object_id")})" +
                            (IsTrue(row, "is_personal") ? string.Empty : $", of {Plain(row["owner"], "name", "an owner who is hidden from you")}")
                    }))
                .Where(choice => choice.Seller != null),
            "Choose what to sell", "You have nothing to sell");
    }

    internal sealed class TacSimChoice
    {
        /// <summary>The word that the command takes.</summary>
        public string Value = string.Empty;
        /// <summary>What the player reads. Plain text.</summary>
        public string Label;
        /// <summary>
        /// The organization that sells it, as `as=` takes it. Empty for the player's own. Null for what is not for sale.
        /// </summary>
        public string Seller;
    }

    /// <summary>What a list to choose from holds.</summary>
    internal sealed class TacSimChoices
    {
        /// <summary>What stands there before the player chooses, or why there is nothing to choose.</summary>
        public string Hint = "Not read yet";
        public List<TacSimChoice> Rows = new List<TacSimChoice>();
        /// <summary>What stands under the rows: that there are more. Or null.</summary>
        public string More;
    }

    /// <summary>
    /// A list to choose from, in place of a field for the number of a vault or a lot (doc 53 unit CL.54a): a button that shows
    /// what is chosen, and opens the rows. The twin is `ChoiceBox.svelte`.
    /// </summary>
    internal sealed class TacSimChoiceList
    {
        private readonly Button _button;
        private readonly GameObject _list;
        private readonly TacSimActRows _rows;
        private readonly Action _chosen;
        private TacSimChoices _choices = new TacSimChoices();
        private string _wanted = string.Empty;

        public TacSimChoiceList(Button button, GameObject list, TacSimActRows rows, Action chosen)
        {
            _button = button;
            _list = list;
            _rows = rows;
            _chosen = chosen;
            Close();
            Draw(_choices);
        }

        /// <summary>What is chosen. One without a value before a choice, and when what was chosen is gone from the list.</summary>
        public TacSimChoice Chosen => _choices.Rows.Find(row => row.Value == _wanted) ?? new TacSimChoice();
        /// <summary>The word that the command takes, or empty.</summary>
        public string Value => Chosen.Value;
        public bool IsOpen => _list.activeSelf;
        /// <summary>What stands on the button.</summary>
        public string Shown => _button.GetComponentInChildren<Text>().text;
        internal List<Button> Buttons => _rows.Buttons("CHOOSE");

        public void Toggle()
        {
            _list.SetActive(!_list.activeSelf);
            _list.transform.SetAsLastSibling();
        }

        public void Close() => _list.SetActive(false);

        public void Choose(string value)
        {
            _wanted = value ?? string.Empty;
            Close();
            Draw(_choices);
            _chosen();
        }

        public void Draw(TacSimChoices choices)
        {
            _choices = choices;
            _button.GetComponentInChildren<Text>().text = Chosen.Label ?? choices.Hint;
            var cards = new List<TacSimActCard> { new TacSimActCard(MushProtocol.EscapeUnityRichText(choices.Hint), new TacSimAct { Label = "BACK", Local = Close }) };
            cards.AddRange(choices.Rows.Select(row => new TacSimActCard(MushProtocol.EscapeUnityRichText(row.Label), new TacSimAct { Label = "CHOOSE", Local = () => Choose(row.Value) })));
            _rows.Draw(cards, choices.More);
        }
    }
}
