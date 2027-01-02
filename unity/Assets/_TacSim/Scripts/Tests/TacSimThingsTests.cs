using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The things, the loans, the forms to lend, the vaults and the cargo of a lost ship. Numbers and names come from the samples.</summary>
    [TestFixture]
    internal sealed class TacSimThingsTests
    {
        private static TacSimThingsView Things(ScreenStage stage) => stage.Hud.MoneyThings;
        private static JsonNode Sextant => RecordedPortServer.Sample("port_finance_assets.json")["assets"]["rows"][0];
        private static JsonNode GrantsSample => RecordedPortServer.Sample("port_fleet_grants.json")["unit_grants"];
        private static JsonNode LostSample => RecordedPortServer.Sample("port_finance_lost_ship.json");

        private static void WithThings(Action<ScreenStage> check, Action<ScreenStage> before = null) => With(TacSimMoneySection.Things, check, stage =>
        {
            stage.Take("port.finance", "port_finance_assets.json", "assets");
            stage.Take("port.fleet", "port_fleet_grants.json", "unit_grants");
            before?.Invoke(stage);
        });

        private static void WithVaults(Action<ScreenStage> check, Action<ScreenStage> before = null) => With(TacSimMoneySection.Vaults, check, stage =>
        {
            stage.Take("port.finance", "port_finance_lost_ship.json", "vaults", "lots");
            before?.Invoke(stage);
        });

        /// <summary>The rows of a made answer, with every row open.</summary>
        private static string Rows(string section, JsonNode row, string vaults = null)
        {
            var frame = JsonNode.Parse(@"{""now_utc"":1000}");
            frame[section] = BookFeed.List(row);
            if (vaults != null) frame["vaults"] = JsonNode.Parse(vaults);
            var look = Look(frame);
            return section == "vaults" || section == "lots" ? Says(TacSimThingRows.VaultsAndCargo(look, _ => true, _ => { }, _ => { })) : Says(TacSimThingRows.Things(look, _ => true, _ => { }, _ => { }));
        }

        private static int AskedFor(ScreenStage stage, string section) => stage.Server.Asked.Count(ask => ask.Contains($@"""{section}"""));

        // ---- Things -----------------------------------------------------------------------------------------------------

        [Test]
        public void AThing_SaysShortWhatItIs_AndAllOfItWhenItIsOpen() => WithThings(stage =>
        {
            string Row() => Things(stage).List.Table.Shown.Single(row => row.StartsWith("Thing | sextant"));
            StringAssert.Contains("on loan to Mate for \"the night watch\" · 2 claims on it · reported stolen", Row());
            StringAssert.DoesNotContain("says that it is theirs", Row());
            Things(stage).List.Table.OpenOf("thing:#835").onClick.Invoke();
            stage.Pass(50);
            foreach (string says in new[] { "Mate has it on loan, for \"the night watch\". The loan is meant to end in ", ", and stays until the owner takes it back.", "2 claims stand on it.", "Claim: it stands for 125 cr owed to Stranger.", "Claim: Owner says that it is theirs, for the reason \"taken from the bridge\".", "Owner reported it stolen (covert): taken from the bridge." })
                StringAssert.Contains(says, Row());
            CollectionAssert.IsEmpty(Sent(stage));
        });

        [Test]
        public void NothingOfAThing_IsCalledFreeOrClear_ThatNobodySaid()
        {
            string bare = Rows("assets", JsonNode.Parse(@"{""object_id"":""#4""}"));
            foreach (string says in new[] { "Unknown | unknown | not all of it is known", "Whether its owner gave it up is unknown.", "Whether it is frozen is unknown.", "Whether somebody has it on loan is unknown.", "Whether it is reported stolen is unknown.", "How many claims stand on it is unknown." }) StringAssert.Contains(says, bare);
            string other = Rows("assets", Like(Sextant, @"{""is_personal"":false,""encumbrances"":null,""lifecycle"":""abandoned"",""is_frozen"":true,""stolen"":null,""assignment"":{""to"":{""kind"":""object"",""id"":""#88"",""name"":""Vale""},""purpose"":"""",""until_utc"":null}}"));
            foreach (string says in new[] { "of Owner", "Its owner gave it up.", "It is frozen: nothing can be done with its title.", "Vale has it on loan. The loan stays until the owner takes it back.", "What they are is told to those who act for its owner." }) StringAssert.Contains(says, other);
            string claims = Rows("assets", Like(Sextant, @"{""encumbrance_count"":1,""encumbrances"":[{""kind"":""lease"",""to"":{""kind"":""organization"",""id"":null,""name"":null},""contract_id"":7},{""kind"":""collateral"",""contract_id"":7},{""kind"":""other""}]}"));
            StringAssert.Contains("1 claim stands on it. While one does, nobody can transfer it, give it up or write it off. | Claim: somebody who is not named to you leases it out under contract #7. | Claim: it is pledged under contract #7. | Claim: what it is about is unknown.", claims);
        }

        [Test]
        public void AThing_IsTakenBack_AndPutAway() => WithThings(stage =>
        {
            Twice(stage, "thing:#835:back", "takes the sextant (#835) back from Mate", "@asset/unassign #835");
            stage.Server.Commands.Clear();
            StringAssert.Contains("Put into the locker at Ceres Freeport", Page(stage), "a store by what it is");
            stage.Server.Silent = true;
            Press(stage, "thing:#835:put:161");
            Assert.AreEqual(TacSimKitState.Sent, ButtonOf(stage, "thing:#835:put:161").State);
            CollectionAssert.AreEqual(new[] { "@vault/deposit #835=#161" }, Sent(stage), "one press, and once until the list was read");
        });

        [Test]
        public void WhatTheServerRefuses_IsOffWithItsReason() => WithThings(stage =>
        {
            foreach (var (id, why) in new[] { ("thing:#835:lend", "Not yours to lend."), ("thing:#835:put", "Not at hand.") })
            {
                Assert.IsFalse(IsOn(stage, id));
                StringAssert.Contains(why, Page(stage));
            }
            Assert.IsFalse(Has(stage, "thing:#835:back"));
        }, stage => Set(Row(stage, "assets"), @"{""can_assign"":false,""assign_blocked_text"":""Not yours to lend."",""can_deposit"":false,""deposit_into"":[],""deposit_blocked_text"":""Not at hand."",""can_unassign"":null}"));

        /// <summary>The vault of the other party has no name for the player, who cannot take the thing out of it again.</summary>
        [Test]
        public void OfThreeVaults_OneIsChosen_AndThatOfAContractTakesASecondPress() => WithThings(stage =>
        {
            Press(stage, "thing:#835:put");
            StringAssert.Contains("Hand over for contract #5", Things(stage).Menu.Menu.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Aggregate(string.Empty, (all, text) => $"{all}\n{text.text}"));
            void Choose(string id)
            {
                ScreenStage.AMoment();
                stage.PressNamed($"{TacSimThingsView.MenuName}_{id}");
                stage.Pass(300);
            }
            Choose("thing:#835:put:9");
            CollectionAssert.IsEmpty(Sent(stage));
            StringAssert.Contains("Press again to send: hands the sextant (#835) over into the vault of contract #5, which is not yours", Page(stage));
            Press(stage, "thing:#835:put:9");
            CollectionAssert.AreEqual(new[] { "@vault/deposit #835=#9" }, Sent(stage));
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            Press(stage, "thing:#835:put");
            Choose("thing:#835:put:12");
            CollectionAssert.AreEqual(new[] { "@vault/deposit #835=#12" }, Sent(stage), "into the own one with the pick");
        }, stage =>
        {
            Row(stage, "assets")["deposit_into"].Add(JsonNode.Parse(@"{""vault_id"":9,""vault_name"":null,""contract_id"":5}"));
            Row(stage, "assets")["deposit_into"].Add(JsonNode.Parse(@"{""vault_id"":12,""vault_name"":""chest"",""contract_id"":null}"));
        });

        [Test]
        public void TheFeeds_AreAskedForTogether_AndAgainWhenAVaultOrARoomChanged() => WithThings(stage =>
        {
            void After(Action act, int asked, string why)
            {
                stage.Pass(ScreenStage.SettleMs);
                stage.Server.Asked.Clear();
                act();
                stage.Pass(ScreenStage.SettleMs);
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual(asked, AskedFor(stage, "assets"), why);
            }
            void Walk(string id)
            {
                var room = stage.Parts["rooms"]["exchange"].Clone();
                room["id"] = JsonNode.FromString(id);
                stage.Tell("room", room);
            }
            After(() => Walk("#51"), 1, "another room");
            After(() => Walk("#51"), 0, "the same room");
            After(() => stage.Server.Change("port.finance/vaults"), 1, "a vault");
            After(() => stage.Server.Change("port.finance/contracts"), 1, "a contract");
            After(() => stage.Server.Change("port.finance/coop"), 0, "the charter");
        });

        // ---- Loans ------------------------------------------------------------------------------------------------------

        [Test]
        public void ALoan_SaysWhoGaveWhatToWhom_AndUntilWhen() => WithThings(stage =>
        {
            var grants = stage.Server.Frames["port.fleet"]["unit_grants"]["rows"].AsArray();
            string page = Page(stage);
            StringAssert.Contains("Operate Crew on OWP-TV-01", page);
            StringAssert.Contains("from Captain to Mate · ends in ", page);
            StringAssert.Contains("may be lent on", page);
            foreach (var grant in grants) Assert.AreEqual(grant.Bool("can_revoke"), Has(stage, $"loan:{grant.Long("grant_id")}:revoke"), "who was lent it cannot revoke it");
            StringAssert.DoesNotContain("refused or unavailable", page);
            long own = grants.First(grant => grant.Bool("can_revoke")).Long("grant_id");
            Twice(stage, $"loan:{own}:revoke", "takes back from Mate: Operate Crew, on OWP-TV-01", $"@unitgrant/revoke {own}");
        });

        /// <summary>The loans are another feed than the things, so that one can be old while the other is not.</summary>
        [Test]
        public void OldLoans_SayIt_AndTheirActsAreOff() => WithThings(stage =>
        {
            long own = stage.Server.Frames["port.fleet"]["unit_grants"]["rows"].AsArray().First(grant => grant.Bool("can_revoke")).Long("grant_id");
            stage.Server.Refusal = "You're doing that too fast.";
            stage.Server.Change("port.fleet/unit_grants");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, TacSimOnPage.Count(Page(stage), "This may be out of date. You're doing that too fast."));
            Assert.IsFalse(IsOn(stage, $"loan:{own}:revoke"));
            Assert.IsTrue(IsOn(stage, "thing:#835:back"));
        });

        [Test]
        public void TheOwnLoan_ThatCannotBeRevoked_SaysWhy()
        {
            var look = Look(JsonNode.Parse(@"{""now_utc"":1000}"));
            look.Me = "#326";
            var row = TacSimThingRows.Loan(Like(GrantsSample["rows"][0], @"{""can_revoke"":false,""revoke_blocked_text"":""Not now."",""given_by"":{""kind"":""object"",""id"":""#326"",""name"":""Ann""}}"), look);
            Assert.AreEqual(("Revoke", false, "Not now."), (row.Acts.Single().Label, row.Acts.Single().IsOn, row.Acts.Single().Reason));
        }

        [Test]
        public void NothingOfALoan_IsCalledEndless_ThatNobodySaid()
        {
            string Text(string fields) => Rows("unit_grants", Like(GrantsSample["rows"][0], fields));
            StringAssert.Contains("unknown on unknown | from unknown to unknown · when it ends is unknown", Rows("unit_grants", JsonNode.Parse(@"{""grant_id"":4}")));
            StringAssert.Contains("it has ended, and allows nothing any more", Text(@"{""is_expired"":true}"));
            StringAssert.Contains("no end set", Text(@"{""until_utc"":null}"));
            StringAssert.Contains("transfer abandon title on", Text(@"{""capability"":""unit.transfer_abandon_title""}"));
            StringAssert.Contains("to whoever leads mission #8", Text(@"{""given_to"":{""kind"":""mission_leader"",""id"":8,""name"":null}}"));
            StringAssert.Contains("on every unit of Kestrel but Lark", Text(@"{""units"":null,""every_unit_of"":{""kind"":""organization"",""id"":4,""name"":""Kestrel""},""except_units"":[{""unit_id"":""#5"",""unit_name"":""Lark""}]}"));
        }

        [Test]
        public void EmptyLists_SayIt_AndALostAnswerIsNoneOfThem() => WithThings(stage =>
        {
            StringAssert.Contains(TacSimAssets.NoAssets, Page(stage));
            StringAssert.Contains(TacSimAssets.NoGrants, Page(stage));
            stage.Hud.OpenMoney(TacSimMoneySection.Overview);
            stage.Server.Frames["port.fleet"]["unit_grants"] = JsonNode.Null;
        }, stage =>
        {
            Only(stage, "assets");
            stage.Server.Frames["port.fleet"]["unit_grants"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false,""can_lend"":{""rows"":[]}}");
        });

        // ---- The forms --------------------------------------------------------------------------------------------------

        private static void Open(ScreenStage stage, TacSimLendForm form)
        {
            ScreenStage.AMoment();
            stage.PressNamed(TacSimThingsView.ButtonName + form);
            stage.Pass(ScreenStage.SettleMs);
        }

        [Test]
        public void AThingIsLent_FromItsRow_AndOneThatSomebodyHas_OnTheSecondPress() => WithThings(stage =>
        {
            Press(stage, "thing:#835:lend");
            stage.Pass(ScreenStage.SettleMs);
            var card = Things(stage).Card;
            Assert.AreEqual((TacSimLendForm.Thing, "#835"), (card.Form, card.What.Id));
            StringAssert.Contains(TacSimThingRows.PickWho, Page(stage));
            card.Who.Pick("#3");
            card.Purpose.Input.text = "the day watch";
            stage.Pass(50);
            Twice(stage, TacSimThingRows.LendThingId, "takes the sextant (#835) from Mate and lends it to Bob", "@asset/assign #835=#3 the day watch");
        });

        [Test]
        public void AFreeThing_IsLentWithOnePress()
        {
            var assets = BookFeed.List(Like(Sextant, @"{""assignment"":null}"));
            TacSimAct Act(string who, string purpose = "") => TacSimThingRows.LendThing(assets, new TacSimLoanForm { What = "#835", Who = who, Purpose = purpose });
            Assert.AreEqual(("@asset/assign #835=org:30", (string)null), (Act("org:30").Command, Act("org:30").Names));
            Assert.AreEqual(TacSimThingRows.PickWho, Act(null).Reason);
            StringAssert.Contains("until=", Act("#3", "x until=5").Reason);
            Assert.AreEqual(TacSimThingRows.PickThing, TacSimThingRows.LendThing(assets, new TacSimLoanForm()).Reason);
            Assert.AreEqual(("#88", "#88", "org:kestrel", (string)null, "#3"), (TacSimThingRows.WhoOf("type", "88"), TacSimThingRows.WhoOf("type", "#88"), TacSimThingRows.WhoOf("type", "org:kestrel"), TacSimThingRows.WhoOf("type", "Bob Hale"), TacSimThingRows.WhoOf("#3", "")));
        }

        [Test]
        public void ARentedRig_IsLent_WithTheNumberOfTheLoanThatItRestsOn() => WithThings(stage =>
        {
            Open(stage, TacSimLendForm.Unit);
            var card = Things(stage).Card;
            StringAssert.Contains(TacSimThingRows.PickThing, Page(stage));
            card.What.Pick("#564 1");
            stage.Pass(50);
            StringAssert.Contains(TacSimThingRows.PickUse, Page(stage));
            card.Use.Pick("unit.operate_crew");
            stage.Pass(50);
            StringAssert.Contains(TacSimThingRows.PickPerson, Page(stage));
            stage.PressNamed($"{TacSimLendCard.WhoName}_Box");
            stage.Pass(50);
            StringAssert.Contains("Bob", card.Who.Picker.Shown);
            StringAssert.DoesNotContain("Larkline", card.Who.Picker.Shown, "the command takes a person");
            stage.Hud.Money.Leaves();
            card.Who.Pick("type");
            card.Who.Field.Input.text = "#833";
            stage.Pass(50);
            Press(stage, TacSimThingRows.LendUnitId);
            StringAssert.Contains("Press again to send: lends the OWP-TV-01 (#564) to #833 for Operate Crew, until you revoke it or loan 1 ends. Loan 1 ends in ", Page(stage));
            // The time goes on while the button waits, and that is no other loan.
            After(stage, 2f);
            Assert.AreEqual(TacSimKitState.Armed, ButtonOf(stage, TacSimThingRows.LendUnitId).State);
            stage.PressNamed(TacSimLendCard.OnName);
            stage.Pass(50);
            Press(stage, TacSimThingRows.LendUnitId);
            CollectionAssert.IsEmpty(Sent(stage), "with the tick it is another loan");
            StringAssert.Contains(", and it may be lent on", Page(stage));
            Press(stage, TacSimThingRows.LendUnitId);
            CollectionAssert.AreEqual(new[] { "@unitgrant/issue #564=#833 operate_crew delegate parent=1" }, Sent(stage));
            // Nothing tells of the new loan, so the list is asked for again when it has landed.
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Asked.Clear();
            stage.Pass(50);
            Assert.AreEqual(0, AskedFor(stage, "unit_grants"));
            After(stage, TacSimAssets.GrantLandsSeconds + 0.1f);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, AskedFor(stage, "unit_grants"));
        });

        [Test]
        public void WhatIsThePlayersOwn_IsLentWithoutAParent()
        {
            TacSimAct Act(string offer, string what) => TacSimThingRows.LendUnit(JsonNode.Parse($@"{{""rows"":[],""can_lend"":{{""rows"":[{offer}]}}}}"), new TacSimLoanForm { What = what, Use = "unit.deploy", Who = "#88", WhoWords = "Vale" });
            var own = Act(@"{""unit_id"":""#5"",""unit_name"":""Lark"",""capabilities"":[""unit.deploy""],""parent_id"":null}", "#5");
            Assert.AreEqual(("@unitgrant/issue #5=#88 deploy", "lends the Lark (#5) to Vale for Deploy Unit, until you revoke it"), (own.Command, own.Names));
            Assert.AreEqual("The server did not say all of its terms.", Act(@"{""unit_id"":""#5"",""unit_name"":""Lark"",""capabilities"":[""unit.deploy""]}", "#5 unknown").Reason);
        }

        [Test]
        public void CheckAccess_AsksTheGame_AndTheLogAnswers() => WithThings(stage =>
        {
            Open(stage, TacSimLendForm.Check);
            var card = Things(stage).Card;
            StringAssert.Contains(TacSimThingRows.PickUnit, Page(stage));
            card.What.Pick("#564");
            card.Use.Pick("unit.maintain_refit");
            stage.Pass(50);
            Press(stage, TacSimThingRows.CheckId);
            CollectionAssert.AreEqual(new[] { "@unitgrant/check #564=maintain_refit" }, Sent(stage));
            StringAssert.Contains(TacSimMoneyRows.InTheLog, Page(stage));
        });

        [Test]
        public void EachShipAndRig_IsOfferedOnceToAskAbout()
        {
            var ship = Like(Sextant, @"{""object_id"":""#5"",""object_name"":""Lark"",""kind"":""ship""}");
            var picks = TacSimThingRows.UnitPicks(BookFeed.List(ship, Sextant), BookFeed.List(JsonNode.Parse(@"{""hull_id"":""#6"",""hull_name"":""Moth""}"), JsonNode.Parse(@"{""hull_id"":""#5"",""hull_name"":""Lark""}")), GrantsSample);
            CollectionAssert.AreEqual(new[] { "#5", "#6", "#564" }, picks.Single().Rows.Select(pick => pick.Id));
        }

        /// <summary>A list, then the form, then the window.</summary>
        [Test]
        public void Esc_ClosesTheList_ThenTheForm_ThenTheWindow() => WithThings(stage =>
        {
            Open(stage, TacSimLendForm.Thing);
            stage.PressNamed($"{TacSimLendCard.WhatName}_Box");
            stage.Pass(50);
            stage.Hud.LeaveTradeTerminal();
            Assert.AreEqual((false, TacSimLendForm.Thing), (Things(stage).Card.What.Picker.IsOpen, Things(stage).Card.Form));
            stage.Hud.LeaveTradeTerminal();
            Assert.AreEqual((TacSimLendForm.None, true), (Things(stage).Card.Form, stage.Hud.IsTradePanelOpen));
            stage.Hud.LeaveTradeTerminal();
            Assert.IsFalse(stage.Hud.IsTradePanelOpen);
        });

        [Test]
        public void OneFormAtATime_AndNothingTypedGoesToAnother() => WithThings(stage =>
        {
            Open(stage, TacSimLendForm.Thing);
            Things(stage).Card.What.Pick("#835");
            Open(stage, TacSimLendForm.Check);
            Assert.AreEqual((TacSimLendForm.Check, (string)null), (Things(stage).Card.Form, Things(stage).Card.What.Id));
            Open(stage, TacSimLendForm.Check);
            Assert.AreEqual(TacSimLendForm.None, Things(stage).Card.Form, "the same button closes it");
            stage.Hud.ResetSessionState();
            Assert.AreEqual(TacSimLendForm.None, Things(stage).Card.Form);
        });

        // ---- Vaults -----------------------------------------------------------------------------------------------------

        [Test]
        public void AVault_IsCalledByWhatItIs() => With(TacSimMoneySection.Vaults, stage =>
        {
            string page = Page(stage);
            StringAssert.Contains("The hold of the Passenger Moth", page);
            StringAssert.Contains("The goods of order 170", page);
            StringAssert.DoesNotContain("escrow", page);
            StringAssert.Contains("lots", page);
            Assert.IsFalse(stage.Hud.MoneyVaults.List.Table.Shown.Any(row => row.Contains("Close")), "neither of them can be closed");
            StringAssert.DoesNotContain("It stays with the ship", page);
            stage.Hud.MoneyVaults.List.Table.OpenOf("vault:169").onClick.Invoke();
            stage.Pass(50);
            StringAssert.Contains("It stays with the ship, empty or not.", Page(stage), "the open row says why");
            foreach (var (id, command) in new[] { ("vault:169:show", "@inv/show 169"), ("vault:169:held", "@inv/reservations 169") })
            {
                stage.Server.Commands.Clear();
                stage.Server.Asked.Clear();
                Press(stage, id);
                CollectionAssert.AreEqual(new[] { command }, Sent(stage));
                StringAssert.Contains(TacSimMoneyRows.InTheLog, Page(stage));
                CollectionAssert.IsEmpty(stage.Server.Asked, "it is only read");
            }
        });

        [Test]
        public void EachKind_LeadsToItsGoods() => With(TacSimMoneySection.Vaults, stage =>
        {
            void Follow(string key, string word)
            {
                stage.Hud.OpenMoney(TacSimMoneySection.Vaults);
                stage.Pass(50);
                ScreenStage.AMoment();
                stage.Hud.MoneyVaults.List.Table.LinkOf(key, word).onClick.Invoke();
                stage.Pass(50);
            }
            Follow("vault:170", "Your orders");
            Assert.AreEqual((TradeTerminalTab.Industry, TacSimWorksSection.Orders), (stage.Hud.ActiveTradeTab, stage.Hud.Works.Section));
            Follow("vault:169", "Lots");
            Assert.AreEqual(TradeTerminalTab.History, stage.Hud.ActiveTradeTab);
            Follow("vault:169", "Cargo");
            Assert.IsTrue(stage.Hud.InventoryModal.IsOpen);
        });

        [Test]
        public void AVaultIsClosed_OnTheSecondPress_WhereItCan() => WithVaults(stage =>
        {
            Twice(stage, "vault:162:close", "closes the locker at Ceres Freeport (locker at ceres, #162) for good", "@vault/close #162");
            Assert.IsFalse(Has(stage, "vault:161:close"));
        }, stage => Set(Row(stage, "vaults", 1), @"{""can_close"":true,""close_blocked_text"":null}"));

        [Test]
        public void AThingIsTakenOut_WithOnePress_AndOnce() => WithVaults(stage =>
        {
            stage.Server.Silent = true;
            Press(stage, "vault:162:out:#836");
            Assert.AreEqual(TacSimKitState.Sent, ButtonOf(stage, "vault:162:out:#836").State);
            CollectionAssert.AreEqual(new[] { "@vault/withdraw #836=#162" }, Sent(stage));
            stage.Server.Silent = false;
            Set(Row(stage, "vaults", 1)["objects"]["rows"][0], @"{""can_withdraw"":false,""withdraw_blocked_text"":""Not from here.""}");
            stage.Pass(12_000);
            Changed(stage, "vaults");
            Assert.IsFalse(IsOn(stage, "vault:162:out:#836"));
            StringAssert.Contains("Not from here.", Page(stage));
        });

        [Test]
        public void TheCargoOfALostShip_IsARowForEachLot() => WithVaults(stage =>
        {
            StringAssert.Contains("aboard the Grey Tern · last seen at Ceres Freeport", Page(stage));
            Assert.AreEqual(2, TacSimOnPage.Count(Page(stage), "Bring into the locker at Ceres Freeport"));
            Twice(stage, "lot:lot#00000000000000b1:recover:162", "brings 2 t metal concentrate, grade 2 into the locker at Ceres Freeport", "@salvage/recover 411/161/lot#00000000000000b1=162");
        });

        [Test]
        public void ALot_GoesNowhereThatTheServerDidNotName()
        {
            string Lot(string fields) => Rows("lots", Like(LostSample["lots"]["rows"][0], fields), LostSample["vaults"].ToJson()).Split('\n').SingleOrDefault(row => row.StartsWith("Lost |"));
            StringAssert.Contains("Bring into ...", Lot(@"{""recover_into"":[{""vault_id"":162,""vault_name"":""locker at ceres""},{""vault_id"":9,""vault_name"":""chest""}]}"));
            StringAssert.Contains($"Bring in: {TacSimThingRows.NoWhere}", Lot(@"{""recover_into"":null}"));
            StringAssert.Contains("Bring in: You stand at no port.", Lot(@"{""can_recover"":false,""recover_blocked_text"":""You stand at no port.""}"));
            Assert.IsNull(Lot(@"{""lost_ship_id"":null}"));
        }

        [Test]
        public void NothingOfAVault_IsCalledEmpty_ThatNobodySaid()
        {
            string bare = Rows("vaults", JsonNode.Parse(@"{""vault_id"":4}"));
            foreach (string says in new[] { "Unknown | Unknown", "whether goods lie in it is unknown", "whether it is frozen is unknown", "Whether anything else lies in it is unknown.", "Close: The server did not say whether you can." }) StringAssert.Contains(says, bare);
            var ship = LostSample["vaults"]["rows"][0];
            string lost = Rows("vaults", Like(ship, @"{""has_goods"":null,""objects"":null,""last_seen"":null,""status"":""frozen""}"));
            foreach (string says in new[] { "you may not know where it was last seen", "whether goods lie in it cannot be read", "staff have frozen it: nothing goes in or out", TacSimThingRows.OnlyLots, "Whether anything else lies in it cannot be read." }) StringAssert.Contains(says, lost);
            var locker = LostSample["vaults"]["rows"][1];
            Set(locker["objects"], @"{""total"":30,""truncated"":true}");
            StringAssert.Contains("29 more not shown.", Rows("vaults", locker));
            StringAssert.Contains("of Kestrel", Rows("vaults", Like(locker, @"{""is_personal"":false,""organization_name"":""Kestrel""}")));
        }

        [Test]
        public void AnotherRoom_AsksForTheVaultsAndTheLots() => WithVaults(stage =>
        {
            void Walk(string id)
            {
                stage.Server.Asked.Clear();
                var room = stage.Parts["rooms"]["exchange"].Clone();
                room["id"] = JsonNode.FromString(id);
                stage.Tell("room", room);
                stage.Pass(ScreenStage.SettleMs);
            }
            Walk("#50");
            Set(Row(stage, "lots"), @"{""can_recover"":false,""recover_into"":[],""recover_blocked_text"":""You stand at no port.""}");
            Walk("#50");
            Assert.AreEqual(0, AskedFor(stage, "lots"));
            Walk("#51");
            Assert.AreEqual((1, 1), (AskedFor(stage, "lots"), AskedFor(stage, "vaults")));
            StringAssert.Contains("You stand at no port.", Page(stage));
        });

        [Test]
        public void NoVault_IsSaid_AndNoCargoIsLeftOut() => With(TacSimMoneySection.Vaults, stage =>
        {
            StringAssert.Contains(TacSimThingRows.NoVaults, Page(stage));
            StringAssert.DoesNotContain("lost ship", Page(stage).ToLowerInvariant());
        }, stage => Only(stage, "vaults"));

        [Test]
        public void TheCommands_AreSpelledAsTheServerTakesThem()
        {
            Assert.AreEqual("@asset/assign #412=#88 mining charter until=1800000000", TacSimEconomyParsers.FormatAssetAssignCommand("#412", "#88", "mining charter", 1800000000L));
            Assert.AreEqual("@asset/unassign #412", TacSimEconomyParsers.FormatAssetUnassignCommand("412"));
            Assert.AreEqual("@vault/deposit #55=#7", TacSimEconomyParsers.FormatVaultDepositCommand("#55", "#7"));
            Assert.AreEqual("@vault/withdraw #55=#7", TacSimEconomyParsers.FormatVaultWithdrawCommand("55", "7"));
            Assert.AreEqual("@vault/close #7", TacSimEconomyParsers.FormatVaultCloseCommand("7"));
            Assert.AreEqual("@unitgrant/check #412=operate_crew", TacSimEconomyParsers.FormatUnitGrantCheckCommand("412", "unit.operate_crew"));
            // Nothing in the game reads this right.
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatUnitGrantCheckCommand("412", "unit.transfer_abandon_title"));
            Assert.AreEqual("@unitgrant/issue #412=#88 maintain_refit delegate until=1900000000 parent=5", TacSimEconomyParsers.FormatUnitGrantIssueCommand("#412", "#88", "maintain_refit", true, 1900000000L, "5"));
            Assert.AreEqual("@unitgrant/revoke 19", TacSimEconomyParsers.FormatUnitGrantRevokeCommand("#19"));
        }
    }
}
