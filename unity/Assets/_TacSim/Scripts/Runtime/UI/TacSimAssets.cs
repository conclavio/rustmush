using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimTreasury;
using static TacSim.UI.TacSimVaults;

namespace TacSim.UI
{
    /// <summary>
    /// What the assets and the unit grants show (doc 53 unit CL.54b), from `assets` of `port.finance` and `unit_grants` of
    /// `port.fleet`. The server decides what a player may do. A field that is not there is unknown, never "no". The twin is
    /// `web/src/lib/tacsim/assets.ts`, and both say the same words.
    /// </summary>
    internal static class TacSimAssets
    {
        public const string FleetFeed = "port.fleet";
        public const string NoAssets = "You hold title to nothing, and nothing is lent to you.";
        public const string NoGrants = "You gave no grant, and nobody gave you one.";
        public const string GrantsNote =
            "An organization can let you use its ship or rig without a grant, and a grant allows nothing any more when its unit has changed hands. Check Access asks the game.";
        /// <summary>How long after its command a grant is in the list, in seconds.</summary>
        public const float GrantLandsSeconds = 2f;
        private const string Unknown = TacSimFeedWords.Unknown;

        /// <summary>A thing with its number.</summary>
        private static string Named(JsonNode row, string what) => $"{Plain(row, what + "_name")} ({Plain(row, what + "_id")})";
        private static string EndOf(JsonNode row, JsonNode frame) => When("utc", row["until_utc"], frame);

        // ---- Assets -------------------------------------------------------------------------------------

        private static string KindWords(JsonNode row)
        {
            switch (row.Str("kind"))
            {
                case "ship": return "a ship";
                case "rig": return "a rig";
                case "core": return "a governed core";
                case "facility": return "a facility";
                case "other": return string.Empty;
                default: return Unknown;
            }
        }

        /// <summary>One claim on an asset, for those whom the server tells of it.</summary>
        private static string ClaimLine(JsonNode claim)
        {
            string to = Party(claim["to"]), contract = $"contract #{Plain(claim, "contract_id")}";
            switch (claim.Str("kind"))
            {
                case "lien": return $"Claim: it stands for {Plain(claim, "amount_text")} owed to {to}.";
                case "dispute": return $"Claim: {to} says that it is theirs, for the reason \"{Plain(claim, "reason")}\".";
                case "lease": return $"Claim: {to} leases it out under {contract}.";
                case "collateral": return $"Claim: it is pledged under {contract}.";
                default: return $"Claim: what it is about is {Unknown}.";
            }
        }

        /// <summary>The state of an asset. Nothing here calls it clear: a covert report is not told to everybody.</summary>
        private static List<string> AssetLines(JsonNode row, JsonNode frame)
        {
            var lines = new List<string>();
            string lifecycle = row.Str("lifecycle");
            if (lifecycle != "active") lines.Add(lifecycle == "abandoned" ? "Its owner gave it up." : $"Whether its owner gave it up is {Unknown}.");
            if (!IsFalse(row, "is_frozen")) lines.Add(IsTrue(row, "is_frozen") ? "It is frozen: nothing can be done with its title." : $"Whether it is frozen is {Unknown}.");
            var loan = row["assignment"];
            if (!row.ContainsKey("assignment")) lines.Add($"Whether somebody has it on loan is {Unknown}.");
            else if (!loan.IsNull)
            {
                string purposeWords = IsNullField(loan, "purpose") || loan.Str("purpose") == string.Empty ? string.Empty : $", for \"{Plain(loan, "purpose")}\"";
                string ends = IsNullField(loan, "until_utc") ? string.Empty : $"is meant to end {EndOf(loan, frame)}, and ";
                lines.Add($"{Party(loan["to"])} has it on loan{purposeWords}. The loan {ends}stays until the owner takes it back.");
            }
            var stolen = row["stolen"];
            if (!row.ContainsKey("stolen")) lines.Add($"Whether it is reported stolen is {Unknown}.");
            else if (!stolen.IsNull)
            {
                string reason = stolen.Str("reason") == string.Empty ? "no reason given" : Plain(stolen, "reason", "no reason given");
                lines.Add($"{Party(stolen["reported_by"])} reported it stolen ({Plain(stolen, "visibility")}): {reason}.");
            }
            if (!row["encumbrance_count"].IsNumber) lines.Add($"How many claims stand on it is {Unknown}.");
            else if (row.Long("encumbrance_count") > 0)
            {
                long count = row.Long("encumbrance_count");
                lines.Add($"{(count == 1 ? "1 claim stands" : $"{count} claims stand")} on it. While one does, nobody can transfer it, give it up or write it off.");
                var claims = row["encumbrances"].AsArray();
                if (claims != null) lines.AddRange(claims.Select(ClaimLine));
                else lines.Add(IsNullField(row, "encumbrances") ? "What they are is told to those who act for its owner." : $"What they are is {Unknown}.");
            }
            return lines;
        }

