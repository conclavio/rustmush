using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the Co-op's desk and the license show (doc 53 unit CL.39), from `port.finance` and from `license` of `port.operations`, and the words that
    /// every row of the money has. The server decides what a player may do. A field that is not there is unknown, never zero and never "no". The twins are
    /// `web/src/lib/tacsim/treasury.ts` and the terminal's `treasury_desk.rs`. The accounts and what hangs on them are in <see cref="TacSimMoneyRows"/>.
    /// </summary>
    internal static class TacSimTreasury
    {
        public const string OperationsFeed = "port.operations";
        public const string BuyLicense = "+license/buy go";
        public const string NoCharter = "You hold no charter.";
        public const string NoOffer = "The Co-op has no program here.";
        internal const string HiddenOrganization = "an organization that is hidden from you";
        private const string Unknown = TacSimFeedWords.Unknown;
        /// <summary>The server looks for what has run out every half minute, so the answer is new one minute after.</summary>
        private const double PassedSeconds = 60;

        // ---- Words --------------------------------------------------------------------------------------

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text);

        /// <summary>A field in plain text. A second press shows its words plain, and a card escapes them.</summary>
        internal static string Plain(JsonNode row, string key, string whenNull = "none") =>
            !row.ContainsKey(key) ? Unknown : row[key].IsNull ? whenNull : row[key].AsString(Unknown);

        internal static bool IsText(JsonNode row, string key) => row[key].Kind == JsonKind.String;
        internal static bool IsTrue(JsonNode row, string key) => row[key].Kind == JsonKind.Bool && row.Bool(key);
        internal static bool IsFalse(JsonNode row, string key) => row[key].Kind == JsonKind.Bool && !row.Bool(key);
        internal static bool IsNullField(JsonNode row, string key) => row.ContainsKey(key) && row[key].IsNull;
        private static List<JsonNode> Array(JsonNode list) => list.AsArray();

        internal static TacSimActCard Card(string title, IEnumerable<string> lines, IEnumerable<TacSimAct> acts) =>
            new TacSimActCard(string.Join("\n", new[] { $"<b>{Esc(title)}</b>" }.Concat(lines.Select(Esc))), acts.ToArray());

        /// <summary>The reader, or the organization that they act for.</summary>
        internal static string Whose(JsonNode row, string mine, Func<string, string> of)
        {
            if (IsTrue(row, "is_personal")) return mine;
            return of(IsFalse(row, "is_personal") ? Plain(row, "organization_name", HiddenOrganization) : Unknown);
        }

        /// <summary>Someone or something that a row names.</summary>
        internal static string Party(JsonNode who)
        {
            switch (who.Str("kind"))
            {
                case "account":
                    if (IsText(who, "name")) return $"{Plain(who, "name")} (account #{Plain(who, "id")})";
                    return IsNullField(who, "id") ? "an account that you may not look at" : $"account #{Plain(who, "id")}";
                case "contract":
                    return IsNullField(who, "id") ? "a contract that you may not read" : $"contract #{Plain(who, "id")} \"{Plain(who, "name")}\"";
                default:
                    return Plain(who, "name", "somebody who is not named to you");
            }
        }

        /// <summary>In how many real seconds the next time in these rows has passed that no hint tells of, or null.</summary>
        public static double? NextTimeIn(JsonNode section, JsonNode frame)
        {
            var left = new List<double>();
            void Add(JsonNode at, string clock)
            {
                var now = clock == "ic" ? frame["now_ic"] : clock == "utc" ? frame["now_utc"] : JsonNode.Null;
                if (!at.IsNumber || !now.IsNumber || at.AsLong() <= now.AsLong()) return;
                left.Add((at.AsLong() - now.AsLong()) / (clock == "ic" ? TacSimIcRate.Now : 1.0) + PassedSeconds);
            }
            foreach (var row in Array(section["rows"]) ?? new List<JsonNode> { section })
            {
                Add(row["expires_utc"], "utc");
                Add(row["until_utc"], "utc");
                Add(row["expires_ic"], "ic");
                Add(row["lapses_ic"], "ic");
                Add(row["opens_ic"], "ic");
                Add(row["closes_ic"], "ic");
                foreach (string key in new[] { "due", "expires", "deadline" }) Add(row[key]["at"], row[key].Str("clock"));
            }
            return left.Count > 0 ? left.Min() : (double?)null;
        }

        /// <summary>
        /// An act that spends or ends something. Nobody agrees to what they were not told (Q-53-7), so it is off unless the
        /// server said every figure.
        /// </summary>
        internal static TacSimAct Ends(string label, PortGateButton gate, string command, string names, bool isComplete = true) =>
            gate.Interactable && command != null && !isComplete
                ? TacSimAct.Off(label, "The server did not say all of its terms.")
                : TacSimAct.From(label, gate, command, names);

        // ---- The Co-op ----------------------------------------------------------------------------------

        /// <summary>How a charter stands, in words.</summary>
        public static string CharterWords(JsonNode row)
        {
            switch (row.Str("status"))
            {
                case "active": return IsTrue(row, "in_force") ? "in force" : IsFalse(row, "in_force") ? "not in force" : Unknown;
                case "buyout_pending": return "the buyout is being entered";
                case "graduated":
                    return IsTrue(row, "title_is_own") ? "bought out, and the ship is yours"
                        : IsFalse(row, "title_is_own") ? "bought out, and the ship is not yours any more"
                        : "bought out";
                case "revoked": return "ended";
                default: return Unknown;
            }
        }

        /// <summary>What the player has saved for the buyout, as a share of its price, or null.</summary>
        public static float? SavedShare(JsonNode row)
        {
            if (!row["buyout_gap_minor"].IsNumber || !row["buyout_minor"].IsNumber || row.Long("buyout_minor") <= 0) return null;
            long price = row.Long("buyout_minor");
            return Math.Max(0f, (price - row.Long("buyout_gap_minor")) / (float)price);
        }

        /// <summary>What the charter says of its state and of the share that the Co-op takes.</summary>
        public static ParsedCoopStatement StatementOf(PortSectionView coop)
        {
            var row = coop.Data ?? JsonNode.Null;
            string status = row.Str("status");
            float? saved = SavedShare(row);
            return new ParsedCoopStatement
            {
                HasStatement = status != null,
                SharePermille = row.Int("share_permille"),
                CharterStatus = status == "graduated" ? "bought_out"
                    : status == "revoked" ? "ended"
                    : status == "buyout_pending" ? "buyout_pending"
                    : status == "active" && IsTrue(row, "in_force") ? "in_force"
                    : "none",
                ProgressPct = status == "graduated" ? 100 : saved.HasValue ? (int)Math.Round(saved.Value * 100f) : 0,
                ShortfallMinor = row.Long("buyout_gap_minor")
            };
        }

        // ---- The prospecting license --------------------------------------------------------------------

        /// <summary>`none`, `in force, 6 d 23 h left (167 game days)`: the player's own time first.</summary>
        public static string LicenseWords(JsonNode row)
        {
            if (IsTrue(row, "record_unreadable")) return "cannot be read";
            string left = row["remaining_ic_secs"].IsNumber ? TacSimPortActs.Left(Math.Max(0L, row.Long("remaining_ic_secs"))) : $"an {Unknown} time left";
            switch (row.Str("status"))
            {
                case "in_force": return $"in force, {left}";
                case "grace": return $"it has ended, and its grace has {left}";
                case "unlicensed": return "none";
                case "lapsed": return "lapsed";
                case "suspended": return "suspended";
                case "other_character": return "held by another character of your account";
                default: return Unknown;
            }
        }

        /// <summary>The line of a window that shows the license beside another desk.</summary>
        public static string LicenseLine(PortSectionView view)
        {
            if (view.Data != null) return $"License: {LicenseWords(view.Data)}";
            return view.State == PortSectionState.Loading ? "License: not read yet" : $"License: {view.Notice}";
        }

        public static TacSimAct LicenseAct(JsonNode row)
        {
            string status = row.Str("status");
            return Ends(status == "in_force" || status == "grace" ? "EXTEND LICENSE" : "BUY LICENSE",
                PortGateButton.From(row, "can_buy"), BuyLicense,
                $"pays {Plain(row, "fee_text")} for {TacSimPortActs.Term(row["term_ic_days"])} of the prospecting license.",
                IsText(row, "fee_text") && row["term_ic_days"].IsNumber);
        }

        /// <summary>Whether the reader may prospect. Null when it is unknown.</summary>
        public static (bool? Valid, string Label) LicenseStands(PortSectionView view)
        {
            if (view.Data == null) return (null, "Unverified");
            bool? valid = view.Data["authorized"].Kind == JsonKind.Bool ? view.Data.Bool("authorized") : (bool?)null;
            return (valid, TacSimFeedWords.Capital(LicenseWords(view.Data)));
        }
    }
}
