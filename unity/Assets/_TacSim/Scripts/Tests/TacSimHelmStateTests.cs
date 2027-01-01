using System;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>Which helm stands, and its board, row by row of what the two feeds can say.</summary>
    [TestFixture]
    internal sealed class TacSimHelmStateTests
    {
        private GameObject _root;
        private SpaceFlightController _space;
        private TacSimTradeAndShipState _trade;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("HelmState");
            _space = _root.AddComponent<SpaceFlightController>();
            _trade = new TacSimTradeAndShipState();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private const string UnderWay = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""eta_real_seconds"":7500,""progress_permille"":300}";
        private static string Cleared(string held) => $@"{{""status"":""departing"",""destination"":""Stickney Yards"",""is_held"":{held}}}";

        private void Lies(string berth, string voyage = "null") => _trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""ship"":{{""hull_id"":""#200"",""docked"":{(berth == "docked" || berth == "settled" ? "true" : "false")},
            ""berth_state"":""{berth}"",""port"":{(berth == "docked" ? @"""ceres_port""" : "null")},""port_name"":{(berth == "docked" ? @"""Ceres Freeport""" : "null")},""voyage"":{voyage}}}}}"));

        /// <summary>A frame of the cockpit: a mode, `old` for one without, `off` for the answer that no cockpit is there, and nothing while none has come.</summary>
        private void Flies(string mode)
        {
            if (mode.Length == 0) return;
            _space.ApplyCockpitFeed(JsonNode.Parse(mode == "off" ? @"{""active"":false}" : mode == "old" ? @"{""speed_mps"":0}" : $@"{{""mode"":""{mode}"",""bridge"":{{""seat"":""helm"",""assigned"":true}}}}"));
        }

        private TacSimHelmState Now(TacSimHelmState before = default, float now = 10f, bool hasTrip = false, TacSimActiveStage stage = TacSimActiveStage.ShipHelmSeated) =>
            TacSimHelmState.Of(stage, _space, _trade, hasTrip, before, now);

        [TestCase("bubble", "under_way", "Old")]
        [TestCase("cluster", "docked", "Old")]
        [TestCase("free_flight", "free_flight", "Old")]
        [TestCase("old", "docked", "Old")]
        [TestCase("adrift", "elsewhere", "Stopped")]
        [TestCase("off", "elsewhere", "Stopped")]
        [TestCase("passage", "under_way", "Voyage")]
        [TestCase("docked", "settled", "Pad")]
        [TestCase("docked", "docked", "Berth")]
        [TestCase("docked", "", "Berth")]
        // Nothing of the cockpit, or a word that this client does not know: the other feed says it alone.
        [TestCase("", "docked", "Berth")]
        [TestCase("", "settled", "Pad")]
        [TestCase("", "under_way", "Voyage")]
        [TestCase("off", "docked", "Berth")]
        [TestCase("warp", "under_way", "Voyage")]
        [TestCase("warp", "free_flight", "Old")]
        [TestCase("", "", "Unknown")]
        [TestCase("off", "", "Unknown")]
        public void EachBoard(string mode, string berth, string board)
        {
            Lies(berth, berth == "under_way" ? UnderWay : "null");
            Flies(mode);
            var state = Now();
            Assert.AreEqual(board, state.Board.ToString());
            Assert.AreEqual(board != "Old", state.IsQuiet);
            Assert.AreEqual(mode == "adrift", state.IsWreck);
            Assert.AreEqual(TacSimHelmBoard.None, Now(stage: TacSimActiveStage.ShipInteriorWalk).Board, "nobody sits there");
            Assert.IsFalse(Now(stage: TacSimActiveStage.ShipInteriorWalk).IsQuiet);
        }

        [TestCase("docked", "true", "Held")]
        [TestCase("docked", "false", "Cleared")]
        [TestCase("docked", "null", "Cleared")]
        [TestCase("settled", "false", "Cleared")]
        public void AShipThatIsClearedStillLiesThere(string berth, string held, string board)
        {
            Lies(berth, Cleared(held));
            Flies("docked");
            Assert.AreEqual(board, Now().Board.ToString());
        }

        [Test]
        public void AnArrivalStaysUntilTheNextTripIsKnown()
        {
            _trade.StandAboard("#200", docked: false, settledPad: false, port: null);
            Lies("under_way", UnderWay);
            Lies("docked");
            Flies("docked");
            Assert.AreEqual("Ceres Freeport", _trade.RecentArrivalPort);
            Assert.AreEqual(TacSimHelmBoard.Arrived, Now().Board);
            Assert.AreEqual(TacSimHelmBoard.Berth, Now(hasTrip: true).Board);
            _trade.ClearRecentArrival();
            Assert.AreEqual(TacSimHelmBoard.Berth, Now().Board);
        }

        [Test]
        public void ADockingByHandHasTheOlderHelm()
        {
            Lies("docked");
            Flies("docked");
            _space.StartDockingFromFeed(ScreenStage.Fixture("space/space_docking.json"));
            Assert.IsTrue(_space.IsDockingActive);
            Assert.AreEqual(TacSimHelmBoard.Old, Now().Board);
        }

        /// <summary>A hull of 0 on a passage is a wreck in tow, and the passage goes on.</summary>
        [Test]
        public void AHullOfNothingIsNoWreckThatStopped()
        {
            Lies("under_way", UnderWay);
            _space.ApplyCockpitFeed(JsonNode.Parse(@"{""mode"":""passage"",""hull_pct"":0,""disabled"":true}"));
            Assert.IsTrue(_space.IsHullWrecked);
            Assert.AreEqual((TacSimHelmBoard.Voyage, false), (Now().Board, Now().IsWreck));
        }

        [TestCase(@"{""seat"":""ew"",""assigned"":true}", true)]
        [TestCase(@"{""seat"":""none"",""assigned"":false}", false)]
        [TestCase("null", false)]
        public void TheStation(string bridge, bool has)
        {
            _space.ApplyCockpitFeed(JsonNode.Parse($@"{{""mode"":""docked"",""bridge"":{bridge}}}"));
            Assert.AreEqual(has, Now().HasStation);
        }

        // ---- The two feeds do not come at once -----------------------------------------------------------------------

        /// <summary>The cockpit says it first, and the board before stays until the other feed says it too.</summary>
        [Test]
        public void WhileTheyDiffer_TheBoardBeforeStays_ForThreeSecondsAtMost()
        {
            Lies("docked", Cleared("false"));
            Flies("docked");
            var state = Now(now: 10f);
            Assert.AreEqual(TacSimHelmBoard.Cleared, state.Board);
            Flies("passage");
            state = Now(state, 11f);
            Assert.AreEqual(TacSimHelmBoard.Cleared, state.Board);
            state = Now(state, 13.9f);
            Assert.AreEqual(TacSimHelmBoard.Cleared, state.Board);
            state = Now(state, 14f);
            Assert.AreEqual(TacSimHelmBoard.Voyage, state.Board, "the cockpit counts then");
            state = Now(state, 15f);
            Assert.AreEqual(TacSimHelmBoard.Voyage, state.Board, "and it does not begin anew");

            Lies("under_way", UnderWay);
            state = Now(state, 16f);
            Assert.AreEqual(TacSimHelmBoard.Voyage, state.Board);
            Lies("docked");
            state = Now(state, 17f);
            Assert.AreEqual(TacSimHelmBoard.Voyage, state.Board, "and the other way round");
            Flies("docked");
            Assert.AreEqual(TacSimHelmBoard.Berth, Now(state, 17.1f).Board, "at once when both say it");
        }

        [Test]
        public void WhoeverSitsDownNow_HasNoBoardBefore()
        {
            Lies("docked");
            Flies("passage");
            Assert.AreEqual(TacSimHelmBoard.Voyage, Now().Board);
        }

        /// <summary>What needs the hands of the player at once is never held back.</summary>
        [TestCase("bubble")]
        [TestCase("cluster")]
        [TestCase("free_flight")]
        public void AnEncounterIsThereAtOnce(string mode)
        {
            Lies("under_way", UnderWay);
            Flies("passage");
            var state = Now();
            Flies(mode);
            state = Now(state, 10.1f);
            Assert.AreEqual(TacSimHelmBoard.Old, state.Board);
            Flies("passage");
            Assert.AreEqual(TacSimHelmBoard.Voyage, Now(state, 10.2f).Board);
        }

        [Test]
        public void WithoutAPage_TheOlderHelmStands_AndTheRestHolds()
        {
            Lies("elsewhere");
            Flies("adrift");
            var old = Now().AsOld();
            Assert.AreEqual((TacSimHelmBoard.Old, false, true), (old.Board, old.IsQuiet, old.IsWreck));
        }
    }
}