        /// <summary>The buttons that put an asset into a vault, one for each vault that takes it now.</summary>
        private static List<TacSimAct> DepositActs(JsonNode row)
        {
            var gate = PortGateButton.From(row, "can_deposit");
            var into = row["deposit_into"].AsArray() ?? new List<JsonNode>();
            if (!gate.Interactable) return new List<TacSimAct> { TacSimAct.From("DEPOSIT", gate, null) };
            if (into.Count == 0) return new List<TacSimAct> { TacSimAct.Off("DEPOSIT", "The server did not say where it can go.") };
            return into.ConvertAll(vault =>
            {
                string command = TacSimEconomyParsers.FormatVaultDepositCommand(IdOf(row, "object_id"), IdOf(vault, "vault_id"));
                string contract = $"contract #{Plain(vault, "contract_id")}";
                // The other party's vault has no name for the player, and they cannot take the thing out of it.
                if (IsNullField(vault, "vault_name"))
                {
                    string to = $"the vault of {contract} (#{Plain(vault, "vault_id")})";
                    return Ends($"HAND OVER INTO {to}", gate, command, $"hands {Named(row, "object")} over into {to}, which is not yours");
                }
                string asked = vault["contract_id"].IsNumber ? $", for {contract}" : string.Empty;
                return TacSimAct.From($"PUT INTO {Plain(vault, "vault_name")} (#{Plain(vault, "vault_id")}){asked}", gate, command);
            });
        }

        /// <summary>
        /// The rows of `assets`, and below each one a row for each vault that takes it now: the buttons of a row stand side by
        /// side, and the names of many vaults would be cut.
        /// </summary>
        /// <param name="who">Who is to have it on loan, as the player typed it.</param>
        public static List<TacSimActCard> AssetCards(JsonNode assets, JsonNode frame, string who, string purpose) => TacSimFeedWords.Rows(assets).SelectMany(row =>
        {
            string id = IdOf(row, "object_id"), thing = Named(row, "object"), kind = KindWords(row);
            string holder = Party(row["assignment"]["to"]);
            var assign = PortGateButton.From(row, "can_assign");
            string lend = TacSimEconomyParsers.FormatAssetAssignCommand(id, who, purpose);
            var acts = new List<TacSimAct>
            {
                assign.Interactable && lend.Length == 0
                    ? TacSimAct.Off("ASSIGN", "Give the one who is to have it, as #number, a name without spaces, or org:name.")
                    : TacSimAct.From("ASSIGN", assign, lend, IsNullField(row, "assignment") ? null : $"takes {thing} from {holder} and lends it to {(who ?? string.Empty).Trim()}"),
                Ends("UNASSIGN", PortGateButton.From(row, "can_unassign"), TacSimEconomyParsers.FormatAssetUnassignCommand(id), $"takes {thing} back from {holder}")
            };
            var into = DepositActs(row);
            bool isOff = into.Count == 1 && !into[0].IsOn;
            if (isOff) acts.AddRange(into);
            var main = Card($"{thing}{OwnerOf(row)}{(kind.Length > 0 ? $" — {kind}" : string.Empty)}", AssetLines(row, frame), acts);
            return isOff ? new[] { main } : into.Select(act => new TacSimActCard(MushProtocol.EscapeUnityRichText(thing), act)).Prepend(main);
        }).ToList();

        // ---- Unit grants --------------------------------------------------------------------------------

