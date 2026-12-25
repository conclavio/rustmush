using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The assets and the unit grants (doc 53c unit CL.54b), in a whole client that talks to the recorded server. Numbers and
    /// names are read from the samples, because they are written anew. The twin is `TacsimAssets.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string FleetFeed = "port.fleet";
        private const string OperateCrew = "unit.operate_crew";

        /// <summary>The thing of the sample that is lent, reported stolen and owed on.</summary>
        private JsonNode Asset => Row(Finance, "assets", 0);
        private JsonNode UnitGrants => Section(FleetFeed, "unit_grants");
        private JsonNode LoanOffer => UnitGrants["can_lend"]["rows"][0];
        private JsonNode ParentGrant => UnitGrants["rows"].AsArray().First(row => row.Long("grant_id") == LoanOffer.Long("parent_id"));
        private JsonNode OwnGrant => UnitGrants["rows"].AsArray().First(row => row.Bool("can_revoke"));
        private string OfferKey => $"{LoanOffer.Str("unit_id")} {LoanOffer.Long("parent_id")}";
        private static string Thing(JsonNode row, string what = "object") => $"{row.Str(what + "_name")} ({row.Str(what + "_id")})";
        private static string Name(JsonNode who) => who.Str("name");
        private int AskedFor(string section) => _server.Asked.Count(ask => ask.Contains($@"""{section}"""));

        private void WalkTo(string id) =>
            _server.Deliver("room", $@"{{""id"":""{id}"",""name"":""Dock"",""desc"":[],""exits"":[],""contents"":[],""ambient"":{{}}}}");

        private void OpenAssets(Action change = null)
        {
            var held = Sample("port_finance_assets.json");
            foreach (string key in new[] { "assets", "now_utc" }) _server.Frames[Finance][key] = held[key];
            var lent = Sample("port_fleet_grants.json");
            foreach (string key in new[] { "unit_grants", "now_utc" }) _server.Frames[FleetFeed][key] = lent[key];
            change?.Invoke();
            OpenTrade(TradeTerminalTab.History);
            Press("Assets");
            Follow();
        }

        private void Twice(Func<string, System.Collections.Generic.List<Button>> buttons, string label)
        {
            _sent.Clear();
            buttons(label)[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            buttons($"CONFIRM {label}")[0].onClick.Invoke();
        }

        // ---- Assets -------------------------------------------------------------------------------------

        [Test]
        public void TheAssetsOpenWithoutACommand_AndSayWhoHasAThingAndWhoHasAClaimOnIt()
        {
            OpenAssets(() =>
            {
                var lent = Asset.Clone();
                Set(lent, @"{""object_id"":""#77"",""object_name"":""Kestrel"",""kind"":""ship"",""is_personal"":false,""encumbrances"":null}");
                Section(Finance, "assets")["rows"].Add(lent);
            });
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.AreEqual(new[]
            {
                @"port.finance {""sections"":[""vaults"",""assets"",""contracts""]}",
                @"port.fleet {""sections"":[""unit_grants"",""hulls""]}"
            }, _server.Asked);
            var loan = Asset["assignment"];
            StringAssert.Contains($"{Name(loan["to"])} has it on loan, for \"{loan.Str("purpose")}\". The loan is meant to end in ", Desk.AssetsShown);
            StringAssert.Contains(", and stays until the owner takes it back.", Desk.AssetsShown);
            JsonNode lien = Asset["encumbrances"][0], dispute = Asset["encumbrances"][1], stolen = Asset["stolen"];
            StringAssert.Contains($"{Asset.Long("encumbrance_count")} claims stand on it.", Desk.AssetsShown);
            StringAssert.Contains($"Claim: it stands for {lien.Str("amount_text")} owed to {Name(lien["to"])}.", Desk.AssetsShown);
            StringAssert.Contains($"Claim: {Name(dispute["to"])} says that it is theirs, for the reason \"{dispute.Str("reason")}\".", Desk.AssetsShown);
            StringAssert.Contains($"{Name(stolen["reported_by"])} reported it stolen ({stolen.Str("visibility")}): {stolen.Str("reason")}.", Desk.AssetsShown);
            string ship = Desk.AssetsShown.Substring(Desk.AssetsShown.IndexOf("Kestrel (#77)", StringComparison.Ordinal));
            StringAssert.StartsWith($"Kestrel (#77), of {Name(Asset["owner"])} — a ship", ship);
            StringAssert.Contains("What they are is told to those who act for its owner.", ship);
            StringAssert.DoesNotContain(lien.Str("amount_text"), ship);
        }

        [Test]
        public void AnAssetHasTheThreeActsOfTheRulingAndNoOther()
        {
            OpenAssets();
            var into = Asset["deposit_into"][0];
            var labels = Card("AssetRowsScroll").GetComponentsInChildren<Transform>(true).First(t => t.name == "Assets").GetComponentsInChildren<Button>(false).Select(Label);
            CollectionAssert.AreEqual(new[] { "ASSIGN", "UNASSIGN", $"PUT INTO {Named(into)}" }, labels);
        }

        [Test]
        public void AThingIsLentToWhomThePlayerNames_AndOneThatSomebodyHasOnlyOnTheSecondPress()
        {
            OpenAssets(() => Set(Asset, @"{""assignment"":null,""can_unassign"":null}"));
            CollectionAssert.IsEmpty(Desk.AssetButtons("UNASSIGN"));
            Assert.IsFalse(Desk.AssetButtons("ASSIGN")[0].interactable);
            StringAssert.Contains("ASSIGN: Give the one who is to have it, as #number, a name without spaces, or org:name.", Desk.AssetsShown);
            Desk.LoanToInput.text = "#88";
            Desk.LoanForInput.text = "the night watch";
            Desk.AssetButtons("ASSIGN")[0].onClick.Invoke();
            Desk.AssetButtons("ASSIGN")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@asset/assign {Asset.Str("object_id")}=#88 the night watch" }, _sent);
            Set(Asset, @"{""assignment"":{""to"":{""kind"":""object"",""id"":""#88"",""name"":""Vale""},""purpose"":"""",""until_utc"":null},""can_unassign"":true}");
            Follow();
            StringAssert.Contains("Vale has it on loan. The loan stays until the owner takes it back.", Desk.AssetsShown);
            Desk.LoanToInput.text = "org:kestrel";
            Desk.LoanForInput.text = string.Empty;
            _sent.Clear();
            Desk.AssetButtons("ASSIGN")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"takes {Thing(Asset)} from Vale and lends it to org:kestrel", Desk.AssetsShown);
        }

        [Test]
        public void AThingIsTakenBackOnTheSecondPress_AndOnce()
        {
            OpenAssets();
            Desk.AssetButtons("UNASSIGN")[0].onClick.Invoke();
            StringAssert.Contains($"takes {Thing(Asset)} back from {Name(Asset["assignment"]["to"])}", Desk.AssetsShown);
            Desk.AssetButtons("CONFIRM UNASSIGN")[0].onClick.Invoke();
            foreach (var button in Desk.AssetButtons("SENT")) button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@asset/unassign {Asset.Str("object_id")}" }, _sent);
        }

        [Test]
        public void AConfirmedActGoesOutAlsoWhenTheListBecameOldMeanwhile()
        {
            OpenAssets();
            Desk.AssetButtons("UNASSIGN")[0].onClick.Invoke();
            _server.Change($"{Finance}/assets");
            // One press waits for the list.
            Desk.AssetButtons($"PUT INTO {Named(Asset["deposit_into"][0])}")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Desk.AssetButtons("CONFIRM UNASSIGN")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@asset/unassign {Asset.Str("object_id")}" }, _sent);
            Assert.AreEqual(1, Desk.AssetButtons("SENT").Count);
        }

        [Test]
        public void WhatTheServerRefusesIsOff_WithItsReason()
        {
            OpenAssets(() => Set(Asset, @"{""can_assign"":false,""assign_blocked_text"":""Not yours to lend."",""can_deposit"":false,""deposit_into"":[],""deposit_blocked_text"":""Not at hand.""}"));
            Desk.LoanToInput.text = "#88";
            Assert.IsFalse(Desk.AssetButtons("ASSIGN")[0].interactable);
            Assert.IsFalse(Desk.AssetButtons("DEPOSIT")[0].interactable);
            StringAssert.Contains("ASSIGN: Not yours to lend.", Desk.AssetsShown);
            StringAssert.Contains("DEPOSIT: Not at hand.", Desk.AssetsShown);
        }

        [Test]
        public void AThingGoesIntoTheVaultOfTheOtherPartyOfAContract_OnTheSecondPressAndWithNoNumberTyped()
        {
            OpenAssets(() => Asset["deposit_into"].Add(JsonNode.Parse(@"{""vault_id"":9,""vault_name"":null,""contract_id"":5}")));
            _server.Asked.Clear();
            Twice(Desk.AssetButtons, "HAND OVER INTO the vault of contract #5 (#9)");
            CollectionAssert.AreEqual(new[] { $"@vault/deposit {Asset.Str("object_id")}=#9" }, _sent);
            Follow();
            Assert.AreEqual((1, 1), (AskedFor("assets"), AskedFor("vaults")));
            _sent.Clear();
            var own = Asset["deposit_into"][0];
            Desk.AssetButtons($"PUT INTO {Named(own)}")[0].onClick.Invoke();
            Desk.AssetButtons($"PUT INTO {Named(own)}")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@vault/deposit {Asset.Str("object_id")}=#{own.Long("vault_id")}" }, _sent);
        }

        [Test]
        public void AnotherRoom_AVaultOrAContract_AsksForTheAssetsAgain()
        {
            OpenAssets();
            void After(Action act, int asked)
            {
                _server.Asked.Clear();
                act();
                _server.Pass(0);
                Follow();
                Follow();
                Assert.AreEqual(asked, AskedFor("assets"));
            }
            After(() => WalkTo("#51"), 1);
            After(() => _server.Change($"{Finance}/vaults"), 1);
            After(() => _server.Change($"{Finance}/contracts"), 1);
            After(() => WalkTo("#51"), 0);
            After(() => _server.Change($"{Finance}/coop"), 0);
        }

        [Test]
        public void AnotherRoomAsksForTheAssetsAlsoWhenTheVaultsCannotBeShown()
        {
            OpenAssets(() => _server.Frames[Finance]["vaults"] = JsonNode.Null);
            _server.Asked.Clear();
            WalkTo("#51");
            _server.Pass(0);
            Follow();
            Follow();
            Assert.AreEqual(1, AskedFor("assets"));
        }

        [Test]
        public void NothingOfAnAssetIsCalledFreeClearOrKnownThatTheServerDidNotSay()
        {
            string Lines(JsonNode row) => TacSimAssets.AssetCards(BookFeed.List(row), JsonNode.NewObject(), string.Empty, string.Empty)[0].Text;
            Assert.AreEqual("<b>unknown (#4), of unknown — unknown</b>\nWhether its owner gave it up is unknown.\nWhether it is frozen is unknown.\n" +
                            "Whether somebody has it on loan is unknown.\nWhether it is reported stolen is unknown.\nHow many claims stand on it is unknown.",
                Lines(JsonNode.Parse(@"{""object_id"":""#4""}")));
            var quiet = Sample("port_finance_assets.json")["assets"]["rows"][0];
            Set(quiet, @"{""assignment"":null,""stolen"":null,""encumbrance_count"":0,""encumbrances"":[]}");
            string title = Lines(quiet);
            StringAssert.DoesNotContain("\n", title);
            Set(quiet, @"{""lifecycle"":""abandoned"",""is_frozen"":true,""deposit_into"":null}");
            Assert.AreEqual($"{title}\nIts owner gave it up.\nIt is frozen: nothing can be done with its title.", Lines(quiet));
            CollectionAssert.Contains(TacSimAssets.AssetCards(BookFeed.List(quiet), JsonNode.NewObject(), "#88", string.Empty)[0].WhyOff(), "DEPOSIT: The server did not say where it can go.");
            Set(quiet, @"{""lifecycle"":""active"",""is_frozen"":false,""encumbrance_count"":1,""encumbrances"":[
                {""kind"":""lease"",""to"":{""kind"":""organization"",""id"":null,""name"":null},""contract_id"":7},{""kind"":""collateral"",""contract_id"":7},{""kind"":""other""}]}");
            Assert.AreEqual($"{title}\n1 claim stands on it. While one does, nobody can transfer it, give it up or write it off.\n" +
                            "Claim: somebody who is not named to you leases it out under contract #7.\nClaim: it is pledged under contract #7.\nClaim: what it is about is unknown.", Lines(quiet));
        }

        // ---- Unit grants --------------------------------------------------------------------------------

        [Test]
        public void TheGrantsSayWhoGaveWhatToWhom_AndUntilWhen()
        {
            OpenAssets();
            StringAssert.Contains($"Grant #{OwnGrant.Long("grant_id")}: Operate Crew — {Thing(OwnGrant["units"][0], "unit")}", Desk.GrantsShown);
            StringAssert.Contains($"{Name(OwnGrant["given_by"])} gave it to {Name(OwnGrant["given_to"])}.\nIt ends in ", Desk.GrantsShown);
            StringAssert.Contains("Whoever has it may lend it on.", Desk.GrantsShown);
            StringAssert.Contains(TacSimAssets.GrantsNote, Desk.GrantsShown);
        }

        [Test]
        public void ARentedRigIsLentToAHiredPerson_WithTheNumberOfTheGrantThatItRestsOn()
        {
            OpenAssets();
            StringAssert.Contains("LEND: Choose what to lend.", Desk.GrantsShown);
            Desk.LendUnit.Choose(OfferKey);
            StringAssert.Contains("LEND: Choose what for.", Desk.GrantsShown);
            Desk.LendUse.Choose(OperateCrew);
            StringAssert.Contains("LEND: Give the number of the person who gets it.", Desk.GrantsShown);
            Desk.LendToInput.text = "#833";
            Desk.LendButtons("LEND")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"lends {Thing(LoanOffer, "unit")} to #833 for Operate Crew, until you revoke it or grant #{LoanOffer.Long("parent_id")} ends in ", Desk.GrantsShown);
            Desk.LendButtons("CONFIRM LEND")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@unitgrant/issue {LoanOffer.Str("unit_id")}=#833 operate_crew parent={LoanOffer.Long("parent_id")}" }, _sent);
            // Nothing tells of the new grant, so the list is asked for again when it has landed.
            Follow();
            _server.Asked.Clear();
            Follow();
            Assert.AreEqual(0, AskedFor("unit_grants"));
            Time.unscaledTime += TacSimAssets.GrantLandsSeconds + 0.1f;
            Follow();
            Follow();
            Assert.AreEqual(1, AskedFor("unit_grants"));
        }

        [Test]
        public void WhatIsThePlayersOwnIsLentWithoutAParent_AndAGrantPassesOnOnlyWhatItSays()
        {
            var form = new TacSimLendForm { Unit = "#5", Use = "unit.deploy", Who = "88", Delegate = true };
            var mine = JsonNode.Parse(@"{""rows"":[],""can_lend"":{""rows"":[{""unit_id"":""#5"",""unit_name"":""Lark"",""capabilities"":[""unit.deploy""],""parent_id"":null}]}}");
            TacSimAct Act(JsonNode grants) => TacSimAssets.LendCard(grants, JsonNode.NewObject(), form).Acts.Single();
            Assert.AreEqual(("@unitgrant/issue #5=#88 deploy delegate", "lends Lark (#5) to #88 for Deploy Unit, until you revoke it, and they may lend it on"),
                (Act(mine).Command, Act(mine).Names));
            var rented = Sample("port_fleet_grants.json")["unit_grants"];
            var offer = rented["can_lend"]["rows"][0];
            form.Unit = $"{offer.Str("unit_id")} {offer.Long("parent_id")}";
            Assert.AreEqual("Choose what for.", Act(rented).Reason);
            form.Use = OperateCrew;
            StringAssert.EndsWith($" parent={offer.Long("parent_id")}", Act(rented).Command);
            var unsaid = JsonNode.Parse(@"{""can_lend"":{""rows"":[{""unit_id"":""#5"",""unit_name"":""Lark"",""capabilities"":[""unit.operate_crew""]}]}}");
            form.Unit = "#5 unknown";
            Assert.AreEqual("The server did not say all of its terms.", Act(unsaid).Reason);
        }

        [Test]
        public void AGrantIsRevokedOnTheSecondPress_ByTheGiverAlone()
        {
            OpenAssets();
            var buttons = Desk.GrantButtons("REVOKE");
            Assert.AreEqual(UnitGrants["rows"].AsArray().Count(row => row.Bool("can_revoke")), buttons.Count(button => button.interactable));
            Assert.AreEqual(UnitGrants["rows"].AsArray().Count, buttons.Count);
            StringAssert.Contains($"REVOKE: {ParentGrant.Str("revoke_blocked_text")}", Desk.GrantsShown);
            buttons[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"takes back from {Name(OwnGrant["given_to"])}: Operate Crew, on {Thing(OwnGrant["units"][0], "unit")}", Desk.GrantsShown);
            Desk.GrantButtons("CONFIRM REVOKE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@unitgrant/revoke {OwnGrant.Long("grant_id")}" }, _sent);
        }

        [Test]
        public void CheckAccessAsksTheGame_AndItsSentenceShowsAsItCame()
        {
            OpenAssets();
            Assert.IsFalse(Desk.CheckAccessButton.interactable);
            Desk.CheckUnit.Choose(LoanOffer.Str("unit_id"));
            Desk.CheckUse.Choose("unit.maintain_refit");
            Desk.CheckAccessButton.onClick.Invoke();
            string command = $"@unitgrant/check {LoanOffer.Str("unit_id")}=maintain_refit";
            CollectionAssert.AreEqual(new[] { command }, _sent);
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(command));
            Hears("Unit permission is unavailable.");
            StringAssert.Contains("Unit permission is unavailable.", string.Join("\n", _coord.Hud.GetRecentCommsLogLines(20)));
        }

        [Test]
        public void EachShipAndRigIsOfferedOnceToAskAbout()
        {
            PortSectionView View(params JsonNode[] rows) => new PortSectionView(PortSectionState.Data, BookFeed.List(rows));
            var thing = Sample("port_finance_assets.json")["assets"]["rows"][0];
            var ship = thing.Clone();
            Set(ship, @"{""object_id"":""#5"",""object_name"":""Lark"",""kind"":""ship""}");
            JsonNode moth = JsonNode.Parse(@"{""hull_id"":""#6"",""hull_name"":""Moth""}"), lark = JsonNode.Parse(@"{""hull_id"":""#5"",""hull_name"":""Lark""}");
            var grants = Sample("port_fleet_grants.json")["unit_grants"];
            var units = TacSimAssets.CheckUnits(View(ship, thing), View(moth, lark), new PortSectionView(PortSectionState.Data, grants));
            CollectionAssert.AreEqual(new[] { "#5", "#6", grants["can_lend"]["rows"][0].Str("unit_id") }, units.Rows.Select(row => row.Value));
            Assert.AreEqual("You have no ship and no rig", TacSimAssets.CheckUnits(View(), View(), View()).Hint);
            Assert.AreEqual("It could not be read", TacSimAssets.CheckUnits(View(), new PortSectionView(PortSectionState.NoAnswer), View()).Hint);
        }

        [Test]
        public void TheGrantsAreAskedForAgainWhenOneHasEnded()
        {
            OpenAssets();
            Follow(0);
            long first = UnitGrants["rows"].AsArray().Min(row => row.Long("until_utc")) - _server.Frames[FleetFeed].Long("now_utc");
            _server.Asked.Clear();
            Time.unscaledTime += first + 30;
            Follow();
            Assert.AreEqual(0, AskedFor("unit_grants"));
            Time.unscaledTime += 31;
            Follow();
            Assert.AreEqual(1, AskedFor("unit_grants"));
        }

        [Test]
        public void NothingOfAGrantIsCalledEndlessEmptyOrKnownThatTheServerDidNotSay()
        {
            string Text(JsonNode row) => TacSimAssets.GrantCards(BookFeed.List(row), JsonNode.NewObject()).Single().Text;
            Assert.AreEqual("<b>Grant #4: unknown — unknown</b>\nunknown gave it to unknown.\nIt ends at an unknown time.", Text(JsonNode.Parse(@"{""grant_id"":4}")));
            string Changed(string values)
            {
                var row = Sample("port_fleet_grants.json")["unit_grants"]["rows"][0];
                Set(row, values);
                return Text(row);
            }
            // Nothing in the game acts on return-only yet, so no row promises it.
            StringAssert.EndsWith("It has ended, and allows nothing any more.", Changed(@"{""is_expired"":true,""is_return_only"":true}"));
            StringAssert.EndsWith("It has no end of its own.", Changed(@"{""until_utc"":null}"));
            StringAssert.Contains(": transfer abandon title — ", Changed(@"{""capability"":""unit.transfer_abandon_title""}"));
            StringAssert.Contains("gave it to whoever leads mission #8.", Changed(@"{""given_to"":{""kind"":""mission_leader"",""id"":8,""name"":null}}"));
            StringAssert.Contains("every unit of Kestrel but Lark (#5)</b>",
                Changed(@"{""units"":null,""every_unit_of"":{""kind"":""organization"",""id"":4,""name"":""Kestrel""},""except_units"":[{""unit_id"":""#5"",""unit_name"":""Lark""}]}"));
            string Hint(string grants) => TacSimAssets.LendChoices(new PortSectionView(PortSectionState.Data, JsonNode.Parse(grants))).Hint;
            Assert.AreEqual("It could not be read", Hint(@"{""rows"":[],""can_lend"":null}"));
            Assert.AreEqual("You have nothing to lend now", Hint(@"{""rows"":[],""can_lend"":{""rows"":[]}}"));
        }

        [Test]
        public void NoAssetAndNoGrantAreSaid_AndAnotherCharacterFindsNothingTyped()
        {
            OpenAssets(() =>
            {
                Rows("assets");
                UnitGrants["rows"] = JsonNode.NewArray();
                Set(UnitGrants, @"{""total"":0}");
            });
            StringAssert.Contains(TacSimAssets.NoAssets, Desk.AssetsShown);
            StringAssert.Contains(TacSimAssets.NoGrants, Desk.GrantsShown);
            Desk.LoanToInput.text = "#88";
            Desk.LendToInput.text = "#88";
            Desk.LendUnit.Choose(OfferKey);
            Desk.ResetSessionState();
            Assert.IsFalse(Desk.IsAssetsOpen);
            Assert.AreEqual((string.Empty, string.Empty, string.Empty), (Desk.LoanToInput.text, Desk.LendToInput.text, Desk.LendUnit.Value));
        }

        [Test]
        public void TheCommandsOnAnAsset_AVaultAndAUnitGrantAreSpelledAsTheServerTakesThem()
        {
            Assert.AreEqual("@asset/assign #412=#88 mining charter until=1800000000", TacSimEconomyParsers.FormatAssetAssignCommand("#412", "#88", "mining charter", 1800000000L));
            Assert.AreEqual("@asset/unassign #412", TacSimEconomyParsers.FormatAssetUnassignCommand("412"));
            Assert.AreEqual("@vault/deposit #55=#7", TacSimEconomyParsers.FormatVaultDepositCommand("#55", "#7"));
            Assert.AreEqual("@vault/withdraw #55=#7", TacSimEconomyParsers.FormatVaultWithdrawCommand("55", "7"));
            Assert.AreEqual("@vault/close #7", TacSimEconomyParsers.FormatVaultCloseCommand("7"));
            Assert.AreEqual("@unitgrant/check #412=operate_crew", TacSimEconomyParsers.FormatUnitGrantCheckCommand("412", OperateCrew));
            // Nothing in the game reads this right.
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatUnitGrantCheckCommand("412", "unit.transfer_abandon_title"));
            Assert.AreEqual("@unitgrant/issue #412=#88 maintain_refit delegate until=1900000000 parent=5",
                TacSimEconomyParsers.FormatUnitGrantIssueCommand("#412", "#88", "maintain_refit", true, 1900000000L, "5"));
            Assert.AreEqual("@unitgrant/revoke 19", TacSimEconomyParsers.FormatUnitGrantRevokeCommand("#19"));
        }
    }
}
