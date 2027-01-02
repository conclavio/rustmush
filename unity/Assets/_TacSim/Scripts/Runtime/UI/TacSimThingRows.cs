using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimAssets;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimMoneyState;
using static TacSim.UI.TacSimTreasury;
using static TacSim.UI.TacSimVaults;

namespace TacSim.UI
{
    /// <summary>What the player picked and typed in the forms to lend something and to ask who may use it.</summary>
    internal struct TacSimLoanForm
    {
        /// <summary>The thing by its number, the offer as <see cref="TacSimAssets.OfferKey"/> names it, or the ship or rig to ask about.</summary>
        public string What;
        /// <summary>For what, as `unit.operate_crew`.</summary>
        public string Use;
        /// <summary>To whom, as the command takes it, and how that one is called.</summary>
        public string Who, WhoWords;
        public string Purpose;
        public bool MayLendOn;
    }

    /// <summary>
    /// The things, the loans, the vaults and the cargo of a lost ship as rows of a table, and the acts of the forms to lend. The server decides what a player
    /// may do, and a row says why not in the server's words. A field that is not there is unknown, never "no".
    /// </summary>
    internal static class TacSimThingRows
    {
        internal const string LendThingId = "thing:lend", LendUnitId = "loan:lend", CheckId = "loan:check", PickThing = "Choose what to lend.", PickUse = "Choose what for.", PickWho = "Say who gets it.", PickPerson = "Say who gets it, by number.", PickUnit = "Choose a ship or a rig.",
            NoVaults = "You have no vault.", NoWhere = "The server did not say where it can go.", OnlyLots = "Only what lies there as a lot can be brought in.";
        private const string Unknown = TacSimFeedWords.Unknown;
        private static readonly Regex Principal = new Regex(@"^(#[1-9][0-9]{0,17}|org:[A-Za-z0-9_.-]+)$"), Number = new Regex(@"^#?([1-9][0-9]{0,17})$");

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[] { new TacSimKitColumn { Least = 78f }, new TacSimKitColumn { Grows = true, Least = 220f }, new TacSimKitColumn { IsRight = true }, new TacSimKitColumn() };

        private static TacSimKitCell Kind(string word) => new TacSimKitCell { Words = word, Ink = TacSimKitInk.Quiet };
        private static TacSimKitCell[] Lines(IEnumerable<string> lines) => lines.Where(line => line != null).Select(line => new TacSimKitCell { Words = line }).ToArray();
        private static string The(JsonNode thing) => $"the {Plain(thing, "object_name")} ({Plain(thing, "object_id")})";

        /// <summary>A name that two rows have needs the number behind it, in quiet ink.</summary>
        private static string Aside(List<JsonNode> all, JsonNode row, string name, string id) => all.Count(one => Plain(one, name) == Plain(row, name)) > 1 ? Plain(row, id) : null;

        // ---- Things -----------------------------------------------------------------------------------------------------

        /// <param name="isOpen">Whether the row with this key is open.</param>
        internal static TacSimKitTableRow Thing(JsonNode row, TacSimMoneyLook look, Func<string, bool> isOpen, Action<string> turn, Action<string> lend)
        {
            string id = IdOf(row, "object_id"), key = $"thing:{Plain(row, "object_id")}", owner = OwnerOf(row);
            var assign = PortGateButton.From(row, "can_assign");
            var acts = new List<TacSimAct>();
            if (assign.Offered) acts.Add(new TacSimAct { Id = $"{key}:lend", Label = "Lend", Local = assign.Interactable && id != null ? () => lend(id) : (Action)null, Reason = assign.Reason, IsUnknown = assign.IsUnknown });
            var back = look.Wire(Red(Ends("Take back", PortGateButton.From(row, "can_unassign"), TacSimEconomyParsers.FormatAssetUnassignCommand(id), $"takes {The(row)} back from {Party(row["assignment"]["to"])}"), $"{key}:back"), Assets);
            if (back.Offered) acts.Add(back);
            var put = PutInto(row, look, id, key);
            if (put.Offered) acts.Add(put);
            bool open = isOpen(key);
            return Told(new TacSimKitTableRow
            {
                Key = key, FromTop = true, IsPicked = open, Open = () => turn(key), Acts = acts.ToArray(), Body = open ? Lines(LinesOf(row, look.Frame(Assets), look.Passed(Assets)).DefaultIfEmpty("Nothing more is told of it.")) : null,
                Cells = new[] { Kind(KindOf(row)), new TacSimKitCell { Words = Plain(row, "object_name"), IsStrong = true, Second = Joined(ShortOf(row), owner.Length > 0 ? owner.Substring(2) : null, Plain(row, "object_id")) }, null },
            }, look);
        }