        /// <summary>What a grant lets somebody do.</summary>
        private static string UseWords(string capability)
        {
            string id = capability.StartsWith("unit.") ? capability.Substring("unit.".Length) : capability;
            string label = TacSimEconomyParsers.UnitGrantCapabilities.FirstOrDefault(use => use.id == id).label;
            return label ?? id.Replace('_', ' ');
        }

        private static string Listed(JsonNode units) => string.Join(", ", (units.AsArray() ?? new List<JsonNode>()).Select(unit => Named(unit, "unit")));

        /// <summary>The units of a grant. One can be for whatever an organization controls.</summary>
        private static string UnitsOf(JsonNode grant)
        {
            if (IsNullField(grant, "units") && !grant["every_unit_of"].IsNull)
            {
                string but = Listed(grant["except_units"]);
                return $"every unit of {Party(grant["every_unit_of"])}{(but.Length > 0 ? $" but {but}" : string.Empty)}";
            }
            string units = Listed(grant["units"]);
            return units.Length > 0 ? units : Unknown;
        }

        private static string GivenTo(JsonNode grant)
        {
            var to = grant["given_to"];
            return to.Str("kind") == "mission_leader" ? $"whoever leads mission #{Plain(to, "id")}" : Party(to);
        }

        /// <summary>The rows of `unit_grants`.</summary>
        public static List<TacSimActCard> GrantCards(JsonNode grants, JsonNode frame) => TacSimFeedWords.Rows(grants).ConvertAll(row =>
        {
            string use = UseWords(Plain(row, "capability")), units = UnitsOf(row), to = GivenTo(row);
            var lines = new List<string> { $"{Party(row["given_by"])} gave it to {to}." };
            if (IsTrue(row, "is_expired")) lines.Add("It has ended, and allows nothing any more.");
            else lines.Add(IsNullField(row, "until_utc") ? "It has no end of its own." : $"It ends {EndOf(row, frame)}.");
            if (IsTrue(row, "is_delegable")) lines.Add("Whoever has it may lend it on.");
            if (IsTrue(row, "is_return_only")) lines.Add("The unit may be brought back after it has ended.");
            return Card($"Grant #{Plain(row, "grant_id")}: {use} — {units}", lines, new[]
            {
                Ends("REVOKE", PortGateButton.From(row, "can_revoke"), TacSimEconomyParsers.FormatUnitGrantRevokeCommand(IdOf(row, "grant_id")), $"takes back from {to}: {use}, on {units}")
            });
        });

        private static string OfferKey(JsonNode offer) => $"{Plain(offer, "unit_id")} {Plain(offer, "parent_id", string.Empty)}".Trim();
        private static List<JsonNode> OffersIn(JsonNode grants) => TacSimFeedWords.Rows(grants?["can_lend"]);
        private static JsonNode OfferOf(JsonNode grants, string unit) => OffersIn(grants).Find(offer => OfferKey(offer) == unit);
        private static List<string> UsesOf(JsonNode offer) => (offer?["capabilities"].AsArray() ?? new List<JsonNode>()).ConvertAll(use => use.AsString(Unknown));
        private static JsonNode ParentOf(JsonNode grants, JsonNode offer) =>
            offer["parent_id"].IsNumber ? TacSimFeedWords.Rows(grants).Find(row => row["grant_id"].IsNumber && row.Long("grant_id") == offer.Long("parent_id")) : null;

        /// <summary>What the player can lend now. A unit has a row for each grant that the loan can rest on.</summary>
        public static TacSimChoices LendChoices(PortSectionView grants)
        {
            var rows = OffersIn(grants.Data).Select(offer => new TacSimChoice
            {
                Value = OfferKey(offer),
                Label = $"{Named(offer, "unit")}{(IsNullField(offer, "parent_id") ? string.Empty : $", by grant #{Plain(offer, "parent_id")}")}: {string.Join(", ", UsesOf(offer).Select(UseWords))}"
            });
            var view = grants.Data == null ? grants : new PortSectionView(PortSectionState.Data, grants.Data["can_lend"]);
            return ChoicesOf(new[] { view }, rows, "Choose what to lend", "You have nothing to lend now");
        }

        /// <summary>The uses of the unit that is chosen.</summary>
        public static TacSimChoices LendUses(JsonNode grants, string unit) => new TacSimChoices
        {
            Hint = "Choose what for",
            Rows = UsesOf(OfferOf(grants, unit)).ConvertAll(use => new TacSimChoice { Value = use, Label = UseWords(use) })
        };

