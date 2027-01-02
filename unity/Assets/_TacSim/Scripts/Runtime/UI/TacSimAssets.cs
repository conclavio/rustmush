using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The words for the things and the loans (doc 53 unit CL.54b), from `assets` of `port.finance` and `unit_grants` of `port.fleet`. What their rows and their
    /// acts are is in <see cref="TacSimThingRows"/>. A field that is not there is unknown, never "no".
    /// </summary>
    internal static class TacSimAssets
    {
        public const string FleetFeed = "port.fleet";
        public const string NoAssets = "You hold title to nothing, and nothing is lent to you.";
        public const string NoGrants = "You lent no ship and no rig, and nobody lent you one.";
        /// <summary>How long after its command a loan is in the list, in seconds.</summary>
        public const float GrantLandsSeconds = 2f;
        private const string Unknown = TacSimFeedWords.Unknown;

        // ---- Things -----------------------------------------------------------------------------------------------------

        /// <summary>What kind of thing it is, as the first word of its row.</summary>
        internal static string KindOf(JsonNode row)
        {
            switch (row.Str("kind"))
            {
                case "ship": return "Ship";
                case "rig": return "Rig";
                case "core": return "Core";
                case "facility": return "Facility";
                case "other": return "Thing";
                default: return TacSimFeedWords.Capital(Unknown);
            }
        }

        /// <summary>One claim on a thing, for those whom the server tells of it.</summary>
        private static string ClaimLine(JsonNode claim)
        {
            string to = Party(claim["to"]), contract = $"contract #{Plain(claim, "contract_id")}";
            switch (claim.Str("kind"))
            {
                case "lien": return $"Claim: it stands for {TacSimMoneyWords.Amount(claim, "amount")} owed to {to}.";
                case "dispute": return $"Claim: {to} says that it is theirs, for the reason \"{Plain(claim, "reason")}\".";
                case "lease": return $"Claim: {to} leases it out under {contract}.";
                case "collateral": return $"Claim: it is pledged under {contract}.";
                default: return $"Claim: what it is about is {Unknown}.";
            }
        }

        /// <summary>All that is told of the state of a thing. Nothing here calls it clear: a covert report is not told to everybody.</summary>
        internal static List<string> LinesOf(JsonNode row, JsonNode frame, double passed)
        {
            var lines = new List<string>();
            string lifecycle = row.Str("lifecycle");
            if (lifecycle != "active") lines.Add(lifecycle == "abandoned" ? "Its owner gave it up." : $"Whether its owner gave it up is {Unknown}.");
            if (!IsFalse(row, "is_frozen")) lines.Add(IsTrue(row, "is_frozen") ? "It is frozen: nothing can be done with its title." : $"Whether it is frozen is {Unknown}.");
            var loan = row["assignment"];
            if (!row.ContainsKey("assignment")) lines.Add($"Whether somebody has it on loan is {Unknown}.");
            else if (!loan.IsNull)
            {
                string purpose = IsText(loan, "purpose") && loan.Str("purpose").Length > 0 ? $", for \"{loan.Str("purpose")}\"" : string.Empty;
                lines.Add($"{Party(loan["to"])} has it on loan{purpose}. The loan {EndOfLoan(loan, frame, passed)}stays until the owner takes it back.");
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

        private static string EndOfLoan(JsonNode loan, JsonNode frame, double passed)
        {
            if (IsNullField(loan, "until_utc")) return string.Empty;
            string left = TacSimMoneyWords.Left(loan["until_utc"], frame, passed);
            return left == null ? $"is meant to end at an {Unknown} time, and " : left.Length == 0 ? "was meant to end before now, and " : $"is meant to end in {left}, and ";
        }

        /// <summary>The same in a few words, for a row that is closed.</summary>
        internal static string ShortOf(JsonNode row)
        {
            var words = new List<string>();
            if (row.Str("lifecycle") == "abandoned") words.Add("its owner gave it up");
            if (IsTrue(row, "is_frozen")) words.Add("frozen");
            var loan = row["assignment"];
            if (loan.IsObject) words.Add($"on loan to {Party(loan["to"])}{(IsText(loan, "purpose") && loan.Str("purpose").Length > 0 ? $" for \"{loan.Str("purpose")}\"" : string.Empty)}");
            if (row["encumbrance_count"].IsNumber && row.Long("encumbrance_count") > 0L) words.Add(row.Long("encumbrance_count") == 1L ? "1 claim on it" : $"{row.Long("encumbrance_count")} claims on it");
            if (row["stolen"].IsObject) words.Add("reported stolen");
            if (!row.ContainsKey("assignment") || !row.ContainsKey("stolen") || !row["encumbrance_count"].IsNumber || row.Str("lifecycle") == null || row["is_frozen"].Kind != JsonKind.Bool) words.Add("not all of it is known");
            return string.Join(" · ", words);
        }

        // ---- Loans of ships and rigs ------------------------------------------------------------------------------------

        /// <summary>What a loan lets somebody do.</summary>
        internal static string UseWords(string capability)
        {
            string id = capability.StartsWith("unit.") ? capability.Substring("unit.".Length) : capability;
            string label = TacSimEconomyParsers.UnitGrantCapabilities.FirstOrDefault(use => use.id == id).label;
            return label ?? id.Replace('_', ' ');
        }

        private static string Listed(JsonNode units) => string.Join(", ", (units.AsArray() ?? new List<JsonNode>()).Select(unit => Plain(unit, "unit_name")));

        /// <summary>The units of a loan. One can be for whatever an organization controls.</summary>
        internal static string UnitsOf(JsonNode grant)
        {
            if (IsNullField(grant, "units") && !grant["every_unit_of"].IsNull)
            {
                string but = Listed(grant["except_units"]);
                return $"every unit of {Party(grant["every_unit_of"])}{(but.Length > 0 ? $" but {but}" : string.Empty)}";
            }
            string units = Listed(grant["units"]);
            return units.Length > 0 ? units : Unknown;
        }

        internal static string GivenTo(JsonNode grant)
        {
            var to = grant["given_to"];
            return to.Str("kind") == "mission_leader" ? $"whoever leads mission #{Plain(to, "id")}" : Party(to);
        }

        /// <summary>`ends in 1 min`, `no end set`, and that it is over.</summary>
        internal static string EndOf(JsonNode grant, JsonNode frame, double passed)
        {
            if (IsTrue(grant, "is_expired")) return "it has ended, and allows nothing any more";
            if (IsNullField(grant, "until_utc")) return "no end set";
            string left = TacSimMoneyWords.Left(grant["until_utc"], frame, passed);
            return left == null ? $"when it ends is {Unknown}" : left.Length == 0 ? "its time is over" : $"ends in {left}";
        }

        /// <summary>What the player can lend now. A unit has a row for each loan that this one can rest on.</summary>
        internal static List<JsonNode> Offers(JsonNode grants) => TacSimFeedWords.Rows(grants?["can_lend"]);
        internal static string OfferKey(JsonNode offer) => $"{Plain(offer, "unit_id")} {Plain(offer, "parent_id", string.Empty)}".Trim();
        internal static List<string> UsesOf(JsonNode offer) => (offer?["capabilities"].AsArray() ?? new List<JsonNode>()).ConvertAll(use => use.AsString(Unknown));
        /// <summary>The loan that an offer rests on, or null.</summary>
        internal static JsonNode ParentOf(JsonNode grants, JsonNode offer) =>
            offer["parent_id"].IsNumber ? TacSimFeedWords.Rows(grants).Find(row => row["grant_id"].IsNumber && row.Long("grant_id") == offer.Long("parent_id")) : null;
    }
}
