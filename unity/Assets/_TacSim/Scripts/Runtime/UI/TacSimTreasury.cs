using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the Co-op's desk, the license, the treasury and the lots show (doc 53 unit CL.39), from `port.finance` and from
    /// `license` of `port.operations`. The server decides what a player may do. A field that is not there is unknown, never
    /// zero and never "no". The twins are `web/src/lib/tacsim/treasury.ts` and the terminal's `treasury_desk.rs`, and all
    /// three say the same words.
    /// </summary>
    internal static class TacSimTreasury
    {
        public const string OperationsFeed = "port.operations";
        public const string BuyLicense = "+license/buy go";
        public const string NoCharter = "You hold no charter.";
        public const string NoOffer = "The Co-op has no program here.";
        public const string NoLots = "No lot lies in your vaults.";
        /// <summary>The lists of the treasury, in the order in which they show.</summary>
        public static readonly string[] Lists = { "accounts", "approvals", "holds", "obligations", "contracts" };
        private const string Unknown = TacSimFeedWords.Unknown;
        private const long Day = 86_400;
        /// <summary>The server looks for what has run out every half minute, so the answer is new one minute after.</summary>
        private const double PassedSeconds = 60;
        /// <summary>The most lots that one merge takes.</summary>
        private const int MergeMost = 16;
        private static readonly Regex LotWord = new Regex("^lot#[0-9a-f]{16}$", RegexOptions.Compiled);

        /// <summary>The title of a list, and what it says when it has no row.</summary>
        public static (string Title, string Empty) WordsOf(string list)
        {
            switch (list)
            {
                case "accounts": return ("Accounts", "You have no account.");
                case "approvals": return ("Approvals", "No payment waits for your signature.");
                case "holds": return ("Money Set Aside", "No money is set aside.");
                case "obligations": return ("Debts", "Nobody owes anything here.");
                default: return ("Contracts", "You have no contract.");
            }
        }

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
        private static string Span(long seconds) => TacSimFeedWords.Ago(JsonNode.FromLong(0), seconds);

        /// <summary>The number of a row as a command takes it, or null.</summary>
        private static string Id(JsonNode row) => row["id"].IsNumber ? row.Long("id").ToString(CultureInfo.InvariantCulture) : null;

        internal static TacSimActCard Card(string title, IEnumerable<string> lines, IEnumerable<TacSimAct> acts) =>
            new TacSimActCard(string.Join("\n", new[] { $"<b>{Esc(title)}</b>" }.Concat(lines.Select(Esc))), acts.ToArray());

        /// <summary>The reader, or the organization that they act for.</summary>
        internal static string Whose(JsonNode row, string mine, Func<string, string> of)
        {
            if (IsTrue(row, "is_personal")) return mine;
            return of(IsFalse(row, "is_personal") ? Plain(row, "organization_name", "an organization that is hidden from you") : Unknown);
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

        /// <summary>When a moment of the row comes, on its own clock.</summary>
        internal static string When(string clock, JsonNode at, JsonNode frame)
        {
            if (clock == "manual") return "when the one who is owed says so";
            var now = clock == "ic" ? frame["now_ic"] : clock == "utc" ? frame["now_utc"] : JsonNode.Null;
            if (!at.IsNumber || !now.IsNumber) return $"at an {Unknown} time";
            long left = at.AsLong() - now.AsLong();
            return left <= 0 ? "now" : $"in {Span(left)}{(clock == "ic" ? " (IC)" : string.Empty)}";
        }

        private static string When(JsonNode deadline, JsonNode frame) => When(deadline.Str("clock"), deadline["at"], frame);

        /// <summary>In how many real seconds the next time in these rows has passed that no hint tells of, or null.</summary>
        public static double? NextTimeIn(JsonNode section, JsonNode frame)
        {
            var left = new List<double>();
            void Add(JsonNode at, string clock)
            {
                var now = clock == "ic" ? frame["now_ic"] : clock == "utc" ? frame["now_utc"] : JsonNode.Null;
                if (!at.IsNumber || !now.IsNumber || at.AsLong() <= now.AsLong()) return;
                left.Add((at.AsLong() - now.AsLong()) / (clock == "ic" ? TacSimVoidOffer.IcRate : 1.0) + PassedSeconds);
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

        /// <summary>The charter, which is `coop`.</summary>
        public static TacSimActCard CharterCard(JsonNode row)
        {
            if (IsTrue(row, "record_unreadable")) return new TacSimActCard("<b>Your charter cannot be read.</b>");
            string ship = Plain(row, "hull_name");
            var left = row["release_forfeits"];
            const string unread = "an amount that cannot be read";
            string stores = $"{Plain(left, "reaction_mass_t", unread)} t of reaction mass and {Plain(left, "crew_days", unread)} crew-days of stores";
            string buyout = Plain(row, "buyout_text");
            var lines = new List<string>
            {
                $"The Co-op takes {Plain(row, "share_words")} of the trading margin. The buyout is {buyout}.",
                $"Sales: {Plain(row, "sales")}, with a margin of {Plain(row, "margin_text")}. The Co-op has had {Plain(row, "shares_text")} of it."
            };
            if (row["buyout_gap_minor"].IsNumber && row.Long("buyout_gap_minor") == 0) lines.Add("You have enough for the buyout.");
            else if (!IsNullField(row, "buyout_gap_minor")) lines.Add($"You still have to save {Plain(row, "buyout_gap_text")}.");
            else if (IsTrue(row, "in_force")) lines.Add("What you still have to save cannot be read.");
            if (!IsNullField(row, "release_forfeits")) lines.Add($"Handing her back leaves aboard: {stores}.");
            return Card($"{ship} ({Plain(row, "mark")}) — {CharterWords(row)}", lines, CharterActs(row));
        }

        /// <summary>BUY HER OUT, and HAND HER BACK.</summary>
        public static TacSimAct[] CharterActs(JsonNode row)
        {
            string ship = Plain(row, "hull_name");
            string buyout = Plain(row, "buyout_text");
            var left = row["release_forfeits"];
            return new[]
            {
                Ends("BUY HER OUT", PortGateButton.From(row, "can_buy_out"), "+coop/buyout",
                    $"pays {buyout} and takes the ship's title", IsText(row, "buyout_text")),
                Ends("HAND HER BACK", PortGateButton.From(row, "can_release"), "+coop/release",
                    $"gives up the {ship}, with {Plain(left, "reaction_mass_t")} t of reaction mass and {Plain(left, "crew_days")} crew-days of stores",
                    IsText(row, "hull_name") && left["reaction_mass_t"].IsNumber && left["crew_days"].IsNumber)
            };
        }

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

        /// <summary>What the Co-op offers to one who signs now, which is `coop_offer`.</summary>
        /// <param name="ship">The name for the new ship.</param>
        public static TacSimActCard OfferCard(JsonNode row, string ship)
        {
            string stake = Plain(row, "stake_text"), share = Plain(row, "share_words"), buyout = Plain(row, "buyout_text");
            string hold = row["cargo_limit_kg"].IsNumber
                ? $"{(row.Long("cargo_limit_kg") / 1000m).ToString("0.###", CultureInfo.InvariantCulture)} t"
                : Unknown;
            string next = IsNullField(row, "ship_class") ? string.Empty : $" The next one is a {Plain(row, "ship_class")} with a hold of {hold}.";
            bool timed = row["dormancy_utc_secs"].IsNumber;
            string idle = timed ? Span(row.Long("dormancy_utc_secs")) : Unknown;
            var lines = new[]
            {
                IsTrue(row, "pays_stake") ? $"It pays you a stake of {stake}."
                    : IsFalse(row, "pays_stake") ? $"It pays an account its stake of {stake} once, and yours has had it."
                    : $"Its stake is {stake}. Whether it pays it to you {(IsNullField(row, "pays_stake") ? "cannot be read" : $"is {Unknown}")}.",
                $"It takes {share} of the trading margin until you buy the ship out for {buyout}.",
                $"Free ships: {Plain(row, "free_ship_count")} of {Plain(row, "ship_count")}.{next}",
                $"A charter ends after {idle} without a departure, and the Co-op takes the ship back.",
                $"One signs at the {Plain(row, "office_name")} in {Plain(row, "port_name")}."
            };
            var gate = PortGateButton.From(row, "can_enroll");
            string name = (ship ?? string.Empty).Trim();
            var sign = gate.Interactable && name.Length == 0
                ? TacSimAct.Off("SIGN ON", "Give the ship a name first.")
                : Ends("SIGN ON", gate, $"+coop/enroll {name}",
                    $"signs on with the {name}: the Co-op takes {share} of the trading margin, the buyout is {buyout}, " +
                    $"and it takes the ship back after {idle} without a departure",
                    IsText(row, "share_words") && IsText(row, "buyout_text") && timed);
            return Card("What the Co-op offers", lines, new[] { sign });
        }

        /// <summary>The charter for the planners of the trade window.</summary>
        /// <param name="credit">The account that pays the buyout.</param>
        public static ParsedCoopStatement StatementOf(PortSectionView coop, PortSectionView credit)
        {
            var row = coop.Data ?? JsonNode.Null;
            var account = credit.Data ?? JsonNode.Null;
            bool pays = account["available_minor"].IsNumber && account["id"].IsNumber && row["credit_account_id"].IsNumber &&
                        account.Long("id") == row.Long("credit_account_id");
            string status = row.Str("status");
            string words = CharterWords(row);
            float? saved = SavedShare(row);
            return new ParsedCoopStatement
            {
                HasStatement = status != null,
                NoCharter = coop.State == PortSectionState.NotHere,
                HullName = row.Str("hull_name", string.Empty),
                Mark = row.Str("mark", string.Empty),
                SharePermille = row.Int("share_permille"),
                BuyoutMinor = row.Long("buyout_minor"),
                CashAvailableMinor = pays ? account.Long("available_minor") : 0,
                HasCashAccount = pays,
                CharterStatus = status == "graduated" ? "bought_out"
                    : status == "revoked" ? "ended"
                    : status == "buyout_pending" ? "buyout_pending"
                    : status == "active" && IsTrue(row, "in_force") ? "in_force"
                    : "none",
                CharterStatusLabel = TacSimFeedWords.Capital(words),
                ProgressPct = status == "graduated" ? 100 : saved.HasValue ? (int)Math.Round(saved.Value * 100f) : 0,
                CanBuyout = IsTrue(row, "can_buy_out"),
                ShortfallMinor = row.Long("buyout_gap_minor")
            };
        }

        // ---- The prospecting license --------------------------------------------------------------------

        /// <summary>`none`, `in force, 24 IC days left`.</summary>
        public static string LicenseWords(JsonNode row)
        {
            if (IsTrue(row, "record_unreadable")) return "cannot be read";
            string days = $"{(row["remaining_ic_secs"].IsNumber ? (row.Long("remaining_ic_secs") / Day).ToString(CultureInfo.InvariantCulture) : Unknown)} IC days left";
            switch (row.Str("status"))
            {
                case "in_force": return $"in force, {days}";
                case "grace": return $"it has ended, and its grace has {days}";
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

        /// <summary>The reader's license, which is `license` of `port.operations`.</summary>
        public static TacSimActCard LicenseCard(JsonNode row) => Card(
            $"Prospecting license: {LicenseWords(row)}",
            new[] { $"It costs {Plain(row, "fee_text")} for {Plain(row, "term_ic_days")} IC days, and has a grace of {Plain(row, "grace_ic_days")} IC days after them." },
            new[] { LicenseAct(row) });

        public static TacSimAct LicenseAct(JsonNode row)
        {
            string status = row.Str("status");
            return Ends(status == "in_force" || status == "grace" ? "EXTEND LICENSE" : "BUY LICENSE",
                PortGateButton.From(row, "can_buy"), BuyLicense,
                $"pays {Plain(row, "fee_text")} for {Plain(row, "term_ic_days")} IC days of the prospecting license",
                IsText(row, "fee_text") && row["term_ic_days"].IsNumber);
        }

        /// <summary>Whether the reader may prospect, for the advisors. Null when it is unknown.</summary>
        public static (bool? Valid, string Label) LicenseStands(PortSectionView view)
        {
            if (view.Data == null) return (null, "Unverified");
            bool? valid = view.Data["authorized"].Kind == JsonKind.Bool ? view.Data.Bool("authorized") : (bool?)null;
            return (valid, TacSimFeedWords.Capital(LicenseWords(view.Data)));
        }

        // ---- The treasury -------------------------------------------------------------------------------

        /// <summary>The rows of a list of the treasury.</summary>
        /// <param name="accounts">The section `accounts`, for the accounts that a hold can be taken into.</param>
        /// <param name="accountActs">The buttons of the window itself beside an account, from its number.</param>
        public static List<TacSimActCard> Cards(string list, PortSectionView view, JsonNode accounts, Func<string, IEnumerable<TacSimAct>> accountActs = null)
        {
            var rows = TacSimFeedWords.Rows(view.Data);
            switch (list)
            {
                case "accounts": return rows.ConvertAll(row => AccountCard(row, accountActs));
                case "approvals": return rows.ConvertAll(row => ApprovalCard(row, view.Frame));
                case "holds": return rows.ConvertAll(row => HoldCard(row, view.Frame, TacSimFeedWords.Rows(accounts)));
                case "obligations": return rows.ConvertAll(row => DebtCard(row, view.Frame));
                default: return rows.ConvertAll(row => ContractCard(row, view.Frame));
            }
        }

        private static TacSimActCard AccountCard(JsonNode row, Func<string, IEnumerable<TacSimAct>> acts)
        {
            var lines = new List<string> { $"{Plain(row, "available_text")} to spend, {Plain(row, "held_text")} set aside, {Plain(row, "posted_text")} in all." };
            if (!IsTrue(row, "may_spend")) lines.Add(IsFalse(row, "may_spend") ? "You may not pay from it." : $"Whether you may pay from it is {Unknown}.");
            string id = Id(row);
            return Card($"#{Plain(row, "id")} {Plain(row, "name")}{Whose(row, string.Empty, name => $", of {name}")} — {Plain(row, "status")}", lines,
                id != null && acts != null ? acts(id) : Enumerable.Empty<TacSimAct>());
        }

        private static TacSimActCard ApprovalCard(JsonNode row, JsonNode frame)
        {
            string id = Id(row);
            var accounts = Array(row["accounts"]);
            var payees = Array(row["payees"]);
            string names = string.Join(", ", (payees ?? new List<JsonNode>()).Select(Party));
            const string kept = "an amount that was not kept";
            var lines = (accounts ?? new List<JsonNode>()).Select(account =>
                $"Account #{Plain(account, "id")} is to pay {Plain(account, "amount_text", kept)}: " +
                $"{Plain(account, "approved_count")} of {Plain(account, "needed_count")} signatures.").ToList();
            if (accounts == null) lines.Add($"Who is to pay: {Unknown}");
            lines.Add(payees == null ? $"Who is paid: {Unknown}" : $"Who is paid: {(names.Length > 0 ? names : "it was not kept")}");
            if (IsTrue(row, "requested_by_you")) lines.Add("You asked for it, so your own signature does not count.");
            if (IsTrue(row, "approved_by_you")) lines.Add("You have signed it.");
            lines.Add($"It lapses {When("utc", row["expires_utc"], frame)}.");
            string paid = string.Join(" and ", (accounts ?? new List<JsonNode>()).Select(account => $"{Plain(account, "amount_text", kept)} from account #{Plain(account, "id")}"));
            string what = $"{(paid.Length > 0 ? paid : Unknown)} to {(names.Length > 0 ? names : Unknown)}";
            bool isComplete = accounts != null && accounts.Count > 0 && accounts.All(account => IsText(account, "amount_text")) && names.Length > 0;
            return Card($"Request #{Plain(row, "id")} from {Party(row["requested_by"])}{Whose(row, string.Empty, name => $", for {name}")}", lines, new[]
            {
                Ends("APPROVE", PortGateButton.From(row, "can_approve"), id == null ? null : $"@econ/approve #{id}", $"signs for {what}", isComplete),
                Ends("DENY", PortGateButton.From(row, "can_deny"), id == null ? null : $"@econ/deny #{id}", $"ends the request for {what}")
            });
        }

        private static TacSimActCard HoldCard(JsonNode row, JsonNode frame, List<JsonNode> accounts)
        {
            string id = Id(row), amount = Plain(row, "amount_text"), role = row.Str("role"), purpose = row.Str("purpose");
            string on = IsNullField(row, "account_id") ? "an account that you may not look at" : $"account #{Plain(row, "account_id")}";
            var lines = new List<string>
            {
                role == "payer" ? $"It lies on {Whose(row, "your account", name => $"an account of {name}")}."
                    : role == "payee" ? $"It is for {Whose(row, "you", name => name)}."
                    : role == "placer" ? Whose(row, "You set it aside.", name => $"{name} set it aside.")
                    : $"Your side of it is {Unknown}."
            };
            bool escrow = purpose == "contract" || IsNullField(row, "purpose");
            if (purpose == "contract") lines.Add($"It is the escrow of contract #{Plain(row, "contract_id")}, which alone pays it out or gives it back.");
            else if (escrow) lines.Add("It is the escrow of a contract that you may not read.");
            else
            {
                lines.Add($"What it is for: {Plain(row, "reason")}");
                if (!IsNullField(row, "beneficiary")) lines.Add($"Who is to have it: {Party(row["beneficiary"])}");
            }
            if (!IsNullField(row, "expires")) lines.Add($"It is given back by itself {When(row["expires"], frame)}.");
            var acts = new List<TacSimAct>();
            // An escrow has no button at all: its contract moves it.
            if (!escrow)
            {
                bool known = IsText(row, "amount_text");
                acts.Add(Ends("RELEASE", PortGateButton.From(row, "can_release"), id == null ? null : $"@hold/release #{id}", $"gives {amount} back to {on}", known));
                var capture = PortGateButton.From(row, "can_capture");
                if (role == "payee" || capture.Interactable)
                {
                    // Into an account of the one whom it is for.
                    string Of(JsonNode of, string key) => of.ContainsKey(key) ? of[key].ToJson() : null;
                    var into = accounts.FindAll(account => Id(account) != null && Of(account, "is_personal") == Of(row, "is_personal") &&
                        Of(account, "organization_id") == Of(row, "organization_id") && Of(account, "id") != Of(row, "account_id"));
                    if (into.Count == 0)
                        acts.Add(capture.Interactable ? TacSimAct.Off("TAKE IT", "No account to take it into is known.") : Ends("TAKE IT", capture, null, null, known));
                    string minor = row["amount_minor"].IsNumber ? row.Long("amount_minor").ToString(CultureInfo.InvariantCulture) : null;
                    acts.AddRange(into.Select(account => Ends($"TAKE IT INTO #{Id(account)}", capture,
                        id == null || minor == null ? null : $"@hold/capture #{id}=#{Id(account)} {minor}", $"takes {amount} into account #{Id(account)}", known)));
                }
            }
            return Card($"Hold #{Plain(row, "id")}: {amount} on {on}", lines, acts);
        }

        private static TacSimActCard DebtCard(JsonNode row, JsonNode frame)
        {
            string id = Id(row), amount = Plain(row, "amount_text"), role = row.Str("role");
            string other = IsNullField(row, "counterparty") ? "somebody who is not named to you" : Party(row["counterparty"]);
            string direction = role == "debtor" ? Whose(row, $"You owe it to {other}.", name => $"{name} owes it to {other}.")
                : role == "creditor" ? $"{TacSimFeedWords.Capital(other)} owes it to {Whose(row, "you", name => name)}."
                : $"Who owes it is {Unknown}.";
            bool byIc = row["repeat_ic_secs"].IsNumber;
            var every = byIc ? row["repeat_ic_secs"] : row["repeat_utc_secs"];
            string again = IsFalse(row, "repeats") ? string.Empty
                : !IsTrue(row, "repeats") || !every.IsNumber ? ", again and again"
                : $" every {Span(every.AsLong())}{(byIc ? " (IC)" : string.Empty)}";
            TacSimAct Act(string label, string gate, string verb, string names) =>
                Ends(label, PortGateButton.From(row, gate), id == null ? null : $"@obligation/{verb} #{id}", names, IsText(row, "amount_text"));
            var lines = new[]
            {
                direction,
                $"What it is for: {Plain(row, "cause").Replace('_', ' ')}. Missed payments: {Plain(row, "missed_total")}.",
                IsNullField(row, "due") ? "No payment is due to be taken." : $"The next payment is due {When(row["due"], frame)}."
            };
            // The three are for the one who is owed, and the server says no to the one who owes.
            var acts = role == "debtor" ? new TacSimAct[0] : new[]
            {
                Act("ADVANCE", "can_advance", "advance", $"makes one payment of {amount} fall due"),
                Act("REINSTATE", "can_reinstate", "reinstate", $"takes payments of {amount} again, without those that were missed"),
                Act("FORGIVE", "can_cancel", "cancel", $"forgives the debt of {amount}")
            };
            return Card($"Debt #{Plain(row, "id")}: {amount}{again} — {Plain(row, "status")}", lines, acts);
        }

        private static TacSimActCard ContractCard(JsonNode row, JsonNode frame)
        {
            string id = Id(row), state = Plain(row, "state"), pays = Plain(row, "you_pay_text");
            string shown = Plain(row, "id");
            var parties = Array(row["parties"]);
            var outcomes = Array(row["outcomes"]);
            var conditions = Array(row["conditions"]) ?? new List<JsonNode>();
            var lines = new List<string>
            {
                parties == null ? $"Who is in it: {Unknown}" : "Who is in it: " + string.Join("; ", parties.Select(who =>
                    $"{Party(who)}{(IsTrue(who, "is_yours") ? " (your side)" : string.Empty)} — " +
                    (IsTrue(who, "has_accepted") ? "has accepted" : IsFalse(who, "has_accepted") ? "has not accepted" : Unknown))),
                $"{Whose(row, "You put", name => $"{name} puts")} in {pays}."
            };
            if (outcomes == null) lines.Add($"What it pays: {Unknown}");
            foreach (var end in outcomes ?? new List<JsonNode>())
            {
                string how = IsNullField(end, "name") ? "When it ends well" : TacSimFeedWords.Capital(Plain(end, "name").Replace('_', ' '));
                lines.Add($"{how}: {Whose(row, "you get", name => $"{name} gets")} {Plain(end, "you_get_text")}.");
            }
            if (!row["conditions"].IsArray) lines.Add($"Its conditions: {Unknown}");
            foreach (var condition in conditions)
                lines.Add($"Condition {Plain(condition, "number")}: {Plain(condition, "text")} — {(IsTrue(condition, "is_met") ? "met" : IsFalse(condition, "is_met") ? "not met" : Unknown)}");
            if (!IsNullField(row, "deadline")) lines.Add($"It closes {When(row["deadline"], frame)}.");

            var acts = new List<TacSimAct>();
            // An act of another state than this one has no button, unless the server allows it.
            void Add(string states, string gate, string label, string verb, string tail, string names, bool isComplete = true)
            {
                if (IsFalse(row, gate) && state != Unknown && !states.Split(' ').Contains(state)) return;
                acts.Add(Ends(label, PortGateButton.From(row, gate), id == null ? null : $"@contract/{verb} #{id}{tail}", names, isComplete));
            }
            bool priced = IsText(row, "you_pay_text") && outcomes != null && outcomes.All(end => IsText(end, "you_get_text"));
            // Whoever speaks for more than one party accepts for the one of this row, and reads which that is.
            bool named = IsText(row, "accept_as") && (IsTrue(row, "is_personal") || (IsFalse(row, "is_personal") && IsText(row, "organization_name")));
            Add("offered", "can_accept", "ACCEPT", "accept", $" as={Plain(row, "accept_as")}",
                $"accepts contract #{shown} for {Whose(row, "yourself", name => name)} and puts in {pays}", priced && named);
            foreach (var condition in conditions.Where(condition => !IsTrue(condition, "is_met") && condition["number"].IsNumber))
            {
                string n = condition.Long("number").ToString(CultureInfo.InvariantCulture);
                acts.Add(Ends($"ATTEST {n}", PortGateButton.From(condition, "can_attest"), id == null ? null : $"@contract/attest #{id}={n}",
                    $"says that condition {n} of contract #{shown} is true: {Plain(condition, "text")}", IsText(condition, "text")));
            }
            Add("active ready_to_settle", "can_dispute", "DISPUTE", "dispute", string.Empty, $"freezes contract #{shown} until everybody in it agrees how it ends");
            Add("disputed", "can_agree", "AGREE TO SETTLE", "agree", "=settle", $"agrees that contract #{shown} pays out by its terms");
            Add("disputed", "can_agree", "AGREE TO REFUND", "agree", "=refund", $"agrees that contract #{shown} gives back what was put in");
            Add("draft offered", "can_cancel", "CANCEL", "cancel", string.Empty, $"cancels contract #{shown}");
            return Card($"Contract #{shown} \"{Plain(row, "name")}\"{Whose(row, string.Empty, name => $", of {name}")} — {state.Replace('_', ' ')}", lines, acts);
        }

        /// <summary>
        /// The two forms of the treasury, as a card: each is off until it has what it takes. An account that is not in the
        /// list is the server's to answer.
        /// </summary>
        public static TacSimActCard ComposerCard(JsonNode accounts, string from, string into, decimal credits, string assetOrFor, string reason)
        {
            string Number(string typed) => "#" + (typed ?? string.Empty).Trim().TrimStart('#');
            string amount = TacSimMarketBooks.Money((long)Math.Round(credits * 100m, MidpointRounding.AwayFromZero));
            var row = TacSimFeedWords.Rows(accounts).Find(account => $"#{Id(account)}" == Number(from));
            bool barred = row != null && IsFalse(row, "may_spend");
            var gate = new PortGateButton(true, !barred, barred ? $"You may not pay from account {Number(from)}." : null);
            string pay = TacSimEconomyParsers.FormatEconPayCommand(from, into, credits, assetOrFor);
            string place = TacSimEconomyParsers.FormatHoldPlaceCommand(from, credits, assetOrFor, null, reason);
            string asset = pay != null && pay.Contains(" asset=") ? $" with asset {Number(assetOrFor)}" : string.Empty;
            string whom = place != null && place.Contains(" for=") ? $" for {assetOrFor.Trim()}" : string.Empty;
            string why = string.IsNullOrWhiteSpace(reason) ? string.Empty : $": \"{reason.Trim()}\"";
            return Card("Pay, or set money aside", new string[0], new[]
            {
                string.IsNullOrEmpty(pay)
                    ? TacSimAct.Off("PAY", "Give an account to pay from, one to pay into, and an amount.")
                    : Ends("PAY", gate, pay, $"pays {amount}{asset} from account {Number(from)} into account {Number(into)}"),
                string.IsNullOrEmpty(place)
                    ? TacSimAct.Off("SET ASIDE", "Give an account and an amount.")
                    : Ends("SET ASIDE", gate, place, $"sets {amount} aside on account {Number(from)}{whom}{why}")
            });
        }

        /// <summary>The money of all the accounts under one key, or null when one of them is unknown.</summary>
        public static long? SumOf(JsonNode accounts, string key)
        {
            var rows = TacSimFeedWords.Rows(accounts);
            return accounts != null && rows.TrueForAll(row => row[key].IsNumber) ? rows.Sum(row => row.Long(key)) : (long?)null;
        }

        /// <summary>What the player may spend of accounts that are not their own. Their own is in the balance of `port.trade`.</summary>
        public static long SpendableForOthers(JsonNode accounts) =>
            TacSimFeedWords.Rows(accounts).Where(row => IsFalse(row, "is_personal") && IsTrue(row, "may_spend")).Sum(row => row.Long("available_minor"));

        public static string SumText(long? minor) =>
            minor.HasValue ? TacSimEconomyParsers.FormatMinorCreditsCompact(minor.Value) : Unknown;

        /// <summary>What waits for the player in the treasury: first a debt to them that nothing is taken for, then a signature, then an offer.</summary>
        public static TreasuryLiquidityAdvisorPlan Advise(PortFeedPane feed)
        {
            var accounts = feed.View("accounts").Data;
            // The rows of a list with this button on.
            List<(TacSimActCard Card, TacSimAct Act)> Open(string list, string label) => Cards(list, feed.View(list), accounts)
                .Select(card => (card, card.Acts.Find(act => act.Label == label && act.IsOn))).Where(row => row.Item2 != null).ToList();
            string Title(TacSimActCard card, int lines) => string.Join(". ", card.Text.Replace("<b>", string.Empty).Replace("</b>", string.Empty).Split('\n').Take(lines));
            var approvals = Open("approvals", "APPROVE");
            var plan = new TreasuryLiquidityAdvisorPlan
            {
                AccountCount = TacSimFeedWords.Rows(accounts).Count,
                PostedMinor = SumOf(accounts, "posted_minor"),
                HeldMinor = SumOf(accounts, "held_minor"),
                AvailableMinor = SumOf(accounts, "available_minor"),
                FreeLiquidCapitalMinor = SpendableForOthers(accounts),
                ActionableApprovalCount = approvals.Count
            };
            var delinquent = Open("obligations", "REINSTATE");
            var offers = Open("contracts", "ACCEPT");
            if (delinquent.Count > 0)
            {
                plan.Status = "delinquent_obligation";
                plan.StatusLabel = $"Delinquent ({delinquent.Count})";
                plan.AdvisoryNote = $"{Title(delinquent[0].Card, 1)}. Nothing is taken for it until you reinstate it.";
                plan.Priority = delinquent[0].Act;
            }
            else if (approvals.Count > 0)
            {
                plan.Status = "approval_waiting";
                plan.StatusLabel = $"Approvals Needed ({approvals.Count})";
                plan.AdvisoryNote = Title(approvals[0].Card, 2);
                plan.Priority = approvals[0].Act;
            }
            else if (offers.Count > 0)
            {
                plan.Status = "contract_action";
                plan.StatusLabel = $"Offered Contracts ({offers.Count})";
                plan.AdvisoryNote = $"{Title(offers[0].Card, 1)}.";
                plan.Priority = offers[0].Act;
            }
            else if (plan.AccountCount == 0)
            {
                plan.StatusLabel = "No Account";
                plan.AdvisoryNote = "There is no account to watch, or none was read yet.";
            }
            else
            {
                plan.Status = "liquid";
                plan.StatusLabel = "Nothing Waits";
                plan.AdvisoryNote = $"{plan.AccountCount} account(s) with {SumText(plan.PostedMinor)}, of which {SumText(plan.AvailableMinor)} is free.";
            }
            return plan;
        }

        // ---- The lots in the vaults ---------------------------------------------------------------------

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
    }
}
