using System;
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
    /// <summary>The page Departure of a ship under way, of one that stopped, and of one that is cleared (boards B4 and B5), on a recorded server.</summary>
    [TestFixture]
    internal sealed class TacSimFlightPageTests
    {
        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var go in picture.Go)
            {
                go(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        private static Transform Named(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<Transform>(true).First(one => one.name == name);

        [TestCase(-1L, "arrival time unknown")]
        [TestCase(0L, "due now")]
        [TestCase(1L, "0:01")]
        [TestCase(492L, "8:12")]
        [TestCase(2_000L, "33:20")]
        [TestCase(3_600L, "1 h 00 min")]
        [TestCase(14_400L, "4 h 00 min")]
        [TestCase(86_399L, "23 h 59 min")]
        [TestCase(100_800L, "1 d 4 h")]
        public void TheTimeLeft(long seconds, string says) => Assert.AreEqual(says, TacSimFlightPage.TimeLeft(seconds));

        [Test]
        public void TwoLegsWithACoast() => With("sailing-legs", stage =>
        {
            string says = stage.Hud.Departure.Words;
            StringAssert.StartsWith("Time left\n4 h 00 min\nthere ", says);
            StringAssert.Contains("\nThe drive\nCoast, brakes in 3 h 03 min\nThe flight\nLeg 1 to Kirkwood passed\nLeg 2 to Stickney Yards arrives in 4 h 00 min\nThis trip takes 31 t of fuel and 8 crew-days of provisions.\n", says);
            var bar = stage.Hud.Departure.Flight.Bar;
            Assert.AreEqual(6, TacSimKitFlightBar.LegsOf(stage.Hud.Trade.VoyageFlight.Parts).Count == 2 ? stage.Hud.Trade.VoyageFlight.Parts.Count : 0);
            Assert.AreEqual((new Vector2(431f, -54f), 612f), (bar.Root.anchoredPosition, bar.Root.sizeDelta.x));
            var card = (RectTransform)Named(stage, TacSimFlightPage.CardName);
            Assert.AreEqual(new Vector2(1066f, 252f), card.sizeDelta);
            // It hangs from the upper left corner of the page, and the orders begin under it.
            Assert.AreEqual((Vector2.up, Vector2.up, Vector2.up, Vector2.zero), (card.anchorMin, card.anchorMax, card.pivot, card.anchoredPosition));

            // The orders for the port ahead: each waits for the one before it, and none has an act.
            StringAssert.Contains("\n1 | buy structural alloy stock, 2 t, not over 500.00cr/t | at Stickney Yards · waits until the ship docks | next\n", says);
            StringAssert.Contains(" · waits for order 2, and for its hour of departure | pending", says);
            StringAssert.Contains(TacSimFlightPage.ForThePort, says);
            StringAssert.Contains("Next due: order 1 on the docking.", says);
            CollectionAssert.IsEmpty(Named(stage, TacSimFlightPage.OrdersName).GetComponentsInChildren<TacSimKitTouch>().Where(touch => touch.On?.Id != null));
            foreach (string word in new[] { " she ", " her ", "spent", "called back", "pressed" }) StringAssert.DoesNotContain(word, says);
            Assert.IsFalse(Named(stage, TacSimSailingDesk.AgainName).gameObject.activeInHierarchy, "a passage is planned at a berth");

            Named(stage, TacSimPagePen.LinkName).GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Plan, stage.Hud.Sailing.Page);
        });

        [Test]
        public void AFlightWithoutACoast() => With("sailing-under-way", stage =>
        {
            StringAssert.Contains("\nThe drive\nBurn, turns in ", stage.Hud.Departure.Words);
            Assert.AreEqual("Burn | Brake", stage.Hud.Departure.Flight.Bar.Shown);
        });

        /// <summary>Nobody knows what the drive does, and the server did not say what the trip takes: neither has a line, and no figure is made up.</summary>
        [Test]
        public void WhatNobodyHasSaidIsNotThere() => With("sailing-legs", stage =>
        {
            stage.Server.Frames["port.trade"]["ship"]["voyage"]["phases"] = JsonNode.Null;
            stage.Server.Frames["port.trade"]["ship"]["voyage"]["eta_real_seconds"] = JsonNode.Null;
            stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["voyage"]["departed"] = JsonNode.Null;
            stage.Server.Change("port.trade/ship", "port.fleet/hulls");
            stage.Pass(ScreenStage.SettleMs);
            string says = stage.Hud.Departure.Words;
            StringAssert.StartsWith("Time left\narrival time unknown\nThe flight\n", says);
            // In the letters of the time it would be wider than its side of the card.
            Assert.AreEqual(22, Named(stage, TacSimFlightPage.CardName).GetComponentsInChildren<Text>().First(text => text.text == TacSimFlightPage.UnknownTime).fontSize);
            StringAssert.DoesNotContain("The drive", says);
            StringAssert.DoesNotContain("This trip takes", says);
            Assert.AreEqual((string.Empty, 14f), (stage.Hud.Departure.Flight.Bar.Shown, stage.Hud.Departure.Flight.Bar.Root.sizeDelta.y));
        });

        [Test]
        public void AShipThatStoppedGoesNoFurther() => With("sailing-stopped", stage =>
        {
            StringAssert.StartsWith("The passage stopped: carrier hull disabled into an open-epoch derelict\nThe ship goes no further until it is towed in or staff place it.\nThe flight\nLeg 1 to Kirkwood passed\nLeg 2 to Stickney Yards not reached\n",
                stage.Hud.Departure.Words);
            StringAssert.DoesNotContain("This trip takes", stage.Hud.Departure.Words);
            StringAssert.DoesNotContain(TacSimFlightPage.ForThePort, stage.Hud.Departure.Words, "it has no port ahead");
            StringAssert.Contains(TacSimFlightPage.OpenThePlan, stage.Hud.Departure.Words);
            var bar = stage.Hud.Departure.Flight.Bar.Root;
            Assert.IsFalse(bar.GetComponentsInChildren<Image>(true).First(image => image.name == TacSimKitFlightBar.MarkName).gameObject.activeSelf);
            // The leg that it has behind it is light, and the one that it did not reach is dark.
            CollectionAssert.AreEqual(new[] { TacSimKitFlightBar.OverName + "0", TacSimKitFlightBar.AheadName + "1" },
                bar.GetComponentsInChildren<Image>().Select(image => image.name).Where(name => name.StartsWith(TacSimKitFlightBar.OverName) || name.StartsWith(TacSimKitFlightBar.AheadName)));
        });

        [TestCase(true)]
        [TestCase(false)]
        public void AClearedShip_HasNothingToPress(bool isHeld) => With("sailing-cleared", stage =>
        {
            if (!isHeld)
            {
                stage.Server.Frames["port.fleet"]["hulls"]["rows"].AsArray().First(row => row.Bool("is_commanded"))["voyage"]["pending"]["held_text"] = JsonNode.Null;
                stage.Server.Change("port.fleet/hulls");
                stage.Pass(ScreenStage.SettleMs);
            }
            var card = stage.Hud.Departure.Card;
            StringAssert.Contains("Stickney Yards", card.Shown);
            StringAssert.EndsWith($"\nClear and undock\n{(isHeld ? "The Salt Moth's clearance for Stickney Yards is held: the passage cannot begin yet. Staff have been told." : "Cleared for Stickney Yards, held")}", card.Shown);
            Assert.IsFalse(stage.Hud.IsSailingUndockInteractable);
            Assert.IsFalse(Named(stage, TacSimFlightPage.CardName).gameObject.activeSelf, "nobody knows its hours yet");
        });

        /// <summary>The page Departure and the page Filed plan name the same state in the same words, also where an order goes on only after a press.</summary>
        [Test]
        public void AnOrderWaitsForTheSameOnBothPages() => With("sailing-legs", stage =>
        {
            void Is(JsonNode plan, string reason, params string[] waits)
            {
                stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["orders_plan"] = plan;
                stage.Server.Change("port.fleet/hulls");
                foreach (var page in new[] { TacSimSailingPage.Departure, TacSimSailingPage.Plan })
                {
                    stage.Hud.Sailing.Show(page);
                    stage.Pass(ScreenStage.SettleMs);
                    string says = stage.Hud.Sailing.Words;
                    foreach (string wait in waits) StringAssert.Contains($" · {wait}", says, page.ToString());
                    if (reason != null) StringAssert.Contains(reason, says, page.ToString());
                }
            }
            JsonNode Waiting(string on)
            {
                var plan = HullsFeed.Plan("running", 0, HullsFeed.Step(1, "stop", HullsFeed.Stop, "stickney"), HullsFeed.Step(2, "sell metal concentrate, all", HullsFeed.Sell("metals"), "stickney"));
                (plan["next_due"]["state"], plan["next_due"]["waits_for"]) = (JsonNode.FromString("waiting"), JsonNode.FromString(on));
                return plan;
            }
            Is(Waiting("docking"), null, "waits until the ship docks", "waits for Resume after the stop");
            Is(Waiting("parking"), null, "waits until the rigs are parked");
            var tries = Waiting("docking");
            tries["hold"]["retry"] = JsonNode.FromBool(true);
            Is(tries, "The hold is full.", "tries again by itself");
            Is(HullsFeed.Plan("held", 0, HullsFeed.Step(1, "buy reaction mass, fill", HullsFeed.Buy("propellant", 5), "stickney", "held")), "The hold is full.", "held");
        });
    }
}