        /// <summary>Into a vault that takes it now. That of another party of a contract has no name for the player, who cannot take the thing out of it again.</summary>
        private static TacSimAct PutInto(JsonNode row, TacSimMoneyLook look, string id, string key)
        {
            var gate = PortGateButton.From(row, "can_deposit");
            string all = $"{key}:put";
            if (!gate.Interactable) return Dressed(TacSimAct.From("Put into a vault", gate, null), all);
            var into = row["deposit_into"].AsArray() ?? new List<JsonNode>();
            if (into.Count == 0) return Dressed(TacSimAct.Off("Put into a vault", NoWhere), all);
            bool one = into.Count == 1;
            return OneOf(look, all, "Put into ...", $"Put the {Plain(row, "object_name")} into", into.ConvertAll(vault =>
            {
                string command = TacSimEconomyParsers.FormatVaultDepositCommand(id, IdOf(vault, "vault_id")), which = $"{all}:{Plain(vault, "vault_id")}", contract = $"contract #{Plain(vault, "contract_id")}";
                TacSimAct act;
                if (IsNullField(vault, "vault_name"))
                    act = Ends($"Hand over for {contract}", gate, command, $"hands {The(row)} over into the vault of {contract}, which is not yours");
                else
                {
                    string name = StoreOf(vault, look) + (vault["contract_id"].IsNumber ? $", for {contract}" : string.Empty);
                    act = TacSimAct.From(one ? $"Put into {name}" : name, gate, command);
                    act.GoesOnce = true;
                }
                return look.Wire(Dressed(act, which), Assets);
            }));
        }

        /// <summary>A vault that a row names, as the list of the vaults calls it.</summary>
        private static string StoreOf(JsonNode vault, TacSimMoneyLook look)
        {
            string id = Plain(vault, "vault_id");
            if (TacSimMoneyWords.StoresOf(look.Of(Vaults)).TryGetValue(id, out var store)) return store.Aside == null ? store.Words : $"{store.Words} ({store.Aside})";
            // That list can be cut, or not be here yet. The name of a locker says which one it is all the same.
            var locker = JsonNode.NewObject();
            (locker["kind"], locker["vault_name"]) = (JsonNode.FromString("locker"), vault["vault_name"]);
            return TacSimMoneyWords.Store(locker);
        }

        // ---- Loans ------------------------------------------------------------------------------------------------------

        internal static TacSimKitTableRow Loan(JsonNode row, TacSimMoneyLook look)
        {
            string use = UseWords(Plain(row, "capability")), units = UnitsOf(row), to = GivenTo(row), id = Plain(row, "grant_id");
            var gate = PortGateButton.From(row, "can_revoke");
            // Who was lent something cannot revoke it, and the server's reason says only that it was refused.
            bool isMine = row["given_by"].Str("id") is { } by && by == look.Me;
            var revoke = gate.Interactable || gate.IsUnknown || gate.Offered && isMine ? look.Wire(Red(Ends("Revoke", gate, TacSimEconomyParsers.FormatUnitGrantRevokeCommand(IdOf(row, "grant_id")), $"takes back from {to}: {use}, on {units}"), $"loan:{id}:revoke"), Grants) : null;
            return Told(new TacSimKitTableRow
            {
                Key = $"loan:{id}", Acts = revoke == null ? Array.Empty<TacSimAct>() : new[] { revoke },
                Cells = new[] { Kind("Loan"), new TacSimKitCell { Words = $"{use} on {units}", IsStrong = true, Span = revoke == null ? 3 : 2, Second = Joined($"from {Party(row["given_by"])} to {to}", EndOf(row, look.Frame(Grants), look.Passed(Grants)), IsTrue(row, "is_delegable") ? "may be lent on" : null, $"loan {id}") }, null },
            }, look);
        }

        internal static List<TacSimKitTableRow> Things(TacSimMoneyLook look, Func<string, bool> isOpen, Action<string> turn, Action<string> lend)
        {
            var rows = new List<TacSimKitTableRow>();
            Group(rows, look, Assets, "Things", NoAssets, row => Thing(row, look, isOpen, turn, lend));
            Group(rows, look, Grants, "Loans of ships and rigs", NoGrants, row => Loan(row, look));
            return rows;
        }

