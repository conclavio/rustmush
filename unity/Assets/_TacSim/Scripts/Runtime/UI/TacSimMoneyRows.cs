using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimMoneyState;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The accounts, the money set aside, the signatures and the debts as rows of a table, from `port.finance`. The server decides what a player may do, and a
    /// row says why not in the server's words. A field that is not there is unknown, never zero and never "no". Nothing is marked as the one to pay first.
    /// </summary>
    internal static class TacSimMoneyRows
    {
        internal const string OwnRequest = "You asked for it, so your own signature does not count.", HasSigned = "You have signed it.", InTheLog = "The answer comes in the log.", NotByHand = "You cannot pay it by hand.",
            MayNotPay = "You may not pay from it.", HiddenContract = "It is held for a contract that you may not read.", NoIntoAccount = "You have no account that it can go into.",
            NoSignature = "No payment waits for your signature.", NoContract = "You are in no contract.", NoDebt = "You owe nothing.", NoDebts = "You owe nothing, and nobody owes you.", NoHold = "No money is set aside.", NoAccount = "You have no account.", NotAllRead = "A record cannot be read, so there can be more.", EnoughSigned = "It has the signatures that it needs.";
        private const string Unknown = TacSimFeedWords.Unknown, NotKept = "an amount that was not kept", NotNamed = "somebody who is not named to you", Dot = " · ";
        private const long Hour = 3_600L, Day = 86_400L;

        /// <summary>For the overview, whose first column says what a row is about, and for the lists of one kind.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> WithKind = new[] { new TacSimKitColumn { Least = 92f }, new TacSimKitColumn { Grows = true, Least = 220f }, new TacSimKitColumn { IsRight = true }, new TacSimKitColumn() };
        internal static readonly IReadOnlyList<TacSimKitColumn> Alone = new[] { new TacSimKitColumn { Grows = true, Least = 220f }, new TacSimKitColumn { IsRight = true }, new TacSimKitColumn() };
        /// <summary>The narrow list beside the form: an account has its acts beside its name, and its figures under both.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> Narrow = new[] { new TacSimKitColumn { Grows = true, Least = 90f }, new TacSimKitColumn() };
        /// <summary>In that list, money that is set aside: the amount first.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> Held = new[] { new TacSimKitColumn { Least = 84f, IsRight = true }, new TacSimKitColumn { Grows = true, Least = 90f }, new TacSimKitColumn() };

        // ---- Parts that all rows have -----------------------------------------------------------------------------------

        /// <summary>A number of the server as a command takes it, also when it is 0, or null.</summary>
        internal static string Id(JsonNode row, string key = "id") => TacSimAccountPicks.Number(row, key);
        internal static string Joined(params string[] words) => string.Join(Dot, words.Where(one => !string.IsNullOrEmpty(one)));
        private static List<JsonNode> ListOf(JsonNode list) => list.AsArray();

        internal static TacSimAct Dressed(TacSimAct act, string id, string price = null)
        {
            (act.Id, act.Price) = (id, price);
            return act;
        }

        /// <summary>One that ends something: red, and its second press says its name again.</summary>
        internal static TacSimAct Red(TacSimAct act, string id)
        {
            (act.Id, act.Kind, act.Asks) = (id, TacSimKitKind.Destructive, $"Confirm {act.Label.ToLowerInvariant()}");
            return act;
        }

        /// <summary>One whose answer is only words in the log.</summary>
        internal static TacSimAct Reads(string id, string label, string command) => new TacSimAct { Id = id, Label = label, Command = string.IsNullOrEmpty(command) ? null : command, GoesOnce = true };

        /// <summary>The act itself when there is one, and of several a button that opens a list to choose from. The one that was chosen stands in its place while it waits for its second press or is on its way.</summary>
        internal static TacSimAct OneOf(TacSimMoneyLook look, string id, string label, string head, List<TacSimAct> acts)
        {
            if (acts.Count == 1) return acts[0];
            if (acts.Find(act => look.IsArmed(act) || look.IsOut(act.Id)) is { } chosen) return chosen;
            look.Choices[id] = (head, acts);
            return new TacSimAct { Id = id, Label = label, Local = () => look.Choose(id) };
        }

        /// <summary>What the server said against an act of the row, and that the answer of one comes in the log.</summary>
        internal static TacSimKitTableRow Told(TacSimKitTableRow row, TacSimMoneyLook look)
        {
            var acts = (row.Acts ?? Array.Empty<TacSimAct>()).Where(act => act != null).SelectMany(act => look.Choices.TryGetValue(act.Id ?? string.Empty, out var choices) ? choices.Acts : new List<TacSimAct> { act }).ToList();
            string refused = acts.Select(act => look.RefusalOf(act.Id)).FirstOrDefault(words => words != null);
            if (refused != null) (row.Under, row.IsRefused) = (refused, true);
            else if (acts.Exists(act => look.LateOf(act.Id) != null)) row.Under = WaitsForSignatures;
            else if (acts.Exists(act => act.GoesOnce && act.Names == null && look.IsOut(act.Id))) row.Under = InTheLog;
            return row;
        }

        /// <summary>Why a list that came does not have everything, in words. None for a whole one, and none before the answer.</summary>
        internal static IEnumerable<string> LeftOutOf(JsonNode list) => list == null ? Enumerable.Empty<string>()
            : new[] { TacSimFeedWords.CutLine(list), list.Bool("record_unreadable") ? NotAllRead : null, list["rows"].AsArray() == null ? TacSimFeedWords.UnknownList : null }.Where(line => line != null);

        /// <summary>That the server left rows out, or that one cannot be read.</summary>
        internal static List<TacSimKitTableRow> LeftOut(TacSimMoneyLook look, string section, string what = null)
        {
            return LeftOutOf(look.View(section).Data).Select((line, i) => new TacSimKitTableRow { Key = $"{section}:left:{i}", Says = what == null ? line : $"{what}: {line}" }).ToList();
        }

        private static TacSimKitTableRow Row(string key, string kind, TacSimKitCell words, TacSimKitCell end, params TacSimAct[] acts)
        {
            var cells = new List<TacSimKitCell> { words, end };
            if (kind != null) cells.Insert(0, new TacSimKitCell { Words = kind, Ink = TacSimKitInk.Quiet });
            return new TacSimKitTableRow { Key = key, Cells = cells.ToArray(), Acts = acts.Where(act => act != null).ToArray() };
        }

        // ---- Accounts ---------------------------------------------------------------------------------------------------

        /// <summary>The player's own account of credits: the one that is not closed, with the lowest number. Null without one.</summary>
        internal static JsonNode OwnAccount(JsonNode accounts) => TacSimFeedWords.Rows(accounts).Where(row => IsTrue(row, "is_personal") && row.Str("instrument") == TacSimAccountPicks.Credits && row.Str("status") != "closed" && row["id"].IsNumber)
            .OrderBy(row => row.Long("id")).FirstOrDefault();

        /// <summary>The name of an account that the player can look at, and `account #47` of any other. Its number stands behind it where another one has the same name.</summary>
        internal static string NameOfAccount(JsonNode accounts, string id, string told = null)
        {
            var row = TacSimAccountPicks.AccountOf(accounts, id);
            string name = row != null && IsText(row, "name") ? row.Str("name") : told;
            if (name == null) return $"account #{id ?? Unknown}";
            return TacSimFeedWords.Rows(accounts).Exists(one => one.Str("name") == name && Id(one) != id) ? $"{name} (#{id ?? Unknown})" : name;
        }

        /// <summary>The same with its number, for what the second press of a payment names.</summary>
        internal static string NumberedAccount(JsonNode accounts, string id) => TacSimAccountPicks.AccountOf(accounts, id) is { } row && IsText(row, "name") ? $"{row.Str("name")} (#{id})" : $"account #{id}";

        /// <summary>An account, a contract, a person or an organization that a request names.</summary>
        private static string Who(JsonNode who, JsonNode accounts)
        {
            if (who.Str("kind") == "account" && Id(who) is { } id) return NameOfAccount(accounts, id, IsText(who, "name") ? who.Str("name") : null);
            if (who.Str("kind") == "contract" && IsText(who, "name")) return $"the contract {who.Str("name")}";
            return Party(who);
        }

        internal static string OwnerWords(JsonNode row) => Whose(row, "your account", name => $"account of {name}");

        /// <summary>Another account than the one on the card: what is free on it, and whether the player may pay from it.</summary>
        internal static TacSimKitTableRow OtherAccount(JsonNode row)
        {
            string status = StatusOf(row);
            return Row($"account:{Plain(row, "id")}", "Account", new TacSimKitCell { Words = Plain(row, "name"), IsStrong = true, Second = Joined(OwnerWords(row), status, MayPayWords(row)) }, new TacSimKitCell { Words = TacSimMoneyWords.Amount(row, "available"), IsFigure = true, Span = 2 });
        }

        private static string MayPayWords(JsonNode row) => IsTrue(row, "may_spend") ? null : IsFalse(row, "may_spend") ? MayNotPay : $"Whether you may pay from it is {Unknown}.";
        private static string StatusOf(JsonNode row) => row.Str("status") == "active" ? null : Plain(row, "status").Replace('_', ' ');

        /// <summary>An account with its figures, in the narrow list beside the form.</summary>
        internal static TacSimKitTableRow Account(JsonNode row, TacSimMoneyLook look)
        {
            string id = Id(row), status = StatusOf(row);
            TacSimKitCell Line(string words) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet };
            var body = new List<TacSimKitCell>
            {
                Line($"{TacSimMoneyWords.Amount(row, "available")} to spend{Dot}{TacSimMoneyWords.Amount(row, "held")} set aside{Dot}{TacSimMoneyWords.Amount(row, "posted")} in all"),
                Line(TacSimFeedWords.Capital($"{OwnerWords(row)}, #{Plain(row, "id")}")),
            };
            if (MayPayWords(row) is { } why) body.Add(Line(why));
            if (status != null) body.Add(new TacSimKitCell { Tag = (status, status == Unknown ? TacSimKitTone.Open : TacSimKitTone.Bad), TagIsFirst = true, OverTag = 4f });
            return Told(new TacSimKitTableRow
            {
                Key = $"account:{Plain(row, "id")}", Cells = new[] { new TacSimKitCell { Words = Plain(row, "name"), IsStrong = true } }, Body = body.ToArray(),
                Acts = new[] { Reads($"history:{id}", "History", id == null ? null : $"@econ/history #{id}"), Reads($"rule:{id}", "Rule for signatures", id == null ? null : $"@account/show #{id}") },
            }, look);
        }

        // ---- Money set aside --------------------------------------------------------------------------------------------

        /// <summary>What lies on this account for something, in the order of the feed. Money for which the player only signs is not among them.</summary>
        internal static List<JsonNode> HoldsOn(JsonNode holds, string account) => TacSimFeedWords.Rows(holds).FindAll(row => row.Str("role") == "payer" && account != null && Id(row, "account_id") == account);

        private static bool IsOfAContract(JsonNode row) => row.Str("purpose") == "contract" || IsNullField(row, "purpose");

        /// <summary>For whom and for what it is set aside, in one line.</summary>
        internal static string WhatFor(JsonNode row, TacSimMoneyLook look)
        {
            if (IsOfAContract(row)) return Id(row, "contract_id") is { } contract ? $"held for the contract {ContractName(look, contract)}" : HiddenContract;
            return Joined(ForWhom(row, look), IsText(row, "reason") && row.Str("reason").Length > 0 ? row.Str("reason") : row.ContainsKey("reason") ? null : $"what for is {Unknown}") is { Length: > 0 } words ? words : "without a reason";
        }

        private static string ForWhom(JsonNode row, TacSimMoneyLook look)
        {
            if (row.Str("role") == "payee") return $"for {Whose(row, "you", name => name)}";
            // The fee of an order is kept for its order: the server names the payer as the one who has it then.
            if (row.Str("purpose") != "manual" || IsNullField(row, "beneficiary")) return null;
            return row["beneficiary"].Str("id") is { } id && id == look.Me ? "for you" : $"for {Party(row["beneficiary"])}";
        }

        private static string ContractName(TacSimMoneyLook look, string id)
        {
            var row = look.Rows(Contracts).Find(one => Id(one) == id);
            return row != null && IsText(row, "name") ? row.Str("name") : $"#{id}";
        }

        /// <summary>One that lies on another account than the player's own says on which.</summary>
        private static string OnWhich(JsonNode row, TacSimMoneyLook look)
        {
            if (row.Str("role") == "payee") return null;
            if (IsNullField(row, "account_id")) return "on an account that you may not look at";
            string id = Id(row, "account_id");
            return id != null && id == Id(OwnAccount(look.Of(Accounts)) ?? JsonNode.Null) ? null : $"on {NameOfAccount(look.Of(Accounts), id)}";
        }

        internal static TacSimKitTableRow Hold(JsonNode row, TacSimMoneyLook look)
        {
            string id = Id(row), amount = TacSimMoneyWords.Amount(row, "amount"), role = row.Str("role"), contract = Id(row, "contract_id");
            bool known = IsText(row, "amount_text");
            var cell = new TacSimKitCell
            {
                Second = Joined(OnWhich(row, look), IsNullField(row, "expires") ? null : $"goes back by itself {TacSimMoneyWords.Clock(row["expires"], look.Frame(Holds), look.Passed(Holds))}"),
            };
            string what = WhatFor(row, look);
            if (IsOfAContract(row) && contract != null) cell.Parts = new (string, Action)[] { (what, () => look.Open(TacSimMoneySection.Contracts, contract)) };
            else cell.Words = what;
            var acts = new List<TacSimAct>();
            // What is held for a contract has no button at all: the contract alone pays it out or gives it back.
            if (!IsOfAContract(row))
            {
                string from = IsNullField(row, "account_id") ? "the account that it came from" : NumberedAccount(look.Of(Accounts), Id(row, "account_id"));
                if (role != "payee" || IsTrue(row, "can_release"))
                    acts.Add(look.Wire(Dressed(Ends("Release", PortGateButton.From(row, "can_release"), id == null ? null : $"@hold/release #{id}", $"gives {amount} back to {from}", known), $"hold:{id}:release"), Holds));
                if (role == "payee" && row.Str("purpose") == "manual") acts.Add(TakeIt(row, look, id, amount, known));
            }
            return Told(new TacSimKitTableRow { Key = $"hold:{Plain(row, "id")}", Set = 1, FromTop = true, Cells = new[] { new TacSimKitCell { Words = amount, IsFigure = true }, cell }, Acts = acts.ToArray() }, look);
        }

        /// <summary>Into an account of the one whom it is for.</summary>
        private static TacSimAct TakeIt(JsonNode row, TacSimMoneyLook look, string id, string amount, bool known)
        {
            var gate = PortGateButton.From(row, "can_capture");
            string key = $"hold:{id}:take", minor = Id(row, "amount_minor");
            if (!gate.Interactable) return Dressed(TacSimAct.From("Take it", gate, null), key);
            string Of(JsonNode of, string field) => of.ContainsKey(field) ? of[field].ToJson() : null;
            var into = look.Rows(Accounts).FindAll(account => Id(account) != null && StatusOf(account) == null && Of(account, "is_personal") == Of(row, "is_personal") && Of(account, "organization_id") == Of(row, "organization_id") && Of(account, "id") != Of(row, "account_id"));
            if (into.Count == 0) return Dressed(TacSimAct.Off("Take it", NoIntoAccount), key);
            return OneOf(look, key, "Take it", "Take it into", into.ConvertAll(account =>
            {
                string to = Id(account);
                var act = Ends(into.Count == 1 ? "Take it" : NumberedAccount(look.Of(Accounts), to), gate, id == null || minor == null ? null : $"@hold/capture #{id}=#{to} {minor}", $"takes {amount} into {NumberedAccount(look.Of(Accounts), to)}", known);
                return look.Wire(Dressed(act, into.Count == 1 ? key : $"{key}:{to}"), Holds);
            }));
        }

        // ---- Signatures -------------------------------------------------------------------------------------------------

        /// <summary>It waits for this player: somebody else asked for it, the player has not signed yet, and a signature is still missing.</summary>
        internal static bool WantsSignature(JsonNode row) => !IsTrue(row, "requested_by_you") && !IsTrue(row, "approved_by_you") && !HasAllSignatures(ListOf(row["accounts"]));

        /// <summary>Every account has as many as it needs. The request stands all the same until the one who asked gives the order again, and others can still sign it.</summary>
        private static bool HasAllSignatures(List<JsonNode> accounts) =>
            accounts != null && accounts.Count > 0 && accounts.TrueForAll(one => one["needed_count"].IsNumber && one["approved_count"].IsNumber && one.Long("approved_count") >= one.Long("needed_count"));

        /// <summary>The soonest to lapse first, then by name, and what the player has signed behind the others.</summary>
        internal static List<JsonNode> SignaturesInOrder(TacSimMoneyLook look) => look.Rows(Approvals).OrderBy(row => IsTrue(row, "approved_by_you"))
            .ThenBy(row => TacSimMoneyWords.SecondsTo(Utc(row["expires_utc"]), look.Frame(Approvals), 0d) ?? double.MaxValue).ThenBy(row => Plain(row["requested_by"], "name"), StringComparer.OrdinalIgnoreCase).ToList();

        private static JsonNode Utc(JsonNode at)
        {
            var deadline = JsonNode.NewObject();
            deadline["clock"] = JsonNode.FromString("utc");
            deadline["at"] = at;
            return deadline;
        }

        internal static TacSimKitTableRow Signature(JsonNode row, TacSimMoneyLook look, bool withKind)
        {
            string id = Id(row), by = Party(row["requested_by"]);
            bool isMine = IsTrue(row, "requested_by_you"), isSigned = IsTrue(row, "approved_by_you");
            var names = look.Of(Accounts);
            var accounts = ListOf(row["accounts"]);
            var payees = ListOf(row["payees"]);
            string to = payees == null ? Unknown : payees.Count == 0 ? "somebody who was not kept" : TacSimChartWords.And(payees.Select(one => Who(one, names)));
            string paid = accounts == null || accounts.Count == 0 ? $"an {Unknown} amount" : TacSimChartWords.And(accounts.Select(one => $"{TacSimMoneyWords.Amount(one, "amount", NotKept)} from {NameOfAccount(names, Id(one))}"));
            string what = $"{paid} to {to}";
            // Of two accounts each has its own rule, so each says how many have signed for it.
            string Signed(JsonNode one) => $"{Plain(one, "approved_count")} of {Plain(one, "needed_count")} signatures";
            string signed = accounts == null || accounts.Count == 0 ? $"how many have signed is {Unknown}" : accounts.Count == 1 ? Signed(accounts[0]) : string.Join(", ", accounts.Select(one => $"{NameOfAccount(names, Id(one))} {Signed(one)}"));
            string left = TacSimMoneyWords.Left(row["expires_utc"], look.Frame(Approvals), look.Passed(Approvals));
            string lapses = left == null ? $"when it lapses is {Unknown}" : left.Length == 0 ? "it has lapsed" : $"lapses in {left}";
            bool isComplete = accounts != null && accounts.Count > 0 && accounts.All(one => IsText(one, "amount_text")) && payees != null && payees.Count > 0;

            TacSimAct approve = null;
            if (!isSigned)
            {
                approve = Ends("Approve", PortGateButton.From(row, "can_approve"), id == null ? null : $"@econ/approve #{id}", $"signs for {what}", isComplete);
                if (isMine && approve.Offered) approve = TacSimAct.Off("Approve", OwnRequest);
                look.Wire(Dressed(approve, $"sign:{id}:approve"), Approvals);
            }
            var deny = look.Wire(Red(Ends("Deny", PortGateButton.From(row, "can_deny"), id == null ? null : $"@econ/deny #{id}", $"ends the request for {what}"), $"sign:{id}:deny"), Approvals);
            string Third()
            {
                string enough = HasAllSignatures(accounts) ? $"{EnoughSigned} {(isMine ? "Give the order again." : $"{by} gives the order again.")}" : null;
                return isSigned ? enough == null ? HasSigned : $"{HasSigned} {enough}" : enough;
            }
            var words = new TacSimKitCell
            {
                Words = isMine ? $"You ask for {what}" : $"{by} asks for {what}", IsStrong = true, Second = Joined(signed, lapses, TacSimMoneyWords.OfOrganization(row)), Third = Third(),
            };
            var made = Row($"sign:{Plain(row, "id")}", withKind ? "Signature" : null, words, null, deny, approve);
            if (approve != null && look.IsArmed(approve)) made.Then = AfterSigning(accounts, by);
            return Told(made, look);
        }

        /// <summary>
        /// What the signature of the player brings about, behind the sentence of the second press. A signature counts only for the accounts whose own rule takes
        /// this player, and no field says for which. So with more than one account nobody says how many are still missing.
        /// </summary>
        internal static string AfterSigning(List<JsonNode> accounts, string by)
        {
            if (accounts == null || accounts.Count == 0) return null;
            if (HasAllSignatures(accounts)) return "It needs no further signature.";
            string again = $"It pays nothing: {by} gives the order again.";
            if (accounts.Count > 1) return $"Your signature counts for the accounts that you may sign for. {again}";
            if (!accounts[0]["needed_count"].IsNumber || !accounts[0]["approved_count"].IsNumber) return again;
            long missing = accounts[0].Long("needed_count") - accounts[0].Long("approved_count") - 1L;
            return missing == 0L ? $"It is the last signature, and it pays nothing: {by} gives the order again." : $"{missing} more {(missing == 1L ? "signature is" : "signatures are")} needed after yours.";
        }

        // ---- Debts ------------------------------------------------------------------------------------------------------

        internal static bool IsOwed(JsonNode row) => row.Str("role") == "debtor";
        /// <summary>It is past its time. `missed_total` alone says nothing of a charge that comes again: it counts every payment that was ever missed, also one that was paid since.</summary>
        internal static bool IsLate(JsonNode row) => row.Str("status") == "grace" || row.Str("status") == "delinquent" || row.Str("status") == "active" && IsFalse(row, "repeats") && row["missed_total"].IsNumber && row.Long("missed_total") > 0L;

        /// <summary>What is free on its account when that does not cover the next payment, and else null. Only where the payment, its time and the account are all known.</summary>
        internal static string NotCovered(JsonNode row, TacSimMoneyLook look)
        {
            var account = TacSimAccountPicks.AccountOf(look.Of(Accounts), Id(row, "debit_account_id"));
            if (account == null || !account["available_minor"].IsNumber || !row["amount_minor"].IsNumber || TacSimMoneyWords.SecondsTo(row["due"], look.Frame(Debts), 0d) == null) return null;
            return account.Long("available_minor") < row.Long("amount_minor") ? TacSimMoneyWords.Amount(account, "available") : null;
        }

        /// <summary>A debt that the player can do something about, or that is late, or whose next payment the account does not cover. One that pays itself is none of these.</summary>
        internal static bool NeedsPayer(JsonNode row, TacSimMoneyLook look) => IsOwed(row) && (IsTrue(row, "can_pay") || IsLate(row) || NotCovered(row, look) != null);

        /// <summary>The soonest first, then by name, and what has no time behind them. Never by the amount.</summary>
        internal static List<JsonNode> DebtsInOrder(TacSimMoneyLook look) => look.Rows(Debts).OrderBy(row => TacSimMoneyWords.SecondsTo(row["due"].IsObject ? row["due"] : row["grace_deadline"], look.Frame(Debts), 0d) ?? double.MaxValue)
            .ThenBy(Creditor, StringComparer.OrdinalIgnoreCase).ToList();

        private static string Creditor(JsonNode row) => !row.ContainsKey("counterparty") ? Unknown : row["counterparty"].IsNull ? NotNamed : Party(row["counterparty"]);

        /// <summary>The word of the server for what a debt is for (`cause_word` in `port_finance_feed/obligations.rs`), and another one as it came.</summary>
        private static string ForWhat(JsonNode row)
        {
            switch (row.Str("cause"))
            {
                case "berth": return " for the berth";
                case "locker": return " for the locker";
                case "wage": return " for wages";
                case "relay": return " for the relay";
                case "fine": return " for a fine";
                case "port_fine": return " for a fine of the port";
                case "release_fee": return " for a release fee";
                case "charge": return " for a charge";
                case "contract": return " for a contract";
                case "other": return string.Empty;
                default: return $" for {Plain(row, "cause").Replace('_', ' ')}";
            }
        }

        /// <summary>`5 cr to Stickney Yards for the berth`, and `from` somebody for what is owed to the player.</summary>
        internal static string DebtWords(JsonNode row) => $"{TacSimMoneyWords.Amount(row, "amount")} {(row.Str("role") == "creditor" ? "from" : "to")} {Creditor(row)}{ForWhat(row)}";

        /// <summary>`every hour (game day)`: what the server counts on the clock of the game in the player's own time first. Empty for a single payment.</summary>
        internal static string Rate(JsonNode row)
        {
            if (IsFalse(row, "repeats")) return null;
            if (row["repeat_ic_secs"].IsNumber)
            {
                long secs = row.Long("repeat_ic_secs");
                if (secs != Day) return secs % Day == 0L ? $"every {TacSimMoneyWords.Span(secs / TacSimIcRate.Now)} ({secs / Day} game days)" : $"every {TacSimChartWords.Flight(secs)}";
                return $"every {(Day / TacSimIcRate.Now == Hour ? "hour" : TacSimMoneyWords.Span(Day / TacSimIcRate.Now))} (game day)";
            }
            if (row["repeat_utc_secs"].IsNumber)
            {
                long secs = row.Long("repeat_utc_secs");
                return secs == Hour ? "every real hour" : secs == Day ? "every real day" : $"every {TacSimMoneyWords.Span(secs)}, in real time";
            }
            return IsTrue(row, "repeats") ? $"again and again, how often is {Unknown}" : $"whether it comes again is {Unknown}";
        }

        private static string WhenDue(JsonNode row, TacSimMoneyLook look)
        {
            if (row.Str("status") == "grace") return Joined(Missed(row["grace_missed"]), row["grace_deadline"].IsObject ? $"the grace ends {TacSimMoneyWords.Clock(row["grace_deadline"], look.Frame(Debts), look.Passed(Debts))}" : null);
            if (row["due"].IsObject) return $"{(IsTrue(row, "repeats") ? "next" : "due")} {TacSimMoneyWords.Clock(row["due"], look.Frame(Debts), look.Passed(Debts))}";
            // Beside `Pay now` it would read as if there were nothing to pay.
            if (IsNullField(row, "due") && IsTrue(row, "can_pay")) return null;
            return IsNullField(row, "due") ? "no payment is due to be taken" : $"when it is due is {Unknown}";
        }

        private static string Missed(JsonNode count) => !count.IsNumber ? $"how many payments were missed is {Unknown}" : count.AsLong() == 1L ? "1 payment missed" : $"{count.AsLong().ToString(CultureInfo.InvariantCulture)} payments missed";

        private static (string, TacSimKitTone)? StateOf(JsonNode row)
        {
            switch (row.Str("status"))
            {
                case "active": return null;
                case "grace": return ("in grace", TacSimKitTone.Bad);
                case "delinquent": return ("delinquent", TacSimKitTone.Bad);
                case "suspended": return ("suspended", TacSimKitTone.Plain);
                case null: return (Unknown, TacSimKitTone.Open);
                default: return (row.Str("status").Replace('_', ' '), TacSimKitTone.Open);
            }
        }

        /// <summary>
        /// What stands in place of `Pay now`, or null where the button stands. The server speaks of the player's own list (`+debts`) alone. Of every other debt it
        /// says that the player does not owe it, which would be wrong beside one of an organization, so the client says what becomes of that one.
        /// </summary>
        internal static string WhyNoPay(JsonNode row)
        {
            if (!IsOwed(row) || IsTrue(row, "can_pay")) return null;
            if (IsTrue(row, "is_personal") && (IsTrue(row, "in_debts") || IsTrue(row, "repeats"))) return row.ContainsKey("can_pay") ? IsText(row, "pay_blocked_text") ? row.Str("pay_blocked_text") : NotByHand : PortGateButton.NotSaid;
            return row["due"].IsObject ? $"It is taken from {Whose(row, "your account", name => $"the account of {name}")} when it falls due." : NotByHand;
        }

        /// <param name="withKind">For the overview, which has only what the payer can act on.</param>
        internal static TacSimKitTableRow Debt(JsonNode row, TacSimMoneyLook look, bool withKind)
        {
            string id = Id(row), what = DebtWords(row), amount = TacSimMoneyWords.Amount(row, "amount");
            bool known = IsText(row, "amount_text");
            var acts = new List<TacSimAct>();
            if (IsOwed(row) && IsTrue(row, "can_pay"))
                acts.Add(look.Wire(Dressed(Ends("Pay now", PortGateButton.From(row, "can_pay"), id == null ? null : $"+debts/pay {id}", $"pays {what}", known), $"debt:{id}:pay", known ? amount : null), Debts));
            // The server says no to everybody but the one who is owed.
            if (row.Str("role") == "creditor")
            {
                TacSimAct Act(string label, string gate, string verb, string names) => look.Wire(Dressed(Ends(label, PortGateButton.From(row, gate), id == null ? null : $"@obligation/{verb} #{id}", names, known), $"debt:{id}:{verb}"), Debts);
                acts.Add(Act("Ask for payment", "can_advance", "advance", $"makes one payment of {amount} fall due"));
                if (row.Str("status") != "active" || IsTrue(row, "can_reinstate")) acts.Add(Act("Take payments again", "can_reinstate", "reinstate", $"takes payments of {amount} again, without those that were missed"));
                acts.Add(Red(Act("Forgive", "can_cancel", "cancel", $"forgives the debt of {amount}"), $"debt:{id}:cancel"));
            }
            string free = IsOwed(row) ? NotCovered(row, look) : null;
            bool counts = !withKind && row["missed_total"].IsNumber && row.Long("missed_total") > 0L && row.Str("status") != "grace";
            var words = new TacSimKitCell
            {
                Words = what, IsStrong = true, Second = Joined(Rate(row), WhenDue(row, look), counts ? $"{Missed(row["missed_total"])} in all" : null, TacSimMoneyWords.OfOrganization(row), $"debt #{Plain(row, "id")}"),
                Third = free == null ? null : $"The account has {free} to spend, which does not cover it.",
            };
            var made = Row($"debt:{Plain(row, "id")}", withKind ? "Debt" : null, words, StateOf(row) is { } state ? new TacSimKitCell { Tag = state } : null, acts.ToArray());
            made.Under = WhyNoPay(row);
            return Told(made, look);
        }

        /// <summary>The soonest payment that the server takes from this account by itself, and how many more there are. Null without any.</summary>
        internal static string TakenByItself(TacSimMoneyLook look, string account)
        {
            var due = look.Rows(Debts).Where(row => IsOwed(row) && IsTrue(row, "is_personal") && IsTrue(row, "repeats") && (row.Str("status") == "active" || row.Str("status") == "grace") && account != null && Id(row, "debit_account_id") == account)
                .Select(row => (row, secs: TacSimMoneyWords.SecondsTo(row["due"], look.Frame(Debts), look.Passed(Debts)))).Where(one => one.secs != null).OrderBy(one => one.secs).ThenBy(one => Creditor(one.row), StringComparer.OrdinalIgnoreCase).ToList();
            if (due.Count == 0) return null;
            var first = due[0].row;
            return $"{DebtWords(first)} is taken {TacSimMoneyWords.Clock(first["due"], look.Frame(Debts), look.Passed(Debts))}{(due.Count > 1 ? $", and {due.Count - 1} more" : string.Empty)}";
        }

        // ---- The pages --------------------------------------------------------------------------------------------------

        /// <summary>Everything that waits for the player, by kind in the order of the sidebar, and within a kind by the time that is left. What is not here waits in its section, or for somebody else.</summary>
        internal static List<TacSimKitTableRow> NeedsYou(TacSimMoneyLook look)
        {
            var signatures = SignaturesInOrder(look).FindAll(WantsSignature);
            var contracts = TacSimContractRows.InOrder(look).FindAll(TacSimContractRows.WantsPlayer);
            var debts = DebtsInOrder(look).FindAll(row => NeedsPayer(row, look));
            int count = signatures.Count + contracts.Count + debts.Count;
            var left = LeftOut(look, Approvals, "Signatures").Concat(LeftOut(look, Contracts, "Contracts")).Concat(LeftOut(look, Debts, "Debts")).ToList();
            var rows = new List<TacSimKitTableRow> { new TacSimKitTableRow { Key = "needs", Group = "Needs you", Aside = count > 0 ? $"{count}{Dot}signatures, contracts, debts" : left.Count > 0 ? "nothing that can be read" : "nothing waits" } };
            rows.AddRange(signatures.Select(row => Signature(row, look, withKind: true)));
            rows.AddRange(contracts.Select(row => TacSimContractRows.Waiting(row, look)));
            rows.AddRange(debts.Select(row => Debt(row, look, withKind: true)));
            if (count == 0)
            {
                void Says(string section, string words)
                {
                    if (look.Of(section)["rows"].AsArray() is { Count: 0 }) rows.Add(new TacSimKitTableRow { Key = $"none:{section}", Says = words });
                }
                Says(Approvals, NoSignature);
                Says(Contracts, NoContract);
                Says(Debts, NoDebt);
            }
            rows.AddRange(left);
            return rows;
        }

        internal static List<TacSimKitTableRow> Overview(TacSimMoneyLook look)
        {
            string own = OwnAccount(look.Of(Accounts)) is { } account ? Id(account) : null;
            return look.Rows(Accounts).Where(row => own == null || Id(row) != own).Select(OtherAccount).Concat(LeftOut(look, Accounts, "Accounts")).Concat(NeedsYou(look)).ToList();
        }

        /// <summary>The accounts, and under them what is set aside on them or for the player.</summary>
        internal static List<TacSimKitTableRow> AccountsAndHolds(TacSimMoneyLook look)
        {
            var rows = look.Rows(Accounts).ConvertAll(row => Account(row, look));
            if (rows.Count == 0) rows.Add(new TacSimKitTableRow { Key = "none:accounts", Says = NoAccount });
            rows.AddRange(LeftOut(look, Accounts));
            rows.Add(new TacSimKitTableRow { Key = "set-aside", Group = "Set aside" });
            var holds = look.Rows(Holds).ConvertAll(row => Hold(row, look));
            rows.AddRange(holds);
            var left = LeftOut(look, Holds);
            if (holds.Count == 0 && left.Count == 0) rows.Add(new TacSimKitTableRow { Key = "none:holds", Says = NoHold });
            rows.AddRange(left);
            return rows;
        }

        internal static List<TacSimKitTableRow> Signatures(TacSimMoneyLook look) => SignaturesInOrder(look).ConvertAll(row => Signature(row, look, withKind: false)).Concat(LeftOut(look, Approvals)).ToList();

        internal static List<TacSimKitTableRow> DebtGroups(TacSimMoneyLook look)
        {
            var (all, rows) = (DebtsInOrder(look), new List<TacSimKitTableRow>());
            void Group(string key, string head, Predicate<JsonNode> isIn)
            {
                var its = all.FindAll(isIn);
                if (its.Count == 0) return;
                rows.Add(new TacSimKitTableRow { Key = key, Group = head, Aside = "the next one first" });
                rows.AddRange(its.Select(row => Debt(row, look, withKind: false)));
            }
            Group("owes", "You owe", IsOwed);
            Group("owed", "Owed to you", row => row.Str("role") == "creditor");
            Group("unknown", "Who owes it is unknown", row => !IsOwed(row) && row.Str("role") != "creditor");
            rows.AddRange(LeftOut(look, Debts));
            return rows;
        }
    }
}
