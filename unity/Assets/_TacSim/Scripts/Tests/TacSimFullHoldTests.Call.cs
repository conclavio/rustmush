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
        private Button QuestQuantity => Card("ExchangeQuestNeedBanner").GetComponentsInChildren<Button>(true).Single(b => Label(b).StartsWith("SET QUEST QTY") || Label(b) == "NO ROOM");

        [Test]
        public void TheQuestSetsWhatFits()
        {
            OpenFullHold();
            WantsMetals();
            Assert.AreEqual(("NO ROOM", false), (Label(QuestQuantity), QuestQuantity.interactable));
            Assert.IsFalse(_coord.Hud.ApplyQuestTradeQuantity());

            // The ore is sold. The rest of the quest fits, and the money reaches.
            Loads(86, Metals(35));
            Assert.AreEqual("SET QUEST QTY (25)", Label(QuestQuantity));

            // A part of it fits.
            Loads(50, Metals(35));
            Assert.AreEqual("SET QUEST QTY (15)", Label(QuestQuantity));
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
            StringAssert.Contains(full, Words("ExchangeQuestNeedBanner"));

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
            StringAssert.Contains("Short 1,000 cr: 25 t more to buy.", Words("ExchangeQuestNeedBanner"));
            Loads(40, Metals(35));
            StringAssert.Contains("No room: 25 t more to buy, 5 t free. Short 1,000 cr.", Journal.TrackerDetailSnapshot);

            HasMoney(523_051);
            Loads(86, Metals(35));
            StringAssert.Contains("Next Buy 60 tonnes of metals at Ceres Exchange Hall", Journal.TrackerDetailSnapshot);
            StringAssert.Contains("Metals Down the Corridor", Words("ExchangeQuestNeedBanner"));
        }

        [TestCase(60)]
        [TestCase(86)]
        public void WithAllOfTheQuestsGoodsAboardThereIsNoQuantityToSet(int aboard)
        {
            OpenFullHold();
            WantsMetals();
            Loads(86, Metals(aboard));
            Assert.IsFalse(QuestQuantity.gameObject.activeSelf, Label(QuestQuantity));
            Assert.IsFalse(_coord.Hud.ApplyQuestTradeQuantity());
            Loads(86, Metals(59));
            Assert.AreEqual(("SET QUEST QTY (1)", true), (Label(QuestQuantity), QuestQuantity.gameObject.activeSelf));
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
            StringAssert.DoesNotContain("No room", Words("ExchangeQuestNeedBanner"));
            Assert.AreEqual(("SET QUEST QTY (25)", true), (Label(QuestQuantity), QuestQuantity.interactable));
        }

        [Test]
        public void NoOtherCargoIsOfferedForTheRoomThatTheQuestNeeds()
        {
            OpenFullHold();
            Loads(86, Metals(35));
            Assert.IsTrue(_coord.Hud.IsExchangeProfitLoadVisible);
            WantsMetals();
            Assert.IsFalse(_coord.Hud.IsExchangeProfitLoadVisible);
            Assert.IsFalse(_coord.Hud.TriggerExchangeProfitLoadForTests());
            // The button sets what is missing of the 60, and not all of them again.
            Assert.AreEqual("SET QUEST QTY (25)", Label(QuestQuantity));
            _coord.Hud.SelectCustomTradeQuantity(60);
            QuestQuantity.onClick.Invoke();
            Assert.AreEqual((25, "BUY 25\n(5000cr)"), (Trade.SelectedTradeQuantity, Label(BuyMetals)));
            // With the load aboard, the rest of the hold is free for another.
            Loads(86, Metals(60));
            Assert.IsTrue(_coord.Hud.IsExchangeProfitLoadVisible);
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
            Assert.IsTrue(Journal.TryGetSailingPreflightReadiness(Trade, out var sailing));
            Assert.IsTrue(sailing.CargoRequired && sailing.CargoOk);
            StringAssert.DoesNotContain("✓", sailing.FormatInlineSummary());
            var amber = new Color(0.24f, 0.18f, 0.05f, 0.96f);
            Color Strip() => Card("ExchangeQuestNeedBanner").GetComponent<Image>().color;
            StringAssert.Contains("<color=#FFDD44>[ABOARD] METALS: 76/60 u, not recorded yet</color>", Words("ExchangeQuestNeedBanner"));
            Assert.AreEqual(amber, Strip());
            string Gauge() => _coord.Hud.GetComponentsInChildren<Text>(true).Select(text => text.text).Single(text => text != null && text.EndsWith("] 76/60"));
            StringAssert.EndsWith(" [ABOARD] 76/60", Gauge());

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
            StringAssert.Contains("<color=#55EE99>[READY] METALS: 76/60 u</color>", Words("ExchangeQuestNeedBanner"));
            Assert.AreNotEqual(amber, Strip());
            StringAssert.EndsWith(" [READY] 76/60", Gauge());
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
            string rest = Shown();
            StringAssert.StartsWith("Top Up All", rest);
            _coord.Hud.TriggerExchangeRouteTopUpAll();
            _coord.Hud.TriggerExchangeRouteTopUpAll();
            Follow();
            // The answer to the request that went out with the first purchase is here before the second is over.
            Settles(101);
            Assert.AreEqual((2, "SENT"), (_sent.Count, Shown()));
            _server.Asked.Clear();
            Settles(102);
            Assert.AreEqual("SENT", Shown());
            Assert.IsFalse(_coord.Hud.TriggerExchangeRouteTopUpAll());
            Follow();
            Assert.AreEqual((2, 1, rest), (_sent.Count, _server.Asked.Count(ask => ask.StartsWith("port.trade")), Shown()));
        }
    }
}
