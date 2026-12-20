using System.Collections.Generic;
using NUnit.Framework;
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
            Assert.AreEqual("@journey/plan #77=ceres_stickney stickney:3600", TacSimEconomyParsers.FormatJourneyPlanCommand("#77", "ceres_stickney", "stickney:3600"));
            Assert.AreEqual("@journey/depart #77=ceres_stickney stickney:3600", TacSimEconomyParsers.FormatJourneyDepartCommand("#77", "ceres_stickney", "stickney:3600"));
            Assert.AreEqual("@mind/list", TacSimEconomyParsers.FormatMindListCommand());
            Assert.AreEqual("@mind/info scout", TacSimEconomyParsers.FormatMindInfoCommand("scout"));
            Assert.AreEqual("@mind/new scout FROM Standard", TacSimEconomyParsers.FormatMindNewCommand("scout", "Standard"));
            Assert.AreEqual("@mind/localcopy scout@2=scout-v2", TacSimEconomyParsers.FormatMindLocalcopyCommand("scout@2", "scout-v2"));
            Assert.AreEqual("@mind/rename scout=scout-mk2", TacSimEconomyParsers.FormatMindRenameCommand("scout", "scout-mk2"));
            Assert.AreEqual("@mind/remove scout", TacSimEconomyParsers.FormatMindRemoveCommand("scout"));
            Assert.AreEqual("@mind/check scout", TacSimEconomyParsers.FormatMindCheckCommand("scout"));
            Assert.AreEqual("@mind/save scout=tuned firing odds", TacSimEconomyParsers.FormatMindSaveCommand("scout", "tuned firing odds"));
            Assert.AreEqual("@mind/prune 128", TacSimEconomyParsers.FormatMindPruneCommand(200));
            Assert.AreEqual("@mind/launch meridiani=merid-1", TacSimEconomyParsers.FormatMindLaunchCommand("meridiani", "merid-1"));
            Assert.AreEqual("@mind/rate scout@4", TacSimEconomyParsers.FormatMindRateCommand("scout", "4"));
            Assert.AreEqual("@mind/file scout@4=Belt Scout", TacSimEconomyParsers.FormatMindFileCommand("scout", "4", "Belt Scout"));
            Assert.AreEqual("@mind/update 12 scout@5", TacSimEconomyParsers.FormatMindUpdateCommand("12", "scout", "5"));
            Assert.AreEqual("@mind/withdraw 12", TacSimEconomyParsers.FormatMindWithdrawCommand("12"));
            Assert.AreEqual("@mind/claim #77 #91 Matches my Line quirk", TacSimEconomyParsers.FormatMindClaimCommand("77, #91, 77", "Matches my Line quirk"));
            Assert.AreEqual("@mind/doctrine Hunter", TacSimEconomyParsers.FormatMindDoctrineCommand("hunter"));
            Assert.AreEqual("@mind/doctrine", TacSimEconomyParsers.FormatMindDoctrineCommand());
            Assert.AreEqual("@mind/proves", TacSimEconomyParsers.FormatMindProvesCommand());
            Assert.AreEqual("@mind/proving 9", TacSimEconomyParsers.FormatMindProvingCommand("9"));
            Assert.AreEqual("@mind/report 9 2", TacSimEconomyParsers.FormatMindReportCommand("9", 2));
            Assert.AreEqual("@mind/prove \"my scout@2\" VS Standard/Hunter 32 HOLD 3v3 SEED 42",
                TacSimEconomyParsers.FormatMindProveCommand("my scout@2", "Standard/Hunter", 31, "HOLD", 3, "42"));
            Assert.AreEqual("@mind/cancel 9", TacSimEconomyParsers.FormatMindCancelCommand("9"));
            Assert.AreEqual("@mind/forget 9", TacSimEconomyParsers.FormatMindForgetCommand("9"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@journey"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@journey/plan #77=ceres_stickney stickney:3600"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/doctrine Hunter"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/proves"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@journey/depart #77=ceres_stickney stickney:3600"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/file scout@4=Belt Scout"));
        }

        [Test]
        public void Parser_ExtractsJourneysDryRunsDraftInfoChecksReserveFileProvingAndDoctrine()
        {
            var desk = TacSimEconomyParsers.ParseJourneyAndMindWorkshopLines(new[]
            {
                "Carrier journeys:",
                "  #4 Phoenix on `ceres_stickney` — Cruising, leg 1/2",
                "Planned journey #0 for Phoenix on route `ceres_stickney` — Cruising, leg 0/2.",
                "  * leg 1 → Kirkwood Relay (1200s, IC 51200)",
                "    leg 2 → Stickney Dock (2400s, IC 53600)",
                "  destination: Stickney Dock (#88)",
                "  ANOMALY: Gravity well shear",
                "Nothing was written. @journey/depart #77=ceres_stickney stickney:3600 commits it.",
                "scout, patrol-v2",
                "scout: 1842 bytes; class II; edit 5; revision 4; 2 named versions.",
                "Muster armed: ops 420; fees 12; 3 intents; fault none.",
                "Reserving a charter for this filing first. Once that is confirmed, type @mind/file scout@4=Belt Scout again.",
                "Run 9: Complete; 30 games; 4.250 unit-minutes.",
                "Run 10: Running; 20 games; 1.100 unit-minutes.",
                "Run 9 report, page 1/2.",
                "Win rate: 63.3% (19-11)",
                "Stickney teaching library: Standard Doctrine",
                "  Hunter: Pairs its range band with a short hunting delay and permissive firing odds.",
                "Stickney teaching library: Standard Doctrine / Hunter",
                "Pairs its range band with a short hunting delay and permissive firing odds.",
                "Current configured card, armed example:",
                "range_band = close [inert]",
                "This page only reads teaching content; it does not change your choice, draft or running sortie."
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
            Assert.AreEqual(2, desk.DraftNames.Count);
            Assert.IsNotNull(desk.DraftInfo);
            Assert.AreEqual("4", desk.DraftInfo.Revision);
            Assert.AreEqual(1, desk.CheckReports.Count);
            Assert.AreEqual("@mind/file scout@4=Belt Scout", desk.PendingReserveFileCommand);
            Assert.AreEqual(2, desk.ProvingRuns.Count);
            Assert.AreEqual("@mind/report 9", desk.ProvingRuns[0].ReportCommand);
            Assert.AreEqual(string.Empty, desk.ProvingRuns[0].CancelCommand);
            Assert.AreEqual("@mind/cancel 10", desk.ProvingRuns[1].CancelCommand);
            Assert.IsNotNull(desk.ProvingReport);
            Assert.AreEqual("@mind/report 9 2", desk.ProvingReport.NextCommand);
            Assert.AreEqual(1, desk.DoctrineLessons.Count);
            Assert.IsNotNull(desk.DoctrinePage);
            Assert.AreEqual("Hunter", desk.DoctrinePage.Preset);
        }

        [Test]
        public void EconomyPanels_DispatchesJourneysWorkshopFilingProvingAndEnforcesTwoClickConfirms()
        {
            var root = new GameObject("WaveONRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetJourneyWorkshopOpen(true);
                Assert.IsTrue(panels.IsJourneyWorkshopOpen);

                panels.SetJourneyWorkshopInputsForTests(
                    carrier: "#77",
                    routeId: "ceres_stickney",
                    legsSpec: "stickney:3600",
                    draftName: "scout",
                    sourceRef: "Standard",
                    rev: "4",
                    charterName: "Belt Scout",
                    filedId: "12",
                    opponent: "Standard/Hunter",
                    proveGames: 30,
                    proveScenarioIndex: 2, // HOLD
                    proveTeamSize: 2,
                    doctrineIndex: 4, // Hunter
                    claimHulls: "77, #91",
                    claimText: "Observed shared quirk");

                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_plan"));
                Assert.AreEqual("@journey/plan #77=ceres_stickney stickney:3600", emitted[emitted.Count - 1]);

                int beforeDepart = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_depart"));
                Assert.AreEqual(beforeDepart, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_depart"));
                Assert.AreEqual("@journey/depart #77=ceres_stickney stickney:3600", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_rate"));
                Assert.AreEqual("@mind/rate scout@4", emitted[emitted.Count - 1]);

                int beforeProve = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_prove"));
                Assert.AreEqual(beforeProve, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_prove"));
                Assert.AreEqual("@mind/prove scout VS Standard/Hunter 30 HOLD 2v2", emitted[emitted.Count - 1]);

                int beforeClaim = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_claim"));
                Assert.AreEqual(beforeClaim, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_claim"));
                Assert.AreEqual("@mind/claim #77 #91 Observed shared quirk", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_doctrine"));
                Assert.AreEqual("@mind/doctrine Hunter", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Planned journey #0 for Phoenix on route `ceres_stickney` — Cruising, leg 0/1.",
                    "Nothing was written. @journey/depart #77=ceres_stickney stickney:3600 commits it.",
                    "Reserving a charter for this filing first. Once that is confirmed, type @mind/file scout@4=Belt Scout again.",
                    "Run 10: Running; 20 games; 1.100 unit-minutes.",
                    "Run 9 report, page 1/2.",
                    "Win rate: 63.3% (19-11)"
                });

                Assert.IsTrue(panels.HasPlannedJourneyCommit);
                Assert.IsTrue(panels.HasPendingReserveFile);

                int beforeCommit = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_commit_planned"));
                Assert.AreEqual(beforeCommit, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("journey_commit_planned"));
                Assert.AreEqual("@journey/depart #77=ceres_stickney stickney:3600", emitted[emitted.Count - 1]);

                int beforeResFile = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_complete_reserve_file"));
                Assert.AreEqual(beforeResFile, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_complete_reserve_file"));
                Assert.AreEqual("@mind/file scout@4=Belt Scout", emitted[emitted.Count - 1]);

                int beforeCancel = emitted.Count;
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("run_cancel", "10"));
                Assert.AreEqual(beforeCancel, emitted.Count);
                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("run_cancel", "10"));
                Assert.AreEqual("@mind/cancel 10", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("report_next"));
                Assert.AreEqual("@mind/report 9 2", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
