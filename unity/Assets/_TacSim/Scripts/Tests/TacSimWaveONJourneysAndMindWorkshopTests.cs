using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ON: Carrier Journeys (@journey/*) & Mind Workshop / Registry Filing /
    /// Private Proving / Stickney Doctrine Library (@mind/*).
    /// </summary>
    public sealed class TacSimWaveONJourneysAndMindWorkshopTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("@journey", TacSimEconomyParsers.FormatJourneyListCommand());
            Assert.AreEqual("@journey/show #77", TacSimEconomyParsers.FormatJourneyShowCommand("#77"));
            // The server refuses a place list on an authored route (53a B-242).
            Assert.AreEqual("@journey/plan #77=ceres_stickney", TacSimEconomyParsers.FormatJourneyPlanCommand("#77", "ceres_stickney", " "));
            Assert.AreEqual("@journey/plan #77=staff_hop #91:3600", TacSimEconomyParsers.FormatJourneyPlanCommand("#77", "staff_hop", "#91:3600"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatJourneyPlanCommand("#77", string.Empty, string.Empty));
            Assert.AreEqual("@mind/doctrine Hunter", TacSimEconomyParsers.FormatMindDoctrineCommand("hunter"));
            Assert.AreEqual("@mind/doctrine", TacSimEconomyParsers.FormatMindDoctrineCommand());
            Assert.AreEqual("@mind/prove \"my scout@2\" VS Standard/Hunter 32 HOLD 3v3 SEED 42",
                TacSimEconomyParsers.FormatMindProveCommand("my scout@2", "Standard/Hunter", 31, "HOLD", 3, "42"));
            Assert.AreEqual("@mind/cancel 9", TacSimEconomyParsers.FormatMindCancelCommand("9"));
            Assert.AreEqual("@mind/forget 9", TacSimEconomyParsers.FormatMindForgetCommand("9"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@journey"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@journey/plan #77=ceres_stickney stickney:3600"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/doctrine Hunter"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@journey/depart #77=ceres_stickney stickney:3600"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/file scout@4=Belt Scout"));
        }

        [Test]
        public void Parser_ExtractsJourneysAndDryRuns()
        {
            var desk = TacSimEconomyParsers.ParseJourneyLines(new[]
            {
                "Carrier journeys:",
                "  #4 Phoenix on `ceres_stickney` — Cruising, leg 1/2",
                "Planned journey #0 for Phoenix on route `ceres_stickney` — Cruising, leg 0/2.",
                "  * leg 1 → Kirkwood Relay (1200s, IC 51200)",
                "    leg 2 → Stickney Dock (2400s, IC 53600)",
                "  destination: Stickney Dock (#88)",
                "  ANOMALY: Gravity well shear",
                "Nothing was written. @journey/depart #77=ceres_stickney stickney:3600 commits it."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Journeys.Count);
            Assert.AreEqual("ceres_stickney", desk.Journeys[0].RouteId);
            Assert.IsNotNull(desk.JourneyDetail);
            Assert.IsTrue(desk.JourneyDetail.IsPlanned);
            Assert.AreEqual(2, desk.JourneyDetail.Legs.Count);
            Assert.IsTrue(desk.JourneyDetail.Legs[0].Completed);
            Assert.AreEqual("Gravity well shear", desk.JourneyDetail.Anomaly);
            Assert.AreEqual("@journey/depart #77=ceres_stickney stickney:3600", desk.JourneyDetail.CommitDepartCommand);
        }

        [Test]
        public void EconomyPanels_DispatchesJourneysAndProvingAndEnforcesTwoClickConfirms()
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
                panels.SetJourneyWorkshopOpen(true);
                Assert.IsTrue(panels.IsJourneyWorkshopOpen);

                panels.SetJourneyWorkshopInputsForTests(
                    carrier: "#77",
                    routeId: "ceres_stickney",
                    legsSpec: string.Empty,
                    draftName: "scout",
                    opponent: "Standard/Hunter",
                    proveGames: 30,
                    proveScenarioIndex: 2, // HOLD
                    proveTeamSize: 2,
                    doctrineIndex: 4); // Hunter

                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_plan"));
                Assert.AreEqual("@journey/plan #77=ceres_stickney", emitted[emitted.Count - 1]);

                int beforeProve = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_prove"));
                Assert.AreEqual(beforeProve, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_prove"));
                Assert.AreEqual("@mind/prove scout VS Standard/Hunter 30 HOLD 2v2", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_doctrine"));
                Assert.AreEqual("@mind/doctrine Hunter", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Planned journey #0 for Phoenix on route `ceres_stickney` — Cruising, leg 0/1.",
                    "Nothing was written. @journey/depart #77=ceres_stickney stickney:3600 commits it."
                });
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("runs", JsonNode.Parse(@"[
                    {""run"":10,""state"":""running"",""games"":20,""charged_unit_ms"":66000,""can_cancel"":true,""can_forget"":false},
                    {""run"":9,""state"":""complete"",""games"":30,""charged_unit_ms"":255000,""can_cancel"":false,""can_forget"":true}]")));
                Assert.AreEqual(2, panels.ParsedMindProvingRunCount);
                Assert.IsFalse(panels.TriggerJourneyWorkshopActionForTests("run_cancel", "9"), "a run that is over takes no cancel");
                Assert.IsFalse(panels.TriggerJourneyWorkshopActionForTests("run_forget", "10"), "and one that runs is not forgotten");

                Assert.IsTrue(panels.HasPlannedJourneyCommit);

                int beforeCommit = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_commit_planned"));
                Assert.AreEqual(beforeCommit, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_commit_planned"));
                Assert.AreEqual("@journey/depart #77=ceres_stickney stickney:3600", emitted[emitted.Count - 1]);

                int beforeCancel = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("run_cancel", "10"));
                Assert.AreEqual(beforeCancel, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("run_cancel", "10"));
                Assert.AreEqual("@mind/cancel 10", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
