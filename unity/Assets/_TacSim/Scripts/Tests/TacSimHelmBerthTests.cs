using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The panel of the helm at a berth and after an arrival: the trip, what it takes, `Depart` in all its states, and what it sends.</summary>
    [TestFixture]
    internal sealed class TacSimHelmBerthTests
    {
        private const string Undock = TacSimDepartureActs.UndockId;

        private static void With(Action<HelmBerthRig> check)
        {
            using var rig = new HelmBerthRig();
            check(rig);
        }

        private static void Plans(HelmBerthRig rig, string state = "running", string to = "stickney")
        {
            var step = HullsFeed.Step(4, $"depart for {to}", HullsFeed.Depart(to));
            step["what"]["to"]["port_name"] = JsonNode.FromString(TacSimReference.PortName(to));
            rig.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan(state, 0, step)));
            rig.Draw();
        }

        private static void Picks(HelmBerthRig rig, string port = "stickney")
        {
            rig.Hud.PickTripTo(port);
            rig.Draw();
        }

        // ---- Without a trip ----------------------------------------------------------------------------------------------

        [Test]
        public void NothingIsPicked_TheLinkLeadsToThePlaces() => With(rig =>
        {
            Assert.AreEqual(TacSimHelmBoard.Berth, rig.Hud.HelmState.Board);
            Assert.AreEqual("At a berth\nDocked at Ceres Freeport\nDepart\nOpen the departure\nNo destination picked", rig.Says);
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
            rig.OpenLink();
            CollectionAssert.AreEqual(new[] { "ui:open_sailing" }, rig.Sent);
            CollectionAssert.IsEmpty(rig.Asked, "nobody asks for a flight that nobody picked");
        });

        /// <summary>The older helm left for the port that the quest put on the sailing desk, and for the only place of a berth.</summary>
        [Test]
        public void ThePortOnTheDeskIsNoPick_AndNeitherIsTheOnlyPlace() => With(rig =>
        {
            rig.Trade.PickForQuest("stickney");
            rig.Draw();
            Assert.AreEqual(("stickney", TacSimKitState.Off), (rig.Trade.SelectedDestinationPort, rig.Act(Undock).State));
            StringAssert.DoesNotContain("Stickney", rig.Says);
            var one = rig.Frame["destinations"].AsArray().First(port => port.Str("venue") == "stickney").Clone();
            rig.Frame["destinations"] = JsonNode.NewArray();
            rig.Frame["destinations"].Add(one);
            rig.Draw();
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
            StringAssert.DoesNotContain("Stickney", rig.Says);
            CollectionAssert.IsEmpty(rig.Asked);
        });

        [Test]
        public void APassengerReadsTheLineOfTheServer_WithAndWithoutAPick() => With(rig =>
        {
            const string why = "Your +ship commands go to the Long Haul.";
            (rig.Frame["destinations"], rig.Frame["refused_text"], rig.Frame["passage"]) = (JsonNode.NewArray(), JsonNode.FromString(why), JsonNode.Null);
            rig.Draw();
            Assert.AreEqual($"At a berth\nDocked at Ceres Freeport\nDepart\n{why}", rig.Says);
            Picks(rig);
            StringAssert.Contains(why, rig.Says);
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
        });

        /// <summary>The cockpit says docked, and the answer of `port.trade` is late. The port that was just reached is no next trip, and nobody reads that its fuel is spent.</summary>
        [TestCase("under_way", @"{""status"":""under_way"",""destination"":""Stickney Yards"",""eta_real_seconds"":0}")]
        [TestCase("elsewhere", "null")]
        public void WhileThePortHasNotSaidWhereTheShipLies_ThereIsNoTrip(string berth, string voyage) => With(rig =>
        {
            Picks(rig);
            (rig.Berth, rig.Voyage) = (berth, voyage);
            rig.Asked.Clear();
            rig.Sit();
            Time.unscaledTime += TacSimHelmState.LongestDoubt + 0.1f;
            rig.Draw();
            Assert.AreEqual(TacSimHelmBoard.Berth, rig.Hud.HelmState.Board);
            Assert.AreEqual("stickney", rig.Trade.PickedTrip, "the pick is still held");
            StringAssert.EndsWith($"\nDepart\n{TacSimHelmDepart.BerthOpen}", rig.Says);
            foreach (string word in new[] { "Stickney", "Next trip", "spent", "Under way" }) StringAssert.DoesNotContain(word, rig.Says);
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
            (rig.Berth, rig.Voyage) = ("docked", "null");
            rig.Sit();
            StringAssert.Contains("Depart for Stickney Yards", rig.Says, "the port agrees");
        });

        // ---- With a trip -------------------------------------------------------------------------------------------------

        [Test]
        public void Ready_LeavesOnTheSecondPress_WithHourFuelAndDuty() => With(rig =>
        {
            rig.Passage["duty_estimate_text"] = JsonNode.FromString("120.00cr");
            Picks(rig);
            Assert.AreEqual("At a berth\nDocked at Ceres Freeport\nNext trip\nStickney Yards\n3 h 17 min (3.3 game days)\nFuel 80 of 37 t\ntakes 36 | kept for maneuvers 1 | aboard 80\nProvisions 60 of 4 crew-days\ntakes 4 | aboard 60\n" +
                "Duty about 120.00cr.\nDepart for Stickney Yards", rig.Says);
            float foot = rig.Panel.sizeDelta.y + rig.Act(Undock).Root.anchoredPosition.y;
            rig.Press(Undock);
            CollectionAssert.IsEmpty(rig.Sent);
            StringAssert.Contains("Press again to send: takes her out now, and nobody can call her back. Stickney Yards: 3 h 17 min (3.3 game days), there about 06:45 (13:45 UTC) today. " +
                "Takes 36 of 80 t of fuel and 4 of 60 crew-days of provisions. 1 t of fuel stays aboard for maneuvers. Duty about 120.00cr.", rig.Says);
            Assert.AreEqual(foot, rig.Panel.sizeDelta.y + rig.Act(Undock).Root.anchoredPosition.y, 0.01f, "the button stays where it was");
            rig.Press(Undock);
            CollectionAssert.AreEqual(new[] { "+ship/undock stickney" }, rig.Sent);
            rig.KeepsTheRules();
        });

        /// <summary>The same act as on the page, so the same line, with the hour that was picked there.</summary>
        [Test]
        public void TheLineIsThatOfThePageDeparture() => With(rig =>
        {
            Picks(rig);
            rig.Trade.Passages.Arrive = "+8h";
            rig.Hud.FollowHelm();
            rig.Press(Undock);
            rig.Press(Undock);
            CollectionAssert.AreEqual(new[] { rig.Trade.Passages.Command("+ship/undock", "stickney") }, rig.Sent);
            StringAssert.Contains("arrive=+8h", rig.Sent[0]);
        });

        /// <summary>What is waited for holds no figure that moves, so a minute does not drop it.</summary>
        [Test]
        public void TheWaitHoldsWhileTheHourMoves() => With(rig =>
        {
            Picks(rig);
            rig.Press(Undock);
            TacSimOwnTime.NowForTests = DepartureRig.Now + 120L;
            rig.Hud.FollowHelm();
            Assert.AreEqual(TacSimKitState.Armed, rig.Act(Undock).State);
            StringAssert.Contains("there about 06:47 (13:47 UTC) today", rig.Says);
        });

        [Test]
        public void Short_EachLineOfTheServerIsWhole_AndTheWayLeadsAshore() => With(rig =>
        {
            const string first = "The plan for Stickney Yards burns 36 t of reaction mass and keeps 1 t for maneuvers; the tank holds 19 t. Nothing was burned.", second = "The passage needs 4 crew-days of stores; the locker holds 2. Nothing was burned.";
            (rig.Tank, rig.Stores) = (19, 2);
            rig.Sit();
            rig.Short(19, 18, 2, $"{first}\n{second}");
            rig.Passage["arrivals"][5]["fits"] = JsonNode.FromBool(true);
            Picks(rig);
            StringAssert.Contains("Fuel 19 of 37 t · 18 t short", rig.Says);
            StringAssert.Contains(" · 2 short", rig.Says);
            StringAssert.Contains("With the fuel aboard: there about 19:35 (02:35 UTC) today, on 4 t. It takes 17 crew-days of provisions.", rig.Says);
            StringAssert.EndsWith($"Step ashore to restock\nDepart for Stickney Yards\n{first}\n{second}", rig.Says);
            Assert.AreEqual((TacSimKitState.Off, TacSimKitKind.Leads), (rig.Act(Undock).State, rig.Act(TacSimDepartureActs.AshoreId).Kind));
            Assert.Less(rig.Act(TacSimDepartureActs.AshoreId).Root.anchoredPosition.x, rig.Act(Undock).Root.anchoredPosition.x);
            rig.Press(TacSimDepartureActs.AshoreId);
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, rig.Sent);
            rig.KeepsTheRules(first, second);
        });

        [Test]
        public void ProvisionsAlone_HaveNoWordOfTheFuel() => With(rig =>
        {
            rig.Stores = 2;
            rig.Sit();
            rig.Short(80, 0, 2, "2 crew-days of provisions short.");
            rig.Passage["arrivals"][5]["fits"] = JsonNode.FromBool(true);
            Picks(rig);
            StringAssert.DoesNotContain("With the fuel aboard", rig.Says);
            StringAssert.Contains("Fuel 80 of 37 t\n", rig.Says);
            Assert.IsNotNull(rig.Act(TacSimDepartureActs.AshoreId));
        });

        /// <summary>A full tank takes no more, so a stop ashore brings nothing.</summary>
        [Test]
        public void OnAFullTank_NothingHelps_AndTooHeavy_TheHoldOpens() => With(rig =>
        {
            rig.Short(80, 17);
            Picks(rig);
            Assert.IsNull(rig.Act(TacSimDepartureActs.AshoreId));
            rig.Fits();
            rig.Blocked("The Salt Moth carries 190 t against a rated 181 t.");
            rig.Passage["payload_kg"] = JsonNode.FromLong(190_000);
            rig.Draw();
            rig.Press(TacSimDepartureActs.HoldId);
            CollectionAssert.AreEqual(new[] { TacSimShops.OpenHold }, rig.Sent);
        });

        [Test]
        public void AnHourThatIsTooSoon_HasTheServersLine_AndTheLinkToItsField() => With(rig =>
        {
            const string why = "The Salt Moth cannot be there by then.";
            Picks(rig);
            foreach (string figure in new[] { "burn_t", "crew_days", "total_ic_secs", "tank_needed_t", "stores_needed_crew_days", "can_depart" }) rig.Passage[figure] = JsonNode.Null;
            (rig.Passage["plan_blocked_text"], rig.Passage["asked"]) = (JsonNode.FromString(why), JsonNode.Parse(@"{""arrive_ic"":1,""fuel_t"":null,""is_met"":false}"));
            rig.Draw();
            Assert.AreEqual($"At a berth\nDocked at Ceres Freeport\nNext trip\nStickney Yards\nDepart for Stickney Yards\nOpen the departure\n{why}", rig.Says);
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
        });

        /// <summary>An hour that cannot be read is no order for the soonest arrival. The page says it at its field, and there is none here.</summary>
        [Test]
        public void AnHourThatCannotBeRead_LetsNoShipLeave() => With(rig =>
        {
            Picks(rig);
            rig.Hud.OpenSailing(TacSimSailingPage.Departure);
            rig.Hud.Departure.Arrivals.Pick(string.Empty);
            rig.Hud.Departure.Arrivals.Type("25:99");
            Assert.IsTrue(rig.Hud.IsNoHourTyped("stickney"));
            rig.Hud.CloseTradeTerminal();
            rig.Draw();
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
            StringAssert.EndsWith($"Open the departure\n{TacSimHudController.NoHourTyped}", rig.Says);
            StringAssert.DoesNotContain(TacSimDepartureActs.TypeAnother, rig.Says);
        });

        [Test]
        public void WhileNobodyHasAnswered_ItSaysSo() => With(rig =>
        {
            rig.IsSilent = true;
            rig.Hud.PickTripTo("stickney");
            rig.Draw();
            StringAssert.EndsWith("Depart for Stickney Yards\nThe server was asked for the passage.", rig.Says);
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
        });

        /// <summary>The older helm had the word on its button too.</summary>
        [Test]
        public void AWreckAtItsBerth_HasTheWordOnTheButton_AndGoesNowhere() => With(rig =>
        {
            Picks(rig);
            rig.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{""mode"":""docked"",""bridge"":{""seat"":""command"",""assigned"":true},""hull_pct"":0}"));
            rig.Draw();
            Assert.AreEqual((TacSimHelmBoard.Berth, rig.Hud.ShipStop, TacSimKitState.Off), (rig.Hud.HelmState.Board, rig.Act(Undock).Label, rig.Act(Undock).State), rig.Says);
            StringAssert.Contains("wrecked", rig.Hud.ShipStop);
            CollectionAssert.IsEmpty(rig.Sent);
        });

        [Test]
        public void ALandingSiteWithoutARig_SaysSoBeforeTheFlight() => With(rig =>
        {
            rig.Rigs();
            Picks(rig, "ahuna");
            StringAssert.Contains(TacSimPadRule.NoRigForSite, rig.Says);
            rig.Rigs((1, "bay"));
            StringAssert.DoesNotContain(TacSimPadRule.NoRigForSite, rig.Says);
        });

        // ---- The filed plan ------------------------------------------------------------------------------------------------

        [Test]
        public void TheDepartureOfThePlanAlone_IsNotSentFromHere() => With(rig =>
        {
            Plans(rig);
            StringAssert.Contains("Next trip\nStickney Yards\n", rig.Says);
            StringAssert.EndsWith("Depart for Stickney Yards\nOpen the plan\nNext due: order 4.", rig.Says);
            Assert.AreEqual(rig.Says.IndexOf("Next due", StringComparison.Ordinal), rig.Says.LastIndexOf("Next due", StringComparison.Ordinal), "once");
            Assert.AreEqual(TacSimKitState.Off, rig.Act(Undock).State);
            rig.OpenLink();
            CollectionAssert.AreEqual(new[] { "ui:open_plan" }, rig.Sent);
            rig.KeepsTheRules();
        });

        [Test]
        public void ADepartureOfThePlanForThisVeryPort_IsNoTrip() => With(rig =>
        {
            Plans(rig, to: "ceres");
            StringAssert.Contains(TacSimHelmDepart.NoDestination, rig.Says);
            StringAssert.DoesNotContain("Next trip", rig.Says);
        });

        [Test]
        public void AHeldPlan_SaysWhy_AndNotThatSomethingIsDue() => With(rig =>
        {
            Plans(rig, "held");
            StringAssert.EndsWith("Open the plan\nThe hold is full.", rig.Says);
            StringAssert.DoesNotContain("Next due", rig.Says);
        });

        /// <summary>After every filing from the page Departure the trip stays picked. Then the figures are those of a press now.</summary>
        [Test]
        public void ATripThatIsPickedBesideThePlan_CanGo_AndTheWaitSaysWhatStaysFiled() => With(rig =>
        {
            Plans(rig);
            Picks(rig);
            StringAssert.Contains("Next due: order 4.", rig.Says);
            Assert.AreEqual(TacSimKitState.Rest, rig.Act(Undock).State);
            StringAssert.DoesNotContain(TacSimHelmDepart.StaysFiled, rig.Says);
            rig.Press(Undock);
            StringAssert.Contains(TacSimHelmDepart.StaysFiled, rig.Says);
            rig.Press(Undock);
            CollectionAssert.AreEqual(new[] { "+ship/undock stickney" }, rig.Sent);
        });

        // ---- The quest -----------------------------------------------------------------------------------------------------

        private static JsonNode Sells() => QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1);

        private static string Lot(string good, int tonnes) => $@"{{""good"":""{good}"",""label"":""Metal concentrate"",""unit"":""t"",""qty"":{tonnes},""movable_qty"":{tonnes},""unit_mass_kg"":1000}}";

        private static void Aboard(HelmBerthRig rig, string good, int tonnes)
        {
            (rig.Cargo, rig.Items) = (tonnes, Lot(good, tonnes));
            rig.Sit();
        }

        [Test]
        public void TheFlightOfTheQuest_IsPickedByItsOwnStep_AndThenDepartHasTheDiamond() => With(rig =>
        {
            Aboard(rig, "metals", 60);
            rig.Quests(Sells());
            Assert.AreEqual("stickney", TacSimHelmBerth.QuestFlight(rig.Hud));
            StringAssert.Contains("Docked at Ceres Freeport\nSail to Stickney Yards\nDepart\n", rig.Says);
            Assert.AreEqual((TacSimKitKind.Quest, 1, TacSimKitState.Off), (rig.Act(TacSimHelmBerth.SailId).Kind, rig.QuestMarks, rig.Act(Undock).State));
            rig.Press(TacSimHelmBerth.SailId);
            CollectionAssert.IsEmpty(rig.Sent, "it picks the trip, and no more");
            Assert.AreEqual(("stickney", 1), (rig.Trade.PickedTrip, rig.QuestMarks));
            Assert.IsNull(rig.Act(TacSimHelmBerth.SailId));
            StringAssert.Contains("Depart for Stickney Yards", rig.Says);
            // `Depart` lies where the step was. A double click is no press on it.
            rig.Act(Undock).Button.onClick.Invoke();
            Assert.AreEqual(TacSimKitState.Rest, rig.Act(Undock).State);
            HelmBerthRig.Moment();
            rig.Press(Undock);
            Assert.AreEqual(TacSimKitState.Armed, rig.Act(Undock).State);
        });

        [Test]
        public void AnotherTripIsThePlayersOwn_WithoutADiamond() => With(rig =>
        {
            Aboard(rig, "metals", 60);
            rig.Quests(Sells());
            Picks(rig, "luna");
            Assert.AreEqual((0, 0, true), (rig.InThePanel, rig.InTheBar, rig.OnTheCard), "the card of the quest keeps its flight then");
            Assert.IsNull(TacSimHelmBerth.QuestFlight(rig.Hud));
        });

        [Test]
        public void TheFlightOfTheQuest_StandsInThePanelAfterAnArrivalToo_AndNotOnTheCardAsWell() => With(rig =>
        {
            (rig.Cargo, rig.Items) = (60, Lot("metals", 60));
            rig.Arrives();
            rig.Quests(Sells());
            Assert.AreEqual((TacSimHelmBoard.Arrived, "stickney"), (rig.Hud.HelmState.Board, TacSimHelmBerth.QuestFlight(rig.Hud)));
            Assert.AreEqual((1, 0, false), (rig.InThePanel, rig.InTheBar, rig.OnTheCard), rig.Says);
        });

        // ---- After an arrival ------------------------------------------------------------------------------------------------

        [Test]
        public void Arrived_SaysWhatIsAboard_AndStaysSoUntilThePlayerStepsAshore()
        {
            using var rig = new HelmBerthRig("docked", "stickney", "Stickney Yards");
            string Lot(string good, string label, int tonnes) => $@"{{""good"":""{good}"",""label"":""{label}"",""unit"":""t"",""qty"":{tonnes},""movable_qty"":{tonnes},""unit_mass_kg"":1000}}";
            (rig.Cargo, rig.Items) = (76, Lot("metals", "metal concentrate", 76));
            rig.Arrives();
            Assert.AreEqual(TacSimHelmBoard.Arrived, rig.Hud.HelmState.Board);
            Assert.AreEqual("Arrived\nDocked at Stickney Yards\nAboard\n76 t of metal concentrate\nCargo and bids", rig.Says);
            rig.Press(TacSimHelmBerth.CargoId);
            CollectionAssert.AreEqual(new[] { TacSimShops.OpenHold }, rig.Sent);
            Assert.AreEqual(TacSimHelmBoard.Arrived, rig.Hud.HelmState.Board, "the panel does not change under the press");

            rig.Items = string.Join(",", Lot("metals", "metal concentrate", 1), Lot("metal_ore", "metal ore", 2), Lot("volatiles", "water ice", 3), Lot("carbon_ore", "carbon ore", 4), Lot("industrial_parts", "yard fittings", 5));
            rig.Sit();
            StringAssert.Contains("1 t of metal concentrate, 2 t of metal ore, 3 t of water ice and 2 more\n", rig.Says);
            (rig.Cargo, rig.Items) = (0, string.Empty);
            rig.Sit();
            StringAssert.Contains(TacSimHelmBerth.EmptyHold, rig.Says);

            Picks(rig, "ahuna");
            Assert.AreEqual(TacSimHelmBoard.Berth, rig.Hud.HelmState.Board);
            StringAssert.StartsWith("Arrived\nDocked at Stickney Yards\nNext trip\n", rig.Says);
            rig.Hud.PickTripTo(null);
            rig.Trade.ClearRecentArrival();
            rig.Draw();
            StringAssert.StartsWith("At a berth\n", rig.Says);
        }

        [Test]
        public void AHoldThatNobodyHasTold_IsNotEmpty()
        {
            using var rig = new HelmBerthRig("docked", "stickney", "Stickney Yards") { KnowsHold = false };
            rig.Arrives();
            StringAssert.DoesNotContain("Aboard", rig.Says);
            StringAssert.DoesNotContain("empty", rig.Says);
            // It has a load, and nobody has said of what.
            (rig.KnowsHold, rig.Cargo) = (true, 5);
            rig.Sit();
            StringAssert.DoesNotContain("empty", rig.Says);
        }

        // ---- A lost connection, and the width ----------------------------------------------------------------------------------

        [TestCase(1600f, false)]
        [TestCase(1600f, true)]
        [TestCase(2560f, false)]
        public void EverythingStandsWithinThePanel(float screen, bool hasPanel) => With(rig =>
        {
            rig.Hud.GetComponentsInChildren<UnityEngine.RectTransform>(true).Single(one => one.name == "GameplayHud").sizeDelta = new UnityEngine.Vector2(screen, 900f);
            if (hasPanel) rig.Hud.QuestionPanel.Show(() => new TacSimPanelPage { Key = "a", Head = new TacSimPanelHead { Title = "A question" } });
            (rig.Tank, rig.Stores) = (19, 2);
            rig.Sit();
            rig.Short(19, 18, 2, "The plan for Stickney Yards burns 36 t of reaction mass and keeps 1 t for maneuvers; the tank holds 19 t. Buy 18 t of reaction mass. Nothing was burned.\nThe passage to Stickney Yards needs 4 crew-days of stores; the locker holds 2.");
            Picks(rig);
            float wide = rig.Panel.sizeDelta.x, high = rig.Panel.sizeDelta.y;
            foreach (var button in new[] { rig.Act(TacSimDepartureActs.AshoreId), rig.Act(Undock) })
            {
                Assert.LessOrEqual(button.Root.anchoredPosition.x + button.Root.sizeDelta.x, wide - 18f + 0.5f, button.Says);
                Assert.Less(-button.Root.anchoredPosition.y + button.Height, high);
            }
            Assert.Less(rig.Hud.Helm.Top, 900f - 124f);
        });
    }
}
