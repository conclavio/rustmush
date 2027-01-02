#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the tab Money: the overview, the accounts with their form, the signatures, the contracts, the debts, the things and the vaults.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] MoneyPictures() => new[]
        {
            OfMoney("coop-treasury", TacSimMoneySection.Overview, "It is the last signature, and it pays nothing", null, OneAct("sign:0:approve")),
            OfMoney("money-quiet", TacSimMoneySection.Overview, "nothing waits", stage =>
            {
                // Made: a player in no contract, who owes nothing and has signed what there was.
                foreach (string list in new[] { "approvals", "contracts", "obligations" }) Nothing(stage, list);
                WithoutAQuest(stage);
            }),
            OfMoney("money-late", TacSimMoneySection.Overview, "which does not cover it", ThingsAreLate),
            OfMoney("money-none", TacSimMoneySection.Overview, TacSimMoneyOverview.NoCredits, stage =>
            {
                foreach (string list in new[] { "accounts", "approvals", "holds", "contracts", "obligations" }) Nothing(stage, list);
            }),
            OfMoney("money-accounts", TacSimMoneySection.Accounts, "Press again to send: pays 150 cr", stage =>
            {
                MoreAccounts(stage);
                MoreHolds(stage);
            }, stage => stage.Hud.MoneyAccounts.Form.From.Pick("43"), stage => stage.Hud.MoneyAccounts.Form.To.Pick("47"), stage => stage.Hud.MoneyAccounts.Form.Amount.Input.text = "150", OneAct("pay")),
            OfMoney("money-set-aside", TacSimMoneySection.Accounts, "\"the berth at Ceres\"", null, stage => stage.Hud.MoneyAccounts.Form.Turn("aside"), stage =>
            {
                stage.Hud.MoneyAccounts.Form.Whom.Pick("#3");
                stage.Hud.MoneyAccounts.Form.Amount.Input.text = "150";
                stage.Hud.MoneyAccounts.Form.Reason.Input.text = "the berth at Ceres";
            }, OneAct("aside")),
            OfMoney("money-pick", TacSimMoneySection.Accounts, "by name", null, stage => stage.Hud.MoneyAccounts.Form.Turn("aside"), Named($"{TacSimPayForm.WhomName}_Box")),
            OfMoney("money-signatures-wait", TacSimMoneySection.Accounts, "send it again here", MoreAccounts, stage => stage.Hud.MoneyAccounts.Form.From.Pick("48"), stage => stage.Hud.MoneyAccounts.Form.To.Pick("43"),
                stage => stage.Hud.MoneyAccounts.Form.Amount.Input.text = "12500", OneAct("pay"), stage => { stage.PressAct("pay"); stage.Game.SimulateServerSystemLineForTests("Approval required: request #1. Nothing has moved."); }),
            OfMoney("money-signatures", TacSimMoneySection.Signatures, "Your signature counts for the accounts that you may sign for.", MoreSignatures, OneAct("sign:3:approve")),
            OfMoney("trade-debts", TacSimMoneySection.Debts, "debt #52", MoreDebts),
            OfMoney("money-contracts", TacSimMoneySection.Contracts, "Press again to send: accepts Letters to Ceres", null, stage => stage.Hud.OpenMoney(TacSimMoneySection.Contracts, "18"), OneAct("contract:18:accept")),
            OfMoney("money-contract-raw", TacSimMoneySection.Contracts, "Show less", stage =>
            {
                // Made longer, so that it has no room on one line of a wide screen either.
                var condition = MoneyRow(stage, "contracts", 19)["conditions"][1];
                condition["text"] = JsonNode.FromString($"{condition.Str("text")}{condition.Str("text").Split('/').Last()}{condition.Str("text").Split('/').Last()}");
            }, stage => stage.Hud.OpenMoney(TacSimMoneySection.Contracts, "19"),
                stage =>
                {
                    ScreenStage.AMoment();
                    stage.Hud.MoneyContracts.Parts.Table.LinkOf("contract:19:condition:1", "Show all").onClick.Invoke();
                }),
            OfMoney("money-disputed", TacSimMoneySection.Contracts, "agrees that Passenger", stage =>
            {
                // Made: no sample has a contract that stands still.
                var row = MoneyRow(stage, "contracts", 14);
                WithFields(row, @"{""state"":""disputed"",""can_dispute"":false,""dispute_blocked_text"":""Contract #14 is disputed already."",""can_agree"":true,""agree_blocked_text"":null}");
            }, stage => stage.Hud.OpenMoney(TacSimMoneySection.Contracts, "14"), OneAct("contract:14:refund")),
            OfMoney("coop-assets", TacSimMoneySection.Things, "reported it stolen", ThingsAndLoans, stage => stage.Hud.MoneyThings.Turn("thing:#835")),
            OfMoney("coop-loans", TacSimMoneySection.Things, "until you revoke it", ThingsAndLoans, stage => stage.Hud.MoneyThings.OpenForm(TacSimLendForm.Unit), Settles, stage =>
            {
                var card = stage.Hud.MoneyThings.Card;
                card.What.Pick("#564 1");
                card.Use.Pick("unit.operate_crew");
                card.Who.Pick("#3");
            }, OneAct("loan:lend")),
            OfMoney("coop-vaults", TacSimMoneySection.Vaults, "It stays with the ship", stage =>
            {
                stage.Take("port.finance", "port_finance_lost_ship.json", "vaults", "lots");
                // Made: the vaults of the first sample beside those of the lost ship.
                foreach (var row in RecordedPortServer.Sample("port_finance.json")["vaults"]["rows"].AsArray()) stage.Server.Frames["port.finance"]["vaults"]["rows"].Add(row);
            }, stage => stage.Hud.MoneyVaults.Turn("vault:169")),
        };

        private static ScreenPicture OfMoney(string id, TacSimMoneySection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Money", Words = words, Before = before, Go = new Action<ScreenStage>[] { stage => stage.Hud.OpenMoney(section) }.Concat(then).ToArray(),
        };

        private static JsonNode MoneyRows(ScreenStage stage, string list) => stage.Server.Frames["port.finance"][list]["rows"];
        private static JsonNode MoneyRow(ScreenStage stage, string list, long id) => MoneyRows(stage, list).AsArray().First(row => row.Long("id") == id);
        private static void Nothing(ScreenStage stage, string list) => stage.Server.Frames["port.finance"][list] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");

        /// <summary>Other fields for a row. A null is a word of the server too, and stays.</summary>
        private static void WithFields(JsonNode row, string fields)
        {
            foreach (var field in JsonNode.Parse(fields).AsObject()) row[field.Key] = field.Value;
        }

        /// <summary>A row like one of the sample, with other fields.</summary>
        private static JsonNode LikeMoneyRow(ScreenStage stage, string list, int at, string fields)
        {
            var row = MoneyRows(stage, list)[at].Clone();
            WithFields(row, fields);
            return row;
        }

        private static void AddMoneyRow(ScreenStage stage, string list, JsonNode row)
        {
            MoneyRows(stage, list).Add(row);
            stage.Server.Frames["port.finance"][list]["total"] = JsonNode.FromLong(MoneyRows(stage, list).AsArray().Count);
        }

        // Made, all of these: the sample has two accounts, two holds, one request, one debt and one thing.

        private static void MoreAccounts(ScreenStage stage) => AddMoneyRow(stage, "accounts", LikeMoneyRow(stage, "accounts", 1, @"{""id"":48,""name"":""Larkline/ops"",""may_spend"":true,""available_minor"":1845050,""available_text"":""18450.50cr"",""posted_minor"":1845050,""posted_text"":""18450.50cr""}"));

        private static void MoreHolds(ScreenStage stage)
        {
            AddMoneyRow(stage, "holds", LikeMoneyRow(stage, "holds", 1, @"{""id"":20,""purpose"":""contract"",""contract_id"":18,""reason"":null,""beneficiary"":null,""amount_minor"":20000,""amount_text"":""200.00cr"",""can_release"":null,""can_capture"":null}"));
            AddMoneyRow(stage, "holds", LikeMoneyRow(stage, "holds", 0, @"{""id"":21,""role"":""payee"",""account_id"":null,""amount_minor"":32050,""amount_text"":""320.50cr"",""reason"":""the crates from Pallas"",""can_release"":false,""release_blocked_text"":""unauthorized"",""can_capture"":true,""capture_blocked_text"":null,""expires"":{""clock"":""ic"",""at"":463683}}"));
        }

        private static void MoreSignatures(ScreenStage stage)
        {
            MoreAccounts(stage);
            AddMoneyRow(stage, "approvals", LikeMoneyRow(stage, "approvals", 0, @"{""id"":3,""expires_utc"":300000,""requested_by"":{""id"":""#833"",""kind"":""object"",""name"":""Mate""},""accounts"":[{""id"":47,""amount_minor"":400000,""amount_text"":""4000.00cr"",""approved_count"":1,""needed_count"":2},{""id"":48,""amount_minor"":150050,""amount_text"":""1500.50cr"",""approved_count"":0,""needed_count"":1}],""payees"":[{""id"":22,""kind"":""organization"",""name"":""Kasei Metals""}]}"));
            AddMoneyRow(stage, "approvals", LikeMoneyRow(stage, "approvals", 0, @"{""id"":4,""requested_by_you"":true,""requested_by"":{""id"":""#895"",""kind"":""object"",""name"":""Captain""},""accounts"":[{""id"":48,""amount_minor"":90000,""amount_text"":""900.00cr"",""approved_count"":0,""needed_count"":1}]}"));
            AddMoneyRow(stage, "approvals", LikeMoneyRow(stage, "approvals", 0, @"{""id"":5,""approved_by_you"":true,""accounts"":[{""id"":47,""amount_minor"":null,""amount_text"":null,""approved_count"":1,""needed_count"":3}],""payees"":[],""can_approve"":false,""approve_blocked_text"":""You have approved request #5 already.""}"));
            AddMoneyRow(stage, "approvals", LikeMoneyRow(stage, "approvals", 0, @"{""id"":6,""requested_by"":{""id"":""#833"",""kind"":""object"",""name"":""Mate""},""accounts"":[{""id"":47,""amount_minor"":60000,""amount_text"":""600.00cr"",""approved_count"":2,""needed_count"":2}]}"));
        }

        private static void MoreDebts(ScreenStage stage)
        {
            AddMoneyRow(stage, "obligations", LikeMoneyRow(stage, "obligations", 0, @"{""id"":61,""cause"":""fine"",""repeats"":false,""repeat_ic_secs"":null,""in_debts"":true,""can_pay"":true,""pay_blocked_text"":null,""due"":null,""amount_minor"":25000,""amount_text"":""250.00cr"",""counterparty"":{""id"":24,""kind"":""organization"",""name"":""Ceres Freeport""}}"));
            AddMoneyRow(stage, "obligations", LikeMoneyRow(stage, "obligations", 0, @"{""id"":62,""cause"":""wage"",""is_personal"":false,""organization_id"":30,""organization_name"":""Larkline"",""debit_account_id"":47,""status"":""grace"",""grace_missed"":2,""missed_total"":3,""grace_deadline"":{""clock"":""ic"",""at"":463683},""pay_blocked_text"":""You owe no debt #62; +debts lists yours."",""amount_minor"":48050,""amount_text"":""480.50cr"",""counterparty"":{""id"":""#833"",""kind"":""object"",""name"":""Mate""}}"));
            AddMoneyRow(stage, "obligations", LikeMoneyRow(stage, "obligations", 0, @"{""id"":63,""cause"":""contract"",""role"":""creditor"",""amount_minor"":120000,""amount_text"":""1200.00cr"",""can_advance"":true,""advance_blocked_text"":null,""can_cancel"":true,""cancel_blocked_text"":null,""pay_blocked_text"":""You owe no debt #63; +debts lists yours."",""counterparty"":{""id"":""#899"",""kind"":""object"",""name"":""Purser""},""repeat_ic_secs"":604800,""due"":{""clock"":""ic"",""at"":800000}}"));
        }

        private static void ThingsAreLate(ScreenStage stage)
        {
            MoreDebts(stage);
            // With cents, and too little for the berth.
            WithFields(MoneyRow(stage, "accounts", 43), @"{""available_minor"":315,""available_text"":""3.15cr"",""held_minor"":584700,""held_text"":""5847.00cr"",""posted_minor"":585015,""posted_text"":""5850.15cr""}");
            AddMoneyRow(stage, "obligations", LikeMoneyRow(stage, "obligations", 0, @"{""id"":64,""cause"":""locker"",""status"":""grace"",""grace_missed"":1,""missed_total"":1,""grace_deadline"":{""clock"":""ic"",""at"":463683},""due"":{""clock"":""ic"",""at"":379000},""amount_minor"":2000,""amount_text"":""20.00cr"",""pay_blocked_text"":""#64 is taken from your account when it falls due.""}"));
            Nothing(stage, "approvals");
        }

        private static void ThingsAndLoans(ScreenStage stage)
        {
            stage.Take("port.finance", "port_finance_assets.json", "assets");
            stage.Take("port.fleet", "port_fleet_grants.json", "unit_grants");
        }
    }
}
#endif
