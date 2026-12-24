using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWorldAffairsTests
    {
        [Test]
        public void AStandingStandsOnTheMeterBetweenItsEnds()
        {
            Assert.AreEqual(0.71f, TacSimSceneAndIntelModal.NormalizeStandingRatio(42), 0.005f);
        }

        [Test]
        public void WorldAffairs_NoTypedQuestionIsSilent()
        {
            // The window asks a feed for these, so a player who types one gets the whole answer in the log.
            foreach (string typed in new[] { "+factions", "+faction Ceres Freeport", "+standing", "+territory", "+operation", "+clocks", "+chronicle", "+chronicle/archive 1", "+faction/stance freeport=republic/hostile" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), typed);
        }
    }

    /// <summary>
    /// The Isidis operation in the World window (doc 53c unit CL.60), in a whole client that talks to the recorded server. The
    /// twins are `isidisOperation.test.ts` and the terminal's `world_desk/isidis_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string AsksForTheOperation = @"port.network {""sections"":[""isidis_operation""]}";
        private JsonNode Isidis => _server.Frames["port.network"]["isidis_operation"];
        private TacSimActRows OperationRows => World.OperationRowsForTests;
        private JsonNode Job(int index) => Isidis["work"]["rows"][index];

        private void OpenOperation()
        {
            OpenClient();
            var held = Sample("port_network_isidis.json");
            foreach (string key in new[] { "isidis_operation", "now_ic", "now_utc" }) _server.Frames["port.network"][key] = held[key];
        }

        [Test]
        public void TheOperationShowsItsTimesItsStakeAndThePast()
        {
            OpenOperation();
            Open(SceneIntelTab.TerritoryChronicle);
            foreach (string line in new[]
            {
                "<b>Operation #11 [NOTICE]</b>",
                "Declared 31s ago (IC). The window opens in 27d (IC), about 27 real hours, and closes in 55d (IC), about 55 real hours.",
                "Republic Customs Office, for the Republic, against Occator Water & Propellant and Meridiani Security Group, for the Freeport, defending.",
                "The stake: If the Republic wins, it administers the Isidis Concession",
                "Isidis now: the Freeport administers the Concession, for 2d (IC). Cargo sold at Isidis pays no import duty.",
                "has at least 2905 t of reaction mass when the window closes. The last reading is 2998 t, first read today (IC).",
                "The Concession Review (the Republic): 6 of 6, filled.",
                "Hold the Concession (the Freeport): 3 of 6.",
                "Operation #7, declared 1d ago (IC): it ended with no change at Isidis.",
                "Operation #3, declared 2d ago (IC): the Freeport held the Concession."
            })
                StringAssert.Contains(line, OperationRows.Shown);
            StringAssert.DoesNotContain(TacSimFeedWords.Unknown, OperationRows.Shown);
            var texts = _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Where(t => t.gameObject.activeInHierarchy).Select(t => t.text);
            CollectionAssert.Contains(texts, "OCCATOR TANK FARM (REACTION MASS): 2998 / 2905 t");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void OnlyANoticeAndAnOpenWindowAreActive()
        {
            OpenOperation();
            Open(SceneIntelTab.TerritoryChronicle);
            void Phase(string phase, string outcome)
            {
                Set(Isidis["operation"], "phase", $@"""{phase}""");
                Set(Isidis["operation"], "outcome", outcome);
                Press("REFRESH");
                Answered();
            }
            Phase("open", "null");
            StringAssert.Contains("[OPEN]</b></color>\n<color=#FFEE88>Declared 31s ago (IC). The window is open. It closes in 55d (IC), about 55 real hours.", OperationRows.Shown);
            StringAssert.Contains("Haul #7", OperationRows.Shown);
            Phase("settling", "null");
            StringAssert.Contains("The window is closed, and the result is not settled yet.", OperationRows.Shown);
            StringAssert.DoesNotContain("Haul #7", OperationRows.Shown);
            Phase("decided", @"""republic""");
            StringAssert.Contains("[DECIDED]", OperationRows.Shown);
            StringAssert.Contains("Decided: the Republic won, and assumed the Concession's administration.", OperationRows.Shown);
            StringAssert.DoesNotContain("Haul #7", OperationRows.Shown);

            // This sample has none.
            _server.Frames["port.network"]["isidis_operation"] = Sample("port_network.json")["isidis_operation"];
            Press("REFRESH");
            Answered();
            StringAssert.Contains("<b>No operation is declared at Isidis</b>\nWhen the Concession Review fills, the Republic declares one.", OperationRows.Shown);
            StringAssert.DoesNotContain("No job is posted", OperationRows.Shown);
            StringAssert.DoesNotContain("Past Operations", OperationRows.Shown);
        }

        [Test]
        public void AJobSaysItsTermsAndWhereToTakeIt_AndGoesOutOnceOnTheSecondPress()
        {
            OpenOperation();
            Open(SceneIntelTab.TerritoryChronicle);
            StringAssert.Contains("Carry 30 t of reaction mass from Ceres Freeport to Isidis Concession, with a bond of 300.00cr, within 28d (IC) of taking it. Take it at Ceres Freeport.", OperationRows.Shown);
            StringAssert.Contains("ACCEPT: The goods wait at Ceres Freeport, and your hull is not docked there.", OperationRows.Shown);
            Assert.IsFalse(OperationRows.Buttons("ACCEPT").Single().interactable);
            StringAssert.Contains("Guard whoever takes the haul on the passage from Ceres Freeport to Isidis Concession, with no bond", OperationRows.Shown);

            Press("ACCEPT WITH SALT MOTH");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: takes escort #8 with Salt Moth for 400.00cr, with no bond, to be done within 28d (IC) of taking it. +escort/accept 8 with=#411 go", OperationRows.Shown);
            Press("CONFIRM ACCEPT WITH SALT MOTH");
            CollectionAssert.AreEqual(new[] { "+escort/accept 8 with=#411 go" }, _sent);
            Assert.IsFalse(OperationRows.Buttons("SENT").Single().interactable);
            Assert.IsFalse(OperationRows.Buttons("SELL ALL").Single().interactable);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AsksForTheOperation }, _server.Asked);

            _sent.Clear();
            Press("SELL ALL");
            // Other terms ask anew.
            Set(Isidis["bid"], "unit_price_text", @"""41.00cr""");
            Press("REFRESH");
            Answered();
            Press("SELL ALL");
            CollectionAssert.IsEmpty(_sent);
            string sell = $"+market/sell {Isidis["bid"].Str("listing_id")}=all";
            StringAssert.Contains($"sells all the reaction mass that you hold there into the bid, 200 t at most, for 41.00cr a tonne. {sell}", OperationRows.Shown);
            Press("CONFIRM SELL ALL");
            CollectionAssert.AreEqual(new[] { sell }, _sent);
        }

        [Test]
        public void WhatIsNotThereOfTheOperationIsUnknown_AndOpensNothing()
        {
            OpenOperation();
            Set(Job(1), "can_take", "true");
            Job(1).RemoveKey("pay_text");
            Isidis["bid"].RemoveKey("can_sell");
            Open(SceneIntelTab.TerritoryChronicle);
            StringAssert.Contains("ACCEPT: The server did not say all of its terms.", OperationRows.Shown);
            StringAssert.Contains("SELL ALL: The server did not say whether you can.", OperationRows.Shown);
            foreach (var button in OperationRows.Buttons("ACCEPT").Concat(OperationRows.Buttons("SELL ALL"))) button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);

            _server.Frames["port.network"]["isidis_operation"] = JsonNode.NewObject();
            Press("REFRESH");
            Answered();
            foreach (string line in new[]
            {
                "<b>Operation unknown</b>", "Isidis now: unknown", "The last reading is unknown t, first read on an unknown day.", "The clocks: unknown",
                "What is in this list is unknown."
            })
                StringAssert.Contains(line, OperationRows.Shown);
            StringAssert.DoesNotContain("No job is posted", OperationRows.Shown);
            StringAssert.DoesNotContain(" 0 ", OperationRows.Shown);
        }

        [Test]
        public void TheOperationIsAskedForOnceWhenItsWindowHasOpened_AndInAnotherPlace()
        {
            OpenOperation();
            Isidis["operation"]["opens_ic"] = JsonNode.FromLong(_server.Frames["port.network"].Long("now_ic") + 240);
            Open(SceneIntelTab.TerritoryChronicle);
            void Runs(float seconds)
            {
                Time.unscaledTime += seconds;
                World.Update();
                _server.Pass(AnsweredMs);
            }
            // Ten seconds, and the minute in which the server moves it on.
            Runs(69f);
            CollectionAssert.IsEmpty(_server.Asked);
            _server.Frames["port.network"]["now_ic"] = Isidis["operation"]["opens_ic"];
            for (int i = 0; i < 3; i++) Runs(2f);
            CollectionAssert.AreEqual(new[] { AsksForTheOperation }, _server.Asked);

            _server.Asked.Clear();
            World.ApplyRoom("#8");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AsksForTheOperation }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
        }

        // The pilot stays in the same room aboard. The number of the ship is not in the header of an answer of `port.network`.
        [TestCase(true)]
        [TestCase(false)]
        public void TheOperationIsAskedForWhenThePlayersShipDocksOrLeaves(bool inHeader)
        {
            OpenOperation();
            _server.NumbersInHeader = inHeader;
            _server.Change("port.trade/ship");
            Open(SceneIntelTab.TerritoryChronicle);
            _server.Asked.Clear();
            void Moves(bool canTake)
            {
                Set(Job(1), "can_take", canTake ? "true" : "false");
                _server.Asked.Clear();
                _server.Change("port.trade/ship");
                _server.Pass(AnsweredMs);
                CollectionAssert.Contains(_server.Asked, AsksForTheOperation);
                Assert.AreEqual(canTake, OperationRows.Buttons("ACCEPT").Single().interactable);
            }
            Moves(true);
            Moves(false);

            _server.Asked.Clear();
            _server.Change("port.finance/credit");
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked);
            Open(SceneIntelTab.FactionsClocks);
            _server.Asked.Clear();
            _server.Change("port.trade/ship");
            _server.Pass(AnsweredMs);
            CollectionAssert.DoesNotContain(_server.Asked, AsksForTheOperation);
        }
    }
}