        /// <summary>One of the lists of a page: each says for itself that it is empty, that it was cut, or that there is no answer on it.</summary>
        private static void Group(List<TacSimKitTableRow> rows, TacSimMoneyLook look, string section, string head, string none, Func<JsonNode, TacSimKitTableRow> row)
        {
            rows.Add(new TacSimKitTableRow { Key = $"head:{section}", Group = head });
            var view = look.View(section);
            if (view.Data == null)
            {
                rows.Add(new TacSimKitTableRow { Key = $"{section}:notice", Says = view.Notice });
                return;
            }
            // The list says it of the things. The loans come with another feed, and their acts are off for a reason of their own then.
            if (section != Assets && view.Trouble != null) rows.Add(new TacSimKitTableRow { Key = $"{section}:old", Says = view.Notice });
            var its = look.Rows(section).ConvertAll(one => row(one));
            var left = LeftOut(look, section);
            rows.AddRange(its);
            if (its.Count == 0 && left.Count == 0) rows.Add(new TacSimKitTableRow { Key = $"{section}:none", Says = none });
            rows.AddRange(left);
        }

        // ---- The forms --------------------------------------------------------------------------------------------------

        /// <summary>The things that can be lent now.</summary>
        internal static List<TacSimKitPickGroup> ThingPicks(JsonNode assets) => One(TacSimFeedWords.Rows(assets).Where(row => PortGateButton.From(row, "can_assign").Interactable && IsText(row, "object_id"))
            .Select(row => new TacSimKitPick { Id = row.Str("object_id"), Words = Plain(row, "object_name"), Aside = row.Str("object_id") }));

