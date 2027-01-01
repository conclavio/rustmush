using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The band of the quest over the pages of the sailing plan: the words of the Exchange, and the acts that lead somewhere from here.</summary>
    [TestFixture]
    internal sealed class TacSimSailingCallTests
    {
        private const string AtCeres = @"""market"":""ceres""", Run = @"""origin"":""ceres"",""destination"":""stickney""";

        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            check(stage);
        }

        private static void HasQuest(TradeCallStage stage, params string[] steps) => stage.Quests(TradeCallStage.Quest(string.Join(",", steps)));
        private static TacSimSailingCall Band(TradeCallStage stage) => stage.Hud.SailingCall;
        private static void Open(TradeCallStage stage, TacSimSailingPage page, string port = null)
        {
            stage.Hud.OpenSailing(page, port);
            Time.unscaledTime += 0.6f;
        }

        private const string GoToStickney = @"{""id"":""sail"",""title"":""Go to Stickney Yards"",""instructions"":""+ship/plan stickney"",""checked"":false,""live_ready"":false}";

        [Test]
        public void WithoutAQuestThereIsNoBand_AndThePageHasTheRoom() => With(stage =>
        {
            stage.Feed();
            Open(stage, TacSimSailingPage.Runs);
            Assert.AreEqual(((TacSimTradeCall)null, 617f, false), (Band(stage).Call, stage.Hud.Sailing.Size.y, stage.Hud.IsSailingQuestBannerVisible));
        });

        /// <summary>The same case and words as over the Exchange. The lot can be set only there, and from aboard the way leads ashore first.</summary>
        [Test]
        public void GoodsThatAreForSaleHere_LeadToTheBoard() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Feed();
            HasQuest(stage, TradeCallStage.Step("market_purchase", "propellant", 5, AtCeres, @"{""have"":2,""need"":5}"));
            foreach (var page in new[] { TacSimSailingPage.Runs, TacSimSailingPage.Departure, TacSimSailingPage.Plan })
            {
                Open(stage, page);
                Assert.AreEqual($"{TradeCallStage.Title} · buy 3 t of reaction mass · 2 of 5 t bought\nOpen the Exchange", Band(stage).Words, page.ToString());
                Assert.AreEqual(563f, stage.Hud.Sailing.Size.y);
            }
            Band(stage).Button.Button.onClick.Invoke();
            Assert.AreEqual((TradeTerminalTab.Exchange, TacSimTradeView.ForSale), (stage.Hud.ActiveTradeTab, stage.Hud.Exchange.View));

            (stage.Venue, stage.Aboard, stage.Listings) = (null, "ceres", string.Empty);
            stage.Feed();
            stage.Trade.StandAboard("#200", docked: true, settledPad: false, port: "ceres");
            Open(stage, TacSimSailingPage.Plan);
            Assert.AreEqual("Step ashore", Band(stage).Button.Label);
            Band(stage).Button.Button.onClick.Invoke();
            Assert.AreEqual(("+ship/leave", false), (stage.Sent.Last(), stage.Hud.IsTradePanelOpen));
        });

        [Test]
        public void ALoadForAnotherPort_IsSailedThere_AndWhereThatIsPickedTheShipLeaves() => With(stage =>
        {
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60), 60);
            stage.Feed();
            HasQuest(stage, TradeCallStage.Step("trade", "metals", 60, Run, @"{""have"":0,""pending"":0,""need"":60}"));
            Open(stage, TacSimSailingPage.Runs);
            Assert.AreEqual("Sail to Stickney Yards", Band(stage).Button.Label);
            stage.Hud.PickTripTo("luna");
            Time.unscaledTime += 0.6f;
            Band(stage).Button.Button.onClick.Invoke();
            Assert.AreEqual((TacSimSailingPage.Departure, "stickney"), (stage.Hud.Sailing.Page, stage.Trade.PickedTrip));
            Assert.AreEqual(string.Empty, Band(stage).Button.Label, "the port is picked already");
            Assert.AreEqual((TacSimKitKind.Quest, true), (stage.Hud.Departure.Card.Card.ButtonOf(TacSimDepartureActs.UndockId).Kind, stage.Hud.IsSailingUndockInteractable), "the one amber act");

            stage.Hud.PickTripTo("luna");
            Assert.AreEqual(("Sail to Stickney Yards", TacSimKitKind.Normal), (Band(stage).Button.Label, stage.Hud.Departure.Card.Card.ButtonOf(TacSimDepartureActs.UndockId).Kind));
        });

        /// <summary>A quest can want something else before its flight. Then its act is the amber one, also on the page of that flight.</summary>
        [Test]
        public void WhileTheQuestAsksForSomethingElse_TheFlightIsNotAmber() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "metals", 40);
            stage.Feed();
            HasQuest(stage, TradeCallStage.Step("trade", "metals", 60, Run, @"{""have"":0,""pending"":0,""need"":60}"));
            Open(stage, TacSimSailingPage.Departure, "stickney");
            Assert.AreEqual("Open the Exchange", Band(stage).Button.Label);
            Assert.AreEqual(TacSimKitKind.Normal, stage.Hud.Departure.Card.Card.ButtonOf(TacSimDepartureActs.UndockId).Kind);
        });

        [Test]
        public void AQuestThatOnlyGoesOnSomewhere_NamesThePort() => With(stage =>
        {
            stage.Feed();
            HasQuest(stage, GoToStickney);
            Open(stage, TacSimSailingPage.Plan);
            Assert.AreEqual((TacSimTradeCallCase.GoesOn, $"{TradeCallStage.Title} · the quest goes on at Stickney Yards\nSail to Stickney Yards"), (Band(stage).Call.Case, Band(stage).Words));
            Assert.IsNull(TacSimTradeCall.Of(stage.Hud, TacSimTradeView.ForSale), "the Exchange says nothing of it");
            Open(stage, TacSimSailingPage.Departure, "stickney");
            Assert.AreEqual((true, string.Empty), (Band(stage).Call.IsTheFlight, Band(stage).Button.Label));
        });

        [Test]
        public void ARigThatIsOut_ComesHomeFirst() => With(stage =>
        {
            stage.Feed();
            stage.Hud.QuestJournal.ObserveRigStatus(JsonNode.Parse(@"{""rig"":{""slot"":1,""state"":""out""}}"));
            stage.Quests(TradeCallStage.Quest(@"{""id"":""mine_carbon_ore"",""title"":""Mine 1t carbon_ore"",""checked"":true,""live_ready"":true},
                {""id"":""return_exchange"",""title"":""Return to Ceres Freeport"",""instructions"":""+ship/plan ceres"",""room_entry"":""room.c07_exchange"",""checked"":false,""live_ready"":false}", key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"));
            Open(stage, TacSimSailingPage.Departure);
            Assert.AreEqual(TacSimTradeCallCase.RecoverRig, Band(stage).Call.Case);
            Band(stage).Button.Button.onClick.Invoke();
            Assert.AreEqual(("+tv/1 recover go", false), (stage.Sent.Last(), stage.Hud.IsTradePanelOpen));
            TacSimRecoverRig.Slot = null;
        });

        [Test]
        public void AQuestThatIsDoneHere_IsTurnedIn() => With(stage =>
        {
            stage.Feed();
            stage.Quests(TradeCallStage.Quest(TradeCallStage.Done, @",""ready_to_finish"":true,""turn_in_here"":true,""can_finish_now"":true,""finish_cmd"":""+quest/finish #9=a/quest.sample"",""turn_in_name"":""Ilse"""));
            Open(stage, TacSimSailingPage.Runs);
            Assert.AreEqual((TacSimTradeCallCase.TurnIn, "Turn in"), (Band(stage).Call.Case, Band(stage).Button.Label));
            Band(stage).Button.Button.onClick.Invoke();
            Assert.IsTrue(stage.Hud.QuestJournal.IsQuestDialogOpen);
        });
    }
}
