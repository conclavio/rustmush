using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The trip that somebody picked, and the supplies for it.</summary>
    [TestFixture]
    internal sealed class TacSimTradeTripTests
    {
        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage { Listings = $"{TradeCallStage.Ask(65, "propellant", 40)},{TradeCallStage.Ask(66, "provisions", 10)}", Tank = 0, Stores = 0 };
            PassageFeed.Need("stickney", 40, 10);
            PassageFeed.Need("luna", 60, 6);
            check(stage);
        }

        private static string QuestTo(string port, string title = "A run") => TradeCallStage.Quest(TradeCallStage.Step("trade", "metals", 60, $@"""origin"":""ceres"",""destination"":""{port}""", @"{""have"":0,""need"":60,""stage"":""sell""}").Replace(@"""instructions"":""""", $@"""instructions"":""+ship/plan {port}"""), title: title);

        [Test]
        public void NobodyHasPickedATripAtTheStart_SoNothingIsOffered() => With(stage =>
        {
            stage.Feed();
            stage.Open();
            Assert.AreEqual(("", (TacSimTradeTrip)null), (stage.Trade.SelectedDestinationPort, TacSimTradeTrip.Of(stage.Hud)));
            Assert.IsFalse(stage.Hud.IsExchangeRouteTopUpVisible);
            // Nor is the desk on a port by itself.
            stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
            Assert.AreEqual(("", (TacSimTradeTrip)null), (stage.Trade.SelectedDestinationPort, TacSimTradeTrip.Of(stage.Hud)));
        });

        [Test]
        public void ThePickOfThePlayerGoesFirst_AndThenThePortOfTheQuest() => With(stage =>
        {
            stage.Feed();
            stage.Quests(QuestTo("stickney"));
            stage.Open();
            Assert.AreEqual(("stickney", "Stickney Yards"), (TacSimTradeTrip.Of(stage.Hud).Port, TacSimTradeTrip.Of(stage.Hud).Name));
            stage.Trade.PickTrip("Aitken Highport");
            stage.Hud.RefreshTradeTerminal();
            Assert.AreEqual(("luna", "Aitken Highport"), (TacSimTradeTrip.Of(stage.Hud).Port, TacSimTradeTrip.Of(stage.Hud).Name));
            // The sailing desk stays on it, though the quest goes elsewhere.
            stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
            Assert.AreEqual("luna", stage.Trade.SelectedDestinationPort);

            // The quest names another port than before, so the pick was for something else.
            stage.Quests(QuestTo("titan"));
            Assert.AreEqual(((string)null, "titan"), (stage.Trade.PickedTrip, TacSimTradeTrip.Of(stage.Hud).Port));
        });

        [Test]
        public void APickBesideAQuestThatChangedWhileTheWindowWasClosedStays() => With(stage =>
        {
            stage.Feed();
            stage.Quests(QuestTo("stickney"));
            stage.Feed();
            stage.Quests(QuestTo("titan"));
            stage.Trade.PickTrip("luna");
            stage.Open();
            Assert.AreEqual("luna", TacSimTradeTrip.Of(stage.Hud).Port);
        });

        [Test]
        public void ThePickIsOverAtItsPort_AndWithTheCharacter() => With(stage =>
        {
            stage.Feed();
            stage.Trade.PickTrip("stickney");
            stage.Hud.RefreshTradeTerminal();
            Assert.AreEqual("stickney", stage.Trade.PickedTrip);
            (stage.Venue, stage.ShipPort, stage.State) = (null, null, "under_way");
            stage.Feed();
            Assert.AreEqual("stickney", stage.Trade.PickedTrip, "on the way");
            (stage.Venue, stage.ShipPort, stage.State) = ("stickney", "stickney_port", "docked");
            stage.Feed();
            Assert.IsNull(stage.Trade.PickedTrip);
            // The port here is never a trip, also when a quest names it.
            stage.Quests(QuestTo("stickney"));
            Assert.IsNull(TacSimTradeTrip.Of(stage.Hud));

            stage.Trade.PickTrip("luna");
            stage.Trade.ResetSessionState();
            Assert.IsNull(stage.Trade.PickedTrip);
        });

        private static readonly (string Way, Action<ScreenStage> Press)[] Picks =
        {
            ("the list of places on the departure", stage =>
            {
                stage.Hud.OpenSailing(TacSimSailingPage.Departure);
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.Departure.OpenPlaces();
                stage.PressNamed($"{TacSimDepartureView.PlacesName}_isidis");
            }),
            ("a port in the trade views", stage => stage.Hud.PlanTripTo("isidis")),
            ("the chart", stage => Raise(stage.Hud.SolarMap, "OnOpenSailingPlanRequested")),
            ("the ground chart", stage => Raise(stage.Hud.GroundChart, "OnOpenSailingPlanRequested")),
            ("the cargo window", stage => Raise(stage.Hud.InventoryModal, "OnPlotCourseRequested")),
            ("Top up supplies", stage => stage.Game.ExecutePlayerCommand(TacSimShops.TopUpFor("isidis"))),
        };

        private static void Raise(object window, string name) =>
            ((Action<string>)window.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window)).Invoke("isidis");

        private static IEnumerable<string> PickNames => Picks.Select(pick => pick.Way);

        [TestCaseSource(nameof(PickNames))]
        public void EachWayThatNamesAPortPicksIt(string way)
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "main-log"));
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsNull(stage.Hud.Trade.PickedTrip);
            Picks.First(pick => pick.Way == way).Press(stage);
            Assert.AreEqual(("isidis", "isidis"), (stage.Hud.Trade.PickedTrip, stage.Hud.Trade.SelectedDestinationPort));
        }

        [Test]
        public void AShipThatIsClearedToLeaveTakesNoSupplies() => With(stage =>
        {
            stage.Feed();
            stage.Trade.PickTrip("stickney");
            Assert.IsNotNull(TacSimTradeTrip.Of(stage.Hud).TopUp);
            stage.Voyage = @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}";
            stage.Feed();
            Assert.AreEqual(("stickney", (TacSimAct)null), (TacSimTradeTrip.Of(stage.Hud).Port, TacSimTradeTrip.Of(stage.Hud).TopUp));
        });

        // ---- The supplies -------------------------------------------------------------------------------------

        [Test]
        public void OneActBuysBothOnTheSecondPress_AndSaysWhatItBuys() => With(stage =>
        {
            stage.Feed();
            stage.Trade.PickTrip("stickney");
            stage.Open();
            var trip = TacSimTradeTrip.Of(stage.Hud);
            string price = TacSimKitWords.Credits(trip.CostMinor);
            Assert.AreEqual((trip.FuelMissing * 4_000L + 10 * 1_000L, 10), (trip.CostMinor, trip.StoresMissing));
            Assert.AreEqual(("Top up for Stickney Yards", price, $"buys {trip.FuelMissing} t of reaction mass and 10 crew-days of provisions for {price}"), (trip.TopUp.Label, trip.TopUp.Price, trip.TopUp.Names));
            CollectionAssert.AreEqual(new[] { $"+market/buy #65={trip.FuelMissing} go max={trip.FuelMissing * 4_000}", "+market/buy #66=10 go max=10000" }, trip.TopUp.Command.Split('\n'));

            Assert.IsTrue(stage.Hud.TriggerExchangeRouteTopUpAll());
            CollectionAssert.IsEmpty(stage.Sent, "the first press asks");
            Assert.AreEqual($"Confirm {price}", stage.Hud.ExchangeRouteTopUpAllLabelSnapshot);
            Assert.IsTrue(stage.Hud.TriggerExchangeRouteTopUpAll());
            Assert.IsTrue(stage.Hud.BatchQueue.Goes(trip.TopUp.Command));

            // The fuel is aboard, and the stores are still on their way: it is Sent until the second purchase is over.
            stage.Tank = trip.FuelMissing;
            stage.Feed();
            var rest = TacSimTradeTrip.Of(stage.Hud).TopUp;
            Assert.AreEqual((0, true, "+market/buy #66=10 go max=10000"), (TacSimTradeTrip.Of(stage.Hud).FuelMissing, rest.IsOut, rest.Command));
            Assert.IsFalse(stage.Hud.TriggerExchangeRouteTopUpAll(), "nothing goes twice");
            stage.Stores = 10;
            stage.Feed();
            Assert.IsNull(TacSimTradeTrip.Of(stage.Hud).TopUp, "nothing is missing");
        });

        [Test]
        public void WhenTheMoneyCoversOneAlone_ItBuysThatAndSaysSo() => With(stage =>
        {
            (stage.Stores, stage.Credits) = (0, 4_000);
            stage.Tank = 80;
            stage.Feed();
            stage.Trade.PickTrip("stickney");
            stage.Open();
            Assert.AreEqual(("Stores for Stickney Yards", "40 cr"), (TacSimTradeTrip.Of(stage.Hud).TopUp.Label, TacSimTradeTrip.Of(stage.Hud).TopUp.Price));
            Assert.AreEqual(10_000L, TacSimTradeTrip.Of(stage.Hud).CostMinor, "what all of it costs, also when the money does not reach");

            (stage.Tank, stage.Credits) = (0, 20_000);
            stage.Feed();
            var both = TacSimTradeTrip.Of(stage.Hud);
            Assert.AreEqual(("Fuel for Stickney Yards", "200 cr"), (both.TopUp.Label, both.TopUp.Price));
            StringAssert.StartsWith("buys 5 t of reaction mass for", both.TopUp.Names);

            // Not one unit of it: the button says how much is short, and does nothing.
            stage.Credits = 500;
            stage.Feed();
            var none = TacSimTradeTrip.Of(stage.Hud).TopUp;
            Assert.AreEqual((false, "Top up for Stickney Yards", TacSimKitWords.Credits(both.CostMinor), stage.Trade.ShortText(both.CostMinor) + "."), (none.IsOn, none.Label, none.Price, none.Reason));
            Assert.IsFalse(stage.Hud.TriggerExchangeRouteTopUpAll());
        });

        [Test]
        public void SuppliesGoIntoTheShipThatLiesHere_AndIntoNoOther() => With(stage =>
        {
            stage.ShipPort = "stickney_port";
            stage.Feed();
            stage.Trade.PickTrip("luna");
            stage.Open();
            var trip = TacSimTradeTrip.Of(stage.Hud);
            Assert.AreEqual((0L, (TacSimAct)null), (trip.CostMinor, trip.TopUp), "what is bought here goes to the locker");
            stage.HasShip = false;
            stage.Feed();
            stage.Trade.PickTrip("luna");
            Assert.IsNull(TacSimTradeTrip.Of(stage.Hud).TopUp);
        });

        [Test]
        public void NothingIsOfferedWithoutFigures_WhileAnotherRunGoes_OrBeforeARefit() => With(stage =>
        {
            stage.Feed();
            stage.Trade.PickTrip("stickney");
            stage.Open();
            Assert.IsNotNull(TacSimTradeTrip.Of(stage.Hud).TopUp.Command);
            stage.Hud.BatchQueue.Enqueue(new[] { "+market/buy #1=1 go max=1", "+market/buy #2=1 go max=1" }, _ => { });
            var act = TacSimTradeTrip.Of(stage.Hud).TopUp;
            Assert.AreEqual((false, false), (act.IsOn, act.IsOut), "another run goes");
            stage.Hud.BatchQueue.Stop(null);

            stage.Quests(TradeCallStage.Quest(TradeCallStage.Refit));
            Assert.IsNull(TacSimTradeTrip.Of(stage.Hud).TopUp, "the yard wants an empty ship");
            stage.Quests();
            Assert.IsNotNull(TacSimTradeTrip.Of(stage.Hud).TopUp);

            // Only the fuel is for sale here, so nobody can say what all of it costs.
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Feed();
            Assert.AreEqual((0L, "Fuel for Stickney Yards"), (TacSimTradeTrip.Of(stage.Hud).CostMinor, TacSimTradeTrip.Of(stage.Hud).TopUp.Label));
            PassageFeed.Refuse("stickney", "No route.");
            stage.Feed();
            Assert.IsNull(TacSimTradeTrip.Of(stage.Hud).TopUp);
        });
    }
}