        private static List<TacSimKitPickGroup> One(IEnumerable<TacSimKitPick> rows) => new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = rows.ToList() } };

        /// <summary>A unit has a row for each loan that this one can rest on, and for each its own uses.</summary>
        internal static List<TacSimKitPickGroup> OfferPicks(JsonNode grants) => One(Offers(grants).Select(offer => new TacSimKitPick
        {
            Id = OfferKey(offer), Words = Plain(offer, "unit_name"), Aside = Plain(offer, "unit_id"),
            Second = $"{(IsNullField(offer, "parent_id") ? string.Empty : $"by loan {Plain(offer, "parent_id")}: ")}{string.Join(", ", UsesOf(offer).Select(UseWords))}",
        }));

        internal static List<TacSimKitPickGroup> UsePicks(JsonNode grants, string offer) => One(UsesOf(Offers(grants).Find(one => OfferKey(one) == offer)).Select(use => new TacSimKitPick { Id = use, Words = UseWords(use) }));
        internal static List<TacSimKitPickGroup> AllUses() => One(TacSimEconomyParsers.UnitGrantCapabilities.Select(use => new TacSimKitPick { Id = "unit." + use.id, Words = use.label }));

        /// <summary>The ships and rigs that the player can ask about: what they own or have, what they crew, and what a loan names.</summary>
        internal static List<TacSimKitPickGroup> UnitPicks(JsonNode assets, JsonNode hulls, JsonNode grants) => One(
            TacSimFeedWords.Rows(assets).Where(row => row.Str("kind") == "ship" || row.Str("kind") == "rig").Select(row => (row, what: "object"))
                .Concat(TacSimFeedWords.Rows(hulls).Select(row => (row, what: "hull")))
                .Concat(TacSimFeedWords.Rows(grants).SelectMany(row => row["units"].AsArray() ?? new List<JsonNode>()).Select(row => (row, what: "unit")))
                .Where(unit => IsText(unit.row, unit.what + "_id")).GroupBy(unit => unit.row.Str(unit.what + "_id"))
                .Select(same => new TacSimKitPick { Id = same.Key, Words = Plain(same.First().row, same.First().what + "_name"), Aside = same.Key }));

        /// <summary>Who a form names, as the command takes it: what was picked, or the number that was typed. Null for neither.</summary>
        internal static string WhoOf(string picked, string typed) => picked != TacSimAccountPicks.ByNumber ? picked : Number.Match(typed ?? string.Empty) is { Success: true } number ? "#" + number.Groups[1].Value : Principal.IsMatch(typed ?? string.Empty) ? typed : null;

        /// <summary>A thing that somebody has on loan is taken from them by this, so that takes a second press.</summary>
        internal static TacSimAct LendThing(JsonNode assets, TacSimLoanForm form)
        {
            TacSimAct Off(string why) => Dressed(TacSimAct.Off("Lend", why), LendThingId);
            var row = TacSimFeedWords.Rows(assets).Find(one => form.What != null && one.Str("object_id") == form.What);
            if (row == null) return Off(PickThing);
            var gate = PortGateButton.From(row, "can_assign");
            if (gate.Interactable && form.Who == null) return Off(PickWho);
            string purpose = Regex.Replace(form.Purpose ?? string.Empty, @"\s+", " ").Trim();
            // The server would take the word for an option.
            if (Regex.IsMatch(purpose, @"(^|\s)until=", RegexOptions.IgnoreCase)) return Off("What it is for cannot have until= in it.");
            var act = TacSimAct.From("Lend", gate, TacSimEconomyParsers.FormatAssetAssignCommand(form.What, form.Who, purpose),
                IsNullField(row, "assignment") ? null : $"takes {The(row)} from {Party(row["assignment"]["to"])} and lends it to {form.WhoWords ?? form.Who}");
            act.GoesOnce = true;
            return Dressed(act, LendThingId);
        }

        /// <summary>When the loan ends that this one rests on, or null. It moves by itself, so it is no part of what the first press asks for.</summary>
        internal static string EndOfParent(JsonNode grants, JsonNode frame, double passed, string offer) =>
            Offers(grants).Find(one => OfferKey(one) == offer) is { } rests && ParentOf(grants, rests) is { } parent && TacSimMoneyWords.Left(parent["until_utc"], frame, passed) is { Length: > 0 } left ? $"Loan {Plain(rests, "parent_id")} ends in {left}." : null;

        internal static TacSimAct LendUnit(JsonNode grants, TacSimLoanForm form)
        {
            TacSimAct Off(string why) => Dressed(TacSimAct.Off("Lend", why), LendUnitId);
            var offer = Offers(grants).Find(one => OfferKey(one) == form.What);
            if (offer == null) return Off(PickThing);
            if (!UsesOf(offer).Contains(form.Use)) return Off(PickUse);
            bool isOwn = IsNullField(offer, "parent_id");
            string command = TacSimEconomyParsers.FormatUnitGrantIssueCommand(IdOf(offer, "unit_id"), form.Who, form.Use, form.MayLendOn, 0L, isOwn ? null : Plain(offer, "parent_id"));
            if (command.Length == 0) return Off(PickPerson);
            string ends = isOwn ? "until you revoke it" : $"until you revoke it or loan {Plain(offer, "parent_id")} ends";
            // Without the loan that it rests on the command is refused, and nobody can tell why.
            return Dressed(Ends("Lend", new PortGateButton(true, true, null), command,
                $"lends the {Plain(offer, "unit_name")} ({Plain(offer, "unit_id")}) to {form.WhoWords ?? form.Who} for {UseWords(form.Use)}, {ends}{(form.MayLendOn ? ", and it may be lent on" : string.Empty)}", offer.ContainsKey("parent_id")), LendUnitId);
        }

        /// <summary>Whether the player may use a unit. The answer is only words in the log.</summary>
        internal static TacSimAct Check(TacSimLoanForm form)
        {
            string command = TacSimEconomyParsers.FormatUnitGrantCheckCommand(form.What, form.Use);
            return command.Length > 0 ? Reads(CheckId, "Check access", command) : Dressed(TacSimAct.Off("Check access", form.What == null ? PickUnit : PickUse), CheckId);
        }

        // ---- Vaults -----------------------------------------------------------------------------------------------------

        /// <summary>How many lots lie in each vault, or null while the list of them is not whole.</summary>
        private static Dictionary<string, int> LotsIn(JsonNode lots) => lots["rows"].AsArray() is not { } rows || lots.Bool("truncated") || lots.Bool("record_unreadable") ? null : rows.GroupBy(row => Plain(row, "vault_id")).ToDictionary(same => same.Key, same => same.Count());

        private static string KindOfVault(JsonNode row)
        {
            switch (row.Str("kind"))
            {
                case "hold": return "Hold";
                case "lost_ship": return "Lost ship";
                case "locker": return "Locker";
                case "scrap": return "Workshop";
                case "order_escrow": return "Order";
                case "other": return "Vault";
                default: return TacSimFeedWords.Capital(Unknown);
            }
        }

        /// <summary>A vault, and under it a row for each thing that lies in it.</summary>
        /// <param name="links">What opens the goods of a vault of this kind, by the word of the link: the cargo, the orders or the lots.</param>
        private static IEnumerable<TacSimKitTableRow> Vault(JsonNode row, TacSimMoneyLook look, Dictionary<string, (string Words, string Aside)> stores, Dictionary<string, int> lots, Func<string, bool> isOpen, Action<string> turn, Action<string> links)
        {
            string id = IdOf(row, "vault_id"), number = Plain(row, "vault_id"), key = $"vault:{number}";
            var store = stores.TryGetValue(number, out var words) ? words : (Words: TacSimMoneyWords.Store(row), Aside: null);
            bool lost = row.Str("kind") == "lost_ship", open = isOpen(key), hasGoods = IsTrue(row, "has_goods");
            string port = TacSimMoneyWords.PortOf(row, look.Of(Hulls));
            int? many = lots == null ? (int?)null : lots.TryGetValue(number, out int count) ? count : 0;
            string goods = many > 0 ? many == 1 ? "1 lot" : $"{many} lots" : hasGoods ? "goods lie in it" : IsFalse(row, "has_goods") ? "no goods lie in it" : IsNullField(row, "has_goods") ? "whether goods lie in it cannot be read" : $"whether goods lie in it is {Unknown}";
            string frozen = row.Str("status") == "active" ? null : row.Str("status") == "frozen" ? "staff have frozen it: nothing goes in or out" : $"whether it is frozen is {Unknown}";
            string seen = !lost ? null : IsNullField(row, "last_seen") ? "you may not know where it was last seen" : $"last seen at {Plain(row["last_seen"], "place_name")}";
            var objects = row["objects"]["rows"].AsArray();

            var ways = new List<(string, Action)>();
            void Way(bool stands, string word)
            {
                if (!stands) return;
                if (ways.Count > 0) ways.Add((" · ", null));
                ways.Add((word, () => links(word)));
            }
            Way(hasGoods && row.Str("kind") == "hold", "Cargo");
            Way(hasGoods && row.Str("kind") == "order_escrow", "Your orders");
            Way(many > 0 && !lost, "Lots");

            var acts = new List<TacSimAct>();
            var close = PortGateButton.From(row, "can_close");
            if (open)
            {
                acts.Add(Reads($"{key}:show", "What lies in it", TacSimEconomyParsers.FormatInvShowCommand(id)));
                acts.Add(Reads($"{key}:held", "What is held", TacSimEconomyParsers.FormatInvReservationsCommand(id)));
            }
            // One that stays has no button to close it, and its open row says why.
            if (close.Interactable || close.IsUnknown) acts.Add(look.Wire(Red(Ends("Close", close, TacSimEconomyParsers.FormatVaultCloseCommand(id), $"closes {store.Words} ({Plain(row, "vault_name")}, #{number}) for good"), $"{key}:close"), Vaults));
            yield return Told(new TacSimKitTableRow
            {
                Key = key, FromTop = true, IsPicked = open, Open = () => turn(key), Acts = acts.ToArray(),
                Cells = new[] { Kind(KindOfVault(row)), new TacSimKitCell { Words = TacSimFeedWords.Capital(store.Words), IsStrong = true, Second = Joined(port == null ? null : $"at {port}", seen, goods, frozen, TacSimMoneyWords.OfOrganization(row), store.Aside) }, ways.Count == 0 ? null : new TacSimKitCell { Parts = ways } },
                Body = open ? Lines(new[] { close.Interactable ? null : close.Offered ? close.Reason : null, lost && !IsFalse(row, "has_goods") ? OnlyLots : null, $"{Plain(row, "vault_name")}, #{number}" }) : null,
            }, look);

            if (objects == null) yield return new TacSimKitTableRow { Key = $"{key}:objects", Says = IsNullField(row, "objects") ? "Whether anything else lies in it cannot be read." : $"Whether anything else lies in it is {Unknown}." };
            foreach (var thing in objects ?? new List<JsonNode>())
            {
                string what = Plain(thing, "object_id");
                var take = TacSimAct.From("Withdraw", PortGateButton.From(thing, "can_withdraw"), TacSimEconomyParsers.FormatVaultWithdrawCommand(IdOf(thing, "object_id"), id));
                // It is taken out on one press, and not again before the list says what is left.
                take.GoesOnce = true;
                yield return Told(new TacSimKitTableRow
                {
                    Key = $"{key}:thing:{what}", Acts = new[] { look.Wire(Dressed(take, $"{key}:out:{what}"), Vaults) },
                    Cells = new[] { Kind("In it"), new TacSimKitCell { Words = Plain(thing, "object_name"), Second = what }, null },
                }, look);
            }
            if (objects != null && TacSimFeedWords.CutLine(row["objects"]) is { } cut) yield return new TacSimKitTableRow { Key = $"{key}:cut", Says = cut };
        }

        /// <summary>A lot that lies aboard a lost ship, with the vaults that it can be brought into.</summary>
        private static TacSimKitTableRow LostLot(JsonNode row, TacSimMoneyLook look)
        {
            string ship = row.Str("lost_ship_id"), lot = Plain(row, "lot"), key = $"lot:{lot}", good = row.Str("good");
            var hold = look.Rows(Vaults).Find(vault => vault.Str("hull_id") == ship);
            string amount = row["quantity"].IsNumber ? TacSimFeedWords.Amount(row.Long("quantity"), TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : "t") : Unknown;
            string what = $"{amount} {Plain(row, "good_label")}, grade {Plain(row, "grade")}";
            var gate = PortGateButton.From(row, "can_recover");
            var into = row["recover_into"].AsArray() ?? new List<JsonNode>();
            var act = !gate.Interactable ? Dressed(TacSimAct.From("Bring in", gate, null), $"{key}:recover") : into.Count == 0 ? Dressed(TacSimAct.Off("Bring in", NoWhere), $"{key}:recover")
                : OneOf(look, $"{key}:recover", "Bring into ...", $"Bring {what} into", into.ConvertAll(vault =>
                {
                    string to = StoreOf(vault, look);
                    return look.Wire(Dressed(Ends(into.Count == 1 ? $"Bring into {to}" : to, gate, TacSimEconomyParsers.FormatInvSalvageRecoverCommand(ship, IdOf(row, "vault_id"), row.Str("lot"), IdOf(vault, "vault_id")), $"brings {what} into {to}"), $"{key}:recover:{Plain(vault, "vault_id")}"), Lots);
                }));
            return Told(new TacSimKitTableRow
            {
                Key = key, Acts = act.Offered ? new[] { act } : Array.Empty<TacSimAct>(),
                Cells = new[] { Kind("Lost"), new TacSimKitCell { Words = what, IsStrong = true, Span = act.Offered ? 2 : 3, Second = Joined(hold != null ? $"aboard the {Plain(hold, "hull_name")}" : $"aboard a lost ship ({ship})", hold == null || !hold["last_seen"].IsObject ? null : $"last seen at {Plain(hold["last_seen"], "place_name")}", TacSimMoneyWords.OfOrganization(row), lot) }, null },
            }, look);
        }

        internal static List<TacSimKitTableRow> VaultsAndCargo(TacSimMoneyLook look, Func<string, bool> isOpen, Action<string> turn, Action<string> links)
        {
            var rows = new List<TacSimKitTableRow>();
            var vaults = look.Rows(Vaults);
            var (stores, lots) = (TacSimMoneyWords.StoresOf(look.Of(Vaults)), LotsIn(look.Of(Lots)));
            rows.AddRange(vaults.SelectMany(row => Vault(row, look, stores, lots, isOpen, turn, links)));
            var left = LeftOut(look, Vaults);
            if (vaults.Count == 0 && left.Count == 0) rows.Add(new TacSimKitTableRow { Key = "vaults:none", Says = NoVaults });
            rows.AddRange(left);
            var cargo = look.Rows(Lots).FindAll(row => IsText(row, "lost_ship_id"));
            var unread = look.View(Lots).Notice != null ? new List<TacSimKitTableRow> { new TacSimKitTableRow { Key = "lots:notice", Says = $"The lots: {look.View(Lots).Notice}" } } : LeftOut(look, Lots, "The lots");
            if (cargo.Count > 0) rows.Add(new TacSimKitTableRow { Key = "head:lost", Group = "Cargo of lost ships" });
            rows.AddRange(cargo.Select(row => LostLot(row, look)));
            rows.AddRange(unread);
            return rows;
        }
    }
}
