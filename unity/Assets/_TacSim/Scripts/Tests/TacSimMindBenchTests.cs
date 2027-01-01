using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The bench of the Industry tab: private proving and the doctrine library (@mind/*).
    /// </summary>
    public sealed class TacSimMindBenchTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("@mind/doctrine Hunter", TacSimEconomyParsers.FormatMindDoctrineCommand("hunter"));
            Assert.AreEqual("@mind/doctrine", TacSimEconomyParsers.FormatMindDoctrineCommand());
            Assert.AreEqual("@mind/prove \"my scout@2\" VS Standard/Hunter 32 HOLD 3v3 SEED 42",
                TacSimEconomyParsers.FormatMindProveCommand("my scout@2", "Standard/Hunter", 31, "HOLD", 3, "42"));
            Assert.AreEqual("@mind/cancel 9", TacSimEconomyParsers.FormatMindCancelCommand("9"));
            Assert.AreEqual("@mind/forget 9", TacSimEconomyParsers.FormatMindForgetCommand("9"));
        }

        [Test]
        public void EconomyPanels_DispatchesProvingAndEnforcesTwoClickConfirms()
        {
            var root = new GameObject("WaveONRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                hud.ShowLoginOverlay(false);
                hud.BindTradeState(new TacSim.World.TacSimTradeAndShipState());
                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                var panels = hud.EconomyPanels;
                panels.SetBenchOpen(true);
                Assert.IsTrue(panels.IsBenchOpen);

                panels.SetBenchInputsForTests(
                    draftName: "scout",
                    opponent: "Standard/Hunter",
                    proveGames: 30,
                    proveScenarioIndex: 2, // HOLD
                    proveTeamSize: 2,
                    doctrineIndex: 4); // Hunter

                int beforeProve = emitted.Count;
                Assert.IsTrue(panels.TriggerBenchActionForTests("mind_prove"));
                Assert.AreEqual(beforeProve, emitted.Count);
                Assert.IsTrue(panels.TriggerBenchActionForTests("mind_prove"));
                Assert.AreEqual("@mind/prove scout VS Standard/Hunter 30 HOLD 2v2", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerBenchActionForTests("mind_doctrine"));
                Assert.AreEqual("@mind/doctrine Hunter", emitted[emitted.Count - 1]);

                BookFeed.Give(panels, TradeTerminalTab.Industry, ("runs", JsonNode.Parse(@"[
                    {""run"":10,""state"":""running"",""games"":20,""charged_unit_ms"":66000,""can_cancel"":true,""can_forget"":false},
                    {""run"":9,""state"":""complete"",""games"":30,""charged_unit_ms"":255000,""can_cancel"":false,""can_forget"":true}]")));
                Assert.AreEqual(2, panels.ParsedMindProvingRunCount);
                Assert.IsFalse(panels.TriggerBenchActionForTests("run_cancel", "9"), "a run that is over takes no cancel");
                Assert.IsFalse(panels.TriggerBenchActionForTests("run_forget", "10"), "and one that runs is not forgotten");

                int beforeCancel = emitted.Count;
                Assert.IsTrue(panels.TriggerBenchActionForTests("run_cancel", "10"));
                Assert.AreEqual(beforeCancel, emitted.Count);
                Assert.IsTrue(panels.TriggerBenchActionForTests("run_cancel", "10"));
                Assert.AreEqual("@mind/cancel 10", emitted[emitted.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }

    /// <summary>The same bench as a tab of the window of the minds, beside the recorded server.</summary>
    [TestFixture]
    internal sealed class TacSimMindBenchTabTests
    {
        private static void With(Action<ScreenStage> check, bool opens = true)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "bench", Before = stage =>
            {
                stage.Server.Frames["mind.bulk"] = JsonNode.Parse(@"{""schema"":{""id"":""mind.bulk"",""version"":1},""report"":null,""runs"":[
                    {""run"":11,""state"":""cancel_requested"",""games"":20,""charged_unit_ms"":0,""can_cancel"":true,""can_forget"":false},
                    {""run"":10,""state"":""running"",""games"":20,""charged_unit_ms"":66000,""can_cancel"":true,""can_forget"":false},
                    {""run"":9,""state"":""complete"",""games"":30,""can_cancel"":false,""can_forget"":true}]}");
                stage.Server.Frames["mind.bulk run"] = JsonNode.Parse(@"{""schema"":{""id"":""mind.bulk"",""version"":1},""runs"":[],""report"":{""run"":9,""page"":1,""pages"":2,""lines"":[""Win rate: 63.3% (19-11)"",""Seeds: 15""]}}");
            } });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Asked.Clear();
            stage.Hud.OpenMinds();
            if (opens) stage.Press("PROVING BENCH");
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            check(stage);
        }

        private static int RowOf(ScreenStage stage, string starts) => stage.Minds.BenchRowsForTests.ToList().FindIndex(row => row.StartsWith(starts, StringComparison.Ordinal));
        private static void Press(ScreenStage stage, string row, string label) => stage.Minds.PressBenchForTests(RowOf(stage, row), label);

        [Test]
        public void TheBenchReadsItsFeed_AndTheReportPageByPage() => With(stage =>
        {
            CollectionAssert.Contains(stage.Server.Asked, "mind.bulk {}");
            CollectionAssert.AreEqual(new[] { "[PROVE #11] cancel requested · 20 games · 0.0 unit-min", "[PROVE #10] running · 20 games · 1.1 unit-min | CANCEL", "[PROVE #9] complete · 30 games · unknown unit-min | REPORT | FORGET" }, stage.Minds.BenchRowsForTests);
            stage.Server.Asked.Clear();
            Press(stage, "[PROVE #9]", "REPORT");
            StringAssert.Contains("[REPORT #9 P1] Loading...", stage.Minds.BenchRowsForTests.Last());
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("[REPORT #9 P1/2] Win rate: 63.3% (19-11)\nSeeds: 15 | NEXT PAGE", stage.Minds.BenchRowsForTests.Last());
            Press(stage, "[REPORT", "NEXT PAGE");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { @"mind.bulk {""run"":9,""page"":1}", @"mind.bulk {""run"":9,""page"":2}" }, stage.Server.Asked.Where(ask => ask.StartsWith("mind.bulk")));
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        [Test]
        public void ARunIsCanceledAndForgottenOnTheSecondPress() => With(stage =>
        {
            Press(stage, "[PROVE #10]", "CANCEL");
            // An answer that changes nothing leaves the wait alone.
            stage.Server.Client.PortFeeds.Refresh("mind.bulk", PortFeedStore.WholeFrame);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            Press(stage, "[PROVE #10]", "CONFIRM");
            stage.Pass(ScreenStage.SettleMs);
            Press(stage, "[PROVE #9]", "FORGET");
            Press(stage, "[PROVE #9]", "CONFIRM");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "@mind/cancel 10", "@mind/forget 9" }, stage.Server.Commands);
        });

        [Test]
        public void AMindIsProvedOnTheSecondPress_AndTheListIsReadAgain() => With(stage =>
        {
            stage.Press("Prove");
            Assert.AreEqual("Name your mind and the one that it is to meet.", stage.Minds.StatusBanner);
            stage.Minds.SetBenchForTests(scenario: 2, games: 30, perSide: 2, doctrine: 4);
            stage.Type("Your mind", "scout");
            stage.Press("Prove");
            CollectionAssert.IsEmpty(stage.Server.Commands);
            StringAssert.Contains("@mind/prove scout VS Standard/Line 30 HOLD 2v2", stage.Minds.StatusBanner);
            stage.Server.Asked.Clear();
            stage.Press("CONFIRM RUN");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "@mind/prove scout VS Standard/Line 30 HOLD 2v2" }, stage.Server.Commands);
            CollectionAssert.Contains(stage.Server.Asked, "mind.bulk {}");
        });

        [Test]
        public void TheTextOfADoctrineStandsInTheBench() => With(stage =>
        {
            stage.Press("Doctrine: Line");
            stage.Press("Read Doctrine");
            stage.Server.Deliver("sys", @"[{""text"":""Sentry holds its ground.""}]");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "@mind/doctrine Sentry" }, stage.Server.Commands);
            StringAssert.StartsWith("[DOCTRINE Sentry]\nSentry holds its ground.", stage.Minds.BenchRowsForTests.Last());
        });

        [Test]
        public void AClosedWindowAsksForNothing() => With(stage =>
        {
            stage.Minds.SetTerminalOpen(false);
            stage.Server.Asked.Clear();
            stage.Server.Client.PortFeeds.Refresh("mind.bulk", PortFeedStore.WholeFrame);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(ask => ask.StartsWith("mind.bulk")));
        });

        [Test]
        public void AnotherTabAsksNothingOfTheBench() => With(stage => CollectionAssert.IsEmpty(stage.Server.Asked.Where(ask => ask.StartsWith("mind.bulk"))), opens: false);
    }
}
