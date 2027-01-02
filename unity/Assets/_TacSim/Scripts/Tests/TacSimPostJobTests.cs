using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.JobsStage;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The page that posts a haul or an escort: nothing that nobody picked goes out, each reason, each line byte for byte, and for whom it is.</summary>
    [TestFixture]
    internal sealed class TacSimPostJobTests
    {
        private const string PostHaul = TacSimHaulForm.PostId, PostEscort = TacSimEscortForm.PostId;

        [SetUp]
        [TearDown]
        public void Forget() => TacSimIcRate.Clear();

        private static void On(Action<ScreenStage> check, Action<ScreenStage> before = null) => JobsStage.With(TacSimJobsSection.Post, stage =>
        {
            stage.Pass(ScreenStage.SettleMs);
            check(stage);
        }, before);

        private static TacSimPostJobView View(ScreenStage stage) => stage.Hud.JobsPost;
        private static string Page(ScreenStage stage) => JobsStage.Page(stage);
        /// <summary>The ids that a box offers.</summary>
        private static string Offers(List<TacSimKitPickGroup> groups) => string.Join(" ", groups.SelectMany(group => group.Rows).Select(pick => pick.Id));

        private static void Fill(ScreenStage stage, string good = "metals", string amount = "10", string port = "stickney", string fee = "250", string value = "")
        {
            var form = View(stage);
            form.Good.Pick(good);
            form.Amount.Input.text = amount;
            form.To.Pick(port);
            form.Fee.Input.text = fee;
            form.Value.Input.text = value;
        }

        /// <summary>So much metal in the locker and in the hold.</summary>
        private static Action<ScreenStage> Has(int locker, int hold, bool charter = false, Action<ScreenStage> and = null) => stage =>
        {
            var trade = stage.Server.Frames["port.trade"];
            var stowage = trade["ship"]["stowage"];
            stowage["charter_locked"] = JsonNode.FromBool(charter);
            if (!charter) stowage["stays_aboard"] = JsonNode.Null;
            FullHoldFeed.Load(trade, 100, hold > 0 ? new[] { FullHoldFeed.Held("metals", hold, 20_000) } : new JsonNode[0]);
            Locker(stage, locker > 0 ? new[] { FullHoldFeed.Held("metals", locker, 20_000) } : new JsonNode[0]);
            and?.Invoke(stage);
        };

        private static void Locker(ScreenStage stage, params JsonNode[] lots)
        {
            var locker = stage.Server.Frames["port.trade"]["locker"];
            Set(locker, $@"{{""open"":true,""venue"":""ceres"",""vault_id"":77,""mass_kg"":{lots.Sum(lot => lot.Long("total_mass_kg"))},""volume_l"":{lots.Sum(lot => lot.Long("total_volume_l"))}}}");
            locker["items"] = ListOf(lots);
        }

        // ---- A haul -----------------------------------------------------------------------------------------------------

        [Test]
        public void AHaul_IsPosted_ByteForByte() => On(stage =>
        {
            Fill(stage);
            StringAssert.Contains("25 cr a tonne", Page(stage));
            StringAssert.Contains("20 t and 40 m³ at most", Page(stage));
            PressTwice(stage, PostHaul, "posts a haul of 10 t of metal concentrate to Stickney Yards, at the highest declared value that the game allows, of which the hauler leaves a quarter as the bond. The fee of 250 cr is held now.", "+haul/post 10 metals to=stickney fee=250 go");
            string asked = string.Join("\n", Asked(stage));
            StringAssert.Contains("work", asked);
            StringAssert.Contains("board", asked);
        }, Has(10, 0));

        [Test]
        public void TheDeclaredValue_GoesWithIt_AndNamesItsBond() => On(stage =>
        {
            Fill(stage, value: "1,000");
            StringAssert.Contains("a bond of 250 cr", Page(stage));
            PressTwice(stage, PostHaul, "posts a haul of 10 t of metal concentrate to Stickney Yards, with a declared value of 1,000 cr, of which the hauler leaves 250 cr as the bond. The fee of 250 cr is held now.", "+haul/post 10 metals to=stickney fee=250 value=1000 go");
        }, Has(10, 0));

        /// <summary>Nothing is filled in, and no line names a good or a port that nobody picked.</summary>
        [Test]
        public void WhatIsMissing_IsNamed_AndNothingGoesOut() => On(stage =>
        {
            void Why(string why)
            {
                StringAssert.Contains(why, Page(stage));
                Assert.IsFalse(ActButton(stage, PostHaul).Button.interactable, why);
            }
            Assert.AreEqual(((string)null, (string)null, string.Empty, string.Empty), (View(stage).Good.Id, View(stage).To.Id, View(stage).Amount.Input.text, View(stage).Fee.Input.text));
            Why("Pick the goods, the amount, the port and the fee.");
            Fill(stage, good: null);
            Why("Pick the goods.");
            Fill(stage, amount: "");
            Why("Pick the amount.");
            Fill(stage, port: null);
            Why("Pick the port.");
            Fill(stage, fee: "");
            Why("Pick the fee.");
            Fill(stage, amount: "", fee: "");
            Why("Pick the amount and the fee.");
            foreach (string fee in new[] { "0", "0.5" })
            {
                Fill(stage, fee: fee);
                Why(TacSimPostWords.NoFee);
            }
            Fill(stage, amount: "1.5");
            Why(TacSimHaulForm.NoAmount);
            Fill(stage, value: "a lot");
            Why(TacSimHaulForm.NoValue);
        }, Has(10, 0));

        /// <summary>The older functions put in volatiles and Stickney where nothing was picked.</summary>
        [Test]
        public void TheCommands_FillNothingIn()
        {
            foreach (string line in new[]
            {
                TacSimEconomyParsers.FormatHaulPostCommand(10, null, "stickney", 250), TacSimEconomyParsers.FormatHaulPostCommand(10, "metals", " ", 250), TacSimEconomyParsers.FormatHaulPostCommand(0, "metals", "stickney", 250),
                TacSimEconomyParsers.FormatHaulPostCommand(10, "metals", "stickney", 0), TacSimEconomyParsers.FormatEscortPostByModeCommand("passage", "#412", null, null, null, 300),
            }) Assert.AreEqual(string.Empty, line);
        }

        [Test]
        public void ThePortWhereThePlayerStands_IsNotOffered_AndTheTripSaysSo() => On(stage =>
        {
            stage.Hud.PickTripTo("luna");
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsNull(View(stage).To.Id, "it is not filled in");
            View(stage).To.Pick("ceres");
            Assert.IsNull(View(stage).To.Picked);
            var ports = TacSimPostWords.Ports(stage.Hud, "ceres").SelectMany(group => group.Rows).ToList();
            CollectionAssert.DoesNotContain(ports.Select(port => port.Id), "ceres");
            Assert.AreEqual(TacSimPostWords.YourTrip, ports.Single(port => port.Id == "luna").Aside);
            Assert.AreEqual(1, ports.Count(port => port.Aside == TacSimPostWords.YourTrip));
            Assert.AreEqual("stickney", stage.Hud.PortOfTheQuest);
            Assert.IsFalse(ports.Exists(port => port.IsOfQuest), "no act here is one of the quest");
        }, Has(10, 0, and: stage => stage.Server.Frames["tacsim.quests"] = FullHoldFeed.Quest()));

        [TestCase("20", 20, null)]
        [TestCase("21", 21, "A locker holds 20 t and 40 m³ at most.")]
        public void MoreThanALockerHolds_IsSaidSo(string amount, int there, string why) => On(stage =>
        {
            Fill(stage, amount: amount);
            if (why == null) Assert.IsTrue(ActButton(stage, PostHaul).Button.interactable);
            else StringAssert.Contains(why, Page(stage));
        }, Has(there, 0));

        /// <summary>19 t of yard fittings are 43.7 m³.</summary>
        [Test]
        public void TheCubicMetersCountToo() => On(stage =>
        {
            Fill(stage, good: "industrial_parts", amount: "19");
            StringAssert.Contains("A locker holds 20 t and 40 m³ at most.", Page(stage));
        }, stage => Locker(stage, FullHoldFeed.Held("industrial_parts", 19, 20_000)));

        [Test]
        public void WhatTheLockerLacks_IsMovedOutOfTheOwnHold() => On(stage =>
        {
            Fill(stage, amount: "", port: null, fee: "");
            View(stage).Amount.Input.text = "10";
            StringAssert.Contains("The locker has 4 of 10 t of metal concentrate.", Page(stage), "as soon as the good and the amount are there");
            Press(stage, TacSimHaulForm.MoveId);
            CollectionAssert.AreEqual(new[] { "@inv/move #167/metals:6=#77" }, Sent(stage).Select(line => line.Replace("=77", "=#77").Replace(" 167/", " #167/")));
        }, Has(4, 12));

        /// <summary>A good that only the hold has can be picked, and the way to mend it stands there at once.</summary>
        [Test]
        public void AGoodThatOnlyTheHoldHas_CanBePicked() => On(stage =>
        {
            View(stage).Good.Pick("metals");
            StringAssert.Contains("The locker has no metal concentrate.", Page(stage));
            Assert.AreEqual("Move 12 t into the locker", ActButton(stage, TacSimHaulForm.MoveId).Label);
        }, Has(0, 12));

        [Test]
        public void TheButtonToMove_IsThere_OnlyWhenAllOfThatCanMove()
        {
            void None(Action<ScreenStage> before) => On(stage =>
            {
                Fill(stage);
                StringAssert.Contains("The locker has 4 of 10 t of metal concentrate.", Page(stage));
                Assert.IsNull(ActButton(stage, TacSimHaulForm.MoveId));
            }, before);
            None(Has(4, 12, charter: true));
            None(Has(4, 5));
            None(Has(4, 12, and: stage => Set(stage.Server.Frames["port.trade"]["locker"], @"{""mass_kg"":15000}")));
            None(Has(4, 12, and: stage => Set(stage.Server.Frames["port.trade"]["ship"], @"{""port"":""stickney_port"",""port_name"":""Stickney Yards""}")));
        }

        [Test]
        public void WithoutALocker_OneIsOpenedHere() => On(stage =>
        {
            StringAssert.Contains(TacSimHaulForm.NoLocker, Page(stage));
            StringAssert.DoesNotContain("+haul", Page(stage));
            Press(stage, TacSimHaulForm.LockerId);
            CollectionAssert.AreEqual(new[] { "+locker/open" }, Sent(stage));
        });

        [Test]
        public void ALockerThatCannotBeRead_IsNoLockerThatIsMissing() => On(stage =>
        {
            StringAssert.Contains(TacSimTradeAndShipState.LockerUnreadText, Page(stage));
            Assert.IsNull(ActButton(stage, TacSimHaulForm.LockerId));
        }, stage => stage.Server.Frames["port.trade"]["locker"] = JsonNode.Null);

        [Test]
        public void TheMoneyThatIsShort_IsNamed() => On(stage =>
        {
            Fill(stage);
            StringAssert.Contains("Short 120 cr.", Page(stage));
        }, Has(10, 0, and: stage => stage.Server.Frames["port.finance"]["accounts"]["rows"][0]["available_minor"] = JsonNode.FromLong(13_000)));

        // ---- For an organization ----------------------------------------------------------------------------------------

        [Test]
        public void ForAnOrganization_ItGoesOutByItsNumber_AndAsksForNothingOfThePlayer() => On(stage =>
        {
            View(stage).For.Pick("30");
            StringAssert.Contains("The goods come from the vault of Larkline at Ceres Freeport, and the fee from its account. The game checks both.", Page(stage));
            Fill(stage, good: "structural_alloys", amount: "50");
            Assert.AreEqual("30", View(stage).Into.Picked.Id, "it begins with the same one");
            PressTwice(stage, PostHaul, "posts a haul of 50 t of structural alloy stock to Stickney Yards for Larkline, at the highest declared value that the game allows, of which the hauler leaves a quarter as the bond. The fee of 250 cr is held now.", "+haul/post 50 structural_alloys to=stickney fee=250 as=org:30 go");
            View(stage).Into.Pick("31");
            PressTwice(stage, PostHaul, "posts a haul of 50 t of structural alloy stock to Stickney Yards for Larkline, into the vault of House Kestrel, at the highest declared value", "+haul/post 50 structural_alloys to=stickney fee=250 as=org:30 into=org:31 go");
            View(stage).For.Pick(TacSimPostWords.You);
            Assert.IsNull(View(stage).Good.Id, "somebody else has other goods");
            StringAssert.DoesNotContain("into=", TacSimHaulForm.Post(new TacSimHaulDraft { Good = "metals", Amount = "4", Port = "stickney", PortName = "Stickney Yards", Fee = "20", Into = "31", IntoName = "House Kestrel" }, stage.Hud.Trade, null).Command);
        }, Has(10, 0, and: stage =>
        {
            var accounts = stage.Server.Frames["port.finance"]["accounts"]["rows"];
            accounts[0]["available_minor"] = JsonNode.FromLong(0);
            accounts.Add(Like(accounts[1], @"{""id"":48,""organization_id"":31,""organization_name"":""House Kestrel""}"));
        }));

        [Test]
        public void AnOrganization_ShipsNoParts() =>
            Assert.IsFalse(TacSimHaulForm.Goods(new TacSimHaulDraft { For = "30" }, null).SelectMany(group => group.Rows).Any(good => good.Id.StartsWith("tacsim.part")));

        private static void OnlyTheOwnAccount(ScreenStage stage) => stage.Server.Frames["port.finance"]["accounts"] = BookFeed.List(stage.Server.Frames["port.finance"]["accounts"]["rows"][0].Clone());

        private static void Type(TacSimPickRow row, string word)
        {
            row.Pick(TacSimAccountPicks.ByNumber);
            row.Field.Input.text = word;
        }

        /// <summary>Who may post for an organization need not see its account, and the goods may go to the vault of any other one.</summary>
        [TestCase("occator", "isidis_tank_farm", "for occator, into the vault of isidis_tank_farm", "as=org:occator into=org:isidis_tank_farm")]
        [TestCase("org:12", "#31", "for organization #12, into the vault of organization #31", "as=org:12 into=org:31")]
        [TestCase("12", "12", "for organization #12", "as=org:12")]
        public void AnOrganizationThatNoAccountNames_IsTyped(string whom, string into, string words, string options) => On(stage =>
        {
            Assert.AreEqual(TacSimPostWords.You, View(stage).For.Picked.Words);
            Type(View(stage).For, whom);
            Fill(stage);
            Assert.AreEqual(1, View(stage).Into.Picked.Words.Split('\n').Length, "it begins with the same one");
            Assert.IsTrue(ActButton(stage, PostHaul).Button.interactable);
            Type(View(stage).Into, into);
            PressTwice(stage, PostHaul, $"posts a haul of 10 t of metal concentrate to Stickney Yards {words}, at the highest", $"+haul/post 10 metals to=stickney fee=250 {options} go");
        }, OnlyTheOwnAccount);

        [Test]
        public void WordsThatNameNoOrganization_PostNothing() => On(stage =>
        {
            foreach (string word in new[] { "", "two words", "org:" })
            {
                Type(View(stage).For, word);
                Fill(stage);
                StringAssert.Contains(TacSimPostWords.NoOrganization, Page(stage), word);
                Assert.IsFalse(ActButton(stage, PostHaul).Button.interactable, word);
                CollectionAssert.DoesNotContain(Page(stage).Split('\n'), "INTO VAULT OF");
            }
            Type(View(stage).For, "Larkline");
            Assert.IsNull(View(stage).Good.Id, "somebody else has other goods");
            Fill(stage);
            Assert.IsTrue(ActButton(stage, PostHaul).Button.interactable);
            Type(View(stage).Into, "two words");
            StringAssert.Contains(TacSimPostWords.NoOrganization, Page(stage));
            Assert.IsFalse(ActButton(stage, PostHaul).Button.interactable);
            View(stage).For.Pick("30");
            Assert.AreEqual("30", View(stage).Into.Id, "and another vault");
        }, Has(10, 0));

        /// <summary>The name of one that the accounts have is known, so its ships are found too.</summary>
        [Test]
        public void ATypedOrganization_ThatIsKnown_IsThatOne() => On(stage =>
        {
            Type(View(stage).For, "larkline");
            Fill(stage);
            PressTwice(stage, PostHaul, "posts a haul of 10 t of metal concentrate to Stickney Yards for Larkline, at", "+haul/post 10 metals to=stickney fee=250 as=org:30 go");
        }, Has(10, 0));

        // What takes the organization off the accounts while the form stands there.
        private static void Renounced(ScreenStage stage)
        {
            OnlyTheOwnAccount(stage);
            stage.Server.Change("port.finance/accounts");
            stage.Pass(ScreenStage.SettleMs);
        }

        /// <summary>The server began to count anew, and the finance feed is refused.</summary>
        private static void Refused(ScreenStage stage)
        {
            // It answers for no section of that feed any more.
            stage.Server.Frames["port.finance"]["params"]["sections"] = JsonNode.NewArray();
            stage.Server.Change();
            stage.Server.StartedUtc += 60;
            stage.Server.Change();
            stage.Pass(ScreenStage.SettleMs);
        }

        /// <summary>A job for an organization never turns into one of the player, who would pay for it.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AnOrganizationThatNobodyNamesNow_IsStillTheOnePicked(bool refused) => On(stage =>
        {
            View(stage).For.Pick("30");
            Fill(stage);
            Press(stage, PostHaul);
            if (refused) Refused(stage);
            else Renounced(stage);
            StringAssert.Contains("Larkline, not told now", View(stage).For.Shown);
            StringAssert.Contains(refused ? "Whether you have an account of Larkline is not told now. Invalid port finance query." : "Your accounts do not name Larkline now.", Page(stage));
            StringAssert.DoesNotContain("Press again", Page(stage));
            Assert.IsFalse(ActButton(stage, PostHaul).Button.interactable);
            StringAssert.DoesNotContain("your locker", Page(stage));
            CollectionAssert.IsEmpty(Sent(stage));
            View(stage).For.Pick(TacSimPostWords.You);
            Fill(stage);
            Assert.IsTrue(ActButton(stage, PostHaul).Button.interactable, "the player can take it over");
        }, Has(10, 0));

        [TestCase(false)]
        [TestCase(true)]
        public void AnEscortForAnOrganizationThatNobodyNamesNow_IsNotPosted(bool refused) => On(stage =>
        {
            View(stage).Turn(TacSimPostJobView.Escort);
            View(stage).TurnOf(TacSimEscortOf.Haul);
            stage.Pass(ScreenStage.SettleMs);
            View(stage).For.Pick("30");
            View(stage).HaulRow.Pick("31");
            View(stage).Fee.Input.text = "300";
            Assert.IsTrue(ActButton(stage, PostEscort).Button.interactable);
            if (refused) Refused(stage);
            else Renounced(stage);
            Assert.AreEqual("31", View(stage).HaulRow.Picked?.Id);
            StringAssert.Contains(refused ? "Whether you have an account of Larkline is not told now." : "Your accounts do not name Larkline now.", Page(stage));
            Assert.IsFalse(ActButton(stage, PostEscort).Button.interactable);
        }, stage => Frame(stage)["work"]["rows"].Add(Job("work", "18", @"{""job"":""31"",""roles"":[""poster""],""stage"":""posted"",""stage_text"":""posted, waiting for a hauler""}")));

        /// <summary>Nor do the goods go into another vault than the one that was picked.</summary>
        [Test]
        public void AVaultThatNobodyNamesNow_IsStillTheOnePicked() => On(stage =>
        {
            View(stage).For.Pick("30");
            Fill(stage);
            View(stage).Into.Pick("31");
            var accounts = stage.Server.Frames["port.finance"]["accounts"];
            stage.Server.Frames["port.finance"]["accounts"] = BookFeed.List(accounts["rows"][0].Clone(), accounts["rows"][1].Clone());
            stage.Server.Change("port.finance/accounts");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("30", View(stage).For.Picked.Id);
            StringAssert.Contains("Your accounts do not name House Kestrel now.", Page(stage));
            Assert.IsFalse(ActButton(stage, PostHaul).Button.interactable);
        }, Has(10, 0, and: stage =>
        {
            var accounts = stage.Server.Frames["port.finance"]["accounts"]["rows"];
            accounts.Add(Like(accounts[1], @"{""id"":48,""organization_id"":31,""organization_name"":""House Kestrel""}"));
        }));

        // ---- Away from a port -------------------------------------------------------------------------------------------

        [Test]
        public void Aboard_AHaulCannotBePosted_AndAnEscortCan() => On(stage =>
        {
            StringAssert.Contains(TacSimHaulForm.Ashore, Page(stage));
            StringAssert.DoesNotContain("DECLARED VALUE", Page(stage));
            Press(stage, TacSimPostJobView.AshoreId);
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, Sent(stage));
            Escort(stage, "#449", "ceres", "300");
            Assert.IsTrue(ActButton(stage, PostEscort).Button.interactable);
        }, stage => FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]));

        // ---- An escort --------------------------------------------------------------------------------------------------

        private static void Escort(ScreenStage stage, string hull, string port, string fee)
        {
            View(stage).Turn(TacSimPostJobView.Escort);
            stage.Pass(ScreenStage.SettleMs);
            View(stage).Hull.Pick(hull);
            View(stage).To.Pick(port);
            View(stage).Fee.Input.text = fee;
        }

        /// <summary>The board is that of the market here, or that of the port where the commanded ship is docked. An escort of a haul goes onto the board where the haul began.</summary>
        [TestCase("docked", true, null)]
        [TestCase("settled", true, null)]
        [TestCase("under_way", true, TacSimEscortForm.NoBoardHere)]
        [TestCase("docked", false, TacSimEscortForm.NoBoardHere)]
        public void AwayFromAMarket_TheCommandedShipHasToBeDocked(string berth, bool commanded, string why) => On(stage =>
        {
            View(stage).Turn(TacSimPostJobView.Escort);
            foreach (var of in new[] { TacSimEscortOf.Passage, TacSimEscortOf.Field })
            {
                View(stage).TurnOf(of);
                stage.Pass(ScreenStage.SettleMs);
                if (why == null) StringAssert.DoesNotContain(TacSimEscortForm.NoBoardHere, Page(stage));
                else StringAssert.Contains(why, Page(stage));
            }
            View(stage).TurnOf(TacSimEscortOf.Haul);
            StringAssert.DoesNotContain(TacSimEscortForm.NoBoardHere, Page(stage));
        }, stage =>
        {
            FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]);
            Set(stage.Server.Frames["port.fleet"]["hulls"]["rows"][0], $@"{{""berth_state"":""{berth}"",""is_commanded"":{(commanded ? "true" : "false")}}}");
        });

        [Test]
        public void WhereTheShipsAre_IsNoReasonWhileNobodyHasTold()
        {
            var aboard = new TacSimTradeAndShipState();
            Assert.IsNull(TacSimEscortForm.NoBoard(aboard, null));
            Assert.AreEqual(TacSimEscortForm.NoBoardHere, TacSimEscortForm.NoBoard(aboard, BookFeed.List()));
            Assert.IsNull(TacSimEscortForm.NoBoard(aboard, JsonNode.Parse(@"{""rows"":[],""total"":null,""truncated"":false,""record_unreadable"":true}")));
        }

        /// <summary>The player stands at Ceres and the ship lies at Stickney: the passage begins there.</summary>
        [Test]
        public void TheEscortOfAPassage_BeginsWhereTheShipLies() => On(stage =>
        {
            Escort(stage, "#449", "stickney", "300");
            Assert.IsNull(View(stage).To.Picked, "the ship lies there");
            StringAssert.Contains(TacSimEscortForm.PickPort, Page(stage));
            View(stage).To.Pick("ceres");
            PressTwice(stage, PostEscort, "posts an escort for the Passenger Moth on its next passage, from Stickney Yards to Ceres Freeport. The fee of 300 cr is held now.", "+escort/post #449 to=ceres fee=300 go");
        });

        [Test]
        public void TheEscortInAField_IsForALeasedRigToo() => On(stage =>
        {
            View(stage).Turn(TacSimPostJobView.Escort);
            View(stage).TurnOf(TacSimEscortOf.Field);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains(TacSimEscortForm.PickWhat, Page(stage));
            View(stage).Hull.Pick("#564");
            StringAssert.Contains(TacSimEscortForm.PickSite, Page(stage));
            View(stage).Site.Pick("stickney");
            Assert.IsNull(View(stage).Site.Picked, "that is no landing site");
            View(stage).Site.Pick("ahuna");
            View(stage).Fee.Input.text = "300";
            PressTwice(stage, PostEscort, "posts an escort for OWP-TV-01 in the field at Ahuna Flank. The fee of 300 cr is held now.", "+escort/post #564 field=ahuna fee=300 go");
        });

        [Test]
        public void TheEscortOfAHaul_IsForOneThatThePlayerPosted_AndThatIsNotOver() => On(stage =>
        {
            View(stage).Turn(TacSimPostJobView.Escort);
            View(stage).TurnOf(TacSimEscortOf.Haul);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("31", string.Join(" ", TacSimEscortForm.Hauls(stage.Hud.JobsState.Work.Data).Select(row => row.Str("job"))), "not the one that the player carries, and not the one that was delivered");
            View(stage).HaulRow.Pick("31");
            View(stage).Fee.Input.text = "300";
            StringAssert.Contains(TacSimEscortForm.HaulNote, Page(stage));
            PressTwice(stage, PostEscort, "posts an escort for the haul of 3 t of metal concentrate to Stickney Yards. The fee of 300 cr is held now.", "+escort/post haul=#31 fee=300 go");
        }, stage =>
        {
            var work = Frame(stage)["work"]["rows"];
            work.Add(Job("work", "18", @"{""job"":""31"",""roles"":[""poster""],""stage"":""posted"",""stage_text"":""posted, waiting for a hauler""}"));
            work.Add(Job("work", "18", @"{""job"":""32"",""roles"":[""poster""],""stage"":""delivered"",""stage_text"":""delivered""}"));
        });

        [Test]
        public void ForAnOrganization_OnlyItsOwnShipsAreOffered() => On(stage =>
        {
            Escort(stage, "#449", "ceres", "90000");
            StringAssert.Contains("Short 66,507 cr.", Page(stage));
            View(stage).For.Pick("30");
            Assert.IsNull(View(stage).Hull.Id, "another one empties the pick");
            StringAssert.Contains("no ship is docked", Page(stage));
            View(stage).TurnOf(TacSimEscortOf.Field);
            View(stage).Hull.Pick("#586");
            View(stage).Site.Pick("ahuna");
            PressTwice(stage, PostEscort, "posts an escort for OWP-TV-09 in the field at Ahuna Flank, for Larkline. The fee of 90,000 cr is held now.", "+escort/post #586 field=ahuna fee=90000 as=org:30 go");
            StringAssert.Contains("The fee comes from the account of Larkline.", Page(stage));
        }, stage => stage.Server.Frames["port.finance"]["assets"]["rows"].Add(JsonNode.Parse(@"{""object_id"":""#586"",""object_name"":""OWP-TV-09"",""kind"":""rig"",""is_personal"":false,""owner"":{""kind"":""organization"",""id"":30,""name"":""Larkline""}}")));

        [Test]
        public void AHighFee_NamesTheBond()
        {
            bool Says(string fee) => TacSimEscortForm.Notes(new TacSimEscortDraft { Fee = fee }).Exists(note => note.Contains("a fifth of the fee as a bond"));
            Assert.AreEqual((false, true), (Says("10000"), Says("10001")));
        }

        // ---- After it went ----------------------------------------------------------------------------------------------

        [Test]
        public void AfterARefusal_TheFormKeepsWhatWasTyped_AndOnceItIsPosted_ItIsEmpty() => On(stage =>
        {
            Fill(stage);
            Press(stage, PostHaul);
            ScreenStage.AMoment();
            stage.PressAct(PostHaul);
            stage.Hud.Jobs.Hear(TacSimLogLine.OfServer("error", "The haul board is full right now; try again later.", "The haul board is full right now; try again later."));
            StringAssert.Contains("The haul board is full right now", Page(stage));
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(("metals", "10"), (View(stage).Good.Picked.Id, View(stage).Amount.Input.text));
            Press(stage, PostHaul);
            Press(stage, PostHaul);
            Frame(stage)["work"]["rows"].Add(Job("work", "18", @"{""job"":""39""}"));
            Changed(stage, "work");
            Assert.AreEqual("metals", View(stage).Good.Id, "that one was taken and not posted");
            Frame(stage)["work"]["rows"].Add(Job("work", "18", @"{""job"":""40"",""roles"":[""poster""],""taker"":null,""stage"":""posted""}"));
            Changed(stage, "work");
            Assert.AreEqual(((string)null, string.Empty), (View(stage).Good.Id, View(stage).Amount.Input.text));
            StringAssert.Contains("Pick the goods, the amount, the port and the fee.", Page(stage));
        }, Has(10, 0));

        [Test]
        public void TheOtherForm_BeginsEmpty_AndDropsTheFirstPress() => On(stage =>
        {
            Fill(stage);
            Press(stage, PostHaul);
            View(stage).Turn(TacSimPostJobView.Escort);
            StringAssert.DoesNotContain("Press again", Page(stage));
            View(stage).Turn(TacSimPostJobView.Haul);
            Assert.AreEqual(((string)null, string.Empty), (View(stage).Good.Id, View(stage).Fee.Input.text));
        }, Has(10, 0));

        [Test]
        public void EachForm_AsksForItsOwnLists() => JobsStage.With(TacSimJobsSection.Board, stage =>
        {
            string Asked()
            {
                stage.Pass(ScreenStage.SettleMs);
                string asked = string.Join(" ", stage.Server.Asked);
                stage.Server.Asked.Clear();
                return string.Join(" ", new[] { "accounts", "assets", "\"rigs\"", "parties" }.Where(asked.Contains)).Replace("\"", string.Empty);
            }
            stage.Hud.OpenJobs(TacSimJobsSection.Post);
            Assert.AreEqual("accounts assets", Asked());
            View(stage).Turn(TacSimPostJobView.Escort);
            Assert.AreEqual("rigs", Asked().Replace("accounts assets ", string.Empty));
            stage.Hud.OpenJobs(TacSimJobsSection.Crew);
            Assert.AreEqual(string.Empty, Asked());
        });

        /// <summary>On what may be out of date nothing is posted, and the page says why and offers to ask again.</summary>
        [Test]
        public void AnOldAnswer_SwitchesTheFormOff() => On(stage =>
        {
            Fill(stage);
            Assert.IsTrue(ActButton(stage, PostHaul).Button.interactable);
            stage.Server.Refusal = "Too many requests.";
            stage.Hud.JobsState.AskAgain();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("This may be out of date. Too many requests.", Page(stage));
            Assert.IsFalse(ActButton(stage, PostHaul).Button.interactable);
            stage.Server.Refusal = null;
            Press(stage, TacSimPostJobView.AgainId);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsTrue(ActButton(stage, PostHaul).Button.interactable);
            Assert.IsNull(ActButton(stage, TacSimPostJobView.AgainId));
        }, Has(10, 0));

        /// <summary>Before the first answer one list stands over the whole page, and no form.</summary>
        [Test]
        public void WithoutAnAnswer_ThereIsNoForm()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "post" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Refusal = "Too many requests.";
            stage.Hud.OpenJobs(TacSimJobsSection.Post);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Too many requests.", Page(stage));
            Assert.IsNull(ActButton(stage, PostHaul));
        }

        /// <summary>Another character finds nothing of the last one.</summary>
        [Test]
        public void AnotherCharacter_FindsAnEmptyForm() => On(stage =>
        {
            View(stage).For.Pick("30");
            Fill(stage);
            stage.Hud.Jobs.Reset();
            Assert.AreEqual(((string)null, (string)null, string.Empty, string.Empty), (View(stage).For.Id, View(stage).Good.Id, View(stage).Amount.Input.text, View(stage).Fee.Input.text));
        }, Has(10, 0));

        // ---- Held to the server -----------------------------------------------------------------------------------------

        private static string Constant(string file, string name) => Regex.Match(RecordedPortServer.TextInRepository(file), $@"pub const {name}: i64 = ([0-9_]+);").Groups[1].Value.Replace("_", string.Empty);

        [TestCase("crates/tacsim/src/services/haul.rs", "ACCEPT_WINDOW_IC_DAYS", TacSimHaulForm.WaitDays)]
        [TestCase("crates/tacsim/src/services/escort.rs", "ACCEPT_WINDOW_IC_DAYS", TacSimEscortForm.WaitDays)]
        [TestCase("crates/tacsim/src/services/escort.rs", "ESCORT_TERM_IC_DAYS", TacSimEscortForm.TermDays)]
        [TestCase("crates/tacsim/src/services/escort.rs", "NEAR_PERMILLE", TacSimEscortForm.NearPermille)]
        [TestCase("crates/mush-economy/src/contract_live.rs", "JOB_BOND_ABOVE_MINOR", TacSimEscortForm.BondAboveMinor)]
        [TestCase("crates/mush-economy/src/contract_live.rs", "JOB_BOND_PERMILLE", TacSimEscortForm.BondPermille)]
        public void EachFigureInTheWords_IsThatOfTheServer(string file, string name, long value) => Assert.AreEqual(value.ToString(), Constant(file, name));

        [Test]
        public void TheWaits_AreAllSaid()
        {
            StringAssert.Contains("It waits 1 d 4 h (28 game days) for a taker.", string.Join(" ", TacSimHaulForm.Notes(new TacSimHaulDraft(), "Ceres Freeport")));
            string escort = string.Join(" ", TacSimEscortForm.Notes(new TacSimEscortDraft()));
            StringAssert.Contains("nine tenths of the journey", escort);
            StringAssert.Contains("It waits 1 d 4 h (28 game days) for a taker. The journey then has to begin and end within 1 d 4 h (28 game days) of the taking.", escort);
        }

        /// <summary>The words of these pages are about a ship and about people, and name nobody he or she.</summary>
        [Test]
        public void TheWords_AreThoseOfTheClient()
        {
            string said = string.Join(" ", TacSimEscortForm.Notes(new TacSimEscortDraft { For = "30", ForName = "Larkline", Fee = "20000", Of = TacSimEscortOf.Haul }).Concat(TacSimHaulForm.Notes(new TacSimHaulDraft { For = "30", ForName = "Larkline" }, "Ceres")).Concat(new[] { TacSimSalvageActs.WaitWords, TacSimSalvageActs.OverHull, TacSimSalvageActs.OverBlock, TacSimSalvageActs.NoOwnHull }));
            Assert.IsFalse(Regex.IsMatch(said, @"\b(she|her|he|him|his|weapon)\b", RegexOptions.IgnoreCase), said);
        }
    }
}
