using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A pilot with a full hold: what the quest says over the board, and what it sets.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private string Band => _coord.Hud.ExchangeQuestBannerText;
        private TacSimAct BandAct => TacSimTradeCall.Of(_coord.Hud, _coord.Hud.Exchange.View)?.Act;

        [Test]
        public void TheQuestSetsWhatFits()
        {
            OpenFullHold();
            WantsMetals();
            Assert.AreEqual("Show what is aboard", BandAct.Label);
            Assert.IsFalse(_coord.Hud.ApplyQuestTradeQuantity());

            // The ore is sold. The rest of the quest fits, and the money reaches.
            Loads(86, Metals(35));
            Assert.AreEqual("Set the lot to 25", BandAct.Label);

            // A part of it fits.
            Loads(50, Metals(35));
            Assert.AreEqual("Set the lot to 15", BandAct.Label);
            Assert.IsTrue(_coord.Hud.ApplyQuestTradeQuantity());
            Assert.AreEqual(15, Trade.SelectedTradeQuantity);
        }

        [Test]
        public void TheQuestSaysWhatIsInTheWay_OnTheCardAndOnTheBoard()
        {
            const string full = "No room: 25 t more to buy, 0 t free. Sell 51 t of metal ore here first (70.00cr/t).";
            OpenFullHold();
            WantsMetals();
            StringAssert.Contains($"Next {full}", Journal.TrackerDetailSnapshot);
            StringAssert.EndsWith("\n" + full, Band);

            // Nothing sells here.
            Loads(86, Ore(51, "null"), Metals(35));
            StringAssert.Contains("No room: 25 t more to buy, 0 t free.", Journal.TrackerDetailSnapshot);
            StringAssert.DoesNotContain("here first", Journal.TrackerDetailSnapshot);

            // The row with the most tonnes is named, and no more of it than the bid takes.
            Loads(86, FullHoldFeed.Lot("ice_ore", "ice ore, run-of-mine", 20, "mined", FullHoldFeed.OreBid), Ore(31, FullHoldFeed.OreBid.Replace("240", "30")), Metals(35));
            StringAssert.Contains("Sell 30 t of metal ore here first", Journal.TrackerDetailSnapshot);

            HasMoney(400_000);
            Loads(86, Metals(35));
            StringAssert.Contains("Short 1,000 cr: 25 t more to buy.", Journal.TrackerDetailSnapshot);
            StringAssert.Contains("Short 1,000 cr: 25 t more to buy.", Band);
            Loads(40, Metals(35));
            StringAssert.Contains("No room: 25 t more to buy, 5 t free. Short 1,000 cr.", Journal.TrackerDetailSnapshot);

            HasMoney(523_051);
            Loads(86, Metals(35));
            StringAssert.Contains("Next Buy 60 tonnes of metals at Ceres Exchange Hall", Journal.TrackerDetailSnapshot);
            StringAssert.Contains("Metals Down the Corridor", Band);
        }

        [TestCase(60)]
        [TestCase(86)]
        public void WithAllOfTheQuestsGoodsAboardThereIsNoQuantityToSet(int aboard)
        {
            OpenFullHold();
            WantsMetals();
            Loads(86, Metals(aboard));
            Assert.AreNotEqual("call:lot", BandAct?.Id);
            Assert.IsFalse(_coord.Hud.ApplyQuestTradeQuantity());
            Loads(86, Metals(59));
            StringAssert.Contains("buy 1 t of metal concentrate · 59 of 60 t aboard", Band);
            _coord.Hud.Exchange.SetLot(5);
            Assert.AreEqual("Set the lot to 1", BandAct.Label);
            _coord.Hud.Exchange.SetLot(1);
            Assert.IsNull(BandAct, "there is nothing more to set");
        }

        [Test]
        public void AFullShipAtAnotherPortIsNotInTheWayOfTheQuest()
        {
            OpenFullHold();
            WantsMetals();
            StringAssert.Contains("No room", Journal.TrackerDetailSnapshot);
            TradeFrame["ship"]["port"] = JsonNode.FromString("stickney_yards");
            TradeFrame["locker"]["open"] = JsonNode.FromBool(false);
            _server.Change("port.trade/ship");
            _server.Change("port.trade/locker");
            Follow();
            StringAssert.DoesNotContain("No room", Journal.TrackerDetailSnapshot);
            StringAssert.DoesNotContain("No room", Band);
            Assert.AreEqual("Set the lot to 25", BandAct.Label);
        }

        [Test]
        public void TheBandSetsWhatIsMissing_AndWithoutAQuestThereIsNone()
        {
            OpenFullHold();
            Loads(86, Metals(35));
            Assert.AreEqual((string.Empty, false), (Band, _coord.Hud.IsExchangeQuestBannerVisible));
            WantsMetals();
            // What is missing of the 60, and not all of them again.
            _coord.Hud.SelectCustomTradeQuantity(60);
            Time.unscaledTime += 0.6f;
            Card(TacSimTradeCallView.ActName).GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual((25, "Buy 25 5,000 cr"), (Trade.SelectedTradeQuantity, BuyMetals.Says));
        }

        [Test]
        public void GoodsAboardNeverLookLikeAStepThatIsDone()
        {
            OpenFullHold();
            WantsMetals();
            Loads(86, Metals(76));
            Assert.IsTrue(Journal.ShownCard.Steps.All(step => step.State == TacSimStepState.Next || step.State == TacSimStepState.Open), "of two steps none is done");
            Assert.AreEqual((2, false), (Journal.ShownCard.Steps.Count, Journal.ShownCard.IsShipShort));
            // Nor do the lines about the ship, and what the board says of it.
            StringAssert.Contains("Metals 76 t aboard, the purchase is not recorded yet", Journal.TrackerDetailSnapshot);
            StringAssert.DoesNotContain("✓", Journal.TrackerDetailSnapshot);
            Journal.TryGetQuestPreflightReadinessSummary(Journal.GetTrackedActiveQuest(), out string sailing, out _);
            StringAssert.DoesNotContain("✓", sailing);
            StringAssert.DoesNotContain("CARGO MISSING", sailing);
            StringAssert.Contains("60 t of metal concentrate aboard for Stickney Yards, the purchase is not recorded yet. Do not sell it here.", Band);

            Journal.OpenQuestDialogByKey(Journal.LatestPanel.Active[0].Key);
            StringAssert.Contains("76 t aboard, not recorded yet", Journal.DialogBodySnapshot);
            foreach (string word in new[] { "Recorded", "Ready", "✓" }) CollectionAssert.DoesNotContain(Journal.DialogBodySnapshot.Split('\n'), word);
            Journal.SetOpen(true);
            Journal.SelectQuestSubTab("active");
            StringAssert.Contains("0 of 2 recorded", Journal.JournalBodySnapshot);

            // The server has it recorded.
            var quest = FullHoldFeed.Quest();
            quest["active"][0]["checkpoints"][0]["checked"] = JsonNode.FromBool(true);
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(quest));
            StringAssert.Contains("✓ Buy 60 tonnes", Journal.TrackerDetailSnapshot);
            StringAssert.Contains("Metals 76 of 60 t aboard", Journal.TrackerDetailSnapshot);
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            StringAssert.Contains("60 t of metal concentrate aboard for Stickney Yards. Do not sell it here.", Band);
            quest["active"][0]["checkpoints"][0]["checked"] = JsonNode.FromBool(false);
            quest["active"][0]["checkpoints"][0]["live_ready"] = JsonNode.FromBool(true);
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(quest));
            StringAssert.Contains("1 Buy 60 tonnes", Journal.TrackerDetailSnapshot);
            Assert.AreEqual("Ready", Journal.ShownCard.Steps[0].Under);
        }

        [Test]
        public void TwoPurchasesOfTheExchangeAreOnTheirWay_UntilTheBoardWasReadAfterThem()
        {
            HasOnePageOfTheBoard();
            HasEmptyTanks();
            OpenTrade(TradeTerminalTab.Exchange);
            Follow();
            _server.Asked.Clear();
            string Shown() => _coord.Hud.ExchangeRouteTopUpAllLabelSnapshot;
            Assert.AreEqual(string.Empty, Shown(), "nobody has picked a trip");
            Trade.PickTrip("stickney");
            _coord.Hud.DrawTerminal();
            // The answer about the flight comes.
            Frames(3);
            _server.Asked.Clear();
            string rest = Shown();
            StringAssert.StartsWith("Top up for Stickney Yards ", rest);
            Time.unscaledTime += 0.6f;
            _coord.Hud.TriggerExchangeRouteTopUpAll();
            _coord.Hud.TriggerExchangeRouteTopUpAll();
            Follow();
            // The answer to the request that went out with the first purchase is here before the second is over.
            Settles(101);
            Assert.AreEqual((2, "Sent"), (_sent.Count, Shown()));
            _server.Asked.Clear();
            Settles(102);
            Assert.AreEqual("Sent", Shown());
            Assert.IsFalse(_coord.Hud.TriggerExchangeRouteTopUpAll());
            Follow();
            Assert.AreEqual((2, 1, rest), (_sent.Count, _server.Asked.Count(ask => ask.StartsWith("port.trade")), Shown()));
        }
    }
}
