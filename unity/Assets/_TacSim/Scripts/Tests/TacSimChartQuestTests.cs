using System;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using static TacSim.Tests.TradeCallStage;

namespace TacSim.Tests
{
    /// <summary>The line of the quest in the card of its place on the solar chart. Its words are those of the band over the Exchange, and that band stands at another port.</summary>
    [TestFixture]
    internal sealed class TacSimChartQuestTests
    {
        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            check(stage);
        }

        [TestCase("trade", @"""origin"":""ceres"",""destination"":""stickney""")]
        [TestCase("market_sale", @"""market"":""stickney""")]
        public void TheCardOfThePortOfTheSaleDoesNotForbidTheSale(string kind, string ports) => With(stage =>
        {
            stage.Listings = Bid(12, "metals", 210);
            (stage.Items, stage.Cargo, stage.Tank) = (Lot("metals", "metal concentrate", 76, bid: 210), 76, 80);
            stage.Feed();
            stage.Quests(Quest(Step(kind, "metals", 60, ports)));
            var map = stage.Hud.SolarMap;
            map.SetOpen(true);
            map.ApplyChartFrame(TacSimChartPlacesTests.Own());
            map.Pick(pick => pick.PickPort("stickney"));
            StringAssert.Contains($"\n◆ {Title} · 60 t of metal concentrate aboard for Stickney Yards.\n", map.Places.Card.Shown);
            StringAssert.DoesNotContain("here", map.Places.Card.Shown.Split('\n').First(line => line.StartsWith($"◆ {Title}", StringComparison.Ordinal)));
            // Where the player stands it is still said.
            map.SetOpen(false);
            stage.Open();
            Assert.AreEqual("60 t of metal concentrate aboard for Stickney Yards. Do not sell it here.", stage.Now.Words);
        });

        [Test]
        public void WhatIsDoneAtThePortOfTheBoardNamesItOnTheCardOfAnotherOne() => With(stage =>
        {
            stage.Listings = Ask(65, "propellant", 40);
            stage.Feed();
            stage.Quests(Quest(Step("market_purchase", "propellant", 45, @"""market"":""ceres""")));
            var call = TacSimTradeCall.Of(stage.Hud, TacSimTradeView.ForSale);
            StringAssert.StartsWith("buy ", call.Words);
            Assert.AreEqual(call.Words, call.WordsAt(stage.Hud, "ceres"));
            Assert.AreEqual($"At Ceres Freeport: {call.Words}", call.WordsAt(stage.Hud, "ahuna"));
            stage.Quests(Quest(Step("market_sale", "metals", 5, @"""market"":""ceres""")));
            call = TacSimTradeCall.Of(stage.Hud, TacSimTradeView.ForSale);
            StringAssert.Contains(" here", call.Words);
            StringAssert.StartsWith("At Ceres Freeport: sell ", call.WordsAt(stage.Hud, "stickney"));
        });

        // ---- The pictures -----------------------------------------------------------------------------------

        /// <summary>Row, card, line and room of a picture are of one ship at one load. By a picture whose parts differ nobody can check that.</summary>
        [TestCase("chart-cargo", "stickney", "55 t", "\nFuel 60 of 56 t\n", null)]
        [TestCase("chart-site-far", "rheasilvia", "68 t", "\nout 68 t | ", "DRAY-P")]
        [TestCase("chart-belts", null, null, "for 86 t of metal ore", "DRAY-P")]
        [TestCase("chart-belts-no-ore", null, null, "This hull takes no ore.", "DRAY")]
        public void ThePartsOfAPictureAgree(string id, string venue, string burn, string card, string kind)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            var map = stage.Hud.SolarMap;
            StringAssert.Contains(card, map.DossierSnapshot);
            if (venue != null) StringAssert.Contains($" | {burn} | ", ChartRig.Row(map, venue));
            if (kind == null) return;
            var lines = stage.Words.Split('\n').Select(line => line.ToUpperInvariant()).ToList();
            Assert.IsTrue(lines.Exists(line => line.StartsWith($"{kind} · ", StringComparison.Ordinal)), "the header");
            Assert.IsTrue(lines.Exists(line => line == $"HULL DECKPLAN · {kind}"), string.Join("\n", lines.Take(40)));
        }
    }
}
