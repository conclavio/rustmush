using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The last matches of the simulator over its console (doc 53c unit CL.52), in a whole client that talks to the recorded
    /// server.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Unsaid = "The server did not say whether you can.";
        private const string LastMatches = @"port.trade {""sections"":[""simulator_history""]}";

        private static JsonNode History(string file) => Sample(file)["simulator_history"];

        private static string[] LinesOf(JsonNode section) => TacSimSimHistory.RowsOf(section).Select(row => row.Line).ToArray();

        private static string[] GatesOf(JsonNode section) => TacSimSimHistory.RowsOf(section)
            .Select(row => !row.Replay.Offered ? "none" : row.Replay.Interactable ? "open" : row.Replay.Reason).ToArray();

        /// <summary>The three clients have this test, with the same words.</summary>
        [Test]
        public void TheLastMatchesAreTheServersOwnRows_AndAReplayIsOfferedByItsGateAlone()
        {
            var section = History("port_trade_matches.json");
            Assert.AreEqual("Last matches", TacSimSimHistory.TitleOf(section));
            CollectionAssert.AreEqual(new[]
            {
                "#41 · aborted (the server restarted) · 0 s · 0 v 0 · 1970-01-01 00:00 UTC",
                "#31 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
                "#21 · blue won (blue held the key spot) [hold] · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
                "#11 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
                "#1 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew"
            }, LinesOf(section));
            CollectionAssert.AreEqual(new[]
            {
                "The server restarted during match 41; there is no replay of it.",
                "The ground of match 31 is not the ground loaded on this server.",
                "open",
                "Match 11 was recorded before replays existed; there is nothing to watch of it.",
                "open"
            }, GatesOf(section));
            Assert.AreEqual("sim replay 21", TacSimSimHistory.RowsOf(section)[2].ReplayCommand);
        }

        [Test]
        public void ARunInAShipsOwnSimulatorHasAScoreAndNoReplay()
        {
            var section = History("port_trade_ship_runs.json");
            Assert.AreEqual("Last runs", TacSimSimHistory.TitleOf(section));
            CollectionAssert.AreEqual(new[]
            {
                "Custom Skirmish — aborted · 12 s · not scored",
                "Drill: Belt Gunnery Qualification — win · 1 m 35 s · 6416 pts"
            }, LinesOf(section));
            CollectionAssert.AreEqual(new[] { "none", "none" }, GatesOf(section));
        }

        [Test]
        public void WhatTheServerLeftOutOfAMatchIsUnknown()
        {
            var section = JsonNode.Parse(@"{""matches"":[{},{""match_id"":7,""arena_ms"":3723000},{""can_replay"":true}],""runs"":null}");
            const string nothing = "#unknown · unknown [mode unknown] · unknown · unknown v unknown · unknown · you flew: unknown";
            CollectionAssert.AreEqual(new[]
            {
                nothing, "#7 · unknown [mode unknown] · 1 h 2 m 3 s · unknown v unknown · unknown · you flew: unknown", nothing
            }, LinesOf(section));
            CollectionAssert.AreEqual(new[] { Unsaid, Unsaid, Unsaid }, GatesOf(section));
            CollectionAssert.AreEqual(new[] { "unknown — unknown · unknown · unknown pts" }, LinesOf(JsonNode.Parse(@"{""matches"":null,""runs"":[{}]}")));
        }

        /// <summary>The console of the simulator center, with the list open and its answer there.</summary>
        private void OpenHistory(string section)
        {
            OpenClient();
            _server.Frames["port.trade"]["simulator_history"] = JsonNode.Parse(section);
            _coord.Hud.Overlays.ShowArenaLobbyModal(true);
            Follow();
            _server.Asked.Clear();
            _sent.Clear();
            Button("OocArenaLobbyModal", "HISTORY").onClick.Invoke();
            Follow();
        }

        private string HistoryLine() => string.Join("\n", Card("SimHistoryList").GetComponentsInChildren<Text>().Where(t => t.gameObject.activeInHierarchy).Select(t => t.text));

        [Test]
        public void TheHistoryAsksWhenItOpensAndOnItsButton_AndSendsNoCommand()
        {
            OpenHistory(History("port_trade_matches.json").ToJson());
            CollectionAssert.AreEqual(new[] { LastMatches }, _server.Asked);
            StringAssert.Contains("#41 · aborted (the server restarted)", HistoryLine());

            // A line of the game is no reader's business any more.
            _server.Asked.Clear();
            Say("  #99  red won (blue eliminated)  4 m 32 s  2 v 2  2026-09-24 14:02 UTC");
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            StringAssert.DoesNotContain("#99", HistoryLine());

            Button("SimHistoryPanel", "REFRESH").onClick.Invoke();
            Follow();
            CollectionAssert.AreEqual(new[] { LastMatches }, _server.Asked);
            _server.Asked.Clear();
            Button("SimHistoryPanel", "BACK").onClick.Invoke();
            Follow();
            Assert.IsFalse(Card("SimHistoryPanel").gameObject.activeSelf);
            CollectionAssert.IsEmpty(_server.Asked);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AReplayButtonIsOffWithItsReason_AndAnOpenOneClosesTheConsole()
        {
            OpenHistory(History("port_trade_matches.json").ToJson());
            StringAssert.Contains("The server restarted during match 41; there is no replay of it.", Words("SimHistoryRow_0"));
            Assert.IsFalse(Button("SimHistoryRow_0", "REPLAY").interactable);
            var replay = Button("SimHistoryRow_2", "REPLAY");
            Assert.IsTrue(replay.interactable);
            replay.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "sim replay 21" }, _sent);
            Assert.IsFalse(_coord.Hud.Overlays.IsLobbyModalOpen);
        }

        [Test]
        public void AShipsRunsHaveNoReplayButton()
        {
            OpenHistory(History("port_trade_ship_runs.json").ToJson());
            StringAssert.Contains("not scored", Words("SimHistoryRow_0"));
            Assert.IsFalse(Button("SimHistoryRow_0", "REPLAY").gameObject.activeSelf);
        }

        [TestCase(@"{""matches"":[],""runs"":null}", "The center has no finished match on record.")]
        [TestCase(@"{""matches"":null,""runs"":[]}", "No completed runs logged yet.")]
        [TestCase("{}", TacSimFeedWords.UnknownList)]
        [TestCase("null", "There is nothing here for you.")]
        public void AListOfMatchesWithoutRowsSaysWhy(string section, string why)
        {
            OpenHistory(section);
            Assert.AreEqual(why, HistoryLine());
        }

        [Test]
        public void ARefusedListOfMatchesSaysSo_AndAWalkAsksAgain()
        {
            OpenHistory(History("port_trade_matches.json").ToJson());
            _server.Refusal = "You're doing that too fast.";
            Button("SimHistoryPanel", "REFRESH").onClick.Invoke();
            Follow();
            StringAssert.Contains("This may be out of date. You're doing that too fast.", HistoryLine());
            StringAssert.Contains("#41 · ", HistoryLine());
            _server.Refusal = null;
            _server.Asked.Clear();
            typeof(TacSimGameCoordinator).GetMethod("RequestPortTradeRefresh", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(_coord, null);
            Follow();
            Assert.IsTrue(_server.Asked.Any(asked => asked.Contains("simulator_history")), string.Join("\n", _server.Asked));
            StringAssert.DoesNotContain("too fast", HistoryLine());
        }
    }
}