        /// <summary>Whether a loan of the chosen unit can say that it may be brought back afterwards. A grant passes on only what it says itself.</summary>
        public static bool TakesReturnOnly(JsonNode grants, string unit)
        {
            var offer = OfferOf(grants, unit);
            if (offer == null) return false;
            if (IsNullField(offer, "parent_id")) return true;
            var parent = ParentOf(grants, offer);
            return parent != null && IsTrue(parent, "is_return_only");
        }

        /// <summary>The form that lends a unit, as a row of the desk.</summary>
        public static TacSimActCard LendCard(JsonNode grants, JsonNode frame, TacSimLendForm form)
        {
            TacSimActCard Of(TacSimAct act) => Card("Lend a ship or a rig", new string[0], new[] { act });
            var offer = OfferOf(grants, form.Unit);
            if (offer == null) return Of(TacSimAct.Off("LEND", "Choose what to lend."));
            if (!UsesOf(offer).Contains(form.Use)) return Of(TacSimAct.Off("LEND", "Choose what for."));
            bool isOwn = IsNullField(offer, "parent_id");
            string command = TacSimEconomyParsers.FormatUnitGrantIssueCommand(IdOf(offer, "unit_id"), form.Who, form.Use, form.Delegate, 0L,
                isOwn ? null : Plain(offer, "parent_id"), form.ReturnOnly && TakesReturnOnly(grants, form.Unit));
            if (command.Length == 0) return Of(TacSimAct.Off("LEND", "Give the number of the person who gets it."));
            var parent = ParentOf(grants, offer);
            string end = parent != null && parent["until_utc"].IsNumber ? $" {EndOf(parent, frame)}" : string.Empty;
            string ends = isOwn ? "until you revoke it" : $"until you revoke it or grant #{Plain(offer, "parent_id")} ends{end}";
            // Without the parent the command is refused, and nobody can tell why.
            return Of(Ends("LEND", new PortGateButton(true, true, null), command,
                $"lends {Named(offer, "unit")} to #{form.Who.Trim().TrimStart('#')} for {UseWords(form.Use)}, {ends}{(form.Delegate ? ", and they may lend it on" : string.Empty)}",
                offer.ContainsKey("parent_id")));
        }

        // ---- Check Access -------------------------------------------------------------------------------

        /// <summary>The ships and rigs that the player can ask about: what they own or have, what they crew, and what a grant names.</summary>
        public static TacSimChoices CheckUnits(PortSectionView assets, PortSectionView hulls, PortSectionView grants)
        {
            var units = TacSimFeedWords.Rows(assets.Data).Where(row => row.Str("kind") == "ship" || row.Str("kind") == "rig").Select(row => (row, what: "object"))
                .Concat(TacSimFeedWords.Rows(hulls.Data).Select(row => (row, what: "hull")))
                .Concat(TacSimFeedWords.Rows(grants.Data).SelectMany(row => row["units"].AsArray() ?? new List<JsonNode>()).Select(row => (row, what: "unit")))
                .Where(unit => IsText(unit.row, unit.what + "_id"))
                .GroupBy(unit => unit.row.Str(unit.what + "_id"))
                .Select(same => new TacSimChoice { Value = same.Key, Label = Named(same.First().row, same.First().what) });
            return ChoicesOf(new[] { assets, hulls, grants }, units, "Choose a ship or a rig", "You have no ship and no rig");
        }

        public static TacSimChoices CheckUses() => new TacSimChoices
        {
            Hint = "Choose what for",
            Rows = TacSimEconomyParsers.UnitGrantCapabilities.Select(use => new TacSimChoice { Value = "unit." + use.id, Label = use.label }).ToList()
        };
    }

    /// <summary>What the player chose and typed to lend a unit.</summary>
    internal sealed class TacSimLendForm
    {
        /// <summary>The row of `can_lend`, as <see cref="TacSimAssets.LendChoices"/> names it.</summary>
        public string Unit = string.Empty;
        public string Use = string.Empty;
        public string Who = string.Empty;
        public bool Delegate;
        public bool ReturnOnly;
    }
}
